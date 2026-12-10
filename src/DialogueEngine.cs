using System.Text;

namespace LivingVoices;

/// <summary>
/// Intent of a spoken beat for Checklist Rule 3 (social realism): casual and neutral turns never inject insults;
/// sharp address terms appear only on pushback, warnings, or heated beats.
/// </summary>
public enum BeatIntent : byte
{
    Casual = 0,
    Grateful = 1,
    WarnOrPushback = 2,
    Solemn = 3,
}

/// <summary>
/// Conversational stance emitted by a speaker so subsequent speakers in the same exchange react directly to what was just said
/// rather than talking in parallel.
/// </summary>
public enum TurnStance : byte
{
    Neutral = 0,
    Grumbling = 1,
    Reassuring = 2,
    Bragging = 3,
    Wary = 4,
    Accusing = 5,
    Somber = 6,
}

/// <summary>
/// World and exchange context for one rendered turn so lines match the speaker's body, location, time of day, weather,
/// live activity, physical condition, social standing, and role.
/// </summary>
public readonly record struct DialogueContext(
    bool IsRobot = false,
    bool Indoors = true,
    bool InTown = true,
    int Hour = 12,
    bool ListenerIsRobot = false,
    bool IsMedicReply = false,
    bool IsBystanderReply = false,
    int FactionRelation = 0,
    int RankDelta = 0,
    bool Acquainted = true,
    string SpeakerName = "",
    string SubjectName = "",
    bool SubjectLostLimb = false,
    bool SpeakerIsSlave = false,
    bool ListenerIsSlave = false,
    WeatherKind Weather = WeatherKind.None,
    ActivityKind Activity = ActivityKind.None,
    bool IsHungry = false,
    bool IsWounded = false,
    bool IsBleeding = false,
    bool HasMissingLimb = false,
    bool HasProsthetic = false,
    bool IsCarrying = false,
    bool IsSwimming = false,
    bool IsSneaking = false,
    bool IsWanted = false,
    bool IsExSlave = false,
    string TownHeatTier = "",
    string ActiveHuntKind = "",
    string ActiveHunterName = "",
    string ActiveRivalName = "",
    string ActiveRivalPhase = "")
{
    public static readonly DialogueContext Default = new();
    public bool InSettlementOrIndoors => Indoors || InTown;
    public bool IsMorning => Hour is >= 4 and <= 10;
    public bool IsNight => Hour is >= 19 or <= 4;
}

/// <summary>
/// Room-wide audience constraint collapsed from all nearby listeners in earshot:
/// one revered listener raises formality and restraint; one distrusted bystander enforces guardedness.
/// </summary>
public readonly record struct AudienceEnvelope(int MaxRespect, int MinTrust, int ListenerCount)
{
    public static readonly AudienceEnvelope Empty = new(0, 0, 0);
    public RegardBand RoomRespectBand => ListenerCount > 0 ? BondRecord.BandOf(MaxRespect) : RegardBand.Neutral;
    public RegardBand RoomTrustBand => ListenerCount > 0 ? BondRecord.BandOf(MinTrust) : RegardBand.Neutral;
}

/// <summary>
/// Output of a single deterministic dialogue turn, including its stance for the next speaker, stable rule identifier,
/// tension score (for unfinished-business tracking on interruption), and a compact decision trace.
/// </summary>
public readonly record struct RenderedTurn(
    string Text,
    TurnStance Stance,
    string RuleId,
    int Tension,
    string Trace,
    bool ConsumedUnresolvedMemory,
    string? ActedTraitId = null,
    bool IntroducedSelf = false);

/// <summary>
/// Conversation-wide phrase and address-term budget enforcing Checklist Rule 7 (room-wide repetition control).
/// </summary>
public sealed class ExchangeBudget
{
    public const int MaxPetNamesPerExchange = 2;
    readonly HashSet<string> _usedAddressTerms = new(StringComparer.OrdinalIgnoreCase);
    readonly HashSet<string> _usedOpeners = new(StringComparer.OrdinalIgnoreCase);
    public int PetNamesUsed { get; private set; }
    public bool LastTurnUsedAddressTerm { get; private set; }

    public bool TryTakeAddressTerm(string term, bool isPetName)
    {
        if (string.IsNullOrEmpty(term)) return false;
        if (isPetName && (LastTurnUsedAddressTerm || PetNamesUsed >= MaxPetNamesPerExchange)) return false;
        if (!_usedAddressTerms.Add(term)) return false;
        if (isPetName) PetNamesUsed++;
        LastTurnUsedAddressTerm = true;
        return true;
    }

    public void NoteTurnWithoutAddressTerm() => LastTurnUsedAddressTerm = false;

    public bool TryTakeOpener(string opener)
    {
        if (string.IsNullOrEmpty(opener)) return true;
        return _usedOpeners.Add(opener);
    }
}

/// <summary>
/// Deterministic, zero-LLM, pack-driven dialogue renderer implementing all quality rules plus audience envelopes,
/// turn-to-turn stance reactivity, weather/activity/body awareness, mechanical Skeleton speech, rendezvous hashing
/// over stable rule identifiers, cultural sayings, and full JSON pack override support for total conversions.
/// </summary>
public static class DialogueEngine
{
    static readonly DialogueLineDef FallbackLine = new("fallback_quiet", "Quiet stretch.", TurnStance.Neutral, 0, null, null);

    public static RenderedTurn RenderTurn(
        ulong seed,
        ulong speakerId,
        Meitou.Simulation.RngPurpose purpose,
        PersonalityProfile speaker,
        MoodKind mood,
        BondRecord? bond,
        AudienceEnvelope audience,
        string listenerName,
        DialogueTopic topic,
        bool isReply,
        TurnStance previousStance,
        int turnIndex,
        ExchangeBudget budget,
        Queue<uint>? recentLines = null,
        Queue<uint>? globalRecentLines = null,
        DialogueContext context = default)
    {
        if (speaker.Voice == VoiceArchetype.Silent)
            return new RenderedTurn("", TurnStance.Neutral, "silent_none", 0, "voice=Silent", false);

        // Treat Skeleton culture as mechanical even when callers pass default context.
        bool isRobot = context.IsRobot || speaker.Culture == CultureTag.Skeleton;
        var ctx = context == default
            ? DialogueContext.Default with { IsRobot = isRobot }
            : context with { IsRobot = isRobot };

        var warmth = bond?.WarmthBand ?? RegardBand.Neutral;
        var trust = bond?.TrustBand ?? RegardBand.Neutral;
        var respect = bond?.RespectBand ?? RegardBand.Neutral;

        // Faction standing shapes initial tone when no strong personal bond has formed yet.
        bool neutralBond = bond is null || (bond.Warmth == 0 && bond.Trust == 0 && bond.Respect == 0);
        if (neutralBond)
        {
            if (ctx.FactionRelation >= 50)
            {
                if (speaker.Voice is not (VoiceArchetype.Prickly or VoiceArchetype.Guarded))
                    warmth = RegardBand.High;
                respect = RegardBand.High;
            }
            else if (ctx.FactionRelation <= -25)
            {
                warmth = RegardBand.Low;
                trust = RegardBand.Low;
            }
        }

        // Audience envelope: one revered bystander raises room respect; one distrusted bystander pulls effective trust down.
        bool roomFormal = audience.RoomRespectBand == RegardBand.High && respect != RegardBand.High;
        bool roomGuarded = (audience.RoomTrustBand == RegardBand.Low && trust != RegardBand.Low)
            || (neutralBond && ctx.FactionRelation <= -25);
        var effectiveTrust = roomGuarded ? RegardBand.Low : trust;
        var effectiveRespect = roomFormal ? RegardBand.High : respect;

        // Hierarchy: speaking up to a superior raises deference unless the speaker is insubordinate.
        bool deferToSuperior = ctx.RankDelta > 0
            && !speaker.HasTrait(TraitCatalog.Troublemaker)
            && !(speaker.Voice == VoiceArchetype.Brash && respect == RegardBand.Low);
        if (deferToSuperior)
            effectiveRespect = RegardBand.High;

        // Slave hierarchy: most characters treat a slave as dirt beneath the boot unless kind or personally warm.
        bool kindToSlave = speaker.Voice == VoiceArchetype.Warmhearted
            || speaker.HasTrait(TraitCatalog.SoftHearted)
            || speaker.HasTrait(TraitCatalog.Forgiving)
            || speaker.HasTrait(TraitCatalog.Peacemaker)
            || warmth == RegardBand.High;
        bool harshToSlave = ctx.ListenerIsSlave && !ctx.SpeakerIsSlave && !kindToSlave;
        if (harshToSlave)
            effectiveRespect = RegardBand.Low;

        var memory = bond?.StrongestMemoryFor(topic);
        // Suppress intimate positive memories when an untrusted bystander is in earshot.
        if (roomGuarded && memory is { Kind: MemoryKind.SavedMyLife or MemoryKind.CarriedMeOut or MemoryKind.PutMeToBed or MemoryKind.LostMutualFriend })
            memory = null;

        BeatIntent intent = IntentFor(topic, warmth, effectiveTrust, effectiveRespect, previousStance);
        var candidates = new List<DialogueLineDef>(32);
        var (sourceTag, consumedUnresolved) = BuildCandidates(
            candidates, speaker, mood, warmth, effectiveTrust, effectiveRespect,
            roomFormal, roomGuarded, kindToSlave, memory, topic, isReply, previousStance, ctx);

        if (candidates.Count == 0)
            candidates.Add(FallbackLine);

        // Rendezvous hashing: score every candidate independently by hash(seed, speakerId, purpose, ruleId, turnIndex)
        // so adding new lines in future patches or packs never reshuffles existing tie-breakers.
        DialogueLineDef chosen = PickByRendezvous(seed, speakerId, purpose, turnIndex, candidates, recentLines, globalRecentLines);

        // Enforce Checklist Rule 2 on the actually chosen line's stance so warm pet names never bolt onto accusing/grumbling/wary lines.
        if (chosen.Stance == TurnStance.Accusing)
            intent = BeatIntent.WarnOrPushback;
        else if (chosen.Stance == TurnStance.Somber)
            intent = BeatIntent.Solemn;

        bool isCombatBark = topic is DialogueTopic.CombatTaunt or DialogueTopic.AllyDown;
        bool allowPetNames = !isCombatBark
            && !deferToSuperior
            && !harshToSlave
            && ctx.Acquainted
            && intent != BeatIntent.Solemn
            && chosen.Stance is not (TurnStance.Accusing or TurnStance.Grumbling or TurnStance.Wary)
            && !speaker.HasTrait(TraitCatalog.Loner);
        string safeListenerName = (!isCombatBark && ctx.Acquainted) ? listenerName : "";

        string renderedText = SubstituteTokens(chosen.Text, ctx.SpeakerName, ctx.SubjectName, safeListenerName, ctx.ActiveHunterName, ctx.ActiveHuntKind, ctx.ActiveRivalName);
        string address = isCombatBark
            ? ""
            : PickAddressTerm(speaker.Voice, warmth, effectiveTrust, effectiveRespect, roomGuarded, allowPetNames, intent, safeListenerName, budget, deferToSuperior);
        string final = AttachAddress(renderedText, address, intent);
        final = CleanLine(final);

        bool introducedSelf = chosen.RuleId.StartsWith("intro_give_", StringComparison.Ordinal);

        uint chosenHash = StableHash32(chosen.RuleId);
        if (recentLines is not null)
        {
            recentLines.Enqueue(chosenHash);
            while (recentLines.Count > 24) recentLines.Dequeue();
        }
        if (globalRecentLines is not null)
        {
            globalRecentLines.Enqueue(chosenHash);
            while (globalRecentLines.Count > 64) globalRecentLines.Dequeue();
        }

        int tension = ComputeTension(topic, chosen.Stance, warmth, effectiveTrust, effectiveRespect, consumedUnresolved, speaker);
        string roomNote = audience.ListenerCount > 0
            ? $"room=R:{audience.RoomRespectBand},T:{audience.RoomTrustBand}({audience.ListenerCount})"
            : "room=solo";
        string placeNote = ctx.Indoors ? "indoors" : ctx.InTown ? "town" : "wilds";
        string traitNote = string.IsNullOrEmpty(chosen.TraitId) ? "" : $" | trait={chosen.TraitId}";
        string trace = $"{chosen.RuleId} | {sourceTag} | stance={previousStance}->{chosen.Stance} | {roomNote} | {placeNote} | culture={speaker.Culture}{traitNote} | tension={tension}";

        return new RenderedTurn(final, chosen.Stance, chosen.RuleId, tension, trace, consumedUnresolved, chosen.TraitId, introducedSelf);
    }

    static string SubstituteTokens(
        string text,
        string speakerName,
        string subjectName,
        string listenerName,
        string hunterName = "",
        string huntKind = "",
        string rivalName = "")
    {
        if (!text.Contains('{')) return text;
        string s = text;
        if (s.Contains("{speaker}", StringComparison.Ordinal))
            s = s.Replace("{speaker}", string.IsNullOrEmpty(speakerName) ? "me" : speakerName, StringComparison.Ordinal);
        if (s.Contains("{subject}", StringComparison.Ordinal))
            s = s.Replace("{subject}", string.IsNullOrEmpty(subjectName) ? "them" : subjectName, StringComparison.Ordinal);
        if (s.Contains("{listener}", StringComparison.Ordinal))
            s = s.Replace("{listener}", string.IsNullOrEmpty(listenerName) ? "you" : listenerName, StringComparison.Ordinal);
        if (s.Contains("{hunter}", StringComparison.Ordinal))
            s = s.Replace("{hunter}", string.IsNullOrEmpty(hunterName) ? "the hunters" : hunterName, StringComparison.Ordinal);
        if (s.Contains("{hunt_kind}", StringComparison.Ordinal))
            s = s.Replace("{hunt_kind}", string.IsNullOrEmpty(huntKind) ? "hunters" : huntKind, StringComparison.Ordinal);
        if (s.Contains("{rival}", StringComparison.Ordinal))
            s = s.Replace("{rival}", string.IsNullOrEmpty(rivalName) ? "our rival" : rivalName, StringComparison.Ordinal);
        return s;
    }

    static (string SourceTag, bool ConsumedUnresolved) BuildCandidates(
        List<DialogueLineDef> dest,
        PersonalityProfile speaker,
        MoodKind mood,
        RegardBand warmth,
        RegardBand trust,
        RegardBand respect,
        bool roomFormal,
        bool roomGuarded,
        bool kindToSlave,
        SharedMemory? memory,
        DialogueTopic topic,
        bool isReply,
        TurnStance previousStance,
        DialogueContext ctx)
    {
        string voiceKey = VoiceKey(speaker.Voice);
        string cultureKey = CultureKey(speaker.Culture);

        void Collect(string poolKey) => DialogueLibrary.AppendMatching(
            poolKey, dest, speaker, mood, warmth, trust, respect,
            roomFormal, roomGuarded, topic, isReply, previousStance, ctx);

        // 0. Mid-combat barks (enemy taunts and ally-down reactions).
        if (topic == DialogueTopic.CombatTaunt)
        {
            Collect($"combat.taunt.{voiceKey}");
            Collect($"combat.taunt.culture.{cultureKey}");
            Collect("combat.taunt.any");
            return ("topic:CombatTaunt", false);
        }

        if (topic == DialogueTopic.AllyDown)
        {
            Collect($"combat.ally_down.{voiceKey}");
            Collect("combat.ally_down.any");
            return ("topic:AllyDown", false);
        }

        // 0b. First-meeting introductions between unacquainted named characters.
        if (!ctx.Acquainted
            && !string.IsNullOrEmpty(ctx.SpeakerName)
            && topic is DialogueTopic.TavernChatter or DialogueTopic.RoadArrival or DialogueTopic.AfterBattle or DialogueTopic.PatchingUp)
        {
            bool coldFaction = ctx.FactionRelation <= -25;
            bool alliedFaction = ctx.FactionRelation >= 50;
            bool holdBack = ((speaker.Voice is VoiceArchetype.Guarded or VoiceArchetype.Prickly) && !alliedFaction && (coldFaction || !isReply))
                || (coldFaction && speaker.Voice != VoiceArchetype.Warmhearted);

            if (holdBack)
            {
                Collect($"intro.hold.{voiceKey}");
                if (dest.Count == 0) Collect("intro.hold.any");
            }
            else
            {
                Collect(isReply ? $"intro.reply.{voiceKey}" : $"intro.give.{voiceKey}");
                if (dest.Count == 0) Collect(isReply ? "intro.reply.any" : "intro.give.any");
            }
            if (dest.Count > 0)
                return ("intro:FirstMeeting", false);
        }

        // 0c. Slave hierarchy exchanges on everyday topics.
        if (topic is DialogueTopic.TavernChatter or DialogueTopic.RoadArrival or DialogueTopic.AfterBattle)
        {
            if (ctx.ListenerIsSlave && !ctx.SpeakerIsSlave)
            {
                Collect(kindToSlave ? "rank.to_slave.kind" : "rank.to_slave.harsh");
                if (dest.Count > 0) return ("rank:ToSlave", false);
            }
            if (ctx.SpeakerIsSlave && !ctx.ListenerIsSlave)
            {
                bool defiant = speaker.Voice is VoiceArchetype.Brash or VoiceArchetype.Prickly
                    || speaker.HasTrait(TraitCatalog.GrudgeHolder);
                Collect(defiant ? "rank.from_slave.defiant" : "rank.from_slave.deferential");
                if (dest.Count > 0) return ("rank:FromSlave", false);
            }
        }

        // 1. Unfinished-business memory takes priority when a past tense exchange was cut short.
        if (memory is { Kind: MemoryKind.UnresolvedExchange })
        {
            Collect("memory.unresolved_exchange");
            if (dest.Count > 0) return ("mem:UnresolvedExchange", true);
        }

        // 2. Specialized topic replies keep their scene role instead of being hijacked by generic banter stance replies.
        if (topic == DialogueTopic.PatchingUp && isReply)
        {
            if (ctx.IsBystanderReply)
            {
                Collect($"patch.bystander.{voiceKey}");
                if (dest.Count == 0) Collect("patch.bystander.any");
                return ("topic:PatchingUp:bystander", false);
            }
            Collect($"patch.reply.{voiceKey}");
            if (dest.Count == 0) Collect("patch.reply.any");
            return ("topic:PatchingUp:medic", false);
        }

        if (topic == DialogueTopic.Grief)
        {
            if (memory is { Kind: MemoryKind.LostMutualFriend } && !isReply)
            {
                Collect("memory.lost_mutual_friend");
                if (dest.Count > 0) return ("mem:LostMutualFriend", false);
            }
            Collect(isReply ? $"grief.{voiceKey}.reply" : $"grief.{voiceKey}.open");
            if (dest.Count == 0) Collect(isReply ? "grief.any.reply" : "grief.any.open");
            return ("topic:Grief", false);
        }

        if (topic == DialogueTopic.CrimeReaction && isReply && ctx.IsBystanderReply)
        {
            Collect($"crime.bystander.{voiceKey}");
            if (dest.Count == 0) Collect("crime.bystander.any");
            int beforeCrimeTraits = dest.Count;
            AppendTraitOverlays(speaker, Collect);
            string tag = dest.Count > beforeCrimeTraits ? "topic:CrimeReaction:bystander+traits" : "topic:CrimeReaction:bystander";
            return (tag, false);
        }

        // 3. Topic-gated unified memory lines (Checklist Rules 1 & 2) on openers.
        if (memory is not null && !isReply)
        {
            Collect($"memory.{MemoryKey(memory.Kind)}");
            if (dest.Count > 0) return ($"mem:{memory.Kind}", false);
        }

        // 4. Stance reactivity on replies (culprit answering CrimeReaction, or conversational follow-ups).
        if (isReply && previousStance != TurnStance.Neutral)
        {
            bool useStanceReply = topic == DialogueTopic.CrimeReaction
                || topic == DialogueTopic.TavernChatter
                || previousStance is TurnStance.Accusing or TurnStance.Bragging or TurnStance.Grumbling;
            if (useStanceReply)
            {
                Collect($"stance.{StanceKey(previousStance)}.{voiceKey}");
                if (dest.Count == 0) Collect($"stance.{StanceKey(previousStance)}.any");
                if (dest.Count > 0)
                {
                    if (previousStance is TurnStance.Accusing or TurnStance.Grumbling)
                        AppendTraitOverlays(speaker, Collect);
                    return ($"react:{previousStance}", false);
                }
            }
        }

        // 5. Audience-envelope guarded override when an untrusted bystander is listening in during casual chatter.
        if (roomGuarded && topic is DialogueTopic.TavernChatter or DialogueTopic.RoadArrival && !isReply)
        {
            Collect($"room.guarded.{voiceKey}");
            if (dest.Count == 0) Collect("room.guarded.any");
            if (dest.Count > 0) return ("env:RoomGuarded", false);
        }

        // 6. Base topic lines, enriched with cultural sayings, trait overlays, weather, activity, body, rank, and faction overlays.
        switch (topic)
        {
            case DialogueTopic.PatchingUp:
                Collect($"patch.open.{voiceKey}");
                if (dest.Count == 0) Collect("patch.open.any");
                break;
            case DialogueTopic.AfterBattle:
                Collect(isReply ? $"battle.{voiceKey}.reply" : $"battle.{voiceKey}.open");
                if (dest.Count == 0) Collect(isReply ? "battle.any.reply" : "battle.any.open");
                break;
            case DialogueTopic.RoadArrival:
                Collect(isReply ? $"road.{voiceKey}.reply" : $"road.{voiceKey}.open");
                if (dest.Count == 0) Collect(isReply ? "road.any.reply" : "road.any.open");
                break;
            case DialogueTopic.CrimeReaction:
                Collect($"crime.open.{voiceKey}");
                if (dest.Count == 0) Collect("crime.open.any");
                break;
            default:
                if (ctx.InSettlementOrIndoors)
                {
                    Collect(isReply ? $"tavern.{voiceKey}.reply" : $"tavern.{voiceKey}.open");
                    if (dest.Count == 0) Collect(isReply ? "tavern.any.reply" : "tavern.any.open");
                }
                else
                {
                    Collect(isReply ? $"wilds.{voiceKey}.reply" : $"wilds.{voiceKey}.open");
                    if (dest.Count == 0) Collect(isReply ? "wilds.any.reply" : "wilds.any.open");
                }
                break;
        }

        string sourceTag = $"topic:{topic}";

        int beforeCulture = dest.Count;
        Collect($"culture.{cultureKey}");
        if (dest.Count > beforeCulture) sourceTag += $"+culture:{speaker.Culture}";

        int beforeTraits = dest.Count;
        AppendTraitOverlays(speaker, Collect);
        if (dest.Count > beforeTraits) sourceTag += "+traits";

        // Situational overlays (weather, active work/base life, physical survival, rank, faction).
        if (topic is DialogueTopic.TavernChatter or DialogueTopic.RoadArrival or DialogueTopic.AfterBattle or DialogueTopic.PatchingUp)
        {
            int beforeSit = dest.Count;
            if (ctx.Weather != WeatherKind.None && !ctx.Indoors && topic != DialogueTopic.PatchingUp)
                Collect($"situation.weather.{WeatherKey(ctx.Weather)}");

            if (ctx.Activity != ActivityKind.None && topic is DialogueTopic.TavernChatter or DialogueTopic.RoadArrival)
                Collect($"situation.activity.{ActivityKey(ctx.Activity)}");

            if (ctx.IsHungry && !ctx.IsRobot) Collect("situation.body.hungry");
            if (ctx.IsBleeding && !ctx.IsRobot) Collect("situation.body.bleeding");
            if (ctx.HasMissingLimb) Collect("situation.body.missing_limb");
            if (ctx.HasProsthetic) Collect("situation.body.prosthetic");
            if (ctx.IsCarrying) Collect("situation.body.carrying");
            if (ctx.IsSwimming) Collect("situation.body.swimming");
            if (ctx.IsSneaking) Collect("situation.body.sneaking");
            if (ctx.IsWanted && topic != DialogueTopic.PatchingUp) Collect("situation.status.wanted");
            if (ctx.IsExSlave && topic != DialogueTopic.PatchingUp) Collect("situation.status.ex_slave");

            // Optional The Wasteland Remembers (WastelandApi) situational overlays: town heat, active hunts, and known rivals.
            if (topic is DialogueTopic.TavernChatter or DialogueTopic.RoadArrival)
            {
                if (string.Equals(ctx.TownHeatTier, "hunted", StringComparison.OrdinalIgnoreCase))
                    Collect("situation.twr.town_hunted");
                else if (string.Equals(ctx.TownHeatTier, "wanted", StringComparison.OrdinalIgnoreCase))
                    Collect("situation.twr.town_wanted");

                if (!string.IsNullOrEmpty(ctx.ActiveHunterName))
                {
                    if (string.Equals(ctx.ActiveHuntKind, "bounty crew", StringComparison.OrdinalIgnoreCase))
                        Collect("situation.twr.bounty_hunt");
                    else if (string.Equals(ctx.ActiveHuntKind, "reprisal", StringComparison.OrdinalIgnoreCase))
                        Collect("situation.twr.reprisal_hunt");
                }

                if (!string.IsNullOrEmpty(ctx.ActiveRivalName))
                    Collect("situation.twr.rival_known");
            }

            if (ctx.RankDelta > 0 && topic is DialogueTopic.TavernChatter or DialogueTopic.RoadArrival or DialogueTopic.AfterBattle)
                Collect("rank.to_superior");
            else if (ctx.RankDelta < 0 && topic is DialogueTopic.TavernChatter or DialogueTopic.RoadArrival or DialogueTopic.AfterBattle)
                Collect("rank.to_subordinate");

            if (roomFormal && topic is DialogueTopic.TavernChatter or DialogueTopic.RoadArrival)
                Collect("room.formal");

            if (ctx.FactionRelation >= 50 && topic is DialogueTopic.TavernChatter or DialogueTopic.RoadArrival)
                Collect("faction.allied");
            else if (ctx.FactionRelation <= -25 && topic is DialogueTopic.TavernChatter or DialogueTopic.RoadArrival)
                Collect("faction.hostile");

            if (dest.Count > beforeSit) sourceTag += "+sit";
        }

        return (sourceTag, false);
    }

    static void AppendTraitOverlays(PersonalityProfile speaker, Action<string> collect)
    {
        for (int i = 0; i < speaker.Traits.Count; i++)
            collect($"trait.{speaker.Traits[i].Id}");
    }

    static DialogueLineDef PickByRendezvous(
        ulong seed,
        ulong speakerId,
        Meitou.Simulation.RngPurpose purpose,
        int turnIndex,
        List<DialogueLineDef> candidates,
        Queue<uint>? recentLines,
        Queue<uint>? globalRecentLines)
    {
        DialogueLineDef bestFresh = default;
        ulong bestFreshScore = ulong.MaxValue;
        bool foundFresh = false;

        DialogueLineDef bestAny = candidates[0];
        ulong bestAnyScore = ulong.MaxValue;

        ulong turnSalt = (ulong)turnIndex * 0x9E3779B97F4A7C15UL;
        for (int i = 0; i < candidates.Count; i++)
        {
            var c = candidates[i];
            ulong ruleSalt = StableHash64(c.RuleId) ^ turnSalt;
            ulong score = Meitou.Simulation.Rng.Hash(seed, speakerId, purpose, ruleSalt);

            if (score < bestAnyScore)
            {
                bestAnyScore = score;
                bestAny = c;
            }

            uint ch = StableHash32(c.RuleId);
            bool usedByMe = recentLines is not null && recentLines.Contains(ch);
            bool usedInRoom = globalRecentLines is not null && globalRecentLines.Contains(ch);
            if (!usedByMe && !usedInRoom && score < bestFreshScore)
            {
                bestFreshScore = score;
                bestFresh = c;
                foundFresh = true;
            }
        }

        return foundFresh ? bestFresh : bestAny;
    }

    static int ComputeTension(DialogueTopic topic, TurnStance stance, RegardBand warmth, RegardBand trust, RegardBand respect, bool unresolved, PersonalityProfile speaker)
    {
        int t = topic switch
        {
            DialogueTopic.CrimeReaction => 65,
            DialogueTopic.Grief => 40,
            DialogueTopic.AfterBattle => 30,
            _ => 10,
        };
        if (stance == TurnStance.Accusing) t += 25;
        else if (stance is TurnStance.Grumbling or TurnStance.Wary) t += 10;
        else if (stance == TurnStance.Reassuring) t -= 10;

        if (warmth == RegardBand.Low) t += 15;
        if (trust == RegardBand.Low) t += 15;
        if (respect == RegardBand.Low) t += 15;
        if (unresolved) t += 20;

        if (speaker.HasTrait(TraitCatalog.Troublemaker)) t += 12;
        if (speaker.HasTrait(TraitCatalog.Peacemaker)) t -= 15;
        if (speaker.HasTrait(TraitCatalog.GrudgeHolder) && (warmth == RegardBand.Low || trust == RegardBand.Low)) t += 10;
        return Math.Clamp(t, 0, 100);
    }

    static BeatIntent IntentFor(DialogueTopic topic, RegardBand warmth, RegardBand trust, RegardBand respect, TurnStance prevStance) => topic switch
    {
        DialogueTopic.CrimeReaction => BeatIntent.WarnOrPushback,
        DialogueTopic.Grief => BeatIntent.Solemn,
        DialogueTopic.PatchingUp => trust == RegardBand.Low || respect == RegardBand.Low ? BeatIntent.WarnOrPushback : BeatIntent.Grateful,
        DialogueTopic.AfterBattle => trust == RegardBand.Low ? BeatIntent.WarnOrPushback : BeatIntent.Casual,
        _ => (prevStance == TurnStance.Accusing || (warmth == RegardBand.Low && respect == RegardBand.Low))
            ? BeatIntent.WarnOrPushback
            : BeatIntent.Casual,
    };

    static string PickAddressTerm(
        VoiceArchetype voice,
        RegardBand warmth,
        RegardBand trust,
        RegardBand respect,
        bool roomGuarded,
        bool allowPetNames,
        BeatIntent intent,
        string listenerName,
        ExchangeBudget budget,
        bool deferToSuperior = false)
    {
        if (intent == BeatIntent.WarnOrPushback)
        {
            if (!deferToSuperior && respect == RegardBand.Low && !roomGuarded && voice is VoiceArchetype.Prickly or VoiceArchetype.Brash or VoiceArchetype.Blunt)
            {
                string sharp = voice == VoiceArchetype.Brash ? "fool" : "you";
                if (sharp != "you" && budget.TryTakeAddressTerm(sharp, isPetName: true)) return sharp;
            }
            if (!string.IsNullOrEmpty(listenerName) && budget.TryTakeAddressTerm(listenerName, isPetName: false))
                return listenerName;
            budget.NoteTurnWithoutAddressTerm();
            return "";
        }

        if (deferToSuperior && !string.IsNullOrEmpty(listenerName) && budget.TryTakeAddressTerm(listenerName, isPetName: false))
            return listenerName;

        if (respect == RegardBand.Low || warmth == RegardBand.Low || roomGuarded)
        {
            budget.NoteTurnWithoutAddressTerm();
            return "";
        }

        if (allowPetNames && warmth == RegardBand.High && trust == RegardBand.High)
        {
            string pet = respect == RegardBand.High && voice is not (VoiceArchetype.Prickly or VoiceArchetype.Guarded)
                ? (voice == VoiceArchetype.Stoic ? "chief" : "old friend")
                : (voice == VoiceArchetype.Warmhearted ? "friend" : "pal");
            if (budget.TryTakeAddressTerm(pet, isPetName: true)) return pet;
        }

        if (!string.IsNullOrEmpty(listenerName) && voice is VoiceArchetype.Warmhearted or VoiceArchetype.Stoic or VoiceArchetype.DryWit
            && budget.TryTakeAddressTerm(listenerName, isPetName: false))
            return listenerName;

        budget.NoteTurnWithoutAddressTerm();
        return "";
    }

    static string AttachAddress(string line, string address, BeatIntent intent)
    {
        if (string.IsNullOrEmpty(address)) return line;
        if (line.Contains(address, StringComparison.OrdinalIgnoreCase)) return line;
        if (line.Length < 6 || line == "...") return line;

        if (intent == BeatIntent.WarnOrPushback)
            return $"{CapitalizeFirst(address)}, {LowercaseIfCommon(line)}";

        char last = line[^1];
        if (last is '.' or '!')
            return $"{line[..^1]}, {address}{last}";
        return line;
    }

    public static string CleanLine(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "...";
        var sb = new StringBuilder(text.Length);
        bool prevSpace = false;
        foreach (char ch in text.Trim())
        {
            if (char.IsWhiteSpace(ch))
            {
                if (!prevSpace) sb.Append(' ');
                prevSpace = true;
            }
            else
            {
                sb.Append(ch);
                prevSpace = false;
            }
        }

        string raw = sb.ToString()
            .Replace(" ,", ",")
            .Replace(" .", ".")
            .Replace(" !", "!")
            .Replace(" ?", "?")
            .Replace(",,", ",");

        var dots = new StringBuilder(raw.Length);
        int i = 0;
        while (i < raw.Length)
        {
            if (raw[i] == '.')
            {
                int start = i;
                while (i < raw.Length && raw[i] == '.') i++;
                int count = i - start;
                dots.Append(count >= 3 ? "..." : ".");
            }
            else
            {
                dots.Append(raw[i++]);
            }
        }

        string s = dots.ToString();
        return s.Length > 0 ? char.ToUpperInvariant(s[0]) + s[1..] : "...";
    }

    static string CapitalizeFirst(string s) => s.Length > 0 ? char.ToUpperInvariant(s[0]) + s[1..] : s;

    static string LowercaseIfCommon(string s)
    {
        if (s.Length == 0) return s;
        int sp = s.IndexOfAny([' ', ',', '.', '!', '?', '\'']);
        string firstWord = sp > 0 ? s[..sp] : s;
        if (DialogueLibrary.ProperStarts.Contains(firstWord)) return s;
        return char.ToLowerInvariant(s[0]) + s[1..];
    }

    static string VoiceKey(VoiceArchetype v) => v switch
    {
        VoiceArchetype.Stoic => "stoic",
        VoiceArchetype.DryWit => "drywit",
        VoiceArchetype.Prickly => "prickly",
        VoiceArchetype.Warmhearted => "warmhearted",
        VoiceArchetype.Guarded => "guarded",
        VoiceArchetype.Rattled => "rattled",
        VoiceArchetype.Blunt => "blunt",
        VoiceArchetype.Brash => "brash",
        _ => "stoic",
    };

    static string CultureKey(CultureTag c) => c switch
    {
        CultureTag.Shek => "shek",
        CultureTag.Hive => "hive",
        CultureTag.Skeleton => "skeleton",
        CultureTag.HolyNation => "holynation",
        CultureTag.Swamp => "swamp",
        CultureTag.UnitedCities => "unitedcities",
        _ => "neutral",
    };

    static string StanceKey(TurnStance s) => s switch
    {
        TurnStance.Grumbling => "grumbling",
        TurnStance.Reassuring => "reassuring",
        TurnStance.Bragging => "bragging",
        TurnStance.Wary => "wary",
        TurnStance.Accusing => "accusing",
        TurnStance.Somber => "somber",
        _ => "neutral",
    };

    static string MemoryKey(MemoryKind k) => k switch
    {
        MemoryKind.SavedMyLife => "saved_my_life",
        MemoryKind.CarriedMeOut => "carried_me_out",
        MemoryKind.PutMeToBed => "put_me_to_bed",
        MemoryKind.FreedFromCage => "freed_from_cage",
        MemoryKind.FoughtTogether => "fought_together",
        MemoryKind.FriendlyFire => "friendly_fire",
        MemoryKind.SawMeFall => "saw_me_fall",
        MemoryKind.WitnessedCrime => "witnessed_crime",
        MemoryKind.TradedTogether => "traded_together",
        MemoryKind.RecruitedTogether => "recruited_together",
        MemoryKind.SharedRoads => "shared_roads",
        MemoryKind.LostMutualFriend => "lost_mutual_friend",
        MemoryKind.UnresolvedExchange => "unresolved_exchange",
        _ => "none",
    };

    static string WeatherKey(WeatherKind w) => w switch
    {
        WeatherKind.Dust => "dust",
        WeatherKind.Acid => "acid",
        WeatherKind.Burning => "burning",
        WeatherKind.Gas => "gas",
        WeatherKind.Rain => "rain",
        _ => "none",
    };

    static string ActivityKey(ActivityKind a) => a switch
    {
        ActivityKind.Building => "building",
        ActivityKind.Crafting => "crafting",
        ActivityKind.Farming => "farming",
        ActivityKind.Mining => "mining",
        ActivityKind.Researching => "researching",
        ActivityKind.Hauling => "hauling",
        ActivityKind.Prospecting => "prospecting",
        ActivityKind.Resting => "resting",
        ActivityKind.Looting => "looting",
        ActivityKind.Treating => "treating",
        _ => "none",
    };

    static uint StableHash32(string s)
    {
        uint h = 2166136261u;
        foreach (char c in s)
        {
            h ^= c;
            h *= 16777619u;
        }
        return h;
    }

    static ulong StableHash64(string s)
    {
        ulong h = 14695981039346656037UL;
        foreach (char c in s)
        {
            h ^= c;
            h *= 1099511628211UL;
        }
        return h;
    }
}
