using System.IO;
using Meitou.Simulation;
using Meitou.Simulation.Population;

namespace LivingVoices;

/// <summary>
/// A character's speaking voice spine. Personality always owns the voice; Regard and Memory color phrasing inside it without overwriting it.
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
        ulong h0 = Rng.Hash(worldSeed, lastingId, purpose, 1UL);
        ulong h1 = Rng.Hash(worldSeed, lastingId, purpose, 2UL);
        ulong h2 = Rng.Hash(worldSeed, lastingId, purpose, 3UL);
        ulong h3 = Rng.Hash(worldSeed, lastingId, purpose, 4UL);
        ulong h4 = Rng.Hash(worldSeed, lastingId, purpose, 5UL);

        // Weight voice archetypes to align naturally with Kenshi's base dialogue personality tags.
        // Rare chance (~2.8%) for a character to roll Literally Silent naturally.
        bool silentRoll = Rng.Int(Rng.Hash(worldSeed, lastingId, purpose, 99UL), 35) == 0;
        VoiceArchetype voice = silentRoll ? VoiceArchetype.Silent : basePersonality switch
        {
            StockPersonality.Honorable => Pick(h0, VoiceArchetype.Stoic, VoiceArchetype.Warmhearted, VoiceArchetype.Blunt),
            StockPersonality.Traitorous => Pick(h0, VoiceArchetype.Guarded, VoiceArchetype.DryWit, VoiceArchetype.Prickly),
            StockPersonality.Smart => Pick(h0, VoiceArchetype.DryWit, VoiceArchetype.Guarded, VoiceArchetype.Stoic),
            StockPersonality.Dumb => Pick(h0, VoiceArchetype.Blunt, VoiceArchetype.Warmhearted, VoiceArchetype.Brash),
            StockPersonality.Brave => Pick(h0, VoiceArchetype.Brash, VoiceArchetype.Stoic, VoiceArchetype.Blunt),
            StockPersonality.Fearful => Pick(h0, VoiceArchetype.Rattled, VoiceArchetype.Guarded, VoiceArchetype.Prickly),
            StockPersonality.Kind => Pick(h0, VoiceArchetype.Warmhearted, VoiceArchetype.DryWit, VoiceArchetype.Stoic),
            StockPersonality.Cruel => Pick(h0, VoiceArchetype.Prickly, VoiceArchetype.Blunt, VoiceArchetype.Brash),
            StockPersonality.Normal => Pick(h0, VoiceArchetype.DryWit, VoiceArchetype.Warmhearted, VoiceArchetype.Stoic),
            StockPersonality.Maniacal => Pick(h0, VoiceArchetype.Brash, VoiceArchetype.Prickly, VoiceArchetype.DryWit),
            _ => (VoiceArchetype)Rng.Int(h0, 8),
        };

        // Base axis ranges biased by voice archetype so axes and voice agree cleanly.
        (int wBase, int bBase, int pBase, int cBase) = voice switch
        {
            VoiceArchetype.Stoic => (-5, 35, 25, -45),
            VoiceArchetype.DryWit => (5, 10, 20, 20),
            VoiceArchetype.Prickly => (-45, 15, 45, 5),
            VoiceArchetype.Warmhearted => (55, 5, -10, 35),
            VoiceArchetype.Guarded => (-30, -15, 10, -25),
            VoiceArchetype.Rattled => (-10, -55, -25, 10),
            VoiceArchetype.Blunt => (-15, 20, 15, -55),
            VoiceArchetype.Brash => (5, 60, 50, 45),
            VoiceArchetype.Silent => (0, 20, 10, -90),
            _ => (0, 0, 0, 0),
        };

        var profile = new PersonalityProfile
        {
            Voice = voice,
            Warmth = Math.Clamp(wBase + (int)Rng.Int(h1, 71) - 35, -100, 100),
            Boldness = Math.Clamp(bBase + (int)Rng.Int(h2, 71) - 35, -100, 100),
            Pride = Math.Clamp(pBase + (int)Rng.Int(h3, 71) - 35, -100, 100),
            Cadence = Math.Clamp(cBase + (int)Rng.Int(h4, 71) - 35, -100, 100),
            BasePersonality = basePersonality,
            Culture = culture,
        };
        profile.Traits.AddRange(TraitCatalog.RollTraits(worldSeed, lastingId, purpose, basePersonality, isRobot));
        profile.ApplyTraitAxisBiases();
        return profile;
    }

    public static PersonalityProfile RollForCharacter(
        ulong worldSeed,
        ulong lastingId,
        RngPurpose purpose,
        int basePersonality,
        CultureTag culture,
        bool isRobot,
        string? recordId,
        string? recordName,
        bool isUnique)
    {
        // Unique characters use a stable seed derived from their RecordId so they stay consistent across playthroughs.
        ulong seed = isUnique && !string.IsNullOrEmpty(recordId) ? 0x4C56554E49515545UL : worldSeed;
        ulong key = isUnique && !string.IsNullOrEmpty(recordId) ? Rng.StableHash(recordId) : lastingId;

        var profile = Roll(seed, key, purpose, basePersonality, culture, isRobot);

        if (CharacterPresets.Find(recordId, recordName, isUnique) is { } preset)
        {
            if (preset.Voice is { } v) profile.Voice = v;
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
            if (race.Name.Contains("Hive", StringComparison.OrdinalIgnoreCase)) return CultureTag.Hive;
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

    static VoiceArchetype Pick(ulong hash, VoiceArchetype a, VoiceArchetype b, VoiceArchetype c) => Rng.Int(hash, 10) switch
    {
        < 5 => a,
        < 8 => b,
        _ => c,
    };

    public static string VoiceLabel(VoiceArchetype v) => v switch
    {
        VoiceArchetype.Stoic => "Stoic",
        VoiceArchetype.DryWit => "Dry Wit",
        VoiceArchetype.Prickly => "Prickly",
        VoiceArchetype.Warmhearted => "Warmhearted",
        VoiceArchetype.Guarded => "Guarded",
        VoiceArchetype.Rattled => "Rattled",
        VoiceArchetype.Blunt => "Blunt",
        VoiceArchetype.Brash => "Brash",
        VoiceArchetype.Silent => "Literally Silent",
        _ => "Steady",
    };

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
        w.Write((byte)Voice);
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
    }

    public static PersonalityProfile Read(BinaryReader r, int saveVersion = 4)
    {
        var p = new PersonalityProfile
        {
            Voice = (VoiceArchetype)r.ReadByte(),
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
    }
}
