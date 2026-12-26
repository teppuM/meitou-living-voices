using System.Globalization;
using System.Numerics;
using Meitou.Data.Ui;
using Meitou.Game.Ui;
using Meitou.Modding;
using Meitou.Simulation;

namespace LivingVoices;

/// <summary>
/// Draggable, non-modal Kenshi-styled interface for Living Voices:
/// - Right-click "Personality &amp; bonds" and HUD character panel voice/personality lines.
/// - Two-column floating window (searchable Squad / Town / Others / All roster on the left; Profile, Family &amp; Kin, and
///   Bonds &amp; Romance sub-tabs on the right; room-wide Chatter Log tab with character filter and hover traces).
/// - Follow-selected-character pin, Escape-key popup dismissal, and floating searchable dropdown menus.
/// </summary>
public sealed class LivingVoicesUi : IUiExtension
{
    public string Id => LivingVoicesSystem.ModId;
    public static float UiScale { get; set; } = 1f;
    static float G => float.IsFinite(UiScale) ? Math.Max(1f, UiScale) : 1f;
    static float Px(float n) => n * G;
    static UiLength Sc(UiLength l) => new(l.Pixels * G, l.Fraction);
    static UiPlacement P(UiLength Width, UiLength Height, UiLength Left = default, UiLength Top = default, UiLength? Right = null, UiLength? Bottom = null)
        => new(Sc(Width), Sc(Height), Sc(Left), Sc(Top), Right is { } r ? Sc(r) : null, Bottom is { } b ? Sc(b) : null);
    static UiRect LayoutView(UiFrameContext frame) => new(0, 0, frame.Viewport.Width / G, frame.Viewport.Height / G);

    const float SmallBtnScale = 0.80f;
    static readonly Vector4 Ink = new(0.86f, 0.82f, 0.71f, 1f);
    static readonly Vector4 Lit = new(1.00f, 0.85f, 0.45f, 1f);
    static readonly Vector4 Dim = new(0.61f, 0.58f, 0.49f, 1f);
    static readonly Vector4 Good = new(0.56f, 0.79f, 0.48f, 1f);
    static readonly Vector4 Bad = new(0.88f, 0.51f, 0.46f, 1f);
    const string HexInk = "#DBD1B5", HexBright = "#F2E6C8", HexDim = "#9C937E", HexGold = "#FFD973", HexGood = "#8EC97A", HexBad = "#E08275", HexRose = "#E8A2B8";

    sealed record Keys(
        string Panel, string Card, string InnerCard, string HeaderBar, string GroupHead, string NoticeBar,
        string RowEven, string RowOdd, string RowBtn, string RowBtnSelected,
        string BarTrack, string BarPos, string BarNeg, string BarMid,
        string TitleLeft, string SubTitle, string Text, string RightText, string Note,
        string Small, string SmallChosen, string Danger, string Input, string Backdrop,
        string Do, string TextAction, Func<string, string> Node);

    sealed record DropdownOption(string Key, string Label, string SubLabel = "", string Group = "", bool Selected = false);

    sealed class DropdownState
    {
        public required string Id;
        public required string Title;
        public required float Width;
        public required bool ShowSearch;
        public required Func<LivingVoicesView, IReadOnlyList<DropdownOption>> BuildOptions;
        public required Action<LivingVoicesView, string> OnPick;
        public string Query = "";
        public int Gen;
    }

    static bool s_open;
    static int s_topTab; // 0 = Characters, 1 = Chatter Log
    static int s_subTab; // 0 = Profile, 1 = Family & Kin, 2 = Bonds (& Romance)
    static int s_rosterFilter; // 0 = Squad, 1 = Town, 2 = Others, 3 = All
    static bool s_rosterFilterInitialized;
    static string s_rosterSearch = "";
    static int s_rosterSearchGen;
    static ulong s_focusLastingId;
    static bool s_followSelection = true;
    static CharacterId s_lastSeenWorldTarget = CharacterId.None;
    static bool s_sandboxOpen;
    static bool s_chatterFocusOnly;
    static bool s_chatterShowTraces;
    // Who the Bonds tab lists: only the character's own faction, and without the fallen.
    static bool s_bondsSquadmatesOnly;
    static bool s_bondsHideFallen;

    static Vector2? s_winPos;
    static Vector2? s_dragOrigin;
    static float s_lastWinW = 960f, s_lastWinH = 590f;
    static Vector2 s_lastWinDefault = new(120f, 90f);

    static DropdownState? s_dropdown;
    static int s_dropdownGen;

    internal static string ActionKey { get; private set; } = "";
    internal static Func<string, string> NodeKey { get; private set; } = static id => id;

    public static void OpenFor(ulong lastingId)
    {
        s_focusLastingId = lastingId;
        s_topTab = 0;
        s_open = true;
        CloseDropdown();
        // Ensure filter pill shows the newly opened character if they sit outside Squad.
        var view = LivingVoicesSystem.View;
        if (view.ByLastingId.TryGetValue(lastingId, out var pv))
        {
            if (!MatchesRosterFilter(view, pv, s_rosterFilter))
                s_rosterFilter = 3; // All
            s_rosterFilterInitialized = true;
        }
    }

    public static void OpenLog()
    {
        s_topTab = 1;
        s_open = true;
        CloseDropdown();
    }

    public static void Close()
    {
        s_open = false;
        CloseDropdown();
    }

    /// <summary>
    /// Follows world character clicks when the window is open with <c>Follow: On</c>, updating focus only when the player's
    /// inspected/selected target in the world actually changes so clicking rows in the left roster is never overwritten.
    /// </summary>
    public static void SyncFromSnapshot(WorldSnapshot? snapshot)
    {
        if (snapshot is null) return;
        CharacterId picked = CharacterId.None;
        CharacterId firstSel = CharacterId.None;
        CharacterId anySel = CharacterId.None;
        var chars = snapshot.Characters;
        for (int i = 0; i < chars.Count; i++)
        {
            var c = chars[i];
            if (!c.Inspected && !c.FirstSelected && !c.Selected) continue;
            if (c.Body is not { Dead: false }) continue;
            if (c.Inspected) { picked = c.Id; break; }
            if (c.FirstSelected && firstSel.IsNone) firstSel = c.Id;
            if (c.Selected && anySel.IsNone) anySel = c.Id;
        }
        if (picked.IsNone) picked = !firstSel.IsNone ? firstSel : anySel;
        if (picked == s_lastSeenWorldTarget) return;
        s_lastSeenWorldTarget = picked;

        if (!s_open || !s_followSelection || s_dropdown is not null || picked.IsNone) return;
        var curView = LivingVoicesSystem.View;
        if (curView.ByCharacter.TryGetValue(picked, out var pv))
        {
            s_focusLastingId = pv.LastingId;
            if (!MatchesRosterFilter(curView, pv, s_rosterFilter))
                s_rosterFilter = 3;
        }
    }

    static void CloseDropdown() => s_dropdown = null;

    static void OpenDropdown(
        string id,
        string title,
        float width,
        Func<LivingVoicesView, IReadOnlyList<DropdownOption>> buildOptions,
        Action<LivingVoicesView, string> onPick,
        bool showSearch = false)
    {
        if (s_dropdown is { Id: var cur } && cur == id)
        {
            s_dropdown = null;
            return;
        }
        s_dropdown = new DropdownState
        {
            Id = id,
            Title = title,
            Width = Math.Clamp(width, 260f, 520f),
            ShowSearch = showSearch,
            BuildOptions = buildOptions,
            OnPick = onPick,
            Query = "",
            Gen = ++s_dropdownGen,
        };
    }

    static bool HandleKeyInput(UiKeyInput input)
    {
        if (input.Kind != UiKeyInputKind.Down || !input.Cancel) return false;
        if (s_dropdown is not null)
        {
            CloseDropdown();
            return true;
        }
        if (s_open)
        {
            s_open = false;
            return true;
        }
        return false;
    }

    public void Register(UiRegistration registration)
    {
        registration.AddCharacterMenuVerbs(MenuVerbs);
        registration.AddCharacterPanelLines(CharacterPanelLines);
        SpeechBridge.RegisterDialogueHooks(registration);

        var btn = new UiStyle { Skin = "Kenshi_Button1Skin", Text = Ink, TextAlign = "Center", FontName = "Kenshi_StandardFont_Medium", TextScale = SmallBtnScale };
        var keys = new Keys(
            Panel: registration.RegisterStyle("panel", new UiStyle { Skin = "Kenshi_FloatingPanelSkin", Background = new(0.09f, 0.08f, 0.07f, 0.96f), Text = Ink }),
            Card: registration.RegisterStyle("card", new UiStyle { Background = new(0.07f, 0.065f, 0.055f, 0.94f), Text = Ink }),
            InnerCard: registration.RegisterStyle("inner-card", new UiStyle { Background = new(0.11f, 0.095f, 0.08f, 0.90f), Text = Ink }),
            HeaderBar: registration.RegisterStyle("header", new UiStyle { Background = new(0.14f, 0.12f, 0.095f, 0.97f), Text = Ink }),
            GroupHead: registration.RegisterStyle("group", new UiStyle { Background = new(0.16f, 0.135f, 0.105f, 0.96f), Text = new(0.80f, 0.71f, 0.50f, 1f), TextScale = 0.83f, TextPadding = new(8, 0, 8, 0) }),
            NoticeBar: registration.RegisterStyle("notice", new UiStyle { Background = new(0.19f, 0.15f, 0.09f, 0.96f), Text = Lit, TextScale = 0.84f, TextPadding = new(8, 0, 8, 0) }),
            RowEven: registration.RegisterStyle("row-even", new UiStyle { Background = new(0.10f, 0.09f, 0.075f, 0.88f), Text = Ink }),
            RowOdd: registration.RegisterStyle("row-odd", new UiStyle { Background = new(0.125f, 0.108f, 0.088f, 0.88f), Text = Ink }),
            RowBtn: registration.RegisterStyle("row-btn", new UiStyle
            {
                Background = new(0, 0, 0, 0), Hover = new(0.22f, 0.18f, 0.13f, 0.55f), Active = new(0.26f, 0.21f, 0.15f, 0.70f),
                Text = Ink, TextAlign = "Left VCenter", FontName = "Kenshi_StandardFont_Medium", TextScale = 0.86f, TextPadding = new(8, 0, 6, 0),
            }),
            RowBtnSelected: registration.RegisterStyle("row-btn-sel", new UiStyle
            {
                Background = new(0.21f, 0.17f, 0.11f, 0.94f), Hover = new(0.25f, 0.20f, 0.13f, 0.96f), Active = new(0.28f, 0.22f, 0.14f, 0.98f),
                Text = Lit, TextAlign = "Left VCenter", FontName = "Kenshi_StandardFont_Medium", TextScale = 0.86f, TextPadding = new(8, 0, 6, 0),
            }),
            BarTrack: registration.RegisterStyle("bar-track", new UiStyle { Background = new(0.05f, 0.045f, 0.04f, 0.95f) }),
            BarPos: registration.RegisterStyle("bar-pos", new UiStyle { Background = new(0.38f, 0.62f, 0.34f, 0.92f) }),
            BarNeg: registration.RegisterStyle("bar-neg", new UiStyle { Background = new(0.68f, 0.35f, 0.31f, 0.92f) }),
            BarMid: registration.RegisterStyle("bar-mid", new UiStyle { Background = new(0.45f, 0.40f, 0.31f, 0.85f) }),
            TitleLeft: registration.RegisterStyle("title-left", new UiStyle { Text = new(0.95f, 0.89f, 0.75f, 1f), TextAlign = "Left VCenter", FontName = "Kenshi_StandardFont_Medium", TextScale = 1.04f }),
            SubTitle: registration.RegisterStyle("sub-title", new UiStyle { Text = new(0.95f, 0.89f, 0.75f, 1f), TextAlign = "Left VCenter", FontName = "Kenshi_StandardFont_Medium", TextScale = 0.96f }),
            Text: registration.RegisterStyle("text", new UiStyle { Text = Ink, TextScale = 0.86f }),
            RightText: registration.RegisterStyle("right-text", new UiStyle { Text = Ink, TextAlign = "Right VCenter", TextScale = 0.84f }),
            Note: registration.RegisterStyle("note", new UiStyle { Text = Dim, TextScale = 0.82f }),
            Small: registration.RegisterStyle("small", btn),
            SmallChosen: registration.RegisterStyle("small-chosen", btn with { Text = Lit }),
            Danger: registration.RegisterStyle("danger", btn with { Text = Bad }),
            Input: registration.RegisterStyle("input", new UiStyle { Skin = "Kenshi_EditBox", Background = new(0.05f, 0.045f, 0.04f, 0.96f), Text = Ink, FontName = "Kenshi_StandardFont_Medium", TextScale = 0.85f }),
            Backdrop: registration.RegisterStyle("backdrop", new UiStyle()),
            Do: registration.RegisterAction("do", HandleAction),
            TextAction: registration.RegisterAction("text", c => HandleText(c.Argument, c.Text)),
            Node: registration.Key);

        ActionKey = keys.Do;
        NodeKey = keys.Node;
        if (FiefdomBridge.IsAttached)
            FiefdomBridge.RegisterWindowHook();

        registration.AddKeyInput(HandleKeyInput);
        registration.Contribute(UiSlots.Overlay, frame => BuildDropdownPopup(frame, keys), order: 1008);
        registration.Contribute(UiSlots.Overlay, frame => BuildWindow(frame, keys), order: 1005);
    }

    static IEnumerable<UiMenuVerb> MenuVerbs(UiMenuContext context)
    {
        var target = context.Target.Id;
        if (target.IsNone || !LivingVoicesSystem.View.ByCharacter.TryGetValue(target, out var pv)) yield break;
        yield return new UiMenuVerb("Personality & bonds", () => OpenFor(pv.LastingId));
    }

    static IEnumerable<UiCharacterLine> CharacterPanelLines(UiCharacterContext context)
    {
        var lid = context.Character.LastingId;
        if (lid.IsNone || !LivingVoicesSystem.View.ByLastingId.TryGetValue(lid.Value, out var pv)) yield break;
        bool voiceKnown = (pv.Known & ProfileKnowledge.VoiceAndVocabulary) != 0;
        bool baseKnown = (pv.Known & ProfileKnowledge.BasePersonality) != 0;
        bool axesKnown = (pv.Known & ProfileKnowledge.AxesAndValues) != 0;
        string moodPart = pv.Mood == MoodKind.Steady ? "" : $" ({LvText.T(PersonalityProfile.MoodLabel(pv.Mood))})";
        string leaderPart = pv.EffectiveRank == RankTier.Leader ? $" [{LvText.T("Leader")}]" : "";
        string voiceVal = (voiceKnown ? LvText.T(PersonalityProfile.VoiceLabel(pv.Voice)) : LvText.T("Unknown")) + moodPart + leaderPart;
        string voiceTip = axesKnown
            ? LvText.T("Warmth {1}, Boldness {2}, Pride {3}, Cadence {4}. Right-click -> Personality & bonds to inspect.",
                Signed(pv.Warmth), Signed(pv.Boldness), Signed(pv.Pride), Signed(pv.Cadence))
            : LvText.T("Uncovered through dialogue exchanges. Right-click -> Personality & bonds to inspect or reveal.");
        yield return new UiCharacterLine(LvText.T("Voice"), voiceVal, Tooltip: voiceTip);
        yield return new UiCharacterLine(LvText.T("Personality"), LvText.T(baseKnown ? StockPersonality.NameOf(pv.BasePersonality) : "Unknown"),
            Tooltip: LvText.T(baseKnown
                ? "Kenshi's own personality for this character, uncovered through conversation."
                : "Hidden until uncovered through dialogue exchanges (or revealed in Personality & bonds)."));
    }

    internal static void Send(SimCommand cmd)
    {
        if (LivingVoicesSystem.Context is { } ctx) ctx.Enqueue(cmd with { Tick = ctx.Tick });
    }

    static Vector2 ClampWindowPos(Vector2 pos, float winW, float winH, float viewW, float viewH)
    {
        float minX = -(winW - 120f);
        float maxX = Math.Max(minX, viewW - 120f);
        float maxY = Math.Max(0f, viewH - 44f);
        return new Vector2(Math.Clamp(pos.X, minX, maxX), Math.Clamp(pos.Y, 0f, maxY));
    }

    static void HandleText(string argument, string text)
    {
        string clean = (text ?? "").Replace("\r", "").Replace("\n", "");
        if (clean.Length > 40) clean = clean[..40];
        if (argument == "roster-search") s_rosterSearch = clean;
        else if (argument == "dd-search" && s_dropdown is not null) s_dropdown.Query = clean;
    }

    static void HandleAction(UiActionContext context)
    {
        string argument = context.Argument ?? "";
        if (argument == "win-drag")
        {
            var viewRect = LayoutView(context.Frame);
            switch (context.Kind)
            {
                case UiEventKind.Press:
                    CloseDropdown();
                    s_dragOrigin = s_winPos ?? s_lastWinDefault;
                    break;
                case UiEventKind.Drag:
                    var origin = s_dragOrigin ??= (s_winPos ?? s_lastWinDefault);
                    var moved = origin + (context.Position - context.Start) / G;
                    s_winPos = ClampWindowPos(moved, s_lastWinW, s_lastWinH, viewRect.Width, viewRect.Height);
                    break;
                case UiEventKind.Release:
                    s_dragOrigin = null;
                    break;
            }
            return;
        }

        int colon = argument.IndexOf(':');
        string verb = colon < 0 ? argument : argument[..colon];
        string value = colon < 0 ? "" : argument[(colon + 1)..];
        var view = LivingVoicesSystem.View;

        switch (verb)
        {
            case "close":
                Close();
                break;
            case "dd-close":
                CloseDropdown();
                break;
            case "dd-clear-q":
                if (s_dropdown is not null) { s_dropdown.Query = ""; s_dropdown.Gen++; }
                break;
            case "dd-pick":
                if (s_dropdown is { } dd)
                {
                    CloseDropdown();
                    dd.OnPick(view, value);
                }
                break;
            case "toptab":
                s_topTab = value == "1" ? 1 : 0;
                CloseDropdown();
                break;
            case "subtab":
                if (int.TryParse(value, out int st)) s_subTab = Math.Clamp(st, 0, 2);
                CloseDropdown();
                break;
            case "rfilter":
                if (int.TryParse(value, out int rf))
                {
                    s_rosterFilter = Math.Clamp(rf, 0, 3);
                    s_rosterFilterInitialized = true;
                }
                break;
            case "rclear":
                s_rosterSearch = "";
                s_rosterSearchGen++;
                break;
            case "follow":
                s_followSelection = !s_followSelection;
                break;
            case "sandbox":
                s_sandboxOpen = !s_sandboxOpen;
                break;
            case "log-focus":
                s_chatterFocusOnly = !s_chatterFocusOnly;
                break;
            case "log-trace":
                s_chatterShowTraces = !s_chatterShowTraces;
                break;
            case "bonds-mates":
                s_bondsSquadmatesOnly = !s_bondsSquadmatesOnly;
                break;
            case "bonds-fallen":
                s_bondsHideFallen = !s_bondsHideFallen;
                break;
            case "focus":
                if (ulong.TryParse(value, out ulong lid) && lid != 0)
                {
                    s_focusLastingId = lid;
                    s_topTab = 0;
                    s_open = true;
                    CloseDropdown();
                }
                break;
            case "reveal":
                if (ulong.TryParse(value, out ulong revealLid) && revealLid != 0)
                    Send(new RevealCharacterTraitsCommand(revealLid) { Tick = 0 });
                break;
            case "speak":
                if (int.TryParse(value, out int topicIdx) && view.ByLastingId.TryGetValue(s_focusLastingId, out var pv))
                    Send(new TriggerBanterCommand(pv.Id, (DialogueTopic)topicIdx) { Tick = 0 });
                break;
            case "migrate":
                Send(new ApplyPresetMigrationCommand(value == "apply") { Tick = 0 });
                break;
            case "unkin":
            {
                int sep = value.IndexOf(':');
                if (sep > 0 && ulong.TryParse(value[..sep], out ulong a) && ulong.TryParse(value[(sep + 1)..], out ulong b))
                    Send(new RemoveKinLinkCommand(a, b) { Tick = 0 });
                break;
            }
            case "rom-nudge":
            case "rom-cool":
            case "rom-break":
            case "rom-marry":
            {
                int sep = value.IndexOf(':');
                if (sep > 0 && ulong.TryParse(value[..sep], out ulong a) && ulong.TryParse(value[(sep + 1)..], out ulong b))
                {
                    var kind = verb switch
                    {
                        "rom-nudge" => RomanceCommandKind.NudgeTogether,
                        "rom-cool" => RomanceCommandKind.CoolOff,
                        "rom-marry" => RomanceCommandKind.SetSpouses,
                        _ => RomanceCommandKind.BreakApart,
                    };
                    Send(new RomanceActionCommand(a, b, kind) { Tick = 0 });
                }
                break;
            }
            case "dd-rank":
                if (ulong.TryParse(value, out ulong rankLid))
                    OpenRankDropdown(rankLid);
                break;
            case "dd-sqrank":
                if (ulong.TryParse(value, out ulong sqLid))
                    OpenSquadRankDropdown(sqLid);
                break;
            case "dd-facrank":
                if (ulong.TryParse(value, out ulong facLid))
                    OpenFactionRankDropdown(facLid);
                break;
            case "dd-addkin":
                if (ulong.TryParse(value, out ulong actorLid))
                    OpenAddKinTargetDropdown(actorLid);
                break;
            case "dd-rommode":
                OpenRomanceModeDropdown();
                break;
            case "dd-rompref":
                if (ulong.TryParse(value, out ulong prefLid))
                    OpenRomancePrefDropdown(prefLid);
                break;
            case "dd-romstage":
            case "dd-bondcfg":
            {
                int sep = value.IndexOf(':');
                if (sep > 0 && ulong.TryParse(value[..sep], out ulong a) && ulong.TryParse(value[(sep + 1)..], out ulong b))
                    OpenConfigureRelationshipDropdown(a, b);
                break;
            }
            case "dd-romcouple":
            case "dd-bondtarget":
                if (ulong.TryParse(value, out ulong coupleActor))
                    OpenAddBondTargetDropdown(coupleActor);
                break;
        }
    }

    #region Dropdown Builders

    static void OpenRankDropdown(ulong lid)
    {
        OpenDropdown($"rank:{lid}", LvText.T("Choose Personal Rank"), 440f,
            v =>
            {
                if (!v.ByLastingId.TryGetValue(lid, out var p)) return [];
                return
                [
                    new(nameof(RankTier.Auto), LvText.T("Auto ({1})", LvText.T(PersonalityProfile.RankLabel(p.EffectiveRank))),
                        LvText.T("Inherit from Squad default, Faction default, or role"), Selected: p.Rank == RankTier.Auto),
                    new(nameof(RankTier.Leader), LvText.T("Leader"),
                        LvText.T("Sovereign leader: no subordinate commands, lectures, or chides them; co-leaders speak as equals"), Selected: p.Rank == RankTier.Leader),
                    new(nameof(RankTier.Commander), LvText.T("Commander"),
                        LvText.T("Senior field commander below sovereign Leader"), Selected: p.Rank == RankTier.Commander),
                    new(nameof(RankTier.Officer), LvText.T("Officer"),
                        LvText.T("Squad officer or veteran sergeant"), Selected: p.Rank == RankTier.Officer),
                    new(nameof(RankTier.Member), LvText.T("Member"),
                        LvText.T("Full standing member"), Selected: p.Rank == RankTier.Member),
                    new(nameof(RankTier.Recruit), LvText.T("Recruit"),
                        LvText.T("Junior member or new hand"), Selected: p.Rank == RankTier.Recruit),
                    new(nameof(RankTier.Slave), LvText.T("Slave"),
                        LvText.T("Subordinate slave rank"), Selected: p.Rank == RankTier.Slave),
                ];
            },
            (v, picked) =>
            {
                if (v.ByLastingId.TryGetValue(lid, out var p) && Enum.TryParse<RankTier>(picked, out var rk))
                    Send(new SetRankCommand(p.Id, rk, lid) { Tick = 0 });
            });
    }

    static void OpenSquadRankDropdown(ulong lid)
    {
        OpenDropdown($"sqrank:{lid}", LvText.T("Squad Default Rank"), 430f,
            v =>
            {
                if (!v.ByLastingId.TryGetValue(lid, out var p) || p.SquadId < 0) return [];
                return BuildBaseRankOptions(p.SquadBaseRank);
            },
            (v, picked) =>
            {
                if (v.ByLastingId.TryGetValue(lid, out var p) && p.SquadId >= 0 && Enum.TryParse<RankTier>(picked, out var rk))
                    Send(new SetSquadBaseRankCommand(p.SquadId, rk) { Tick = 0 });
            });
    }

    static void OpenFactionRankDropdown(ulong lid)
    {
        OpenDropdown($"facrank:{lid}", LvText.T("Faction Default Rank"), 430f,
            v =>
            {
                if (!v.ByLastingId.TryGetValue(lid, out var p) || p.Faction < 0) return [];
                return BuildBaseRankOptions(p.FactionBaseRank);
            },
            (v, picked) =>
            {
                if (v.ByLastingId.TryGetValue(lid, out var p) && p.Faction >= 0 && Enum.TryParse<RankTier>(picked, out var rk))
                    Send(new SetFactionBaseRankCommand(p.Faction, rk) { Tick = 0 });
            });
    }

    static IReadOnlyList<DropdownOption> BuildBaseRankOptions(RankTier current) =>
    [
        new(nameof(RankTier.Auto), LvText.T("Auto"), LvText.T("Infer naturally (Leader is personal-only, never a mass default)"), Selected: current == RankTier.Auto),
        new(nameof(RankTier.Commander), LvText.T("Commander"), LvText.T("Senior commanders by default"), Selected: current == RankTier.Commander),
        new(nameof(RankTier.Officer), LvText.T("Officer"), LvText.T("Officers by default"), Selected: current == RankTier.Officer),
        new(nameof(RankTier.Member), LvText.T("Member"), LvText.T("Full members by default"), Selected: current == RankTier.Member),
        new(nameof(RankTier.Recruit), LvText.T("Recruit"), LvText.T("Junior recruits by default"), Selected: current == RankTier.Recruit),
        new(nameof(RankTier.Slave), LvText.T("Slave"), LvText.T("Slaves by default"), Selected: current == RankTier.Slave),
    ];

    static void OpenAddKinTargetDropdown(ulong actorLid)
    {
        OpenDropdown($"addkin-tgt:{actorLid}", LvText.T("Pick Character to Link"), 420f,
            v =>
            {
                if (!v.ByLastingId.TryGetValue(actorLid, out var actor) || !CanEditCharacter(v, actor)) return [];
                var alreadyLinked = actor.KinList.Select(static k => k.TargetId).ToHashSet();
                var list = new List<DropdownOption>();
                foreach (var p in SortedRoster(v, v.ByLastingId.Values))
                {
                    if (p.LastingId == actorLid || p.SpeciesModel == SpeciesKinModel.None) continue;
                    if (!CanLinkTarget(v, p)) continue;
                    // Relatives and mentors already linked to this character sit on the Family & Kin tab behind this popup.
                    if (alreadyLinked.Contains(p.LastingId)) continue;
                    string sub = $"{LvText.T(p.SpeciesLabel)} · {LvText.T(PersonalityProfile.VoiceLabel(p.Voice))}";
                    string grp = IsOwnRosterFaction(v, p) && !p.IsTownResident ? LvText.T("Your Squads")
                        : IsOwnRosterFaction(v, p) && p.IsTownResident ? LvText.T("Townspeople")
                        : LvText.T("Other Named Characters");
                    list.Add(new DropdownOption(p.LastingId.ToString(CultureInfo.InvariantCulture), p.Name, sub, grp));
                }
                return list;
            },
            (v, picked) =>
            {
                if (ulong.TryParse(picked, out ulong targetLid) && targetLid != 0)
                    OpenAddKinActionDropdown(actorLid, targetLid);
            },
            showSearch: true);
    }

    static void OpenAddKinActionDropdown(ulong actorLid, ulong targetLid)
    {
        OpenDropdown($"addkin-act:{actorLid}:{targetLid}", LvText.T("Choose Family or Mentor Tie"), 450f,
            v =>
            {
                if (!v.ByLastingId.TryGetValue(actorLid, out var a) || !v.ByLastingId.TryGetValue(targetLid, out var b))
                    return [];
                var spA = new SpeciesInfo(a.SpeciesGroupId, a.SpeciesLabel, a.SpeciesModel, a.SpeciesModel == SpeciesKinModel.Lineage, a.NatalTerm);
                var spB = new SpeciesInfo(b.SpeciesGroupId, b.SpeciesLabel, b.SpeciesModel, b.SpeciesModel == SpeciesKinModel.Lineage, b.NatalTerm);

                var opts = new List<DropdownOption>();
                if (SpeciesInfo.CanShareBloodLineage(in spA, in spB))
                {
                    string bloodGrp = LvText.T("Blood Family ({1})", LvText.T(a.SpeciesLabel));
                    opts.Add(new(nameof(KinLinkAction.BloodSibling),
                        LvText.T("Siblings (brother / sister)"),
                        LvText.T("{1} and {2} share parents (creates unseen parents if needed)", a.Name, b.Name), bloodGrp));
                    opts.Add(new(nameof(KinLinkAction.BloodParentOfTarget),
                        LvText.T("{1} is parent of {2}", a.Name, b.Name),
                        LvText.T("Biological parent and child"), bloodGrp));
                    opts.Add(new(nameof(KinLinkAction.BloodChildOfTarget),
                        LvText.T("{1} is child of {2}", a.Name, b.Name),
                        LvText.T("Biological child and parent"), bloodGrp));
                    opts.Add(new(nameof(KinLinkAction.BloodCousin),
                        LvText.T("First cousins"),
                        LvText.T("Links their parent branches as siblings in the family tree"), bloodGrp));
                }

                if (SpeciesInfo.CanShareClutch(in spA, in spB))
                {
                    string term = string.IsNullOrWhiteSpace(a.NatalTerm) ? "Clutchmate" : a.NatalTerm;
                    opts.Add(new(nameof(KinLinkAction.Clutchmate),
                        LvText.T(term),
                        LvText.T("{1} and {2} were born of the same hive clutch", a.Name, b.Name),
                        LvText.T("Clutch Kin")));
                }

                string adoptGrp = LvText.T("Adoption & Marriage");
                if (SpeciesInfo.CanAdopt(in spA, in spB))
                {
                    opts.Add(new(nameof(KinLinkAction.AdoptiveParentOfTarget),
                        LvText.T("{1} adopted {2} (parent)", a.Name, b.Name),
                        LvText.T("Adoptive parent and child (works across all species, including robots)"), adoptGrp));
                    opts.Add(new(nameof(KinLinkAction.AdoptiveChildOfTarget),
                        LvText.T("{1} was adopted by {2} (child)", a.Name, b.Name),
                        LvText.T("Adoptive child and parent"), adoptGrp));
                    opts.Add(new(nameof(KinLinkAction.AdoptiveSibling),
                        LvText.T("Adoptive siblings"),
                        LvText.T("Raised together as siblings by adoption"), adoptGrp));
                }
                if (SpeciesInfo.CanRomance(in spA, in spB, organic: false)
                    && !a.RomanceLocked && !b.RomanceLocked
                    && a.RomancePref != RomancePreference.NotInterested
                    && b.RomancePref != RomancePreference.NotInterested)
                {
                    opts.Add(new(nameof(KinLinkAction.Spouse),
                        LvText.T("Married spouses"),
                        LvText.T("Marries {1} and {2} and links their relatives as in-laws", a.Name, b.Name), adoptGrp));
                }

                string foundGrp = LvText.T("Found Family & Mentorship");
                opts.Add(new(nameof(KinLinkAction.SwornSibling),
                    LvText.T("Sworn siblings (oath-bound)"),
                    LvText.T("Lifelong found-family sibling oath across any species"), foundGrp));
                opts.Add(new(nameof(KinLinkAction.MentorOfTarget),
                    LvText.T("{1} mentors {2}", a.Name, b.Name),
                    LvText.T("{1} is mentor; {2} is apprentice", a.Name, b.Name), foundGrp));
                opts.Add(new(nameof(KinLinkAction.ApprenticeOfTarget),
                    LvText.T("{1} is apprentice of {2}", a.Name, b.Name),
                    LvText.T("{2} is mentor; {1} is apprentice", a.Name, b.Name), foundGrp));
                return opts;
            },
            (_, picked) =>
            {
                if (Enum.TryParse<KinLinkAction>(picked, out var act))
                    Send(new SetKinLinkCommand(actorLid, targetLid, act) { Tick = 0 });
            });
    }

    static void OpenRomanceModeDropdown()
    {
        OpenDropdown("rom-mode", LvText.T("Romance Mechanics (Opt-In)"), 420f,
            v =>
            [
                new(nameof(RomanceMode.Off), LvText.T("Off (default)"),
                    LvText.T("No romance controls or courtship; bonds stay strictly platonic"), Selected: v.RomanceMode == RomanceMode.Off),
                new(nameof(RomanceMode.PlayerNudgedOnly), LvText.T("Player-nudged only"),
                    LvText.T("Characters never start dating or break up unless you nudge or configure them"), Selected: v.RomanceMode == RomanceMode.PlayerNudgedOnly),
                new(nameof(RomanceMode.OrganicAndNudged), LvText.T("Organic & player-nudged"),
                    LvText.T("Deeply bonded compatible pairs can spark courtship naturally, plus player nudges"), Selected: v.RomanceMode == RomanceMode.OrganicAndNudged),
            ],
            (_, picked) =>
            {
                if (Enum.TryParse<RomanceMode>(picked, out var m))
                    Send(new SetRomanceModeCommand(m) { Tick = 0 });
            });
    }

    static void OpenRomancePrefDropdown(ulong lid)
    {
        OpenDropdown($"rompref:{lid}", LvText.T("Romance Availability"), 340f,
            v =>
            {
                var cur = v.ByLastingId.TryGetValue(lid, out var p) ? p.RomancePref : RomancePreference.OpenAny;
                return
                [
                    new(nameof(RomancePreference.OpenAny), LvText.T("Open (any)"), LvText.T("Eligible with men, women, or single-sex races"), Selected: cur == RomancePreference.OpenAny),
                    new(nameof(RomancePreference.Men), LvText.T("Men"), LvText.T("Interested in men only"), Selected: cur == RomancePreference.Men),
                    new(nameof(RomancePreference.Women), LvText.T("Women"), LvText.T("Interested in women only"), Selected: cur == RomancePreference.Women),
                    new(nameof(RomancePreference.NotInterested), LvText.T("Not interested"), LvText.T("Strictly platonic; never enters courtship"), Selected: cur == RomancePreference.NotInterested),
                ];
            },
            (_, picked) =>
            {
                if (Enum.TryParse<RomancePreference>(picked, out var pref))
                    Send(new SetRomancePreferenceCommand(lid, pref) { Tick = 0 });
            });
    }

    static bool PairEligibleForRomanceMenu(CharacterProfileView actor, CharacterProfileView? target, BondView? existingBond)
    {
        if (existingBond is { Romance: RomanceStage.Courting or RomanceStage.Partners or RomanceStage.Spouses or RomanceStage.ExAmicable or RomanceStage.ExBitter })
            return true;
        if (existingBond is { BlocksRomance: true }) return false;
        if (actor.KinList.Any(k => k.TargetId == (target?.LastingId ?? existingBond?.TargetId ?? 0))) return false;
        if (actor.RomanceLocked || actor.SpeciesModel is SpeciesKinModel.Synthetic or SpeciesKinModel.None) return false;
        if (actor.RomancePref == RomancePreference.NotInterested) return false;
        if (target is null) return false;
        if (target.RomanceLocked || target.SpeciesModel is SpeciesKinModel.Synthetic or SpeciesKinModel.None) return false;
        if (target.RomancePref == RomancePreference.NotInterested) return false;
        return true;
    }

    static void OpenConfigureRelationshipDropdown(ulong actorLid, ulong targetLid)
    {
        OpenDropdown($"bondcfg:{actorLid}:{targetLid}", LvText.T("Configure Relationship"), 450f,
            v =>
            {
                if (!v.ByLastingId.TryGetValue(actorLid, out var actor)) return [];
                v.ByLastingId.TryGetValue(targetLid, out var target);
                string nameB = target?.Name ?? "";
                var existing = actor.Bonds.FirstOrDefault(b => b.TargetId == targetLid);
                var curStanding = existing?.Standing ?? SocialStanding.None;
                var curRomance = existing?.Romance ?? RomanceStage.None;

                string standGrp = LvText.T("Personal Standing");
                var opts = new List<DropdownOption>(14)
                {
                    new($"preset:{nameof(BondPresetKind.CloseFriends)}", LvText.T("Close Friends"),
                        LvText.T("Deep warmth, trust, and old-road loyalty"), standGrp, Selected: curStanding == SocialStanding.CloseFriend),
                    new($"preset:{nameof(BondPresetKind.Friends)}", LvText.T("Friends"),
                        LvText.T("Warm, trusting camaraderie"), standGrp, Selected: curStanding == SocialStanding.Friend),
                    new($"preset:{nameof(BondPresetKind.TrustedComrades)}", LvText.T("Trusted Comrades"),
                        LvText.T("High professional trust and respect without personal warmth"), standGrp, Selected: curStanding == SocialStanding.TrustedComrade),
                    new($"preset:{nameof(BondPresetKind.FriendlyRivals)}", LvText.T("Friendly Rivals"),
                        LvText.T("Competitive score-keeping and strong mutual respect"), standGrp, Selected: curStanding == SocialStanding.FriendlyRival),
                    new($"preset:{nameof(BondPresetKind.BitterRivals)}", LvText.T("Bitter Rivals"),
                        LvText.T("Cold personal dislike paired with grudging respect for their skill"), standGrp, Selected: curStanding == SocialStanding.BitterRival),
                    new($"preset:{nameof(BondPresetKind.BitterEnemies)}", LvText.T("Bitter Enemies"),
                        LvText.T("Deep hostility, distrust, and sharp friction"), standGrp, Selected: curStanding == SocialStanding.BitterEnemy),
                    new($"preset:{nameof(BondPresetKind.NeutralAcquaintances)}", LvText.T("Neutral Acquaintances (reset)"),
                        LvText.T("Reset scores and clear grudges back to a clean slate"), standGrp, Selected: existing is not null && curStanding == SocialStanding.None && curRomance == RomanceStage.None),
                };

                if (v.RomanceMode != RomanceMode.Off && PairEligibleForRomanceMenu(actor, target, existing))
                {
                    string romGrp = LvText.T("Romance & History");
                    opts.Add(new($"rom:{nameof(RomanceCommandKind.NudgeTogether)}", LvText.T("Nudge together (in-play)"),
                        LvText.T("Encourage them to pair up naturally as warmth grows"), romGrp, Selected: existing?.Nudged == true && curRomance == RomanceStage.None));
                    opts.Add(new($"rom:{nameof(RomanceCommandKind.SetCourting)}", LvText.T("Set as Courting"),
                        LvText.T("Active courtship with {1}", nameB), romGrp, Selected: curRomance == RomanceStage.Courting));
                    opts.Add(new($"rom:{nameof(RomanceCommandKind.SetPartners)}", LvText.T("Set as Partners"),
                        LvText.T("Committed partnership with {1}", nameB), romGrp, Selected: curRomance == RomanceStage.Partners));
                    opts.Add(new($"rom:{nameof(RomanceCommandKind.SetSpouses)}", LvText.T("Set as Married Spouses"),
                        LvText.T("Marry them and connect their family trees as in-laws"), romGrp, Selected: curRomance == RomanceStage.Spouses));
                    opts.Add(new($"rom:{nameof(RomanceCommandKind.SetExAmicable)}", LvText.T("Set as Amicable Exes"),
                        LvText.T("Former partners who parted on decent terms"), romGrp, Selected: curRomance == RomanceStage.ExAmicable));
                    opts.Add(new($"rom:{nameof(RomanceCommandKind.SetExBitter)}", LvText.T("Set as Bitter Exes"),
                        LvText.T("Former partners with unresolved breakup friction"), romGrp, Selected: curRomance == RomanceStage.ExBitter));
                    if (curRomance != RomanceStage.None || existing?.Nudged == true)
                    {
                        opts.Add(new($"rom:{nameof(RomanceCommandKind.CoolOff)}", LvText.T("Clear romantic status"),
                            LvText.T("Step back to a strictly non-romantic bond"), romGrp));
                    }
                }

                return opts;
            },
            (_, picked) =>
            {
                if (picked.StartsWith("preset:", StringComparison.Ordinal)
                    && Enum.TryParse<BondPresetKind>(picked["preset:".Length..], out var preset))
                {
                    Send(new SetBondPresetCommand(actorLid, targetLid, preset) { Tick = 0 });
                }
                else if (picked.StartsWith("rom:", StringComparison.Ordinal)
                    && Enum.TryParse<RomanceCommandKind>(picked["rom:".Length..], out var act))
                {
                    Send(new RomanceActionCommand(actorLid, targetLid, act) { Tick = 0 });
                }
            });
    }

    static void OpenAddBondTargetDropdown(ulong actorLid)
    {
        OpenDropdown($"bondtarget:{actorLid}", LvText.T("Pick Character for Relationship"), 430f,
            v =>
            {
                if (!v.ByLastingId.TryGetValue(actorLid, out var actor) || !CanEditCharacter(v, actor)) return [];
                var bondByTarget = actor.Bonds.ToDictionary(static b => b.TargetId);
                var kinByTarget = actor.KinList.ToDictionary(static k => k.TargetId, static k => k.Label);
                var opts = new List<DropdownOption>();
                foreach (var p in SortedRoster(v, v.ByLastingId.Values))
                {
                    if (p.LastingId == actorLid) continue;
                    if (!CanLinkTarget(v, p)) continue;
                    var subParts = new List<string>(4) { LvText.T(p.SpeciesLabel), LvText.T(PersonalityProfile.VoiceLabel(p.Voice)) };
                    if (kinByTarget.TryGetValue(p.LastingId, out string? kl) && kl.Length > 0)
                        subParts.Add(LvText.KinLabel(kl));
                    if (bondByTarget.TryGetValue(p.LastingId, out var eb))
                    {
                        if (eb.Romance != RomanceStage.None && (v.RomanceMode != RomanceMode.Off || eb.Romance == RomanceStage.Spouses))
                            subParts.Add(LvText.T(LivingVoicesSystem.RomanceStageLabel(eb.Romance)));
                        if (eb.Standing != SocialStanding.None)
                            subParts.Add(LvText.T(BondRecord.StandingLabel(eb.Standing)));
                    }
                    string grp = IsOwnRosterFaction(v, p) && !p.IsTownResident ? LvText.T("Your Squads")
                        : IsOwnRosterFaction(v, p) && p.IsTownResident ? LvText.T("Townspeople")
                        : LvText.T("Other Named Characters");
                    opts.Add(new DropdownOption(p.LastingId.ToString(CultureInfo.InvariantCulture), p.Name, string.Join(" · ", subParts), grp));
                }
                return opts;
            },
            (_, picked) =>
            {
                if (ulong.TryParse(picked, out ulong targetLid) && targetLid != 0)
                    OpenConfigureRelationshipDropdown(actorLid, targetLid);
            },
            showSearch: true);
    }

    #endregion

    #region Main Window & Migration Prompt

    static UiNode BuildDropdownPopup(UiFrameContext frame, Keys keys)
    {
        var hidden = new UiNode(keys.Node("dd-root")) { Visible = false, Pickable = false, Layer = UiOverlayLayer.Popup };
        if (!s_open || s_dropdown is not { } dd) return hidden;

        var view = LivingVoicesSystem.View;
        var all = dd.BuildOptions(view);
        string q = (dd.Query ?? "").Trim();
        var filtered = q.Length == 0
            ? all
            : all.Where(o => o.Label.Contains(q, StringComparison.OrdinalIgnoreCase)
                || o.SubLabel.Contains(q, StringComparison.OrdinalIgnoreCase)
                || o.Group.Contains(q, StringComparison.OrdinalIgnoreCase)).ToList();

        bool showSearch = dd.ShowSearch || all.Count >= 7;
        int groups = 0;
        string lastG = "";
        for (int i = 0; i < filtered.Count; i++)
            if (filtered[i].Group.Length > 0 && filtered[i].Group != lastG) { groups++; lastG = filtered[i].Group; }

        float listH = Math.Max(36f, filtered.Count * 38f + groups * 22f + 8f);
        float chromeH = 38f + (showSearch ? 30f : 4f) + 12f;
        var vr = LayoutView(frame);
        float w = Math.Min(dd.Width, Math.Max(260f, vr.Width - 24f));
        float h = Math.Min(Math.Min(560f, chromeH + listH), Math.Max(180f, vr.Height - 28f));
        float x = Math.Max(12f, MathF.Floor((vr.Width - w) * 0.5f));
        float y = Math.Max(18f, MathF.Floor((vr.Height - h) * 0.5f));

        var root = new UiNode(keys.Node("dd-root")) { Placement = P(vr.Width, vr.Height, 0f, 0f), Layer = UiOverlayLayer.Popup };
        root.Children.Add(new UiNode(keys.Node("dd-backdrop"), UiNodeKind.Button)
        {
            Placement = P(vr.Width, vr.Height, 0f, 0f), Style = keys.Backdrop, Action = keys.Do, Argument = "dd-close",
        });

        var box = new UiNode(keys.Node("dd-box")) { Placement = P(w, h, x, y), Style = keys.Panel };
        var hdr = new UiNode(keys.Node("dd-hdr")) { Placement = P(w - 12f, 30f, 6f, 6f), Style = keys.HeaderBar };
        hdr.Children.Add(new UiNode(keys.Node("dd-title"), UiNodeKind.Label)
        {
            Placement = P(w - 48f, 26f, 8f, 2f), Style = keys.SubTitle, Text = HexGold + Esc(dd.Title), Pickable = false,
        });
        hdr.Children.Add(new UiNode(keys.Node("dd-x"), UiNodeKind.Button)
        {
            Placement = P(26f, 22f, Right: 4f, Top: 4f), Style = keys.Small, Text = "X", Action = keys.Do, Argument = "dd-close",
        });
        box.Children.Add(hdr);

        float scrollTop = 40f;
        if (showSearch)
        {
            bool hasQ = q.Length > 0;
            box.Children.Add(new UiNode(keys.Node($"dd-q-{dd.Gen}"), UiNodeKind.TextBox)
            {
                Placement = P(w - (hasQ ? 46f : 16f), 24f, 8f, 40f), Style = keys.Input,
                Text = dd.Query ?? "", Action = keys.TextAction, Argument = "dd-search",
            });
            if (!hasQ)
            {
                box.Children.Add(new UiNode(keys.Node("dd-q-hint"), UiNodeKind.Label)
                {
                    Placement = P(w - 28f, 22f, 14f, 41f), Style = keys.Note,
                    Text = LvText.T("Search..."), Pickable = false,
                });
            }
            else
            {
                box.Children.Add(new UiNode(keys.Node("dd-q-clr"), UiNodeKind.Button)
                {
                    Placement = P(24f, 24f, Right: 8f, Top: 40f), Style = keys.Small,
                    Text = "x", Action = keys.Do, Argument = "dd-clear-q",
                });
            }
            scrollTop = 68f;
        }

        var scroll = new UiNode(keys.Node("dd-scroll"), UiNodeKind.ScrollView)
        {
            Placement = P(w - 16f, h - scrollTop - 8f, 8f, scrollTop),
            Flow = UiFlow.Column, Gap = Px(2f), Padding = Px(2f), ScrollBar = true, ScrollStep = Px(28f),
        };
        if (filtered.Count == 0)
        {
            scroll.Children.Add(new UiNode(keys.Node("dd-empty"), UiNodeKind.Label)
            {
                Placement = P(UiLength.Fill, 26f), Style = keys.Note, Text = "  " + LvText.T("No matching choices."),
            });
        }
        else
        {
            string curGrp = "";
            for (int i = 0; i < filtered.Count; i++)
            {
                var opt = filtered[i];
                if (opt.Group.Length > 0 && opt.Group != curGrp)
                {
                    curGrp = opt.Group;
                    scroll.Children.Add(new UiNode(keys.Node($"dd-grp-{i}"), UiNodeKind.Label)
                    {
                        Placement = P(UiLength.Fill, 20f), Style = keys.GroupHead, Text = Esc(curGrp),
                    });
                }
                float rowH = opt.SubLabel.Length > 0 ? 36f : 26f;
                var row = new UiNode(keys.Node($"dd-opt-{i}"), UiNodeKind.Button)
                {
                    Placement = P(UiLength.Fill, rowH),
                    Style = opt.Selected ? keys.RowBtnSelected : keys.RowBtn,
                    Action = keys.Do, Argument = $"dd-pick:{opt.Key}",
                };
                int maxLabelCols = Math.Max(22, (int)((w - 52f) / 6.8f));
                int maxSubCols = Math.Max(26, (int)((w - 56f) / 6.4f));
                string mark = opt.Selected ? $"{HexGold}* " : "";
                row.Children.Add(new UiNode(keys.Node($"dd-opt-l-{i}"), UiNodeKind.Label)
                {
                    Placement = P(new UiLength(-12f, 1f), 18f, 8f, 2f),
                    Style = keys.Text,
                    Text = $"{mark}{HexBright}{Esc(FitChars(opt.Label, maxLabelCols))}",
                    Pickable = false,
                });
                if (opt.SubLabel.Length > 0)
                {
                    row.Children.Add(new UiNode(keys.Node($"dd-opt-s-{i}"), UiNodeKind.Label)
                    {
                        Placement = P(new UiLength(-16f, 1f), 16f, 12f, 19f),
                        Style = keys.Note,
                        Text = Esc(FitChars(opt.SubLabel, maxSubCols)),
                        Pickable = false,
                    });
                }
                scroll.Children.Add(row);
            }
        }
        box.Children.Add(scroll);
        root.Children.Add(box);
        return root;
    }

    static UiNode BuildMigrationPrompt(UiFrameContext frame, Keys keys, MigrationPromptView mig)
    {
        const float winW = 520f, winH = 260f;
        var vr = LayoutView(frame);
        float left = Math.Max(8f, (vr.Width - winW) * 0.5f);
        float top = Math.Max(8f, (vr.Height - winH) * 0.5f);

        var root = new UiNode(keys.Node("mig-root")) { Placement = P(vr.Width, vr.Height, 0f, 0f), Pickable = false, Layer = UiOverlayLayer.Popup };
        var panel = new UiNode(keys.Node("mig-panel")) { Placement = P(winW, winH, left, top), Style = keys.Panel };

        var header = new UiNode(keys.Node("mig-header")) { Placement = P(winW - 16f, 34f, 8f, 8f), Style = keys.HeaderBar };
        header.Children.Add(new UiNode(keys.Node("mig-title"), UiNodeKind.Label)
        {
            Placement = P(winW - 36f, 26f, 10f, 4f), Style = keys.TitleLeft,
            Text = HexGold + LvText.T("Living Voices - Update Saved Characters?"),
        });
        panel.Children.Add(header);

        var parts = new List<string>(2);
        if (mig.SilentRaceCount > 0)
            parts.Add(LvText.P("{1} non-speaking character (Fogmen, Fishmen, or Hive Queens) will be silenced.",
                "{1} non-speaking characters (Fogmen, Fishmen, or Hive Queens) will be silenced.", mig.SilentRaceCount, mig.SilentRaceCount));
        if (mig.PresetNames.Count > 0)
        {
            string sample = mig.PresetNames.Count <= 6
                ? string.Join(", ", mig.PresetNames)
                : LvText.T("{1}, and {2} more", string.Join(", ", mig.PresetNames.Take(6)), mig.PresetNames.Count - 6);
            parts.Add(LvText.P("{1} unique character has updated in-character presets ({2}).",
                "{1} unique characters have updated in-character presets ({2}).", mig.PresetNames.Count, mig.PresetNames.Count, sample));
        }

        string bodyText = string.Join(" ", parts)
            + " " + LvText.T("Previous manual voice or trait edits on these characters will be reset to match. Patch these characters now?");
        var lines = WrapWords(bodyText, 64, 64);
        float y = 54f;
        for (int i = 0; i < lines.Count && i < 6; i++)
        {
            panel.Children.Add(new UiNode(keys.Node($"mig-line-{i}"), UiNodeKind.Label)
            {
                Placement = P(winW - 32f, 20f, 16f, y), Style = keys.Text, Text = lines[i],
            });
            y += 22f;
        }

        int total = mig.SilentRaceCount + mig.PresetNames.Count;
        panel.Children.Add(new UiNode(keys.Node("mig-apply"), UiNodeKind.Button)
        {
            Placement = P(220f, 32f, 28f, winH - 48f), Style = keys.SmallChosen,
            Text = LvText.T("Patch characters ({1})", total), Action = keys.Do, Argument = "migrate:apply",
        });
        panel.Children.Add(new UiNode(keys.Node("mig-keep"), UiNodeKind.Button)
        {
            Placement = P(220f, 32f, Right: 28f, Top: winH - 48f), Style = keys.Small,
            Text = LvText.T("Keep existing profiles"), Action = keys.Do, Argument = "migrate:keep",
        });

        root.Children.Add(panel);
        return root;
    }

    static UiNode BuildWindow(UiFrameContext frame, Keys keys)
    {
        var view = LivingVoicesSystem.View;
        if (view.ViewerIsHost && view.PendingMigration is { } mig)
            return BuildMigrationPrompt(frame, keys, mig);

        if (!s_open)
            return new UiNode(keys.Node("root")) { Visible = false, Pickable = false };

        // Pick sensible initial roster filter when opening for the first time.
        if (!s_rosterFilterInitialized && view.ByLastingId.Count > 0)
        {
            bool anySquad = view.ByLastingId.Values.Any(p => IsOwnRosterFaction(view, p) && !p.IsTownResident);
            s_rosterFilter = anySquad ? 0 : 3;
            s_rosterFilterInitialized = true;
        }

        CharacterProfileView? focus = s_focusLastingId != 0 && view.ByLastingId.TryGetValue(s_focusLastingId, out var found)
            ? found
            : SortedRoster(view, view.ByLastingId.Values).FirstOrDefault();
        if (focus is not null) s_focusLastingId = focus.LastingId;

        var vr = LayoutView(frame);
        float winW = Math.Min(Math.Clamp(vr.Width - 48f, 760f, 960f), Math.Max(360f, vr.Width - 16f));
        float winH = Math.Min(Math.Clamp(vr.Height - 48f, 480f, 590f), Math.Max(280f, vr.Height - 16f));
        s_lastWinW = winW;
        s_lastWinH = winH;
        s_lastWinDefault = new Vector2(Math.Max(10f, (vr.Width - winW) * 0.5f), Math.Max(10f, (vr.Height - winH) * 0.5f));
        var pos = s_winPos is { } saved ? ClampWindowPos(saved, winW, winH, vr.Width, vr.Height) : s_lastWinDefault;
        if (s_winPos.HasValue) s_winPos = pos;

        // Non-modal container on Popup layer so opening via Fiefdom's Traits -> Inspect button appears in front of Fiefdom's window.
        var panel = new UiNode(keys.Node("panel")) { Placement = P(winW, winH, pos.X, pos.Y), Style = keys.Panel, Layer = UiOverlayLayer.Popup };

        // Draggable header bar; interactive buttons are placed directly on panel above header so clicking them never starts a drag.
        const float pad = 8f, hdrH = 34f;
        var header = new UiNode(keys.Node("header"))
        {
            Placement = P(winW - pad * 2f, hdrH, pad, pad),
            Style = keys.HeaderBar,
            Action = keys.Do,
            Argument = "win-drag",
            Pointer = UiPointerEvents.Drag | UiPointerEvents.Release,
            Tooltip = LvText.T("Drag to move window"),
        };

        string followText = s_followSelection ? LvText.T("Follow: On") : LvText.T("Follow: Off");
        string charsText = LvText.T("Characters ({1})", view.ProfileCount);
        string chatterText = LvText.T("Chatter ({1})", view.ChatterLog.Count);
        float closeW = 28f;
        float chatterW = ButtonW(chatterText, 108f);
        float charsW = ButtonW(charsText, 118f);
        float followW = ButtonW(followText, 92f);
        float rightUsed = closeW + chatterW + charsW + followW + 30f;

        header.Children.Add(new UiNode(keys.Node("title"), UiNodeKind.Label)
        {
            Placement = P(Math.Max(140f, winW - pad * 2f - rightUsed), 26f, 10f, 4f),
            Style = keys.TitleLeft,
            Text = $"{HexGold}Living Voices",
            Pickable = false,
        });
        panel.Children.Add(header);

        float btnTop = pad + 5f;
        float rx = pad + 6f;
        panel.Children.Add(new UiNode(keys.Node("close"), UiNodeKind.Button)
        {
            Placement = P(closeW, 24f, Right: rx, Top: btnTop), Style = keys.Small,
            Text = "X", Tooltip = LvText.T("Close window (Esc)"), Action = keys.Do, Argument = "close",
        });
        rx += closeW + 6f;
        panel.Children.Add(new UiNode(keys.Node("top-1"), UiNodeKind.Button)
        {
            Placement = P(chatterW, 24f, Right: rx, Top: btnTop), Style = s_topTab == 1 ? keys.SmallChosen : keys.Small,
            Text = chatterText, Action = keys.Do, Argument = "toptab:1",
        });
        rx += chatterW + 5f;
        panel.Children.Add(new UiNode(keys.Node("top-0"), UiNodeKind.Button)
        {
            Placement = P(charsW, 24f, Right: rx, Top: btnTop), Style = s_topTab == 0 ? keys.SmallChosen : keys.Small,
            Text = charsText, Action = keys.Do, Argument = "toptab:0",
        });
        rx += charsW + 8f;
        panel.Children.Add(new UiNode(keys.Node("follow-btn"), UiNodeKind.Button)
        {
            Placement = P(followW, 24f, Right: rx, Top: btnTop), Style = s_followSelection ? keys.SmallChosen : keys.Small,
            Text = followText,
            Tooltip = LvText.T("When On, clicking a character in the game world automatically switches this window to them."),
            Action = keys.Do, Argument = "follow",
        });

        float bodyTop = pad + hdrH + 6f;
        float bodyH = winH - bodyTop - pad;
        if (s_topTab == 1)
        {
            BuildChatterView(panel, keys, view, focus, pad, bodyTop, winW - pad * 2f, bodyH);
        }
        else
        {
            float leftW = Math.Clamp(MathF.Floor(winW * 0.275f), 228f, 268f);
            float rightLeft = pad + leftW + 6f;
            float rightW = winW - rightLeft - pad;
            BuildRosterSidebar(panel, keys, view, focus, pad, bodyTop, leftW, bodyH);
            BuildCharacterDetailPane(panel, keys, view, focus, rightLeft, bodyTop, rightW, bodyH);
        }

        return panel;
    }

    #endregion

    #region Left Column: Searchable Roster Sidebar

    static bool IsOwnRosterFaction(LivingVoicesView view, CharacterProfileView p) =>
        (!view.Remote || view.ViewerFaction < 0) ? p.IsPlayerFaction : (p.Faction == view.ViewerFaction);

    static bool MatchesRosterFilter(LivingVoicesView view, CharacterProfileView p, int filter) => filter switch
    {
        0 => IsOwnRosterFaction(view, p) && !p.IsTownResident,
        1 => IsOwnRosterFaction(view, p) && p.IsTownResident,
        2 => !IsOwnRosterFaction(view, p),
        _ => true,
    };

    static List<CharacterProfileView> SortedRoster(LivingVoicesView view, IEnumerable<CharacterProfileView> all) =>
        all.OrderByDescending(p => IsOwnRosterFaction(view, p) && p.EffectiveRank == RankTier.Leader)
           .ThenByDescending(p => IsOwnRosterFaction(view, p) && !p.IsTownResident)
           .ThenByDescending(p => IsOwnRosterFaction(view, p) && p.IsTownResident)
           .ThenBy(static p => p.Name, StringComparer.OrdinalIgnoreCase)
           .ThenBy(static p => p.LastingId)
           .ToList();

    static void BuildRosterSidebar(UiNode panel, Keys keys, LivingVoicesView view, CharacterProfileView? focus, float x, float y, float w, float h)
    {
        var card = new UiNode(keys.Node("roster-card")) { Placement = P(w, h, x, y), Style = keys.Card };

        // Search box
        bool hasQ = s_rosterSearch.Length > 0;
        card.Children.Add(new UiNode(keys.Node($"roster-q-{s_rosterSearchGen}"), UiNodeKind.TextBox)
        {
            Placement = P(w - (hasQ ? 38f : 12f), 24f, 6f, 6f), Style = keys.Input,
            Text = s_rosterSearch, Action = keys.TextAction, Argument = "roster-search",
        });
        if (!hasQ)
        {
            card.Children.Add(new UiNode(keys.Node("roster-q-hint"), UiNodeKind.Label)
            {
                Placement = P(w - 24f, 22f, 12f, 7f), Style = keys.Note,
                Text = LvText.T("Search characters..."), Pickable = false,
            });
        }
        else
        {
            card.Children.Add(new UiNode(keys.Node("roster-q-clr"), UiNodeKind.Button)
            {
                Placement = P(22f, 24f, Right: 6f, Top: 6f), Style = keys.Small,
                Text = "x", Action = keys.Do, Argument = "rclear",
            });
        }

        // Filter pills (Squad, Town [when Fiefdom active or any town resident exists], Others, All)
        int nSquad = 0, nTown = 0, nOthers = 0;
        foreach (var p in view.ByLastingId.Values)
        {
            if (IsOwnRosterFaction(view, p) && p.IsTownResident) nTown++;
            else if (IsOwnRosterFaction(view, p)) nSquad++;
            else nOthers++;
        }
        bool showTownPill = FiefdomBridge.IsAttached || nTown > 0;
        (int Id, string Label)[] pills = showTownPill
            ? [(0, $"{LvText.T("Squad")} ({nSquad})"), (1, $"{LvText.T("Town")} ({nTown})"), (2, $"{LvText.T("Other")} ({nOthers})"), (3, LvText.T("All"))]
            : [(0, $"{LvText.T("Squad")} ({nSquad})"), (2, $"{LvText.T("Other")} ({nOthers})"), (3, $"{LvText.T("All")} ({view.ByLastingId.Count})")];

        float pillGap = 3f;
        float pillW = MathF.Floor((w - 12f - pillGap * (pills.Length - 1)) / pills.Length);
        for (int i = 0; i < pills.Length; i++)
        {
            card.Children.Add(new UiNode(keys.Node($"rpill-{pills[i].Id}"), UiNodeKind.Button)
            {
                Placement = P(pillW, 21f, 6f + i * (pillW + pillGap), 34f),
                Style = s_rosterFilter == pills[i].Id ? keys.SmallChosen : keys.Small,
                Text = pills[i].Label,
                Action = keys.Do, Argument = $"rfilter:{pills[i].Id}",
            });
        }

        var scroll = new UiNode(keys.Node("roster-scroll"), UiNodeKind.ScrollView)
        {
            Placement = P(w - 8f, h - 63f, 4f, 59f),
            Flow = UiFlow.Column, Gap = Px(2f), Padding = Px(2f), ScrollBar = true, ScrollStep = Px(28f),
        };

        string q = s_rosterSearch.Trim();
        var sorted = SortedRoster(view, view.ByLastingId.Values);
        var focusKinMap = focus?.KinList.ToDictionary(static k => k.TargetId, static k => k.Label) ?? [];

        int shown = 0;
        for (int i = 0; i < sorted.Count; i++)
        {
            var p = sorted[i];
            if (!MatchesRosterFilter(view, p, s_rosterFilter)) continue;
            string spShown = LvText.T(p.SpeciesLabel);
            string rkRaw = PersonalityProfile.RankLabel(p.EffectiveRank);
            string rkShown = LvText.T(rkRaw);
            if (q.Length > 0
                && !p.Name.Contains(q, StringComparison.OrdinalIgnoreCase)
                && !p.SpeciesLabel.Contains(q, StringComparison.OrdinalIgnoreCase)
                && !spShown.Contains(q, StringComparison.OrdinalIgnoreCase)
                && !rkRaw.Contains(q, StringComparison.OrdinalIgnoreCase)
                && !rkShown.Contains(q, StringComparison.OrdinalIgnoreCase))
                continue;

            bool isSel = focus is not null && p.LastingId == focus.LastingId;
            var row = new UiNode(keys.Node($"rrow-{p.LastingId}"), UiNodeKind.Button)
            {
                Placement = P(UiLength.Fill, 28f),
                Style = isSel ? keys.RowBtnSelected : keys.RowBtn,
                Action = keys.Do, Argument = $"focus:{p.LastingId}",
            };

            string badge = p.EffectiveRank == RankTier.Leader ? $" {HexGold}[{LvText.T("Leader")}]"
                : focusKinMap.TryGetValue(p.LastingId, out string? kl) ? $" {HexGold}[{LvText.KinLabel(kl)}]"
                : "";
            int maxNameCols = badge.Length > 0 ? 15 : 22;
            row.Children.Add(new UiNode(keys.Node($"rrow-n-{p.LastingId}"), UiNodeKind.Label)
            {
                Placement = P(new UiLength(-54f, 1f), 22f, 6f, 3f),
                Style = keys.Text,
                Text = $"{(isSel ? HexGold : HexBright)}{Esc(FitChars(p.Name, maxNameCols))}{badge}",
                Pickable = false,
            });

            bool vKnown = (p.Known & ProfileKnowledge.VoiceAndVocabulary) != 0;
            string rightTag = vKnown ? FitChars(LvText.T(PersonalityProfile.VoiceLabel(p.Voice)), 8) : "?";
            row.Children.Add(new UiNode(keys.Node($"rrow-v-{p.LastingId}"), UiNodeKind.Label)
            {
                Placement = P(50f, 22f, Right: 4f, Top: 3f),
                Style = keys.RightText,
                Text = HexDim + Esc(rightTag),
                Pickable = false,
            });

            scroll.Children.Add(row);
            shown++;
        }

        if (shown == 0)
        {
            scroll.Children.Add(new UiNode(keys.Node("roster-empty"), UiNodeKind.Label)
            {
                Placement = P(UiLength.Fill, 26f), Style = keys.Note,
                Text = "  " + LvText.T("No characters in this filter."),
            });
        }

        card.Children.Add(scroll);
        panel.Children.Add(card);
    }

    #endregion

    #region Right Column: Character Identity Header & Sub-Tabs

    static void BuildCharacterDetailPane(UiNode panel, Keys keys, LivingVoicesView view, CharacterProfileView? focus, float x, float y, float w, float h)
    {
        var card = new UiNode(keys.Node("detail-card")) { Placement = P(w, h, x, y), Style = keys.Card };
        panel.Children.Add(card);

        if (focus is null)
        {
            card.Children.Add(new UiNode(keys.Node("empty-profile"), UiNodeKind.Label)
            {
                Placement = P(w - 16f, 28f, 10f, 12f), Style = keys.Note,
                Text = LvText.T("No profiled characters yet. Let a couple of seconds pass in game."),
            });
            return;
        }

        bool voiceKnown = (focus.Known & ProfileKnowledge.VoiceAndVocabulary) != 0;
        bool baseKnown = (focus.Known & ProfileKnowledge.BasePersonality) != 0;

        // Character summary banner
        var banner = new UiNode(keys.Node("char-banner")) { Placement = P(w - 12f, 46f, 6f, 6f), Style = keys.InnerCard };
        string crown = focus.EffectiveRank == RankTier.Leader ? $"{HexGold}[{LvText.T("Leader")}] " : "";
        string voiceStr = LvText.T(voiceKnown ? PersonalityProfile.VoiceLabel(focus.Voice) : "Unknown voice");
        string baseStr = LvText.T(baseKnown ? StockPersonality.NameOf(focus.BasePersonality) : "Unknown personality");
        string moodHex = focus.Mood is MoodKind.Wounded or MoodKind.Rattled or MoodKind.Grim ? HexBad
            : focus.Mood == MoodKind.Buoyant ? HexGood : HexDim;

        banner.Children.Add(new UiNode(keys.Node("cb-name"), UiNodeKind.Label)
        {
            Placement = P(w - 170f, 22f, 8f, 3f), Style = keys.SubTitle,
            Text = $"{crown}{HexBright}{Esc(FitChars(focus.Name, 30))}  {HexGold}· {Esc(voiceStr)}",
        });
        banner.Children.Add(new UiNode(keys.Node("cb-mood"), UiNodeKind.Label)
        {
            Placement = P(150f, 20f, Right: 8f, Top: 4f), Style = keys.RightText,
            Text = $"{moodHex}{Esc(LvText.T("Mood: {1}", LvText.T(PersonalityProfile.MoodLabel(focus.Mood))))}",
        });
        string subMeta = $"{LvText.T(focus.SpeciesLabel)} · {baseStr} · {LvText.T(PersonalityProfile.CultureLabel(focus.Culture))}"
            + (focus.SquadName.Length > 0 ? $" · {focus.SquadName}" : "");
        banner.Children.Add(new UiNode(keys.Node("cb-meta"), UiNodeKind.Label)
        {
            Placement = P(w - 24f, 18f, 8f, 25f), Style = keys.Note,
            Text = Esc(FitChars(subMeta, ColsForPx(w - 24f))),
        });
        card.Children.Add(banner);

        // Sub-tab bar + host Romance Mode quick switch
        float subTop = 56f;
        string tProf = LvText.T("Profile");
        string tKin = LvText.T("Family & Kin ({1})", focus.KinList.Count);
        string tBonds = view.RomanceMode == RomanceMode.Off
            ? LvText.T("Bonds ({1})", focus.Bonds.Count)
            : LvText.T("Bonds & Romance ({1})", focus.Bonds.Count);
        float w0 = ButtonW(tProf, 92f);
        float w1 = ButtonW(tKin, 134f);
        float w2 = ButtonW(tBonds, 154f);

        card.Children.Add(new UiNode(keys.Node("sub-0"), UiNodeKind.Button)
        {
            Placement = P(w0, 23f, 6f, subTop), Style = s_subTab == 0 ? keys.SmallChosen : keys.Small,
            Text = tProf, Action = keys.Do, Argument = "subtab:0",
        });
        card.Children.Add(new UiNode(keys.Node("sub-1"), UiNodeKind.Button)
        {
            Placement = P(w1, 23f, 10f + w0, subTop), Style = s_subTab == 1 ? keys.SmallChosen : keys.Small,
            Text = tKin, Action = keys.Do, Argument = "subtab:1",
        });
        card.Children.Add(new UiNode(keys.Node("sub-2"), UiNodeKind.Button)
        {
            Placement = P(w2, 23f, 14f + w0 + w1, subTop), Style = s_subTab == 2 ? keys.SmallChosen : keys.Small,
            Text = tBonds, Action = keys.Do, Argument = "subtab:2",
        });

        float contentTop = 83f;
        if (view.ViewerIsHost)
        {
            string romBtnText = LvText.T("Romance: {1} v", LvText.T(LivingVoicesSystem.RomanceModeLabel(view.RomanceMode)));
            float romBtnW = Math.Min(ButtonW(romBtnText, 146f), Math.Max(132f, w - 12f));
            bool fitsInline = 18f + w0 + w1 + w2 + romBtnW <= w - 8f;
            var romPlacement = fitsInline
                ? P(romBtnW, 23f, Right: 6f, Top: subTop)
                : P(romBtnW, 23f, 6f, subTop + 26f);
            if (!fitsInline) contentTop += 26f;
            card.Children.Add(new UiNode(keys.Node("rom-mode-btn"), UiNodeKind.Button)
            {
                Placement = romPlacement,
                Style = view.RomanceMode != RomanceMode.Off ? keys.SmallChosen : keys.Small,
                Text = romBtnText,
                Tooltip = LvText.T("Opt-in romance setting (Off by default; synced with Mod Settings)."),
                Action = keys.Do, Argument = "dd-rommode",
            });
        }
        string shownStatusFb = FormatStatusNotice(view);
        if (!string.IsNullOrEmpty(shownStatusFb))
        {
            card.Children.Add(new UiNode(keys.Node("status-fb"), UiNodeKind.Label)
            {
                Placement = P(w - 12f, 22f, 6f, contentTop), Style = keys.NoticeBar,
                Text = Esc(FitChars(shownStatusFb, ColsForPx(w - 28f))),
            });
            contentTop += 25f;
        }

        var scroll = new UiNode(keys.Node("detail-scroll"), UiNodeKind.ScrollView)
        {
            Placement = P(w - 12f, h - contentTop - 6f, 6f, contentTop),
            Flow = UiFlow.Column, Gap = Px(5f), Padding = Px(3f), ScrollBar = true, ScrollStep = Px(26f),
        };

        if (s_subTab == 1)
            BuildFamilySubTab(scroll, keys, view, focus, w - 24f);
        else if (s_subTab == 2)
            BuildBondsSubTab(scroll, keys, view, focus, w - 24f);
        else
            BuildProfileSubTab(scroll, keys, view, focus, w - 24f);

        card.Children.Add(scroll);
    }

    #endregion

    #region Sub-Tab 0: Profile

    static void BuildProfileSubTab(UiNode scroll, Keys keys, LivingVoicesView view, CharacterProfileView focus, float innerW)
    {
        bool canEdit = CanEditCharacter(view, focus);
        bool voiceKnown = (focus.Known & ProfileKnowledge.VoiceAndVocabulary) != 0;
        bool stressKnown = (focus.Known & ProfileKnowledge.StressStyle) != 0;
        bool axesKnown = (focus.Known & ProfileKnowledge.AxesAndValues) != 0;
        bool scarsKnown = (focus.Known & ProfileKnowledge.Scars) != 0;

        // 1. Command & Rank Hierarchy Card (proper dropdowns instead of multi-click cycle buttons)
        scroll.Children.Add(new UiNode(keys.Node("p-rank-hdr"), UiNodeKind.Label)
        {
            Placement = P(UiLength.Fill, 20f), Style = keys.GroupHead, Text = LvText.T("Command & Hierarchy"),
        });

        var rankRow = new UiNode(keys.Node("p-rank-row")) { Placement = P(UiLength.Fill, 26f) };
        string rankLabel = focus.Rank == RankTier.Auto
            ? LvText.T("Rank: Auto ({1}) v", LvText.T(PersonalityProfile.RankLabel(focus.EffectiveRank)))
            : LvText.T("Rank: {1} v", LvText.T(PersonalityProfile.RankLabel(focus.Rank)));
        float personalW = MathF.Floor((innerW - 12f) * 0.36f);
        rankRow.Children.Add(new UiNode(keys.Node("dd-rank-btn"), UiNodeKind.Button)
        {
            Placement = P(personalW, 24f, 2f, 1f),
            Style = focus.EffectiveRank == RankTier.Leader || focus.Rank != RankTier.Auto ? keys.SmallChosen : keys.Small,
            Text = FitChars(rankLabel, 28),
            Tooltip = LvText.T("Choose this character's personal hierarchy rank (including sovereign Leader)."),
            Action = keys.Do, Argument = $"dd-rank:{focus.LastingId}",
            Enabled = canEdit,
        });

        if (focus.Faction >= 0)
        {
            float baseW = MathF.Floor((innerW - 12f - personalW) * 0.5f);
            string facText = LvText.T("Faction: {1} v", LvText.T(PersonalityProfile.RankLabel(focus.FactionBaseRank)));
            rankRow.Children.Add(new UiNode(keys.Node("dd-facrank-btn"), UiNodeKind.Button)
            {
                Placement = P(baseW, 24f, 6f + personalW, 1f),
                Style = focus.FactionBaseRank != RankTier.Auto ? keys.SmallChosen : keys.Small,
                Text = FitChars(facText, 24),
                Tooltip = LvText.T("Default rank for Auto-ranked members of this faction."),
                Action = keys.Do, Argument = $"dd-facrank:{focus.LastingId}",
                Enabled = canEdit && (!view.Remote || view.ViewerControlsNpcs || view.ViewerLeadsFaction || !IsOwnRosterFaction(view, focus)),
            });

            if (focus.SquadId >= 0 && focus.SquadName.Length > 0)
            {
                string sqText = LvText.T("Squad: {1} v", LvText.T(PersonalityProfile.RankLabel(focus.SquadBaseRank)));
                rankRow.Children.Add(new UiNode(keys.Node("dd-sqrank-btn"), UiNodeKind.Button)
                {
                    Placement = P(baseW, 24f, 10f + personalW + baseW, 1f),
                    Style = focus.SquadBaseRank != RankTier.Auto ? keys.SmallChosen : keys.Small,
                    Text = FitChars(sqText, 24),
                    Tooltip = LvText.T("Default rank for Auto-ranked members of squad '{1}'.", focus.SquadName),
                    Action = keys.Do, Argument = $"dd-sqrank:{focus.LastingId}",
                    Enabled = canEdit,
                });
            }
        }
        scroll.Children.Add(rankRow);

        // 2. Temperament Axes & Individuality (2x2 visual bar grid)
        scroll.Children.Add(new UiNode(keys.Node("p-axes-hdr"), UiNodeKind.Label)
        {
            Placement = P(UiLength.Fill, 20f), Style = keys.GroupHead, Text = LvText.T("Temperament & Individuality"),
        });

        if (axesKnown)
        {
            var grid = new UiNode(keys.Node("p-axes-grid")) { Placement = P(UiLength.Fill, 48f), Style = keys.InnerCard };
            float cellW = MathF.Floor((innerW - 20f) * 0.5f);
            AddAxisBar(grid, keys, "ax-w", LvText.T("Warmth"), focus.Warmth, 6f, 4f, cellW);
            AddAxisBar(grid, keys, "ax-b", LvText.T("Boldness"), focus.Boldness, 12f + cellW, 4f, cellW);
            AddAxisBar(grid, keys, "ax-p", LvText.T("Pride"), focus.Pride, 6f, 26f, cellW);
            AddAxisBar(grid, keys, "ax-c", LvText.T("Cadence"), focus.Cadence, 12f + cellW, 26f, cellW);
            scroll.Children.Add(grid);
        }
        else
        {
            scroll.Children.Add(new UiNode(keys.Node("p-axes-unk"), UiNodeKind.Label)
            {
                Placement = P(UiLength.Fill, 22f), Style = keys.Note,
                Text = "  " + LvText.T("Temperament axes are uncovered as you hear this character speak."),
            });
        }

        int lineCols = ColsForPx(innerW - 18f);
        string vocabPart = LvText.T(voiceKnown ? IndividualityRoll.RegisterLabel(focus.Register) : "Unknown");
        string stressPart = LvText.T(stressKnown ? focus.StressStyle.ToString() : "Unknown");
        string valPart = axesKnown && focus.ValuesSummary.Length > 0 ? LvText.List(focus.ValuesSummary) : LvText.T("Unknown");
        scroll.Children.Add(new UiNode(keys.Node("p-indiv-line"), UiNodeKind.Label)
        {
            Placement = P(UiLength.Fill, 20f), Style = keys.Note,
            Text = "  " + Esc(FitChars($"{LvText.T("Vocabulary: {1}   Stress style: {2}", vocabPart, stressPart)}   {LvText.T("Values: {1}", valPart)}", lineCols)),
        });
        if (scarsKnown && focus.ScarsSummary.Length > 0)
        {
            scroll.Children.Add(new UiNode(keys.Node("p-scars-line"), UiNodeKind.Label)
            {
                Placement = P(UiLength.Fill, 20f), Style = keys.Note,
                Text = "  " + Esc(FitChars(LvText.T("Formative scars: {1}", LvText.List(focus.ScarsSummary)), lineCols)),
            });
        }

        // 3. Behavioral & Social Traits
        scroll.Children.Add(new UiNode(keys.Node("p-traits-hdr"), UiNodeKind.Label)
        {
            Placement = P(UiLength.Fill, 20f), Style = keys.GroupHead, Text = LvText.T("Behavioral & Social Traits"),
        });

        int hiddenCount = 0;
        int shownTraits = 0;
        int traitWrapCols = ColsForPx(innerW - 24f);
        for (int ti = 0; ti < focus.Traits.Count; ti++)
        {
            var tr = focus.Traits[ti];
            if (!tr.Known) { hiddenCount++; continue; }
            shownTraits++;
            string tagWord = tr.Criminal ? LvText.T("[Criminal]") + " " : tr.Social ? LvText.T("[Social]") + " " : "";
            string tag = tagWord.Length == 0 ? "" : (tr.Criminal ? HexBad : HexGold) + tagWord;
            string trName = LvText.T(tr.Name);
            int firstTraitCols = Math.Max(18, traitWrapCols - LvText.Columns(tagWord) - LvText.Columns(trName) - 2);
            var lines = WrapWords(LvText.T(tr.Summary), firstTraitCols, Math.Max(18, traitWrapCols - 4));
            float cardH = 6f + lines.Count * 18f;
            var tCard = new UiNode(keys.Node($"tcard-{ti}"))
            {
                Placement = P(UiLength.Fill, cardH), Style = shownTraits % 2 == 0 ? keys.RowEven : keys.RowOdd,
            };
            for (int li = 0; li < lines.Count; li++)
            {
                tCard.Children.Add(new UiNode(keys.Node($"tcard-{ti}-{li}"), UiNodeKind.Label)
                {
                    Placement = P(new UiLength(-12f, 1f), 18f, 8f, 3f + li * 18f),
                    Style = keys.Text,
                    Text = li == 0 ? $"{tag}{HexBright}{Esc(trName)}{HexDim}: {Esc(lines[0])}" : $"    {HexDim}{Esc(lines[li])}",
                });
            }
            scroll.Children.Add(tCard);
        }

        if (hiddenCount > 0 || focus.Known != ProfileKnowledge.All)
        {
            string note = hiddenCount > 0
                ? LvText.P("{1} hidden trait (uncovered through behavior or conversation).",
                    "{1} hidden traits (uncovered through behavior or conversation).", hiddenCount, hiddenCount)
                : LvText.T("Some personality details are still uncovered.");
            scroll.Children.Add(new UiNode(keys.Node("p-hidden-note"), UiNodeKind.Label)
            {
                Placement = P(UiLength.Fill, 20f), Style = keys.Note, Text = "  " + Esc(note),
            });
        }
        else if (shownTraits == 0)
        {
            scroll.Children.Add(new UiNode(keys.Node("p-no-traits"), UiNodeKind.Label)
            {
                Placement = P(UiLength.Fill, 20f), Style = keys.Note, Text = "  " + LvText.T("No behavioral traits on this character."),
            });
        }

        // 4. Personal Blood Vendettas (when present)
        if (focus.VendettaList.Count > 0)
        {
            scroll.Children.Add(new UiNode(keys.Node("p-vend-hdr"), UiNodeKind.Label)
            {
                Placement = P(UiLength.Fill, 20f), Style = keys.GroupHead, Text = LvText.T("Blood Vendettas ({1})", focus.VendettaList.Count),
            });
            int vendCols = ColsForPx(innerW - 22f);
            for (int vi = 0; vi < focus.VendettaList.Count; vi++)
            {
                var v = focus.VendettaList[vi];
                string causeWord = v.Cause switch
                {
                    VendettaCause.Maimed => LvText.T("maimed"),
                    VendettaCause.Enslaved => LvText.T("enslaved"),
                    _ => LvText.T("killed"),
                };
                string badgeWord = v.Avenged ? $"[{LvText.T("Avenged")}]" : $"[{LvText.T("Sworn")}]";
                string stateBadge = (v.Avenged ? HexGood : HexBad) + Esc(badgeWord);
                string relShown = LvText.KinLabel(v.RelationLabel).ToLowerInvariant();
                string tailPlain = $"{v.EnemyFactionName} - {causeWord} {relShown} {v.VictimName}";
                int firstVendCols = Math.Max(18, vendCols - LvText.Columns(badgeWord) - 1);
                var vendLines = WrapWords(tailPlain, firstVendCols, Math.Max(18, vendCols - 4));
                float vRowH = 4f + vendLines.Count * 18f;
                var vCard = new UiNode(keys.Node($"p-vend-{vi}"))
                {
                    Placement = P(UiLength.Fill, vRowH), Style = vi % 2 == 0 ? keys.RowEven : keys.RowOdd,
                };
                for (int vl = 0; vl < vendLines.Count; vl++)
                {
                    vCard.Children.Add(new UiNode(keys.Node($"p-vend-{vi}-{vl}"), UiNodeKind.Label)
                    {
                        Placement = P(new UiLength(-12f, 1f), 18f, 8f, 2f + vl * 18f),
                        Style = keys.Text,
                        Text = vl == 0 ? $"{stateBadge} {HexBright}{Esc(vendLines[0])}" : $"    {HexDim}{Esc(vendLines[vl])}",
                    });
                }
                scroll.Children.Add(vCard);
            }
        }

        // 5. Collapsible Testing & Sandbox Drawer (tucked cleanly out of normal play)
        string drawerLabel = s_sandboxOpen ? LvText.T("Hide testing & sandbox tools ^") : LvText.T("Show testing & sandbox tools v");
        scroll.Children.Add(new UiNode(keys.Node("p-sandbox-toggle"), UiNodeKind.Button)
        {
            Placement = P(UiLength.Fill, 22f), Style = keys.Small,
            Text = drawerLabel, Action = keys.Do, Argument = "sandbox",
        });

        if (s_sandboxOpen)
        {
            (string Label, DialogueTopic Topic)[] topics =
            [
                ("Banter", DialogueTopic.TavernChatter),
                ("Patching Up", DialogueTopic.PatchingUp),
                ("After Battle", DialogueTopic.AfterBattle),
                ("Road Arrival", DialogueTopic.RoadArrival),
                ("Crime", DialogueTopic.CrimeReaction),
                ("Grief", DialogueTopic.Grief),
            ];
            var sbBtns = new List<UiNode>(topics.Length);
            float tx = 6f, ty = 5f;
            float maxBtnRight = Math.Max(220f, innerW - 6f);
            for (int i = 0; i < topics.Length; i++)
            {
                string lbl = LvText.T(topics[i].Label);
                float bw = ButtonW(lbl, 76f);
                if (tx > 6f && tx + bw > maxBtnRight)
                {
                    tx = 6f;
                    ty += 25f;
                }
                sbBtns.Add(new UiNode(keys.Node($"sb-spk-{i}"), UiNodeKind.Button)
                {
                    Placement = P(bw, 22f, tx, ty), Style = keys.Small,
                    Text = lbl, Action = keys.Do, Argument = $"speak:{(int)topics[i].Topic}",
                    Enabled = canEdit,
                });
                tx += bw + 4f;
            }
            float revTop = ty + 25f;
            var sbBox = new UiNode(keys.Node("p-sandbox-box")) { Placement = P(UiLength.Fill, revTop + 26f), Style = keys.InnerCard };
            for (int i = 0; i < sbBtns.Count; i++) sbBox.Children.Add(sbBtns[i]);
            string revText = LvText.T("Reveal all hidden details");
            sbBox.Children.Add(new UiNode(keys.Node("sb-reveal"), UiNodeKind.Button)
            {
                Placement = P(ButtonW(revText, 180f), 22f, 6f, revTop), Style = keys.Small,
                Text = revText, Action = keys.Do, Argument = $"reveal:{focus.LastingId}",
                Enabled = canEdit,
            });
            scroll.Children.Add(sbBox);
        }
    }

    static void AddAxisBar(UiNode into, Keys keys, string id, string label, int value, float x, float y, float width)
    {
        float labelW = 78f;
        float numW = 36f;
        float trackW = Math.Max(48f, width - labelW - numW - 8f);
        into.Children.Add(new UiNode(keys.Node(id + "-l"), UiNodeKind.Label)
        {
            Placement = P(labelW, 18f, x, y), Style = keys.Text, Text = Esc(FitChars(label, 11)),
        });

        var track = new UiNode(keys.Node(id + "-tr")) { Placement = P(trackW, 10f, x + labelW, y + 4f), Style = keys.BarTrack };
        float half = trackW * 0.5f;
        float fill = Math.Clamp(MathF.Abs(value) / 100f, 0f, 1f) * half;
        if (fill >= 1f)
        {
            float fx = value >= 0 ? half : half - fill;
            track.Children.Add(new UiNode(keys.Node(id + "-f"))
            {
                Placement = P(fill, 10f, fx, 0f), Style = value >= 0 ? keys.BarPos : keys.BarNeg,
            });
        }
        track.Children.Add(new UiNode(keys.Node(id + "-m")) { Placement = P(2f, 10f, half - 1f, 0f), Style = keys.BarMid });
        into.Children.Add(track);

        into.Children.Add(new UiNode(keys.Node(id + "-v"), UiNodeKind.Label)
        {
            Placement = P(numW, 18f, x + labelW + trackW + 4f, y), Style = keys.RightText, Text = AxisText(value),
        });
    }

    #endregion

    #region Sub-Tab 1: Family & Kin

    static void BuildFamilySubTab(UiNode scroll, Keys keys, LivingVoicesView view, CharacterProfileView focus, float innerW)
    {
        bool canEditFocus = CanEditCharacter(view, focus);
        var topBar = new UiNode(keys.Node("kin-topbar")) { Placement = P(UiLength.Fill, 30f), Style = keys.InnerCard };
        float addW = 0f;
        if (canEditFocus)
        {
            string addBtnText = LvText.T("+ Add family or mentor tie...");
            addW = ButtonW(addBtnText, 210f);
            topBar.Children.Add(new UiNode(keys.Node("kin-add-btn"), UiNodeKind.Button)
            {
                Placement = P(addW, 24f, 6f, 3f), Style = keys.SmallChosen,
                Text = addBtnText, Action = keys.Do, Argument = $"dd-addkin:{focus.LastingId}",
            });
        }

        string modelHint = focus.SpeciesModel switch
        {
            SpeciesKinModel.Clutch => LvText.T("Clutch-born species (clutchmates, adoption & mentors)"),
            SpeciesKinModel.Synthetic => LvText.T("Synthetic (adoptive, sworn & mentor ties)"),
            SpeciesKinModel.Lineage => LvText.T("Lineage species (full blood, adoptive & in-law tree)"),
            _ => "",
        };
        float hintW = Math.Max(80f, innerW - (addW > 0f ? addW + 18f : 16f));
        topBar.Children.Add(new UiNode(keys.Node("kin-model-hint"), UiNodeKind.Label)
        {
            Placement = P(hintW, 22f, addW > 0f ? addW + 12f : 8f, 4f),
            Style = addW > 0f ? keys.RightText : keys.Note,
            Text = HexDim + Esc(FitChars(modelHint, ColsForPx(hintW))),
        });
        scroll.Children.Add(topBar);

        if (focus.KinList.Count == 0)
        {
            int emptyCols = ColsForPx(innerW - 18f);
            scroll.Children.Add(new UiNode(keys.Node("kin-empty-1"), UiNodeKind.Label)
            {
                Placement = P(UiLength.Fill, 24f), Style = keys.Note,
                Text = "  " + Esc(FitChars(LvText.T("No family, clutchmate, sworn-sibling, or mentor ties recorded for {1}.", focus.Name), emptyCols)),
            });
            var hintLines = WrapWords(
                LvText.T("Use '+ Add family or mentor tie...' above to link parents, siblings, cousins, clutchmates, spouses, adoptive kin, sworn siblings, or mentors. Extended relationships (aunts, uncles, nieces, nephews, cousins, and in-laws) resolve automatically."),
                emptyCols, emptyCols);
            for (int i = 0; i < hintLines.Count; i++)
            {
                scroll.Children.Add(new UiNode(keys.Node($"kin-empty-h-{i}"), UiNodeKind.Label)
                {
                    Placement = P(UiLength.Fill, 19f), Style = keys.Note, Text = "  " + Esc(hintLines[i]),
                });
            }
            return;
        }

        var bondByTarget = focus.Bonds.ToDictionary(static b => b.TargetId);
        (KinUiGroup Group, string Title)[] sections =
        [
            (KinUiGroup.ImmediateFamily, LvText.T("Immediate Family")),
            (KinUiGroup.ExtendedAndInLaws, LvText.T("Extended Family & In-Laws")),
            (KinUiGroup.FoundFamilyAndMentors, LvText.T("Found Family & Mentorship")),
            (KinUiGroup.FallenKin, LvText.T("Fallen & Remembered Kin")),
        ];

        for (int s = 0; s < sections.Length; s++)
        {
            var items = focus.KinList.Where(k => k.Group == sections[s].Group).ToList();
            if (items.Count == 0) continue;

            scroll.Children.Add(new UiNode(keys.Node($"kin-sec-{s}"), UiNodeKind.Label)
            {
                Placement = P(UiLength.Fill, 20f), Style = keys.GroupHead,
                Text = $"{Esc(sections[s].Title)} ({items.Count})",
            });

            for (int i = 0; i < items.Count; i++)
            {
                var k = items[i];
                var row = new UiNode(keys.Node($"kin-row-{s}-{i}"))
                {
                    Placement = P(UiLength.Fill, 28f), Style = i % 2 == 0 ? keys.RowEven : keys.RowOdd,
                };
                view.ByLastingId.TryGetValue(k.TargetId, out var kTargetPv);
                if (kTargetPv is not null)
                {
                    row.Children.Add(new UiNode(keys.Node($"kin-who-{s}-{i}"), UiNodeKind.Button)
                    {
                        Placement = P(164f, 22f, 6f, 3f), Style = keys.Small,
                        Text = Esc(FitChars(k.TargetName, 20)),
                        Action = keys.Do, Argument = $"focus:{k.TargetId}",
                    });
                }
                else
                {
                    row.Children.Add(new UiNode(keys.Node($"kin-who-{s}-{i}"), UiNodeKind.Label)
                    {
                        Placement = P(164f, 22f, 10f, 3f), Style = keys.Note,
                        Text = HexDim + Esc(FitChars(k.TargetName, 20)),
                    });
                }

                bool canEditPair = canEditFocus;
                bool canSetStanding = canEditFocus && !k.Deceased && (kTargetPv is null || CanLinkTarget(view, kTargetPv));

                string remText = LvText.T("Remove tie");
                float remW = ButtonW(remText, 86f);
                string setMore = LvText.T("Set... v");
                float setW = ButtonW(setMore, 64f);
                bool showSetBtn = canSetStanding;
                float rightReserve = !canEditPair ? 12f : (remW + 12f + (showSetBtn ? setW + 4f : 0f));
                float availRelW = Math.Max(110f, innerW - 178f - rightReserve);
                int maxRelCols = ColsForPx(availRelW);

                string badgeHex = k.Deceased ? HexBad : HexGold;
                string kinLabelPlain = LvText.KinLabel(k.Label);
                string relText;
                if (!k.Deceased && bondByTarget.TryGetValue(k.TargetId, out var relBond) && relBond.Standing != SocialStanding.None)
                {
                    string stCol = relBond.Standing is SocialStanding.CloseFriend or SocialStanding.Friend or SocialStanding.TrustedComrade ? HexGood
                        : relBond.Standing == SocialStanding.FriendlyRival ? HexGold
                        : HexBad;
                    string stPlain = $"[{LvText.T(BondRecord.StandingLabel(relBond.Standing))}]";
                    int kinCols = LvText.Columns(kinLabelPlain);
                    if (kinCols + 2 + LvText.Columns(stPlain) <= maxRelCols)
                        relText = $"{badgeHex}{Esc(kinLabelPlain)}  {stCol}{Esc(stPlain)}";
                    else if (kinCols + 7 <= maxRelCols)
                        relText = $"{badgeHex}{Esc(kinLabelPlain)}  {stCol}{Esc(FitChars(stPlain, maxRelCols - kinCols - 2))}";
                    else
                        relText = $"{badgeHex}{Esc(FitChars(kinLabelPlain, maxRelCols))}";
                }
                else
                {
                    relText = $"{badgeHex}{Esc(FitChars(kinLabelPlain, maxRelCols))}";
                }

                row.Children.Add(new UiNode(keys.Node($"kin-rel-{s}-{i}"), UiNodeKind.Label)
                {
                    Placement = P(availRelW, 22f, 176f, 3f),
                    Style = keys.Text,
                    Text = relText,
                });

                if (canEditPair)
                {
                    row.Children.Add(new UiNode(keys.Node($"kin-rem-{s}-{i}"), UiNodeKind.Button)
                    {
                        Placement = P(remW, 22f, Right: 6f, Top: 3f), Style = keys.Danger,
                        Text = remText, Action = keys.Do, Argument = $"unkin:{focus.LastingId}:{k.TargetId}",
                    });
                    if (showSetBtn)
                    {
                        row.Children.Add(new UiNode(keys.Node($"kin-set-{s}-{i}"), UiNodeKind.Button)
                        {
                            Placement = P(setW, 22f, Right: 10f + remW, Top: 3f), Style = keys.Small,
                            Text = setMore,
                            Tooltip = LvText.T("Configure friendship, rivalry, enmity, or romance standing."),
                            Action = keys.Do, Argument = $"dd-bondcfg:{focus.LastingId}:{k.TargetId}",
                        });
                    }
                }
                scroll.Children.Add(row);
            }
        }
    }

    #endregion

    #region Sub-Tab 2: Bonds (& Romance)

    static void BuildBondsSubTab(UiNode scroll, Keys keys, LivingVoicesView view, CharacterProfileView focus, float innerW)
    {
        bool romanceOn = view.RomanceMode != RomanceMode.Off;
        bool canEditFocus = CanEditCharacter(view, focus);
        int wrapCols = ColsForPx(innerW - 18f);
        if (canEditFocus)
        {
            var topBar = new UiNode(keys.Node("rom-bar")) { Placement = P(UiLength.Fill, 30f), Style = keys.InnerCard };
            string pickText = romanceOn
                ? LvText.T("+ Set relationship or couple...")
                : LvText.T("+ Set relationship with character...");
            float pickW = ButtonW(pickText, 214f);

            if (!romanceOn)
            {
                topBar.Children.Add(new UiNode(keys.Node("rom-pick-btn"), UiNodeKind.Button)
                {
                    Placement = P(pickW, 24f, 6f, 3f), Style = keys.SmallChosen,
                    Text = pickText, Action = keys.Do, Argument = $"dd-bondtarget:{focus.LastingId}",
                });
                float hintW = Math.Max(80f, innerW - pickW - 18f);
                topBar.Children.Add(new UiNode(keys.Node("bond-natural-hint"), UiNodeKind.Label)
                {
                    Placement = P(hintW, 22f, pickW + 12f, 4f),
                    Style = keys.RightText,
                    Text = HexDim + Esc(FitChars(LvText.T("Bonds also unfold naturally in play"), ColsForPx(hintW))),
                });
            }
            else
            {
                if (focus.RomanceLocked || focus.SpeciesModel == SpeciesKinModel.Synthetic)
                {
                    string lockWhy = focus.SpeciesModel == SpeciesKinModel.Synthetic
                        ? LvText.T("Synthetic: platonic & rivalry bonds only")
                        : LvText.T("Canonical character: romance locked");
                    float lockW = Math.Max(120f, innerW - pickW - 18f);
                    topBar.Children.Add(new UiNode(keys.Node("rom-locked"), UiNodeKind.Label)
                    {
                        Placement = P(lockW, 22f, 8f, 4f), Style = keys.Note,
                        Text = Esc(FitChars(lockWhy, ColsForPx(lockW))),
                    });
                }
                else
                {
                    string prefText = LvText.T("Interested in: {1} v", LvText.T(LivingVoicesSystem.RomancePrefLabel(focus.RomancePref)));
                    float prefW = Math.Min(Math.Max(140f, innerW - pickW - 18f), ButtonW(prefText, 192f));
                    topBar.Children.Add(new UiNode(keys.Node("rom-pref-btn"), UiNodeKind.Button)
                    {
                        Placement = P(prefW, 24f, 6f, 3f), Style = keys.Small,
                        Text = FitChars(prefText, ColsForPx(prefW)), Action = keys.Do, Argument = $"dd-rompref:{focus.LastingId}",
                    });
                }
                topBar.Children.Add(new UiNode(keys.Node("rom-pick-btn"), UiNodeKind.Button)
                {
                    Placement = P(pickW, 24f, Right: 6f, Top: 3f), Style = keys.SmallChosen,
                    Text = pickText, Action = keys.Do, Argument = $"dd-bondtarget:{focus.LastingId}",
                });
            }
            scroll.Children.Add(topBar);
        }

        if (focus.Bonds.Count == 0)
        {
            scroll.Children.Add(new UiNode(keys.Node("bonds-empty"), UiNodeKind.Label)
            {
                Placement = P(UiLength.Fill, 24f), Style = keys.Note,
                Text = "  " + LvText.T("No personal bonds recorded yet."),
            });
            var how = WrapWords(LvText.T("Fighting side by side, bandaging, carrying, trading, arguing, or traveling together naturally forms friendships, rivalries, and grudges over time, or use '+ Set relationship...' above to seed a starting backstory."), wrapCols, wrapCols);
            for (int h = 0; h < how.Count; h++)
            {
                scroll.Children.Add(new UiNode(keys.Node($"bonds-how-{h}"), UiNodeKind.Label)
                {
                    Placement = P(UiLength.Fill, 19f), Style = keys.Note, Text = "  " + Esc(how[h]),
                });
            }
            return;
        }

        // Who the list shows: everyone, or only the character's own faction, with or without the fallen.
        var shownBonds = new List<BondView>(focus.Bonds.Count);
        for (int i = 0; i < focus.Bonds.Count; i++)
        {
            var bond = focus.Bonds[i];
            if (s_bondsHideFallen && bond.TargetFallen) continue;
            if (s_bondsSquadmatesOnly
                && !(focus.Faction >= 0 && view.ByLastingId.TryGetValue(bond.TargetId, out var mate) && mate.Faction == focus.Faction))
                continue;
            shownBonds.Add(bond);
        }
        var filterBar = new UiNode(keys.Node("bond-filter-bar")) { Placement = P(UiLength.Fill, 28f), Style = keys.InnerCard };
        string matesText = LvText.T("Squadmates only");
        float matesW = ButtonW(matesText, 128f);
        filterBar.Children.Add(new UiNode(keys.Node("bond-filter-mates"), UiNodeKind.Button)
        {
            Placement = P(matesW, 22f, 6f, 3f), Style = s_bondsSquadmatesOnly ? keys.SmallChosen : keys.Small,
            Text = matesText, Tooltip = LvText.T("List only bonds with this character's own faction."),
            Action = keys.Do, Argument = "bonds-mates",
        });
        string fallenText = LvText.T("Hide the fallen");
        float fallenW = ButtonW(fallenText, 120f);
        filterBar.Children.Add(new UiNode(keys.Node("bond-filter-fallen"), UiNodeKind.Button)
        {
            Placement = P(fallenW, 22f, 12f + matesW, 3f), Style = s_bondsHideFallen ? keys.SmallChosen : keys.Small,
            Text = fallenText, Tooltip = LvText.T("Leave out bonds with people who have died."),
            Action = keys.Do, Argument = "bonds-fallen",
        });
        if (shownBonds.Count != focus.Bonds.Count)
        {
            float countW = Math.Max(60f, innerW - matesW - fallenW - 30f);
            filterBar.Children.Add(new UiNode(keys.Node("bond-filter-count"), UiNodeKind.Label)
            {
                Placement = P(countW, 22f, Right: 8f, Top: 4f), Style = keys.RightText,
                Text = HexDim + Esc(FitChars(LvText.T("Showing {1} of {2}", shownBonds.Count, focus.Bonds.Count), ColsForPx(countW))),
            });
        }
        scroll.Children.Add(filterBar);
        if (shownBonds.Count == 0)
        {
            scroll.Children.Add(new UiNode(keys.Node("bonds-filtered-out"), UiNodeKind.Label)
            {
                Placement = P(UiLength.Fill, 24f), Style = keys.Note,
                Text = "  " + LvText.T("No bonds match these filters."),
            });
            return;
        }

        // Order active spouses/partners/courting first, then nudged/exes when romance is on, then kin, then notable standings, then by total magnitude.
        var ordered = shownBonds
            .OrderByDescending(static b => b.Romance is RomanceStage.Spouses or RomanceStage.Partners or RomanceStage.Courting)
            .ThenByDescending(b => romanceOn && (b.Nudged || b.Romance is RomanceStage.ExAmicable or RomanceStage.ExBitter))
            .ThenByDescending(static b => b.KinLabel.Length > 0)
            .ThenByDescending(static b => b.Standing != SocialStanding.None)
            .ThenByDescending(static b => Math.Abs(b.Warmth) + Math.Abs(b.Trust) + Math.Abs(b.Respect))
            .ToList();

        for (int i = 0; i < ordered.Count; i++)
        {
            var b = ordered[i];
            view.ByLastingId.TryGetValue(b.TargetId, out var targetPv);
            bool canEditPair = canEditFocus && !b.TargetFallen && (targetPv is null || CanLinkTarget(view, targetPv));
            bool canShowRomBtns = canEditPair && romanceOn && PairEligibleForRomanceMenu(focus, targetPv, b);
            float rightBtnsReserve = !canEditPair ? 12f : MeasureBondButtonsReserve(b, canShowRomBtns);
            float availTagsW = Math.Max(92f, innerW - 164f - rightBtnsReserve);
            int maxTagCols = ColsForPx(availTagsW);

            var tagItems = new List<(string Hex, string Plain)>(4);
            if (b.KinLabel.Length > 0)
                tagItems.Add((HexGold, $"[{LvText.KinLabel(b.KinLabel)}]"));
            if (b.Romance != RomanceStage.None && (romanceOn || b.Romance == RomanceStage.Spouses))
                tagItems.Add((HexRose, $"[{LvText.T(LivingVoicesSystem.RomanceStageLabel(b.Romance))}]"));
            else if (romanceOn && b.Nudged)
                tagItems.Add((HexRose, $"[{LvText.T("Nudged")}]"));
            if (b.Standing != SocialStanding.None)
            {
                string stCol = b.Standing is SocialStanding.CloseFriend or SocialStanding.Friend or SocialStanding.TrustedComrade ? HexGood
                    : b.Standing == SocialStanding.FriendlyRival ? HexGold
                    : HexBad;
                tagItems.Add((stCol, $"[{LvText.T(BondRecord.StandingLabel(b.Standing))}]"));
            }
            if (b.Moniker.Length > 0)
                tagItems.Add((HexDim, LvText.T("calls \"{1}\"", SpokenLanguage.Term(b.Moniker, listenerFemale: targetPv?.Sex == KinSex.Female))));

            var tagLines = PackColoredTags(tagItems, maxTagCols);
            int extraTagRows = Math.Max(0, tagLines.Count - 1);
            float extraTagH = extraTagRows * 17f;

            int memWrapCols = ColsForPx(innerW - 22f);
            var memLines = b.Memories.Count > 0
                ? WrapWords(LvText.T("Memories: {1}", string.Join(", ", b.Memories.Select(LvText.Memory))), memWrapCols, memWrapCols)
                : [];
            float cardH = 48f + extraTagH + memLines.Count * 17f;
            var row = new UiNode(keys.Node($"bond-{i}"))
            {
                Placement = P(UiLength.Fill, cardH), Style = i % 2 == 0 ? keys.RowEven : keys.RowOdd,
            };

            // Top line: target button (or dimmed label for remembered fallen whose profile was pruned) + tags + unified Set / Romance buttons
            if (targetPv is not null)
            {
                row.Children.Add(new UiNode(keys.Node($"bond-btn-{i}"), UiNodeKind.Button)
                {
                    Placement = P(150f, 21f, 6f, 4f), Style = keys.Small,
                    Text = Esc(FitChars(b.TargetName, 18)),
                    Action = keys.Do, Argument = $"focus:{b.TargetId}",
                });
            }
            else
            {
                row.Children.Add(new UiNode(keys.Node($"bond-btn-{i}"), UiNodeKind.Label)
                {
                    Placement = P(150f, 21f, 10f, 4f), Style = keys.Note,
                    Text = HexDim + Esc(FitChars(b.TargetName, 18)),
                });
            }

            for (int tl = 0; tl < tagLines.Count; tl++)
            {
                row.Children.Add(new UiNode(keys.Node(tl == 0 ? $"bond-tags-{i}" : $"bond-tags-{i}-{tl}"), UiNodeKind.Label)
                {
                    Placement = P(availTagsW, 18f, 162f, 5f + tl * 17f),
                    Style = keys.Text, Text = tagLines[tl],
                });
            }

            if (canEditPair)
                AddBondActionButtons(row, keys, i, focus.LastingId, b, canShowRomBtns);

            // Second line: crisp color-coded Warmth / Trust / Respect pills
            string wCol = BandHex(b.Warmth), tCol = BandHex(b.Trust), rCol = BandHex(b.Respect);
            string scores = $"{HexDim}{Esc(LvText.T("Warmth"))}: {wCol}{Signed(b.Warmth)} ({Esc(LvText.T(BondRecord.WarmthWord(BondRecord.BandOf(b.Warmth))))})   "
                + $"{HexDim}{Esc(LvText.T("Trust"))}: {tCol}{Signed(b.Trust)} ({Esc(LvText.T(BondRecord.TrustWord(BondRecord.BandOf(b.Trust))))})   "
                + $"{HexDim}{Esc(LvText.T("Respect"))}: {rCol}{Signed(b.Respect)} ({Esc(LvText.T(BondRecord.RespectWord(BondRecord.BandOf(b.Respect))))})";
            row.Children.Add(new UiNode(keys.Node($"bond-scores-{i}"), UiNodeKind.Label)
            {
                Placement = P(new UiLength(-16f, 1f), 18f, 8f, 27f + extraTagH), Style = keys.Text, Text = scores,
            });

            for (int mi = 0; mi < memLines.Count; mi++)
            {
                row.Children.Add(new UiNode(keys.Node($"bond-mem-{i}-{mi}"), UiNodeKind.Label)
                {
                    Placement = P(new UiLength(-16f, 1f), 16f, 8f, 45f + extraTagH + mi * 17f),
                    Style = keys.Note, Text = Esc(memLines[mi]),
                });
            }
            scroll.Children.Add(row);
        }
    }

    static void AddBondActionButtons(UiNode row, Keys keys, int idx, ulong actorId, BondView b, bool canShowRomBtns)
    {
        float rx = 6f;
        string more = LvText.T("Set... v");
        float setW = ButtonW(more, 64f);
        row.Children.Add(new UiNode(keys.Node($"br-set-{idx}"), UiNodeKind.Button)
        {
            Placement = P(setW, 21f, Right: rx, Top: 4f), Style = keys.Small,
            Text = more,
            Tooltip = LvText.T("Configure friendship, rivalry, enmity, or romance standing."),
            Action = keys.Do, Argument = $"dd-bondcfg:{actorId}:{b.TargetId}",
        });
        rx += setW + 4f;

        if (!canShowRomBtns) return;

        if (b.Romance is RomanceStage.Partners or RomanceStage.Spouses)
        {
            string brk = LvText.T("Break apart");
            float bw = ButtonW(brk, 84f);
            row.Children.Add(new UiNode(keys.Node($"br-brk-{idx}"), UiNodeKind.Button)
            {
                Placement = P(bw, 21f, Right: rx, Top: 4f), Style = keys.Danger,
                Text = brk, Action = keys.Do, Argument = $"rom-break:{actorId}:{b.TargetId}",
            });
            rx += bw + 4f;
            if (b.Romance == RomanceStage.Partners)
            {
                string mry = LvText.T("Marry");
                float mw = ButtonW(mry, 62f);
                row.Children.Add(new UiNode(keys.Node($"br-mry-{idx}"), UiNodeKind.Button)
                {
                    Placement = P(mw, 21f, Right: rx, Top: 4f), Style = keys.SmallChosen,
                    Text = mry, Action = keys.Do, Argument = $"rom-marry:{actorId}:{b.TargetId}",
                });
            }
        }
        else if (b.Romance == RomanceStage.Courting)
        {
            string brk = LvText.T("Break up");
            float bw = ButtonW(brk, 70f);
            row.Children.Add(new UiNode(keys.Node($"br-brk-{idx}"), UiNodeKind.Button)
            {
                Placement = P(bw, 21f, Right: rx, Top: 4f), Style = keys.Danger,
                Text = brk, Action = keys.Do, Argument = $"rom-break:{actorId}:{b.TargetId}",
            });
            rx += bw + 4f;
            string ndg = LvText.T("Nudge");
            float nw = ButtonW(ndg, 58f);
            row.Children.Add(new UiNode(keys.Node($"br-ndg-{idx}"), UiNodeKind.Button)
            {
                Placement = P(nw, 21f, Right: rx, Top: 4f), Style = keys.SmallChosen,
                Text = ndg, Action = keys.Do, Argument = $"rom-nudge:{actorId}:{b.TargetId}",
            });
        }
        else if (b.Standing is not (SocialStanding.BitterEnemy or SocialStanding.BitterRival or SocialStanding.Disliked)
            && b.Romance != RomanceStage.ExBitter)
        {
            string ndg = b.Nudged ? LvText.T("Nudged") : LvText.T("Nudge");
            float nw = ButtonW(ndg, 62f);
            row.Children.Add(new UiNode(keys.Node($"br-ndg-{idx}"), UiNodeKind.Button)
            {
                Placement = P(nw, 21f, Right: rx, Top: 4f), Style = b.Nudged ? keys.SmallChosen : keys.Small,
                Text = ndg, Action = keys.Do, Argument = $"rom-nudge:{actorId}:{b.TargetId}",
            });
        }
    }

    #endregion

    #region Top Tab 1: Chatter Log

    static void BuildChatterView(UiNode panel, Keys keys, LivingVoicesView view, CharacterProfileView? focus, float x, float y, float w, float h)
    {
        var card = new UiNode(keys.Node("log-card")) { Placement = P(w, h, x, y), Style = keys.Card };
        panel.Children.Add(card);

        var bar = new UiNode(keys.Node("log-bar")) { Placement = P(w - 12f, 28f, 6f, 6f), Style = keys.InnerCard };
        string allText = LvText.T("All conversations ({1})", view.ChatterLog.Count);
        float allW = ButtonW(allText, 158f);
        bar.Children.Add(new UiNode(keys.Node("log-f-all"), UiNodeKind.Button)
        {
            Placement = P(allW, 22f, 6f, 3f), Style = !s_chatterFocusOnly ? keys.SmallChosen : keys.Small,
            Text = allText, Action = keys.Do, Argument = s_chatterFocusOnly ? "log-focus" : "",
        });
        if (focus is not null)
        {
            string focText = LvText.T("Involving {1}", FitChars(focus.Name, 18));
            float focW = ButtonW(focText, 156f);
            bar.Children.Add(new UiNode(keys.Node("log-f-foc"), UiNodeKind.Button)
            {
                Placement = P(focW, 22f, 12f + allW, 3f), Style = s_chatterFocusOnly ? keys.SmallChosen : keys.Small,
                Text = focText, Action = keys.Do, Argument = !s_chatterFocusOnly ? "log-focus" : "",
            });
        }
        string trText = s_chatterShowTraces ? LvText.T("Traces: Shown") : LvText.T("Traces: Hover only");
        float trW = ButtonW(trText, 140f);
        bar.Children.Add(new UiNode(keys.Node("log-f-tr"), UiNodeKind.Button)
        {
            Placement = P(trW, 22f, Right: 6f, Top: 3f), Style = s_chatterShowTraces ? keys.SmallChosen : keys.Small,
            Text = trText, Action = keys.Do, Argument = "log-trace",
        });
        card.Children.Add(bar);

        var scroll = new UiNode(keys.Node("log-scroll"), UiNodeKind.ScrollView)
        {
            Placement = P(w - 12f, h - 44f, 6f, 38f),
            Flow = UiFlow.Column, Gap = Px(3f), Padding = Px(3f), ScrollBar = true, ScrollStep = Px(28f),
        };
        card.Children.Add(scroll);

        var entries = view.ChatterLog;
        if (entries.Count == 0)
        {
            scroll.Children.Add(new UiNode(keys.Node("log-empty"), UiNodeKind.Label)
            {
                Placement = P(UiLength.Fill, 26f), Style = keys.Note,
                Text = "  " + LvText.T("No dynamic lines spoken yet."),
            });
            return;
        }

        int idx = 0;
        int chatCols = ColsForPx(w - 44f);
        for (int i = entries.Count - 1; i >= 0; i--)
        {
            var e = entries[i];
            if (s_chatterFocusOnly && focus is not null
                && !string.Equals(e.SpeakerName, focus.Name, StringComparison.OrdinalIgnoreCase)
                && !string.Equals(e.ListenerName, focus.Name, StringComparison.OrdinalIgnoreCase))
                continue;

            var textLines = WrapWords($"\"{e.Text}\"", chatCols, chatCols);
            bool showTr = s_chatterShowTraces && !string.IsNullOrEmpty(e.Trace);
            float rowH = 24f + textLines.Count * 18f + (showTr ? 17f : 0f);
            var row = new UiNode(keys.Node($"log-{idx}"))
            {
                Placement = P(UiLength.Fill, rowH),
                Style = idx % 2 == 0 ? keys.RowEven : keys.RowOdd,
                Tooltip = !string.IsNullOrEmpty(e.Trace) ? e.Trace : "",
                Pickable = !string.IsNullOrEmpty(e.Trace),
            };

            string toPart = string.IsNullOrEmpty(e.ListenerName) ? "" : $" -> {Esc(e.ListenerName)}";
            row.Children.Add(new UiNode(keys.Node($"log-meta-{idx}"), UiNodeKind.Label)
            {
                Placement = P(new UiLength(-12f, 1f), 18f, 8f, 3f), Style = keys.Note,
                Text = $"{HexGold}{Esc(e.SpeakerName)}{HexDim} [{LvText.T(PersonalityProfile.VoiceLabel(e.Voice))} | {LvText.T(e.Topic.ToString())}]{toPart}",
                Pickable = false,
            });
            for (int li = 0; li < textLines.Count; li++)
            {
                row.Children.Add(new UiNode(keys.Node($"log-txt-{idx}-{li}"), UiNodeKind.Label)
                {
                    Placement = P(new UiLength(-16f, 1f), 18f, 12f, 21f + li * 18f), Style = keys.Text,
                    Text = $"{HexBright}{Esc(textLines[li])}",
                    Pickable = false,
                });
            }
            if (showTr)
            {
                row.Children.Add(new UiNode(keys.Node($"log-tr-{idx}"), UiNodeKind.Label)
                {
                    Placement = P(new UiLength(-16f, 1f), 16f, 12f, 21f + textLines.Count * 18f), Style = keys.Note,
                    Text = $"{HexDim}{Esc(FitChars(e.Trace, chatCols))}",
                    Pickable = false,
                });
            }
            scroll.Children.Add(row);
            idx++;
        }
    }

    #endregion

    #region Formatting & Layout Helpers

    static bool CanEditCharacter(LivingVoicesView view, CharacterProfileView p) =>
        !view.Remote
        || view.ViewerControlsNpcs
        || (view.ViewerIsHost && (!p.IsPlayerFaction || p.Faction == view.ViewerFaction))
        || (view.ViewerFaction >= 0 && p.Faction == view.ViewerFaction);

    static bool CanLinkTarget(LivingVoicesView view, CharacterProfileView p) =>
        !view.Remote
        || view.ViewerControlsNpcs
        || !p.IsPlayerFaction
        || (view.ViewerFaction >= 0 && p.Faction == view.ViewerFaction);

    static string FormatStatusNotice(LivingVoicesView view)
    {
        if (view.StatusNotice is { Key.Length: > 0 } sn)
        {
            object arg2 = sn.TranslateArg2 ? LvText.KinLabel(sn.Arg2) : sn.Arg2;
            return LvText.T(sn.Key, sn.Arg1, arg2, sn.Arg3);
        }
        return !string.IsNullOrEmpty(view.StatusFeedback) ? LvText.T(view.StatusFeedback) : "";
    }

    static int ColsForPx(float px) => Math.Max(14, (int)MathF.Floor(px / 7.4f));

    static float MeasureBondButtonsReserve(BondView b, bool canShowRomBtns)
    {
        float rx = 10f + ButtonW(LvText.T("Set... v"), 64f);
        if (!canShowRomBtns) return rx + 4f;
        if (b.Romance is RomanceStage.Partners or RomanceStage.Spouses)
        {
            rx += ButtonW(LvText.T("Break apart"), 84f) + 4f;
            if (b.Romance == RomanceStage.Partners)
                rx += ButtonW(LvText.T("Marry"), 62f) + 4f;
        }
        else if (b.Romance == RomanceStage.Courting)
        {
            rx += ButtonW(LvText.T("Break up"), 70f) + 4f + ButtonW(LvText.T("Nudge"), 58f) + 4f;
        }
        else if (b.Standing is not (SocialStanding.BitterEnemy or SocialStanding.BitterRival or SocialStanding.Disliked)
            && b.Romance != RomanceStage.ExBitter)
        {
            rx += ButtonW(b.Nudged ? LvText.T("Nudged") : LvText.T("Nudge"), 62f) + 4f;
        }
        return rx + 4f;
    }

    static List<string> PackColoredTags(List<(string Hex, string Plain)> items, int maxCols)
    {
        var lines = new List<string>(2);
        if (items.Count == 0) return lines;
        var cur = new System.Text.StringBuilder();
        int used = 0;
        for (int i = 0; i < items.Count; i++)
        {
            string fitted = FitChars(items[i].Plain, maxCols);
            int cols = LvText.Columns(fitted);
            if (used > 0 && used + 2 + cols > maxCols)
            {
                lines.Add(cur.ToString());
                cur.Clear();
                used = 0;
            }
            if (used > 0) { cur.Append("  "); used += 2; }
            cur.Append(items[i].Hex).Append(Esc(fitted));
            used += cols;
        }
        if (cur.Length > 0) lines.Add(cur.ToString());
        return lines;
    }

    static float ButtonW(string shown, float least)
    {
        float px = 14f;
        foreach (char ch in shown) px += ch >= '⺀' ? 13.5f : ch >= 'Ѐ' && ch <= 'ӿ' ? 7.6f : 6.8f;
        return Math.Max(least, px);
    }

    static string FitChars(string text, int maxCols)
    {
        if (string.IsNullOrEmpty(text) || LvText.Columns(text) <= maxCols) return text;
        if (maxCols <= 3) return text[..Math.Min(text.Length, maxCols)];
        int cols = 0, end = 0;
        while (end < text.Length && cols + LvText.Columns(text[end]) <= maxCols - 3)
            cols += LvText.Columns(text[end++]);
        return text[..end].TrimEnd() + "...";
    }

    static string Signed(int v) => v.ToString("+0;-0;0", CultureInfo.InvariantCulture);
    static string BandHex(int v) => v >= 20 ? HexGood : v <= -20 ? HexBad : HexInk;
    static string AxisText(int v) => (v >= 20 ? HexGood : v <= -20 ? HexBad : HexDim) + Signed(v) + HexInk;
    static string Esc(string text) => text.IndexOf('#') >= 0 ? text.Replace("#", "##") : text;

    internal static List<string> WrapWords(string text, int first, int rest)
    {
        var lines = new List<string>();
        var line = new System.Text.StringBuilder();
        int width = Math.Max(first, 10), used = 0;
        foreach (string whole in text.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            string word = whole;
            while (true)
            {
                int cols = LvText.Columns(word);
                if (used > 0 && used + 1 + cols > width)
                {
                    lines.Add(line.ToString());
                    line.Clear();
                    used = 0;
                    width = Math.Max(rest, 10);
                }
                if (cols <= width || used > 0)
                {
                    if (used > 0) { line.Append(' '); used++; }
                    line.Append(word);
                    used += cols;
                    break;
                }
                int end = 0, n = 0;
                while (end < word.Length && n + LvText.Columns(word[end]) <= width) n += LvText.Columns(word[end++]);
                lines.Add(word[..end]);
                word = word[end..];
                width = Math.Max(rest, 10);
            }
        }
        if (line.Length > 0 || lines.Count == 0) lines.Add(line.ToString());
        return lines;
    }

    #endregion
}
