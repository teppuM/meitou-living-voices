using System.IO;
using System.Numerics;
using Meitou.Data;
using Meitou.Data.World;
using Meitou.Localisation;
using Meitou.Modding;
using Meitou.Simulation;
using Meitou.Simulation.Bodies;
using Meitou.Simulation.Carrying;
using Meitou.Simulation.Combat;
using Meitou.Simulation.Crime;
using Meitou.Simulation.Dialogue;
using Meitou.Simulation.Factions;
using Meitou.Simulation.Locks;
using Meitou.Simulation.Movement;
using Meitou.Simulation.Population;
using Meitou.Simulation.Trading;

namespace LivingVoices;

/// <summary>Triggers an immediate deterministic exchange around <paramref name="Speaker"/> on <paramref name="Topic"/>.</summary>
public sealed record TriggerBanterCommand(CharacterId Speaker, DialogueTopic Topic) : SimCommand;

/// <summary>Adjusts directional regard from <paramref name="ObserverId"/> toward <paramref name="TargetId"/> (testing / sandbox).</summary>
public sealed record AdjustRegardCommand(ulong ObserverId, ulong TargetId, int Warmth, int Trust, int Respect) : SimCommand;

/// <summary>Adds a topic-gated shared memory from <paramref name="ObserverId"/> toward <paramref name="TargetId"/> (testing / sandbox).</summary>
public sealed record AddMemoryCommand(ulong ObserverId, ulong TargetId, MemoryKind Kind, string Detail = "") : SimCommand;

/// <summary>Reveals every hidden trait across all profiled characters (testing / inspection).</summary>
public sealed record RevealAllTraitsCommand : SimCommand;

/// <summary>Reveals hidden traits on one character (from the inspector's "Reveal hidden" button).</summary>
public sealed record RevealCharacterTraitsCommand(ulong LastingId) : SimCommand;

/// <summary>Adds or removes one trait on <paramref name="Character"/> (testing / sandbox).</summary>
public sealed record SetTraitCommand(CharacterId Character, string TraitId, bool Add, bool Reveal = true) : SimCommand;

/// <summary>Sets the hierarchy rank tier on <paramref name="Character"/> (or by <paramref name="LastingId"/> from the inspector).</summary>
public sealed record SetRankCommand(CharacterId Character, RankTier Rank, ulong LastingId = 0) : SimCommand;

/// <summary>Immutable snapshot of one trait for the UI thread.</summary>
public sealed record TraitView(string Id, string Name, string Summary, bool Known, bool Social, bool Criminal);

/// <summary>Immutable snapshot of one bond for the UI thread.</summary>
public sealed record BondView(
    ulong TargetId,
    string TargetName,
    int Warmth,
    int Trust,
    int Respect,
    string RegardText,
    IReadOnlyList<string> Memories);

/// <summary>Immutable snapshot of one profiled character for the UI thread.</summary>
public sealed record CharacterProfileView(
    CharacterId Id,
    ulong LastingId,
    string Name,
    int BasePersonality,
    VoiceArchetype Voice,
    CultureTag Culture,
    int Warmth,
    int Boldness,
    int Pride,
    int Cadence,
    MoodKind Mood,
    IReadOnlyList<TraitView> Traits,
    IReadOnlyList<BondView> Bonds,
    RankTier Rank = RankTier.Auto);

/// <summary>Immutable snapshot published by <see cref="LivingVoicesSystem"/> for <see cref="LivingVoicesUi"/>.</summary>
public sealed record LivingVoicesView(
    IReadOnlyDictionary<CharacterId, CharacterProfileView> ByCharacter,
    IReadOnlyDictionary<ulong, CharacterProfileView> ByLastingId,
    IReadOnlyList<ChatterLogEntry> ChatterLog,
    int ProfileCount,
    int BondCount)
{
    public static readonly LivingVoicesView Empty = new(
        new Dictionary<CharacterId, CharacterProfileView>(),
        new Dictionary<ulong, CharacterProfileView>(),
        [],
        0,
        0);
}

/// <summary>
/// Core deterministic Personality, Regard, Shared Memory, and Dynamic Dialogue system.
/// Persists per-character profiles and directional pair bonds by <see cref="LastingId"/>, observes real world events through
/// MeitouClient's existing simulation observer interfaces, and drives multi-speaker exchanges through <see cref="SpeechBridge"/>.
/// </summary>
public sealed partial class LivingVoicesSystem :
    ITickSystem,
    IModSaveData,
    IWorldReady,
    IStateHashed,
    ICombatHitObserver,
    IKnockoutObserver,
    ILimbObserver,
    ICharacterDeathObserver,
    IHealthChangeObserver,
    ICarryObserver,
    IHeldStateObserver,
    ICrimeObserver,
    ITradeObserver,
    IRecruitObserver
{
    public const string ModId = "living_voices";
    const int SaveVersion = 4;
    const int ScanEvery = 60;
    const int DecayEvery = 600;
    const int ChatterEvery = 450; // 15 seconds between ambient group checks
    const int ViewRefreshEvery = 120;
    const long SpeakerCooldownTicks = 900; // 30 seconds per speaker baseline
    const long AmbientGlobalCooldownTicks = 3600; // 120 game seconds default (overridden by Settings.AmbientCooldownSeconds)
    const long AfterBattleCooldownTicks = 1800; // 60 seconds between organic after-battle exchanges
    const long CombatBarkSpeakerCooldownTicks = 360; // 12 seconds per speaker between combat barks
    const long CombatBarkGlobalCooldownTicks = 300; // 10 seconds default (overridden by Settings.CombatBarkCooldownSeconds)
    const long TurnSpacingTicks = 95; // ~3.2 seconds between consecutive speakers in one exchange

    public static volatile LivingVoicesView View = LivingVoicesView.Empty;
    public static LivingVoicesSettings Settings { get; set; } = new();
    public static ModContext? Context { get; set; }
    public static RngPurpose RollPurpose { get; set; }

    static long EffectiveAmbientCooldownTicks => Math.Clamp(Settings.AmbientCooldownSeconds, 30, 600) * 30L;
    static long EffectiveSpeakerCooldownTicks => Math.Max(SpeakerCooldownTicks, EffectiveAmbientCooldownTicks / 2);
    static long EffectiveCombatBarkGlobalTicks => Math.Clamp(Settings.CombatBarkCooldownSeconds, 5, 60) * 30L;

    readonly PopulationData _data;
    readonly DialogueSystem? _dialogue;

    LivingVoicesSystem(SystemBuildContext context)
    {
        _data = context.Data;
        _dialogue = context.Find<DialogueSystem>();
    }

    static readonly IComparer<(ulong A, ulong B)> PairComparer = Comparer<(ulong A, ulong B)>.Create(
        static (x, y) => x.A != y.A ? x.A.CompareTo(y.A) : x.B.CompareTo(y.B));

    readonly SortedDictionary<ulong, PersonalityProfile> _profiles = [];
    readonly Dictionary<ulong, int> _lastLookHash = [];
    readonly SortedDictionary<(ulong Observer, ulong Target), BondRecord> _bonds = new(PairComparer);
    readonly SortedDictionary<ulong, (MoodKind Mood, long UntilTick)> _transientMoods = [];
    readonly SortedDictionary<ulong, long> _lastSpokeTick = [];
    readonly Dictionary<ulong, Queue<uint>> _recentLines = [];
    readonly Queue<uint> _globalRecentLines = new();
    readonly Dictionary<ulong, CampaignTown> _lastTown = [];
    readonly Dictionary<ulong, (int EnemyFaction, long Tick)> _recentFight = [];
    readonly Dictionary<(ulong A, ulong B), long> _recentFightCredit = [];
    readonly Dictionary<ulong, long> _recentHealCredit = [];
    readonly Dictionary<ulong, (ulong CarrierLid, long Tick)> _recentCarrier = [];
    readonly HashSet<ulong> _wasInCombat = [];
    readonly Dictionary<ulong, long> _combatEndedTick = [];
    readonly Dictionary<(ulong Id, string TraitId), int> _lastTraitActDay = [];
    readonly List<(ulong LastingId, CharacterId Id, int Slot, string Name, Vector3 Pos, bool IsRobot, bool IsNamed, int Faction, int Rank)> _nearbyScratch = [];
    readonly Dictionary<ulong, long> _lastCombatBarkTick = [];

    readonly SpeechBridge _speech = new();
    long _firstSlowTick = -1;
    long _lastRoadExchangeTick = -10000;
    long _lastAmbientExchangeTick = -10000;
    long _lastAfterBattleExchangeTick = -10000;
    long _lastCombatBarkGlobalTick = -10000;
    bool _dirty = true;

    public static ITickSystem Create(SystemBuildContext context) => new LivingVoicesSystem(context);

    internal static void Log(string message) => Context?.Log($"[LivingVoices] {message}");

    #region Public API backing

    internal PersonalityProfile? GetPersonality(ulong lastingId)
        => _profiles.TryGetValue(lastingId, out var p) ? p : null;

    internal MoodKind GetMood(ulong lastingId)
        => _transientMoods.TryGetValue(lastingId, out var m) ? m.Mood : MoodKind.Steady;

    internal BondRecord? GetBond(ulong observerId, ulong targetId)
        => _bonds.TryGetValue((observerId, targetId), out var b) ? b : null;

    internal bool HasTrait(ulong lastingId, string traitId)
        => _profiles.TryGetValue(lastingId, out var p) && p.HasTrait(traitId);

    internal IReadOnlyList<TraitSnapshot> GetTraitSnapshots(ulong lastingId)
    {
        if (!_profiles.TryGetValue(lastingId, out var p) || p.Traits.Count == 0) return [];
        var list = new List<TraitSnapshot>(p.Traits.Count);
        for (int i = 0; i < p.Traits.Count; i++)
        {
            var e = p.Traits[i];
            var def = TraitCatalog.Find(e.Id);
            list.Add(new TraitSnapshot(
                e.Id,
                def?.Name ?? e.Id,
                e.Known,
                e.Progress,
                def?.Social ?? false,
                def?.Criminal ?? false));
        }
        return list;
    }

    internal bool RevealTrait(ulong lastingId, string traitId)
    {
        if (!_profiles.TryGetValue(lastingId, out var p) || p.FindTrait(traitId) is not { } e) return false;
        if (e.Known) return false;
        e.Known = true;
        _dirty = true;
        return true;
    }

    internal bool NoteTraitActed(ulong lastingId, string traitId, int steps = 1)
    {
        if (steps <= 0 || !_profiles.TryGetValue(lastingId, out var p) || p.FindTrait(traitId) is not { } e) return false;
        if (e.Known) return false;
        var def = TraitCatalog.Find(traitId);
        if (def is { Criminal: true }) return false; // Criminal traits only reveal when caught or audited.
        e.Progress += steps;
        if (e.Progress >= TraitCatalog.DefaultRevealThreshold)
        {
            e.Known = true;
            _dirty = true;
            return true;
        }
        _dirty = true;
        return false;
    }

    /// <summary>
    /// Daily-throttled reveal progression used by Fiefdom decision and event hooks so repeated checks within one game day
    /// count at most once per character and trait, while <paramref name="townHasGossip"/> accelerates multi-day reveals by one step.
    /// Zero heap allocation once the trait is already known.
    /// </summary>
    internal bool NoteFiefdomTraitAct(World world, ulong lastingId, string traitId, int revealAfter, bool townHasGossip)
    {
        if (revealAfter <= 0 || !_profiles.TryGetValue(lastingId, out var p) || p.FindTrait(traitId) is not { } e) return false;
        if (e.Known) return false;
        var def = TraitCatalog.Find(traitId);
        if (def is { Criminal: true }) return false;

        int day = (int)Math.Floor(world.GameHours / 24.0);
        var key = (lastingId, traitId);
        if (_lastTraitActDay.TryGetValue(key, out int prevDay) && prevDay == day) return false;
        _lastTraitActDay[key] = day;

        int need = revealAfter;
        if (need > 1 && (townHasGossip || p.HasTrait(TraitCatalog.Gossip))) need--;
        int steps = Math.Max(1, (TraitCatalog.DefaultRevealThreshold + need - 1) / need);
        return NoteTraitActed(lastingId, traitId, steps);
    }

    internal IReadOnlyList<ulong> GetCloseFriends(ulong targetId, int minWarmth = 35)
    {
        if (targetId == 0) return [];
        var friends = new List<ulong>();
        foreach (var ((obs, tgt), bond) in _bonds)
        {
            if (tgt == targetId && obs != targetId && bond.EffectiveWarmth >= minWarmth)
                friends.Add(obs);
        }
        return friends;
    }

    internal void TriggerProtectiveBacklash(World world, ulong victimId, ulong culpritId, string detail = "")
    {
        if (victimId == 0 || culpritId == 0 || victimId == culpritId) return;
        bool any = false;
        // Snapshot keys first so iterating _bonds while updating/creating bonds is safe.
        var protectiveFriends = new List<ulong>();
        foreach (var ((obs, tgt), bond) in _bonds)
        {
            if (tgt != victimId || obs == culpritId || obs == victimId) continue;
            if (bond.EffectiveWarmth < 35) continue;
            if (_profiles.TryGetValue(obs, out var prof) && prof.HasTrait(TraitCatalog.Protective))
                protectiveFriends.Add(obs);
        }
        for (int i = 0; i < protectiveFriends.Count; i++)
        {
            ulong friendId = protectiveFriends[i];
            var b = GetOrCreateBond(friendId, culpritId);
            var mods = ModsFor(world, friendId, culpritId);
            b.ApplySignal(SignalClass.Costly, dWarmth: -8, dTrust: -6, dRespect: -4, world.GameHours, signalTag: 17, mods: mods);
            NoteTraitActed(friendId, TraitCatalog.Protective, steps: 2);
            any = true;
        }
        if (any)
        {
            _dirty = true;
            Log($"Protective backlash: {protectiveFriends.Count} close friend(s) of #{victimId} soured toward #{culpritId} ({detail}).");
        }
    }

    internal void RecordExternalEvent(World world, ulong observerId, ulong targetId, int dWarmth, int dTrust, int dRespect,
        MemoryKind memory, string detail, int strength)
    {
        if (observerId == 0 || targetId == 0 || observerId == targetId) return;
        var bond = GetOrCreateBond(observerId, targetId);
        bond.ApplySignal(SignalClass.Costly, dWarmth, dTrust, dRespect, world.GameHours, mods: ModsFor(world, observerId, targetId));
        if (memory != MemoryKind.None) bond.AddMemory(memory, world.GameHours, detail, strength);
        _dirty = true;
    }

    internal SocialSignalModifiers ModsFor(World world, ulong observerId, ulong targetId)
    {
        _profiles.TryGetValue(observerId, out var obsProf);
        _profiles.TryGetValue(targetId, out var tgtProf);
        bool sameCircle = false;
        if (obsProf is not null && obsProf.HasTrait(TraitCatalog.Cliquish))
        {
            var c1 = world.LastingIds.Find(new LastingId(observerId));
            var c2 = world.LastingIds.Find(new LastingId(targetId));
            if (!c1.IsNone && !c2.IsNone
                && world.Characters.TryResolveNext(c1, out int s1)
                && world.Characters.TryResolveNext(c2, out int s2)
                && world.Characters.Cold(s1) is { } cold1
                && world.Characters.Cold(s2) is { } cold2)
            {
                sameCircle = cold1.SquadId >= 0 && cold1.SquadId == cold2.SquadId;
            }
        }
        return SocialSignalModifiers.From(obsProf, tgtProf, sameCircle);
    }

    #endregion

    #region Commands

    public void Inputs(World world, IReadOnlyList<SimCommand> commands)
    {
        foreach (var cmd in commands)
        {
            switch (cmd)
            {
                case TriggerBanterCommand b:
                    ApplyTriggerBanter(world, b);
                    break;
                case AdjustRegardCommand r:
                    ApplyAdjustRegard(world, r);
                    break;
                case AddMemoryCommand m:
                    ApplyAddMemory(world, m);
                    break;
                case RevealAllTraitsCommand:
                    ApplyRevealAllTraits();
                    break;
                case RevealCharacterTraitsCommand rc:
                    ApplyRevealCharacterTraits(rc.LastingId);
                    break;
                case SetTraitCommand st:
                    ApplySetTrait(world, st);
                    break;
                case SetRankCommand sr:
                    ApplySetRank(world, sr);
                    break;
            }
        }
    }

    void ApplySetRank(World world, SetRankCommand cmd)
    {
        ulong lid = cmd.LastingId;
        if (lid == 0)
        {
            var table = world.Characters;
            CharacterId cid = cmd.Character;
            if (cid.IsNone)
            {
                for (int i = 0; i < table.Next.Length; i++)
                {
                    if (!table.Next[i].Alive || table.Cold(i) is not { IsPlayer: true } c || SquadRegistry.IsAnimal(c)) continue;
                    cid = table.IdOf(i);
                    break;
                }
            }
            if (cid.IsNone || !table.TryResolveNext(cid, out int slot) || table.Cold(slot) is not { } cold) return;
            lid = world.LastingIds.GetOrGive(cid).Value;
            EnsureProfile(world, lid, cold);
        }
        if (!_profiles.TryGetValue(lid, out var prof)) return;
        prof.Rank = cmd.Rank;
        var resolvedCid = world.LastingIds.Find(new LastingId(lid));
        if (!resolvedCid.IsNone && world.Characters.TryResolveNext(resolvedCid, out int rslot) && world.Characters.Cold(rslot) is { } rcold)
        {
            CharacterEditorHooks.SyncRankToLook(rcold, cmd.Rank);
            _lastLookHash[lid] = CharacterEditorHooks.ComputeLookHash(rcold);
        }
        _dirty = true;
        Log($"Set rank of character #{lid} to {cmd.Rank}.");
    }

    void ApplyRevealCharacterTraits(ulong lastingId)
    {
        if (!_profiles.TryGetValue(lastingId, out var p)) return;
        int count = 0;
        for (int i = 0; i < p.Traits.Count; i++)
            if (!p.Traits[i].Known) { p.Traits[i].Known = true; count++; }
        if (count > 0) _dirty = true;
        Log($"Revealed {count} hidden trait(s) on character #{lastingId}.");
    }

    void ApplyRevealAllTraits()
    {
        int count = 0;
        foreach (var p in _profiles.Values)
            for (int i = 0; i < p.Traits.Count; i++)
                if (!p.Traits[i].Known) { p.Traits[i].Known = true; count++; }
        if (count > 0) _dirty = true;
        Log($"Revealed {count} hidden trait(s) across {_profiles.Count} profile(s).");
    }

    void ApplySetTrait(World world, SetTraitCommand cmd)
    {
        var table = world.Characters;
        CharacterId cid = cmd.Character;
        if (cid.IsNone)
        {
            for (int i = 0; i < table.Next.Length; i++)
            {
                if (!table.Next[i].Alive || table.Cold(i) is not { IsPlayer: true } c || SquadRegistry.IsAnimal(c)) continue;
                cid = table.IdOf(i);
                break;
            }
        }
        if (cid.IsNone || !table.TryResolveNext(cid, out int slot) || table.Cold(slot) is not { } cold) return;
        ulong lid = world.LastingIds.GetOrGive(cid).Value;
        var prof = EnsureProfile(world, lid, cold);
        if (cmd.Add)
        {
            if (TraitCatalog.Find(cmd.TraitId) is null)
            {
                Log($"Unknown trait id '{cmd.TraitId}'.");
                return;
            }
            if (prof.FindTrait(cmd.TraitId) is { } existing)
            {
                if (cmd.Reveal) existing.Known = true;
            }
            else
            {
                prof.Traits.Add(new TraitEntry { Id = cmd.TraitId, Known = cmd.Reveal, Progress = cmd.Reveal ? TraitCatalog.DefaultRevealThreshold : 0 });
            }
            Log($"Added trait '{cmd.TraitId}' (known={cmd.Reveal}) to {cold.Name}.");
        }
        else
        {
            int removed = prof.Traits.RemoveAll(e => string.Equals(e.Id, cmd.TraitId, StringComparison.Ordinal));
            Log($"Removed {removed} '{cmd.TraitId}' from {cold.Name}.");
        }
        _dirty = true;
    }

    void ApplyTriggerBanter(World world, TriggerBanterCommand cmd)
    {
        var table = world.Characters;
        CharacterId speaker = cmd.Speaker;
        if (speaker.IsNone)
        {
            // Fall back to first living non-animal player-faction humanoid.
            for (int i = 0; i < table.Next.Length; i++)
            {
                if (!table.Next[i].Alive || table.Cold(i) is not { IsPlayer: true } c || SquadRegistry.IsAnimal(c)) continue;
                speaker = table.IdOf(i);
                break;
            }
        }
        if (speaker.IsNone || !table.TryResolveNext(speaker, out int slot) || table.Cold(slot) is not { } cold || SquadRegistry.IsAnimal(cold))
            return;

        StartGroupExchange(world, speaker, slot, cold, cmd.Topic, force: true);
    }

    void ApplyAdjustRegard(World world, AdjustRegardCommand cmd)
    {
        if (cmd.ObserverId == 0 || cmd.TargetId == 0 || cmd.ObserverId == cmd.TargetId) return;
        var bond = GetOrCreateBond(cmd.ObserverId, cmd.TargetId);
        bond.Warmth = Math.Clamp(cmd.Warmth, -100, 100);
        bond.Trust = Math.Clamp(cmd.Trust, -100, 100);
        bond.Respect = Math.Clamp(cmd.Respect, -100, 100);
        bond.LastInteractionHour = world.GameHours;
        _dirty = true;
        Log($"Set regard {cmd.ObserverId}->{cmd.TargetId}: {bond.RegardSummary()}");
    }

    void ApplyAddMemory(World world, AddMemoryCommand cmd)
    {
        if (cmd.ObserverId == 0 || cmd.TargetId == 0 || cmd.ObserverId == cmd.TargetId) return;
        var bond = GetOrCreateBond(cmd.ObserverId, cmd.TargetId);
        bond.AddMemory(cmd.Kind, world.GameHours, cmd.Detail, strength: 6);
        bond.LastInteractionHour = world.GameHours;
        _dirty = true;
        Log($"Added memory {cmd.Kind} on {cmd.ObserverId}->{cmd.TargetId}");
    }

    #endregion

    #region SlowWorld & ambient exchanges

    public void SlowWorld(World world)
    {
        if (_speech.Step(world, _dialogue, turn => RecordInterruptedExchange(world, turn))) _dirty = true;

        if (world.Tick % ScanEvery == 0)
        {
            ScanCharacters(world);
            if (world.Tick % DecayEvery == 0)
            {
                DecayBonds(world);
                if (FiefdomBridge.IsAttached)
                    FiefdomBridge.StepTownTraits(world, this);
            }
            if (world.Tick % ChatterEvery == 0)
                TryAmbientChatter(world);
        }

        if (_dirty || world.Tick % ViewRefreshEvery == 0)
        {
            _dirty = false;
            View = BuildView(world);
        }
    }

    void DecayBonds(World world)
    {
        if (_bonds.Count == 0) return;
        double now = world.GameHours;
        bool any = false;
        foreach (var ((obs, _), bond) in _bonds)
        {
            _profiles.TryGetValue(obs, out var prof);
            int pride = prof?.Pride ?? 0;
            if (bond.DecayStep(now, pride, prof)) any = true;
        }
        if (any) _dirty = true;
    }

    void RecordInterruptedExchange(World world, ScheduledTurn turn)
    {
        if (turn.SpeakerLastingId == 0 || turn.ListenerLastingId == 0 || turn.SpeakerLastingId == turn.ListenerLastingId) return;
        string detail = turn.Topic.ToString();
        GetOrCreateBond(turn.SpeakerLastingId, turn.ListenerLastingId).AddMemory(MemoryKind.UnresolvedExchange, world.GameHours, detail, strength: 5);
        GetOrCreateBond(turn.ListenerLastingId, turn.SpeakerLastingId).AddMemory(MemoryKind.UnresolvedExchange, world.GameHours, detail, strength: 5);
        _dirty = true;
        Log($"Recorded UnresolvedExchange ({detail}, tension {turn.Tension}) between {turn.SpeakerName} and {turn.ListenerName}.");
    }

    void ScanCharacters(World world)
    {
        var table = world.Characters;
        long tick = world.Tick;
        if (_firstSlowTick < 0) _firstSlowTick = tick;
        bool warmedUp = tick - _firstSlowTick >= 180;
        int playerFaction = world.Player.Faction;

        // Expire transient moods.
        if (_transientMoods.Count > 0)
        {
            List<ulong>? expired = null;
            foreach (var (lid, m) in _transientMoods)
                if (m.UntilTick <= tick) (expired ??= []).Add(lid);
            if (expired is not null)
                foreach (ulong lid in expired) _transientMoods.Remove(lid);
        }

        // Ensure player-faction humanoids have persistent profiles and watch for shared road arrivals.
        for (int i = 0; i < table.Next.Length; i++)
        {
            if (!table.Next[i].Alive || table.Cold(i) is not { } cold || SquadRegistry.IsAnimal(cold)) continue;
            if (!cold.IsPlayer && cold.Faction != playerFaction) continue;

            var cid = table.IdOf(i);
            ulong lid = world.LastingIds.GetOrGive(cid).Value;
            EnsureProfile(world, lid, cold);

            // Detect entering a new town with nearby allies for SharedRoads memories (skipping initial load warm-up).
            var town = cold.StatusTown;
            if (warmedUp && _lastTown.TryGetValue(lid, out var prev) && prev != town && !town.IsNone)
                CreditRoadArrival(world, lid, i, table.Next[i].Position);
            _lastTown[lid] = town;

            // Detect leaving combat after a real fight so AfterBattle exchanges trigger organically.
            if (cold.InCombat)
            {
                _wasInCombat.Add(lid);
                _combatEndedTick.Remove(lid);
            }
            else if (_wasInCombat.Remove(lid))
            {
                if (_recentFight.TryGetValue(lid, out var rf) && tick - rf.Tick <= 1800)
                    _combatEndedTick[lid] = tick;
            }
            else if (warmedUp && _combatEndedTick.TryGetValue(lid, out long endedAt) && tick - endedAt >= 90)
            {
                _combatEndedTick.Remove(lid);
                if (tick - _lastAfterBattleExchangeTick >= AfterBattleCooldownTicks
                    && cold.Medical is { Dead: false, Incapacitated: false }
                    && StartGroupExchange(world, cid, i, cold, DialogueTopic.AfterBattle, force: false))
                {
                    _lastAfterBattleExchangeTick = tick;
                }
            }
        }
    }

    void CreditRoadArrival(World world, ulong arrivalLid, int arrivalSlot, Vector3 at)
    {
        var table = world.Characters;
        var arrivalId = table.IdOf(arrivalSlot);
        ulong companionLid = 0;
        for (int i = 0; i < table.Next.Length; i++)
        {
            if (i == arrivalSlot || !table.Next[i].Alive || table.Cold(i) is not { IsPlayer: true } other || SquadRegistry.IsAnimal(other)) continue;
            if (Vector3.DistanceSquared(at, table.Next[i].Position) > 180f * 180f) continue;
            ulong olid = world.LastingIds.GetOrGive(table.IdOf(i)).Value;
            if (olid == arrivalLid) continue;
            EnsureProfile(world, olid, other);

            var b1 = GetOrCreateBond(arrivalLid, olid);
            b1.ApplySignal(SignalClass.Cheap, dWarmth: 2, dTrust: 1, dRespect: 0, world.GameHours, signalTag: 2, mods: ModsFor(world, arrivalLid, olid));
            b1.AddMemory(MemoryKind.SharedRoads, world.GameHours, "", strength: 2);

            var b2 = GetOrCreateBond(olid, arrivalLid);
            b2.ApplySignal(SignalClass.Cheap, dWarmth: 2, dTrust: 1, dRespect: 0, world.GameHours, signalTag: 2, mods: ModsFor(world, olid, arrivalLid));
            b2.AddMemory(MemoryKind.SharedRoads, world.GameHours, "", strength: 2);
            companionLid = olid;
            _dirty = true;
        }
        if (companionLid != 0 && world.Tick - _lastRoadExchangeTick >= 1800 && table.Cold(arrivalSlot) is { } arrivalCold)
        {
            if (StartGroupExchange(world, arrivalId, arrivalSlot, arrivalCold, DialogueTopic.RoadArrival, force: false))
                _lastRoadExchangeTick = world.Tick;
        }
    }

    void TryAmbientChatter(World world)
    {
        if (!Settings.AmbientChatterEnabled) return;
        var table = world.Characters;
        long tick = world.Tick;
        if (_firstSlowTick < 0 || tick - _firstSlowTick < 300) return;
        if (_speech.HasActiveChain || tick - _lastAmbientExchangeTick < EffectiveAmbientCooldownTicks) return;
        int len = table.Next.Length;
        if (len == 0) return;

        // Rotate scan start deterministically so early squad slots do not monopolize ambient exchanges.
        int offset = Rng.Int(Rng.Hash(world.Seed, (ulong)(tick / ChatterEvery), RollPurpose, 991UL), len);
        for (int k = 0; k < len; k++)
        {
            int i = (offset + k) % len;
            if (!table.Next[i].Alive || table.Cold(i) is not { IsPlayer: true, InCombat: false, Medical: { Dead: false, Incapacitated: false } } cold)
                continue;
            if (SquadRegistry.IsAnimal(cold) || cold.InSomething == HeldState.Bed || cold.IsImprisoned || !cold.CarriedBy.IsNone) continue;
            if (cold.Medical.Bleeding > 0.1f) continue;

            var cid = table.IdOf(i);
            ulong lid = world.LastingIds.GetOrGive(cid).Value;
            if (_lastSpokeTick.TryGetValue(lid, out long last) && tick - last < EffectiveSpeakerCooldownTicks * 2) continue;
            if (_speech.HasPendingFor(cid)) continue;

            // Deterministically pick a chatter starter, modulated by social traits (Gossip/FastFriend/SilverTongue talk more; Loner rarely starts; Silent never starts).
            var prof = EnsureProfile(world, lid, cold);
            if (prof.Voice == VoiceArchetype.Silent) continue;
            int chatterOdds = prof.HasTrait(TraitCatalog.Loner) ? 18
                : (prof.HasTrait(TraitCatalog.Gossip) || prof.HasTrait(TraitCatalog.FastFriend) || prof.HasTrait(TraitCatalog.SilverTongue)) ? 4
                : 6;
            ulong roll = Rng.Hash(world.Seed, lid, RollPurpose, (ulong)(tick / ChatterEvery) + 1000UL);
            if (Rng.Int(roll, chatterOdds) != 0) continue;

            if (StartGroupExchange(world, cid, i, cold, DialogueTopic.TavernChatter, force: false))
            {
                _lastAmbientExchangeTick = tick;
                return; // At most one new ambient exchange started per check.
            }
        }
    }

    /// <summary>
    /// Builds and queues a deterministic 2-to-4 speaker exchange around <paramref name="starter"/> on <paramref name="topic"/>.
    /// Returns true if at least one turn was queued.
    /// </summary>
    internal bool IsNamedIndividual(CharacterCold cold)
    {
        if (cold.IsPlayer) return true;
        if (string.IsNullOrEmpty(cold.RecordId)) return false;
        var rec = _data.Db.Find(cold.RecordId);
        return rec is not null && (rec.GetBool("unique") || rec.GetBool("named"));
    }

    internal int EffectiveRank(CharacterCold cold, PersonalityProfile? prof)
    {
        if (prof is { Rank: RankTier.Slave }) return 0;
        if (prof is { Rank: not RankTier.Auto }) return (int)prof.Rank;
        if (cold.SlaveState == 1) return 0;
        if (!string.IsNullOrEmpty(cold.RecordId) && _data.Db.Find(cold.RecordId) is { } rec && rec.GetBool("unique") && cold.Role == (int)SquadRole.Leader)
            return (int)RankTier.Commander;
        if (cold.Role == (int)SquadRole.Leader) return (int)RankTier.Officer;
        return (int)RankTier.Member;
    }

    internal int FactionRelationOf(int a, int b)
    {
        if (a == b) return 100;
        if (!_data.Relations.Contains(a) || !_data.Relations.Contains(b)) return 0;
        return (int)MathF.Round(_data.Relations.Get(a, b));
    }

    internal bool TryCombatBark(
        World world,
        CharacterId speaker,
        int speakerSlot,
        CharacterCold speakerCold,
        DialogueTopic topic,
        string subjectName = "",
        bool lostLimb = false,
        int subjectRank = 0,
        ulong subjectLid = 0)
    {
        if (!Settings.CombatBarksEnabled) return false;
        long tick = world.Tick;
        if (tick - _lastCombatBarkGlobalTick < EffectiveCombatBarkGlobalTicks) return false;
        if (!SpeechBridge.CanSpeakNow(world, speaker, _dialogue) || _speech.HasPendingFor(speaker)) return false;

        ulong speakerLid = world.LastingIds.GetOrGive(speaker).Value;
        if (_lastCombatBarkTick.TryGetValue(speakerLid, out long prev) && tick - prev < CombatBarkSpeakerCooldownTicks)
            return false;

        var profile = EnsureProfile(world, speakerLid, speakerCold);
        if (profile.Voice == VoiceArchetype.Silent) return false;
        if (topic == DialogueTopic.CombatTaunt
            && profile.Voice is not (VoiceArchetype.Brash or VoiceArchetype.Prickly or VoiceArchetype.DryWit or VoiceArchetype.Blunt)
            && profile.Boldness < 25)
            return false;

        int myRank = EffectiveRank(speakerCold, profile);
        int rankDelta = subjectRank > 0 ? subjectRank - myRank : 0;
        BondRecord? bond = subjectLid != 0 ? GetBond(speakerLid, subjectLid) : null;
        MoodKind mood = EffectiveMood(speakerLid, speakerCold);
        bool isRobot = speakerCold.Race?.IsRobot ?? false;
        string speakerName = DialogueName(speakerCold, speakerLid);

        var ctx = BuildDialogueContext(
            world, speakerSlot, speakerCold, mood,
            listenerIsRobot: false, isMedicReply: false, isBystanderReply: false,
            factionRelation: 0, rankDelta: rankDelta, acquainted: true,
            speakerName: speakerName, subjectName: subjectName, subjectLostLimb: lostLimb,
            speakerIsSlave: myRank == 0, listenerIsSlave: false);

        var budget = new ExchangeBudget();
        var turn = DialogueEngine.RenderTurn(
            world.Seed + (ulong)tick, speakerLid, RollPurpose, profile, mood,
            bond, AudienceEnvelope.Empty, "", topic, isReply: false,
            previousStance: TurnStance.Neutral, turnIndex: 0, budget, RecentOf(speakerLid), _globalRecentLines, ctx);

        _lastCombatBarkTick[speakerLid] = tick;
        _lastCombatBarkGlobalTick = tick;
        var scheduled = new ScheduledTurn(
            tick, speaker, speakerLid, speakerName, profile.Voice, mood,
            CharacterId.None, subjectLid, subjectName, topic, turn.Text, turn.Tension, turn.Trace,
            Large: topic == DialogueTopic.AllyDown, Interrupting: true);
        _speech.QueueExchange(world, [scheduled], _dialogue);
        _dirty = true;
        return true;
    }

    static string DialogueName(CharacterCold cold, ulong lastingId) =>
        ShownText.Any ? ShownText.Name("character", cold.RecordId, "", cold.Name, lastingId, ShownPlace.Dialogue) : cold.Name;

    DialogueContext BuildDialogueContext(
        World world,
        int slot,
        CharacterCold cold,
        MoodKind mood,
        bool listenerIsRobot,
        bool isMedicReply,
        bool isBystanderReply,
        int factionRelation,
        int rankDelta,
        bool acquainted,
        string speakerName,
        string subjectName,
        bool subjectLostLimb,
        bool speakerIsSlave,
        bool listenerIsSlave)
    {
        var hot = world.Characters.Next[slot];
        bool isRobot = cold.Race?.IsRobot ?? false;
        bool indoors = world.Sight.Inside(slot);
        int townSite = !cold.StatusTown.IsNone && cold.StatusTown.Site >= 0 ? cold.StatusTown.Site : _data.TownAt(hot.Position);
        bool inTown = !cold.StatusTown.IsNone || townSite >= 0;
        string? townName = townSite >= 0 && townSite < _data.Sites.Count ? _data.Sites[townSite].Town.Name : null;
        var twr = WastelandBridge.Query(townName);

        WeatherKind weather = cold.WeatherStrength > 0.05f ? cold.Weather switch
        {
            WeatherAffecting.DustStorm => WeatherKind.Dust,
            WeatherAffecting.Acid => WeatherKind.Acid,
            WeatherAffecting.Burning => WeatherKind.Burning,
            WeatherAffecting.Gas => WeatherKind.Gas,
            WeatherAffecting.Rain => WeatherKind.Rain,
            _ => WeatherKind.None,
        } : WeatherKind.None;

        ActivityKind activity = ClassifyActivity((CharacterTask)hot.Task, cold.OperateFunctionality);

        bool hungry = !isRobot && cold.Medical is { ReallyHungry: true };
        bool bleeding = !isRobot && cold.Medical is { Bleeding: > 0.08f };
        bool missingLimb = false;
        bool prosthetic = false;
        if (cold.Medical is { Parts: { Count: > 0 } parts })
        {
            for (int p = 0; p < parts.Count; p++)
            {
                var limb = parts[p].Limb;
                if (limb == LimbState.Stump) missingLimb = true;
                else if (limb == LimbState.Replaced) prosthetic = true;
            }
        }

        return new DialogueContext(
            IsRobot: isRobot,
            Indoors: indoors,
            InTown: inTown,
            Hour: world.Hour,
            ListenerIsRobot: listenerIsRobot,
            IsMedicReply: isMedicReply,
            IsBystanderReply: isBystanderReply,
            FactionRelation: factionRelation,
            RankDelta: rankDelta,
            Acquainted: acquainted,
            SpeakerName: speakerName,
            SubjectName: subjectName,
            SubjectLostLimb: subjectLostLimb,
            SpeakerIsSlave: speakerIsSlave,
            ListenerIsSlave: listenerIsSlave,
            Weather: weather,
            Activity: activity,
            IsHungry: hungry,
            IsWounded: mood == MoodKind.Wounded,
            IsBleeding: bleeding,
            HasMissingLimb: missingLimb,
            HasProsthetic: prosthetic,
            IsCarrying: !cold.Carrying.IsNone,
            IsSwimming: cold.WaterState >= 2,
            IsSneaking: cold.StealthExposure != default,
            IsWanted: cold.Bounties is { Any: true },
            IsExSlave: cold.SlaveState == 2,
            TownHeatTier: twr.TownHeatTier ?? "",
            ActiveHuntKind: twr.ActiveHuntKind ?? "",
            ActiveHunterName: twr.ActiveHunterName ?? "",
            ActiveRivalName: twr.ActiveRivalName ?? "",
            ActiveRivalPhase: twr.ActiveRivalPhase ?? "");
    }

    static ActivityKind ClassifyActivity(CharacterTask task, string? func) => task switch
    {
        CharacterTask.Build or CharacterTask.Dismantle or CharacterTask.DeliverMaterials or CharacterTask.FetchMaterials => ActivityKind.Building,
        CharacterTask.Haul => ActivityKind.Hauling,
        CharacterTask.Prospect => ActivityKind.Prospecting,
        CharacterTask.Rest => ActivityKind.Resting,
        CharacterTask.Loot => ActivityKind.Looting,
        CharacterTask.Treat => ActivityKind.Treating,
        CharacterTask.Operate => ClassifyOperate(func),
        _ => ActivityKind.None,
    };

    static ActivityKind ClassifyOperate(string? func)
    {
        if (string.IsNullOrEmpty(func)) return ActivityKind.Crafting;
        if (func.Contains("farm", StringComparison.OrdinalIgnoreCase)
            || func.Contains("well", StringComparison.OrdinalIgnoreCase)
            || func.Contains("crop", StringComparison.OrdinalIgnoreCase))
            return ActivityKind.Farming;
        if (func.Contains("mine", StringComparison.OrdinalIgnoreCase)
            || func.Contains("ore", StringComparison.OrdinalIgnoreCase)
            || func.Contains("stone", StringComparison.OrdinalIgnoreCase)
            || func.Contains("copper", StringComparison.OrdinalIgnoreCase)
            || func.Contains("iron", StringComparison.OrdinalIgnoreCase))
            return ActivityKind.Mining;
        if (func.Contains("research", StringComparison.OrdinalIgnoreCase))
            return ActivityKind.Researching;
        return ActivityKind.Crafting;
    }

    internal bool StartGroupExchange(
        World world,
        CharacterId starter,
        int starterSlot,
        CharacterCold starterCold,
        DialogueTopic topic,
        bool force,
        CharacterId primaryListener = default)
    {
        var table = world.Characters;
        long tick = world.Tick;
        ulong starterLid = world.LastingIds.GetOrGive(starter).Value;
        if (!force && _lastSpokeTick.TryGetValue(starterLid, out long last) && tick - last < EffectiveSpeakerCooldownTicks) return false;
        if (!force && (!SpeechBridge.CanSpeakNow(world, starter, _dialogue) || _speech.HasPendingFor(starter))) return false;

        var starterProfile = EnsureProfile(world, starterLid, starterCold);
        if (starterProfile.Voice == VoiceArchetype.Silent) return false;
        var origin = table.Next[starterSlot].Position;
        bool starterIndoors = world.Sight.Inside(starterSlot);
        int starterPlace = starterIndoors ? world.Sight.PlaceOf(starterSlot) : -1;
        bool starterInTown = !starterCold.StatusTown.IsNone || _data.TownAt(origin) >= 0;
        bool starterIsRobot = starterCold.Race?.IsRobot ?? false;
        int hour = world.Hour;

        // Gather up to 3 nearby awake, free, non-hostile humanoids (arbitrary squads allowed: player squad, residents, townsfolk).
        _nearbyScratch.Clear();
        for (int i = 0; i < table.Next.Length; i++)
        {
            if (i == starterSlot || !table.Next[i].Alive) continue;
            if (table.Cold(i) is not { Medical: { Dead: false, Incapacitated: false }, InCombat: false } other || SquadRegistry.IsAnimal(other))
                continue;
            if (other.InSomething == HeldState.Bed || other.IsImprisoned || !other.CarriedBy.IsNone) continue;
            if (Vector3.DistanceSquared(origin, table.Next[i].Position) > 160f * 160f) continue;

            var ocid = table.IdOf(i);
            bool isPrimary = !primaryListener.IsNone && ocid == primaryListener;
            if (!isPrimary && _data.Relations.IsHostile(starterCold.Faction, other.Faction)) continue;
            if (!isPrimary && starterIndoors && world.Sight.PlaceOf(i) != starterPlace) continue;
            if (!force && !SpeechBridge.CanSpeakNow(world, ocid, _dialogue)) continue;
            if (_speech.HasPendingFor(ocid)) continue;

            ulong olid = world.LastingIds.GetOrGive(ocid).Value;
            var oProf = EnsureProfile(world, olid, other);
            bool oNamed = IsNamedIndividual(other);
            string oName = oNamed ? DialogueName(other, olid) : "";
            _nearbyScratch.Add((olid, ocid, i, oName, table.Next[i].Position, other.Race?.IsRobot ?? false, oNamed, other.Faction, EffectiveRank(other, oProf)));
        }

        if (_nearbyScratch.Count == 0 && !force) return false;

        // Sort deterministically: explicit primary listener first (medic or crime culprit), then UnresolvedExchange, then distance, then LastingId.
        _nearbyScratch.Sort((a, b) =>
        {
            if (!primaryListener.IsNone)
            {
                bool aPrim = a.Id == primaryListener;
                bool bPrim = b.Id == primaryListener;
                if (aPrim != bPrim) return aPrim ? -1 : 1;
            }
            bool aUnres = HasMemory(starterLid, a.LastingId, MemoryKind.UnresolvedExchange);
            bool bUnres = HasMemory(starterLid, b.LastingId, MemoryKind.UnresolvedExchange);
            if (aUnres != bUnres) return aUnres ? -1 : 1;
            int cmp = Vector3.DistanceSquared(origin, a.Pos).CompareTo(Vector3.DistanceSquared(origin, b.Pos));
            return cmp != 0 ? cmp : a.LastingId.CompareTo(b.LastingId);
        });

        // Social avoidance cooldown: skip rivals on active avoidance during idle tavern chatter.
        if (!force && topic == DialogueTopic.TavernChatter)
        {
            for (int i = _nearbyScratch.Count - 1; i >= 0; i--)
            {
                ulong peerLid = _nearbyScratch[i].LastingId;
                var b1 = GetBond(starterLid, peerLid);
                var b2 = GetBond(peerLid, starterLid);
                if ((b1 is not null && b1.IsAvoiding(world.GameHours)) || (b2 is not null && b2.IsAvoiding(world.GameHours)))
                    _nearbyScratch.RemoveAt(i);
            }
            if (_nearbyScratch.Count == 0) return false;
        }

        var budget = new ExchangeBudget();
        var turns = new List<ScheduledTurn>(4);

        bool starterNamed = IsNamedIndividual(starterCold);
        string starterName = starterNamed ? DialogueName(starterCold, starterLid) : "";
        int starterRank = EffectiveRank(starterCold, starterProfile);

        string firstListenerName = _nearbyScratch.Count > 0 ? _nearbyScratch[0].Name : "";
        CharacterId firstListenerId = _nearbyScratch.Count > 0 ? _nearbyScratch[0].Id : CharacterId.None;
        ulong firstListenerLid = _nearbyScratch.Count > 0 ? _nearbyScratch[0].LastingId : 0;
        bool firstListenerIsRobot = _nearbyScratch.Count > 0 && _nearbyScratch[0].IsRobot;
        bool firstListenerNamed = _nearbyScratch.Count > 0 && _nearbyScratch[0].IsNamed;
        int firstListenerFaction = _nearbyScratch.Count > 0 ? _nearbyScratch[0].Faction : starterCold.Faction;
        int firstListenerRank = _nearbyScratch.Count > 0 ? _nearbyScratch[0].Rank : starterRank;
        BondRecord? starterBond = (starterNamed && firstListenerNamed && firstListenerLid != 0) ? GetBond(starterLid, firstListenerLid) : null;
        bool starterAcquainted = starterCold.Faction == firstListenerFaction
            || !starterNamed || !firstListenerNamed
            || (starterBond is not null && (starterBond.Acquainted || starterBond.Memories.Count > 0 || starterBond.Warmth != 0 || starterBond.Trust != 0 || starterBond.Respect != 0));
        int starterFacRel = FactionRelationOf(starterCold.Faction, firstListenerFaction);
        MoodKind starterMood = EffectiveMood(starterLid, starterCold);
        AudienceEnvelope starterAudience = ComputeAudienceEnvelope(starterLid, starterLid);
        var starterCtx = BuildDialogueContext(
            world, starterSlot, starterCold, starterMood,
            listenerIsRobot: firstListenerIsRobot, isMedicReply: false, isBystanderReply: false,
            factionRelation: starterFacRel, rankDelta: firstListenerRank - starterRank,
            acquainted: starterAcquainted, speakerName: starterName,
            subjectName: "", subjectLostLimb: false,
            speakerIsSlave: starterRank == 0, listenerIsSlave: firstListenerRank == 0);

        RenderedTurn turn0 = DialogueEngine.RenderTurn(
            world.Seed + (ulong)tick, starterLid, RollPurpose, starterProfile, starterMood,
            starterBond, starterAudience, firstListenerName, topic, isReply: false,
            previousStance: TurnStance.Neutral, turnIndex: 0, budget, RecentOf(starterLid), _globalRecentLines, starterCtx);
        if (turn0.ConsumedUnresolvedMemory && starterBond is not null)
            starterBond.RemoveMemory(MemoryKind.UnresolvedExchange);
        if (turn0.IntroducedSelf && starterNamed && firstListenerNamed && firstListenerLid != 0)
        {
            GetOrCreateBond(starterLid, firstListenerLid).Acquainted = true;
            GetOrCreateBond(firstListenerLid, starterLid).Acquainted = true;
            _dirty = true;
        }
        if (!string.IsNullOrEmpty(turn0.ActedTraitId))
            NoteTraitActed(starterLid, turn0.ActedTraitId, steps: 1);

        string logStarterName = starterName.Length > 0 ? starterName : starterCold.Name;
        turns.Add(new ScheduledTurn(tick, starter, starterLid, logStarterName, starterProfile.Voice, starterMood,
            firstListenerId, firstListenerLid, firstListenerName, topic, turn0.Text, turn0.Tension, turn0.Trace));
        _lastSpokeTick[starterLid] = tick;

        // Track group-wide social traits (Peacemaker / Gossip / Troublemaker) present in earshot.
        bool hasPeacemaker = starterProfile.HasTrait(TraitCatalog.Peacemaker);
        ulong peacemakerLid = hasPeacemaker ? starterLid : 0;
        bool hasGossip = starterProfile.HasTrait(TraitCatalog.Gossip);
        ulong gossipLid = hasGossip ? starterLid : 0;

        // Up to 3 listeners chime in across arbitrary squads, addressing the actual speaker or role target.
        int maxReplies = topic == DialogueTopic.PatchingUp ? 2 : 3;
        int replies = Math.Min(maxReplies, _nearbyScratch.Count);
        TurnStance currentStance = turn0.Stance;
        CharacterId lastSpeakerId = starter;
        ulong lastSpeakerLid = starterLid;
        string lastSpeakerName = starterName;
        bool lastSpeakerIsRobot = starterIsRobot;
        bool lastSpeakerNamed = starterNamed;
        int lastSpeakerFaction = starterCold.Faction;
        int lastSpeakerRank = starterRank;

        for (int r = 0; r < replies; r++)
        {
            var peer = _nearbyScratch[r];
            if (table.Cold(peer.Slot) is not { } peerCold) continue;
            var peerProfile = EnsureProfile(world, peer.LastingId, peerCold);
            if (!hasPeacemaker && peerProfile.HasTrait(TraitCatalog.Peacemaker))
            {
                hasPeacemaker = true;
                peacemakerLid = peer.LastingId;
            }
            if (!hasGossip && peerProfile.HasTrait(TraitCatalog.Gossip))
            {
                hasGossip = true;
                gossipLid = peer.LastingId;
            }
            if (peerProfile.Voice == VoiceArchetype.Silent) continue;
            var peerMood = EffectiveMood(peer.LastingId, peerCold);

            // Pick the natural addressee for this reply:
            // - CrimeReaction bystander (r >= 1) addresses the culprit (firstListener), not the witness.
            // - PatchingUp medic (r == 0) and bystander (r >= 1) address the patient (starter).
            // - General exchanges address the previous speaker when answering their stance.
            CharacterId targetId;
            ulong targetLid;
            string targetName;
            bool targetIsRobot;
            bool targetNamed;
            int targetFaction;
            int targetRank;
            bool isMedicReply = topic == DialogueTopic.PatchingUp && r == 0;
            bool isBystanderReply = (topic is DialogueTopic.PatchingUp or DialogueTopic.CrimeReaction) && r >= 1;

            if (topic == DialogueTopic.CrimeReaction && r >= 1 && firstListenerLid != 0)
            {
                targetId = firstListenerId;
                targetLid = firstListenerLid;
                targetName = firstListenerName;
                targetIsRobot = firstListenerIsRobot;
                targetNamed = firstListenerNamed;
                targetFaction = firstListenerFaction;
                targetRank = firstListenerRank;
            }
            else if (topic == DialogueTopic.PatchingUp)
            {
                targetId = starter;
                targetLid = starterLid;
                targetName = starterName;
                targetIsRobot = starterIsRobot;
                targetNamed = starterNamed;
                targetFaction = starterCold.Faction;
                targetRank = starterRank;
            }
            else
            {
                targetId = lastSpeakerId;
                targetLid = lastSpeakerLid;
                targetName = lastSpeakerName;
                targetIsRobot = lastSpeakerIsRobot;
                targetNamed = lastSpeakerNamed;
                targetFaction = lastSpeakerFaction;
                targetRank = lastSpeakerRank;
            }

            bool namedPair = peer.IsNamed && targetNamed && targetLid != 0 && targetLid != peer.LastingId;
            var peerBond = namedPair ? GetBond(peer.LastingId, targetLid) : null;
            bool peerAcquainted = peer.Faction == targetFaction
                || !namedPair
                || (peerBond is not null && (peerBond.Acquainted || peerBond.Memories.Count > 0 || peerBond.Warmth != 0 || peerBond.Trust != 0 || peerBond.Respect != 0));
            AudienceEnvelope peerAudience = ComputeAudienceEnvelope(peer.LastingId, starterLid);
            var peerCtx = BuildDialogueContext(
                world, peer.Slot, peerCold, peerMood,
                listenerIsRobot: targetIsRobot, isMedicReply: isMedicReply, isBystanderReply: isBystanderReply,
                factionRelation: FactionRelationOf(peer.Faction, targetFaction),
                rankDelta: targetRank - peer.Rank,
                acquainted: peerAcquainted, speakerName: peer.Name,
                subjectName: "", subjectLostLimb: false,
                speakerIsSlave: peer.Rank == 0, listenerIsSlave: targetRank == 0);

            RenderedTurn reply = DialogueEngine.RenderTurn(
                world.Seed + (ulong)tick, peer.LastingId, RollPurpose, peerProfile, peerMood,
                peerBond, peerAudience, targetName, topic, isReply: true,
                previousStance: currentStance, turnIndex: r + 1, budget, RecentOf(peer.LastingId), _globalRecentLines, peerCtx);
            if (reply.ConsumedUnresolvedMemory && peerBond is not null)
                peerBond.RemoveMemory(MemoryKind.UnresolvedExchange);
            if (reply.IntroducedSelf && namedPair)
            {
                GetOrCreateBond(peer.LastingId, targetLid).Acquainted = true;
                GetOrCreateBond(targetLid, peer.LastingId).Acquainted = true;
                _dirty = true;
            }
            if (!string.IsNullOrEmpty(reply.ActedTraitId))
                NoteTraitActed(peer.LastingId, reply.ActedTraitId, steps: 1);

            int adjTension = hasPeacemaker ? Math.Max(0, reply.Tension - 12) : reply.Tension;
            string logPeerName = peer.Name.Length > 0 ? peer.Name : peerCold.Name;
            turns.Add(new ScheduledTurn(tick + TurnSpacingTicks * (r + 1), peer.Id, peer.LastingId, logPeerName, peerProfile.Voice, peerMood,
                targetId, targetLid, targetName, topic, reply.Text, adjTension, reply.Trace));
            _lastSpokeTick[peer.LastingId] = tick + TurnSpacingTicks * (r + 1);

            // Cheap-talk social ripple from the exchange (named individuals only; nameless generic NPCs never form persistent bonds).
            if (namedPair && reply.Stance == TurnStance.Reassuring)
            {
                GetOrCreateBond(targetLid, peer.LastingId).ApplySignal(SignalClass.Cheap, 1, 1, 0, world.GameHours, signalTag: 3, mods: ModsFor(world, targetLid, peer.LastingId));
                if (peerProfile.HasTrait(TraitCatalog.WellLiked)) NoteTraitActed(peer.LastingId, TraitCatalog.WellLiked, steps: 1);
                if (peerProfile.HasTrait(TraitCatalog.SilverTongue)) NoteTraitActed(peer.LastingId, TraitCatalog.SilverTongue, steps: 1);
                if (_profiles.TryGetValue(targetLid, out var tProf))
                {
                    if (tProf.HasTrait(TraitCatalog.FastFriend)) NoteTraitActed(targetLid, TraitCatalog.FastFriend, steps: 1);
                    if (tProf.HasTrait(TraitCatalog.Gullible)) NoteTraitActed(targetLid, TraitCatalog.Gullible, steps: 1);
                }
            }
            else if (namedPair && reply.Stance == TurnStance.Accusing)
            {
                int wDrop = peerProfile.HasTrait(TraitCatalog.Troublemaker) ? -2 : -1;
                GetOrCreateBond(targetLid, peer.LastingId).ApplySignal(SignalClass.Cheap, wDrop, -1, 0, world.GameHours, signalTag: 4, mods: ModsFor(world, targetLid, peer.LastingId));
                if (peerProfile.HasTrait(TraitCatalog.Troublemaker))
                    NoteTraitActed(peer.LastingId, TraitCatalog.Troublemaker, steps: 1);
                if (_profiles.TryGetValue(targetLid, out var tProf) && tProf.HasTrait(TraitCatalog.GrudgeHolder))
                    NoteTraitActed(targetLid, TraitCatalog.GrudgeHolder, steps: 1);
            }
            else if (reply.Stance == TurnStance.Wary)
            {
                if (peerProfile.HasTrait(TraitCatalog.Paranoid)) NoteTraitActed(peer.LastingId, TraitCatalog.Paranoid, steps: 1);
                if (peerProfile.HasTrait(TraitCatalog.Cynical)) NoteTraitActed(peer.LastingId, TraitCatalog.Cynical, steps: 1);
                if (peerProfile.HasTrait(TraitCatalog.Cliquish)) NoteTraitActed(peer.LastingId, TraitCatalog.Cliquish, steps: 1);
            }

            currentStance = reply.Stance;
            lastSpeakerId = peer.Id;
            lastSpeakerLid = peer.LastingId;
            lastSpeakerName = peer.Name;
            lastSpeakerIsRobot = peer.IsRobot;
            lastSpeakerNamed = peer.IsNamed;
            lastSpeakerFaction = peer.Faction;
            lastSpeakerRank = peer.Rank;
        }

        // Peacemaker in earshot gently cools simmering hostility between any hostile pair in this exchange.
        if (hasPeacemaker && replies > 0)
        {
            bool cooled = false;
            for (int r = 0; r < replies; r++)
            {
                ulong peerLid = _nearbyScratch[r].LastingId;
                if (GetBond(starterLid, peerLid) is { Warmth: < -5 } b1)
                {
                    b1.ApplySignal(SignalClass.Cheap, 2, 0, 0, world.GameHours, signalTag: 5, mods: ModsFor(world, starterLid, peerLid));
                    cooled = true;
                }
                if (GetBond(peerLid, starterLid) is { Warmth: < -5 } b2)
                {
                    b2.ApplySignal(SignalClass.Cheap, 2, 0, 0, world.GameHours, signalTag: 5, mods: ModsFor(world, peerLid, starterLid));
                    cooled = true;
                }
            }
            if (cooled && peacemakerLid != 0)
                NoteTraitActed(peacemakerLid, TraitCatalog.Peacemaker, steps: 1);
        }

        // Gossip in earshot reveals hidden non-criminal traits around them sooner.
        if (hasGossip && gossipLid != 0)
        {
            NoteTraitActed(gossipLid, TraitCatalog.Gossip, steps: 1);
            AdvanceOneHiddenTrait(starterLid);
            for (int r = 0; r < replies; r++)
                AdvanceOneHiddenTrait(_nearbyScratch[r].LastingId);
        }

        _speech.QueueExchange(world, turns, _dialogue);
        _dirty = true;
        Log($"Queued {topic} exchange ({turns.Count} turns) starting with {starterCold.Name}: \"{turn0.Text}\" [{turn0.Trace}]");
        return true;
    }

    AudienceEnvelope ComputeAudienceEnvelope(ulong speakerLid, ulong starterLid)
    {
        int count = 0;
        int maxRespect = int.MinValue;
        int minTrust = int.MaxValue;

        void Consider(ulong listenerLid)
        {
            if (listenerLid == 0 || listenerLid == speakerLid) return;
            var b = GetBond(speakerLid, listenerLid);
            int r = b?.EffectiveRespect ?? 0;
            int t = b?.EffectiveTrust ?? 0;
            if (r > maxRespect) maxRespect = r;
            if (t < minTrust) minTrust = t;
            count++;
        }

        if (starterLid != speakerLid) Consider(starterLid);
        for (int i = 0; i < _nearbyScratch.Count; i++)
            Consider(_nearbyScratch[i].LastingId);

        return count > 0 ? new AudienceEnvelope(maxRespect, minTrust, count) : AudienceEnvelope.Empty;
    }

    void AdvanceOneHiddenTrait(ulong lid)
    {
        if (!_profiles.TryGetValue(lid, out var prof)) return;
        for (int i = 0; i < prof.Traits.Count; i++)
        {
            var e = prof.Traits[i];
            if (e.Known) continue;
            if (TraitCatalog.Find(e.Id) is { Criminal: true }) continue;
            NoteTraitActed(lid, e.Id, steps: 1);
            return;
        }
    }

    internal PersonalityProfile EnsureProfile(World world, ulong lid, CharacterCold cold)
    {
        bool isRobot = cold.Race?.IsRobot ?? false;
        if (_profiles.TryGetValue(lid, out var existing))
        {
            if (existing.Traits.Count == 0)
            {
                existing.Traits.AddRange(TraitCatalog.RollTraits(world.Seed, lid, RollPurpose, existing.BasePersonality, isRobot));
                existing.ApplyTraitAxisBiases();
                _dirty = true;
            }
            int lookHash = CharacterEditorHooks.ComputeLookHash(cold);
            if (!_lastLookHash.TryGetValue(lid, out int prevHash))
            {
                // First sight of an already-saved profile after load: record its look hash without clobbering saved inspector/console edits.
                _lastLookHash[lid] = lookHash;
            }
            else if (prevHash != lookHash)
            {
                // The character's editor look changed live (e.g. Plastic Surgeon): apply the new editor choices.
                _lastLookHash[lid] = lookHash;
                if (CharacterEditorHooks.ApplyOverrides(existing, cold))
                    _dirty = true;
            }
            return existing;
        }
        var cid = world.LastingIds.Find(new LastingId(lid));
        string? factionId = cold.Faction >= 0 && cold.Faction < _data.Factions.Count ? _data.Factions[cold.Faction].Id : null;
        string? factionName = cold.Faction >= 0 && cold.Faction < _data.Factions.Count ? _data.Factions[cold.Faction].Name : null;
        int basePers = !cid.IsNone ? Personality.Of(world, _data.Db, cid, cold, factionId) : -1;
        var culture = PersonalityProfile.DetectCulture(cold.Race, factionName);
        var rec = !string.IsNullOrEmpty(cold.RecordId) ? _data.Db.Find(cold.RecordId) : null;
        bool isUnique = rec?.GetBool("unique") == true;
        var rolled = PersonalityProfile.RollForCharacter(world.Seed, lid, RollPurpose, basePers, culture, isRobot, rec?.StringId, rec?.Name ?? cold.Name, isUnique);
        CharacterEditorHooks.ApplyOverrides(rolled, cold);
        _profiles[lid] = rolled;
        _lastLookHash[lid] = CharacterEditorHooks.ComputeLookHash(cold);
        _dirty = true;
        return rolled;
    }

    BondRecord GetOrCreateBond(ulong observerId, ulong targetId)
    {
        var key = (observerId, targetId);
        if (!_bonds.TryGetValue(key, out var bond))
            _bonds[key] = bond = new BondRecord();
        return bond;
    }

    bool HasMemory(ulong observerId, ulong targetId, MemoryKind kind)
    {
        if (!_bonds.TryGetValue((observerId, targetId), out var bond)) return false;
        for (int i = 0; i < bond.Memories.Count; i++)
            if (bond.Memories[i].Kind == kind) return true;
        return false;
    }

    MoodKind EffectiveMood(ulong lid, CharacterCold cold)
    {
        _profiles.TryGetValue(lid, out var prof);
        if (cold.Medical is { } med)
        {
            if (med.Bleeding > 0.1f) return MoodKind.Wounded;
            float woundFraction = prof is not null && prof.HasTrait(TraitCatalog.Hardy) ? 0.50f : 0.65f;
            var parts = med.Parts;
            for (int i = 0; i < parts.Count; i++)
            {
                float frac = parts[i].Fraction;
                if (frac >= 0f && frac < woundFraction) return MoodKind.Wounded;
            }
        }
        if (_transientMoods.TryGetValue(lid, out var m)) return m.Mood;
        bool isRobot = cold.Race?.IsRobot ?? false;
        if (!isRobot && cold.Medical is { Hunger: var hunger })
        {
            // MedicalState.Hunger is 0..3 (3 = full, 2+ = well fed, <1 = starving).
            float hungerThreshold = prof is not null && prof.HasTrait(TraitCatalog.Hardy) ? 1.0f
                : prof is not null && prof.HasTrait(TraitCatalog.Workhorse) ? 1.1f
                : prof is not null && prof.HasTrait(TraitCatalog.Idler) ? 1.7f
                : 1.4f;
            if (hunger < hungerThreshold) return MoodKind.Weary;
        }
        return MoodKind.Steady;
    }

    void SetTransientMood(ulong lid, MoodKind mood, long untilTick)
    {
        _transientMoods[lid] = (mood, untilTick);
        _dirty = true;
    }

    Queue<uint> RecentOf(ulong lid)
    {
        if (!_recentLines.TryGetValue(lid, out var q)) _recentLines[lid] = q = new Queue<uint>();
        return q;
    }

    #endregion

    #region View snapshot

    LivingVoicesView BuildView(World world)
    {
        var byChar = new Dictionary<CharacterId, CharacterProfileView>();
        var byLid = new Dictionary<ulong, CharacterProfileView>();
        var names = new Dictionary<ulong, string>();
        var table = world.Characters;

        for (int i = 0; i < table.Next.Length; i++)
        {
            if (!table.Next[i].Alive || table.Cold(i) is not { LastingId.IsNone: false } c) continue;
            names[c.LastingId.Value] = c.Name;
        }

        // Index bonds per observer for fast view construction.
        var bondsByObserver = new Dictionary<ulong, List<BondView>>();
        foreach (var ((obs, tgt), bond) in _bonds)
        {
            if (!bondsByObserver.TryGetValue(obs, out var list)) bondsByObserver[obs] = list = [];
            string tgtName = names.TryGetValue(tgt, out var n) ? n : $"Character #{tgt}";
            var mems = new List<string>(bond.Memories.Count);
            foreach (var m in bond.Memories)
                mems.Add(string.IsNullOrEmpty(m.Detail) ? SharedMemory.Label(m.Kind) : $"{SharedMemory.Label(m.Kind)} ({m.Detail})");
            list.Add(new BondView(tgt, tgtName, bond.EffectiveWarmth, bond.EffectiveTrust, bond.EffectiveRespect, bond.RegardSummary(), mems));
        }

        foreach (var (lid, profile) in _profiles)
        {
            var cid = world.LastingIds.Find(new LastingId(lid));
            CharacterCold? cold = !cid.IsNone && table.TryResolveNext(cid, out int slot) && table.Next[slot].Alive ? table.Cold(slot) : null;
            string name = cold?.Name ?? (names.TryGetValue(lid, out var cached) ? cached : $"Character #{lid}");
            MoodKind mood = cold is not null ? EffectiveMood(lid, cold) : GetMood(lid);
            IReadOnlyList<BondView> bonds = bondsByObserver.TryGetValue(lid, out var bl) ? bl : [];
            var traitViews = new List<TraitView>(profile.Traits.Count);
            for (int ti = 0; ti < profile.Traits.Count; ti++)
            {
                var te = profile.Traits[ti];
                var def = TraitCatalog.Find(te.Id);
                traitViews.Add(new TraitView(
                    te.Id,
                    def?.Name ?? te.Id,
                    def?.Summary ?? "",
                    te.Known,
                    def?.Social ?? false,
                    def?.Criminal ?? false));
            }
            var pv = new CharacterProfileView(cid, lid, name, profile.BasePersonality, profile.Voice, profile.Culture, profile.Warmth, profile.Boldness, profile.Pride, profile.Cadence, mood, traitViews, bonds, profile.Rank);
            byLid[lid] = pv;
            if (!cid.IsNone) byChar[cid] = pv;
        }

        return new LivingVoicesView(byChar, byLid, [.. _speech.LogEntries], _profiles.Count, _bonds.Count);
    }

    #endregion

    #region Save, load, ready, and hash

    public void Ready(World world, bool fromSave)
    {
        LivingVoicesApi.Bind(world, this);
        ChronicleBridge.ResetProbe();
        WastelandBridge.ResetProbe();
        _speech.Clear();
        _recentLines.Clear();
        _globalRecentLines.Clear();
        _lastTown.Clear();
        _recentFight.Clear();
        _recentFightCredit.Clear();
        _recentHealCredit.Clear();
        _recentCarrier.Clear();
        _wasInCombat.Clear();
        _lastCombatBarkTick.Clear();
        _lastCombatBarkGlobalTick = -10000;
        _combatEndedTick.Clear();
        _firstSlowTick = -1;
        _lastRoadExchangeTick = -10000;
        _lastAmbientExchangeTick = -10000;
        _lastAfterBattleExchangeTick = -10000;
        _lastTraitActDay.Clear();
        _dirty = true;
        View = BuildView(world);
    }

    public void Write(Stream stream)
    {
        using var w = new BinaryWriter(stream, System.Text.Encoding.UTF8, leaveOpen: true);
        w.Write(SaveVersion);

        w.Write(_profiles.Count);
        foreach (var (lid, p) in _profiles)
        {
            w.Write(lid);
            p.Write(w);
        }

        w.Write(_bonds.Count);
        foreach (var ((obs, tgt), b) in _bonds)
        {
            w.Write(obs);
            w.Write(tgt);
            b.Write(w);
        }

        w.Write(_transientMoods.Count);
        foreach (var (lid, m) in _transientMoods)
        {
            w.Write(lid);
            w.Write((byte)m.Mood);
            w.Write(m.UntilTick);
        }

        w.Write(_lastSpokeTick.Count);
        foreach (var (lid, t) in _lastSpokeTick)
        {
            w.Write(lid);
            w.Write(t);
        }
    }

    public void Read(Stream stream)
    {
        _profiles.Clear();
        _lastLookHash.Clear();
        _bonds.Clear();
        _transientMoods.Clear();
        _lastSpokeTick.Clear();
        _lastTraitActDay.Clear();
        _speech.Clear();

        using var r = new BinaryReader(stream, System.Text.Encoding.UTF8, leaveOpen: true);
        int version = r.ReadInt32();
        if (version > SaveVersion) return;

        for (int n = r.ReadInt32(); n > 0; n--)
        {
            ulong lid = r.ReadUInt64();
            _profiles[lid] = PersonalityProfile.Read(r, version);
        }
        for (int n = r.ReadInt32(); n > 0; n--)
        {
            ulong obs = r.ReadUInt64();
            ulong tgt = r.ReadUInt64();
            _bonds[(obs, tgt)] = BondRecord.Read(r, version);
        }
        for (int n = r.ReadInt32(); n > 0; n--)
        {
            ulong lid = r.ReadUInt64();
            _transientMoods[lid] = ((MoodKind)r.ReadByte(), r.ReadInt64());
        }
        for (int n = r.ReadInt32(); n > 0; n--)
        {
            ulong lid = r.ReadUInt64();
            _lastSpokeTick[lid] = r.ReadInt64();
        }
        _dirty = true;
    }

    public void Hash(ref StateHasher hasher)
    {
        hasher.Add(_profiles.Count);
        foreach (var (lid, p) in _profiles)
        {
            hasher.Add(lid);
            p.Hash(ref hasher);
        }
        hasher.Add(_bonds.Count);
        foreach (var ((obs, tgt), b) in _bonds)
        {
            hasher.Add(obs);
            hasher.Add(tgt);
            b.Hash(ref hasher);
        }
        hasher.Add(_transientMoods.Count);
        foreach (var (lid, m) in _transientMoods)
        {
            hasher.Add(lid);
            hasher.Add((int)m.Mood);
            hasher.Add(m.UntilTick);
        }
        hasher.Add(_lastSpokeTick.Count);
        foreach (var (lid, t) in _lastSpokeTick)
        {
            hasher.Add(lid);
            hasher.Add(t);
        }
    }

    #endregion
}
