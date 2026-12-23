using System.Numerics;
using Meitou.Data.Ui;
using Meitou.Game.Ui;
using Meitou.Modding;
using Meitou.Simulation;

namespace LivingVoices;

/// <summary>
/// Kenshi-styled interface for Living Voices: right-click "Personality &amp; bonds", HUD character panel voice/mood line, and an overlay
/// window showing the selected character's personality profile, directional regard &amp; shared memories, live topic test triggers, and
/// the room-wide Chatter Log.
/// </summary>
public sealed class LivingVoicesUi : IUiExtension
{
    public string Id => LivingVoicesSystem.ModId;
    public static float UiScale { get; set; } = 1f;
    static float G => Math.Max(1f, UiScale);
    static float Px(float n) => n * G;
    static UiLength Sc(UiLength l) => new(l.Pixels * G, l.Fraction);
    static UiPlacement P(UiLength Width, UiLength Height, UiLength Left = default, UiLength Top = default, UiLength? Right = null, UiLength? Bottom = null)
        => new(Sc(Width), Sc(Height), Sc(Left), Sc(Top), Right is { } r ? Sc(r) : null, Bottom is { } b ? Sc(b) : null);

    static readonly Vector4 Ink = new(0.86f, 0.82f, 0.71f, 1f);
    static readonly Vector4 Lit = new(1.00f, 0.85f, 0.45f, 1f);
    static readonly Vector4 Dim = new(0.61f, 0.58f, 0.49f, 1f);
    const string HexInk = "#DBD1B5", HexBright = "#F2E6C8", HexDim = "#9C937E", HexGold = "#FFD973", HexGood = "#8EC97A", HexBad = "#E08275";

    sealed record Keys(
        string Panel, string Card, string HeaderBar, string GroupHead,
        string RowEven, string RowOdd,
        string TitleLeft, string Text, string RightText, string Note,
        string Small, string SmallChosen, string Backdrop,
        string Do, Func<string, string> Node);

    static bool s_open;
    static int s_tab; // 0 = Profile & Bonds, 1 = Chatter Log
    static ulong s_focusLastingId;

    internal static string ActionKey { get; private set; } = "";
    internal static Func<string, string> NodeKey { get; private set; } = static id => id;

    public static void OpenFor(ulong lastingId)
    {
        s_focusLastingId = lastingId;
        s_tab = 0;
        s_open = true;
    }

    public static void OpenLog()
    {
        s_tab = 1;
        s_open = true;
    }

    public static void Close() => s_open = false;

    public void Register(UiRegistration registration)
    {
        registration.AddCharacterMenuVerbs(MenuVerbs);
        registration.AddCharacterPanelLines(CharacterPanelLines);
        SpeechBridge.RegisterDialogueHooks(registration);

        var btn = new UiStyle { Skin = "Kenshi_Button1Skin", Text = Ink, TextAlign = "Center", FontName = "Kenshi_StandardFont_Medium", TextScale = 0.86f };
        var keys = new Keys(
            Panel: registration.RegisterStyle("panel", new UiStyle { Skin = "Kenshi_FloatingPanelSkin", Background = new(0.10f, 0.09f, 0.08f, 0.96f), Text = Ink }),
            Card: registration.RegisterStyle("card", new UiStyle { Background = new(0.08f, 0.07f, 0.06f, 0.92f), Text = Ink }),
            HeaderBar: registration.RegisterStyle("header", new UiStyle { Background = new(0.14f, 0.12f, 0.10f, 0.96f), Text = Ink }),
            GroupHead: registration.RegisterStyle("group", new UiStyle { Background = new(0.15f, 0.13f, 0.10f, 0.95f), Text = new(0.76f, 0.68f, 0.48f, 1), TextScale = 0.85f, TextPadding = new(8, 0, 8, 0) }),
            RowEven: registration.RegisterStyle("row-even", new UiStyle { Background = new(0.10f, 0.09f, 0.07f, 0.85f), Text = Ink }),
            RowOdd: registration.RegisterStyle("row-odd", new UiStyle { Background = new(0.12f, 0.10f, 0.08f, 0.85f), Text = Ink }),
            TitleLeft: registration.RegisterStyle("title-left", new UiStyle { Text = new(0.95f, 0.89f, 0.75f, 1), TextAlign = "Left VCenter", FontName = "Kenshi_StandardFont_Medium", TextScale = 1.05f }),
            Text: registration.RegisterStyle("text", new UiStyle { Text = Ink, TextScale = 0.88f }),
            RightText: registration.RegisterStyle("right-text", new UiStyle { Text = Ink, TextAlign = "Right VCenter", TextScale = 0.88f }),
            Note: registration.RegisterStyle("note", new UiStyle { Text = Dim, TextScale = 0.84f }),
            Small: registration.RegisterStyle("small", btn),
            SmallChosen: registration.RegisterStyle("small-chosen", btn with { Text = Lit }),
            Backdrop: registration.RegisterStyle("backdrop", new UiStyle()),
            Do: registration.RegisterAction("do", c => HandleAction(c.Argument)),
            Node: registration.Key);

        ActionKey = keys.Do;
        NodeKey = keys.Node;
        if (FiefdomBridge.IsAttached)
            FiefdomBridge.RegisterWindowHook();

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
        string voiceVal = voiceKnown ? $"{LvText.T(PersonalityProfile.VoiceLabel(pv.Voice))}{moodPart}" : $"{LvText.T("Unknown")}{moodPart}";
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

    static void Send(SimCommand cmd)
    {
        if (LivingVoicesSystem.Context is { } ctx) ctx.Enqueue(cmd with { Tick = ctx.Tick });
    }

    static void HandleAction(string argument)
    {
        int colon = argument.IndexOf(':');
        string verb = colon < 0 ? argument : argument[..colon];
        string value = colon < 0 ? "" : argument[(colon + 1)..];
        switch (verb)
        {
            case "close":
                s_open = false;
                break;
            case "tab":
                s_tab = value == "1" ? 1 : 0;
                break;
            case "focus":
                if (ulong.TryParse(value, out ulong lid))
                {
                    s_focusLastingId = lid;
                    s_tab = 0;
                    s_open = true;
                }
                break;
            case "cycle":
            {
                var keys = LivingVoicesSystem.View.ByLastingId.Keys.OrderBy(k => k).ToList();
                if (keys.Count > 0)
                {
                    int idx = keys.IndexOf(s_focusLastingId);
                    int step = value == "prev" ? -1 : 1;
                    idx = idx < 0 ? 0 : (idx + step + keys.Count) % keys.Count;
                    s_focusLastingId = keys[idx];
                    s_tab = 0;
                }
                break;
            }
            case "reveal":
                if (ulong.TryParse(value, out ulong revealLid) && revealLid != 0)
                    Send(new RevealCharacterTraitsCommand(revealLid) { Tick = 0 });
                break;
            case "speak":
                if (int.TryParse(value, out int topicIdx) && LivingVoicesSystem.View.ByLastingId.TryGetValue(s_focusLastingId, out var pv))
                    Send(new TriggerBanterCommand(pv.Id, (DialogueTopic)topicIdx) { Tick = 0 });
                break;
            case "rank":
                if (ulong.TryParse(value, out ulong rlid) && LivingVoicesSystem.View.ByLastingId.TryGetValue(rlid, out var rpv))
                    Send(new SetRankCommand(rpv.Id, NextRank(rpv.Rank), rlid) { Tick = 0 });
                break;
            case "facrank":
                if (ulong.TryParse(value, out ulong flid) && LivingVoicesSystem.View.ByLastingId.TryGetValue(flid, out var fpv) && fpv.Faction >= 0)
                    Send(new SetFactionBaseRankCommand(fpv.Faction, NextRank(fpv.FactionBaseRank)) { Tick = 0 });
                break;
            case "sqrank":
                if (ulong.TryParse(value, out ulong slid) && LivingVoicesSystem.View.ByLastingId.TryGetValue(slid, out var spv) && spv.SquadId >= 0)
                    Send(new SetSquadBaseRankCommand(spv.SquadId, NextRank(spv.SquadBaseRank)) { Tick = 0 });
                break;
            case "migrate":
                Send(new ApplyPresetMigrationCommand(value == "apply") { Tick = 0 });
                break;
        }
    }

    static RankTier NextRank(RankTier current) => current switch
    {
        RankTier.Auto => RankTier.Slave,
        RankTier.Slave => RankTier.Recruit,
        RankTier.Recruit => RankTier.Member,
        RankTier.Member => RankTier.Officer,
        RankTier.Officer => RankTier.Commander,
        _ => RankTier.Auto,
    };

    static UiNode BuildMigrationPrompt(UiFrameContext frame, Keys keys, MigrationPromptView mig)
    {
        const float winW = 520f, winH = 260f;
        float vw = frame.Viewport.Width / G, vh = frame.Viewport.Height / G;
        float left = Math.Max(8f, (vw - winW) * 0.5f);
        float top = Math.Max(8f, (vh - winH) * 0.5f);

        var root = new UiNode(keys.Node("mig-root")) { Placement = P(vw, vh, 0f, 0f), Pickable = false };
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
            Text = "Keep existing profiles", Action = keys.Do, Argument = "migrate:keep",
        });

        root.Children.Add(panel);
        return root;
    }

    static UiNode BuildWindow(UiFrameContext frame, Keys keys)
    {
        var view = LivingVoicesSystem.View;
        if (!view.Remote && view.PendingMigration is { } mig)
            return BuildMigrationPrompt(frame, keys, mig);

        if (!s_open)
            return new UiNode(keys.Node("root")) { Visible = false, Pickable = false };
        CharacterProfileView? focus = s_focusLastingId != 0 && view.ByLastingId.TryGetValue(s_focusLastingId, out var found)
            ? found
            : view.ByLastingId.Values.FirstOrDefault();
        if (focus is not null) s_focusLastingId = focus.LastingId;

        const float winW = 680f, winH = 480f;
        float vw = frame.Viewport.Width / G, vh = frame.Viewport.Height / G;
        float left = Math.Max(8f, (vw - winW) * 0.5f);
        float top = Math.Max(8f, (vh - winH) * 0.5f);

        var root = new UiNode(keys.Node("root")) { Placement = P(vw, vh, 0f, 0f), Pickable = false };
        root.Children.Add(new UiNode(keys.Node("backdrop"), UiNodeKind.Button)
        {
            Placement = P(vw, vh, 0f, 0f), Style = keys.Backdrop, Action = keys.Do, Argument = "close",
        });

        var panel = new UiNode(keys.Node("panel")) { Placement = P(winW, winH, left, top), Style = keys.Panel };

        // Header bar
        var header = new UiNode(keys.Node("header")) { Placement = P(winW - 16f, 34f, 8f, 8f), Style = keys.HeaderBar };
        header.Children.Add(new UiNode(keys.Node("title"), UiNodeKind.Label)
        {
            Placement = P(320f, 26f, 10f, 4f), Style = keys.TitleLeft,
            Text = $"{HexGold}Living Voices  {HexDim}{LvText.T("({1} profiles, {2} bonds)", view.ProfileCount, view.BondCount)}",
        });
        // The three buttons sit right to left, each as wide as its shown text needs (English keeps 52, 116 and 124).
        string chatterText = LvText.T("Chatter ({1})", view.ChatterLog.Count);
        float closeW = ButtonW(LvText.T("Close"), 52f), chatterW = ButtonW(chatterText, 116f), profileW = ButtonW(LvText.T("Profile & Bonds"), 124f);
        header.Children.Add(new UiNode(keys.Node("tab-0"), UiNodeKind.Button)
        {
            Placement = P(profileW, 24f, Right: 18f + closeW + chatterW, Top: 5f), Style = s_tab == 0 ? keys.SmallChosen : keys.Small,
            Text = "Profile & Bonds", Action = keys.Do, Argument = "tab:0",
        });
        header.Children.Add(new UiNode(keys.Node("tab-1"), UiNodeKind.Button)
        {
            Placement = P(chatterW, 24f, Right: 12f + closeW, Top: 5f), Style = s_tab == 1 ? keys.SmallChosen : keys.Small,
            Text = chatterText, Action = keys.Do, Argument = "tab:1",
        });
        header.Children.Add(new UiNode(keys.Node("close"), UiNodeKind.Button)
        {
            Placement = P(closeW, 24f, Right: 6f, Top: 5f), Style = keys.Small,
            Text = "Close", Action = keys.Do, Argument = "close",
        });
        panel.Children.Add(header);

        var body = new UiNode(keys.Node("body")) { Placement = P(winW - 16f, winH - 58f, 8f, 48f), Style = keys.Card };
        var scroll = new UiNode(keys.Node("scroll"), UiNodeKind.ScrollView)
        {
            Placement = P(winW - 24f, winH - 66f, 4f, 4f), Flow = UiFlow.Column, Gap = Px(4f), Padding = Px(4f), ScrollBar = true, ScrollStep = Px(24f),
        };

        if (s_tab == 0)
            BuildProfileTab(scroll, keys, focus);
        else
            BuildLogTab(scroll, keys, view.ChatterLog);

        body.Children.Add(scroll);
        panel.Children.Add(body);
        root.Children.Add(panel);
        return root;
    }

    static void BuildProfileTab(UiNode scroll, Keys keys, CharacterProfileView? focus)
    {
        if (focus is null)
        {
            scroll.Children.Add(new UiNode(keys.Node("empty-profile"), UiNodeKind.Label)
            {
                Placement = P(UiLength.Fill, 26f), Style = keys.Note,
                Text = "  " + LvText.T("No profiled characters yet. Let a couple of seconds pass in game."),
            });
            return;
        }

        bool voiceKnown = (focus.Known & ProfileKnowledge.VoiceAndVocabulary) != 0;
        bool baseKnown = (focus.Known & ProfileKnowledge.BasePersonality) != 0;
        bool stressKnown = (focus.Known & ProfileKnowledge.StressStyle) != 0;
        bool axesKnown = (focus.Known & ProfileKnowledge.AxesAndValues) != 0;
        bool scarsKnown = (focus.Known & ProfileKnowledge.Scars) != 0;

        var hdrRow = new UiNode(keys.Node("prof-hdr-row")) { Placement = P(UiLength.Fill, 24f), Style = keys.GroupHead };
        string hdrVoice = LvText.T(voiceKnown ? PersonalityProfile.VoiceLabel(focus.Voice) : "Unknown voice");
        string hdrBase = LvText.T(baseKnown ? StockPersonality.NameOf(focus.BasePersonality) : "Unknown personality");
        hdrRow.Children.Add(new UiNode(keys.Node("prof-hdr"), UiNodeKind.Label)
        {
            Placement = P(new UiLength(-64f, 1f), 24f, 0f, 0f), Style = keys.GroupHead,
            Text = $"{HexBright}{Esc(focus.Name)}  {HexGold}· {hdrVoice}  {HexDim}· {hdrBase} · {LvText.T(PersonalityProfile.CultureLabel(focus.Culture))} · {LvText.T("Mood: {1}", LvText.T(PersonalityProfile.MoodLabel(focus.Mood)))}",
        });
        if (LivingVoicesSystem.View.ByLastingId.Count > 1)
        {
            hdrRow.Children.Add(new UiNode(keys.Node("cycle-prev"), UiNodeKind.Button)
            {
                Placement = P(24f, 20f, Right: 32f, Top: 2f), Style = keys.Small,
                Text = "<", Action = keys.Do, Argument = "cycle:prev",
            });
            hdrRow.Children.Add(new UiNode(keys.Node("cycle-next"), UiNodeKind.Button)
            {
                Placement = P(24f, 20f, Right: 4f, Top: 2f), Style = keys.Small,
                Text = ">", Action = keys.Do, Argument = "cycle:next",
            });
        }
        scroll.Children.Add(hdrRow);
        var axesRow = new UiNode(keys.Node("prof-axes-row")) { Placement = P(UiLength.Fill, 24f), Pickable = false };
        axesRow.Children.Add(new UiNode(keys.Node("prof-axes"), UiNodeKind.Label)
        {
            Placement = P(new UiLength(-184f, 1f), 22f, 0f, 1f), Style = axesKnown ? keys.Text : keys.Note,
            Text = axesKnown
                ? "  " + LvText.T("Warmth {1}   Boldness {2}   Pride {3}   Cadence {4}",
                    AxisText(focus.Warmth), AxisText(focus.Boldness), AxisText(focus.Pride), AxisText(focus.Cadence))
                : "  " + LvText.T("Temperament: Unknown (uncovered through dialogue exchanges)"),
        });
        string rankText = focus.Rank == RankTier.Auto
            ? LvText.T("Rank: Auto ({1})", LvText.T(PersonalityProfile.RankLabel(focus.EffectiveRank)))
            : LvText.T("Rank: {1}", LvText.T(PersonalityProfile.RankLabel(focus.Rank)));
        axesRow.Children.Add(new UiNode(keys.Node("rank-cycle-btn"), UiNodeKind.Button)
        {
            Placement = P(176f, 20f, Right: 4f, Top: 2f), Style = keys.Small,
            Text = rankText,
            Tooltip = LvText.T("Click to cycle this character's personal rank (Auto inherits from Squad base, then Faction base)."),
            Action = keys.Do, Argument = $"rank:{focus.LastingId}",
        });
        scroll.Children.Add(axesRow);

        if (focus.Faction >= 0)
        {
            var defaultsRow = new UiNode(keys.Node("rank-defaults-row")) { Placement = P(UiLength.Fill, 24f), Pickable = false };
            defaultsRow.Children.Add(new UiNode(keys.Node("faction-rank-btn"), UiNodeKind.Button)
            {
                Placement = P(220f, 20f, 6f, 2f), Style = focus.FactionBaseRank != RankTier.Auto ? keys.SmallChosen : keys.Small,
                Text = LvText.T("Faction base: {1}", LvText.T(PersonalityProfile.RankLabel(focus.FactionBaseRank))),
                Tooltip = LvText.T("Default rank for everyone in this faction whose personal rank is Auto."),
                Action = keys.Do, Argument = $"facrank:{focus.LastingId}",
            });
            if (focus.SquadId >= 0 && !string.IsNullOrEmpty(focus.SquadName))
            {
                string sqLabel = focus.SquadName.Length <= 16 ? focus.SquadName : focus.SquadName[..14] + "..";
                defaultsRow.Children.Add(new UiNode(keys.Node("squad-rank-btn"), UiNodeKind.Button)
                {
                    Placement = P(270f, 20f, 232f, 2f), Style = focus.SquadBaseRank != RankTier.Auto ? keys.SmallChosen : keys.Small,
                    Text = LvText.T("Squad ({1}): {2}", Esc(sqLabel), LvText.T(PersonalityProfile.RankLabel(focus.SquadBaseRank))),
                    Tooltip = LvText.T("Default rank for everyone in squad '{1}' whose personal rank is Auto (overrides Faction base).", focus.SquadName),
                    Action = keys.Do, Argument = $"sqrank:{focus.LastingId}",
                });
            }
            scroll.Children.Add(defaultsRow);
        }

        string vocabPart = LvText.T(voiceKnown ? IndividualityRoll.RegisterLabel(focus.Register) : "Unknown");
        string stressPart = LvText.T(stressKnown ? focus.StressStyle.ToString() : "Unknown");
        string valuesPart = "   " + LvText.T("Values: {1}",
            axesKnown && !string.IsNullOrEmpty(focus.ValuesSummary) ? Esc(LvText.List(focus.ValuesSummary)) : LvText.T("Unknown"));
        scroll.Children.Add(new UiNode(keys.Node("prof-indiv"), UiNodeKind.Label)
        {
            Placement = P(UiLength.Fill, 20f), Style = keys.Note,
            Text = "  " + LvText.T("Vocabulary: {1}   Stress style: {2}", vocabPart, stressPart) + valuesPart,
        });
        if (scarsKnown && !string.IsNullOrEmpty(focus.ScarsSummary))
        {
            scroll.Children.Add(new UiNode(keys.Node("prof-scars"), UiNodeKind.Label)
            {
                Placement = P(UiLength.Fill, 20f), Style = keys.Note,
                Text = "  " + LvText.T("Formative scars: {1}", Esc(LvText.List(focus.ScarsSummary))),
            });
        }

        // Traits block + unified debug reveal button whenever any personality detail or trait is still hidden.
        int hiddenCount = 0;
        if (focus.Traits.Count > 0)
        {
            for (int ti = 0; ti < focus.Traits.Count; ti++)
            {
                var tr = focus.Traits[ti];
                if (!tr.Known) { hiddenCount++; continue; }
                string tagWord = tr.Criminal ? LvText.T("[Criminal]") + " " : tr.Social ? LvText.T("[Social]") + " " : "";
                string tag = tagWord.Length == 0 ? "" : (tr.Criminal ? HexBad : HexGold) + tagWord;
                string trName = LvText.T(tr.Name);
                // Labels do not wrap: the summary is laid out over as many lines as it needs (TraitLineChars a line).
                var lines = WrapWords(LvText.T(tr.Summary), TraitLineChars - 2 - LvText.Columns(tagWord) - LvText.Columns(trName) - 2, TraitLineChars - 6);
                for (int li = 0; li < lines.Count; li++)
                {
                    scroll.Children.Add(new UiNode(keys.Node(li == 0 ? $"trait-{ti}" : $"trait-{ti}-{li}"), UiNodeKind.Label)
                    {
                        Placement = P(UiLength.Fill, 20f), Style = keys.Text,
                        Text = li == 0 ? $"  {tag}{HexBright}{Esc(trName)}{HexDim}: {Esc(lines[0])}" : $"      {HexDim}{Esc(lines[li])}",
                    });
                }
            }
        }
        bool anyHiddenProfile = focus.Known != ProfileKnowledge.All;
        if (hiddenCount > 0 || anyHiddenProfile)
        {
            string label = "  " + (hiddenCount > 0
                ? LvText.P("{1} trait and other personality details not yet uncovered.",
                    "{1} traits and other personality details not yet uncovered.", hiddenCount, hiddenCount)
                : LvText.T("Some personality details not yet uncovered through conversation."));
            var hiddenRow = new UiNode(keys.Node("trait-hidden-row")) { Placement = P(UiLength.Fill, 22f), Pickable = false };
            float revealW = ButtonW(LvText.T("Reveal all (debug)"), 136f);
            hiddenRow.Children.Add(new UiNode(keys.Node("trait-hidden"), UiNodeKind.Label)
            {
                Placement = P(new UiLength(-(revealW + 8f), 1f), 20f, 0f, 1f), Style = keys.Note,
                Text = label,
            });
            hiddenRow.Children.Add(new UiNode(keys.Node("trait-reveal-btn"), UiNodeKind.Button)
            {
                Placement = P(revealW, 20f, Right: 4f, Top: 1f), Style = keys.Small,
                Text = "Reveal all (debug)", Action = keys.Do, Argument = $"reveal:{focus.LastingId}",
            });
            scroll.Children.Add(hiddenRow);
        }

        // Live topic test bar
        var speakRow = new UiNode(keys.Node("speak-row")) { Placement = P(UiLength.Fill, 26f), Pickable = false };
        (string Label, DialogueTopic Topic)[] topics =
        [
            ("Banter", DialogueTopic.TavernChatter),
            ("Patching Up", DialogueTopic.PatchingUp),
            ("After Battle", DialogueTopic.AfterBattle),
            ("Road Arrival", DialogueTopic.RoadArrival),
            ("Crime", DialogueTopic.CrimeReaction),
            ("Grief", DialogueTopic.Grief),
        ];
        float x = 4f;
        for (int i = 0; i < topics.Length; i++)
        {
            string topicLabel = LvText.T(topics[i].Label);
            float bw = LvText.Columns(topicLabel) * 7.2f + 16f;
            speakRow.Children.Add(new UiNode(keys.Node($"speak-{i}"), UiNodeKind.Button)
            {
                Placement = P(bw, 22f, x, 2f), Style = keys.Small,
                Text = topicLabel, Action = keys.Do, Argument = $"speak:{(int)topics[i].Topic}",
            });
            x += bw + 4f;
        }
        scroll.Children.Add(speakRow);

        scroll.Children.Add(new UiNode(keys.Node("bonds-hdr"), UiNodeKind.Label)
        {
            Placement = P(UiLength.Fill, 22f), Style = keys.GroupHead,
            Text = LvText.T("Directional Bonds ({1})", focus.Bonds.Count),
        });

        if (focus.Bonds.Count == 0)
        {
            scroll.Children.Add(new UiNode(keys.Node("bonds-empty"), UiNodeKind.Label)
            {
                Placement = P(UiLength.Fill, 24f), Style = keys.Note,
                Text = "  " + LvText.T("No personal bonds recorded yet."),
            });
            // Its own line, wrapped: the window is about 100 characters of this text wide, and one line ran past its edge.
            var how = WrapWords(LvText.T("Fighting side by side, bandaging, carrying, trading or traveling together builds them."), BondsHowChars, BondsHowChars);
            for (int h = 0; h < how.Count; h++)
                scroll.Children.Add(new UiNode(keys.Node(h == 0 ? "bonds-empty-how" : $"bonds-empty-how-{h}"), UiNodeKind.Label)
                {
                    Placement = P(UiLength.Fill, 24f), Style = keys.Note,
                    Text = "  " + how[h],
                });
            return;
        }

        for (int i = 0; i < focus.Bonds.Count; i++)
        {
            var b = focus.Bonds[i];
            var row = new UiNode(keys.Node($"bond-{i}"))
            {
                Placement = P(UiLength.Fill, b.Memories.Count > 0 ? 44f : 26f), Style = i % 2 == 0 ? keys.RowEven : keys.RowOdd,
            };
            row.Children.Add(new UiNode(keys.Node($"bond-btn-{i}"), UiNodeKind.Button)
            {
                Placement = P(150f, 20f, 6f, 3f), Style = keys.Small,
                Text = Esc(b.TargetName), Action = keys.Do, Argument = $"focus:{b.TargetId}",
            });
            string monikerNote = string.IsNullOrEmpty(b.Moniker) ? "" : "  " + LvText.T("(calls \"{1}\")", Esc(SpokenLanguage.Term(b.Moniker, listenerFemale: false)));
            row.Children.Add(new UiNode(keys.Node($"bond-reg-{i}"), UiNodeKind.Label)
            {
                Placement = P(new UiLength(-166f, 1f), 20f, 162f, 3f), Style = keys.Text,
                Text = $"{Esc(LvText.Regard(b.RegardText))}{monikerNote}",
            });
            if (b.Memories.Count > 0)
            {
                row.Children.Add(new UiNode(keys.Node($"bond-mem-{i}"), UiNodeKind.Label)
                {
                    Placement = P(new UiLength(-12f, 1f), 18f, 8f, 24f), Style = keys.Note,
                    Text = LvText.T("Memories: {1}", Esc(string.Join(", ", b.Memories.Select(LvText.Memory)))),
                });
            }
            scroll.Children.Add(row);
        }
    }

    static void BuildLogTab(UiNode scroll, Keys keys, IReadOnlyList<ChatterLogEntry> entries)
    {
        if (entries.Count == 0)
        {
            scroll.Children.Add(new UiNode(keys.Node("log-empty"), UiNodeKind.Label)
            {
                Placement = P(UiLength.Fill, 26f), Style = keys.Note,
                Text = "  " + LvText.T("No dynamic lines spoken yet. Press a topic button on the Profile tab."),
            });
            return;
        }

        // Show newest entries first so the latest exchange is immediately visible.
        for (int i = entries.Count - 1; i >= 0; i--)
        {
            var e = entries[i];
            int idx = entries.Count - 1 - i;
            string toPart = string.IsNullOrEmpty(e.ListenerName) ? "" : $" -> {Esc(e.ListenerName)}";
            var row = new UiNode(keys.Node($"log-{idx}"))
            {
                Placement = P(UiLength.Fill, string.IsNullOrEmpty(e.Trace) ? 42f : 56f), Style = idx % 2 == 0 ? keys.RowEven : keys.RowOdd,
            };
            row.Children.Add(new UiNode(keys.Node($"log-meta-{idx}"), UiNodeKind.Label)
            {
                Placement = P(new UiLength(-12f, 1f), 18f, 6f, 2f), Style = keys.Note,
                Text = $"{HexGold}{Esc(e.SpeakerName)}{HexDim} [{LvText.T(PersonalityProfile.VoiceLabel(e.Voice))} | {LvText.T(e.Topic.ToString())}]{toPart}",
            });
            row.Children.Add(new UiNode(keys.Node($"log-text-{idx}"), UiNodeKind.Label)
            {
                Placement = P(new UiLength(-12f, 1f), 18f, 10f, 19f), Style = keys.Text,
                Text = $"{HexBright}\"{Esc(e.Text)}\"",
            });
            if (!string.IsNullOrEmpty(e.Trace))
            {
                // Labels do not clip, so a long trace ran past the window's edge: show its start, the whole in the tooltip.
                row.Children.Add(new UiNode(keys.Node($"log-trace-{idx}"), UiNodeKind.Label)
                {
                    Placement = P(new UiLength(-12f, 1f), 16f, 10f, 38f), Style = keys.Note,
                    Text = $"{HexDim}{Esc(ShortTrace(e.Trace))}",
                    Tooltip = e.Trace.Length > TraceShown ? e.Trace : "",
                    Pickable = e.Trace.Length > TraceShown,
                });
            }
            scroll.Children.Add(row);
        }
    }

    // The most Note-style character widths of the empty-bonds hint on one line (the English hint, 86, stays one line).
    const int BondsHowChars = 88;
    /// <summary>A small button's width for its shown text, never under <paramref name="least"/> (the English width).</summary>
    static float ButtonW(string shown, float least)
    {
        // Measured at the Small style: Latin about 7 pixels a letter, Cyrillic about 8, Chinese, Japanese and Korean about 14.
        float px = 10f;
        foreach (char ch in shown) px += ch >= '⺀' ? 14f : ch >= 'Ѐ' && ch <= 'ӿ' ? 8f : 7f;
        return Math.Max(least, px);
    }
    static string Signed(int v) => v.ToString("+0;-0;0", System.Globalization.CultureInfo.InvariantCulture);
    static string AxisText(int v) => (v >= 20 ? HexGood : v <= -20 ? HexBad : HexDim) + Signed(v) + HexInk;
    // The most trace characters that fit the Chatter tab's width at the Note style.
    const int TraceShown = 84;
    static string ShortTrace(string trace) => trace.Length <= TraceShown ? trace : trace[..(TraceShown - 3)] + "...";
    static string Esc(string text) => text.IndexOf('#') >= 0 ? text.Replace("#", "##") : text;

    /// <summary>The characters of body text a line of the window holds, with room to spare (labels do not wrap).</summary>
    const int TraitLineChars = 88;

    /// <summary>
    /// Splits <paramref name="text"/> at spaces into lines of at most <paramref name="first"/> characters, then <paramref name="rest"/>
    /// (a word longer than a line gets a line of its own).
    /// </summary>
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
                // A run longer than a line (Chinese has no spaces): a line's worth of it, the rest on the next.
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
}
