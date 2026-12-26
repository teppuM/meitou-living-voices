using System.IO;
using System.Reflection;
using Meitou.Modding;
using Meitou.Simulation;
using Meitou.Simulation.Network;
using Meitou.Simulation.Player;

namespace LivingVoices;

/// <summary>
/// Multiplayer (MeitouClient 0.27.1 and newer; this assembly is loaded only there, through <see cref="NetPlay"/>): the mod's commands cross from a player's machine to the server through registered codecs, each checked so a
/// player can only touch characters of their own faction, and the inspector's view crosses from the server to every player
/// as a snapshot extra (a replica runs no mod systems, so without it a joined player's inspector would stay empty).
/// </summary>
internal static class LivingVoicesNet
{
    static readonly Func<PlayerSeat, bool>? s_seatControlNpcs = BuildBoolGetter<PlayerSeat>("ControlNpcs");
    static readonly Func<SeatView, bool>? s_viewerControlNpcs = BuildBoolGetter<SeatView>("ControlNpcs");

    static Func<T, bool>? BuildBoolGetter<T>(string propName) where T : class
    {
        var prop = typeof(T).GetProperty(propName, BindingFlags.Public | BindingFlags.Instance);
        if (prop is null || prop.PropertyType != typeof(bool) || prop.GetMethod is not { } getter) return null;
        try { return (Func<T, bool>)Delegate.CreateDelegate(typeof(Func<T, bool>), getter); }
        catch { return null; }
    }

    static bool HasAdminControlNpcs(PlayerSeat seat) => s_seatControlNpcs?.Invoke(seat) ?? false;
    static bool HasAdminControlNpcs(SeatView viewer) => s_viewerControlNpcs?.Invoke(viewer) ?? false;

    public static void Register(ModContext context)
    {
        // Each check also refuses values no interface of the mod sends (an unknown topic, memory kind, rank or trait, an
        // over-long memory note), so a modified client cannot put them into the server's saved state.
        context.RegisterCommand("trigger-banter", new TriggerBanterCodec(),
            (w, c) => Enum.IsDefined(c.Topic) && MayTouch(w, c, c.Speaker));
        context.RegisterCommand("adjust-regard", new AdjustRegardCodec(),
            (w, c) => MayEditPair(w, c, c.ObserverId, c.TargetId));
        context.RegisterCommand("add-memory", new AddMemoryCodec(),
            (w, c) => Enum.IsDefined(c.Kind) && (c.Detail?.Length ?? 0) <= NetPlay.MaxMemoryDetail && MayEditPair(w, c, c.ObserverId, c.TargetId));
        context.RegisterCommand("reveal-all", new RevealAllCodec(), (w, c) => MayTouchWholeFaction(w, c, -1));
        context.RegisterCommand("reveal-character", new RevealCharacterCodec(), (w, c) => MayTouch(w, c, c.LastingId));
        context.RegisterCommand("set-trait", new SetTraitCodec(),
            (w, c) => TraitCatalog.Find(c.TraitId ?? "") is not null && MayTouch(w, c, c.Character));
        context.RegisterCommand("set-rank", new SetRankCodec(),
            (w, c) => Enum.IsDefined(c.Rank) && (c.LastingId != 0 ? MayTouch(w, c, c.LastingId) : MayTouch(w, c, c.Character)));
        context.RegisterCommand("set-faction-base-rank", new SetFactionBaseRankCodec(),
            (w, c) => Enum.IsDefined(c.Rank) && MayTouchWholeFaction(w, c, c.Faction));
        context.RegisterCommand("set-squad-base-rank", new SetSquadBaseRankCodec(),
            (w, c) => Enum.IsDefined(c.Rank) && MayTouchSquad(w, c, c.SquadId));
        context.RegisterCommand("apply-preset-migration", new ApplyPresetMigrationCodec(),
            (w, c) => IsHostOrPrimaryOwner(w, c));
        context.RegisterCommand("clear-monikers", new ClearMonikersCodec(),
            (w, c) => MayTouchWholeFaction(w, c, -1));
        context.RegisterCommand("set-kin-link", new SetKinLinkCodec(),
            (w, c) => Enum.IsDefined(c.Action) && MayEditPair(w, c, c.ActorId, c.TargetId));
        context.RegisterCommand("remove-kin-link", new RemoveKinLinkCodec(),
            (w, c) => MayEditPair(w, c, c.ActorId, c.TargetId, PairRemovalKind.SeverLinkOrUnloaded));
        context.RegisterCommand("set-romance-mode", new SetRomanceModeCodec(),
            (w, c) => Enum.IsDefined(c.Mode) && IsHostOrPrimaryOwner(w, c));
        context.RegisterCommand("set-romance-pref", new SetRomancePrefCodec(),
            (w, c) => Enum.IsDefined(c.Preference) && c.LastingId != 0 && MayTouch(w, c, c.LastingId));
        context.RegisterCommand("romance-action", new RomanceActionCodec(),
            (w, c) => Enum.IsDefined(c.Action)
                && MayEditPair(w, c, c.ActorId, c.TargetId,
                    c.Action is RomanceCommandKind.CoolOff or RomanceCommandKind.BreakApart
                        ? PairRemovalKind.SeverLinkOrUnloaded
                        : PairRemovalKind.None));
        context.RegisterCommand("set-bond-preset", new SetBondPresetCodec(),
            (w, c) => Enum.IsDefined(c.Preset)
                && MayEditPair(w, c, c.ActorId, c.TargetId,
                    c.Preset == BondPresetKind.NeutralAcquaintances
                        ? PairRemovalKind.UnloadedTargetOnly
                        : PairRemovalKind.None));
        context.RegisterSnapshotExtra("view", new ViewCodec());
    }

    enum PairRemovalKind : byte
    {
        None = 0,
        UnloadedTargetOnly = 1,
        SeverLinkOrUnloaded = 2,
    }

    readonly record struct ViewerFlags(int Faction, bool IsHost, bool IsPrimaryOwner, bool LeadsFaction, bool ControlsNpcs);

    static ViewerFlags InspectViewer(WorldSnapshot snapshot)
    {
        var viewer = snapshot.Viewer;
        int seatId = viewer.SeatId;
        int faction = viewer.Faction;
        bool ctrlNpcs = seatId == 0 || HasAdminControlNpcs(viewer);
        bool isOwner = seatId == 0;
        bool leads = ctrlNpcs;
        if (seatId > 0)
        {
            var players = snapshot.Players;
            for (int i = 0; i < players.Count; i++)
            {
                if (players[i].Seat == seatId)
                {
                    isOwner = players[i].Role == FactionRole.Owner;
                    leads = ctrlNpcs || players[i].Role != FactionRole.Member;
                    break;
                }
            }
        }
        bool isPrimaryFac = false;
        var hfs = snapshot.HumanFactions;
        if (hfs.Count == 0)
        {
            isPrimaryFac = seatId == 0;
        }
        else
        {
            for (int i = 0; i < hfs.Count; i++)
            {
                if (!hfs[i].Clan)
                {
                    isPrimaryFac = faction >= 0 && faction == hfs[i].Index;
                    break;
                }
            }
        }
        bool isPrimaryOwner = seatId == 0 || (isOwner && isPrimaryFac);
        bool isHost = ctrlNpcs || isPrimaryOwner;
        return new ViewerFlags(faction, isHost, isPrimaryOwner, leads, ctrlNpcs);
    }

    /// <summary>
    /// Takes the server's view from a replica's snapshot, so the inspector, the character panel lines, the chatter log and the
    /// console show what the server knows. A view this machine's own world published is left alone (the system set it already).
    /// </summary>
    public static void PickUp(WorldSnapshot? snapshot)
    {
        if (snapshot is null) return;
        var flags = InspectViewer(snapshot);
        bool isJoinedClient = snapshot.Viewer.SeatId > 0;
        if (isJoinedClient && snapshot.Epoch != s_lastRemoteEpoch)
        {
            s_lastRemoteEpoch = snapshot.Epoch;
            s_lastPicked = null;
            s_tookOnce = false;
            s_framesWithout = 0;
        }

        var extras = snapshot.Extras;
        for (int i = 0; i < extras.Count; i++)
        {
            if (extras[i] is not LivingVoicesView view) continue;
            if (!view.Remote) return; // this machine's own world published it, and its system set the view already
            var shown = flags.IsHost || view.PendingMigration is null ? view : view with { PendingMigration = null };
            Take(shown, view, flags, "the snapshot's extras");
            return;
        }
        // The engine documents filling a replica's Extras from the blobs, but does not do it yet (its Decode has no caller), so
        // read the blob here. A blob that has not changed keeps its byte array, so a frame costs one comparison.
        var blobs = snapshot.ModExtras;
        for (int i = 0; i < blobs.Count; i++)
        {
            if (blobs[i] is not { Key: ViewKey } blob) continue;
            if (ReferenceEquals(blob.Payload, s_lastPicked) && flags == s_lastFlags) return;
            LivingVoicesView decoded;
            try
            {
                using var reader = new BinaryReader(new MemoryStream(blob.Payload), System.Text.Encoding.UTF8);
                decoded = s_codec.Read(reader);
            }
            catch (Exception e) when (e is IOException or InvalidDataException or ArgumentException)
            {
                if (!s_readFailed) LivingVoicesSystem.Context?.Log($"[LivingVoices] Could not read the server's view: {e.Message}");
                s_readFailed = true;
                s_lastPicked = blob.Payload;
                return;
            }
            var shownBlob = flags.IsHost || decoded.PendingMigration is null ? decoded : decoded with { PendingMigration = null };
            Take(shownBlob, blob.Payload, flags, "the snapshot's mod blobs");
            return;
        }
        if (isJoinedClient && (!LivingVoicesSystem.View.Remote || !s_tookOnce))
        {
            // Before the server's first LivingVoicesView blob arrives, immediately mark View as a remote placeholder so no stale
            // single-player view or default ViewerIsHost=true flag leaks into UI or host-settings sync.
            if (!LivingVoicesSystem.View.Remote || flags != s_lastFlags)
            {
                s_lastFlags = flags;
                LivingVoicesSystem.View = LivingVoicesView.Empty with
                {
                    Remote = true,
                    HasServerView = false,
                    ViewerFaction = flags.Faction,
                    ViewerIsHost = flags.IsHost,
                    ViewerIsPrimaryOwner = flags.IsPrimaryOwner,
                    ViewerLeadsFaction = flags.LeadsFaction,
                    ViewerControlsNpcs = flags.ControlsNpcs,
                };
            }
        }
        // A joined game (no world of its own running the mod) that has seen no view for a while says what its snapshots hold.
        if (!s_tookOnce && isJoinedClient && ++s_framesWithout == 600)
        {
            var keys = new List<string>(blobs.Count);
            for (int i = 0; i < blobs.Count; i++) keys.Add(blobs[i].Key);
            LivingVoicesSystem.Context?.Log($"[LivingVoices] No view from the server after 600 frames: {extras.Count} extras, {blobs.Count} mod blobs ({string.Join(", ", keys)}).");
        }
    }

    static int s_framesWithout;
    static long s_lastRemoteEpoch = long.MinValue;

    const string ViewKey = LivingVoicesSystem.ModId + ":view";
    static readonly ViewCodec s_codec = new();
    static object? s_lastPicked;
    static ViewerFlags s_lastFlags = new(int.MinValue, false, false, false, false);
    static bool s_readFailed, s_tookOnce;
    static string? s_lastFrom;

    static void Take(LivingVoicesView view, object source, ViewerFlags flags, string from)
    {
        if (ReferenceEquals(source, s_lastPicked) && flags == s_lastFlags) return;
        s_lastPicked = source;
        s_lastFlags = flags;
        var tagged = view with
        {
            HasServerView = true,
            ViewerFaction = flags.Faction,
            ViewerIsHost = flags.IsHost,
            ViewerIsPrimaryOwner = flags.IsPrimaryOwner,
            ViewerLeadsFaction = flags.LeadsFaction,
            ViewerControlsNpcs = flags.ControlsNpcs,
        };
        LivingVoicesSystem.View = NetPlay.OwnChatter(tagged, flags.Faction);
        s_tookOnce = true;
        // Logged when the source changes (the first frames may come before the engine decodes the extras), so the log says which one a game uses.
        if (from != s_lastFrom)
        {
            s_lastFrom = from;
            LivingVoicesSystem.Context?.Log($"[LivingVoices] Took the server's view from {from}: {view.ProfileCount} profiles, {view.ChatterLog.Count} chatter lines.");
        }
    }

    static PlayerSeat? SeatOf(World world, SimCommand command) => world.Players.SeatOf(command);

    /// <summary>
    /// True when <paramref name="command"/> comes from local seat 0, an admin seat with <c>ControlNpcs</c>, or the <c>Owner</c> of the primary host faction
    /// (on a dedicated/hosted server, the host joins as seat 1+ as Owner of Factions[0], distinct from promoted Co-op Leaders).
    /// </summary>
    static bool IsHostOrPrimaryOwner(World world, SimCommand command)
    {
        if (SeatOf(world, command) is not { } seat) return false;
        if (seat.Id == 0 || HasAdminControlNpcs(seat)) return true;
        return world.Players.Factions.Count > 0
            && seat.Faction == world.Players.Factions[0]
            && seat.Faction.Roles.Owner == seat.MemberKey;
    }

    /// <summary>
    /// Whether the command's sender may change <paramref name="character"/>: seat 0 / admin with ControlNpcs any character, primary host owner any character of
    /// their own faction or non-clan world NPCs (never rival human clans), every other player one of their own faction's in a squad they control (or an independent town squad).
    /// </summary>
    static bool MayTouch(World world, SimCommand command, CharacterId character)
    {
        if (SeatOf(world, command) is not { } seat) return false;
        if (seat.Id == 0 || HasAdminControlNpcs(seat)) return true;
        var table = world.Characters;
        if (character.IsNone || !table.TryResolveNext(character, out int slot) || table.Cold(slot) is not { } cold) return false;
        var side = SideOf(world, cold);
        if (side == seat.Faction)
        {
            if (seat.Faction.Roles.Owner == seat.MemberKey) return true;
            if (cold.SquadId >= 0 && world.Squads.Find(cold.SquadId) is { Independent: true }) return true;
            return seat.Faction.Roles.MayControl(cold.SquadId, seat.MemberKey);
        }
        // Primary host owner may also inspect and edit non-clan world NPCs (just like single-player), without overriding rival human clans.
        return side is null && IsHostOrPrimaryOwner(world, command);
    }

    /// <summary>
    /// The played faction <paramref name="cold"/> is on (the engine's own rule: the one at its faction index, else the first for a
    /// player character of no played faction), or null for anyone else.
    /// </summary>
    internal static PlayerFaction? SideOf(World world, CharacterCold cold)
    {
        var players = world.Players;
        return players.Of(cold.Faction) ?? (cold.IsPlayer && players.Factions.Count > 0 ? players.Factions[0] : null);
    }

    static bool MayTouch(World world, SimCommand command, ulong lastingId)
    {
        if (SeatOf(world, command) is not { } seat) return false;
        if (seat.Id == 0 || HasAdminControlNpcs(seat)) return lastingId != 0;
        if (lastingId == 0) return false;
        return MayTouch(world, command, world.LastingIds.Find(new LastingId(lastingId)));
    }

    /// <summary>
    /// Permission check for two-character social commands (family links, bond standings, romance):
    /// the sender must control <paramref name="actorId"/>; <paramref name="targetId"/> may be any member of the sender's own shared faction
    /// (including co-op teammates' squads and Fiefdom town residents) or any non-clan world NPC (never a rival human clan's character unless
    /// ControlNpcs is active or severing an existing kin/romance tie).
    /// </summary>
    static bool MayEditPair(World world, SimCommand command, ulong actorId, ulong targetId, PairRemovalKind removal = PairRemovalKind.None)
    {
        if (actorId == 0 || targetId == 0 || actorId == targetId) return false;
        if (SeatOf(world, command) is not { } seat) return false;
        if (seat.Id == 0 || HasAdminControlNpcs(seat)) return true;
        if (!MayTouch(world, command, actorId)) return false;
        if (removal == PairRemovalKind.SeverLinkOrUnloaded) return true;

        var targetCid = world.LastingIds.Find(new LastingId(targetId));
        if (targetCid.IsNone || !world.Characters.TryResolveNext(targetCid, out int slot) || world.Characters.Cold(slot) is not { } targetCold)
        {
            if (removal == PairRemovalKind.None) return false;
            if (LivingVoicesApi.SystemOf(world)?.KnownFactionOf(targetId) is int kf and >= 0
                && world.Players.Of(kf) is { } kSide && kSide != seat.Faction)
                return false;
            return true;
        }
        var targetSide = SideOf(world, targetCold);
        return targetSide is null || targetSide == seat.Faction;
    }

    static bool MayTouchWholeFaction(World world, SimCommand command, int faction)
    {
        if (SeatOf(world, command) is not { } seat) return false;
        if (seat.Id == 0 || HasAdminControlNpcs(seat)) return true;
        if (faction >= 0 && faction != seat.Faction.Index)
            return world.Players.Of(faction) is null && IsHostOrPrimaryOwner(world, command);
        if (seat.Faction.Roles.Owner == seat.MemberKey) return true;
        // In co-op mode where roles restrict squad control, require control over every active squad of the shared faction.
        var table = world.Characters;
        for (int i = 0; i < table.Next.Length; i++)
        {
            if (!table.Next[i].Alive || table.Cold(i) is not { } cold) continue;
            if (SideOf(world, cold) == seat.Faction
                && !(cold.SquadId >= 0 && world.Squads.Find(cold.SquadId) is { Independent: true })
                && !seat.Faction.Roles.MayControl(cold.SquadId, seat.MemberKey))
                return false;
        }
        return true;
    }

    static bool MayTouchSquad(World world, SimCommand command, int squadId)
    {
        if (SeatOf(world, command) is not { } seat) return false;
        if (seat.Id == 0 || HasAdminControlNpcs(seat)) return squadId >= 0;
        if (squadId < 0 || world.Squads.Find(squadId) is not { } sq) return false;
        if (sq.Faction == seat.Faction.Index)
            return seat.Faction.Roles.Owner == seat.MemberKey || sq.Independent || seat.Faction.Roles.MayControl(squadId, seat.MemberKey);
        return world.Players.Of(sq.Faction) is null && IsHostOrPrimaryOwner(world, command);
    }

    /// <summary>
    /// The played faction <paramref name="command"/> came from, for a command that acts on many characters at once (reveal all):
    /// -1 for seat 0, which acts on everyone as in a game of one's own.
    /// </summary>
    internal static int SenderFaction(World world, SimCommand command) =>
        world.Players.SeatOf(command) is { Id: > 0 } seat ? seat.Faction.Index : -1;

    internal static int SenderSeatFaction(World world, SimCommand command) =>
        world.Players.SeatOf(command) is { } seat ? seat.Faction.Index : world.Player.Faction;

    static void WriteId(BinaryWriter w, CharacterId id)
    {
        w.Write(id.Slot);
        w.Write(id.Generation);
    }

    static CharacterId ReadId(BinaryReader r) => new(r.ReadInt32(), r.ReadInt32());

    internal sealed class TriggerBanterCodec : ICommandCodec<TriggerBanterCommand>
    {
        public void Write(BinaryWriter w, TriggerBanterCommand c)
        {
            WriteId(w, c.Speaker);
            w.Write((byte)c.Topic);
        }

        public TriggerBanterCommand Read(BinaryReader r, long tick) => new(ReadId(r), (DialogueTopic)r.ReadByte()) { Tick = tick };
    }

    internal sealed class AdjustRegardCodec : ICommandCodec<AdjustRegardCommand>
    {
        public void Write(BinaryWriter w, AdjustRegardCommand c)
        {
            w.Write(c.ObserverId);
            w.Write(c.TargetId);
            w.Write(c.Warmth);
            w.Write(c.Trust);
            w.Write(c.Respect);
        }

        public AdjustRegardCommand Read(BinaryReader r, long tick) =>
            new(r.ReadUInt64(), r.ReadUInt64(), r.ReadInt32(), r.ReadInt32(), r.ReadInt32()) { Tick = tick };
    }

    internal sealed class AddMemoryCodec : ICommandCodec<AddMemoryCommand>
    {
        public void Write(BinaryWriter w, AddMemoryCommand c)
        {
            w.Write(c.ObserverId);
            w.Write(c.TargetId);
            w.Write((byte)c.Kind);
            w.Write(c.Detail ?? "");
        }

        public AddMemoryCommand Read(BinaryReader r, long tick) =>
            new(r.ReadUInt64(), r.ReadUInt64(), (MemoryKind)r.ReadByte(), r.ReadString()) { Tick = tick };
    }

    internal sealed class RevealAllCodec : ICommandCodec<RevealAllTraitsCommand>
    {
        public void Write(BinaryWriter w, RevealAllTraitsCommand c) { }

        public RevealAllTraitsCommand Read(BinaryReader r, long tick) => new() { Tick = tick };
    }

    internal sealed class RevealCharacterCodec : ICommandCodec<RevealCharacterTraitsCommand>
    {
        public void Write(BinaryWriter w, RevealCharacterTraitsCommand c) => w.Write(c.LastingId);

        public RevealCharacterTraitsCommand Read(BinaryReader r, long tick) => new(r.ReadUInt64()) { Tick = tick };
    }

    internal sealed class SetTraitCodec : ICommandCodec<SetTraitCommand>
    {
        public void Write(BinaryWriter w, SetTraitCommand c)
        {
            WriteId(w, c.Character);
            w.Write(c.TraitId ?? "");
            w.Write(c.Add);
            w.Write(c.Reveal);
        }

        public SetTraitCommand Read(BinaryReader r, long tick) =>
            new(ReadId(r), r.ReadString(), r.ReadBoolean(), r.ReadBoolean()) { Tick = tick };
    }

    internal sealed class SetRankCodec : ICommandCodec<SetRankCommand>
    {
        public void Write(BinaryWriter w, SetRankCommand c)
        {
            WriteId(w, c.Character);
            w.Write((byte)c.Rank);
            w.Write(c.LastingId);
        }

        public SetRankCommand Read(BinaryReader r, long tick) => new(ReadId(r), (RankTier)r.ReadByte(), r.ReadUInt64()) { Tick = tick };
    }

    internal sealed class ApplyPresetMigrationCodec : ICommandCodec<ApplyPresetMigrationCommand>
    {
        public void Write(BinaryWriter w, ApplyPresetMigrationCommand c) => w.Write(c.Apply);

        public ApplyPresetMigrationCommand Read(BinaryReader r, long tick) => new(r.ReadBoolean()) { Tick = tick };
    }

    internal sealed class ClearMonikersCodec : ICommandCodec<ClearMonikersCommand>
    {
        public void Write(BinaryWriter w, ClearMonikersCommand c) { }

        public ClearMonikersCommand Read(BinaryReader r, long tick) => new() { Tick = tick };
    }

    internal sealed class SetKinLinkCodec : ICommandCodec<SetKinLinkCommand>
    {
        public void Write(BinaryWriter w, SetKinLinkCommand c)
        {
            w.Write(c.ActorId);
            w.Write(c.TargetId);
            w.Write((byte)c.Action);
        }

        public SetKinLinkCommand Read(BinaryReader r, long tick) =>
            new(r.ReadUInt64(), r.ReadUInt64(), (KinLinkAction)r.ReadByte()) { Tick = tick };
    }

    internal sealed class RemoveKinLinkCodec : ICommandCodec<RemoveKinLinkCommand>
    {
        public void Write(BinaryWriter w, RemoveKinLinkCommand c)
        {
            w.Write(c.ActorId);
            w.Write(c.TargetId);
        }

        public RemoveKinLinkCommand Read(BinaryReader r, long tick) =>
            new(r.ReadUInt64(), r.ReadUInt64()) { Tick = tick };
    }

    internal sealed class SetRomanceModeCodec : ICommandCodec<SetRomanceModeCommand>
    {
        public void Write(BinaryWriter w, SetRomanceModeCommand c) => w.Write((byte)c.Mode);

        public SetRomanceModeCommand Read(BinaryReader r, long tick) =>
            new((RomanceMode)r.ReadByte()) { Tick = tick };
    }

    internal sealed class SetRomancePrefCodec : ICommandCodec<SetRomancePreferenceCommand>
    {
        public void Write(BinaryWriter w, SetRomancePreferenceCommand c)
        {
            w.Write(c.LastingId);
            w.Write((byte)c.Preference);
        }

        public SetRomancePreferenceCommand Read(BinaryReader r, long tick) =>
            new(r.ReadUInt64(), (RomancePreference)r.ReadByte()) { Tick = tick };
    }

    internal sealed class RomanceActionCodec : ICommandCodec<RomanceActionCommand>
    {
        public void Write(BinaryWriter w, RomanceActionCommand c)
        {
            w.Write(c.ActorId);
            w.Write(c.TargetId);
            w.Write((byte)c.Action);
        }

        public RomanceActionCommand Read(BinaryReader r, long tick) =>
            new(r.ReadUInt64(), r.ReadUInt64(), (RomanceCommandKind)r.ReadByte()) { Tick = tick };
    }

    internal sealed class SetFactionBaseRankCodec : ICommandCodec<SetFactionBaseRankCommand>
    {
        public void Write(BinaryWriter w, SetFactionBaseRankCommand c)
        {
            w.Write(c.Faction);
            w.Write((byte)c.Rank);
        }

        public SetFactionBaseRankCommand Read(BinaryReader r, long tick) => new(r.ReadInt32(), (RankTier)r.ReadByte()) { Tick = tick };
    }

    internal sealed class SetSquadBaseRankCodec : ICommandCodec<SetSquadBaseRankCommand>
    {
        public void Write(BinaryWriter w, SetSquadBaseRankCommand c)
        {
            w.Write(c.SquadId);
            w.Write((byte)c.Rank);
        }

        public SetSquadBaseRankCommand Read(BinaryReader r, long tick) => new(r.ReadInt32(), (RankTier)r.ReadByte()) { Tick = tick };
    }

    internal sealed class SetBondPresetCodec : ICommandCodec<SetBondPresetCommand>
    {
        public void Write(BinaryWriter w, SetBondPresetCommand c)
        {
            w.Write(c.ActorId);
            w.Write(c.TargetId);
            w.Write((byte)c.Preset);
        }

        public SetBondPresetCommand Read(BinaryReader r, long tick) =>
            new(r.ReadUInt64(), r.ReadUInt64(), (BondPresetKind)r.ReadByte()) { Tick = tick };
    }

    /// <summary>
    /// The inspector's view on the wire. Trait names and summaries are the mod's own catalog, which every player has, so only
    /// trait ids and flags travel. The last view written is kept as bytes: the server sends the same view to every player and
    /// at every publish until a newer one replaces it.
    /// </summary>
    internal sealed class ViewCodec : ISnapshotExtraCodec<LivingVoicesView>
    {
        const byte Format = 6;
        LivingVoicesView? _lastView;
        byte[]? _lastBytes;
        int _largestLogged;

        public void Write(BinaryWriter writer, LivingVoicesView view)
        {
            if (!ReferenceEquals(view, _lastView) || _lastBytes is null)
            {
                using var ms = new MemoryStream();
                using (var w = new BinaryWriter(ms, System.Text.Encoding.UTF8, leaveOpen: true))
                    WriteView(w, view);
                _lastBytes = ms.ToArray();
                _lastView = view;
                // Log the size once at each doubling, so a server's log shows what the view costs to send.
                if (_lastBytes.Length > _largestLogged * 2 && _lastBytes.Length > 1024)
                {
                    _largestLogged = _lastBytes.Length;
                    LivingVoicesSystem.Context?.Log($"[LivingVoices] Multiplayer view: {_lastBytes.Length / 1024.0:0.0} KB for {view.ProfileCount} profiles, {view.BondCount} bonds, {view.ChatterLog.Count} chatter lines.");
                }
            }
            writer.Write(_lastBytes.Length);
            writer.Write(_lastBytes);
        }

        static void WriteView(BinaryWriter w, LivingVoicesView view)
        {
            w.Write(Format);
            w.Write(view.ProfileCount);
            w.Write(view.BondCount);
            w.Write(view.ByLastingId.Count);
            foreach (var p in view.ByLastingId.Values)
            {
                WriteId(w, p.Id);
                w.Write(p.LastingId);
                w.Write(p.Name ?? "");
                w.Write(p.BasePersonality);
                w.Write((byte)p.Voice);
                w.Write((byte)p.Culture);
                w.Write(p.Warmth);
                w.Write(p.Boldness);
                w.Write(p.Pride);
                w.Write(p.Cadence);
                w.Write((byte)p.Mood);
                w.Write((byte)p.Rank);
                w.Write(p.Place ?? "");
                w.Write((byte)p.StressStyle);
                w.Write(p.ValuesSummary ?? "");
                w.Write(p.ScarsSummary ?? "");
                w.Write((byte)p.Register);
                w.Write((byte)p.Known);
                w.Write(p.Faction);
                w.Write(p.SquadId);
                w.Write(p.SquadName ?? "");
                w.Write((byte)p.EffectiveRank);
                w.Write((byte)p.FactionBaseRank);
                w.Write((byte)p.SquadBaseRank);
                w.Write((byte)p.SpeciesModel);
                w.Write(p.SpeciesGroupId ?? "");
                w.Write(p.SpeciesLabel ?? "");
                w.Write(p.NatalTerm ?? "");
                w.Write((byte)p.Sex);
                w.Write(p.IsPlayerFaction);
                w.Write(p.IsTownResident);
                w.Write(p.RomanceLocked);
                w.Write((byte)p.RomancePref);
                w.Write(p.Traits.Count);
                foreach (var t in p.Traits)
                {
                    w.Write(t.Id ?? "");
                    w.Write(t.Known);
                }
                w.Write(p.Bonds.Count);
                foreach (var b in p.Bonds)
                {
                    w.Write(b.TargetId);
                    w.Write(b.TargetName ?? "");
                    w.Write(b.Warmth);
                    w.Write(b.Trust);
                    w.Write(b.Respect);
                    w.Write(b.RegardText ?? "");
                    w.Write(b.Moniker ?? "");
                    w.Write(b.KinLabel ?? "");
                    w.Write((byte)b.Romance);
                    w.Write(b.Nudged);
                    w.Write(b.BlocksRomance);
                    w.Write(b.TargetFallen);
                    w.Write((byte)b.Standing);
                    w.Write(b.Memories.Count);
                    foreach (var m in b.Memories) w.Write(m ?? "");
                }
                var kinList = p.KinList;
                w.Write(kinList.Count);
                foreach (var k in kinList)
                {
                    w.Write(k.TargetId);
                    w.Write(k.TargetName ?? "");
                    w.Write((byte)k.Kind);
                    w.Write(k.IsAdoptive);
                    w.Write(k.Label ?? "");
                    w.Write((byte)k.Group);
                    w.Write(k.Deceased);
                }
                var vendList = p.VendettaList;
                w.Write(vendList.Count);
                foreach (var v in vendList)
                {
                    w.Write(v.EnemyFaction);
                    w.Write(v.EnemyFactionName ?? "");
                    w.Write(v.VictimName ?? "");
                    w.Write(v.RelationLabel ?? "");
                    w.Write((byte)v.Cause);
                    w.Write(v.Avenged);
                }
            }
            w.Write(view.ChatterLog.Count);
            foreach (var e in view.ChatterLog)
            {
                w.Write(e.GameHours);
                w.Write(e.SpeakerName ?? "");
                w.Write((byte)e.Voice);
                w.Write((byte)e.Mood);
                w.Write(e.ListenerName ?? "");
                w.Write((byte)e.Topic);
                w.Write(e.Text ?? "");
                w.Write(e.Trace ?? "");
                w.Write(e.Faction);
            }
            if (view.PendingMigration is { } mig)
            {
                w.Write(true);
                w.Write(mig.SilentRaceCount);
                w.Write(mig.PresetNames.Count);
                foreach (string pn in mig.PresetNames) w.Write(pn ?? "");
            }
            else
            {
                w.Write(false);
            }
            w.Write((byte)view.RomanceMode);
            w.Write(view.RomanceModeInitialized);
            w.Write(view.StatusFeedback ?? "");
            if (view.StatusNotice is { } sn)
            {
                w.Write(true);
                w.Write(sn.Key ?? "");
                w.Write(sn.Arg1 ?? "");
                w.Write(sn.Arg2 ?? "");
                w.Write(sn.Arg3 ?? "");
                w.Write(sn.TranslateArg2);
                w.Write(sn.Faction);
            }
            else
            {
                w.Write(false);
            }
        }

        public LivingVoicesView Read(BinaryReader reader)
        {
            byte[] bytes = reader.ReadBytes(reader.ReadInt32());
            using var r = new BinaryReader(new MemoryStream(bytes), System.Text.Encoding.UTF8);
            byte format = r.ReadByte();
            if (format != Format) throw new InvalidDataException($"Living Voices view format {format}, this build reads {Format}.");
            int profileCount = r.ReadInt32(), bondCount = r.ReadInt32(), n = r.ReadInt32();
            var byChar = new Dictionary<CharacterId, CharacterProfileView>(n);
            var byLid = new Dictionary<ulong, CharacterProfileView>(n);
            for (int i = 0; i < n; i++)
            {
                var id = ReadId(r);
                ulong lid = r.ReadUInt64();
                string name = r.ReadString();
                int basePersonality = r.ReadInt32();
                var voice = (VoiceArchetype)r.ReadByte();
                var culture = (CultureTag)r.ReadByte();
                int warmth = r.ReadInt32(), boldness = r.ReadInt32(), pride = r.ReadInt32(), cadence = r.ReadInt32();
                var mood = (MoodKind)r.ReadByte();
                var rank = (RankTier)r.ReadByte();
                string place = r.ReadString();
                var stressStyle = (StressArchetype)r.ReadByte();
                string valuesSummary = r.ReadString();
                string scarsSummary = r.ReadString();
                var register = (VocabularyRegister)r.ReadByte();
                var known = (ProfileKnowledge)r.ReadByte();
                int faction = r.ReadInt32();
                int squadId = r.ReadInt32();
                string squadName = r.ReadString();
                var effRank = (RankTier)r.ReadByte();
                var facBaseRank = (RankTier)r.ReadByte();
                var sqBaseRank = (RankTier)r.ReadByte();
                var spModel = (SpeciesKinModel)r.ReadByte();
                string spGroupId = r.ReadString();
                string spLabel = r.ReadString();
                string natalTerm = r.ReadString();
                var sex = (KinSex)r.ReadByte();
                bool isPlayerFac = r.ReadBoolean();
                bool isTownRes = r.ReadBoolean();
                bool romLocked = r.ReadBoolean();
                var romPref = (RomancePreference)r.ReadByte();
                int tc = r.ReadInt32();
                var traits = new List<TraitView>(tc);
                for (int t = 0; t < tc; t++)
                {
                    string tid = r.ReadString();
                    bool tKnown = r.ReadBoolean();
                    var def = TraitCatalog.Find(tid);
                    traits.Add(new TraitView(tid, def?.Name ?? tid, def?.Summary ?? "", tKnown, def?.Social ?? false, def?.Criminal ?? false));
                }
                int bc = r.ReadInt32();
                var bonds = new List<BondView>(bc);
                for (int b = 0; b < bc; b++)
                {
                    ulong target = r.ReadUInt64();
                    string targetName = r.ReadString();
                    int bw = r.ReadInt32(), bt = r.ReadInt32(), br = r.ReadInt32();
                    string regard = r.ReadString();
                    string moniker = r.ReadString();
                    string kinLabel = r.ReadString();
                    var rom = (RomanceStage)r.ReadByte();
                    bool nudged = r.ReadBoolean();
                    bool blocksRom = r.ReadBoolean();
                    bool fallen = r.ReadBoolean();
                    var standing = (SocialStanding)r.ReadByte();
                    int mc = r.ReadInt32();
                    var mems = new List<string>(mc);
                    for (int m = 0; m < mc; m++) mems.Add(r.ReadString());
                    bonds.Add(new BondView(target, targetName, bw, bt, br, regard, mems, moniker, kinLabel, rom, nudged, blocksRom, standing, fallen));
                }
                int kc = r.ReadInt32();
                var kin = new List<KinRelationView>(kc);
                for (int k = 0; k < kc; k++)
                {
                    kin.Add(new KinRelationView(
                        r.ReadUInt64(),
                        r.ReadString(),
                        (KinRelationKind)r.ReadByte(),
                        r.ReadBoolean(),
                        r.ReadString(),
                        (KinUiGroup)r.ReadByte(),
                        r.ReadBoolean()));
                }
                int vc = r.ReadInt32();
                var vends = new List<VendettaView>(vc);
                for (int v = 0; v < vc; v++)
                {
                    vends.Add(new VendettaView(
                        r.ReadInt32(),
                        r.ReadString(),
                        r.ReadString(),
                        r.ReadString(),
                        (VendettaCause)r.ReadByte(),
                        r.ReadBoolean()));
                }
                var pv = new CharacterProfileView(
                    id, lid, name, basePersonality, voice, culture, warmth, boldness, pride, cadence, mood,
                    traits, bonds, rank, place, stressStyle, valuesSummary, scarsSummary, register, known,
                    faction, squadId, squadName, effRank, facBaseRank, sqBaseRank,
                    spModel, spGroupId, spLabel, natalTerm, sex, isPlayerFac, isTownRes, romLocked, romPref, kin, vends);
                byLid[lid] = pv;
                if (!id.IsNone) byChar[id] = pv;
            }
            int lc = r.ReadInt32();
            var log = new List<ChatterLogEntry>(lc);
            for (int i = 0; i < lc; i++)
            {
                double hours = r.ReadDouble();
                string speaker = r.ReadString();
                var voice = (VoiceArchetype)r.ReadByte();
                var mood = (MoodKind)r.ReadByte();
                string listener = r.ReadString();
                var topic = (DialogueTopic)r.ReadByte();
                string text = r.ReadString();
                string trace = r.ReadString();
                int faction = r.ReadInt32();
                log.Add(new ChatterLogEntry(hours, speaker, voice, mood, listener, topic, text, trace, faction));
            }
            MigrationPromptView? pendingMigration = null;
            if (r.ReadBoolean())
            {
                int silentCount = r.ReadInt32();
                int pnCount = r.ReadInt32();
                var pnList = new List<string>(pnCount);
                for (int i = 0; i < pnCount; i++) pnList.Add(r.ReadString());
                pendingMigration = new MigrationPromptView(silentCount, pnList);
            }
            var romanceMode = (RomanceMode)r.ReadByte();
            bool romanceModeInitialized = r.ReadBoolean();
            string statusFeedback = r.ReadString();
            StatusNoticeView? statusNotice = null;
            if (r.ReadBoolean())
            {
                statusNotice = new StatusNoticeView(
                    r.ReadString(),
                    r.ReadString(),
                    r.ReadString(),
                    r.ReadString(),
                    r.ReadBoolean(),
                    r.ReadInt32());
            }
            return new LivingVoicesView(byChar, byLid, log, profileCount, bondCount, pendingMigration, romanceMode, statusFeedback, romanceModeInitialized, statusNotice)
            {
                Remote = true,
                ViewerIsHost = false,
                ViewerLeadsFaction = false,
                ViewerControlsNpcs = false,
            };
        }
    }
}

/// <summary>The multiplayer answers <see cref="NetPlay"/> asks for, from MeitouClient 0.27.1's players.</summary>
internal sealed class NetSide : INetSide
{
    public void Register(ModContext context) => LivingVoicesNet.Register(context);

    public void PickUp(WorldSnapshot? snapshot) => LivingVoicesNet.PickUp(snapshot);

    public int SeatIdOf(World world, SimCommand command) => world.Players.SeatOf(command) is { } seat ? seat.Id : -1;

    public int SenderFaction(World world, SimCommand command) => LivingVoicesNet.SenderFaction(world, command);

    public int SenderSeatFaction(World world, SimCommand command) => LivingVoicesNet.SenderSeatFaction(world, command);

    public bool IsPlayed(World world, int faction) => world.Players.Of(faction) is not null;

    public long MoneyOf(World world, int faction) =>
        world.Players.Of(faction)?.Money ?? (faction == world.Player.Faction ? world.Player.Money : -1);

    public int SideOf(World world, CharacterCold cold) => LivingVoicesNet.SideOf(world, cold)?.Index ?? -1;

    public int SeatCount(World world) => world.Players.Seats.Count;
}
