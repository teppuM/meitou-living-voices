using System.Globalization;
using System.Runtime.CompilerServices;
using Fiefdom;
using Meitou.Game.Ui;
using Meitou.Modding;
using Meitou.Simulation;
using Meitou.Simulation.Factions;
using Meitou.Simulation.Locks;
using Meitou.Simulation.Population;

namespace LivingVoices;

/// <summary>
/// Optional integration bridge between Living Voices and Fiefdom.
/// Isolated behind <see cref="MethodImplOptions.NoInlining"/> entry points and loaded only when <c>context.HasDependency("fiefdom")</c>
/// is true so Living Voices runs completely standalone when Fiefdom is absent.
/// Applies Living Voices' 29 behavioral traits through Fiefdom's <see cref="IFiefdomDecisions"/> and <see cref="IFiefdomCrime"/> hooks,
/// reacts to <see cref="ITownEventListener"/> reports in the social graph, schedules <see cref="TraitCatalog.Spendthrift"/> shopping via
/// <see cref="ResidentShops"/>, and adds a Traits tab to Fiefdom's town window via <see cref="IFiefdomWindowHook"/>.
/// </summary>
internal static class FiefdomBridge
{
    public static bool IsAttached { get; private set; }

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static bool IsTownResidentSafe(World world, ulong lastingId)
    {
        if (!IsAttached || lastingId == 0) return false;
        try { return FiefdomApi.IsTownResident(world, lastingId); }
        catch { return false; }
    }

    public static void TryAttach(ModContext context)
    {
        try
        {
            AttachCore(context);
            IsAttached = true;
        }
        catch (Exception ex)
        {
            IsAttached = false;
            context.Log($"[LivingVoices] Optional Fiefdom bridge skipped: {ex.GetType().Name}: {ex.Message}");
        }
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void AttachCore(ModContext context)
    {
        FiefdomApi.RegisterDecisions(LivingVoicesSystem.ModId, new DecisionsHook());
        FiefdomApi.RegisterCrime(LivingVoicesSystem.ModId, new CrimeHook());
        FiefdomApi.RegisterTownEventListener(LivingVoicesSystem.ModId, new TownEventListener());
        context.Log("[LivingVoices] Attached optional Fiefdom bridge (decisions, town crime, town events).");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void RegisterWindowHook()
    {
        if (!IsAttached) return;
        try
        {
            FiefdomWindow.RegisterHook(LivingVoicesSystem.ModId, new WindowHook());
        }
        catch (Exception ex)
        {
            LivingVoicesSystem.Log($"Optional Fiefdom window hook skipped: {ex.GetType().Name}: {ex.Message}");
        }
    }

    /// <summary>
    /// Runs every 600 ticks (20 seconds) from <see cref="LivingVoicesSystem.SlowWorld"/>:
    /// schedules <see cref="ResidentShops"/> for <see cref="TraitCatalog.Spendthrift"/> residents during daytime hours.
    /// </summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    public static void StepTownTraits(World world, LivingVoicesSystem sys)
    {
        double h = world.GameHours % 24.0;
        if (h < FiefdomApi.DayShiftStarts || h >= FiefdomApi.NightShiftStarts) return;

        var towns = FiefdomApi.GetTowns(world);
        if (towns.Count == 0) return;

        var table = world.Characters;
        ulong stepBucket = (ulong)(world.Tick / 600) + 7550UL;

        for (int t = 0; t < towns.Count; t++)
        {
            var town = towns[t];
            FlushPendingSettlerHouseholdRoll(world, sys, town.Key, forceFlush: false);

            var residents = FiefdomApi.GetTownResidents(world, town.Key);
            for (int i = 0; i < residents.Count; i++)
            {
                ulong lid = residents[i].LastingId;
                if (lid == 0 || !sys.HasTrait(lid, TraitCatalog.Spendthrift)) continue;

                ulong roll = Rng.Hash(world.Seed, lid, LivingVoicesSystem.RollPurpose, stepBucket);
                if (Rng.Int(roll, 12) != 0) continue;

                var cid = world.LastingIds.Find(new LastingId(lid));
                if (cid.IsNone || !table.TryResolveNext(cid, out int slot) || !table.Next[slot].Alive) continue;
                if (table.Cold(slot) is not { IsPlayer: true, Medical: { Dead: false, Incapacitated: false }, InCombat: false, IsImprisoned: false } cold) continue;
                if (cold.InSomething == HeldState.Bed) continue;
                if (!FiefdomApi.IsInTown(world, town.Key, table.Next[slot].Position)) continue;
                if (world.Squads.Find(cold.SquadId) is not { OwnPurse: true, Money: >= 150 }) continue;

                world.Commands.Enqueue(new ResidentShops(lid, MaxPrice: 2000) { Tick = world.Tick + 1 });
            }

            // Off-shift household shared-table errands: couples, siblings, parents/children, and clutchmates occasionally sit together at home.
            for (int i = 0; i < residents.Count - 1; i++)
            {
                var rA = residents[i];
                if (rA.LastingId == 0 || rA.AtWork || !string.IsNullOrEmpty(rA.Errand)) continue;

                for (int j = i + 1; j < residents.Count; j++)
                {
                    var rB = residents[j];
                    if (rB.LastingId == 0 || rB.AtWork || !string.IsNullOrEmpty(rB.Errand)) continue;
                    if (!sys.AreHouseholdCompanions(rA.LastingId, rB.LastingId)) continue;

                    string sharedSite = !string.IsNullOrEmpty(rA.HomeSiteId) ? rA.HomeSiteId : rB.HomeSiteId;
                    if (string.IsNullOrEmpty(sharedSite)) continue;

                    ulong pairLo = Math.Min(rA.LastingId, rB.LastingId);
                    ulong pairHi = Math.Max(rA.LastingId, rB.LastingId);
                    ulong hRoll = Rng.Hash(world.Seed, pairLo, LivingVoicesSystem.RollPurpose, pairHi ^ (stepBucket * 0x484F4D45UL));
                    if (Rng.Int(hRoll, 16) != 0) continue;

                    world.Commands.Enqueue(new ResidentErrand(rA.LastingId, sharedSite, 2.0, "household") { Tick = world.Tick + 1 });
                    world.Commands.Enqueue(new ResidentErrand(rB.LastingId, sharedSite, 2.0, "household") { Tick = world.Tick + 1 });
                    break;
                }
            }
        }
    }

    static void FlushPendingSettlerHouseholdRoll(World world, LivingVoicesSystem sys, string townKey, bool forceFlush)
    {
        if (string.IsNullOrEmpty(townKey) || !sys.PendingSettlerBatch.TryGetValue(townKey, out var batch)) return;
        if (!forceFlush && world.Tick - batch.Tick < 60) return;
        sys.PendingSettlerBatch.Remove(townKey);
        if (batch.Settlers.Count < 2) return;

        var members = new List<(ulong Lid, CharacterId Cid, int Slot, CharacterCold Cold, SpeciesInfo Species, KinSex Sex)>();
        for (int i = 0; i < batch.Settlers.Count; i++)
        {
            if (sys.TryBuildGroupRollMember(world, batch.Settlers[i], out var m))
                members.Add(m);
        }
        if (members.Count < 2) return;
        members.Sort(static (a, b) => a.Lid.CompareTo(b.Lid));

        string groupKey = $"fief:{townKey}:{members[0].Lid}:{members[1].Lid}";
        if (!sys.TryMarkGroupRolled(groupKey)) return;

        if (sys.RollGroupKinCluster(world, members, groupKey, chancePercent: 32, out string note) && note.Length > 0)
        {
            world.Commands.Enqueue(new PostTownNews(townKey, $"New household: {note} settled in together.") { Tick = world.Tick + 1 });
        }
    }

    static bool TownHasResidentHouseholdAnchor(World world, LivingVoicesSystem sys, ulong lastingId, string townKey)
    {
        if (lastingId == 0 || string.IsNullOrEmpty(townKey)) return false;
        var residents = FiefdomApi.GetTownResidents(world, townKey);
        for (int i = 0; i < residents.Count; i++)
        {
            ulong other = residents[i].LastingId;
            if (other != 0 && other != lastingId && sys.AreHouseholdCompanions(lastingId, other))
                return true;
        }
        return false;
    }

    #region Shared deterministic helpers

    static PersonalityProfile? ProfileOf(World world, ulong lastingId, bool allowCreate)
    {
        if (lastingId == 0 || LivingVoicesApi.SystemOf(world) is not { } sys) return null;
        if (sys.GetPersonality(lastingId) is { } existing) return existing;
        if (!allowCreate || FiefdomApi.AskingForDisplay) return null;

        var cid = world.LastingIds.Find(new LastingId(lastingId));
        if (cid.IsNone || !world.Characters.TryResolveNext(cid, out int slot) || world.Characters.Cold(slot) is not { } cold) return null;
        if (SquadRegistry.IsAnimal(cold)) return null;
        return sys.EnsureProfile(world, lastingId, cold);
    }

    static bool HasTraitFast(World world, ulong lastingId, string traitId)
        => lastingId != 0 && LivingVoicesApi.SystemOf(world) is { } sys && sys.HasTrait(lastingId, traitId);

    static bool HasTrait(World world, ulong lastingId, string traitId, bool allowCreate = true)
        => ProfileOf(world, lastingId, allowCreate)?.HasTrait(traitId) == true;

    static bool TownHasGossip(World world, string townKey)
    {
        if (string.IsNullOrEmpty(townKey) || LivingVoicesApi.SystemOf(world) is not { } sys) return false;
        var residents = FiefdomApi.GetTownResidents(world, townKey);
        for (int i = 0; i < residents.Count; i++)
            if (sys.HasTrait(residents[i].LastingId, TraitCatalog.Gossip))
                return true;
        return false;
    }

    static void NoteAct(World world, ulong lastingId, string traitId, string townKey, int revealAfter, bool checkTownGossip = true)
    {
        if (FiefdomApi.AskingForDisplay || lastingId == 0 || LivingVoicesApi.SystemOf(world) is not { } sys) return;
        bool gossip = checkTownGossip && TownHasGossip(world, townKey);
        sys.NoteFiefdomTraitAct(world, lastingId, traitId, revealAfter, gossip);
    }

    static FiefdomTownInfo? FindTown(World world, string townKey)
    {
        var towns = FiefdomApi.GetTowns(world);
        for (int i = 0; i < towns.Count; i++)
            if (string.Equals(towns[i].Key, townKey, StringComparison.Ordinal))
                return towns[i];
        return null;
    }

    static bool IsHealthyAndFed(World world, ulong lastingId)
    {
        var cid = world.LastingIds.Find(new LastingId(lastingId));
        if (cid.IsNone || !world.Characters.TryResolveNext(cid, out int slot) || !world.Characters.Next[slot].Alive) return false;
        if (world.Characters.Cold(slot) is not { Medical: { Dead: false, Incapacitated: false } med } cold) return false;
        if (med.Blood < 75f) return false;
        bool isRobot = cold.Race?.IsRobot ?? false;
        return isRobot || med.Hunger >= 175f;
    }

    static int DiminishingPull(int count) => count <= 0 ? 0 : count == 1 ? 3 : count == 2 ? 5 : 5 + (count - 2);

    #endregion

    #region IFiefdomDecisions

    sealed class DecisionsHook : IFiefdomDecisions
    {
        public void Wage(World world, ulong lastingId, string townKey, long baseWage, ref long wage)
        {
            if (ProfileOf(world, lastingId, allowCreate: true) is not { } prof) return;
            if (prof.HasTrait(TraitCatalog.Thrifty)) wage = Math.Max(1, wage * 3 / 4);
            else if (prof.HasTrait(TraitCatalog.Greedy)) wage = Math.Max(1, wage * 5 / 4);
            else if (prof.HasTrait(TraitCatalog.Shrewd)) wage = Math.Max(1, wage * 11 / 10);
        }

        public void UnpaidPatience(World world, ulong lastingId, string townKey, ref int stopAfterDays, ref int leaveAfterDays)
        {
            if (ProfileOf(world, lastingId, allowCreate: true) is not { } prof) return;
            if (prof.HasTrait(TraitCatalog.Loyal))
            {
                stopAfterDays = Math.Max(stopAfterDays, 4);
                leaveAfterDays = int.MaxValue;
                if (!FiefdomApi.AskingForDisplay && FiefdomApi.GetResident(world, lastingId) is { UnpaidDays: >= 1 })
                    NoteAct(world, lastingId, TraitCatalog.Loyal, townKey, revealAfter: 1);
            }
            else if (prof.HasTrait(TraitCatalog.Fickle))
            {
                leaveAfterDays = Math.Min(leaveAfterDays, 1);
            }
            else if (prof.HasTrait(TraitCatalog.Greedy))
            {
                leaveAfterDays = Math.Min(leaveAfterDays, 2);
            }

            if (leaveAfterDays < int.MaxValue - 1
                && LivingVoicesApi.SystemOf(world) is { } sys
                && TownHasResidentHouseholdAnchor(world, sys, lastingId, townKey))
            {
                leaveAfterDays += 1;
            }
        }

        public void HungerPatience(World world, ulong lastingId, string townKey, ref double hours)
        {
            if (ProfileOf(world, lastingId, allowCreate: true) is not { } prof) return;
            if (prof.HasTrait(TraitCatalog.Hardy))
            {
                hours *= 2.0;
                NoteAct(world, lastingId, TraitCatalog.Hardy, townKey, revealAfter: 1);
            }
            else if (prof.HasTrait(TraitCatalog.Fickle))
            {
                hours *= 0.5;
                NoteAct(world, lastingId, TraitCatalog.Fickle, townKey, revealAfter: 1);
            }
        }

        /// <summary>
        /// Hot path (called every few seconds per worker): zero heap allocations.
        /// </summary>
        public void OnDuty(World world, ulong lastingId, string townKey, Shift shift, double hourOfDay, ref bool onDuty)
        {
            if (lastingId == 0 || LivingVoicesApi.SystemOf(world) is not { } sys) return;
            if (sys.GetPersonality(lastingId) is not { } prof || prof.Traits.Count == 0) return;

            bool heavySleeper = prof.HasTrait(TraitCatalog.HeavySleeper);
            bool workhorse = prof.HasTrait(TraitCatalog.Workhorse);
            bool idler = prof.HasTrait(TraitCatalog.Idler);
            if (!heavySleeper && !workhorse && !idler) return;

            double dayStart = FiefdomApi.DayShiftStarts;
            double nightStart = FiefdomApi.NightShiftStarts;

            if (heavySleeper && (shift == Shift.Day || shift == Shift.Always))
            {
                if (hourOfDay >= dayStart && hourOfDay < dayStart + 1.0)
                {
                    onDuty = false;
                    if (!FiefdomApi.AskingForDisplay)
                        sys.NoteFiefdomTraitAct(world, lastingId, TraitCatalog.HeavySleeper, revealAfter: 2, townHasGossip: false);
                }
            }

            if (!onDuty && workhorse && (shift == Shift.Day || shift == Shift.Night))
            {
                bool inOvertime = shift == Shift.Day
                    ? hourOfDay >= nightStart && hourOfDay < nightStart + 2.0
                    : hourOfDay >= dayStart && hourOfDay < dayStart + 2.0;
                if (inOvertime && IsHealthyAndFed(world, lastingId))
                {
                    onDuty = true;
                    if (!FiefdomApi.AskingForDisplay)
                        sys.NoteFiefdomTraitAct(world, lastingId, TraitCatalog.Workhorse, revealAfter: 3, townHasGossip: false);
                }
            }

            if (onDuty && idler)
            {
                int hourSlot = (int)Math.Floor(world.GameHours);
                ulong roll = Rng.Hash(world.Seed, lastingId, LivingVoicesSystem.RollPurpose, (ulong)hourSlot + 7510UL);
                if (Rng.Int(roll, 10) == 0)
                {
                    onDuty = false;
                    if (!FiefdomApi.AskingForDisplay)
                        sys.NoteFiefdomTraitAct(world, lastingId, TraitCatalog.Idler, revealAfter: 3, townHasGossip: false);
                }
            }
        }

        /// <summary>
        /// Hot path (called every few seconds per worker): zero heap allocations.
        /// </summary>
        public void Cover(World world, ulong lastingId, string townKey, ref CoverScope scope)
        {
            if (lastingId == 0 || LivingVoicesApi.SystemOf(world) is not { } sys) return;
            if (sys.GetPersonality(lastingId) is not { } prof || !prof.HasTrait(TraitCatalog.JackOfAllTrades)) return;

            scope = CoverScope.AnyMachine;
            if (!FiefdomApi.AskingForDisplay)
                sys.NoteFiefdomTraitAct(world, lastingId, TraitCatalog.JackOfAllTrades, revealAfter: 4, townHasGossip: false);
        }

        public void SettlerVerdict(World world, string townKey, ulong stewardLastingId, Applicants group, ref Verdict verdict)
        {
            if (group.HardRefusal is not null) return;
            if (ProfileOf(world, stewardLastingId, allowCreate: true) is not { } prof) return;

            string? broken = group.RuleBroken;
            bool poor = group.MoneyPerHead < Steward.PoorPerHead;
            ulong roll = Rng.Hash(world.Seed, stewardLastingId ^ (ulong)group.Size, LivingVoicesSystem.RollPurpose, (ulong)world.Tick + 0x57E7UL);

            if (prof.HasTrait(TraitCatalog.Corrupt) && broken is not null && group.Purse >= Steward.BribePerHead * group.Size)
            {
                verdict = new Verdict(true, $"let in for a bribe ({broken})", "Nobody needs to know about this.", Steward.BribePerHead * group.Size);
                return;
            }
            if (prof.HasTrait(TraitCatalog.SoftHearted) && broken is not null && poor && group.Harmed.Count == 0)
            {
                verdict = new Verdict(true, $"taken in out of kindness ({broken})", "You look like you need a roof. Come in.");
                NoteAct(world, stewardLastingId, TraitCatalog.SoftHearted, townKey, revealAfter: 1);
                return;
            }
            if (prof.HasTrait(TraitCatalog.Shrewd) && broken is null && !group.BringsSkill)
            {
                verdict = new Verdict(false, "they bring no trade the town lacks", "We've got enough of your sort.");
                NoteAct(world, stewardLastingId, TraitCatalog.Shrewd, townKey, revealAfter: 2);
                return;
            }
            if (prof.HasTrait(TraitCatalog.Gullible) && Rng.Int(roll, Steward.MistakeOdds) == 0)
            {
                verdict = broken is null
                    ? new Verdict(false, "turned away by mistake", "Er... no. No room. I think.")
                    : new Verdict(true, $"let in by mistake ({broken})", "Sure, come in, why not.");
                NoteAct(world, stewardLastingId, TraitCatalog.Gullible, townKey, revealAfter: 1);
                return;
            }

            // Living Voices traits replace stock personality overrides on the steward.
            verdict = broken is null
                ? new Verdict(true, "they meet your rules", "Welcome. Find yourselves a bed.")
                : new Verdict(false, broken, "Sorry. Town rules.");
        }

        public void PrisonerSentence(World world, string townKey, ulong stewardLastingId, ulong prisonerLastingId, bool enemy, ref Ruling ruling)
        {
            if (ProfileOf(world, stewardLastingId, allowCreate: true) is not { } prof) return;

            bool slavery = FindTown(world, townKey)?.EnslavePrisoners ?? false;
            long purse = 0;
            if (prisonerLastingId != 0)
            {
                var pcid = world.LastingIds.Find(new LastingId(prisonerLastingId));
                if (!pcid.IsNone && world.Characters.TryResolveNext(pcid, out int pslot)
                    && world.Characters.Cold(pslot) is { } pcold
                    && world.Squads.Find(pcold.SquadId) is { } psq)
                {
                    purse = psq.Money;
                }
            }

            ulong roll = Rng.Hash(world.Seed, prisonerLastingId != 0 ? prisonerLastingId : stewardLastingId, LivingVoicesSystem.RollPurpose, (ulong)world.Tick + 0x5E47UL);

            if (prof.HasTrait(TraitCatalog.Corrupt) && purse >= 100)
            {
                ruling = new Ruling(Sentence.Free, "Your friends paid. You were never here.", Math.Min(purse, Steward.PrisonerBribe));
                return;
            }
            if (prof.HasTrait(TraitCatalog.SoftHearted))
            {
                ruling = enemy
                    ? new Ruling(Sentence.Keep, "You'll stay put until you've learned better.")
                    : new Ruling(Sentence.Free, "Go on. Don't make me regret this.");
                NoteAct(world, stewardLastingId, TraitCatalog.SoftHearted, townKey, revealAfter: 1);
                return;
            }
            if (prof.HasTrait(TraitCatalog.Zealous))
            {
                ruling = slavery
                    ? new Ruling(Sentence.Enslave, "You'll work for your keep now.")
                    : new Ruling(Sentence.Keep, "Nobody leaves my cages.");
                NoteAct(world, stewardLastingId, TraitCatalog.Zealous, townKey, revealAfter: 1);
                return;
            }
            if (prof.HasTrait(TraitCatalog.Strict) || prof.HasTrait(TraitCatalog.Cautious) || prof.HasTrait(TraitCatalog.Paranoid))
            {
                ruling = new Ruling(Sentence.Keep, "That door stays locked.");
                string tr = prof.HasTrait(TraitCatalog.Strict) ? TraitCatalog.Strict
                    : prof.HasTrait(TraitCatalog.Cautious) ? TraitCatalog.Cautious : TraitCatalog.Paranoid;
                NoteAct(world, stewardLastingId, tr, townKey, revealAfter: 2);
                return;
            }
            if (prof.HasTrait(TraitCatalog.Shrewd) && slavery)
            {
                ruling = new Ruling(Sentence.Enslave, "Idle hands are wasted hands.");
                NoteAct(world, stewardLastingId, TraitCatalog.Shrewd, townKey, revealAfter: 2);
                return;
            }
            if (prof.HasTrait(TraitCatalog.Gullible) && Rng.Int(roll, Steward.MistakeOdds) == 0)
            {
                ruling = Rng.Int(roll >> 8, 2) == 0
                    ? new Ruling(Sentence.Free, "Off you go. Wait, should I...?")
                    : new Ruling(Sentence.Keep, "Stay in there. For now. I think.");
                NoteAct(world, stewardLastingId, TraitCatalog.Gullible, townKey, revealAfter: 1);
                return;
            }

            ruling = !enemy
                ? new Ruling(Sentence.Free, "You can go.")
                : slavery
                    ? new Ruling(Sentence.Enslave, "You'll work off what you did.")
                    : new Ruling(Sentence.Keep, "You stay in there.");
        }

        public void StewardFillsPostsFromAfar(World world, string townKey, ulong stewardLastingId, ref bool fromAfar)
        {
            if (!HasTrait(world, stewardLastingId, TraitCatalog.Organized)) return;
            fromAfar = true;
            NoteAct(world, stewardLastingId, TraitCatalog.Organized, townKey, revealAfter: 2);
        }

        public void TownPull(World world, string townKey, ref int pull)
        {
            if (LivingVoicesApi.SystemOf(world) is not { } sys) return;
            var residents = FiefdomApi.GetTownResidents(world, townKey);
            int wellLiked = 0, troublemakers = 0, silverTongues = 0;
            for (int i = 0; i < residents.Count; i++)
            {
                ulong rid = residents[i].LastingId;
                if (sys.GetPersonality(rid) is not { } p) continue;
                if (p.HasTrait(TraitCatalog.WellLiked)) wellLiked++;
                if (p.HasTrait(TraitCatalog.Troublemaker)) troublemakers++;
                if (p.HasTrait(TraitCatalog.SilverTongue)) silverTongues++;
            }

            pull += DiminishingPull(wellLiked);
            pull -= DiminishingPull(troublemakers);
            if (silverTongues > 0) pull += 1 + Math.Min(2, (silverTongues - 1) / 2);
        }

        public void SettlerWait(World world, string townKey, ref int percent)
        {
            if (LivingVoicesApi.SystemOf(world) is not { } sys) return;
            var residents = FiefdomApi.GetTownResidents(world, townKey);
            int recruiters = 0;
            for (int i = 0; i < residents.Count; i++)
                if (sys.HasTrait(residents[i].LastingId, TraitCatalog.Recruiter))
                    recruiters++;
            if (recruiters <= 0) return;

            int reduction = recruiters == 1 ? 10 : recruiters == 2 ? 18 : recruiters == 3 ? 22 : Math.Min(40, 22 + (recruiters - 3) * 2);
            percent = Math.Max(10, percent * (100 - reduction) / 100);
        }

        public void WatchRange(World world, string townKey, ref float range)
        {
            if (LivingVoicesApi.SystemOf(world) is not { } sys) return;
            var town = FindTown(world, townKey);
            if (town is not null && town.Captain != 0 && sys.HasTrait(town.Captain, TraitCatalog.SharpEyed))
            {
                range += 250f;
                return;
            }
            var residents = FiefdomApi.GetTownResidents(world, townKey);
            for (int i = 0; i < residents.Count; i++)
            {
                if (residents[i].IsGuard && sys.HasTrait(residents[i].LastingId, TraitCatalog.SharpEyed))
                {
                    range += 250f;
                    return;
                }
            }
        }

        public void Muster(World world, ulong lastingId, string townKey, bool isGuard, ref MusterAnswer answer)
        {
            if (ProfileOf(world, lastingId, allowCreate: true) is not { } prof || prof.Traits.Count == 0) return;

            var cid = world.LastingIds.Find(new LastingId(lastingId));
            CharacterCold? cold = !cid.IsNone && world.Characters.TryResolveNext(cid, out int slot) ? world.Characters.Cold(slot) : null;

            if (isGuard)
            {
                if (cold is { InSomething: HeldState.Bed } && prof.HasTrait(TraitCatalog.HeavySleeper))
                {
                    ulong sroll = Rng.Hash(world.Seed, lastingId, LivingVoicesSystem.RollPurpose, (ulong)world.Tick + 7501UL);
                    if (Rng.Int(sroll, 100) < 35)
                    {
                        answer = MusterAnswer.SleepThrough;
                        NoteAct(world, lastingId, TraitCatalog.HeavySleeper, townKey, revealAfter: 1);
                        return;
                    }
                }

                if (prof.HasTrait(TraitCatalog.Idler) && !prof.HasTrait(TraitCatalog.Stalwart))
                {
                    bool wounded = cold is { Medical.Blood: < 85f };
                    var res = FiefdomApi.GetResident(world, lastingId);
                    double h = world.GameHours % 24.0;
                    bool onShift = res is null || res.Shift switch
                    {
                        Shift.Day => h >= FiefdomApi.DayShiftStarts && h < FiefdomApi.NightShiftStarts,
                        Shift.Night => h >= FiefdomApi.NightShiftStarts || h < FiefdomApi.DayShiftStarts,
                        _ => true,
                    };
                    ulong iroll = Rng.Hash(world.Seed, lastingId, LivingVoicesSystem.RollPurpose, (ulong)world.Tick + 7502UL);
                    if (wounded || (!onShift && Rng.Int(iroll, 4) == 0))
                    {
                        answer = MusterAnswer.Stay;
                        NoteAct(world, lastingId, TraitCatalog.Idler, townKey, revealAfter: 2);
                        return;
                    }
                }

                if (prof.HasTrait(TraitCatalog.Stalwart) && cold is { Medical.Blood: < 95f })
                    NoteAct(world, lastingId, TraitCatalog.Stalwart, townKey, revealAfter: 1);
                return;
            }

            if (prof.HasTrait(TraitCatalog.Zealous))
            {
                answer = MusterAnswer.Join;
                NoteAct(world, lastingId, TraitCatalog.Zealous, townKey, revealAfter: 1);
            }
            else if (prof.HasTrait(TraitCatalog.Cautious))
            {
                answer = MusterAnswer.Shelter;
                NoteAct(world, lastingId, TraitCatalog.Cautious, townKey, revealAfter: 1);
            }
        }

        public void ChaseRange(World world, ulong lastingId, string townKey, ref float range)
        {
            if (!HasTraitFast(world, lastingId, TraitCatalog.Zealous)) return;
            var town = FindTown(world, townKey);
            float boosted = town is not null ? Math.Max(range, town.Radius + 500f) : range + 250f;
            if (boosted > range)
            {
                range = boosted;
                NoteAct(world, lastingId, TraitCatalog.Zealous, townKey, revealAfter: 1);
            }
        }

        public void PatrolTurnsHome(World world, string townKey, ulong leaderLastingId, int downed, int members, ref bool turnHome)
        {
            if (ProfileOf(world, leaderLastingId, allowCreate: true) is not { } prof) return;
            if (prof.HasTrait(TraitCatalog.Cautious))
            {
                turnHome = true;
                NoteAct(world, leaderLastingId, TraitCatalog.Cautious, townKey, revealAfter: 1);
            }
            else if (prof.HasTrait(TraitCatalog.Stalwart))
            {
                turnHome = downed * 2 >= members;
                if (!turnHome)
                    NoteAct(world, leaderLastingId, TraitCatalog.Stalwart, townKey, revealAfter: 1);
            }
        }

        public void PrisonerCare(World world, string townKey, ulong jailorLastingId, ulong prisonerLastingId, ref float feedBelowHunger)
        {
            if (ProfileOf(world, jailorLastingId, allowCreate: true) is not { } prof) return;
            if (prof.HasTrait(TraitCatalog.SoftHearted))
            {
                feedBelowHunger += 35f;
                NoteAct(world, jailorLastingId, TraitCatalog.SoftHearted, townKey, revealAfter: 2);
            }
            else if (prof.HasTrait(TraitCatalog.Strict))
            {
                feedBelowHunger = Math.Max(100f, feedBelowHunger - 15f);
                NoteAct(world, jailorLastingId, TraitCatalog.Strict, townKey, revealAfter: 3);
            }
        }

        public void SaleSplit(World world, string townKey, ulong merchantLastingId, long price, ref long playerCut, ref int extraItems)
        {
            if (!HasTrait(world, merchantLastingId, TraitCatalog.SilverTongue)) return;
            extraItems = Math.Max(extraItems, 1);
            NoteAct(world, merchantLastingId, TraitCatalog.SilverTongue, townKey, revealAfter: 3);
        }

        public void SurplusPrice(World world, string townKey, ulong merchantLastingId, ref int percent)
        {
            if (!HasTrait(world, merchantLastingId, TraitCatalog.Shrewd)) return;
            percent = Math.Max(5, percent - 10);
            NoteAct(world, merchantLastingId, TraitCatalog.Shrewd, townKey, revealAfter: 3);
        }

        public void CaravanMayLeave(World world, string townKey, int caravanNumber, ulong traderLastingId, int guards, ref bool mayLeave)
        {
            if (guards > 0) return;
            var town = FindTown(world, townKey);
            if (town is null || town.Steward == 0) return;
            if (!HasTrait(world, town.Steward, TraitCatalog.Cautious)) return;

            mayLeave = false;
            NoteAct(world, town.Steward, TraitCatalog.Cautious, townKey, revealAfter: 1);
        }

        public void CaravanProceeds(World world, string townKey, ulong traderLastingId, ref long proceeds)
        {
            if (proceeds <= 0 || ProfileOf(world, traderLastingId, allowCreate: true) is not { } prof) return;
            if (prof.HasTrait(TraitCatalog.Shrewd))
            {
                proceeds = proceeds * 11 / 10;
                NoteAct(world, traderLastingId, TraitCatalog.Shrewd, townKey, revealAfter: 2);
            }
            else if (prof.HasTrait(TraitCatalog.SoftHearted))
            {
                proceeds = Math.Max(1, proceeds * 9 / 10);
                NoteAct(world, traderLastingId, TraitCatalog.SoftHearted, townKey, revealAfter: 2);
            }
            else if (prof.HasTrait(TraitCatalog.Gullible))
            {
                proceeds = Math.Max(1, proceeds * 9 / 10);
                NoteAct(world, traderLastingId, TraitCatalog.Gullible, townKey, revealAfter: 2);
            }
        }
    }

    #endregion

    #region IFiefdomCrime

    sealed class CrimeHook : IFiefdomCrime
    {
        public void CrimeChance(World world, ulong lastingId, string townKey, CrimeKind kind, ref int perThousand)
        {
            if (ProfileOf(world, lastingId, allowCreate: true) is not { } prof) return;
            int chance = kind switch
            {
                CrimeKind.Pilfering when prof.HasTrait(TraitCatalog.LightFingered) => 125,    // 1 in 8 per crime check
                CrimeKind.Skimming when prof.HasTrait(TraitCatalog.LightFingered) => 1000,    // every shop/caravan sale + audit match
                CrimeKind.AidingEscape when prof.HasTrait(TraitCatalog.Corrupt) => 83,        // 1 in 12 per crime check
                _ => 0,
            };
            if (chance > perThousand) perThousand = chance;
        }

        public void Notice(World world, ulong watcherLastingId, ulong culpritLastingId, string townKey, CrimeKind kind, ref int perThousand)
        {
            if (ProfileOf(world, watcherLastingId, allowCreate: true) is not { } prof) return;
            bool isGuard = FiefdomApi.GetResident(world, watcherLastingId)?.IsGuard == true;

            if (isGuard)
            {
                if (prof.HasTrait(TraitCatalog.Corrupt))
                {
                    // Let Respond decide between TakeHushMoney (corrupt culprit) and Ignore.
                    perThousand = 1000;
                    return;
                }
                if (prof.HasTrait(TraitCatalog.SharpEyed) || prof.HasTrait(TraitCatalog.Paranoid))
                    perThousand = Math.Min(980, perThousand + 250);
                if (prof.HasTrait(TraitCatalog.Gullible))
                    perThousand /= 2;
                return;
            }

            if (prof.HasTrait(TraitCatalog.Gullible))
            {
                perThousand = 0;
                return;
            }
            if (kind == CrimeKind.Pilfering && prof.HasTrait(TraitCatalog.SoftHearted))
            {
                perThousand = 0;
                return;
            }

            bool reporter = prof.HasTrait(TraitCatalog.Upright)
                || prof.HasTrait(TraitCatalog.Strict)
                || prof.HasTrait(TraitCatalog.Zealous)
                || prof.HasTrait(TraitCatalog.Snitch)
                || prof.HasTrait(TraitCatalog.Paranoid)
                || prof.HasTrait(TraitCatalog.Gossip);

            if (reporter)
                perThousand = Math.Max(perThousand, 1000);
            else if (prof.HasTrait(TraitCatalog.SharpEyed))
                perThousand = Math.Max(perThousand, 500);
        }

        public void Respond(World world, ulong witnessLastingId, ulong culpritLastingId, string townKey, CrimeKind kind, ref CrimeWitnessResponse response)
        {
            if (ProfileOf(world, witnessLastingId, allowCreate: true) is not { } prof) return;

            if (prof.HasTrait(TraitCatalog.Corrupt))
            {
                response = HasTrait(world, culpritLastingId, TraitCatalog.Corrupt)
                    ? CrimeWitnessResponse.TakeHushMoney
                    : CrimeWitnessResponse.Ignore;
                return;
            }

            if (kind == CrimeKind.Pilfering && prof.HasTrait(TraitCatalog.SoftHearted))
            {
                response = CrimeWitnessResponse.Ignore;
                return;
            }

            // Reporting witness: advance organic reveal progress.
            if (prof.HasTrait(TraitCatalog.Upright)) NoteAct(world, witnessLastingId, TraitCatalog.Upright, townKey, revealAfter: 1);
            else if (prof.HasTrait(TraitCatalog.Snitch)) NoteAct(world, witnessLastingId, TraitCatalog.Snitch, townKey, revealAfter: 1);
            else if (prof.HasTrait(TraitCatalog.Gossip)) NoteAct(world, witnessLastingId, TraitCatalog.Gossip, townKey, revealAfter: 2);
            else if (prof.HasTrait(TraitCatalog.SharpEyed)) NoteAct(world, witnessLastingId, TraitCatalog.SharpEyed, townKey, revealAfter: 2);
            else if (prof.HasTrait(TraitCatalog.Paranoid)) NoteAct(world, witnessLastingId, TraitCatalog.Paranoid, townKey, revealAfter: 2);
        }

        public void Audit(World world, string townKey, ulong stewardLastingId, ref bool audits)
        {
            if (ProfileOf(world, stewardLastingId, allowCreate: true) is not { } prof) return;
            if (prof.HasTrait(TraitCatalog.Corrupt) || prof.HasTrait(TraitCatalog.Gullible))
            {
                audits = false;
                return;
            }
            if (prof.HasTrait(TraitCatalog.Organized) || prof.HasTrait(TraitCatalog.Shrewd) || prof.HasTrait(TraitCatalog.Upright))
                audits = true;
        }

        public void Informs(World world, ulong culpritLastingId, string townKey, ref ulong namedLastingId)
        {
            if (!HasTrait(world, culpritLastingId, TraitCatalog.Snitch)) return;
            if (LivingVoicesApi.SystemOf(world) is not { } sys) return;

            var residents = FiefdomApi.GetTownResidents(world, townKey);
            for (int i = 0; i < residents.Count; i++)
            {
                ulong otherId = residents[i].LastingId;
                if (otherId == 0 || otherId == culpritLastingId) continue;
                if (sys.GetPersonality(otherId) is not { } otherProf) continue;

                for (int t = 0; t < otherProf.Traits.Count; t++)
                {
                    var entry = otherProf.Traits[t];
                    if (!entry.Known && TraitCatalog.Find(entry.Id) is { Criminal: true })
                    {
                        namedLastingId = otherId;
                        return;
                    }
                }
            }
        }

        public void FalseAccusation(World world, ulong lastingId, string townKey, ref int perThousand)
        {
            if (HasTrait(world, lastingId, TraitCatalog.Paranoid))
                perThousand = Math.Max(perThousand, 50); // 1 in 20 per crime check
        }

        public void StewardRuling(World world, string townKey, ulong stewardLastingId, ulong culpritLastingId, CrimeKind kind,
            ref CrimeAction action, ref bool takesBribe)
        {
            if (ProfileOf(world, stewardLastingId, allowCreate: true) is not { } prof) return;

            if (prof.HasTrait(TraitCatalog.Corrupt))
            {
                takesBribe = true;
                return;
            }

            bool enslave = FindTown(world, townKey)?.EnslavePrisoners ?? false;
            if (prof.HasTrait(TraitCatalog.Zealous) && enslave)
            {
                action = CrimeAction.Enslave;
                NoteAct(world, stewardLastingId, TraitCatalog.Zealous, townKey, revealAfter: 1);
            }
            else if (prof.HasTrait(TraitCatalog.Strict) || prof.HasTrait(TraitCatalog.Cautious) || prof.HasTrait(TraitCatalog.Paranoid))
            {
                action = CrimeAction.Arrest;
                string tr = prof.HasTrait(TraitCatalog.Strict) ? TraitCatalog.Strict
                    : prof.HasTrait(TraitCatalog.Cautious) ? TraitCatalog.Cautious : TraitCatalog.Paranoid;
                NoteAct(world, stewardLastingId, tr, townKey, revealAfter: 2);
            }
            else if (prof.HasTrait(TraitCatalog.SoftHearted))
            {
                action = CrimeAction.Fine;
                NoteAct(world, stewardLastingId, TraitCatalog.SoftHearted, townKey, revealAfter: 2);
            }
        }

        public void Fine(World world, ulong culpritLastingId, string townKey, CrimeKind kind, ref long amount)
        {
            if (ProfileOf(world, culpritLastingId, allowCreate: true) is not { } prof) return;
            if (prof.HasTrait(TraitCatalog.SilverTongue))
            {
                amount = Math.Max(50, amount / 2);
                NoteAct(world, culpritLastingId, TraitCatalog.SilverTongue, townKey, revealAfter: 1);
            }
            if (prof.HasTrait(TraitCatalog.Snitch))
                amount = Math.Max(50, amount * 3 / 4);
        }
    }

    #endregion

    #region ITownEventListener

    sealed class TownEventListener : ITownEventListener
    {
        public void OnTownEvent(World world, in FiefdomTownEvent ev)
        {
            if (LivingVoicesApi.SystemOf(world) is not { } sys) return;

            switch (ev.Kind)
            {
                case FiefdomTownEventKind.CrimeDiscovered:
                    OnCrimeDiscovered(world, sys, in ev);
                    break;

                case FiefdomTownEventKind.CrimeSentenced:
                    OnCrimeSentenced(world, sys, in ev);
                    break;

                case FiefdomTownEventKind.ResidentInformedOn:
                    OnResidentInformedOn(world, sys, in ev);
                    break;

                case FiefdomTownEventKind.ResidentAccused:
                    OnResidentAccused(world, sys, in ev);
                    break;

                case FiefdomTownEventKind.HushMoneyPaid:
                    if (ev.ActorLastingId != 0 && ev.TargetLastingId != 0)
                        sys.RecordExternalEvent(world, ev.TargetLastingId, ev.ActorLastingId, dWarmth: 2, dTrust: 4, dRespect: -4,
                            MemoryKind.None, "hush money", strength: 2);
                    break;

                case FiefdomTownEventKind.WagesPaid:
                    if (ev.ActorLastingId != 0 && sys.GetPersonality(ev.ActorLastingId) is { } wageProf)
                    {
                        if (wageProf.HasTrait(TraitCatalog.Thrifty)) NoteAct(world, ev.ActorLastingId, TraitCatalog.Thrifty, ev.TownKey, revealAfter: 3);
                        else if (wageProf.HasTrait(TraitCatalog.Greedy)) NoteAct(world, ev.ActorLastingId, TraitCatalog.Greedy, ev.TownKey, revealAfter: 3);
                        else if (wageProf.HasTrait(TraitCatalog.Shrewd)) NoteAct(world, ev.ActorLastingId, TraitCatalog.Shrewd, ev.TownKey, revealAfter: 3);
                    }
                    break;

                case FiefdomTownEventKind.SaleMade:
                    if (ev.TargetLastingId != 0 && sys.HasTrait(ev.TargetLastingId, TraitCatalog.Spendthrift))
                        NoteAct(world, ev.TargetLastingId, TraitCatalog.Spendthrift, ev.TownKey, revealAfter: 2);
                    break;

                case FiefdomTownEventKind.SettlerAdmitted:
                    OnSettlerAdmitted(world, sys, in ev);
                    break;

                case FiefdomTownEventKind.ResidentEvicted:
                    if (ev.ActorLastingId != 0)
                    {
                        var town = FindTown(world, ev.TownKey);
                        if (town is not null && town.Steward != 0 && town.Steward != ev.ActorLastingId)
                            sys.TriggerProtectiveBacklash(world, ev.ActorLastingId, town.Steward, "evicted from town");

                        string evictedName = sys.GetDisplayName(world, ev.ActorLastingId);
                        if (!evictedName.StartsWith('#') && !string.IsNullOrEmpty(ev.TownKey))
                        {
                            ulong departedLid = ev.ActorLastingId;
                            var staySet = new HashSet<ulong>();
                            var residents = FiefdomApi.GetTownResidents(world, ev.TownKey);
                            for (int i = 0; i < residents.Count; i++)
                                if (residents[i].LastingId != 0 && residents[i].LastingId != departedLid)
                                    staySet.Add(residents[i].LastingId);
                            sys.RecordPersonDeparted(world, departedLid, evictedName, staySet);
                        }

                        // Committed spouse or partner living in the same town departs together unless Fickle.
                        ulong partnerLid = sys.GetActivePartnerOrSpouseId(ev.ActorLastingId);
                        if (partnerLid != 0 && partnerLid != ev.ActorLastingId
                            && !sys.HasTrait(partnerLid, TraitCatalog.Fickle)
                            && FiefdomApi.GetResident(world, partnerLid) is { } pRes
                            && string.Equals(pRes.TownKey, ev.TownKey, StringComparison.Ordinal))
                        {
                            world.Commands.Enqueue(new ResidentLeaves(partnerLid, $"left with {evictedName}") { Tick = world.Tick + 2 });
                        }
                    }
                    break;

                case FiefdomTownEventKind.ResidentLeftUnpaid:
                case FiefdomTownEventKind.ResidentLeftHungry:
                    if (ev.ActorLastingId != 0)
                    {
                        if (sys.HasTrait(ev.ActorLastingId, TraitCatalog.Fickle))
                            NoteAct(world, ev.ActorLastingId, TraitCatalog.Fickle, ev.TownKey, revealAfter: 1);
                        string leftName = sys.GetDisplayName(world, ev.ActorLastingId);
                        if (!leftName.StartsWith('#') && !string.IsNullOrEmpty(ev.TownKey))
                        {
                            ulong departedLid = ev.ActorLastingId;
                            var staySet = new HashSet<ulong>();
                            var residents = FiefdomApi.GetTownResidents(world, ev.TownKey);
                            for (int i = 0; i < residents.Count; i++)
                                if (residents[i].LastingId != 0 && residents[i].LastingId != departedLid)
                                    staySet.Add(residents[i].LastingId);
                            sys.RecordPersonDeparted(world, departedLid, leftName, staySet);
                        }
                    }
                    break;

                case FiefdomTownEventKind.RaidMuster:
                    if (ev.ActorLastingId != 0 && sys.HasTrait(ev.ActorLastingId, TraitCatalog.SharpEyed))
                        NoteAct(world, ev.ActorLastingId, TraitCatalog.SharpEyed, ev.TownKey, revealAfter: 1);
                    else if (!string.IsNullOrEmpty(ev.TownKey))
                    {
                        var residents = FiefdomApi.GetTownResidents(world, ev.TownKey);
                        for (int i = 0; i < residents.Count; i++)
                        {
                            if (residents[i].IsGuard && sys.HasTrait(residents[i].LastingId, TraitCatalog.SharpEyed))
                            {
                                NoteAct(world, residents[i].LastingId, TraitCatalog.SharpEyed, ev.TownKey, revealAfter: 1);
                                break;
                            }
                        }
                    }
                    break;
            }
        }

        static void OnCrimeDiscovered(World world, LivingVoicesSystem sys, in FiefdomTownEvent ev)
        {
            ulong culprit = ev.ActorLastingId;
            ulong witness = ev.TargetLastingId;
            if (culprit == 0) return;

            bool isLightFingeredCrime = ev.Detail.Contains("pilfer", StringComparison.OrdinalIgnoreCase)
                || ev.Detail.Contains("skim", StringComparison.OrdinalIgnoreCase);
            string crimTrait = isLightFingeredCrime ? TraitCatalog.LightFingered : TraitCatalog.Corrupt;
            sys.RevealTrait(culprit, crimTrait);

            if (witness != 0 && witness != culprit)
            {
                sys.RecordExternalEvent(world, witness, culprit, dWarmth: -8, dTrust: -16, dRespect: -8,
                    MemoryKind.WitnessedCrime, ev.Detail, strength: 6);

                if (ev.Detail.Contains("skim", StringComparison.OrdinalIgnoreCase) && sys.GetPersonality(witness) is { } wprof)
                {
                    if (wprof.HasTrait(TraitCatalog.Organized)) NoteAct(world, witness, TraitCatalog.Organized, ev.TownKey, revealAfter: 1);
                    else if (wprof.HasTrait(TraitCatalog.Shrewd)) NoteAct(world, witness, TraitCatalog.Shrewd, ev.TownKey, revealAfter: 1);
                    else if (wprof.HasTrait(TraitCatalog.Upright)) NoteAct(world, witness, TraitCatalog.Upright, ev.TownKey, revealAfter: 1);
                }
            }

            // Town-wide trust ripple when a resident is caught committing a crime (stronger when a Gossip lives in town).
            if (!string.IsNullOrEmpty(ev.TownKey))
            {
                bool hasGossip = TownHasGossip(world, ev.TownKey);
                int trustHit = hasGossip ? -8 : -5;
                var residents = FiefdomApi.GetTownResidents(world, ev.TownKey);
                for (int i = 0; i < residents.Count; i++)
                {
                    ulong rid = residents[i].LastingId;
                    if (rid == 0 || rid == culprit || rid == witness) continue;
                    sys.RecordExternalEvent(world, rid, culprit, dWarmth: -3, dTrust: trustHit, dRespect: -3,
                        MemoryKind.WitnessedCrime, ev.Detail, strength: 3);
                }
            }
        }

        static void OnCrimeSentenced(World world, LivingVoicesSystem sys, in FiefdomTownEvent ev)
        {
            if (ev.ActorLastingId == 0) return;
            bool harsh = ev.Detail.Contains("exiled", StringComparison.OrdinalIgnoreCase)
                || ev.Detail.Contains("caged", StringComparison.OrdinalIgnoreCase)
                || ev.Detail.Contains("enslaved", StringComparison.OrdinalIgnoreCase);
            if (!harsh) return;

            var town = FindTown(world, ev.TownKey);
            if (town is not null && town.Steward != 0 && town.Steward != ev.ActorLastingId)
                sys.TriggerProtectiveBacklash(world, ev.ActorLastingId, town.Steward, ev.Detail);
        }

        static void OnResidentInformedOn(World world, LivingVoicesSystem sys, in FiefdomTownEvent ev)
        {
            ulong informer = ev.ActorLastingId;
            ulong named = ev.TargetLastingId;
            if (informer != 0) sys.RevealTrait(informer, TraitCatalog.Snitch);
            if (named != 0 && sys.GetPersonality(named) is { } namedProf)
            {
                for (int i = 0; i < namedProf.Traits.Count; i++)
                {
                    var e = namedProf.Traits[i];
                    if (!e.Known && TraitCatalog.Find(e.Id) is { Criminal: true })
                    {
                        sys.RevealTrait(named, e.Id);
                        break;
                    }
                }
            }
            if (informer != 0 && named != 0 && informer != named)
            {
                sys.RecordExternalEvent(world, named, informer, dWarmth: -18, dTrust: -24, dRespect: -12,
                    MemoryKind.WitnessedCrime, "informed on me", strength: 7);
                sys.TriggerProtectiveBacklash(world, named, informer, "informed on a friend");
            }
        }

        static void OnResidentAccused(World world, LivingVoicesSystem sys, in FiefdomTownEvent ev)
        {
            if (ev.ActorLastingId != 0)
                NoteAct(world, ev.ActorLastingId, TraitCatalog.Paranoid, ev.TownKey, revealAfter: 2);
            if (ev.ActorLastingId != 0 && ev.TargetLastingId != 0 && ev.ActorLastingId != ev.TargetLastingId)
            {
                sys.RecordExternalEvent(world, ev.TargetLastingId, ev.ActorLastingId, dWarmth: -8, dTrust: -10, dRespect: -4,
                    MemoryKind.None, "false accusation", strength: 3);
            }
        }

        static void OnSettlerAdmitted(World world, LivingVoicesSystem sys, in FiefdomTownEvent ev)
        {
            if (string.IsNullOrEmpty(ev.TownKey)) return;

            if (ev.ActorLastingId != 0)
            {
                if (sys.PendingSettlerBatch.TryGetValue(ev.TownKey, out var existing) && world.Tick - existing.Tick <= 180)
                {
                    if (!existing.Settlers.Contains(ev.ActorLastingId))
                        existing.Settlers.Add(ev.ActorLastingId);
                }
                else
                {
                    if (existing.Settlers is { Count: >= 2 })
                        FlushPendingSettlerHouseholdRoll(world, sys, ev.TownKey, forceFlush: true);
                    sys.PendingSettlerBatch[ev.TownKey] = (world.Tick, [ev.ActorLastingId]);
                }
            }

            var residents = FiefdomApi.GetTownResidents(world, ev.TownKey);
            for (int i = 0; i < residents.Count; i++)
            {
                ulong rid = residents[i].LastingId;
                if (rid == 0 || rid == ev.ActorLastingId) continue;
                if (sys.GetPersonality(rid) is not { } p) continue;

                if (p.HasTrait(TraitCatalog.Recruiter))
                {
                    NoteAct(world, rid, TraitCatalog.Recruiter, ev.TownKey, revealAfter: 2);
                    if (ev.ActorLastingId != 0)
                        sys.RecordExternalEvent(world, ev.ActorLastingId, rid, dWarmth: 6, dTrust: 3, dRespect: 2, MemoryKind.None, "welcomed settler", strength: 2);
                }
                if (p.HasTrait(TraitCatalog.WellLiked)) NoteAct(world, rid, TraitCatalog.WellLiked, ev.TownKey, revealAfter: 3);
                if (p.HasTrait(TraitCatalog.Troublemaker)) NoteAct(world, rid, TraitCatalog.Troublemaker, ev.TownKey, revealAfter: 3);
                if (p.HasTrait(TraitCatalog.FastFriend) && ev.ActorLastingId != 0)
                    sys.RecordExternalEvent(world, rid, ev.ActorLastingId, dWarmth: 6, dTrust: 2, dRespect: 0, MemoryKind.None, "warm welcome", strength: 2);
            }
        }
    }

    #endregion

    #region IFiefdomWindowHook

    sealed class WindowHook : IFiefdomWindowHook
    {
        const string TraitsTabId = "living_voices:traits";

        public void ShapeTabs(FiefdomWindowContext context, IList<FiefdomWindowTab> tabs)
        {
            tabs.Add(new FiefdomWindowTab(TraitsTabId, LvText.T("Traits"), BuildTraitsTab));
        }

        static void BuildTraitsTab(FiefdomWindowContext context)
        {
            var body = context.Body;
            var styles = context.Styles;
            var view = LivingVoicesSystem.View;
            var people = context.Town.People;
            string actionKey = LivingVoicesUi.ActionKey;
            var nodeKey = LivingVoicesUi.NodeKey;

            var card = FiefdomWindowParts.Card(nodeKey("fief-traits-card"),
                FiefdomWindowParts.Place(UiLength.Fill, UiLength.Fill),
                LvText.T("RESIDENT VOICES & TRAITS"),
                LvText.P("{1} resident", "{1} residents", people.Count, people.Count));
            body.Children.Add(card);

            var scroll = new UiNode(nodeKey("fief-traits-scroll"), UiNodeKind.ScrollView)
            {
                Placement = FiefdomWindowParts.Place(new UiLength(-12f, 1f), new UiLength(-34f, 1f), 6f, 28f),
                Flow = UiFlow.Column,
                Gap = FiefdomWindowParts.Px(2f),
                ScrollBar = true,
                ScrollStep = FiefdomWindowParts.Px(34f),
            };
            card.Children.Add(scroll);

            if (people.Count == 0)
            {
                scroll.Children.Add(FiefdomWindowParts.Label(nodeKey("fief-traits-empty"),
                    FiefdomWindowParts.Place(UiLength.Fill, 26f),
                    "  " + LvText.T("No residents in this town yet."), note: true));
                return;
            }

            for (int i = 0; i < people.Count; i++)
            {
                var person = people[i];
                view.ByCharacter.TryGetValue(person.Id, out var pv);
                string rowId = nodeKey($"fief-tr-{i.ToString(CultureInfo.InvariantCulture)}");
                var row = new UiNode(rowId)
                {
                    Placement = FiefdomWindowParts.Place(UiLength.Fill, 34f),
                    Style = i % 2 == 0 ? styles.RowEven : styles.RowOdd,
                };

                string postPart = string.IsNullOrEmpty(person.Post) ? LvText.T("Unposted") : LvText.T(person.Post);
                string leaderPart = pv is { EffectiveRank: RankTier.Leader } ? $" #F2C96B[{Esc(LvText.T("Leader"))}]" : "";
                string leftText = pv is not null
                    ? $"{Esc(person.Name)}{leaderPart}  #9C937E[{Esc(LvText.T(PersonalityProfile.VoiceLabel(pv.Voice)))} | {Esc(postPart)}]"
                    : $"{Esc(person.Name)}  #9C937E[{Esc(postPart)}]";

                row.Children.Add(new UiNode(rowId + "-n", UiNodeKind.Label)
                {
                    Placement = FiefdomWindowParts.Place(new UiLength(0f, 0.44f), 28f, 6f, 3f),
                    Style = styles.Text,
                    Text = leftText,
                });

                string traitSummary = FormatTraitsAndKin(pv);
                row.Children.Add(new UiNode(rowId + "-t", UiNodeKind.Label)
                {
                    Placement = FiefdomWindowParts.Place(new UiLength(-84f, 0.56f), 28f, new UiLength(4f, 0.44f), 3f),
                    Style = styles.Note,
                    Text = traitSummary,
                });

                if (pv is not null && !string.IsNullOrEmpty(actionKey))
                {
                    row.Children.Add(FiefdomWindowParts.Button(rowId + "-b",
                        FiefdomWindowParts.Place(76f, 24f, right: 6f, top: 5f),
                        LvText.T("Inspect"), actionKey, $"focus:{pv.LastingId.ToString(CultureInfo.InvariantCulture)}"));
                }

                scroll.Children.Add(row);
            }
        }

        static string FormatTraitsAndKin(CharacterProfileView? pv)
        {
            if (pv is null) return LvText.T("Not profiled yet");

            string kinPrefix = "";
            BondView? romBond = null;
            for (int i = 0; i < pv.Bonds.Count; i++)
            {
                if (pv.Bonds[i].Romance is RomanceStage.Spouses or RomanceStage.Partners or RomanceStage.Courting)
                {
                    romBond = pv.Bonds[i];
                    break;
                }
            }

            if (romBond is not null && romBond.TargetName.Length > 0)
            {
                string st = romBond.Romance == RomanceStage.Spouses ? LvText.T("Spouse")
                    : romBond.Romance == RomanceStage.Partners ? LvText.T("Partner")
                    : LvText.T("Courting");
                kinPrefix = $"#D8B878[{Esc(st)}: {Esc(romBond.TargetName)}]#9C937E ";
            }
            else if (pv.KinList.Count > 0)
            {
                var kr = pv.KinList[0];
                string extra = pv.KinList.Count > 1 ? $" +{pv.KinList.Count - 1}" : "";
                kinPrefix = $"#D8B878[{Esc(LvText.KinLabel(kr.Label))}: {Esc(kr.TargetName)}{extra}]#9C937E ";
            }

            if (pv.Traits.Count == 0) return kinPrefix.Length > 0 ? kinPrefix.TrimEnd() : LvText.T("None");

            var known = new List<string>(pv.Traits.Count);
            int hidden = 0;
            for (int i = 0; i < pv.Traits.Count; i++)
            {
                var t = pv.Traits[i];
                if (t.Known)
                {
                    string tn = LvText.T(t.Name);
                    known.Add(t.Criminal ? $"#E08275{Esc(tn)}#9C937E" : $"#FFD973{Esc(tn)}#9C937E");
                }
                else hidden++;
            }

            string traitsPart;
            if (known.Count == 0) traitsPart = LvText.T("{1} hidden", hidden);
            else
            {
                string joined = string.Join(", ", known);
                traitsPart = hidden > 0 ? $"{joined} (+{LvText.T("{1} hidden", hidden)})" : joined;
            }
            return kinPrefix + traitsPart;
        }

        static string Esc(string text) => text.IndexOf('#') >= 0 ? text.Replace("#", "##") : text;
    }

    #endregion
}
