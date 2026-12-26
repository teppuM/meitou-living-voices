using System.IO;
using System.Text;
using Meitou.Simulation;
using Meitou.Simulation.Factions;
using Meitou.Simulation.Population;

namespace LivingVoices;

public sealed partial class LivingVoicesSystem
{
    const uint ModSaveMagic = 0x444D544Du; // "MTMD"
    const int ModSaveFormatVersion = 1;
    const int MaxImportPartedWaysPerCharacter = 3;

    /// <summary>Summary returned by <see cref="ReconcileAfterImport"/> for logging and automated verification.</summary>
    internal readonly record struct ImportReconcileSummary(
        int KeptProfiles,
        int PrunedProfiles,
        int KeptBonds,
        int PrunedBonds,
        int KeptDeceased,
        int BridgedAncestors,
        int PartedWaysRecorded,
        int RemappedVendettas,
        int DroppedVendettas,
        int LegacyRemappedIds);

    /// <summary>
    /// Reads Living Voices' saved binary entry directly from <c>&lt;saveFolder&gt;/meitou-mods/living_voices.dat</c>
    /// during a save import, because MeitouClient's <c>SaveImport</c> does not copy <c>SaveGame.ModData</c>.
    /// Returns true when a valid entry was loaded into this system; false when the save had no Living Voices data
    /// or the sidecar file could not be read safely (leaving state cleanly cleared).
    /// </summary>
    internal bool TryReadFromImportedSave(string? saveFolder)
    {
        if (string.IsNullOrWhiteSpace(saveFolder)) return false;
        string path = Path.Combine(saveFolder, "meitou-mods", $"{ModId}.dat");
        if (!File.Exists(path)) return false;

        try
        {
            byte[] fileBytes = File.ReadAllBytes(path);
            if (!TryExtractModSaveEntry(fileBytes, ModId, out byte[] payload))
            {
                Log($"Import sidecar '{path}' has no '{ModId}' system entry; starting fresh.");
                return false;
            }
            using var ms = new MemoryStream(payload, writable: false);
            Read(ms);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or EndOfStreamException or FormatException or ArgumentOutOfRangeException)
        {
            ResetPersistedState();
            Log($"Import could not read '{path}' ({e.GetType().Name}: {e.Message}); starting fresh.");
            return false;
        }
    }

    /// <summary>
    /// Parses MeitouClient's documented <c>MTMD</c> mod sidecar format (<c>docs/formats/save.md</c> "Mod data")
    /// and extracts the raw payload for <paramref name="systemName"/>.
    /// </summary>
    internal static bool TryExtractModSaveEntry(byte[] fileBytes, string systemName, out byte[] payload)
    {
        payload = [];
        if (fileBytes is null || fileBytes.Length < 12)
            throw new InvalidDataException("mod data file cut short");

        using var ms = new MemoryStream(fileBytes, writable: false);
        using var r = new BinaryReader(ms, Encoding.UTF8, leaveOpen: true);
        uint magic = r.ReadUInt32();
        if (magic != ModSaveMagic)
            throw new InvalidDataException($"unexpected mod data magic 0x{magic:X8}");
        int version = r.ReadInt32();
        if (version != ModSaveFormatVersion)
            throw new InvalidDataException($"unsupported mod data container format {version}");
        int count = r.ReadInt32();
        if (count < 0 || count > 1024)
            throw new InvalidDataException($"invalid mod data entry count {count}");

        for (int i = 0; i < count; i++)
        {
            string name = r.ReadString();
            int length = r.ReadInt32();
            if (length < 0 || length > ms.Length - ms.Position)
                throw new InvalidDataException($"entry '{name}' has out-of-bounds length {length}");
            if (string.Equals(name, systemName, StringComparison.Ordinal))
            {
                payload = r.ReadBytes(length);
                return true;
            }
            ms.Position += length;
        }
        return false;
    }

    /// <summary>
    /// Writes a single-entry <c>MTMD</c> container around <paramref name="payload"/> (used by automated import tests).
    /// </summary>
    internal static byte[] WrapModSaveEntry(string systemName, byte[] payload)
    {
        using var ms = new MemoryStream();
        using (var w = new BinaryWriter(ms, Encoding.UTF8, leaveOpen: true))
        {
            w.Write(ModSaveMagic);
            w.Write(ModSaveFormatVersion);
            w.Write(1);
            w.Write(systemName);
            w.Write(payload.Length);
            w.Write(payload);
        }
        return ms.ToArray();
    }

    void ResetPersistedState()
    {
        _profiles.Clear();
        _knownNames.Clear();
        _knownSex.Clear();
        _speciesCache.Clear();
        _uniqueCache.Clear();
        _knownFaction.Clear();
        _loadedVersion11KnownFaction = false;
        _deferredPairExchanges.Clear();
        _kinship.Clear();
        _worldRomanceMode = RomanceMode.Off;
        _romanceModeInitialized = false;
        _initialKinStepDone = false;
        PendingSettlerBatch.Clear();
        _factionBaseRank.Clear();
        _squadBaseRank.Clear();
        _lastLookHash.Clear();
        _bonds.Clear();
        _transientMoods.Clear();
        _lastSpokeTick.Clear();
        _lastTraitActDay.Clear();
        _lastSlaveState.Clear();
        _fightOddsTenths.Clear();
        _speech.Clear();
    }

    /// <summary>
    /// Reconciles Living Voices state loaded from an imported save against the surviving characters in <paramref name="world"/>:
    /// preserves surviving player/clan characters and their inter-survivor bonds/kinship, retains remembered deceased kin/bonds,
    /// bridges surviving relatives across non-surviving parent NPCs via unseen virtual nodes, converts significant lost living
    /// connections into <see cref="MemoryKind.PartedWays"/> memories, remaps vendetta faction indices against the new load order,
    /// and prunes all dangling non-surviving NPC records.
    /// </summary>
    internal ImportReconcileSummary ReconcileAfterImport(World world)
    {
        int beforeProfiles = _profiles.Count;
        int beforeBonds = _bonds.Count;

        // 1. Collect every surviving humanoid LastingId (loaded table characters including server-departed offline squads, plus off-screen stored squads).
        var survivors = new HashSet<ulong>();
        foreach (var id in world.LastingIds.KeptIds())
            if (!id.IsNone) survivors.Add(id.Value);

        var table = world.Characters;
        for (int i = 0; i < table.Next.Length; i++)
        {
            if (table.Cold(i) is not { LastingId.IsNone: false } cold) continue;
            if (SquadRegistry.IsAnimal(cold)) survivors.Remove(cold.LastingId.Value);
            else survivors.Add(cold.LastingId.Value);
        }

        // Fallback for MeitouClient < 0.31.0 (before SaveImport copied character-ids.json):
        // if zero surviving IDs match any persisted profile (even if another mod assigned fresh IDs earlier in Ready),
        // match unambiguous surviving player/clan characters by (Name, Sex) and collision-safely remap their saved IDs.
        int legacyRemapped = 0;
        bool anyMatchedSaved = false;
        foreach (ulong s in survivors)
        {
            if (_profiles.ContainsKey(s) || _knownNames.ContainsKey(s)) { anyMatchedSaved = true; break; }
        }
        if (!anyMatchedSaved && _profiles.Count > 0)
        {
            survivors.Clear();
            legacyRemapped = TryRemapLegacyPre031Ids(world, survivors);
        }

        if (survivors.Count == 0)
        {
            ResetPersistedState();
            _presetRevision = CurrentPresetRevision;
            _migrationScanned = true;
            Log($"Import found no matching surviving character IDs ({beforeProfiles} old profile(s)); starting fresh.");
            return new ImportReconcileSummary(0, beforeProfiles, 0, beforeBonds, 0, 0, 0, 0, 0, 0);
        }

        // Map living surviving characters to their live faction (excluding dead corpses kept in player squads),
        // and revive anyone who is alive now despite being marked deceased before.
        var livingSurvivorFaction = new Dictionary<ulong, int>(survivors.Count);
        for (int i = 0; i < table.Next.Length; i++)
        {
            if (table.Cold(i) is not { LastingId.IsNone: false } cold || SquadRegistry.IsAnimal(cold)) continue;
            ulong lid = cold.LastingId.Value;
            if (!survivors.Contains(lid)) continue;
            if (cold.Medical is { Dead: false })
            {
                _kinship.MarkRevived(lid);
                int fac = EffectiveFactionOf(world, cold);
                if (fac >= 0) livingSurvivorFaction[lid] = fac;
            }
            else if (cold.Medical is { Dead: true })
            {
                _kinship.MarkDeceased(lid);
            }
        }

        // 2. Identify already-deceased characters that surviving characters still remember (kin, spouse, romance, vendetta, or bond).
        var deceasedBondTargets = new HashSet<ulong>();
        foreach (var (obs, tgt) in _bonds.Keys)
            if (survivors.Contains(obs) && _kinship.IsDeceased(tgt) && !survivors.Contains(tgt))
                deceasedBondTargets.Add(tgt);
        var retainDeceased = _kinship.CollectRetainedDeceased(survivors, deceasedBondTargets);

        var keepReal = new HashSet<ulong>(survivors);
        foreach (ulong d in retainDeceased) keepReal.Add(d);

        // 3. Before pruning, convert significant lost living NPC ties/bonds into PartedWays memories among living surviving companions.
        int partedWaysRecorded = RecordImportPartedWays(world, survivors, keepReal, livingSurvivorFaction);

        // 4. Reconcile kinship, romance, vendettas (remapping enemy faction indices in case mods changed), and clear rolled squad keys.
        var kinRes = _kinship.PruneForImport(survivors, retainDeceased, RemapEnemyFactionOnImport, deceasedBondTargets);

        // Recompute the final retained set after PruneForImport (which drops deceased in-laws whose bridging living spouse vanished
        // and deceased victims whose modded-faction vendetta was dropped).
        var finalKeepReal = new HashSet<ulong>(survivors);
        foreach (ulong d in retainDeceased)
            if (_kinship.IsDeceased(d)) finalKeepReal.Add(d);

        // 5. Prune _profiles to survivors only, and scrub stale targets / validate voices on surviving profiles.
        var dropProfiles = new List<ulong>();
        foreach (var (lid, prof) in _profiles)
        {
            if (!survivors.Contains(lid))
            {
                dropProfiles.Add(lid);
                continue;
            }
            if (prof.ProvocationTargetId != 0 && !survivors.Contains(prof.ProvocationTargetId))
            {
                prof.ProvocationTargetId = 0;
                prof.AcuteAnger = 0;
            }
            int vIdx = (int)prof.Voice;
            if (vIdx < 0 || vIdx >= VoiceRegistry.All.Count || VoiceRegistry.Get(prof.Voice).Removed)
                prof.Voice = (VoiceArchetype)VoiceRegistry.Nearest(prof.Warmth, prof.Boldness, prof.Pride, prof.Cadence).Index;
        }
        for (int i = 0; i < dropProfiles.Count; i++) _profiles.Remove(dropProfiles[i]);

        // 6. Prune _bonds: observer must survive; target must survive or remain retained deceased.
        var dropBonds = new List<(ulong, ulong)>();
        foreach (var key in _bonds.Keys)
            if (!survivors.Contains(key.Observer) || !finalKeepReal.Contains(key.Target))
                dropBonds.Add(key);
        for (int i = 0; i < dropBonds.Count; i++) _bonds.Remove(dropBonds[i]);

        // 7. Prune name/sex caches to finalKeepReal, rebuild _knownFaction cleanly from live world characters, and reset tick-relative timers.
        var dropNames = new List<ulong>();
        foreach (ulong lid in _knownNames.Keys)
            if (!finalKeepReal.Contains(lid)) dropNames.Add(lid);
        for (int i = 0; i < dropNames.Count; i++) _knownNames.Remove(dropNames[i]);

        var dropSex = new List<ulong>();
        foreach (ulong lid in _knownSex.Keys)
            if (!finalKeepReal.Contains(lid)) dropSex.Add(lid);
        for (int i = 0; i < dropSex.Count; i++) _knownSex.Remove(dropSex[i]);

        _knownFaction.Clear();
        _speciesCache.Clear();
        _uniqueCache.Clear();
        for (int i = 0; i < table.Next.Length; i++)
        {
            if (table.Cold(i) is not { LastingId.IsNone: false } cold || SquadRegistry.IsAnimal(cold)) continue;
            ulong lid = cold.LastingId.Value;
            if (!survivors.Contains(lid)) continue;
            if (!string.IsNullOrWhiteSpace(cold.Name)) _knownNames[lid] = cold.Name;
            _knownSex[lid] = ResolveKinSexOf(cold);
            _speciesCache[lid] = ResolveSpeciesOf(cold);
            int fac = EffectiveFactionOf(world, cold);
            if (fac >= 0) _knownFaction[lid] = fac;
        }
        _loadedVersion11KnownFaction = true;

        _transientMoods.Clear();
        _lastSpokeTick.Clear();
        PendingSettlerBatch.Clear();
        _deferredPairExchanges.Clear();
        _lastLookHash.Clear();
        _initialKinStepDone = false;
        _migrationScanned = false;
        _forceNetPublish = true;
        _dirty = true;

        int prunedProfiles = Math.Max(0, beforeProfiles - _profiles.Count);
        int prunedBonds = Math.Max(0, beforeBonds - _bonds.Count);
        Log($"Imported Living Voices save data: kept {_profiles.Count} profile(s), {_bonds.Count} bond(s), {_kinship.LinkCount} kin link(s), {kinRes.KeptDeceased} remembered fallen; cleared {prunedProfiles} non-surviving NPC profile(s) and {prunedBonds} bond(s) (bridged {kinRes.BridgedAncestors} ancestor link(s), recorded {partedWaysRecorded} parted-ways memory(ies){(kinRes.RemappedVendettas > 0 ? $", remapped {kinRes.RemappedVendettas} vendetta(s)" : "")}{(kinRes.DroppedVendettas > 0 ? $", dropped {kinRes.DroppedVendettas} stale vendetta(s)" : "")}{(legacyRemapped > 0 ? $", matched {legacyRemapped} legacy character ID(s)" : "")}).");

        return new ImportReconcileSummary(
            _profiles.Count, prunedProfiles, _bonds.Count, prunedBonds,
            kinRes.KeptDeceased, kinRes.BridgedAncestors, partedWaysRecorded,
            kinRes.RemappedVendettas, kinRes.DroppedVendettas, legacyRemapped);
    }

    int RecordImportPartedWays(
        World world,
        IReadOnlySet<ulong> survivors,
        IReadOnlySet<ulong> keepReal,
        IReadOnlyDictionary<ulong, int> survivorFaction)
    {
        // Merge lost kinship/romance ties and significant lost bonds per surviving character.
        var scoresByPair = new Dictionary<(ulong Survivor, ulong Gone), int>();

        void Consider(ulong survivor, ulong gone, int score)
        {
            if (score <= 0 || !survivorFaction.ContainsKey(survivor) || keepReal.Contains(gone) || _kinship.IsVirtualNode(gone)) return;
            if (!_knownNames.TryGetValue(gone, out var nm) || string.IsNullOrWhiteSpace(nm)) return;
            if (!scoresByPair.TryGetValue((survivor, gone), out int cur) || score > cur)
                scoresByPair[(survivor, gone)] = score;
        }

        var lostKin = _kinship.CollectLostTies(survivors, keepReal);
        for (int i = 0; i < lostKin.Count; i++)
            Consider(lostKin[i].SurvivorId, lostKin[i].GoneId, lostKin[i].Priority);

        foreach (var ((obs, tgt), bond) in _bonds)
        {
            if (!survivors.Contains(obs) || keepReal.Contains(tgt)) continue;
            _profiles.TryGetValue(obs, out var obsProf);
            _profiles.TryGetValue(tgt, out var tgtProf);
            var standing = bond.ResolveStanding(obsProf, tgtProf);
            bool significant = bond.Memories.Count > 0
                || standing != SocialStanding.None
                || Math.Abs(bond.EffectiveWarmth) >= 20
                || bond.EffectiveTrust >= 20
                || bond.EffectiveRespect >= 25;
            if (!significant) continue;
            int score = 20 + Math.Abs(bond.EffectiveWarmth) / 2 + Math.Max(0, bond.EffectiveTrust) / 3 + bond.Memories.Count * 8;
            Consider(obs, tgt, score);
        }

        if (scoresByPair.Count == 0) return 0;

        // Per survivor, keep at most MaxImportPartedWaysPerCharacter highest-priority lost companions.
        var perSurvivor = new Dictionary<ulong, List<(ulong Gone, int Score)>>();
        foreach (var ((s, g), sc) in scoresByPair)
        {
            if (!perSurvivor.TryGetValue(s, out var list)) perSurvivor[s] = list = [];
            list.Add((g, sc));
        }

        // Index by lost character (sorted deterministically) -> survivors remembering them with priority.
        var byGone = new SortedDictionary<ulong, List<(ulong Survivor, int Score)>>();
        foreach (var (s, list) in perSurvivor)
        {
            list.Sort(static (a, b) =>
            {
                int c = b.Score.CompareTo(a.Score);
                return c != 0 ? c : a.Gone.CompareTo(b.Gone);
            });
            int take = Math.Min(list.Count, MaxImportPartedWaysPerCharacter);
            for (int i = 0; i < take; i++)
            {
                var (g, sc) = list[i];
                if (!byGone.TryGetValue(g, out var sList)) byGone[g] = sList = [];
                sList.Add((s, sc));
            }
        }

        // Sort gone NPCs by peak significance descending (tie-break ascending ID) so the highest-significance
        // lost companion (e.g. a spouse or close relative) claims each surviving pair's PartedWays slot first.
        var orderedGone = new List<(ulong Gone, int MaxScore, List<(ulong Survivor, int Score)> Rememberers)>(byGone.Count);
        foreach (var (g, sList) in byGone)
        {
            sList.Sort(static (a, b) =>
            {
                int c = b.Score.CompareTo(a.Score);
                return c != 0 ? c : a.Survivor.CompareTo(b.Survivor);
            });
            orderedGone.Add((g, sList[0].Score, sList));
        }
        orderedGone.Sort(static (a, b) =>
        {
            int c = b.MaxScore.CompareTo(a.MaxScore);
            return c != 0 ? c : a.Gone.CompareTo(b.Gone);
        });

        // Pre-group surviving characters by faction for same-faction lone-rememberer sharing (strict Clans isolation).
        var survivorsByFaction = new Dictionary<int, List<ulong>>();
        foreach (var (s, fac) in survivorFaction)
        {
            if (!survivorsByFaction.TryGetValue(fac, out var fl)) survivorsByFaction[fac] = fl = [];
            fl.Add(s);
        }
        foreach (var fl in survivorsByFaction.Values) fl.Sort();

        int recorded = 0;
        var pairsStampedThisImport = new HashSet<(ulong A, ulong B)>();

        bool TryStampPair(ulong a, ulong b, string goneName)
        {
            if (a == 0 || b == 0 || a == b) return false;
            var key = a < b ? (a, b) : (b, a);
            if (!pairsStampedThisImport.Add(key)) return false;
            bool needAB = !HasMemory(a, b, MemoryKind.PartedWays);
            bool needBA = !HasMemory(b, a, MemoryKind.PartedWays);
            if (!needAB && !needBA) return false;
            var bAB = GetOrCreateBondUnchecked(a, b);
            var bBA = GetOrCreateBondUnchecked(b, a);
            bAB.Acquainted = true;
            bBA.Acquainted = true;
            if (needAB) bAB.AddMemory(MemoryKind.PartedWays, world.GameHours, goneName, strength: 5);
            if (needBA) bBA.AddMemory(MemoryKind.PartedWays, world.GameHours, goneName, strength: 5);
            recorded++;
            return true;
        }

        for (int gIdx = 0; gIdx < orderedGone.Count; gIdx++)
        {
            var (goneId, _, rememberers) = orderedGone[gIdx];
            if (!_knownNames.TryGetValue(goneId, out string? goneName) || string.IsNullOrWhiteSpace(goneName)) continue;

            // Group rememberers by faction so rival clans never share private memories across factions.
            var remByFac = new SortedDictionary<int, List<(ulong Survivor, int Score)>>();
            for (int i = 0; i < rememberers.Count; i++)
            {
                if (!survivorFaction.TryGetValue(rememberers[i].Survivor, out int fac)) continue;
                if (!remByFac.TryGetValue(fac, out var rl)) remByFac[fac] = rl = [];
                rl.Add(rememberers[i]);
            }

            foreach (var (fac, group) in remByFac)
            {
                if (group.Count >= 2)
                {
                    int cap = Math.Min(group.Count, 6);
                    for (int i = 0; i < cap - 1; i++)
                        for (int j = i + 1; j < cap; j++)
                            TryStampPair(group[i].Survivor, group[j].Survivor, goneName);
                }
                else if (group.Count == 1 && group[0].Score >= 45 && survivorsByFaction.TryGetValue(fac, out var peers) && peers.Count >= 2)
                {
                    ulong lone = group[0].Survivor;
                    var candidates = new List<(ulong Peer, int Warmth)>();
                    for (int p = 0; p < peers.Count; p++)
                    {
                        ulong other = peers[p];
                        if (other == lone) continue;
                        int w = GetBond(lone, other)?.EffectiveWarmth ?? 0;
                        if (w <= -20) continue; // Never pair hostile enemies for wistful reminiscing.
                        candidates.Add((other, w));
                    }
                    candidates.Sort(static (x, y) =>
                    {
                        int c = y.Warmth.CompareTo(x.Warmth);
                        return c != 0 ? c : x.Peer.CompareTo(y.Peer);
                    });
                    int stamped = 0;
                    for (int c = 0; c < candidates.Count && stamped < 2; c++)
                        if (TryStampPair(lone, candidates[c].Peer, goneName)) stamped++;
                }
            }
        }

        return recorded;
    }

    int RemapEnemyFactionOnImport(int oldFactionIndex, string enemyFactionName)
    {
        if (string.IsNullOrWhiteSpace(enemyFactionName))
            return oldFactionIndex >= 0 && oldFactionIndex < _data.Factions.Count ? oldFactionIndex : -1;

        if (oldFactionIndex >= 0 && oldFactionIndex < _data.Factions.Count
            && string.Equals(_data.Factions[oldFactionIndex].Name, enemyFactionName, StringComparison.OrdinalIgnoreCase))
            return oldFactionIndex;

        for (int i = 0; i < _data.Factions.Count; i++)
            if (string.Equals(_data.Factions[i].Name, enemyFactionName, StringComparison.OrdinalIgnoreCase))
                return i;

        return -1;
    }

    int TryRemapLegacyPre031Ids(World world, HashSet<ulong> survivors)
    {
        // Pre-v10 saves did not store _knownSex; match by name alone when _knownSex is empty.
        bool useSex = _knownSex.Count > 0;

        // Build unique (Name, Sex) -> oldLid lookup over saved profiles (skipping any ambiguous duplicates).
        var savedByKey = new Dictionary<(string Name, KinSex Sex), ulong>();
        var ambiguous = new HashSet<(string Name, KinSex Sex)>();
        foreach (ulong oldLid in _profiles.Keys)
        {
            if (!_knownNames.TryGetValue(oldLid, out var nm) || string.IsNullOrWhiteSpace(nm)) continue;
            var sex = useSex && _knownSex.TryGetValue(oldLid, out var sx) ? sx : KinSex.Neutral;
            var key = (nm.Trim().ToLowerInvariant(), sex);
            if (ambiguous.Contains(key)) continue;
            if (!savedByKey.TryAdd(key, oldLid))
            {
                savedByKey.Remove(key);
                ambiguous.Add(key);
            }
        }
        if (savedByKey.Count == 0) return 0;

        // Also check live player/clan characters for duplicate (Name, Sex) so we never remap ambiguously.
        var table = world.Characters;
        var liveMatches = new List<(CharacterId Cid, ulong ExistingLid, (string Name, KinSex Sex) Key)>();
        var liveSeen = new HashSet<(string Name, KinSex Sex)>();
        var liveDup = new HashSet<(string Name, KinSex Sex)>();
        for (int i = 0; i < table.Next.Length; i++)
        {
            if (table.Cold(i) is not { } cold || SquadRegistry.IsAnimal(cold)) continue;
            if (!cold.IsPlayer && !IsPlayed(world, cold.Faction)) continue;
            if (string.IsNullOrWhiteSpace(cold.Name)) continue;
            var key = (cold.Name.Trim().ToLowerInvariant(), useSex ? ResolveKinSexOf(cold) : KinSex.Neutral);
            if (!liveSeen.Add(key)) liveDup.Add(key);
            liveMatches.Add((table.IdOf(i), cold.LastingId.IsNone ? 0UL : cold.LastingId.Value, key));
        }

        var remap = new Dictionary<ulong, ulong>();
        for (int i = 0; i < liveMatches.Count; i++)
        {
            var (cid, existingLid, key) = liveMatches[i];
            if (liveDup.Contains(key)) continue;
            if (!savedByKey.TryGetValue(key, out ulong oldLid)) continue;
            ulong newLid = existingLid != 0 ? existingLid : world.LastingIds.GetOrGive(cid).Value;
            if (newLid == 0) continue;
            remap[oldLid] = newLid;
            survivors.Add(newLid);
        }

        if (remap.Count > 0)
            RemapAllTables(remap);
        return remap.Count;
    }

    void RemapAllTables(IReadOnlyDictionary<ulong, ulong> map)
    {
        // Build a collision-safe bijection across all tables so an unmapped old NPC ID that happens to equal a freshly
        // issued new ID (e.g. same seed + game minute on pre-0.31) is displaced cleanly instead of overwriting a survivor.
        var effective = new Dictionary<ulong, ulong>(map.Count);
        var reserved = new HashSet<ulong>();
        var targetSet = new HashSet<ulong>();
        foreach (var (k, v) in map)
        {
            effective[k] = v;
            reserved.Add(k);
            reserved.Add(v);
            targetSet.Add(v);
        }

        var allReal = new SortedSet<ulong>();
        foreach (ulong lid in _profiles.Keys) allReal.Add(lid);
        foreach (var (obs, tgt) in _bonds.Keys) { allReal.Add(obs); allReal.Add(tgt); }
        foreach (ulong lid in _knownNames.Keys) allReal.Add(lid);
        foreach (ulong lid in _knownSex.Keys) allReal.Add(lid);

        ulong nextDisplaced = 0xFFFF_FFFD_0000_0001UL;
        foreach (ulong id in allReal)
        {
            if (effective.ContainsKey(id) || !targetSet.Contains(id)) continue;
            while (reserved.Contains(nextDisplaced) || allReal.Contains(nextDisplaced) || _kinship.IsVirtualNode(nextDisplaced))
                nextDisplaced++;
            effective[id] = nextDisplaced;
            reserved.Add(nextDisplaced);
            nextDisplaced++;
        }

        ulong Map(ulong id) => effective.TryGetValue(id, out ulong next) ? next : id;

        var snapProfiles = _profiles.ToArray();
        _profiles.Clear();
        foreach (var (lid, prof) in snapProfiles)
        {
            if (prof.ProvocationTargetId != 0) prof.ProvocationTargetId = Map(prof.ProvocationTargetId);
            _profiles[Map(lid)] = prof;
        }

        var snapBonds = _bonds.ToArray();
        _bonds.Clear();
        foreach (var ((obs, tgt), bond) in snapBonds)
        {
            ulong mo = Map(obs), mt = Map(tgt);
            if (mo != mt) _bonds[(mo, mt)] = bond;
        }

        var snapNames = _knownNames.ToArray();
        _knownNames.Clear();
        foreach (var (lid, nm) in snapNames) _knownNames[Map(lid)] = nm;

        var snapSex = _knownSex.ToArray();
        _knownSex.Clear();
        foreach (var (lid, sx) in snapSex) _knownSex[Map(lid)] = sx;

        _kinship.RemapIds(effective);
    }
}
