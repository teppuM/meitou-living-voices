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

    public byte WeatherMask { get; init; } // 0 = any; bit (1 << (int)WeatherKind)
    public ushort ActivityMask { get; init; } // 0 = any; bit (1 << (int)ActivityKind)
    public byte MoodMask { get; init; } // 0 = any; bit (1 << (int)MoodKind)
    public byte WarmthMask { get; init; } // 0 = any; bit (1 << (int)RegardBand)
    public byte TrustMask { get; init; } // 0 = any; bit (1 << (int)RegardBand)
    public byte RespectMask { get; init; } // 0 = any; bit (1 << (int)RegardBand)
    public byte VoiceMask { get; init; } // 0 = any; bit (1 << (int)VoiceArchetype)
    public byte CultureMask { get; init; } // 0 = any; bit (1 << (int)CultureTag)
    public ushort TopicMask { get; init; } // 0 = any; bit (1 << (int)DialogueTopic)
    public byte PrevStanceMask { get; init; } // 0 = any; bit (1 << (int)TurnStance)
    public sbyte RankDeltaSign { get; init; } // 0 = any, 1 = >0 (superior), -1 = <0 (subordinate), 2 = ==0 (peer)
    public sbyte FactionRelSign { get; init; } // 0 = any, 1 = >=50 (allied), -1 = <=-25 (hostile), 2 = neutral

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

        if (WeatherMask != 0 && (WeatherMask & (1 << (int)ctx.Weather)) == 0) return false;
        if (ActivityMask != 0 && (ActivityMask & (1 << (int)ctx.Activity)) == 0) return false;
        if (MoodMask != 0 && (MoodMask & (1 << (int)mood)) == 0) return false;
        if (WarmthMask != 0 && (WarmthMask & (1 << (int)warmth)) == 0) return false;
        if (TrustMask != 0 && (TrustMask & (1 << (int)trust)) == 0) return false;
        if (RespectMask != 0 && (RespectMask & (1 << (int)respect)) == 0) return false;
        if (VoiceMask != 0 && (VoiceMask & (1 << (int)speaker.Voice)) == 0) return false;
        if (CultureMask != 0 && (CultureMask & (1 << (int)speaker.Culture)) == 0) return false;
        if (TopicMask != 0 && (TopicMask & (1 << (int)topic)) == 0) return false;
        if (PrevStanceMask != 0 && (PrevStanceMask & (1 << (int)prevStance)) == 0) return false;

        if (RankDeltaSign != 0)
        {
            if (RankDeltaSign == 1 && ctx.RankDelta <= 0) return false;
            if (RankDeltaSign == -1 && ctx.RankDelta >= 0) return false;
            if (RankDeltaSign == 2 && ctx.RankDelta != 0) return false;
        }
        if (FactionRelSign != 0)
        {
            if (FactionRelSign == 1 && ctx.FactionRelation < 50) return false;
            if (FactionRelSign == -1 && ctx.FactionRelation > -25) return false;
            if (FactionRelSign == 2 && (ctx.FactionRelation >= 50 || ctx.FactionRelation <= -25)) return false;
        }
        return true;
    }
}

/// <summary>
/// One compiled dialogue line entry loaded from a JSON dialogue pack.
/// </summary>
public readonly record struct DialogueLineDef(
    string RuleId,
    string Text,
    TurnStance Stance,
    int Specificity,
    string? TraitId,
    DialogueCondition? When);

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

        int loaded = 0;
        foreach (string file in files)
        {
            if (LoadPackFile(file, log))
                loaded++;
        }
        return loaded;
    }

    public static bool LoadPackFile(string filePath, Action<string>? log = null)
    {
        try
        {
            string json = File.ReadAllText(filePath);
            return LoadPackJson(json, Path.GetFileName(filePath), log);
        }
        catch (Exception ex)
        {
            log?.Invoke($"[LivingVoices] Failed to read dialogue pack '{filePath}': {ex.Message}");
            return false;
        }
    }

    public static bool LoadPackJson(string json, string sourceLabel = "external", Action<string>? log = null)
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
            if (dto is null)
            {
                log?.Invoke($"[LivingVoices] Dialogue pack '{sourceLabel}' was empty.");
                return false;
            }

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
                        var def = new DialogueLineDef(e.Id.Trim(), e.Text.Trim(), stance, spec, e.Trait, cond);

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
        in DialogueContext ctx)
    {
        if (!s_pools.TryGetValue(poolKey, out var list) || list.Count == 0) return;
        for (int i = 0; i < list.Count; i++)
        {
            var def = list[i];
            if (def.When is null || def.When.Matches(speaker, mood, warmth, trust, respect, roomFormal, roomGuarded, topic, isReply, prevStance, ctx))
                dest.Add(def);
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
            WeatherMask = ParseWeatherMask(d.Weather),
            ActivityMask = ParseActivityMask(d.Activity),
            MoodMask = ParseEnumMaskByte<MoodKind>(d.Mood),
            WarmthMask = ParseRegardMask(d.Warmth),
            TrustMask = ParseRegardMask(d.Trust),
            RespectMask = ParseRegardMask(d.Respect),
            VoiceMask = ParseEnumMaskByte<VoiceArchetype>(d.Voice),
            CultureMask = ParseEnumMaskByte<CultureTag>(d.Culture),
            TopicMask = ParseEnumMaskUShort<DialogueTopic>(d.Topic),
            PrevStanceMask = ParseEnumMaskByte<TurnStance>(d.PrevStance),
            RankDeltaSign = ParseRankDelta(d.RankDelta),
            FactionRelSign = ParseFactionRel(d.FactionRel),
        };
    }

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

    static sbyte ParseRankDelta(string? spec) => spec?.Trim().ToLowerInvariant() switch
    {
        "superior" or "up" => 1,
        "subordinate" or "down" => -1,
        "peer" or "equal" => 2,
        _ => 0,
    };

    static sbyte ParseFactionRel(string? spec) => spec?.Trim().ToLowerInvariant() switch
    {
        "allied" or "friendly" => 1,
        "hostile" or "enemy" => -1,
        "neutral" => 2,
        _ => 0,
    };

    sealed class DialoguePackDto
    {
        public string? PackId { get; set; }
        public string? Version { get; set; }
        public bool ReplaceAll { get; set; }
        public List<string>? ReplacePools { get; set; }
        public List<string>? ProperStarts { get; set; }
        public Dictionary<string, List<LineEntryDto>>? Pools { get; set; }
    }

    sealed class LineEntryDto
    {
        public string? Id { get; set; }
        public string? Text { get; set; }
        public string? Stance { get; set; }
        public int? Specificity { get; set; }
        public string? Trait { get; set; }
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
        public string? Weather { get; set; }
        public string? Activity { get; set; }
        public string? Mood { get; set; }
        public string? Warmth { get; set; }
        public string? Trust { get; set; }
        public string? Respect { get; set; }
        public string? Voice { get; set; }
        public string? Culture { get; set; }
        public string? Topic { get; set; }
        public string? PrevStance { get; set; }
        public string? RankDelta { get; set; }
        public string? FactionRel { get; set; }
    }
}
