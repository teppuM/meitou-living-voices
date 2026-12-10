using Meitou.Data.Characters;
using Meitou.Modding;
using Meitou.Simulation;
using Meitou.Simulation.Population;

namespace LivingVoices;

/// <summary>
/// Adds Living Voices personality and optional trait configuration rows to MeitouClient's character editor (new-game creation,
/// recruit customization, and plastic surgeons) via <see cref="ModContext.AddEditorRows"/> and <see cref="ModContext.AddLookRoll"/>.
/// Values are stored on the character's look record (<c>CHARACTER_APPEARANCE</c>) under <c>living_voices:*</c> keys.
/// </summary>
internal static class CharacterEditorHooks
{
    public const string KeyVoice = "voice";
    public const string KeyCulture = "culture";
    public const string KeyAxesMode = "axes";
    public const string KeyWarmth = "warmth";
    public const string KeyBoldness = "boldness";
    public const string KeyPride = "pride";
    public const string KeyCadence = "cadence";
    public const string KeyTraitsMode = "traits_mode";
    public const string KeyTrait1 = "trait_1";
    public const string KeyTrait2 = "trait_2";
    public const string KeyRank = "rank";

    static readonly string[] RankChoices = ["Auto", "Slave", "Recruit", "Member", "Officer", "Commander"];

    static readonly string[] VoiceChoices =
    [
        "Auto",
        "Stoic",
        "Dry Wit",
        "Prickly",
        "Warmhearted",
        "Guarded",
        "Rattled",
        "Blunt",
        "Brash",
        "Literally Silent",
    ];

    static readonly string[] CultureChoices =
    [
        "Auto",
        "Wasteland",
        "Shek",
        "Hive",
        "Skeleton",
        "Holy Nation",
        "Swamp",
        "United Cities",
    ];

    static readonly string[] ModeChoices = ["Auto", "Custom"];

    static readonly string[] EditorTraitIds = BuildEditorTraitIds();
    static readonly string[] EditorTraitChoices = BuildEditorTraitChoices();

    static string[] BuildEditorTraitIds()
    {
        var ids = new List<string>(TraitCatalog.BuiltIn.Count + 1) { "" };
        foreach (var t in TraitCatalog.BuiltIn)
            ids.Add(t.Id);
        return [.. ids];
    }

    static string[] BuildEditorTraitChoices()
    {
        var names = new List<string>(TraitCatalog.BuiltIn.Count + 1) { "Auto" };
        foreach (var t in TraitCatalog.BuiltIn)
            names.Add(t.Name);
        return [.. names];
    }

    static readonly LookRow RowVoice = LookRow.Choice(EditorTab.Face, KeyVoice, "Voice", VoiceChoices, 0);
    static readonly LookRow RowCulture = LookRow.Choice(EditorTab.Face, KeyCulture, "Speech Culture", CultureChoices, 0);
    static readonly LookRow RowAxesMode = LookRow.Choice(EditorTab.Face, KeyAxesMode, "Personality Axes", ModeChoices, 0);
    static readonly LookRow RowWarmth = LookRow.Slider(EditorTab.Face, KeyWarmth, "Warmth", -100, 100, 0);
    static readonly LookRow RowBoldness = LookRow.Slider(EditorTab.Face, KeyBoldness, "Boldness", -100, 100, 0);
    static readonly LookRow RowPride = LookRow.Slider(EditorTab.Face, KeyPride, "Pride", -100, 100, 0);
    static readonly LookRow RowCadence = LookRow.Slider(EditorTab.Face, KeyCadence, "Cadence", -100, 100, 0);
    static readonly LookRow RowTraitsMode = LookRow.Choice(EditorTab.Face, KeyTraitsMode, "Traits", ModeChoices, 0);
    static readonly LookRow RowTrait1 = LookRow.Choice(EditorTab.Face, KeyTrait1, "Trait 1", EditorTraitChoices, 0);
    static readonly LookRow RowTrait2 = LookRow.Choice(EditorTab.Face, KeyTrait2, "Trait 2", EditorTraitChoices, 0);
    static readonly LookRow RowRank = LookRow.Choice(EditorTab.Face, KeyRank, "Rank", RankChoices, 0);

    public static void Register(ModContext context)
    {
        context.AddEditorRows(EditorRows);
        context.AddLookRoll(RollEditorLook);
    }

    static IReadOnlyList<LookRow> EditorRows(LookRowContext context)
    {
        bool customAxes = ModLooks.Int(context.Look, LivingVoicesSystem.ModId, KeyAxesMode, 0) == 1;
        bool customTraits = ModLooks.Int(context.Look, LivingVoicesSystem.ModId, KeyTraitsMode, 0) == 1;

        var rows = new List<LookRow>(11) { RowVoice, RowCulture, RowRank, RowAxesMode };
        if (customAxes)
        {
            rows.Add(RowWarmth);
            rows.Add(RowBoldness);
            rows.Add(RowPride);
            rows.Add(RowCadence);
        }
        rows.Add(RowTraitsMode);
        if (customTraits)
        {
            rows.Add(RowTrait1);
            rows.Add(RowTrait2);
        }
        return rows;
    }

    static void RollEditorLook(LookRollContext context)
    {
        if (!context.InEditor) return;
        if (context.Tab is not null && context.Tab != EditorTab.Face) return;

        // Keep Literally Silent rare (~3%) when randomizing in the character editor.
        int rolledVoice = (context.Random.Next() % 35) == 0
            ? 9
            : 1 + (context.Random.Next() % 8);
        context.Set(KeyVoice, rolledVoice);
        context.Set(KeyCulture, 0);

        if (ModLooks.Int(context.Look, LivingVoicesSystem.ModId, KeyAxesMode, 0) == 1)
        {
            context.Set(KeyWarmth, (context.Random.Next() % 161) - 80);
            context.Set(KeyBoldness, (context.Random.Next() % 161) - 80);
            context.Set(KeyPride, (context.Random.Next() % 161) - 80);
            context.Set(KeyCadence, (context.Random.Next() % 161) - 80);
        }

        if (ModLooks.Int(context.Look, LivingVoicesSystem.ModId, KeyTraitsMode, 0) == 1 && EditorTraitIds.Length > 2)
        {
            int t1 = 1 + (context.Random.Next() % (EditorTraitIds.Length - 1));
            int t2 = 1 + (context.Random.Next() % (EditorTraitIds.Length - 1));
            var d1 = TraitCatalog.Find(EditorTraitIds[t1]);
            var d2 = TraitCatalog.Find(EditorTraitIds[t2]);
            if (d1 is not null && d2 is not null && TraitCatalog.Conflicts(d1, d2)) t2 = 0;
            context.Set(KeyTrait1, t1);
            context.Set(KeyTrait2, t2);
        }
    }

    /// <summary>
    /// Applies any explicit editor choices stored on <paramref name="cold"/>'s look record to <paramref name="profile"/>.
    /// Returns true if any field on <paramref name="profile"/> changed.
    /// </summary>
    public static bool ApplyOverrides(PersonalityProfile profile, CharacterCold cold)
    {
        var look = cold.Appearance?.Loadout?.Appearance.Record;
        if (look is null) return false;

        bool changed = false;

        int voiceIdx = ModLooks.Int(look, LivingVoicesSystem.ModId, KeyVoice, 0);
        if (voiceIdx is >= 1 and <= 9)
        {
            var desired = (VoiceArchetype)(voiceIdx - 1);
            if (profile.Voice != desired)
            {
                profile.Voice = desired;
                changed = true;
            }
        }

        int cultureIdx = ModLooks.Int(look, LivingVoicesSystem.ModId, KeyCulture, 0);
        if (cultureIdx is >= 1 and <= 7)
        {
            var desired = (CultureTag)(cultureIdx - 1);
            if (profile.Culture != desired)
            {
                profile.Culture = desired;
                changed = true;
            }
        }

        if (ModLooks.Int(look, LivingVoicesSystem.ModId, KeyAxesMode, 0) == 1)
        {
            int w = Math.Clamp(ModLooks.Int(look, LivingVoicesSystem.ModId, KeyWarmth, profile.Warmth), -100, 100);
            int b = Math.Clamp(ModLooks.Int(look, LivingVoicesSystem.ModId, KeyBoldness, profile.Boldness), -100, 100);
            int p = Math.Clamp(ModLooks.Int(look, LivingVoicesSystem.ModId, KeyPride, profile.Pride), -100, 100);
            int c = Math.Clamp(ModLooks.Int(look, LivingVoicesSystem.ModId, KeyCadence, profile.Cadence), -100, 100);
            if (profile.Warmth != w || profile.Boldness != b || profile.Pride != p || profile.Cadence != c)
            {
                profile.Warmth = w;
                profile.Boldness = b;
                profile.Pride = p;
                profile.Cadence = c;
                changed = true;
            }
        }

        if (ModLooks.Int(look, LivingVoicesSystem.ModId, KeyTraitsMode, 0) == 1)
        {
            int idx1 = ModLooks.Int(look, LivingVoicesSystem.ModId, KeyTrait1, 0);
            int idx2 = ModLooks.Int(look, LivingVoicesSystem.ModId, KeyTrait2, 0);
            var desiredIds = new List<string>(2);
            bool isRobot = cold.Race?.IsRobot ?? false;

            void TryAdd(int idx)
            {
                if (idx <= 0 || idx >= EditorTraitIds.Length) return;
                string id = EditorTraitIds[idx];
                var def = TraitCatalog.Find(id);
                if (def is null || (def.SkipRobots && isRobot)) return;
                for (int i = 0; i < desiredIds.Count; i++)
                {
                    var prev = TraitCatalog.Find(desiredIds[i]);
                    if (prev is not null && TraitCatalog.Conflicts(prev, def)) return;
                }
                desiredIds.Add(id);
            }

            TryAdd(idx1);
            TryAdd(idx2);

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

        int rankIdx = ModLooks.Int(look, LivingVoicesSystem.ModId, KeyRank, 0);
        if (rankIdx is >= 1 and <= 5)
        {
            var desiredRank = rankIdx switch
            {
                1 => RankTier.Slave,
                2 => RankTier.Recruit,
                3 => RankTier.Member,
                4 => RankTier.Officer,
                5 => RankTier.Commander,
                _ => RankTier.Auto,
            };
            if (profile.Rank != desiredRank)
            {
                profile.Rank = desiredRank;
                changed = true;
            }
        }

        return changed;
    }

    public static int RankToChoiceIndex(RankTier rank) => rank switch
    {
        RankTier.Slave => 1,
        RankTier.Recruit => 2,
        RankTier.Member => 3,
        RankTier.Officer => 4,
        RankTier.Commander => 5,
        _ => 0,
    };

    /// <summary>
    /// Writes <paramref name="rank"/> back into <paramref name="cold"/>'s look record so Plastic Surgeon and
    /// future editor checks stay in sync with inspector/console rank changes.
    /// </summary>
    public static void SyncRankToLook(CharacterCold cold, RankTier rank)
    {
        var look = cold.Appearance?.Loadout?.Appearance.Record;
        if (look is null) return;
        look.Ints[ModLooks.KeyOf(LivingVoicesSystem.ModId, KeyRank)] = RankToChoiceIndex(rank);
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
        hc.Add(ModLooks.Int(look, LivingVoicesSystem.ModId, KeyVoice, 0));
        hc.Add(ModLooks.Int(look, LivingVoicesSystem.ModId, KeyCulture, 0));
        hc.Add(ModLooks.Int(look, LivingVoicesSystem.ModId, KeyAxesMode, 0));
        hc.Add(ModLooks.Int(look, LivingVoicesSystem.ModId, KeyWarmth, 0));
        hc.Add(ModLooks.Int(look, LivingVoicesSystem.ModId, KeyBoldness, 0));
        hc.Add(ModLooks.Int(look, LivingVoicesSystem.ModId, KeyPride, 0));
        hc.Add(ModLooks.Int(look, LivingVoicesSystem.ModId, KeyCadence, 0));
        hc.Add(ModLooks.Int(look, LivingVoicesSystem.ModId, KeyTraitsMode, 0));
        hc.Add(ModLooks.Int(look, LivingVoicesSystem.ModId, KeyTrait1, 0));
        hc.Add(ModLooks.Int(look, LivingVoicesSystem.ModId, KeyTrait2, 0));
        hc.Add(ModLooks.Int(look, LivingVoicesSystem.ModId, KeyRank, 0));
        return hc.ToHashCode();
    }
}
