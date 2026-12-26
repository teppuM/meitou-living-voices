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

    [Setting("Romance enabled (opt-in)", Hint = "Enable opt-in romance mechanics and controls on the Bonds & Romance tab (Off by default; family members are always excluded).")]
    public bool RomanceEnabled { get; set; } = false;

    [Setting("Organic romance (autonomous courtship)", Hint = "When Romance is enabled, allow deeply bonded compatible characters to start courting on their own without requiring a player nudge (Off by default).")]
    public bool OrganicRomance { get; set; } = false;
}

/// <summary>
/// Entry point for Living Voices (deterministic Personality, Regard, Shared Memories, and Dynamic Dialogue).
/// </summary>
public sealed class LivingVoicesMod : IMod
{
    internal static ModSettingsGroup? SettingsGroup { get; private set; }
    static RomanceMode s_lastObservedSettingsMode = RomanceMode.Off;
    static RomanceMode s_lastServerRomanceMode = RomanceMode.Off;
    static long s_syncedWorldEpoch = long.MinValue;
    static bool s_syncedRemote;
    static RomanceMode? s_pendingSentMode;
    static int s_pendingFrames;

    static RomanceMode DesiredModeFromSettings() =>
        !LivingVoicesSystem.Settings.RomanceEnabled
            ? RomanceMode.Off
            : (LivingVoicesSystem.Settings.OrganicRomance ? RomanceMode.OrganicAndNudged : RomanceMode.PlayerNudgedOnly);

    internal static void SyncRomanceSettingsToUserConfig(RomanceMode mode)
    {
        bool enabled = mode != RomanceMode.Off;
        bool organic = mode == RomanceMode.OrganicAndNudged;
        LivingVoicesSystem.Settings.RomanceEnabled = enabled;
        LivingVoicesSystem.Settings.OrganicRomance = organic;
        s_lastObservedSettingsMode = mode;
        s_lastServerRomanceMode = mode;
        s_pendingSentMode = null;
        s_pendingFrames = 0;
        if (SettingsGroup is { } g)
        {
            g.Settings.FirstOrDefault(s => s.Key == nameof(LivingVoicesSettings.RomanceEnabled))?.Set(enabled);
            g.Settings.FirstOrDefault(s => s.Key == nameof(LivingVoicesSettings.OrganicRomance))?.Set(organic);
        }
    }

    static void SyncRomanceSettingsOnHostFrame(ModContext context, WorldSnapshot? snapshot)
    {
        if (snapshot is null) return;
        var view = LivingVoicesSystem.View;
        if (!view.ViewerIsPrimaryOwner) return;
        if (!view.Remote && LivingVoicesSystem.WorldReadyEpoch == 0) return;
        if (view.Remote && !view.HasServerView) return;

        long worldEpoch = view.Remote ? snapshot.Epoch : LivingVoicesSystem.WorldReadyEpoch;
        if (worldEpoch <= 0) return;

        var settingsMode = DesiredModeFromSettings();
        if (s_syncedWorldEpoch != worldEpoch || s_syncedRemote != view.Remote)
        {
            s_syncedWorldEpoch = worldEpoch;
            s_syncedRemote = view.Remote;
            s_pendingSentMode = null;
            s_pendingFrames = 0;
            if (view.RomanceModeInitialized)
            {
                // Loaded a save that already stores its romance mode: reflect it in Mod Settings so we don't clobber the save.
                SyncRomanceSettingsToUserConfig(view.RomanceMode);
                return;
            }
            // Fresh world (or pre-0.10.0 save): always dispatch once so _romanceModeInitialized becomes true in world state and saves.
            s_lastObservedSettingsMode = settingsMode;
            s_lastServerRomanceMode = view.RomanceMode;
            s_pendingSentMode = settingsMode;
            s_pendingFrames = 0;
            LivingVoicesUi.Send(new SetRomanceModeCommand(settingsMode) { Tick = 0 });
            return;
        }

        if (s_pendingSentMode is { } pending)
        {
            // If the host clicked another Mod Settings checkbox while the previous command is still in flight
            // (e.g. ticking RomanceEnabled and then OrganicRomance), immediately send the updated mode.
            if (settingsMode != s_lastObservedSettingsMode)
            {
                s_lastObservedSettingsMode = settingsMode;
                s_pendingSentMode = settingsMode;
                s_pendingFrames = 0;
                LivingVoicesUi.Send(new SetRomanceModeCommand(settingsMode) { Tick = 0 });
                return;
            }
            if (view.RomanceMode == pending && view.RomanceModeInitialized)
            {
                s_lastServerRomanceMode = view.RomanceMode;
                s_pendingSentMode = null;
                s_pendingFrames = 0;
                return;
            }
            if (++s_pendingFrames <= 180)
            {
                s_lastServerRomanceMode = view.RomanceMode;
                return;
            }
            s_pendingSentMode = null;
            s_pendingFrames = 0;
            SyncRomanceSettingsToUserConfig(view.RomanceMode);
            return;
        }

        // If the server's RomanceMode changed (e.g. via the remote host UI dropdown or `lv romance`), mirror it into local Mod Settings.
        if (view.RomanceMode != s_lastServerRomanceMode)
        {
            SyncRomanceSettingsToUserConfig(view.RomanceMode);
            return;
        }

        // Mid-game Mod Settings toggle by the primary host owner: dispatch deterministic SetRomanceModeCommand!
        if (settingsMode != s_lastObservedSettingsMode)
        {
            s_lastObservedSettingsMode = settingsMode;
            s_lastServerRomanceMode = view.RomanceMode;
            if (settingsMode != view.RomanceMode)
            {
                s_pendingSentMode = settingsMode;
                s_pendingFrames = 0;
                LivingVoicesUi.Send(new SetRomanceModeCommand(settingsMode) { Tick = 0 });
            }
        }
    }

    public void Initialize(ModContext context)
    {
        // Russian, French, Spanish and Simplified Chinese interface texts; the spoken lines have their own (SpokenLanguage).
        context.AddTranslations("living_voices");
        LvText.Context = context;
        var settings = new LivingVoicesSettings();
        SettingsGroup = context.AddSettings(settings);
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
                LivingVoicesUi.SyncFromSnapshot(snapshot);
                SyncRomanceSettingsOnHostFrame(context, snapshot);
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
        context.Log($"[LivingVoices] Initialized (v0.10.2, save format 11; {VoiceRegistry.Active.Count} voices, 38 traits, {CharacterPresets.Count} unique preset keys, {DialogueLibrary.TotalLineCount} dialogue lines across {DialogueLibrary.PackCount} packs{(SpokenLanguage.LineCount > 0 ? $" ({SpokenLanguage.LineCount} in {SpokenLanguage.Code})" : "")}, {LexiconLibrary.ConceptCount} lexicon concepts / {LexiconLibrary.EntryCount} entries, {LexiconLibrary.MonikerCount} monikers, {fiefdomNote}).");
    }

    // The frame callback's pick-up of the server's view faulted once (logged once).
    static bool s_pickUpFaulted;

    static void RegisterConsoleCommands(ModContext context)
    {
        context.AddConsoleCommand(
            "lv",
            "lv <status|perf [reset]|voices|inspect|traits|reveal|trait <add|remove> <id>|banter [topic]|log|close|trace|regard <w> <t> <r>|memory <kind>>",
            "Inspect and test Living Voices personalities, traits, directional bonds, shared memories, and dynamic dialogue exchanges.",
            cmd =>
            {
                var parts = cmd.Arguments;
                string verb = parts.Count > 0 ? parts[0].ToLowerInvariant() : "status";
                var view = LivingVoicesSystem.View;

                switch (verb)
                {
                    case "status":
                        return $"Living Voices: {view.ProfileCount} profiles, {view.BondCount} bonds, Romance={LivingVoicesSystem.RomanceModeLabel(view.RomanceMode)}, {view.ChatterLog.Count} chatter lines logged, {DialogueLibrary.TotalLineCount} templates in {DialogueLibrary.PackCount} packs ({DialogueLibrary.PoolCount} pools).";

                    case "perf":
                    {
                        // What the mod's own work costs each tick; `lv perf reset` starts the count again.
                        if (parts.Count > 1 && parts[1].Equals("reset", StringComparison.OrdinalIgnoreCase))
                        {
                            LivingVoicesSystem.Perf.Reset();
                            return "Living Voices timing reset.";
                        }
                        return $"Living Voices timing ({view.ProfileCount} profiles, {view.BondCount} bonds): {LivingVoicesSystem.Perf.Report()}";
                    }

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
                        var sel = cmd.Selected.Count > 0 ? cmd.Selected[0] : (ResolveConsoleSingle(view, cmd.Selected)?.Id ?? CharacterId.None);
                        cmd.Enqueue(new SetTraitCommand(sel, tid, add, Reveal: true) { Tick = cmd.Tick });
                        return $"Queued trait {(add ? "add" : "remove")} '{tid}'.";
                    }

                    case "banter":
                    {
                        DialogueTopic topic = parts.Count > 1 ? ParseTopic(parts[1]) : DialogueTopic.TavernChatter;
                        var sel = cmd.Selected.Count > 0 ? cmd.Selected[0] : (ResolveConsoleSingle(view, cmd.Selected)?.Id ?? CharacterId.None);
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
                        var (a, b) = ResolveConsolePair(view, cmd.Selected, null, null);
                        if (a is null || b is null) return "Need at least 2 profiled characters to set regard.";
                        cmd.Enqueue(new AdjustRegardCommand(a.LastingId, b.LastingId, w, t, r) { Tick = cmd.Tick });
                        return $"Queued regard {a.Name} -> {b.Name}: W={w}, T={t}, R={r}.";
                    }

                    case "memory":
                    {
                        MemoryKind kind = parts.Count > 1 && Enum.TryParse<MemoryKind>(parts[1], ignoreCase: true, out var parsed)
                            ? parsed : MemoryKind.SavedMyLife;
                        var (a, b) = ResolveConsolePair(view, cmd.Selected, null, null);
                        if (a is null || b is null) return "Need at least 2 profiled characters to add a memory.";
                        cmd.Enqueue(new AddMemoryCommand(a.LastingId, b.LastingId, kind, "") { Tick = cmd.Tick });
                        return $"Queued memory {kind} on {a.Name} -> {b.Name}.";
                    }

                    case "rank":
                    {
                        if (parts.Count < 2 || !Enum.TryParse<RankTier>(parts[1], ignoreCase: true, out var rank))
                            return "Usage: lv rank <auto|slave|recruit|member|officer|commander|leader>";
                        var pv = ResolveConsoleSingle(view, cmd.Selected);
                        var sel = cmd.Selected.Count > 0 ? cmd.Selected[0] : (pv?.Id ?? CharacterId.None);
                        ulong targetLid = cmd.Selected.Count > 0
                            ? (view.ByCharacter.TryGetValue(sel, out var spv) ? spv.LastingId : 0)
                            : (pv?.LastingId ?? 0);
                        cmd.Enqueue(new SetRankCommand(sel, rank, targetLid) { Tick = cmd.Tick });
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
                        var pv = ResolveConsoleSingle(view, cmd.Selected);
                        if (pv is null || pv.SquadId < 0) return "Select a character in a squad first.";
                        cmd.Enqueue(new SetSquadBaseRankCommand(pv.SquadId, rank) { Tick = cmd.Tick });
                        return $"Queued squad base rank {rank} for '{pv.SquadName}'.";
                    }

                    case "clearmonikers":
                        cmd.Enqueue(new ClearMonikersCommand { Tick = cmd.Tick });
                        return "Queued clearing earned nicknames across bonds.";

                    case "kin":
                    {
                        if (parts.Count < 2 || !Enum.TryParse<KinLinkAction>(parts[1], ignoreCase: true, out var action))
                            return "Usage: lv kin <BloodParentOfTarget|BloodChildOfTarget|BloodSibling|BloodCousin|Clutchmate|AdoptiveParentOfTarget|AdoptiveChildOfTarget|AdoptiveSibling|Spouse|SwornSibling|MentorOfTarget|ApprenticeOfTarget> [actorName] [targetName]";
                        var (a, b) = ResolveConsolePair(view, cmd.Selected, parts.Count > 2 ? parts[2] : null, parts.Count > 3 ? parts[3] : null);
                        if (a is null || b is null) return "Need two profiled characters (by selection, names, or roster).";
                        cmd.Enqueue(new SetKinLinkCommand(a.LastingId, b.LastingId, action) { Tick = cmd.Tick });
                        return $"Queued kin link {action}: {a.Name} -> {b.Name}.";
                    }

                    case "unkin":
                    {
                        var (a, b) = ResolveConsolePair(view, cmd.Selected, parts.Count > 1 ? parts[1] : null, parts.Count > 2 ? parts[2] : null);
                        if (a is null || b is null) return "Need two profiled characters.";
                        cmd.Enqueue(new RemoveKinLinkCommand(a.LastingId, b.LastingId) { Tick = cmd.Tick });
                        return $"Queued removing kin link between {a.Name} and {b.Name}.";
                    }

                    case "kinlist":
                    {
                        CharacterProfileView? pv = null;
                        if (parts.Count > 1)
                        {
                            string q = string.Join(' ', parts.Skip(1)).Trim();
                            pv = view.ByLastingId.Values.FirstOrDefault(p => p.Name.Equals(q, StringComparison.OrdinalIgnoreCase))
                                ?? view.ByLastingId.Values.FirstOrDefault(p => p.Name.Contains(q, StringComparison.OrdinalIgnoreCase));
                        }
                        else if (cmd.Selected.Count > 0)
                        {
                            view.ByCharacter.TryGetValue(cmd.Selected[0], out pv);
                        }
                        pv ??= view.ByLastingId.Values.FirstOrDefault();
                        if (pv is null) return "No profiled characters yet.";
                        string kinPart = pv.KinList.Count == 0
                            ? "none"
                            : string.Join(", ", pv.KinList.Select(k => $"{k.TargetName}={k.Label}({k.Kind}{(k.Deceased ? ",dead" : "")})"));
                        string bondPart = pv.Bonds.Count == 0
                            ? "none"
                            : string.Join(", ", pv.Bonds.Select(b => $"{b.TargetName}:{b.Standing}/{b.Romance}(W{b.Warmth}{(b.TargetFallen ? ",fallen" : "")})"));
                        return $"{pv.Name} (#{pv.LastingId}, fac={pv.Faction}, rank={pv.EffectiveRank}, remote={view.Remote}, host={view.ViewerIsHost}, leads={view.ViewerLeadsFaction}, viewerFac={view.ViewerFaction}, romMode={view.RomanceMode}): kin=[{kinPart}] | bonds=[{bondPart}] | fb=\"{view.StatusFeedback}\"";
                    }

                    case "romance":
                    {
                        if (parts.Count < 2)
                            return $"Romance mode: {view.RomanceMode}. Usage: lv romance <off|nudged|organic>";
                        RomanceMode mode = parts[1].ToLowerInvariant() switch
                        {
                            "nudged" or "player" or "on" => RomanceMode.PlayerNudgedOnly,
                            "organic" or "auto" or "full" => RomanceMode.OrganicAndNudged,
                            _ => RomanceMode.Off,
                        };
                        cmd.Enqueue(new SetRomanceModeCommand(mode) { Tick = cmd.Tick });
                        return $"Queued romance mode {mode}.";
                    }

                    case "nudge":
                    {
                        var (a, b) = ResolveConsolePair(view, cmd.Selected, parts.Count > 1 ? parts[1] : null, parts.Count > 2 ? parts[2] : null);
                        if (a is null || b is null) return "Need two profiled characters.";
                        cmd.Enqueue(new RomanceActionCommand(a.LastingId, b.LastingId, RomanceCommandKind.NudgeTogether) { Tick = cmd.Tick });
                        return $"Queued romantic nudge between {a.Name} and {b.Name}.";
                    }

                    case "breakup":
                    {
                        var (a, b) = ResolveConsolePair(view, cmd.Selected, parts.Count > 1 ? parts[1] : null, parts.Count > 2 ? parts[2] : null);
                        if (a is null || b is null) return "Need two profiled characters.";
                        cmd.Enqueue(new RomanceActionCommand(a.LastingId, b.LastingId, RomanceCommandKind.BreakApart) { Tick = cmd.Tick });
                        return $"Queued breakup between {a.Name} and {b.Name}.";
                    }

                    case "exes":
                    {
                        if (parts.Count < 2) return "Usage: lv exes <amicable|bitter> [actor] [target]";
                        var act = parts[1].Equals("bitter", StringComparison.OrdinalIgnoreCase)
                            ? RomanceCommandKind.SetExBitter
                            : RomanceCommandKind.SetExAmicable;
                        var (a, b) = ResolveConsolePair(view, cmd.Selected, parts.Count > 2 ? parts[2] : null, parts.Count > 3 ? parts[3] : null);
                        if (a is null || b is null) return "Need two profiled characters.";
                        cmd.Enqueue(new RomanceActionCommand(a.LastingId, b.LastingId, act) { Tick = cmd.Tick });
                        return $"Queued {act} between {a.Name} and {b.Name}.";
                    }

                    case "bond":
                    {
                        if (parts.Count < 2)
                            return "Usage: lv bond <neutral|friends|closefriends|comrades|friendlyrivals|bitterrivals|enemies> [actor] [target]";
                        BondPresetKind preset = parts[1].ToLowerInvariant() switch
                        {
                            "friend" or "friends" => BondPresetKind.Friends,
                            "close" or "closefriend" or "closefriends" or "bestfriends" => BondPresetKind.CloseFriends,
                            "comrade" or "comrades" or "trusted" or "trustedcomrades" => BondPresetKind.TrustedComrades,
                            "rival" or "rivals" or "friendlyrival" or "friendlyrivals" => BondPresetKind.FriendlyRivals,
                            "bitterrival" or "bitterrivals" => BondPresetKind.BitterRivals,
                            "enemy" or "enemies" or "bitterenemies" => BondPresetKind.BitterEnemies,
                            _ => BondPresetKind.NeutralAcquaintances,
                        };
                        var (a, b) = ResolveConsolePair(view, cmd.Selected, parts.Count > 2 ? parts[2] : null, parts.Count > 3 ? parts[3] : null);
                        if (a is null || b is null) return "Need two profiled characters.";
                        cmd.Enqueue(new SetBondPresetCommand(a.LastingId, b.LastingId, preset) { Tick = cmd.Tick });
                        return $"Queued bond preset {preset} between {a.Name} and {b.Name}.";
                    }

                    case "vendettas":
                    {
                        var sel = cmd.Selected.Count > 0 ? cmd.Selected[0] : CharacterId.None;
                        var pv = !sel.IsNone && view.ByCharacter.TryGetValue(sel, out var found) ? found : view.ByLastingId.Values.FirstOrDefault();
                        if (pv is null) return "No profiled characters yet.";
                        if (pv.VendettaList.Count == 0) return $"{pv.Name}: no personal blood vendettas.";
                        return $"{pv.Name} vendettas: " + string.Join(", ", pv.VendettaList.Select(v => $"{v.EnemyFactionName} ({v.Cause} {v.RelationLabel} {v.VictimName}{(v.Avenged ? ", avenged" : "")})"));
                    }

                    default:
                        return "Usage: lv <status|voices|inspect|traits|reveal|trait <add|remove> <id>|rank <tier>|factionrank <tier>|squadrank <tier>|kin <action> [a] [b]|unkin [a] [b]|romance <off|nudged|organic>|nudge [a] [b]|breakup [a] [b]|vendettas|clearmonikers|banter [topic]|log|close|trace|regard <w> <t> <r>|memory <kind>>";
                }
            });
    }

    static bool IsOwnConsoleTarget(LivingVoicesView view, CharacterProfileView p) =>
        !view.Remote || view.ViewerControlsNpcs
            ? p.IsPlayerFaction
            : (view.ViewerFaction >= 0 && p.Faction == view.ViewerFaction);

    static CharacterProfileView? ResolveConsoleSingle(LivingVoicesView view, IReadOnlyList<CharacterId> selected)
    {
        if (selected.Count > 0 && !selected[0].IsNone && view.ByCharacter.TryGetValue(selected[0], out var selPv))
            return selPv;
        return view.ByLastingId.Values.FirstOrDefault(p => !p.Id.IsNone && IsOwnConsoleTarget(view, p))
            ?? view.ByLastingId.Values.FirstOrDefault(p => IsOwnConsoleTarget(view, p))
            ?? view.ByLastingId.Values.FirstOrDefault(p => !p.Id.IsNone)
            ?? view.ByLastingId.Values.FirstOrDefault();
    }

    static (CharacterProfileView? A, CharacterProfileView? B) ResolveConsolePair(
        LivingVoicesView view,
        IReadOnlyList<CharacterId> selected,
        string? nameA,
        string? nameB)
    {
        CharacterProfileView? FindByName(string? q)
        {
            if (string.IsNullOrWhiteSpace(q)) return null;
            return view.ByLastingId.Values.FirstOrDefault(p => p.Name.Equals(q.Trim(), StringComparison.OrdinalIgnoreCase))
                ?? view.ByLastingId.Values.FirstOrDefault(p => p.Name.Contains(q.Trim(), StringComparison.OrdinalIgnoreCase));
        }

        var a = FindByName(nameA);
        var b = FindByName(nameB);
        if (a is not null && b is not null && a.LastingId != b.LastingId) return (a, b);
        if (selected.Count >= 2
            && view.ByCharacter.TryGetValue(selected[0], out var sa)
            && view.ByCharacter.TryGetValue(selected[1], out var sb)
            && sa.LastingId != sb.LastingId)
            return (sa, sb);
        if (a is not null)
        {
            var other = view.ByLastingId.Values.FirstOrDefault(p => p.LastingId != a.LastingId && IsOwnConsoleTarget(view, p))
                ?? view.ByLastingId.Values.FirstOrDefault(p => p.LastingId != a.LastingId);
            return (a, other);
        }
        var ownTwo = view.ByLastingId.Values.Where(p => IsOwnConsoleTarget(view, p)).Take(2).ToList();
        if (ownTwo.Count >= 2) return (ownTwo[0], ownTwo[1]);
        var firstTwo = view.ByLastingId.Values.Take(2).ToList();
        return firstTwo.Count >= 2 ? (firstTwo[0], firstTwo[1]) : (null, null);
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
