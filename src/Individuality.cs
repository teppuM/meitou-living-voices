using System.IO;
using Meitou.Simulation;

namespace LivingVoices;

/// <summary>
/// Which aspects of a character's inner personality have been uncovered through dialogue exchanges (or revealed via debug).
/// </summary>
[Flags]
public enum ProfileKnowledge : byte
{
    None = 0,
    VoiceAndVocabulary = 1 << 0,
    BasePersonality = 1 << 1,
    StressStyle = 1 << 2,
    AxesAndValues = 1 << 3,
    Scars = 1 << 4,
    All = VoiceAndVocabulary | BasePersonality | StressStyle | AxesAndValues | Scars,
}

/// <summary>
/// Orthogonal stress-coping style: determines how wounds, hunger, combat shock, or acute anger shift tone and reply behavior.
/// </summary>
public enum StressArchetype : byte
{
    Aggressive = 0,
    Withdrawn = 1,
    Appeasing = 2,
    Deflective = 3,
}

/// <summary>
/// Vocabulary register shaping a character's lexicon choices independently of speech culture.
/// Selectable in the character editor or rolled deterministically from voice, culture, and traits.
/// </summary>
public enum VocabularyRegister : byte
{
    Plain = 0,
    Street = 1,
    Formal = 2,
    Mercenary = 3,
    OldWorld = 4,
}

/// <summary>
/// Six-domain attention priors: shapes what a character notices and brings up after shared world events.
/// </summary>
public enum ValueDomain : byte
{
    Survival = 0,
    Honor = 1,
    Gain = 2,
    Loyalty = 3,
    Truth = 4,
    Autonomy = 5,
}

/// <summary>
/// Compact 6-byte domain priority vector (-100..+100 per domain) rolled deterministically from voice, culture, and traits.
/// </summary>
public struct ValueWeights
{
    public sbyte Survival;
    public sbyte Honor;
    public sbyte Gain;
    public sbyte Loyalty;
    public sbyte Truth;
    public sbyte Autonomy;

    public sbyte this[ValueDomain domain]
    {
        readonly get => domain switch
        {
            ValueDomain.Survival => Survival,
            ValueDomain.Honor => Honor,
            ValueDomain.Gain => Gain,
            ValueDomain.Loyalty => Loyalty,
            ValueDomain.Truth => Truth,
            ValueDomain.Autonomy => Autonomy,
            _ => 0,
        };
        set
        {
            switch (domain)
            {
                case ValueDomain.Survival: Survival = value; break;
                case ValueDomain.Honor: Honor = value; break;
                case ValueDomain.Gain: Gain = value; break;
                case ValueDomain.Loyalty: Loyalty = value; break;
                case ValueDomain.Truth: Truth = value; break;
                case ValueDomain.Autonomy: Autonomy = value; break;
            }
        }
    }

    public readonly ValueDomain PrimaryDomain()
    {
        ValueDomain best = ValueDomain.Survival;
        sbyte bestVal = Survival;
        for (int i = 1; i < 6; i++)
        {
            var d = (ValueDomain)i;
            sbyte v = this[d];
            if (v > bestVal)
            {
                bestVal = v;
                best = d;
            }
        }
        return best;
    }

    public readonly string TopTwoSummary()
    {
        ValueDomain first = ValueDomain.Survival;
        sbyte firstVal = sbyte.MinValue;
        ValueDomain second = ValueDomain.Honor;
        sbyte secondVal = sbyte.MinValue;
        for (int i = 0; i < 6; i++)
        {
            var d = (ValueDomain)i;
            sbyte v = this[d];
            if (v > firstVal)
            {
                second = first;
                secondVal = firstVal;
                first = d;
                firstVal = v;
            }
            else if (v > secondVal)
            {
                second = d;
                secondVal = v;
            }
        }
        return secondVal >= 20 ? $"{first}, {second}" : first.ToString();
    }

    public readonly void Write(BinaryWriter w)
    {
        w.Write(Survival);
        w.Write(Honor);
        w.Write(Gain);
        w.Write(Loyalty);
        w.Write(Truth);
        w.Write(Autonomy);
    }

    public static ValueWeights Read(BinaryReader r) => new()
    {
        Survival = r.ReadSByte(),
        Honor = r.ReadSByte(),
        Gain = r.ReadSByte(),
        Loyalty = r.ReadSByte(),
        Truth = r.ReadSByte(),
        Autonomy = r.ReadSByte(),
    };

    public readonly void Hash(ref StateHasher hasher)
    {
        hasher.Add((int)Survival);
        hasher.Add((int)Honor);
        hasher.Add((int)Gain);
        hasher.Add((int)Loyalty);
        hasher.Add((int)Truth);
        hasher.Add((int)Autonomy);
    }
}

/// <summary>
/// Discrete formative scars earned from crucible experiences. Counter-experiences transition a scar from Active to Weathered
/// rather than erasing it, preserving earned character history.
/// </summary>
public enum FormativeScarKind : byte
{
    StarvationScarred = 0,
    BetrayalHardened = 1,
    BattleTested = 2,
    MercyTouched = 3,
    LimbLost = 4,
}

public enum ScarState : byte
{
    None = 0,
    Active = 1,
    Weathered = 2,
}

public readonly record struct FormativeScar(
    FormativeScarKind Kind,
    ScarState State,
    string OriginDetail,
    double AcquiredHour)
{
    public static string Label(FormativeScarKind kind, ScarState state)
    {
        string name = kind switch
        {
            FormativeScarKind.StarvationScarred => "Starvation-scarred",
            FormativeScarKind.BetrayalHardened => "Betrayal-hardened",
            FormativeScarKind.BattleTested => "Battle-tested",
            FormativeScarKind.MercyTouched => "Mercy-touched",
            FormativeScarKind.LimbLost => "Limb-scarred",
            _ => kind.ToString(),
        };
        return state == ScarState.Weathered ? $"{name} (weathered)" : name;
    }

    public static bool TryParseKind(string raw, out FormativeScarKind kind)
    {
        switch (raw.Trim().ToLowerInvariant().Replace("-", "_").Replace(" ", "_"))
        {
            case "starvation_scarred":
            case "starvationscarred":
            case "starvation":
                kind = FormativeScarKind.StarvationScarred;
                return true;
            case "betrayal_hardened":
            case "betrayalhardened":
            case "betrayal":
                kind = FormativeScarKind.BetrayalHardened;
                return true;
            case "battle_tested":
            case "battletested":
            case "battle":
                kind = FormativeScarKind.BattleTested;
                return true;
            case "mercy_touched":
            case "mercytouched":
            case "mercy":
                kind = FormativeScarKind.MercyTouched;
                return true;
            case "limb_lost":
            case "limblost":
            case "limb_scarred":
            case "limb":
                kind = FormativeScarKind.LimbLost;
                return true;
            default:
                kind = default;
                return false;
        }
    }
}

/// <summary>
/// Deterministic derivation of 32-bit voice seeds, stress-coping archetypes, and six-domain value priors.
/// </summary>
public static class IndividualityRoll
{
    public static uint ComputeVoiceSeed(ulong worldSeed, ulong stableKey)
    {
        ulong h = Rng.Hash(worldSeed, stableKey, RngPurpose.Dialogue, 0x564F494345534544UL);
        uint folded = (uint)(h ^ (h >> 32));
        return folded == 0 ? 1u : folded;
    }

    public static StressArchetype RollStressArchetype(PersonalityProfile p, uint voiceSeed)
    {
        // Weight each of the four coping styles from axes and traits, then pick deterministically.
        int wAgg = 25 + Math.Max(0, p.Boldness / 3) + Math.Max(0, p.Pride / 4) - Math.Max(0, p.Warmth / 4);
        int wWith = 25 + Math.Max(0, -p.Warmth / 3) + Math.Max(0, -p.Cadence / 3);
        int wApp = 25 + Math.Max(0, p.Warmth / 3) + Math.Max(0, -p.Boldness / 3);
        int wDef = 25 + Math.Max(0, p.Cadence / 3) + Math.Max(0, -p.Pride / 4);

        if (p.HasTrait(TraitCatalog.Troublemaker) || p.HasTrait(TraitCatalog.GrudgeHolder)) wAgg += 30;
        if (p.HasTrait(TraitCatalog.Loner) || p.HasTrait(TraitCatalog.Paranoid) || p.HasTrait(TraitCatalog.Cynical)) wWith += 30;
        if (p.HasTrait(TraitCatalog.Peacemaker) || p.HasTrait(TraitCatalog.Deferential) || p.HasTrait(TraitCatalog.SoftHearted) || p.HasTrait(TraitCatalog.Forgiving)) wApp += 30;
        if (p.HasTrait(TraitCatalog.SilverTongue) || p.HasTrait(TraitCatalog.Gossip) || p.HasTrait(TraitCatalog.Fickle)) wDef += 30;

        wAgg = Math.Max(5, wAgg);
        wWith = Math.Max(5, wWith);
        wApp = Math.Max(5, wApp);
        wDef = Math.Max(5, wDef);

        int total = wAgg + wWith + wApp + wDef;
        int roll = (int)(Rng.Hash(voiceSeed, 0x535452455353UL, RngPurpose.Dialogue, 1UL) % (ulong)total);
        if (roll < wAgg) return StressArchetype.Aggressive;
        roll -= wAgg;
        if (roll < wWith) return StressArchetype.Withdrawn;
        roll -= wWith;
        if (roll < wApp) return StressArchetype.Appeasing;
        return StressArchetype.Deflective;
    }

    public static ValueWeights RollValueWeights(PersonalityProfile p, uint voiceSeed)
    {
        int[] raw = new int[6];
        for (int i = 0; i < 6; i++)
        {
            ulong h = Rng.Hash(voiceSeed, (ulong)(0x56414C554500UL + (ulong)i), RngPurpose.Dialogue, (ulong)i);
            raw[i] = (int)(h % 81UL) - 40; // -40..+40 personal spread
        }

        // Culture priors
        switch (p.Culture)
        {
            case CultureTag.Shek: raw[(int)ValueDomain.Honor] += 35; raw[(int)ValueDomain.Survival] -= 10; break;
            case CultureTag.Hive: raw[(int)ValueDomain.Gain] += 25; raw[(int)ValueDomain.Loyalty] += 15; break;
            case CultureTag.Skeleton: raw[(int)ValueDomain.Truth] += 30; raw[(int)ValueDomain.Survival] += 10; break;
            case CultureTag.HolyNation: raw[(int)ValueDomain.Honor] += 20; raw[(int)ValueDomain.Loyalty] += 20; break;
            case CultureTag.Swamp: raw[(int)ValueDomain.Autonomy] += 25; raw[(int)ValueDomain.Gain] += 20; break;
            case CultureTag.UnitedCities: raw[(int)ValueDomain.Gain] += 35; raw[(int)ValueDomain.Honor] -= 10; break;
        }

        // Axis priors
        raw[(int)ValueDomain.Loyalty] += p.Warmth / 3;
        raw[(int)ValueDomain.Honor] += (p.Boldness + p.Pride) / 4;
        raw[(int)ValueDomain.Survival] += -p.Boldness / 4;
        raw[(int)ValueDomain.Autonomy] += p.Pride / 3;

        // Trait priors
        if (p.HasTrait(TraitCatalog.Loyal) || p.HasTrait(TraitCatalog.Protective)) raw[(int)ValueDomain.Loyalty] += 30;
        if (p.HasTrait(TraitCatalog.Greedy) || p.HasTrait(TraitCatalog.Thrifty) || p.HasTrait(TraitCatalog.LightFingered)) raw[(int)ValueDomain.Gain] += 30;
        if (p.HasTrait(TraitCatalog.Paranoid) || p.HasTrait(TraitCatalog.Cautious) || p.HasTrait(TraitCatalog.SharpEyed)) raw[(int)ValueDomain.Survival] += 30;
        if (p.HasTrait(TraitCatalog.Cynical) || p.HasTrait(TraitCatalog.Gossip)) raw[(int)ValueDomain.Truth] += 25;
        if (p.HasTrait(TraitCatalog.Loner) || p.HasTrait(TraitCatalog.Troublemaker)) raw[(int)ValueDomain.Autonomy] += 25;
        if (p.HasTrait(TraitCatalog.Stalwart) || p.HasTrait(TraitCatalog.Deferential) || p.HasTrait(TraitCatalog.Upright)) raw[(int)ValueDomain.Honor] += 20;

        return new ValueWeights
        {
            Survival = (sbyte)Math.Clamp(raw[0], -100, 100),
            Honor = (sbyte)Math.Clamp(raw[1], -100, 100),
            Gain = (sbyte)Math.Clamp(raw[2], -100, 100),
            Loyalty = (sbyte)Math.Clamp(raw[3], -100, 100),
            Truth = (sbyte)Math.Clamp(raw[4], -100, 100),
            Autonomy = (sbyte)Math.Clamp(raw[5], -100, 100),
        };
    }

    public static bool TryParseStressArchetype(string raw, out StressArchetype archetype)
    {
        switch (raw.Trim().ToLowerInvariant())
        {
            case "aggressive": archetype = StressArchetype.Aggressive; return true;
            case "withdrawn": archetype = StressArchetype.Withdrawn; return true;
            case "appeasing": archetype = StressArchetype.Appeasing; return true;
            case "deflective": archetype = StressArchetype.Deflective; return true;
            default: archetype = default; return false;
        }
    }

    public static bool TryParseValueDomain(string raw, out ValueDomain domain)
    {
        switch (raw.Trim().ToLowerInvariant())
        {
            case "survival": domain = ValueDomain.Survival; return true;
            case "honor": domain = ValueDomain.Honor; return true;
            case "gain": domain = ValueDomain.Gain; return true;
            case "loyalty": domain = ValueDomain.Loyalty; return true;
            case "truth": domain = ValueDomain.Truth; return true;
            case "autonomy": domain = ValueDomain.Autonomy; return true;
            default: domain = default; return false;
        }
    }

    public static VocabularyRegister RollRegister(PersonalityProfile p, uint voiceSeed)
    {
        int wPlain = 35;
        int wStreet = 20 + Math.Max(0, -p.Pride / 3) + Math.Max(0, -p.Warmth / 4);
        int wFormal = 15 + Math.Max(0, p.Pride / 3) + Math.Max(0, p.Cadence / 3);
        int wMerc = 20 + Math.Max(0, p.Boldness / 3);
        int wOld = 10;

        switch (p.Culture)
        {
            case CultureTag.Swamp: wStreet += 35; break;
            case CultureTag.UnitedCities: wFormal += 30; break;
            case CultureTag.HolyNation: wFormal += 25; wOld += 15; break;
            case CultureTag.Shek: wMerc += 30; wOld += 15; break;
            case CultureTag.Skeleton: wOld += 45; wFormal += 15; break;
            case CultureTag.Hive: wPlain += 20; wStreet += 15; break;
        }

        if (p.HasTrait(TraitCatalog.LightFingered) || p.HasTrait(TraitCatalog.Troublemaker)) wStreet += 25;
        if (p.HasTrait(TraitCatalog.SilverTongue) || p.HasTrait(TraitCatalog.Deferential) || p.HasTrait(TraitCatalog.Upright)) wFormal += 25;
        if (p.HasTrait(TraitCatalog.Stalwart) || p.HasTrait(TraitCatalog.SharpEyed)) wMerc += 25;

        int total = wPlain + wStreet + wFormal + wMerc + wOld;
        int roll = (int)(Rng.Hash(voiceSeed, 0x5245474953544552UL, RngPurpose.Dialogue, 2UL) % (ulong)total);
        if (roll < wPlain) return VocabularyRegister.Plain;
        roll -= wPlain;
        if (roll < wStreet) return VocabularyRegister.Street;
        roll -= wStreet;
        if (roll < wFormal) return VocabularyRegister.Formal;
        roll -= wFormal;
        if (roll < wMerc) return VocabularyRegister.Mercenary;
        return VocabularyRegister.OldWorld;
    }

    public static bool TryParseRegister(string raw, out VocabularyRegister register)
    {
        switch (raw.Trim().ToLowerInvariant().Replace("-", "").Replace("_", "").Replace(" ", ""))
        {
            case "plain": register = VocabularyRegister.Plain; return true;
            case "street": register = VocabularyRegister.Street; return true;
            case "formal": register = VocabularyRegister.Formal; return true;
            case "mercenary": register = VocabularyRegister.Mercenary; return true;
            case "oldworld": register = VocabularyRegister.OldWorld; return true;
            default: register = default; return false;
        }
    }

    public static string RegisterLabel(VocabularyRegister r) => r switch
    {
        VocabularyRegister.Street => "Street",
        VocabularyRegister.Formal => "Formal",
        VocabularyRegister.Mercenary => "Mercenary",
        VocabularyRegister.OldWorld => "Old-World",
        _ => "Plain",
    };
}
