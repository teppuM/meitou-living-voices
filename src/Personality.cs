using System.IO;
using Meitou.Simulation;
using Meitou.Simulation.Population;

namespace LivingVoices;

/// <summary>
/// A character's speaking voice spine: an index into <see cref="VoiceRegistry"/>, whose voices the dialogue packs declare.
/// The named values are the built-in voices' places when <c>dialogue/00-voices.json</c> loads first, as it does; code never
/// branches on them (behavior reads <see cref="VoiceDef"/>), and saves store voice ids, not these numbers.
/// </summary>
public enum VoiceArchetype : byte
{
    Stoic = 0,
    DryWit = 1,
    Prickly = 2,
    Warmhearted = 3,
    Guarded = 4,
    Rattled = 5,
    Blunt = 6,
    Brash = 7,
    Silent = 8,
}

/// <summary>
/// Transient emotional state derived from physical condition and recent events (wounds, hunger, battle, loss, rest).
/// </summary>
public enum MoodKind : byte
{
    Steady = 0,
    Weary = 1,
    Rattled = 2,
    Wounded = 3,
    Grim = 4,
    Buoyant = 5,
}

/// <summary>
/// Lightweight cultural or racial background used for regional sayings and idioms (never phonetic respelling).
/// </summary>
public enum CultureTag : byte
{
    Neutral = 0,
    Shek = 1,
    Hive = 2,
    Skeleton = 3,
    HolyNation = 4,
    Swamp = 5,
    UnitedCities = 6,
}

/// <summary>
/// Social/command hierarchy tier for a character. <see cref="Auto"/> infers rank from squad leadership,
/// unique faction-leader status, or Fiefdom town roles.
/// </summary>
public enum RankTier : byte
{
    Auto = 0,
    Recruit = 1,
    Member = 2,
    Officer = 3,
    Commander = 4,
    Slave = 5,
}

/// <summary>
/// Persistent deterministic personality profile for one humanoid character, keyed by <see cref="LastingId"/>.
/// All four axes range from -100 to +100.
/// </summary>
public sealed class PersonalityProfile
{
    public VoiceArchetype Voice { get; set; }
    public int Warmth { get; set; }
    public int Boldness { get; set; }
    public int Pride { get; set; }
    public int Cadence { get; set; }
    public int BasePersonality { get; set; }
    public CultureTag Culture { get; set; }
    public RankTier Rank { get; set; }
    public List<TraitEntry> Traits { get; } = [];
    /// <summary>How lived events have moved this character's axes (<see cref="PersonalityGrowth"/>; saved since format 6).</summary>
    public PersonalityGrowth Growth { get; } = new();

    public bool HasTrait(string id)
    {
        for (int i = 0; i < Traits.Count; i++)
            if (string.Equals(Traits[i].Id, id, StringComparison.Ordinal))
                return true;
        return false;
    }

    public TraitEntry? FindTrait(string id)
    {
        for (int i = 0; i < Traits.Count; i++)
            if (string.Equals(Traits[i].Id, id, StringComparison.Ordinal))
                return Traits[i];
        return null;
    }

    public bool HasKnownTrait(string id) => FindTrait(id) is { Known: true };

    /// <summary>
    /// Applies gentle axis nudges from rolled traits so voice axes and traits harmonize cleanly.
    /// </summary>
    public void ApplyTraitAxisBiases()
    {
        int dw = 0, db = 0, dp = 0, dc = 0;
        for (int i = 0; i < Traits.Count; i++)
        {
            if (TraitCatalog.Find(Traits[i].Id) is not { } def) continue;
            dw += def.WarmthBias;
            db += def.BoldnessBias;
            dp += def.PrideBias;
            dc += def.CadenceBias;
        }
        Warmth = Math.Clamp(Warmth + dw, -100, 100);
        Boldness = Math.Clamp(Boldness + db, -100, 100);
        Pride = Math.Clamp(Pride + dp, -100, 100);
        Cadence = Math.Clamp(Cadence + dc, -100, 100);
    }

    /// <summary>
    /// Deterministically rolls a character's voice, four axes, and 1 to 3 non-conflicting traits from <paramref name="worldSeed"/>,
    /// <paramref name="lastingId"/>, Kenshi's native <paramref name="basePersonality"/>, and <paramref name="isRobot"/>.
    /// </summary>
    public static PersonalityProfile Roll(ulong worldSeed, ulong lastingId, RngPurpose purpose, int basePersonality, CultureTag culture = CultureTag.Neutral, bool isRobot = false)
    {
        ulong h1 = Rng.Hash(worldSeed, lastingId, purpose, 2UL);
        ulong h2 = Rng.Hash(worldSeed, lastingId, purpose, 3UL);
        ulong h3 = Rng.Hash(worldSeed, lastingId, purpose, 4UL);
        ulong h4 = Rng.Hash(worldSeed, lastingId, purpose, 5UL);

        // The voice: rare voices first (Literally Silent, one in 35), then weighted by Kenshi's stock personality and culture,
        // all from the voices the dialogue packs declare.
        VoiceArchetype voice = VoiceRegistry.Roll(worldSeed, lastingId, purpose, basePersonality, culture);

        // Base axis ranges biased by voice archetype so axes and voice agree cleanly.
        (int wBase, int bBase, int pBase, int cBase) = AxisCentre(voice);

        var profile = new PersonalityProfile
        {
            Voice = voice,
            Warmth = Math.Clamp(wBase + (int)Rng.Int(h1, 2 * AxisSpread + 1) - AxisSpread, -100, 100),
            Boldness = Math.Clamp(bBase + (int)Rng.Int(h2, 2 * AxisSpread + 1) - AxisSpread, -100, 100),
            Pride = Math.Clamp(pBase + (int)Rng.Int(h3, 2 * AxisSpread + 1) - AxisSpread, -100, 100),
            Cadence = Math.Clamp(cBase + (int)Rng.Int(h4, 2 * AxisSpread + 1) - AxisSpread, -100, 100),
            BasePersonality = basePersonality,
            Culture = culture,
        };
        profile.Traits.AddRange(TraitCatalog.RollTraits(worldSeed, lastingId, purpose, basePersonality, isRobot));
        profile.ApplyTraitAxisBiases();
        return profile;
    }

    /// <summary>How far a rolled axis lands from its voice's centre, either way.</summary>
    public const int AxisSpread = 35;

    /// <summary>
    /// The centre each voice rolls its four axes around (Warmth, Boldness, Pride, Cadence), so axes and voice agree.
    /// Cadence runs from terse (negative) to talkative (positive).
    /// </summary>
    public static (int Warmth, int Boldness, int Pride, int Cadence) AxisCentre(VoiceArchetype voice)
    {
        var v = VoiceRegistry.Get(voice);
        return (v.Warmth, v.Boldness, v.Pride, v.Cadence);
    }

    /// <summary>
    /// An axis value as the band a dialogue condition names: Low at or below -<see cref="AxisBandEdge"/>, High at or above it.
    /// </summary>
    public static RegardBand AxisBand(int value) =>
        value <= -AxisBandEdge ? RegardBand.Low : value >= AxisBandEdge ? RegardBand.High : RegardBand.Neutral;

    public const int AxisBandEdge = 25;

    public static PersonalityProfile RollForCharacter(
        ulong worldSeed,
        ulong lastingId,
        RngPurpose purpose,
        int basePersonality,
        CultureTag culture,
        bool isRobot,
        string? recordId,
        string? recordName,
        bool isUnique,
        bool isSilentRace = false)
    {
        // Unique characters use a stable seed derived from their RecordId so they stay consistent across playthroughs.
        ulong seed = isUnique && !string.IsNullOrEmpty(recordId) ? 0x4C56554E49515545UL : worldSeed;
        ulong key = isUnique && !string.IsNullOrEmpty(recordId) ? Rng.StableHash(recordId) : lastingId;

        var profile = Roll(seed, key, purpose, basePersonality, culture, isRobot);
        if (isSilentRace)
            profile.Voice = VoiceRegistry.SilentVoiceIndex();

        if (CharacterPresets.Find(recordId, recordName, isUnique) is { } preset)
        {
            if (VoiceRegistry.TryFind(preset.Voice, out var v)) profile.Voice = (VoiceArchetype)v.Index;
            if (preset.Culture is { } c) profile.Culture = c;
            if (preset.Warmth is { } w) profile.Warmth = w;
            if (preset.Boldness is { } b) profile.Boldness = b;
            if (preset.Pride is { } p) profile.Pride = p;
            if (preset.Cadence is { } cd) profile.Cadence = cd;
            if (preset.Rank is { } rk) profile.Rank = rk;
            if (preset.Traits.Count > 0)
            {
                profile.Traits.Clear();
                for (int i = 0; i < preset.Traits.Count && profile.Traits.Count < 3; i++)
                {
                    string tid = preset.Traits[i];
                    if (TraitCatalog.Find(tid) is { } def && (!isRobot || !def.SkipRobots))
                        profile.Traits.Add(new TraitEntry { Id = def.Id, Known = false, Progress = 0 });
                }
            }
        }

        return profile;
    }

    public static string RankLabel(RankTier r) => r switch
    {
        RankTier.Slave => "Slave",
        RankTier.Recruit => "Recruit",
        RankTier.Member => "Member",
        RankTier.Officer => "Officer",
        RankTier.Commander => "Commander",
        _ => "Auto",
    };

    public static CultureTag DetectCulture(Meitou.Data.Gameplay.Bodies.RaceData? race, string? factionName)
    {
        if (race is not null)
        {
            if (race.IsRobot || race.Name.Contains("Skeleton", StringComparison.OrdinalIgnoreCase)) return CultureTag.Skeleton;
            if (race.Name.Contains("Shek", StringComparison.OrdinalIgnoreCase)) return CultureTag.Shek;
            if (race.Name.Contains("Hive", StringComparison.OrdinalIgnoreCase)
                && !race.Name.Contains("Deadhive", StringComparison.OrdinalIgnoreCase))
                return CultureTag.Hive;
        }
        if (!string.IsNullOrEmpty(factionName))
        {
            if (factionName.Contains("Holy", StringComparison.OrdinalIgnoreCase)) return CultureTag.HolyNation;
            if (factionName.Contains("Swamp", StringComparison.OrdinalIgnoreCase) || factionName.Contains("Hounds", StringComparison.OrdinalIgnoreCase))
                return CultureTag.Swamp;
            if (factionName.Contains("United Cities", StringComparison.OrdinalIgnoreCase) || factionName.Contains("Traders Guild", StringComparison.OrdinalIgnoreCase))
                return CultureTag.UnitedCities;
        }
        return CultureTag.Neutral;
    }

    public static string CultureLabel(CultureTag c) => c switch
    {
        CultureTag.Shek => "Shek",
        CultureTag.Hive => "Hive",
        CultureTag.Skeleton => "Skeleton",
        CultureTag.HolyNation => "Holy Nation",
        CultureTag.Swamp => "Swamp",
        CultureTag.UnitedCities => "United Cities",
        _ => "Wasteland",
    };

    public static string VoiceLabel(VoiceArchetype v) => VoiceRegistry.Get(v).Label;

    public static string MoodLabel(MoodKind m) => m switch
    {
        MoodKind.Steady => "Steady",
        MoodKind.Weary => "Weary",
        MoodKind.Rattled => "Rattled",
        MoodKind.Wounded => "Wounded",
        MoodKind.Grim => "Grim",
        MoodKind.Buoyant => "Buoyant",
        _ => "Steady",
    };

    public string Summary() => $"{VoiceLabel(Voice)} (W:{Warmth:+0;-0;0} B:{Boldness:+0;-0;0} P:{Pride:+0;-0;0} C:{Cadence:+0;-0;0})";

    public void Write(BinaryWriter w)
    {
        w.Write(VoiceRegistry.IdOf(Voice));
        w.Write(Warmth);
        w.Write(Boldness);
        w.Write(Pride);
        w.Write(Cadence);
        w.Write(BasePersonality);
        w.Write((byte)Culture);
        w.Write(Traits.Count);
        for (int i = 0; i < Traits.Count; i++)
        {
            w.Write(Traits[i].Id);
            w.Write(Traits[i].Known);
            w.Write(Traits[i].Progress);
        }
        w.Write((byte)Rank);
        Growth.Write(w);
    }

    public static PersonalityProfile Read(BinaryReader r, int saveVersion = 5)
    {
        // Format 5 stores the voice's id; earlier formats its number among the nine built-in voices.
        string voiceId = saveVersion >= 5 ? r.ReadString() : VoiceRegistry.LegacyId(r.ReadByte());
        var p = new PersonalityProfile
        {
            Warmth = r.ReadInt32(),
            Boldness = r.ReadInt32(),
            Pride = r.ReadInt32(),
            Cadence = r.ReadInt32(),
            BasePersonality = r.ReadInt32(),
            Culture = saveVersion >= 2 ? (CultureTag)r.ReadByte() : CultureTag.Neutral,
        };
        if (saveVersion >= 3)
        {
            for (int n = r.ReadInt32(); n > 0; n--)
            {
                p.Traits.Add(new TraitEntry
                {
                    Id = r.ReadString(),
                    Known = r.ReadBoolean(),
                    Progress = r.ReadInt32(),
                });
            }
        }
        if (saveVersion >= 4)
            p.Rank = (RankTier)r.ReadByte();
        if (saveVersion >= 6)
            p.Growth.Read(r);
        // A voice no loaded pack declares any more becomes the one nearest the character's own axes.
        p.Voice = VoiceRegistry.Resolve(voiceId, p.Warmth, p.Boldness, p.Pride, p.Cadence);
        return p;
    }

    public void Hash(ref StateHasher hasher)
    {
        hasher.Add((int)Voice);
        hasher.Add(Warmth);
        hasher.Add(Boldness);
        hasher.Add(Pride);
        hasher.Add(Cadence);
        hasher.Add(BasePersonality);
        hasher.Add((int)Culture);
        hasher.Add((int)Rank);
        hasher.Add(Traits.Count);
        for (int i = 0; i < Traits.Count; i++)
        {
            hasher.Add(Rng.StableHash(Traits[i].Id));
            hasher.Add(Traits[i].Known);
            hasher.Add(Traits[i].Progress);
        }
        Growth.Hash(ref hasher);
    }
}

/// <summary>
/// Slow personality growth from lived events: a fight survived makes a character bolder, a beating humbles them, a friend's
/// death or enslavement hardens them, and kindness from a warm ally thaws them. Each nudge shrinks as the axis nears the end
/// it moves toward, and parts of a point carry over in tenths, so many small events add up exactly. An axis that crosses into
/// a new band (entering past 30, leaving past 20, so it cannot flicker at the edge) may mark a milestone once per character,
/// which squadmates who see it remember.
/// </summary>
public sealed class PersonalityGrowth
{
    /// <summary>Tenths of a point not yet applied, per axis: warmth, boldness, pride.</summary>
    public int WarmthTenths, BoldnessTenths, PrideTenths;
    /// <summary>The band each axis last settled in (0 low, 1 neutral, 2 high; 2 bits each: warmth, boldness, pride); bit 7 set once read.</summary>
    public byte Bands;
    /// <summary>Milestones already marked: bit (int)Milestone.</summary>
    public byte Marked;

    public enum Axis : byte { Warmth = 0, Boldness = 1, Pride = 2 }

    public enum Milestone : byte { GrewBolder = 0, Hardened = 1, WarmedUp = 2, Humbled = 3 }

    public const int EnterBand = 30, LeaveBand = 20;

    /// <summary>
    /// Moves <paramref name="axis"/> of <paramref name="p"/> by <paramref name="tenths"/> tenths of a point, scaled down as the
    /// axis nears the end it moves toward. Returns the milestone this crossing marks for the first time, or null.
    /// </summary>
    public static Milestone? Nudge(PersonalityProfile p, Axis axis, int tenths)
    {
        if (tenths == 0) return null;
        var g = p.Growth;
        if ((g.Bands & 0x80) == 0)
        {
            // The bands a character starts with, read the way line conditions read them.
            g.Bands = (byte)(0x80 | StartBand(p.Warmth) | (StartBand(p.Boldness) << 2) | (StartBand(p.Pride) << 4));
        }
        int value = axis switch { Axis.Warmth => p.Warmth, Axis.Boldness => p.Boldness, _ => p.Pride };
        int sign = tenths > 0 ? 1 : -1;
        int room = Math.Clamp(100 - value * sign, 0, 100); // 100 at the far end or the middle, 0 at the end it moves toward
        int scaled = tenths * room / 100;
        int acc = (axis switch { Axis.Warmth => g.WarmthTenths, Axis.Boldness => g.BoldnessTenths, _ => g.PrideTenths }) + scaled;
        int whole = acc / 10;
        acc -= whole * 10;
        switch (axis)
        {
            case Axis.Warmth: g.WarmthTenths = acc; break;
            case Axis.Boldness: g.BoldnessTenths = acc; break;
            default: g.PrideTenths = acc; break;
        }
        if (whole == 0) return null;
        value = Math.Clamp(value + whole, -100, 100);
        switch (axis)
        {
            case Axis.Warmth: p.Warmth = value; break;
            case Axis.Boldness: p.Boldness = value; break;
            default: p.Pride = value; break;
        }

        int shift = (int)axis * 2;
        int before = (g.Bands >> shift) & 3;
        int after = NextBand(before, value);
        if (after == before) return null;
        g.Bands = (byte)((g.Bands & ~(3 << shift)) | (after << shift));
        Milestone? m = axis switch
        {
            Axis.Boldness when after > before => Milestone.GrewBolder,
            Axis.Warmth when after < before => Milestone.Hardened,
            Axis.Warmth when after > before => Milestone.WarmedUp,
            Axis.Pride when after < before => Milestone.Humbled,
            _ => null,
        };
        if (m is not { } mark || (g.Marked & (1 << (int)mark)) != 0) return null;
        g.Marked |= (byte)(1 << (int)mark);
        return mark;
    }

    static int StartBand(int v) => v <= -25 ? 0 : v >= 25 ? 2 : 1;

    static int NextBand(int band, int v) => band switch
    {
        0 => v >= EnterBand ? 2 : v >= -LeaveBand ? 1 : 0,
        2 => v <= -EnterBand ? 0 : v <= LeaveBand ? 1 : 2,
        _ => v >= EnterBand ? 2 : v <= -EnterBand ? 0 : 1,
    };

    public static MemoryKind MemoryOf(Milestone m) => m switch
    {
        Milestone.GrewBolder => MemoryKind.GrewBolder,
        Milestone.Hardened => MemoryKind.Hardened,
        Milestone.WarmedUp => MemoryKind.WarmedUp,
        _ => MemoryKind.Humbled,
    };

    public void Write(BinaryWriter w)
    {
        w.Write((short)WarmthTenths);
        w.Write((short)BoldnessTenths);
        w.Write((short)PrideTenths);
        w.Write(Bands);
        w.Write(Marked);
    }

    public void Read(BinaryReader r)
    {
        WarmthTenths = r.ReadInt16();
        BoldnessTenths = r.ReadInt16();
        PrideTenths = r.ReadInt16();
        Bands = r.ReadByte();
        Marked = r.ReadByte();
    }

    public void Hash(ref StateHasher hasher)
    {
        hasher.Add(WarmthTenths);
        hasher.Add(BoldnessTenths);
        hasher.Add(PrideTenths);
        hasher.Add((int)Bands);
        hasher.Add((int)Marked);
    }
}
