using Meitou.Simulation;

namespace LivingVoices;

/// <summary>
/// One speaking voice, declared in a dialogue pack's <c>voices</c> section. Everything the engine does differently per voice
/// (its pools, its rolls, how it addresses people, when it holds back) reads from here, so a pack can add or replace voices
/// without code. The built-in voices are declared in <c>dialogue/00-voices.json</c>.
/// </summary>
public sealed class VoiceDef
{
    /// <summary>The name lines use in <c>when.voice</c> (case-insensitive) and that saves store.</summary>
    public string Id { get; internal set; } = "";
    /// <summary>The voice's part of a pool key (<c>tavern.&lt;key&gt;.open</c>): the id in lower case.</summary>
    public string Key { get; internal set; } = "";
    public string Label { get; internal set; } = "";
    /// <summary>Its place in the registry; a character's <see cref="PersonalityProfile.Voice"/> holds this.</summary>
    public byte Index { get; internal set; }
    /// <summary>Withdrawn by a later pack's <c>replaceVoices</c>: never rolled or offered, and resolved to the nearest active voice.</summary>
    public bool Removed { get; internal set; }

    /// <summary>The centre each axis rolls around (Warmth, Boldness, Pride, Cadence).</summary>
    public int Warmth { get; internal set; }
    public int Boldness { get; internal set; }
    public int Pride { get; internal set; }
    public int Cadence { get; internal set; }

    /// <summary>Roll weight per Kenshi stock personality; a personality not listed gives 0.</summary>
    public IReadOnlyDictionary<int, int> PersonalityWeights { get; internal set; } = new Dictionary<int, int>();
    /// <summary>Roll weight for a character whose stock personality is none of the named ones.</summary>
    public int DefaultWeight { get; internal set; }
    /// <summary>Weight added for characters of a speech culture.</summary>
    public IReadOnlyDictionary<CultureTag, int> CultureWeights { get; internal set; } = new Dictionary<CultureTag, int>();
    /// <summary>When above 0, a rare voice: rolled first, one chance in this many, before the weighted pick.</summary>
    public int RareOneIn { get; internal set; }

    /// <summary>Never speaks and never starts a conversation.</summary>
    public bool Silent { get; internal set; }
    /// <summary>Lowest Boldness at which this voice taunts in combat (-100 always taunts, above 100 never).</summary>
    public int TauntMinBoldness { get; internal set; } = 25;
    /// <summary>Warms to strangers of a faction allied with its own.</summary>
    public bool WarmsToAllies { get; internal set; } = true;
    /// <summary>Will not defer to a superior it holds in low respect.</summary>
    public bool DefiesSuperiorsWhenDisrespected { get; internal set; }
    /// <summary>Speaks kindly to slaves.</summary>
    public bool KindToSlaves { get; internal set; }
    /// <summary>Holds back from introducing itself to strangers who are not allies.</summary>
    public bool HoldsBackWithStrangers { get; internal set; }
    /// <summary>Still introduces itself to strangers from a cold faction.</summary>
    public bool StaysOpenWithColdFactions { get; internal set; }
    /// <summary>Talks back to its owner as a slave.</summary>
    public bool DefiantAsSlave { get; internal set; }

    /// <summary>What it calls someone it disrespects when pushing back ("" for none).</summary>
    public string SharpTerm { get; internal set; } = "";
    /// <summary>Pet name for a warm, trusted friend (empty by default; nicknames retired).</summary>
    public string PetName { get; internal set; } = "";
    /// <summary>Pet name for a warm, trusted friend it also respects (empty by default; nicknames retired).</summary>
    public string PetNameRespected { get; internal set; } = "";
    /// <summary>Endearment for a committed romantic partner or spouse when organic ("love", "dear", or "" for none).</summary>
    public string PartnerTerm { get; internal set; } = "";
    /// <summary>Uses informal sibling/sworn-sibling address terms ("bro" / "sis") when speaking to binary-gendered organic kin.</summary>
    public bool UsesSiblingTerms { get; internal set; }
    /// <summary>Uses informal apprentice address ("kid") when mentoring an organic apprentice.</summary>
    public bool UsesApprenticeTerms { get; internal set; }
    /// <summary>Uses informal mentor address ("mentor") when speaking warmly to a mentor.</summary>
    public bool UsesMentorTerms { get; internal set; }
    /// <summary>Addresses people by name in friendly talk.</summary>
    public bool UsesNames { get; internal set; }
    /// <summary>Replacements for the game's own short interjections, keyed by the game's exact text.</summary>
    public IReadOnlyDictionary<string, string> Interjections { get; internal set; } = new Dictionary<string, string>(StringComparer.Ordinal);

    internal VoiceDef Copy() => (VoiceDef)MemberwiseClone();
}

/// <summary>
/// The voices declared by the loaded dialogue packs, in declaration order. A voice keeps its index for the whole session
/// (a later declaration of the same id updates it in place; <c>replaceVoices</c> marks voices removed rather than deleting them),
/// and saves store voice ids, so adding, reordering or removing voice packs never moves a saved character to another voice.
/// </summary>
public static class VoiceRegistry
{
    /// <summary>Voice masks are 64 bits; the top bit marks a condition that named no loaded voice, so it never matches.</summary>
    public const int MaxVoices = 63;
    public const ulong UnknownVoiceBit = 1UL << 63;

    /// <summary>The ids the first save formats stored as numbers 0 to 8.</summary>
    static readonly string[] LegacyIds = ["Stoic", "DryWit", "Prickly", "Warmhearted", "Guarded", "Rattled", "Blunt", "Brash", "Silent"];

    static readonly List<VoiceDef> s_all = [];
    static readonly Dictionary<string, VoiceDef> s_byId = new(StringComparer.OrdinalIgnoreCase);
    static readonly List<string> s_silentRaces = [];
    static VoiceDef[]? s_active;

    /// <summary>Stands in when no pack has declared a voice, so the engine never fails for want of one.</summary>
    static readonly VoiceDef s_fallback = new() { Id = "Plain", Key = "plain", Label = "Plain", DefaultWeight = 1 };

    /// <summary>Bumped whenever a voice is added, changed or removed (lets the editor rebuild its list).</summary>
    public static int Version { get; private set; }

    public static IReadOnlyList<VoiceDef> All => s_all;

    /// <summary>Voices not removed, in registry order.</summary>
    public static IReadOnlyList<VoiceDef> Active => s_active ??= s_all.Where(v => !v.Removed).ToArray();

    /// <summary>For tests: forget every voice.</summary>
    public static void Reset()
    {
        s_all.Clear();
        s_byId.Clear();
        s_silentRaces.Clear();
        SpeciesRegistry.Reset();
        Changed();
    }

    /// <summary>
    /// Updates the pack-declared race exclusion list (<c>silentRaces</c> / <c>unmuteRaces</c> / <c>replaceSilentRaces</c>).
    /// Every humanoid race speaks by default unless matched here (exact name/id or trailing <c>*</c> wildcard).
    /// </summary>
    internal static void ApplySilentRaces(List<string>? silent, List<string>? unmute, bool replace)
    {
        if (replace) s_silentRaces.Clear();
        if (unmute is { Count: > 0 })
        {
            for (int i = 0; i < unmute.Count; i++)
            {
                string pat = unmute[i]?.Trim() ?? "";
                if (pat.Length == 0) continue;
                s_silentRaces.RemoveAll(s => string.Equals(s, pat, StringComparison.OrdinalIgnoreCase));
            }
        }
        if (silent is { Count: > 0 })
        {
            for (int i = 0; i < silent.Count; i++)
            {
                string pat = silent[i]?.Trim() ?? "";
                if (pat.Length == 0) continue;
                if (!s_silentRaces.Exists(s => string.Equals(s, pat, StringComparison.OrdinalIgnoreCase)))
                    s_silentRaces.Add(pat);
            }
        }
    }

    public static bool IsSilentRace(Meitou.Data.Gameplay.Bodies.RaceData? race) =>
        IsSilentRace(race, null);

    public static bool IsSilentRace(Meitou.Data.Gameplay.Bodies.RaceData? race, string? raceBaseName) =>
        race is not null && (IsSilentRace(race.Name, race.StringId)
            || (!string.IsNullOrEmpty(raceBaseName) && !string.Equals(raceBaseName, race.Name, StringComparison.Ordinal) && IsSilentRace(raceBaseName, null)));

    public static bool IsDeadhiveRace(Meitou.Data.Gameplay.Bodies.RaceData? race, string? raceBaseName = null)
    {
        if (race is null) return false;
        if (race.StringId is "18915-small_changes_otto.mod" or "42031-rebirth.mod" or "42027-rebirth.mod")
            return true;
        return race.Name.Contains("Deadhive", StringComparison.OrdinalIgnoreCase)
            || (raceBaseName?.Contains("Deadhive", StringComparison.OrdinalIgnoreCase) == true);
    }

    public static bool IsSilentRace(string? raceName, string? raceId = null)
    {
        if (s_silentRaces.Count == 0) return false;
        for (int i = 0; i < s_silentRaces.Count; i++)
        {
            string pat = s_silentRaces[i];
            if (MatchesRacePattern(pat, raceName) || MatchesRacePattern(pat, raceId))
                return true;
        }
        return false;
    }

    static bool MatchesRacePattern(string pattern, string? candidate)
    {
        if (string.IsNullOrWhiteSpace(candidate)) return false;
        ReadOnlySpan<char> text = candidate.AsSpan().Trim();
        if (pattern.EndsWith('*'))
            return text.StartsWith(pattern.AsSpan(0, pattern.Length - 1), StringComparison.OrdinalIgnoreCase);
        return text.Equals(pattern.AsSpan(), StringComparison.OrdinalIgnoreCase);
    }

    public static VoiceArchetype SilentVoiceIndex()
    {
        foreach (var v in Active)
            if (v.Silent) return (VoiceArchetype)v.Index;
        return VoiceArchetype.Silent;
    }

    static void Changed()
    {
        s_active = null;
        Version++;
    }

    /// <summary>The definition behind a character's voice; a removed voice answers as the nearest active one.</summary>
    public static VoiceDef Get(VoiceArchetype voice)
    {
        int i = (int)voice;
        if (i < s_all.Count)
        {
            var def = s_all[i];
            return def.Removed ? Nearest(def.Warmth, def.Boldness, def.Pride, def.Cadence) : def;
        }
        var active = Active;
        return active.Count > 0 ? active[0] : s_fallback;
    }

    /// <summary>Finds an active voice by id or by its label (case-insensitive).</summary>
    public static bool TryFind(string? name, out VoiceDef def)
    {
        def = s_fallback;
        if (string.IsNullOrWhiteSpace(name)) return false;
        string n = name.Trim();
        if (s_byId.TryGetValue(n, out var byId) && !byId.Removed)
        {
            def = byId;
            return true;
        }
        foreach (var v in Active)
            if (string.Equals(v.Label, n, StringComparison.OrdinalIgnoreCase))
            {
                def = v;
                return true;
            }
        return false;
    }

    /// <summary>
    /// The voice for a saved id: the voice itself, or when no loaded pack declares it, the active voice whose centre lies
    /// nearest the character's own axes (never a silent or rare voice unless nothing else is loaded).
    /// </summary>
    public static VoiceArchetype Resolve(string? id, int warmth, int boldness, int pride, int cadence)
        => (VoiceArchetype)(TryFind(id, out var def) ? def.Index : Nearest(warmth, boldness, pride, cadence).Index);

    /// <summary>The id a save stores for <paramref name="voice"/>: its own, even when a pack has removed it.</summary>
    public static string IdOf(VoiceArchetype voice) => (int)voice < s_all.Count ? s_all[(int)voice].Id : Get(voice).Id;

    /// <summary>The id the first save formats stored as <paramref name="legacy"/>.</summary>
    public static string LegacyId(byte legacy) => legacy < LegacyIds.Length ? LegacyIds[legacy] : "";

    public static VoiceDef Nearest(int warmth, int boldness, int pride, int cadence)
    {
        VoiceDef? best = null;
        long bestD = long.MaxValue;
        foreach (var v in Active)
        {
            if (v.Silent || v.RareOneIn > 0) continue;
            long dw = v.Warmth - warmth, db = v.Boldness - boldness, dp = v.Pride - pride, dc = v.Cadence - cadence;
            long d = dw * dw + db * db + dp * dp + dc * dc;
            if (d < bestD)
            {
                bestD = d;
                best = v;
            }
        }
        if (best is not null) return best;
        var active = Active;
        return active.Count > 0 ? active[0] : s_fallback;
    }

    /// <summary>
    /// Rolls a voice: each rare voice in registry order gets its one-in-N chance first, then a weighted pick over the rest
    /// (weight from the stock personality, or the default weight when it is none of the named ones, plus any culture weight),
    /// heaviest first and ties in registry order.
    /// </summary>
    public static VoiceArchetype Roll(ulong worldSeed, ulong lastingId, RngPurpose purpose, int basePersonality, CultureTag culture)
    {
        var active = Active;
        if (active.Count == 0) return 0;

        ulong k = 0;
        foreach (var v in active)
        {
            if (v.RareOneIn <= 0) continue;
            if (Rng.Int(Rng.Hash(worldSeed, lastingId, purpose, 99UL + k), v.RareOneIn) == 0) return (VoiceArchetype)v.Index;
            k++;
        }

        bool named = StockPersonality.IsNamed(basePersonality);
        var weights = new (int Weight, VoiceDef Voice)[active.Count];
        int n = 0, total = 0;
        foreach (var v in active)
        {
            if (v.RareOneIn > 0) continue;
            int w = named ? v.PersonalityWeights.GetValueOrDefault(basePersonality) : v.DefaultWeight;
            w += v.CultureWeights.GetValueOrDefault(culture);
            if (w <= 0) continue;
            weights[n++] = (w, v);
            total += w;
        }
        if (total == 0) return (VoiceArchetype)Nearest(0, 0, 0, 0).Index;

        // Insertion sort keeps equal weights in registry order.
        for (int i = 1; i < n; i++)
        {
            var cur = weights[i];
            int j = i - 1;
            while (j >= 0 && weights[j].Weight < cur.Weight)
            {
                weights[j + 1] = weights[j];
                j--;
            }
            weights[j + 1] = cur;
        }

        int r = (int)Rng.Int(Rng.Hash(worldSeed, lastingId, purpose, 1UL), total);
        for (int i = 0; i < n; i++)
        {
            if (r < weights[i].Weight) return (VoiceArchetype)weights[i].Voice.Index;
            r -= weights[i].Weight;
        }
        return (VoiceArchetype)weights[n - 1].Voice.Index;
    }

    /// <summary>
    /// A <c>when.voice</c> list as a mask over voice indexes. A name no loaded pack declares sets <see cref="UnknownVoiceBit"/>
    /// so the line never plays for the wrong voice (a list that named nothing known would otherwise read as "any").
    /// </summary>
    public static ulong ParseMask(string? spec, Action<string>? warn = null)
    {
        if (string.IsNullOrWhiteSpace(spec)) return 0;
        ulong mask = 0;
        foreach (string tok in spec.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (s_byId.TryGetValue(tok, out var v)) mask |= 1UL << v.Index;
            else
            {
                mask |= UnknownVoiceBit;
                warn?.Invoke(tok);
            }
        }
        return mask;
    }

    /// <summary>Marks every voice removed (a pack's <c>replaceVoices: true</c>); voices it then declares come back.</summary>
    internal static void RemoveAll()
    {
        foreach (var v in s_all) v.Removed = true;
        Changed();
    }

    internal static void Declare(VoiceDto d, string source, Action<string>? log)
    {
        if (string.IsNullOrWhiteSpace(d.Id))
        {
            log?.Invoke($"[LivingVoices] A voice in '{source}' has no id; skipped.");
            return;
        }
        string id = d.Id.Trim();
        if (id.Any(c => !char.IsLetterOrDigit(c)))
        {
            log?.Invoke($"[LivingVoices] Voice id '{id}' in '{source}' must be letters and digits only (it becomes part of pool keys); skipped.");
            return;
        }

        var def = new VoiceDef
        {
            Id = id,
            Key = id.ToLowerInvariant(),
            Label = string.IsNullOrWhiteSpace(d.Label) ? id : d.Label.Trim(),
            DefaultWeight = Math.Max(0, d.RollWeights?.GetValueOrDefault("default") ?? 0),
            RareOneIn = Math.Max(0, d.RareOneIn ?? 0),
            Silent = d.Silent ?? false,
            TauntMinBoldness = d.TauntMinBoldness ?? 25,
            WarmsToAllies = d.WarmsToAllies ?? true,
            DefiesSuperiorsWhenDisrespected = d.DefiesSuperiorsWhenDisrespected ?? false,
            KindToSlaves = d.KindToSlaves ?? false,
            HoldsBackWithStrangers = d.HoldsBackWithStrangers ?? false,
            StaysOpenWithColdFactions = d.StaysOpenWithColdFactions ?? false,
            DefiantAsSlave = d.DefiantAsSlave ?? false,
            SharpTerm = d.SharpTerm?.Trim() ?? "",
            PetName = d.PetName?.Trim() ?? "",
            PetNameRespected = d.PetNameRespected?.Trim() ?? "",
            PartnerTerm = d.PartnerTerm?.Trim() ?? "",
            UsesSiblingTerms = d.UsesSiblingTerms ?? false,
            UsesApprenticeTerms = d.UsesApprenticeTerms ?? false,
            UsesMentorTerms = d.UsesMentorTerms ?? false,
            UsesNames = d.UsesNames ?? false,
        };
        if (d.Centre is { Length: 4 } c)
        {
            def.Warmth = Math.Clamp(c[0], -100, 100);
            def.Boldness = Math.Clamp(c[1], -100, 100);
            def.Pride = Math.Clamp(c[2], -100, 100);
            def.Cadence = Math.Clamp(c[3], -100, 100);
        }
        else if (d.Centre is not null)
            log?.Invoke($"[LivingVoices] Voice '{id}' in '{source}': centre needs four numbers (warmth, boldness, pride, cadence); using 0.");

        var pw = new Dictionary<int, int>();
        if (d.RollWeights is not null)
            foreach (var (name, w) in d.RollWeights)
            {
                if (string.Equals(name, "default", StringComparison.OrdinalIgnoreCase)) continue;
                int p = StockPersonality.Parse(name);
                if (p == 0) log?.Invoke($"[LivingVoices] Voice '{id}' in '{source}': unknown personality '{name}' in rollWeights.");
                else pw[p] = Math.Max(0, w);
            }
        def.PersonalityWeights = pw;

        var cw = new Dictionary<CultureTag, int>();
        if (d.CultureWeights is not null)
            foreach (var (name, w) in d.CultureWeights)
            {
                if (Enum.TryParse<CultureTag>(name, ignoreCase: true, out var tag)) cw[tag] = Math.Max(0, w);
                else log?.Invoke($"[LivingVoices] Voice '{id}' in '{source}': unknown culture '{name}' in cultureWeights.");
            }
        def.CultureWeights = cw;

        var inter = new Dictionary<string, string>(StringComparer.Ordinal);
        if (d.Interjections is not null)
            foreach (var (from, to) in d.Interjections)
                if (!string.IsNullOrWhiteSpace(from) && !string.IsNullOrWhiteSpace(to))
                    inter[from.Trim()] = to.Trim();
        def.Interjections = inter;

        if (s_byId.TryGetValue(id, out var existing))
        {
            def.Index = existing.Index;
            s_all[existing.Index] = def;
            s_byId[id] = def;
        }
        else
        {
            if (s_all.Count >= MaxVoices)
            {
                log?.Invoke($"[LivingVoices] Voice '{id}' in '{source}' skipped: at most {MaxVoices} voices can be loaded.");
                return;
            }
            def.Index = (byte)s_all.Count;
            s_all.Add(def);
            s_byId[id] = def;
        }
        Changed();
    }
}

/// <summary>A voice as a pack declares it (see <see cref="VoiceDef"/> for what each field does).</summary>
internal sealed class VoiceDto
{
    public string? Id { get; set; }
    public string? Label { get; set; }
    public int[]? Centre { get; set; }
    public Dictionary<string, int>? RollWeights { get; set; }
    public Dictionary<string, int>? CultureWeights { get; set; }
    public int? RareOneIn { get; set; }
    public bool? Silent { get; set; }
    public int? TauntMinBoldness { get; set; }
    public bool? WarmsToAllies { get; set; }
    public bool? DefiesSuperiorsWhenDisrespected { get; set; }
    public bool? KindToSlaves { get; set; }
    public bool? HoldsBackWithStrangers { get; set; }
    public bool? StaysOpenWithColdFactions { get; set; }
    public bool? DefiantAsSlave { get; set; }
    public string? SharpTerm { get; set; }
    public string? PetName { get; set; }
    public string? PetNameRespected { get; set; }
    public string? PartnerTerm { get; set; }
    public bool? UsesSiblingTerms { get; set; }
    public bool? UsesApprenticeTerms { get; set; }
    public bool? UsesMentorTerms { get; set; }
    public bool? UsesNames { get; set; }
    public Dictionary<string, string>? Interjections { get; set; }
}
