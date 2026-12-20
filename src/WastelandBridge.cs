using System.Reflection;

namespace LivingVoices;

/// <summary>
/// Read-only snapshot of live world tension from The Wasteland Remembers (<c>WastelandApi</c>) for one dialogue turn.
/// All fields are empty when TWR is not installed or inactive.
/// </summary>
internal readonly record struct WastelandSnapshot(
    string TownHeatTier,
    string ActiveHuntKind,
    string ActiveHunterName,
    string ActiveRivalName,
    string ActiveRivalPhase);

/// <summary>
/// Optional, zero-dependency reflection bridge to The Wasteland Remembers (<c>LivingWasteland.MeitouMod.WastelandApi</c>).
/// Reads in-memory simulation state on the game thread only during dialogue context creation (town heat, active hunts,
/// and known living rivals) so Living Voices squadmates can react to TWR's world state in road and tavern banter.
/// </summary>
internal static class WastelandBridge
{
    static readonly object Sync = new();
    static bool _probed;
    static PropertyInfo? _readyProp;
    static MethodInfo? _heatTierMethod;
    static MethodInfo? _huntsMethod;
    static MethodInfo? _rivalsMethod;

    /// <summary>True when <c>WastelandApi</c> (v1+) is loaded and a game is currently active in TWR.</summary>
    public static bool IsReady
    {
        get
        {
            EnsureProbed();
            if (_readyProp is null) return false;
            try
            {
                return _readyProp.GetValue(null) is true;
            }
            catch
            {
                return false;
            }
        }
    }

    /// <summary>Re-probes loaded assemblies on world startup in case TWR loaded after Living Voices.</summary>
    public static void ResetProbe()
    {
        lock (Sync)
        {
            _probed = false;
            _readyProp = null;
            _heatTierMethod = null;
            _huntsMethod = null;
            _rivalsMethod = null;
        }
    }

    /// <summary>
    /// Queries town heat (for <paramref name="townName"/>), any active hunt, and any known living rival from TWR.
    /// Returns <c>default</c> with zero allocations when TWR is not installed or inactive.
    /// </summary>
    public static WastelandSnapshot Query(string? townName)
    {
        if (!IsReady) return default;

        try
        {
            string heatTier = "";
            if (!string.IsNullOrWhiteSpace(townName) && _heatTierMethod is not null)
            {
                if (_heatTierMethod.Invoke(null, [townName]) is string tier
                    && (string.Equals(tier, "wanted", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(tier, "hunted", StringComparison.OrdinalIgnoreCase)))
                {
                    heatTier = tier.ToLowerInvariant();
                }
            }

            string huntKind = "";
            string hunterName = "";
            if (_huntsMethod?.Invoke(null, null) is IReadOnlyList<IReadOnlyDictionary<string, object>> hunts && hunts.Count > 0)
            {
                for (int i = 0; i < hunts.Count; i++)
                {
                    var h = hunts[i];
                    if (h is null) continue;
                    string kind = h.TryGetValue("Kind", out var kObj) && kObj is string k ? k.Trim() : "";
                    // Rivals are already handled by Rivals() and situation.twr.rival_known.
                    if (string.Equals(kind, "rival", StringComparison.OrdinalIgnoreCase)) continue;
                    if (!h.TryGetValue("Name", out var nObj) || nObj is not string n || string.IsNullOrWhiteSpace(n)) continue;
                    hunterName = n.Trim();
                    huntKind = kind.ToLowerInvariant();
                    break;
                }
            }

            string rivalName = "";
            string rivalPhase = "";
            if (_rivalsMethod?.Invoke(null, null) is IReadOnlyList<IReadOnlyDictionary<string, object>> rivals && rivals.Count > 0)
            {
                (rivalName, rivalPhase) = PickActiveRival(rivals);
            }

            return new WastelandSnapshot(heatTier, huntKind, hunterName, rivalName, rivalPhase);
        }
        catch
        {
            return default;
        }
    }

    internal static (string Name, string Phase) PickActiveRival(IReadOnlyList<IReadOnlyDictionary<string, object>>? rivals)
    {
        if (rivals is null || rivals.Count == 0) return ("", "");

        string rivalName = "";
        string rivalPhase = "";
        for (int i = 0; i < rivals.Count; i++)
        {
            var r = rivals[i];
            if (r is null) continue;
            // Skip rivals whose pursuit is paused (e.g. currently locked in a player cage); older TWR builds omit this key.
            if (r.TryGetValue("PursuitPaused", out var paused) && paused is true) continue;
            if (!r.TryGetValue("Phase", out var pObj) || pObj is not string phase) continue;
            bool active = string.Equals(phase, "hunting", StringComparison.OrdinalIgnoreCase)
                || string.Equals(phase, "recovering", StringComparison.OrdinalIgnoreCase);
            if (!active) continue;
            if (r.TryGetValue("Name", out var rnObj) && rnObj is string rn && !string.IsNullOrWhiteSpace(rn))
            {
                rivalName = rn.Trim();
                rivalPhase = phase.ToLowerInvariant();
                // Prefer a rival actively hunting over one still recovering.
                if (rivalPhase == "hunting") break;
            }
        }
        return (rivalName, rivalPhase);
    }

    static void EnsureProbed()
    {
        if (_probed) return;
        lock (Sync)
        {
            if (_probed) return;
            _probed = true;
            try
            {
                foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
                {
                    var apiType = asm.GetType("LivingWasteland.MeitouMod.WastelandApi", throwOnError: false);
                    if (apiType is null) continue;
                    if (apiType.GetField("Version", BindingFlags.Public | BindingFlags.Static)?.GetValue(null) is not int ver || ver < 1)
                        return;
                    var ready = apiType.GetProperty("Ready", BindingFlags.Public | BindingFlags.Static);
                    if (ready is null) return;
                    _readyProp = ready;
                    _heatTierMethod = apiType.GetMethod("HeatTier", BindingFlags.Public | BindingFlags.Static, [typeof(string)]);
                    _huntsMethod = apiType.GetMethod("Hunts", BindingFlags.Public | BindingFlags.Static, Type.EmptyTypes);
                    _rivalsMethod = apiType.GetMethod("Rivals", BindingFlags.Public | BindingFlags.Static, Type.EmptyTypes);
                    return;
                }
            }
            catch
            {
                _readyProp = null;
                _heatTierMethod = null;
                _huntsMethod = null;
                _rivalsMethod = null;
            }
        }
    }
}
