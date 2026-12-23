using Meitou.Modding;
using Meitou.Simulation;

namespace LivingVoices;

/// <summary>
/// Player-configurable pacing and feature toggles shown in MeitouClient's Mod Settings menu.
/// </summary>
public sealed class LivingVoicesSettings
{
    [Setting("Ambient chatter enabled", Hint = "Allow squadmates to start idle tavern and wilderness conversations on their own.")]
    public bool AmbientChatterEnabled { get; set; } = true;

    [Setting("Ambient chatter interval (sec)", Hint = "Average game seconds between organic ambient conversations; each gap is random, from half to one and a half times this (higher = quieter travel; at 3x speed, 120s is about 40 real seconds).", Min = 30, Max = 600, Step = 15)]
    public int AmbientCooldownSeconds { get; set; } = 120;

    [Setting("Combat barks enabled", Hint = "Allow mid-combat enemy taunts and ally-down callouts.")]
    public bool CombatBarksEnabled { get; set; } = true;

    [Setting("Combat bark cooldown (sec)", Hint = "Minimum game seconds between mid-combat barks across the squad.", Min = 5, Max = 60, Step = 5)]
    public int CombatBarkCooldownSeconds { get; set; } = 10;

    [Setting("Personality growth", Hint = "Let lived events slowly move a squadmate's personality: fights survived make them bolder, beatings humble them, losing friends hardens them, kindness thaws them.")]
    public bool PersonalityGrowth { get; set; } = true;
}

/// <summary>
/// Entry point for Living Voices (deterministic Personality, Regard, Shared Memories, and Dynamic Dialogue).
/// </summary>
public sealed class LivingVoicesMod : IMod
{
    public void Initialize(ModContext context)
    {
        // Russian, French, Spanish and Simplified Chinese interface texts; the spoken lines have their own (SpokenLanguage).
        context.AddTranslations("living_voices");
        LvText.Context = context;
        var settings = new LivingVoicesSettings();
        context.AddSettings(settings);
        LivingVoicesSystem.Settings = settings;
        LivingVoicesSystem.Context = context;
        LivingVoicesSystem.RollPurpose = context.RngPurpose;
        SpokenLanguage.Use(Meitou.Localisation.Loc.Language.Code);
        // Dialogue first: its packs declare the voices that presets name.
        DialogueLibrary.LoadFolder(Path.Combine(context.Folder, "dialogue"), context.Log);
        CharacterPresets.LoadFolder(Path.Combine(context.Folder, "presets"), context.Log);
        context.AddSystem(LivingVoicesSystem.ModId, LivingVoicesSystem.Create, SystemAnchor.End);
        context.AddUi(new LivingVoicesUi());
        NetPlay.Load(context);
        context.AddFrame(frame =>
        {
            LivingVoicesUi.UiScale = frame.UiScale;
            // A joined player's game runs no mod systems: the server's view arrives with each snapshot. Nothing here may stop
            // the frame callback (the interface would stop updating), so a fault is logged once and the frame goes on.
            try
            {
                WorldSnapshot? snapshot = null;
                try { snapshot = frame.Snapshot; } catch (NullReferenceException) { } // no game yet (title screen)
                NetPlay.PickUp(snapshot);
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            {
                if (!s_pickUpFaulted) context.Log($"[LivingVoices] Could not take the server's view: {e.GetType().Name}: {e.Message}");
                s_pickUpFaulted = true;
            }
        });
        CharacterEditorHooks.Register(context);
        RegisterConsoleCommands(context);
        if (context.HasDependency("fiefdom"))
            FiefdomBridge.TryAttach(context);
        string fiefdomNote = FiefdomBridge.IsAttached ? "Fiefdom bridge active" : "standalone (Fiefdom not loaded)";
        context.Log($"[LivingVoices] Initialized (v0.9.8, save format 9; {VoiceRegistry.Active.Count} voices, 38 traits, {CharacterPresets.Count} unique preset keys, {DialogueLibrary.TotalLineCount} dialogue lines across {DialogueLibrary.PackCount} packs{(SpokenLanguage.LineCount > 0 ? $" ({SpokenLanguage.LineCount} in {SpokenLanguage.Code})" : "")}, {LexiconLibrary.ConceptCount} lexicon concepts / {LexiconLibrary.EntryCount} entries, {LexiconLibrary.MonikerCount} monikers, {fiefdomNote}).");
    }

    // The frame callback's pick-up of the server's view faulted once (logged once).
    static bool s_pickUpFaulted;

    static void RegisterConsoleCommands(ModContext context)
    {
        context.AddConsoleCommand(
            "lv",
            "lv <status|voices|inspect|traits|reveal|trait <add|remove> <id>|banter [topic]|log|close|trace|regard <w> <t> <r>|memory <kind>>",
            "Inspect and test Living Voices personalities, traits, directional bonds, shared memories, and dynamic dialogue exchanges.",
            cmd =>
            {
                var parts = cmd.Arguments;
                string verb = parts.Count > 0 ? parts[0].ToLowerInvariant() : "status";
                var view = LivingVoicesSystem.View;

                switch (verb)
                {
                    case "status":
                        return $"Living Voices: {view.ProfileCount} profiles, {view.BondCount} bonds, {view.ChatterLog.Count} chatter lines logged, {DialogueLibrary.TotalLineCount} templates in {DialogueLibrary.PackCount} packs ({DialogueLibrary.PoolCount} pools).";

                    case "voices":
                    {
                        // The voices the packs declare, and every profiled character's voice (by id, as saves store it).
                        string loaded = string.Join(", ", VoiceRegistry.Active.Select(v => v.Id));
                        var who = view.ByLastingId.Values.OrderBy(p => p.Name, StringComparer.Ordinal)
                            .Select(p => $"{p.Name}={VoiceRegistry.IdOf(p.Voice)}");
                        return $"Voices ({VoiceRegistry.Active.Count}): {loaded} | {view.ProfileCount} profiled: {string.Join(", ", who)}";
                    }

                    case "packs":
                        return DialogueLibrary.PackCount == 0
                            ? "No dialogue packs loaded."
                            : $"Dialogue packs ({DialogueLibrary.PackCount}): {string.Join(", ", DialogueLibrary.LoadedPackIds)} | {DialogueLibrary.TotalLineCount} lines across {DialogueLibrary.PoolCount} pools.";

                    case "inspect":
                    {
                        var sel = cmd.Selected.Count > 0 ? cmd.Selected[0] : CharacterId.None;
                        CharacterProfileView? pv = !sel.IsNone && view.ByCharacter.TryGetValue(sel, out var found)
                            ? found : view.ByLastingId.Values.FirstOrDefault();
                        if (pv is null) return "No profiled characters yet.";
                        LivingVoicesUi.OpenFor(pv.LastingId);
                        string traitText = pv.Traits.Count == 0 ? "none"
                            : string.Join(", ", pv.Traits.Select(t => $"{t.Name}{(t.Known ? "" : " [hidden]")}"));
                        return $"{pv.Name}: {PersonalityProfile.VoiceLabel(pv.Voice)} (W:{pv.Warmth} B:{pv.Boldness} P:{pv.Pride} C:{pv.Cadence}), Mood={pv.Mood}, Rank={pv.Rank} (eff={pv.EffectiveRank}, facBase={pv.FactionBaseRank}, sqBase={pv.SquadBaseRank}), Traits=[{traitText}], Bonds={pv.Bonds.Count}, {pv.Place}.";
                    }

                    case "traits":
                    {
                        var sel = cmd.Selected.Count > 0 ? cmd.Selected[0] : CharacterId.None;
                        CharacterProfileView? pv = !sel.IsNone && view.ByCharacter.TryGetValue(sel, out var found)
                            ? found : view.ByLastingId.Values.FirstOrDefault();
                        if (pv is null) return "No profiled characters yet.";
                        if (pv.Traits.Count == 0) return $"{pv.Name}: no traits.";
                        return $"{pv.Name} traits: " + string.Join(", ", pv.Traits.Select(t => $"{t.Id} ({t.Name}, {(t.Known ? "known" : "hidden")})"));
                    }

                    case "reveal":
                        cmd.Enqueue(new RevealAllTraitsCommand { Tick = cmd.Tick });
                        return "Queued reveal for all hidden Living Voices traits.";

                    case "trait":
                    {
                        if (parts.Count < 3) return "Usage: lv trait <add|remove> <trait_id>";
                        bool add = parts[1].Equals("add", StringComparison.OrdinalIgnoreCase);
                        bool rem = parts[1].Equals("remove", StringComparison.OrdinalIgnoreCase);
                        if (!add && !rem) return "Usage: lv trait <add|remove> <trait_id>";
                        string tid = parts[2].ToLowerInvariant();
                        var sel = cmd.Selected.Count > 0 ? cmd.Selected[0] : CharacterId.None;
                        cmd.Enqueue(new SetTraitCommand(sel, tid, add, Reveal: true) { Tick = cmd.Tick });
                        return $"Queued trait {(add ? "add" : "remove")} '{tid}'.";
                    }

                    case "banter":
                    {
                        DialogueTopic topic = parts.Count > 1 ? ParseTopic(parts[1]) : DialogueTopic.TavernChatter;
                        var sel = cmd.Selected.Count > 0 ? cmd.Selected[0] : CharacterId.None;
                        cmd.Enqueue(new TriggerBanterCommand(sel, topic) { Tick = cmd.Tick });
                        return $"Triggered {topic} exchange.";
                    }

                    case "log":
                    {
                        LivingVoicesUi.OpenLog();
                        if (view.ChatterLog.Count == 0) return "Chatter log is empty.";
                        int count = parts.Count > 1 && int.TryParse(parts[1], out int n) && n > 0 ? n
                            : (parts.Count > 1 && parts[1].Equals("all", StringComparison.OrdinalIgnoreCase) ? view.ChatterLog.Count : 12);
                        var tail = view.ChatterLog.Skip(Math.Max(0, view.ChatterLog.Count - count))
                            .Select(e => $"{e.SpeakerName}{(string.IsNullOrEmpty(e.ListenerName) ? "" : "->" + e.ListenerName)} [{PersonalityProfile.VoiceLabel(e.Voice)}/{e.Topic}]: \"{e.Text}\"");
                        return string.Join(" | ", tail);
                    }

                    case "close":
                        LivingVoicesUi.Close();
                        return "Living Voices window closed.";

                    case "trace":
                    {
                        if (view.ChatterLog.Count == 0) return "Chatter log is empty.";
                        int count = parts.Count > 1 && int.TryParse(parts[1], out int n) && n > 0 ? n
                            : (parts.Count > 1 && parts[1].Equals("all", StringComparison.OrdinalIgnoreCase) ? view.ChatterLog.Count : 12);
                        var tail = view.ChatterLog.Skip(Math.Max(0, view.ChatterLog.Count - count))
                            .Select(e => $"{e.SpeakerName}: {e.Trace}");
                        return string.Join(" | ", tail);
                    }

                    case "regard":
                    {
                        if (parts.Count < 4 || !int.TryParse(parts[1], out int w) || !int.TryParse(parts[2], out int t) || !int.TryParse(parts[3], out int r))
                            return "Usage: lv regard <warmth> <trust> <respect>";
                        var list = view.ByLastingId.Values.Take(2).ToList();
                        if (list.Count < 2) return "Need at least 2 profiled characters to set regard.";
                        cmd.Enqueue(new AdjustRegardCommand(list[0].LastingId, list[1].LastingId, w, t, r) { Tick = cmd.Tick });
                        return $"Queued regard {list[0].Name} -> {list[1].Name}: W={w}, T={t}, R={r}.";
                    }

                    case "memory":
                    {
                        MemoryKind kind = parts.Count > 1 && Enum.TryParse<MemoryKind>(parts[1], ignoreCase: true, out var parsed)
                            ? parsed : MemoryKind.SavedMyLife;
                        var list = view.ByLastingId.Values.Take(2).ToList();
                        if (list.Count < 2) return "Need at least 2 profiled characters to add a memory.";
                        cmd.Enqueue(new AddMemoryCommand(list[0].LastingId, list[1].LastingId, kind, "") { Tick = cmd.Tick });
                        return $"Queued memory {kind} on {list[0].Name} -> {list[1].Name}.";
                    }

                    case "rank":
                    {
                        if (parts.Count < 2 || !Enum.TryParse<RankTier>(parts[1], ignoreCase: true, out var rank))
                            return "Usage: lv rank <auto|slave|recruit|member|officer|commander>";
                        var sel = cmd.Selected.Count > 0 ? cmd.Selected[0] : CharacterId.None;
                        cmd.Enqueue(new SetRankCommand(sel, rank) { Tick = cmd.Tick });
                        return $"Queued rank {rank}.";
                    }

                    case "factionrank":
                    {
                        if (parts.Count < 2 || !Enum.TryParse<RankTier>(parts[1], ignoreCase: true, out var rank))
                            return "Usage: lv factionrank <auto|slave|recruit|member|officer|commander>";
                        int faction = -1;
                        if (cmd.Selected.Count > 0 && view.ByCharacter.TryGetValue(cmd.Selected[0], out var pv) && pv.Faction >= 0)
                            faction = pv.Faction;
                        cmd.Enqueue(new SetFactionBaseRankCommand(faction, rank) { Tick = cmd.Tick });
                        return $"Queued faction base rank {rank}.";
                    }

                    case "squadrank":
                    {
                        if (parts.Count < 2 || !Enum.TryParse<RankTier>(parts[1], ignoreCase: true, out var rank))
                            return "Usage: lv squadrank <auto|slave|recruit|member|officer|commander>";
                        var sel = cmd.Selected.Count > 0 ? cmd.Selected[0] : CharacterId.None;
                        var pv = !sel.IsNone && view.ByCharacter.TryGetValue(sel, out var found) ? found : view.ByLastingId.Values.FirstOrDefault();
                        if (pv is null || pv.SquadId < 0) return "Select a character in a squad first.";
                        cmd.Enqueue(new SetSquadBaseRankCommand(pv.SquadId, rank) { Tick = cmd.Tick });
                        return $"Queued squad base rank {rank} for '{pv.SquadName}'.";
                    }

                    case "clearmonikers":
                        cmd.Enqueue(new ClearMonikersCommand { Tick = cmd.Tick });
                        return "Queued clearing earned nicknames across bonds.";

                    default:
                        return "Usage: lv <status|voices|inspect|traits|reveal|trait <add|remove> <id>|rank <tier>|factionrank <tier>|squadrank <tier>|clearmonikers|banter [topic]|log|close|trace|regard <w> <t> <r>|memory <kind>>";
                }
            });
    }

    static DialogueTopic ParseTopic(string s) => s.ToLowerInvariant() switch
    {
        "patch" or "patching" or "heal" => DialogueTopic.PatchingUp,
        "battle" or "fight" or "combat" => DialogueTopic.AfterBattle,
        "road" or "arrival" or "town" => DialogueTopic.RoadArrival,
        "grief" or "loss" or "death" => DialogueTopic.Grief,
        "crime" or "steal" => DialogueTopic.CrimeReaction,
        "taunt" or "combattaunt" => DialogueTopic.CombatTaunt,
        "allydown" or "down" => DialogueTopic.AllyDown,
        _ => DialogueTopic.TavernChatter,
    };
}
