namespace LivingVoices;

/// <summary>
/// Packed 64-bit speaker/context/audience/scar/mask-strain state mask for 2-instruction candidate pre-filtering.
/// Precomputed on every <see cref="DialogueLineDef"/> and <see cref="LexiconEntry"/> at pack load so matching rejects
/// over 90% of non-matching rules before touching fine predicates.
/// </summary>
public static class StateMaskBits
{
    public const ulong Robot = 1UL << 0;
    public const ulong ListenerRobot = 1UL << 1;
    public const ulong Indoors = 1UL << 2;
    public const ulong InTown = 1UL << 3;
    public const ulong InSettlement = 1UL << 4;
    public const ulong Night = 1UL << 5;
    public const ulong Morning = 1UL << 6;
    public const ulong Reply = 1UL << 7;
    public const ulong Hungry = 1UL << 8;
    public const ulong Wounded = 1UL << 9;
    public const ulong Bleeding = 1UL << 10;
    public const ulong MissingLimb = 1UL << 11;
    public const ulong Prosthetic = 1UL << 12;
    public const ulong Carrying = 1UL << 13;
    public const ulong Swimming = 1UL << 14;
    public const ulong Sneaking = 1UL << 15;
    public const ulong Wanted = 1UL << 16;
    public const ulong ExSlave = 1UL << 17;
    public const ulong SpeakerSlave = 1UL << 18;
    public const ulong ListenerSlave = 1UL << 19;
    public const ulong SubjectLostLimb = 1UL << 20;
    public const ulong RoomFormal = 1UL << 21;
    public const ulong RoomGuarded = 1UL << 22;
    public const ulong MaskStrainHigh = 1UL << 23;

    public const ulong WarmthLow = 1UL << 24;
    public const ulong WarmthHigh = 1UL << 25;
    public const ulong TrustLow = 1UL << 26;
    public const ulong TrustHigh = 1UL << 27;
    public const ulong RespectLow = 1UL << 28;
    public const ulong RespectHigh = 1UL << 29;

    // 1-hot StressArchetype (bits 30..33)
    public const ulong StressAggressive = 1UL << 30;
    public const ulong StressWithdrawn = 1UL << 31;
    public const ulong StressAppeasing = 1UL << 32;
    public const ulong StressDeflective = 1UL << 33;

    // Active FormativeScars (bits 34..38) and Weathered FormativeScars (bits 39..43)
    public const int ActiveScarShift = 34;
    public const int WeatheredScarShift = 39;

    public const ulong HasSpilloverApology = 1UL << 44;
    public const ulong IsProvocationTarget = 1UL << 45;
    public const ulong HighAuthority = 1UL << 46;
    public const ulong DefianceReady = 1UL << 47;

    // 1-hot ValueDomain bits (48..53) set when speaker's weight >= 25
    public const int HighValueShift = 48;

    public const ulong HasMoniker = 1UL << 54;
    public const ulong UnderStress = 1UL << 55;

    // Mood bits (56..61)
    public const int MoodShift = 56;

    public static ulong ActiveScarBit(FormativeScarKind kind) => 1UL << (ActiveScarShift + (int)kind);
    public static ulong WeatheredScarBit(FormativeScarKind kind) => 1UL << (WeatheredScarShift + (int)kind);
    public static ulong StressBit(StressArchetype a) => 1UL << (30 + (int)a);
    public static ulong HighValueBit(ValueDomain d) => 1UL << (HighValueShift + (int)d);
    public static ulong MoodBit(MoodKind m) => 1UL << (MoodShift + (int)m);

    /// <summary>
    /// Computes the live 64-bit state mask for one dialogue turn. Zero heap allocations.
    /// </summary>
    public static ulong Build(
        PersonalityProfile speaker,
        MoodKind mood,
        RegardBand warmth,
        RegardBand trust,
        RegardBand respect,
        bool roomFormal,
        bool roomGuarded,
        bool isReply,
        bool maskStrainHigh,
        bool highAuthority,
        bool defianceReady,
        bool hasSpilloverApology,
        bool isProvocationTarget,
        bool hasMoniker,
        bool underStress,
        in DialogueContext ctx)
    {
        ulong m = 0;
        if (ctx.IsRobot) m |= Robot;
        if (ctx.ListenerIsRobot) m |= ListenerRobot;
        if (ctx.Indoors) m |= Indoors;
        if (ctx.InTown) m |= InTown;
        if (ctx.InSettlementOrIndoors) m |= InSettlement;
        if (ctx.IsNight) m |= Night;
        if (ctx.IsMorning) m |= Morning;
        if (isReply) m |= Reply;
        if (ctx.IsHungry && !ctx.IsRobot) m |= Hungry;
        if (ctx.IsWounded || mood == MoodKind.Wounded) m |= Wounded;
        if (ctx.IsBleeding && !ctx.IsRobot) m |= Bleeding;
        if (ctx.HasMissingLimb) m |= MissingLimb;
        if (ctx.HasProsthetic) m |= Prosthetic;
        if (ctx.IsCarrying) m |= Carrying;
        if (ctx.IsSwimming) m |= Swimming;
        if (ctx.IsSneaking) m |= Sneaking;
        if (ctx.IsWanted) m |= Wanted;
        if (ctx.IsExSlave) m |= ExSlave;
        if (ctx.SpeakerIsSlave) m |= SpeakerSlave;
        if (ctx.ListenerIsSlave) m |= ListenerSlave;
        if (ctx.SubjectLostLimb) m |= SubjectLostLimb;
        if (roomFormal) m |= RoomFormal;
        if (roomGuarded) m |= RoomGuarded;
        if (maskStrainHigh) m |= MaskStrainHigh;

        if (warmth == RegardBand.Low) m |= WarmthLow;
        else if (warmth == RegardBand.High) m |= WarmthHigh;
        if (trust == RegardBand.Low) m |= TrustLow;
        else if (trust == RegardBand.High) m |= TrustHigh;
        if (respect == RegardBand.Low) m |= RespectLow;
        else if (respect == RegardBand.High) m |= RespectHigh;

        m |= StressBit(speaker.StressStyle);

        for (int i = 0; i < speaker.Scars.Count; i++)
        {
            var s = speaker.Scars[i];
            if (s.State == ScarState.Active) m |= ActiveScarBit(s.Kind);
            else if (s.State == ScarState.Weathered) m |= WeatheredScarBit(s.Kind);
        }

        if (hasSpilloverApology) m |= HasSpilloverApology;
        if (isProvocationTarget) m |= IsProvocationTarget;
        if (highAuthority) m |= HighAuthority;
        if (defianceReady) m |= DefianceReady;

        for (int i = 0; i < 6; i++)
        {
            if (speaker.Values[(ValueDomain)i] >= 25)
                m |= HighValueBit((ValueDomain)i);
        }

        if (hasMoniker) m |= HasMoniker;
        if (underStress) m |= UnderStress;
        m |= MoodBit(mood);
        return m;
    }

    public static bool Passes(ulong stateMask, ulong required, ulong forbidden) =>
        (stateMask & required) == required && (stateMask & forbidden) == 0;
}
