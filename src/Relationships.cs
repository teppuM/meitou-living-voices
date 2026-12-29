using System.IO;
using Meitou.Simulation;

namespace LivingVoices;

/// <summary>
/// Readable social standing resolved naturally from directional Warmth, Trust, Respect, and temperament
/// (or seeded manually from the Bonds tab). Continues to evolve naturally as deeds accumulate.
/// </summary>
public enum SocialStanding : byte
{
    None = 0,
    Friend = 1,
    CloseFriend = 2,
    TrustedComrade = 3,
    FriendlyRival = 4,
    BitterRival = 5,
    Disliked = 6,
    BitterEnemy = 7,
}

/// <summary>
/// Manual backstory or relationship presets selectable in the Bonds tab (with or without Romance enabled).
/// </summary>
public enum BondPresetKind : byte
{
    NeutralAcquaintances = 0,
    Friends = 1,
    CloseFriends = 2,
    TrustedComrades = 3,
    FriendlyRivals = 4,
    BitterRivals = 5,
    BitterEnemies = 6,
}

/// <summary>
/// Discrete regard band along any of the three directional axes (Cold/Neutral/Warm, Suspicious/Neutral/Trusting, Contempt/Neutral/Reverent).
/// </summary>
public enum RegardBand : byte
{
    Low = 0,
    Neutral = 1,
    High = 2,
}

/// <summary>
/// Signal magnitude class enforcing tiered pacing caps: cheap talk is capped small and discounted by low Trust,
/// while costly deeds bypass verbal discounting and can spike a temporary grace buffer.
/// </summary>
public enum SignalClass : byte
{
    Cheap = 0,
    Costly = 1,
}

/// <summary>
/// Concrete shared memories recorded from real simulation events. Memories are strictly topic-gated when rendered into dialogue.
/// </summary>
public enum MemoryKind : byte
{
    None = 0,
    SavedMyLife = 1,
    CarriedMeOut = 2,
    PutMeToBed = 3,
    FreedFromCage = 4,
    FoughtTogether = 5,
    FriendlyFire = 6,
    SawMeFall = 7,
    WitnessedCrime = 8,
    TradedTogether = 9,
    RecruitedTogether = 10,
    SharedRoads = 11,
    LostMutualFriend = 12,
    UnresolvedExchange = 13,
    // Growth milestones: the target's own personality moved across a band (PersonalityGrowth), seen by a squadmate.
    GrewBolder = 14,
    Hardened = 15,
    WarmedUp = 16,
    Humbled = 17,
    // Spillover apology: speaker snapped harshly at a warm ally from displaced anger and wants to make amends once cooled.
    SnappedAtAlly = 18,
    // Bereavement & absence memories: fallen family/partners and old comrades who left or moved on.
    FallenKin = 19,
    PartedWays = 20,
}

/// <summary>
/// Broad topic categories used to gate memory callbacks so unrelated memories never intrude as non-sequiturs.
/// </summary>
public enum DialogueTopic : byte
{
    PatchingUp = 0,
    AfterBattle = 1,
    RoadArrival = 2,
    TavernChatter = 3,
    Grief = 4,
    CrimeReaction = 5,
    CombatTaunt = 6,
    AllyDown = 7,
}

/// <summary>
/// One remembered event between an observer and a target.
/// </summary>
public sealed record SharedMemory(MemoryKind Kind, double GameHours, string Detail, int Strength)
{
    public static string Label(MemoryKind kind) => kind switch
    {
        MemoryKind.SavedMyLife => "Patched me up",
        MemoryKind.CarriedMeOut => "Carried me out of danger",
        MemoryKind.PutMeToBed => "Got me into a bed",
        MemoryKind.FreedFromCage => "Freed me from a cage",
        MemoryKind.FoughtTogether => "Fought side by side",
        MemoryKind.FriendlyFire => "Hit me in a fight",
        MemoryKind.SawMeFall => "Saw me go down",
        MemoryKind.WitnessedCrime => "Caught committing a crime",
        MemoryKind.TradedTogether => "Traded together",
        MemoryKind.RecruitedTogether => "Joined up together",
        MemoryKind.SharedRoads => "Walked the same roads",
        MemoryKind.LostMutualFriend => "Shared a hard loss",
        MemoryKind.UnresolvedExchange => "Unfinished argument",
        MemoryKind.GrewBolder => "Grew bolder",
        MemoryKind.Hardened => "Grew harder",
        MemoryKind.WarmedUp => "Warmed up",
        MemoryKind.Humbled => "Was humbled",
        MemoryKind.SnappedAtAlly => "Snapped at them in anger",
        MemoryKind.FallenKin => "Mourned fallen kin",
        MemoryKind.PartedWays => "Parted ways with an old comrade",
        _ => "None",
    };

    /// <summary>
    /// Strict topic relevance gate (Checklist Rule 1): only returns true when <paramref name="kind"/> naturally fits <paramref name="topic"/>.
    /// Active emergencies (PatchingUp, CrimeReaction) never get hijacked by general reminiscences or unfinished-argument prompts.
    /// </summary>
    public static bool FitsTopic(MemoryKind kind, DialogueTopic topic) => topic switch
    {
        DialogueTopic.PatchingUp => false,
        DialogueTopic.AfterBattle => kind is MemoryKind.FoughtTogether or MemoryKind.SavedMyLife or MemoryKind.CarriedMeOut or MemoryKind.PutMeToBed or MemoryKind.FriendlyFire or MemoryKind.SawMeFall or MemoryKind.UnresolvedExchange or MemoryKind.GrewBolder or MemoryKind.Hardened or MemoryKind.WarmedUp or MemoryKind.Humbled or MemoryKind.SnappedAtAlly or MemoryKind.LostMutualFriend or MemoryKind.FallenKin,
        DialogueTopic.RoadArrival => kind is MemoryKind.SharedRoads or MemoryKind.RecruitedTogether or MemoryKind.FoughtTogether or MemoryKind.TradedTogether or MemoryKind.PutMeToBed or MemoryKind.WitnessedCrime or MemoryKind.GrewBolder or MemoryKind.Hardened or MemoryKind.WarmedUp or MemoryKind.Humbled or MemoryKind.SnappedAtAlly or MemoryKind.LostMutualFriend or MemoryKind.FallenKin or MemoryKind.PartedWays,
        DialogueTopic.TavernChatter => kind is MemoryKind.UnresolvedExchange or MemoryKind.SharedRoads or MemoryKind.FoughtTogether or MemoryKind.TradedTogether or MemoryKind.RecruitedTogether or MemoryKind.FreedFromCage or MemoryKind.SavedMyLife or MemoryKind.CarriedMeOut or MemoryKind.PutMeToBed or MemoryKind.FriendlyFire or MemoryKind.WitnessedCrime or MemoryKind.GrewBolder or MemoryKind.Hardened or MemoryKind.WarmedUp or MemoryKind.Humbled or MemoryKind.SnappedAtAlly or MemoryKind.LostMutualFriend or MemoryKind.FallenKin or MemoryKind.PartedWays,
        DialogueTopic.Grief => kind is MemoryKind.LostMutualFriend or MemoryKind.FallenKin,
        DialogueTopic.CrimeReaction => false,
        DialogueTopic.CombatTaunt => false,
        DialogueTopic.AllyDown => false,
        _ => false,
    };
}

/// <summary>
/// Trait-derived modifiers shaping how one observer absorbs a relationship signal toward one target.
/// Computed from the observer's and target's traits in <see cref="PersonalityProfile"/>.
/// </summary>
public readonly record struct SocialSignalModifiers(
    bool Loner,
    bool FastFriend,
    bool Cliquish,
    bool SameCircle,
    bool Paranoid,
    bool Cynical,
    bool Gullible,
    bool Deferential,
    bool SoftHearted,
    bool GrudgeHolder,
    bool Forgiving,
    bool TargetWellLiked,
    bool TargetSilverTongue,
    bool ObserverCold = false,
    bool ObserverHarsh = false,
    int ClashScore = 0)
{
    public static SocialSignalModifiers From(PersonalityProfile? observer, PersonalityProfile? target, bool sameCircle = false)
    {
        bool obsCold = observer is not null && (observer.Warmth <= -25 || observer.BasePersonality is StockPersonality.Cruel or StockPersonality.Traitorous);
        bool obsHarsh = observer is not null && (observer.Warmth <= -45
            || observer.BasePersonality == StockPersonality.Cruel
            || observer.HasTrait(TraitCatalog.Strict)
            || observer.HasTrait(TraitCatalog.Troublemaker)
            || observer.HasTrait(TraitCatalog.GrudgeHolder));
        return new(
            Loner: observer?.HasTrait(TraitCatalog.Loner) ?? false,
            FastFriend: observer?.HasTrait(TraitCatalog.FastFriend) ?? false,
            Cliquish: observer?.HasTrait(TraitCatalog.Cliquish) ?? false,
            SameCircle: sameCircle,
            Paranoid: observer?.HasTrait(TraitCatalog.Paranoid) ?? false,
            Cynical: observer?.HasTrait(TraitCatalog.Cynical) ?? false,
            Gullible: observer?.HasTrait(TraitCatalog.Gullible) ?? false,
            Deferential: observer?.HasTrait(TraitCatalog.Deferential) ?? false,
            SoftHearted: observer?.HasTrait(TraitCatalog.SoftHearted) ?? false,
            GrudgeHolder: observer?.HasTrait(TraitCatalog.GrudgeHolder) ?? false,
            Forgiving: observer?.HasTrait(TraitCatalog.Forgiving) ?? false,
            TargetWellLiked: target?.HasTrait(TraitCatalog.WellLiked) ?? false,
            TargetSilverTongue: target?.HasTrait(TraitCatalog.SilverTongue) ?? false,
            ObserverCold: obsCold,
            ObserverHarsh: obsHarsh,
            ClashScore: ComputeClash(observer, target));
    }

    /// <summary>
    /// Measures innate personality and trait friction (0 = compatible, 1 = mild rub, 2+ = sharp clash) between two profiles.
    /// Drives realistic antipathy between opposing temperaments, egos, and codes of conduct.
    /// </summary>
    public static int ComputeClash(PersonalityProfile? observer, PersonalityProfile? target)
    {
        if (observer is null || target is null) return 0;
        int clash = 0;

        // Direct trait conflicts (any pair of distinct traits that clash in TraitCatalog;
        // shared identical traits indicate common ground, not a conflict).
        for (int i = 0; i < observer.Traits.Count; i++)
        {
            var a = TraitCatalog.Find(observer.Traits[i].Id);
            if (a is null) continue;
            for (int j = 0; j < target.Traits.Count; j++)
            {
                var b = TraitCatalog.Find(target.Traits[j].Id);
                if (b is not null && !string.Equals(a.Id, b.Id, StringComparison.Ordinal) && TraitCatalog.Conflicts(a, b))
                    clash++;
            }
        }

        // Order vs disorder / law vs crime friction.
        bool obsOrder = observer.HasTrait(TraitCatalog.Upright) || observer.HasTrait(TraitCatalog.Strict) || observer.HasTrait(TraitCatalog.Zealous);
        bool tgtDisorder = target.HasTrait(TraitCatalog.Corrupt) || target.HasTrait(TraitCatalog.LightFingered) || target.HasTrait(TraitCatalog.Idler) || target.HasTrait(TraitCatalog.Troublemaker);
        if (obsOrder && tgtDisorder) clash++;

        bool obsDisorder = observer.HasTrait(TraitCatalog.Corrupt) || observer.HasTrait(TraitCatalog.LightFingered) || observer.HasTrait(TraitCatalog.Troublemaker);
        bool tgtOrder = target.HasTrait(TraitCatalog.Upright) || target.HasTrait(TraitCatalog.Strict) || target.HasTrait(TraitCatalog.Snitch);
        if (obsDisorder && tgtOrder) clash++;

        // Temperament polarity: ice-cold/cruel vs very warm/soft-hearted grate on each other.
        bool obsVeryCold = observer.Warmth <= -40 || observer.BasePersonality == StockPersonality.Cruel;
        bool tgtVeryWarm = target.Warmth >= 40 || target.BasePersonality == StockPersonality.Kind || target.HasTrait(TraitCatalog.SoftHearted);
        bool obsVeryWarm = observer.Warmth >= 40 || observer.BasePersonality == StockPersonality.Kind || observer.HasTrait(TraitCatalog.SoftHearted);
        bool tgtVeryCold = target.Warmth <= -40 || target.BasePersonality == StockPersonality.Cruel;
        if ((obsVeryCold && tgtVeryWarm) || (obsVeryWarm && tgtVeryCold)) clash++;

        // Double high-pride ego friction: only genuinely arrogant, thin-skinned alphas butt heads,
        // never ordinary proud warriors or warm/agreeable comrades.
        bool egoSmoothed = observer.HasTrait(TraitCatalog.Deferential) || observer.HasTrait(TraitCatalog.Peacemaker)
            || observer.HasTrait(TraitCatalog.Forgiving) || observer.HasTrait(TraitCatalog.WellLiked)
            || target.HasTrait(TraitCatalog.Deferential) || target.HasTrait(TraitCatalog.Peacemaker)
            || target.HasTrait(TraitCatalog.Forgiving) || target.HasTrait(TraitCatalog.WellLiked);
        if (!egoSmoothed && observer.Pride >= 65 && target.Pride >= 65
            && (observer.Warmth < 20 || target.Warmth < 20))
            clash++;

        // Loners and terse cynics are rubbed raw by gossips or very talkative squadmates.
        if ((observer.HasTrait(TraitCatalog.Loner) || observer.HasTrait(TraitCatalog.Cynical))
            && (target.HasTrait(TraitCatalog.Gossip) || target.Cadence >= 45))
            clash++;

        return Math.Min(clash, 3);
    }
}

/// <summary>
/// Directional relationship record from one character (Observer) toward another (Target).
/// Separates slow permanent baselines (Warmth, Trust, Respect) from fast-decaying temporary grace buffers so costly deeds
/// break hostility deadlocks without instant forgiveness, while keeping all three axes orthogonal.
/// </summary>
public sealed class BondRecord
{
    public const int MaxMemories = 6;
    public const int CheapCap = 4;
    public const int CostlyCap = 25;
    public const int MaxGrace = 40;

    /// <summary>Permanent baseline: Cold (-100) to Warm (+100).</summary>
    public int Warmth { get; set; }
    /// <summary>Permanent baseline: Suspicious (-100) to Trusting (+100).</summary>
    public int Trust { get; set; }
    /// <summary>Permanent baseline: Contempt (-100) to Reverent (+100).</summary>
    public int Respect { get; set; }

    /// <summary>Fast-decaying temporary momentum buffers added to permanent baselines.</summary>
    public int GraceWarmth { get; set; }
    public int GraceTrust { get; set; }
    public int GraceRespect { get; set; }

    /// <summary>Game hour of the last meaningful interaction.</summary>
    public double LastInteractionHour { get; set; }
    /// <summary>Game hour until which idle chatter between rivals is suppressed to avoid petty re-trigger loops.</summary>
    public double AvoidUntilHour { get; set; }
    /// <summary>Game hour of the last periodic decay pass.</summary>
    public double LastDecayHour { get; set; }

    /// <summary>Anti-spam rolling window for repeated identical signal types.</summary>
    public byte RecentSignalTag { get; set; }
    public int RecentSignalCount { get; set; }
    public double RecentSignalHour { get; set; }

    /// <summary>Most recent and strongest shared memories (bounded to <see cref="MaxMemories"/>).</summary>
    public List<SharedMemory> Memories { get; } = [];

    /// <summary>True once the observer has been introduced to (or shares a faction/history with) the target and knows their name.</summary>
    public bool Acquainted { get; set; }

    /// <summary>Earned dyadic nickname or epithet this observer uses for the target (saved since format 8; empty if none).</summary>
    public string Moniker { get; set; } = "";

    /// <summary>True when competitive friendly-rivalry banter was seeded or sparked on this bond (saved since format 10).</summary>
    public bool FriendlyRival { get; set; }

    public int EffectiveWarmth => Math.Clamp(Warmth + GraceWarmth, -100, 100);
    public int EffectiveTrust => Math.Clamp(Trust + GraceTrust, -100, 100);
    public int EffectiveRespect => Math.Clamp(Respect + GraceRespect, -100, 100);

    /// <summary>True once shared deeds have built solid trust and respect strong enough to overcome a mild personality rub.</summary>
    public bool IsProvenBond => EffectiveTrust >= 25 && EffectiveRespect >= 20;

    public RegardBand WarmthBand => BandOf(EffectiveWarmth);
    public RegardBand TrustBand => BandOf(EffectiveTrust);
    public RegardBand RespectBand => BandOf(EffectiveRespect);

    public bool IsAvoiding(double nowHours) => nowHours < AvoidUntilHour;

    public static RegardBand BandOf(int value) => value <= -20 ? RegardBand.Low : value >= 20 ? RegardBand.High : RegardBand.Neutral;

    public static string StandingLabel(SocialStanding s) => s switch
    {
        SocialStanding.Friend => "Friend",
        SocialStanding.CloseFriend => "Close Friend",
        SocialStanding.TrustedComrade => "Trusted Comrade",
        SocialStanding.FriendlyRival => "Friendly Rival",
        SocialStanding.BitterRival => "Bitter Rival",
        SocialStanding.Disliked => "Disliked",
        SocialStanding.BitterEnemy => "Bitter Enemy",
        _ => "",
    };

    /// <summary>
    /// Resolves the readable social standing between observer and target from live effective Warmth, Trust, and Respect
    /// (plus competitive pride or explicit friendly-rivalry flag), so friendships, comradeship, rivalries, and enmity
    /// unfold organically from gameplay without requiring manual labels.
    /// </summary>
    public SocialStanding ResolveStanding(PersonalityProfile? observer = null, PersonalityProfile? target = null)
    {
        int w = EffectiveWarmth;
        int t = EffectiveTrust;
        int r = EffectiveRespect;

        if (w <= -40 && (t <= -30 || r <= -25))
            return SocialStanding.BitterEnemy;
        if (w <= -20 && r >= 20)
            return SocialStanding.BitterRival;
        if (w <= -22 || t <= -25)
            return SocialStanding.Disliked;

        if (FriendlyRival && w > -15 && t > -15 && r >= 10)
            return SocialStanding.FriendlyRival;
        if (r >= 30 && w is >= 8 and <= 44 && t >= 12
            && observer is not null && target is not null
            && (observer.Pride >= 35 || observer.Boldness >= 45)
            && (target.Pride >= 35 || target.Boldness >= 45))
            return SocialStanding.FriendlyRival;

        if (w >= 45 && t >= 38 && r >= 15)
            return SocialStanding.CloseFriend;
        if (w is > -20 and < 20 && t >= 25 && r >= 25)
            return SocialStanding.TrustedComrade;
        if (w >= 20 && t >= 10 && r >= -10)
            return SocialStanding.Friend;

        return SocialStanding.None;
    }

    public static string WarmthWord(RegardBand b) => b switch { RegardBand.Low => "Cold", RegardBand.High => "Warm", _ => "Neutral" };
    public static string TrustWord(RegardBand b) => b switch { RegardBand.Low => "Suspicious", RegardBand.High => "Trusting", _ => "Neutral" };
    public static string RespectWord(RegardBand b) => b switch { RegardBand.Low => "Contempt", RegardBand.High => "Reverent", _ => "Neutral" };

    // The summary and memory texts as last built, and what they were built from (derived, for the view rebuild on the simulation
    // thread; never saved or hashed). A regard that has not moved and memories that have not changed cost no new text.
    string? _summary;
    int _summaryOf = -1;
    string[]? _memoryTexts;
    SharedMemory[]? _memoryTextsOf;

    public string RegardSummary()
    {
        bool hasGrace = GraceWarmth != 0 || GraceTrust != 0 || GraceRespect != 0;
        int of = ((EffectiveWarmth + 100) << 17) | ((EffectiveTrust + 100) << 9) | ((EffectiveRespect + 100) << 1) | (hasGrace ? 1 : 0);
        if (_summary is { } held && _summaryOf == of) return held;
        string grace = hasGrace ? " [grace]" : "";
        string built = $"{WarmthWord(WarmthBand)} ({EffectiveWarmth:+0;-0;0}) | {TrustWord(TrustBand)} ({EffectiveTrust:+0;-0;0}) | {RespectWord(RespectBand)} ({EffectiveRespect:+0;-0;0}){grace}";
        _summary = built;
        _summaryOf = of;
        return built;
    }

    /// <summary>
    /// Each memory as the views list it: its label, with the detail in brackets when it has one. The same list is handed out
    /// until a memory is added, replaced or dropped (memory records are replaced, never changed), so treat it as read-only.
    /// </summary>
    public IReadOnlyList<string> MemoryTexts()
    {
        int count = Memories.Count;
        if (count == 0) return [];
        if (_memoryTexts is { } held && _memoryTextsOf is { } of && of.Length == count)
        {
            bool same = true;
            for (int i = 0; i < count; i++)
                if (!ReferenceEquals(of[i], Memories[i])) { same = false; break; }
            if (same) return held;
        }
        var texts = new string[count];
        var from = new SharedMemory[count];
        for (int i = 0; i < count; i++)
        {
            var m = Memories[i];
            from[i] = m;
            texts[i] = string.IsNullOrEmpty(m.Detail) ? SharedMemory.Label(m.Kind) : $"{SharedMemory.Label(m.Kind)} ({m.Detail})";
        }
        _memoryTexts = texts;
        _memoryTextsOf = from;
        return texts;
    }

    /// <summary>
    /// Legacy convenience wrapper that routes through <see cref="ApplySignal"/> as a costly deed.
    /// </summary>
    public void Adjust(int dWarmth, int dTrust, int dRespect, double nowHours)
        => ApplySignal(SignalClass.Costly, dWarmth, dTrust, dRespect, nowHours);

    /// <summary>
    /// Applies a bounded, integer-deterministic relationship shift with tiered signal caps, anti-spam diminishing returns,
    /// orthogonal axis independence, grace-buffer spiking on costly positive deeds, and immediate grace clearing on costly betrayals.
    /// </summary>
    public void ApplySignal(
        SignalClass signalClass,
        int dWarmth,
        int dTrust,
        int dRespect,
        double nowHours,
        int graceWarmth = 0,
        int graceTrust = 0,
        int graceRespect = 0,
        byte signalTag = 0,
        in SocialSignalModifiers mods = default)
    {
        int cap = signalClass == SignalClass.Cheap ? (mods.TargetSilverTongue ? CheapCap + 2 : CheapCap) : CostlyCap;

        // Trait-based signal shaping before applying tier caps.
        if (signalClass == SignalClass.Cheap)
        {
            if (mods.Cynical)
            {
                if (dTrust > 0) dTrust = 0;
                if (dRespect > 0) dRespect = 0;
                if (dWarmth > 0) dWarmth /= 2;
            }
            if (mods.Loner && dWarmth > 0) dWarmth /= 2;
            if (mods.FastFriend && dWarmth > 0) dWarmth += 1;
            if (mods.Gullible)
            {
                if (dWarmth > 0) dWarmth += 1;
                if (dTrust > 0) dTrust += 1;
            }
            if (mods.TargetWellLiked && dWarmth > 0) dWarmth += 1;
            if (mods.TargetSilverTongue)
            {
                if (dWarmth > 0) dWarmth += 1;
                if (dWarmth < 0) dWarmth /= 2;
            }
        }
        else
        {
            if (mods.Deferential && dRespect > 0) dRespect = (dRespect * 3 + 1) / 2;
            if (mods.SoftHearted && dWarmth > 0 && dRespect > 0)
            {
                dWarmth = (dWarmth * 5 + 2) / 4;
                dRespect = (dRespect * 5 + 2) / 4;
            }
            if (mods.Forgiving && dWarmth > 0 && Warmth < 0) dWarmth = (dWarmth * 3 + 1) / 2;
            if (mods.Paranoid && dTrust > 0) dTrust = Math.Max(1, dTrust / 2);
        }

        if (mods.Cliquish)
        {
            if (mods.SameCircle)
            {
                if (dWarmth > 0) dWarmth = (dWarmth * 3 + 1) / 2;
                if (dTrust > 0) dTrust = (dTrust * 3 + 1) / 2;
            }
            else if (dWarmth > 0)
            {
                dWarmth /= 2;
            }
        }

        // Cold and harsh observers do not warm up from routine chatter, and clashing personalities resist warmth while
        // absorbing friction more sharply (Trust and Respect can still grow through shared competence).
        if (mods.ObserverCold)
        {
            if (signalClass == SignalClass.Cheap)
            {
                if (dWarmth > 0) dWarmth = 0;
            }
            else
            {
                if (dWarmth > 0) dWarmth = (mods.ObserverHarsh && mods.ClashScore >= 2) ? 0 : dWarmth / 2;
                if (graceWarmth > 0) graceWarmth = mods.ObserverHarsh ? 0 : graceWarmth / 2;
            }
        }
        if (mods.ClashScore >= 2)
        {
            if (dWarmth > 0) dWarmth = signalClass == SignalClass.Cheap ? 0 : dWarmth / 2;
            if (graceWarmth > 0) graceWarmth /= 2;
            if (dWarmth < 0) dWarmth -= Math.Min(mods.ClashScore, 2);
            if (dTrust < 0) dTrust -= 1;
        }
        else if (mods.ClashScore == 1)
        {
            // Mild personality rub slows casual warming (halving cheap warmth, so plain +1 road/chatter warmth waits
            // until IsProvenBond holds unless a warmth-boosting trait lifts it to +2) without cutting rescue warmth
            // in half or doubling small negative chips.
            if (dWarmth > 0 && signalClass == SignalClass.Cheap && !IsProvenBond)
                dWarmth /= 2;
        }
        if (mods.GrudgeHolder)
        {
            if (dWarmth < 0) dWarmth = (dWarmth * 3 - 1) / 2;
            if (dTrust < 0) dTrust = (dTrust * 3 - 1) / 2;
        }

        dWarmth = Math.Clamp(dWarmth, -cap, cap);
        dTrust = Math.Clamp(dTrust, -cap, cap);
        dRespect = Math.Clamp(dRespect, -cap, cap);

        // Anti-spam diminishing returns for repeated identical signals within 2 game hours.
        int repeatDivisor = 1;
        if (signalTag != 0)
        {
            if (RecentSignalTag == signalTag && nowHours - RecentSignalHour < 2.0)
            {
                RecentSignalCount = Math.Min(RecentSignalCount + 1, 8);
                repeatDivisor = 1 + RecentSignalCount;
            }
            else
            {
                RecentSignalTag = signalTag;
                RecentSignalCount = 0;
            }
            RecentSignalHour = nowHours;
        }

        // Cheap positive talk is discounted when Trust is low (or observer is Paranoid); Gullible never discounts cheap talk.
        bool discountPositive = signalClass == SignalClass.Cheap && !mods.Gullible && (EffectiveTrust <= -20 || mods.Paranoid);

        // Expectation-violation shock: costly betrayals against positive Trust or Warmth cut sharply through inertia.
        int effWarmth = ScaleDelta(dWarmth, repeatDivisor, discountPositive);
        int effTrust = ScaleDelta(dTrust, repeatDivisor, discountPositive);
        int effRespect = ScaleDelta(dRespect, repeatDivisor, discountPositive);
        if (signalClass == SignalClass.Costly)
        {
            if (effTrust <= -5 && Trust > 0)
                effTrust = Math.Clamp(effTrust * (100 + Trust * 3 / 2) / 100, -45, -1);
            if (effWarmth <= -5 && Warmth > 0)
                effWarmth = Math.Clamp(effWarmth * (100 + Warmth) / 100, -40, -1);
        }

        Warmth = ApplyAxisStep(Warmth, effWarmth);
        Trust = ApplyAxisStep(Trust, effTrust);
        Respect = ApplyAxisStep(Respect, effRespect);

        if (signalClass == SignalClass.Costly)
        {
            if (dWarmth < 0 || dTrust < 0 || dRespect < 0)
            {
                // Betrayal or friendly fire immediately strips any positive grace buffer.
                if (GraceWarmth > 0) GraceWarmth = 0;
                if (GraceTrust > 0) GraceTrust = 0;
                if (GraceRespect > 0) GraceRespect = 0;
            }
            if (graceWarmth != 0) GraceWarmth = Math.Clamp(GraceWarmth + graceWarmth, -MaxGrace, MaxGrace);
            if (graceTrust != 0) GraceTrust = Math.Clamp(GraceTrust + graceTrust, -MaxGrace, MaxGrace);
            if (graceRespect != 0) GraceRespect = Math.Clamp(GraceRespect + graceRespect, -MaxGrace, MaxGrace);
        }

        // Trigger a temporary social avoidance cooldown if hostility deepens sharply (Grudge-holder lasts 18h, Forgiving 3h, default 6h).
        if (EffectiveWarmth <= -45 && EffectiveTrust <= -35 && (dWarmth < 0 || dTrust < 0))
        {
            double avoidHours = mods.GrudgeHolder ? 18.0 : mods.Forgiving ? 3.0 : 6.0;
            AvoidUntilHour = Math.Max(AvoidUntilHour, nowHours + avoidHours);
        }

        LastInteractionHour = nowHours;
        if (LastDecayHour <= 0) LastDecayHour = nowHours;
    }

    static int ScaleDelta(int delta, int repeatDivisor, bool discountPositive)
    {
        if (delta == 0) return 0;
        int scaled = delta / repeatDivisor;
        if (scaled == 0 && repeatDivisor <= 3) scaled = Math.Sign(delta);
        if (discountPositive && scaled > 0) scaled /= 2;
        return scaled;
    }

    /// <summary>
    /// Pure integer asymptotic step: halves movement when pushing further past +/-70 so extremes require sustained history.
    /// </summary>
    static int ApplyAxisStep(int current, int delta)
    {
        if (delta == 0) return current;
        if ((current >= 70 && delta > 0) || (current <= -70 && delta < 0))
            delta = Math.Sign(delta) * Math.Max(1, Math.Abs(delta) / 2);
        return Math.Clamp(current + delta, -100, 100);
    }

    /// <summary>
    /// Decays temporary grace buffers toward zero and slowly drifts extreme permanent scores toward a personality- and trait-modulated
    /// resting floor after long stretches without interaction.
    /// </summary>
    public bool DecayStep(double nowHours, int prideAxis, PersonalityProfile? observerProfile = null)
    {
        if (LastDecayHour <= 0)
        {
            LastDecayHour = nowHours;
            return false;
        }
        double elapsed = nowHours - LastDecayHour;
        if (elapsed < 0.5) return false;

        int graceSteps = Math.Min(MaxGrace, (int)(elapsed * 4.0)); // ~4 points per game hour
        bool changed = false;
        if (graceSteps > 0)
        {
            int gw = StepToward(GraceWarmth, 0, graceSteps);
            int gt = StepToward(GraceTrust, 0, graceSteps);
            int gr = StepToward(GraceRespect, 0, graceSteps);
            if (gw != GraceWarmth || gt != GraceTrust || gr != GraceRespect)
            {
                GraceWarmth = gw;
                GraceTrust = gt;
                GraceRespect = gr;
                changed = true;
            }
        }

        bool grudge = observerProfile?.HasTrait(TraitCatalog.GrudgeHolder) ?? false;
        bool forgiving = observerProfile?.HasTrait(TraitCatalog.Forgiving) ?? false;
        bool loyal = observerProfile?.HasTrait(TraitCatalog.Loyal) ?? false;
        bool fickle = observerProfile?.HasTrait(TraitCatalog.Fickle) ?? false;

        // Slow resting drift after quiet hours without interaction.
        double quietThreshold = fickle ? 12.0 : 24.0;
        double stepInterval = grudge ? 8.0 : 4.0;
        double quietHours = nowHours - LastInteractionHour;
        if (quietHours >= quietThreshold && elapsed >= stepInterval)
        {
            bool obsVeryCold = (observerProfile?.Warmth ?? 0) <= -40;
            int negativeFloor = grudge ? -60 : forgiving ? 0 : (obsVeryCold ? -45 : prideAxis >= 25 ? -35 : 0);
            int negStep = forgiving ? 2 : 1;
            int posCeiling = fickle ? 25 : (obsVeryCold && !loyal ? 15 : 60);
            int posStep = loyal ? 0 : (fickle ? 2 : 1);

            int w = Warmth < negativeFloor ? StepToward(Warmth, negativeFloor, negStep)
                : (posStep > 0 && Warmth > posCeiling ? StepToward(Warmth, posCeiling, posStep) : Warmth);
            int t = Trust < negativeFloor ? StepToward(Trust, negativeFloor, negStep)
                : (fickle && Trust > posCeiling ? StepToward(Trust, posCeiling, 1) : Trust);
            int r = Respect < negativeFloor ? StepToward(Respect, negativeFloor, negStep) : Respect;
            if (w != Warmth || t != Trust || r != Respect)
            {
                Warmth = w;
                Trust = t;
                Respect = r;
                changed = true;
            }
        }

        LastDecayHour = nowHours;
        return changed;
    }

    static int StepToward(int value, int target, int step)
    {
        if (value == target) return value;
        return value < target ? Math.Min(target, value + step) : Math.Max(target, value - step);
    }

    public void AddMemory(MemoryKind kind, double nowHours, string detail, int strength)
    {
        if (kind == MemoryKind.None) return;
        for (int i = 0; i < Memories.Count; i++)
        {
            if (Memories[i].Kind == kind)
            {
                int mergedStrength = Math.Clamp(Math.Max(Memories[i].Strength, strength) + 1, 1, 10);
                Memories[i] = new SharedMemory(kind, nowHours, string.IsNullOrEmpty(detail) ? Memories[i].Detail : detail, mergedStrength);
                return;
            }
        }
        Memories.Add(new SharedMemory(kind, nowHours, detail, Math.Clamp(strength, 1, 10)));
        if (Memories.Count > MaxMemories)
        {
            // Drop the weakest, oldest entry to keep saves bounded.
            int drop = 0;
            for (int i = 1; i < Memories.Count; i++)
            {
                if (Memories[i].Strength < Memories[drop].Strength
                    || (Memories[i].Strength == Memories[drop].Strength && Memories[i].GameHours < Memories[drop].GameHours))
                    drop = i;
            }
            Memories.RemoveAt(drop);
        }
    }

    /// <summary>
    /// Removes a specific memory kind once it has been resolved in conversation (such as UnresolvedExchange).
    /// </summary>
    public bool RemoveMemory(MemoryKind kind)
    {
        for (int i = 0; i < Memories.Count; i++)
        {
            if (Memories[i].Kind == kind)
            {
                Memories.RemoveAt(i);
                return true;
            }
        }
        return false;
    }

    /// <summary>
    /// Returns the strongest memory that is relevant to <paramref name="topic"/>, or null if none fit.
    /// </summary>
    public SharedMemory? StrongestMemoryFor(DialogueTopic topic)
    {
        SharedMemory? best = null;
        foreach (var m in Memories)
        {
            if (!SharedMemory.FitsTopic(m.Kind, topic)) continue;
            if (best is null || m.Strength > best.Strength || (m.Strength == best.Strength && m.GameHours > best.GameHours))
                best = m;
        }
        return best;
    }

    /// <summary>
    /// Picks a topic-relevant memory deterministically: consumable memories (<see cref="MemoryKind.UnresolvedExchange"/> and
    /// <see cref="MemoryKind.SnappedAtAlly"/>) always surface first; otherwise rotates across all fitting memories weighted by
    /// strength so one maxed-out memory (such as <see cref="MemoryKind.SharedRoads"/>) does not eclipse every other shared event.
    /// </summary>
    public SharedMemory? PickMemoryFor(DialogueTopic topic, ulong seed, ulong speakerId, int turnIndex)
    {
        SharedMemory? consumable = null;
        int totalWeight = 0;
        for (int i = 0; i < Memories.Count; i++)
        {
            var m = Memories[i];
            if (!SharedMemory.FitsTopic(m.Kind, topic)) continue;
            if (m.Kind is MemoryKind.UnresolvedExchange or MemoryKind.SnappedAtAlly)
            {
                if (consumable is null || m.Strength > consumable.Strength)
                    consumable = m;
            }
            totalWeight += Math.Max(1, m.Strength);
        }
        if (consumable is not null) return consumable;
        if (totalWeight <= 0) return null;

        int pick = (int)(Rng.Hash(seed, speakerId, RngPurpose.Dialogue, 0x4D454D5049434BUL ^ (ulong)turnIndex) % (ulong)totalWeight);
        for (int i = 0; i < Memories.Count; i++)
        {
            var m = Memories[i];
            if (!SharedMemory.FitsTopic(m.Kind, topic)) continue;
            int w = Math.Max(1, m.Strength);
            if (pick < w) return m;
            pick -= w;
        }
        return StrongestMemoryFor(topic);
    }

    public void Write(BinaryWriter w)
    {
        w.Write(Warmth);
        w.Write(Trust);
        w.Write(Respect);
        w.Write(GraceWarmth);
        w.Write(GraceTrust);
        w.Write(GraceRespect);
        w.Write(LastInteractionHour);
        w.Write(AvoidUntilHour);
        w.Write(LastDecayHour);
        w.Write(RecentSignalTag);
        w.Write(RecentSignalCount);
        w.Write(RecentSignalHour);
        w.Write(Memories.Count);
        foreach (var m in Memories)
        {
            w.Write((byte)m.Kind);
            w.Write(m.GameHours);
            w.Write(m.Detail);
            w.Write(m.Strength);
        }
        w.Write(Acquainted);
        w.Write("");
        w.Write(FriendlyRival);
    }

    public static BondRecord Read(BinaryReader r, int saveVersion = 4)
    {
        var bond = new BondRecord
        {
            Warmth = r.ReadInt32(),
            Trust = r.ReadInt32(),
            Respect = r.ReadInt32(),
        };
        if (saveVersion >= 2)
        {
            bond.GraceWarmth = r.ReadInt32();
            bond.GraceTrust = r.ReadInt32();
            bond.GraceRespect = r.ReadInt32();
            bond.LastInteractionHour = r.ReadDouble();
            bond.AvoidUntilHour = r.ReadDouble();
            bond.LastDecayHour = r.ReadDouble();
            bond.RecentSignalTag = r.ReadByte();
            bond.RecentSignalCount = r.ReadInt32();
            bond.RecentSignalHour = r.ReadDouble();
        }
        else
        {
            bond.LastInteractionHour = r.ReadDouble();
        }
        for (int n = r.ReadInt32(); n > 0; n--)
            bond.Memories.Add(new SharedMemory((MemoryKind)r.ReadByte(), r.ReadDouble(), r.ReadString(), r.ReadInt32()));
        bond.Acquainted = saveVersion >= 4 ? r.ReadBoolean() : true;
        if (saveVersion >= 8)
            _ = r.ReadString(); // Consume and discard retired legacy moniker while preserving format 8..11 stream offsets.
        if (saveVersion >= 10)
            bond.FriendlyRival = r.ReadBoolean();
        return bond;
    }

    public void Hash(ref StateHasher hasher)
    {
        hasher.Add(Warmth);
        hasher.Add(Trust);
        hasher.Add(Respect);
        hasher.Add(GraceWarmth);
        hasher.Add(GraceTrust);
        hasher.Add(GraceRespect);
        hasher.Add((long)Math.Round(LastInteractionHour * 100.0));
        hasher.Add((long)Math.Round(AvoidUntilHour * 100.0));
        hasher.Add((int)RecentSignalTag);
        hasher.Add(RecentSignalCount);
        hasher.Add(Acquainted);
        hasher.Add(Rng.StableHash(""));
        hasher.Add(FriendlyRival);
        hasher.Add(Memories.Count);
        foreach (var m in Memories)
        {
            hasher.Add((int)m.Kind);
            hasher.Add(m.Strength);
            hasher.Add(Rng.StableHash(m.Detail));
        }
    }
}
