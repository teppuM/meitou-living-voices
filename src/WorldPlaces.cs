namespace LivingVoices;

/// <summary>
/// The places and purses the dialogue packs speak about, all as pack data so a conversion can name its own regions and money
/// tiers without code. A pack's <c>regions</c> maps a pool key (<c>situation.biome.&lt;key&gt;</c>) to the game regions
/// (BIOME_GROUP names or string ids) it covers; its <c>wealth</c> maps a tier key (<c>situation.wealth.&lt;key&gt;</c>) to the
/// least money the player's faction holds for that tier.
/// </summary>
public static class WorldPlaces
{
    // Region name or BIOME_GROUP id (case-insensitive) to pool key. A later pack's claim on a region wins.
    static readonly Dictionary<string, string> s_regionKeys = new(StringComparer.OrdinalIgnoreCase);
    // Tier key to least money, kept sorted by money (highest first) in s_tiers.
    static readonly Dictionary<string, long> s_wealth = new(StringComparer.OrdinalIgnoreCase);
    static (string Key, long Min)[] s_tiers = [];
    // BIOME_GROUP id to pool key ("" when no pack covers it), filled on first use per id.
    static readonly Dictionary<string, string> s_byBiomeId = new(StringComparer.Ordinal);

    public static int RegionCount => s_regionKeys.Count;
    public static IReadOnlyCollection<string> RegionPoolKeys => [.. new SortedSet<string>(s_regionKeys.Values, StringComparer.OrdinalIgnoreCase)];
    public static IReadOnlyList<(string Key, long Min)> WealthTiers => s_tiers;

    public static void Reset()
    {
        s_regionKeys.Clear();
        s_wealth.Clear();
        s_tiers = [];
        s_byBiomeId.Clear();
    }

    /// <summary>Adds a pack's regions and wealth tiers; <paramref name="replace"/> first withdraws every one declared so far.</summary>
    internal static void Apply(Dictionary<string, List<string>>? regions, Dictionary<string, long>? wealth, bool replace)
    {
        if (replace)
        {
            s_regionKeys.Clear();
            s_wealth.Clear();
        }
        if (regions is not null)
            foreach (var (key, names) in regions)
            {
                if (string.IsNullOrWhiteSpace(key) || names is null) continue;
                foreach (string n in names)
                    if (!string.IsNullOrWhiteSpace(n)) s_regionKeys[n.Trim()] = key.Trim();
            }
        if (wealth is not null)
            foreach (var (key, min) in wealth)
                if (!string.IsNullOrWhiteSpace(key)) s_wealth[key.Trim()] = Math.Max(0, min);
        s_tiers = [.. s_wealth.Select(kv => (kv.Key, kv.Value)).OrderByDescending(t => t.Value).ThenBy(t => t.Key, StringComparer.Ordinal)];
        s_byBiomeId.Clear();
    }

    /// <summary>
    /// The pool key for the region with BIOME_GROUP id <paramref name="biomeId"/> and name <paramref name="biomeName"/>:
    /// a pack may name it by either. Empty when no pack covers it.
    /// </summary>
    public static string RegionKey(string? biomeId, string? biomeName, string? biomeBaseName = null)
    {
        if (string.IsNullOrEmpty(biomeId)) return "";
        if (s_byBiomeId.TryGetValue(biomeId, out string? key)) return key;
        key = s_regionKeys.TryGetValue(biomeId, out string? byId) ? byId
            : !string.IsNullOrEmpty(biomeBaseName) && s_regionKeys.TryGetValue(biomeBaseName, out string? byBase) ? byBase
            : !string.IsNullOrEmpty(biomeName) && s_regionKeys.TryGetValue(biomeName, out string? byName) ? byName
            : "";
        s_byBiomeId[biomeId] = key;
        return key;
    }

    /// <summary>The tier key for <paramref name="money"/>: the tier with the highest minimum it reaches. Empty without tiers.</summary>
    public static string WealthTier(long money)
    {
        var tiers = s_tiers;
        for (int i = 0; i < tiers.Length; i++)
            if (money >= tiers[i].Min) return tiers[i].Key;
        return "";
    }
}

/// <summary>Who a speaker is carrying, for the <c>situation.carrying.&lt;kind&gt;</c> pools.</summary>
public enum CarryKind : byte
{
    /// <summary>Nobody, or a body: only the generic carrying lines fit.</summary>
    None = 0,
    /// <summary>Someone of the speaker's own faction or a faction allied with it.</summary>
    Ally = 1,
    /// <summary>Anyone else alive with no bounty on them.</summary>
    Captive = 2,
    /// <summary>Anyone else alive with an unclaimed bounty on them.</summary>
    Bounty = 3,
}
