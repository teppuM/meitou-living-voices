using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using Meitou.Modding;
using Meitou.Simulation;

namespace LivingVoices;

/// <summary>
/// What the mod asks of multiplayer: who sent a command, which factions are played, their money, and the server's view a joined
/// player takes. MeitouClient 0.27.1 and newer answer through <c>LivingVoices.Net.dll</c>, which is compiled against 0.27.1's players
/// and networked commands; MeitouClient 0.27.0 has neither, so there this DLL is never loaded and a game of one's own answers.
/// </summary>
internal interface INetSide
{
    /// <summary>Registers the mod's networked commands and the view's snapshot extra.</summary>
    void Register(ModContext context);

    /// <summary>Takes the server's view from a joined player's snapshot (see <c>LivingVoicesNet.PickUp</c>).</summary>
    void PickUp(WorldSnapshot? snapshot);

    /// <summary>The seat that sent <paramref name="command"/>: 0 the host or the world, above 0 a joined player, -1 none known.</summary>
    int SeatIdOf(World world, SimCommand command);

    /// <summary>The played faction a command acting on many characters came from; -1 for seat 0, which acts on everyone.</summary>
    int SenderFaction(World world, SimCommand command);

    /// <summary>The played faction index of the seat that sent <paramref name="command"/> (including seat 0), or -1 if unknown.</summary>
    int SenderSeatFaction(World world, SimCommand command);

    /// <summary>Whether a clan on a server plays <paramref name="faction"/>.</summary>
    bool IsPlayed(World world, int faction);

    /// <summary>The money of the played faction <paramref name="faction"/>; -1 for a faction nobody plays.</summary>
    long MoneyOf(World world, int faction);

    /// <summary>The index of the played faction <paramref name="cold"/> is on (the engine's rule), or -1.</summary>
    int SideOf(World world, CharacterCold cold);

    /// <summary>How many seats the world has (1 in a game of one's own).</summary>
    int SeatCount(World world);
}

/// <summary>
/// The one way the mod reads multiplayer state: through <c>LivingVoices.Net.dll</c> when the running MeitouClient has the players and
/// networked commands it is built against, else as a game of one's own (every command the host's, one played faction, the player's
/// money). Never reach for <c>World.Players</c> or the network types from this assembly: it is compiled against MeitouClient 0.27.0,
/// so one build loads on 0.27.0 and on 0.27.1.
/// </summary>
internal static class NetPlay
{
    /// <summary>The fewest ticks between two views sent to players (the server's own interface reads the newest at once).</summary>
    internal const int PublishEveryTicks = 30;

    /// <summary>The longest memory note a joined player may send.</summary>
    internal const int MaxMemoryDetail = 200;

    const string NetAssembly = "LivingVoices.Net";
    const string NetSideType = "LivingVoices.NetSide";

    /// <summary>The multiplayer side, or null when this MeitouClient has no networked mod commands.</summary>
    internal static INetSide? Side { get; private set; }

    /// <summary>
    /// Loads <c>LivingVoices.Net.dll</c> when the game has networked mod commands, and checks every method of it binds before using it
    /// (an engine member it names that this build lacks throws here, once, rather than in a later tick). Logs which way it went.
    /// </summary>
    public static void Load(ModContext context)
    {
        Side = null;
        bool hasCommands = Array.Exists(typeof(ModContext).GetMethods(), m => m.Name == "RegisterCommand")
            && typeof(World).GetProperty("Players") is not null;
        if (!hasCommands)
        {
            context.Log("[LivingVoices] Multiplayer support off: this MeitouClient has no networked mod commands (it came in 0.27.1). Everything else runs.");
            return;
        }
        try
        {
            var ownContext = AssemblyLoadContext.GetLoadContext(typeof(NetPlay).Assembly) ?? AssemblyLoadContext.Default;
            var assembly = ownContext.LoadFromAssemblyName(new AssemblyName(NetAssembly));
            PrepareAll(assembly);
            var side = (INetSide)Activator.CreateInstance(assembly.GetType(NetSideType, throwOnError: true)!)!;
            side.Register(context);
            Side = side;
            context.Log("[LivingVoices] Multiplayer support on.");
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            var inner = e is ReflectionTypeLoadException rtle && rtle.LoaderExceptions.FirstOrDefault(x => x is not null) is { } first ? first : e;
            context.Log($"[LivingVoices] Multiplayer support off: {NetAssembly}.dll does not fit this MeitouClient ({inner.GetType().Name}: {inner.Message}). Everything else runs.");
        }
    }

    /// <summary>Compiles every non-generic method of <paramref name="assembly"/>, so any member it names that the game lacks throws now.</summary>
    static void PrepareAll(Assembly assembly)
    {
        const BindingFlags all = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly;
        foreach (var type in assembly.GetTypes())
        {
            if (type.ContainsGenericParameters) continue;
            foreach (var method in type.GetMethods(all))
                if (!method.IsAbstract && !method.ContainsGenericParameters) RuntimeHelpers.PrepareMethod(method.MethodHandle);
            foreach (var ctor in type.GetConstructors(all))
                RuntimeHelpers.PrepareMethod(ctor.MethodHandle);
        }
    }

    public static void PickUp(WorldSnapshot? snapshot) => Side?.PickUp(snapshot);

    /// <inheritdoc cref="INetSide.SeatIdOf"/>
    internal static int SeatIdOf(World world, SimCommand command) => Side?.SeatIdOf(world, command) ?? 0;

    /// <inheritdoc cref="INetSide.SenderFaction"/>
    internal static int SenderFaction(World world, SimCommand command) => Side?.SenderFaction(world, command) ?? -1;

    /// <inheritdoc cref="INetSide.SenderSeatFaction"/>
    internal static int SenderSeatFaction(World world, SimCommand command) =>
        Side is { } side ? side.SenderSeatFaction(world, command) : world.Player.Faction;

    /// <summary>Whether <paramref name="faction"/> is played: the player's own, or any clan's on a server.</summary>
    internal static bool IsPlayed(World world, int faction) => faction == world.Player.Faction || (Side?.IsPlayed(world, faction) ?? false);

    /// <inheritdoc cref="INetSide.MoneyOf"/>
    internal static long MoneyOf(World world, int faction) =>
        Side is { } side ? side.MoneyOf(world, faction) : faction == world.Player.Faction ? world.Player.Money : -1;

    /// <inheritdoc cref="INetSide.SideOf"/>
    internal static int SideOf(World world, CharacterCold cold) =>
        Side is { } side ? side.SideOf(world, cold) : cold.Faction == world.Player.Faction || cold.IsPlayer ? world.Player.Faction : -1;

    /// <inheritdoc cref="INetSide.SeatCount"/>
    internal static int SeatCount(World world) => Side?.SeatCount(world) ?? 1;

    /// <summary>
    /// <paramref name="view"/> with its Chatter Log kept to what <paramref name="faction"/>'s own people said (the server sends one
    /// view to every player; another clan's talk is theirs). Lines of no known faction stay; a viewer of no faction sees them all.
    /// </summary>
    internal static LivingVoicesView OwnChatter(LivingVoicesView view, int faction)
    {
        if (faction < 0) return view;
        bool foreignChatter = false;
        foreach (var e in view.ChatterLog)
            if (e.Faction >= 0 && e.Faction != faction) { foreignChatter = true; break; }
        bool foreignNotice = view.StatusNotice is { Faction: >= 0 } sn && sn.Faction != faction;
        if (!foreignChatter && !foreignNotice && view.ViewerFaction == faction) return view;

        IReadOnlyList<ChatterLogEntry> ownLog = view.ChatterLog;
        if (foreignChatter)
        {
            var own = new List<ChatterLogEntry>(view.ChatterLog.Count);
            foreach (var e in view.ChatterLog)
                if (e.Faction < 0 || e.Faction == faction) own.Add(e);
            ownLog = own;
        }
        return view with
        {
            ChatterLog = ownLog,
            StatusFeedback = foreignNotice ? "" : view.StatusFeedback,
            StatusNotice = foreignNotice ? null : view.StatusNotice,
            ViewerFaction = faction,
        };
    }
}
