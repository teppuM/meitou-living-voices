using System.Globalization;
using Meitou.Modding;

namespace LivingVoices;

/// <summary>
/// The one way Living Voices shows an interface text in the player's language: its own catalogue
/// (<c>locale/&lt;code&gt;/LC_MESSAGES/living_voices.po</c>, read in <see cref="LivingVoicesMod"/>), then the game's; unchanged without one.
/// Texts stay English everywhere they are stored, saved, hashed or compared (trait ids, editor choice ids, the view's summaries); only what is
/// shown goes through here. Spoken dialogue lines go through <see cref="SpokenLanguage"/>.
/// </summary>
internal static class LvText
{
    internal static ModContext? Context;

    /// <summary><paramref name="english"/> in the player's language.</summary>
    public static string T(string english) => Context is { } c && english.Length > 0 ? c.Tr(english) : english;

    /// <summary><paramref name="english"/> in the player's language with <c>{1}</c>, <c>{2}</c>... filled from <paramref name="args"/>.</summary>
    public static string T(string english, params object?[] args) => Context is { } c ? c.Tr(english, args) : Fill(english, args);

    /// <summary><paramref name="singular"/> or <paramref name="plural"/> for <paramref name="n"/> by the language's plural rule, filled from <paramref name="args"/>.</summary>
    public static string P(string singular, string plural, long n, params object?[] args) =>
        Context is { } c ? c.Plural(singular, plural, n, args) : Fill(n == 1 ? singular : plural, args);

    /// <summary>
    /// A list the simulation joined with ", " from catalogued words (a character's values, their scars), each word shown in the player's
    /// language; a scar's " (weathered)" mark is translated with it.
    /// </summary>
    public static string List(string joined)
    {
        if (Context is null || joined.Length == 0) return joined;
        string[] parts = joined.Split(", ");
        for (int i = 0; i < parts.Length; i++)
        {
            const string weathered = " (weathered)";
            parts[i] = parts[i].EndsWith(weathered, StringComparison.Ordinal)
                ? T("{1} (weathered)", T(parts[i][..^weathered.Length]))
                : T(parts[i]);
        }
        return string.Join(", ", parts);
    }

    /// <summary>
    /// A bond's regard as the simulation writes it ("Warm (+42) | Trusting (+30) | Neutral (+0) [grace]"), each word in the player's
    /// language and the numbers as they are.
    /// </summary>
    public static string Regard(string text)
    {
        if (Context is null || text.Length == 0) return text;
        const string grace = " [grace]";
        bool hasGrace = text.EndsWith(grace, StringComparison.Ordinal);
        if (hasGrace) text = text[..^grace.Length];
        string[] parts = text.Split(" | ");
        for (int i = 0; i < parts.Length; i++)
        {
            int open = parts[i].IndexOf(" (", StringComparison.Ordinal);
            parts[i] = open < 0 ? T(parts[i]) : T(parts[i][..open]) + parts[i][open..];
        }
        return string.Join(" | ", parts) + (hasGrace ? " " + T("[grace]") : "");
    }

    /// <summary>A shared memory as the view carries it ("Label" or "Label (detail)"), the label in the player's language.</summary>
    public static string Memory(string text)
    {
        if (Context is null) return text;
        int open = text.IndexOf(" (", StringComparison.Ordinal);
        return open < 0 ? T(text) : T(text[..open]) + text[open..];
    }

    /// <summary>
    /// A kinship or relation label ("Father", "Late Father", "Late Husband", "Adoptive Sister") in the player's language,
    /// preferring dedicated gender-inflected catalogue entries when present and falling back to parameterized "Late {1}".
    /// </summary>
    public static string KinLabel(string label)
    {
        if (Context is null || label.Length == 0) return label;
        const string late = "Late ";
        if (label.StartsWith(late, StringComparison.Ordinal))
        {
            string direct = T(label);
            if (!string.Equals(direct, label, StringComparison.Ordinal)) return direct;
            return T("Late {1}", T(label[late.Length..]));
        }
        return T(label);
    }

    /// <summary>How many character widths <paramref name="text"/> takes: 2 for Chinese, Japanese and Korean characters, 1 for the rest.</summary>
    public static int Columns(string text)
    {
        int n = 0;
        foreach (char ch in text) n += Columns(ch);
        return n;
    }

    public static int Columns(char ch) => ch >= '⺀' ? 2 : 1;

    static string Fill(string text, object?[] args)
    {
        for (int i = 0; i < args.Length; i++)
            text = text.Replace("{" + (i + 1).ToString(CultureInfo.InvariantCulture) + "}", Convert.ToString(args[i], CultureInfo.InvariantCulture));
        return text;
    }
}
