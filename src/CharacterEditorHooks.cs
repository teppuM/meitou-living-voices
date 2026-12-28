using Meitou.Data.Fcs;
using Meitou.Data.Characters;
using Meitou.Modding;
using Meitou.Simulation;
using Meitou.Simulation.Population;

namespace LivingVoices;

/// <summary>
/// Adds Living Voices personality and optional trait configuration rows to MeitouClient's character editor (new-game creation,
/// recruit customization, and plastic surgeons) via <see cref="ModContext.AddEditorRows"/> and <see cref="ModContext.AddLookRoll"/>.
/// Uses MeitouClient 0.28.0+ id-stored picks (<see cref="LookRow.Pick"/>), switches (<see cref="LookRow.Toggle"/>),
/// section headers (<see cref="LookRow.Header"/>), and <see cref="LookRowScope.Character"/> so picks survive Reset,
/// race/gender switches, and body imports.
/// </summary>
internal static class CharacterEditorHooks
{
    public const string KeyBasePersonality = "base_personality";
    public const string KeyVoice = "voice";
    public const string KeyVoiceId = "voice_id"; // Legacy pre-0.8.0 pin key; read-only fallback for old saves.
    public const string KeyCulture = "culture";
    public const string KeyRegister = "register";
    public const string KeyStress = "stress";
    public const string KeyAxesMode = "axes";
    public const string KeyWarmth = "warmth";
    public const string KeyBoldness = "boldness";
    public const string KeyPride = "pride";
    public const string KeyCadence = "cadence";
    public const string KeyTraitsMode = "traits_mode";
    public const string KeyTrait1 = "trait_1";
    public const string KeyTrait2 = "trait_2";
    public const string KeyTrait3 = "trait_3";
    public const string KeyRank = "rank";

    public const string AutoId = "auto";
    public const string NoneId = "none";

    static readonly LookChoice[] BasePersonalityChoices =
    [
        new(AutoId, "Auto") { Description = "Roll Kenshi's base personality naturally from the character or faction." },
        new("Honorable", "Honorable") { Description = "Principled and duty-minded; favors Stoic and Warmhearted voices." },
        new("Traitorous", "Traitorous") { Description = "Self-serving and opportunistic; favors Guarded, Smooth, and Dry Wit voices." },
        new("Smart", "Smart") { Description = "Analytical and observant; favors Dry Wit, Guarded, and Smooth voices." },
        new("Dumb", "Dumb") { Description = "Simple and straightforward; favors Blunt, Warmhearted, and Brash voices." },
        new("Brave", "Brave") { Description = "Fearless in a fight; favors Brash and Stoic voices." },
        new("Fearful", "Fearful") { Description = "Cautious and jumpy; favors Rattled, Guarded, and Fatalist voices." },
        new("Kind", "Warm / Kind") { Description = "Compassionate and open; favors Warmhearted, Earnest, and Dry Wit voices." },
        new("Cruel", "Cold / Cruel") { Description = "Harsh and unsympathetic; favors Prickly, Blunt, and Brash voices." },
        new("Normal", "Normal") { Description = "Everyday wasteland temperament; favors Dry Wit, Warmhearted, and Stoic voices." },
        new("Maniacal", "Maniacal") { Description = "Unhinged and unpredictable; favors Brash, Eccentric, and Prickly voices." },
    ];

    static readonly LookChoice[] CultureChoices =
    [
        new(AutoId, "Auto") { Description = "Detect speech culture automatically from race and faction." },
        new("Neutral", "Wasteland") { Description = "General wasteland sayings with no regional accent." },
        new("Shek", "Shek") { Description = "Shek warrior idioms and honour-focused phrasing." },
        new("Hive", "Hive") { Description = "Hiver speech patterns and hive-born idioms." },
        new("Skeleton", "Skeleton") { Description = "Long-lived Skeleton perspective and old-world sayings." },
        new("HolyNation", "Holy Nation") { Description = "Okranite phrasing and Holy Nation expressions." },
        new("Swamp", "Swamp") { Description = "Swamper slang and gang-town expressions." },
        new("UnitedCities", "United Cities") { Description = "Empire and Traders Guild expressions." },
    ];

    static readonly LookChoice[] RegisterChoices =
    [
        new(AutoId, "Auto") { Description = "Roll vocabulary register naturally from culture, voice, and traits." },
        new("Plain", "Plain") { Description = "Everyday wasteland vocabulary." },
        new("Street", "Street") { Description = "Rough, clipped drifter and gutter slang." },
        new("Formal", "Formal") { Description = "Measured, educated, noble or official phrasing." },
        new("Mercenary", "Mercenary") { Description = "Hardened soldier and caravan-guard jargon." },
        new("OldWorld", "Old-World") { Description = "Archaic, solemn, ancient phrasing." },
    ];

    static readonly LookChoice[] StressChoices =
    [
        new(AutoId, "Auto") { Description = "Roll stress-coping style naturally from personality and traits." },
        new("Aggressive", "Aggressive") { Description = "Snaps and escalates under wounds, hunger, or crisis." },
        new("Withdrawn", "Withdrawn") { Description = "Clams up and falls into pointed silence under pressure." },
        new("Appeasing", "Appeasing") { Description = "Hedges, smooths tensions, and tries to de-escalate." },
        new("Deflective", "Deflective") { Description = "Uses dry gallows humor and understatement to dodge pressure." },
    ];

    static readonly LookChoice[] RankChoices =
    [
        new(AutoId, "Auto") { Description = "Infer rank from squad leadership, unique status, or Fiefdom roles." },
        new("Slave", "Slave") { Description = "Subordinate slave rank." },
        new("Recruit", "Recruit") { Description = "Junior member." },
        new("Member", "Member") { Description = "Full squad member." },
        new("Officer", "Officer") { Description = "Squad officer." },
        new("Commander", "Commander") { Description = "Senior field commander." },
        new("Leader", "Leader") { Description = "Sovereign leader: no subordinate commands, lectures, or chides them; co-leaders speak as equals." },
    ];

    static readonly string[] EditorTraitIds = BuildEditorTraitIds();
    static readonly string[] TraitKeys = [KeyTrait1, KeyTrait2, KeyTrait3];

    static LookChoice[] s_voicePicks = [];
    static int s_voicePicksVersion = -1;

    static string[] BuildEditorTraitIds()
    {
        var ids = new List<string>(TraitCatalog.BuiltIn.Count + 1) { "" };
        foreach (var t in TraitCatalog.BuiltIn)
            ids.Add(t.Id);
        return [.. ids];
    }

    static LookChoice[] VoicePicks()
    {
        if (s_voicePicksVersion != VoiceRegistry.Version)
        {
            var active = VoiceRegistry.Active;
            var picks = new LookChoice[active.Count + 1];
            picks[0] = new LookChoice(AutoId, "Auto") { Description = "Roll a voice naturally from base personality and culture." };
            for (int i = 0; i < active.Count; i++)
            {
                var v = active[i];
                string desc = v.Silent
                    ? "Never speaks Living Voices dialogue lines."
                    : LvText.T("Axis centre: Warmth {1}, Boldness {2}, Pride {3}, Cadence {4}.",
                        v.Warmth.ToString("+0;-0;0"), v.Boldness.ToString("+0;-0;0"), v.Pride.ToString("+0;-0;0"), v.Cadence.ToString("+0;-0;0"));
                picks[i + 1] = new LookChoice(v.Id, v.Label) { Description = desc };
            }
            s_voicePicks = picks;
            s_voicePicksVersion = VoiceRegistry.Version;
        }
        return s_voicePicks;
    }

    static readonly LookRow RowHeader = LookRow.Header(EditorTab.Face, "Living Voices");
    static readonly LookRow RowBasePersonality = LookRow.Pick(EditorTab.Face, KeyBasePersonality, "Base Personality", BasePersonalityChoices, AutoId) with { Scope = LookRowScope.Character };
    static readonly LookRow RowCulture = LookRow.Pick(EditorTab.Face, KeyCulture, "Speech Culture", CultureChoices, AutoId) with { Scope = LookRowScope.Character };
    static readonly LookRow RowRegister = LookRow.Pick(EditorTab.Face, KeyRegister, "Vocabulary", RegisterChoices, AutoId) with { Scope = LookRowScope.Character };
    static readonly LookRow RowStress = LookRow.Pick(EditorTab.Face, KeyStress, "Stress Style", StressChoices, AutoId) with { Scope = LookRowScope.Character };
    static readonly LookRow RowRank = LookRow.Pick(EditorTab.Face, KeyRank, "Rank", RankChoices, AutoId) with { Scope = LookRowScope.Character };
    static readonly LookRow RowAxesMode = LookRow.Toggle(EditorTab.Face, KeyAxesMode, "Custom Personality Axes", false) with { Scope = LookRowScope.Character };
    static readonly LookRow RowWarmth = LookRow.Slider(EditorTab.Face, KeyWarmth, "Warmth", -100, 100, 0) with { Scope = LookRowScope.Character };
    static readonly LookRow RowBoldness = LookRow.Slider(EditorTab.Face, KeyBoldness, "Boldness", -100, 100, 0) with { Scope = LookRowScope.Character };
    static readonly LookRow RowPride = LookRow.Slider(EditorTab.Face, KeyPride, "Pride", -100, 100, 0) with { Scope = LookRowScope.Character };
    static readonly LookRow RowCadence = LookRow.Slider(EditorTab.Face, KeyCadence, "Cadence", -100, 100, 0) with { Scope = LookRowScope.Character };
    static readonly LookRow RowTraitsMode = LookRow.Toggle(EditorTab.Face, KeyTraitsMode, "Custom Traits", false) with { Scope = LookRowScope.Character };

    public static void Register(ModContext context)
    {
        context.AddEditorRows(EditorRows);
        context.AddLookRoll(RollEditorLook);
    }

    internal static IReadOnlyList<LookRow> EditorRows(LookRowContext context)
    {
        bool customAxes = ModLooks.Int(context.Look, LivingVoicesSystem.ModId, KeyAxesMode, 0) == 1;
        bool customTraits = ModLooks.Int(context.Look, LivingVoicesSystem.ModId, KeyTraitsMode, 0) == 1;

        var rowVoice = LookRow.Pick(EditorTab.Face, KeyVoice, "Voice", VoicePicks(), AutoId) with { Scope = LookRowScope.Character };
        var rows = new List<LookRow>(14) { RowHeader, RowBasePersonality, rowVoice, RowCulture, RowRegister, RowStress, RowRank, RowAxesMode };
        if (customAxes)
        {
            rows.Add(RowWarmth);
            rows.Add(RowBoldness);
            rows.Add(RowPride);
            rows.Add(RowCadence);
        }
        rows.Add(RowTraitsMode);
        if (customTraits)
            rows.AddRange(TraitRows(context));
        for (int i = 0; i < rows.Count; i++)
            rows[i] = Shown(rows[i]);
        return rows;
    }

    /// <summary>
    /// <paramref name="row"/> as the editor shows it: its caption and each choice's caption, description and reason it is unavailable in the
    /// player's language. Keys and choice ids stay English, so a look saved in one language reads the same in another.
    /// </summary>
    static LookRow Shown(LookRow row)
    {
        if (LvText.Context is null) return row;
        var shown = row with { Caption = LvText.T(row.Caption) };
        if (row.Picks is { Count: > 0 } picks)
        {
            var choices = new LookChoice[picks.Count];
            for (int i = 0; i < picks.Count; i++)
                choices[i] = picks[i] with
                {
                    Caption = LvText.T(picks[i].Caption),
                    Description = picks[i].Description is { } d ? LvText.T(d) : null,
                    Unavailable = picks[i].Unavailable is { } u ? LvText.T(u) : null,
                };
            shown = shown with { Picks = choices };
        }
        return shown;
    }

    /// <summary>
    /// The three trait pickers using id-stored <see cref="LookRow.Pick"/> choices with <see cref="LookChoice.Unavailable"/>
    /// reasons so clashing or Skeleton-barred traits are automatically greyed out, skipped, and refused by the editor.
    /// </summary>
    internal static IEnumerable<LookRow> TraitRows(LookRowContext context)
    {
        bool robot = context.Race.GetBool("is robot");
        var picked = new LivingTrait?[TraitKeys.Length];
        for (int r = 0; r < TraitKeys.Length; r++)
            picked[r] = ReadTraitPick(context.Look, TraitKeys[r]);

        var builtIn = TraitCatalog.BuiltIn;
        for (int r = 0; r < TraitKeys.Length; r++)
        {
            var choices = new LookChoice[builtIn.Count + 1];
            choices[0] = new LookChoice(NoneId, "None") { Description = "Leave this trait slot empty." };
            for (int c = 0; c < builtIn.Count; c++)
            {
                var def = builtIn[c];
                string? unavailable = null;
                if (robot && def.SkipRobots)
                {
                    unavailable = "Not available for Skeletons";
                }
                else
                {
                    for (int o = 0; o < picked.Length && unavailable is null; o++)
                    {
                        if (o != r && picked[o] is { } other)
                        {
                            if (other.Id == def.Id) unavailable = "Already picked in another slot";
                            else if (TraitCatalog.Conflicts(other, def)) unavailable = LvText.T("Clashes with {1}", LvText.T(other.Name));
                        }
                    }
                }
                choices[c + 1] = new LookChoice(def.Id, def.Name)
                {
                    Unavailable = unavailable,
                    Description = def.Summary,
                };
            }

            yield return LookRow.Pick(EditorTab.Face, TraitKeys[r], LvText.T("Trait {1}", r + 1), choices, NoneId) with { Scope = LookRowScope.Character };
        }
    }

    static bool IsDefaultId(string? id) =>
        string.IsNullOrWhiteSpace(id)
        || id.Equals(AutoId, StringComparison.OrdinalIgnoreCase)
        || id.Equals(NoneId, StringComparison.OrdinalIgnoreCase);

    static LivingTrait? ReadTraitPick(FcsRecord look, string key)
    {
        string? id = ModLooks.Id(look, LivingVoicesSystem.ModId, key);
        if (!IsDefaultId(id))
            return TraitCatalog.Find(id!);
        // Legacy pre-0.8.0 int index fallback.
        int idx = ModLooks.Int(look, LivingVoicesSystem.ModId, key, 0);
        return idx > 0 && idx < EditorTraitIds.Length ? TraitCatalog.Find(EditorTraitIds[idx]) : null;
    }

    internal static VoiceDef? PickedVoice(FcsRecord look)
    {
        string? id = ModLooks.Id(look, LivingVoicesSystem.ModId, KeyVoice);
        if (!IsDefaultId(id) && VoiceRegistry.TryFind(id!, out var byId))
            return byId;

        // Legacy pre-0.8.0 int place + voice_id pin fallback.
        int place = ModLooks.Int(look, LivingVoicesSystem.ModId, KeyVoice, 0);
        if (place <= 0) return null;
        if (look.Strings.TryGetValue(ModLooks.KeyOf(LivingVoicesSystem.ModId, KeyVoiceId), out string? pin)
            && pin.LastIndexOf('|') is int bar and > 0
            && int.TryParse(pin.AsSpan(bar + 1), out int pinnedPlace) && pinnedPlace == place
            && VoiceRegistry.TryFind(pin[..bar], out var pinned))
            return pinned;
        var active = VoiceRegistry.Active;
        return place <= active.Count ? active[place - 1] : null;
    }

    /// <summary>
    /// Returns the Kenshi stock personality tag explicitly chosen in the editor (creation or plastic surgeon), or 0 for Auto.
    /// </summary>
    internal static int PickedBasePersonality(CharacterCold cold)
    {
        var look = cold.Appearance?.Loadout?.Appearance.Record;
        if (look is null) return 0;
        string? id = ModLooks.Id(look, LivingVoicesSystem.ModId, KeyBasePersonality);
        if (IsDefaultId(id)) return 0;
        return StockPersonality.Parse(id!);
    }

    /// <summary>
    /// When Base Personality is left on Auto alongside explicit Custom Personality Axes, returns a compatible stock
    /// personality if the random Kenshi roll strongly contradicts the chosen Warmth axis (for example, Honorable or Kind
    /// on a character explicitly customized to Warmth -100). Returns 0 when no override is needed.
    /// </summary>
    internal static int InferCompatibleBasePersonality(CharacterCold cold, int rolledBase)
    {
        var look = cold.Appearance?.Loadout?.Appearance.Record;
        if (look is null || ModLooks.Int(look, LivingVoicesSystem.ModId, KeyAxesMode, 0) != 1) return 0;
        int w = ModLooks.Int(look, LivingVoicesSystem.ModId, KeyWarmth, 0);
        if (w <= -35 && rolledBase is StockPersonality.Honorable or StockPersonality.Kind or StockPersonality.Normal)
            return w <= -60 ? StockPersonality.Cruel : StockPersonality.Traitorous;
        if (w >= 40 && rolledBase is StockPersonality.Cruel or StockPersonality.Traitorous or StockPersonality.Maniacal)
            return StockPersonality.Kind;
        return 0;
    }

    /// <summary>
    /// Clears manual Living Voices editor overrides (voice, culture, axes, traits) on <paramref name="cold"/>'s look record
    /// when the player chooses to patch that character to an updated canonical preset or silent race rule.
    /// </summary>
    internal static void ClearPresetOverrides(CharacterCold cold, bool keepRank = false)
    {
        var look = cold.Appearance?.Loadout?.Appearance.Record;
        if (look is null) return;
        string[] strKeys = [KeyVoice, KeyVoiceId, KeyCulture, KeyRegister, KeyStress, KeyTrait1, KeyTrait2, KeyTrait3];
        string[] intKeys = [KeyVoice, KeyCulture, KeyRegister, KeyStress, KeyAxesMode, KeyWarmth, KeyBoldness, KeyPride, KeyCadence, KeyTraitsMode, KeyTrait1, KeyTrait2, KeyTrait3];
        foreach (string k in strKeys)
            look.Strings.Remove(ModLooks.KeyOf(LivingVoicesSystem.ModId, k));
        foreach (string k in intKeys)
            look.Ints.Remove(ModLooks.KeyOf(LivingVoicesSystem.ModId, k));
        if (!keepRank)
        {
            look.Strings.Remove(ModLooks.KeyOf(LivingVoicesSystem.ModId, KeyRank));
            look.Ints.Remove(ModLooks.KeyOf(LivingVoicesSystem.ModId, KeyRank));
        }
    }

    static CultureTag? PickedCulture(FcsRecord look)
    {
        string? id = ModLooks.Id(look, LivingVoicesSystem.ModId, KeyCulture);
        if (!IsDefaultId(id) && Enum.TryParse<CultureTag>(id, ignoreCase: true, out var byId))
            return byId;
        int idx = ModLooks.Int(look, LivingVoicesSystem.ModId, KeyCulture, 0);
        return idx is >= 1 and <= 7 ? (CultureTag)(idx - 1) : null;
    }

    static RankTier? PickedRank(FcsRecord look)
    {
        string? id = ModLooks.Id(look, LivingVoicesSystem.ModId, KeyRank);
        if (!IsDefaultId(id) && Enum.TryParse<RankTier>(id, ignoreCase: true, out var byId) && byId != RankTier.Auto)
            return byId;
        int idx = ModLooks.Int(look, LivingVoicesSystem.ModId, KeyRank, 0);
        return idx switch
        {
            1 => RankTier.Slave,
            2 => RankTier.Recruit,
            3 => RankTier.Member,
            4 => RankTier.Officer,
            5 => RankTier.Commander,
            6 => RankTier.Leader,
            _ => null,
        };
    }

    static void RollEditorLook(LookRollContext context)
    {
        if (!context.InEditor) return;
        if (context.Tab is not null && context.Tab != EditorTab.Face) return;

        // Rare voices keep their odds (Literally Silent, one in 35); otherwise any other voice, evenly.
        var active = VoiceRegistry.Active;
        string rolledVoiceId = "";
        foreach (var v in active)
            if (v.RareOneIn > 0 && context.Random.Next() % v.RareOneIn == 0)
            {
                rolledVoiceId = v.Id;
                break;
            }
        if (rolledVoiceId.Length == 0)
        {
            int common = 0;
            foreach (var v in active) if (v.RareOneIn <= 0) common++;
            int pick = common > 0 ? context.Random.Next() % common : -1;
            for (int i = 0; i < active.Count && rolledVoiceId.Length == 0; i++)
                if (active[i].RareOneIn <= 0 && pick-- == 0) rolledVoiceId = active[i].Id;
        }
        context.SetId(KeyVoice, rolledVoiceId.Length > 0 ? rolledVoiceId : AutoId);
        context.SetId(KeyCulture, AutoId);

        if (ModLooks.Int(context.Look, LivingVoicesSystem.ModId, KeyAxesMode, 0) == 1)
        {
            context.Set(KeyWarmth, (context.Random.Next() % 161) - 80);
            context.Set(KeyBoldness, (context.Random.Next() % 161) - 80);
            context.Set(KeyPride, (context.Random.Next() % 161) - 80);
            context.Set(KeyCadence, (context.Random.Next() % 161) - 80);
        }

        if (ModLooks.Int(context.Look, LivingVoicesSystem.ModId, KeyTraitsMode, 0) == 1 && TraitCatalog.BuiltIn.Count > 1)
        {
            bool robot = context.Race.GetBool("is robot");
            int bucket = context.Random.Next() % 4;
            int want = bucket == 0 ? 1 : bucket == 3 ? 3 : 2;
            var chosen = new List<LivingTrait>(3);
            var builtIn = TraitCatalog.BuiltIn;
            for (int r = 0; r < TraitKeys.Length; r++)
            {
                string pickId = "";
                for (int attempt = 0; r < want && attempt < 24 && pickId.Length == 0; attempt++)
                {
                    var def = builtIn[context.Random.Next() % builtIn.Count];
                    if ((robot && def.SkipRobots) || chosen.Exists(d => d.Id == def.Id || TraitCatalog.Conflicts(d, def))) continue;
                    chosen.Add(def);
                    pickId = def.Id;
                }
                context.SetId(TraitKeys[r], pickId.Length > 0 ? pickId : NoneId);
            }
        }
    }

    /// <summary>
    /// Applies any explicit editor choices stored on <paramref name="cold"/>'s look record to <paramref name="profile"/>
    /// (and to <paramref name="cold"/>'s base Kenshi personality when picked at creation).
    /// Returns true if any field changed.
    /// </summary>
    public static bool ApplyOverrides(PersonalityProfile profile, CharacterCold cold)
    {
        var look = cold.Appearance?.Loadout?.Appearance.Record;
        if (look is null) return false;

        bool changed = false;

        int pickedBase = PickedBasePersonality(cold);
        if (pickedBase > 0 && profile.BasePersonality != pickedBase)
        {
            profile.BasePersonality = pickedBase;
            changed = true;
        }

        if (PickedVoice(look) is { } picked)
        {
            var desired = (VoiceArchetype)picked.Index;
            if (profile.Voice != desired)
            {
                profile.Voice = desired;
                changed = true;
            }
        }

        if (PickedCulture(look) is { } desiredCulture && profile.Culture != desiredCulture)
        {
            profile.Culture = desiredCulture;
            changed = true;
        }

        string? regId = ModLooks.Id(look, LivingVoicesSystem.ModId, KeyRegister);
        if (!IsDefaultId(regId) && IndividualityRoll.TryParseRegister(regId!, out var desiredReg) && profile.Register != desiredReg)
        {
            profile.Register = desiredReg;
            changed = true;
        }

        string? stressId = ModLooks.Id(look, LivingVoicesSystem.ModId, KeyStress);
        if (!IsDefaultId(stressId) && IndividualityRoll.TryParseStressArchetype(stressId!, out var desiredStress) && profile.StressStyle != desiredStress)
        {
            profile.StressStyle = desiredStress;
            changed = true;
        }

        if (ModLooks.Int(look, LivingVoicesSystem.ModId, KeyAxesMode, 0) == 1)
        {
            // Untouched sliders in the editor display 0 (their default value), so missing keys resolve to 0 rather than the prior roll.
            int w = Math.Clamp(ModLooks.Int(look, LivingVoicesSystem.ModId, KeyWarmth, 0), -100, 100);
            int b = Math.Clamp(ModLooks.Int(look, LivingVoicesSystem.ModId, KeyBoldness, 0), -100, 100);
            int p = Math.Clamp(ModLooks.Int(look, LivingVoicesSystem.ModId, KeyPride, 0), -100, 100);
            int c = Math.Clamp(ModLooks.Int(look, LivingVoicesSystem.ModId, KeyCadence, 0), -100, 100);
            if (profile.Warmth != w || profile.Boldness != b || profile.Pride != p || profile.Cadence != c)
            {
                profile.Warmth = w;
                profile.Boldness = b;
                profile.Pride = p;
                profile.Cadence = c;
                profile.Growth.Bands = 0;
                changed = true;
            }
        }

        if (ModLooks.Int(look, LivingVoicesSystem.ModId, KeyTraitsMode, 0) == 1)
        {
            var desiredIds = new List<string>(TraitKeys.Length);
            bool isRobot = cold.Race?.IsRobot ?? false;

            void TryAdd(LivingTrait? def)
            {
                if (def is null || (def.SkipRobots && isRobot)) return;
                for (int i = 0; i < desiredIds.Count; i++)
                {
                    var prev = TraitCatalog.Find(desiredIds[i]);
                    if (desiredIds[i] == def.Id || (prev is not null && TraitCatalog.Conflicts(prev, def))) return;
                }
                desiredIds.Add(def.Id);
            }

            foreach (string key in TraitKeys)
                TryAdd(ReadTraitPick(look, key));

            if (desiredIds.Count > 0)
            {
                bool same = profile.Traits.Count == desiredIds.Count;
                for (int i = 0; same && i < desiredIds.Count; i++)
                    same = string.Equals(profile.Traits[i].Id, desiredIds[i], StringComparison.Ordinal) && profile.Traits[i].Known;
                if (!same)
                {
                    profile.Traits.Clear();
                    foreach (string id in desiredIds)
                        profile.Traits.Add(new TraitEntry { Id = id, Known = true, Progress = TraitCatalog.DefaultRevealThreshold });
                    changed = true;
                }
            }
        }

        if (PickedRank(look) is { } desiredRank && profile.Rank != desiredRank)
        {
            profile.Rank = desiredRank;
            changed = true;
        }

        return changed;
    }

    /// <summary>
    /// Writes <paramref name="rank"/> back into <paramref name="cold"/>'s look record so Plastic Surgeon and
    /// future editor checks stay in sync with inspector/console rank changes.
    /// </summary>
    public static void SyncRankToLook(CharacterCold cold, RankTier rank)
    {
        var look = cold.Appearance?.Loadout?.Appearance.Record;
        if (look is null) return;
        string key = ModLooks.KeyOf(LivingVoicesSystem.ModId, KeyRank);
        if (rank == RankTier.Auto) look.Strings.Remove(key);
        else look.Strings[key] = rank.ToString();
    }

    /// <summary>
    /// Computes a deterministic hash of all Living Voices keys on <paramref name="cold"/>'s look record so
    /// <see cref="ApplyOverrides"/> only re-runs when the player actually edits the character in a Plastic Surgeon.
    /// </summary>
    public static int ComputeLookHash(CharacterCold cold)
    {
        var look = cold.Appearance?.Loadout?.Appearance.Record;
        if (look is null) return 0;
        var hc = new HashCode();
        hc.Add(ModLooks.Id(look, LivingVoicesSystem.ModId, KeyBasePersonality) ?? "");
        hc.Add(ModLooks.Id(look, LivingVoicesSystem.ModId, KeyVoice) ?? "");
        hc.Add(ModLooks.Int(look, LivingVoicesSystem.ModId, KeyVoice, 0));
        hc.Add(ModLooks.Id(look, LivingVoicesSystem.ModId, KeyCulture) ?? "");
        hc.Add(ModLooks.Int(look, LivingVoicesSystem.ModId, KeyCulture, 0));
        hc.Add(ModLooks.Id(look, LivingVoicesSystem.ModId, KeyRegister) ?? "");
        hc.Add(ModLooks.Id(look, LivingVoicesSystem.ModId, KeyStress) ?? "");
        hc.Add(ModLooks.Int(look, LivingVoicesSystem.ModId, KeyAxesMode, 0));
        hc.Add(ModLooks.Int(look, LivingVoicesSystem.ModId, KeyWarmth, 0));
        hc.Add(ModLooks.Int(look, LivingVoicesSystem.ModId, KeyBoldness, 0));
        hc.Add(ModLooks.Int(look, LivingVoicesSystem.ModId, KeyPride, 0));
        hc.Add(ModLooks.Int(look, LivingVoicesSystem.ModId, KeyCadence, 0));
        hc.Add(ModLooks.Int(look, LivingVoicesSystem.ModId, KeyTraitsMode, 0));
        hc.Add(ModLooks.Id(look, LivingVoicesSystem.ModId, KeyTrait1) ?? "");
        hc.Add(ModLooks.Id(look, LivingVoicesSystem.ModId, KeyTrait2) ?? "");
        hc.Add(ModLooks.Id(look, LivingVoicesSystem.ModId, KeyTrait3) ?? "");
        hc.Add(ModLooks.Int(look, LivingVoicesSystem.ModId, KeyTrait1, 0));
        hc.Add(ModLooks.Int(look, LivingVoicesSystem.ModId, KeyTrait2, 0));
        hc.Add(ModLooks.Int(look, LivingVoicesSystem.ModId, KeyTrait3, 0));
        hc.Add(ModLooks.Id(look, LivingVoicesSystem.ModId, KeyRank) ?? "");
        hc.Add(ModLooks.Int(look, LivingVoicesSystem.ModId, KeyRank, 0));
        return hc.ToHashCode();
    }
}
