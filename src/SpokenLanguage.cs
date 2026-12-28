using System.Text;
using System.Text.Json;

namespace LivingVoices;

/// <summary>
/// The one way a spoken line is shown in another language. A pack folder's sibling <c>translations/&lt;code&gt;/&lt;pack file&gt;</c> gives each line's
/// text by its id (<see cref="DialogueLineDef.Shown"/>); this class holds what the texts need to be filled in: crime and fallback words
/// (<c>words.json</c>), the forms of town names (<c>towns.json</c>) and faction names (<c>factions.json</c>), and the address terms
/// (<c>terms.json</c>). Which line is spoken never depends on the language: the choice rests on ids, conditions and the English text's placeholders.
/// Empty in English, where nothing here runs.
/// </summary>
public static class SpokenLanguage
{
    static readonly Dictionary<string, string> s_crimes = new(StringComparer.OrdinalIgnoreCase);
    static readonly Dictionary<string, string> s_fallbacks = new(StringComparer.OrdinalIgnoreCase);
    static readonly Dictionary<string, string> s_terms = new(StringComparer.Ordinal);
    static readonly Dictionary<string, Dictionary<string, string>> s_towns = new(StringComparer.Ordinal);
    static readonly Dictionary<string, Dictionary<string, string>> s_factions = new(StringComparer.Ordinal);
    static Dictionary<string, string> s_otherTown = [];

    /// <summary>The game's language code (<c>ru_RU</c>), set before the packs load; empty when lines stay English.</summary>
    public static string Code { get; private set; } = "";

    /// <summary>How many loaded lines have a text in <see cref="Code"/>.</summary>
    public static int LineCount { get; internal set; }

    static bool IsChinese => Code.StartsWith("zh", StringComparison.Ordinal);

    /// <summary>Chooses the language and forgets what an earlier one loaded.</summary>
    public static void Use(string? code)
    {
        Code = string.IsNullOrWhiteSpace(code) || code.StartsWith("en", StringComparison.OrdinalIgnoreCase) ? "" : code.Trim().Replace('-', '_');
        s_crimes.Clear();
        s_fallbacks.Clear();
        s_terms.Clear();
        s_towns.Clear();
        s_factions.Clear();
        s_otherTown = [];
        LineCount = 0;
    }

    /// <summary>The translations of the packs in <paramref name="packFolder"/> for the chosen language, or null when it has none.</summary>
    internal static string? FolderFor(string packFolder)
    {
        if (Code.Length == 0 || Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(Path.GetFullPath(packFolder))) is not { } parent) return null;
        string folder = Path.Combine(parent, "translations", Code);
        return Directory.Exists(folder) ? folder : null;
    }

    /// <summary>Reads the word tables of a translation folder; a file that is missing or cannot be read leaves its table as it was.</summary>
    internal static void LoadTables(string folder, Action<string>? log)
    {
        if (Read(folder, "words.json", log) is { } words)
        {
            Merge(words, "crimes", s_crimes);
            Merge(words, "fallbacks", s_fallbacks);
        }
        if (Read(folder, "terms.json", log) is { } terms) Merge(terms, null, s_terms);
        if (Read(folder, "towns.json", log) is { } towns)
        {
            if (towns.TryGetProperty("other", out var other)) s_otherTown = Texts(other);
            if (towns.TryGetProperty("towns", out var named) && named.ValueKind == JsonValueKind.Object)
                foreach (var town in named.EnumerateObject()) s_towns[town.Name] = Texts(town.Value);
        }
        if (Read(folder, "factions.json", log) is { ValueKind: JsonValueKind.Object } factions)
            foreach (var faction in factions.EnumerateObject()) s_factions[faction.Name] = Texts(faction.Value);
    }

    /// <summary>A pack's translated lines by id; empty when the pack has none, or its file cannot be read.</summary>
    internal static Dictionary<string, string> LoadLines(string folder, string packFile, HashSet<string> properStarts, Action<string>? log)
    {
        if (Read(folder, packFile, log) is not { } root) return [];
        if (root.TryGetProperty("properStarts", out var starts) && starts.ValueKind == JsonValueKind.Array)
            foreach (var word in starts.EnumerateArray())
                if (word.GetString() is { Length: > 0 } w) properStarts.Add(w.Trim());
        return root.TryGetProperty("lines", out var lines) ? Texts(lines) : [];
    }

    /// <summary>Keeps the shown form of a word the simulation stores in English (an earned moniker).</summary>
    internal static void AddTerm(string english, string shown) => s_terms[english] = shown;

    /// <summary>The text of a line the code itself holds, or null without a translation.</summary>
    internal static string? Translated(string english) => s_terms.GetValueOrDefault(english);

    /// <summary>
    /// An address term or moniker as it is shown, fitted to the sex of the person it is said to; the English itself without a translation. Saves,
    /// hashes and the once-per-exchange rule always keep the English.
    /// </summary>
    public static string Term(string english, bool listenerFemale) =>
        english.Length > 0 && s_terms.TryGetValue(english, out string? shown) ? BySex(shown, new DialogueContext(ListenerIsFemale: listenerFemale)) : english;

    /// <summary>
    /// Fills a translated line's placeholders: <c>{me:his|her}</c> and <c>{you:his|her}</c> by the speaker's and the listener's sex, <c>{subject:his|her}</c> and
    /// <c>{dead:his|her}</c> by that of the person spoken of, <c>{town:in}</c> and
    /// the other town forms, <c>{enemy}</c> and <c>{hunter}</c> (both factions) with their article or case (joined to a "de", "a" or "à" before it), the crime words, and the names or this language's words for them.
    /// </summary>
    internal static string Fill(string text, string speaker, string subject, string listener, string hunter, string huntKind, string rival, in DialogueContext ctx, bool dropVocative = false)
    {
        string s = BySex(text, ctx);
        if (!s.Contains('{')) return s;
        if (dropVocative || listener.Length == 0) s = DropListenerAddress(s);
        var sb = new StringBuilder(s.Length + 24);
        int pos = 0;
        while (pos < s.Length)
        {
            int open = s.IndexOf('{', pos);
            int close = open < 0 ? -1 : s.IndexOf('}', open);
            if (close < 0) break;
            sb.Append(s, pos, open - pos);
            string token = s[(open + 1)..close], form = "";
            if (token.IndexOf(':') is > 0 and int colon) (token, form) = (token[..colon], token[(colon + 1)..]);
            string value = token switch
            {
                "town" => Town(ctx.TownName, form),
                "enemy" => Enemy(ctx.EnemyName, form),
                "dead" => ctx.DeadName,
                "crime" => s_crimes.GetValueOrDefault(ctx.Crime.ToString()) ?? ctx.CrimeWord,
                "speaker" => Named(speaker, "speaker"),
                "subject" => Named(subject, "subject"),
                "listener" => Named(listener, "listener"),
                "hunter" => hunter.Length > 0 ? Enemy(hunter, form) : Named("", "hunter"),
                "hunt_kind" => Named(huntKind, "hunt_kind"),
                "rival" => Named(rival, "rival"),
                _ => s[open..(close + 1)],
            };
            if (form.Length == 0 && token is "enemy" or "hunter") value = Contract(sb, value);
            sb.Append(value.Length > 0 && OpensSentence(sb) ? char.ToUpperInvariant(value[0]) + value[1..] : value);
            pos = close + 1;
        }
        return sb.Append(s, pos, s.Length - pos).ToString();
    }

    static string Named(string name, string kind) => name.Length > 0 ? name : s_fallbacks.GetValueOrDefault(kind) ?? "";

    /// <summary>A town's name in one of its forms (<c>in</c>, <c>to</c>, <c>from</c> bring their preposition; the rest are cases), or as it stands.</summary>
    static string Town(string name, string form)
    {
        if (form.Length == 0 || name.Length == 0) return name;
        if (s_towns.TryGetValue(name, out var forms) && forms.TryGetValue(form, out string? known)) return known;
        if (!s_otherTown.TryGetValue(form, out string? other)) return name;
        // French: "de" loses its vowel before another ("d'Admag").
        if (Code.StartsWith("fr", StringComparison.Ordinal) && other.StartsWith("de {name}", StringComparison.Ordinal) && OpensOnVowel(name))
            other = "d'" + other[3..];
        return other.Replace("{name}", name, StringComparison.Ordinal);
    }

    static bool OpensOnVowel(string name) =>
        name.Normalize(NormalizationForm.FormD)[0] is 'A' or 'E' or 'I' or 'O' or 'U' or 'a' or 'e' or 'i' or 'o' or 'u';

    /// <summary>A faction's name the way a sentence uses it: with its article in French and Spanish, in the asked case in Russian.</summary>
    static string Enemy(string name, string form) =>
        s_factions.TryGetValue(name, out var forms) && forms.TryGetValue(form.Length == 0 ? "name" : form, out string? known) && known.Length > 0 ? known : name;

    /// <summary>
    /// Joins a faction's article to the "de", "a" or "à" written right before it, the way Spanish and French do ("de" and "el Imperio" make
    /// "del Imperio"; "à" and "les Cannibales" make "aux Cannibales"). The preposition already in <paramref name="before"/> is rewritten and the
    /// name comes back without its article; anything else comes back as it was. This is what lets a line say whose something is.
    /// </summary>
    static string Contract(StringBuilder before, string value)
    {
        bool spanish = Code.StartsWith("es", StringComparison.Ordinal);
        if (!spanish && !Code.StartsWith("fr", StringComparison.Ordinal)) return value;
        string article = spanish
            ? value.StartsWith("el ", StringComparison.Ordinal) ? "el" : ""
            : value.StartsWith("les ", StringComparison.Ordinal) ? "les" : value.StartsWith("le ", StringComparison.Ordinal) ? "le" : "";
        if (article.Length == 0) return value;
        foreach (string preposition in spanish ? s_spanishJoins : s_frenchJoins)
        {
            int at = before.Length - preposition.Length - 1;
            if (at < 0 || before[^1] != ' ' || (at > 0 && char.IsLetter(before[at - 1]))) continue;
            bool same = true;
            for (int i = 0; i < preposition.Length && same; i++) same = char.ToLowerInvariant(before[at + i]) == preposition[i];
            if (!same) continue;
            string joined = (preposition, article) switch
            {
                ("de", "el") => "del",
                ("a", "el") => "al",
                ("de", "le") => "du",
                ("de", "les") => "des",
                ("à", "le") => "au",
                _ => "aux",
            };
            bool capital = char.IsUpper(before[at]);
            before.Length = at;
            before.Append(capital ? char.ToUpperInvariant(joined[0]) + joined[1..] : joined).Append(' ');
            return value[(article.Length + 1)..];
        }
        return value;
    }

    static readonly string[] s_spanishJoins = ["de", "a"];
    static readonly string[] s_frenchJoins = ["de", "à"];

    /// <summary>Resolves the words written in two forms, <c>{me:his|her}</c>, <c>{you:}</c>, <c>{subject:}</c> and <c>{dead:}</c>.</summary>
    static string BySex(string text, in DialogueContext ctx)
    {
        if (!text.Contains('|')) return text;
        var sb = new StringBuilder(text.Length);
        int pos = 0;
        while (pos < text.Length)
        {
            int open = text.IndexOf('{', pos);
            int close = open < 0 ? -1 : text.IndexOf('}', open);
            if (close < 0) break;
            sb.Append(text, pos, open - pos);
            string inside = text[(open + 1)..close];
            int bar = inside.IndexOf('|');
            int colon = inside.IndexOf(':');
            bool? female = bar < 0 || colon < 0 || colon > bar ? null : inside[..colon] switch
            {
                "me" => ctx.SpeakerIsFemale,
                "you" => ctx.ListenerIsFemale,
                "subject" => ctx.SubjectIsFemale,
                "dead" => ctx.DeadIsFemale,
                _ => null,
            };
            if (female is { } her)
                sb.Append(her ? inside[(bar + 1)..] : inside[(colon + 1)..bar]);
            else
                sb.Append(text, open, close + 1 - open);
            pos = close + 1;
        }
        return sb.Append(text, pos, text.Length - pos).ToString();
    }

    internal static bool StartsWithVocativeListener(string s)
    {
        int i = 0;
        while (i < s.Length && s[i] is '¡' or '¿' or '«' or '"' or ' ') i++;
        if (!s.AsSpan(i).StartsWith("{listener}", StringComparison.Ordinal)) return false;
        int after = i + "{listener}".Length;
        return after < s.Length && (s.AsSpan(after).StartsWith(", ", StringComparison.Ordinal) || s[after] == '，');
    }

    /// <summary>With nobody to name (or when vocative addressing is suppressed), a line loses the vocative name in either kind of comma.</summary>
    internal static string DropListenerAddress(string s)
    {
        const string token = "{listener}";
        if (!s.Contains(token, StringComparison.Ordinal)) return s;
        s = s.Replace(", " + token, "", StringComparison.Ordinal).Replace("，" + token, "", StringComparison.Ordinal);

        // Strip leading "{listener}, " or "{listener}，", looking past Spanish inverted marks or opening quotes/guillemets.
        int lead = 0;
        while (lead < s.Length && s[lead] is '¡' or '¿' or '«' or '"') lead++;
        if (s.AsSpan(lead).StartsWith(token + ", ", StringComparison.Ordinal))
        {
            int restAt = lead + token.Length + 2;
            s = restAt < s.Length ? s[..lead] + char.ToUpperInvariant(s[restAt]) + s[(restAt + 1)..] : s[..lead];
        }
        else if (s.AsSpan(lead).StartsWith(token + "，", StringComparison.Ordinal))
        {
            s = s[..lead] + s[(lead + token.Length + 1)..];
        }

        // Strip sentence-initial "{listener}, " or "{listener}，" after sentence punctuation (including Spanish ¡ / ¿ and quotes, skipping "... ").
        foreach (string boundary in (ReadOnlySpan<string>)[". ", "! ", "? ", "。", "！", "？"])
        {
            int searchFrom = 0;
            while (searchFrom < s.Length)
            {
                int at = s.IndexOf(boundary, searchFrom, StringComparison.Ordinal);
                if (at < 0) break;
                bool afterEllipsis = boundary == ". " && at >= 1 && s[at - 1] == '.';
                int open = at + boundary.Length;
                int wrap = open;
                while (wrap < s.Length && s[wrap] is '¡' or '¿' or '«' or '"') wrap++;
                int sepLen = s.AsSpan(wrap).StartsWith(token + ", ", StringComparison.Ordinal) ? 2
                    : s.AsSpan(wrap).StartsWith(token + "，", StringComparison.Ordinal) ? 1
                    : 0;
                if (sepLen > 0)
                {
                    int restAt = wrap + token.Length + sepLen;
                    s = restAt < s.Length
                        ? s[..wrap] + (afterEllipsis ? s[restAt] : char.ToUpperInvariant(s[restAt])) + s[(restAt + 1)..]
                        : s[..wrap];
                    searchFrom = wrap;
                }
                else
                {
                    searchFrom = open;
                }
            }
        }
        return s;
    }

    static bool OpensSentence(StringBuilder before)
    {
        int i = before.Length - 1;
        while (i >= 0 && (char.IsWhiteSpace(before[i]) || before[i] is '¡' or '¿' or '«' or '"')) i--;
        return i < 0 || before[i] is '!' or '?' || (before[i] == '.' && !(i >= 1 && before[i - 1] == '.'));
    }

    /// <summary>True when the text opens on a name that keeps its capital behind an address term.</summary>
    internal static bool OpensOnName(string shown, string speaker, string subject, string listener, string hunter, string rival) =>
        (listener.Length > 0 && shown.StartsWith("{listener}", StringComparison.Ordinal))
        || (speaker.Length > 0 && shown.StartsWith("{speaker}", StringComparison.Ordinal))
        || (subject.Length > 0 && shown.StartsWith("{subject}", StringComparison.Ordinal))
        || (hunter.Length > 0 && shown.StartsWith("{hunter}", StringComparison.Ordinal))
        || (rival.Length > 0 && shown.StartsWith("{rival}", StringComparison.Ordinal))
        || shown.StartsWith("{dead}", StringComparison.Ordinal)
        || shown.StartsWith("{town}", StringComparison.Ordinal);

    /// <summary>
    /// Puts an address term onto a filled line: in front of a warning ("Fool, ..."), else before the closing mark. A line that ends any other way, or
    /// already names the person, stays as it is.
    /// </summary>
    internal static string AttachAddress(string line, string address, bool inFront, bool keepFirstCapital)
    {
        if (address.Length == 0 || line.Length < (IsChinese ? 3 : 6) || line.Contains(address, StringComparison.OrdinalIgnoreCase)) return line;
        string comma = IsChinese ? "，" : ", ";
        // In front only of a line that opens on a word: one that opens on "...", a sound in asterisks or a bracket takes the term at its end.
        if (inFront && OpensOnWord(line))
            return char.ToUpperInvariant(address[0]) + address[1..] + comma + (keepFirstCapital ? line : LowerFirst(line));
        if (line[^1] is not ('.' or '!' or '。' or '！') || line.EndsWith("..", StringComparison.Ordinal)) return line;
        string body = line[..^1].TrimEnd(); // French writes a space before "!"
        return body.Length == 0 ? line : body + comma + address + line[body.Length..];
    }

    static bool OpensOnWord(string line)
    {
        int at = 0;
        while (at < line.Length && (char.IsWhiteSpace(line[at]) || line[at] is '¡' or '¿' or '«' or '"')) at++;
        return at < line.Length && char.IsLetter(line[at]);
    }

    static string LowerFirst(string line)
    {
        int at = 0;
        while (at < line.Length && !char.IsLetter(line[at])) at++;
        if (at == line.Length) return line;
        int end = at;
        while (end < line.Length && (char.IsLetter(line[end]) || line[end] == '-')) end++;
        // A shouted word ("LARGO") keeps all its capitals, and so does a proper noun.
        bool shouted = end - at > 1 && char.IsUpper(line[at + 1]);
        return shouted || DialogueLibrary.ProperStarts.Contains(line[at..end]) ? line : line[..at] + char.ToLowerInvariant(line[at]) + line[(at + 1)..];
    }

    /// <summary>
    /// Tidies a finished line: single spaces, a capital on its first letter, and a non-breaking space where French writes one before a mark, so the
    /// mark never starts a row of its own in the bubble.
    /// </summary>
    internal static string Clean(string text)
    {
        var sb = new StringBuilder(text.Length);
        string trimmed = text.Trim();
        for (int i = 0; i < trimmed.Length; i++)
        {
            char ch = trimmed[i];
            if (!char.IsWhiteSpace(ch)) sb.Append(ch);
            else if (i + 1 < trimmed.Length && trimmed[i + 1] is '!' or '?' or ':' or ';' or '»') sb.Append('\u00A0');
            else if (sb.Length > 0 && sb[^1] != ' ' && sb[^1] != '\u00A0') sb.Append(sb[^1] == '«' ? '\u00A0' : ' ');
        }
        int first = 0;
        while (first < sb.Length && sb[first] is '¡' or '¿' or '«' or '"' or '\u00A0') first++;
        if (first < sb.Length) sb[first] = char.ToUpperInvariant(sb[first]);
        return sb.Length > 0 ? sb.ToString() : "...";
    }

    static JsonElement? Read(string folder, string file, Action<string>? log)
    {
        string path = Path.Combine(folder, file);
        if (!File.Exists(path)) return null;
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(path), new JsonDocumentOptions { AllowTrailingCommas = true, CommentHandling = JsonCommentHandling.Skip });
            if (doc.RootElement.ValueKind == JsonValueKind.Object) return doc.RootElement.Clone();
            log?.Invoke($"[LivingVoices] Translation file '{path}' is not a JSON object; skipped.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            log?.Invoke($"[LivingVoices] Could not read translation file '{path}': {ex.Message}");
        }
        return null;
    }

    static void Merge(JsonElement root, string? section, Dictionary<string, string> into)
    {
        if (section is not null && !root.TryGetProperty(section, out root)) return;
        foreach (var (key, text) in Texts(root)) into[key] = text;
    }

    static Dictionary<string, string> Texts(JsonElement table)
    {
        var texts = new Dictionary<string, string>(StringComparer.Ordinal);
        if (table.ValueKind != JsonValueKind.Object) return texts;
        foreach (var entry in table.EnumerateObject())
            if (entry.Value.ValueKind == JsonValueKind.String && entry.Value.GetString()!.Trim() is { Length: > 0 } text)
                texts[entry.Name] = text;
        return texts;
    }
}
