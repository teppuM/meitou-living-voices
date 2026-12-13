using Meitou.Game.Ui;
using Meitou.Localisation;
using Meitou.Simulation;
using Meitou.Simulation.Dialogue;

namespace LivingVoices;

/// <summary>
/// One scheduled speech turn in a multi-character ambient exchange.
/// </summary>
public sealed record ScheduledTurn(
    long DueTick,
    CharacterId Speaker,
    ulong SpeakerLastingId,
    string SpeakerName,
    VoiceArchetype SpeakerVoice,
    MoodKind SpeakerMood,
    CharacterId Listener,
    ulong ListenerLastingId,
    string ListenerName,
    DialogueTopic Topic,
    string Text,
    int Tension = 0,
    string Trace = "",
    bool Large = false,
    bool Interrupting = false);

/// <summary>
/// One completed spoken line recorded in the live Chatter Log so players and testers can audit dialogue quality in-game.
/// </summary>
public sealed record ChatterLogEntry(
    double GameHours,
    string SpeakerName,
    VoiceArchetype Voice,
    MoodKind Mood,
    string ListenerName,
    DialogueTopic Topic,
    string Text,
    string Trace = "",
    int Faction = -1);

/// <summary>
/// Bridge between Living Voices' deterministic dialogue engine and MeitouClient's speech chain, dialogue token, and
/// speaker-aware shown-text hooks.
/// </summary>
internal sealed class SpeechBridge
{
    public const int MaxLogEntries = 80;
    public const int UnresolvedTensionThreshold = 40;
    const float TurnPauseSeconds = 0.7f;
    const float DropoutWaitSeconds = 1.5f;

    sealed class ActiveChain(int chainId, IReadOnlyList<ScheduledTurn> turns, int faction)
    {
        public int ChainId { get; } = chainId;
        public int Faction { get; } = faction;
        public IReadOnlyList<ScheduledTurn> Turns { get; } = turns;
        public int ProcessedTurns;
    }

    readonly List<ActiveChain> _activeChains = [];
    readonly List<ScheduledTurn> _fallbackPending = [];
    readonly List<ChatterLogEntry> _log = [];

    public IReadOnlyList<ChatterLogEntry> LogEntries => _log;
    public bool HasActiveChain => _activeChains.Count > 0 || _fallbackPending.Count > 0;

    /// <summary>
    /// Whether an exchange of <paramref name="faction"/>'s people is still being spoken (one of no known faction, or a fallback
    /// line, counts for everyone). One faction in a game of one's own; each clan its own on a server.
    /// </summary>
    public bool HasActiveChainFor(int faction)
    {
        if (_fallbackPending.Count > 0) return true;
        for (int i = 0; i < _activeChains.Count; i++)
            if (_activeChains[i].Faction == faction || _activeChains[i].Faction < 0) return true;
        return false;
    }

    public bool HasPendingFor(CharacterId speaker)
    {
        for (int i = 0; i < _activeChains.Count; i++)
        {
            var chain = _activeChains[i];
            for (int t = chain.ProcessedTurns; t < chain.Turns.Count; t++)
                if (chain.Turns[t].Speaker == speaker) return true;
        }
        for (int i = 0; i < _fallbackPending.Count; i++)
            if (_fallbackPending[i].Speaker == speaker) return true;
        return false;
    }

    public void Clear()
    {
        _activeChains.Clear();
        _fallbackPending.Clear();
        _log.Clear();
    }

    /// <summary>
    /// Starts a single or multi-speaker timed exchange through <see cref="DialogueSystem.StartChain"/> so bubbles carry
    /// Facing, Large, Interrupting, Logged, and non-blocking Holds=false options and yield cleanly to game conversations.
    /// </summary>
    public void QueueExchange(World world, IReadOnlyList<ScheduledTurn> turns, DialogueSystem? dialogue, int faction = -1)
    {
        if (turns.Count == 0) return;

        if (dialogue is not null)
        {
            var speechTurns = new SpeechTurn[turns.Count];
            for (int i = 0; i < turns.Count; i++)
            {
                var turn = turns[i];
                speechTurns[i] = new SpeechTurn(turn.Speaker, turn.Text)
                {
                    Options = new SpeechOptions
                    {
                        Large = turn.Large,
                        Interrupting = turn.Interrupting,
                        Facing = turn.Listener,
                        Logged = true,
                        Holds = false,
                    },
                    PauseAfter = TurnPauseSeconds,
                };
            }

            int chainId = dialogue.StartChain(world, speechTurns, new SpeechChainOptions
            {
                OnDropout = SpeechChainDropout.Skip,
                WaitSeconds = DropoutWaitSeconds,
            });
            if (chainId > 0)
            {
                _activeChains.Add(new ActiveChain(chainId, [.. turns], faction));
                return;
            }
        }

        for (int i = 0; i < turns.Count; i++)
            _fallbackPending.Add(turns[i]);
    }

    /// <summary>
    /// Polls active <see cref="DialogueSystem"/> speech chains during <see cref="LivingVoicesSystem.SlowWorld"/> to record
    /// completed lines in the Chatter Log and convert dropped high-tension turns into <see cref="MemoryKind.UnresolvedExchange"/>
    /// memories.
    /// </summary>
    public bool Step(World world, DialogueSystem? dialogue, Action<ScheduledTurn>? onHighTensionInterrupted = null)
    {
        bool emitted = false;

        if (dialogue is not null && _activeChains.Count > 0)
        {
            for (int i = _activeChains.Count - 1; i >= 0; i--)
            {
                var chain = _activeChains[i];
                var status = dialogue.ChainStatus(chain.ChainId);

                int doneCount = Math.Min(status.Turn, chain.Turns.Count);
                for (int t = chain.ProcessedTurns; t < doneCount; t++)
                {
                    var turn = chain.Turns[t];
                    if (WasSkipped(status.Skipped, t))
                    {
                        if (turn.Tension >= UnresolvedTensionThreshold && turn.ListenerLastingId != 0)
                            onHighTensionInterrupted?.Invoke(turn);
                    }
                    else
                    {
                        RecordLog(world, turn);
                        emitted = true;
                    }
                }
                chain.ProcessedTurns = doneCount;

                if (status.State != SpeechChainState.Running)
                {
                    if (status.State == SpeechChainState.Stopped)
                    {
                        for (int t = chain.ProcessedTurns; t < chain.Turns.Count; t++)
                        {
                            var turn = chain.Turns[t];
                            if (turn.Tension >= UnresolvedTensionThreshold && turn.ListenerLastingId != 0)
                                onHighTensionInterrupted?.Invoke(turn);
                        }
                    }
                    _activeChains.RemoveAt(i);
                }
            }
        }

        if (_fallbackPending.Count > 0)
        {
            for (int i = _fallbackPending.Count - 1; i >= 0; i--)
            {
                var turn = _fallbackPending[i];
                if (turn.DueTick > world.Tick) continue;
                _fallbackPending.RemoveAt(i);

                if (!CanSpeakNow(world, turn.Speaker, dialogue))
                {
                    if (turn.Tension >= UnresolvedTensionThreshold && turn.ListenerLastingId != 0)
                        onHighTensionInterrupted?.Invoke(turn);
                    continue;
                }

                world.Bark(turn.Speaker, turn.Text);
                RecordLog(world, turn);
                emitted = true;
            }
        }

        return emitted;
    }

    static bool WasSkipped(IReadOnlyList<SkippedTurn> skipped, int turnIndex)
    {
        for (int i = 0; i < skipped.Count; i++)
            if (skipped[i].Turn == turnIndex) return true;
        return false;
    }

    void RecordLog(World world, ScheduledTurn turn)
    {
        // A played speaker's faction, so a joined player's Chatter Log keeps to their own people (multiplayer clans); anyone
        // else's line (-1) stays in every player's log.
        int faction = world.Characters.TryResolveNext(turn.Speaker, out int slot) && world.Characters.Cold(slot) is { } speaker
            && LivingVoicesNet.SideOf(world, speaker) is { } side ? side.Index : -1;
        _log.Add(new ChatterLogEntry(world.GameHours, turn.SpeakerName, turn.SpeakerVoice, turn.SpeakerMood,
            turn.ListenerName, turn.Topic, turn.Text, turn.Trace, faction));
        if (_log.Count > MaxLogEntries) _log.RemoveAt(0);

        string toPart = string.IsNullOrEmpty(turn.ListenerName) ? "" : $" to {turn.ListenerName}";
        string tracePart = string.IsNullOrEmpty(turn.Trace) ? "" : $" [{turn.Trace}]";
        world.DialogueLines.Line(world, "lvoices",
            $"{turn.SpeakerName}{toPart} ({VoiceRegistry.IdOf(turn.SpeakerVoice)}/{turn.Topic}): \"{turn.Text}\"{tracePart}");
    }

    /// <summary>
    /// Checks whether <paramref name="speaker"/> is alive, awake, free, out of bed, and not already speaking or in a game conversation.
    /// </summary>
    public static bool CanSpeakNow(World world, CharacterId speaker, DialogueSystem? dialogue)
    {
        var table = world.Characters;
        if (speaker.IsNone || !table.TryResolveNext(speaker, out int slot) || !table.Next[slot].Alive) return false;
        if (table.Cold(slot) is not { Medical: { Dead: false, Incapacitated: false } } cold) return false;
        if (cold.InSomething == Meitou.Simulation.Locks.HeldState.Bed || cold.IsImprisoned || !cold.CarriedBy.IsNone) return false;
        if (dialogue is not null && (dialogue.IsSpeaking(speaker) || dialogue.IsInConversation(speaker))) return false;
        return true;
    }

    /// <summary>
    /// Registers speaker-aware dialogue token resolution (<c>/LV_VOICE/</c>, <c>/LV_MOOD/</c>, <c>/LV_REGARD/</c>,
    /// <c>/LV_CULTURE/</c>) and light voice phrasing for short vanilla exclamations on <paramref name="registration"/>.
    /// Thread-safe: reads only the immutable <see cref="LivingVoicesSystem.View"/> snapshot.
    /// </summary>
    public static void RegisterDialogueHooks(UiRegistration registration)
    {
        registration.AddDialogueToken(ResolveDialogueToken);
        registration.AddText(PhraseVanillaDialogue, dialogue: true);
    }

    static string? ResolveDialogueToken(DialogueTokenContext context)
    {
        if (!context.Token.StartsWith("LV_", StringComparison.OrdinalIgnoreCase)) return null;
        ulong speakerId = context.Dialogue.Speaker.Character;
        if (speakerId == 0) return null;

        var view = LivingVoicesSystem.View;
        if (!view.ByLastingId.TryGetValue(speakerId, out var profile)) return null;

        switch (context.Token.ToUpperInvariant())
        {
            case "LV_VOICE":
                return PersonalityProfile.VoiceLabel(profile.Voice);

            case "LV_MOOD":
                return profile.Mood.ToString().ToLowerInvariant();

            case "LV_CULTURE":
                return profile.Culture.ToString();

            case "LV_REGARD":
            {
                ulong listenerId = context.Dialogue.Listener.Character;
                if (listenerId != 0)
                {
                    for (int i = 0; i < profile.Bonds.Count; i++)
                        if (profile.Bonds[i].TargetId == listenerId) return profile.Bonds[i].RegardText;
                }
                return "untested";
            }

            default:
                return null;
        }
    }

    static string? PhraseVanillaDialogue(ShownTextContext context)
    {
        if (context.Kind != ShownTextKind.DialogueLine) return null;
        if (context.Dialogue is not { } talk || talk.Speaker.Character == 0) return null;
        if (string.IsNullOrEmpty(context.Text) || context.Text.Length > 24 || context.Text.Contains('/')) return null;

        var view = LivingVoicesSystem.View;
        if (!view.ByLastingId.TryGetValue(talk.Speaker.Character, out var profile)) return null;

        // Only lightly flavor short generic vanilla interjections (each voice lists its own) so quest and lore dialogue stay untouched.
        return VoiceRegistry.Get(profile.Voice).Interjections.TryGetValue(context.Text.Trim(), out string? line) ? line : null;
    }
}
