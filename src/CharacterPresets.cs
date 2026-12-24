using System.IO;
using System.Text.Json;

namespace LivingVoices;

public sealed record CharacterPreset(
    string? RecordId,
    string? Name,
    string? Voice, // a voice id or label, resolved when applied so voice packs may load in any order
    CultureTag? Culture,
    int? Warmth,
    int? Boldness,
    int? Pride,
    int? Cadence,
    RankTier? Rank,
    IReadOnlyList<string> Traits);

/// <summary>
/// Loads canonical personality presets for unique characters from <c>presets/*.json</c> (and optional external registrations).
/// </summary>
public static class CharacterPresets
{
    static readonly Dictionary<string, CharacterPreset> ByRecordId = new(StringComparer.OrdinalIgnoreCase);
    static readonly Dictionary<string, CharacterPreset> ByName = new(StringComparer.OrdinalIgnoreCase);

    static readonly JsonDocumentOptions DocOptions = new()
    {
        AllowTrailingCommas = true,
        CommentHandling = JsonCommentHandling.Skip,
    };

    public static int Count => ByRecordId.Count + ByName.Count;

    public static void LoadFolder(string presetsDir, Action<string>? log = null)
    {
        if (!Directory.Exists(presetsDir)) return;
        var files = Directory.GetFiles(presetsDir, "*.json", SearchOption.TopDirectoryOnly)
            .OrderBy(p => !string.Equals(Path.GetFileName(p), "vanilla-uniques.json", StringComparison.OrdinalIgnoreCase))
            .ThenBy(p => Path.GetFileName(p), StringComparer.OrdinalIgnoreCase);

        int loadedFiles = 0;
        int loadedEntries = 0;
        int loadedKin = 0;
        CanonicalKinPresets.Reset();
        foreach (var file in files)
        {
            try
            {
                string raw = File.ReadAllText(file);
                loadedEntries += LoadJson(raw);
                loadedKin += CanonicalKinPresets.LoadJson(raw);
                loadedFiles++;
            }
            catch (Exception ex)
            {
                log?.Invoke($"[LivingVoices] Failed to load preset file '{Path.GetFileName(file)}': {ex.Message}");
            }
        }
        if (loadedFiles > 0)
            log?.Invoke($"[LivingVoices] Loaded {loadedEntries} unique character preset(s) and {loadedKin} canonical kin link(s) from {loadedFiles} file(s).");
    }

    public static int LoadJson(string json)
    {
        using var doc = JsonDocument.Parse(json, DocOptions);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object) return 0;
        if (!root.TryGetProperty("presets", out var arr) || arr.ValueKind != JsonValueKind.Array) return 0;

        int added = 0;
        foreach (var el in arr.EnumerateArray())
        {
            if (el.ValueKind != JsonValueKind.Object) continue;
            string? recordId = GetStr(el, "recordId");
            string? name = GetStr(el, "name");
            if (string.IsNullOrWhiteSpace(recordId) && string.IsNullOrWhiteSpace(name)) continue;

            string? voice = GetStr(el, "voice")?.Trim();
            CultureTag? culture = ParseEnum<CultureTag>(GetStr(el, "culture"));
            RankTier? rank = ParseEnum<RankTier>(GetStr(el, "rank"));

            var traits = new List<string>();
            if (el.TryGetProperty("traits", out var trEl) && trEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var t in trEl.EnumerateArray())
                {
                    if (t.ValueKind == JsonValueKind.String && t.GetString() is { Length: > 0 } tid)
                        traits.Add(tid.Trim());
                }
            }

            var preset = new CharacterPreset(
                recordId?.Trim(),
                name?.Trim(),
                voice,
                culture,
                GetInt(el, "warmth"),
                GetInt(el, "boldness"),
                GetInt(el, "pride"),
                GetInt(el, "cadence"),
                rank,
                traits);

            if (!string.IsNullOrEmpty(preset.RecordId)) ByRecordId[preset.RecordId] = preset;
            if (!string.IsNullOrEmpty(preset.Name)) ByName[preset.Name] = preset;
            added++;
        }
        return added;
    }

    public static CharacterPreset? Find(string? recordId, string? name, bool isUnique)
    {
        if (!string.IsNullOrEmpty(recordId) && ByRecordId.TryGetValue(recordId, out var byId))
            return byId;
        if (isUnique && !string.IsNullOrEmpty(name) && ByName.TryGetValue(name, out var byName))
            return byName;
        return null;
    }

    static string? GetStr(JsonElement el, string prop) =>
        el.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    static int? GetInt(JsonElement el, string prop) =>
        el.TryGetProperty(prop, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out int n)
            ? Math.Clamp(n, -100, 100)
            : null;

    static T? ParseEnum<T>(string? raw) where T : struct, Enum =>
        !string.IsNullOrWhiteSpace(raw) && Enum.TryParse<T>(raw.Trim(), ignoreCase: true, out var parsed)
            ? parsed
            : null;
}
