using System.Reflection;
using Meitou.Simulation;

namespace LivingVoices;

/// <summary>
/// Optional, zero-dependency reflection bridge to BeatTheCount's <c>SparringMeitou</c> and SavageBulldog's
/// <c>MeitouSparringPort</c> (both expose <c>SparringMeitou.SparringApi</c>). Binds static delegates once per world
/// load for zero-allocation queries on the combat hit and knockout hot paths; dxseba's Sparring port has no external
/// API and is already handled by the general intentional same-faction melee strike check.
/// </summary>
internal static class SparringBridge
{
    static readonly object Sync = new();
    static volatile bool _probed;
    static Func<CharacterId, CharacterId, bool>? _isSparHit;
    static Func<CharacterId, CharacterId>? _opponentOf;

    /// <summary>True when a mod exposing <c>SparringMeitou.SparringApi</c> was found and bound.</summary>
    public static bool IsActive
    {
        get
        {
            EnsureProbed();
            return _isSparHit is not null;
        }
    }

    /// <summary>Re-probes loaded assemblies on world startup in case the sparring mod loaded after Living Voices.</summary>
    public static void ResetProbe()
    {
        lock (Sync)
        {
            _probed = false;
            _isSparHit = null;
            _opponentOf = null;
        }
    }

    /// <summary>
    /// True when a sparring mod's public API confirms <paramref name="attacker"/> and <paramref name="victim"/> are
    /// opposing fighters in the same active spar (covers 1v1 and team-spar melee sweeps; false in prisoner bouts or
    /// when no API-bearing sparring mod is loaded).
    /// </summary>
    public static bool IsSparHit(CharacterId attacker, CharacterId victim)
    {
        EnsureProbed();
        if (_isSparHit is not { } fn) return false;
        try
        {
            return fn(attacker, victim);
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Returns an opposing fighter's <see cref="CharacterId"/> when <paramref name="who"/> is currently in an active
    /// spar tracked by <c>SparringMeitou.SparringApi</c>, or <see cref="CharacterId.None"/> otherwise.
    /// </summary>
    public static CharacterId OpponentOf(CharacterId who)
    {
        EnsureProbed();
        if (_opponentOf is not { } fn || who.IsNone) return CharacterId.None;
        try
        {
            return fn(who);
        }
        catch
        {
            return CharacterId.None;
        }
    }

    static void EnsureProbed()
    {
        if (_probed) return;
        lock (Sync)
        {
            if (_probed) return;
            try
            {
                foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
                {
                    try
                    {
                        var apiType = asm.GetType("SparringMeitou.SparringApi", throwOnError: false);
                        if (apiType is null) continue;
                        var isHitMethod = apiType.GetMethod("IsSparHit", BindingFlags.Public | BindingFlags.Static, [typeof(CharacterId), typeof(CharacterId)]);
                        if (isHitMethod is null || isHitMethod.ReturnType != typeof(bool)) continue;
                        var isHit = (Func<CharacterId, CharacterId, bool>)Delegate.CreateDelegate(
                            typeof(Func<CharacterId, CharacterId, bool>), isHitMethod);

                        Func<CharacterId, CharacterId>? opp = null;
                        var oppMethod = apiType.GetMethod("OpponentOf", BindingFlags.Public | BindingFlags.Static, [typeof(CharacterId)]);
                        if (oppMethod is not null && oppMethod.ReturnType == typeof(CharacterId))
                        {
                            opp = (Func<CharacterId, CharacterId>)Delegate.CreateDelegate(
                                typeof(Func<CharacterId, CharacterId>), oppMethod);
                        }

                        _isSparHit = isHit;
                        _opponentOf = opp;
                        return;
                    }
                    catch
                    {
                        // Ignore reflection failures from unrelated assemblies and keep scanning.
                    }
                }
            }
            finally
            {
                _probed = true;
            }
        }
    }
}
