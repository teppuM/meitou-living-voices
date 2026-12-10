using System.Numerics;
using System.Reflection;
using Meitou.Simulation;
using Meitou.Simulation.Population;

namespace LivingVoices;

/// <summary>
/// Optional write-only reflection bridge to PZA's Chronicle (<c>PZA.Chronicle.Meitou.ChronicleApi</c>).
/// Zero hard dependency, zero reads back into simulation state, and zero effect on <c>World.StateHash</c>.
/// When Chronicle is not installed or inactive, every call is a cheap no-op.
/// </summary>
internal static class ChronicleBridge
{
    static readonly object Sync = new();
    static bool _probed;
    static PropertyInfo? _activeProp;
    static MethodInfo? _recordEventMethod;

    /// <summary>True when <c>PZA.Chronicle.Meitou.ChronicleApi</c> (v3+) is loaded and currently active.</summary>
    public static bool IsActive
    {
        get
        {
            EnsureProbed();
            if (_recordEventMethod is null || _activeProp is null) return false;
            try
            {
                return _activeProp.GetValue(null) is true;
            }
            catch
            {
                return false;
            }
        }
    }

    /// <summary>Re-probes loaded assemblies on world startup in case Chronicle loaded after Living Voices.</summary>
    public static void ResetProbe()
    {
        lock (Sync)
        {
            _probed = false;
            _activeProp = null;
            _recordEventMethod = null;
        }
    }

    /// <summary>
    /// Pushes one notable interpersonal event into Chronicle's background queue. Never reads back and never throws.
    /// </summary>
    public static void RecordNotableEvent(
        World world,
        PopulationData data,
        string kind,
        Vector3 position,
        CampaignTown statusTown,
        int factionIdx,
        int otherFactionIdx,
        int importance,
        string text,
        string externalId)
    {
        if (!IsActive || _recordEventMethod is null) return;

        try
        {
            string nodeId = "";
            string placeName = "";
            if (!statusTown.IsNone)
            {
                if (statusTown.Site >= 0 && statusTown.Site < data.Sites.Count)
                {
                    var town = data.Sites[statusTown.Site].Town;
                    nodeId = $"town:{town.Id}";
                    placeName = town.Name;
                }
                else if (statusTown.PlayerTown >= 0)
                {
                    nodeId = $"player:{statusTown.PlayerTown}";
                    placeName = "Player Outpost";
                }
            }
            else
            {
                int siteIdx = data.TownAt(position);
                if (siteIdx >= 0 && siteIdx < data.Sites.Count)
                {
                    var town = data.Sites[siteIdx].Town;
                    nodeId = $"town:{town.Id}";
                    placeName = town.Name;
                }
            }

            string faction = factionIdx >= 0 && factionIdx < data.Factions.Count ? data.Factions[factionIdx].Name : "";
            string otherFaction = otherFactionIdx >= 0 && otherFactionIdx < data.Factions.Count && otherFactionIdx != factionIdx
                ? data.Factions[otherFactionIdx].Name
                : "";

            _recordEventMethod.Invoke(null, [
                LivingVoicesSystem.ModId,
                kind,
                nodeId,
                placeName,
                faction,
                otherFaction,
                world.GameHours,
                importance,
                text,
                null,
                externalId
            ]);
        }
        catch
        {
            // Never let an optional interop bridge disrupt simulation observers.
        }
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
                    var apiType = asm.GetType("PZA.Chronicle.Meitou.ChronicleApi", throwOnError: false);
                    if (apiType is null) continue;
                    if (apiType.GetField("Version", BindingFlags.Public | BindingFlags.Static)?.GetValue(null) is not int ver || ver < 3)
                        return;
                    var active = apiType.GetProperty("Active", BindingFlags.Public | BindingFlags.Static);
                    var recordEvent = apiType.GetMethod("RecordEvent", BindingFlags.Public | BindingFlags.Static);
                    if (active is null || recordEvent is null || recordEvent.GetParameters().Length != 11)
                        return;
                    _activeProp = active;
                    _recordEventMethod = recordEvent;
                    return;
                }
            }
            catch
            {
                _activeProp = null;
                _recordEventMethod = null;
            }
        }
    }
}
