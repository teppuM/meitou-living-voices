using System.Text;
using Meitou.Simulation;

namespace LivingVoices;

/// <summary>
/// Compact packed grammar bits for one lexicon surface form (zero heap overhead).
/// </summary>
[Flags]
public enum PackedGrammarBits : byte
{
    None = 0,
    StartsWithVowelSound = 1 << 0,
    Plural = 1 << 1,
    ProperNoun = 1 << 2,
    MassNoun = 1 << 3,
}

/// <summary>
/// One pack-defined lexicon entry for a concept key (such as "coin", "rations", "oath", "drink").
/// Precomputes its 64-bit <see cref="RequiredMask"/> and <see cref="ForbiddenMask"/> at load time.
/// </summary>
public readonly record struct LexiconEntry(
    string Id,
    string SurfaceForm,
    PackedGrammarBits Grammar,
    int Specificity,
    ulong RequiredMask,
    ulong ForbiddenMask,
    DialogueCondition? When);

/// <summary>
/// One pack-defined dyadic moniker rule earned when a pair shares a formative event or deep regard.
/// </summary>
public readonly record struct MonikerDef(
    string Id,
    string Text,
    MemoryKind TriggerMemory,
    int MinWarmth,
    int MaxWarmth,
    int MinRespect,
    int MaxRespect,
    byte CultureMask,
    bool? TargetRobot);

/// <summary>
/// Pack-driven concept lexicon and earned dyadic moniker registry.
/// Uses 64-bit state bitmask pre-filtering and deterministic <see cref="PersonalityProfile.VoiceSeed"/> idiolect affinity
/// so two characters with the same voice naturally favor distinct favorite words.
/// </summary>
public static class LexiconLibrary
{
    static readonly Dictionary<string, List<LexiconEntry>> s_concepts = new(StringComparer.OrdinalIgnoreCase);
    static readonly Dictionary<string, Dictionary<string, List<LexiconEntry>>> s_characterLexicons = new(StringComparer.OrdinalIgnoreCase);
    static readonly List<MonikerDef> s_monikers = [];

    public static int ConceptCount => s_concepts.Count;
    public static int CharacterLexiconCount => s_characterLexicons.Count;
    public static int EntryCount
    {
        get
        {
            int n = 0;
            foreach (var list in s_concepts.Values) n += list.Count;
            return n;
        }
    }
    public static int MonikerCount => s_monikers.Count;
    public static IReadOnlyCollection<string> ConceptKeys => s_concepts.Keys;
    public static IReadOnlyList<MonikerDef> Monikers => s_monikers;

    public static void Clear()
    {
        s_concepts.Clear();
        s_characterLexicons.Clear();
        s_monikers.Clear();
    }

    public static void ClearLexicon()
    {
        s_concepts.Clear();
        s_characterLexicons.Clear();
    }
    public static void ClearMonikers() => s_monikers.Clear();

    public static void RemoveConcept(string key) => s_concepts.Remove(key);
    public static void RemoveCharacterLexicon(string charSetId) => s_characterLexicons.Remove(charSetId);

    public static void AddCharacterEntry(string charSetId, string conceptKey, LexiconEntry entry)
    {
        if (string.IsNullOrWhiteSpace(charSetId) || string.IsNullOrWhiteSpace(conceptKey) || string.IsNullOrWhiteSpace(entry.SurfaceForm)) return;
        if (!s_characterLexicons.TryGetValue(charSetId, out var byConcept))
        {
            byConcept = new Dictionary<string, List<LexiconEntry>>(StringComparer.OrdinalIgnoreCase);
            s_characterLexicons[charSetId] = byConcept;
        }
        if (!byConcept.TryGetValue(conceptKey, out var list))
        {
            list = [];
            byConcept[conceptKey] = list;
        }
        list.Add(entry);
    }

    public static void AddEntry(string conceptKey, LexiconEntry entry)
    {
        if (string.IsNullOrWhiteSpace(conceptKey) || string.IsNullOrWhiteSpace(entry.SurfaceForm)) return;
        if (!s_concepts.TryGetValue(conceptKey, out var list))
        {
            list = [];
            s_concepts[conceptKey] = list;
        }
        list.Add(entry);
    }

    public static void AddMoniker(MonikerDef def)
    {
        if (string.IsNullOrWhiteSpace(def.Id) || string.IsNullOrWhiteSpace(def.Text)) return;
        s_monikers.Add(def);
    }

    public static bool HasConcept(string key) => s_concepts.TryGetValue(key, out var list) && list.Count > 0;

    public static IReadOnlyList<LexiconEntry> GetEntries(string key) =>
        s_concepts.TryGetValue(key, out var list) ? list : Array.Empty<LexiconEntry>();

    /// <summary>
    /// Infers vowel-sound start when a pack omits an explicit flag (handles common English silent-h / u-sound words).
    /// </summary>
    public static bool InferStartsWithVowelSound(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        string s = text.TrimStart();
        if (s.StartsWith("hour", StringComparison.OrdinalIgnoreCase)
            || s.StartsWith("honest", StringComparison.OrdinalIgnoreCase)
            || s.StartsWith("honor", StringComparison.OrdinalIgnoreCase)
            || s.StartsWith("heir", StringComparison.OrdinalIgnoreCase))
            return true;
        if (s.StartsWith("uni", StringComparison.OrdinalIgnoreCase)
            || s.StartsWith("use", StringComparison.OrdinalIgnoreCase)
            || s.StartsWith("one", StringComparison.OrdinalIgnoreCase))
            return false;
        char c = char.ToLowerInvariant(s[0]);
        return c is 'a' or 'e' or 'i' or 'o' or 'u';
    }

    /// <summary>
    /// Resolves one concept key for a speaker using 64-bit bitmask filtering, specificity cascade, and permanent
    /// <see cref="PersonalityProfile.VoiceSeed"/> idiolect affinity (plus room-wide repetition control).
    /// </summary>
    public static LexiconEntry? Resolve(
        string conceptKey,
        ulong seed,
        ulong speakerId,
        int turnIndex,
        ulong stateMask,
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
        ExchangeBudget? budget = null)
    {
        // Character-specific lexicon overrides beat general concept pools when this character has entries for the key.
        if (s_characterLexicons.Count > 0
            && DialogueLibrary.FindCharacterSet(ctx.SpeakerRecordId, ctx.SpeakerName) is { } charSet
            && s_characterLexicons.TryGetValue(charSet.Id, out var charConcepts)
            && charConcepts.TryGetValue(conceptKey, out var charEntries)
            && charEntries.Count > 0)
        {
            var hit = ResolveFromList(charEntries, seed, speakerId, turnIndex, stateMask, speaker, mood, warmth, trust, respect, roomFormal, roomGuarded, topic, isReply, prevStance, ctx, budget);
            if (hit is not null) return hit;
        }

        if (!s_concepts.TryGetValue(conceptKey, out var entries) || entries.Count == 0)
            return null;

        return ResolveFromList(entries, seed, speakerId, turnIndex, stateMask, speaker, mood, warmth, trust, respect, roomFormal, roomGuarded, topic, isReply, prevStance, ctx, budget);
    }

    static LexiconEntry? ResolveFromList(
        List<LexiconEntry> entries,
        ulong seed,
        ulong speakerId,
        int turnIndex,
        ulong stateMask,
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
        ExchangeBudget? budget)
    {
        int bestSpec = -1;
        LexiconEntry best = default;
        long bestScore = long.MinValue;
        uint voiceSeed = speaker.VoiceSeed != 0 ? speaker.VoiceSeed : 1u;

        for (int i = 0; i < entries.Count; i++)
        {
            var e = entries[i];
            if (!StateMaskBits.Passes(stateMask, e.RequiredMask, e.ForbiddenMask)) continue;
            if (e.When is not null && !e.When.Matches(speaker, mood, warmth, trust, respect, roomFormal, roomGuarded, topic, isReply, prevStance, ctx))
                continue;

            if (e.Specificity < bestSpec) continue;

            // Permanent personal idiolect habit bias: voiceSeed + entry.Id gives each character a stable favorite word
            // within the same specificity tier, while turn variation and room budget prevent mechanical repetition.
            ulong habitHash = Rng.Hash(voiceSeed, Rng.StableHash(e.Id), RngPurpose.Dialogue, 0x4C455849UL);
            long habitBonus = (long)(habitHash % 1000UL); // strong personal preference
            ulong turnJitter = Rng.Hash(seed, speakerId ^ Rng.StableHash(e.Id), RngPurpose.Dialogue, (ulong)turnIndex) % 240UL;
            long score = habitBonus + (long)turnJitter;
            if (budget is not null && budget.HasUsedLexiconWord(e.SurfaceForm))
                score -= 600;

            if (e.Specificity > bestSpec || score > bestScore)
            {
                bestSpec = e.Specificity;
                bestScore = score;
                best = e;
            }
        }

        if (bestSpec < 0) return null;
        budget?.NoteLexiconWord(best.SurfaceForm);
        return best;
    }

    /// <summary>
    /// Expands <c>{lex:key}</c> and <c>{lex:a:key}</c> slots inside a winning rendered line.
    /// Zero allocation when a line contains no <c>{lex:</c> marker.
    /// </summary>
    public static string ExpandTokens(
        string text,
        ulong seed,
        ulong speakerId,
        int turnIndex,
        ulong stateMask,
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
        ExchangeBudget? budget = null)
    {
        if (!text.Contains("{lex:", StringComparison.Ordinal)) return text;

        var sb = new StringBuilder(text.Length + 16);
        int pos = 0;
        while (pos < text.Length)
        {
            int open = text.IndexOf("{lex:", pos, StringComparison.Ordinal);
            if (open < 0)
            {
                sb.Append(text, pos, text.Length - pos);
                break;
            }
            sb.Append(text, pos, open - pos);
            int close = text.IndexOf('}', open + 5);
            if (close < 0)
            {
                sb.Append(text, open, text.Length - open);
                break;
            }

            string spec = text.Substring(open + 5, close - (open + 5));
            bool withArticle = false;
            string key = spec;
            if (spec.StartsWith("a:", StringComparison.OrdinalIgnoreCase))
            {
                withArticle = true;
                key = spec[2..];
            }

            var resolved = Resolve(key, seed, speakerId, turnIndex, stateMask, speaker, mood, warmth, trust, respect, roomFormal, roomGuarded, topic, isReply, prevStance, ctx, budget);
            string word = resolved?.SurfaceForm ?? key;
            if (withArticle && resolved is { } entry)
            {
                if ((entry.Grammar & (PackedGrammarBits.Plural | PackedGrammarBits.MassNoun | PackedGrammarBits.ProperNoun)) == 0)
                {
                    string art = (entry.Grammar & PackedGrammarBits.StartsWithVowelSound) != 0 ? "an " : "a ";
                    word = art + word;
                }
            }

            // Sentence-initial capitalization when the slot opens the line or follows sentence punctuation.
            bool atSentenceStart = IsSentenceStart(sb);
            if (atSentenceStart && word.Length > 0 && char.IsLower(word[0]))
                word = char.ToUpperInvariant(word[0]) + word[1..];

            sb.Append(word);
            pos = close + 1;
        }
        return sb.ToString();
    }

    static bool IsSentenceStart(StringBuilder sb)
    {
        for (int i = sb.Length - 1; i >= 0; i--)
        {
            char c = sb[i];
            if (char.IsWhiteSpace(c) || c == '"' || c == '\'') continue;
            return c is '.' or '!' or '?';
        }
        return true;
    }

    /// <summary>
    /// Deterministically picks an earned dyadic moniker for an observer->target bond when a qualifying memory or deep regard hits.
    /// Returns empty string if no pack-defined moniker matches.
    /// </summary>
    public static string TryPickEarnedMoniker(
        ulong worldSeed,
        ulong observerId,
        ulong targetId,
        PersonalityProfile observer,
        BondRecord bond,
        MemoryKind triggerMemory,
        bool targetIsRobot)
    {
        if (!string.IsNullOrEmpty(bond.Moniker) || s_monikers.Count == 0) return "";
        // Monikers are rare earned highlights, not automatic day-one stamps: 15% chance per qualifying event once regard is deep.
        ulong chanceSalt = 0x4D4F4E4348414EUL ^ ((ulong)(uint)(bond.Warmth + 200) << 16) ^ ((ulong)(uint)(bond.Respect + 200) << 4) ^ (ulong)bond.Memories.Count;
        if (Rng.Hash(worldSeed, observerId ^ (targetId * 0x9E3779B97F4A7C15UL), RngPurpose.Dialogue, chanceSalt ^ (ulong)triggerMemory) % 100UL >= 15UL)
            return "";
        int w = bond.EffectiveWarmth;
        int r = bond.EffectiveRespect;
        byte cultBit = (byte)(1 << (int)observer.Culture);

        string bestText = "";
        ulong bestHash = ulong.MaxValue;
        for (int i = 0; i < s_monikers.Count; i++)
        {
            var m = s_monikers[i];
            if (m.TriggerMemory != MemoryKind.None && m.TriggerMemory != triggerMemory) continue;
            if (w < m.MinWarmth || w > m.MaxWarmth) continue;
            if (r < m.MinRespect || r > m.MaxRespect) continue;
            if (m.CultureMask != 0 && (m.CultureMask & cultBit) == 0) continue;
            if (m.TargetRobot.HasValue && m.TargetRobot.Value != targetIsRobot) continue;

            ulong h = Rng.Hash(worldSeed, observerId ^ targetId ^ Rng.StableHash(m.Id), RngPurpose.Dialogue, 0x4D4F4E494B4552UL);
            if (h < bestHash)
            {
                bestHash = h;
                bestText = m.Text;
            }
        }
        return bestText;
    }
}
