using System.IO;
using System.Text.Json;
using Meitou.Simulation;

namespace LivingVoices;

/// <summary>
/// Setting-neutral biological/social family model for a species group, declared in dialogue/kinship JSON packs
/// (<c>speciesGroups</c>) or inferred automatically from game race flags for modded races.
/// </summary>
public enum SpeciesKinModel : byte
{
    /// <summary>Two-parent biological family trees (parents, children, siblings, aunts, uncles, cousins) plus adoption, marriage, sworn kin, and mentors.</summary>
    Lineage = 0,
    /// <summary>Single-origin batch kin (Clutchmates) with no biological parents, uncles, or cousins; skips organic romance rolls; allows adoption, sworn kin, and mentors.</summary>
    Clutch = 1,
    /// <summary>Robotic/synthetic beings: zero biological kin and zero random family or romance rolls; allows adoptive guardian/ward, sworn kin, and mentors.</summary>
    Synthetic = 2,
    /// <summary>Silenced or non-social creatures excluded from kinship and romance.</summary>
    None = 3,
}

/// <summary>
/// Grammatical/display gender bucket for kinship labels (two-sex vs single-sex races such as Hivers or robots without gender).
/// </summary>
public enum KinSex : byte
{
    Neutral = 0,
    Male = 1,
    Female = 2,
}

/// <summary>
/// Resolved species kinship capabilities for one character.
/// </summary>
public readonly record struct SpeciesInfo(
    string GroupId,
    string Label,
    SpeciesKinModel Model,
    bool OrganicRomance,
    string NatalTerm = "")
{
    public static readonly SpeciesInfo Excluded = new("none", "Excluded", SpeciesKinModel.None, false);

    public bool AllowsKin => Model != SpeciesKinModel.None;
    public bool AllowsManualRomance => Model is SpeciesKinModel.Lineage or SpeciesKinModel.Clutch;

    public static bool CanShareBloodLineage(in SpeciesInfo a, in SpeciesInfo b) =>
        a.Model == SpeciesKinModel.Lineage
        && b.Model == SpeciesKinModel.Lineage
        && a.GroupId.Length > 0
        && string.Equals(a.GroupId, b.GroupId, StringComparison.OrdinalIgnoreCase);

    public static bool CanShareClutch(in SpeciesInfo a, in SpeciesInfo b) =>
        a.Model == SpeciesKinModel.Clutch
        && b.Model == SpeciesKinModel.Clutch
        && a.GroupId.Length > 0
        && string.Equals(a.GroupId, b.GroupId, StringComparison.OrdinalIgnoreCase);

    public static bool CanAdopt(in SpeciesInfo parent, in SpeciesInfo child) =>
        parent.AllowsKin && child.AllowsKin;

    public static bool CanBeSwornOrMentor(in SpeciesInfo a, in SpeciesInfo b) =>
        a.AllowsKin && b.AllowsKin;

    public static bool CanRomance(in SpeciesInfo a, in SpeciesInfo b, bool organic) =>
        organic
            ? a.AllowsKin && b.AllowsKin && a.OrganicRomance && b.OrganicRomance
            : a.AllowsManualRomance && b.AllowsManualRomance;
}

/// <summary>
/// One pack-declared species group mapping race record IDs or wildcard race names to a <see cref="SpeciesKinModel"/>.
/// </summary>
public sealed class SpeciesGroupDef
{
    public required string Id { get; init; }
    public required string Label { get; init; }
    public required SpeciesKinModel Model { get; init; }
    public required IReadOnlyList<string> Races { get; init; }
    public bool OrganicRomance { get; init; } = true;
    public string NatalTerm { get; init; } = "";
}

/// <summary>
/// Pack-overridable registry of species kinship rules (<c>speciesGroups</c> / <c>replaceSpeciesGroups</c> / <c>replaceAll</c>).
/// Modded races not listed in any pack fall back dynamically to engine race properties (<c>IsRobot</c>, <c>single gender</c>, or own race lineage).
/// </summary>
public static class SpeciesRegistry
{
    static readonly List<SpeciesGroupDef> s_groups = [];
    static readonly Dictionary<string, int> s_byId = new(StringComparer.OrdinalIgnoreCase);

    public static IReadOnlyList<SpeciesGroupDef> Groups => s_groups;

    public static void Reset()
    {
        s_groups.Clear();
        s_byId.Clear();
    }

    public static void ClearGroups() => Reset();

    public static bool TryParseModel(string? raw, out SpeciesKinModel model)
    {
        model = SpeciesKinModel.Lineage;
        if (string.IsNullOrWhiteSpace(raw)) return false;
        switch (raw.Trim().ToLowerInvariant())
        {
            case "lineage":
                model = SpeciesKinModel.Lineage;
                return true;
            case "clutch":
                model = SpeciesKinModel.Clutch;
                return true;
            case "synthetic" or "robot":
                model = SpeciesKinModel.Synthetic;
                return true;
            case "none" or "excluded":
                model = SpeciesKinModel.None;
                return true;
            default:
                return false;
        }
    }

    public static void Declare(SpeciesGroupDef def)
    {
        if (string.IsNullOrWhiteSpace(def.Id)) return;
        if (s_byId.TryGetValue(def.Id, out int idx))
        {
            s_groups[idx] = def;
            return;
        }
        s_byId[def.Id] = s_groups.Count;
        s_groups.Add(def);
    }

    /// <summary>
    /// Resolves a character's species kinship model from pack declarations (later packs win) with zero-config fallback
    /// to game-data flags (<paramref name="isRobot"/> and <paramref name="singleGender"/>) for any modded race.
    /// </summary>
    public static SpeciesInfo Resolve(
        string? raceName,
        string? raceId,
        string? raceBaseName,
        bool isRobot,
        bool singleGender,
        bool isSilentRace)
    {
        if (isSilentRace)
            return SpeciesInfo.Excluded;

        // Check pack-declared groups from newest to oldest so later override packs take priority.
        for (int g = s_groups.Count - 1; g >= 0; g--)
        {
            var def = s_groups[g];
            for (int r = 0; r < def.Races.Count; r++)
            {
                string pat = def.Races[r];
                if (MatchesPattern(pat, raceId) || MatchesPattern(pat, raceName) || MatchesPattern(pat, raceBaseName))
                    return new SpeciesInfo(def.Id, def.Label, def.Model, def.OrganicRomance && def.Model == SpeciesKinModel.Lineage, def.NatalTerm);
            }
        }

        string fallbackKey = !string.IsNullOrWhiteSpace(raceId) ? raceId.Trim()
            : !string.IsNullOrWhiteSpace(raceBaseName) ? raceBaseName.Trim()
            : !string.IsNullOrWhiteSpace(raceName) ? raceName.Trim()
            : "unknown";
        string fallbackLabel = !string.IsNullOrWhiteSpace(raceName) ? raceName.Trim() : fallbackKey;

        if (isRobot)
            return new SpeciesInfo($"synthetic:{fallbackKey}", fallbackLabel, SpeciesKinModel.Synthetic, OrganicRomance: false);
        if (singleGender)
            return new SpeciesInfo($"clutch:{fallbackKey}", fallbackLabel, SpeciesKinModel.Clutch, OrganicRomance: false, NatalTerm: "Clutchmate");
        return new SpeciesInfo($"lineage:{fallbackKey}", fallbackLabel, SpeciesKinModel.Lineage, OrganicRomance: true);
    }

    static bool MatchesPattern(string pattern, string? candidate)
    {
        if (string.IsNullOrWhiteSpace(pattern) || string.IsNullOrWhiteSpace(candidate)) return false;
        ReadOnlySpan<char> pat = pattern.AsSpan().Trim();
        ReadOnlySpan<char> text = candidate.AsSpan().Trim();
        bool leadStar = pat.StartsWith("*");
        bool trailStar = pat.EndsWith("*");
        if (leadStar && trailStar && pat.Length >= 2)
        {
            var inner = pat[1..^1];
            return inner.Length == 0 || text.Contains(inner, StringComparison.OrdinalIgnoreCase);
        }
        if (leadStar)
            return text.EndsWith(pat[1..], StringComparison.OrdinalIgnoreCase);
        if (trailStar)
            return text.StartsWith(pat[..^1], StringComparison.OrdinalIgnoreCase);
        return text.Equals(pat, StringComparison.OrdinalIgnoreCase);
    }
}

/// <summary>
/// Dynamically derived relationship from an observer to a target character.
/// </summary>
public enum KinRelationKind : byte
{
    None = 0,
    Spouse = 1,
    Parent = 2,
    Child = 3,
    Sibling = 4,
    HalfSibling = 5,
    Clutchmate = 6,
    Grandparent = 7,
    Grandchild = 8,
    AuntUncle = 9,
    NieceNephew = 10,
    Cousin = 11,
    StepParent = 12,
    StepChild = 13,
    StepSibling = 14,
    ParentInLaw = 15,
    ChildInLaw = 16,
    SiblingInLaw = 17,
    ExtendedKin = 18,
    SwornSibling = 19,
    Mentor = 20,
    Apprentice = 21,
}

/// <summary>
/// Broad dialogue pool slot for kinship/found-family overlay lines and address terms.
/// </summary>
public enum KinDialogueSlot : byte
{
    None = 0,
    Parent = 1,       // speaking TO one's parent (listener is speaker's parent/adoptive parent/step-parent)
    Child = 2,        // speaking TO one's child
    Sibling = 3,      // speaking TO one's sibling / half-sibling / adoptive sibling / step-sibling
    Clutchmate = 4,   // speaking TO one's clutchmate
    ExtendedKin = 5,  // speaking TO grandparent, grandchild, aunt/uncle, niece/nephew, cousin, in-law
    Spouse = 6,       // speaking TO one's spouse
    SwornSibling = 7, // speaking TO one's sworn sibling
    Mentor = 8,       // speaking TO one's mentor
    Apprentice = 9,   // speaking TO one's apprentice
}

/// <summary>
/// Grouping bucket for the <c>Family &amp; Kin</c> UI sub-tab.
/// </summary>
public enum KinUiGroup : byte
{
    ImmediateFamily = 0,
    ExtendedAndInLaws = 1,
    FoundFamilyAndMentors = 2,
    FallenKin = 3,
}

/// <summary>
/// Player-configurable relationship setup actions offered in the <c>Family &amp; Kin</c> picker.
/// </summary>
public enum KinLinkAction : byte
{
    BloodParentOfTarget = 0,
    BloodChildOfTarget = 1,
    BloodSibling = 2,
    BloodCousin = 3,
    Clutchmate = 4,
    AdoptiveParentOfTarget = 5,
    AdoptiveChildOfTarget = 6,
    AdoptiveSibling = 7,
    Spouse = 8,
    SwornSibling = 9,
    MentorOfTarget = 10,
    ApprenticeOfTarget = 11,
}

/// <summary>
/// World-level romance mode (default: <see cref="Off"/>).
/// </summary>
public enum RomanceMode : byte
{
    Off = 0,
    PlayerNudgedOnly = 1,
    OrganicAndNudged = 2,
}

/// <summary>
/// Per-character romance preference / availability (default: <see cref="OpenAny"/>).
/// </summary>
public enum RomancePreference : byte
{
    OpenAny = 0,
    Men = 1,
    Women = 2,
    NotInterested = 3,
}

/// <summary>
/// Romantic bond state between two non-related characters.
/// </summary>
public enum RomanceStage : byte
{
    None = 0,
    Courting = 1,
    Partners = 2,
    Spouses = 3,
    ExAmicable = 4,
    ExBitter = 5,
}

/// <summary>
/// Cause of a personal blood vendetta against an enemy faction.
/// </summary>
public enum VendettaCause : byte
{
    Killed = 0,
    Maimed = 1,
    Enslaved = 2,
}

/// <summary>
/// One personal vendetta held by a surviving character against the enemy faction that harmed their kin, sworn sibling, mentor/apprentice, or partner.
/// </summary>
public sealed record VendettaRecord(
    int EnemyFaction,
    string EnemyFactionName,
    ulong VictimLastingId,
    string VictimName,
    string RelationLabel,
    VendettaCause Cause,
    double GameHours,
    bool Avenged = false)
{
    public void Write(BinaryWriter w)
    {
        w.Write(EnemyFaction);
        w.Write(EnemyFactionName ?? "");
        w.Write(VictimLastingId);
        w.Write(VictimName ?? "");
        w.Write(RelationLabel ?? "");
        w.Write((byte)Cause);
        w.Write(GameHours);
        w.Write(Avenged);
    }

    public static VendettaRecord Read(BinaryReader r) => new(
        r.ReadInt32(),
        r.ReadString(),
        r.ReadUInt64(),
        r.ReadString(),
        r.ReadString(),
        (VendettaCause)r.ReadByte(),
        r.ReadDouble(),
        r.ReadBoolean());

    public void Hash(ref StateHasher hasher)
    {
        hasher.Add(EnemyFaction);
        hasher.Add(Rng.StableHash(EnemyFactionName ?? ""));
        hasher.Add(VictimLastingId);
        hasher.Add(Rng.StableHash(VictimName ?? ""));
        hasher.Add(Rng.StableHash(RelationLabel ?? ""));
        hasher.Add((int)Cause);
        hasher.Add(BitConverter.DoubleToInt64Bits(GameHours));
        hasher.Add(Avenged ? 1 : 0);
    }
}

/// <summary>
/// Full result of resolving what <c>Target</c> is to <c>Observer</c>.
/// </summary>
public readonly record struct KinResolution(KinRelationKind Kind, bool IsAdoptive = false)
{
    public static readonly KinResolution None = new(KinRelationKind.None, false);
    public bool Any => Kind != KinRelationKind.None;

    /// <summary>True for immediate high-urgency kin (spouse, parent, child, sibling, half-sibling, clutchmate, sworn sibling, mentor, apprentice).</summary>
    public bool IsCloseKin => Kind is KinRelationKind.Spouse or KinRelationKind.Parent or KinRelationKind.Child
        or KinRelationKind.Sibling or KinRelationKind.HalfSibling or KinRelationKind.Clutchmate
        or KinRelationKind.SwornSibling or KinRelationKind.Mentor or KinRelationKind.Apprentice;

    /// <summary>Maps this relationship to the dialogue overlay slot for <c>Observer</c> speaking TO <c>Target</c>.</summary>
    public KinDialogueSlot DialogueSlot => Kind switch
    {
        KinRelationKind.Parent or KinRelationKind.StepParent => KinDialogueSlot.Parent,
        KinRelationKind.Child or KinRelationKind.StepChild => KinDialogueSlot.Child,
        KinRelationKind.Sibling or KinRelationKind.HalfSibling or KinRelationKind.StepSibling => KinDialogueSlot.Sibling,
        KinRelationKind.Clutchmate => KinDialogueSlot.Clutchmate,
        KinRelationKind.Spouse => KinDialogueSlot.Spouse,
        KinRelationKind.SwornSibling => KinDialogueSlot.SwornSibling,
        KinRelationKind.Mentor => KinDialogueSlot.Mentor,
        KinRelationKind.Apprentice => KinDialogueSlot.Apprentice,
        KinRelationKind.None => KinDialogueSlot.None,
        _ => KinDialogueSlot.ExtendedKin,
    };

    public KinUiGroup UiGroup(bool targetDeceased)
    {
        if (targetDeceased) return KinUiGroup.FallenKin;
        return Kind switch
        {
            KinRelationKind.Spouse or KinRelationKind.Parent or KinRelationKind.Child
                or KinRelationKind.Sibling or KinRelationKind.HalfSibling or KinRelationKind.Clutchmate => KinUiGroup.ImmediateFamily,
            KinRelationKind.SwornSibling or KinRelationKind.Mentor or KinRelationKind.Apprentice => KinUiGroup.FoundFamilyAndMentors,
            _ => KinUiGroup.ExtendedAndInLaws,
        };
    }

    /// <summary>
    /// Returns the English display label for what <c>Target</c> is to <c>Observer</c> (translated at UI render time via <see cref="LvText.T"/>).
    /// </summary>
    public string LabelForTarget(KinSex targetSex, bool deceased = false, string customClutchTerm = "")
    {
        if (Kind == KinRelationKind.None) return "";
        if (Kind == KinRelationKind.Clutchmate)
        {
            string term = string.IsNullOrWhiteSpace(customClutchTerm) ? "Clutchmate" : customClutchTerm.Trim();
            return deceased ? $"Fallen {term}" : term;
        }
        if (Kind == KinRelationKind.Spouse)
        {
            string sp = targetSex switch
            {
                KinSex.Male => "Husband",
                KinSex.Female => "Wife",
                _ => "Spouse",
            };
            return deceased ? $"Late {sp}" : sp;
        }

        string core = (Kind, targetSex, IsAdoptive) switch
        {
            (KinRelationKind.Parent, KinSex.Male, false) => "Father",
            (KinRelationKind.Parent, KinSex.Female, false) => "Mother",
            (KinRelationKind.Parent, _, false) => "Parent",
            (KinRelationKind.Parent, KinSex.Male, true) => "Adoptive Father",
            (KinRelationKind.Parent, KinSex.Female, true) => "Adoptive Mother",
            (KinRelationKind.Parent, _, true) => "Adoptive Parent",

            (KinRelationKind.Child, KinSex.Male, false) => "Son",
            (KinRelationKind.Child, KinSex.Female, false) => "Daughter",
            (KinRelationKind.Child, _, false) => "Child",
            (KinRelationKind.Child, KinSex.Male, true) => "Adoptive Son",
            (KinRelationKind.Child, KinSex.Female, true) => "Adoptive Daughter",
            (KinRelationKind.Child, _, true) => "Adoptive Child",

            (KinRelationKind.Sibling, KinSex.Male, false) => "Brother",
            (KinRelationKind.Sibling, KinSex.Female, false) => "Sister",
            (KinRelationKind.Sibling, _, false) => "Sibling",
            (KinRelationKind.Sibling, KinSex.Male, true) => "Adoptive Brother",
            (KinRelationKind.Sibling, KinSex.Female, true) => "Adoptive Sister",
            (KinRelationKind.Sibling, _, true) => "Adoptive Sibling",

            (KinRelationKind.HalfSibling, KinSex.Male, _) => "Half-Brother",
            (KinRelationKind.HalfSibling, KinSex.Female, _) => "Half-Sister",
            (KinRelationKind.HalfSibling, _, _) => "Half-Sibling",

            (KinRelationKind.Grandparent, KinSex.Male, false) => "Grandfather",
            (KinRelationKind.Grandparent, KinSex.Female, false) => "Grandmother",
            (KinRelationKind.Grandparent, _, false) => "Grandparent",
            (KinRelationKind.Grandparent, KinSex.Male, true) => "Adoptive Grandfather",
            (KinRelationKind.Grandparent, KinSex.Female, true) => "Adoptive Grandmother",
            (KinRelationKind.Grandparent, _, true) => "Adoptive Grandparent",

            (KinRelationKind.Grandchild, KinSex.Male, _) => "Grandson",
            (KinRelationKind.Grandchild, KinSex.Female, _) => "Granddaughter",
            (KinRelationKind.Grandchild, _, _) => "Grandchild",

            (KinRelationKind.AuntUncle, KinSex.Male, _) => "Uncle",
            (KinRelationKind.AuntUncle, KinSex.Female, _) => "Aunt",
            (KinRelationKind.AuntUncle, _, _) => "Parent's Sibling",

            (KinRelationKind.NieceNephew, KinSex.Male, _) => "Nephew",
            (KinRelationKind.NieceNephew, KinSex.Female, _) => "Niece",
            (KinRelationKind.NieceNephew, _, _) => "Sibling's Child",

            (KinRelationKind.Cousin, _, _) => "Cousin",

            (KinRelationKind.StepParent, KinSex.Male, _) => "Stepfather",
            (KinRelationKind.StepParent, KinSex.Female, _) => "Stepmother",
            (KinRelationKind.StepParent, _, _) => "Stepparent",

            (KinRelationKind.StepChild, KinSex.Male, _) => "Stepson",
            (KinRelationKind.StepChild, KinSex.Female, _) => "Stepdaughter",
            (KinRelationKind.StepChild, _, _) => "Stepchild",

            (KinRelationKind.StepSibling, KinSex.Male, _) => "Stepbrother",
            (KinRelationKind.StepSibling, KinSex.Female, _) => "Stepsister",
            (KinRelationKind.StepSibling, _, _) => "Stepsibling",

            (KinRelationKind.ParentInLaw, KinSex.Male, _) => "Father-in-law",
            (KinRelationKind.ParentInLaw, KinSex.Female, _) => "Mother-in-law",
            (KinRelationKind.ParentInLaw, _, _) => "Parent-in-law",

            (KinRelationKind.ChildInLaw, KinSex.Male, _) => "Son-in-law",
            (KinRelationKind.ChildInLaw, KinSex.Female, _) => "Daughter-in-law",
            (KinRelationKind.ChildInLaw, _, _) => "Child-in-law",

            (KinRelationKind.SiblingInLaw, KinSex.Male, _) => "Brother-in-law",
            (KinRelationKind.SiblingInLaw, KinSex.Female, _) => "Sister-in-law",
            (KinRelationKind.SiblingInLaw, _, _) => "Sibling-in-law",

            (KinRelationKind.SwornSibling, KinSex.Male, _) => "Sworn Brother",
            (KinRelationKind.SwornSibling, KinSex.Female, _) => "Sworn Sister",
            (KinRelationKind.SwornSibling, _, _) => "Sworn Sibling",

            (KinRelationKind.Mentor, _, _) => "Mentor",
            (KinRelationKind.Apprentice, _, _) => "Apprentice",
            _ => "Extended Kin",
        };
        return deceased ? $"Late {core}" : core;
    }
}

/// <summary>
/// One parent-to-child edge in <see cref="KinshipGraph"/> (parent may be a real <see cref="LastingId"/> or an unseen virtual ancestor node).
/// </summary>
public readonly record struct ParentEdge(ulong ParentId, bool IsAdoptive);

/// <summary>
/// Persistent romance record for an unordered character pair <c>(A &lt; B)</c>.
/// </summary>
public sealed class RomanceLink
{
    public RomanceStage Stage { get; set; }
    public double SinceHours { get; set; }
    public double NudgeUntilHour { get; set; }
    public double LastStepHour { get; set; }

    public void Write(BinaryWriter w)
    {
        w.Write((byte)Stage);
        w.Write(SinceHours);
        w.Write(NudgeUntilHour);
        w.Write(LastStepHour);
    }

    public static RomanceLink Read(BinaryReader r) => new()
    {
        Stage = (RomanceStage)r.ReadByte(),
        SinceHours = r.ReadDouble(),
        NudgeUntilHour = r.ReadDouble(),
        LastStepHour = r.ReadDouble(),
    };

    public void Hash(ref StateHasher hasher)
    {
        hasher.Add((int)Stage);
        hasher.Add(BitConverter.DoubleToInt64Bits(SinceHours));
        hasher.Add(BitConverter.DoubleToInt64Bits(NudgeUntilHour));
        hasher.Add(BitConverter.DoubleToInt64Bits(LastStepHour));
    }
}

/// <summary>
/// Deterministic, cycle-free family, found-family, romance, and blood-vendetta graph persisted in <see cref="LivingVoicesSystem"/>.
/// Supports unseen off-screen ancestors so siblings and first cousins resolve transitively without requiring living parents on the map.
/// </summary>
public sealed class KinshipGraph
{
    public const int MaxParentsPerNode = 2;
    public const int MaxVendettasPerCharacter = 4;

    static readonly IComparer<(ulong A, ulong B)> OrderedPairComparer = Comparer<(ulong A, ulong B)>.Create(
        static (x, y) => x.A != y.A ? x.A.CompareTo(y.A) : x.B.CompareTo(y.B));

    // Explicitly tracked unseen ancestor nodes (never inferred via a bitmask on ulong, since MeitouClient's LastingId uses all 32 upper bits for _prefix).
    readonly SortedSet<ulong> _virtualNodes = [];
    // ChildNodeId (real or virtual) -> up to 2 sorted ParentEdges.
    readonly SortedDictionary<ulong, List<ParentEdge>> _parents = [];
    // Derived reverse index (ParentNodeId -> sorted ChildNodeIds), kept in sync on mutations and Read.
    readonly Dictionary<ulong, List<ulong>> _children = [];
    // LastingId -> ClutchGroupId (1+).
    readonly SortedDictionary<ulong, uint> _clutches = [];
    // LastingId -> SpouseId (symmetric while alive; kept when one spouse dies so widowhood and in-laws persist).
    readonly SortedDictionary<ulong, ulong> _spouses = [];
    // Remembered deceased former spouses if a widowed character later remarries: WidowId -> sorted LateSpouseIds.
    readonly SortedDictionary<ulong, List<ulong>> _lateSpouses = [];
    // Unordered (MinId, MaxId) sworn-sibling pairs.
    readonly SortedSet<(ulong A, ulong B)> _swornKin = new(OrderedPairComparer);
    // Directed (MentorId, ApprenticeId) pairs.
    readonly SortedSet<(ulong Mentor, ulong Apprentice)> _mentorships = new(OrderedPairComparer);
    // Unordered (MinId, MaxId) romance states (Courting, Partners, Spouses, ExAmicable, ExBitter, or active Nudge).
    readonly SortedDictionary<(ulong A, ulong B), RomanceLink> _romances = new(OrderedPairComparer);
    // Per-character romance preference (omitted = OpenAny).
    readonly SortedDictionary<ulong, RomancePreference> _preferences = [];
    // Per-character blood vendettas.
    readonly SortedDictionary<ulong, List<VendettaRecord>> _vendettas = [];
    // Deceased characters holding at least one kin/spouse/romance record.
    readonly SortedSet<ulong> _deceased = [];
    // Spawned group keys already rolled for procedural kin so no squad or settler group is rolled twice.
    readonly SortedSet<string> _rolledGroups = new(StringComparer.Ordinal);

    ulong _nextVirtualSeq = 1;
    uint _nextClutchId = 1;

    #region Family groups (lookup index)

    /// <summary>
    /// The lookup index over the graph, derived from the tables above (never saved or hashed) and rebuilt on the first lookup after an
    /// edit. A family group is one connected piece of the graph over every tie <see cref="Resolve"/> follows (parent edges through
    /// unseen ancestors, clutches, spouses and late spouses, sworn kin, mentorships): two characters in different groups, or in none,
    /// are never related, so <see cref="Resolve"/>, <see cref="BlocksRomance"/> and <see cref="AllRelativesOf"/> answer those without
    /// walking the graph. The one way to ask "who could be related to this character": never scan every character or every profile.
    /// </summary>
    sealed class LookupIndex(
        Dictionary<ulong, int> groupOf,
        ulong[][] realMembers,
        HashSet<ulong> linked,
        Dictionary<ulong, ulong[]> romancePartners)
    {
        // Node (real or unseen) -> its family group.
        public readonly Dictionary<ulong, int> GroupOf = groupOf;
        // Family group -> its real characters, ascending.
        public readonly ulong[][] RealMembers = realMembers;
        // Characters holding a family, clutch, spouse, sworn or mentor record of their own.
        public readonly HashSet<ulong> Linked = linked;
        // Character -> everyone they share a romance record with (any stage, a nudge included), ascending.
        public readonly Dictionary<ulong, ulong[]> RomancePartners = romancePartners;
    }

    readonly object _indexLock = new();
    // Null when an edit has made it stale.
    LookupIndex? _index;
    // Above zero while an edit runs: the tables are mid-change, so lookups walk them directly.
    int _editing;

    void BeginEdit()
    {
        lock (_indexLock)
        {
            _editing++;
            _index = null;
        }
    }

    void EndEdit()
    {
        lock (_indexLock)
        {
            _editing--;
            _index = null;
        }
    }

    /// <summary>The current index, or null while an edit runs (the caller then walks the tables).</summary>
    LookupIndex? Index()
    {
        var index = System.Threading.Volatile.Read(ref _index);
        if (index is not null) return index;
        lock (_indexLock)
        {
            if (_editing > 0) return null;
            return _index ??= BuildIndex();
        }
    }

    LookupIndex BuildIndex()
    {
        // Union-find over every node that holds a tie.
        var root = new Dictionary<ulong, ulong>();
        var linked = new HashSet<ulong>();

        ulong Find(ulong x)
        {
            if (!root.TryGetValue(x, out ulong p))
            {
                root[x] = x;
                return x;
            }
            if (p == x) return x;
            ulong top = p;
            while (root[top] != top) top = root[top];
            while (root[x] != top)
            {
                ulong next = root[x];
                root[x] = top;
                x = next;
            }
            return top;
        }

        void Union(ulong a, ulong b)
        {
            if (a == 0 || b == 0) return;
            ulong ra = Find(a), rb = Find(b);
            if (ra != rb) root[ra < rb ? rb : ra] = ra < rb ? ra : rb;
        }

        foreach (var (child, edges) in _parents)
        {
            linked.Add(child);
            for (int i = 0; i < edges.Count; i++) Union(child, edges[i].ParentId);
        }
        foreach (var (parent, kids) in _children)
            if (kids.Count > 0) linked.Add(parent);

        Dictionary<uint, ulong>? clutchFirst = null;
        foreach (var (lid, clutch) in _clutches)
        {
            linked.Add(lid);
            if (clutch == 0) continue;
            if ((clutchFirst ??= []).TryGetValue(clutch, out ulong first)) Union(first, lid);
            else clutchFirst[clutch] = lid;
        }
        foreach (var (a, b) in _spouses)
        {
            linked.Add(a);
            Union(a, b);
        }
        foreach (var (owner, late) in _lateSpouses)
        {
            linked.Add(owner);
            for (int i = 0; i < late.Count; i++) Union(owner, late[i]);
        }
        foreach (var (a, b) in _swornKin)
        {
            linked.Add(a);
            linked.Add(b);
            Union(a, b);
        }
        foreach (var (mentor, apprentice) in _mentorships)
        {
            linked.Add(mentor);
            linked.Add(apprentice);
            Union(mentor, apprentice);
        }

        var groupOf = new Dictionary<ulong, int>(root.Count);
        var groupOfRoot = new Dictionary<ulong, int>();
        var members = new List<List<ulong>>();
        foreach (ulong node in root.Keys.ToArray())
        {
            ulong top = Find(node);
            if (!groupOfRoot.TryGetValue(top, out int group))
            {
                groupOfRoot[top] = group = members.Count;
                members.Add([]);
            }
            groupOf[node] = group;
            if (!IsVirtualNode(node)) members[group].Add(node);
        }
        var realMembers = new ulong[members.Count][];
        for (int i = 0; i < members.Count; i++)
        {
            members[i].Sort();
            realMembers[i] = [.. members[i]];
        }

        var partnerLists = new Dictionary<ulong, List<ulong>>();
        foreach (var (a, b) in _romances.Keys)
        {
            if (!partnerLists.TryGetValue(a, out var la)) partnerLists[a] = la = [];
            la.Add(b);
            if (!partnerLists.TryGetValue(b, out var lb)) partnerLists[b] = lb = [];
            lb.Add(a);
        }
        var romancePartners = new Dictionary<ulong, ulong[]>(partnerLists.Count);
        foreach (var (lid, list) in partnerLists)
        {
            list.Sort();
            romancePartners[lid] = [.. list];
        }

        return new LookupIndex(groupOf, realMembers, linked, romancePartners);
    }

    /// <summary>
    /// False only when the two share neither a family group nor a romance record: then no relation, romance stage, nudge or
    /// romance block holds between them, and a caller listing many pairs can skip every lookup for this one.
    /// </summary>
    public bool MayShareAnyTie(ulong a, ulong b)
    {
        if (Index() is not { } index) return true;
        if (index.GroupOf.TryGetValue(a, out int ga) && index.GroupOf.TryGetValue(b, out int gb) && ga == gb) return true;
        return index.RomancePartners.TryGetValue(a, out var partners) && Array.BinarySearch(partners, b) >= 0;
    }

    /// <summary>False only when the index proves the two share no family group, so no tie of any kind can join them.</summary>
    bool MayBeRelated(ulong a, ulong b)
    {
        if (Index() is not { } index) return true;
        return index.GroupOf.TryGetValue(a, out int ga) && index.GroupOf.TryGetValue(b, out int gb) && ga == gb;
    }

    #endregion

    public bool IsVirtualNode(ulong id) => id != 0 && _virtualNodes.Contains(id);

    public int LinkCount => _parents.Count + _clutches.Count + _spouses.Count / 2 + _swornKin.Count + _mentorships.Count;
    public int RomanceCount => _romances.Count;

    public void Clear()
    {
        BeginEdit();
        try { ClearTables(); }
        finally { EndEdit(); }
    }

    void ClearTables()
    {
        _virtualNodes.Clear();
        _parents.Clear();
        _children.Clear();
        _clutches.Clear();
        _spouses.Clear();
        _lateSpouses.Clear();
        _swornKin.Clear();
        _mentorships.Clear();
        _romances.Clear();
        _preferences.Clear();
        _vendettas.Clear();
        _deceased.Clear();
        _rolledGroups.Clear();
        _nextVirtualSeq = 1;
        _nextClutchId = 1;
    }

    public bool IsDeceased(ulong lid) => _deceased.Contains(lid);
    public void MarkDeceased(ulong lid) { if (lid != 0 && !IsVirtualNode(lid)) _deceased.Add(lid); }
    public bool AnyDeceased => _deceased.Count > 0;

    /// <summary>
    /// Takes back a death: the character is alive again (revived by a cheat, a mod or the console). Their family ties read as
    /// living from here on, and a marriage that was set aside as a late spouse's when the widow remarried is over for good.
    /// False when they were not marked dead.
    /// </summary>
    public bool MarkRevived(ulong lid)
    {
        if (!_deceased.Contains(lid)) return false;
        BeginEdit();
        try
        {
            _deceased.Remove(lid);
            _lateSpouses.Remove(lid);
            List<ulong>? emptied = null;
            foreach (var (owner, list) in _lateSpouses)
                if (list.Remove(lid) && list.Count == 0) (emptied ??= []).Add(owner);
            if (emptied is not null)
                foreach (ulong owner in emptied) _lateSpouses.Remove(owner);
            return true;
        }
        finally { EndEdit(); }
    }

    public bool TryMarkGroupRolled(string groupKey) =>
        !string.IsNullOrEmpty(groupKey) && _rolledGroups.Add(groupKey);

    public RomancePreference GetPreference(ulong lid) =>
        _preferences.TryGetValue(lid, out var pref) ? pref : RomancePreference.OpenAny;

    public void SetPreference(ulong lid, RomancePreference pref)
    {
        if (lid == 0 || IsVirtualNode(lid)) return;
        if (pref == RomancePreference.OpenAny) _preferences.Remove(lid);
        else _preferences[lid] = pref;
    }

    public IReadOnlyList<VendettaRecord> GetVendettas(ulong lid) =>
        _vendettas.TryGetValue(lid, out var list) ? list : [];

    public bool AddOrUpdateVendetta(ulong survivorId, VendettaRecord record)
    {
        if (survivorId == 0 || IsVirtualNode(survivorId) || survivorId == record.VictimLastingId) return false;
        if (!_vendettas.TryGetValue(survivorId, out var list))
            _vendettas[survivorId] = list = [];

        for (int i = 0; i < list.Count; i++)
        {
            var cur = list[i];
            if (cur.EnemyFaction == record.EnemyFaction && cur.VictimLastingId == record.VictimLastingId)
            {
                // Escalate Maimed/Enslaved to Killed if the victim was later killed, or un-avenge on fresh wrong.
                if (record.Cause == VendettaCause.Killed && cur.Cause != VendettaCause.Killed)
                {
                    list[i] = record;
                    return true;
                }
                return false;
            }
        }
        if (list.Count >= MaxVendettasPerCharacter)
        {
            // Replace oldest avenged first, else oldest entry.
            int dropIdx = 0;
            for (int i = 0; i < list.Count; i++)
                if (list[i].Avenged) { dropIdx = i; break; }
            list.RemoveAt(dropIdx);
        }
        list.Add(record);
        return true;
    }

    public bool MarkVendettaAvenged(ulong survivorId, int enemyFaction)
    {
        if (!_vendettas.TryGetValue(survivorId, out var list)) return false;
        bool changed = false;
        for (int i = 0; i < list.Count; i++)
        {
            if (list[i].EnemyFaction == enemyFaction && !list[i].Avenged)
            {
                list[i] = list[i] with { Avenged = true };
                changed = true;
            }
        }
        return changed;
    }

    public VendettaRecord? FindActiveVendettaAgainst(ulong survivorId, int enemyFaction)
    {
        if (enemyFaction < 0 || !_vendettas.TryGetValue(survivorId, out var list)) return null;
        for (int i = 0; i < list.Count; i++)
            if (list[i].EnemyFaction == enemyFaction && !list[i].Avenged)
                return list[i];
        return null;
    }

    public RomanceLink? GetRomance(ulong a, ulong b)
    {
        if (a == 0 || b == 0 || a == b) return null;
        var key = a < b ? (a, b) : (b, a);
        return _romances.TryGetValue(key, out var link) ? link : null;
    }

    public RomanceStage GetRomanceStage(ulong a, ulong b) =>
        AreSpouses(a, b) ? RomanceStage.Spouses : (GetRomance(a, b)?.Stage ?? RomanceStage.None);

    public ulong GetActivePartnerOrSpouse(ulong lid)
    {
        if (lid == 0) return 0;
        if (_spouses.TryGetValue(lid, out ulong sp) && sp != 0 && !_deceased.Contains(sp))
            return sp;
        if (Index() is { } index)
        {
            // Ascending partner ids is the order the romance table itself lists one character's records in.
            if (!index.RomancePartners.TryGetValue(lid, out var partners)) return 0;
            for (int i = 0; i < partners.Length; i++)
            {
                ulong other = partners[i];
                if (GetRomance(lid, other) is { Stage: RomanceStage.Partners or RomanceStage.Spouses } && !_deceased.Contains(other))
                    return other;
            }
            return 0;
        }
        foreach (var ((a, b), link) in _romances)
        {
            if (link.Stage is not (RomanceStage.Partners or RomanceStage.Spouses)) continue;
            if (a == lid && !_deceased.Contains(b)) return b;
            if (b == lid && !_deceased.Contains(a)) return a;
        }
        return 0;
    }

    public ulong GetCourtingTarget(ulong lid)
    {
        if (lid == 0) return 0;
        if (Index() is { } index)
        {
            if (!index.RomancePartners.TryGetValue(lid, out var partners)) return 0;
            for (int i = 0; i < partners.Length; i++)
            {
                ulong other = partners[i];
                if (GetRomance(lid, other) is { Stage: RomanceStage.Courting } && !_deceased.Contains(other))
                    return other;
            }
            return 0;
        }
        foreach (var ((a, b), link) in _romances)
        {
            if (link.Stage != RomanceStage.Courting) continue;
            if (a == lid && !_deceased.Contains(b)) return b;
            if (b == lid && !_deceased.Contains(a)) return a;
        }
        return 0;
    }

    public bool HasAnyKinOrPartnerLink(ulong lid)
    {
        if (lid == 0) return false;
        if (Index() is { } index)
        {
            if (index.Linked.Contains(lid)) return true;
            if (!index.RomancePartners.TryGetValue(lid, out var partners)) return false;
            for (int i = 0; i < partners.Length; i++)
                if (GetRomance(lid, partners[i]) is { } held && held.Stage != RomanceStage.None) return true;
            return false;
        }
        if (_parents.ContainsKey(lid) || (_children.TryGetValue(lid, out var ch) && ch.Count > 0)) return true;
        if (_clutches.ContainsKey(lid) || _spouses.ContainsKey(lid) || _lateSpouses.ContainsKey(lid)) return true;
        foreach (var (a, b) in _swornKin) if (a == lid || b == lid) return true;
        foreach (var (m, ap) in _mentorships) if (m == lid || ap == lid) return true;
        foreach (var ((a, b), link) in _romances)
            if ((a == lid || b == lid) && link.Stage != RomanceStage.None) return true;
        return false;
    }

    #region Dynamic Kinship Solver

    public bool AreSpouses(ulong a, ulong b) =>
        a != 0 && b != 0 && a != b
        && ((_spouses.TryGetValue(a, out ulong sb) && sb == b)
            || (_lateSpouses.TryGetValue(a, out var lateA) && lateA.Contains(b))
            || (_lateSpouses.TryGetValue(b, out var lateB) && lateB.Contains(a)));

    IEnumerable<ulong> SpousesOf(ulong id)
    {
        if (id == 0) yield break;
        ulong active = 0;
        if (_spouses.TryGetValue(id, out active) && active != 0)
            yield return active;
        if (_lateSpouses.TryGetValue(id, out var late))
        {
            for (int i = 0; i < late.Count; i++)
                if (late[i] != 0 && late[i] != active) yield return late[i];
        }
        foreach (var (widow, list) in _lateSpouses)
        {
            if (widow != id && widow != active && list.Contains(id))
                yield return widow;
        }
    }

    public ulong FirstDeceasedKinOrSpouse(ulong observerId)
    {
        if (observerId == 0 || IsVirtualNode(observerId) || _deceased.Count == 0) return 0;
        ulong fallbackExtended = 0;
        foreach (ulong deadId in _deceased)
        {
            if (deadId == observerId) continue;
            var res = Resolve(observerId, deadId);
            if (res.IsCloseKin) return deadId;
            if (GetRomance(observerId, deadId) is { Stage: RomanceStage.Partners }) return deadId;
            if (res.Any && fallbackExtended == 0) fallbackExtended = deadId;
        }
        return fallbackExtended;
    }

    public bool AreClutchmates(ulong a, ulong b) =>
        a != 0 && b != 0 && a != b
        && _clutches.TryGetValue(a, out uint ca) && ca != 0
        && _clutches.TryGetValue(b, out uint cb) && ca == cb;

    public bool AreSwornKin(ulong a, ulong b)
    {
        if (a == 0 || b == 0 || a == b) return false;
        return _swornKin.Contains(a < b ? (a, b) : (b, a));
    }

    public bool IsMentorOf(ulong mentor, ulong apprentice) =>
        mentor != 0 && apprentice != 0 && mentor != apprentice && _mentorships.Contains((mentor, apprentice));

    IReadOnlyList<ParentEdge> ParentsOf(ulong node) =>
        _parents.TryGetValue(node, out var list) ? list : [];

    bool TryDirectParent(ulong parentCandidate, ulong childCandidate, out bool isAdoptive)
    {
        var ps = ParentsOf(childCandidate);
        for (int i = 0; i < ps.Count; i++)
        {
            if (ps[i].ParentId == parentCandidate)
            {
                isAdoptive = ps[i].IsAdoptive;
                return true;
            }
        }
        isAdoptive = false;
        return false;
    }

    bool TrySiblingLink(ulong a, ulong b, out bool isHalf, out bool isAdoptive)
    {
        isHalf = false;
        isAdoptive = false;
        if (a == 0 || b == 0 || a == b) return false;
        var pa = ParentsOf(a);
        var pb = ParentsOf(b);
        if (pa.Count == 0 || pb.Count == 0) return false;

        int sharedBlood = 0;
        int sharedAny = 0;
        for (int i = 0; i < pa.Count; i++)
        {
            for (int j = 0; j < pb.Count; j++)
            {
                if (pa[i].ParentId == pb[j].ParentId)
                {
                    sharedAny++;
                    if (!pa[i].IsAdoptive && !pb[j].IsAdoptive) sharedBlood++;
                }
            }
        }
        if (sharedAny == 0) return false;
        if (sharedBlood == 0)
        {
            isAdoptive = true;
            return true;
        }
        // If both have 2 known parents and only 1 parent is shared, they are half-siblings.
        if (sharedAny == 1 && pa.Count == 2 && pb.Count == 2)
            isHalf = true;
        return true;
    }

    bool ShareAnyParent(ulong a, ulong b) => TrySiblingLink(a, b, out _, out _);

    /// <summary>
    /// Dynamically computes what <paramref name="targetId"/> is to <paramref name="observerId"/> across parent/child,
    /// unseen-parent siblings and cousins, clutchmates, spouses, step-family, in-laws, sworn siblings, and mentorships.
    /// </summary>
    public KinResolution Resolve(ulong observerId, ulong targetId)
    {
        if (observerId == 0 || targetId == 0 || observerId == targetId)
            return KinResolution.None;
        if (!MayBeRelated(observerId, targetId))
            return KinResolution.None;
        return ResolveByWalking(observerId, targetId);
    }

    /// <summary>The full walk behind <see cref="Resolve"/>, for two distinct characters; it never reads the index.</summary>
    internal KinResolution ResolveByWalking(ulong observerId, ulong targetId)
    {
        // 1. Married spouses (including late spouses).
        if (AreSpouses(observerId, targetId))
            return new KinResolution(KinRelationKind.Spouse);

        // 2. Direct parent or child.
        if (TryDirectParent(targetId, observerId, out bool pAdopt))
            return new KinResolution(KinRelationKind.Parent, pAdopt);
        if (TryDirectParent(observerId, targetId, out bool cAdopt))
            return new KinResolution(KinRelationKind.Child, cAdopt);

        // 3. Clutchmates & Siblings.
        if (AreClutchmates(observerId, targetId))
            return new KinResolution(KinRelationKind.Clutchmate);
        if (TrySiblingLink(observerId, targetId, out bool halfSib, out bool adoptSib))
            return new KinResolution(halfSib ? KinRelationKind.HalfSibling : KinRelationKind.Sibling, adoptSib);

        var obsParents = ParentsOf(observerId);
        var tgtParents = ParentsOf(targetId);

        // 4. Step-parent / Step-child (spouse of parent, or child of spouse).
        for (int i = 0; i < obsParents.Count; i++)
        {
            ulong op = obsParents[i].ParentId;
            if (!IsVirtualNode(op) && AreSpouses(op, targetId))
                return new KinResolution(KinRelationKind.StepParent);
        }
        foreach (ulong obsSpouse in SpousesOf(observerId))
        {
            if (TryDirectParent(obsSpouse, targetId, out _))
                return new KinResolution(KinRelationKind.StepChild);
        }

        // 5. Grandparent / Grandchild (2 steps).
        for (int i = 0; i < obsParents.Count; i++)
        {
            if (TryDirectParent(targetId, obsParents[i].ParentId, out bool gpAdopt))
                return new KinResolution(KinRelationKind.Grandparent, obsParents[i].IsAdoptive || gpAdopt);
        }
        for (int i = 0; i < tgtParents.Count; i++)
        {
            if (TryDirectParent(observerId, tgtParents[i].ParentId, out bool gcAdopt))
                return new KinResolution(KinRelationKind.Grandchild, tgtParents[i].IsAdoptive || gcAdopt);
        }

        // 6. Step-siblings (observer's parent is married to target's parent).
        for (int i = 0; i < obsParents.Count; i++)
        {
            ulong op = obsParents[i].ParentId;
            if (IsVirtualNode(op)) continue;
            for (int j = 0; j < tgtParents.Count; j++)
            {
                ulong tp = tgtParents[j].ParentId;
                if (!IsVirtualNode(tp) && AreSpouses(op, tp))
                    return new KinResolution(KinRelationKind.StepSibling);
            }
        }

        // 7. Aunt / Uncle (sibling or clutchmate of observer's parent, or spouse of parent's sibling/clutchmate).
        for (int i = 0; i < obsParents.Count; i++)
        {
            ulong op = obsParents[i].ParentId;
            if (ShareAnyParent(op, targetId) || AreClutchmates(op, targetId))
                return new KinResolution(KinRelationKind.AuntUncle);
            foreach (ulong tgtSp in SpousesOf(targetId))
                if (ShareAnyParent(op, tgtSp) || AreClutchmates(op, tgtSp))
                    return new KinResolution(KinRelationKind.AuntUncle);
        }

        // 8. Niece / Nephew (child of observer's sibling/clutchmate, or child of spouse's sibling/clutchmate).
        for (int i = 0; i < tgtParents.Count; i++)
        {
            ulong tp = tgtParents[i].ParentId;
            if (ShareAnyParent(observerId, tp) || AreClutchmates(observerId, tp))
                return new KinResolution(KinRelationKind.NieceNephew);
            foreach (ulong sp in SpousesOf(observerId))
                if (ShareAnyParent(sp, tp) || AreClutchmates(sp, tp))
                    return new KinResolution(KinRelationKind.NieceNephew);
        }

        // 9. First Cousin (observer's parent and target's parent are siblings or clutchmates).
        for (int i = 0; i < obsParents.Count; i++)
        {
            for (int j = 0; j < tgtParents.Count; j++)
            {
                if (ShareAnyParent(obsParents[i].ParentId, tgtParents[j].ParentId)
                    || AreClutchmates(obsParents[i].ParentId, tgtParents[j].ParentId))
                    return new KinResolution(KinRelationKind.Cousin);
            }
        }

        // 10. Direct In-Laws (parent of spouse, spouse of child, sibling of spouse, spouse of sibling).
        foreach (ulong mySpouse in SpousesOf(observerId))
        {
            if (TryDirectParent(targetId, mySpouse, out _))
                return new KinResolution(KinRelationKind.ParentInLaw);
            if (ShareAnyParent(mySpouse, targetId) || AreClutchmates(mySpouse, targetId))
                return new KinResolution(KinRelationKind.SiblingInLaw);
        }
        foreach (ulong theirSpouse in SpousesOf(targetId))
        {
            if (TryDirectParent(observerId, theirSpouse, out _))
                return new KinResolution(KinRelationKind.ChildInLaw);
            if (ShareAnyParent(observerId, theirSpouse) || AreClutchmates(observerId, theirSpouse))
                return new KinResolution(KinRelationKind.SiblingInLaw);
        }

        // 11. Extended Kin (any shared blood/adoptive ancestor within 4 generations).
        if (SharesAncestorWithin(observerId, targetId, maxDepth: 4))
            return new KinResolution(KinRelationKind.ExtendedKin);

        // 12. Found family (Sworn Sibling, Mentor, Apprentice).
        if (AreSwornKin(observerId, targetId))
            return new KinResolution(KinRelationKind.SwornSibling);
        if (IsMentorOf(targetId, observerId))
            return new KinResolution(KinRelationKind.Mentor);
        if (IsMentorOf(observerId, targetId))
            return new KinResolution(KinRelationKind.Apprentice);

        return KinResolution.None;
    }

    /// <summary>
    /// Returns every real character <c>targetId</c> (living or remembered deceased) who holds a non-None kinship or found-family
    /// relationship with <paramref name="observerId"/>, derived across the full graph.
    /// </summary>
    public List<(ulong TargetId, KinResolution Resolution)> AllRelativesOf(ulong observerId)
    {
        var results = new List<(ulong TargetId, KinResolution Resolution)>();
        if (observerId == 0 || IsVirtualNode(observerId)) return results;

        if (Index() is { } index)
        {
            // A relative is always in the observer's own family group; nobody outside it needs a look.
            if (!index.GroupOf.TryGetValue(observerId, out int group)) return results;
            var members = index.RealMembers[group];
            for (int i = 0; i < members.Length; i++)
            {
                if (members[i] == observerId) continue;
                var res = ResolveByWalking(observerId, members[i]);
                if (res.Any) results.Add((members[i], res));
            }
        }
        else
        {
            // Mid-edit: every real character the tables name.
            foreach (ulong extra in CollectAllGraphRealIds())
            {
                if (extra == observerId) continue;
                var res = ResolveByWalking(observerId, extra);
                if (res.Any) results.Add((extra, res));
            }
        }
        results.Sort(static (x, y) =>
        {
            int c = ((int)x.Resolution.Kind).CompareTo((int)y.Resolution.Kind);
            return c != 0 ? c : x.TargetId.CompareTo(y.TargetId);
        });
        return results;
    }

    internal HashSet<ulong> CollectAllGraphRealIds()
    {
        var ids = new HashSet<ulong>();
        foreach (var (child, ps) in _parents)
        {
            if (!IsVirtualNode(child)) ids.Add(child);
            for (int i = 0; i < ps.Count; i++)
                if (!IsVirtualNode(ps[i].ParentId)) ids.Add(ps[i].ParentId);
        }
        foreach (ulong k in _clutches.Keys) if (!IsVirtualNode(k)) ids.Add(k);
        foreach (var (a, b) in _spouses) { if (!IsVirtualNode(a)) ids.Add(a); if (!IsVirtualNode(b)) ids.Add(b); }
        foreach (var (a, list) in _lateSpouses)
        {
            if (!IsVirtualNode(a)) ids.Add(a);
            for (int i = 0; i < list.Count; i++) if (!IsVirtualNode(list[i])) ids.Add(list[i]);
        }
        foreach (var (a, b) in _swornKin) { ids.Add(a); ids.Add(b); }
        foreach (var (m, ap) in _mentorships) { ids.Add(m); ids.Add(ap); }
        return ids;
    }

    /// <summary>
    /// True when <paramref name="a"/> and <paramref name="b"/> have ANY family, adoptive, step, in-law, clutchmate, sworn-sibling,
    /// or mentor/apprentice tie that forbids romance between them.
    /// </summary>
    public bool BlocksRomance(ulong a, ulong b)
    {
        if (a == 0 || b == 0 || a == b) return true;
        if (!MayBeRelated(a, b)) return false;
        var res = ResolveByWalking(a, b);
        if (res.Kind == KinRelationKind.Spouse) return false; // already married to each other
        if (res.Any) return true;
        return SharesAncestorWithin(a, b, maxDepth: 5);
    }

    public bool IsAncestorOf(ulong ancestorCandidate, ulong node, int maxDepth = 12)
    {
        if (ancestorCandidate == 0 || node == 0) return false;
        if (ancestorCandidate == node) return true;
        var visited = new HashSet<ulong>();
        var queue = new Queue<(ulong Node, int Depth)>();
        queue.Enqueue((node, 0));
        while (queue.Count > 0)
        {
            var (cur, d) = queue.Dequeue();
            if (d >= maxDepth) continue;
            var ps = ParentsOf(cur);
            for (int i = 0; i < ps.Count; i++)
            {
                ulong p = ps[i].ParentId;
                if (p == ancestorCandidate) return true;
                if (visited.Add(p)) queue.Enqueue((p, d + 1));
            }
        }
        return false;
    }

    bool SharesAncestorWithin(ulong a, ulong b, int maxDepth)
    {
        if (a == 0 || b == 0 || a == b) return false;
        var ancA = CollectAncestors(a, maxDepth);
        if (ancA.Count == 0) return false;
        var ancB = CollectAncestors(b, maxDepth);
        foreach (ulong x in ancA)
            if (ancB.Contains(x)) return true;
        return false;
    }

    HashSet<ulong> CollectAncestors(ulong start, int maxDepth)
    {
        var set = new HashSet<ulong> { start };
        var queue = new Queue<(ulong Node, int Depth)>();
        queue.Enqueue((start, 0));
        while (queue.Count > 0)
        {
            var (cur, d) = queue.Dequeue();
            if (d >= maxDepth) continue;
            var ps = ParentsOf(cur);
            for (int i = 0; i < ps.Count; i++)
            {
                ulong p = ps[i].ParentId;
                if (set.Add(p)) queue.Enqueue((p, d + 1));
            }
        }
        return set;
    }

    #endregion

    #region Graph Mutations (Link, Remove, Romance, Breakup)

    ulong AllocVirtualNode()
    {
        // Real MeitouClient LastingIds always carry a non-zero 32-bit counter in bits 0..31 (_next >= 1), and unit-test IDs carry 0 in bits 32..63;
        // shifting _nextVirtualSeq into bits 32..63 with bits 0..31 == 0 avoids colliding with either, while _virtualNodes tracks membership explicitly.
        ulong cand;
        do
        {
            cand = (_nextVirtualSeq++) << 32;
        }
        while (cand == 0 || _virtualNodes.Contains(cand) || _parents.ContainsKey(cand) || _children.ContainsKey(cand));
        _virtualNodes.Add(cand);
        return cand;
    }

    bool HasActiveRomanticHistory(ulong a, ulong b) =>
        AreSpouses(a, b) || (GetRomance(a, b) is { Stage: RomanceStage.Courting or RomanceStage.Partners or RomanceStage.Spouses });

    public bool TryApplyLink(
        KinLinkAction action,
        ulong actorId,
        ulong targetId,
        in SpeciesInfo actorSpecies,
        in SpeciesInfo targetSpecies,
        double nowHours,
        out string error)
    {
        BeginEdit();
        try { return ApplyLink(action, actorId, targetId, in actorSpecies, in targetSpecies, nowHours, out error); }
        finally { EndEdit(); }
    }

    bool ApplyLink(
        KinLinkAction action,
        ulong actorId,
        ulong targetId,
        in SpeciesInfo actorSpecies,
        in SpeciesInfo targetSpecies,
        double nowHours,
        out string error)
    {
        error = "";
        if (actorId == 0 || targetId == 0 || actorId == targetId || IsVirtualNode(actorId) || IsVirtualNode(targetId))
        {
            error = "Pick two distinct characters.";
            return false;
        }
        if (!actorSpecies.AllowsKin || !targetSpecies.AllowsKin)
        {
            error = "Non-speaking creatures cannot hold family ties.";
            return false;
        }

        if (action != KinLinkAction.Spouse && HasActiveRomanticHistory(actorId, targetId))
        {
            error = "Break apart their romantic partnership before setting a family or mentor tie.";
            return false;
        }

        switch (action)
        {
            case KinLinkAction.BloodParentOfTarget:
                if (!SpeciesInfo.CanShareBloodLineage(in actorSpecies, in targetSpecies))
                {
                    error = "Biological parent ties require two characters of the same lineage species (use adoption, clutchmates, or sworn kin instead).";
                    return false;
                }
                return TryAddParentEdge(actorId, targetId, isAdoptive: false, out error);

            case KinLinkAction.BloodChildOfTarget:
                if (!SpeciesInfo.CanShareBloodLineage(in actorSpecies, in targetSpecies))
                {
                    error = "Biological child ties require two characters of the same lineage species (use adoption, clutchmates, or sworn kin instead).";
                    return false;
                }
                return TryAddParentEdge(targetId, actorId, isAdoptive: false, out error);

            case KinLinkAction.AdoptiveParentOfTarget:
                if (!SpeciesInfo.CanAdopt(in actorSpecies, in targetSpecies))
                {
                    error = "Adoption is not available for these characters.";
                    return false;
                }
                return TryAddParentEdge(actorId, targetId, isAdoptive: true, out error);

            case KinLinkAction.AdoptiveChildOfTarget:
                if (!SpeciesInfo.CanAdopt(in targetSpecies, in actorSpecies))
                {
                    error = "Adoption is not available for these characters.";
                    return false;
                }
                return TryAddParentEdge(targetId, actorId, isAdoptive: true, out error);

            case KinLinkAction.BloodSibling:
                if (!SpeciesInfo.CanShareBloodLineage(in actorSpecies, in targetSpecies))
                {
                    error = "Biological siblings require the same lineage species (use clutchmates for Hive races, or adoptive/sworn siblings across species).";
                    return false;
                }
                return TryMakeSiblings(actorId, targetId, isAdoptive: false, out error);

            case KinLinkAction.AdoptiveSibling:
                return TryMakeSiblings(actorId, targetId, isAdoptive: true, out error);

            case KinLinkAction.BloodCousin:
                if (!SpeciesInfo.CanShareBloodLineage(in actorSpecies, in targetSpecies))
                {
                    error = "Biological cousins require the same lineage species.";
                    return false;
                }
                return TryMakeCousins(actorId, targetId, out error);

            case KinLinkAction.Clutchmate:
                if (!SpeciesInfo.CanShareClutch(in actorSpecies, in targetSpecies))
                {
                    error = "Clutchmates require two characters of the same clutch-born species.";
                    return false;
                }
                LinkClutchmates(actorId, targetId);
                return true;

            case KinLinkAction.Spouse:
                if (!SpeciesInfo.CanRomance(in actorSpecies, in targetSpecies, organic: false))
                {
                    error = "Synthetic/robotic characters cannot marry (use sworn siblings, adoption, or mentorship instead).";
                    return false;
                }
                if (BlocksRomance(actorId, targetId))
                {
                    error = "Family members, clutchmates, sworn siblings, and mentors cannot marry.";
                    return false;
                }
                if (GetActivePartnerOrSpouse(actorId) is ulong p1 and not 0 && p1 != targetId)
                {
                    error = "This character already has an active partner or spouse.";
                    return false;
                }
                if (GetActivePartnerOrSpouse(targetId) is ulong p2 and not 0 && p2 != actorId)
                {
                    error = "The chosen character already has an active partner or spouse.";
                    return false;
                }
                Marry(actorId, targetId, nowHours);
                return true;

            case KinLinkAction.SwornSibling:
                if (Resolve(actorId, targetId).Any)
                {
                    error = "These characters already share a family or mentor tie.";
                    return false;
                }
                _swornKin.Add(actorId < targetId ? (actorId, targetId) : (targetId, actorId));
                return true;

            case KinLinkAction.MentorOfTarget:
                return TryAddMentorship(actorId, targetId, out error);

            case KinLinkAction.ApprenticeOfTarget:
                return TryAddMentorship(targetId, actorId, out error);

            default:
                error = "Unknown relationship action.";
                return false;
        }
    }

    bool TryAddParentEdge(ulong parentId, ulong childId, bool isAdoptive, out string error)
    {
        error = "";
        if (parentId == childId || IsAncestorOf(childId, parentId) || IsAncestorOf(parentId, childId, maxDepth: 1))
        {
            if (TryDirectParent(parentId, childId, out _))
            {
                error = "That parent-child link already exists.";
                return false;
            }
            error = "Cannot create a family loop (a descendant cannot be their own ancestor).";
            return false;
        }

        if (!_parents.TryGetValue(childId, out var list))
            _parents[childId] = list = [];

        // If child currently has a virtual placeholder parent and fewer than 2 real parents, keep virtual parent if shared with siblings
        // OR if child already has 2 real parents, refuse.
        int realCount = 0;
        int virtualIdx = -1;
        for (int i = 0; i < list.Count; i++)
        {
            if (list[i].ParentId == parentId) { error = "Already linked as parent."; return false; }
            if (IsVirtualNode(list[i].ParentId)) virtualIdx = i;
            else realCount++;
        }
        if (realCount >= MaxParentsPerNode)
        {
            error = "This character already has two parents recorded.";
            return false;
        }

        // If child has a virtual parent (from an earlier sibling/cousin link) and adding this real parent would exceed 2 slots,
        // promote the virtual parent to this real parent across all its children when cycle-safe!
        if (list.Count >= MaxParentsPerNode && virtualIdx >= 0)
        {
            ulong vNode = list[virtualIdx].ParentId;
            if (PromoteVirtualNode(vNode, parentId, isAdoptive))
                return true;
        }
        else if (list.Count == 1 && virtualIdx == 0 && !isAdoptive)
        {
            // Even with 1 virtual parent, promoting it to the newly assigned real parent means existing siblings automatically share this real parent!
            ulong vNode = list[0].ParentId;
            if (PromoteVirtualNode(vNode, parentId, isAdoptive))
                return true;
        }

        if (list.Count >= MaxParentsPerNode)
        {
            error = "This character already has two parent slots filled.";
            return false;
        }

        list.Add(new ParentEdge(parentId, isAdoptive));
        list.Sort(static (a, b) => a.ParentId.CompareTo(b.ParentId));
        AddChildIndex(parentId, childId);
        return true;
    }

    bool PromoteVirtualNode(ulong virtualNode, ulong realParentId, bool isAdoptive)
    {
        if (!_children.TryGetValue(virtualNode, out var kids) || kids.Count == 0) return false;
        for (int i = 0; i < kids.Count; i++)
        {
            if (kids[i] == realParentId || IsAncestorOf(kids[i], realParentId))
                return false;
        }
        // Transfer virtualNode's own parents (such as a virtual grandparent from a cousin link!) onto realParentId if realParentId has room.
        if (_parents.TryGetValue(virtualNode, out var vParents))
        {
            for (int i = 0; i < vParents.Count; i++)
                TryAddParentEdge(vParents[i].ParentId, realParentId, vParents[i].IsAdoptive, out _);
            for (int i = 0; i < vParents.Count; i++)
                RemoveChildIndex(vParents[i].ParentId, virtualNode);
            _parents.Remove(virtualNode);
        }

        var copy = kids.ToArray();
        _children.Remove(virtualNode);
        _virtualNodes.Remove(virtualNode);
        for (int i = 0; i < copy.Length; i++)
        {
            ulong kid = copy[i];
            if (!_parents.TryGetValue(kid, out var pList)) continue;
            pList.RemoveAll(e => e.ParentId == virtualNode);
            if (!pList.Exists(e => e.ParentId == realParentId))
            {
                pList.Add(new ParentEdge(realParentId, isAdoptive));
                pList.Sort(static (a, b) => a.ParentId.CompareTo(b.ParentId));
                AddChildIndex(realParentId, kid);
            }
        }
        PruneOrphanVirtualNodes();
        return true;
    }

    bool TryMakeSiblings(ulong a, ulong b, bool isAdoptive, out string error)
    {
        error = "";
        if (IsAncestorOf(a, b) || IsAncestorOf(b, a))
        {
            error = "An ancestor and descendant cannot be siblings.";
            return false;
        }
        if (ShareAnyParent(a, b))
        {
            error = "These characters are already siblings.";
            return false;
        }

        var pa = ParentsOf(a);
        var pb = ParentsOf(b);

        // Case 1: A has parent(s) and B has none -> B shares A's parent(s).
        if (pa.Count > 0 && pb.Count == 0)
        {
            for (int i = 0; i < pa.Count; i++)
                if (!TryAddParentEdge(pa[i].ParentId, b, isAdoptive || pa[i].IsAdoptive, out error))
                    return false;
            return true;
        }
        // Case 2: B has parent(s) and A has none -> A shares B's parent(s).
        if (pb.Count > 0 && pa.Count == 0)
        {
            for (int i = 0; i < pb.Count; i++)
                if (!TryAddParentEdge(pb[i].ParentId, a, isAdoptive || pb[i].IsAdoptive, out error))
                    return false;
            return true;
        }
        // Case 3: Neither has parents -> create one unseen shared parent node.
        if (pa.Count == 0 && pb.Count == 0)
        {
            ulong vParent = AllocVirtualNode();
            TryAddParentEdge(vParent, a, isAdoptive, out _);
            TryAddParentEdge(vParent, b, isAdoptive, out _);
            return true;
        }
        // Case 4: Both have < 2 parents -> add a shared unseen parent or unify virtual parents.
        for (int i = 0; i < pa.Count; i++)
        {
            if (IsVirtualNode(pa[i].ParentId) && pb.Count < MaxParentsPerNode)
                return TryAddParentEdge(pa[i].ParentId, b, isAdoptive || pa[i].IsAdoptive, out error);
        }
        for (int i = 0; i < pb.Count; i++)
        {
            if (IsVirtualNode(pb[i].ParentId) && pa.Count < MaxParentsPerNode)
                return TryAddParentEdge(pb[i].ParentId, a, isAdoptive || pb[i].IsAdoptive, out error);
        }
        if (pa.Count < MaxParentsPerNode && pb.Count < MaxParentsPerNode)
        {
            ulong vShared = AllocVirtualNode();
            TryAddParentEdge(vShared, a, isAdoptive, out _);
            TryAddParentEdge(vShared, b, isAdoptive, out _);
            return true;
        }

        error = "Both characters already have distinct full sets of parents.";
        return false;
    }

    bool TryMakeCousins(ulong a, ulong b, out string error)
    {
        error = "";
        if (IsAncestorOf(a, b) || IsAncestorOf(b, a) || ShareAnyParent(a, b))
        {
            error = "Close direct relatives cannot be set as first cousins.";
            return false;
        }
        if (Resolve(a, b).Kind == KinRelationKind.Cousin)
        {
            error = "These characters are already cousins.";
            return false;
        }

        ulong parentA = EnsureOneParentNodeForCousin(a);
        ulong parentB = EnsureOneParentNodeForCousin(b);
        if (parentA == 0 || parentB == 0 || parentA == parentB)
        {
            PruneOrphanVirtualNodes();
            error = "Could not link parent branches for cousin relationship.";
            return false;
        }
        if (!TryMakeSiblings(parentA, parentB, isAdoptive: false, out error))
        {
            PruneOrphanVirtualNodes();
            return false;
        }
        return true;
    }

    ulong EnsureOneParentNodeForCousin(ulong childId)
    {
        var ps = ParentsOf(childId);
        if (ps.Count > 0) return ps[0].ParentId;
        ulong v = AllocVirtualNode();
        TryAddParentEdge(v, childId, isAdoptive: false, out _);
        return v;
    }

    void LinkClutchmates(ulong a, ulong b)
    {
        bool hasA = _clutches.TryGetValue(a, out uint ca) && ca != 0;
        bool hasB = _clutches.TryGetValue(b, out uint cb) && cb != 0;
        if (hasA && hasB)
        {
            if (ca == cb) return;
            uint keep = Math.Min(ca, cb);
            uint drop = Math.Max(ca, cb);
            var move = new List<ulong>();
            foreach (var (k, v) in _clutches)
                if (v == drop) move.Add(k);
            for (int i = 0; i < move.Count; i++) _clutches[move[i]] = keep;
        }
        else if (hasA)
        {
            _clutches[b] = ca;
        }
        else if (hasB)
        {
            _clutches[a] = cb;
        }
        else
        {
            uint cid = _nextClutchId++;
            _clutches[a] = cid;
            _clutches[b] = cid;
        }
    }

    bool TryAddMentorship(ulong mentorId, ulong apprenticeId, out string error)
    {
        error = "";
        if (_mentorships.Contains((mentorId, apprenticeId)))
        {
            error = "Already linked as mentor and apprentice.";
            return false;
        }
        if (_mentorships.Contains((apprenticeId, mentorId)))
        {
            error = "An apprentice cannot also be their own mentor's mentor.";
            return false;
        }
        _mentorships.Add((mentorId, apprenticeId));
        return true;
    }

    public void SetMarried(ulong a, ulong b, double nowHours)
    {
        BeginEdit();
        try { Marry(a, b, nowHours); }
        finally { EndEdit(); }
    }

    void Marry(ulong a, ulong b, double nowHours)
    {
        // Archive any deceased prior spouse into _lateSpouses so remarrying after widowhood preserves history.
        ArchivePriorDeceasedSpouse(a, b);
        ArchivePriorDeceasedSpouse(b, a);
        _spouses[a] = b;
        _spouses[b] = a;
        var key = a < b ? (a, b) : (b, a);
        if (!_romances.TryGetValue(key, out var link))
            _romances[key] = link = new RomanceLink { SinceHours = nowHours };
        link.Stage = RomanceStage.Spouses;
        link.LastStepHour = nowHours;
    }

    void ArchivePriorDeceasedSpouse(ulong person, ulong newSpouse)
    {
        if (!_spouses.TryGetValue(person, out ulong oldSp) || oldSp == 0 || oldSp == newSpouse) return;
        _spouses.Remove(person);
        if (_spouses.TryGetValue(oldSp, out ulong back) && back == person)
            _spouses.Remove(oldSp);
        var oldKey = person < oldSp ? (person, oldSp) : (oldSp, person);
        _romances.Remove(oldKey);
        if (_deceased.Contains(oldSp) || _deceased.Contains(person))
        {
            AddLateSpouseEntry(person, oldSp);
            AddLateSpouseEntry(oldSp, person);
        }
    }

    void AddLateSpouseEntry(ulong owner, ulong former)
    {
        if (owner == 0 || former == 0 || owner == former) return;
        if (!_lateSpouses.TryGetValue(owner, out var list)) _lateSpouses[owner] = list = [];
        if (!list.Contains(former)) { list.Add(former); list.Sort(); }
    }

    public bool SetRomanceStage(ulong a, ulong b, RomanceStage stage, double nowHours, out string error)
    {
        BeginEdit();
        try { return ChangeRomanceStage(a, b, stage, nowHours, out error); }
        finally { EndEdit(); }
    }

    bool ChangeRomanceStage(ulong a, ulong b, RomanceStage stage, double nowHours, out string error)
    {
        error = "";
        if (a == 0 || b == 0 || a == b) { error = "Invalid pair."; return false; }
        if (stage != RomanceStage.None && BlocksRomance(a, b))
        {
            error = "Family members, clutchmates, sworn siblings, and mentors cannot enter romance.";
            return false;
        }
        if (stage is RomanceStage.Partners or RomanceStage.Spouses)
        {
            if (GetActivePartnerOrSpouse(a) is ulong pa and not 0 && pa != b)
            {
                error = "This character already has an active partner or spouse.";
                return false;
            }
            if (GetActivePartnerOrSpouse(b) is ulong pb and not 0 && pb != a)
            {
                error = "The chosen character already has an active partner or spouse.";
                return false;
            }
        }

        if (stage == RomanceStage.Spouses)
        {
            Marry(a, b, nowHours);
            return true;
        }

        // Unlink active marriage if stepping down from Spouses (preserving strict _spouses symmetry).
        if (_spouses.TryGetValue(a, out ulong sp) && sp == b)
            _spouses.Remove(a);
        if (_spouses.TryGetValue(b, out ulong spBack) && spBack == a)
            _spouses.Remove(b);

        var key = a < b ? (a, b) : (b, a);
        if (stage == RomanceStage.None)
        {
            _romances.Remove(key);
            return true;
        }
        if (!_romances.TryGetValue(key, out var link))
            _romances[key] = link = new RomanceLink { SinceHours = nowHours };
        link.Stage = stage;
        link.LastStepHour = nowHours;
        if (stage is RomanceStage.ExAmicable or RomanceStage.ExBitter)
            link.NudgeUntilHour = 0;
        return true;
    }

    public bool NudgePair(ulong a, ulong b, double nowHours, double durationHours, out string error)
    {
        BeginEdit();
        try { return Nudge(a, b, nowHours, durationHours, out error); }
        finally { EndEdit(); }
    }

    bool Nudge(ulong a, ulong b, double nowHours, double durationHours, out string error)
    {
        error = "";
        if (a == 0 || b == 0 || a == b) { error = "Invalid pair."; return false; }
        if (BlocksRomance(a, b))
        {
            error = "Family members, clutchmates, sworn siblings, and mentors cannot be nudged into romance.";
            return false;
        }
        var key = a < b ? (a, b) : (b, a);
        if (!_romances.TryGetValue(key, out var link))
            _romances[key] = link = new RomanceLink { Stage = RomanceStage.None, SinceHours = nowHours };
        if (link.Stage is RomanceStage.ExAmicable or RomanceStage.ExBitter)
            link.Stage = RomanceStage.None; // Fresh nudge re-opens the possibility if regard warms up.
        link.NudgeUntilHour = nowHours + Math.Max(4.0, durationHours);
        link.LastStepHour = nowHours;
        return true;
    }

    public bool IsPairNudged(ulong a, ulong b, double nowHours) =>
        GetRomance(a, b) is { } link && link.NudgeUntilHour > nowHours;

    /// <summary>
    /// Removes the direct relationship link between <paramref name="a"/> and <paramref name="b"/> (parent/child, virtual-parent sibling/cousin,
    /// clutchmate, spouse, sworn sibling, or mentorship) and prunes any orphaned virtual nodes.
    /// </summary>
    public bool RemoveLink(ulong a, ulong b)
    {
        BeginEdit();
        try { return Unlink(a, b); }
        finally { EndEdit(); }
    }

    bool Unlink(ulong a, ulong b)
    {
        if (a == 0 || b == 0 || a == b) return false;
        bool changed = false;

        // Direct parent/child
        if (RemoveParentEdge(a, b)) changed = true;
        if (RemoveParentEdge(b, a)) changed = true;

        // Shared virtual parent (siblings): detach canonical max(a, b) so RemoveLink(a, b) and RemoveLink(b, a) behave symmetrically.
        ulong detachChild = Math.Max(a, b);
        var pa = ParentsOf(a).ToArray();
        var pb = ParentsOf(b).ToArray();
        for (int i = 0; i < pa.Length; i++)
        {
            ulong p = pa[i].ParentId;
            if (!IsVirtualNode(p)) continue;
            for (int j = 0; j < pb.Length; j++)
            {
                if (pb[j].ParentId == p)
                {
                    if (RemoveParentEdge(p, detachChild)) changed = true;
                }
            }
        }

        // Cousins via virtual parents sharing a virtual grandparent: only detach virtual parent edges, never real parent siblings!
        pa = ParentsOf(a).ToArray();
        pb = ParentsOf(b).ToArray();
        for (int i = 0; i < pa.Length; i++)
        {
            ulong parA = pa[i].ParentId;
            bool parAVirt = IsVirtualNode(parA);
            for (int j = 0; j < pb.Length; j++)
            {
                ulong parB = pb[j].ParentId;
                bool parBVirt = IsVirtualNode(parB);
                if (!parAVirt && !parBVirt) continue;
                var gpa = ParentsOf(parA).ToArray();
                var gpb = ParentsOf(parB).ToArray();
                for (int gi = 0; gi < gpa.Length; gi++)
                {
                    ulong gp = gpa[gi].ParentId;
                    if (!IsVirtualNode(gp)) continue;
                    for (int gj = 0; gj < gpb.Length; gj++)
                    {
                        if (gpb[gj].ParentId != gp) continue;
                        ulong detachPar = (parAVirt && parBVirt) ? (a > b ? parA : parB) : (parAVirt ? parA : parB);
                        if (RemoveParentEdge(gp, detachPar))
                            changed = true;
                    }
                }
            }
        }

        // Clutchmates: detach canonical max(a, b) for order-independent symmetry on 3+ clutches.
        if (AreClutchmates(a, b))
        {
            ulong detachMember = Math.Max(a, b);
            uint cid = _clutches[detachMember];
            _clutches.Remove(detachMember);
            int rem = 0;
            ulong last = 0;
            foreach (var (k, v) in _clutches)
                if (v == cid) { rem++; last = k; }
            if (rem == 1) _clutches.Remove(last);
            changed = true;
        }

        // Spouses (preserve strict symmetry even if called on a late spouse after remarriage)
        bool unlinkedSpouse = false;
        if (_spouses.TryGetValue(a, out ulong spA) && spA == b)
        {
            _spouses.Remove(a);
            unlinkedSpouse = true;
        }
        if (_spouses.TryGetValue(b, out ulong spB) && spB == a)
        {
            _spouses.Remove(b);
            unlinkedSpouse = true;
        }
        if (unlinkedSpouse)
        {
            _romances.Remove(a < b ? (a, b) : (b, a));
            changed = true;
        }
        if (_lateSpouses.TryGetValue(a, out var la) && la.Remove(b))
        {
            if (la.Count == 0) _lateSpouses.Remove(a);
            changed = true;
        }
        if (_lateSpouses.TryGetValue(b, out var lb) && lb.Remove(a))
        {
            if (lb.Count == 0) _lateSpouses.Remove(b);
            changed = true;
        }

        // Sworn kin & Mentorships
        if (_swornKin.Remove(a < b ? (a, b) : (b, a))) changed = true;
        if (_mentorships.Remove((a, b))) changed = true;
        if (_mentorships.Remove((b, a))) changed = true;

        if (changed) PruneOrphanVirtualNodes();
        return changed;
    }

    bool RemoveParentEdge(ulong parentId, ulong childId)
    {
        if (!_parents.TryGetValue(childId, out var list)) return false;
        int removed = list.RemoveAll(e => e.ParentId == parentId);
        if (removed == 0) return false;
        if (list.Count == 0) _parents.Remove(childId);
        RemoveChildIndex(parentId, childId);
        return true;
    }

    void PruneOrphanVirtualNodes()
    {
        bool progress = true;
        while (progress)
        {
            progress = false;
            foreach (ulong v in _virtualNodes.ToArray())
            {
                int kids = _children.TryGetValue(v, out var ch) ? ch.Count : 0;
                int pars = _parents.TryGetValue(v, out var pr) ? pr.Count : 0;
                // A virtual node with 0 children does nothing; a virtual node with 1 child and 0 parents also connects nobody!
                if (kids == 0 || (kids == 1 && pars == 0))
                {
                    if (_children.TryGetValue(v, out var kList))
                    {
                        foreach (ulong k in kList.ToArray())
                            RemoveParentEdge(v, k);
                    }
                    if (_parents.TryGetValue(v, out var pList))
                    {
                        foreach (var pe in pList.ToArray())
                            RemoveParentEdge(pe.ParentId, v);
                    }
                    _virtualNodes.Remove(v);
                    progress = true;
                }
            }
        }
    }

    void AddChildIndex(ulong parentId, ulong childId)
    {
        if (!_children.TryGetValue(parentId, out var list))
            _children[parentId] = list = [];
        if (!list.Contains(childId))
        {
            list.Add(childId);
            list.Sort();
        }
    }

    void RemoveChildIndex(ulong parentId, ulong childId)
    {
        if (!_children.TryGetValue(parentId, out var list)) return;
        list.Remove(childId);
        if (list.Count == 0) _children.Remove(parentId);
    }

    #endregion

    #region Import Reconciliation

    public readonly record struct ImportPruneResult(
        int BridgedAncestors,
        int KeptDeceased,
        int RemappedVendettas,
        int DroppedVendettas,
        int ClearedRolledGroups);

    /// <summary>
    /// Returns every already-deceased real character (not among <paramref name="survivors"/>) that at least one surviving
    /// character still remembers via kinship, marriage, romance, vendetta, or a surviving bond.
    /// </summary>
    public HashSet<ulong> CollectRetainedDeceased(IReadOnlySet<ulong> survivors, IReadOnlySet<ulong>? deceasedBondTargets = null)
    {
        var retained = new HashSet<ulong>();
        if (_deceased.Count == 0 || survivors.Count == 0) return retained;

        if (deceasedBondTargets is not null)
        {
            foreach (ulong tgt in deceasedBondTargets)
                if (_deceased.Contains(tgt) && !survivors.Contains(tgt))
                    retained.Add(tgt);
        }

        foreach (ulong s in survivors)
        {
            if (_vendettas.TryGetValue(s, out var vlist))
            {
                for (int i = 0; i < vlist.Count; i++)
                {
                    ulong vid = vlist[i].VictimLastingId;
                    if (_deceased.Contains(vid) && !survivors.Contains(vid))
                        retained.Add(vid);
                }
            }
            var rels = AllRelativesOf(s);
            for (int i = 0; i < rels.Count; i++)
            {
                ulong tid = rels[i].TargetId;
                if (_deceased.Contains(tid) && !survivors.Contains(tid))
                    retained.Add(tid);
            }
        }

        foreach (var ((a, b), link) in _romances)
        {
            if (link.Stage == RomanceStage.None) continue;
            if (survivors.Contains(a) && _deceased.Contains(b) && !survivors.Contains(b)) retained.Add(b);
            else if (survivors.Contains(b) && _deceased.Contains(a) && !survivors.Contains(a)) retained.Add(a);
        }

        return retained;
    }

    /// <summary>
    /// Collects surviving-to-non-surviving living ties before import pruning so the system can convert significant
    /// lost connections into <see cref="MemoryKind.PartedWays"/> memories.
    /// </summary>
    public List<(ulong SurvivorId, ulong GoneId, int Priority)> CollectLostTies(
        IReadOnlySet<ulong> survivors,
        IReadOnlySet<ulong> keepReal)
    {
        var best = new Dictionary<(ulong Survivor, ulong Gone), int>();

        void Consider(ulong survivor, ulong gone, int priority)
        {
            if (survivor == 0 || gone == 0 || survivor == gone) return;
            if (!survivors.Contains(survivor) || keepReal.Contains(gone) || IsVirtualNode(gone)) return;
            if (!best.TryGetValue((survivor, gone), out int cur) || priority > cur)
                best[(survivor, gone)] = priority;
        }

        var orderedSurvivors = new List<ulong>(survivors);
        orderedSurvivors.Sort();
        for (int i = 0; i < orderedSurvivors.Count; i++)
        {
            ulong s = orderedSurvivors[i];
            var rels = AllRelativesOf(s);
            for (int r = 0; r < rels.Count; r++)
            {
                var (tid, res) = rels[r];
                if (keepReal.Contains(tid) || IsVirtualNode(tid)) continue;
                int prio = res.Kind switch
                {
                    KinRelationKind.Spouse => 100,
                    KinRelationKind.Parent or KinRelationKind.Child or KinRelationKind.Sibling
                        or KinRelationKind.HalfSibling or KinRelationKind.Clutchmate => 90,
                    KinRelationKind.SwornSibling or KinRelationKind.Mentor or KinRelationKind.Apprentice => 85,
                    _ => 70,
                };
                Consider(s, tid, prio);
            }
        }

        foreach (var ((a, b), link) in _romances)
        {
            int prio = link.Stage switch
            {
                RomanceStage.Spouses => 100,
                RomanceStage.Partners => 95,
                RomanceStage.Courting => 80,
                RomanceStage.ExAmicable or RomanceStage.ExBitter => 55,
                _ => 0,
            };
            if (prio <= 0) continue;
            if (survivors.Contains(a) && !keepReal.Contains(b)) Consider(a, b, prio);
            if (survivors.Contains(b) && !keepReal.Contains(a)) Consider(b, a, prio);
        }

        var list = new List<(ulong SurvivorId, ulong GoneId, int Priority)>(best.Count);
        foreach (var ((s, g), p) in best) list.Add((s, g, p));
        list.Sort(static (x, y) =>
        {
            int c = x.SurvivorId.CompareTo(y.SurvivorId);
            if (c != 0) return c;
            c = y.Priority.CompareTo(x.Priority);
            return c != 0 ? c : x.GoneId.CompareTo(y.GoneId);
        });
        return list;
    }

    /// <summary>
    /// Reconciles the kinship, romance, and vendetta tables after a save import:
    /// non-surviving living NPCs sitting between surviving relatives in the parent-child tree are converted into unseen
    /// virtual ancestor nodes (preserving sibling, cousin, aunt/uncle, and grandparent relationships) while dead-end
    /// non-surviving entries and stale squad-roll keys are pruned cleanly.
    /// </summary>
    public ImportPruneResult PruneForImport(
        IReadOnlySet<ulong> survivors,
        IReadOnlySet<ulong> retainDeceased,
        Func<int, string, int>? remapEnemyFaction = null,
        IReadOnlySet<ulong>? deceasedBondTargets = null)
    {
        BeginEdit();
        try
        {
            var keepReal = new HashSet<ulong>(survivors);
            foreach (ulong d in retainDeceased) keepReal.Add(d);

            // 1. Replace non-surviving living nodes in _parents/_children with unseen virtual bridge nodes, then prune orphans.
            var goneInTree = new SortedSet<ulong>();
            foreach (var (child, edges) in _parents)
            {
                if (!IsVirtualNode(child) && !keepReal.Contains(child)) goneInTree.Add(child);
                for (int i = 0; i < edges.Count; i++)
                {
                    ulong pid = edges[i].ParentId;
                    if (!IsVirtualNode(pid) && !keepReal.Contains(pid)) goneInTree.Add(pid);
                }
            }

            int bridgedKept = 0;
            if (goneInTree.Count > 0)
            {
                var bridgeMap = new Dictionary<ulong, ulong>(goneInTree.Count);
                foreach (ulong gone in goneInTree)
                    bridgeMap[gone] = AllocVirtualNode();

                var snapshotParents = _parents.ToArray();
                _parents.Clear();
                _children.Clear();
                for (int s = 0; s < snapshotParents.Length; s++)
                {
                    ulong newChild = bridgeMap.TryGetValue(snapshotParents[s].Key, out ulong rc) ? rc : snapshotParents[s].Key;
                    var oldEdges = snapshotParents[s].Value;
                    var newEdges = new List<ParentEdge>(oldEdges.Count);
                    for (int i = 0; i < oldEdges.Count; i++)
                    {
                        ulong newPar = bridgeMap.TryGetValue(oldEdges[i].ParentId, out ulong rp) ? rp : oldEdges[i].ParentId;
                        if (newPar == 0 || newPar == newChild) continue;
                        bool dup = false;
                        for (int k = 0; k < newEdges.Count; k++)
                        {
                            if (newEdges[k].ParentId == newPar)
                            {
                                if (newEdges[k].IsAdoptive && !oldEdges[i].IsAdoptive)
                                    newEdges[k] = new ParentEdge(newPar, false);
                                dup = true;
                                break;
                            }
                        }
                        if (!dup)
                        {
                            newEdges.Add(new ParentEdge(newPar, oldEdges[i].IsAdoptive));
                            AddChildIndex(newPar, newChild);
                        }
                    }
                    newEdges.Sort(static (x, y) => x.ParentId.CompareTo(y.ParentId));
                    if (newEdges.Count > 0) _parents[newChild] = newEdges;
                }

                PruneOrphanVirtualNodes();
                foreach (ulong v in bridgeMap.Values)
                    if (_virtualNodes.Contains(v)) bridgedKept++;
            }
            else
            {
                PruneOrphanVirtualNodes();
            }

            // 2. Clutches: keep only members in keepReal, and drop any clutch reduced to a single lone survivor.
            var dropClutches = new List<ulong>();
            foreach (ulong lid in _clutches.Keys)
                if (!keepReal.Contains(lid)) dropClutches.Add(lid);
            for (int i = 0; i < dropClutches.Count; i++) _clutches.Remove(dropClutches[i]);

            var clutchCounts = new Dictionary<uint, int>();
            foreach (uint cid in _clutches.Values)
                clutchCounts[cid] = clutchCounts.GetValueOrDefault(cid) + 1;
            var loneClutches = new List<ulong>();
            foreach (var (lid, cid) in _clutches)
                if (clutchCounts.GetValueOrDefault(cid) < 2) loneClutches.Add(lid);
            for (int i = 0; i < loneClutches.Count; i++) _clutches.Remove(loneClutches[i]);

            // 3. Spouses & late spouses (strict symmetry).
            var dropSpouses = new List<ulong>();
            foreach (var (a, b) in _spouses)
                if (!keepReal.Contains(a) || !keepReal.Contains(b)) dropSpouses.Add(a);
            for (int i = 0; i < dropSpouses.Count; i++) _spouses.Remove(dropSpouses[i]);

            var asymmetric = new List<ulong>();
            foreach (var (a, b) in _spouses)
                if (!_spouses.TryGetValue(b, out ulong back) || back != a) asymmetric.Add(a);
            for (int i = 0; i < asymmetric.Count; i++) _spouses.Remove(asymmetric[i]);

            var dropLateOwners = new List<ulong>();
            foreach (var (owner, list) in _lateSpouses)
            {
                if (!keepReal.Contains(owner)) { dropLateOwners.Add(owner); continue; }
                list.RemoveAll(id => !keepReal.Contains(id));
                if (list.Count == 0) dropLateOwners.Add(owner);
            }
            for (int i = 0; i < dropLateOwners.Count; i++) _lateSpouses.Remove(dropLateOwners[i]);

            // 4. Sworn kin, mentorships, and romances.
            var dropSworn = new List<(ulong, ulong)>();
            foreach (var pair in _swornKin)
                if (!keepReal.Contains(pair.A) || !keepReal.Contains(pair.B)) dropSworn.Add(pair);
            for (int i = 0; i < dropSworn.Count; i++) _swornKin.Remove(dropSworn[i]);

            var dropMentors = new List<(ulong, ulong)>();
            foreach (var pair in _mentorships)
                if (!keepReal.Contains(pair.Mentor) || !keepReal.Contains(pair.Apprentice)) dropMentors.Add(pair);
            for (int i = 0; i < dropMentors.Count; i++) _mentorships.Remove(dropMentors[i]);

            var dropRom = new List<(ulong, ulong)>();
            foreach (var pair in _romances.Keys)
                if (!keepReal.Contains(pair.A) || !keepReal.Contains(pair.B)) dropRom.Add(pair);
            for (int i = 0; i < dropRom.Count; i++) _romances.Remove(dropRom[i]);

            // 5. Preferences (only living/surviving characters need preferences).
            var dropPrefs = new List<ulong>();
            foreach (ulong lid in _preferences.Keys)
                if (!survivors.Contains(lid)) dropPrefs.Add(lid);
            for (int i = 0; i < dropPrefs.Count; i++) _preferences.Remove(dropPrefs[i]);

            // 6. Vendettas: keep only surviving owners, remap EnemyFaction by EnemyFactionName, and deduplicate.
            int remappedVendettas = 0;
            int droppedVendettas = 0;
            var survivingVendettaVictims = new HashSet<ulong>();
            var dropVendOwners = new List<ulong>();
            foreach (var (owner, list) in _vendettas)
            {
                if (!survivors.Contains(owner))
                {
                    droppedVendettas += list.Count;
                    dropVendOwners.Add(owner);
                    continue;
                }
                if (remapEnemyFaction is not null)
                {
                    var seenKeys = new HashSet<(int Fac, ulong Victim)>();
                    for (int i = list.Count - 1; i >= 0; i--)
                    {
                        var v = list[i];
                        int nextFac = remapEnemyFaction(v.EnemyFaction, v.EnemyFactionName);
                        if (nextFac < 0 || !seenKeys.Add((nextFac, v.VictimLastingId)))
                        {
                            list.RemoveAt(i);
                            droppedVendettas++;
                        }
                        else
                        {
                            if (nextFac != v.EnemyFaction)
                            {
                                list[i] = v with { EnemyFaction = nextFac };
                                remappedVendettas++;
                            }
                            survivingVendettaVictims.Add(v.VictimLastingId);
                        }
                    }
                    if (list.Count == 0) dropVendOwners.Add(owner);
                }
                else
                {
                    for (int i = 0; i < list.Count; i++)
                        survivingVendettaVictims.Add(list[i].VictimLastingId);
                }
            }
            for (int i = 0; i < dropVendOwners.Count; i++) _vendettas.Remove(dropVendOwners[i]);

            // 7. Deceased: re-verify after Steps 1-6 so a deceased in-law whose bridging living spouse vanished, or a deceased
            // victim whose modded-faction vendetta was dropped, does not leak as an orphaned ghost.
            var stillLinkedToSurvivor = new HashSet<ulong>();
            foreach (ulong s in survivors)
            {
                var rels = AllRelativesOf(s);
                for (int i = 0; i < rels.Count; i++) stillLinkedToSurvivor.Add(rels[i].TargetId);
            }
            foreach (var ((a, b), link) in _romances)
            {
                if (link.Stage == RomanceStage.None) continue;
                if (survivors.Contains(a)) stillLinkedToSurvivor.Add(b);
                if (survivors.Contains(b)) stillLinkedToSurvivor.Add(a);
            }

            var keptDead = new SortedSet<ulong>();
            foreach (ulong d in retainDeceased)
            {
                if (d == 0 || IsVirtualNode(d)) continue;
                bool referenced = stillLinkedToSurvivor.Contains(d)
                    || survivingVendettaVictims.Contains(d)
                    || (deceasedBondTargets is not null && deceasedBondTargets.Contains(d));
                if (referenced) keptDead.Add(d);
            }
            foreach (ulong d in _deceased)
                if (survivors.Contains(d) && !IsVirtualNode(d)) keptDead.Add(d);

            // If any previously retained deceased character lost its only link (e.g. deceased mother-in-law via vanished spouse),
            // also strip any dangling parent/child edges touching it so no orphan nodes remain.
            var orphanedDead = new List<ulong>();
            foreach (ulong d in retainDeceased)
                if (!keptDead.Contains(d) && !survivors.Contains(d)) orphanedDead.Add(d);
            if (orphanedDead.Count > 0)
            {
                for (int i = 0; i < orphanedDead.Count; i++)
                {
                    ulong od = orphanedDead[i];
                    if (_parents.TryGetValue(od, out var pList))
                    {
                        foreach (var pe in pList.ToArray()) RemoveParentEdge(pe.ParentId, od);
                    }
                    if (_children.TryGetValue(od, out var cList))
                    {
                        foreach (ulong ch in cList.ToArray()) RemoveParentEdge(od, ch);
                    }
                    _clutches.Remove(od);
                    _spouses.Remove(od);
                    _lateSpouses.Remove(od);
                }
                PruneOrphanVirtualNodes();
            }

            _deceased.Clear();
            foreach (ulong d in keptDead) _deceased.Add(d);

            // 8. Clear pre-import squad roll keys so newly spawned NPC squads in the imported world roll naturally.
            int clearedRolled = _rolledGroups.Count;
            _rolledGroups.Clear();

            return new ImportPruneResult(bridgedKept, _deceased.Count, remappedVendettas, droppedVendettas, clearedRolled);
        }
        finally { EndEdit(); }
    }

    /// <summary>
    /// Collision-safe remap of real character IDs in every table according to <paramref name="map"/> (fallback for
    /// MeitouClient builds older than 0.31.0 that did not carry <c>character-ids.json</c> across an import).
    /// Any unmapped real ID that collides with a target value in <paramref name="map"/> is automatically displaced to a
    /// fresh non-colliding ID so parent/child symmetry and spouse symmetry can never be corrupted.
    /// </summary>
    public void RemapIds(IReadOnlyDictionary<ulong, ulong> map)
    {
        if (map.Count == 0) return;
        BeginEdit();
        try
        {
            var effective = BuildCollisionSafeMap(map);
            ulong Map(ulong id) => !IsVirtualNode(id) && effective.TryGetValue(id, out ulong next) ? next : id;

            var snapParents = _parents.ToArray();
            _parents.Clear();
            _children.Clear();
            for (int s = 0; s < snapParents.Length; s++)
            {
                ulong child = Map(snapParents[s].Key);
                if (!_parents.TryGetValue(child, out var list))
                    _parents[child] = list = new List<ParentEdge>(snapParents[s].Value.Count);
                for (int i = 0; i < snapParents[s].Value.Count; i++)
                {
                    ulong par = Map(snapParents[s].Value[i].ParentId);
                    if (par == 0 || par == child) continue;
                    bool dup = false;
                    for (int k = 0; k < list.Count; k++)
                    {
                        if (list[k].ParentId == par)
                        {
                            if (list[k].IsAdoptive && !snapParents[s].Value[i].IsAdoptive)
                                list[k] = new ParentEdge(par, false);
                            dup = true;
                            break;
                        }
                    }
                    if (!dup)
                    {
                        list.Add(new ParentEdge(par, snapParents[s].Value[i].IsAdoptive));
                        AddChildIndex(par, child);
                    }
                }
                list.Sort(static (x, y) => x.ParentId.CompareTo(y.ParentId));
                if (list.Count == 0) _parents.Remove(child);
            }

            var snapClutches = _clutches.ToArray();
            _clutches.Clear();
            foreach (var (lid, cid) in snapClutches) _clutches[Map(lid)] = cid;

            var snapSpouses = _spouses.ToArray();
            _spouses.Clear();
            foreach (var (a, b) in snapSpouses)
            {
                ulong ma = Map(a), mb = Map(b);
                if (ma != 0 && mb != 0 && ma != mb) _spouses[ma] = mb;
            }

            var snapLate = _lateSpouses.ToArray();
            _lateSpouses.Clear();
            foreach (var (owner, list) in snapLate)
            {
                ulong mo = Map(owner);
                var mapped = new List<ulong>(list.Count);
                for (int i = 0; i < list.Count; i++)
                {
                    ulong ml = Map(list[i]);
                    if (ml != 0 && ml != mo && !mapped.Contains(ml)) mapped.Add(ml);
                }
                mapped.Sort();
                if (mapped.Count > 0) _lateSpouses[mo] = mapped;
            }

            var snapSworn = _swornKin.ToArray();
            _swornKin.Clear();
            foreach (var (a, b) in snapSworn)
            {
                ulong ma = Map(a), mb = Map(b);
                if (ma != mb) _swornKin.Add(ma < mb ? (ma, mb) : (mb, ma));
            }

            var snapMentors = _mentorships.ToArray();
            _mentorships.Clear();
            foreach (var (m, ap) in snapMentors)
            {
                ulong mm = Map(m), ma = Map(ap);
                if (mm != ma) _mentorships.Add((mm, ma));
            }

            var snapRom = _romances.ToArray();
            _romances.Clear();
            foreach (var ((a, b), link) in snapRom)
            {
                ulong ma = Map(a), mb = Map(b);
                if (ma != mb) _romances[ma < mb ? (ma, mb) : (mb, ma)] = link;
            }

            var snapPrefs = _preferences.ToArray();
            _preferences.Clear();
            foreach (var (lid, pref) in snapPrefs) _preferences[Map(lid)] = pref;

            var snapVend = _vendettas.ToArray();
            _vendettas.Clear();
            foreach (var (lid, list) in snapVend)
            {
                var mapped = new List<VendettaRecord>(list.Count);
                for (int i = 0; i < list.Count; i++)
                    mapped.Add(list[i] with { VictimLastingId = Map(list[i].VictimLastingId) });
                _vendettas[Map(lid)] = mapped;
            }

            var snapDead = _deceased.ToArray();
            _deceased.Clear();
            foreach (ulong d in snapDead) _deceased.Add(Map(d));
        }
        finally { EndEdit(); }
    }

    Dictionary<ulong, ulong> BuildCollisionSafeMap(IReadOnlyDictionary<ulong, ulong> map)
    {
        var effective = new Dictionary<ulong, ulong>(map.Count);
        var reserved = new HashSet<ulong>();
        foreach (var (k, v) in map)
        {
            effective[k] = v;
            reserved.Add(k);
            reserved.Add(v);
        }

        var allReal = new SortedSet<ulong>();
        void Note(ulong id) { if (id != 0 && !IsVirtualNode(id)) allReal.Add(id); }

        foreach (var (child, edges) in _parents)
        {
            Note(child);
            for (int i = 0; i < edges.Count; i++) Note(edges[i].ParentId);
        }
        foreach (ulong lid in _clutches.Keys) Note(lid);
        foreach (var (a, b) in _spouses) { Note(a); Note(b); }
        foreach (var (o, list) in _lateSpouses) { Note(o); for (int i = 0; i < list.Count; i++) Note(list[i]); }
        foreach (var (a, b) in _swornKin) { Note(a); Note(b); }
        foreach (var (m, a) in _mentorships) { Note(m); Note(a); }
        foreach (var (a, b) in _romances.Keys) { Note(a); Note(b); }
        foreach (ulong lid in _preferences.Keys) Note(lid);
        foreach (var (lid, list) in _vendettas) { Note(lid); for (int i = 0; i < list.Count; i++) Note(list[i].VictimLastingId); }
        foreach (ulong d in _deceased) Note(d);

        var targetSet = new HashSet<ulong>(map.Values);
        ulong nextDisplaced = 0xFFFF_FFFE_0000_0001UL;
        foreach (ulong id in allReal)
        {
            if (effective.ContainsKey(id) || !targetSet.Contains(id)) continue;
            while (reserved.Contains(nextDisplaced) || allReal.Contains(nextDisplaced) || IsVirtualNode(nextDisplaced))
                nextDisplaced++;
            effective[id] = nextDisplaced;
            reserved.Add(nextDisplaced);
            nextDisplaced++;
        }
        return effective;
    }

    #endregion

    #region Serialization and Determinism Hashing

    public void Write(BinaryWriter w)
    {
        w.Write(_nextVirtualSeq);
        w.Write(_nextClutchId);

        w.Write(_parents.Count);
        foreach (var (child, edges) in _parents)
        {
            w.Write(child);
            w.Write(edges.Count);
            for (int i = 0; i < edges.Count; i++)
            {
                w.Write(edges[i].ParentId);
                w.Write(edges[i].IsAdoptive);
            }
        }

        w.Write(_clutches.Count);
        foreach (var (lid, cid) in _clutches)
        {
            w.Write(lid);
            w.Write(cid);
        }

        w.Write(_spouses.Count);
        foreach (var (a, b) in _spouses)
        {
            w.Write(a);
            w.Write(b);
        }

        w.Write(_lateSpouses.Count);
        foreach (var (widow, list) in _lateSpouses)
        {
            w.Write(widow);
            w.Write(list.Count);
            for (int i = 0; i < list.Count; i++) w.Write(list[i]);
        }

        w.Write(_swornKin.Count);
        foreach (var (a, b) in _swornKin)
        {
            w.Write(a);
            w.Write(b);
        }

        w.Write(_mentorships.Count);
        foreach (var (m, ap) in _mentorships)
        {
            w.Write(m);
            w.Write(ap);
        }

        w.Write(_romances.Count);
        foreach (var ((a, b), link) in _romances)
        {
            w.Write(a);
            w.Write(b);
            link.Write(w);
        }

        w.Write(_preferences.Count);
        foreach (var (lid, pref) in _preferences)
        {
            w.Write(lid);
            w.Write((byte)pref);
        }

        w.Write(_vendettas.Count);
        foreach (var (lid, list) in _vendettas)
        {
            w.Write(lid);
            w.Write(list.Count);
            for (int i = 0; i < list.Count; i++) list[i].Write(w);
        }

        w.Write(_deceased.Count);
        foreach (ulong d in _deceased) w.Write(d);

        w.Write(_rolledGroups.Count);
        foreach (string gk in _rolledGroups) w.Write(gk);

        w.Write(_virtualNodes.Count);
        foreach (ulong v in _virtualNodes) w.Write(v);
    }

    public void Read(BinaryReader r, int saveVersion = 11, IReadOnlySet<ulong>? knownRealIds = null)
    {
        BeginEdit();
        try { ReadTables(r, saveVersion, knownRealIds); }
        finally { EndEdit(); }
    }

    void ReadTables(BinaryReader r, int saveVersion, IReadOnlySet<ulong>? knownRealIds)
    {
        ClearTables();
        _nextVirtualSeq = r.ReadUInt64();
        _nextClutchId = r.ReadUInt32();

        for (int n = r.ReadInt32(); n > 0; n--)
        {
            ulong child = r.ReadUInt64();
            int ec = r.ReadInt32();
            var list = new List<ParentEdge>(ec);
            for (int i = 0; i < ec; i++)
            {
                ulong pid = r.ReadUInt64();
                bool adopt = r.ReadBoolean();
                list.Add(new ParentEdge(pid, adopt));
                AddChildIndex(pid, child);
            }
            list.Sort(static (x, y) => x.ParentId.CompareTo(y.ParentId));
            if (list.Count > 0) _parents[child] = list;
        }

        for (int n = r.ReadInt32(); n > 0; n--)
        {
            ulong lid = r.ReadUInt64();
            uint cid = r.ReadUInt32();
            _clutches[lid] = cid;
        }

        for (int n = r.ReadInt32(); n > 0; n--)
        {
            ulong a = r.ReadUInt64();
            ulong b = r.ReadUInt64();
            _spouses[a] = b;
        }

        for (int n = r.ReadInt32(); n > 0; n--)
        {
            ulong widow = r.ReadUInt64();
            int lc = r.ReadInt32();
            var list = new List<ulong>(lc);
            for (int i = 0; i < lc; i++) list.Add(r.ReadUInt64());
            list.Sort();
            if (list.Count > 0) _lateSpouses[widow] = list;
        }

        for (int n = r.ReadInt32(); n > 0; n--)
        {
            ulong a = r.ReadUInt64();
            ulong b = r.ReadUInt64();
            _swornKin.Add(a < b ? (a, b) : (b, a));
        }

        for (int n = r.ReadInt32(); n > 0; n--)
        {
            ulong m = r.ReadUInt64();
            ulong ap = r.ReadUInt64();
            _mentorships.Add((m, ap));
        }

        for (int n = r.ReadInt32(); n > 0; n--)
        {
            ulong a = r.ReadUInt64();
            ulong b = r.ReadUInt64();
            var link = RomanceLink.Read(r);
            _romances[a < b ? (a, b) : (b, a)] = link;
        }

        for (int n = r.ReadInt32(); n > 0; n--)
        {
            ulong lid = r.ReadUInt64();
            var pref = (RomancePreference)r.ReadByte();
            if (pref != RomancePreference.OpenAny) _preferences[lid] = pref;
        }

        for (int n = r.ReadInt32(); n > 0; n--)
        {
            ulong lid = r.ReadUInt64();
            int vc = r.ReadInt32();
            var list = new List<VendettaRecord>(vc);
            for (int i = 0; i < vc; i++) list.Add(VendettaRecord.Read(r));
            if (list.Count > 0) _vendettas[lid] = list;
        }

        for (int n = r.ReadInt32(); n > 0; n--)
            _deceased.Add(r.ReadUInt64());

        for (int n = r.ReadInt32(); n > 0; n--)
            _rolledGroups.Add(r.ReadString());

        if (saveVersion >= 11 && r.BaseStream.Position < r.BaseStream.Length)
        {
            for (int n = r.ReadInt32(); n > 0; n--)
            {
                ulong v = r.ReadUInt64();
                if (v != 0) _virtualNodes.Add(v);
            }
            PruneOrphanVirtualNodes();
        }
        else
        {
            // Migrate SaveVersion 10 virtual nodes (0x4000_0000_0000_0000 | seq where 1 <= seq < _nextVirtualSeq)
            // without touching any real LastingId whose 32-bit _prefix had bit 62 set, and remap them to V11 (seq << 32) virtual IDs.
            ulong legacyBound = _nextVirtualSeq;
            var allReals = new HashSet<ulong>();
            if (knownRealIds is not null)
                foreach (ulong rid in knownRealIds) allReals.Add(rid);
            foreach (ulong k in _clutches.Keys) allReals.Add(k);
            foreach (var (a, b) in _spouses) { allReals.Add(a); allReals.Add(b); }
            foreach (var (a, list) in _lateSpouses) { allReals.Add(a); for (int i = 0; i < list.Count; i++) allReals.Add(list[i]); }
            foreach (var (a, b) in _swornKin) { allReals.Add(a); allReals.Add(b); }
            foreach (var (m, ap) in _mentorships) { allReals.Add(m); allReals.Add(ap); }
            foreach (var ((a, b), _) in _romances) { allReals.Add(a); allReals.Add(b); }
            foreach (ulong k in _preferences.Keys) allReals.Add(k);
            foreach (var (k, list) in _vendettas) { allReals.Add(k); for (int i = 0; i < list.Count; i++) allReals.Add(list[i].VictimLastingId); }
            foreach (ulong d in _deceased) allReals.Add(d);

            bool IsLegacyV10Virtual(ulong id) =>
                (id >> 32) == 0x4000_0000u && (uint)id > 0 && (ulong)(uint)id < legacyBound && !allReals.Contains(id);

            var legacyVNodes = new SortedSet<ulong>();
            foreach (var (child, edges) in _parents)
            {
                if (IsLegacyV10Virtual(child)) legacyVNodes.Add(child);
                for (int i = 0; i < edges.Count; i++)
                    if (IsLegacyV10Virtual(edges[i].ParentId)) legacyVNodes.Add(edges[i].ParentId);
            }

            if (legacyVNodes.Count > 0)
            {
                _nextVirtualSeq = 1;
                var remap = new Dictionary<ulong, ulong>(legacyVNodes.Count);
                foreach (ulong oldV in legacyVNodes)
                    remap[oldV] = AllocVirtualNode();

                var snapshotParents = _parents.ToArray();
                _parents.Clear();
                _children.Clear();
                for (int s = 0; s < snapshotParents.Length; s++)
                {
                    ulong newChild = remap.TryGetValue(snapshotParents[s].Key, out ulong rc) ? rc : snapshotParents[s].Key;
                    var oldEdges = snapshotParents[s].Value;
                    var newEdges = new List<ParentEdge>(oldEdges.Count);
                    for (int i = 0; i < oldEdges.Count; i++)
                    {
                        ulong newPar = remap.TryGetValue(oldEdges[i].ParentId, out ulong rp) ? rp : oldEdges[i].ParentId;
                        newEdges.Add(new ParentEdge(newPar, oldEdges[i].IsAdoptive));
                        AddChildIndex(newPar, newChild);
                    }
                    newEdges.Sort(static (x, y) => x.ParentId.CompareTo(y.ParentId));
                    if (newEdges.Count > 0) _parents[newChild] = newEdges;
                }
                PruneOrphanVirtualNodes();
            }
            else
            {
                _nextVirtualSeq = 1;
            }
        }
    }

    public void Hash(ref StateHasher hasher)
    {
        hasher.Add(_nextVirtualSeq);
        hasher.Add(_nextClutchId);

        hasher.Add(_parents.Count);
        foreach (var (child, edges) in _parents)
        {
            hasher.Add(child);
            hasher.Add(edges.Count);
            for (int i = 0; i < edges.Count; i++)
            {
                hasher.Add(edges[i].ParentId);
                hasher.Add(edges[i].IsAdoptive ? 1 : 0);
            }
        }

        hasher.Add(_clutches.Count);
        foreach (var (lid, cid) in _clutches)
        {
            hasher.Add(lid);
            hasher.Add(cid);
        }

        hasher.Add(_spouses.Count);
        foreach (var (a, b) in _spouses)
        {
            hasher.Add(a);
            hasher.Add(b);
        }

        hasher.Add(_lateSpouses.Count);
        foreach (var (widow, list) in _lateSpouses)
        {
            hasher.Add(widow);
            hasher.Add(list.Count);
            for (int i = 0; i < list.Count; i++) hasher.Add(list[i]);
        }

        hasher.Add(_swornKin.Count);
        foreach (var (a, b) in _swornKin)
        {
            hasher.Add(a);
            hasher.Add(b);
        }

        hasher.Add(_mentorships.Count);
        foreach (var (m, ap) in _mentorships)
        {
            hasher.Add(m);
            hasher.Add(ap);
        }

        hasher.Add(_romances.Count);
        foreach (var ((a, b), link) in _romances)
        {
            hasher.Add(a);
            hasher.Add(b);
            link.Hash(ref hasher);
        }

        hasher.Add(_preferences.Count);
        foreach (var (lid, pref) in _preferences)
        {
            hasher.Add(lid);
            hasher.Add((int)pref);
        }

        hasher.Add(_vendettas.Count);
        foreach (var (lid, list) in _vendettas)
        {
            hasher.Add(lid);
            hasher.Add(list.Count);
            for (int i = 0; i < list.Count; i++) list[i].Hash(ref hasher);
        }

        hasher.Add(_deceased.Count);
        foreach (ulong d in _deceased) hasher.Add(d);

        hasher.Add(_rolledGroups.Count);
        foreach (string gk in _rolledGroups) hasher.Add(Rng.StableHash(gk));

        hasher.Add(_virtualNodes.Count);
        foreach (ulong v in _virtualNodes) hasher.Add(v);
    }

    #endregion
}

/// <summary>
/// Canonical preset relationship links and romance locks loaded from <c>presets/*.json</c> (<c>canonicalKin</c> and <c>romanceLocked</c>).
/// </summary>
public sealed record CanonicalKinEntry(
    string ActorRecordId,
    string ActorName,
    string TargetRecordId,
    string TargetName,
    KinLinkAction Relation);

public static class CanonicalKinPresets
{
    static readonly List<CanonicalKinEntry> s_links = [];
    static readonly HashSet<string> s_romanceLockedRecords = new(StringComparer.OrdinalIgnoreCase);
    static readonly HashSet<string> s_romanceLockedNames = new(StringComparer.OrdinalIgnoreCase);

    static readonly JsonDocumentOptions DocOptions = new()
    {
        AllowTrailingCommas = true,
        CommentHandling = JsonCommentHandling.Skip,
    };

    public static IReadOnlyList<CanonicalKinEntry> Links => s_links;
    public static int Count => s_links.Count;

    public static void Reset()
    {
        s_links.Clear();
        s_romanceLockedRecords.Clear();
        s_romanceLockedNames.Clear();
    }

    public static bool IsRomanceLocked(string? recordId, string? name, bool isUnique)
    {
        if (!string.IsNullOrEmpty(recordId) && s_romanceLockedRecords.Contains(recordId))
            return true;
        if (isUnique && !string.IsNullOrEmpty(name) && s_romanceLockedNames.Contains(name))
            return true;
        return false;
    }

    public static int LoadJson(string json)
    {
        using var doc = JsonDocument.Parse(json, DocOptions);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object) return 0;

        int added = 0;
        if (root.TryGetProperty("replaceCanonicalKin", out var rep) && rep.ValueKind == JsonValueKind.True)
            Reset();

        if (root.TryGetProperty("canonicalKin", out var arr) && arr.ValueKind == JsonValueKind.Array)
        {
            foreach (var el in arr.EnumerateArray())
            {
                if (el.ValueKind != JsonValueKind.Object) continue;
                string aRec = GetStr(el, "actorRecordId");
                string aName = GetStr(el, "actorName");
                string tRec = GetStr(el, "targetRecordId");
                string tName = GetStr(el, "targetName");
                string relRaw = GetStr(el, "relation");
                if ((aRec.Length == 0 && aName.Length == 0) || (tRec.Length == 0 && tName.Length == 0)) continue;
                if (!TryParseRelation(relRaw, out var action)) continue;
                s_links.Add(new CanonicalKinEntry(aRec, aName, tRec, tName, action));
                added++;
            }
        }

        if (root.TryGetProperty("romanceLocked", out var locks) && locks.ValueKind == JsonValueKind.Array)
        {
            foreach (var el in locks.EnumerateArray())
            {
                if (el.ValueKind == JsonValueKind.String && el.GetString() is { Length: > 0 } raw)
                {
                    s_romanceLockedRecords.Add(raw.Trim());
                }
                else if (el.ValueKind == JsonValueKind.Object)
                {
                    string rid = GetStr(el, "recordId");
                    string nm = GetStr(el, "name");
                    if (rid.Length > 0) s_romanceLockedRecords.Add(rid);
                    if (nm.Length > 0) s_romanceLockedNames.Add(nm);
                }
            }
        }
        return added;
    }

    static bool TryParseRelation(string raw, out KinLinkAction action)
    {
        action = KinLinkAction.BloodParentOfTarget;
        return raw.Trim().ToLowerInvariant() switch
        {
            "blood_parent" or "parent" => Set(KinLinkAction.BloodParentOfTarget, out action),
            "blood_child" or "child" => Set(KinLinkAction.BloodChildOfTarget, out action),
            "blood_sibling" or "sibling" => Set(KinLinkAction.BloodSibling, out action),
            "blood_cousin" or "cousin" => Set(KinLinkAction.BloodCousin, out action),
            "clutchmate" => Set(KinLinkAction.Clutchmate, out action),
            "adoptive_parent" => Set(KinLinkAction.AdoptiveParentOfTarget, out action),
            "adoptive_child" => Set(KinLinkAction.AdoptiveChildOfTarget, out action),
            "adoptive_sibling" => Set(KinLinkAction.AdoptiveSibling, out action),
            "spouse" => Set(KinLinkAction.Spouse, out action),
            "sworn_sibling" => Set(KinLinkAction.SwornSibling, out action),
            "mentor" => Set(KinLinkAction.MentorOfTarget, out action),
            "apprentice" => Set(KinLinkAction.ApprenticeOfTarget, out action),
            _ => false,
        };

        static bool Set(KinLinkAction val, out KinLinkAction dest) { dest = val; return true; }
    }

    static string GetStr(JsonElement el, string prop) =>
        el.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.String ? (v.GetString()?.Trim() ?? "") : "";
}
