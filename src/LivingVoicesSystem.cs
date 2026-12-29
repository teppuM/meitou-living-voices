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
public sealed record AdjustRegardCommand(ulong ObserverId, ulong TargetId, int Warmth, int Trust, int Respect) : SimCommand, IPausedCommand;

/// <summary>Adds a topic-gated shared memory from <paramref name="ObserverId"/> toward <paramref name="TargetId"/> (testing / sandbox).</summary>
public sealed record AddMemoryCommand(ulong ObserverId, ulong TargetId, MemoryKind Kind, string Detail = "") : SimCommand, IPausedCommand;

/// <summary>Reveals every hidden trait across all profiled characters (testing / inspection).</summary>
public sealed record RevealAllTraitsCommand : SimCommand, IPausedCommand;

/// <summary>Reveals hidden traits on one character (from the inspector's "Reveal hidden" button).</summary>
public sealed record RevealCharacterTraitsCommand(ulong LastingId) : SimCommand, IPausedCommand;

/// <summary>Adds or removes one trait on <paramref name="Character"/> (testing / sandbox).</summary>
public sealed record SetTraitCommand(CharacterId Character, string TraitId, bool Add, bool Reveal = true) : SimCommand, IPausedCommand;

/// <summary>Sets the hierarchy rank tier on <paramref name="Character"/> (or by <paramref name="LastingId"/> from the inspector).</summary>
public sealed record SetRankCommand(CharacterId Character, RankTier Rank, ulong LastingId = 0) : SimCommand, IPausedCommand;

/// <summary>Sets the default hierarchy rank for all Auto-ranked characters in <paramref name="Faction"/> (-1 = player faction).</summary>
public sealed record SetFactionBaseRankCommand(int Faction, RankTier Rank) : SimCommand, IPausedCommand;

/// <summary>Sets the default hierarchy rank for all Auto-ranked characters in <paramref name="SquadId"/> (overrides faction base).</summary>
public sealed record SetSquadBaseRankCommand(int SquadId, RankTier Rank) : SimCommand, IPausedCommand;

/// <summary>Responds to the one-time first-load preset migration prompt (<paramref name="Apply"/> true patches unedited characters, false keeps existing profiles).</summary>
public sealed record ApplyPresetMigrationCommand(bool Apply) : SimCommand, IPausedCommand;

/// <summary>Clears earned dyadic monikers across bonds (useful when trimming legacy premature nicknames).</summary>
public sealed record ClearMonikersCommand : SimCommand, IPausedCommand;

/// <summary>Pending one-time migration summary shown to the host on the first load of an older save.</summary>
public sealed record MigrationPromptView(int SilentRaceCount, IReadOnlyList<string> PresetNames);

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
    IReadOnlyList<string> Memories,
    string Moniker = "",
    string KinLabel = "",
    RomanceStage Romance = RomanceStage.None,
    bool Nudged = false,
    bool BlocksRomance = false,
    SocialStanding Standing = SocialStanding.None,
    bool TargetFallen = false);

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
    RankTier Rank = RankTier.Auto,
    string Place = "",
    StressArchetype StressStyle = StressArchetype.Aggressive,
    string ValuesSummary = "",
    string ScarsSummary = "",
    VocabularyRegister Register = VocabularyRegister.Plain,
    ProfileKnowledge Known = ProfileKnowledge.None,
    int Faction = -1,
    int SquadId = -1,
    string SquadName = "",
    RankTier EffectiveRank = RankTier.Member,
    RankTier FactionBaseRank = RankTier.Auto,
    RankTier SquadBaseRank = RankTier.Auto,
    SpeciesKinModel SpeciesModel = SpeciesKinModel.Lineage,
    string SpeciesGroupId = "human",
    string SpeciesLabel = "Human",
    string NatalTerm = "",
    KinSex Sex = KinSex.Neutral,
    bool IsPlayerFaction = false,
    bool IsTownResident = false,
    bool RomanceLocked = false,
    RomancePreference RomancePref = RomancePreference.OpenAny,
    IReadOnlyList<KinRelationView>? Kin = null,
    IReadOnlyList<VendettaView>? Vendettas = null)
{
    public IReadOnlyList<KinRelationView> KinList => Kin ?? [];
    public IReadOnlyList<VendettaView> VendettaList => Vendettas ?? [];
}

/// <summary>Structured client-translatable notice toast published in <see cref="LivingVoicesView"/>.</summary>
public sealed record StatusNoticeView(
    string Key,
    string Arg1 = "",
    string Arg2 = "",
    string Arg3 = "",
    bool TranslateArg2 = false,
    int Faction = -1);

/// <summary>Immutable snapshot published by <see cref="LivingVoicesSystem"/> for <see cref="LivingVoicesUi"/>.</summary>
public sealed record LivingVoicesView(
    IReadOnlyDictionary<CharacterId, CharacterProfileView> ByCharacter,
    IReadOnlyDictionary<ulong, CharacterProfileView> ByLastingId,
    IReadOnlyList<ChatterLogEntry> ChatterLog,
    int ProfileCount,
    int BondCount,
    MigrationPromptView? PendingMigration = null,
    RomanceMode RomanceMode = RomanceMode.Off,
    string StatusFeedback = "",
    bool RomanceModeInitialized = false,
    StatusNoticeView? StatusNotice = null)
{
    /// <summary>True for a view a joined player's game read off the wire (multiplayer); false for one this machine's world built.</summary>
    public bool Remote { get; init; }

    /// <summary>Viewer's own faction index on a joined multiplayer client (-1 on host/standalone).</summary>
    public int ViewerFaction { get; init; } = -1;

    /// <summary>True when the local viewer is single-player, seat 0, admin with ControlNpcs, or owns the primary host faction.</summary>
    public bool ViewerIsHost { get; init; } = true;

    /// <summary>True strictly for local single-player / seat 0 or the FactionRole.Owner of the primary host faction (never co-leaders or moderators).</summary>
    public bool ViewerIsPrimaryOwner { get; init; } = true;

    /// <summary>True once a joined client has decoded at least one LivingVoicesView from the server in the current epoch (always true locally).</summary>
    public bool HasServerView { get; init; } = true;

    /// <summary>True when the local viewer leads their own faction (Owner or Leader) or is host/single-player.</summary>
    public bool ViewerLeadsFaction { get; init; } = true;

    /// <summary>True when the local viewer is single-player, seat 0, or an admin with ControlNpcs active.</summary>
    public bool ViewerControlsNpcs { get; init; } = true;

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
    IPausedCommandHandler,
    ISnapshotSource,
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
    const int SaveVersion = 11;
    public const int CurrentPresetRevision = 3;
    const int ScanEvery = 60;
    const int DecayEvery = 600;
    const int ChatterEvery = 450; // 15 seconds between ambient group checks
    const int ViewRefreshEvery = 120;
    // A changed view is rebuilt at most twice a second (a fight changes it every tick); window and console edits rebuild at once.
    const int ViewChangedGap = 15;
    const long SpeakerCooldownTicks = 900; // 30 seconds per speaker baseline
    const long AmbientGlobalCooldownTicks = 3600; // 120 game seconds default (overridden by Settings.AmbientCooldownSeconds)
    const long AfterBattleCooldownTicks = 1800; // 60 seconds between organic after-battle exchanges
    const long CombatBarkSpeakerCooldownTicks = 360; // 12 seconds per speaker between combat barks
    const long CombatBarkGlobalCooldownTicks = 300; // 10 seconds default (overridden by Settings.CombatBarkCooldownSeconds)
    const long TurnSpacingTicks = 95; // ~3.2 seconds between consecutive speakers in one exchange

    public static volatile LivingVoicesView View = LivingVoicesView.Empty;
    public static volatile int WorldReadyEpoch;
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
    readonly SortedDictionary<ulong, string> _knownNames = [];
    readonly SortedDictionary<string, RankTier> _factionBaseRank = new(StringComparer.Ordinal);
    readonly SortedDictionary<string, RankTier> _squadBaseRank = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<ulong, int> _lastLookHash = [];
    readonly SortedDictionary<(ulong Observer, ulong Target), BondRecord> _bonds = new(PairComparer);
    readonly SortedDictionary<ulong, (MoodKind Mood, long UntilTick)> _transientMoods = [];
    readonly SortedDictionary<ulong, long> _lastSpokeTick = [];
    readonly Dictionary<ulong, Queue<uint>> _recentLines = [];
    readonly Queue<uint> _globalRecentLines = new();
    readonly Dictionary<ulong, CampaignTown> _lastTown = [];
    readonly Dictionary<ulong, (int EnemyFaction, long Tick)> _recentFight = [];
    readonly Dictionary<(ulong A, ulong B), long> _recentFightCredit = [];
    readonly Dictionary<ulong, (ulong PartnerLid, long Tick)> _recentSpar = [];
    readonly Dictionary<(ulong A, ulong B), long> _recentSparCredit = [];
    readonly Dictionary<ulong, long> _recentFriendlyFire = [];
    readonly Dictionary<(ulong A, ulong B), double> _recentRoadCredit = [];
    // The faction of the last person (never an animal) each character struck, for {enemy} in fight-aftermath lines.
    readonly Dictionary<ulong, int> _lastPersonEnemy = [];
    readonly Dictionary<ulong, long> _recentHealCredit = [];
    readonly Dictionary<ulong, (ulong CarrierLid, long Tick)> _recentCarrier = [];
    readonly HashSet<ulong> _wasInCombat = [];
    readonly Dictionary<ulong, long> _combatEndedTick = [];
    readonly Dictionary<(ulong Id, string TraitId), int> _lastTraitActDay = [];
    readonly List<(ulong LastingId, CharacterId Id, int Slot, string Name, Vector3 Pos, bool IsRobot, bool IsNamed, int Faction, int Rank)> _nearbyScratch = [];
    readonly Dictionary<ulong, long> _lastCombatBarkTick = [];
    // Each player character's slave state at the last scan, to notice an enslavement (growth: friends harden).
    readonly Dictionary<ulong, byte> _lastSlaveState = [];
    // The worst odds each played faction's fighters have faced in their current fight, in tenths (enemies per fighter x 10); no
    // entry when that faction is not fighting. One faction in a game of one's own; one per clan on a server.
    readonly Dictionary<int, int> _fightOddsTenths = [];
    // Per played faction while its fighters fight: fighters on their feet and the sum of their positions. Reused between scans.
    readonly Dictionary<int, (int Mine, Vector3 Sum)> _fightScratch = [];
    readonly List<int> _factionScratch = [];
    // The view last handed to the snapshot (multiplayer), and the tick it was handed over.
    LivingVoicesView? _netView;
    long _netViewTick = long.MinValue;
    bool _forceNetPublish;
    // The tick of the last view rebuild (derived; never saved or hashed).
    long _viewBuiltTick = long.MinValue / 2;
    readonly SortedDictionary<ulong, int> _knownFaction = [];
    bool _loadedVersion11KnownFaction;
    bool _loadedFromRead;
    readonly List<(ulong Actor, ulong Target, DialogueTopic Topic)> _deferredPairExchanges = [];
    int _presetRevision = CurrentPresetRevision;
    bool _migrationScanned;
    MigrationPromptView? _pendingMigration;
    // BIOME_GROUP id to its name, for packs that name regions by name.
    Dictionary<string, string>? _biomeNames;

    readonly SpeechBridge _speech = new();
    long _firstSlowTick = -1;
    bool _initialKinStepDone;
    internal readonly SortedDictionary<string, (long Tick, List<ulong> Settlers)> PendingSettlerBatch = new(StringComparer.Ordinal);
    // When each played faction last had a road, ambient or after-battle exchange or a combat bark: the pacing is per faction,
    // so on a server one clan's talk never uses up another's turn (one faction in a game of one's own). Not saved; a load
    // starts them over, as before.
    readonly Dictionary<int, long> _lastRoadExchange = [];
    readonly Dictionary<int, long> _lastAmbientExchange = [];
    readonly Dictionary<int, long> _lastAfterBattleExchange = [];
    readonly Dictionary<int, long> _lastCombatBarkGlobal = [];

    static long LastOf(Dictionary<int, long> ticks, int faction) => ticks.TryGetValue(faction, out long t) ? t : -10000;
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

    internal int KnownFactionOf(ulong lastingId)
        => _knownFaction.TryGetValue(lastingId, out int f) ? f : -1;

    static int EffectiveFactionOf(World world, CharacterCold cold)
        => NetPlay.SideOf(world, cold) is int side and >= 0 ? side : cold.Faction;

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
            if (TryGetOrCreateBond(world, friendId, culpritId) is not { } b) continue;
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
        if (TryGetOrCreateBond(world, observerId, targetId) is not { } bond) return;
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
        bool handledAny = false;
        foreach (var cmd in commands)
        {
            switch (cmd)
            {
                case TriggerBanterCommand b:
                    handledAny = true;
                    ApplyTriggerBanter(world, b);
                    break;
                case AdjustRegardCommand r:
                    handledAny = true;
                    ApplyAdjustRegard(world, r);
                    break;
                case AddMemoryCommand m:
                    handledAny = true;
                    ApplyAddMemory(world, m);
                    break;
                case RevealAllTraitsCommand ra:
                    handledAny = true;
                    ApplyRevealAllTraits(world, NetPlay.SenderFaction(world, ra));
                    break;
                case RevealCharacterTraitsCommand rc:
                    handledAny = true;
                    ApplyRevealCharacterTraits(rc.LastingId);
                    break;
                case SetTraitCommand st:
                    handledAny = true;
                    ApplySetTrait(world, st);
                    break;
                case SetRankCommand sr:
                    handledAny = true;
                    ApplySetRank(world, sr);
                    break;
                case SetFactionBaseRankCommand fbr:
                    handledAny = true;
                    ApplySetFactionBaseRank(world, fbr);
                    break;
                case SetSquadBaseRankCommand sbr:
                    handledAny = true;
                    ApplySetSquadBaseRank(world, sbr);
                    break;
                case ApplyPresetMigrationCommand pm:
                    handledAny = true;
                    ApplyPresetMigration(world, pm.Apply);
                    break;
                case ClearMonikersCommand cm:
                    handledAny = true;
                    ApplyClearMonikers(world, NetPlay.SenderFaction(world, cm));
                    break;
                case SetKinLinkCommand skl:
                    handledAny = true;
                    ApplySetKinLink(world, skl);
                    break;
                case RemoveKinLinkCommand rkl:
                    handledAny = true;
                    ApplyRemoveKinLink(world, rkl);
                    break;
                case SetRomanceModeCommand srm:
                    handledAny = true;
                    ApplySetRomanceMode(world, srm);
                    break;
                case SetRomancePreferenceCommand srp:
                    handledAny = true;
                    ApplySetRomancePreference(world, srp);
                    break;
                case RomanceActionCommand rac:
                    handledAny = true;
                    ApplyRomanceAction(world, rac);
                    break;
                case SetBondPresetCommand sbp:
                    handledAny = true;
                    ApplySetBondPreset(world, sbp);
                    break;
            }
        }
        // Rebuild and publish immediately after UI/console commands so single-player and multiplayer windows update on the next frame (even while paused).
        if (handledAny && _dirty)
        {
            _dirty = false;
            View = BuildView(world);
            _forceNetPublish = true;
        }
    }

    void ApplyClearMonikers(World world, int onlyFaction)
    {
        int cleared = 0;
        foreach (var ((obs, _), bond) in _bonds)
        {
            if (string.IsNullOrEmpty(bond.Moniker)) continue;
            if (onlyFaction >= 0 && !IsOfFaction(world, obs, onlyFaction)) continue;
            bond.Moniker = "";
            cleared++;
        }
        if (cleared > 0) _dirty = true;
        Log($"Cleared {cleared} earned moniker(s){(onlyFaction >= 0 ? $" for faction {onlyFaction}" : "")}.");
    }

    void ScanPresetMigration(World world)
    {
        if (_migrationScanned) return;
        _migrationScanned = true;

        // Prune any legacy bonds involving loaded unnamed generic NPCs (saved prior to 0.8.0's bond gate).
        var table = world.Characters;
        var unnamedLoaded = new HashSet<ulong>();
        for (int i = 0; i < table.Next.Length; i++)
        {
            if (table.Cold(i) is not { LastingId.IsNone: false } c) continue;
            if (SquadRegistry.IsAnimal(c) || !IsNamedIndividual(c))
            {
                unnamedLoaded.Add(c.LastingId.Value);
                _knownNames.Remove(c.LastingId.Value);
            }
        }
        if (unnamedLoaded.Count > 0 && _bonds.Count > 0)
        {
            var dropBonds = new List<(ulong, ulong)>();
            foreach (var key in _bonds.Keys)
                if (unnamedLoaded.Contains(key.Observer) || unnamedLoaded.Contains(key.Target))
                    dropBonds.Add(key);
            if (dropBonds.Count > 0)
            {
                for (int i = 0; i < dropBonds.Count; i++) _bonds.Remove(dropBonds[i]);
                _dirty = true;
                Log($"Pruned {dropBonds.Count} legacy bond(s) involving unnamed NPCs.");
            }
        }

        if (_presetRevision >= CurrentPresetRevision)
        {
            _pendingMigration = null;
            return;
        }

        int silentCount = 0;
        var presetNames = new List<string>();
        foreach (var (lid, prof) in _profiles)
        {
            var cid = world.LastingIds.Find(new LastingId(lid));
            if (cid.IsNone || !table.TryResolveNext(cid, out int slot) || table.Cold(slot) is not { } cold || SquadRegistry.IsAnimal(cold)) continue;

            string? raceBaseName = cold.Race is { } r0 ? _data.Db.Find(r0.StringId)?.BaseName : null;
            if (VoiceRegistry.IsSilentRace(cold.Race, raceBaseName) && !VoiceRegistry.Get(prof.Voice).Silent)
            {
                silentCount++;
                continue;
            }

            var rec = !string.IsNullOrEmpty(cold.RecordId) ? _data.Db.Find(cold.RecordId) : null;
            bool isUnique = rec?.GetBool("unique") == true;
            if (isUnique && CharacterPresets.Find(rec?.StringId, rec?.BaseName ?? rec?.Name ?? cold.Name, true) is { } preset
                && ProfileDiffersFromPreset(prof, preset, cold.Race?.IsRobot ?? false))
            {
                presetNames.Add(cold.Name);
            }
        }

        if (silentCount > 0 || presetNames.Count > 0)
        {
            presetNames.Sort(StringComparer.OrdinalIgnoreCase);
            _pendingMigration = new MigrationPromptView(silentCount, presetNames);
            _dirty = true;
            Log($"Old save preset revision {_presetRevision} < {CurrentPresetRevision}: {silentCount} non-speaking race(s) and {presetNames.Count} unique character(s) eligible for patching.");
        }
        else
        {
            _presetRevision = CurrentPresetRevision;
            _pendingMigration = null;
            _dirty = true;
        }
    }

    static bool ProfileDiffersFromPreset(PersonalityProfile prof, CharacterPreset preset, bool isRobot)
    {
        if (VoiceRegistry.TryFind(preset.Voice, out var v) && prof.Voice != (VoiceArchetype)v.Index) return true;
        if (preset.Culture is { } c && prof.Culture != c) return true;
        RankTier wantedRank = prof.Rank == RankTier.Leader ? RankTier.Leader : (preset.Rank ?? RankTier.Auto);
        if (prof.Rank != wantedRank) return true;
        if (preset.Traits.Count > 0)
        {
            var wanted = new List<string>(3);
            for (int i = 0; i < preset.Traits.Count && wanted.Count < 3; i++)
                if (TraitCatalog.Find(preset.Traits[i]) is { } def && (!isRobot || !def.SkipRobots))
                    wanted.Add(def.Id);
            if (wanted.Count != prof.Traits.Count) return true;
            for (int i = 0; i < wanted.Count; i++)
                if (!prof.HasTrait(wanted[i])) return true;
        }
        return false;
    }

    void ApplyPresetMigration(World world, bool apply)
    {
        if (apply)
        {
            int silenced = 0, patched = 0;
            var table = world.Characters;
            foreach (var (lid, prof) in _profiles)
            {
                var cid = world.LastingIds.Find(new LastingId(lid));
                if (cid.IsNone || !table.TryResolveNext(cid, out int slot) || table.Cold(slot) is not { } cold || SquadRegistry.IsAnimal(cold)) continue;

                string? raceBaseName = cold.Race is { } r1 ? _data.Db.Find(r1.StringId)?.BaseName : null;
                if (VoiceRegistry.IsSilentRace(cold.Race, raceBaseName) && !VoiceRegistry.Get(prof.Voice).Silent)
                {
                    prof.Voice = VoiceRegistry.SilentVoiceIndex();
                    if (VoiceRegistry.IsDeadhiveRace(cold.Race, raceBaseName))
                        prof.Culture = CultureTag.Neutral;
                    CharacterEditorHooks.ClearPresetOverrides(cold);
                    _lastLookHash[lid] = CharacterEditorHooks.ComputeLookHash(cold);
                    silenced++;
                    continue;
                }

                var rec = !string.IsNullOrEmpty(cold.RecordId) ? _data.Db.Find(cold.RecordId) : null;
                bool isUnique = rec?.GetBool("unique") == true;
                bool isRobot = cold.Race?.IsRobot ?? false;
                if (isUnique && CharacterPresets.Find(rec?.StringId, rec?.BaseName ?? rec?.Name ?? cold.Name, true) is { } preset
                    && ProfileDiffersFromPreset(prof, preset, isRobot))
                {
                    if (VoiceRegistry.TryFind(preset.Voice, out var v)) prof.Voice = (VoiceArchetype)v.Index;
                    if (preset.Culture is { } c) prof.Culture = c;
                    if (preset.Warmth is { } w) prof.Warmth = w;
                    if (preset.Boldness is { } b) prof.Boldness = b;
                    if (preset.Pride is { } p) prof.Pride = p;
                    if (preset.Cadence is { } cd) prof.Cadence = cd;
                    if (prof.Rank != RankTier.Leader)
                        prof.Rank = preset.Rank ?? RankTier.Auto;
                    prof.Growth.Bands = 0;
                    if (preset.Traits.Count > 0)
                    {
                        var oldKnown = new Dictionary<string, (bool Known, int Progress)>(StringComparer.Ordinal);
                        for (int t = 0; t < prof.Traits.Count; t++)
                            oldKnown[prof.Traits[t].Id] = (prof.Traits[t].Known, prof.Traits[t].Progress);
                        prof.Traits.Clear();
                        for (int t = 0; t < preset.Traits.Count && prof.Traits.Count < 3; t++)
                        {
                            if (TraitCatalog.Find(preset.Traits[t]) is { } def && (!isRobot || !def.SkipRobots))
                            {
                                (bool Known, int Progress) prev = oldKnown.TryGetValue(def.Id, out var k) ? k : (false, 0);
                                prof.Traits.Add(new TraitEntry { Id = def.Id, Known = prev.Known, Progress = prev.Progress });
                            }
                        }
                    }
                    CharacterEditorHooks.ClearPresetOverrides(cold, keepRank: prof.Rank == RankTier.Leader);
                    if (prof.Rank != RankTier.Auto)
                        CharacterEditorHooks.SyncRankToLook(cold, prof.Rank);
                    _lastLookHash[lid] = CharacterEditorHooks.ComputeLookHash(cold);
                    patched++;
                }
            }
            Log($"Preset migration applied: silenced {silenced} non-speaking race character(s), updated {patched} unique character(s).");
        }
        else
        {
            Log("Preset migration declined by player: keeping existing character profiles.");
        }

        _presetRevision = CurrentPresetRevision;
        _pendingMigration = null;
        _dirty = true;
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
                int senderFac = NetPlay.SenderFaction(world, cmd);
                for (int i = 0; i < table.Next.Length; i++)
                {
                    if (!table.Next[i].Alive || table.Cold(i) is not { } c || SquadRegistry.IsAnimal(c)) continue;
                    if (senderFac >= 0 ? c.Faction != senderFac : !c.IsPlayer) continue;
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

    string FactionKeyOf(int faction)
        => faction >= 0 && faction < _data.Factions.Count && !string.IsNullOrEmpty(_data.Factions[faction].Id)
            ? _data.Factions[faction].Id
            : $"#{faction}";

    string SquadKeyOf(World world, int faction, int squadId)
    {
        if (squadId < 0 || world.Squads.Find(squadId) is not { Name.Length: > 0 } sq) return "";
        return $"{FactionKeyOf(faction)}|{sq.Name.Trim()}";
    }

    void ApplySetFactionBaseRank(World world, SetFactionBaseRankCommand cmd)
    {
        int faction = cmd.Faction;
        if (faction < 0)
        {
            int senderFac = NetPlay.SenderFaction(world, cmd);
            faction = senderFac >= 0 ? senderFac : world.Player.Faction;
        }
        if (faction < 0) return;
        RankTier safeRank = cmd.Rank == RankTier.Leader ? RankTier.Commander : cmd.Rank;
        string key = FactionKeyOf(faction);
        if (safeRank == RankTier.Auto) _factionBaseRank.Remove(key);
        else _factionBaseRank[key] = safeRank;
        _dirty = true;
        Log($"Set faction base rank for {FactionName(faction)} ({key}) to {safeRank}.");
    }

    void ApplySetSquadBaseRank(World world, SetSquadBaseRankCommand cmd)
    {
        if (cmd.SquadId < 0 || world.Squads.Find(cmd.SquadId) is not { Name.Length: > 0 } sq) return;
        RankTier safeRank = cmd.Rank == RankTier.Leader ? RankTier.Commander : cmd.Rank;
        string key = $"{FactionKeyOf(sq.Faction)}|{sq.Name.Trim()}";
        if (safeRank == RankTier.Auto) _squadBaseRank.Remove(key);
        else _squadBaseRank[key] = safeRank;
        _dirty = true;
        Log($"Set squad base rank for '{sq.Name}' ({key}) to {safeRank}.");
    }

    void ApplyRevealCharacterTraits(ulong lastingId)
    {
        if (!_profiles.TryGetValue(lastingId, out var p)) return;
        int count = p.RevealAllDetails();
        if (count > 0) _dirty = true;
        Log($"Revealed hidden personality details ({count} item(s)) on character #{lastingId}.");
    }

    /// <summary>
    /// Reveals every hidden personality detail and trait; from a joined player (<paramref name="onlyFaction"/> 0 or more),
    /// only on their own faction's characters.
    /// </summary>
    void ApplyRevealAllTraits(World world, int onlyFaction)
    {
        int count = 0;
        foreach (var (lid, p) in _profiles)
        {
            if (onlyFaction >= 0 && !IsOfFaction(world, lid, onlyFaction)) continue;
            count += p.RevealAllDetails();
        }
        if (count > 0) _dirty = true;
        Log($"Revealed hidden personality details ({count} item(s)) across {_profiles.Count} profile(s){(onlyFaction >= 0 ? $" of faction {onlyFaction}" : "")}.");
    }

    void ApplySetTrait(World world, SetTraitCommand cmd)
    {
        var table = world.Characters;
        CharacterId cid = cmd.Character;
        if (cid.IsNone)
        {
            int senderFac = NetPlay.SenderFaction(world, cmd);
            for (int i = 0; i < table.Next.Length; i++)
            {
                if (!table.Next[i].Alive || table.Cold(i) is not { } c || SquadRegistry.IsAnimal(c)) continue;
                if (senderFac >= 0 ? c.Faction != senderFac : !c.IsPlayer) continue;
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
            int senderFac = NetPlay.SenderFaction(world, cmd);
            // Fall back to first living non-animal player-faction humanoid of the sender's faction.
            for (int i = 0; i < table.Next.Length; i++)
            {
                if (!table.Next[i].Alive || table.Cold(i) is not { } c || SquadRegistry.IsAnimal(c)) continue;
                if (senderFac >= 0 ? c.Faction != senderFac : !c.IsPlayer) continue;
                speaker = table.IdOf(i);
                break;
            }
        }
        if (speaker.IsNone || !table.TryResolveNext(speaker, out int slot) || table.Cold(slot) is not { } cold || SquadRegistry.IsAnimal(cold))
            return;

        // Asked-for talk skips the usual pacing. From a joined player, at most once every few seconds per seat, so one player
        // cannot fill the server's speech with forced exchanges.
        if (NetPlay.SeatIdOf(world, cmd) is var seatId and > 0)
        {
            if (world.Tick - LastOf(_lastJoinedBanter, seatId) < JoinedBanterGapTicks) return;
            _lastJoinedBanter[seatId] = world.Tick;
        }
        StartGroupExchange(world, speaker, slot, cold, cmd.Topic, force: true);
    }

    // When each joined player's seat last asked for talk (not saved: a load starts them over, as the pacing does).
    readonly Dictionary<int, long> _lastJoinedBanter = [];
    const long JoinedBanterGapTicks = 90;

    void ApplyAdjustRegard(World world, AdjustRegardCommand cmd)
    {
        if (cmd.ObserverId == 0 || cmd.TargetId == 0 || cmd.ObserverId == cmd.TargetId) return;
        var bond = GetOrCreateBondUnchecked(cmd.ObserverId, cmd.TargetId);
        bond.Warmth = Math.Clamp(cmd.Warmth, -100, 100);
        bond.Trust = Math.Clamp(cmd.Trust, -100, 100);
        bond.Respect = Math.Clamp(cmd.Respect, -100, 100);
        bond.Acquainted = true;
        bond.LastInteractionHour = world.GameHours;
        _dirty = true;
        Log($"Set regard {cmd.ObserverId}->{cmd.TargetId}: {bond.RegardSummary()}");
    }

    void ApplyAddMemory(World world, AddMemoryCommand cmd)
    {
        if (cmd.ObserverId == 0 || cmd.TargetId == 0 || cmd.ObserverId == cmd.TargetId) return;
        var bond = GetOrCreateBondUnchecked(cmd.ObserverId, cmd.TargetId);
        bond.AddMemory(cmd.Kind, world.GameHours, cmd.Detail, strength: 6);
        if (cmd.Kind is not (MemoryKind.WitnessedCrime or MemoryKind.UnresolvedExchange))
            bond.Acquainted = true;
        bond.LastInteractionHour = world.GameHours;
        _dirty = true;
        Log($"Added memory {cmd.Kind} on {cmd.ObserverId}->{cmd.TargetId}");
    }

    #endregion

    #region SlowWorld & ambient exchanges

    /// <summary>
    /// What each part of the slow step costs, for the console's <c>lv perf</c>. Written only by the simulation thread: a few clock
    /// reads a tick, nothing else.
    /// </summary>
    internal static class Perf
    {
        public enum Part { Step, Speech, Scan, Bonds, Family, Town, Chatter, View }

        static readonly string[] s_names = ["slow step", "speech", "character scan", "bond decay", "family and romance", "town traits", "chatter", "view rebuild"];
        static readonly long[] s_count = new long[8];
        static readonly long[] s_ticks = new long[8];
        static readonly long[] s_worst = new long[8];

        public static long Now => System.Diagnostics.Stopwatch.GetTimestamp();

        /// <summary>Counts the time since <paramref name="since"/> toward <paramref name="part"/>; returns the clock, to time the next part from.</summary>
        public static long Add(Part part, long since)
        {
            long now = System.Diagnostics.Stopwatch.GetTimestamp();
            long took = now - since;
            int i = (int)part;
            s_count[i]++;
            s_ticks[i] += took;
            if (took > s_worst[i]) s_worst[i] = took;
            return now;
        }

        public static void Reset()
        {
            Array.Clear(s_count);
            Array.Clear(s_ticks);
            Array.Clear(s_worst);
        }

        public static string Report()
        {
            var text = new System.Text.StringBuilder();
            double perMs = 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            for (int i = 0; i < s_names.Length; i++)
            {
                long count = s_count[i];
                if (count == 0) continue;
                if (text.Length > 0) text.Append(" | ");
                text.Append(FormattableString.Invariant(
                    $"{s_names[i]}: {count} times, average {s_ticks[i] * perMs / count:0.000} ms, worst {s_worst[i] * perMs:0.000} ms"));
            }
            return text.Length > 0 ? text.ToString() : "nothing timed yet";
        }
    }

    public void SlowWorld(World world)
    {
        long started = Perf.Now;
        SlowStep(world);
        Perf.Add(Perf.Part.Step, started);
    }

    void SlowStep(World world)
    {
        long clock = Perf.Now;
        if (_deferredPairExchanges.Count > 0)
        {
            for (int i = 0; i < _deferredPairExchanges.Count; i++)
            {
                var (a, b, topic) = _deferredPairExchanges[i];
                ExecutePairExchangeIfNearby(world, a, b, topic);
            }
            _deferredPairExchanges.Clear();
        }
        if (_speech.Step(world, _dialogue, turn => RecordInterruptedExchange(world, turn))) _dirty = true;
        clock = Perf.Add(Perf.Part.Speech, clock);

        if (world.Tick % ScanEvery == 0)
        {
            ScanCharacters(world);
            clock = Perf.Add(Perf.Part.Scan, clock);
            if (!_initialKinStepDone)
            {
                _initialKinStepDone = true;
                StepKinshipAndSocialArcs(world);
                clock = Perf.Add(Perf.Part.Family, clock);
            }
            if (world.Tick % DecayEvery == 0)
            {
                DecayBonds(world);
                clock = Perf.Add(Perf.Part.Bonds, clock);
                StepKinshipAndSocialArcs(world);
                clock = Perf.Add(Perf.Part.Family, clock);
                if (FiefdomBridge.IsAttached)
                {
                    FiefdomBridge.StepTownTraits(world, this);
                    clock = Perf.Add(Perf.Part.Town, clock);
                }
            }
            if (world.Tick % ChatterEvery == 0)
            {
                TryAmbientChatter(world);
                Perf.Add(Perf.Part.Chatter, clock);
            }
        }

        if ((_dirty && world.Tick - _viewBuiltTick >= ViewChangedGap) || world.Tick % ViewRefreshEvery == 0)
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
        if (TryGetOrCreateBond(world, turn.SpeakerLastingId, turn.ListenerLastingId) is not { } b1
            || TryGetOrCreateBond(world, turn.ListenerLastingId, turn.SpeakerLastingId) is not { } b2)
            return;
        string detail = turn.Topic.ToString();
        b1.AddMemory(MemoryKind.UnresolvedExchange, world.GameHours, detail, strength: 5);
        b2.AddMemory(MemoryKind.UnresolvedExchange, world.GameHours, detail, strength: 5);
        _dirty = true;
        Log($"Recorded UnresolvedExchange ({detail}, tension {turn.Tension}) between {turn.SpeakerName} and {turn.ListenerName}.");
    }

    void ScanCharacters(World world)
    {
        var table = world.Characters;
        long tick = world.Tick;
        if (_firstSlowTick < 0) _firstSlowTick = tick;
        bool warmedUp = tick - _firstSlowTick >= 180;

        // Expire transient moods.
        if (_transientMoods.Count > 0)
        {
            List<ulong>? expired = null;
            foreach (var (lid, m) in _transientMoods)
                if (m.UntilTick <= tick) (expired ??= []).Add(lid);
            if (expired is not null)
                foreach (ulong lid in expired) _transientMoods.Remove(lid);
        }

        // Ensure player-faction humanoids have persistent profiles, cache deterministic names/sex for loaded named NPCs, and watch for shared road arrivals.
        if (!_migrationScanned)
            ScanPresetMigration(world);
        bool anyDeceased = _kinship.AnyDeceased;
        for (int i = 0; i < table.Next.Length; i++)
        {
            if (!table.Next[i].Alive || table.Cold(i) is not { } cold || SquadRegistry.IsAnimal(cold)) continue;
            // Someone the mod holds as dead is on their feet again (a cheat, a mod or the console brought them back): take the death back.
            if (anyDeceased && !cold.LastingId.IsNone && cold.Medical is { Dead: false } && _kinship.MarkRevived(cold.LastingId.Value))
            {
                Log($"{cold.Name} is alive again: no longer held as fallen.");
                _dirty = true;
            }
            if (!cold.LastingId.IsNone && IsNamedIndividual(cold))
            {
                ulong nLid = cold.LastingId.Value;
                if (!string.IsNullOrWhiteSpace(cold.Name))
                    _knownNames[nLid] = cold.Name;
                _knownSex[nLid] = ResolveKinSexOf(cold);
                _speciesCache[nLid] = ResolveSpeciesOf(cold);
                int nFac = EffectiveFactionOf(world, cold);
                if (nFac >= 0) _knownFaction[nLid] = nFac;
            }
            if (!cold.IsPlayer && !IsPlayed(world, cold.Faction)) continue;

            var cid = table.IdOf(i);
            ulong lid = world.LastingIds.GetOrGive(cid).Value;
            int cFac = EffectiveFactionOf(world, cold);
            if (cFac >= 0) _knownFaction[lid] = cFac;
            int pickedBase = CharacterEditorHooks.PickedBasePersonality(cold);
            if (pickedBase > 0 && cold.Personality != pickedBase)
                cold.Personality = pickedBase;
            _knownSex[lid] = ResolveKinSexOf(cold);
            _speciesCache[lid] = ResolveSpeciesOf(cold);
            EnsureProfile(world, lid, cold);

            // An enslavement hardens the friends who know of it, and close kin/partners swear a personal vendetta.
            if (_lastSlaveState.TryGetValue(lid, out byte wasSlave) && wasSlave != 1 && cold.SlaveState == 1)
            {
                HardenFriendsOf(world, lid);
                int slaverFac = cold.SlaveOwner >= 0 ? cold.SlaveOwner
                    : (_recentFight.TryGetValue(lid, out var srf) && tick - srf.Tick <= 3600 ? srf.EnemyFaction : -1);
                if (slaverFac >= 0)
                    RecordKinVendettaIfHarmByEnemy(world, lid, CanonicalName(cold, lid), slaverFac, VendettaCause.Enslaved);
            }
            _lastSlaveState[lid] = cold.SlaveState;

            // Detect entering a new settled town or village with nearby allies for SharedRoads memories (skipping initial load warm-up, ruins, nests, and bare outposts).
            var town = cold.StatusTown;
            if (warmedUp && _lastTown.TryGetValue(lid, out var prev) && prev != town && IsSettledTown(town))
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
                {
                    _combatEndedTick[lid] = tick;
                    // Came through a real fight still standing: bolder, more so after facing worse than 1.3 enemies each.
                    if (cold.Medical is { Dead: false, Incapacitated: false })
                        Grow(world, lid, i, PersonalityGrowth.Axis.Boldness, _fightOddsTenths.GetValueOrDefault(cold.Faction) > 13 ? 35 : 20);
                }
            }
            else if (warmedUp && _combatEndedTick.TryGetValue(lid, out long endedAt) && tick - endedAt >= 90)
            {
                _combatEndedTick.Remove(lid);
                if (tick - LastOf(_lastAfterBattleExchange, cold.Faction) >= AfterBattleCooldownTicks
                    && cold.Medical is { Dead: false, Incapacitated: false }
                    && StartGroupExchange(world, cid, i, cold, DialogueTopic.AfterBattle, force: false))
                {
                    _lastAfterBattleExchange[cold.Faction] = tick;
                }
            }
        }

        // After the exits above have read them: the odds of the fight in progress, or none.
        TrackFightOdds(world);
    }

    /// <summary>
    /// The worst odds each played faction's fighters face in the fight in progress: hostile fighters still on their feet within
    /// reach of that faction's fighters, per fighter, in tenths. One pass to group the fighters, then one per fighting faction
    /// (one in a game of one's own), only while a player character fights.
    /// </summary>
    void TrackFightOdds(World world)
    {
        var table = world.Characters;
        _fightScratch.Clear();
        for (int i = 0; i < table.Next.Length; i++)
        {
            if (!table.Next[i].Alive || table.Cold(i) is not { IsPlayer: true, InCombat: true } c || SquadRegistry.IsAnimal(c)) continue;
            if (c.Medical is { Incapacitated: true }) continue;
            var group = _fightScratch.GetValueOrDefault(c.Faction);
            _fightScratch[c.Faction] = (group.Mine + 1, group.Sum + table.Next[i].Position);
        }
        // A faction with nobody fighting any more has no odds.
        if (_fightOddsTenths.Count > 0)
        {
            _factionScratch.Clear();
            foreach (int faction in _fightOddsTenths.Keys)
                if (!_fightScratch.ContainsKey(faction)) _factionScratch.Add(faction);
            foreach (int faction in _factionScratch) _fightOddsTenths.Remove(faction);
        }
        foreach (var (faction, group) in _fightScratch)
        {
            var centre = group.Sum / group.Mine;
            int theirs = 0;
            for (int i = 0; i < table.Next.Length; i++)
            {
                if (!table.Next[i].Alive || table.Cold(i) is not { InCombat: true } c || c.Faction == faction) continue;
                if (c.Medical is { Incapacitated: true } || !_data.Relations.IsHostile(c.Faction, faction)) continue;
                if (Vector3.DistanceSquared(centre, table.Next[i].Position) > 600f * 600f) continue;
                theirs++;
            }
            _fightOddsTenths[faction] = Math.Max(_fightOddsTenths.GetValueOrDefault(faction), theirs * 10 / group.Mine);
        }
    }

    /// <summary>Whether <paramref name="faction"/> is played: the player's own, or any clan's on a server.</summary>
    internal static bool IsPlayed(World world, int faction) => NetPlay.IsPlayed(world, faction);

    /// <summary>The money of the played faction <paramref name="faction"/>; -1 for a faction nobody plays.</summary>
    internal static long MoneyOf(World world, int faction) => NetPlay.MoneyOf(world, faction);

    /// <summary>
    /// Whether the character <paramref name="lastingId"/> is on the played faction <paramref name="faction"/> (the
    /// engine's rule, <see cref="NetPlay.SideOf"/>, falling back to <see cref="_knownFaction"/> when unloaded or suspended).
    /// </summary>
    bool IsOfFaction(World world, ulong lastingId, int faction)
    {
        var cid = world.LastingIds.Find(new LastingId(lastingId));
        if (!cid.IsNone && world.Characters.TryResolveNext(cid, out int slot) && world.Characters.Cold(slot) is { } c)
            return NetPlay.SideOf(world, c) == faction;
        return _knownFaction.TryGetValue(lastingId, out int kf) && kf == faction && IsPlayed(world, kf);
    }

    /// <summary>
    /// The view for a snapshot (multiplayer: what joined players' inspectors show). The newest view, but a new one at most every
    /// <see cref="NetPlay.PublishEveryTicks"/> ticks, so chatter does not resend the whole view each tick. This machine's own
    /// interface reads <see cref="View"/> directly and is not held back.
    /// </summary>
    public object? Publish(World world)
    {
        // Nobody joined (a game of one's own, or a server before its first player): nothing to send.
        if (NetPlay.SeatCount(world) <= 1) return null;
        var view = View;
        if (_netView is null || _forceNetPublish || (!ReferenceEquals(view, _netView) && world.Tick - _netViewTick >= NetPlay.PublishEveryTicks))
        {
            _netView = view;
            _netViewTick = world.Tick;
            _forceNetPublish = false;
        }
        return _netView;
    }

    /// <summary>
    /// One lived event's growth for the player character <paramref name="lid"/> (in table slot <paramref name="slot"/>). When it
    /// carries an axis into a new band for the first time, squadmates close by remember seeing the change.
    /// </summary>
    void Grow(World world, ulong lid, int slot, PersonalityGrowth.Axis axis, int tenths)
    {
        if (!Settings.PersonalityGrowth || !_profiles.TryGetValue(lid, out var p)) return;
        _dirty = true;
        if (PersonalityGrowth.Nudge(p, axis, tenths) is not { } milestone) return;

        var kind = PersonalityGrowth.MemoryOf(milestone);
        var table = world.Characters;
        var pos = table.Next[slot].Position;
        int subjectFaction = table.Cold(slot)?.Faction ?? -1;
        int seen = 0;
        for (int i = 0; i < table.Next.Length; i++)
        {
            if (i == slot || !table.Next[i].Alive || table.Cold(i) is not { IsPlayer: true } ally || SquadRegistry.IsAnimal(ally)) continue;
            if (ally.Faction != subjectFaction) continue;
            if (Vector3.DistanceSquared(pos, table.Next[i].Position) > 220f * 220f) continue;
            if (ally.Medical is { Incapacitated: true }) continue;
            ulong aLid = world.LastingIds.GetOrGive(table.IdOf(i)).Value;
            if (aLid == lid) continue;
            EnsureProfile(world, aLid, ally);
            TryGetOrCreateBond(world, aLid, lid)?.AddMemory(kind, world.GameHours, "", strength: 5);
            seen++;
        }
        string name = table.Cold(slot) is { } who ? DialogueName(who, lid) : lid.ToString();
        Log($"{name}: {SharedMemory.Label(kind)} ({p.Summary()}); {seen} squadmates saw it.");
    }

    /// <summary>The friends of <paramref name="lid"/> (warmth 10 or more toward them, alive, the player's) harden at a loss.</summary>
    void HardenFriendsOf(World world, ulong lid)
    {
        var table = world.Characters;
        List<(ulong Lid, int Slot)>? friends = null;
        foreach (var ((obs, tgt), bond) in _bonds)
        {
            if (tgt != lid || obs == lid || bond.Warmth < 10) continue;
            var oc = world.LastingIds.Find(new LastingId(obs));
            if (oc.IsNone || !table.TryResolveNext(oc, out int os) || !table.Next[os].Alive || table.Cold(os) is not { IsPlayer: true }) continue;
            (friends ??= []).Add((obs, os));
        }
        if (friends is null) return;
        foreach (var (fLid, fSlot) in friends)
            Grow(world, fLid, fSlot, PersonalityGrowth.Axis.Warmth, -50);
    }

    void CreditRoadArrival(World world, ulong arrivalLid, int arrivalSlot, Vector3 at)
    {
        var table = world.Characters;
        var arrivalId = table.IdOf(arrivalSlot);
        int arrivalFaction = table.Cold(arrivalSlot)?.Faction ?? -1;
        ulong companionLid = 0;
        for (int i = 0; i < table.Next.Length; i++)
        {
            if (i == arrivalSlot || !table.Next[i].Alive || table.Cold(i) is not { IsPlayer: true } other || SquadRegistry.IsAnimal(other)) continue;
            if (other.Faction != arrivalFaction) continue;
            if (Vector3.DistanceSquared(at, table.Next[i].Position) > 180f * 180f) continue;
            ulong olid = world.LastingIds.GetOrGive(table.IdOf(i)).Value;
            if (olid == arrivalLid) continue;
            EnsureProfile(world, olid, other);

            var pairKey = arrivalLid < olid ? (arrivalLid, olid) : (olid, arrivalLid);
            bool creditRoad = !_recentRoadCredit.TryGetValue(pairKey, out double prevRoadHour)
                || world.GameHours - prevRoadHour >= 12.0;
            if (creditRoad)
            {
                _recentRoadCredit[pairKey] = world.GameHours;
                if (TryGetOrCreateBond(world, arrivalLid, olid) is { } b1)
                {
                    var mods1 = ModsFor(world, arrivalLid, olid);
                    int w1 = (mods1.ObserverCold || mods1.ClashScore >= 2) ? 0 : 1;
                    b1.ApplySignal(SignalClass.Cheap, dWarmth: w1, dTrust: 1, dRespect: 0, world.GameHours, signalTag: 2, mods: mods1);
                    b1.AddMemory(MemoryKind.SharedRoads, world.GameHours, "", strength: 2);
                }

                if (TryGetOrCreateBond(world, olid, arrivalLid) is { } b2)
                {
                    var mods2 = ModsFor(world, olid, arrivalLid);
                    int w2 = (mods2.ObserverCold || mods2.ClashScore >= 2) ? 0 : 1;
                    b2.ApplySignal(SignalClass.Cheap, dWarmth: w2, dTrust: 1, dRespect: 0, world.GameHours, signalTag: 2, mods: mods2);
                    b2.AddMemory(MemoryKind.SharedRoads, world.GameHours, "", strength: 2);
                }
                _dirty = true;
            }
            companionLid = olid;
        }
        if (companionLid != 0 && table.Cold(arrivalSlot) is { } arrivalCold && world.Tick - LastOf(_lastRoadExchange, arrivalCold.Faction) >= 1800)
        {
            if (StartGroupExchange(world, arrivalId, arrivalSlot, arrivalCold, DialogueTopic.RoadArrival, force: false))
                _lastRoadExchange[arrivalCold.Faction] = world.Tick;
        }
    }

    /// <summary>
    /// The quiet spell after the ambient exchange that started at <paramref name="lastTick"/>: anywhere from half to one and a
    /// half times the interval setting, drawn from the world seed and that tick, so chatter is spaced out on average but never
    /// on a fixed beat, and the same world always draws the same gaps.
    /// </summary>
    static long AmbientGapAfter(World world, long lastTick) => AmbientGap(world.Seed, lastTick, EffectiveAmbientCooldownTicks);

    internal static long AmbientGap(ulong seed, long lastTick, long average)
    {
        ulong h = Rng.Hash(seed, (ulong)lastTick, RollPurpose, 0x47415055UL);
        return average / 2 + Rng.Int(h, (int)average + 1);
    }

    void TryAmbientChatter(World world)
    {
        if (!Settings.AmbientChatterEnabled) return;
        var table = world.Characters;
        long tick = world.Tick;
        if (_firstSlowTick < 0 || tick - _firstSlowTick < 300) return;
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
            // This faction's people are talking already, or its quiet spell after the last exchange has not run out.
            long lastAmbient = LastOf(_lastAmbientExchange, cold.Faction);
            if (_speech.HasActiveChainFor(cold.Faction) || tick - lastAmbient < AmbientGapAfter(world, lastAmbient)) continue;

            var cid = table.IdOf(i);
            ulong lid = world.LastingIds.GetOrGive(cid).Value;
            if (_lastSpokeTick.TryGetValue(lid, out long last) && tick - last < EffectiveSpeakerCooldownTicks * 2) continue;
            if (_speech.HasPendingFor(cid)) continue;

            // Deterministically pick a chatter starter, modulated by social traits (Gossip/FastFriend/SilverTongue talk more; Loner rarely starts; Silent never starts).
            var prof = EnsureProfile(world, lid, cold);
            if (VoiceRegistry.Get(prof.Voice).Silent) continue;
            int chatterOdds = prof.HasTrait(TraitCatalog.Loner) ? 18
                : (prof.HasTrait(TraitCatalog.Gossip) || prof.HasTrait(TraitCatalog.FastFriend) || prof.HasTrait(TraitCatalog.SilverTongue)) ? 4
                : 6;
            ulong roll = Rng.Hash(world.Seed, lid, RollPurpose, (ulong)(tick / ChatterEvery) + 1000UL);
            if (Rng.Int(roll, chatterOdds) != 0) continue;

            if (StartGroupExchange(world, cid, i, cold, DialogueTopic.TavernChatter, force: false))
            {
                _lastAmbientExchange[cold.Faction] = tick;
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

    internal RankTier EffectiveRankTier(World world, CharacterCold cold, PersonalityProfile? prof)
    {
        if (prof is { Rank: not RankTier.Auto }) return prof.Rank;
        if (cold.SlaveState == 1) return RankTier.Slave;
        string sqKey = SquadKeyOf(world, cold.Faction, cold.SquadId);
        if (sqKey.Length > 0 && _squadBaseRank.TryGetValue(sqKey, out var sqRank) && sqRank != RankTier.Auto)
            return sqRank == RankTier.Leader ? RankTier.Commander : sqRank;
        string facKey = FactionKeyOf(cold.Faction);
        if (_factionBaseRank.TryGetValue(facKey, out var facRank) && facRank != RankTier.Auto)
            return facRank == RankTier.Leader ? RankTier.Commander : facRank;
        if (!IsPlayed(world, cold.Faction) && !string.IsNullOrEmpty(cold.RecordId) && _data.Db.Find(cold.RecordId) is { } rec && rec.GetBool("unique") && cold.Role == (int)SquadRole.Leader)
            return RankTier.Leader;
        if (!IsPlayed(world, cold.Faction) && cold.Role == (int)SquadRole.Leader) return RankTier.Officer;
        return RankTier.Member;
    }

    internal int EffectiveRank(World world, CharacterCold cold, PersonalityProfile? prof)
    {
        var tier = EffectiveRankTier(world, cold, prof);
        return tier == RankTier.Slave ? 0 : (int)tier;
    }

    bool IsSettledTown(CampaignTown town) =>
        !town.IsNone
        && town.Site >= 0
        && town.Site < _data.Sites.Count
        && _data.Sites[town.Site].Town.Type is Meitou.Data.Gameplay.TownType.Town or Meitou.Data.Gameplay.TownType.Village;

    static bool IsSlaveInExchange(CharacterCold? slaveCold, int slaveRank, CharacterCold? otherCold, int otherRank)
    {
        if (slaveRank != 0 || otherRank == 0 || slaveCold is null || otherCold is null) return false;
        if (slaveCold.SlaveState == 1 && slaveCold.SlaveOwner >= 0)
            return otherCold.Faction == slaveCold.SlaveOwner;
        return slaveCold.Faction == otherCold.Faction;
    }

    static bool IsScarRuleId(string ruleId) =>
        ruleId.StartsWith("scar_", StringComparison.Ordinal)
        || ruleId.Contains("_scar_", StringComparison.Ordinal)
        || ruleId.Contains("_sas_", StringComparison.Ordinal)
        || ruleId.Contains("_sws_", StringComparison.Ordinal)
        || ruleId.Contains("_sab_", StringComparison.Ordinal)
        || ruleId.Contains("_swb_", StringComparison.Ordinal)
        || ruleId.Contains("_sat_", StringComparison.Ordinal)
        || ruleId.Contains("_swt_", StringComparison.Ordinal)
        || ruleId.Contains("_sam_", StringComparison.Ordinal)
        || ruleId.Contains("_swm_", StringComparison.Ordinal)
        || ruleId.Contains("_sal_", StringComparison.Ordinal)
        || ruleId.Contains("_swl_", StringComparison.Ordinal);

    internal string FactionName(int faction) =>
        faction >= 0 && faction < _data.Factions.Count ? _data.Factions[faction].Name ?? "" : "";

    internal int FactionRelationOf(int a, int b)
    {
        if (a == b) return 100;
        if (!_data.Relations.Contains(a) || !_data.Relations.Contains(b)) return 0;
        return (int)MathF.Round(_data.Relations.Get(a, b));
    }

    /// <summary>
    /// Speaker's standing toward the local non-same-faction, non-player settlement's owning faction (or 0 in the wilds / own town).
    /// Used exclusively for territorial <c>faction.allied</c> and <c>faction.hostile</c> overlays so speaker-to-listener <c>FactionRelation</c> stays intact.
    /// </summary>
    internal int LocalTownStandingOf(World world, CharacterCold speakerCold, int townSite)
    {
        if (townSite >= 0 && townSite < _data.Sites.Count
            && _data.Sites[townSite].Town is { Faction.Length: > 0, Type: Meitou.Data.Gameplay.TownType.Town or Meitou.Data.Gameplay.TownType.Village or Meitou.Data.Gameplay.TownType.Outpost or Meitou.Data.Gameplay.TownType.SlaveCamp or Meitou.Data.Gameplay.TownType.Military or Meitou.Data.Gameplay.TownType.Prison } siteTown)
        {
            string townFacId = siteTown.Faction;
            int townFac = -1;
            for (int f = 0; f < _data.Factions.Count; f++)
            {
                if (string.Equals(_data.Factions[f].Id, townFacId, StringComparison.Ordinal))
                {
                    townFac = f;
                    break;
                }
            }
            if (townFac >= 0 && townFac != speakerCold.Faction && !IsPlayed(world, townFac))
                return FactionRelationOf(speakerCold.Faction, townFac);
        }
        return 0;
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
        ulong subjectLid = 0,
        string enemyName = "",
        bool subjectIsRobot = false,
        bool subjectIsFemale = false,
        int enemyFaction = -1)
    {
        if (!Settings.CombatBarksEnabled) return false;
        long tick = world.Tick;
        if (tick - LastOf(_lastCombatBarkGlobal, speakerCold.Faction) < EffectiveCombatBarkGlobalTicks) return false;
        if (!SpeechBridge.CanSpeakNow(world, speaker, _dialogue) || _speech.HasPendingFor(speaker)) return false;

        ulong speakerLid = world.LastingIds.GetOrGive(speaker).Value;
        if (_lastCombatBarkTick.TryGetValue(speakerLid, out long prev) && tick - prev < CombatBarkSpeakerCooldownTicks)
            return false;

        var profile = EnsureProfile(world, speakerLid, speakerCold);
        var voice = VoiceRegistry.Get(profile.Voice);
        if (voice.Silent) return false;
        if (topic == DialogueTopic.CombatTaunt && profile.Boldness < voice.TauntMinBoldness)
            return false;

        int myRank = EffectiveRank(world, speakerCold, profile);
        BondRecord? bond = subjectLid != 0 ? GetBond(speakerLid, subjectLid) : null;
        MoodKind mood = EffectiveMood(speakerLid, speakerCold);
        string speakerName = DialogueName(speakerCold, speakerLid);
        int barkEnemyFac = enemyFaction >= 0
            ? enemyFaction
            : (_recentFight.TryGetValue(speakerLid, out var brf) && tick - brf.Tick <= 900 ? brf.EnemyFaction : -1);
        CharacterCold? subjectCold = null;
        PersonalityProfile? subjectProf = null;
        if (subjectLid != 0)
        {
            var scid = world.LastingIds.Find(new LastingId(subjectLid));
            if (!scid.IsNone && world.Characters.TryResolveNext(scid, out int sslot))
                subjectCold = world.Characters.Cold(sslot);
            _profiles.TryGetValue(subjectLid, out subjectProf);
        }
        bool sameBarkFaction = subjectCold is null || subjectCold.Faction == speakerCold.Faction;
        int rankDelta = sameBarkFaction && subjectRank > 0 ? subjectRank - myRank : 0;
        var baseBarkCtx = BuildDialogueContext(
            world, speakerSlot, speakerCold, mood,
            listenerIsRobot: subjectIsRobot, isMedicReply: false, isBystanderReply: false, // a bark's "listener" is its subject
            factionRelation: 0, rankDelta: rankDelta, acquainted: true,
            speakerName: speakerName, subjectName: subjectName, subjectLostLimb: lostLimb,
            speakerIsSlave: myRank == 0, listenerIsSlave: false)
            with { EnemyName = enemyName, SubjectIsFemale = subjectIsFemale, SameFaction = sameBarkFaction };
        var ctx = EnrichSocialContext(world, speakerLid, speakerCold, profile, subjectLid, subjectCold, subjectProf, topic, barkEnemyFac, in baseBarkCtx);

        var budget = new ExchangeBudget();
        var turn = DialogueEngine.RenderTurn(
            world.Seed + (ulong)tick, speakerLid, RollPurpose, profile, mood,
            bond, AudienceEnvelope.Empty, "", topic, isReply: false,
            previousStance: TurnStance.Neutral, turnIndex: 0, budget, RecentOf(speakerLid), _globalRecentLines, ctx);

        _lastCombatBarkTick[speakerLid] = tick;
        _lastCombatBarkGlobal[speakerCold.Faction] = tick;
        var scheduled = new ScheduledTurn(
            tick, speaker, speakerLid, speakerName, profile.Voice, mood,
            CharacterId.None, subjectLid, subjectName, topic, turn.Text, turn.Tension, turn.Trace,
            Large: topic == DialogueTopic.AllyDown, Interrupting: true);
        _speech.QueueExchange(world, [scheduled], _dialogue, speakerCold.Faction);
        _dirty = true;
        return true;
    }

    /// <summary>For the words other languages fit to a person's sex (<see cref="SpokenLanguage"/>); false for nobody.</summary>
    static bool IsFemale(World world, CharacterId id) =>
        !id.IsNone && world.Characters.TryResolveNext(id, out int slot) && world.Characters.Cold(slot)?.Appearance?.Female == true;

    static string CanonicalName(CharacterCold cold, ulong lastingId) =>
        !string.IsNullOrWhiteSpace(cold.Name) ? cold.Name : $"#{lastingId}";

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
        // {town} and inTown apply only to settled towns and villages, never nests, ancient ruins, prisons, or bare outposts.
        string spokenTownName = townSite >= 0 && townSite < _data.Sites.Count
            && _data.Sites[townSite].Town is { Type: Meitou.Data.Gameplay.TownType.Town or Meitou.Data.Gameplay.TownType.Village } spokenTown
            ? spokenTown.ShownName()
            : "";
        bool inTown = spokenTownName.Length > 0;
        string? townName = spokenTownName.Length > 0 && townSite >= 0 && townSite < _data.Sites.Count ? _data.Sites[townSite].Town.Name : null;
        int localTownRel = LocalTownStandingOf(world, cold, townSite);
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

        string region = RegionKeyAt(hot.Position);
        // Money is the player's faction's: only its own people talk about it.
        string wealthTier = MoneyOf(world, cold.Faction) is var money && money >= 0 ? WorldPlaces.WealthTier(money) : "";
        CarryKind carry = CarriedKind(world, cold);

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
            Carry: carry,
            Region: region,
            WealthTier: wealthTier,
            IsSwimming: cold.WaterState >= 2,
            IsSneaking: cold.StealthExposure != default,
            IsWanted: cold.Bounties is { Any: true },
            IsExSlave: cold.SlaveState == 2,
            TownHeatTier: twr.TownHeatTier ?? "",
            ActiveHuntKind: twr.ActiveHuntKind ?? "",
            ActiveHunterName: twr.ActiveHunterName ?? "",
            ActiveRivalName: twr.ActiveRivalName ?? "",
            ActiveRivalPhase: twr.ActiveRivalPhase ?? "",
            TownName: spokenTownName,
            SpeakerRecordId: cold.RecordId ?? "",
            GameHours: world.GameHours,
            SpeakerIsFemale: cold.Appearance?.Female == true,
            LocalTownFactionRelation: localTownRel);
    }

    /// <summary>The region pool key (<c>situation.biome.&lt;key&gt;</c>) the packs give the region at <paramref name="at"/>; empty for none.</summary>
    string RegionKeyAt(Vector3 at)
    {
        if (WorldPlaces.RegionCount == 0 || _data.BiomeGroupAt(new Vector2(at.X, at.Z)) is not { } biomeId) return "";
        return WorldPlaces.RegionKey(biomeId, BiomeNameOf(biomeId), _data.Db.Find(biomeId)?.BaseName);
    }

    /// <summary>A BIOME_GROUP's name in the game's language, from its id; null for an id the data does not hold.</summary>
    string? BiomeNameOf(string biomeId)
    {
        _biomeNames ??= _data.Biomes is { } map
            ? map.Groups.GroupBy(g => g.Id).ToDictionary(g => g.Key, g => g.First().Name, StringComparer.Ordinal)
            : [];
        return _biomeNames.TryGetValue(biomeId, out string? name) ? name : null;
    }

    /// <summary>The game's own name for the region at <paramref name="at"/>, for the inspector; "none" outside every region.</summary>
    string RegionNameAt(Vector3 at)
    {
        if (_data.BiomeGroupAt(new Vector2(at.X, at.Z)) is not { } biomeId) return "none";
        return BiomeNameOf(biomeId) ?? biomeId;
    }

    /// <summary>
    /// Who <paramref name="carrier"/> carries: an ally (their own faction or an allied one), else someone with an unclaimed
    /// bounty, else a captive. Nobody, a body or an animal is <see cref="CarryKind.None"/>.
    /// </summary>
    CarryKind CarriedKind(World world, CharacterCold carrier)
    {
        if (carrier.Carrying.IsNone || !world.Characters.TryResolveNext(carrier.Carrying, out int s)) return CarryKind.None;
        if (world.Characters.Cold(s) is not { } carried || SquadRegistry.IsAnimal(carried) || carried.Medical is { Dead: true })
            return CarryKind.None;
        if (carried.Faction == carrier.Faction || FactionRelationOf(carrier.Faction, carried.Faction) >= 50) return CarryKind.Ally;
        return carried.Bounties is { Any: true } ? CarryKind.Bounty : CarryKind.Captive;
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
        CharacterId primaryListener = default,
        string deadName = "",
        bool deadIsFemale = false,
        SpokenCrime crime = SpokenCrime.None)
    {
        var table = world.Characters;
        long tick = world.Tick;
        ulong starterLid = world.LastingIds.GetOrGive(starter).Value;
        // The faction the starter last fought, named in fight-aftermath lines ({enemy}).
        string enemyName = topic == DialogueTopic.AfterBattle && _lastPersonEnemy.TryGetValue(starterLid, out int enemyFaction)
            && _recentFight.TryGetValue(starterLid, out var lastFight) && lastFight.EnemyFaction == enemyFaction
            ? FactionName(enemyFaction)
            : "";
        if (!force && _lastSpokeTick.TryGetValue(starterLid, out long last) && tick - last < EffectiveSpeakerCooldownTicks) return false;
        if (!force && (!SpeechBridge.CanSpeakNow(world, starter, _dialogue) || _speech.HasPendingFor(starter))) return false;

        var starterProfile = EnsureProfile(world, starterLid, starterCold);
        if (VoiceRegistry.Get(starterProfile.Voice).Silent) return false;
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
            _nearbyScratch.Add((olid, ocid, i, oName, table.Next[i].Position, other.Race?.IsRobot ?? false, oNamed, other.Faction, EffectiveRank(world, other, oProf)));
        }

        if (_nearbyScratch.Count == 0 && !force) return false;

        // Sort deterministically: explicit primary listener first (medic or crime culprit), then UnresolvedExchange, then a
        // per-exchange deterministic rotation among nearby listeners within earshot so the same nearest pair does not monopolize
        // every conversation in camp or formation.
        ulong pairSalt = world.Seed ^ ((ulong)tick * 0x9E3779B97F4A7C15UL) ^ starterLid;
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
            bool aNudged = _worldRomanceMode != RomanceMode.Off && _kinship.IsPairNudged(starterLid, a.LastingId, world.GameHours);
            bool bNudged = _worldRomanceMode != RomanceMode.Off && _kinship.IsPairNudged(starterLid, b.LastingId, world.GameHours);
            if (aNudged != bNudged) return aNudged ? -1 : 1;
            ulong ha = Rng.Hash(pairSalt, a.LastingId, RollPurpose, 0x50414952524F54UL);
            ulong hb = Rng.Hash(pairSalt, b.LastingId, RollPurpose, 0x50414952524F54UL);
            int cmp = ha.CompareTo(hb);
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
        int starterRank = EffectiveRank(world, starterCold, starterProfile);

        string firstListenerName = _nearbyScratch.Count > 0 ? _nearbyScratch[0].Name : "";
        CharacterId firstListenerId = _nearbyScratch.Count > 0 ? _nearbyScratch[0].Id : CharacterId.None;
        ulong firstListenerLid = _nearbyScratch.Count > 0 ? _nearbyScratch[0].LastingId : 0;
        bool firstListenerIsRobot = _nearbyScratch.Count > 0 && _nearbyScratch[0].IsRobot;
        bool firstListenerNamed = _nearbyScratch.Count > 0 && _nearbyScratch[0].IsNamed;
        int firstListenerFaction = _nearbyScratch.Count > 0 ? _nearbyScratch[0].Faction : starterCold.Faction;
        int firstListenerRank = _nearbyScratch.Count > 0 ? _nearbyScratch[0].Rank : starterRank;
        bool starterSameFaction = starterCold.Faction == firstListenerFaction;
        BondRecord? starterBond = (starterNamed && firstListenerNamed && firstListenerLid != 0) ? GetBond(starterLid, firstListenerLid) : null;
        bool starterKnowsListenerName = starterSameFaction
            || PairShareKinOrRomance(starterLid, firstListenerLid)
            || BondImpliesAcquainted(starterBond);
        bool starterAcquainted = starterKnowsListenerName || !starterNamed || !firstListenerNamed;
        int starterFacRel = FactionRelationOf(starterCold.Faction, firstListenerFaction);
        int starterRankDelta = starterSameFaction ? firstListenerRank - starterRank : 0;
        MoodKind starterMood = EffectiveMood(starterLid, starterCold);
        AudienceEnvelope starterAudience = ComputeAudienceEnvelope(starterLid, starterLid);
        int activeEnemyFac = topic == DialogueTopic.AfterBattle && _lastPersonEnemy.TryGetValue(starterLid, out int ef0) ? ef0 : -1;
        CharacterCold? firstListenerCold = _nearbyScratch.Count > 0 ? table.Cold(_nearbyScratch[0].Slot) : null;
        PersonalityProfile? firstListenerProf = firstListenerLid != 0 && _profiles.TryGetValue(firstListenerLid, out var flp) ? flp : null;
        bool starterIsSlave = IsSlaveInExchange(starterCold, starterRank, firstListenerCold, firstListenerRank);
        bool firstListenerIsSlave = IsSlaveInExchange(firstListenerCold, firstListenerRank, starterCold, starterRank);
        var baseStarterCtx = BuildDialogueContext(
            world, starterSlot, starterCold, starterMood,
            listenerIsRobot: firstListenerIsRobot, isMedicReply: false, isBystanderReply: false,
            factionRelation: starterFacRel, rankDelta: starterRankDelta,
            acquainted: starterAcquainted, speakerName: starterName,
            subjectName: "", subjectLostLimb: false,
            speakerIsSlave: starterIsSlave, listenerIsSlave: firstListenerIsSlave)
            with { EnemyName = enemyName, DeadName = deadName, DeadIsFemale = deadIsFemale, Crime = crime, ListenerId = firstListenerLid, ListenerIsFemale = IsFemale(world, firstListenerId), SameFaction = starterSameFaction, AnsweringUnresolved = true, KnowsListener = starterKnowsListenerName };
        var starterCtx = EnrichSocialContext(world, starterLid, starterCold, starterProfile, firstListenerLid, firstListenerCold, firstListenerProf, topic, activeEnemyFac, in baseStarterCtx);

        // Propagate any resolved deceased name across the entire Grief exchange so reply speakers mourn the exact same person.
        if (topic == DialogueTopic.Grief && deadName.Length == 0)
        {
            if (starterBond?.PickMemoryFor(topic, world.Seed + (ulong)tick, starterLid, 0) is { Detail.Length: > 0 } gMem)
            {
                deadName = gMem.Detail;
                deadIsFemale = string.Equals(deadName, starterCtx.RememberedKinName, StringComparison.OrdinalIgnoreCase)
                    ? starterCtx.RememberedKinIsFemale
                    : (starterCtx.LookupFemaleByName?.Invoke(deadName) ?? deadIsFemale);
            }
            else if (starterCtx.RememberedKinName.Length > 0)
            {
                deadName = starterCtx.RememberedKinName;
                deadIsFemale = starterCtx.RememberedKinIsFemale;
            }
            if (deadName.Length > 0)
                starterCtx = starterCtx with { DeadName = deadName, DeadIsFemale = deadIsFemale };
        }

        string starterListenerName = starterKnowsListenerName ? firstListenerName : "";
        RenderedTurn turn0 = DialogueEngine.RenderTurn(
            world.Seed + (ulong)tick, starterLid, RollPurpose, starterProfile, starterMood,
            starterBond, starterAudience, starterListenerName, topic, isReply: false,
            previousStance: TurnStance.Neutral, turnIndex: 0, budget, RecentOf(starterLid), _globalRecentLines, starterCtx);
        if (activeEnemyFac >= 0 && starterCtx.HasVendetta && turn0.Trace.Contains("vendetta:", StringComparison.Ordinal))
        {
            if (_kinship.MarkVendettaAvenged(starterLid, activeEnemyFac))
                _dirty = true;
        }
        if (turn0.ConsumedUnresolvedMemory && starterBond is not null)
            starterBond.RemoveMemory(MemoryKind.UnresolvedExchange);
        if (turn0.ConsumedApology && starterBond is not null)
        {
            starterBond.RemoveMemory(MemoryKind.SnappedAtAlly);
            if (TryGetOrCreateBond(world, firstListenerLid, starterLid) is { } targetBond)
                targetBond.ApplySignal(SignalClass.Costly, 2, 2, 1, world.GameHours, graceWarmth: 10, graceTrust: 6, signalTag: 19, mods: ModsFor(world, firstListenerLid, starterLid));
            _dirty = true;
        }
        else if (turn0.Stance is TurnStance.Accusing or TurnStance.Grumbling
            && turn0.Tension >= 40
            && starterBond is { Warmth: >= 20 }
            && starterProfile.GetCurrentAnger(world.GameHours) >= 25
            && starterProfile.ProvocationTargetId != firstListenerLid)
        {
            starterBond.AddMemory(MemoryKind.SnappedAtAlly, world.GameHours, firstListenerName, strength: 5);
            _dirty = true;
        }
        if (!string.IsNullOrEmpty(turn0.ActedTraitId))
            NoteTraitActed(starterLid, turn0.ActedTraitId, steps: 1);
        if (starterCtx.IsHungry && !starterCtx.IsRobot && starterProfile.AcquireScar(FormativeScarKind.StarvationScarred, starterCtx.TownName, world.GameHours))
            _dirty = true;
        if (starterProfile.NoteExchangeHeard(IsScarRuleId(turn0.RuleId)))
            _dirty = true;

        string logStarterName = starterName.Length > 0 ? starterName : starterCold.Name;
        turns.Add(new ScheduledTurn(tick, starter, starterLid, logStarterName, starterProfile.Voice, starterMood,
            firstListenerId, firstListenerLid, firstListenerName, topic, turn0.Text, turn0.Tension, turn0.Trace));
        _lastSpokeTick[starterLid] = tick;

        // Track group-wide social traits (Peacemaker / Gossip / Troublemaker) present in earshot.
        bool hasPeacemaker = starterProfile.HasTrait(TraitCatalog.Peacemaker);
        ulong peacemakerLid = hasPeacemaker ? starterLid : 0;
        bool hasGossip = starterProfile.HasTrait(TraitCatalog.Gossip);
        ulong gossipLid = hasGossip ? starterLid : 0;

        // Natural exchange length: first-meeting introductions stay strictly two-party (starter + primary listener);
        // healing and crime allow medic/culprit plus at most one bystander; casual/aftermath chatter favors crisp 2-person
        // exchanges (70%) with an occasional 3-person chime-in (30%) so conversations never drift into 4-way broken telephone.
        int maxReplies;
        if (turn0.HeldBackIntro)
            maxReplies = 0;
        else if (turn0.IntroducedSelf || !starterAcquainted)
            maxReplies = 1;
        else if (topic is DialogueTopic.PatchingUp or DialogueTopic.CrimeReaction)
            maxReplies = 2;
        else
            maxReplies = (Rng.Hash(world.Seed, starterLid, RollPurpose, (ulong)tick ^ 0x5245504C454EUL) % 100UL) < 70UL ? 1 : 2;
        int replies = Math.Min(maxReplies, _nearbyScratch.Count);
        for (int r = 0; r < replies; r++)
        {
            var pScan = _nearbyScratch[r];
            if (table.Cold(pScan.Slot) is not { } pCold) continue;
            var pProf = EnsureProfile(world, pScan.LastingId, pCold);
            if (!hasPeacemaker && pProf.HasTrait(TraitCatalog.Peacemaker))
            {
                hasPeacemaker = true;
                peacemakerLid = pScan.LastingId;
            }
            if (!hasGossip && pProf.HasTrait(TraitCatalog.Gossip))
            {
                hasGossip = true;
                gossipLid = pScan.LastingId;
            }
        }

        // Opener social ripple (friction, harsh slave treatment, accusing/grumbling openers, mask strain).
        if (firstListenerLid != 0)
            ApplyTurnSocialRipple(world, starterLid, starterProfile, firstListenerLid, turn0,
                starterIsSlave, firstListenerIsSlave, hasPeacemaker);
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
            if (VoiceRegistry.Get(peerProfile.Voice).Silent) continue;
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
            bool peerSameFaction = peer.Faction == targetFaction;
            bool peerKnowsTargetName = peerSameFaction
                || (r == 0 && turn0.IntroducedSelf)
                || PairShareKinOrRomance(peer.LastingId, targetLid)
                || BondImpliesAcquainted(peerBond);
            // Step 0b (intro.reply) on reply turns only runs when r == 0 is answering Turn 0's self-introduction.
            bool peerAcquainted = !(r == 0 && turn0.IntroducedSelf);
            int peerFacRel = FactionRelationOf(peer.Faction, targetFaction);
            int peerRankDelta = peerSameFaction ? targetRank - peer.Rank : 0;
            AudienceEnvelope peerAudience = ComputeAudienceEnvelope(peer.LastingId, starterLid);
            CharacterCold? targetCold = !targetId.IsNone && table.TryResolveNext(targetId, out int tgtSlotResolved) ? table.Cold(tgtSlotResolved) : null;
            PersonalityProfile? targetProf = targetLid != 0 && _profiles.TryGetValue(targetLid, out var tp) ? tp : null;
            bool peerIsSlave = IsSlaveInExchange(peerCold, peer.Rank, targetCold, targetRank);
            bool targetIsSlave = IsSlaveInExchange(targetCold, targetRank, peerCold, peer.Rank);
            var basePeerCtx = BuildDialogueContext(
                world, peer.Slot, peerCold, peerMood,
                listenerIsRobot: targetIsRobot, isMedicReply: isMedicReply, isBystanderReply: isBystanderReply,
                factionRelation: peerFacRel,
                rankDelta: peerRankDelta,
                acquainted: peerAcquainted, speakerName: peer.Name,
                subjectName: "", subjectLostLimb: false,
                speakerIsSlave: peerIsSlave, listenerIsSlave: targetIsSlave)
                with { EnemyName = enemyName, DeadName = deadName, DeadIsFemale = deadIsFemale, Crime = crime, ListenerId = targetLid, ListenerIsFemale = IsFemale(world, targetId), SameFaction = peerSameFaction, AnsweringUnresolved = r == 0 && turn0.ConsumedUnresolvedMemory, KnowsListener = peerKnowsTargetName };
            var peerCtx = EnrichSocialContext(world, peer.LastingId, peerCold, peerProfile, targetLid, targetCold, targetProf, topic, activeEnemyFac, in basePeerCtx);

            string replyListenerName = peerKnowsTargetName ? targetName : "";
            RenderedTurn reply = DialogueEngine.RenderTurn(
                world.Seed + (ulong)tick, peer.LastingId, RollPurpose, peerProfile, peerMood,
                peerBond, peerAudience, replyListenerName, topic, isReply: true,
                previousStance: currentStance, turnIndex: r + 1, budget, RecentOf(peer.LastingId), _globalRecentLines, peerCtx);
            if (reply.ConsumedUnresolvedMemory && peerBond is not null)
                peerBond.RemoveMemory(MemoryKind.UnresolvedExchange);
            if (reply.ConsumedApology && peerBond is not null)
            {
                peerBond.RemoveMemory(MemoryKind.SnappedAtAlly);
                if (TryGetOrCreateBond(world, targetLid, peer.LastingId) is { } targetBond)
                    targetBond.ApplySignal(SignalClass.Costly, 2, 2, 1, world.GameHours, graceWarmth: 10, graceTrust: 6, signalTag: 19, mods: ModsFor(world, targetLid, peer.LastingId));
                _dirty = true;
            }
            else if (reply.Stance is TurnStance.Accusing or TurnStance.Grumbling
                && reply.Tension >= 40
                && peerBond is { Warmth: >= 20 }
                && peerProfile.GetCurrentAnger(world.GameHours) >= 25
                && peerProfile.ProvocationTargetId != targetLid)
            {
                peerBond.AddMemory(MemoryKind.SnappedAtAlly, world.GameHours, targetName, strength: 5);
                _dirty = true;
            }
            if (reply.IntroducedSelf && TryGetOrCreateBond(world, peer.LastingId, targetLid) is { } rb1
                && TryGetOrCreateBond(world, targetLid, peer.LastingId) is { } rb2)
            {
                rb1.Acquainted = true;
                rb2.Acquainted = true;
                _dirty = true;
            }
            if (!string.IsNullOrEmpty(reply.ActedTraitId))
                NoteTraitActed(peer.LastingId, reply.ActedTraitId, steps: 1);
            if (peerCtx.IsHungry && !peerCtx.IsRobot && peerProfile.AcquireScar(FormativeScarKind.StarvationScarred, peerCtx.TownName, world.GameHours))
                _dirty = true;
            if (peerProfile.NoteExchangeHeard(IsScarRuleId(reply.RuleId)))
                _dirty = true;

            int adjTension = hasPeacemaker ? Math.Max(0, reply.Tension - 12) : reply.Tension;
            string logPeerName = peer.Name.Length > 0 ? peer.Name : peerCold.Name;
            turns.Add(new ScheduledTurn(tick + TurnSpacingTicks * (r + 1), peer.Id, peer.LastingId, logPeerName, peerProfile.Voice, peerMood,
                targetId, targetLid, targetName, topic, reply.Text, adjTension, reply.Trace));
            _lastSpokeTick[peer.LastingId] = tick + TurnSpacingTicks * (r + 1);

            bool isSilentReply = reply.Trace.Contains("act:ConspicuousSilence", StringComparison.Ordinal)
                || reply.RuleId.StartsWith("silence_", StringComparison.Ordinal);

            // Social ripple from the exchange (gated by TryGetOrCreateBond so nameless generic NPCs never form bonds;
            // silent beats never penalize warmth or provoke verbal counter-arguments from a third speaker).
            if (!isSilentReply)
            {
                ApplyTurnSocialRipple(world, peer.LastingId, peerProfile, targetLid, reply,
                    peerIsSlave, targetIsSlave, hasPeacemaker);
            }
            else
            {
                break;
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

        if (turn0.IntroducedSelf && firstListenerLid != 0
            && TryGetOrCreateBond(world, starterLid, firstListenerLid) is { } ib1
            && TryGetOrCreateBond(world, firstListenerLid, starterLid) is { } ib2)
        {
            ib1.Acquainted = true;
            ib2.Acquainted = true;
            _dirty = true;
        }
        if (turn0.ConsumedUnresolvedMemory && firstListenerLid != 0
            && GetBond(firstListenerLid, starterLid) is { } revUnresBond)
        {
            revUnresBond.RemoveMemory(MemoryKind.UnresolvedExchange);
            _dirty = true;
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

        _speech.QueueExchange(world, turns, _dialogue, starterCold.Faction);
        _dirty = true;
        Log($"Queued {topic} exchange ({turns.Count} turns) starting with {starterCold.Name}: \"{turn0.Text}\" [{turn0.Trace}]");
        return true;
    }

    static bool BondImpliesAcquainted(BondRecord? b)
    {
        if (b is null) return false;
        if (b.Acquainted
            || b.Warmth > 0 || b.Trust > 0 || b.Respect > 0
            || b.GraceWarmth > 0 || b.GraceTrust > 0 || b.GraceRespect > 0)
            return true;
        for (int i = 0; i < b.Memories.Count; i++)
        {
            if (b.Memories[i].Kind is not (MemoryKind.WitnessedCrime or MemoryKind.UnresolvedExchange))
                return true;
        }
        return false;
    }

    bool PairShareKinOrRomance(ulong a, ulong b)
        => a != 0 && b != 0 && a != b
            && (_kinship.Resolve(a, b).Any || _kinship.GetRomanceStage(a, b) != RomanceStage.None);

    /// <summary>
    /// Applies directional bond ripples for one spoken turn (opener or reply): warm reassurance, accusations, grumbling,
    /// harsh slave treatment, authority mask strain/defiance, cold/abrasive temperament bite, and personality clashes so
    /// incompatible characters can genuinely cool on or dislike one another over time.
    /// </summary>
    void ApplyTurnSocialRipple(
        World world,
        ulong speakerLid,
        PersonalityProfile speakerProfile,
        ulong targetLid,
        RenderedTurn turn,
        bool speakerIsSlave,
        bool targetIsSlave,
        bool hasPeacemaker)
    {
        if (speakerLid == 0 || targetLid == 0 || speakerLid == targetLid) return;
        _profiles.TryGetValue(targetLid, out var targetProfile);

        var tgtToSpkMods = ModsFor(world, targetLid, speakerLid);
        var spkToTgtMods = ModsFor(world, speakerLid, targetLid);
        if (ApplyTurnSocialRippleCore(
            speakerProfile, targetProfile, tgtToSpkMods, spkToTgtMods, turn,
            speakerIsSlave, targetIsSlave, hasPeacemaker, world.GameHours,
            getTargetToSpeaker: () => GetBond(targetLid, speakerLid),
            getOrCreateTargetToSpeaker: () => TryGetOrCreateBond(world, targetLid, speakerLid),
            getOrCreateSpeakerToTarget: () => TryGetOrCreateBond(world, speakerLid, targetLid),
            noteTraitActed: (isTarget, traitId) => NoteTraitActed(isTarget ? targetLid : speakerLid, traitId, steps: 1)))
        {
            _dirty = true;
        }
    }

    internal static bool ApplyTurnSocialRippleCore(
        PersonalityProfile speakerProfile,
        PersonalityProfile? targetProfile,
        in SocialSignalModifiers tgtToSpkMods,
        in SocialSignalModifiers spkToTgtMods,
        RenderedTurn turn,
        bool speakerIsSlave,
        bool targetIsSlave,
        bool hasPeacemaker,
        double gameHours,
        Func<BondRecord?> getTargetToSpeaker,
        Func<BondRecord?> getOrCreateTargetToSpeaker,
        Func<BondRecord?> getOrCreateSpeakerToTarget,
        Action<bool, string>? noteTraitActed = null)
    {
        int clash = tgtToSpkMods.ClashScore;
        int spkClash = spkToTgtMods.ClashScore;
        int peaceEase = hasPeacemaker ? 1 : 0;
        bool changed = false;

        bool harshToSlave = targetIsSlave && !speakerIsSlave && turn.Trace.Contains("rank:ToSlave", StringComparison.Ordinal)
            && !speakerProfile.HasTrait(TraitCatalog.SoftHearted)
            && !speakerProfile.HasTrait(TraitCatalog.Forgiving)
            && !speakerProfile.HasTrait(TraitCatalog.Peacemaker)
            && speakerProfile.Warmth < 25;
        bool maskDefiance = turn.Trace.Contains("mask:Defiance", StringComparison.Ordinal);
        bool maskCompliance = turn.Trace.Contains("mask:Compliance", StringComparison.Ordinal);

        if (harshToSlave)
        {
            if (getOrCreateTargetToSpeaker() is { } slaveBond)
            {
                slaveBond.ApplySignal(SignalClass.Cheap, -3, -2, -1, gameHours, signalTag: 6, mods: tgtToSpkMods);
                changed = true;
            }
            if (speakerProfile.Warmth <= -25 && getOrCreateSpeakerToTarget() is { } masterBond)
            {
                masterBond.ApplySignal(SignalClass.Cheap, -1, 0, 0, gameHours, signalTag: 6, mods: spkToTgtMods);
                changed = true;
            }
            return changed;
        }

        if (maskDefiance || maskCompliance)
        {
            if (getOrCreateSpeakerToTarget() is { } subBond)
            {
                subBond.ApplySignal(SignalClass.Cheap, -2, -1, -2, gameHours, signalTag: 7, mods: spkToTgtMods);
                changed = true;
            }
            if (maskDefiance && getOrCreateTargetToSpeaker() is { } supBond)
            {
                supBond.ApplySignal(SignalClass.Cheap, -2, -2, -1, gameHours, signalTag: 7, mods: tgtToSpkMods);
                changed = true;
            }
            return changed;
        }

        if (turn.Stance == TurnStance.Accusing)
        {
            int wDrop = (speakerProfile.HasTrait(TraitCatalog.Troublemaker) || speakerProfile.HasTrait(TraitCatalog.GrudgeHolder)) ? -4 : -3;
            wDrop = Math.Min(-1, wDrop + peaceEase);
            if (getOrCreateTargetToSpeaker() is { } negBond)
            {
                negBond.ApplySignal(SignalClass.Cheap, wDrop, -3, -1, gameHours, signalTag: 4, mods: tgtToSpkMods);
                changed = true;
            }
            if (getOrCreateSpeakerToTarget() is { } spkNeg)
            {
                spkNeg.ApplySignal(SignalClass.Cheap, -2, -2, 0, gameHours, signalTag: 4, mods: spkToTgtMods);
                changed = true;
            }
            if (speakerProfile.HasTrait(TraitCatalog.Troublemaker))
                noteTraitActed?.Invoke(false, TraitCatalog.Troublemaker);
            if (targetProfile is not null && targetProfile.HasTrait(TraitCatalog.GrudgeHolder))
                noteTraitActed?.Invoke(true, TraitCatalog.GrudgeHolder);
        }
        else if (turn.Stance == TurnStance.Grumbling)
        {
            bool biting = turn.Tension >= 20 || speakerProfile.Warmth <= -25 || speakerProfile.BasePersonality == StockPersonality.Cruel
                || speakerProfile.HasTrait(TraitCatalog.Strict) || speakerProfile.HasTrait(TraitCatalog.Troublemaker) || clash >= 2;
            if (biting)
            {
                int wDrop = Math.Min(-1, -2 + peaceEase);
                if (getOrCreateTargetToSpeaker() is { } grBond)
                {
                    grBond.ApplySignal(SignalClass.Cheap, wDrop, -1, 0, gameHours, signalTag: 8, mods: tgtToSpkMods);
                    changed = true;
                }
                if (spkClash >= 2 && getOrCreateSpeakerToTarget() is { } spkGr)
                {
                    spkGr.ApplySignal(SignalClass.Cheap, -1, 0, 0, gameHours, signalTag: 8, mods: spkToTgtMods);
                    changed = true;
                }
            }
        }
        else if (turn.Stance == TurnStance.Wary)
        {
            if (clash >= 2 || speakerProfile.HasTrait(TraitCatalog.Paranoid) || speakerProfile.HasTrait(TraitCatalog.Cynical))
            {
                if (getOrCreateTargetToSpeaker() is { } waryBond)
                {
                    waryBond.ApplySignal(SignalClass.Cheap, -1, -2, 0, gameHours, signalTag: 9, mods: tgtToSpkMods);
                    changed = true;
                }
            }
            if (speakerProfile.HasTrait(TraitCatalog.Paranoid)) noteTraitActed?.Invoke(false, TraitCatalog.Paranoid);
            if (speakerProfile.HasTrait(TraitCatalog.Cynical)) noteTraitActed?.Invoke(false, TraitCatalog.Cynical);
            if (speakerProfile.HasTrait(TraitCatalog.Cliquish)) noteTraitActed?.Invoke(false, TraitCatalog.Cliquish);
        }
        else if (turn.Stance == TurnStance.Reassuring && clash <= 1 && !spkToTgtMods.ObserverHarsh)
        {
            // For clash == 1, read an existing bond first so we never create a phantom zero-bond when IsProvenBond is false.
            BondRecord? posBond = clash == 0
                ? getOrCreateTargetToSpeaker()
                : (getTargetToSpeaker() is { IsProvenBond: true } existing ? existing : null);
            if (posBond is not null)
            {
                posBond.ApplySignal(SignalClass.Cheap, 1, 1, 0, gameHours, signalTag: 3, mods: tgtToSpkMods);
                if (speakerProfile.HasTrait(TraitCatalog.WellLiked)) noteTraitActed?.Invoke(false, TraitCatalog.WellLiked);
                if (speakerProfile.HasTrait(TraitCatalog.SilverTongue)) noteTraitActed?.Invoke(false, TraitCatalog.SilverTongue);
                if (targetProfile is not null)
                {
                    if (targetProfile.HasTrait(TraitCatalog.FastFriend)) noteTraitActed?.Invoke(true, TraitCatalog.FastFriend);
                    if (targetProfile.HasTrait(TraitCatalog.Gullible)) noteTraitActed?.Invoke(true, TraitCatalog.Gullible);
                }
                changed = true;
            }
        }

        // Ongoing personality-clash friction and abrasive-speaker chill:
        // Never drain warmth on reassuring or somber (grief) turns. Mild rubs (clash == 1) only surface on genuinely
        // abrasive/bragging/tense turns before IsProvenBond holds; deep incompatibilities (clash >= 2) rub on any
        // non-supportive turn without double-hitting both sides per line.
        bool supportiveOrGrief = turn.Stance is TurnStance.Reassuring or TurnStance.Somber;
        bool rubApplied = false;
        if (clash >= 2 && !supportiveOrGrief)
        {
            int rub = Math.Min(-1, -(clash - 1) + peaceEase);
            if (getOrCreateTargetToSpeaker() is { } cb1)
            {
                cb1.ApplySignal(SignalClass.Cheap, rub, -1, 0, gameHours, signalTag: 20, mods: tgtToSpkMods);
                rubApplied = true;
                changed = true;
            }
        }
        else if (clash == 1 && !supportiveOrGrief)
        {
            bool abrasiveTurn = turn.Stance is TurnStance.Accusing or TurnStance.Grumbling or TurnStance.Bragging
                || turn.Tension >= 20;
            if (abrasiveTurn && peaceEase == 0)
            {
                var existing = getTargetToSpeaker();
                if (existing is null || !existing.IsProvenBond)
                {
                    if ((existing ?? getOrCreateTargetToSpeaker()) is { } cb1)
                    {
                        cb1.ApplySignal(SignalClass.Cheap, -1, 0, 0, gameHours, signalTag: 20, mods: tgtToSpkMods);
                        rubApplied = true;
                        changed = true;
                    }
                }
            }
        }
        if (!rubApplied
            && (speakerProfile.Warmth <= -40 || speakerProfile.BasePersonality == StockPersonality.Cruel)
            && !supportiveOrGrief
            && targetProfile is not null
            && !targetProfile.HasTrait(TraitCatalog.Forgiving)
            && !targetProfile.HasTrait(TraitCatalog.Deferential))
        {
            if (getOrCreateTargetToSpeaker() is { } chillBond)
            {
                chillBond.ApplySignal(SignalClass.Cheap, -1, 0, 0, gameHours, signalTag: 21, mods: tgtToSpkMods);
                changed = true;
            }
        }
        return changed;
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
        if (IsNamedIndividual(cold) && !string.IsNullOrWhiteSpace(cold.Name))
            _knownNames[lid] = cold.Name;
        int eFac = EffectiveFactionOf(world, cold);
        if (eFac >= 0) _knownFaction[lid] = eFac;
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
        int pickedBase = CharacterEditorHooks.PickedBasePersonality(cold);
        int basePers = pickedBase > 0 ? pickedBase : (!cid.IsNone ? Personality.Of(world, _data.Db, cid, cold, factionId) : -1);
        if (pickedBase == 0)
        {
            int inferred = CharacterEditorHooks.InferCompatibleBasePersonality(cold, basePers);
            if (inferred > 0)
            {
                basePers = inferred;
                cold.Personality = inferred;
            }
        }
        string? raceBaseName = cold.Race is { } race ? _data.Db.Find(race.StringId)?.BaseName : null;
        string? factionBaseName = !string.IsNullOrEmpty(factionId) ? _data.Db.Find(factionId)?.BaseName : null;
        var culture = PersonalityProfile.DetectCulture(cold.Race, factionName, raceBaseName, factionId, factionBaseName);
        var rec = !string.IsNullOrEmpty(cold.RecordId) ? _data.Db.Find(cold.RecordId) : null;
        bool isUnique = rec?.GetBool("unique") == true;
        bool isSilentRace = VoiceRegistry.IsSilentRace(cold.Race, raceBaseName);
        var rolled = PersonalityProfile.RollForCharacter(world.Seed, lid, RollPurpose, basePers, culture, isRobot, rec?.StringId, rec?.BaseName ?? rec?.Name ?? cold.Name, isUnique, isSilentRace);
        CharacterEditorHooks.ApplyOverrides(rolled, cold);
        _profiles[lid] = rolled;
        _lastLookHash[lid] = CharacterEditorHooks.ComputeLookHash(cold);
        _dirty = true;
        return rolled;
    }

    /// <summary>
    /// The single shared gate for gameplay bond creation: requires two distinct, named individuals (never animals or unnamed
    /// generic NPCs) and caches both last-known names. Never call <see cref="GetOrCreateBondUnchecked"/> from gameplay code.
    /// </summary>
    internal BondRecord? TryGetOrCreateBond(World world, ulong observerId, ulong targetId)
    {
        if (observerId == 0 || targetId == 0 || observerId == targetId) return null;
        if (!IsNamedById(world, observerId) || !IsNamedById(world, targetId)) return null;
        return GetOrCreateBondUnchecked(observerId, targetId);
    }

    bool IsNamedById(World world, ulong lid)
    {
        var cid = world.LastingIds.Find(new LastingId(lid));
        if (!cid.IsNone && world.Characters.TryResolveNext(cid, out int slot) && world.Characters.Cold(slot) is { } cold)
        {
            if (SquadRegistry.IsAnimal(cold) || !IsNamedIndividual(cold) || string.IsNullOrWhiteSpace(cold.Name))
                return false;
            _knownNames[lid] = cold.Name;
            return true;
        }
        return _knownNames.ContainsKey(lid);
    }

    BondRecord GetOrCreateBondUnchecked(ulong observerId, ulong targetId)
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
        long started = Perf.Now;
        _viewBuiltTick = world.Tick;
        var view = BuildViewNow(world);
        Perf.Add(Perf.Part.View, started);
        return view;
    }

    LivingVoicesView BuildViewNow(World world)
    {
        var byChar = new Dictionary<CharacterId, CharacterProfileView>();
        var byLid = new Dictionary<ulong, CharacterProfileView>();
        var names = new Dictionary<ulong, string>();
        var namedNames = new Dictionary<ulong, string>();
        var table = world.Characters;

        for (int i = 0; i < table.Next.Length; i++)
        {
            if (table.Cold(i) is not { LastingId.IsNone: false } c || string.IsNullOrWhiteSpace(c.Name)) continue;
            names[c.LastingId.Value] = c.Name;
            if (!SquadRegistry.IsAnimal(c) && IsNamedIndividual(c))
                namedNames[c.LastingId.Value] = c.Name;
        }

        // Index bonds per observer for fast view construction (strictly read-only: never mutate hashed _knownNames or _knownSex here).
        var bondsByObserver = new Dictionary<ulong, List<BondView>>();
        bool romanceOn = _worldRomanceMode != RomanceMode.Off;
        bool anyFallen = _kinship.AnyDeceased;
        ulong standingObs = 0;
        PersonalityProfile? standingObsProf = null;
        foreach (var ((obs, tgt), bond) in _bonds)
        {
            string? tgtName = namedNames.TryGetValue(tgt, out var n) ? n
                : (_knownNames.TryGetValue(tgt, out var kn) ? kn : null);
            if (string.IsNullOrWhiteSpace(tgtName)) continue;
            if (!bondsByObserver.TryGetValue(obs, out var list)) bondsByObserver[obs] = list = [];
            bool tgtFallen = anyFallen && _kinship.IsDeceased(tgt);
            string kinLabel = "";
            var romStage = RomanceStage.None;
            bool nudged = false;
            bool blocksRom = false;
            // Most bonds are between people with no family or romance record in common: nothing to look up for those.
            if (_kinship.MayShareAnyTie(obs, tgt))
            {
                var kinRes = _kinship.Resolve(obs, tgt);
                if (kinRes.Any)
                    kinLabel = kinRes.LabelForTarget(PeekKinSex(world, tgt), tgtFallen, PeekSpeciesInfo(world, tgt).NatalTerm);
                if (romanceOn || _kinship.AreSpouses(obs, tgt))
                    romStage = _kinship.GetRomanceStage(obs, tgt);
                nudged = romanceOn && _kinship.IsPairNudged(obs, tgt, world.GameHours);
                blocksRom = _kinship.BlocksRomance(obs, tgt);
            }
            // The bonds come sorted by observer, so one profile lookup serves all of an observer's bonds.
            if (obs != standingObs)
            {
                standingObs = obs;
                _profiles.TryGetValue(obs, out standingObsProf);
            }
            _profiles.TryGetValue(tgt, out var tgtProfForStanding);
            var standing = bond.ResolveStanding(standingObsProf, tgtProfForStanding);
            list.Add(new BondView(tgt, tgtName, bond.EffectiveWarmth, bond.EffectiveTrust, bond.EffectiveRespect, bond.RegardSummary(), bond.MemoryTexts(), "", kinLabel, romStage, nudged, blocksRom, standing, tgtFallen));
        }

        foreach (var (lid, profile) in _profiles)
        {
            var cid = world.LastingIds.Find(new LastingId(lid));
            int slot = -1;
            CharacterCold? cold = !cid.IsNone && table.TryResolveNext(cid, out slot) && table.Next[slot].Alive ? table.Cold(slot) : null;
            string? name = cold?.Name
                ?? (names.TryGetValue(lid, out var cached) ? cached
                : (_knownNames.TryGetValue(lid, out var kn) ? kn : null));
            if (string.IsNullOrWhiteSpace(name)) continue;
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
            // Where the dialogue places them, for `lv inspect`: the region's pools, the money tier, who they carry.
            string place = cold is null ? "" : string.Join(' ',
                $"region={(RegionKeyAt(table.Next[slot].Position) is { Length: > 0 } rk ? rk : "-")} ({RegionNameAt(table.Next[slot].Position)})",
                $"wealth={(MoneyOf(world, cold.Faction) is var money && money >= 0 && WorldPlaces.WealthTier(money) is { Length: > 0 } wt ? wt : "-")}",
                $"carrying={(CarriedKind(world, cold) is var ck && ck != CarryKind.None ? DialogueEngine.CarryKey(ck) : cold.Carrying.IsNone ? "-" : "body")}",
                $"growth={profile.Growth.Marked:x}");
            string scarsSummary = profile.Scars.Count == 0
                ? ""
                : string.Join(", ", profile.Scars.Select(s => FormativeScar.Label(s.Kind, s.State)));
            int facIdx = cold is not null
                ? EffectiveFactionOf(world, cold)
                : (_knownFaction.TryGetValue(lid, out int cachedFac) ? cachedFac : -1);
            int sqId = cold?.SquadId ?? -1;
            string sqName = cold is not null && sqId >= 0 && world.Squads.Find(sqId) is { Name: { Length: > 0 } sn } ? sn : "";
            RankTier effRank = cold is not null
                ? EffectiveRankTier(world, cold, profile)
                : (profile.Rank != RankTier.Auto ? profile.Rank : RankTier.Member);
            RankTier facBase = facIdx >= 0 && _factionBaseRank.TryGetValue(FactionKeyOf(facIdx), out var fb) ? fb : RankTier.Auto;
            string sqKeyView = cold is not null ? SquadKeyOf(world, facIdx, sqId) : "";
            RankTier sqBase = sqKeyView.Length > 0 && _squadBaseRank.TryGetValue(sqKeyView, out var sb) ? sb : RankTier.Auto;

            SpeciesInfo spInfo = cold is not null ? ResolveSpeciesOf(cold) : PeekSpeciesInfo(world, lid);
            KinSex sexInfo = cold is not null ? ResolveKinSexOf(cold) : PeekKinSex(world, lid);
            bool isPlayerFac = cold is not null
                ? (cold.IsPlayer || IsPlayed(world, cold.Faction))
                : (facIdx >= 0 && IsPlayed(world, facIdx));
            bool isTownRes = FiefdomBridge.IsAttached && FiefdomBridge.IsTownResidentSafe(world, lid);
            bool romLocked = IsRomanceLocked(cold, lid);
            var romPref = _kinship.GetPreference(lid);

            var rawRels = _kinship.AllRelativesOf(lid);
            var kinViews = new List<KinRelationView>(rawRels.Count);
            for (int ki = 0; ki < rawRels.Count; ki++)
            {
                var (relLid, relRes) = rawRels[ki];
                string? relName = namedNames.TryGetValue(relLid, out var rn) ? rn
                    : (_knownNames.TryGetValue(relLid, out var rkn) ? rkn : null);
                if (string.IsNullOrWhiteSpace(relName)) continue;
                bool relDead = _kinship.IsDeceased(relLid);
                var relSp = PeekSpeciesInfo(world, relLid);
                string relLabel = relRes.LabelForTarget(PeekKinSex(world, relLid), relDead, relSp.NatalTerm);
                kinViews.Add(new KinRelationView(relLid, relName, relRes.Kind, relRes.IsAdoptive, relLabel, relRes.UiGroup(relDead), relDead));
            }

            var rawVends = _kinship.GetVendettas(lid);
            var vendViews = new List<VendettaView>(rawVends.Count);
            for (int vi = 0; vi < rawVends.Count; vi++)
            {
                var vr = rawVends[vi];
                vendViews.Add(new VendettaView(vr.EnemyFaction, vr.EnemyFactionName, vr.VictimName, vr.RelationLabel, vr.Cause, vr.Avenged));
            }

            var pv = new CharacterProfileView(
                cid, lid, name, profile.BasePersonality, profile.Voice, profile.Culture,
                profile.Warmth, profile.Boldness, profile.Pride, profile.Cadence, mood,
                traitViews, bonds, profile.Rank, place, profile.StressStyle,
                profile.Values.TopTwoSummary(), scarsSummary, profile.Register, profile.Known,
                facIdx, sqId, sqName, effRank, facBase, sqBase,
                spInfo.Model, spInfo.GroupId, spInfo.Label, spInfo.NatalTerm,
                sexInfo, isPlayerFac, isTownRes, romLocked, romPref, kinViews, vendViews);
            byLid[lid] = pv;
            if (!cid.IsNone) byChar[cid] = pv;
        }

        bool showFb = world.Tick - _lastUiFeedbackTick <= 900;
        string statusFb = showFb ? _lastUiFeedback : "";
        StatusNoticeView? statusNotice = showFb ? _lastUiNotice : null;
        return new LivingVoicesView(byChar, byLid, [.. _speech.LogEntries], _profiles.Count, _bonds.Count, _pendingMigration, _worldRomanceMode, statusFb, _romanceModeInitialized, statusNotice);
    }

    #endregion

    #region Save, load, ready, and hash

    public void Ready(World world, bool fromSave)
    {
        System.Threading.Interlocked.Increment(ref WorldReadyEpoch);
        LivingVoicesApi.Bind(world, this);
        ChronicleBridge.ResetProbe();
        WastelandBridge.ResetProbe();
        SparringBridge.ResetProbe();
        _speech.Clear();
        _recentLines.Clear();
        _globalRecentLines.Clear();
        _lastTown.Clear();
        _recentFight.Clear();
        _recentFightCredit.Clear();
        _recentSpar.Clear();
        _recentSparCredit.Clear();
        _recentFriendlyFire.Clear();
        _recentRoadCredit.Clear();
        _lastPersonEnemy.Clear();
        _recentHealCredit.Clear();
        _recentCarrier.Clear();
        _wasInCombat.Clear();
        _lastCombatBarkTick.Clear();
        _lastCombatBarkGlobal.Clear();
        _combatEndedTick.Clear();
        _lastSlaveState.Clear();
        _fightOddsTenths.Clear();
        _firstSlowTick = -1;
        _lastRoadExchange.Clear();
        _lastAmbientExchange.Clear();
        _lastAfterBattleExchange.Clear();
        _lastTraitActDay.Clear();
        _speciesCache.Clear();
        _uniqueCache.Clear();
        _forceNetPublish = false;
        _dnProbed = false;
        _dnSystem = null;
        _dnUsedNames = null;
        _lastUiFeedback = "";
        _lastUiNotice = null;
        _lastUiFeedbackTick = -10000;
        _pendingMigration = null;

        bool loadedBeforeReady = _loadedFromRead;
        _loadedFromRead = false;
        bool isImport = world.Start.Kind == WorldStartKind.Import;
        bool importedHadData = false;

        if (isImport)
        {
            if (!loadedBeforeReady)
            {
                TryReadFromImportedSave(world.Start.SaveFolder);
                _loadedFromRead = false;
            }

            bool hasAnyPersisted = _profiles.Count > 0 || _bonds.Count > 0
                || _kinship.LinkCount > 0 || _kinship.RomanceCount > 0 || _knownNames.Count > 0;
            if (hasAnyPersisted)
            {
                ReconcileAfterImport(world);
                importedHadData = true;
            }
        }

        if (!fromSave || (isImport && !importedHadData))
        {
            _presetRevision = CurrentPresetRevision;
            _migrationScanned = true;
            _romanceModeInitialized = false;
            _initialKinStepDone = false;
            PendingSettlerBatch.Clear();
            _deferredPairExchanges.Clear();
            _knownFaction.Clear();
            _loadedVersion11KnownFaction = false;
        }
        else if (!isImport)
        {
            _migrationScanned = false;
            // world.Tick restarts from 0 on load: drop stale future tick values from an earlier session's tick clock.
            if (_lastSpokeTick.Count > 0)
            {
                List<ulong>? staleTicks = null;
                foreach (var (lid, t) in _lastSpokeTick)
                    if (t > world.Tick) (staleTicks ??= []).Add(lid);
                if (staleTicks is not null)
                    for (int i = 0; i < staleTicks.Count; i++) _lastSpokeTick.Remove(staleTicks[i]);
            }
            if (_transientMoods.Count > 0)
            {
                long maxReasonable = world.Tick + 3600L * 24;
                List<ulong>? staleMoods = null;
                foreach (var (lid, m) in _transientMoods)
                    if (m.UntilTick > maxReasonable) (staleMoods ??= []).Add(lid);
                if (staleMoods is not null)
                    for (int i = 0; i < staleMoods.Count; i++) _transientMoods.Remove(staleMoods[i]);
            }
        }
        if (!_loadedVersion11KnownFaction)
        {
            _knownFaction.Clear();
            var readyTable = world.Characters;
            for (int i = 0; i < readyTable.Next.Length; i++)
            {
                if (readyTable.Cold(i) is not { LastingId.IsNone: false } rc || SquadRegistry.IsAnimal(rc)) continue;
                if (!IsNamedIndividual(rc) && !rc.IsPlayer && !IsPlayed(world, rc.Faction)) continue;
                int rFac = EffectiveFactionOf(world, rc);
                if (rFac >= 0) _knownFaction[rc.LastingId.Value] = rFac;
            }
        }
        _loadedVersion11KnownFaction = false;
        foreach (var (lid, p) in _profiles)
            p.EnsureIndividuality(world.Seed, lid);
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
        w.Write(_presetRevision);
        w.Write(_knownNames.Count);
        foreach (var (lid, kn) in _knownNames)
        {
            w.Write(lid);
            w.Write(kn);
        }
        w.Write(_factionBaseRank.Count);
        foreach (var (fk, rk) in _factionBaseRank)
        {
            w.Write(fk);
            w.Write((byte)rk);
        }
        w.Write(_squadBaseRank.Count);
        foreach (var (sk, rk) in _squadBaseRank)
        {
            w.Write(sk);
            w.Write((byte)rk);
        }
        w.Write((byte)_worldRomanceMode);
        w.Write(_romanceModeInitialized);
        w.Write(_knownSex.Count);
        foreach (var (lid, sex) in _knownSex)
        {
            w.Write(lid);
            w.Write((byte)sex);
        }
        _kinship.Write(w);
        w.Write(_initialKinStepDone);
        w.Write(PendingSettlerBatch.Count);
        foreach (var (townKey, batch) in PendingSettlerBatch)
        {
            w.Write(townKey);
            w.Write(batch.Tick);
            w.Write(batch.Settlers.Count);
            for (int i = 0; i < batch.Settlers.Count; i++) w.Write(batch.Settlers[i]);
        }
        w.Write(_deferredPairExchanges.Count);
        for (int i = 0; i < _deferredPairExchanges.Count; i++)
        {
            var (da, db, dTopic) = _deferredPairExchanges[i];
            w.Write(da);
            w.Write(db);
            w.Write((byte)dTopic);
        }
        w.Write(_knownFaction.Count);
        foreach (var (klid, kfac) in _knownFaction)
        {
            w.Write(klid);
            w.Write(kfac);
        }
    }

    public void Read(Stream stream)
    {
        _profiles.Clear();
        _knownNames.Clear();
        _knownSex.Clear();
        _speciesCache.Clear();
        _uniqueCache.Clear();
        _knownFaction.Clear();
        _loadedVersion11KnownFaction = false;
        _deferredPairExchanges.Clear();
        _forceNetPublish = false;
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
        _presetRevision = version >= 7 ? r.ReadInt32() : 0;
        if (version >= 7 && r.BaseStream.Position < r.BaseStream.Length)
        {
            for (int n = r.ReadInt32(); n > 0; n--)
            {
                ulong lid = r.ReadUInt64();
                _knownNames[lid] = r.ReadString();
            }
        }
        if (version >= 9 && r.BaseStream.Position < r.BaseStream.Length)
        {
            for (int n = r.ReadInt32(); n > 0; n--)
            {
                string fk = r.ReadString();
                var rk = (RankTier)r.ReadByte();
                if (rk != RankTier.Auto) _factionBaseRank[fk] = rk == RankTier.Leader ? RankTier.Commander : rk;
            }
            for (int n = r.ReadInt32(); n > 0; n--)
            {
                string sk = r.ReadString();
                var rk = (RankTier)r.ReadByte();
                if (rk != RankTier.Auto) _squadBaseRank[sk] = rk == RankTier.Leader ? RankTier.Commander : rk;
            }
        }
        if (version >= 10 && r.BaseStream.Position < r.BaseStream.Length)
        {
            _worldRomanceMode = (RomanceMode)r.ReadByte();
            _romanceModeInitialized = r.ReadBoolean();
            for (int n = r.ReadInt32(); n > 0; n--)
            {
                ulong lid = r.ReadUInt64();
                _knownSex[lid] = (KinSex)r.ReadByte();
            }
            var knownReals = new HashSet<ulong>(_profiles.Count + _knownNames.Count + _knownSex.Count);
            foreach (ulong k in _profiles.Keys) knownReals.Add(k);
            foreach (ulong k in _knownNames.Keys) knownReals.Add(k);
            foreach (ulong k in _knownSex.Keys) knownReals.Add(k);
            foreach (var (obs, tgt) in _bonds.Keys) { knownReals.Add(obs); knownReals.Add(tgt); }
            _kinship.Read(r, version, knownReals);
            if (r.BaseStream.Position < r.BaseStream.Length)
            {
                _initialKinStepDone = r.ReadBoolean();
                for (int n = r.ReadInt32(); n > 0; n--)
                {
                    string tk = r.ReadString();
                    long bTick = r.ReadInt64();
                    int sc = r.ReadInt32();
                    var settlers = new List<ulong>(sc);
                    for (int i = 0; i < sc; i++) settlers.Add(r.ReadUInt64());
                    PendingSettlerBatch[tk] = (bTick, settlers);
                }
            }
            if (version >= 11 && r.BaseStream.Position < r.BaseStream.Length)
            {
                for (int n = r.ReadInt32(); n > 0; n--)
                {
                    ulong da = r.ReadUInt64();
                    ulong db = r.ReadUInt64();
                    var dTopic = (DialogueTopic)r.ReadByte();
                    if (da != 0 && db != 0 && Enum.IsDefined(dTopic))
                        _deferredPairExchanges.Add((da, db, dTopic));
                }
                if (r.BaseStream.Position < r.BaseStream.Length)
                {
                    for (int n = r.ReadInt32(); n > 0; n--)
                    {
                        ulong klid = r.ReadUInt64();
                        int kfac = r.ReadInt32();
                        if (klid != 0 && kfac >= 0)
                            _knownFaction[klid] = kfac;
                    }
                    _loadedVersion11KnownFaction = true;
                }
            }
        }
        _migrationScanned = false;
        _pendingMigration = null;
        _loadedFromRead = true;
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
        hasher.Add(_presetRevision);
        hasher.Add(_knownNames.Count);
        foreach (var (lid, kn) in _knownNames)
        {
            hasher.Add(lid);
            hasher.Add(Rng.StableHash(kn));
        }
        hasher.Add(_factionBaseRank.Count);
        foreach (var (fk, rk) in _factionBaseRank)
        {
            hasher.Add(Rng.StableHash(fk));
            hasher.Add((int)rk);
        }
        hasher.Add(_squadBaseRank.Count);
        foreach (var (sk, rk) in _squadBaseRank)
        {
            hasher.Add(Rng.StableHash(sk));
            hasher.Add((int)rk);
        }
        hasher.Add((int)_worldRomanceMode);
        hasher.Add(_romanceModeInitialized ? 1 : 0);
        hasher.Add(_knownSex.Count);
        foreach (var (lid, sex) in _knownSex)
        {
            hasher.Add(lid);
            hasher.Add((int)sex);
        }
        _kinship.Hash(ref hasher);
        hasher.Add(_initialKinStepDone ? 1 : 0);
        hasher.Add(PendingSettlerBatch.Count);
        foreach (var (townKey, batch) in PendingSettlerBatch)
        {
            hasher.Add(Rng.StableHash(townKey));
            hasher.Add(batch.Tick);
            hasher.Add(batch.Settlers.Count);
            for (int i = 0; i < batch.Settlers.Count; i++) hasher.Add(batch.Settlers[i]);
        }
        hasher.Add(_deferredPairExchanges.Count);
        for (int i = 0; i < _deferredPairExchanges.Count; i++)
        {
            var (da, db, dTopic) = _deferredPairExchanges[i];
            hasher.Add(da);
            hasher.Add(db);
            hasher.Add((int)dTopic);
        }
        hasher.Add(_knownFaction.Count);
        foreach (var (klid, kfac) in _knownFaction)
        {
            hasher.Add(klid);
            hasher.Add(kfac);
        }
    }

    #endregion
}
