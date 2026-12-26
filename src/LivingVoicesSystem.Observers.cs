using System.Numerics;
using Meitou.Simulation;
using Meitou.Simulation.Bodies;
using Meitou.Simulation.Carrying;
using Meitou.Simulation.Combat;
using Meitou.Simulation.Crime;
using Meitou.Simulation.Factions;
using Meitou.Simulation.Locks;
using Meitou.Simulation.Movement;
using Meitou.Simulation.Population;
using Meitou.Simulation.Trading;

namespace LivingVoices;

public sealed partial class LivingVoicesSystem
{
    const long MoodDurationTicks = 3600; // 2 real minutes / ~1 game hour
    const long HealCreditCooldown = 300; // avoid crediting every individual bandage tick
    const long SparWindowTicks = 300; // 10 game seconds
    const long SparCreditCooldownTicks = 3600; // 2 real minutes per sparring pair

    /// <summary>
    /// Tracks sparring (intentional same-faction melee hits), friendly fire (stray bolts or accidental sweeps),
    /// and shared combat (fighting the same enemy faction builds comradeship).
    /// </summary>
    public void HitResolved(World world, in CombatHit hit)
    {
        var table = world.Characters;
        if (hit.Attacker.IsNone || hit.Victim.IsNone || hit.Attacker == hit.Victim) return;
        if (!table.TryResolveNext(hit.Attacker, out int aSlot) || !table.TryResolveNext(hit.Victim, out int vSlot)) return;
        if (table.Cold(aSlot) is not { } attacker || table.Cold(vSlot) is not { } victim) return;
        if (SquadRegistry.IsAnimal(attacker) || SquadRegistry.IsAnimal(victim)) return;

        if (attacker.Faction == victim.Faction && IsPlayed(world, attacker.Faction))
        {
            ulong aLid = world.LastingIds.GetOrGive(hit.Attacker).Value;
            ulong vLid = world.LastingIds.GetOrGive(hit.Victim).Value;

            // Sparring hits: melee strikes confirmed by SparringMeitou.SparringApi (covers BeatTheCount & SavageBulldog, including team-spar sweeps)
            // or intentional same-faction melee strikes (covers dxseba's Sparring port and other sparring mods; vanilla never targets allies in melee).
            bool recentRealFight = (_recentFight.TryGetValue(aLid, out var arf) && world.Tick - arf.Tick <= SparWindowTicks)
                || (_recentFight.TryGetValue(vLid, out var vrf) && world.Tick - vrf.Tick <= SparWindowTicks);
            bool apiActive = SparringBridge.IsActive;
            bool apiSparHit = hit.Source == CombatHitSource.Melee && apiActive && SparringBridge.IsSparHit(hit.Attacker, hit.Victim);
            bool isSparring = hit.Source == CombatHitSource.Melee
                && (apiSparHit
                    || hit.Intended
                    || (!apiActive && !recentRealFight
                        && ((_recentSpar.TryGetValue(aLid, out var prevA) && prevA.PartnerLid == vLid && world.Tick - prevA.Tick <= SparWindowTicks)
                            || (_recentSpar.TryGetValue(vLid, out var prevV) && prevV.PartnerLid == aLid && world.Tick - prevV.Tick <= SparWindowTicks))));
            if (isSparring)
            {
                HandleSparringHit(world, aLid, attacker, vLid, victim);
                return;
            }

            // Friendly fire (stray bolt or splash sweep).
            _recentSpar.Remove(vLid);
            _recentFriendlyFire[vLid] = world.Tick;
            EnsureProfile(world, aLid, attacker);
            var vProf = EnsureProfile(world, vLid, victim);
            vProf.NoteProvocation(aLid, 45, world.GameHours);

            if (TryGetOrCreateBond(world, vLid, aLid) is { } bond)
            {
                bond.ApplySignal(SignalClass.Costly, dWarmth: -4, dTrust: -6, dRespect: -3, world.GameHours, signalTag: 10, mods: ModsFor(world, vLid, aLid));
                bond.AddMemory(MemoryKind.FriendlyFire, world.GameHours, "", strength: 4);
                if (bond.Trust <= -30)
                    vProf.AcquireScar(FormativeScarKind.BetrayalHardened, CanonicalName(attacker, aLid), world.GameHours);
            }
            if (ChronicleBridge.IsActive)
                ChronicleBridge.RecordNotableEvent(
                    world, _data, "lv_friendly_fire", table.Next[vSlot].Position, victim.StatusTown,
                    attacker.Faction, victim.Faction, importance: 1,
                    $"{DialogueName(attacker, aLid)} hit {DialogueName(victim, vLid)} with friendly fire.",
                    $"ff:{world.Tick}:{aLid}:{vLid}");
            TriggerProtectiveBacklash(world, vLid, aLid, "friendly fire");
            _dirty = true;
            return;
        }

        // Enemy striking a played-faction character: clear any recent sparring state so ambush knockouts or sweeps are never misclassified.
        if (attacker.Faction != victim.Faction && IsPlayed(world, victim.Faction))
        {
            ulong vLid = world.LastingIds.GetOrGive(hit.Victim).Value;
            _recentSpar.Remove(vLid);
            _recentFight[vLid] = (attacker.Faction, world.Tick);
        }

        // Heavy hit on a hostile enemy: personality-gated combat taunt bark (pass victim.Faction directly so opening strikes and faction switches match).
        float totalDamage = hit.Damage.Cut + hit.Damage.Blunt + hit.Damage.Pierce;
        if (totalDamage >= 25f && attacker.Faction != victim.Faction && _data.Relations.IsHostile(attacker.Faction, victim.Faction)
            && (attacker.IsPlayer || victim.IsPlayer))
        {
            TryCombatBark(world, hit.Attacker, aSlot, attacker, DialogueTopic.CombatTaunt,
                enemyName: SquadRegistry.IsAnimal(victim) ? "" : FactionName(victim.Faction),
                enemyFaction: SquadRegistry.IsAnimal(victim) ? -1 : victim.Faction);
        }

        // Player-faction character striking an enemy: credit shared battle with nearby player-faction allies who also fought this enemy faction.
        if (victim.Faction != attacker.Faction && IsPlayed(world, attacker.Faction))
        {
            ulong aLid = world.LastingIds.GetOrGive(hit.Attacker).Value;
            EnsureProfile(world, aLid, attacker);
            _recentFight[aLid] = (victim.Faction, world.Tick);
            if (!SquadRegistry.IsAnimal(victim)) _lastPersonEnemy[aLid] = victim.Faction;
            else _lastPersonEnemy.Remove(aLid);

            var pos = table.Next[aSlot].Position;
            for (int i = 0; i < table.Next.Length; i++)
            {
                if (i == aSlot || !table.Next[i].Alive || table.Cold(i) is not { IsPlayer: true } ally || SquadRegistry.IsAnimal(ally)) continue;
                if (ally.Faction != attacker.Faction) continue;
                if (Vector3.DistanceSquared(pos, table.Next[i].Position) > 200f * 200f) continue;
                ulong allyLid = world.LastingIds.GetOrGive(table.IdOf(i)).Value;
                if (!_recentFight.TryGetValue(allyLid, out var rf) || rf.EnemyFaction != victim.Faction || world.Tick - rf.Tick > 300)
                    continue;
                var pairKey = aLid < allyLid ? (aLid, allyLid) : (allyLid, aLid);
                if (_recentFightCredit.TryGetValue(pairKey, out long prevTick) && world.Tick - prevTick < 3600)
                    continue;
                _recentFightCredit[pairKey] = world.Tick;

                EnsureProfile(world, allyLid, ally);
                if (TryGetOrCreateBond(world, aLid, allyLid) is { } fb1)
                {
                    var mods1 = ModsFor(world, aLid, allyLid);
                    int w1 = (mods1.ObserverCold || mods1.ClashScore > 0) ? 0 : 1;
                    fb1.ApplySignal(SignalClass.Costly, w1, 1, 2, world.GameHours, graceTrust: 3, signalTag: 11, mods: mods1);
                    fb1.AddMemory(MemoryKind.FoughtTogether, world.GameHours, "", strength: 3);
                    TryEarnMoniker(world, aLid, allyLid, fb1, MemoryKind.FoughtTogether, ally.Race?.IsRobot ?? false);
                }
                if (TryGetOrCreateBond(world, allyLid, aLid) is { } fb2)
                {
                    var mods2 = ModsFor(world, allyLid, aLid);
                    int w2 = (mods2.ObserverCold || mods2.ClashScore > 0) ? 0 : 1;
                    fb2.ApplySignal(SignalClass.Costly, w2, 1, 2, world.GameHours, graceTrust: 3, signalTag: 11, mods: mods2);
                    fb2.AddMemory(MemoryKind.FoughtTogether, world.GameHours, "", strength: 3);
                    TryEarnMoniker(world, allyLid, aLid, fb2, MemoryKind.FoughtTogether, attacker.Race?.IsRobot ?? false);
                }
                _dirty = true;
            }
        }
    }

    /// <summary>
    /// Tracks first-aid healing: finds the nearby treating medic and credits Warmth, Trust, Respect, and a SavedMyLife memory.
    /// </summary>
    public void HealthChanged(World world, in HealthChange change)
    {
        if (change.Kind != HealthChangeKind.FirstAid || change.Delta <= 0f) return;
        var table = world.Characters;
        if (!table.TryResolveNext(change.Character, out int pSlot) || table.Cold(pSlot) is not { IsPlayer: true } patient) return;
        if (SquadRegistry.IsAnimal(patient)) return;

        ulong pLid = world.LastingIds.GetOrGive(change.Character).Value;
        if (_recentHealCredit.TryGetValue(pLid, out long last) && world.Tick - last < HealCreditCooldown) return;

        // Find the nearest living non-animal character currently treating nearby.
        var pPos = table.Next[pSlot].Position;
        int medicSlot = -1;
        float bestD2 = 60f * 60f;
        for (int i = 0; i < table.Next.Length; i++)
        {
            if (i == pSlot || !table.Next[i].Alive) continue;
            if (table.Next[i].Task != (byte)CharacterTask.Treat) continue;
            if (table.Cold(i) is not { } cand || SquadRegistry.IsAnimal(cand)) continue;
            float d2 = Vector3.DistanceSquared(pPos, table.Next[i].Position);
            if (d2 < bestD2)
            {
                bestD2 = d2;
                medicSlot = i;
            }
        }
        if (medicSlot < 0 || table.Cold(medicSlot) is not { } medic) return;

        _recentHealCredit[pLid] = world.Tick;
        ulong mLid = world.LastingIds.GetOrGive(table.IdOf(medicSlot)).Value;
        var pProf = EnsureProfile(world, pLid, patient);
        var mProf = EnsureProfile(world, mLid, medic);

        if (TryGetOrCreateBond(world, pLid, mLid) is { } bond)
        {
            bond.Acquainted = true;
            bond.ApplySignal(SignalClass.Costly, dWarmth: 6, dTrust: 8, dRespect: 4, world.GameHours,
                graceWarmth: 12, graceTrust: 14, graceRespect: 6, signalTag: 12, mods: ModsFor(world, pLid, mLid));
            bond.AddMemory(MemoryKind.SavedMyLife, world.GameHours, "", strength: 6);
            TryEarnMoniker(world, pLid, mLid, bond, MemoryKind.SavedMyLife, medic.Race?.IsRobot ?? false);
            // Counter-experience: being patched up by a trusted ally weathers BetrayalHardened rather than deleting it.
            if (bond.EffectiveTrust >= 25)
                pProf.WeatherScar(FormativeScarKind.BetrayalHardened);
            else if (bond.Warmth <= -15)
                pProf.AcquireScar(FormativeScarKind.MercyTouched, CanonicalName(medic, mLid), world.GameHours);
            if (ChronicleBridge.IsActive)
                ChronicleBridge.RecordNotableEvent(
                    world, _data, "lv_saved_life", pPos, patient.StatusTown,
                    medic.Faction, patient.Faction, importance: 2,
                    $"{DialogueName(medic, mLid)} patched up {DialogueName(patient, pLid)}.",
                    $"heal:{world.Tick}:{mLid}:{pLid}");
        }
        // Kindness from a warm squadmate thaws the patient a little.
        if (medic.IsPlayer && mProf.Warmth >= 25) Grow(world, pLid, pSlot, PersonalityGrowth.Axis.Warmth, 25);
        if (mProf.HasTrait(TraitCatalog.SoftHearted)) NoteTraitActed(mLid, TraitCatalog.SoftHearted, steps: 1);
        if (pProf.HasTrait(TraitCatalog.SoftHearted)) NoteTraitActed(pLid, TraitCatalog.SoftHearted, steps: 1);
        if (pProf.HasTrait(TraitCatalog.Deferential)) NoteTraitActed(pLid, TraitCatalog.Deferential, steps: 1);
        _dirty = true;

        // If the patient is awake, trigger a live PatchingUp exchange directed at the treating medic!
        if (patient.Medical is { Incapacitated: false })
            StartGroupExchange(world, change.Character, pSlot, patient, DialogueTopic.PatchingUp, force: false, primaryListener: table.IdOf(medicSlot));
    }

    /// <summary>
    /// Tracks carrying an incapacitated or wounded ally out of danger.
    /// </summary>
    public void CarryChanged(World world, in CarryChange change)
    {
        if (!change.PickedUp || change.Carrier.IsNone || change.Carried.IsNone) return;
        var table = world.Characters;
        if (!table.TryResolveNext(change.Carrier, out int cSlot) || !table.TryResolveNext(change.Carried, out int vSlot)) return;
        if (table.Cold(cSlot) is not { } carrier || table.Cold(vSlot) is not { } carried) return;
        if (SquadRegistry.IsAnimal(carrier) || SquadRegistry.IsAnimal(carried)) return;
        if (carrier.Faction != carried.Faction || !IsPlayed(world, carrier.Faction)) return;
        if (carried.Medical is not { Dead: false }) return;

        ulong cLid = world.LastingIds.GetOrGive(change.Carrier).Value;
        ulong vLid = world.LastingIds.GetOrGive(change.Carried).Value;
        var cProf = EnsureProfile(world, cLid, carrier);
        EnsureProfile(world, vLid, carried);
        _recentCarrier[vLid] = (cLid, world.Tick);
        if (carried.IsPlayer && cProf.Warmth >= 25) Grow(world, vLid, vSlot, PersonalityGrowth.Axis.Warmth, 25);

        if (TryGetOrCreateBond(world, vLid, cLid) is { } bond)
        {
            bond.ApplySignal(SignalClass.Costly, dWarmth: 8, dTrust: 10, dRespect: 6, world.GameHours,
                graceWarmth: 14, graceTrust: 16, graceRespect: 8, signalTag: 13, mods: ModsFor(world, vLid, cLid));
            bond.AddMemory(MemoryKind.CarriedMeOut, world.GameHours, "", strength: 7);
            TryEarnMoniker(world, vLid, cLid, bond, MemoryKind.CarriedMeOut, carrier.Race?.IsRobot ?? false);
        }
        if (ChronicleBridge.IsActive)
            ChronicleBridge.RecordNotableEvent(
                world, _data, "lv_carried_out", table.Next[vSlot].Position, carried.StatusTown,
                carrier.Faction, carried.Faction, importance: 2,
                $"{DialogueName(carrier, cLid)} carried {DialogueName(carried, vLid)} out of danger.",
                $"carry:{world.Tick}:{cLid}:{vLid}");
        _dirty = true;
    }

    /// <summary>
    /// Tracks knockouts: rattles the victim and nearby allies who saw them go down.
    /// </summary>
    public void KnockoutChanged(World world, in KnockoutChange change)
    {
        if (!change.Unconscious) return;
        var table = world.Characters;
        if (!table.TryResolveNext(change.Character, out int slot) || table.Cold(slot) is not { IsPlayer: true } victim) return;
        if (SquadRegistry.IsAnimal(victim)) return;

        ulong vLid = world.LastingIds.GetOrGive(change.Character).Value;
        var vProf = EnsureProfile(world, vLid, victim);
        bool recentRealFight = (_recentFight.TryGetValue(vLid, out var rf) && world.Tick - rf.Tick <= SparWindowTicks)
            || (_recentFriendlyFire.TryGetValue(vLid, out long ffTick) && world.Tick - ffTick <= SparWindowTicks);
        ulong sparPartnerLid = 0;
        if (!recentRealFight)
        {
            if (_recentSpar.TryGetValue(vLid, out var spar) && world.Tick - spar.Tick <= SparWindowTicks)
                sparPartnerLid = spar.PartnerLid;
            else if (SparringBridge.OpponentOf(change.Character) is { IsNone: false } opp
                && table.TryResolveNext(opp, out int oSlot) && table.Cold(oSlot) is { } oppCold
                && oppCold.Faction == victim.Faction)
                sparPartnerLid = world.LastingIds.GetOrGive(opp).Value;
        }
        if (sparPartnerLid != 0)
        {
            HandleSparringKnockout(world, vLid, vProf, victim, sparPartnerLid);
            return;
        }
        if (victim.InCombat) Grow(world, vLid, slot, PersonalityGrowth.Axis.Pride, -40);
        if (!vProf.HasTrait(TraitCatalog.Stalwart))
        {
            long dur = vProf.HasTrait(TraitCatalog.Cautious) ? MoodDurationTicks * 2 : MoodDurationTicks;
            SetTransientMood(vLid, MoodKind.Rattled, world.Tick + dur);
        }
        else
        {
            NoteTraitActed(vLid, TraitCatalog.Stalwart, steps: 1);
        }

        var pos = table.Next[slot].Position;
        int closestAllySlot = -1;
        float closestD2 = 120f * 120f;
        bool closestIsKin = false;
        for (int i = 0; i < table.Next.Length; i++)
        {
            if (i == slot || !table.Next[i].Alive || table.Cold(i) is not { IsPlayer: true } ally || SquadRegistry.IsAnimal(ally)) continue;
            if (ally.Faction != victim.Faction) continue;
            float d2 = Vector3.DistanceSquared(pos, table.Next[i].Position);
            if (d2 > 220f * 220f) continue;
            ulong aLid = world.LastingIds.GetOrGive(table.IdOf(i)).Value;
            EnsureProfile(world, aLid, ally);
            TryGetOrCreateBond(world, aLid, vLid)?.AddMemory(MemoryKind.SawMeFall, world.GameHours, "", strength: 3);
            _dirty = true;

            if (ally.Medical is { Dead: false, Incapacitated: false } && d2 <= 150f * 150f)
            {
                bool isKin = _kinship.Resolve(aLid, vLid).IsCloseKin
                    || _kinship.GetRomanceStage(aLid, vLid) is RomanceStage.Courting or RomanceStage.Partners or RomanceStage.Spouses;
                if ((isKin && !closestIsKin) || (isKin == closestIsKin && d2 < closestD2))
                {
                    closestIsKin = isKin;
                    closestD2 = d2;
                    closestAllySlot = i;
                }
            }
        }

        if (closestAllySlot >= 0 && table.Cold(closestAllySlot) is { } caller)
        {
            TryCombatBark(
                world,
                table.IdOf(closestAllySlot),
                closestAllySlot,
                caller,
                DialogueTopic.AllyDown,
                subjectName: DialogueName(victim, vLid), subjectIsFemale: victim.Appearance?.Female == true,
                lostLimb: false,
                subjectRank: EffectiveRank(world, victim, vProf),
                subjectLid: vLid,
                subjectIsRobot: victim.Race?.IsRobot ?? false);
        }
    }

    /// <summary>
    /// Tracks limb loss: triggers strong Grim/Rattled mood on the victim and nearby allies.
    /// </summary>
    public void LimbChanged(World world, in LimbChange change)
    {
        if (!change.Lost) return;
        var table = world.Characters;
        if (!table.TryResolveNext(change.Character, out int slot) || table.Cold(slot) is not { IsPlayer: true } victim) return;
        if (SquadRegistry.IsAnimal(victim)) return;

        ulong vLid = world.LastingIds.GetOrGive(change.Character).Value;
        var vProf = EnsureProfile(world, vLid, victim);
        SetTransientMood(vLid, MoodKind.Grim, world.Tick + MoodDurationTicks * 2);
        vProf.AcquireScar(FormativeScarKind.LimbLost, string.IsNullOrWhiteSpace(change.PartName) ? "limb" : change.PartName, world.GameHours);
        if (victim.InCombat) Grow(world, vLid, slot, PersonalityGrowth.Axis.Pride, -40);
        if (_recentFight.TryGetValue(vLid, out var limbEnemy) && world.Tick - limbEnemy.Tick <= 1800 && limbEnemy.EnemyFaction >= 0)
            RecordKinVendettaIfHarmByEnemy(world, vLid, CanonicalName(victim, vLid), limbEnemy.EnemyFaction, VendettaCause.Maimed);

        var pos = table.Next[slot].Position;
        if (ChronicleBridge.IsActive)
        {
            string limbLabel = string.IsNullOrWhiteSpace(change.PartName) ? "limb" : change.PartName;
            ChronicleBridge.RecordNotableEvent(
                world, _data, "lv_lost_limb", pos, victim.StatusTown,
                victim.Faction, victim.Faction, importance: 2,
                $"{DialogueName(victim, vLid)} lost a {limbLabel}.",
                $"limb:{world.Tick}:{vLid}");
        }
        int closestAllySlot = -1;
        float closestD2 = 140f * 140f;
        bool closestIsKin = false;
        for (int i = 0; i < table.Next.Length; i++)
        {
            if (i == slot || !table.Next[i].Alive || table.Cold(i) is not { IsPlayer: true } ally || SquadRegistry.IsAnimal(ally)) continue;
            if (ally.Faction != victim.Faction) continue;
            float d2 = Vector3.DistanceSquared(pos, table.Next[i].Position);
            if (d2 > 220f * 220f) continue;
            ulong aLid = world.LastingIds.GetOrGive(table.IdOf(i)).Value;
            var aProf = EnsureProfile(world, aLid, ally);
            if (!aProf.HasTrait(TraitCatalog.Stalwart))
            {
                long dur = aProf.HasTrait(TraitCatalog.Cautious) ? MoodDurationTicks * 2 : MoodDurationTicks;
                SetTransientMood(aLid, MoodKind.Rattled, world.Tick + dur);
            }
            TryGetOrCreateBond(world, aLid, vLid)?.AddMemory(MemoryKind.SawMeFall, world.GameHours, change.PartName, strength: 6);
            _dirty = true;

            if (ally.Medical is { Dead: false, Incapacitated: false } && d2 <= 150f * 150f)
            {
                bool isKin = _kinship.Resolve(aLid, vLid).IsCloseKin
                    || _kinship.GetRomanceStage(aLid, vLid) is RomanceStage.Courting or RomanceStage.Partners or RomanceStage.Spouses;
                if ((isKin && !closestIsKin) || (isKin == closestIsKin && d2 < closestD2))
                {
                    closestIsKin = isKin;
                    closestD2 = d2;
                    closestAllySlot = i;
                }
            }
        }

        if (closestAllySlot >= 0 && table.Cold(closestAllySlot) is { } caller)
        {
            TryCombatBark(
                world,
                table.IdOf(closestAllySlot),
                closestAllySlot,
                caller,
                DialogueTopic.AllyDown,
                subjectName: DialogueName(victim, vLid), subjectIsFemale: victim.Appearance?.Female == true,
                lostLimb: true,
                subjectRank: EffectiveRank(world, victim, vProf),
                subjectLid: vLid,
                subjectIsRobot: victim.Race?.IsRobot ?? false);
        }
    }

    /// <summary>
    /// Tracks deaths: allies who had warm regard for the deceased feel grief and share a LostMutualFriend memory.
    /// </summary>
    bool AnyBondToward(ulong lid)
    {
        foreach (var (key, _) in _bonds)
            if (key.Target == lid) return true;
        return false;
    }

    public void Died(World world, in CharacterDeath death)
    {
        if (death.Victim.IsNone) return;
        var table = world.Characters;
        if (!table.TryResolveNext(death.Victim, out int slot) || table.Cold(slot) is not { LastingId.IsNone: false } deadCold) return;

        ulong deadLid = deadCold.LastingId.Value;
        string canonicalDeadName = CanonicalName(deadCold, deadLid);
        string spokenDeadName = DialogueName(deadCold, deadLid);
        if (!string.IsNullOrWhiteSpace(deadCold.Name))
            _knownNames[deadLid] = deadCold.Name;
        // Held as fallen: anyone with family or a partner, and anyone somebody holds a bond toward (the window can hide them).
        if (_kinship.HasAnyKinOrPartnerLink(deadLid) || AnyBondToward(deadLid))
            _kinship.MarkDeceased(deadLid);
        if (_recentFight.TryGetValue(deadLid, out var deathEnemy) && world.Tick - deathEnemy.Tick <= 1800 && deathEnemy.EnemyFaction >= 0)
            RecordKinVendettaIfHarmByEnemy(world, deadLid, canonicalDeadName, deathEnemy.EnemyFaction, VendettaCause.Killed);

        var mourners = new List<(ulong Lid, CharacterId Id, int Slot, CharacterCold Cold)>();
        var mournerSet = new HashSet<ulong>();
        var bereavedKinSet = new HashSet<ulong>();

        // Put surviving close kin and romantic partners first in the mourning queue so they lead the grief exchange.
        var kinRels = _kinship.AllRelativesOf(deadLid);
        for (int ki = 0; ki < kinRels.Count; ki++)
        {
            ulong kLid = kinRels[ki].TargetId;
            var kc = world.LastingIds.Find(new LastingId(kLid));
            if (kc.IsNone || !table.TryResolveNext(kc, out int ks) || !table.Next[ks].Alive || table.Cold(ks) is not { } kcold) continue;
            if (!mournerSet.Add(kLid)) continue;
            bereavedKinSet.Add(kLid);
            SetTransientMood(kLid, MoodKind.Grim, world.Tick + MoodDurationTicks * 5);
            mourners.Add((kLid, kc, ks, kcold));
        }
        foreach (ulong pLid in new[] { _kinship.GetActivePartnerOrSpouse(deadLid), _kinship.GetCourtingTarget(deadLid) })
        {
            if (pLid != 0 && mournerSet.Add(pLid))
            {
                var pc = world.LastingIds.Find(new LastingId(pLid));
                if (!pc.IsNone && table.TryResolveNext(pc, out int ps) && table.Next[ps].Alive && table.Cold(ps) is { } pcold)
                {
                    bereavedKinSet.Add(pLid);
                    SetTransientMood(pLid, MoodKind.Grim, world.Tick + MoodDurationTicks * 5);
                    mourners.Add((pLid, pc, ps, pcold));
                }
            }
        }

        foreach (var ((obs, tgt), bond) in _bonds)
        {
            if (tgt != deadLid || (bond.Warmth < 10 && bond.Trust < 15 && bond.Respect < 20)) continue;
            if (!mournerSet.Add(obs)) continue;
            var oc = world.LastingIds.Find(new LastingId(obs));
            if (oc.IsNone || !table.TryResolveNext(oc, out int os) || !table.Next[os].Alive || table.Cold(os) is not { } ocold) continue;
            SetTransientMood(obs, MoodKind.Grim, world.Tick + MoodDurationTicks * 3);
            mourners.Add((obs, oc, os, ocold));
        }

        // The player's mourners harden (after the walk over the bonds: growth can add bonds of its own).
        foreach (var m in mourners)
            if (m.Cold.IsPlayer) Grow(world, m.Lid, m.Slot, PersonalityGrowth.Axis.Warmth, -50);

        for (int i = 0; i < mourners.Count; i++)
            for (int j = i + 1; j < mourners.Count; j++)
            {
                var memI = bereavedKinSet.Contains(mourners[i].Lid) ? MemoryKind.FallenKin : MemoryKind.LostMutualFriend;
                var memJ = bereavedKinSet.Contains(mourners[j].Lid) ? MemoryKind.FallenKin : MemoryKind.LostMutualFriend;
                TryGetOrCreateBond(world, mourners[i].Lid, mourners[j].Lid)?.AddMemory(memI, world.GameHours, canonicalDeadName, strength: memI == MemoryKind.FallenKin ? 9 : 7);
                TryGetOrCreateBond(world, mourners[j].Lid, mourners[i].Lid)?.AddMemory(memJ, world.GameHours, canonicalDeadName, strength: memJ == MemoryKind.FallenKin ? 9 : 7);
            }

        if (mourners.Count > 0)
        {
            if (ChronicleBridge.IsActive)
            {
                string allyWord = mourners.Count == 1 ? "ally" : "allies";
                ChronicleBridge.RecordNotableEvent(
                    world, _data, "lv_mourning", table.Next[slot].Position, deadCold.StatusTown,
                    deadCold.Faction, deadCold.Faction, importance: 2,
                    $"{spokenDeadName} died, mourned by {mourners.Count} {allyWord}.",
                    $"death:{world.Tick}:{deadLid}");
            }
            StartGroupExchange(world, mourners[0].Id, mourners[0].Slot, mourners[0].Cold, DialogueTopic.Grief, force: false, deadName: spokenDeadName,
                deadIsFemale: deadCold.Appearance?.Female == true);
        }
        _dirty = true;
    }

    /// <summary>
    /// Tracks entering a bed or leaving a cage (for PutMeToBed and FreedFromCage memories).
    /// </summary>
    public void HeldStateChanged(World world, in HeldStateChange change)
    {
        var table = world.Characters;
        if (!table.TryResolveNext(change.Character, out int slot) || table.Cold(slot) is not { IsPlayer: true } target) return;
        if (SquadRegistry.IsAnimal(target)) return;

        if (change.After == HeldState.Bed && change.Before != HeldState.Bed)
        {
            ulong tLid = world.LastingIds.GetOrGive(change.Character).Value;
            if (_recentCarrier.TryGetValue(tLid, out var rc) && rc.CarrierLid != tLid && world.Tick - rc.Tick <= 360)
            {
                _recentCarrier.Remove(tLid);
                EnsureProfile(world, tLid, target);
                if (TryGetOrCreateBond(world, tLid, rc.CarrierLid) is { } bond)
                {
                    bond.ApplySignal(SignalClass.Costly, dWarmth: 5, dTrust: 6, dRespect: 3, world.GameHours,
                        graceWarmth: 8, graceTrust: 10, graceRespect: 4, signalTag: 19, mods: ModsFor(world, tLid, rc.CarrierLid));
                    bond.AddMemory(MemoryKind.PutMeToBed, world.GameHours, "", strength: 5);
                }
                _dirty = true;
            }
            return;
        }

        if (change.Before == HeldState.Imprisoned && change.After == HeldState.None)
        {
            ulong tLid = world.LastingIds.GetOrGive(change.Character).Value;
            var pos = table.Next[slot].Position;
            for (int i = 0; i < table.Next.Length; i++)
            {
                if (i == slot || !table.Next[i].Alive || table.Cold(i) is not { IsPlayer: true } helper || SquadRegistry.IsAnimal(helper)) continue;
                if (helper.Faction != target.Faction) continue;
                if (Vector3.DistanceSquared(pos, table.Next[i].Position) > 70f * 70f) continue;
                ulong hLid = world.LastingIds.GetOrGive(table.IdOf(i)).Value;
                EnsureProfile(world, tLid, target);
                EnsureProfile(world, hLid, helper);
                if (TryGetOrCreateBond(world, tLid, hLid) is { } bond)
                {
                    bond.ApplySignal(SignalClass.Costly, dWarmth: 10, dTrust: 12, dRespect: 8, world.GameHours,
                        graceWarmth: 18, graceTrust: 20, graceRespect: 10, signalTag: 14, mods: ModsFor(world, tLid, hLid));
                    bond.AddMemory(MemoryKind.FreedFromCage, world.GameHours, "", strength: 8);
                }
                if (ChronicleBridge.IsActive)
                    ChronicleBridge.RecordNotableEvent(
                        world, _data, "lv_freed_cage", pos, target.StatusTown,
                        helper.Faction, target.Faction, importance: 2,
                        $"{DialogueName(helper, hLid)} freed {DialogueName(target, tLid)} from a cage.",
                        $"cage:{world.Tick}:{hLid}:{tLid}");
                _dirty = true;
                break;
            }
        }
    }

    /// <summary>
    /// Tracks witnessed crimes: witnesses lose Trust and Respect toward the culprit and may voice a CrimeReaction.
    /// </summary>
    public void CrimeNoted(World world, in CrimeEvent crime)
    {
        if (crime.Kind != CrimeEventKind.Witnessed || crime.Witness.IsNone || crime.Culprit.IsNone || crime.Witness == crime.Culprit)
            return;
        var table = world.Characters;
        if (!table.TryResolveNext(crime.Witness, out int wSlot) || !table.TryResolveNext(crime.Culprit, out int cSlot)) return;
        if (table.Cold(wSlot) is not { } witness || table.Cold(cSlot) is not { } culprit) return;
        if (SquadRegistry.IsAnimal(witness) || SquadRegistry.IsAnimal(culprit)) return;

        ulong wLid = world.LastingIds.GetOrGive(crime.Witness).Value;
        ulong cLid = world.LastingIds.GetOrGive(crime.Culprit).Value;
        var wProf = EnsureProfile(world, wLid, witness);
        EnsureProfile(world, cLid, culprit);

        int dw = -8, dt = -15, dr = -10;
        if (wProf.HasTrait(TraitCatalog.Corrupt))
        {
            dw = -2; dt = -4; dr = 0; // Corrupt characters shrug off minor crimes without Respect loss.
        }
        else if (wProf.HasTrait(TraitCatalog.Upright) || wProf.HasTrait(TraitCatalog.Snitch))
        {
            dw = -12; dt = -20; dr = -14;
            if (wProf.HasTrait(TraitCatalog.Upright)) NoteTraitActed(wLid, TraitCatalog.Upright, steps: 1);
            if (wProf.HasTrait(TraitCatalog.Snitch)) NoteTraitActed(wLid, TraitCatalog.Snitch, steps: 1);
        }

        if (TryGetOrCreateBond(world, wLid, cLid) is { } bond)
        {
            bond.ApplySignal(SignalClass.Costly, dWarmth: dw, dTrust: dt, dRespect: dr, world.GameHours, signalTag: 15, mods: ModsFor(world, wLid, cLid));
            bond.AddMemory(MemoryKind.WitnessedCrime, world.GameHours, crime.Code.ToString(), strength: 6);
        }
        if (ChronicleBridge.IsActive)
            ChronicleBridge.RecordNotableEvent(
                world, _data, "lv_witnessed_crime", table.Next[wSlot].Position, witness.StatusTown,
                witness.Faction, culprit.Faction, importance: 1,
                $"{DialogueName(witness, wLid)} caught {DialogueName(culprit, cLid)} committing a crime ({crime.Code}).",
                $"crime:{world.Tick}:{wLid}:{cLid}");

        // Gossip witnesses spread a mild distrust ripple to nearby allies in earshot.
        if (wProf.HasTrait(TraitCatalog.Gossip))
        {
            NoteTraitActed(wLid, TraitCatalog.Gossip, steps: 1);
            var wPos = table.Next[wSlot].Position;
            for (int i = 0; i < table.Next.Length; i++)
            {
                if (i == wSlot || i == cSlot || !table.Next[i].Alive || table.Cold(i) is not { IsPlayer: true } listener || SquadRegistry.IsAnimal(listener))
                    continue;
                if (Vector3.DistanceSquared(wPos, table.Next[i].Position) > 140f * 140f) continue;
                ulong lLid = world.LastingIds.GetOrGive(table.IdOf(i)).Value;
                if (lLid == wLid || lLid == cLid) continue;
                EnsureProfile(world, lLid, listener);
                TryGetOrCreateBond(world, lLid, cLid)?.ApplySignal(SignalClass.Cheap, dWarmth: -2, dTrust: -3, dRespect: -1, world.GameHours, signalTag: 18, mods: ModsFor(world, lLid, cLid));
            }
        }
        _dirty = true;

        StartGroupExchange(world, crime.Witness, wSlot, witness, DialogueTopic.CrimeReaction, force: false, primaryListener: crime.Culprit,
            crime: DialogueTokens.KindOf(crime.Code));
    }

    /// <summary>
    /// Tracks trades between characters: nudges Warmth/Trust slightly and records TradedTogether.
    /// </summary>
    public void Traded(World world, in TradeSale sale)
    {
        if (sale.Buyback || sale.Buyer.Character.IsNone || sale.Seller.Character.IsNone || sale.Buyer.Character == sale.Seller.Character)
            return;
        var table = world.Characters;
        if (!table.TryResolveNext(sale.Buyer.Character, out int bSlot) || !table.TryResolveNext(sale.Seller.Character, out int sSlot)) return;
        if (table.Cold(bSlot) is not { } buyer || table.Cold(sSlot) is not { } seller) return;
        if (SquadRegistry.IsAnimal(buyer) || SquadRegistry.IsAnimal(seller)) return;

        ulong bLid = world.LastingIds.GetOrGive(sale.Buyer.Character).Value;
        ulong sLid = world.LastingIds.GetOrGive(sale.Seller.Character).Value;
        if (TryGetOrCreateBond(world, bLid, sLid) is not { } tb1 || TryGetOrCreateBond(world, sLid, bLid) is not { } tb2)
            return;
        EnsureProfile(world, bLid, buyer);
        EnsureProfile(world, sLid, seller);

        tb1.ApplySignal(SignalClass.Cheap, 1, 1, 0, world.GameHours, signalTag: 1, mods: ModsFor(world, bLid, sLid));
        tb1.AddMemory(MemoryKind.TradedTogether, world.GameHours, "", strength: 1);
        tb2.ApplySignal(SignalClass.Cheap, 1, 1, 0, world.GameHours, signalTag: 1, mods: ModsFor(world, sLid, bLid));
        tb2.AddMemory(MemoryKind.TradedTogether, world.GameHours, "", strength: 1);
        _dirty = true;
    }

    /// <summary>
    /// Tracks new recruits joining the player's faction: profiles them and seeds initial RecruitedTogether memories with nearby squadmates.
    /// </summary>
    public void RecruitChanged(World world, in RecruitChange change)
    {
        var table = world.Characters;
        if (!table.TryResolveNext(change.Character, out int slot) || table.Cold(slot) is not { } recruit || SquadRegistry.IsAnimal(recruit))
            return;

        if (!change.Joined)
        {
            if (recruit.Medical is { Dead: true }) return;
            ulong depLid = world.LastingIds.GetOrGive(change.Character).Value;
            string depName = CanonicalName(recruit, depLid);
            if (!string.IsNullOrWhiteSpace(recruit.Name))
            {
                _knownNames[depLid] = depName;
                _knownSex[depLid] = ResolveKinSexOf(recruit);
                RecordPersonDeparted(world, depLid, depName, departedFaction: recruit.Faction);
            }
            return;
        }

        ulong rLid = world.LastingIds.GetOrGive(change.Character).Value;
        EnsureProfile(world, rLid, recruit);
        SetTransientMood(rLid, MoodKind.Buoyant, world.Tick + MoodDurationTicks);

        var pos = table.Next[slot].Position;
        for (int i = 0; i < table.Next.Length; i++)
        {
            if (i == slot || !table.Next[i].Alive || table.Cold(i) is not { IsPlayer: true } mate || SquadRegistry.IsAnimal(mate)) continue;
            if (mate.Faction != recruit.Faction) continue;
            if (Vector3.DistanceSquared(pos, table.Next[i].Position) > 150f * 150f) continue;
            ulong mLid = world.LastingIds.GetOrGive(table.IdOf(i)).Value;
            var mProf = EnsureProfile(world, mLid, mate);
            int welcomeBonus = (mProf.HasTrait(TraitCatalog.Recruiter) || mProf.HasTrait(TraitCatalog.FastFriend)) ? 3 : 0;
            if (mProf.HasTrait(TraitCatalog.Recruiter)) NoteTraitActed(mLid, TraitCatalog.Recruiter, steps: 1);
            if (mProf.HasTrait(TraitCatalog.FastFriend)) NoteTraitActed(mLid, TraitCatalog.FastFriend, steps: 1);

            if (TryGetOrCreateBond(world, rLid, mLid) is { } rb1)
            {
                var mods1 = ModsFor(world, rLid, mLid);
                int rw1 = mods1.ClashScore > 0 ? -2 : (mods1.ObserverCold || mods1.Loner || mods1.Paranoid || mods1.Cynical ? 0 : 2 + welcomeBonus);
                int rt1 = mods1.ClashScore > 0 ? -1 : 1;
                rb1.ApplySignal(SignalClass.Costly, rw1, rt1, mods1.ClashScore > 0 ? 0 : 1, world.GameHours, graceWarmth: rw1 > 0 ? 4 : 0, signalTag: 16, mods: mods1);
                rb1.AddMemory(MemoryKind.RecruitedTogether, world.GameHours, "", strength: 3);
            }
            if (TryGetOrCreateBond(world, mLid, rLid) is { } rb2)
            {
                var mods2 = ModsFor(world, mLid, rLid);
                int rw2 = mods2.ClashScore > 0 ? -2 : (mods2.ObserverCold || mods2.Loner || mods2.Paranoid || mods2.Cynical ? 0 : 2 + welcomeBonus);
                int rt2 = mods2.ClashScore > 0 ? -1 : 1;
                rb2.ApplySignal(SignalClass.Costly, rw2, rt2, mods2.ClashScore > 0 ? 0 : 1, world.GameHours, graceWarmth: rw2 > 0 ? 4 : 0, signalTag: 16, mods: mods2);
                rb2.AddMemory(MemoryKind.RecruitedTogether, world.GameHours, "", strength: 3);
            }
        }
        _dirty = true;
    }

    /// <summary>
    /// Handles an intentional same-faction melee strike from a sparring mod: skips friendly-fire penalties and applies a
    /// personality-driven respect and warmth signal on a pair cooldown.
    /// </summary>
    void HandleSparringHit(World world, ulong aLid, CharacterCold attacker, ulong vLid, CharacterCold victim)
    {
        _recentSpar[aLid] = (vLid, world.Tick);
        _recentSpar[vLid] = (aLid, world.Tick);

        var pairKey = aLid < vLid ? (aLid, vLid) : (vLid, aLid);
        if (_recentSparCredit.TryGetValue(pairKey, out long prevTick) && world.Tick - prevTick < SparCreditCooldownTicks)
            return;
        _recentSparCredit[pairKey] = world.Tick;

        var aProf = EnsureProfile(world, aLid, attacker);
        var vProf = EnsureProfile(world, vLid, victim);

        if (TryGetOrCreateBond(world, vLid, aLid) is { } vBond)
        {
            var vMods = ModsFor(world, vLid, aLid);
            var (dw, dr, gw, gr) = SparringSignalFor(vProf, victim.Personality, in vMods, wasVictim: true);
            if (dw != 0 || dr != 0 || gw != 0 || gr != 0)
                vBond.ApplySignal(SignalClass.Costly, dWarmth: dw, dTrust: 0, dRespect: dr, world.GameHours,
                    graceWarmth: gw, graceRespect: gr, signalTag: 22, mods: vMods);
        }

        if (TryGetOrCreateBond(world, aLid, vLid) is { } aBond)
        {
            var aMods = ModsFor(world, aLid, vLid);
            var (dw, dr, gw, gr) = SparringSignalFor(aProf, attacker.Personality, in aMods, wasVictim: false);
            if (dw != 0 || dr != 0 || gw != 0 || gr != 0)
                aBond.ApplySignal(SignalClass.Costly, dWarmth: dw, dTrust: 0, dRespect: dr, world.GameHours,
                    graceWarmth: gw, graceRespect: gr, signalTag: 22, mods: aMods);
        }

        if (aProf.HasTrait(TraitCatalog.Stalwart)) NoteTraitActed(aLid, TraitCatalog.Stalwart, steps: 1);
        if (vProf.HasTrait(TraitCatalog.Stalwart)) NoteTraitActed(vLid, TraitCatalog.Stalwart, steps: 1);
        if (aProf.HasTrait(TraitCatalog.Hardy)) NoteTraitActed(aLid, TraitCatalog.Hardy, steps: 1);
        if (vProf.HasTrait(TraitCatalog.Hardy)) NoteTraitActed(vLid, TraitCatalog.Hardy, steps: 1);
        _dirty = true;
    }

    /// <summary>
    /// Handles a knockout that immediately followed a sparring exchange: avoids battle trauma and Rattled mood,
    /// applying a personality-appropriate sparring reaction toward the sparring partner instead.
    /// </summary>
    void HandleSparringKnockout(World world, ulong vLid, PersonalityProfile vProf, CharacterCold victim, ulong partnerLid)
    {
        if (partnerLid == 0 || partnerLid == vLid) return;
        if (TryGetOrCreateBond(world, vLid, partnerLid) is not { } bond) return;

        var mods = ModsFor(world, vLid, partnerLid);
        var (dw, dr, gw, gr) = SparringKnockoutSignalFor(vProf, victim.Personality, in mods);
        if (dw != 0 || dr != 0 || gw != 0 || gr != 0)
        {
            bond.ApplySignal(SignalClass.Costly, dWarmth: dw, dTrust: 0, dRespect: dr, world.GameHours,
                graceWarmth: gw, graceRespect: gr, signalTag: 23, mods: mods);
            _dirty = true;
        }
    }

    /// <summary>
    /// Computes directional bond adjustments for one participant in a sparring exchange based on stock personality,
    /// traits, temperament axes, and whether they were struck or landed the blow. Never destroys permanent trust.
    /// </summary>
    internal static (int dWarmth, int dRespect, int graceWarmth, int graceRespect) SparringSignalFor(
        PersonalityProfile self, int stockPersonality, in SocialSignalModifiers mods, bool wasVictim)
    {
        bool eager = stockPersonality is StockPersonality.Brave or StockPersonality.Honorable
            || self.HasTrait(TraitCatalog.Stalwart)
            || self.HasTrait(TraitCatalog.Hardy)
            || self.HasTrait(TraitCatalog.Workhorse)
            || self.Boldness >= 20;

        bool reluctant = stockPersonality is StockPersonality.Fearful or StockPersonality.Kind
            || self.HasTrait(TraitCatalog.Cautious)
            || self.HasTrait(TraitCatalog.SoftHearted)
            || self.HasTrait(TraitCatalog.Peacemaker)
            || self.HasTrait(TraitCatalog.Idler)
            || self.Boldness <= -20;

        bool proud = stockPersonality is StockPersonality.Cruel or StockPersonality.Maniacal
            || self.HasTrait(TraitCatalog.GrudgeHolder)
            || self.HasTrait(TraitCatalog.Troublemaker)
            || self.Pride >= 35;

        bool coldOrClash = mods.ObserverCold || mods.ClashScore > 0;

        if (eager && !reluctant)
        {
            if (proud && wasVictim) return (0, 2, -1, 3);
            return (coldOrClash ? 0 : 1, 2, coldOrClash ? 0 : 2, 3);
        }

        if (reluctant)
        {
            if (self.HasTrait(TraitCatalog.Loyal) || self.HasTrait(TraitCatalog.Deferential))
                return (0, 1, 0, 1);
            return (0, 0, wasVictim ? -2 : -1, 1);
        }

        if (proud)
            return (0, 1, wasVictim ? -2 : (coldOrClash ? 0 : 1), 2);

        return (0, 1, coldOrClash ? 0 : 1, 1);
    }

    /// <summary>
    /// Computes the victim's bond adjustment toward their sparring partner after being knocked out in sparring.
    /// </summary>
    internal static (int dWarmth, int dRespect, int graceWarmth, int graceRespect) SparringKnockoutSignalFor(
        PersonalityProfile self, int stockPersonality, in SocialSignalModifiers mods)
    {
        bool proud = stockPersonality is StockPersonality.Cruel or StockPersonality.Maniacal
            || self.HasTrait(TraitCatalog.GrudgeHolder)
            || self.HasTrait(TraitCatalog.Troublemaker)
            || self.Pride >= 30;

        bool eager = stockPersonality is StockPersonality.Brave or StockPersonality.Honorable
            || self.HasTrait(TraitCatalog.Stalwart)
            || self.HasTrait(TraitCatalog.Hardy)
            || self.Boldness >= 20;

        bool reluctant = stockPersonality is StockPersonality.Fearful or StockPersonality.Kind
            || self.HasTrait(TraitCatalog.Cautious)
            || self.HasTrait(TraitCatalog.SoftHearted)
            || self.HasTrait(TraitCatalog.Peacemaker)
            || self.Boldness <= -20;

        if (proud) return (0, 1, -4, 2);
        if (eager && !reluctant) return (0, 2, mods.ObserverCold || mods.ClashScore > 0 ? 0 : 1, 3);
        if (reluctant) return (0, 0, -3, 0);
        return (0, 1, -1, 1);
    }
}
