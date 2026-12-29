using System.Numerics;
using Meitou.Data.Gameplay.Bodies;
using Meitou.Simulation;
using Meitou.Simulation.Factions;
using Meitou.Simulation.Population;

namespace LivingVoices;

public enum RomanceCommandKind : byte
{
    NudgeTogether = 0,
    SetCourting = 1,
    SetPartners = 2,
    SetSpouses = 3,
    CoolOff = 4,
    BreakApart = 5,
    SetExAmicable = 6,
    SetExBitter = 7,
}

/// <summary>Configures a non-romantic social standing preset (friends, comrades, rivals, enemies, or neutral reset) between two characters.</summary>
public sealed record SetBondPresetCommand(ulong ActorId, ulong TargetId, BondPresetKind Preset) : SimCommand, IPausedCommand;

/// <summary>Configures a family, clutchmate, adoptive, spouse, sworn-sibling, or mentor/apprentice tie between two characters.</summary>
public sealed record SetKinLinkCommand(ulong ActorId, ulong TargetId, KinLinkAction Action) : SimCommand, IPausedCommand;

/// <summary>Removes any direct kinship, clutchmate, spouse, sworn-sibling, or mentorship tie between two characters.</summary>
public sealed record RemoveKinLinkCommand(ulong ActorId, ulong TargetId) : SimCommand, IPausedCommand;

/// <summary>Sets the world-wide opt-in romance mode (host-only in multiplayer; defaults to Off).</summary>
public sealed record SetRomanceModeCommand(RomanceMode Mode) : SimCommand, IPausedCommand;

/// <summary>Sets a character's personal romance preference / availability.</summary>
public sealed record SetRomancePreferenceCommand(ulong LastingId, RomancePreference Preference) : SimCommand, IPausedCommand;

/// <summary>Nudges two characters toward courtship, configures a romantic stage directly, cools off, or breaks them apart.</summary>
public sealed record RomanceActionCommand(ulong ActorId, ulong TargetId, RomanceCommandKind Action) : SimCommand, IPausedCommand;

/// <summary>Immutable UI view of one derived family or found-family tie on a character's profile.</summary>
public sealed record KinRelationView(
    ulong TargetId,
    string TargetName,
    KinRelationKind Kind,
    bool IsAdoptive,
    string Label,
    KinUiGroup Group,
    bool Deceased);

/// <summary>Immutable UI view of one personal blood vendetta against an enemy faction.</summary>
public sealed record VendettaView(
    int EnemyFaction,
    string EnemyFactionName,
    string VictimName,
    string RelationLabel,
    VendettaCause Cause,
    bool Avenged);

public sealed partial class LivingVoicesSystem
{
    readonly KinshipGraph _kinship = new();
    RomanceMode _worldRomanceMode = RomanceMode.Off;
    bool _romanceModeInitialized;
    string _lastUiFeedback = "";
    StatusNoticeView? _lastUiNotice;
    long _lastUiFeedbackTick = -10000;

    // Cached species & sex lookup per LastingId (updated deterministically during simulation scans/events; read-only in BuildView).
    readonly SortedDictionary<ulong, KinSex> _knownSex = [];
    readonly Dictionary<ulong, SpeciesInfo> _speciesCache = [];
    readonly Dictionary<ulong, bool> _uniqueCache = [];

    // Optional zero-dependency reflection bridge to Dynamic Names for shared family surnames.
    bool _dnProbed;
    object? _dnSystem;
    HashSet<string>? _dnUsedNames;

    internal KinshipGraph Kinship => _kinship;

    internal RomanceMode EffectiveRomanceMode => _worldRomanceMode;

    void NoteUiFeedback(
        World world,
        SimCommand? cmd,
        string key,
        string arg1 = "",
        string arg2 = "",
        string arg3 = "",
        bool translateArg2 = false)
    {
        int faction = cmd is not null ? NetPlay.SenderSeatFaction(world, cmd) : -1;
        _lastUiNotice = new StatusNoticeView(key, arg1, arg2, arg3, translateArg2, faction);
        _lastUiFeedback = FormatNoticeEnglish(key, arg1, arg2, arg3);
        _lastUiFeedbackTick = world.Tick;
        _dirty = true;
    }

    internal static string FormatNoticeEnglish(string key, string arg1 = "", string arg2 = "", string arg3 = "")
    {
        string s = key;
        if (arg1.Length > 0) s = s.Replace("{1}", arg1, StringComparison.Ordinal);
        if (arg2.Length > 0) s = s.Replace("{2}", arg2, StringComparison.Ordinal);
        if (arg3.Length > 0) s = s.Replace("{3}", arg3, StringComparison.Ordinal);
        return s;
    }

    internal SpeciesInfo ResolveSpeciesOf(CharacterCold cold)
    {
        var race = cold.Race;
        if (race is null) return new SpeciesInfo("human", "Human", SpeciesKinModel.Lineage, OrganicRomance: true);
        var raceRec = !string.IsNullOrEmpty(race.StringId) ? _data.Db.Find(race.StringId) : null;
        string? baseName = raceRec?.BaseName;
        bool isSilent = VoiceRegistry.IsSilentRace(race, baseName);
        bool singleGender = raceRec?.GetBool("single gender") == true;
        return SpeciesRegistry.Resolve(race.Name, race.StringId, baseName, race.IsRobot, singleGender, isSilent);
    }

    internal KinSex ResolveKinSexOf(CharacterCold cold)
    {
        var race = cold.Race;
        if (race is null) return cold.Appearance?.Female == true ? KinSex.Female : KinSex.Male;
        var raceRec = !string.IsNullOrEmpty(race.StringId) ? _data.Db.Find(race.StringId) : null;
        if (race.IsRobot || raceRec?.GetBool("single gender") == true)
            return KinSex.Neutral;
        return cold.Appearance?.Female == true ? KinSex.Female : KinSex.Male;
    }

    /// <summary>Read-only species lookup for view construction (never mutates hashed state).</summary>
    internal SpeciesInfo PeekSpeciesInfo(World world, ulong lid)
    {
        if (_speciesCache.TryGetValue(lid, out var cached)) return cached;
        var cid = world.LastingIds.Find(new LastingId(lid));
        if (!cid.IsNone && world.Characters.TryResolveNext(cid, out int slot) && world.Characters.Cold(slot) is { } cold)
            return ResolveSpeciesOf(cold);
        return new SpeciesInfo("human", "Human", SpeciesKinModel.Lineage, OrganicRomance: true);
    }

    /// <summary>Read-only sex lookup for view construction (never mutates hashed <c>_knownSex</c>).</summary>
    internal KinSex PeekKinSex(World world, ulong lid)
    {
        if (_knownSex.TryGetValue(lid, out var sex)) return sex;
        var cid = world.LastingIds.Find(new LastingId(lid));
        if (!cid.IsNone && world.Characters.TryResolveNext(cid, out int slot) && world.Characters.Cold(slot) is { } cold)
            return ResolveKinSexOf(cold);
        return KinSex.Neutral;
    }

    internal SpeciesInfo GetSpeciesInfo(World world, ulong lid)
    {
        if (_speciesCache.TryGetValue(lid, out var cached)) return cached;
        var cid = world.LastingIds.Find(new LastingId(lid));
        if (!cid.IsNone && world.Characters.TryResolveNext(cid, out int slot) && world.Characters.Cold(slot) is { } cold)
        {
            var sp = ResolveSpeciesOf(cold);
            _speciesCache[lid] = sp;
            _knownSex[lid] = ResolveKinSexOf(cold);
            return sp;
        }
        return new SpeciesInfo("human", "Human", SpeciesKinModel.Lineage, OrganicRomance: true);
    }

    internal KinSex GetKinSex(World world, ulong lid)
    {
        if (_knownSex.TryGetValue(lid, out var sex)) return sex;
        var cid = world.LastingIds.Find(new LastingId(lid));
        if (!cid.IsNone && world.Characters.TryResolveNext(cid, out int slot) && world.Characters.Cold(slot) is { } cold)
        {
            var resolved = ResolveKinSexOf(cold);
            _knownSex[lid] = resolved;
            return resolved;
        }
        return KinSex.Neutral;
    }

    internal bool IsUniqueCharacter(CharacterCold cold)
    {
        if (string.IsNullOrEmpty(cold.RecordId)) return false;
        var rec = _data.Db.Find(cold.RecordId);
        return rec?.GetBool("unique") == true;
    }

    internal bool IsRomanceLocked(CharacterCold? cold, ulong lid)
    {
        if (cold is not null)
        {
            var rec = !string.IsNullOrEmpty(cold.RecordId) ? _data.Db.Find(cold.RecordId) : null;
            bool unique = rec?.GetBool("unique") == true;
            if (CanonicalKinPresets.IsRomanceLocked(rec?.StringId ?? cold.RecordId, rec?.BaseName ?? rec?.Name ?? cold.Name, unique))
                return true;
        }
        return false;
    }

    internal bool IsRomanceLockedId(World world, ulong lid)
    {
        if (lid == 0) return false;
        var cid = world.LastingIds.Find(new LastingId(lid));
        CharacterCold? cold = !cid.IsNone && world.Characters.TryResolveNext(cid, out int slot) ? world.Characters.Cold(slot) : null;
        return IsRomanceLocked(cold, lid);
    }

    static bool PreferencesCompatible(KinSex sexA, RomancePreference prefA, KinSex sexB, RomancePreference prefB)
    {
        if (prefA == RomancePreference.NotInterested || prefB == RomancePreference.NotInterested) return false;
        if (!LikesSex(prefA, sexB) || !LikesSex(prefB, sexA)) return false;
        return true;

        static bool LikesSex(RomancePreference pref, KinSex targetSex) => pref switch
        {
            RomancePreference.OpenAny => true,
            RomancePreference.Men => targetSex == KinSex.Male,
            RomancePreference.Women => targetSex == KinSex.Female,
            _ => false,
        };
    }

    #region Command Handlers

    void ApplySetKinLink(World world, SetKinLinkCommand cmd)
    {
        if (cmd.ActorId == 0 || cmd.TargetId == 0 || cmd.ActorId == cmd.TargetId) return;
        if (cmd.Action == KinLinkAction.Spouse && (IsRomanceLockedId(world, cmd.ActorId) || IsRomanceLockedId(world, cmd.TargetId)))
        {
            NoteUiFeedback(world, cmd, "Canonical character: romance locked.");
            return;
        }
        var spA = GetSpeciesInfo(world, cmd.ActorId);
        var spB = GetSpeciesInfo(world, cmd.TargetId);
        if (!_kinship.TryApplyLink(cmd.Action, cmd.ActorId, cmd.TargetId, in spA, in spB, world.GameHours, out string err))
        {
            NoteUiFeedback(world, cmd, err);
            Log($"Refused kin link {cmd.Action} ({cmd.ActorId} -> {cmd.TargetId}): {err}");
            return;
        }

        SeedKinBaselineBond(world, cmd.ActorId, cmd.TargetId, cmd.Action == KinLinkAction.Spouse ? 45 : 30, preserveExisting: true);
        string nameA = NameOfLasting(world, cmd.ActorId);
        string nameB = NameOfLasting(world, cmd.TargetId);
        var res = _kinship.Resolve(cmd.ActorId, cmd.TargetId);
        string relLabel = res.LabelForTarget(GetKinSex(world, cmd.TargetId), _kinship.IsDeceased(cmd.TargetId), spB.NatalTerm);
        NoteUiFeedback(world, cmd, "Linked {1} as {2} of {3}.", nameB, relLabel, nameA, translateArg2: true);
        Log($"Linked {nameA} (#{cmd.ActorId}) and {nameB} (#{cmd.TargetId}) via {cmd.Action} -> {relLabel}.");
    }

    void ApplySetBondPreset(World world, SetBondPresetCommand cmd)
    {
        if (cmd.ActorId == 0 || cmd.TargetId == 0 || cmd.ActorId == cmd.TargetId || !Enum.IsDefined(cmd.Preset)) return;
        string nameA = NameOfLasting(world, cmd.ActorId);
        string nameB = NameOfLasting(world, cmd.TargetId);

        var bAB = TryGetOrCreateBond(world, cmd.ActorId, cmd.TargetId);
        var bBA = TryGetOrCreateBond(world, cmd.TargetId, cmd.ActorId);
        if (bAB is null || bBA is null) return;

        (int w, int t, int r, bool rival) = cmd.Preset switch
        {
            BondPresetKind.Friends => (28, 24, 16, false),
            BondPresetKind.CloseFriends => (55, 50, 35, false),
            BondPresetKind.TrustedComrades => (6, 45, 45, false),
            BondPresetKind.FriendlyRivals => (22, 24, 42, true),
            BondPresetKind.BitterRivals => (-32, -18, 40, false),
            BondPresetKind.BitterEnemies => (-60, -55, -40, false),
            _ => (0, 0, 0, false),
        };

        foreach (var b in new[] { bAB, bBA })
        {
            b.Acquainted = true;
            b.Warmth = w;
            b.Trust = t;
            b.Respect = r;
            b.GraceWarmth = 0;
            b.GraceTrust = 0;
            b.GraceRespect = 0;
            b.FriendlyRival = rival;
            b.AvoidUntilHour = 0;
            b.LastInteractionHour = world.GameHours;
            b.LastDecayHour = world.GameHours;

            if (cmd.Preset == BondPresetKind.NeutralAcquaintances)
            {
                b.RemoveMemory(MemoryKind.UnresolvedExchange);
                b.RemoveMemory(MemoryKind.SnappedAtAlly);
            }
            else if (cmd.Preset == BondPresetKind.CloseFriends && b.Memories.Count == 0)
            {
                b.AddMemory(MemoryKind.SharedRoads, world.GameHours, "", strength: 5);
            }
            else if (cmd.Preset is BondPresetKind.TrustedComrades or BondPresetKind.FriendlyRivals && b.Memories.Count == 0)
            {
                b.AddMemory(MemoryKind.FoughtTogether, world.GameHours, "", strength: 5);
            }
            else if (cmd.Preset == BondPresetKind.BitterRivals)
            {
                b.AddMemory(MemoryKind.UnresolvedExchange, world.GameHours, "rivalry", strength: 5);
            }
            else if (cmd.Preset == BondPresetKind.BitterEnemies)
            {
                b.AddMemory(MemoryKind.UnresolvedExchange, world.GameHours, "enmity", strength: 7);
            }
        }

        string presetTitle = cmd.Preset switch
        {
            BondPresetKind.Friends => "Friends",
            BondPresetKind.CloseFriends => "Close Friends",
            BondPresetKind.TrustedComrades => "Trusted Comrades",
            BondPresetKind.FriendlyRivals => "Friendly Rivals",
            BondPresetKind.BitterRivals => "Bitter Rivals",
            BondPresetKind.BitterEnemies => "Bitter Enemies",
            _ => "Neutral Acquaintances (reset)",
        };
        if (cmd.Preset == BondPresetKind.NeutralAcquaintances)
            NoteUiFeedback(world, cmd, "Reset {1} and {2} to neutral acquaintances.", nameA, nameB);
        else
            NoteUiFeedback(world, cmd, "Set {1} and {3} as {2}.", nameA, presetTitle, nameB, translateArg2: true);
        if (cmd.Preset != BondPresetKind.NeutralAcquaintances)
            TriggerPairExchangeIfNearby(world, cmd.ActorId, cmd.TargetId, DialogueTopic.TavernChatter);
        Log($"Set bond preset {cmd.Preset} between {nameA} and {nameB}.");
        _dirty = true;
    }

    void ApplyRemoveKinLink(World world, RemoveKinLinkCommand cmd)
    {
        if (_kinship.RemoveLink(cmd.ActorId, cmd.TargetId))
        {
            string nameA = NameOfLasting(world, cmd.ActorId);
            string nameB = NameOfLasting(world, cmd.TargetId);
            NoteUiFeedback(world, cmd, "Cleared family or mentor tie between {1} and {2}.", nameA, nameB);
            Log($"Removed kin link between #{cmd.ActorId} and #{cmd.TargetId}.");
        }
        else if (_kinship.Resolve(cmd.ActorId, cmd.TargetId).Any)
        {
            NoteUiFeedback(world, cmd, "Extended or in-law ties are derived automatically; remove the direct parent or marriage tie instead.");
        }
    }

    void ApplySetRomanceMode(World world, SetRomanceModeCommand cmd)
    {
        if (!Enum.IsDefined(cmd.Mode)) return;
        _worldRomanceMode = cmd.Mode;
        _romanceModeInitialized = true;
        NoteUiFeedback(world, cmd, "Romance mode set to {2}.", "", RomanceModeLabel(cmd.Mode), translateArg2: true);
        Log($"World romance mode set to {cmd.Mode}.");
    }

    void ApplySetRomancePreference(World world, SetRomancePreferenceCommand cmd)
    {
        if (cmd.LastingId == 0 || !Enum.IsDefined(cmd.Preference)) return;
        if (IsRomanceLockedId(world, cmd.LastingId))
        {
            NoteUiFeedback(world, cmd, "Canonical character: romance locked.");
            return;
        }
        _kinship.SetPreference(cmd.LastingId, cmd.Preference);
        NoteUiFeedback(world, cmd, "Updated romance preference for {1}.", NameOfLasting(world, cmd.LastingId));
        _dirty = true;
    }

    void ApplyRomanceAction(World world, RomanceActionCommand cmd)
    {
        if (cmd.ActorId == 0 || cmd.TargetId == 0 || cmd.ActorId == cmd.TargetId) return;
        string nameA = NameOfLasting(world, cmd.ActorId);
        string nameB = NameOfLasting(world, cmd.TargetId);
        var spA = GetSpeciesInfo(world, cmd.ActorId);
        var spB = GetSpeciesInfo(world, cmd.TargetId);

        if (cmd.Action == RomanceCommandKind.CoolOff)
        {
            _kinship.SetRomanceStage(cmd.ActorId, cmd.TargetId, RomanceStage.None, world.GameHours, out _);
            NoteUiFeedback(world, cmd, "{1} and {2} stepped back to platonic comrades.", nameA, nameB);
            Log($"Cooled off romance between {nameA} and {nameB}.");
            return;
        }

        if (cmd.Action == RomanceCommandKind.BreakApart)
        {
            var curStage = _kinship.GetRomanceStage(cmd.ActorId, cmd.TargetId);
            if (curStage is RomanceStage.None or RomanceStage.ExAmicable or RomanceStage.ExBitter)
            {
                _kinship.SetRomanceStage(cmd.ActorId, cmd.TargetId, RomanceStage.None, world.GameHours, out _);
                _dirty = true;
                return;
            }
            _profiles.TryGetValue(cmd.ActorId, out var pA);
            _profiles.TryGetValue(cmd.TargetId, out var pB);
            bool bitter = (pA?.HasTrait(TraitCatalog.GrudgeHolder) ?? false)
                || (pB?.HasTrait(TraitCatalog.GrudgeHolder) ?? false)
                || ((pA?.Pride ?? 0) >= 45 && (pB?.Pride ?? 0) >= 45)
                || (GetBond(cmd.ActorId, cmd.TargetId)?.EffectiveWarmth ?? 0) < 0
                || (GetBond(cmd.TargetId, cmd.ActorId)?.EffectiveWarmth ?? 0) < 0;
            if ((pA?.HasTrait(TraitCatalog.Forgiving) ?? false) && (pB?.HasTrait(TraitCatalog.Forgiving) ?? false))
                bitter = false;

            var exStage = bitter ? RomanceStage.ExBitter : RomanceStage.ExAmicable;
            _kinship.SetRomanceStage(cmd.ActorId, cmd.TargetId, exStage, world.GameHours, out _);
            if (TryGetOrCreateBond(world, cmd.ActorId, cmd.TargetId) is { } b1)
            {
                b1.GraceWarmth = 0;
                b1.AvoidUntilHour = world.GameHours + (bitter ? 24.0 : 8.0);
                if (bitter)
                {
                    b1.ApplySignal(SignalClass.Costly, -12, -8, -4, world.GameHours);
                    b1.AddMemory(MemoryKind.UnresolvedExchange, world.GameHours, "breakup", strength: 6);
                }
            }
            if (TryGetOrCreateBond(world, cmd.TargetId, cmd.ActorId) is { } b2)
            {
                b2.GraceWarmth = 0;
                b2.AvoidUntilHour = world.GameHours + (bitter ? 24.0 : 8.0);
                if (bitter)
                {
                    b2.ApplySignal(SignalClass.Costly, -12, -8, -4, world.GameHours);
                    b2.AddMemory(MemoryKind.UnresolvedExchange, world.GameHours, "breakup", strength: 6);
                }
            }
            NoteUiFeedback(world, cmd, bitter
                ? "{1} and {2} broke apart bitterly."
                : "{1} and {2} parted ways amicably.", nameA, nameB);
            Log($"Broke apart {nameA} and {nameB} -> {exStage}.");
            return;
        }

        if (_worldRomanceMode == RomanceMode.Off)
        {
            NoteUiFeedback(world, cmd, "Turn Romance on in Mod Settings (or the Romance header menu) first.");
            return;
        }
        if (IsRomanceLockedId(world, cmd.ActorId) || IsRomanceLockedId(world, cmd.TargetId))
        {
            NoteUiFeedback(world, cmd, "Canonical character: romance locked.");
            return;
        }
        if (!SpeciesInfo.CanRomance(in spA, in spB, organic: false))
        {
            NoteUiFeedback(world, cmd, "Robotic characters cannot enter romance (use sworn kin, adoption, or mentorship).");
            return;
        }
        if (_kinship.BlocksRomance(cmd.ActorId, cmd.TargetId))
        {
            NoteUiFeedback(world, cmd, "Romance is blocked between family members, clutchmates, sworn siblings, and mentors.");
            return;
        }

        var sexA = GetKinSex(world, cmd.ActorId);
        var sexB = GetKinSex(world, cmd.TargetId);
        var prefA = _kinship.GetPreference(cmd.ActorId);
        var prefB = _kinship.GetPreference(cmd.TargetId);
        if (!PreferencesCompatible(sexA, prefA, sexB, prefB))
        {
            NoteUiFeedback(world, cmd, "{1} and {2} do not match each other's romance preferences.", nameA, nameB);
            return;
        }

        if (cmd.Action == RomanceCommandKind.NudgeTogether)
        {
            var bAB = TryGetOrCreateBond(world, cmd.ActorId, cmd.TargetId);
            var bBA = TryGetOrCreateBond(world, cmd.TargetId, cmd.ActorId);
            int wAB = bAB?.EffectiveWarmth ?? 0;
            int wBA = bBA?.EffectiveWarmth ?? 0;
            int tAB = bAB?.EffectiveTrust ?? 0;
            int tBA = bBA?.EffectiveTrust ?? 0;

            // Hostile pairs flatly reject a romantic nudge in character instead of being mind-controlled.
            if (wAB <= -20 || wBA <= -20 || tAB <= -20 || tBA <= -20)
            {
                NoteUiFeedback(world, cmd, "{1} and {2} flatly rejected the nudge - build trust between them first.", nameA, nameB);
                TriggerPairExchangeIfNearby(world, cmd.ActorId, cmd.TargetId, DialogueTopic.TavernChatter);
                return;
            }

            if (!_kinship.NudgePair(cmd.ActorId, cmd.TargetId, world.GameHours, 48.0, out string nudgeErr))
            {
                NoteUiFeedback(world, cmd, nudgeErr);
                return;
            }

            bAB?.ApplySignal(SignalClass.Cheap, 4, 2, 0, world.GameHours, graceWarmth: 8, graceTrust: 4);
            bBA?.ApplySignal(SignalClass.Cheap, 4, 2, 0, world.GameHours, graceWarmth: 8, graceTrust: 4);

            var cur = _kinship.GetRomanceStage(cmd.ActorId, cmd.TargetId);
            if (cur == RomanceStage.None && (wAB + 8) >= 12 && (wBA + 8) >= 12
                && _kinship.GetActivePartnerOrSpouse(cmd.ActorId) == 0
                && _kinship.GetActivePartnerOrSpouse(cmd.TargetId) == 0)
            {
                _kinship.SetRomanceStage(cmd.ActorId, cmd.TargetId, RomanceStage.Courting, world.GameHours, out _);
                NoteUiFeedback(world, cmd, "A spark caught between {1} and {2} (now courting).", nameA, nameB);
            }
            else if (cur == RomanceStage.Courting && wAB >= 35 && wBA >= 35 && tAB >= 25 && tBA >= 25
                && _kinship.GetActivePartnerOrSpouse(cmd.ActorId) == 0
                && _kinship.GetActivePartnerOrSpouse(cmd.TargetId) == 0)
            {
                _kinship.SetRomanceStage(cmd.ActorId, cmd.TargetId, RomanceStage.Partners, world.GameHours, out _);
                NoteUiFeedback(world, cmd, "{1} and {2} committed as partners.", nameA, nameB);
            }
            else
            {
                NoteUiFeedback(world, cmd, "Nudged {1} and {2} closer - they will seek each other out as warmth grows.", nameA, nameB);
            }

            TriggerPairExchangeIfNearby(world, cmd.ActorId, cmd.TargetId, DialogueTopic.TavernChatter);
            _dirty = true;
            return;
        }

        if (cmd.Action is RomanceCommandKind.SetExAmicable or RomanceCommandKind.SetExBitter)
        {
            bool makeBitter = cmd.Action == RomanceCommandKind.SetExBitter;
            var exTargetStage = makeBitter ? RomanceStage.ExBitter : RomanceStage.ExAmicable;
            if (!_kinship.SetRomanceStage(cmd.ActorId, cmd.TargetId, exTargetStage, world.GameHours, out string exErr))
            {
                NoteUiFeedback(world, cmd, exErr);
                return;
            }
            foreach (var b in new[] { TryGetOrCreateBond(world, cmd.ActorId, cmd.TargetId), TryGetOrCreateBond(world, cmd.TargetId, cmd.ActorId) })
            {
                if (b is null) continue;
                b.Acquainted = true;
                b.GraceWarmth = 0;
                b.GraceTrust = 0;
                b.GraceRespect = 0;
                b.FriendlyRival = false;
                b.AvoidUntilHour = 0;
                if (makeBitter)
                {
                    if (b.Warmth > -28) b.Warmth = -32;
                    if (b.Trust > -22) b.Trust = -28;
                    if (b.Respect > -8) b.Respect = -10;
                    b.AddMemory(MemoryKind.UnresolvedExchange, world.GameHours, "breakup", strength: 6);
                }
                else
                {
                    if (b.Warmth < 12) b.Warmth = 18;
                    if (b.Trust < 15) b.Trust = 22;
                    if (b.Respect < 12) b.Respect = 18;
                    b.RemoveMemory(MemoryKind.UnresolvedExchange);
                    if (b.Memories.Count == 0)
                        b.AddMemory(MemoryKind.SharedRoads, world.GameHours, "", strength: 4);
                }
            }
            NoteUiFeedback(world, cmd, makeBitter
                ? "Set {1} and {2} as bitter exes."
                : "Set {1} and {2} as amicable exes.", nameA, nameB);
            TriggerPairExchangeIfNearby(world, cmd.ActorId, cmd.TargetId, DialogueTopic.TavernChatter);
            Log($"Set {nameA} and {nameB} -> {exTargetStage}.");
            return;
        }

        RomanceStage targetStage = cmd.Action switch
        {
            RomanceCommandKind.SetCourting => RomanceStage.Courting,
            RomanceCommandKind.SetPartners => RomanceStage.Partners,
            RomanceCommandKind.SetSpouses => RomanceStage.Spouses,
            _ => RomanceStage.Courting,
        };
        if (!_kinship.SetRomanceStage(cmd.ActorId, cmd.TargetId, targetStage, world.GameHours, out string stageErr))
        {
            NoteUiFeedback(world, cmd, stageErr);
            return;
        }
        SeedKinBaselineBond(world, cmd.ActorId, cmd.TargetId, targetStage == RomanceStage.Courting ? 25 : 45);
        NoteUiFeedback(world, cmd, "Set {1} and {3} to {2}.", nameA, RomanceStageLabel(targetStage), nameB, translateArg2: true);
        _dirty = true;
    }

    void TriggerPairExchangeIfNearby(World world, ulong actorLid, ulong targetLid, DialogueTopic topic)
    {
        // Defer spoken reaction into SlowWorld so IPausedCommand execution between ticks stays pure state mutation.
        if (_deferredPairExchanges.Count < 8)
            _deferredPairExchanges.Add((actorLid, targetLid, topic));
    }

    void ExecutePairExchangeIfNearby(World world, ulong actorLid, ulong targetLid, DialogueTopic topic)
    {
        var cidA = world.LastingIds.Find(new LastingId(actorLid));
        var cidB = world.LastingIds.Find(new LastingId(targetLid));
        if (cidA.IsNone || cidB.IsNone) return;
        var table = world.Characters;
        if (!table.TryResolveNext(cidA, out int slotA) || !table.TryResolveNext(cidB, out int slotB)) return;
        if (!table.Next[slotA].Alive || !table.Next[slotB].Alive) return;
        if (table.Cold(slotA) is not { } coldA) return;
        if (Vector3.DistanceSquared(table.Next[slotA].Position, table.Next[slotB].Position) <= 160f * 160f)
            StartGroupExchange(world, cidA, slotA, coldA, topic, force: true, primaryListener: cidB);
    }

    void SeedKinBaselineBond(World world, ulong a, ulong b, int minWarmth, bool preserveExisting = false)
    {
        foreach (var bond in new[] { TryGetOrCreateBond(world, a, b), TryGetOrCreateBond(world, b, a) })
        {
            if (bond is null) continue;
            bool hasExistingOpinion = bond.Warmth != 0 || bond.Trust != 0 || bond.Respect != 0
                || bond.GraceWarmth != 0 || bond.GraceTrust != 0 || bond.GraceRespect != 0
                || bond.FriendlyRival || bond.Memories.Count > 0;
            bond.Acquainted = true;
            if (preserveExisting && hasExistingOpinion) continue;
            if (bond.Warmth < minWarmth) bond.Warmth = minWarmth;
            if (bond.Trust < minWarmth) bond.Trust = minWarmth;
            if (bond.Respect < minWarmth / 2) bond.Respect = minWarmth / 2;
        }
        _dirty = true;
    }

    string NameOfLasting(World world, ulong lid)
    {
        var cid = world.LastingIds.Find(new LastingId(lid));
        if (!cid.IsNone && world.Characters.TryResolveNext(cid, out int slot) && world.Characters.Cold(slot) is { Name.Length: > 0 } c)
            return c.Name;
        return _knownNames.TryGetValue(lid, out var kn) && kn.Length > 0 ? kn : $"#{lid}";
    }

    public static string RomanceModeLabel(RomanceMode m) => m switch
    {
        RomanceMode.PlayerNudgedOnly => "Player-nudged only",
        RomanceMode.OrganicAndNudged => "Organic & nudged",
        _ => "Off",
    };

    public static string RomancePrefLabel(RomancePreference p) => p switch
    {
        RomancePreference.Men => "Men",
        RomancePreference.Women => "Women",
        RomancePreference.NotInterested => "Not interested",
        _ => "Open (any)",
    };

    public static string RomanceStageLabel(RomanceStage s) => s switch
    {
        RomanceStage.Courting => "Courting",
        RomanceStage.Partners => "Partners",
        RomanceStage.Spouses => "Spouses",
        RomanceStage.ExAmicable => "Ex-partner (amicable)",
        RomanceStage.ExBitter => "Ex-partner (bitter)",
        _ => "None",
    };

    #endregion

    #region Dialogue Context Enrichment (Leader, Kinship, Romance, Overprotective, Vendettas)

    internal DialogueContext EnrichSocialContext(
        World world,
        ulong speakerLid,
        CharacterCold speakerCold,
        PersonalityProfile speakerProf,
        ulong listenerLid,
        CharacterCold? listenerCold,
        PersonalityProfile? listenerProf,
        DialogueTopic topic,
        int enemyFaction,
        in DialogueContext baseCtx)
    {
        RankTier spkTier = EffectiveRankTier(world, speakerCold, speakerProf);
        RankTier lstTier = listenerCold is not null
            ? EffectiveRankTier(world, listenerCold, listenerProf)
            : RankTier.Member;

        bool sameFac = listenerCold is null || speakerCold.Faction == listenerCold.Faction;
        bool bothLeaders = sameFac && spkTier == RankTier.Leader && lstTier == RankTier.Leader;
        bool spkIsLeader = spkTier == RankTier.Leader && sameFac;
        bool lstIsLeader = listenerCold is not null && lstTier == RankTier.Leader && sameFac;
        KinSex listenerSex = listenerCold is not null
            ? ResolveKinSexOf(listenerCold)
            : (listenerLid != 0 ? GetKinSex(world, listenerLid) : KinSex.Neutral);

        KinDialogueSlot kinSlot = KinDialogueSlot.None;
        bool kinAdoptive = false;
        RomanceStage romance = RomanceStage.None;
        bool overprotective = false;
        string subjectName = baseCtx.SubjectName;

        if (speakerLid != 0 && listenerLid != 0 && speakerLid != listenerLid)
        {
            var kinRes = _kinship.Resolve(speakerLid, listenerLid);
            kinSlot = kinRes.DialogueSlot;
            kinAdoptive = kinRes.IsAdoptive;

            if (_worldRomanceMode != RomanceMode.Off || _kinship.AreSpouses(speakerLid, listenerLid))
                romance = _kinship.GetRomanceStage(speakerLid, listenerLid);

            // Overprotective parent / older sibling / clutchmate / mentor noticing listener courting their kin!
            if (_worldRomanceMode != RomanceMode.Off
                && kinSlot == KinDialogueSlot.None
                && romance == RomanceStage.None
                && _kinship.GetCourtingTarget(listenerLid) is ulong courtedLid and not 0
                && courtedLid != speakerLid)
            {
                var relToCourted = _kinship.Resolve(courtedLid, speakerLid);
                if (relToCourted.Kind is KinRelationKind.Parent or KinRelationKind.StepParent
                    or KinRelationKind.Sibling or KinRelationKind.HalfSibling or KinRelationKind.Clutchmate
                    or KinRelationKind.AuntUncle or KinRelationKind.Grandparent
                    or KinRelationKind.SwornSibling or KinRelationKind.Mentor)
                {
                    overprotective = true;
                    if (string.IsNullOrEmpty(subjectName))
                        subjectName = NameOfLasting(world, courtedLid);
                }
            }
        }

        // Personal blood vendetta against the active/recent enemy faction.
        bool hasVendetta = false;
        if (enemyFaction >= 0 && topic is DialogueTopic.CombatTaunt or DialogueTopic.AfterBattle)
        {
            hasVendetta = _kinship.FindActiveVendettaAgainst(speakerLid, enemyFaction) is not null;
        }

        SocialStanding standing = SocialStanding.None;
        if (speakerLid != 0 && listenerLid != 0 && speakerLid != listenerLid)
        {
            standing = GetBond(speakerLid, listenerLid)?.ResolveStanding(speakerProf, listenerProf) ?? SocialStanding.None;
        }

        string rememberedKinName = "";
        bool rememberedKinFemale = false;
        ulong fallenKinLid = speakerLid != 0 ? _kinship.FirstDeceasedKinOrSpouse(speakerLid) : 0;
        if (fallenKinLid != 0)
        {
            string candName = NameOfLasting(world, fallenKinLid);
            if (!candName.StartsWith('#'))
            {
                rememberedKinName = candName;
                rememberedKinFemale = GetKinSex(world, fallenKinLid) == KinSex.Female;
            }
        }

        return baseCtx with
        {
            SpeakerIsLeader = spkIsLeader,
            ListenerIsLeader = lstIsLeader,
            Kin = kinSlot,
            KinAdoptive = kinAdoptive,
            Romance = romance,
            Standing = standing,
            HasVendetta = hasVendetta,
            OverprotectiveKin = overprotective,
            SubjectName = subjectName,
            RememberedKinName = rememberedKinName,
            RememberedKinIsFemale = rememberedKinFemale,
            LookupFemaleByName = IsKnownFemaleName,
            ListenerSex = listenerSex,
        };
    }

    bool IsKnownFemaleName(string name)
    {
        if (string.IsNullOrEmpty(name)) return false;
        foreach (var (lid, kn) in _knownNames)
        {
            if (string.Equals(kn, name, StringComparison.OrdinalIgnoreCase))
                return _knownSex.TryGetValue(lid, out var sex) && sex == KinSex.Female;
        }
        return false;
    }

    /// <summary>
    /// Records <see cref="MemoryKind.PartedWays"/> among remaining squadmates or companions who knew a living character
    /// that just left the player's faction or moved on from town.
    /// </summary>
    internal void RecordPersonDeparted(World world, ulong departedLid, string departedName, IReadOnlySet<ulong>? scopeLids = null, int departedFaction = -1)
    {
        if (departedLid == 0 || string.IsNullOrWhiteSpace(departedName) || _kinship.IsDeceased(departedLid)) return;
        _knownNames[departedLid] = departedName;

        var table = world.Characters;
        var stayersWhoKnew = new List<ulong>();
        var allStayers = new List<ulong>();

        for (int i = 0; i < table.Next.Length; i++)
        {
            if (!table.Next[i].Alive || table.Cold(i) is not { Medical: { Dead: false } } cold || SquadRegistry.IsAnimal(cold))
                continue;
            ulong lid = world.LastingIds.GetOrGive(table.IdOf(i)).Value;
            if (lid == 0 || lid == departedLid) continue;

            if (scopeLids is not null)
            {
                if (!scopeLids.Contains(lid)) continue;
            }
            else if (departedFaction >= 0)
            {
                if (cold.Faction != departedFaction) continue;
            }
            else if (!cold.IsPlayer && !IsPlayed(world, cold.Faction))
            {
                continue;
            }

            allStayers.Add(lid);
            bool knew = (GetBond(lid, departedLid) is { } b1 && (b1.Acquainted || b1.Memories.Count > 0 || b1.Warmth != 0 || b1.Trust != 0 || b1.Respect != 0))
                || (GetBond(departedLid, lid) is { } b2 && (b2.Acquainted || b2.Memories.Count > 0 || b2.Warmth != 0 || b2.Trust != 0 || b2.Respect != 0))
                || _kinship.Resolve(lid, departedLid).Any
                || _kinship.GetRomanceStage(lid, departedLid) != RomanceStage.None;
            if (knew)
                stayersWhoKnew.Add(lid);
        }

        if (stayersWhoKnew.Count == 0) return;
        stayersWhoKnew.Sort();
        allStayers.Sort();

        if (stayersWhoKnew.Count >= 2)
        {
            for (int i = 0; i < stayersWhoKnew.Count - 1; i++)
            {
                for (int j = i + 1; j < stayersWhoKnew.Count; j++)
                {
                    TryGetOrCreateBond(world, stayersWhoKnew[i], stayersWhoKnew[j])?.AddMemory(MemoryKind.PartedWays, world.GameHours, departedName, strength: 5);
                    TryGetOrCreateBond(world, stayersWhoKnew[j], stayersWhoKnew[i])?.AddMemory(MemoryKind.PartedWays, world.GameHours, departedName, strength: 5);
                }
            }
        }
        else if (allStayers.Count >= 2)
        {
            ulong loneFriend = stayersWhoKnew[0];
            int paired = 0;
            for (int i = 0; i < allStayers.Count && paired < 3; i++)
            {
                ulong other = allStayers[i];
                if (other == loneFriend) continue;
                var bForward = TryGetOrCreateBond(world, loneFriend, other);
                var bBack = TryGetOrCreateBond(world, other, loneFriend);
                if (bForward is not null)
                {
                    bForward.AddMemory(MemoryKind.PartedWays, world.GameHours, departedName, strength: 5);
                    bBack?.AddMemory(MemoryKind.PartedWays, world.GameHours, departedName, strength: 5);
                    paired++;
                }
            }
        }
        _dirty = true;
    }

    #endregion

    #region Canonical Presets, Procedural Squad Kin, Romance Arcs, and Vendettas

    void StepKinshipAndSocialArcs(World world)
    {
        ApplyCanonicalKinIfLoaded(world);
        RollProceduralSquadKin(world);
        StepOrganicRomanceAndMentors(world);
    }

    void ApplyCanonicalKinIfLoaded(World world)
    {
        var table = world.Characters;
        // Cache species, sex, unique flags, and romance locks on loaded named characters, and match canonical kin presets.
        Dictionary<string, ulong>? loadedUniquesByRecord = null;
        Dictionary<string, ulong>? loadedUniquesByName = null;

        for (int i = 0; i < table.Next.Length; i++)
        {
            if (!table.Next[i].Alive || table.Cold(i) is not { } cold || SquadRegistry.IsAnimal(cold)) continue;
            bool isPlayerSide = cold.IsPlayer || IsPlayed(world, cold.Faction);
            if (!isPlayerSide && !IsNamedIndividual(cold)) continue;

            var cid = table.IdOf(i);
            ulong lid = world.LastingIds.GetOrGive(cid).Value;
            _speciesCache[lid] = ResolveSpeciesOf(cold);
            _knownSex[lid] = ResolveKinSexOf(cold);
            if (!string.IsNullOrWhiteSpace(cold.Name))
                _knownNames[lid] = cold.Name;

            var rec = !string.IsNullOrEmpty(cold.RecordId) ? _data.Db.Find(cold.RecordId) : null;
            bool unique = rec?.GetBool("unique") == true;
            _uniqueCache[lid] = unique;
            if (!unique) continue;

            if (CanonicalKinPresets.IsRomanceLocked(rec?.StringId ?? cold.RecordId, rec?.BaseName ?? cold.Name, true)
                && _kinship.GetPreference(lid) == RomancePreference.OpenAny)
            {
                _kinship.SetPreference(lid, RomancePreference.NotInterested);
            }

            if (CanonicalKinPresets.Count > 0)
            {
                loadedUniquesByRecord ??= new Dictionary<string, ulong>(StringComparer.OrdinalIgnoreCase);
                loadedUniquesByName ??= new Dictionary<string, ulong>(StringComparer.OrdinalIgnoreCase);
                if (!string.IsNullOrEmpty(cold.RecordId)) loadedUniquesByRecord[cold.RecordId] = lid;
                string baseNm = rec?.BaseName ?? cold.Name;
                if (!string.IsNullOrEmpty(baseNm)) loadedUniquesByName[baseNm] = lid;
            }
        }

        if (loadedUniquesByRecord is null || CanonicalKinPresets.Count == 0) return;

        var links = CanonicalKinPresets.Links;
        for (int i = 0; i < links.Count; i++)
        {
            var entry = links[i];
            ulong actorLid = (entry.ActorRecordId.Length > 0 && loadedUniquesByRecord.TryGetValue(entry.ActorRecordId, out ulong a1)) ? a1
                : (entry.ActorName.Length > 0 && loadedUniquesByName!.TryGetValue(entry.ActorName, out ulong a2)) ? a2 : 0;
            ulong targetLid = (entry.TargetRecordId.Length > 0 && loadedUniquesByRecord.TryGetValue(entry.TargetRecordId, out ulong t1)) ? t1
                : (entry.TargetName.Length > 0 && loadedUniquesByName!.TryGetValue(entry.TargetName, out ulong t2)) ? t2 : 0;
            if (actorLid == 0 || targetLid == 0 || actorLid == targetLid) continue;
            if (_kinship.Resolve(actorLid, targetLid).Any) continue;

            var spA = GetSpeciesInfo(world, actorLid);
            var spB = GetSpeciesInfo(world, targetLid);
            if (_kinship.TryApplyLink(entry.Relation, actorLid, targetLid, in spA, in spB, world.GameHours, out _))
            {
                SeedKinBaselineBond(world, actorLid, targetLid, 40);
                Log($"Applied canonical kin preset: {NameOfLasting(world, actorLid)} -> {entry.Relation} -> {NameOfLasting(world, targetLid)}.");
            }
        }
    }

    /// <summary>
    /// Deterministically rolls occasional family, clutchmate, or marriage ties within newly encountered non-player squads
    /// containing 2 or more named non-unique characters (bar recruits, drifters, mercenaries, traders). Never touches
    /// unique characters or player-controlled squads.
    /// </summary>
    void RollProceduralSquadKin(World world)
    {
        var table = world.Characters;
        Dictionary<int, List<(ulong Lid, CharacterId Cid, int Slot, CharacterCold Cold, SpeciesInfo Species, KinSex Sex)>>? bySquad = null;

        for (int i = 0; i < table.Next.Length; i++)
        {
            if (!table.Next[i].Alive || table.Cold(i) is not { SquadId: >= 0 } cold || SquadRegistry.IsAnimal(cold)) continue;
            if (cold.IsPlayer || IsPlayed(world, cold.Faction)) continue;
            if (string.IsNullOrEmpty(cold.RecordId) || string.IsNullOrWhiteSpace(cold.Name)) continue;

            var rec = _data.Db.Find(cold.RecordId);
            if (rec is null || rec.GetBool("unique") || !rec.GetBool("named")) continue;
            if (cold.Name.Contains("/GENNAME/", StringComparison.Ordinal)) continue;

            var sp = ResolveSpeciesOf(cold);
            if (!sp.AllowsKin || sp.Model == SpeciesKinModel.Synthetic) continue;

            ulong lid = world.LastingIds.GetOrGive(table.IdOf(i)).Value;
            (bySquad ??= []).TryGetValue(cold.SquadId, out var list);
            if (list is null) bySquad[cold.SquadId] = list = [];
            list.Add((lid, table.IdOf(i), i, cold, sp, ResolveKinSexOf(cold)));
        }

        if (bySquad is null) return;

        foreach (var (squadId, members) in bySquad)
        {
            if (members.Count < 2) continue;
            members.Sort(static (a, b) => a.Lid.CompareTo(b.Lid));
            string groupKey = $"sq:{members[0].Cold.Faction}:{squadId}:{members[0].Lid}";
            if (!_kinship.TryMarkGroupRolled(groupKey)) continue;

            RollGroupKinCluster(world, members, groupKey, chancePercent: 28, out _);
        }
    }

    internal bool RollGroupKinCluster(
        World world,
        List<(ulong Lid, CharacterId Cid, int Slot, CharacterCold Cold, SpeciesInfo Species, KinSex Sex)> members,
        string groupKey,
        int chancePercent,
        out string summaryNote)
    {
        summaryNote = "";
        if (members.Count < 2) return false;

        ulong seedHash = Rng.Hash(world.Seed, members[0].Lid, RollPurpose, Rng.StableHash(groupKey) ^ 0x4B494E434C5553UL);
        if ((int)(seedHash % 100UL) >= chancePercent) return false;

        // Pick a primary compatible pair inside this arriving/spawned group (skipping anyone who already holds kin links).
        for (int attempt = 0; attempt < members.Count - 1; attempt++)
        {
            var a = members[attempt];
            if (_kinship.HasAnyKinOrPartnerLink(a.Lid)) continue;

            for (int j = attempt + 1; j < members.Count; j++)
            {
                var b = members[j];
                if (_kinship.HasAnyKinOrPartnerLink(b.Lid)) continue;

                ulong pairRoll = Rng.Hash(seedHash, a.Lid, RollPurpose, b.Lid);
                int pick = (int)(pairRoll % 100UL);

                // 1. Same clutch species (such as Hivers): Clutchmates!
                if (SpeciesInfo.CanShareClutch(in a.Species, in b.Species))
                {
                    if (_kinship.TryApplyLink(KinLinkAction.Clutchmate, a.Lid, b.Lid, in a.Species, in b.Species, world.GameHours, out _))
                    {
                        EnsureProfile(world, a.Lid, a.Cold);
                        EnsureProfile(world, b.Lid, b.Cold);
                        SeedKinBaselineBond(world, a.Lid, b.Lid, 35);
                        summaryNote = $"{a.Cold.Name} and {b.Cold.Name} (clutchmates)";
                        Log($"Procedural kin ({groupKey}): {summaryNote}.");
                        return true;
                    }
                }

                // 2. Same lineage species (Humans, Shek, or modded two-sex races): Siblings, Cousins, Spouses, or 2-gen Parent/Child.
                if (SpeciesInfo.CanShareBloodLineage(in a.Species, in b.Species))
                {
                    bool allowSpouseRoll = _worldRomanceMode != RomanceMode.Off && a.Sex != KinSex.Neutral && b.Sex != KinSex.Neutral && a.Sex != b.Sex;
                    KinLinkAction action;
                    bool shareSurname = false;
                    if (pick < 48)
                    {
                        action = KinLinkAction.BloodSibling;
                        shareSurname = true;
                    }
                    else if (pick < 72)
                    {
                        action = KinLinkAction.BloodCousin;
                    }
                    else if (pick < 87 && allowSpouseRoll)
                    {
                        action = KinLinkAction.Spouse;
                        shareSurname = true;
                    }
                    else
                    {
                        action = KinLinkAction.BloodParentOfTarget;
                        shareSurname = true;
                    }

                    if (_kinship.TryApplyLink(action, a.Lid, b.Lid, in a.Species, in b.Species, world.GameHours, out _))
                    {
                        EnsureProfile(world, a.Lid, a.Cold);
                        EnsureProfile(world, b.Lid, b.Cold);
                        SeedKinBaselineBond(world, a.Lid, b.Lid, action == KinLinkAction.Spouse ? 45 : 35);
                        if (shareSurname)
                            TryUnifyGeneratedSurname(world, a.Cold, b.Cold, b.Lid);

                        // Optional 3rd sibling in larger groups (~25% when siblings rolled).
                        if (action == KinLinkAction.BloodSibling && members.Count >= 3 && ((pairRoll >> 16) % 100UL) < 25UL)
                        {
                            for (int k = j + 1; k < members.Count; k++)
                            {
                                var c = members[k];
                                if (!_kinship.HasAnyKinOrPartnerLink(c.Lid)
                                    && SpeciesInfo.CanShareBloodLineage(in a.Species, in c.Species)
                                    && _kinship.TryApplyLink(KinLinkAction.BloodSibling, a.Lid, c.Lid, in a.Species, in c.Species, world.GameHours, out _))
                                {
                                    EnsureProfile(world, c.Lid, c.Cold);
                                    SeedKinBaselineBond(world, a.Lid, c.Lid, 35);
                                    SeedKinBaselineBond(world, b.Lid, c.Lid, 35);
                                    TryUnifyGeneratedSurname(world, a.Cold, c.Cold, c.Lid);
                                    break;
                                }
                            }
                        }

                        var res = _kinship.Resolve(a.Lid, b.Lid);
                        string relWord = action switch
                        {
                            KinLinkAction.BloodSibling => "siblings",
                            KinLinkAction.BloodCousin => "cousins",
                            KinLinkAction.Spouse => "married",
                            _ => $"parent and {res.LabelForTarget(b.Sex).ToLowerInvariant()}",
                        };
                        summaryNote = $"{a.Cold.Name} and {b.Cold.Name} ({relWord})";
                        Log($"Procedural kin ({groupKey}): {summaryNote}.");
                        return true;
                    }
                }

                // 3. Cross-species companions: occasional Adoptive Siblings or Sworn Siblings (~30% of qualifying rolls).
                if (pick < 30 && a.Species.Model != SpeciesKinModel.Synthetic && b.Species.Model != SpeciesKinModel.Synthetic)
                {
                    var crossAct = (pick % 2 == 0) ? KinLinkAction.SwornSibling : KinLinkAction.AdoptiveSibling;
                    if (_kinship.TryApplyLink(crossAct, a.Lid, b.Lid, in a.Species, in b.Species, world.GameHours, out _))
                    {
                        EnsureProfile(world, a.Lid, a.Cold);
                        EnsureProfile(world, b.Lid, b.Cold);
                        SeedKinBaselineBond(world, a.Lid, b.Lid, 32);
                        string relWord = crossAct == KinLinkAction.SwornSibling ? "sworn siblings" : "adoptive siblings";
                        summaryNote = $"{a.Cold.Name} and {b.Cold.Name} ({relWord})";
                        Log($"Procedural kin ({groupKey}): {summaryNote}.");
                        return true;
                    }
                }
            }
        }
        return false;
    }

    /// <summary>
    /// When Dynamic Names is active and a newly spawned family pair lives in a surname-using culture (two-word "Given Surname"
    /// without titles), shares the first relative's surname onto the second relative while avoiding exact name collisions.
    /// </summary>
    void TryUnifyGeneratedSurname(World world, CharacterCold primary, CharacterCold relative, ulong relativeLid)
    {
        if (NetPlay.SeatCount(world) > 1) return; // Cold spawn packets are already transmitted to connected clients.
        EnsureDynamicNamesProbe(world);
        if (_dnSystem is null) return;

        if (!TrySplitGivenAndSurname(primary.Name, out _, out string familySurname)) return;
        if (!TrySplitGivenAndSurname(relative.Name, out string relGiven, out string oldSurname)) return;
        if (string.Equals(familySurname, oldSurname, StringComparison.OrdinalIgnoreCase)) return;

        string candidate = $"{relGiven} {familySurname}";
        if (string.Equals(candidate, primary.Name, StringComparison.OrdinalIgnoreCase)) return;

        // Check only deterministic world state (never branch hashed _knownNames on external unpersisted _dnUsedNames).
        var table = world.Characters;
        for (int i = 0; i < table.Next.Length; i++)
            if (table.Cold(i) is { } c && string.Equals(c.Name, candidate, StringComparison.OrdinalIgnoreCase))
                return;

        relative.Name = candidate;
        _knownNames[relativeLid] = candidate;
        _dnUsedNames?.Add(candidate);
    }

    static bool TrySplitGivenAndSurname(string? fullName, out string given, out string surname)
    {
        given = "";
        surname = "";
        if (string.IsNullOrWhiteSpace(fullName)) return false;
        var parts = fullName.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 2) return false;
        // Skip titles or epithets such as "Lord Kana", "Boss Simion", "Old Grey", or hyphenated numbers.
        ReadOnlySpan<string> titles = ["Lord", "Lady", "Boss", "High", "Inquisitor", "Big", "Old", "Master", "Captain", "Brother", "Sister", "Father", "Mother"];
        for (int i = 0; i < titles.Length; i++)
            if (parts[0].Equals(titles[i], StringComparison.OrdinalIgnoreCase) || parts[1].Equals("the", StringComparison.OrdinalIgnoreCase))
                return false;
        if (parts[0].Length < 2 || parts[1].Length < 2 || !char.IsUpper(parts[1][0])) return false;
        given = parts[0];
        surname = parts[1];
        return true;
    }

    void EnsureDynamicNamesProbe(World world)
    {
        if (_dnProbed) return;
        _dnProbed = true;
        try
        {
            foreach (var sys in world.Systems)
            {
                if (string.Equals(sys.GetType().FullName, "DynamicNames.DynamicNamesSystem", StringComparison.Ordinal))
                {
                    _dnSystem = sys;
                    foreach (var f in sys.GetType().GetFields(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public))
                    {
                        if (f.FieldType == typeof(HashSet<string>) && string.Equals(f.Name, "_usedNames", StringComparison.Ordinal))
                        {
                            _dnUsedNames = f.GetValue(sys) as HashSet<string>;
                            break;
                        }
                    }
                    break;
                }
            }
        }
        catch
        {
            _dnSystem = null;
            _dnUsedNames = null;
        }
    }

    void StepOrganicRomanceAndMentors(World world)
    {
        var table = world.Characters;
        var playedMembers = new List<(ulong Lid, CharacterId Cid, int Slot, CharacterCold Cold)>();
        for (int i = 0; i < table.Next.Length; i++)
        {
            if (!table.Next[i].Alive || table.Cold(i) is not { Medical: { Dead: false } } cold || SquadRegistry.IsAnimal(cold)) continue;
            if (!cold.IsPlayer && !IsPlayed(world, cold.Faction)) continue;
            if (cold.SlaveState == 1 || cold.IsImprisoned) continue;
            if (!IsNamedIndividual(cold)) continue;
            ulong lid = world.LastingIds.GetOrGive(table.IdOf(i)).Value;
            playedMembers.Add((lid, table.IdOf(i), i, cold));
        }
        if (playedMembers.Count < 2) return;
        playedMembers.Sort(static (a, b) => a.Lid.CompareTo(b.Lid));

        ulong stepBucket = (ulong)(world.Tick / DecayEvery);

        for (int i = 0; i < playedMembers.Count - 1; i++)
        {
            var a = playedMembers[i];
            for (int j = i + 1; j < playedMembers.Count; j++)
            {
                var b = playedMembers[j];
                if (a.Cold.Faction != b.Cold.Faction) continue;
                var bondAB = GetBond(a.Lid, b.Lid);
                var bondBA = GetBond(b.Lid, a.Lid);
                if (bondAB is null || bondBA is null) continue;

                // 1. Earned Mentor-Apprentice recognition (works regardless of romance setting).
                if (!_kinship.HasAnyKinOrPartnerLink(a.Lid) || !_kinship.Resolve(a.Lid, b.Lid).Any)
                    TryStepOrganicMentorship(world, a, b, bondAB, bondBA, stepBucket);

                // 2. Romance progression (strictly gated on _worldRomanceMode != Off).
                if (_worldRomanceMode == RomanceMode.Off) continue;
                StepPairRomanceArc(world, a, b, bondAB, bondBA, stepBucket);
            }
        }
    }

    void TryStepOrganicMentorship(
        World world,
        (ulong Lid, CharacterId Cid, int Slot, CharacterCold Cold) a,
        (ulong Lid, CharacterId Cid, int Slot, CharacterCold Cold) b,
        BondRecord bondAB,
        BondRecord bondBA,
        ulong stepBucket)
    {
        if (_kinship.Resolve(a.Lid, b.Lid).Any || _kinship.GetRomanceStage(a.Lid, b.Lid) != RomanceStage.None) return;
        if (bondAB.EffectiveWarmth < 32 || bondBA.EffectiveWarmth < 32) return;
        if (bondAB.EffectiveRespect < 25 && bondBA.EffectiveRespect < 25) return;

        float skillA = BestMentorSkill(a.Cold);
        float skillB = BestMentorSkill(b.Cold);
        float gap = MathF.Abs(skillA - skillB);
        if (gap < 22f) return;

        var mentor = skillA >= skillB ? a : b;
        var apprentice = skillA >= skillB ? b : a;
        var appToMen = skillA >= skillB ? bondBA : bondAB;
        if (appToMen.EffectiveRespect < 42) return;
        if (!HasSharedActionMemory(bondAB)) return;

        // Cap organic mentorships to 1 active mentor per apprentice and 1 organic apprentice per mentor.
        var existingMentorRels = _kinship.AllRelativesOf(mentor.Lid);
        for (int r = 0; r < existingMentorRels.Count; r++)
            if (existingMentorRels[r].Resolution.Kind == KinRelationKind.Apprentice) return;
        var existingAppRels = _kinship.AllRelativesOf(apprentice.Lid);
        for (int r = 0; r < existingAppRels.Count; r++)
            if (existingAppRels[r].Resolution.Kind == KinRelationKind.Mentor) return;

        ulong roll = Rng.Hash(world.Seed, mentor.Lid, RollPurpose, apprentice.Lid ^ (stepBucket * 0x517CC1B727220A95UL));
        if (roll % 28UL != 0) return;

        var spM = GetSpeciesInfo(world, mentor.Lid);
        var spA = GetSpeciesInfo(world, apprentice.Lid);
        if (_kinship.TryApplyLink(KinLinkAction.MentorOfTarget, mentor.Lid, apprentice.Lid, in spM, in spA, world.GameHours, out _))
        {
            Log($"Organic mentorship formed: {mentor.Cold.Name} took {apprentice.Cold.Name} under their wing (skill gap {gap:0}).");
            _dirty = true;
        }
    }

    static float BestMentorSkill(CharacterCold cold)
    {
        if (cold.Stats is not { } s) return 0f;
        float combat = MathF.Max(s.Stored(StatsEnumerated.MeleeAttack), s.Stored(StatsEnumerated.MartialArts));
        combat = MathF.Max(combat, s.Stored(StatsEnumerated.Crossbows));
        float craft = MathF.Max(s.Stored(StatsEnumerated.SmithingWeapon), s.Stored(StatsEnumerated.SmithingArmour));
        craft = MathF.Max(craft, MathF.Max(s.Stored(StatsEnumerated.Science), s.Stored(StatsEnumerated.Robotics)));
        craft = MathF.Max(craft, s.Stored(StatsEnumerated.Medic));
        return MathF.Max(combat, craft);
    }

    static bool HasSharedActionMemory(BondRecord bond)
    {
        for (int i = 0; i < bond.Memories.Count; i++)
        {
            if (bond.Memories[i].Kind is MemoryKind.SavedMyLife or MemoryKind.CarriedMeOut
                or MemoryKind.FreedFromCage or MemoryKind.FoughtTogether or MemoryKind.SharedRoads)
                return true;
        }
        return false;
    }

    void StepPairRomanceArc(
        World world,
        (ulong Lid, CharacterId Cid, int Slot, CharacterCold Cold) a,
        (ulong Lid, CharacterId Cid, int Slot, CharacterCold Cold) b,
        BondRecord bondAB,
        BondRecord bondBA,
        ulong stepBucket)
    {
        if (_kinship.BlocksRomance(a.Lid, b.Lid)) return;
        bool nudged = _kinship.IsPairNudged(a.Lid, b.Lid, world.GameHours);
        if (!nudged && _worldRomanceMode != RomanceMode.OrganicAndNudged) return;

        if (IsRomanceLocked(a.Cold, a.Lid) || IsRomanceLocked(b.Cold, b.Lid)) return;
        var spA = GetSpeciesInfo(world, a.Lid);
        var spB = GetSpeciesInfo(world, b.Lid);
        if (!SpeciesInfo.CanRomance(in spA, in spB, organic: !nudged)) return;
        if (!PreferencesCompatible(GetKinSex(world, a.Lid), _kinship.GetPreference(a.Lid), GetKinSex(world, b.Lid), _kinship.GetPreference(b.Lid)))
            return;

        var stage = _kinship.GetRomanceStage(a.Lid, b.Lid);

        // Organic strain breakup on severe betrayal (OrganicAndNudged mode only).
        if (!nudged && _worldRomanceMode == RomanceMode.OrganicAndNudged
            && stage is RomanceStage.Courting or RomanceStage.Partners
            && (bondAB.EffectiveTrust <= -35 || bondBA.EffectiveTrust <= -35)
            && (bondAB.EffectiveWarmth <= -25 || bondBA.EffectiveWarmth <= -25))
        {
            _kinship.SetRomanceStage(a.Lid, b.Lid, RomanceStage.ExBitter, world.GameHours, out _);
            bondAB.AvoidUntilHour = world.GameHours + 24.0;
            bondBA.AvoidUntilHour = world.GameHours + 24.0;
            Log($"Organic romance fractured from betrayal: {a.Cold.Name} and {b.Cold.Name} -> ExBitter.");
            _dirty = true;
            return;
        }

        if (_kinship.GetActivePartnerOrSpouse(a.Lid) is ulong pa and not 0 && pa != b.Lid) return;
        if (_kinship.GetActivePartnerOrSpouse(b.Lid) is ulong pb and not 0 && pb != a.Lid) return;

        ulong roll = Rng.Hash(world.Seed, a.Lid, RollPurpose, b.Lid ^ (stepBucket * 0x9E3779B97F4A7C15UL));

        if (stage == RomanceStage.None)
        {
            int minW = nudged ? 15 : 46;
            int minT = nudged ? 10 : 40;
            if (bondAB.EffectiveWarmth >= minW && bondBA.EffectiveWarmth >= minW
                && bondAB.EffectiveTrust >= minT && bondBA.EffectiveTrust >= minT
                && (nudged || HasSharedActionMemory(bondAB)))
            {
                _profiles.TryGetValue(a.Lid, out var pA);
                _profiles.TryGetValue(b.Lid, out var pB);
                if (!nudged && Math.Max(SocialSignalModifiers.ComputeClash(pA, pB), SocialSignalModifiers.ComputeClash(pB, pA)) >= 2) return;
                if (!nudged && (roll % 18UL) != 0) return;

                if (_kinship.SetRomanceStage(a.Lid, b.Lid, RomanceStage.Courting, world.GameHours, out _))
                {
                    Log($"Romance sparked ({(nudged ? "nudged" : "organic")}): {a.Cold.Name} and {b.Cold.Name} -> Courting.");
                    _dirty = true;
                }
            }
        }
        else if (stage == RomanceStage.Courting)
        {
            var link = _kinship.GetRomance(a.Lid, b.Lid);
            double elapsed = link is not null ? world.GameHours - link.SinceHours : 100.0;
            int minW = nudged ? 35 : 62;
            int minT = nudged ? 25 : 55;
            if ((nudged || elapsed >= 72.0)
                && bondAB.EffectiveWarmth >= minW && bondBA.EffectiveWarmth >= minW
                && bondAB.EffectiveTrust >= minT && bondBA.EffectiveTrust >= minT
                && (nudged || (roll % 14UL) == 0))
            {
                if (_kinship.SetRomanceStage(a.Lid, b.Lid, RomanceStage.Partners, world.GameHours, out _))
                {
                    Log($"Courtship matured ({(nudged ? "nudged" : "organic")}): {a.Cold.Name} and {b.Cold.Name} -> Partners.");
                    _dirty = true;
                }
            }
        }
    }

    /// <summary>
    /// Records personal blood vendettas on all living close relatives, clutchmates, sworn siblings, mentors/apprentices,
    /// and romantic partners when a character is killed, maimed, or enslaved by a known enemy faction.
    /// </summary>
    internal void RecordKinVendettaIfHarmByEnemy(World world, ulong victimLid, string victimName, int enemyFaction, VendettaCause cause)
    {
        if (victimLid == 0 || enemyFaction < 0) return;
        string enemyName = FactionName(enemyFaction);
        if (string.IsNullOrWhiteSpace(enemyName)) return;

        if (cause == VendettaCause.Killed)
            _kinship.MarkDeceased(victimLid);

        var rels = _kinship.AllRelativesOf(victimLid);
        // Also check courting/partners who are not married spouses in AllRelativesOf.
        ulong partner = _kinship.GetActivePartnerOrSpouse(victimLid);
        ulong courting = _kinship.GetCourtingTarget(victimLid);
        var survivors = new List<(ulong SurvivorLid, string RelLabel)>();

        for (int i = 0; i < rels.Count; i++)
        {
            ulong sLid = rels[i].TargetId;
            if (_kinship.IsDeceased(sLid)) continue;
            var sToV = _kinship.Resolve(sLid, victimLid);
            if (!sToV.Any) continue;
            string label = sToV.LabelForTarget(GetKinSex(world, victimLid), deceased: false);
            survivors.Add((sLid, label));
        }
        if (partner != 0 && !survivors.Exists(x => x.SurvivorLid == partner) && !_kinship.IsDeceased(partner))
            survivors.Add((partner, "Partner"));
        if (courting != 0 && !survivors.Exists(x => x.SurvivorLid == courting) && !_kinship.IsDeceased(courting))
            survivors.Add((courting, "Courted partner"));

        for (int i = 0; i < survivors.Count; i++)
        {
            var (sLid, relLabel) = survivors[i];
            var cid = world.LastingIds.Find(new LastingId(sLid));
            if (cid.IsNone || !world.Characters.TryResolveNext(cid, out int sSlot) || !world.Characters.Next[sSlot].Alive)
                continue;
            if (world.Characters.Cold(sSlot) is not { } sCold || sCold.Faction == enemyFaction)
                continue;

            var rec = new VendettaRecord(enemyFaction, enemyName, victimLid, victimName, relLabel, cause, world.GameHours, Avenged: false);
            if ( _kinship.AddOrUpdateVendetta(sLid, rec))
            {
                SetTransientMood(sLid, MoodKind.Grim, world.Tick + 3600L * 4);
                if (_profiles.TryGetValue(sLid, out var sProf))
                    sProf.NoteProvocation(0, 75, world.GameHours);
                Log($"Blood vendetta sworn: {sCold.Name} against {enemyName} ({cause} their {relLabel} {victimName}).");
                _dirty = true;
            }
        }
    }

    internal bool TryBuildGroupRollMember(
        World world,
        ulong lid,
        out (ulong Lid, CharacterId Cid, int Slot, CharacterCold Cold, SpeciesInfo Species, KinSex Sex) member)
    {
        member = default;
        if (lid == 0) return false;
        var cid = world.LastingIds.Find(new LastingId(lid));
        if (cid.IsNone || !world.Characters.TryResolveNext(cid, out int slot) || !world.Characters.Next[slot].Alive) return false;
        if (world.Characters.Cold(slot) is not { } cold || SquadRegistry.IsAnimal(cold)) return false;
        if (!string.IsNullOrEmpty(cold.RecordId) && _data.Db.Find(cold.RecordId) is { } rec && rec.GetBool("unique")) return false;
        var sp = ResolveSpeciesOf(cold);
        if (!sp.AllowsKin || sp.Model == SpeciesKinModel.Synthetic) return false;
        member = (lid, cid, slot, cold, sp, ResolveKinSexOf(cold));
        return true;
    }

    internal bool TryMarkGroupRolled(string groupKey) => _kinship.TryMarkGroupRolled(groupKey);

    internal bool AreHouseholdCompanions(ulong a, ulong b)
    {
        if (a == 0 || b == 0 || a == b) return false;
        if (_kinship.GetRomanceStage(a, b) is RomanceStage.Partners or RomanceStage.Spouses)
            return true;
        return _kinship.Resolve(a, b).Kind is KinRelationKind.Parent or KinRelationKind.Child
            or KinRelationKind.Sibling or KinRelationKind.HalfSibling
            or KinRelationKind.StepParent or KinRelationKind.StepChild or KinRelationKind.StepSibling
            or KinRelationKind.Clutchmate or KinRelationKind.Spouse or KinRelationKind.SwornSibling;
    }

    internal ulong GetActivePartnerOrSpouseId(ulong lid) => _kinship.GetActivePartnerOrSpouse(lid);

    internal string GetDisplayName(World world, ulong lid) => NameOfLasting(world, lid);

    #endregion
}
