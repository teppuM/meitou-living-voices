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
    string ActiveRivalPhase = "",
    string TownName = "",
    string EnemyName = "",
    string DeadName = "",
    SpokenCrime Crime = SpokenCrime.None,
    string Region = "",
    string WealthTier = "",
    CarryKind Carry = CarryKind.None,
    string SpeakerRecordId = "",
    ulong ListenerId = 0,
    double GameHours = 0.0,
    bool SpeakerIsFemale = false,
    bool ListenerIsFemale = false,
    bool SubjectIsFemale = false,
    bool DeadIsFemale = false,
    bool SpeakerIsLeader = false,
    bool ListenerIsLeader = false,
    KinDialogueSlot Kin = KinDialogueSlot.None,
    bool KinAdoptive = false,
    RomanceStage Romance = RomanceStage.None,
    SocialStanding Standing = SocialStanding.None,
    bool HasVendetta = false,
    bool OverprotectiveKin = false,
    string RememberedKinName = "",
    bool RememberedKinIsFemale = false,
    Func<string, bool>? LookupFemaleByName = null,
    KinSex ListenerSex = KinSex.Neutral,
    bool SameFaction = false,
    int LocalTownFactionRelation = 0,
    bool AnsweringUnresolved = true,
    bool KnowsListener = true)
{
    public static readonly DialogueContext Default = new();

    /// <summary>The crime as the <c>{crime}</c> placeholder says it ("theft"); empty when no crime, or one with no fitting phrase.</summary>
    public string CrimeWord => DialogueTokens.CrimeWord(Crime);

    /// <summary>The event placeholders this turn can fill (<see cref="DialogueTokens"/> bits); a line needing any other is skipped.</summary>
    public byte AvailableTokens =>
        (byte)((TownName.Length > 0 ? DialogueTokens.Town : 0)
            | (EnemyName.Length > 0 ? DialogueTokens.Enemy : 0)
            | (DeadName.Length > 0 ? DialogueTokens.Dead : 0)
            | (CrimeWord.Length > 0 ? DialogueTokens.Crime : 0));
    public bool InSettlementOrIndoors => Indoors || InTown;
    public bool IsMorning => Hour is >= 4 and <= 10;
    public bool IsNight => Hour is >= 19 or <= 4;
}

/// <summary>
/// The event placeholders a line can carry that have no fallback word: a line using one is offered only when the turn knows
/// the value (<c>{town}</c> in a town, <c>{enemy}</c> after a fight, <c>{dead}</c> while grieving, <c>{crime}</c> on a witnessed crime).
/// </summary>
public static class DialogueTokens
{
    public const byte Town = 1;
    public const byte Enemy = 2;
    public const byte Dead = 4;
    public const byte Crime = 8;

    /// <summary>Every placeholder the engine fills, for pack checks.</summary>
    public static readonly string[] All = ["{speaker}", "{subject}", "{listener}", "{hunter}", "{hunt_kind}", "{rival}", "{town}", "{enemy}", "{dead}", "{crime}"];

    public static byte Needed(string text)
    {
        if (!text.Contains('{')) return 0;
        byte b = 0;
        if (text.Contains("{town}", StringComparison.Ordinal) || text.Contains("{town:", StringComparison.Ordinal)) b |= Town;
        if (text.Contains("{enemy}", StringComparison.Ordinal) || text.Contains("{enemy:", StringComparison.Ordinal)) b |= Enemy;
        if (text.Contains("{dead}", StringComparison.Ordinal)) b |= Dead;
        if (text.Contains("{crime}", StringComparison.Ordinal)) b |= Crime;
        return b;
    }

    /// <summary>
    /// A faction's name as a noun the way the game's own lines say it: "the Holy Nation", "the Dust Bandits".
    /// Names that already open on "The" or carry a possessive ("Kral's Chosen") stay as they are.
    /// </summary>
    public static string EnemyPhrase(string factionName)
    {
        if (factionName.Length == 0) return "";
        if (factionName.StartsWith("The ", StringComparison.OrdinalIgnoreCase) || factionName.Contains("'s ", StringComparison.Ordinal))
            return factionName;
        return "the " + factionName;
    }

    /// <summary>The mod's crime kind for one of the game's crime codes; <see cref="SpokenCrime.None"/> for codes it does not voice.</summary>
    public static SpokenCrime KindOf(Meitou.Simulation.Crime.CrimeCode code) => code switch
    {
        Meitou.Simulation.Crime.CrimeCode.Theft => SpokenCrime.Theft,
        Meitou.Simulation.Crime.CrimeCode.Burglary => SpokenCrime.Burglary,
        Meitou.Simulation.Crime.CrimeCode.CropTheft => SpokenCrime.CropTheft,
        Meitou.Simulation.Crime.CrimeCode.UniformTheft => SpokenCrime.UniformTheft,
        Meitou.Simulation.Crime.CrimeCode.Fencing => SpokenCrime.Fencing,
        Meitou.Simulation.Crime.CrimeCode.Smuggling => SpokenCrime.Smuggling,
        Meitou.Simulation.Crime.CrimeCode.Looting => SpokenCrime.Looting,
        Meitou.Simulation.Crime.CrimeCode.Trespassing => SpokenCrime.Trespassing,
        Meitou.Simulation.Crime.CrimeCode.Assault => SpokenCrime.Assault,
        Meitou.Simulation.Crime.CrimeCode.Murder => SpokenCrime.Murder,
        Meitou.Simulation.Crime.CrimeCode.Treason => SpokenCrime.AttackingNoble,
        Meitou.Simulation.Crime.CrimeCode.Enslaving => SpokenCrime.Enslaving,
        Meitou.Simulation.Crime.CrimeCode.Kidnapping => SpokenCrime.Kidnapping,
        Meitou.Simulation.Crime.CrimeCode.EscapingPrison => SpokenCrime.Jailbreak,
        // The game labels both "Terrorism": code 7 is lifting a prisoner out of a cage, code 9 an assault on certain victims.
        Meitou.Simulation.Crime.CrimeCode.Terrorism => SpokenCrime.FreeingPrisoners,
        Meitou.Simulation.Crime.CrimeCode.Terrorism2 => SpokenCrime.Assault,
        _ => SpokenCrime.None,
    };

    /// <summary>Plain noun phrase for a crime, fitting "That was {crime}." Empty for no crime.</summary>
    public static string CrimeWord(SpokenCrime kind) => kind switch
    {
        SpokenCrime.Theft => "theft",
        SpokenCrime.Burglary => "breaking in",
        SpokenCrime.CropTheft => "crop theft",
        SpokenCrime.UniformTheft => "stealing a uniform",
        SpokenCrime.Fencing => "fencing stolen goods",
        SpokenCrime.Smuggling => "smuggling",
        SpokenCrime.Looting => "looting",
        SpokenCrime.Trespassing => "trespassing",
        SpokenCrime.Assault => "assault",
        SpokenCrime.Murder => "murder",
        SpokenCrime.AttackingNoble => "attacking a noble",
        SpokenCrime.Enslaving => "slaving",
        SpokenCrime.Kidnapping => "kidnapping",
        SpokenCrime.Jailbreak => "a jailbreak",
        SpokenCrime.FreeingPrisoners => "freeing prisoners",
        _ => "",
    };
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
    bool IntroducedSelf = false,
    bool ConsumedApology = false,
    bool HeldBackIntro = false);

/// <summary>
/// Conversation-wide phrase and address-term budget enforcing Checklist Rule 7 (room-wide repetition control).
/// </summary>
public sealed class ExchangeBudget
{
    public const int MaxPetNamesPerExchange = 1;
    public const int MaxAddressTermsPerExchange = 1;
    readonly HashSet<string> _usedAddressTerms = new(StringComparer.OrdinalIgnoreCase);
    readonly HashSet<string> _usedOpeners = new(StringComparer.OrdinalIgnoreCase);
    readonly HashSet<string> _usedLexiconWords = new(StringComparer.OrdinalIgnoreCase);
    public int PetNamesUsed { get; private set; }
    public int AddressTermsUsed { get; private set; }
    public bool LastTurnUsedAddressTerm { get; private set; }

    public bool HasUsedLexiconWord(string word) => !string.IsNullOrEmpty(word) && _usedLexiconWords.Contains(word);
    public void NoteLexiconWord(string word) { if (!string.IsNullOrEmpty(word)) _usedLexiconWords.Add(word); }

    public bool TryTakeAddressTerm(string term, bool isPetName)
    {
        if (string.IsNullOrEmpty(term)) return false;
        if (LastTurnUsedAddressTerm || AddressTermsUsed >= MaxAddressTermsPerExchange) return false;
        if (isPetName && PetNamesUsed >= MaxPetNamesPerExchange) return false;
        if (!_usedAddressTerms.Add(term)) return false;
        if (isPetName) PetNamesUsed++;
        AddressTermsUsed++;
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
        var voice = VoiceRegistry.Get(speaker.Voice);
        if (voice.Silent)
            return new RenderedTurn("", TurnStance.Neutral, "silent_none", 0, $"voice={voice.Id}", false);

        // Treat Skeleton culture as mechanical even when callers pass default context.
        bool isRobot = context.IsRobot || speaker.Culture == CultureTag.Skeleton;
        var ctx = context == default
            ? DialogueContext.Default with { IsRobot = isRobot }
            : context with { IsRobot = isRobot };

        var warmth = bond?.WarmthBand ?? RegardBand.Neutral;
        var trust = bond?.TrustBand ?? RegardBand.Neutral;
        var respect = bond?.RespectBand ?? RegardBand.Neutral;

        // Faction standing shapes initial tone toward outsiders when no personal bond has formed yet
        // (same-faction squadmates start neutral until shared experience builds personal Warmth/Trust/Respect).
        bool neutralBond = bond is null || (bond.Warmth == 0 && bond.Trust == 0 && bond.Respect == 0);
        if (neutralBond && !ctx.SameFaction)
        {
            if (ctx.FactionRelation >= 50)
            {
                if (voice.WarmsToAllies)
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
            || (neutralBond && !ctx.SameFaction && ctx.FactionRelation <= -25);
        var effectiveTrust = roomGuarded ? RegardBand.Low : trust;
        var effectiveRespect = roomFormal ? RegardBand.High : respect;

        // Sovereign Leader hierarchy:
        // - Subordinates speaking to a same-faction Leader never command, lecture, chide, insult, or pull open defiance.
        // - Two Leaders treat one another as command peers (neither commands nor bows, full approval or eye-level bickering allowed).
        bool leaderPeer = ctx.SpeakerIsLeader && ctx.ListenerIsLeader;
        if (leaderPeer && ctx.RankDelta != 0)
            ctx = ctx with { RankDelta = 0 };
        bool subToLeader = ctx.ListenerIsLeader && !ctx.SpeakerIsLeader && !ctx.ListenerIsSlave;
        bool privateIntimateWithLeader = subToLeader
            && audience.ListenerCount <= 1
            && (ctx.Kin is KinDialogueSlot.Parent or KinDialogueSlot.Spouse
                || ctx.Romance is RomanceStage.Partners or RomanceStage.Spouses);

        // Hierarchy & authority mask strain: separate structural authority from personal respect.
        bool highAuthority = subToLeader || ctx.RankDelta > 0 || (ctx.SpeakerIsSlave && !ctx.ListenerIsSlave);
        int currentAnger = speaker.GetCurrentAnger(ctx.GameHours);
        bool isProvocationTarget = currentAnger > 0 && ctx.ListenerId != 0 && speaker.ProvocationTargetId == ctx.ListenerId;
        bool underStress = ctx.IsWounded || (ctx.IsHungry && !ctx.IsRobot)
            || mood is MoodKind.Wounded or MoodKind.Rattled or MoodKind.Grim
            || currentAnger >= 25;
        bool maskStrainHigh = highAuthority && (respect == RegardBand.Low || warmth == RegardBand.Low);
        bool defianceReady = !subToLeader
            && maskStrainHigh
            && ((currentAnger + speaker.Pride / 2 + speaker.Values[ValueDomain.Autonomy] / 2) > 75
                || (voice.DefiesSuperiorsWhenDisrespected && respect == RegardBand.Low));

        bool deferToSuperior = (subToLeader && !privateIntimateWithLeader)
            || (ctx.RankDelta > 0
                && !leaderPeer
                && !speaker.HasTrait(TraitCatalog.Troublemaker)
                && !defianceReady);
        if (deferToSuperior)
            effectiveRespect = RegardBand.High;

        // Slave hierarchy: most characters treat a slave as dirt beneath the boot unless kind or personally warm.
        bool kindToSlave = voice.KindToSlaves
            || speaker.HasTrait(TraitCatalog.SoftHearted)
            || speaker.HasTrait(TraitCatalog.Forgiving)
            || speaker.HasTrait(TraitCatalog.Peacemaker)
            || warmth == RegardBand.High;
        bool harshToSlave = ctx.ListenerIsSlave && !ctx.SpeakerIsSlave && !kindToSlave;
        if (harshToSlave)
            effectiveRespect = RegardBand.Low;

        var memory = bond?.PickMemoryFor(topic, seed, speakerId, turnIndex);
        // Suppress intimate positive/bereavement memories when an untrusted bystander is in earshot.
        if (roomGuarded && memory is { Kind: MemoryKind.SavedMyLife or MemoryKind.CarriedMeOut or MemoryKind.PutMeToBed
            or MemoryKind.LostMutualFriend or MemoryKind.FallenKin or MemoryKind.PartedWays })
            memory = null;

        // Bereaved characters still remember a fallen close relative or late spouse when talking with trusted newer companions.
        if (memory is null && !isReply && !roomGuarded && effectiveTrust != RegardBand.Low
            && ctx.RememberedKinName.Length > 0 && ctx.DeadName.Length == 0
            && topic is DialogueTopic.TavernChatter or DialogueTopic.RoadArrival or DialogueTopic.AfterBattle
            && (Meitou.Simulation.Rng.Hash(seed, speakerId, purpose, 0x46414C4C4B494EUL ^ (ulong)turnIndex) % 100UL) < 35UL)
        {
            memory = new SharedMemory(MemoryKind.FallenKin, ctx.GameHours, ctx.RememberedKinName, 6);
        }

        bool hasSpilloverApology = !isReply
            && currentAnger < 25
            && bond is not null
            && memory is { Kind: MemoryKind.SnappedAtAlly };
        const bool hasMoniker = false;

        // A remembered event names its own subject: the friend/kin who died, the comrade who left, the crime that was seen.
        // Shared bond memories take precedence over speaker-only RememberedKinName so LostMutualFriend never mourns the wrong name.
        if (memory is { Kind: MemoryKind.LostMutualFriend or MemoryKind.FallenKin or MemoryKind.PartedWays, Detail.Length: > 0 } && ctx.DeadName.Length == 0)
        {
            bool deadFem = string.Equals(memory.Detail, ctx.RememberedKinName, StringComparison.OrdinalIgnoreCase)
                ? ctx.RememberedKinIsFemale
                : (ctx.LookupFemaleByName?.Invoke(memory.Detail) ?? ctx.DeadIsFemale);
            ctx = ctx with { DeadName = memory.Detail, DeadIsFemale = deadFem };
        }
        else if (topic == DialogueTopic.Grief && !isReply && ctx.DeadName.Length == 0 && ctx.RememberedKinName.Length > 0)
        {
            ctx = ctx with { DeadName = ctx.RememberedKinName, DeadIsFemale = ctx.RememberedKinIsFemale };
        }
        else if (memory is { Kind: MemoryKind.WitnessedCrime } && ctx.Crime == SpokenCrime.None
            && Enum.TryParse<Meitou.Simulation.Crime.CrimeCode>(memory.Detail, out var seenCrime))
            ctx = ctx with { Crime = DialogueTokens.KindOf(seenCrime) };

        if (ctx.Standing == SocialStanding.None && bond is not null)
            ctx = ctx with { Standing = bond.ResolveStanding(speaker) };

        ulong stateMask = StateMaskBits.Build(
            speaker, mood, warmth, effectiveTrust, effectiveRespect,
            roomFormal, roomGuarded, isReply, maskStrainHigh, highAuthority, defianceReady,
            hasSpilloverApology, isProvocationTarget, hasMoniker, underStress, ctx);

        BeatIntent intent = IntentFor(topic, warmth, effectiveTrust, effectiveRespect, previousStance);
        var candidates = new List<DialogueLineDef>(32);
        var (sourceTag, consumedUnresolved, consumedApology) = BuildCandidates(
            candidates, speaker, mood, warmth, effectiveTrust, effectiveRespect,
            roomFormal, roomGuarded, kindToSlave, memory, topic, isReply, previousStance, ctx, out var marks,
            out bool introducedSelf, out bool heldBackIntro,
            seed, speakerId, purpose, turnIndex,
            stateMask, maskStrainHigh, defianceReady, underStress, hasSpilloverApology,
            recentLines, globalRecentLines, audience.ListenerCount);

        // Layered pick: the topic's own lines carry most turns; culture sayings, trait lines and situation lines each get a
        // fixed share however many lines their pools hold, so a large overlay pool never crowds out the topic.
        if (marks.Layered)
            sourceTag = NarrowToLayer(candidates, marks, sourceTag, Meitou.Simulation.Rng.Hash(seed, speakerId, purpose, 0x4C41594552UL ^ (ulong)turnIndex));

        if (candidates.Count == 0)
            candidates.Add(FallbackLine with { Shown = SpokenLanguage.Translated(FallbackLine.Text) });

        // Rendezvous hashing with permanent VoiceSeed idiolect habit affinity and six-domain attention priors.
        DialogueLineDef chosen = PickByRendezvous(seed, speakerId, purpose, turnIndex, speaker, candidates, recentLines, globalRecentLines);

        // Enforce Checklist Rule 2 on the actually chosen line's stance so warm pet names never bolt onto accusing/grumbling/wary lines.
        if (chosen.Stance == TurnStance.Accusing)
            intent = BeatIntent.WarnOrPushback;
        else if (chosen.Stance == TurnStance.Somber)
            intent = BeatIntent.Solemn;

        bool isCombatBark = topic is DialogueTopic.CombatTaunt or DialogueTopic.AllyDown;
        bool isSilentBeat = sourceTag == "act:ConspicuousSilence"
            || chosen.RuleId.StartsWith("silence_", StringComparison.Ordinal)
            || (chosen.Text.Length >= 2 && chosen.Text[0] == '[' && chosen.Text[^1] == ']');
        if (isSilentBeat && chosen.Stance != TurnStance.Neutral)
            chosen = chosen with { Stance = TurnStance.Neutral };
        string addressableListenerName = (!isCombatBark && ((ctx.Acquainted && ctx.KnowsListener) || (isReply && introducedSelf)))
            ? listenerName
            : "";

        // A line that names its listener consumes the conversation-wide address budget; on replies, if an earlier turn in the
        // same exchange already used an address term (or the English template has no {listener}), drop vocative {listener} so
        // characters never ping-pong each other's names back and forth.
        bool templateNamesListener = chosen.Text.Contains("{listener}", StringComparison.Ordinal);
        bool addressesGroup = !templateNamesListener && AddressesGroup(chosen.Text);
        bool fillListenerName = false;
        if (templateNamesListener && addressableListenerName.Length > 0)
        {
            fillListenerName = !isReply
                ? (budget.TryTakeAddressTerm(addressableListenerName, isPetName: false) || true)
                : budget.TryTakeAddressTerm(addressableListenerName, isPetName: false);
        }
        bool dropVocative = !fillListenerName || addressableListenerName.Length == 0;

        // The line in the game's language where its pack has one; every choice above rests on the English, so the language never changes it.
        string? shown = chosen.Shown;
        string renderedText = shown is not null
            ? SpokenLanguage.Fill(shown, ctx.SpeakerName, ctx.SubjectName, addressableListenerName, ctx.ActiveHunterName, ctx.ActiveHuntKind, ctx.ActiveRivalName, ctx, dropVocative)
            : SubstituteTokens(chosen.Text, ctx.SpeakerName, ctx.SubjectName, addressableListenerName, ctx.ActiveHunterName, ctx.ActiveHuntKind, ctx.ActiveRivalName, ctx, dropVocative);
        if (shown is null) renderedText = LexiconLibrary.ExpandTokens(
            renderedText, seed, speakerId, turnIndex, stateMask, speaker, mood,
            warmth, effectiveTrust, effectiveRespect, roomFormal, roomGuarded,
            topic, isReply, previousStance, ctx, budget);
        if (isReply || isCombatBark || isSilentBeat || addressesGroup)
        {
            if (!fillListenerName) budget.NoteTurnWithoutAddressTerm();
        }
        ulong addressRoll = Meitou.Simulation.Rng.Hash(seed, speakerId, purpose, 0x41444452455353UL ^ (ulong)turnIndex);
        // Never dynamically tack listener names or address terms onto reply turns: once Turn 0 opens an exchange, responders simply answer.
        string address = isReply || isCombatBark || isSilentBeat || templateNamesListener || addressesGroup
            ? ""
            : PickAddressTerm(voice, speaker, warmth, effectiveRespect, roomGuarded, intent,
                addressableListenerName, budget, deferToSuperior, subToLeader, privateIntimateWithLeader, ctx, addressRoll);
        string shownAddress = (shown is not null && shown.Contains("{listener}", StringComparison.Ordinal))
            ? ""
            : SpokenLanguage.Term(address, ctx.ListenerIsFemale);
        string opensListenerName = dropVocative && shown is not null && SpokenLanguage.StartsWithVocativeListener(shown)
            ? ""
            : addressableListenerName;
        // A line opening on a placeholder opens on a name, which keeps its capital behind an address term.
        string final = shown is not null
            ? SpokenLanguage.Clean(SpokenLanguage.AttachAddress(renderedText, shownAddress, inFront: intent == BeatIntent.WarnOrPushback,
                keepFirstCapital: SpokenLanguage.OpensOnName(shown, ctx.SpeakerName, ctx.SubjectName, opensListenerName, ctx.ActiveHunterName, ctx.ActiveRivalName)))
            : CleanLine(AttachAddress(renderedText, address, intent, keepFirstCapital: OpensOnName(chosen.Text, renderedText)));

        uint chosenHash = StableHash32(chosen.RuleId);
        if (recentLines is not null)
        {
            recentLines.Enqueue(chosenHash);
            while (recentLines.Count > 48) recentLines.Dequeue();
        }
        if (globalRecentLines is not null)
        {
            globalRecentLines.Enqueue(chosenHash);
            while (globalRecentLines.Count > 160) globalRecentLines.Dequeue();
        }

        int tension = ComputeTension(topic, chosen.Stance, warmth, effectiveTrust, effectiveRespect, consumedUnresolved, speaker);
        string roomNote = audience.ListenerCount > 0
            ? $"room=R:{audience.RoomRespectBand},T:{audience.RoomTrustBand}({audience.ListenerCount})"
            : "room=solo";
        string placeNote = ctx.Indoors ? "indoors" : ctx.InTown ? "town" : "wilds";
        string traitNote = string.IsNullOrEmpty(chosen.TraitId) ? "" : $" | trait={chosen.TraitId}";
        string maskNote = maskStrainHigh ? (defianceReady ? " | defiance" : " | maskStrain") : "";
        string trace = $"{chosen.RuleId} | {sourceTag} | stance={previousStance}->{chosen.Stance} | {roomNote} | {placeNote} | culture={speaker.Culture} | stress={speaker.StressStyle}{traitNote}{maskNote} | tension={tension}";

        return new RenderedTurn(final, chosen.Stance, chosen.RuleId, tension, trace, consumedUnresolved, chosen.TraitId, introducedSelf, consumedApology, heldBackIntro);
    }

    internal static string SubstituteTokens(
        string text,
        string speakerName,
        string subjectName,
        string listenerName,
        string hunterName = "",
        string huntKind = "",
        string rivalName = "",
        in DialogueContext ctx = default,
        bool dropVocative = false)
    {
        if (!text.Contains('{')) return text;
        string s = text;
        // Event names: lines carrying these are only offered when the value is known (DialogueTokens), so no fallback word.
        s = Fill(s, "{town}", ctx.TownName);
        s = Fill(s, "{enemy}", DialogueTokens.EnemyPhrase(ctx.EnemyName));
        s = Fill(s, "{dead}", ctx.DeadName);
        s = Fill(s, "{crime}", ctx.CrimeWord);
        if (dropVocative || string.IsNullOrEmpty(listenerName))
            s = DropListenerAddress(s);
        if (string.IsNullOrEmpty(listenerName))
            s = Fill(s, "{listener}'s", "your"); // "you's frame" otherwise
        s = Fill(s, "{speaker}", string.IsNullOrEmpty(speakerName) ? "me" : speakerName);
        s = Fill(s, "{subject}", string.IsNullOrEmpty(subjectName) ? "them" : subjectName);
        s = Fill(s, "{listener}", string.IsNullOrEmpty(listenerName) ? "you" : listenerName);
        s = Fill(s, "{hunter}", string.IsNullOrEmpty(hunterName) ? "the hunters" : hunterName);
        s = Fill(s, "{hunt_kind}", string.IsNullOrEmpty(huntKind) ? "hunters" : huntKind);
        s = Fill(s, "{rival}", string.IsNullOrEmpty(rivalName) ? "our rival" : rivalName);
        return s;
    }

    /// <summary>
    /// With nobody listening (or when vocative listener addressing is suppressed), a line that addresses its listener by name
    /// loses the vocative tag rather than reading "..., you." or "You, ...": ", {listener}" goes (closing or mid-sentence), and
    /// a sentence-opening "{listener}, " goes with the next word capitalized (preserving lowercase after "... ").
    /// Any non-vocative {listener} ("look at {listener}") stays intact so it fills the name when known or "you" when unknown.
    /// </summary>
    internal static string DropListenerAddress(string s)
    {
        const string Token = "{listener}";
        if (!s.Contains(Token, StringComparison.Ordinal)) return s;
        s = s.Replace(", " + Token, "", StringComparison.Ordinal);
        if (s.StartsWith(Token + ", ", StringComparison.Ordinal) && s.Length > Token.Length + 2)
        {
            string rest = s[(Token.Length + 2)..];
            s = char.ToUpperInvariant(rest[0]) + rest[1..];
        }
        foreach (string boundary in (ReadOnlySpan<string>)[". ", "! ", "? "])
        {
            string needle = boundary + Token + ", ";
            int at = s.IndexOf(needle, StringComparison.Ordinal);
            while (at >= 0)
            {
                bool afterEllipsis = boundary == ". " && at >= 1 && s[at - 1] == '.';
                int restAt = at + needle.Length;
                s = restAt < s.Length
                    ? s[..(at + boundary.Length)] + (afterEllipsis ? s[restAt] : char.ToUpperInvariant(s[restAt])) + s[(restAt + 1)..]
                    : s[..(at + boundary.Length)];
                at = s.IndexOf(needle, at + boundary.Length, StringComparison.Ordinal);
            }
        }
        return s;
    }

    /// <summary>Replaces every <paramref name="token"/>, capitalizing the value where it opens a sentence ("Halt. theft..." reads "Halt. Theft...").</summary>
    static string Fill(string s, string token, string value)
    {
        int at = s.IndexOf(token, StringComparison.Ordinal);
        if (at < 0) return s;
        var sb = new StringBuilder(s.Length + value.Length);
        int from = 0;
        while (at >= 0)
        {
            sb.Append(s, from, at - from);
            bool opensSentence = OpensSentence(s, at);
            sb.Append(opensSentence && value.Length > 0 ? char.ToUpperInvariant(value[0]) + value[1..] : value);
            from = at + token.Length;
            at = s.IndexOf(token, from, StringComparison.Ordinal);
        }
        sb.Append(s, from, s.Length - from);
        return sb.ToString();
    }

    static bool OpensSentence(string s, int at)
    {
        int i = at - 1;
        while (i >= 0 && s[i] == ' ') i--;
        if (i < 0) return true;
        // After ". ", "! " or "? ", but not after an ellipsis, which carries the sentence on.
        return s[i] is '!' or '?' || (s[i] == '.' && !(i >= 1 && s[i - 1] == '.'));
    }

    /// <summary>
    /// True when the line opens on a placeholder that filled in a proper name, which keeps its capital behind an address term;
    /// a crime word, a hunt kind or a fallback word ("them", "you") does not.
    /// </summary>
    static bool OpensOnName(string template, string rendered)
    {
        if (!template.StartsWith('{')) return false;
        if (template.StartsWith("{crime}", StringComparison.Ordinal)
            || template.StartsWith("{hunt_kind}", StringComparison.Ordinal)
            || template.StartsWith("{lex:", StringComparison.OrdinalIgnoreCase))
            return false;
        // "{enemy}" opens on the article it was given ("The Dust Bandits"), which reads "Ruka, the Dust Bandits" behind a name.
        if (template.StartsWith("{enemy}", StringComparison.Ordinal) && rendered.StartsWith("The ", StringComparison.Ordinal)) return false;
        foreach (string fallback in (ReadOnlySpan<string>)["Me", "Them", "You", "The hunters", "Our rival"])
            if (rendered.StartsWith(fallback, StringComparison.Ordinal)
                && (rendered.Length == fallback.Length || !char.IsLetter(rendered[fallback.Length])))
                return false;
        return true;
    }

    static (string SourceTag, bool ConsumedUnresolved, bool ConsumedApology) BuildCandidates(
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
        DialogueContext ctx,
        out LayerMarks marks,
        out bool introducedSelf,
        out bool heldBackIntro,
        ulong seed = 0,
        ulong speakerId = 0,
        Meitou.Simulation.RngPurpose purpose = default,
        int turnIndex = 0,
        ulong stateMask = 0,
        bool maskStrainHigh = false,
        bool defianceReady = false,
        bool underStress = false,
        bool hasSpilloverApology = false,
        Queue<uint>? recentLines = null,
        Queue<uint>? globalRecentLines = null,
        int audienceListenerCount = 0)
    {
        marks = default;
        introducedSelf = false;
        heldBackIntro = false;
        var voice = VoiceRegistry.Get(speaker.Voice);
        string voiceKey = voice.Key;
        string cultureKey = CultureKey(speaker.Culture);
        bool leaderPeer = ctx.SpeakerIsLeader && ctx.ListenerIsLeader;
        bool subToLeader = ctx.ListenerIsLeader && !ctx.SpeakerIsLeader && !ctx.ListenerIsSlave;
        bool leaderToSub = ctx.SpeakerIsLeader && !ctx.ListenerIsLeader && !ctx.SpeakerIsSlave;
        bool privateIntimateWithLeader = subToLeader
            && audienceListenerCount <= 1
            && (ctx.Kin is KinDialogueSlot.Parent or KinDialogueSlot.Spouse
                || ctx.Romance is RomanceStage.Partners or RomanceStage.Spouses);

        bool HasFresh(int fromIndex)
        {
            if (recentLines is null && globalRecentLines is null) return true;
            for (int i = fromIndex; i < dest.Count; i++)
            {
                uint h = StableHash32(dest[i].RuleId);
                if (RecencyPosition(recentLines, h) == 0 && RecencyPosition(globalRecentLines, h) == 0)
                    return true;
            }
            return false;
        }

        ulong GateRoll(ulong salt) => Meitou.Simulation.Rng.Hash(seed, speakerId, purpose, salt ^ (ulong)turnIndex) % 100UL;

        void Collect(string poolKey) => DialogueLibrary.AppendMatching(
            poolKey, dest, speaker, mood, warmth, trust, respect,
            roomFormal, roomGuarded, topic, isReply, previousStance, ctx, stateMask);

        var charSet = DialogueLibrary.FindCharacterSet(ctx.SpeakerRecordId, ctx.SpeakerName);

        bool TryCollectCharacterFirst(string sharedPoolKey, string? charSuffix = null)
        {
            if (charSet is null)
            {
                Collect(sharedPoolKey);
                return false;
            }
            string suffix = charSuffix ?? sharedPoolKey;
            int before = dest.Count;
            Collect($"character.{charSet.Id}.{suffix}");
            if (dest.Count > before)
            {
                if (charSet.Exclusive
                    || Meitou.Simulation.Rng.Hash(seed, speakerId, purpose, 0x43484152534554UL ^ (ulong)turnIndex) % 100UL < 70UL)
                    return true;
                dest.RemoveRange(before, dest.Count - before);
            }
            Collect(sharedPoolKey);
            return false;
        }

        // 0. Mid-combat barks (enemy taunts and ally-down reactions).
        if (topic == DialogueTopic.CombatTaunt)
        {
            if (ctx.HasVendetta && GateRoll(0x56454E44544155UL) < 65UL)
            {
                Collect($"vendetta.taunt.{voiceKey}");
                Collect("vendetta.taunt.any");
                if (dest.Count > 0) return ("vendetta:CombatTaunt", false, false);
            }
            if (charSet is not null)
            {
                Collect($"character.{charSet.Id}.combat.taunt");
                if (dest.Count > 0 && (charSet.Exclusive
                    || Meitou.Simulation.Rng.Hash(seed, speakerId, purpose, 0x43484152534554UL ^ (ulong)turnIndex) % 100UL < 70UL))
                    return ($"character:{charSet.Id}", false, false);
                dest.Clear();
            }
            Collect($"combat.taunt.{voiceKey}");
            Collect($"combat.taunt.culture.{cultureKey}");
            Collect("combat.taunt.any");
            return ("topic:CombatTaunt", false, false);
        }

        if (topic == DialogueTopic.AllyDown)
        {
            bool closeKinOrPartnerDown = ctx.Kin is KinDialogueSlot.Parent or KinDialogueSlot.Child or KinDialogueSlot.Sibling
                or KinDialogueSlot.Clutchmate or KinDialogueSlot.Spouse or KinDialogueSlot.SwornSibling
                or KinDialogueSlot.Mentor or KinDialogueSlot.Apprentice
                || ctx.Romance is RomanceStage.Courting or RomanceStage.Partners or RomanceStage.Spouses;
            if (closeKinOrPartnerDown)
            {
                Collect($"kin.ally_down.{voiceKey}");
                Collect("kin.ally_down.any");
                if (dest.Count > 0) return ("kin:AllyDown", false, false);
            }
            if (charSet is not null)
            {
                Collect($"character.{charSet.Id}.combat.ally_down");
                if (dest.Count > 0 && (charSet.Exclusive
                    || Meitou.Simulation.Rng.Hash(seed, speakerId, purpose, 0x43484152534554UL ^ (ulong)turnIndex) % 100UL < 70UL))
                    return ($"character:{charSet.Id}", false, false);
                dest.Clear();
            }
            Collect($"combat.ally_down.{voiceKey}");
            Collect("combat.ally_down.any");
            return ("topic:AllyDown", false, false);
        }

        // 0b. First-meeting introductions between unacquainted named characters.
        if (!ctx.Acquainted
            && !string.IsNullOrEmpty(ctx.SpeakerName)
            && topic is DialogueTopic.TavernChatter or DialogueTopic.RoadArrival or DialogueTopic.AfterBattle or DialogueTopic.PatchingUp)
        {
            if (charSet is not null)
            {
                Collect(isReply ? $"character.{charSet.Id}.intro.reply" : $"character.{charSet.Id}.intro.give");
                if (dest.Count > 0 && (charSet.Exclusive
                    || Meitou.Simulation.Rng.Hash(seed, speakerId, purpose, 0x43484152534554UL ^ (ulong)turnIndex) % 100UL < 70UL))
                {
                    introducedSelf = true;
                    return ($"character:{charSet.Id}", false, false);
                }
                dest.Clear();
            }
            bool coldFaction = ctx.FactionRelation <= -25;
            bool alliedFaction = ctx.FactionRelation >= 50;
            bool holdBack = (voice.HoldsBackWithStrangers && !alliedFaction && (coldFaction || !isReply))
                || (coldFaction && !voice.StaysOpenWithColdFactions);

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
            {
                if (holdBack)
                    heldBackIntro = true;
                else
                    introducedSelf = true;
                return ("intro:FirstMeeting", false, false);
            }
        }

        // 0c. Authority mask strain and defiance rupture (high authority + low personal respect/warmth).
        // Strictly reply-only when answering an Accusing turn so characters never snap "Quit barking!" out of silence or at sore-feet grumbles.
        // Against a sovereign Leader, open defiance and sarcastic compliance are forbidden; route strictly to clipped deference.
        if (maskStrainHigh
            && isReply
            && previousStance == TurnStance.Accusing
            && topic is DialogueTopic.TavernChatter or DialogueTopic.RoadArrival or DialogueTopic.AfterBattle
            && GateRoll(0x4D41534B535452UL) < (subToLeader ? 35UL : 28UL))
        {
            if (subToLeader)
            {
                Collect("leader.from_sub.clipped");
                Collect($"leader.from_sub.reply.{voiceKey}");
                if (dest.Count > 0 && HasFresh(0))
                    return ("leader:FromSubClipped", false, false);
                dest.Clear();
            }
            else
            {
                TryCollectCharacterFirst(defianceReady ? "mask_strain.defiance" : "mask_strain.compliance");
                if (dest.Count > 0 && HasFresh(0))
                    return (defianceReady ? "mask:Defiance" : "mask:Compliance", false, false);
                dest.Clear();
            }
        }

        // 0e. Spontaneous spillover apology when anger has cooled after snapping at a warm ally.
        if (hasSpilloverApology)
        {
            TryCollectCharacterFirst("memory.snapped_at_ally");
            if (dest.Count > 0) return ("mem:SnappedAtAlly", false, true);
        }

        // 0f. Conspicuous silence reply act for withdrawn characters under stress or guarded/strained rooms.
        if (isReply
            && topic is DialogueTopic.TavernChatter or DialogueTopic.RoadArrival or DialogueTopic.AfterBattle or DialogueTopic.CrimeReaction
            && ((speaker.StressStyle == StressArchetype.Withdrawn && underStress) || roomGuarded || (maskStrainHigh && !defianceReady))
            && Meitou.Simulation.Rng.Hash(seed, speakerId, purpose, 0x53494C454E4345UL ^ (ulong)turnIndex) % 100UL < 35UL)
        {
            TryCollectCharacterFirst("silence.reply");
            if (dest.Count > 0) return ("act:ConspicuousSilence", false, false);
        }

        // 1. Unfinished-business memory takes priority when a past tense exchange was cut short (ahead of unique ambient chatter).
        // On replies, only answer UnresolvedExchange when Turn 0 actually opened the unfinished argument.
        if (memory is { Kind: MemoryKind.UnresolvedExchange }
            && !subToLeader
            && (!isReply || ctx.AnsweringUnresolved)
            && topic is DialogueTopic.TavernChatter or DialogueTopic.RoadArrival or DialogueTopic.AfterBattle)
        {
            Collect("memory.unresolved_exchange");
            if (dest.Count > 0) return ("mem:UnresolvedExchange", true, false);
        }

        // 3b. Blood vendetta aftermath highlight (runs ahead of unique ambient chatter so unique characters can avenge vendettas).
        if (ctx.HasVendetta && topic == DialogueTopic.AfterBattle && !isReply && !subToLeader
            && GateRoll(0x56454E4442544CUL) < 55UL)
        {
            Collect($"vendetta.afterbattle.{voiceKey}");
            Collect("vendetta.afterbattle.any");
            if (dest.Count > 0 && HasFresh(0))
                return ("vendetta:AfterBattle", false, false);
            dest.Clear();
        }

        // 3c. Overprotective relative reaction when listener is courting their kin in earshot.
        if (ctx.OverprotectiveKin && !isReply && !subToLeader
            && topic is DialogueTopic.TavernChatter or DialogueTopic.RoadArrival
            && GateRoll(0x4F56455250524FUL) < 45UL)
        {
            Collect("kin.overprotective");
            if (dest.Count > 0 && HasFresh(0))
                return ("kin:Overprotective", false, false);
            dest.Clear();
        }

        bool hostileStanding = ctx.Standing is SocialStanding.BitterEnemy or SocialStanding.BitterRival or SocialStanding.Disliked;
        bool activeRomance = ctx.Romance is RomanceStage.Courting or RomanceStage.Partners or RomanceStage.Spouses;

        // Allow non-exclusive unique characters (such as Esata and Seto) to express close kinship and romance highlights periodically.
        if (charSet is { Exclusive: false } && !isReply && !subToLeader
            && topic is DialogueTopic.TavernChatter or DialogueTopic.RoadArrival)
        {
            if (ctx.Romance != RomanceStage.None && GateRoll(0x524F4D414E4345UL) < 22UL)
            {
                Collect($"romance.{RomanceKey(ctx.Romance)}");
                if (hostileStanding && activeRomance)
                    dest.RemoveAll(static l => l.When?.WarmthMask != (1 << (int)RegardBand.Low));
                if (dest.Count > 0 && HasFresh(0))
                    return ($"romance:{ctx.Romance}", false, false);
                dest.Clear();
            }
            if (ctx.Kin != KinDialogueSlot.None && GateRoll(0x4B494E53484950UL) < 20UL)
            {
                Collect($"kin.{KinKey(ctx.Kin)}");
                if (hostileStanding)
                    dest.RemoveAll(static l => l.When?.WarmthMask != (1 << (int)RegardBand.Low));
                if (dest.Count > 0 && HasFresh(0))
                    return ($"kin:{ctx.Kin}", false, false);
                dest.Clear();
            }
        }

        // 0g. Modular unique character dialogue set for standard topics, layered with character/shared scars and stress on openers.
        // Skipped when a non-Leader subordinate speaks to a same-faction Leader, or when a PatchingUp/CrimeReaction bystander is not the medic/culprit.
        if (charSet is not null && !subToLeader && !(isReply && ctx.IsBystanderReply && topic is DialogueTopic.PatchingUp or DialogueTopic.CrimeReaction))
        {
            string prefix = $"character.{charSet.Id}";
            string topicKey = topic switch
            {
                DialogueTopic.TavernChatter => "tavern",
                DialogueTopic.RoadArrival => "road",
                DialogueTopic.AfterBattle => "afterbattle",
                DialogueTopic.PatchingUp => "patching",
                DialogueTopic.Grief => "grief",
                DialogueTopic.CrimeReaction => "crime",
                _ => "tavern",
            };
            Collect(isReply ? $"{prefix}.{topicKey}.reply" : $"{prefix}.{topicKey}.open");
            if (!isReply && topic is DialogueTopic.TavernChatter or DialogueTopic.RoadArrival or DialogueTopic.AfterBattle)
                Collect($"{prefix}.any");

            bool hasStanceSpecific = isReply && dest.Exists(static l => l.When is { PrevStanceMask: not 0 });
            if (hasStanceSpecific
                && topic is DialogueTopic.TavernChatter or DialogueTopic.RoadArrival or DialogueTopic.AfterBattle
                && previousStance != TurnStance.Neutral
                && GateRoll(0x554E51505354UL) < 75UL)
            {
                dest.RemoveAll(static l => l.When is not { PrevStanceMask: not 0 });
            }

            // On strong stance replies where no unique reply specifically targets the previous stance, blend with direct stance reactions.
            bool yieldedToStance = isReply
                && !hasStanceSpecific
                && topic is DialogueTopic.TavernChatter or DialogueTopic.RoadArrival or DialogueTopic.AfterBattle
                && previousStance is TurnStance.Accusing or TurnStance.Somber or TurnStance.Grumbling
                && GateRoll(0x554E5153544EUL) < 60UL;
            if (yieldedToStance)
                dest.Clear();

            if (dest.Count > 0)
            {
                if (charSet.Exclusive
                    || Meitou.Simulation.Rng.Hash(seed, speakerId, purpose, 0x43484152534554UL ^ (ulong)turnIndex) % 100UL < 70UL)
                {
                    int charBaseEnd = dest.Count;
                    if (!isReply && topic is DialogueTopic.TavernChatter or DialogueTopic.RoadArrival or DialogueTopic.AfterBattle)
                    {
                        for (int i = 0; i < speaker.Scars.Count; i++)
                        {
                            var sc = speaker.Scars[i];
                            if (sc.State == ScarState.Active) TryCollectCharacterFirst($"scar.active.{ScarKey(sc.Kind)}");
                            else if (sc.State == ScarState.Weathered) TryCollectCharacterFirst($"scar.weathered.{ScarKey(sc.Kind)}");
                        }
                        if (underStress)
                            TryCollectCharacterFirst($"stress.{StressKey(speaker.StressStyle)}", "stress");
                        if (dest.Count > charBaseEnd)
                            marks = new LayerMarks(true, charBaseEnd, charBaseEnd, charBaseEnd, dest.Count);
                    }
                    return ($"character:{charSet.Id}", false, false);
                }
                dest.Clear();
            }
        }

        // 0d. Slave hierarchy exchanges on everyday topics (~25% share so hierarchy feels distinct without trapping
        // characters inside a 12-line loop forever).
        if (topic is DialogueTopic.TavernChatter or DialogueTopic.RoadArrival or DialogueTopic.AfterBattle
            && !(isReply && previousStance == TurnStance.Reassuring)
            && GateRoll(0x534C4156454849UL) < 25UL)
        {
            if (ctx.ListenerIsSlave && !ctx.SpeakerIsSlave)
            {
                Collect(kindToSlave ? "rank.to_slave.kind" : "rank.to_slave.harsh");
                if (dest.Count > 0 && HasFresh(0)) return ("rank:ToSlave", false, false);
                dest.Clear();
            }
            if (ctx.SpeakerIsSlave && !ctx.ListenerIsSlave)
            {
                bool defiant = !subToLeader && (voice.DefiantAsSlave || speaker.HasTrait(TraitCatalog.GrudgeHolder));
                Collect(defiant ? "rank.from_slave.defiant" : "rank.from_slave.deferential");
                if (dest.Count > 0 && HasFresh(0)) return ("rank:FromSlave", false, false);
                dest.Clear();
            }
        }

        // 2. Specialized topic replies keep their scene role instead of being hijacked by generic banter stance replies.
        if (topic == DialogueTopic.PatchingUp && isReply)
        {
            if (ctx.IsBystanderReply)
            {
                Collect($"patch.bystander.{voiceKey}");
                if (dest.Count == 0) Collect("patch.bystander.any");
                if (subToLeader) dest.RemoveAll(static l => l.Stance is TurnStance.Accusing or TurnStance.Grumbling);
                return ("topic:PatchingUp:bystander", false, false);
            }
            if (subToLeader)
            {
                Collect($"leader.from_sub.patch.{voiceKey}");
                Collect("leader.from_sub.patch.any");
                if (dest.Count > 0) return ("leader:FromSub:medic", false, false);
            }
            Collect($"patch.reply.{voiceKey}");
            if (dest.Count == 0) Collect("patch.reply.any");
            return ("topic:PatchingUp:medic", false, false);
        }

        if (topic == DialogueTopic.Grief)
        {
            if (memory is { Kind: MemoryKind.FallenKin } && !isReply
                && (ctx.DeadName.Length == 0 || string.Equals(memory.Detail, ctx.DeadName, StringComparison.OrdinalIgnoreCase)))
            {
                Collect("memory.fallen_kin");
                if (dest.Count > 0) return ("mem:FallenKin", false, false);
            }
            if (memory is { Kind: MemoryKind.LostMutualFriend } && !isReply
                && (ctx.DeadName.Length == 0 || string.Equals(memory.Detail, ctx.DeadName, StringComparison.OrdinalIgnoreCase)))
            {
                Collect("memory.lost_mutual_friend");
                if (dest.Count > 0) return ("mem:LostMutualFriend", false, false);
            }
            Collect(isReply ? $"grief.{voiceKey}.reply" : $"grief.{voiceKey}.open");
            if (dest.Count == 0) Collect(isReply ? "grief.any.reply" : "grief.any.open");
            return ("topic:Grief", false, false);
        }

        if (topic == DialogueTopic.CrimeReaction && isReply && ctx.IsBystanderReply)
        {
            if (subToLeader)
            {
                Collect($"crime.bystander.{voiceKey}");
                if (dest.Count == 0) Collect("crime.bystander.any");
                dest.RemoveAll(static l => l.Stance is TurnStance.Accusing or TurnStance.Grumbling);
                if (dest.Count == 0)
                {
                    Collect($"leader.from_sub.reply.{voiceKey}");
                    Collect("leader.from_sub.clipped");
                }
                return ("leader:FromSubCrimeBystander", false, false);
            }
            Collect($"crime.bystander.{voiceKey}");
            if (dest.Count == 0) Collect("crime.bystander.any");
            return ("topic:CrimeReaction:bystander", false, false);
        }

        // 3. Topic-gated unified memory lines (Checklist Rules 1 & 2) on casual/aftermath openers.
        // Skip negative/accusing memory openers (FriendlyFire / WitnessedCrime) when a subordinate addresses their Leader.
        if (memory is not null && !isReply
            && topic is DialogueTopic.TavernChatter or DialogueTopic.RoadArrival or DialogueTopic.AfterBattle
            && !(subToLeader && memory.Kind is MemoryKind.FriendlyFire or MemoryKind.WitnessedCrime or MemoryKind.UnresolvedExchange))
        {
            bool consumableMem = memory.Kind is MemoryKind.UnresolvedExchange or MemoryKind.SnappedAtAlly;
            if (consumableMem || GateRoll(0x4D454D4F525947UL) < 22UL)
            {
                Collect($"memory.{MemoryKey(memory.Kind)}");
                if (dest.Count > 0 && (consumableMem || HasFresh(0)))
                    return ($"mem:{memory.Kind}", false, memory.Kind == MemoryKind.SnappedAtAlly);
                dest.Clear();
            }
        }

        // 4. Stance reactivity on replies (culprit answering CrimeReaction, or conversational follow-ups).
        // Subordinates replying to a Leader never snap back through equal-footing accusing/grumbling counter-lectures.
        if (topic == DialogueTopic.CrimeReaction && isReply && !ctx.IsBystanderReply
            && previousStance is not (TurnStance.Accusing or TurnStance.Wary))
            previousStance = TurnStance.Accusing;
        if (isReply && subToLeader)
        {
            if (topic != DialogueTopic.CrimeReaction && privateIntimateWithLeader && ctx.Romance is RomanceStage.Partners or RomanceStage.Spouses && GateRoll(0x505249564C4452UL) < 40UL)
            {
                Collect($"romance.{RomanceKey(ctx.Romance)}");
                if (dest.Count > 0 && HasFresh(0)) return ($"romance:{ctx.Romance}:privateLeader", false, false);
                dest.Clear();
            }
            if (topic == DialogueTopic.CrimeReaction
                || (previousStance != TurnStance.Somber && GateRoll(0x4C445253554252UL) < 42UL))
            {
                Collect($"leader.from_sub.reply.{voiceKey}");
                Collect("leader.from_sub.reply.any");
                if (topic == DialogueTopic.CrimeReaction) Collect("leader.from_sub.clipped");
                if (dest.Count > 0)
                    return ($"leader:FromSubReply:{previousStance}", false, false);
            }
        }
        if (isReply && !subToLeader && previousStance != TurnStance.Neutral)
        {
            bool strongStance = previousStance is TurnStance.Accusing or TurnStance.Bragging or TurnStance.Grumbling or TurnStance.Somber;
            bool useStanceReply = topic == DialogueTopic.CrimeReaction
                || (topic is DialogueTopic.TavernChatter or DialogueTopic.RoadArrival or DialogueTopic.AfterBattle
                    && GateRoll(0x5354414E434552UL) < (strongStance ? 75UL : 45UL));
            if (useStanceReply)
            {
                Collect($"stance.{StanceKey(previousStance)}.{voiceKey}");
                if (dest.Count == 0) Collect($"stance.{StanceKey(previousStance)}.any");
                if (topic == DialogueTopic.CrimeReaction)
                {
                    if (!dest.Exists(static l => (l.Needs & DialogueTokens.Crime) != 0 || l.When is { TopicMask: not 0 })
                        && previousStance != TurnStance.Accusing)
                    {
                        dest.Clear();
                        Collect($"stance.accusing.{voiceKey}");
                        if (dest.Count == 0) Collect("stance.accusing.any");
                    }
                    if (dest.Exists(static l => (l.Needs & DialogueTokens.Crime) != 0 || l.When is { TopicMask: not 0 }))
                        dest.RemoveAll(static l => (l.Needs & DialogueTokens.Crime) == 0 && l.When is not { TopicMask: not 0 });
                }
                if (dest.Count > 0 && (topic == DialogueTopic.CrimeReaction || HasFresh(0)))
                    return ($"react:{previousStance}", false, false);
                dest.Clear();
            }
        }

        // 5. Audience-envelope guarded override when an untrusted bystander is listening in during casual chatter (~40% share).
        if (roomGuarded && topic is DialogueTopic.TavernChatter or DialogueTopic.RoadArrival && !isReply
            && GateRoll(0x47554152444544UL) < 40UL)
        {
            Collect($"room.guarded.{voiceKey}");
            if (dest.Count == 0) Collect("room.guarded.any");
            if (dest.Count > 0 && HasFresh(0)) return ("env:RoomGuarded", false, false);
            dest.Clear();
        }

        // 5b. Romance, Kinship, Personal Standing, and Leader role highlights on conversation openers (!isReply).
        if (!isReply && topic is DialogueTopic.TavernChatter or DialogueTopic.RoadArrival)
        {
            if (ctx.Romance != RomanceStage.None && (!subToLeader || privateIntimateWithLeader)
                && GateRoll(0x524F4D414E4345UL) < 25UL)
            {
                Collect($"romance.{RomanceKey(ctx.Romance)}");
                if (hostileStanding && activeRomance)
                    dest.RemoveAll(static l => l.When?.WarmthMask != (1 << (int)RegardBand.Low));
                if (dest.Count > 0 && HasFresh(0))
                    return ($"romance:{ctx.Romance}", false, false);
                dest.Clear();
            }
            if (ctx.Kin != KinDialogueSlot.None && (!subToLeader || privateIntimateWithLeader)
                && GateRoll(0x4B494E53484950UL) < 22UL)
            {
                Collect($"kin.{KinKey(ctx.Kin)}");
                if (hostileStanding)
                    dest.RemoveAll(static l => l.When?.WarmthMask != (1 << (int)RegardBand.Low));
                if (dest.Count > 0 && HasFresh(0))
                    return ($"kin:{ctx.Kin}", false, false);
                dest.Clear();
            }
            ulong stGate = ctx.Standing is SocialStanding.Friend or SocialStanding.Disliked ? 6UL : 16UL;
            if (!subToLeader
                && StandingKey(ctx.Standing) is { Length: > 0 } stHighlight
                && !(activeRomance && ctx.Standing == SocialStanding.TrustedComrade)
                && GateRoll(0x424F4E44535444UL) < stGate)
            {
                Collect($"bond.{stHighlight}");
                if (dest.Count > 0 && HasFresh(0))
                    return ($"bond:{ctx.Standing}", false, false);
                dest.Clear();
            }
        }
        if (!isReply && topic is DialogueTopic.TavernChatter or DialogueTopic.RoadArrival or DialogueTopic.AfterBattle)
        {
            if (leaderToSub && GateRoll(0x4C4452544F5355UL) < 35UL)
            {
                Collect($"leader.to_sub.{voiceKey}");
                Collect("leader.to_sub.any");
                if (dest.Count > 0 && HasFresh(0))
                    return ("leader:ToSub", false, false);
                dest.Clear();
            }
            if (leaderPeer && GateRoll(0x4C445250454552UL) < 35UL)
            {
                Collect($"leader.peer.{voiceKey}");
                Collect("leader.peer.any");
                if (dest.Count > 0 && HasFresh(0))
                    return ("leader:Peer", false, false);
                dest.Clear();
            }
        }

        // 6. Base topic lines, enriched on openers with cultural sayings, trait overlays, weather, activity, body, rank, and faction overlays.
        if (subToLeader)
        {
            if (topic == DialogueTopic.PatchingUp)
            {
                // Subordinate is the wounded patient (!isReply; medic replies returned at Step 2): ask respectfully without barking.
                Collect($"patch.open.{voiceKey}");
                if (dest.Count == 0) Collect("patch.open.any");
                dest.RemoveAll(static l => l.Stance is TurnStance.Accusing or TurnStance.Grumbling);
            }
            else if (isReply)
            {
                if (topic == DialogueTopic.CrimeReaction)
                {
                    Collect($"leader.from_sub.reply.{voiceKey}");
                    Collect("leader.from_sub.reply.any");
                    Collect("leader.from_sub.clipped");
                }
                else if (previousStance == TurnStance.Somber)
                {
                    Collect($"stance.somber.{voiceKey}");
                    if (dest.Count == 0) Collect("stance.somber.any");
                    dest.RemoveAll(static l => l.Stance is TurnStance.Accusing or TurnStance.Grumbling);
                    if (dest.Count == 0)
                    {
                        Collect($"leader.from_sub.reply.{voiceKey}");
                        Collect("leader.from_sub.reply.any");
                    }
                }
                else
                {
                    if (previousStance is not (TurnStance.Neutral or TurnStance.Accusing or TurnStance.Grumbling))
                    {
                        Collect($"stance.{StanceKey(previousStance)}.{voiceKey}");
                        if (dest.Count == 0) Collect($"stance.{StanceKey(previousStance)}.any");
                    }
                    switch (topic)
                    {
                        case DialogueTopic.AfterBattle:
                            Collect($"battle.{voiceKey}.reply");
                            if (dest.Count == 0) Collect("battle.any.reply");
                            break;
                        case DialogueTopic.RoadArrival:
                            Collect($"road.{voiceKey}.reply");
                            if (dest.Count == 0) Collect("road.any.reply");
                            break;
                        default:
                            if (ctx.InSettlementOrIndoors)
                            {
                                Collect($"tavern.{voiceKey}.reply");
                                if (dest.Count == 0) Collect("tavern.any.reply");
                            }
                            else
                            {
                                Collect($"wilds.{voiceKey}.reply");
                                if (dest.Count == 0) Collect("wilds.any.reply");
                            }
                            break;
                    }
                    dest.RemoveAll(static l => l.Stance is TurnStance.Accusing or TurnStance.Grumbling);
                    Collect($"leader.from_sub.reply.{voiceKey}");
                    Collect("leader.from_sub.reply.any");
                }
            }
            else
            {
                if (topic != DialogueTopic.CrimeReaction && privateIntimateWithLeader)
                {
                    if (ctx.Romance != RomanceStage.None) Collect($"romance.{RomanceKey(ctx.Romance)}");
                    if (ctx.Kin != KinDialogueSlot.None) Collect($"kin.{KinKey(ctx.Kin)}");
                }
                if (topic == DialogueTopic.CrimeReaction) Collect("leader.from_sub.clipped");
                Collect($"leader.from_sub.{voiceKey}");
                Collect("leader.from_sub.any");
                Collect("rank.to_superior");
            }
            // Safe fallback if a total conversion withdrew all leader pools: only calm/reassuring base lines, never chiding/accusing.
            if (dest.Count == 0)
            {
                Collect(ctx.InSettlementOrIndoors
                    ? (isReply ? $"tavern.{voiceKey}.reply" : $"tavern.{voiceKey}.open")
                    : (isReply ? $"wilds.{voiceKey}.reply" : $"wilds.{voiceKey}.open"));
                dest.RemoveAll(static l => l.Stance is TurnStance.Accusing or TurnStance.Grumbling);
            }
        }
        else switch (topic)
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
                if (isReply)
                {
                    Collect($"crime.bystander.{voiceKey}");
                    if (dest.Count == 0) Collect("crime.bystander.any");
                }
                else
                {
                    Collect($"crime.open.{voiceKey}");
                    if (dest.Count == 0) Collect("crime.open.any");
                }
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
        int baseEnd = dest.Count;
        // Overlay layers (culture sayings, trait monologues, weather/biome/activity/relationship/scar/stress remarks) are
        // conversation openers only: never inject unprompted monologue overlays onto reply turns, or speakers talk past each other.
        if (isReply)
        {
            marks = new LayerMarks(true, baseEnd, baseEnd, baseEnd, baseEnd);
            return (sourceTag, false, false);
        }

        bool requireExplicitTopicOnOverlay = topic is DialogueTopic.CrimeReaction or DialogueTopic.PatchingUp;
        int beforeCulture = dest.Count;
        Collect($"culture.{cultureKey}");
        if (requireExplicitTopicOnOverlay && dest.Count > beforeCulture)
        {
            for (int ci = dest.Count - 1; ci >= beforeCulture; ci--)
                if (dest[ci].When is null || dest[ci].When!.TopicMask == 0)
                    dest.RemoveAt(ci);
        }
        if (dest.Count > beforeCulture) sourceTag += $"+culture:{speaker.Culture}";

        int beforeTraits = dest.Count;
        AppendTraitOverlays(speaker, Collect, skipBossyForLeader: subToLeader);
        if (requireExplicitTopicOnOverlay && dest.Count > beforeTraits)
        {
            for (int ti = dest.Count - 1; ti >= beforeTraits; ti--)
                if (dest[ti].When is null || dest[ti].When!.TopicMask == 0)
                    dest.RemoveAt(ti);
        }
        if (dest.Count > beforeTraits) sourceTag += "+traits";
        int traitEnd = dest.Count;

        // Situational overlays (weather, active work/base life, physical survival, rank, faction, kin, romance).
        if (topic is DialogueTopic.TavernChatter or DialogueTopic.RoadArrival or DialogueTopic.AfterBattle or DialogueTopic.PatchingUp)
        {
            int beforeSit = dest.Count;
            int beforeRelSit = dest.Count;
            if (leaderToSub && topic is DialogueTopic.TavernChatter or DialogueTopic.RoadArrival or DialogueTopic.AfterBattle)
            {
                Collect($"leader.to_sub.{voiceKey}");
                Collect("leader.to_sub.any");
            }
            else if (leaderPeer && topic is DialogueTopic.TavernChatter or DialogueTopic.RoadArrival or DialogueTopic.AfterBattle)
            {
                Collect($"leader.peer.{voiceKey}");
                Collect("leader.peer.any");
            }
            if (ctx.Romance != RomanceStage.None && (!subToLeader || privateIntimateWithLeader))
            {
                int beforeRomSit = dest.Count;
                Collect($"romance.{RomanceKey(ctx.Romance)}");
                if (hostileStanding && activeRomance && dest.Count > beforeRomSit)
                {
                    for (int ri = dest.Count - 1; ri >= beforeRomSit; ri--)
                        if (dest[ri].When?.WarmthMask != (1 << (int)RegardBand.Low))
                            dest.RemoveAt(ri);
                }
            }
            if (ctx.Kin != KinDialogueSlot.None && (!subToLeader || privateIntimateWithLeader))
            {
                int beforeKinSit = dest.Count;
                Collect($"kin.{KinKey(ctx.Kin)}");
                if (hostileStanding && dest.Count > beforeKinSit)
                {
                    for (int ki = dest.Count - 1; ki >= beforeKinSit; ki--)
                        if (dest[ki].When?.WarmthMask != (1 << (int)RegardBand.Low))
                            dest.RemoveAt(ki);
                }
            }
            bool allowSitBond = ctx.Standing is not (SocialStanding.Friend or SocialStanding.Disliked)
                || GateRoll(0x534954424F4E44UL) < 40UL;
            if (!subToLeader
                && allowSitBond
                && StandingKey(ctx.Standing) is { Length: > 0 } stPool
                && !(activeRomance && ctx.Standing == SocialStanding.TrustedComrade))
                Collect($"bond.{stPool}");
            // Never let exhausted persistent relationship pools monopolize SituationShare and force repeats when no other situation is active.
            if (dest.Count > beforeRelSit && !HasFresh(beforeRelSit))
                dest.RemoveRange(beforeRelSit, dest.Count - beforeRelSit);
            // Weather is small talk: it never replaces the subject of a fight's aftermath or a patching-up.
            if (ctx.Weather != WeatherKind.None && !ctx.Indoors && topic is DialogueTopic.TavernChatter or DialogueTopic.RoadArrival)
                Collect($"situation.weather.{WeatherKey(ctx.Weather)}");

            if (ctx.Activity != ActivityKind.None && topic is DialogueTopic.TavernChatter or DialogueTopic.RoadArrival)
                Collect($"situation.activity.{ActivityKey(ctx.Activity)}");

            if (ctx.IsHungry && !ctx.IsRobot) Collect("situation.body.hungry");
            if (ctx.IsBleeding && !ctx.IsRobot) Collect("situation.body.bleeding");
            if (ctx.HasMissingLimb) Collect("situation.body.missing_limb");
            if (ctx.HasProsthetic) Collect("situation.body.prosthetic");
            if (ctx.IsCarrying)
            {
                // Who is carried picks the lines (an ally, a captive, a bounty); a body, or a kind no pack voices, keeps the
                // generic carrying lines.
                int beforeCarry = dest.Count;
                if (ctx.Carry != CarryKind.None) Collect($"situation.carrying.{CarryKey(ctx.Carry)}");
                if (dest.Count == beforeCarry) Collect("situation.body.carrying");
            }
            if (ctx.IsSwimming) Collect("situation.body.swimming");
            if (ctx.IsSneaking) Collect("situation.body.sneaking");
            if (ctx.IsWanted && topic != DialogueTopic.PatchingUp) Collect("situation.status.wanted");
            if (ctx.IsExSlave && topic != DialogueTopic.PatchingUp) Collect("situation.status.ex_slave");

            // The region the speaker is crossing (outdoors, away from towns) and how much money the player's faction holds.
            if (topic is DialogueTopic.TavernChatter or DialogueTopic.RoadArrival)
            {
                if (ctx.Region.Length > 0 && !ctx.InSettlementOrIndoors) Collect($"situation.biome.{ctx.Region}");
                if (ctx.WealthTier.Length > 0) Collect($"situation.wealth.{ctx.WealthTier}");
            }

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

            int territoryRel = ctx.SameFaction ? ctx.LocalTownFactionRelation : ctx.FactionRelation;
            if (territoryRel >= 50 && topic is DialogueTopic.TavernChatter or DialogueTopic.RoadArrival)
                Collect("faction.allied");
            else if (territoryRel <= -25 && topic is DialogueTopic.TavernChatter or DialogueTopic.RoadArrival)
                Collect("faction.hostile");

            // Formative scar overlays (active vs weathered) and stress-coping style overlays.
            for (int i = 0; i < speaker.Scars.Count; i++)
            {
                var sc = speaker.Scars[i];
                if (sc.State == ScarState.Active) TryCollectCharacterFirst($"scar.active.{ScarKey(sc.Kind)}");
                else if (sc.State == ScarState.Weathered) TryCollectCharacterFirst($"scar.weathered.{ScarKey(sc.Kind)}");
            }
            if (underStress)
                TryCollectCharacterFirst($"stress.{StressKey(speaker.StressStyle)}", "stress");

            if (dest.Count > beforeSit) sourceTag += "+sit";
        }

        marks = new LayerMarks(true, baseEnd, beforeTraits, traitEnd, dest.Count);
        return (sourceTag, false, false);
    }

    /// <summary>Where each layer's lines sit in the candidate list: [0, BaseEnd) topic, then culture, traits, situation.</summary>
    internal readonly record struct LayerMarks(bool Layered, int BaseEnd, int CultureEnd, int TraitEnd, int SituationEnd);

    /// <summary>Share of turns (out of 100) each layer gets when it has lines; empty layers' shares go to the others.</summary>
    public const int TopicShare = 60, SituationShare = 20, TraitShare = 12, CultureShare = 8;

    static string NarrowToLayer(List<DialogueLineDef> candidates, LayerMarks m, string sourceTag, ulong roll)
    {
        int nBase = m.BaseEnd;
        int nCulture = m.CultureEnd - m.BaseEnd;
        int nTrait = m.TraitEnd - m.CultureEnd;
        int nSit = m.SituationEnd - m.TraitEnd;
        int wBase = nBase > 0 ? TopicShare : 0;
        int wSit = nSit > 0 ? SituationShare : 0;
        int wTrait = nTrait > 0 ? TraitShare : 0;
        int wCulture = nCulture > 0 ? CultureShare : 0;
        int total = wBase + wSit + wTrait + wCulture;
        if (total == 0) return sourceTag;

        int r = (int)(roll % (ulong)total);
        int start, end;
        string layer;
        if (r < wBase) { start = 0; end = m.BaseEnd; layer = "topic"; }
        else if ((r -= wBase) < wSit) { start = m.TraitEnd; end = m.SituationEnd; layer = "situation"; }
        else if ((r -= wSit) < wTrait) { start = m.CultureEnd; end = m.TraitEnd; layer = "trait"; }
        else { start = m.BaseEnd; end = m.CultureEnd; layer = "culture"; }

        if (end < candidates.Count) candidates.RemoveRange(end, candidates.Count - end);
        if (start > 0) candidates.RemoveRange(0, start);
        return $"{sourceTag} layer={layer}";
    }

    static void AppendTraitOverlays(PersonalityProfile speaker, Action<string> collect, bool skipBossyForLeader = false)
    {
        for (int i = 0; i < speaker.Traits.Count; i++)
        {
            string tid = speaker.Traits[i].Id;
            if (skipBossyForLeader && tid is TraitCatalog.Strict or TraitCatalog.Organized or TraitCatalog.Troublemaker
                or TraitCatalog.Zealous or TraitCatalog.Snitch or TraitCatalog.GrudgeHolder
                or TraitCatalog.Greedy or TraitCatalog.Corrupt or TraitCatalog.LightFingered)
                continue;
            collect($"trait.{tid}");
        }
    }

    /// <summary>
    /// Returns 0 if <paramref name="hash"/> is not in <paramref name="queue"/>, or its 1-based position from oldest (1) to
    /// most recently spoken (Count). Zero heap allocation.
    /// </summary>
    static int RecencyPosition(Queue<uint>? queue, uint hash)
    {
        if (queue is null || queue.Count == 0) return 0;
        int last = 0;
        int idx = 1;
        foreach (uint h in queue)
        {
            if (h == hash) last = idx;
            idx++;
        }
        return last;
    }

    static DialogueLineDef PickByRendezvous(
        ulong seed,
        ulong speakerId,
        Meitou.Simulation.RngPurpose purpose,
        int turnIndex,
        PersonalityProfile speaker,
        List<DialogueLineDef> candidates,
        Queue<uint>? recentLines,
        Queue<uint>? globalRecentLines)
    {
        DialogueLineDef best = candidates[0];
        int bestTier = int.MaxValue;
        int bestPrimaryAge = int.MaxValue;
        int bestSecondaryAge = int.MaxValue;
        ulong bestScore = ulong.MaxValue;

        uint voiceSeed = speaker.VoiceSeed != 0 ? speaker.VoiceSeed : 1u;
        ulong turnSalt = (ulong)turnIndex * 0x9E3779B97F4A7C15UL;
        for (int i = 0; i < candidates.Count; i++)
        {
            var c = candidates[i];
            ulong ruleHash = StableHash64(c.RuleId);
            ulong turnScore = Meitou.Simulation.Rng.Hash(seed, speakerId, purpose, ruleHash ^ turnSalt);

            // Permanent VoiceSeed idiolect affinity (~15% weight) gives subtle personal flavor without causing small pools
            // to collapse onto the same favorite line once cooldowns wrap around.
            ulong habit = Meitou.Simulation.Rng.Hash(voiceSeed, ruleHash, purpose, 0x4944494F4C454354UL);
            ulong score = (turnScore / 100UL) * 85UL + (habit / 100UL) * 15UL;

            // Six-domain attention priors: if a line tags a primary value domain, speakers who prize that domain favor it.
            if (c.Domain >= 0 && c.Domain < 6)
            {
                int w = speaker.Values[(ValueDomain)c.Domain];
                if (w > 0)
                {
                    ulong discount = (score / 100UL) * (ulong)(w * 20 / 100);
                    score = score > discount ? score - discount : 0UL;
                }
                else if (w < -25)
                {
                    ulong penalty = (ulong.MaxValue - score) / 5UL;
                    score += penalty;
                }
            }

            uint ch = StableHash32(c.RuleId);
            int meAge = RecencyPosition(recentLines, ch);
            int globalAge = RecencyPosition(globalRecentLines, ch);

            // Tier 0: completely fresh (neither this speaker nor the room used it recently).
            // Tier 1: fresh to this speaker, even if someone else said it (prefer oldest global use).
            // Tier 2: already used by this speaker (prefer oldest personal use, then oldest global use).
            int tier = meAge == 0 && globalAge == 0 ? 0 : meAge == 0 ? 1 : 2;
            int primaryAge = tier == 0 ? 0 : tier == 1 ? globalAge : meAge;
            int secondaryAge = tier == 2 ? globalAge : 0;

            bool better = tier < bestTier
                || (tier == bestTier && primaryAge < bestPrimaryAge)
                || (tier == bestTier && primaryAge == bestPrimaryAge && secondaryAge < bestSecondaryAge)
                || (tier == bestTier && primaryAge == bestPrimaryAge && secondaryAge == bestSecondaryAge && score < bestScore);
            if (better)
            {
                bestTier = tier;
                bestPrimaryAge = primaryAge;
                bestSecondaryAge = secondaryAge;
                bestScore = score;
                best = c;
            }
        }

        return best;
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
        VoiceDef voice,
        PersonalityProfile speaker,
        RegardBand warmth,
        RegardBand respect,
        bool roomGuarded,
        BeatIntent intent,
        string listenerName,
        ExchangeBudget budget,
        bool deferToSuperior,
        bool subToLeader,
        bool privateIntimateWithLeader,
        in DialogueContext ctx,
        ulong addressRoll = 0)
    {
        if (subToLeader && !privateIntimateWithLeader)
        {
            // Never insult or talk down to a sovereign Leader; use respectful title or personal name sparingly on openers.
            if (((addressRoll >> 12) % 100UL) < 14UL)
            {
                string title = LeaderTitleFor(speaker.Culture, speaker.Register, ctx.ListenerIsFemale);
                if (title.Length > 0 && budget.TryTakeAddressTerm(title, isPetName: false))
                    return title;
            }
            if (!string.IsNullOrEmpty(listenerName) && ((addressRoll >> 20) % 100UL) < 10UL
                && budget.TryTakeAddressTerm(listenerName, isPetName: false))
                return listenerName;
            budget.NoteTurnWithoutAddressTerm();
            return "";
        }

        if (intent == BeatIntent.WarnOrPushback)
        {
            if (!deferToSuperior && !subToLeader && respect == RegardBand.Low && !roomGuarded && voice.SharpTerm.Length > 0
                && budget.TryTakeAddressTerm(voice.SharpTerm, isPetName: true))
                return voice.SharpTerm;
            if (!string.IsNullOrEmpty(listenerName) && ((addressRoll >> 28) % 100UL) < 30UL
                && budget.TryTakeAddressTerm(listenerName, isPetName: false))
                return listenerName;
            budget.NoteTurnWithoutAddressTerm();
            return "";
        }

        if (deferToSuperior)
        {
            if (!string.IsNullOrEmpty(listenerName) && ((addressRoll >> 16) % 100UL) < 12UL
                && budget.TryTakeAddressTerm(listenerName, isPetName: false))
                return listenerName;
            budget.NoteTurnWithoutAddressTerm();
            return "";
        }

        if (respect == RegardBand.Low || warmth == RegardBand.Low || roomGuarded)
        {
            budget.NoteTurnWithoutAddressTerm();
            return "";
        }

        // Occasional opener name address (~10% of turns, capped at once per exchange); nicknames and pet names are retired.
        if (!string.IsNullOrEmpty(listenerName) && voice.UsesNames && ((addressRoll >> 24) % 100UL) < 10UL
            && budget.TryTakeAddressTerm(listenerName, isPetName: false))
            return listenerName;

        budget.NoteTurnWithoutAddressTerm();
        return "";
    }

    static string LeaderTitleFor(CultureTag culture, VocabularyRegister register, bool listenerFemale)
    {
        if (culture == CultureTag.Shek) return "warleader";
        if (culture == CultureTag.Hive) return "leader";
        if (register == VocabularyRegister.Formal || culture is CultureTag.UnitedCities or CultureTag.HolyNation)
            return register == VocabularyRegister.Formal ? (listenerFemale ? "my lady" : "my lord") : "commander";
        if (register == VocabularyRegister.OldWorld) return "commander";
        if (register == VocabularyRegister.Mercenary) return "captain";
        return "boss";
    }

    public static string KinKey(KinDialogueSlot k) => k switch
    {
        KinDialogueSlot.Parent => "parent",
        KinDialogueSlot.Child => "child",
        KinDialogueSlot.Sibling => "sibling",
        KinDialogueSlot.Clutchmate => "clutchmate",
        KinDialogueSlot.ExtendedKin => "extended",
        KinDialogueSlot.Spouse => "spouse",
        KinDialogueSlot.SwornSibling => "sworn",
        KinDialogueSlot.Mentor => "mentor",
        KinDialogueSlot.Apprentice => "apprentice",
        _ => "none",
    };

    public static string StandingKey(SocialStanding s) => s switch
    {
        SocialStanding.Friend => "friend",
        SocialStanding.CloseFriend => "close_friend",
        SocialStanding.TrustedComrade => "trusted_comrade",
        SocialStanding.FriendlyRival => "friendly_rival",
        SocialStanding.BitterRival => "bitter_rival",
        SocialStanding.Disliked => "disliked",
        SocialStanding.BitterEnemy => "bitter_enemy",
        _ => "",
    };

    public static string RomanceKey(RomanceStage s) => s switch
    {
        RomanceStage.Courting => "courting",
        RomanceStage.Partners => "partners",
        RomanceStage.Spouses => "spouses",
        RomanceStage.ExAmicable => "ex_amicable",
        RomanceStage.ExBitter => "ex_bitter",
        _ => "none",
    };

    static readonly string[] s_groupAddressMarkers =
    [
        ", crew.", ", crew!", ", crew,", ", squad.", ", squad!", ", squad,",
        ", folks.", ", folks!", ", folks,", ", people.", ", people!", ", people,",
        ", team.", ", team!", ", team,", ", everyone.", ", everyone!", ", everyone,",
        ", everybody.", ", everybody!", ", everybody,", "listen up, all",
        "everyone,", "everybody,", "crew,", "squad,",
    ];

    static bool AddressesGroup(string englishTemplate)
    {
        for (int i = 0; i < s_groupAddressMarkers.Length; i++)
            if (englishTemplate.Contains(s_groupAddressMarkers[i], StringComparison.OrdinalIgnoreCase))
                return true;
        return false;
    }

    static string AttachAddress(string line, string address, BeatIntent intent, bool keepFirstCapital = false)
    {
        if (string.IsNullOrEmpty(address)) return line;
        if (line.Contains(address, StringComparison.OrdinalIgnoreCase)) return line;
        if (line.Length < 6 || line == "...") return line;

        if (intent == BeatIntent.WarnOrPushback)
        {
            // Only prepend in front when the line opens on a word; lines starting on "...", "*", or "[" fall through to end attachment.
            int at = 0;
            while (at < line.Length && (char.IsWhiteSpace(line[at]) || line[at] == '"')) at++;
            if (at < line.Length && char.IsLetter(line[at]))
                return $"{CapitalizeFirst(address)}, {(keepFirstCapital ? line : LowercaseIfCommon(line))}";
        }

        char last = line[^1];
        if ((last is '.' or '!') && !line.EndsWith("..", StringComparison.Ordinal))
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
        // Keep shouted ALL-CAPS first words ("HOLD!", "STOP!") capitalized.
        if (firstWord.Length >= 2 && firstWord.All(static ch => !char.IsLetter(ch) || char.IsUpper(ch))) return s;
        return char.ToLowerInvariant(s[0]) + s[1..];
    }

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
        MemoryKind.GrewBolder => "grew_bolder",
        MemoryKind.Hardened => "hardened",
        MemoryKind.WarmedUp => "warmed_up",
        MemoryKind.Humbled => "humbled",
        MemoryKind.SnappedAtAlly => "snapped_at_ally",
        MemoryKind.FallenKin => "fallen_kin",
        MemoryKind.PartedWays => "parted_ways",
        _ => "none",
    };

    static string ScarKey(FormativeScarKind k) => k switch
    {
        FormativeScarKind.StarvationScarred => "starvation_scarred",
        FormativeScarKind.BetrayalHardened => "betrayal_hardened",
        FormativeScarKind.BattleTested => "battle_tested",
        FormativeScarKind.MercyTouched => "mercy_touched",
        FormativeScarKind.LimbLost => "limb_lost",
        _ => "none",
    };

    static string StressKey(StressArchetype a) => a switch
    {
        StressArchetype.Aggressive => "aggressive",
        StressArchetype.Withdrawn => "withdrawn",
        StressArchetype.Appeasing => "appeasing",
        StressArchetype.Deflective => "deflective",
        _ => "aggressive",
    };

    public static string CarryKey(CarryKind k) => k switch
    {
        CarryKind.Ally => "ally",
        CarryKind.Captive => "captive",
        CarryKind.Bounty => "bounty",
        _ => "",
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
