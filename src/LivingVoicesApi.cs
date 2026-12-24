using System.Runtime.CompilerServices;
using Meitou.Simulation;

namespace LivingVoices;

/// <summary>
/// Read-only snapshot of one trait held by a character, exposed via <see cref="LivingVoicesApi"/>.
/// </summary>
public readonly record struct TraitSnapshot(string Id, string Name, bool Known, int Progress, bool Social, bool Criminal);

/// <summary>
/// Public API for external code mods to read character personalities, traits, directional regard,
/// shared memories, and mood, or to notify Living Voices of mod-specific social events and trait reveals.
/// </summary>
public static class LivingVoicesApi
{
    /// <summary>
    /// Monotonic API version for reflection callers. Increments when members are added; existing signatures and semantics stay stable.
    /// </summary>
    public const int ApiVersion = 2;

    static readonly ConditionalWeakTable<World, LivingVoicesSystem> s_systems = [];
    static readonly string[] s_coveredMemoryKinds =
    [
        nameof(MemoryKind.SavedMyLife),
        nameof(MemoryKind.CarriedMeOut),
        nameof(MemoryKind.PutMeToBed),
        nameof(MemoryKind.FreedFromCage),
        nameof(MemoryKind.FoughtTogether),
        nameof(MemoryKind.FriendlyFire),
        nameof(MemoryKind.SawMeFall),
        nameof(MemoryKind.WitnessedCrime),
        nameof(MemoryKind.TradedTogether),
        nameof(MemoryKind.RecruitedTogether),
        nameof(MemoryKind.SharedRoads),
        nameof(MemoryKind.LostMutualFriend),
        nameof(MemoryKind.UnresolvedExchange),
        nameof(MemoryKind.GrewBolder),
        nameof(MemoryKind.Hardened),
        nameof(MemoryKind.WarmedUp),
        nameof(MemoryKind.Humbled),
        nameof(MemoryKind.SnappedAtAlly),
        nameof(MemoryKind.FallenKin),
        nameof(MemoryKind.PartedWays),
    ];
    static readonly string[] s_coveredTopics =
    [
        nameof(DialogueTopic.PatchingUp),
        nameof(DialogueTopic.AfterBattle),
        nameof(DialogueTopic.RoadArrival),
        nameof(DialogueTopic.TavernChatter),
        nameof(DialogueTopic.Grief),
        nameof(DialogueTopic.CrimeReaction),
        nameof(DialogueTopic.CombatTaunt),
        nameof(DialogueTopic.AllyDown),
    ];
    static readonly HashSet<string> s_coveredMemorySet = new(s_coveredMemoryKinds, StringComparer.OrdinalIgnoreCase);

    internal static void Bind(World world, LivingVoicesSystem system)
    {
        s_systems.Remove(world);
        s_systems.Add(world, system);
    }

    internal static LivingVoicesSystem? SystemOf(World world)
        => s_systems.TryGetValue(world, out var sys) ? sys : null;

    /// <summary>True when Living Voices is bound and active for <paramref name="world"/>.</summary>
    public static bool IsReady(World world) => world is not null && s_systems.TryGetValue(world, out _);

    /// <summary>
    /// Returns the names of all <see cref="MemoryKind"/> values that Living Voices actively records and talks about in dialogue.
    /// Other dialogue mods can query this at runtime to stay quiet on overlapping beats while still covering everything else.
    /// </summary>
    public static IReadOnlyList<string> CoveredMemoryKinds() => s_coveredMemoryKinds;

    /// <summary>
    /// Returns true if Living Voices actively covers <paramref name="memoryKind"/> (case-insensitive <see cref="MemoryKind"/> name).
    /// </summary>
    public static bool IsMemoryKindCovered(string memoryKind)
        => !string.IsNullOrWhiteSpace(memoryKind) && s_coveredMemorySet.Contains(memoryKind.Trim());

    /// <summary>
    /// Returns the names of all live <see cref="DialogueTopic"/> categories Living Voices speaks about.
    /// </summary>
    public static IReadOnlyList<string> CoveredTopics() => s_coveredTopics;

    /// <summary>
    /// Registers a custom behavioral or social trait in Living Voices' shared <see cref="TraitCatalog"/>.
    /// Call once during mod initialization. Returns false if an entry with the same <see cref="LivingTrait.Id"/> already exists.
    /// </summary>
    public static bool RegisterTrait(LivingTrait trait) => TraitCatalog.RegisterCustom(trait);

    /// <summary>
    /// Loads a JSON dialogue pack file into <see cref="DialogueLibrary"/>.
    /// Packs can merge into existing pools, replace specific pools (<c>replacePools</c>), or replace the entire library (<c>replaceAll: true</c>).
    /// </summary>
    public static bool RegisterDialoguePack(string jsonPath)
        => DialogueLibrary.LoadPackFile(jsonPath, LivingVoicesSystem.Log);

    /// <summary>
    /// Loads a JSON dialogue pack string into <see cref="DialogueLibrary"/>.
    /// </summary>
    public static bool RegisterDialoguePackJson(string json, string sourceLabel = "external")
        => DialogueLibrary.LoadPackJson(json, sourceLabel, LivingVoicesSystem.Log);

    /// <summary>
    /// Loads all <c>*.json</c> dialogue packs from a folder in deterministic order.
    /// </summary>
    public static int RegisterDialogueFolder(string folderPath)
        => DialogueLibrary.LoadFolder(folderPath, LivingVoicesSystem.Log);

    /// <summary>
    /// Returns the persistent <see cref="PersonalityProfile"/> for <paramref name="lastingId"/>, or null if not profiled yet.
    /// </summary>
    public static PersonalityProfile? GetPersonality(World world, ulong lastingId)
        => s_systems.TryGetValue(world, out var sys) ? sys.GetPersonality(lastingId) : null;

    /// <summary>
    /// Whether <paramref name="lastingId"/> holds <paramref name="traitId"/> (hidden or known).
    /// </summary>
    public static bool HasTrait(World world, ulong lastingId, string traitId)
        => s_systems.TryGetValue(world, out var sys) && sys.HasTrait(lastingId, traitId);

    /// <summary>
    /// Returns a read-only snapshot of all traits held by <paramref name="lastingId"/> (empty when not profiled yet).
    /// </summary>
    public static IReadOnlyList<TraitSnapshot> GetTraits(World world, ulong lastingId)
        => s_systems.TryGetValue(world, out var sys) ? sys.GetTraitSnapshots(lastingId) : [];

    /// <summary>
    /// Marks <paramref name="traitId"/> as known to the player on <paramref name="lastingId"/> (returns true when newly revealed).
    /// </summary>
    public static bool RevealTrait(World world, ulong lastingId, string traitId)
        => s_systems.TryGetValue(world, out var sys) && sys.RevealTrait(lastingId, traitId);

    /// <summary>
    /// Advances reveal progress for a non-criminal trait on <paramref name="lastingId"/> and reveals it once the threshold is reached.
    /// Criminal traits never reveal from progress alone; call <see cref="RevealTrait"/> when caught or audited.
    /// </summary>
    public static bool NoteTraitActed(World world, ulong lastingId, string traitId, int steps = 1)
        => s_systems.TryGetValue(world, out var sys) && sys.NoteTraitActed(lastingId, traitId, steps);

    /// <summary>
    /// Returns the live <see cref="MoodKind"/> for <paramref name="lastingId"/> (defaults to <see cref="MoodKind.Steady"/>).
    /// </summary>
    public static MoodKind GetMood(World world, ulong lastingId)
        => s_systems.TryGetValue(world, out var sys) ? sys.GetMood(lastingId) : MoodKind.Steady;

    /// <summary>
    /// Returns the directional <see cref="BondRecord"/> from <paramref name="observerId"/> toward <paramref name="targetId"/>, or null if none.
    /// </summary>
    public static BondRecord? GetBond(World world, ulong observerId, ulong targetId)
        => s_systems.TryGetValue(world, out var sys) ? sys.GetBond(observerId, targetId) : null;

    /// <summary>
    /// Returns the lasting ids of characters who hold at least <paramref name="minWarmth"/> effective Warmth toward <paramref name="targetId"/>.
    /// </summary>
    public static IReadOnlyList<ulong> GetCloseFriends(World world, ulong targetId, int minWarmth = 35)
        => s_systems.TryGetValue(world, out var sys) ? sys.GetCloseFriends(targetId, minWarmth) : [];

    /// <summary>
    /// Allows an external mod to record a social shift and optional shared memory between two characters by lasting ID.
    /// </summary>
    public static void RecordEvent(World world, ulong observerId, ulong targetId, int dWarmth, int dTrust, int dRespect,
        MemoryKind memory = MemoryKind.None, string detail = "", int strength = 3)
    {
        if (s_systems.TryGetValue(world, out var sys))
            sys.RecordExternalEvent(world, observerId, targetId, dWarmth, dTrust, dRespect, memory, detail, strength);
    }

    /// <summary>
    /// Reflection-friendly overload of <see cref="RecordEvent"/> taking a plain <see cref="string"/> memory kind name
    /// (case-insensitive <see cref="MemoryKind"/> name, or empty for no memory). Never throws; returns false if the world
    /// is not bound or a non-empty <paramref name="memoryKind"/> is unrecognized.
    /// </summary>
    public static bool RecordEventByName(World world, ulong observerId, ulong targetId, int dWarmth, int dTrust, int dRespect,
        string memoryKind = "", string detail = "", int strength = 3)
    {
        if (world is null || !s_systems.TryGetValue(world, out var sys)) return false;
        MemoryKind kind = MemoryKind.None;
        if (!string.IsNullOrWhiteSpace(memoryKind) && !Enum.TryParse(memoryKind.Trim(), ignoreCase: true, out kind))
            return false;
        sys.RecordExternalEvent(world, observerId, targetId, dWarmth, dTrust, dRespect, kind, detail ?? "", strength);
        return true;
    }

    /// <summary>
    /// Returns the dynamically resolved kinship label of <paramref name="targetId"/> relative to <paramref name="observerId"/>
    /// (for example, "Sister", "Father", "Clutchmate", "Sworn Brother", "Mentor", or "" when unrelated).
    /// </summary>
    public static string GetKinRelationLabel(World world, ulong observerId, ulong targetId)
    {
        if (world is null || observerId == 0 || targetId == 0 || !s_systems.TryGetValue(world, out var sys)) return "";
        var res = sys.Kinship.Resolve(observerId, targetId);
        if (!res.Any) return "";
        var sp = sys.GetSpeciesInfo(world, targetId);
        return res.LabelForTarget(sys.GetKinSex(world, targetId), sys.Kinship.IsDeceased(targetId), sp.NatalTerm);
    }

    /// <summary>
    /// Returns the active romance stage name between two characters ("None", "Courting", "Partners", "Spouses", "ExAmicable", "ExBitter").
    /// </summary>
    public static string GetRomanceStageName(World world, ulong a, ulong b) =>
        world is not null && s_systems.TryGetValue(world, out var sys)
            ? sys.Kinship.GetRomanceStage(a, b).ToString()
            : nameof(RomanceStage.None);

    /// <summary>
    /// True when <paramref name="lastingId"/> holds the sovereign <see cref="RankTier.Leader"/> effective rank.
    /// </summary>
    public static bool IsLeader(World world, ulong lastingId)
    {
        if (world is null || lastingId == 0 || !s_systems.TryGetValue(world, out var sys)) return false;
        var cid = world.LastingIds.Find(new LastingId(lastingId));
        if (!cid.IsNone && world.Characters.TryResolveNext(cid, out int slot) && world.Characters.Cold(slot) is { } cold)
            return sys.EffectiveRankTier(world, cold, sys.GetPersonality(lastingId)) == RankTier.Leader;
        return sys.GetPersonality(lastingId)?.Rank == RankTier.Leader;
    }

    /// <summary>
    /// Notifies Living Voices that <paramref name="culpritId"/> harmed, fined harshly, or evicted <paramref name="victimId"/>,
    /// triggering <see cref="TraitCatalog.Protective"/> friend backlash and negative regard ripples.
    /// </summary>
    public static void NotifyHarmOrWrong(World world, ulong victimId, ulong culpritId, string detail = "")
    {
        if (s_systems.TryGetValue(world, out var sys))
            sys.TriggerProtectiveBacklash(world, victimId, culpritId, detail);
    }
}
