using System.Text.Json;
using System.Text.Json.Serialization;

namespace LivingVoices;

/// <summary>
/// Live weather condition affecting a character, mapped from <see cref="Meitou.Data.World.WeatherAffecting"/>.
/// </summary>
public enum WeatherKind : byte
{
    None = 0,
    Dust = 1,
    Acid = 2,
    Burning = 3,
    Gas = 4,
    Rain = 5,
}

/// <summary>
/// High-level activity a character is currently performing, mapped from <see cref="Meitou.Simulation.Movement.CharacterTask"/>
/// and machine functionality.
/// </summary>
public enum ActivityKind : byte
{
    None = 0,
    Building = 1,
    Crafting = 2,
    Farming = 3,
    Mining = 4,
    Researching = 5,
    Hauling = 6,
    Prospecting = 7,
    Resting = 8,
    Looting = 9,
    Treating = 10,
}

/// <summary>
/// The crime a crime line is about, in the mod's own terms (<see cref="DialogueTokens.KindOf"/> maps the game's crime codes,
/// whose numbering and names are the engine's). Packs name these in a line's <c>crime</c> condition, alongside the groups
/// <c>Stealing</c> and <c>Violence</c>. Numbers are permanent.
/// </summary>
public enum SpokenCrime : byte
{
    None = 0,
    Theft = 1,
    Burglary = 2,
    CropTheft = 3,
    UniformTheft = 4,
    Fencing = 5,
    Smuggling = 6,
    Looting = 7,
    Trespassing = 8,
    Assault = 9,
    Murder = 10,
    AttackingNoble = 11,
    Enslaving = 12,
    Kidnapping = 13,
    Jailbreak = 14,
    FreeingPrisoners = 15,
}

/// <summary>
/// Filter predicate for a JSON-defined dialogue line. Every null field is ignored (matches anything).
/// Pre-parsed at load time into value fields so runtime evaluation does zero string parsing or allocation.
/// </summary>
public sealed class DialogueCondition
{
    public bool? Robot { get; init; }
    public bool? ListenerRobot { get; init; }
    public bool? Indoors { get; init; }
    public bool? InTown { get; init; }
    public bool? InSettlement { get; init; }
    public bool? Night { get; init; }
    public bool? Morning { get; init; }
    public bool? Reply { get; init; }
    public bool? Hungry { get; init; }
    public bool? Wounded { get; init; }
    public bool? Bleeding { get; init; }
    public bool? MissingLimb { get; init; }
    public bool? Prosthetic { get; init; }
    public bool? Carrying { get; init; }
    public bool? Swimming { get; init; }
    public bool? Sneaking { get; init; }
    public bool? Wanted { get; init; }
    public bool? ExSlave { get; init; }
    public bool? SpeakerSlave { get; init; }
    public bool? ListenerSlave { get; init; }
    public bool? SubjectLostLimb { get; init; }
    public bool? RoomFormal { get; init; }
    public bool? RoomGuarded { get; init; }
    public bool? MaskStrain { get; init; }
    public bool? HighAuthority { get; init; }
    public bool? DefianceReady { get; init; }
    public bool? UnderStress { get; init; }
    public bool? SpeakerLeader { get; init; }
    public bool? ListenerLeader { get; init; }
    public bool? Adoptive { get; init; }
    public bool? Vendetta { get; init; }
    public bool? Overprotective { get; init; }
    // Game hours, from HoursFrom up to (not including) HoursTo, wrapping past midnight when From > To; -1 = any.
    public sbyte HoursFrom { get; init; } = -1;
    public sbyte HoursTo { get; init; } = -1;

    public byte WeatherMask { get; init; } // 0 = any; bit (1 << (int)WeatherKind)
    public ushort ActivityMask { get; init; } // 0 = any; bit (1 << (int)ActivityKind)
    public ushort CrimeMask { get; init; } // 0 = any; bit (1 << (int)SpokenCrime); a turn with no crime never matches
    public byte MoodMask { get; init; } // 0 = any; bit (1 << (int)MoodKind)
    public byte WarmthMask { get; init; } // 0 = any; bit (1 << (int)RegardBand)
    public byte TrustMask { get; init; } // 0 = any; bit (1 << (int)RegardBand)
    public byte RespectMask { get; init; } // 0 = any; bit (1 << (int)RegardBand)
    // The speaker's own personality sliders, as bands (PersonalityProfile.AxisBand): 0 = any; bit (1 << (int)RegardBand)
    public byte PersonalWarmthMask { get; init; }
    public byte BoldnessMask { get; init; }
    public byte PrideMask { get; init; }
    public byte CadenceMask { get; init; }
    public ulong VoiceMask { get; init; } // 0 = any; bit (1 << VoiceDef.Index), VoiceRegistry.UnknownVoiceBit for a name no pack declares
    public byte CultureMask { get; init; } // 0 = any; bit (1 << (int)CultureTag)
    public ushort TopicMask { get; init; } // 0 = any; bit (1 << (int)DialogueTopic)
    public byte PrevStanceMask { get; init; } // 0 = any; bit (1 << (int)TurnStance)
    // Lists, any one matching, like every other list condition ("neutral,hostile"); 0 = any.
    public byte RankDeltaMask { get; init; } // RankSuperior (listener outranks), RankSubordinate, RankPeer
    public byte FactionRelMask { get; init; } // RelAllied (>= 50), RelHostile (<= -25), RelNeutral (between)
    public byte StressMask { get; init; } // 0 = any; bit (1 << (int)StressArchetype)
    public byte ScarActiveMask { get; init; } // 0 = any; bit (1 << (int)FormativeScarKind)
    public byte ScarWeatheredMask { get; init; } // 0 = any; bit (1 << (int)FormativeScarKind)
    public byte ValueMask { get; init; } // 0 = any; bit (1 << (int)ValueDomain), requires speaker weight >= 25
    public byte RegisterMask { get; init; } // 0 = any; bit (1 << (int)VocabularyRegister)
    public ushort KinMask { get; init; } // 0 = any; bit (1 << (int)KinDialogueSlot)
    public byte RomanceMask { get; init; } // 0 = any; bit (1 << (int)RomanceStage)
    public const byte RankSuperior = 1, RankSubordinate = 2, RankPeer = 4;
    public const byte RelAllied = 1, RelHostile = 2, RelNeutral = 4;

    /// <summary>
    /// Precomputes the 64-bit <see cref="StateMaskBits"/> required and forbidden masks at load time so runtime matching
    /// rejects most non-matching lines in two bitwise instructions.
    /// </summary>
    public void CompileStateMasks(out ulong req, out ulong forb)
    {
        req = 0;
        forb = 0;
        static void PackBool(bool? flag, ulong bit, ref ulong r, ref ulong f)
        {
            if (!flag.HasValue) return;
            if (flag.Value) r |= bit;
            else f |= bit;
        }
        PackBool(Robot, StateMaskBits.Robot, ref req, ref forb);
        PackBool(ListenerRobot, StateMaskBits.ListenerRobot, ref req, ref forb);
        PackBool(Indoors, StateMaskBits.Indoors, ref req, ref forb);
        PackBool(InTown, StateMaskBits.InTown, ref req, ref forb);
        PackBool(InSettlement, StateMaskBits.InSettlement, ref req, ref forb);
        PackBool(Night, StateMaskBits.Night, ref req, ref forb);
        PackBool(Morning, StateMaskBits.Morning, ref req, ref forb);
        PackBool(Reply, StateMaskBits.Reply, ref req, ref forb);
        PackBool(Hungry, StateMaskBits.Hungry, ref req, ref forb);
        PackBool(Wounded, StateMaskBits.Wounded, ref req, ref forb);
        PackBool(Bleeding, StateMaskBits.Bleeding, ref req, ref forb);
        PackBool(MissingLimb, StateMaskBits.MissingLimb, ref req, ref forb);
        PackBool(Prosthetic, StateMaskBits.Prosthetic, ref req, ref forb);
        PackBool(Carrying, StateMaskBits.Carrying, ref req, ref forb);
        PackBool(Swimming, StateMaskBits.Swimming, ref req, ref forb);
        PackBool(Sneaking, StateMaskBits.Sneaking, ref req, ref forb);
        PackBool(Wanted, StateMaskBits.Wanted, ref req, ref forb);
        PackBool(ExSlave, StateMaskBits.ExSlave, ref req, ref forb);
        PackBool(SpeakerSlave, StateMaskBits.SpeakerSlave, ref req, ref forb);
        PackBool(ListenerSlave, StateMaskBits.ListenerSlave, ref req, ref forb);
        PackBool(SubjectLostLimb, StateMaskBits.SubjectLostLimb, ref req, ref forb);
        PackBool(RoomFormal, StateMaskBits.RoomFormal, ref req, ref forb);
        PackBool(RoomGuarded, StateMaskBits.RoomGuarded, ref req, ref forb);
        PackBool(MaskStrain, StateMaskBits.MaskStrainHigh, ref req, ref forb);
        PackBool(HighAuthority, StateMaskBits.HighAuthority, ref req, ref forb);
        PackBool(DefianceReady, StateMaskBits.DefianceReady, ref req, ref forb);
        PackBool(UnderStress, StateMaskBits.UnderStress, ref req, ref forb);

        // Single-bit band requirements pack directly into required/forbidden masks.
        if (WarmthMask == (1 << (int)RegardBand.Low)) req |= StateMaskBits.WarmthLow;
        else if (WarmthMask == (1 << (int)RegardBand.High)) req |= StateMaskBits.WarmthHigh;
        else if (WarmthMask == (1 << (int)RegardBand.Neutral)) forb |= StateMaskBits.WarmthLow | StateMaskBits.WarmthHigh;

        if (TrustMask == (1 << (int)RegardBand.Low)) req |= StateMaskBits.TrustLow;
        else if (TrustMask == (1 << (int)RegardBand.High)) req |= StateMaskBits.TrustHigh;
        else if (TrustMask == (1 << (int)RegardBand.Neutral)) forb |= StateMaskBits.TrustLow | StateMaskBits.TrustHigh;

        if (RespectMask == (1 << (int)RegardBand.Low)) req |= StateMaskBits.RespectLow;
        else if (RespectMask == (1 << (int)RegardBand.High)) req |= StateMaskBits.RespectHigh;
        else if (RespectMask == (1 << (int)RegardBand.Neutral)) forb |= StateMaskBits.RespectLow | StateMaskBits.RespectHigh;

        // Single stress archetype packs into required mask.
        if (StressMask != 0 && (StressMask & (StressMask - 1)) == 0)
        {
            for (int i = 0; i < 4; i++)
                if (StressMask == (1 << i)) req |= StateMaskBits.StressBit((StressArchetype)i);
        }
        // Single active or weathered scar packs directly into required mask.
        if (ScarActiveMask != 0 && (ScarActiveMask & (ScarActiveMask - 1)) == 0)
        {
            for (int i = 0; i < 5; i++)
                if (ScarActiveMask == (1 << i)) req |= StateMaskBits.ActiveScarBit((FormativeScarKind)i);
        }
        if (ScarWeatheredMask != 0 && (ScarWeatheredMask & (ScarWeatheredMask - 1)) == 0)
        {
            for (int i = 0; i < 5; i++)
                if (ScarWeatheredMask == (1 << i)) req |= StateMaskBits.WeatheredScarBit((FormativeScarKind)i);
        }
    }

    public bool Matches(
        PersonalityProfile speaker,
        MoodKind mood,
        RegardBand warmth,
        RegardBand trust,
        RegardBand respect,
        bool roomFormal,
        bool roomGuarded,
        DialogueTopic topic,
        bool isReply,
        TurnStance prevStance,
        in DialogueContext ctx)
    {
        if (Robot.HasValue && Robot.Value != ctx.IsRobot) return false;
        if (ListenerRobot.HasValue && ListenerRobot.Value != ctx.ListenerIsRobot) return false;
        if (Indoors.HasValue && Indoors.Value != ctx.Indoors) return false;
        if (InTown.HasValue && InTown.Value != ctx.InTown) return false;
        if (InSettlement.HasValue && InSettlement.Value != ctx.InSettlementOrIndoors) return false;
        if (Night.HasValue && Night.Value != ctx.IsNight) return false;
        if (Morning.HasValue && Morning.Value != ctx.IsMorning) return false;
        if (Reply.HasValue && Reply.Value != isReply) return false;
        if (Hungry.HasValue && Hungry.Value != (ctx.IsHungry && !ctx.IsRobot)) return false;
        if (Wounded.HasValue && Wounded.Value != (ctx.IsWounded || mood == MoodKind.Wounded)) return false;
        if (Bleeding.HasValue && Bleeding.Value != (ctx.IsBleeding && !ctx.IsRobot)) return false;
        if (MissingLimb.HasValue && MissingLimb.Value != ctx.HasMissingLimb) return false;
        if (Prosthetic.HasValue && Prosthetic.Value != ctx.HasProsthetic) return false;
        if (Carrying.HasValue && Carrying.Value != ctx.IsCarrying) return false;
        if (Swimming.HasValue && Swimming.Value != ctx.IsSwimming) return false;
        if (Sneaking.HasValue && Sneaking.Value != ctx.IsSneaking) return false;
        if (Wanted.HasValue && Wanted.Value != ctx.IsWanted) return false;
        if (ExSlave.HasValue && ExSlave.Value != ctx.IsExSlave) return false;
        if (SpeakerSlave.HasValue && SpeakerSlave.Value != ctx.SpeakerIsSlave) return false;
        if (ListenerSlave.HasValue && ListenerSlave.Value != ctx.ListenerIsSlave) return false;
        if (SubjectLostLimb.HasValue && SubjectLostLimb.Value != ctx.SubjectLostLimb) return false;
        if (RoomFormal.HasValue && RoomFormal.Value != roomFormal) return false;
        if (RoomGuarded.HasValue && RoomGuarded.Value != roomGuarded) return false;
        if (SpeakerLeader.HasValue && SpeakerLeader.Value != ctx.SpeakerIsLeader) return false;
        if (ListenerLeader.HasValue && ListenerLeader.Value != ctx.ListenerIsLeader) return false;
        if (Adoptive.HasValue && Adoptive.Value != ctx.KinAdoptive) return false;
        if (Vendetta.HasValue && Vendetta.Value != ctx.HasVendetta) return false;
        if (Overprotective.HasValue && Overprotective.Value != ctx.OverprotectiveKin) return false;
        if (HoursFrom >= 0 && !InHours(ctx.Hour, HoursFrom, HoursTo)) return false;

        if (KinMask != 0 && (ctx.Kin == KinDialogueSlot.None || (KinMask & (1 << (int)ctx.Kin)) == 0)) return false;
        if (RomanceMask != 0 && (ctx.Romance == RomanceStage.None || (RomanceMask & (1 << (int)ctx.Romance)) == 0)) return false;

        if (WeatherMask != 0 && (WeatherMask & (1 << (int)ctx.Weather)) == 0) return false;
        if (ActivityMask != 0 && (ActivityMask & (1 << (int)ctx.Activity)) == 0) return false;
        if (CrimeMask != 0 && (CrimeMask & (1 << (int)ctx.Crime)) == 0) return false;
        if (MoodMask != 0 && (MoodMask & (1 << (int)mood)) == 0) return false;
        if (WarmthMask != 0 && (WarmthMask & (1 << (int)warmth)) == 0) return false;
        if (TrustMask != 0 && (TrustMask & (1 << (int)trust)) == 0) return false;
        if (RespectMask != 0 && (RespectMask & (1 << (int)respect)) == 0) return false;
        if (PersonalWarmthMask != 0 && (PersonalWarmthMask & (1 << (int)PersonalityProfile.AxisBand(speaker.Warmth))) == 0) return false;
        if (BoldnessMask != 0 && (BoldnessMask & (1 << (int)PersonalityProfile.AxisBand(speaker.Boldness))) == 0) return false;
        if (PrideMask != 0 && (PrideMask & (1 << (int)PersonalityProfile.AxisBand(speaker.Pride))) == 0) return false;
        if (CadenceMask != 0 && (CadenceMask & (1 << (int)PersonalityProfile.AxisBand(speaker.Cadence))) == 0) return false;
        if (VoiceMask != 0 && (VoiceMask & (1UL << VoiceRegistry.Get(speaker.Voice).Index)) == 0) return false;
        if (CultureMask != 0 && (CultureMask & (1 << (int)speaker.Culture)) == 0) return false;
        if (TopicMask != 0 && (TopicMask & (1 << (int)topic)) == 0) return false;
        if (PrevStanceMask != 0 && (PrevStanceMask & (1 << (int)prevStance)) == 0) return false;

        if (RankDeltaMask != 0)
        {
            byte rank = ctx.RankDelta > 0 ? RankSuperior : ctx.RankDelta < 0 ? RankSubordinate : RankPeer;
            if ((RankDeltaMask & rank) == 0) return false;
        }
        if (FactionRelMask != 0)
        {
            byte rel = ctx.FactionRelation >= 50 ? RelAllied : ctx.FactionRelation <= -25 ? RelHostile : RelNeutral;
            if ((FactionRelMask & rel) == 0) return false;
        }
        if (StressMask != 0 && (StressMask & (1 << (int)speaker.StressStyle)) == 0) return false;
        if (ScarActiveMask != 0)
        {
            bool any = false;
            for (int i = 0; i < speaker.Scars.Count; i++)
                if (speaker.Scars[i].State == ScarState.Active && (ScarActiveMask & (1 << (int)speaker.Scars[i].Kind)) != 0) { any = true; break; }
            if (!any) return false;
        }
        if (ScarWeatheredMask != 0)
        {
            bool any = false;
            for (int i = 0; i < speaker.Scars.Count; i++)
                if (speaker.Scars[i].State == ScarState.Weathered && (ScarWeatheredMask & (1 << (int)speaker.Scars[i].Kind)) != 0) { any = true; break; }
            if (!any) return false;
        }
        if (ValueMask != 0)
        {
            bool any = false;
            for (int i = 0; i < 6; i++)
                if ((ValueMask & (1 << i)) != 0 && speaker.Values[(ValueDomain)i] >= 25) { any = true; break; }
            if (!any) return false;
        }
        if (RegisterMask != 0 && (RegisterMask & (1 << (int)speaker.Register)) == 0) return false;
        return true;
    }

    /// <summary>Whether <paramref name="hour"/> lies in [from, to), wrapping past midnight when from is after to.</summary>
    public static bool InHours(int hour, int from, int to) =>
        from <= to ? hour >= from && hour < to : hour >= from || hour < to;
}

/// <summary>
/// One compiled dialogue line entry loaded from a JSON dialogue pack. <c>Shown</c> is its text in the game's language, from the pack's translation
/// (<see cref="SpokenLanguage"/>); null shows the English.
/// </summary>
public readonly record struct DialogueLineDef(
    string RuleId,
    string Text,
    TurnStance Stance,
    int Specificity,
    string? TraitId,
    DialogueCondition? When,
    byte Needs = 0,
    ulong RequiredMask = 0,
    ulong ForbiddenMask = 0,
    sbyte Domain = -1,
    string? Shown = null);

/// <summary>
/// Overridable, multi-pack JSON dialogue library.
/// Loads Living Voices' own <c>dialogue/*.json</c> packs at startup and lets total conversions or submods
/// extend pools, replace individual pools (<c>replacePools</c>), or replace the entire library (<c>replaceAll: true</c>)
/// without modifying C#.
/// </summary>
public static class DialogueLibrary
{
    static readonly Dictionary<string, List<DialogueLineDef>> s_pools = new(StringComparer.OrdinalIgnoreCase);
    static readonly HashSet<string> s_properStarts = new(StringComparer.Ordinal)
    {
        "I", "I'm", "I'll", "I've", "I'd",
    };
    static readonly List<string> s_packIds = [];
    static readonly Dictionary<string, CharacterDialogueSet> s_characterSets = new(StringComparer.OrdinalIgnoreCase);
    static readonly Dictionary<string, CharacterDialogueSet> s_charSetByRecordId = new(StringComparer.OrdinalIgnoreCase);
    static readonly Dictionary<string, CharacterDialogueSet> s_charSetByName = new(StringComparer.OrdinalIgnoreCase);

    public sealed record CharacterDialogueSet(string Id, IReadOnlyList<string> RecordIds, IReadOnlyList<string> Names, bool Exclusive);

    public static IReadOnlyCollection<CharacterDialogueSet> CharacterSets => s_characterSets.Values;

    public static CharacterDialogueSet? FindCharacterSet(string? recordId, string? speakerName)
    {
        if (!string.IsNullOrEmpty(recordId) && s_charSetByRecordId.TryGetValue(recordId, out var byId))
            return byId;
        if (!string.IsNullOrEmpty(speakerName) && s_charSetByName.TryGetValue(speakerName, out var byName))
            return byName;
        return null;
    }

    static void RebuildCharacterSetIndex()
    {
        s_charSetByRecordId.Clear();
        s_charSetByName.Clear();
        foreach (var set in s_characterSets.Values)
        {
            for (int i = 0; i < set.RecordIds.Count; i++)
                s_charSetByRecordId[set.RecordIds[i]] = set;
            for (int i = 0; i < set.Names.Count; i++)
                s_charSetByName[set.Names[i]] = set;
        }
    }

    public static int PoolCount => s_pools.Count;
    public static int PackCount => s_packIds.Count;
    public static IReadOnlyList<string> LoadedPackIds => s_packIds;
    public static IReadOnlySet<string> ProperStarts => s_properStarts;

    public static int TotalLineCount
    {
        get
        {
            int total = 0;
            foreach (var list in s_pools.Values) total += list.Count;
            return total;
        }
    }

    public static void Clear()
    {
        s_pools.Clear();
        s_packIds.Clear();
        s_characterSets.Clear();
        s_charSetByRecordId.Clear();
        s_charSetByName.Clear();
        LexiconLibrary.Clear();
        s_properStarts.Clear();
        s_properStarts.Add("I");
        s_properStarts.Add("I'm");
        s_properStarts.Add("I'll");
        s_properStarts.Add("I've");
        s_properStarts.Add("I'd");
    }

    public static IEnumerable<(string PoolKey, DialogueLineDef Line)> AllLines()
    {
        foreach (var (key, list) in s_pools)
            for (int i = 0; i < list.Count; i++)
                yield return (key, list[i]);
    }

    /// <summary>
    /// Loads every <c>*.json</c> pack from <paramref name="folderPath"/> in deterministic order
    /// (<c>base-pack.json</c> first, then remaining files alphabetically).
    /// </summary>
    public static int LoadFolder(string folderPath, Action<string>? log = null)
    {
        if (string.IsNullOrWhiteSpace(folderPath) || !Directory.Exists(folderPath))
        {
            log?.Invoke($"[LivingVoices] Dialogue pack folder not found: {folderPath}");
            return 0;
        }

        var files = Directory.GetFiles(folderPath, "*.json", SearchOption.TopDirectoryOnly)
            .OrderBy(p => !string.Equals(Path.GetFileName(p), "base-pack.json", StringComparison.OrdinalIgnoreCase))
            .ThenBy(p => Path.GetFileName(p), StringComparer.OrdinalIgnoreCase)
            .ToList();

        // Every pack's voices first, then every pack's lines, so a line may name a voice that a later pack declares.
        var packs = new List<(DialoguePackDto Dto, string Label)>(files.Count);
        foreach (string file in files)
        {
            string label = Path.GetFileName(file);
            string json;
            try
            {
                json = File.ReadAllText(file);
            }
            catch (Exception ex)
            {
                log?.Invoke($"[LivingVoices] Failed to read dialogue pack '{file}': {ex.Message}");
                continue;
            }
            if (Parse(json, label, log) is { } dto) packs.Add((dto, label));
        }
        foreach (var (dto, label) in packs)
            ApplyVoices(dto, label, log);
        // Each pack's lines take their translation as the pack loads, so a later pack that rewrites a line never shows the older pack's text.
        string? translated = SpokenLanguage.FolderFor(folderPath);
        if (translated is not null) SpokenLanguage.LoadTables(translated, log);
        int loaded = 0;
        foreach (var (dto, label) in packs)
        {
            if (!ApplyPools(dto, label, log)) continue;
            loaded++;
            if (translated is not null) ApplyTranslation(dto, translated, label, log);
        }
        return loaded;
    }

    /// <summary>Gives the lines and monikers a pack just declared their text in the game's language, by id. A text whose event names differ from the
    /// English line's is refused: the line would be spoken when a name it needs is unknown.</summary>
    static void ApplyTranslation(DialoguePackDto dto, string folder, string packFile, Action<string>? log)
    {
        var texts = SpokenLanguage.LoadLines(folder, packFile, s_properStarts, log);
        if (texts.Count == 0) return;
        int taken = 0, refused = 0;
        foreach (string poolKey in dto.Pools?.Keys ?? Enumerable.Empty<string>())
        {
            if (!s_pools.TryGetValue(poolKey, out var list)) continue;
            var own = new HashSet<string>(dto.Pools![poolKey].Select(e => e.Id?.Trim() ?? ""), StringComparer.Ordinal);
            for (int i = 0; i < list.Count; i++)
            {
                if (!own.Contains(list[i].RuleId) || !texts.TryGetValue(list[i].RuleId, out string? shown)) continue;
                if (DialogueTokens.Needed(shown) != list[i].Needs) { refused++; continue; }
                list[i] = list[i] with { Shown = shown };
                taken++;
            }
        }
        foreach (var m in dto.Monikers ?? [])
            if (m?.Id is { } id && m.Text is { } english && texts.TryGetValue(id.Trim(), out string? shown)) SpokenLanguage.AddTerm(english.Trim(), shown);
        SpokenLanguage.LineCount += taken;
        if (refused > 0) log?.Invoke($"[LivingVoices] {refused} translated lines of '{packFile}' name other events than their English and stay English.");
    }

    public static bool LoadPackFile(string filePath, Action<string>? log = null)
    {
        try
        {
            string label = Path.GetFileName(filePath);
            if (Parse(File.ReadAllText(filePath), label, log) is not { } dto) return false;
            ApplyVoices(dto, label, log);
            if (!ApplyPools(dto, label, log)) return false;
            if (Path.GetDirectoryName(Path.GetFullPath(filePath)) is { } folder && SpokenLanguage.FolderFor(folder) is { } translated)
            {
                SpokenLanguage.LoadTables(translated, log);
                ApplyTranslation(dto, translated, label, log);
            }
            return true;
        }
        catch (Exception ex)
        {
            log?.Invoke($"[LivingVoices] Failed to read dialogue pack '{filePath}': {ex.Message}");
            return false;
        }
    }

    /// <summary>Loads one pack: its voices, then its lines.</summary>
    public static bool LoadPackJson(string json, string sourceLabel = "external", Action<string>? log = null)
    {
        if (Parse(json, sourceLabel, log) is not { } dto) return false;
        ApplyVoices(dto, sourceLabel, log);
        return ApplyPools(dto, sourceLabel, log);
    }

    static DialoguePackDto? Parse(string json, string sourceLabel, Action<string>? log)
    {
        try
        {
            var opts = new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true,
                ReadCommentHandling = JsonCommentHandling.Skip,
                AllowTrailingCommas = true,
            };
            var dto = JsonSerializer.Deserialize<DialoguePackDto>(json, opts);
            if (dto is null) log?.Invoke($"[LivingVoices] Dialogue pack '{sourceLabel}' was empty.");
            return dto;
        }
        catch (Exception ex)
        {
            log?.Invoke($"[LivingVoices] Failed to parse dialogue pack '{sourceLabel}': {ex.Message}");
            return null;
        }
    }

    /// <summary>A pack's <c>replaceVoices</c> withdraws every voice declared so far; its <c>voices</c> then declare or update voices.</summary>
    static void ApplyVoices(DialoguePackDto dto, string sourceLabel, Action<string>? log)
    {
        if (dto.ReplaceVoices) VoiceRegistry.RemoveAll();
        if (dto.ReplaceSilentRaces || dto.SilentRaces is not null || dto.UnmuteRaces is not null)
            VoiceRegistry.ApplySilentRaces(dto.SilentRaces, dto.UnmuteRaces, dto.ReplaceSilentRaces);
        if (dto.ReplaceSpeciesGroups || dto.ReplaceAll)
            SpeciesRegistry.ClearGroups();
        if (dto.SpeciesGroups is { Count: > 0 })
        {
            foreach (var sg in dto.SpeciesGroups)
            {
                if (sg is null || string.IsNullOrWhiteSpace(sg.Id) || sg.Races is not { Count: > 0 }) continue;
                if (!SpeciesRegistry.TryParseModel(sg.Model, out var model)) continue;
                var races = sg.Races.Where(r => !string.IsNullOrWhiteSpace(r)).Select(r => r.Trim()).ToArray();
                if (races.Length == 0) continue;
                SpeciesRegistry.Declare(new SpeciesGroupDef
                {
                    Id = sg.Id.Trim(),
                    Label = string.IsNullOrWhiteSpace(sg.Label) ? sg.Id.Trim() : sg.Label.Trim(),
                    Model = model,
                    Races = races,
                    OrganicRomance = sg.OrganicRomance ?? (model == SpeciesKinModel.Lineage),
                    NatalTerm = sg.NatalTerm?.Trim() ?? "",
                });
            }
        }
        if (dto.ReplacePlaces || dto.Regions is not null || dto.Wealth is not null)
            WorldPlaces.Apply(dto.Regions, dto.Wealth, dto.ReplacePlaces);
        if (dto.RemoveCharacterSets is { Count: > 0 } || dto.CharacterSets is { Count: > 0 })
        {
            if (dto.RemoveCharacterSets is { Count: > 0 })
            {
                foreach (string id in dto.RemoveCharacterSets)
                    if (!string.IsNullOrWhiteSpace(id))
                    {
                        string key = id.Trim();
                        s_characterSets.Remove(key);
                        LexiconLibrary.RemoveCharacterLexicon(key);
                    }
            }
            if (dto.CharacterSets is { Count: > 0 })
            {
                foreach (var cs in dto.CharacterSets)
                {
                    if (cs is null || string.IsNullOrWhiteSpace(cs.Id)) continue;
                    string id = cs.Id.Trim().ToLowerInvariant();
                    var rids = cs.RecordIds?.Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s.Trim()).ToArray() ?? [];
                    var names = cs.Names?.Where(s => !string.IsNullOrWhiteSpace(s)).Select(s => s.Trim()).ToArray() ?? [];
                    s_characterSets[id] = new CharacterDialogueSet(id, rids, names, cs.Exclusive);
                    if (cs.Lexicon is not null)
                    {
                        foreach (var (conceptKey, entries) in cs.Lexicon)
                        {
                            if (string.IsNullOrWhiteSpace(conceptKey) || entries is null) continue;
                            string ckey = conceptKey.Trim().ToLowerInvariant();
                            for (int i = 0; i < entries.Count; i++)
                            {
                                var compiled = CompileLexiconEntry(entries[i]);
                                if (compiled is { } entry) LexiconLibrary.AddCharacterEntry(id, ckey, entry);
                            }
                        }
                    }
                }
            }
            RebuildCharacterSetIndex();
        }
        if (dto.Voices is null) return;
        foreach (var v in dto.Voices)
            if (v is not null) VoiceRegistry.Declare(v, sourceLabel, log);
    }

    static readonly SortedSet<string> s_unknownVoices = new(StringComparer.OrdinalIgnoreCase);

    static bool ApplyPools(DialoguePackDto dto, string sourceLabel, Action<string>? log)
    {
        s_unknownVoices.Clear();
        s_badHours.Clear();
        try
        {
            if (dto.ReplaceAll)
            {
                Clear();
            }
            else if (dto.ReplacePools is { Count: > 0 })
            {
                foreach (string poolKey in dto.ReplacePools)
                    s_pools.Remove(poolKey);
            }

            if (dto.ProperStarts is { Count: > 0 })
            {
                foreach (string word in dto.ProperStarts)
                    if (!string.IsNullOrWhiteSpace(word))
                        s_properStarts.Add(word.Trim());
            }

            if (dto.ReplaceLexicon)
                LexiconLibrary.ClearLexicon();
            else if (dto.ReplaceLexiconKeys is { Count: > 0 })
                foreach (string k in dto.ReplaceLexiconKeys)
                    if (!string.IsNullOrWhiteSpace(k)) LexiconLibrary.RemoveConcept(k.Trim());

            if (dto.Lexicon is not null)
            {
                foreach (var (conceptKey, entries) in dto.Lexicon)
                {
                    if (string.IsNullOrWhiteSpace(conceptKey) || entries is null) continue;
                    string key = conceptKey.Trim().ToLowerInvariant();
                    for (int i = 0; i < entries.Count; i++)
                    {
                        var compiled = CompileLexiconEntry(entries[i]);
                        if (compiled is { } entry) LexiconLibrary.AddEntry(key, entry);
                    }
                }
            }

            if (dto.ReplaceMonikers)
                LexiconLibrary.ClearMonikers();
            if (dto.Monikers is { Count: > 0 })
            {
                foreach (var m in dto.Monikers)
                {
                    if (m is null || string.IsNullOrWhiteSpace(m.Id) || string.IsNullOrWhiteSpace(m.Text)) continue;
                    var trig = MemoryKind.None;
                    if (!string.IsNullOrWhiteSpace(m.Trigger))
                        Enum.TryParse(m.Trigger.Trim(), ignoreCase: true, out trig);
                    byte cultMask = ParseEnumMaskByte<CultureTag>(m.Culture);
                    LexiconLibrary.AddMoniker(new MonikerDef(
                        m.Id.Trim(),
                        m.Text.Trim(),
                        trig,
                        m.MinWarmth ?? -100,
                        m.MaxWarmth ?? 100,
                        m.MinRespect ?? -100,
                        m.MaxRespect ?? 100,
                        cultMask,
                        m.TargetRobot));
                }
            }

            int added = 0;
            if (dto.Pools is not null)
            {
                foreach (var (poolKey, entries) in dto.Pools)
                {
                    if (string.IsNullOrWhiteSpace(poolKey) || entries is null || entries.Count == 0) continue;
                    if (!s_pools.TryGetValue(poolKey, out var list))
                    {
                        list = new List<DialogueLineDef>(entries.Count);
                        s_pools[poolKey] = list;
                    }

                    // Index existing rule IDs so a later pack can override an individual line by ID.
                    Dictionary<string, int>? byId = null;
                    if (list.Count > 0)
                    {
                        byId = new Dictionary<string, int>(list.Count, StringComparer.Ordinal);
                        for (int i = 0; i < list.Count; i++)
                            byId[list[i].RuleId] = i;
                    }

                    for (int i = 0; i < entries.Count; i++)
                    {
                        var e = entries[i];
                        if (string.IsNullOrWhiteSpace(e.Id) || string.IsNullOrWhiteSpace(e.Text)) continue;
                        var stance = ParseStance(e.Stance);
                        int spec = e.Specificity ?? 1;
                        var cond = e.When is not null ? CompileCondition(e.When) : null;
                        ulong req = 0, forb = 0;
                        cond?.CompileStateMasks(out req, out forb);
                        sbyte dom = -1;
                        if (!string.IsNullOrWhiteSpace(e.Domain) && IndividualityRoll.TryParseValueDomain(e.Domain, out var vd))
                            dom = (sbyte)vd;
                        string text = e.Text.Trim();
                        var def = new DialogueLineDef(e.Id.Trim(), text, stance, spec, e.Trait, cond, DialogueTokens.Needed(text), req, forb, dom);

                        if (byId is not null && byId.TryGetValue(def.RuleId, out int idx))
                        {
                            list[idx] = def;
                        }
                        else
                        {
                            byId?.Add(def.RuleId, list.Count);
                            list.Add(def);
                        }
                        added++;
                    }
                }
            }

            string packId = string.IsNullOrWhiteSpace(dto.PackId) ? sourceLabel : dto.PackId.Trim();
            s_packIds.Add(packId);
            log?.Invoke($"[LivingVoices] Loaded dialogue pack '{packId}' ({sourceLabel}{(dto.ReplaceAll ? ", replaceAll" : "")}): {added} lines (total {TotalLineCount} across {PoolCount} pools).");
            if (s_unknownVoices.Count > 0)
                log?.Invoke($"[LivingVoices] Pack '{packId}' names voices no loaded pack declares ({string.Join(", ", s_unknownVoices)}); those lines stay silent.");
            if (s_badHours.Count > 0)
                log?.Invoke($"[LivingVoices] Pack '{packId}' has hours it cannot read ({string.Join(", ", s_badHours)}); write them as \"5-23\". Those lines ignore the hour.");
            return true;
        }
        catch (Exception ex)
        {
            log?.Invoke($"[LivingVoices] Failed to parse dialogue pack '{sourceLabel}': {ex.Message}");
            return false;
        }
    }

    public static bool HasPool(string poolKey)
        => s_pools.TryGetValue(poolKey, out var list) && list.Count > 0;

    /// <summary>
    /// Test-only taps for the dialogue audit: every pool key the engine asks for (with the event names that turn knows,
    /// <see cref="DialogueTokens"/> bits), and every line it offers as a candidate.
    /// </summary>
    public static Action<string, byte>? PoolAsked;
    public static Action<string, DialogueLineDef>? LineOffered;

    public static void AppendMatching(
        string poolKey,
        List<DialogueLineDef> dest,
        PersonalityProfile speaker,
        MoodKind mood,
        RegardBand warmth,
        RegardBand trust,
        RegardBand respect,
        bool roomFormal,
        bool roomGuarded,
        DialogueTopic topic,
        bool isReply,
        TurnStance prevStance,
        in DialogueContext ctx,
        ulong stateMask = 0)
    {
        byte available = ctx.AvailableTokens;
        PoolAsked?.Invoke(poolKey, available);
        if (!s_pools.TryGetValue(poolKey, out var list) || list.Count == 0) return;
        bool useMask = stateMask != 0;
        for (int i = 0; i < list.Count; i++)
        {
            var def = list[i];
            if ((def.Needs & ~available) != 0) continue; // names an event value this turn does not know
            if (useMask && !StateMaskBits.Passes(stateMask, def.RequiredMask, def.ForbiddenMask)) continue;
            if (def.When is null || def.When.Matches(speaker, mood, warmth, trust, respect, roomFormal, roomGuarded, topic, isReply, prevStance, ctx))
            {
                dest.Add(def);
                LineOffered?.Invoke(poolKey, def);
            }
        }
    }

    static TurnStance ParseStance(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return TurnStance.Neutral;
        return Enum.TryParse<TurnStance>(s.Trim(), ignoreCase: true, out var parsed) ? parsed : TurnStance.Neutral;
    }

    static DialogueCondition CompileCondition(ConditionDto d)
    {
        return new DialogueCondition
        {
            Robot = d.Robot,
            ListenerRobot = d.ListenerRobot,
            Indoors = d.Indoors,
            InTown = d.InTown,
            InSettlement = d.InSettlement,
            Night = d.Night,
            Morning = d.Morning,
            Reply = d.Reply,
            Hungry = d.Hungry,
            Wounded = d.Wounded,
            Bleeding = d.Bleeding,
            MissingLimb = d.MissingLimb,
            Prosthetic = d.Prosthetic,
            Carrying = d.Carrying,
            Swimming = d.Swimming,
            Sneaking = d.Sneaking,
            Wanted = d.Wanted,
            ExSlave = d.ExSlave,
            SpeakerSlave = d.SpeakerSlave,
            ListenerSlave = d.ListenerSlave,
            SubjectLostLimb = d.SubjectLostLimb,
            RoomFormal = d.RoomFormal,
            RoomGuarded = d.RoomGuarded,
            MaskStrain = d.MaskStrain,
            HighAuthority = d.HighAuthority,
            DefianceReady = d.DefianceReady,
            UnderStress = d.UnderStress,
            SpeakerLeader = d.SpeakerLeader,
            ListenerLeader = d.ListenerLeader,
            Adoptive = d.Adoptive,
            Vendetta = d.Vendetta,
            Overprotective = d.Overprotective,
            HoursFrom = ParseHours(d.Hours).From,
            HoursTo = ParseHours(d.Hours).To,
            WeatherMask = ParseWeatherMask(d.Weather),
            ActivityMask = ParseActivityMask(d.Activity),
            CrimeMask = ParseCrimeMask(d.Crime),
            MoodMask = ParseEnumMaskByte<MoodKind>(d.Mood),
            WarmthMask = ParseRegardMask(d.Warmth),
            TrustMask = ParseRegardMask(d.Trust),
            RespectMask = ParseRegardMask(d.Respect),
            PersonalWarmthMask = ParseRegardMask(d.PersonalWarmth),
            BoldnessMask = ParseRegardMask(d.Boldness),
            PrideMask = ParseRegardMask(d.Pride),
            CadenceMask = ParseRegardMask(d.Cadence),
            VoiceMask = VoiceRegistry.ParseMask(d.Voice, tok => s_unknownVoices.Add(tok)),
            CultureMask = ParseEnumMaskByte<CultureTag>(d.Culture),
            TopicMask = ParseEnumMaskUShort<DialogueTopic>(d.Topic),
            PrevStanceMask = ParseEnumMaskByte<TurnStance>(d.PrevStance),
            RankDeltaMask = ParseListMask(d.RankDelta, ParseRankDelta),
            FactionRelMask = ParseListMask(d.FactionRel, ParseFactionRel),
            StressMask = ParseStressMask(d.Stress),
            ScarActiveMask = ParseScarMask(d.Scar),
            ScarWeatheredMask = ParseScarMask(d.ScarWeathered),
            ValueMask = ParseValueMask(d.Value),
            RegisterMask = ParseRegisterMask(d.Register),
            KinMask = ParseKinMask(d.Kin),
            RomanceMask = ParseRomanceMask(d.Romance),
        };
    }

    static ushort ParseKinMask(string? spec)
    {
        if (string.IsNullOrWhiteSpace(spec)) return 0;
        ushort mask = 0;
        foreach (string tok in spec.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (tok.Equals("any", StringComparison.OrdinalIgnoreCase))
            {
                for (int i = 1; i <= (int)KinDialogueSlot.Apprentice; i++)
                    mask |= (ushort)(1 << i);
            }
            else if (Enum.TryParse<KinDialogueSlot>(tok, ignoreCase: true, out var k) && k != KinDialogueSlot.None)
            {
                mask |= (ushort)(1 << (int)k);
            }
        }
        return mask;
    }

    static byte ParseRomanceMask(string? spec)
    {
        if (string.IsNullOrWhiteSpace(spec)) return 0;
        byte mask = 0;
        foreach (string tok in spec.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (tok.Equals("active", StringComparison.OrdinalIgnoreCase))
                mask |= (1 << (int)RomanceStage.Courting) | (1 << (int)RomanceStage.Partners) | (1 << (int)RomanceStage.Spouses);
            else if (tok.Equals("ex", StringComparison.OrdinalIgnoreCase))
                mask |= (1 << (int)RomanceStage.ExAmicable) | (1 << (int)RomanceStage.ExBitter);
            else if (Enum.TryParse<RomanceStage>(tok, ignoreCase: true, out var r) && r != RomanceStage.None)
                mask |= (byte)(1 << (int)r);
        }
        return mask;
    }

    static LexiconEntry? CompileLexiconEntry(LexiconEntryDto le)
    {
        if (le is null || string.IsNullOrWhiteSpace(le.Id) || string.IsNullOrWhiteSpace(le.Text)) return null;
        string surf = le.Text.Trim();
        var cond = le.When is not null ? CompileCondition(le.When) : null;
        ulong req = 0, forb = 0;
        cond?.CompileStateMasks(out req, out forb);
        var bits = PackedGrammarBits.None;
        bool vowel = le.Vowel ?? LexiconLibrary.InferStartsWithVowelSound(surf);
        if (vowel) bits |= PackedGrammarBits.StartsWithVowelSound;
        if (le.Plural) bits |= PackedGrammarBits.Plural;
        if (le.Proper) bits |= PackedGrammarBits.ProperNoun;
        if (le.Mass) bits |= PackedGrammarBits.MassNoun;
        int spec = le.Specificity ?? (cond is null ? 0 : 1);
        return new LexiconEntry(le.Id.Trim(), surf, bits, spec, req, forb, cond);
    }

    static byte ParseRegisterMask(string? spec)
    {
        if (string.IsNullOrWhiteSpace(spec)) return 0;
        byte mask = 0;
        foreach (string tok in spec.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            if (IndividualityRoll.TryParseRegister(tok, out var r)) mask |= (byte)(1 << (int)r);
        return mask;
    }

    static byte ParseStressMask(string? spec)
    {
        if (string.IsNullOrWhiteSpace(spec)) return 0;
        byte mask = 0;
        foreach (string tok in spec.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            if (IndividualityRoll.TryParseStressArchetype(tok, out var a)) mask |= (byte)(1 << (int)a);
        return mask;
    }

    static byte ParseScarMask(string? spec)
    {
        if (string.IsNullOrWhiteSpace(spec)) return 0;
        byte mask = 0;
        foreach (string tok in spec.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            if (FormativeScar.TryParseKind(tok, out var k)) mask |= (byte)(1 << (int)k);
        return mask;
    }

    static byte ParseValueMask(string? spec)
    {
        if (string.IsNullOrWhiteSpace(spec)) return 0;
        byte mask = 0;
        foreach (string tok in spec.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            if (IndividualityRoll.TryParseValueDomain(tok, out var v)) mask |= (byte)(1 << (int)v);
        return mask;
    }

    /// <summary>"5-23": from 5:00 up to 23:00; "23-5" wraps past midnight. Anything else matches any hour.</summary>
    internal static (sbyte From, sbyte To) ParseHours(string? spec)
    {
        if (string.IsNullOrWhiteSpace(spec)) return (-1, -1);
        var parts = spec.Split('-', StringSplitOptions.TrimEntries);
        if (parts.Length == 2 && int.TryParse(parts[0], out int from) && int.TryParse(parts[1], out int to)
            && from is >= 0 and <= 23 && to is >= 0 and <= 24 && from != to)
            return ((sbyte)from, (sbyte)to);
        s_badHours.Add(spec.Trim());
        return (-1, -1);
    }

    static readonly SortedSet<string> s_badHours = new(StringComparer.Ordinal);

    static byte ParseWeatherMask(string? spec)
    {
        if (string.IsNullOrWhiteSpace(spec)) return 0;
        byte mask = 0;
        foreach (string tok in spec.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (tok.Equals("any", StringComparison.OrdinalIgnoreCase))
            {
                // Any active weather (everything except None)
                mask |= (1 << (int)WeatherKind.Dust) | (1 << (int)WeatherKind.Acid)
                    | (1 << (int)WeatherKind.Burning) | (1 << (int)WeatherKind.Gas) | (1 << (int)WeatherKind.Rain);
            }
            else if (Enum.TryParse<WeatherKind>(tok, ignoreCase: true, out var w))
            {
                mask |= (byte)(1 << (int)w);
            }
        }
        return mask;
    }

    static ushort ParseActivityMask(string? spec)
    {
        if (string.IsNullOrWhiteSpace(spec)) return 0;
        ushort mask = 0;
        foreach (string tok in spec.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (tok.Equals("any", StringComparison.OrdinalIgnoreCase))
            {
                for (int i = 1; i <= (int)ActivityKind.Treating; i++)
                    mask |= (ushort)(1 << i);
            }
            else if (Enum.TryParse<ActivityKind>(tok, ignoreCase: true, out var a))
            {
                mask |= (ushort)(1 << (int)a);
            }
        }
        return mask;
    }

    /// <summary>Crime groups a pack can name in place of listing every kind.</summary>
    public static readonly IReadOnlyDictionary<string, SpokenCrime[]> CrimeGroups = new Dictionary<string, SpokenCrime[]>(StringComparer.OrdinalIgnoreCase)
    {
        ["Stealing"] = [SpokenCrime.Theft, SpokenCrime.Burglary, SpokenCrime.CropTheft, SpokenCrime.UniformTheft, SpokenCrime.Looting],
        ["Violence"] = [SpokenCrime.Assault, SpokenCrime.Murder, SpokenCrime.AttackingNoble],
    };

    static ushort ParseCrimeMask(string? spec)
    {
        if (string.IsNullOrWhiteSpace(spec)) return 0;
        ushort mask = 0;
        foreach (string tok in spec.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (CrimeGroups.TryGetValue(tok, out var group))
                foreach (var k in group) mask |= (ushort)(1 << (int)k);
            else if (Enum.TryParse<SpokenCrime>(tok, ignoreCase: true, out var k) && k != SpokenCrime.None)
                mask |= (ushort)(1 << (int)k);
        }
        return mask;
    }

    static byte ParseRegardMask(string? spec)
    {
        if (string.IsNullOrWhiteSpace(spec)) return 0;
        byte mask = 0;
        foreach (string tok in spec.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (tok.Equals("NotLow", StringComparison.OrdinalIgnoreCase))
                mask |= (1 << (int)RegardBand.Neutral) | (1 << (int)RegardBand.High);
            else if (tok.Equals("NotHigh", StringComparison.OrdinalIgnoreCase))
                mask |= (1 << (int)RegardBand.Low) | (1 << (int)RegardBand.Neutral);
            else if (Enum.TryParse<RegardBand>(tok, ignoreCase: true, out var b))
                mask |= (byte)(1 << (int)b);
        }
        return mask;
    }

    static byte ParseEnumMaskByte<TEnum>(string? spec) where TEnum : struct, Enum
    {
        if (string.IsNullOrWhiteSpace(spec)) return 0;
        byte mask = 0;
        foreach (string tok in spec.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (Enum.TryParse<TEnum>(tok, ignoreCase: true, out var v))
                mask |= (byte)(1 << Convert.ToInt32(v));
        }
        return mask;
    }

    static ushort ParseEnumMaskUShort<TEnum>(string? spec) where TEnum : struct, Enum
    {
        if (string.IsNullOrWhiteSpace(spec)) return 0;
        ushort mask = 0;
        foreach (string tok in spec.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (Enum.TryParse<TEnum>(tok, ignoreCase: true, out var v))
                mask |= (ushort)(1 << Convert.ToInt32(v));
        }
        return mask;
    }

    static byte ParseListMask(string? spec, Func<string, byte> one)
    {
        if (string.IsNullOrWhiteSpace(spec)) return 0;
        byte mask = 0;
        foreach (string tok in spec.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            mask |= one(tok.ToLowerInvariant());
        return mask;
    }

    static byte ParseRankDelta(string tok) => tok switch
    {
        "superior" or "up" => DialogueCondition.RankSuperior,
        "subordinate" or "down" => DialogueCondition.RankSubordinate,
        "peer" or "equal" => DialogueCondition.RankPeer,
        _ => 0,
    };

    static byte ParseFactionRel(string tok) => tok switch
    {
        "allied" or "friendly" => DialogueCondition.RelAllied,
        "hostile" or "enemy" => DialogueCondition.RelHostile,
        "neutral" => DialogueCondition.RelNeutral,
        _ => 0,
    };

    sealed class DialoguePackDto
    {
        public string? PackId { get; set; }
        public string? Version { get; set; }
        public bool ReplaceAll { get; set; }
        public bool ReplaceVoices { get; set; }
        public List<VoiceDto>? Voices { get; set; }
        public bool ReplaceSilentRaces { get; set; }
        public List<string>? SilentRaces { get; set; }
        public List<string>? UnmuteRaces { get; set; }
        public bool ReplaceSpeciesGroups { get; set; }
        public List<SpeciesGroupDto>? SpeciesGroups { get; set; }
        public List<CharacterSetDto>? CharacterSets { get; set; }
        public List<string>? RemoveCharacterSets { get; set; }
        public bool ReplacePlaces { get; set; }
        public Dictionary<string, List<string>>? Regions { get; set; }
        public Dictionary<string, long>? Wealth { get; set; }
        public List<string>? ReplacePools { get; set; }
        public List<string>? ProperStarts { get; set; }
        public bool ReplaceLexicon { get; set; }
        public List<string>? ReplaceLexiconKeys { get; set; }
        public Dictionary<string, List<LexiconEntryDto>>? Lexicon { get; set; }
        public bool ReplaceMonikers { get; set; }
        public List<MonikerDto>? Monikers { get; set; }
        public Dictionary<string, List<LineEntryDto>>? Pools { get; set; }
    }

    sealed class LexiconEntryDto
    {
        public string? Id { get; set; }
        public string? Text { get; set; }
        public bool? Vowel { get; set; }
        public bool Plural { get; set; }
        public bool Proper { get; set; }
        public bool Mass { get; set; }
        public int? Specificity { get; set; }
        public ConditionDto? When { get; set; }
    }

    sealed class MonikerDto
    {
        public string? Id { get; set; }
        public string? Text { get; set; }
        public string? Trigger { get; set; }
        public int? MinWarmth { get; set; }
        public int? MaxWarmth { get; set; }
        public int? MinRespect { get; set; }
        public int? MaxRespect { get; set; }
        public string? Culture { get; set; }
        public bool? TargetRobot { get; set; }
    }

    sealed class CharacterSetDto
    {
        public string? Id { get; set; }
        public List<string>? RecordIds { get; set; }
        public List<string>? Names { get; set; }
        public bool Exclusive { get; set; }
        public Dictionary<string, List<LexiconEntryDto>>? Lexicon { get; set; }
    }

    sealed class SpeciesGroupDto
    {
        public string? Id { get; set; }
        public string? Label { get; set; }
        public string? Model { get; set; }
        public List<string>? Races { get; set; }
        public bool? OrganicRomance { get; set; }
        public string? NatalTerm { get; set; }
    }

    sealed class LineEntryDto
    {
        public string? Id { get; set; }
        public string? Text { get; set; }
        public string? Stance { get; set; }
        public int? Specificity { get; set; }
        public string? Trait { get; set; }
        public string? Domain { get; set; }
        public ConditionDto? When { get; set; }
    }

    sealed class ConditionDto
    {
        public bool? Robot { get; set; }
        public bool? ListenerRobot { get; set; }
        public bool? Indoors { get; set; }
        public bool? InTown { get; set; }
        public bool? InSettlement { get; set; }
        public bool? Night { get; set; }
        public bool? Morning { get; set; }
        public bool? Reply { get; set; }
        public bool? Hungry { get; set; }
        public bool? Wounded { get; set; }
        public bool? Bleeding { get; set; }
        public bool? MissingLimb { get; set; }
        public bool? Prosthetic { get; set; }
        public bool? Carrying { get; set; }
        public bool? Swimming { get; set; }
        public bool? Sneaking { get; set; }
        public bool? Wanted { get; set; }
        public bool? ExSlave { get; set; }
        public bool? SpeakerSlave { get; set; }
        public bool? ListenerSlave { get; set; }
        public bool? SubjectLostLimb { get; set; }
        public bool? RoomFormal { get; set; }
        public bool? RoomGuarded { get; set; }
        public bool? MaskStrain { get; set; }
        public bool? HighAuthority { get; set; }
        public bool? DefianceReady { get; set; }
        public bool? UnderStress { get; set; }
        public bool? SpeakerLeader { get; set; }
        public bool? ListenerLeader { get; set; }
        public bool? Adoptive { get; set; }
        public bool? Vendetta { get; set; }
        public bool? Overprotective { get; set; }
        public string? Hours { get; set; }
        public string? Weather { get; set; }
        public string? Activity { get; set; }
        public string? Crime { get; set; }
        public string? Mood { get; set; }
        public string? Warmth { get; set; }
        public string? Trust { get; set; }
        public string? Respect { get; set; }
        public string? PersonalWarmth { get; set; }
        public string? Boldness { get; set; }
        public string? Pride { get; set; }
        public string? Cadence { get; set; }
        public string? Voice { get; set; }
        public string? Culture { get; set; }
        public string? Topic { get; set; }
        public string? PrevStance { get; set; }
        public string? RankDelta { get; set; }
        public string? FactionRel { get; set; }
        public string? Stress { get; set; }
        public string? Scar { get; set; }
        public string? ScarWeathered { get; set; }
        public string? Value { get; set; }
        public string? Register { get; set; }
        public string? Kin { get; set; }
        public string? Romance { get; set; }
    }
}
