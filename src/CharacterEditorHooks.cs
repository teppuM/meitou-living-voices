using Meitou.Data.Fcs;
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
    /// <summary>
    /// The picked voice's id and its list place when picked ("Smooth|11"), in the look record's strings: the Voice row stores a
    /// list place, and the list follows the loaded voice packs, so the id keeps the pick when packs are added or removed.
    /// </summary>
    public const string KeyVoiceId = "voice_id";
    public const string KeyCulture = "culture";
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

    static readonly string[] RankChoices = ["Auto", "Slave", "Recruit", "Member", "Officer", "Commander"];

    static string[] s_voiceChoices = [];
    static int s_voiceChoicesVersion = -1;

    /// <summary>"Auto", then every active voice in registry order; choice <c>i</c> is <c>VoiceRegistry.Active[i - 1]</c>.</summary>
    static string[] VoiceChoices()
    {
        if (s_voiceChoicesVersion != VoiceRegistry.Version)
        {
            var active = VoiceRegistry.Active;
            var names = new string[active.Count + 1];
            names[0] = "Auto";
            for (int i = 0; i < active.Count; i++) names[i + 1] = active[i].Label;
            s_voiceChoices = names;
            s_voiceChoicesVersion = VoiceRegistry.Version;
        }
        return s_voiceChoices;
    }

    static int ActivePlace(VoiceDef voice)
    {
        var active = VoiceRegistry.Active;
        for (int i = 0; i < active.Count; i++)
            if (ReferenceEquals(active[i], voice)) return i + 1;
        return 0;
    }

    /// <summary>
    /// The voice a look record picks, or null for Auto. The pinned id wins while the stored place is the one it was pinned at
    /// (the packs may have moved that voice since); a different place means a new pick.
    /// </summary>
    internal static VoiceDef? PickedVoice(FcsRecord look, out int place)
    {
        place = ModLooks.Int(look, LivingVoicesSystem.ModId, KeyVoice, 0);
        if (place <= 0) return null;
        if (look.Strings.TryGetValue(ModLooks.KeyOf(LivingVoicesSystem.ModId, KeyVoiceId), out string? pin)
            && pin.LastIndexOf('|') is int bar and > 0
            && int.TryParse(pin.AsSpan(bar + 1), out int pinnedPlace) && pinnedPlace == place
            && VoiceRegistry.TryFind(pin[..bar], out var pinned))
            return pinned;
        var active = VoiceRegistry.Active;
        return place <= active.Count ? active[place - 1] : null;
    }

    /// <summary>Keeps the Voice row's stored place and the pinned id in step with the current voice list.</summary>
    internal static void PinVoice(FcsRecord look)
    {
        string key = ModLooks.KeyOf(LivingVoicesSystem.ModId, KeyVoiceId);
        // Auto (RESET, or picked) drops the pin: a pin left behind would claim its old place in a later session whose
        // packs moved the list, snapping a fresh pick of that place back to the old voice.
        if (PickedVoice(look, out int place) is not { } voice)
        {
            look.Strings.Remove(key);
            return;
        }
        int now = ActivePlace(voice);
        if (now == 0) return;
        if (now != place) look.Ints[ModLooks.KeyOf(LivingVoicesSystem.ModId, KeyVoice)] = now;
        string pin = $"{voice.Id}|{now}";
        if (!look.Strings.TryGetValue(key, out string? old) || old != pin) look.Strings[key] = pin;
    }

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

    static readonly LookRow RowCulture = LookRow.Choice(EditorTab.Face, KeyCulture, "Speech Culture", CultureChoices, 0);
    static readonly LookRow RowAxesMode = LookRow.Choice(EditorTab.Face, KeyAxesMode, "Personality Axes", ModeChoices, 0);
    static readonly LookRow RowWarmth = LookRow.Slider(EditorTab.Face, KeyWarmth, "Warmth", -100, 100, 0);
    static readonly LookRow RowBoldness = LookRow.Slider(EditorTab.Face, KeyBoldness, "Boldness", -100, 100, 0);
    static readonly LookRow RowPride = LookRow.Slider(EditorTab.Face, KeyPride, "Pride", -100, 100, 0);
    static readonly LookRow RowCadence = LookRow.Slider(EditorTab.Face, KeyCadence, "Cadence", -100, 100, 0);
    static readonly LookRow RowTraitsMode = LookRow.Choice(EditorTab.Face, KeyTraitsMode, "Traits", ModeChoices, 0);
    static readonly string[] TraitKeys = [KeyTrait1, KeyTrait2, KeyTrait3];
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

        PinVoice(context.Look);
        var rowVoice = LookRow.Choice(EditorTab.Face, KeyVoice, "Voice", VoiceChoices(), 0);
        var rows = new List<LookRow>(12) { rowVoice, RowCulture, RowRank, RowAxesMode };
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
        return rows;
    }

    /// <summary>
    /// The three trait pickers. Every picker keeps the full list in the same order (a pick is stored as its index), but a choice
    /// that clashes with another picker's trait, or that a Skeleton cannot have, says so in the list; a picker whose own trait
    /// will not be applied (it clashes with an earlier picker's, or the character is a Skeleton) says so in its caption.
    /// </summary>
    internal static IEnumerable<LookRow> TraitRows(LookRowContext context)
    {
        bool robot = context.Race.GetBool("is robot");
        var picked = new LivingTrait?[TraitKeys.Length];
        for (int r = 0; r < TraitKeys.Length; r++)
        {
            int idx = ModLooks.Int(context.Look, LivingVoicesSystem.ModId, TraitKeys[r], 0);
            picked[r] = idx > 0 && idx < EditorTraitIds.Length ? TraitCatalog.Find(EditorTraitIds[idx]) : null;
        }

        for (int r = 0; r < TraitKeys.Length; r++)
        {
            var choices = new string[EditorTraitChoices.Length];
            choices[0] = "None";
            for (int c = 1; c < EditorTraitIds.Length; c++)
            {
                var def = TraitCatalog.Find(EditorTraitIds[c]);
                string note = "";
                if (def is not null && robot && def.SkipRobots) note = " (not for Skeletons)";
                else if (def is not null)
                    for (int o = 0; o < picked.Length && note.Length == 0; o++)
                        if (o != r && picked[o] is { } other && (other.Id == def.Id || TraitCatalog.Conflicts(other, def)))
                            note = other.Id == def.Id ? " (already picked)" : $" (clashes with {other.Name})";
                choices[c] = EditorTraitChoices[c] + note;
            }

            string caption = $"Trait {r + 1}";
            if (picked[r] is { } mine)
            {
                if (robot && mine.SkipRobots) caption += " (not applied)";
                else
                    for (int o = 0; o < r; o++)
                        if (picked[o] is { } earlier && !(robot && earlier.SkipRobots) && (earlier.Id == mine.Id || TraitCatalog.Conflicts(earlier, mine)))
                        {
                            caption += " (not applied)";
                            break;
                        }
            }
            yield return LookRow.Choice(EditorTab.Face, TraitKeys[r], caption, choices, 0);
        }
    }

    static void RollEditorLook(LookRollContext context)
    {
        if (!context.InEditor) return;
        if (context.Tab is not null && context.Tab != EditorTab.Face) return;

        // Rare voices keep their odds (Literally Silent, one in 35); otherwise any other voice, evenly.
        var active = VoiceRegistry.Active;
        int rolledVoice = 0;
        foreach (var v in active)
            if (v.RareOneIn > 0 && context.Random.Next() % v.RareOneIn == 0)
            {
                rolledVoice = ActivePlace(v);
                break;
            }
        if (rolledVoice == 0)
        {
            int common = 0;
            foreach (var v in active) if (v.RareOneIn <= 0) common++;
            int pick = common > 0 ? context.Random.Next() % common : -1;
            for (int i = 0; i < active.Count && rolledVoice == 0; i++)
                if (active[i].RareOneIn <= 0 && pick-- == 0) rolledVoice = i + 1;
        }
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
            // One to three traits as the game rolls them (a quarter one, half two, a quarter three), none clashing.
            int bucket = context.Random.Next() % 4;
            int want = bucket == 0 ? 1 : bucket == 3 ? 3 : 2;
            var chosen = new List<LivingTrait>(3);
            for (int r = 0; r < TraitKeys.Length; r++)
            {
                int pick = 0;
                for (int attempt = 0; r < want && attempt < 16 && pick == 0; attempt++)
                {
                    int c = 1 + (context.Random.Next() % (EditorTraitIds.Length - 1));
                    var def = TraitCatalog.Find(EditorTraitIds[c]);
                    if (def is null || chosen.Exists(d => d.Id == def.Id || TraitCatalog.Conflicts(d, def))) continue;
                    chosen.Add(def);
                    pick = c;
                }
                context.Set(TraitKeys[r], pick);
            }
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

        if (PickedVoice(look, out _) is { } picked)
        {
            var desired = (VoiceArchetype)picked.Index;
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
                // Growth reads its bands again from the axes the player set, so the edit itself never counts as growth.
                profile.Growth.Bands = 0;
                changed = true;
            }
        }

        if (ModLooks.Int(look, LivingVoicesSystem.ModId, KeyTraitsMode, 0) == 1)
        {
            var desiredIds = new List<string>(TraitKeys.Length);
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
                    if (desiredIds[i] == id || (prev is not null && TraitCatalog.Conflicts(prev, def))) return;
                }
                desiredIds.Add(id);
            }

            foreach (string key in TraitKeys)
                TryAdd(ModLooks.Int(look, LivingVoicesSystem.ModId, key, 0));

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
        hc.Add(ModLooks.Int(look, LivingVoicesSystem.ModId, KeyTrait3, 0));
        hc.Add(ModLooks.Int(look, LivingVoicesSystem.ModId, KeyRank, 0));
        return hc.ToHashCode();
    }
}
