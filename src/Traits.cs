using Meitou.Simulation;

namespace LivingVoices;

/// <summary>
/// Kenshi's native dialogue personality integer tags (from FCS / MeitouClient).
/// </summary>
public static class StockPersonality
{
    public const int Honorable = 1;
    public const int Traitorous = 2;
    public const int Smart = 5;
    public const int Dumb = 6;
    public const int Brave = 9;
    public const int Fearful = 10;
    public const int Kind = 11;
    public const int Cruel = 12;
    public const int Normal = 13;
    public const int Maniacal = 14;

    public static string NameOf(int personality) => personality switch
    {
        Honorable => "Honorable",
        Traitorous => "Traitorous",
        Smart => "Smart",
        Dumb => "Dumb",
        Brave => "Brave",
        Fearful => "Fearful",
        Kind => "Kind",
        Cruel => "Cruel",
        Normal => "Normal",
        Maniacal => "Maniacal",
        _ => "Plain",
    };

    static readonly int[] Named = [Honorable, Traitorous, Smart, Dumb, Brave, Fearful, Kind, Cruel, Normal, Maniacal];

    /// <summary>True for the ten personalities the game names (others read as "Plain").</summary>
    public static bool IsNamed(int personality) => Array.IndexOf(Named, personality) >= 0;

    /// <summary>The personality named <paramref name="name"/> (case-insensitive), or 0.</summary>
    public static int Parse(string? name)
    {
        foreach (int p in Named)
            if (string.Equals(NameOf(p), name?.Trim(), StringComparison.OrdinalIgnoreCase)) return p;
        return 0;
    }
}

/// <summary>
/// Definition of one behavioral or social trait owned by Living Voices.
/// Built-in traits live in <see cref="TraitCatalog"/>; external code mods may register additional traits via <see cref="LivingVoicesApi.RegisterTrait"/>.
/// </summary>
public sealed record LivingTrait
{
    /// <summary>Stable lowercase identifier saved with characters (for example, "thrifty" or "loner").</summary>
    public required string Id { get; init; }

    /// <summary>Display name shown in the character panel and Living Voices inspector once known.</summary>
    public required string Name { get; init; }

    /// <summary>Short plain-English summary shown in tooltips once known.</summary>
    public required string Summary { get; init; }

    /// <summary>True for the purely social traits governing closeness, trust, grudges, and group dynamics.</summary>
    public bool Social { get; init; }

    /// <summary>
    /// Stock Kenshi personality tags allowed to roll this trait. Empty means open to every personality except <see cref="ExcludedPersonalities"/>.
    /// </summary>
    public int[] AllowedPersonalities { get; init; } = [];

    /// <summary>Stock Kenshi personality tags barred from rolling this trait when <see cref="AllowedPersonalities"/> is empty.</summary>
    public int[] ExcludedPersonalities { get; init; } = [];

    /// <summary>True when robots (<c>Race.IsRobot</c>) may never roll this trait (food and sleep traits).</summary>
    public bool SkipRobots { get; init; }

    /// <summary>True when this trait is criminal and reveals only when caught, audited, or exposed.</summary>
    public bool Criminal { get; init; }

    /// <summary>Trait identifiers that cannot appear on the same character as this trait.</summary>
    public string[] Conflicts { get; init; } = [];

    /// <summary>Gentle additive bias applied to the character's continuous axes when rolled (never overrides custom editor sliders).</summary>
    public int WarmthBias { get; init; }
    public int BoldnessBias { get; init; }
    public int PrideBias { get; init; }
    public int CadenceBias { get; init; }

    public bool EligibleFor(int personality, bool isRobot)
    {
        if (SkipRobots && isRobot) return false;
        if (AllowedPersonalities.Length == 0)
            return !Array.Exists(ExcludedPersonalities, p => p == personality);
        return Array.Exists(AllowedPersonalities, p => p == personality);
    }
}

/// <summary>
/// One trait held by a character: its stable id, whether the player knows it yet, and progress toward revealing it through behavior.
/// </summary>
public sealed class TraitEntry
{
    public string Id { get; init; } = "";
    public bool Known { get; set; }
    public int Progress { get; set; }
}

/// <summary>
/// Catalog of all 38 built-in Living Voices traits (29 migrated behavioral traits plus 9 purely social traits),
/// with deterministic rolling, conflict checking, and custom trait registration.
/// </summary>
public static class TraitCatalog
{
    // Money and staying (5)
    public const string Thrifty = "thrifty";
    public const string Greedy = "greedy";
    public const string Loyal = "loyal";
    public const string Fickle = "fickle";
    public const string Spendthrift = "spendthrift";

    // Work (3)
    public const string JackOfAllTrades = "jack_of_all_trades";
    public const string Workhorse = "workhorse";
    public const string Idler = "idler";

    // Food and sleep (2, no robots)
    public const string Hardy = "hardy";
    public const string HeavySleeper = "heavy_sleeper";

    // Town draw (3)
    public const string WellLiked = "well_liked";
    public const string Troublemaker = "troublemaker";
    public const string Recruiter = "recruiter";

    // Crime and witnesses (6)
    public const string LightFingered = "light_fingered";
    public const string Corrupt = "corrupt";
    public const string Upright = "upright";
    public const string Gossip = "gossip";
    public const string Snitch = "snitch";
    public const string Paranoid = "paranoid";

    // Trade and temperament (3)
    public const string Shrewd = "shrewd";
    public const string SoftHearted = "soft_hearted";
    public const string SilverTongue = "silver_tongue";

    // Order and harshness (3)
    public const string Strict = "strict";
    public const string Zealous = "zealous";
    public const string Organized = "organized";

    // Courage, vigilance, and gullibility (4)
    public const string Stalwart = "stalwart";
    public const string Cautious = "cautious";
    public const string SharpEyed = "sharp_eyed";
    public const string Gullible = "gullible";

    // Purely social (9)
    public const string Loner = "loner";
    public const string FastFriend = "fast_friend";
    public const string Cliquish = "cliquish";
    public const string GrudgeHolder = "grudge_holder";
    public const string Forgiving = "forgiving";
    public const string Peacemaker = "peacemaker";
    public const string Deferential = "deferential";
    public const string Cynical = "cynical";
    public const string Protective = "protective";

    public const int DefaultRevealThreshold = 3;

    public static readonly IReadOnlyList<LivingTrait> BuiltIn =
    [
        // Money and staying (5)
        new()
        {
            Id = Thrifty, Name = "Thrifty",
            Summary = "Watches coin and supplies closely, speaks sparingly about spending, and respects practical deeds.",
            AllowedPersonalities = [StockPersonality.Honorable, StockPersonality.Smart, StockPersonality.Normal, StockPersonality.Fearful],
            Conflicts = [Greedy, Spendthrift],
            CadenceBias = -8,
        },
        new()
        {
            Id = Greedy, Name = "Greedy",
            Summary = "Pushes for bigger shares, complains about lean spoils, and loses trust quickly when stiffed.",
            AllowedPersonalities = [StockPersonality.Traitorous, StockPersonality.Cruel, StockPersonality.Maniacal],
            Conflicts = [Thrifty, Loyal],
            WarmthBias = -12, PrideBias = 12,
        },
        new()
        {
            Id = Loyal, Name = "Loyal",
            Summary = "Earned warmth and trust hold steady over long quiet stretches, and stands by allies in speech.",
            AllowedPersonalities = [StockPersonality.Honorable, StockPersonality.Kind, StockPersonality.Brave, StockPersonality.Normal],
            Conflicts = [Greedy, Fickle, Corrupt],
            WarmthBias = 12,
        },
        new()
        {
            Id = Fickle, Name = "Fickle",
            Summary = "Bonds drift back toward neutral faster and spirits sour quickly after rough stretches.",
            AllowedPersonalities = [StockPersonality.Dumb, StockPersonality.Maniacal, StockPersonality.Fearful],
            Conflicts = [Loyal, Hardy, Protective],
        },
        new()
        {
            Id = Spendthrift, Name = "Spendthrift",
            Summary = "Lively around taverns and trade, quick to talk about buying rounds and enjoying hard-earned coin.",
            ExcludedPersonalities = [StockPersonality.Smart],
            Conflicts = [Thrifty],
            WarmthBias = 6, CadenceBias = 10,
        },

        // Work (3)
        new()
        {
            Id = JackOfAllTrades, Name = "Jack of all trades",
            Summary = "Practical and adaptable, quick with hands-on remarks on the road and at camp.",
            AllowedPersonalities = [StockPersonality.Smart, StockPersonality.Normal],
        },
        new()
        {
            Id = Workhorse, Name = "Workhorse",
            Summary = "Shrugs off weariness longer than most, respects hard workers, and grumbles about slackers.",
            AllowedPersonalities = [StockPersonality.Brave, StockPersonality.Honorable, StockPersonality.Dumb, StockPersonality.Normal],
            Conflicts = [Idler],
        },
        new()
        {
            Id = Idler, Name = "Idler",
            Summary = "Grows weary sooner and jokes or grumbles about long marches and heavy chores.",
            AllowedPersonalities = [StockPersonality.Dumb, StockPersonality.Traitorous, StockPersonality.Maniacal],
            Conflicts = [Workhorse, Strict, Stalwart],
        },

        // Food and sleep (2, no robots)
        new()
        {
            Id = Hardy, Name = "Hardy",
            Summary = "Slow to show weariness or complain about wounds, brushing off injuries when patched up.",
            AllowedPersonalities = [StockPersonality.Brave, StockPersonality.Cruel],
            SkipRobots = true,
            Conflicts = [Fickle],
            BoldnessBias = 8,
        },
        new()
        {
            Id = HeavySleeper, Name = "Heavy sleeper",
            Summary = "Groggy in early chatter and slow to warm up to dawn starts.",
            SkipRobots = true,
        },

        // Presence and draw (3)
        new()
        {
            Id = WellLiked, Name = "Well liked",
            Summary = "Easy to get along with; others gain extra warmth toward them during everyday chatter.",
            AllowedPersonalities = [StockPersonality.Kind, StockPersonality.Honorable, StockPersonality.Normal],
            Conflicts = [Troublemaker, Loner],
            WarmthBias = 15,
        },
        new()
        {
            Id = Troublemaker, Name = "Troublemaker",
            Summary = "Stirs sharper teasing and higher tension in tavern talk, nudging rivals further apart.",
            AllowedPersonalities = [StockPersonality.Cruel, StockPersonality.Maniacal, StockPersonality.Traitorous],
            Conflicts = [WellLiked, Peacemaker],
            WarmthBias = -15, BoldnessBias = 12,
        },
        new()
        {
            Id = Recruiter, Name = "Recruiter",
            Summary = "Gives newcomers a warm welcome and builds quick initial rapport when new companions join.",
            AllowedPersonalities = [StockPersonality.Smart, StockPersonality.Kind, StockPersonality.Brave],
            CadenceBias = 10,
        },

        // Crime and witnesses (6)
        new()
        {
            Id = LightFingered, Name = "Light-fingered",
            Summary = "Sticky fingers and an eye for unguarded pockets; stays hidden unless caught or exposed.",
            AllowedPersonalities = [StockPersonality.Traitorous, StockPersonality.Maniacal],
            Criminal = true,
            Conflicts = [Upright],
        },
        new()
        {
            Id = Corrupt, Name = "Corrupt",
            Summary = "Sees every rule as negotiable and shrugs off witnessing minor crimes without losing respect.",
            AllowedPersonalities = [StockPersonality.Traitorous],
            Criminal = true,
            Conflicts = [Upright, Loyal, Zealous, Paranoid],
        },
        new()
        {
            Id = Upright, Name = "Upright",
            Summary = "Strict judge of character who loses trust and respect sharply toward anyone caught committing a crime.",
            AllowedPersonalities = [StockPersonality.Honorable],
            Conflicts = [LightFingered, Corrupt],
            PrideBias = 10,
        },
        new()
        {
            Id = Gossip, Name = "Gossip",
            Summary = "Talks often, spreads ripples of distrust after witnessed trouble, and uncovers hidden traits around them sooner.",
            Conflicts = [Loner],
            CadenceBias = 18,
        },
        new()
        {
            Id = Snitch, Name = "Snitch",
            Summary = "Drops trust sharply on witnessed crimes and brings them up quickly out of self-preservation.",
            AllowedPersonalities = [StockPersonality.Fearful, StockPersonality.Traitorous, StockPersonality.Smart],
        },
        new()
        {
            Id = Paranoid, Name = "Paranoid",
            Summary = "Discounts casual warmth heavily, builds trust very slowly, and keeps a suspicious tone around strangers.",
            AllowedPersonalities = [StockPersonality.Fearful, StockPersonality.Maniacal, StockPersonality.Traitorous],
            Conflicts = [Corrupt, Gullible, FastFriend],
            WarmthBias = -14,
        },

        // Trade and temperament (3)
        new()
        {
            Id = Shrewd, Name = "Shrewd",
            Summary = "Measures deeds and margins over flattery, weighing every bargain and risk carefully.",
            AllowedPersonalities = [StockPersonality.Smart, StockPersonality.Cruel, StockPersonality.Traitorous],
            Conflicts = [Gullible, SoftHearted],
            PrideBias = 10,
        },
        new()
        {
            Id = SoftHearted, Name = "Soft-hearted",
            Summary = "Gentle when patching up or grieving, and forms deep warmth and respect for anyone who helps an ally.",
            AllowedPersonalities = [StockPersonality.Kind, StockPersonality.Dumb, StockPersonality.Honorable, StockPersonality.Normal],
            Conflicts = [Strict, Zealous, Shrewd],
            WarmthBias = 16,
        },
        new()
        {
            Id = SilverTongue, Name = "Silver tongue",
            Summary = "Smooth talker whose casual chatter carries extra warmth and takes the sting out of tense moments.",
            AllowedPersonalities = [StockPersonality.Smart, StockPersonality.Traitorous, StockPersonality.Kind],
            CadenceBias = 14,
        },

        // Order and harshness (3)
        new()
        {
            Id = Strict, Name = "Strict",
            Summary = "Stern and rule-minded in speech, expecting discipline after fights and holding little patience for slackers.",
            AllowedPersonalities = [StockPersonality.Honorable, StockPersonality.Cruel],
            Conflicts = [SoftHearted, Idler],
            WarmthBias = -10, PrideBias = 12,
        },
        new()
        {
            Id = Zealous, Name = "Zealous",
            Summary = "Fierce and uncompromising in battle and crime reactions, respecting grit and scorning hesitation.",
            AllowedPersonalities = [StockPersonality.Cruel, StockPersonality.Maniacal, StockPersonality.Brave],
            Conflicts = [SoftHearted, Corrupt, Cautious],
            BoldnessBias = 16, PrideBias = 14,
        },
        new()
        {
            Id = Organized, Name = "Organized",
            Summary = "Steady, methodical speaker who keeps track of gear, routes, and reliable companions.",
            AllowedPersonalities = [StockPersonality.Smart, StockPersonality.Honorable, StockPersonality.Normal],
        },

        // Courage, vigilance, and gullibility (4)
        new()
        {
            Id = Stalwart, Name = "Stalwart",
            Summary = "Resists rattled nerves after heavy fights and knockouts, steadying allies when things turn rough.",
            AllowedPersonalities = [StockPersonality.Brave, StockPersonality.Honorable],
            Conflicts = [Cautious, Idler],
            BoldnessBias = 16,
        },
        new()
        {
            Id = Cautious, Name = "Cautious",
            Summary = "Stays rattled longer after close calls and urges companions to check the flanks and patch up early.",
            AllowedPersonalities = [StockPersonality.Fearful, StockPersonality.Smart],
            Conflicts = [Stalwart, Zealous],
            BoldnessBias = -16,
        },
        new()
        {
            Id = SharpEyed, Name = "Sharp-eyed",
            Summary = "Observant on the road and quick to spot trouble or suspicious movement nearby.",
            AllowedPersonalities = [StockPersonality.Smart, StockPersonality.Fearful, StockPersonality.Brave],
        },
        new()
        {
            Id = Gullible, Name = "Gullible",
            Summary = "Takes friendly talk at face value, warms up easily from chatter, and rarely suspects foul play.",
            AllowedPersonalities = [StockPersonality.Dumb, StockPersonality.Kind],
            Conflicts = [Shrewd, Paranoid, Cynical],
            WarmthBias = 8,
        },

        // Purely social (9)
        new()
        {
            Id = Loner, Name = "Loner",
            Summary = "Prefers solitude, initiates chatter rarely, warms up very slowly, and keeps replies brief.",
            Social = true,
            AllowedPersonalities = [StockPersonality.Fearful, StockPersonality.Smart, StockPersonality.Cruel, StockPersonality.Traitorous, StockPersonality.Brave, StockPersonality.Maniacal],
            Conflicts = [WellLiked, Gossip, FastFriend],
            CadenceBias = -20, WarmthBias = -10,
        },
        new()
        {
            Id = FastFriend, Name = "Fast friend",
            Summary = "Warms up quickly to new faces, starts friendly chatter often, and bonds rapidly with companions.",
            Social = true,
            AllowedPersonalities = [StockPersonality.Kind, StockPersonality.Normal, StockPersonality.Dumb, StockPersonality.Brave],
            Conflicts = [Paranoid, Loner, Cliquish],
            WarmthBias = 16, CadenceBias = 14,
        },
        new()
        {
            Id = Cliquish, Name = "Cliquish",
            Summary = "Builds deep bonds with their inner circle while staying cool and slow to warm up toward outsiders.",
            Social = true,
            AllowedPersonalities = [StockPersonality.Honorable, StockPersonality.Fearful, StockPersonality.Cruel, StockPersonality.Traitorous],
            Conflicts = [FastFriend],
            PrideBias = 8,
        },
        new()
        {
            Id = GrudgeHolder, Name = "Grudge-holder",
            Summary = "Hostility fades very slowly, avoidance lasts much longer, and old slights keep resurfacing in dialogue.",
            Social = true,
            AllowedPersonalities = [StockPersonality.Cruel, StockPersonality.Traitorous, StockPersonality.Maniacal, StockPersonality.Honorable],
            Conflicts = [Forgiving, Peacemaker],
            PrideBias = 16, WarmthBias = -10,
        },
        new()
        {
            Id = Forgiving, Name = "Forgiving",
            Summary = "Bad blood softens faster over time, helpful deeds clear hostility quickly, and avoidance cools fast.",
            Social = true,
            AllowedPersonalities = [StockPersonality.Kind, StockPersonality.Normal, StockPersonality.Dumb, StockPersonality.Honorable],
            Conflicts = [GrudgeHolder],
            WarmthBias = 12, PrideBias = -12,
        },
        new()
        {
            Id = Peacemaker, Name = "Peacemaker",
            Summary = "Softens tense exchanges when nearby and gradually cools down hostility between rivals in earshot.",
            Social = true,
            AllowedPersonalities = [StockPersonality.Kind, StockPersonality.Honorable, StockPersonality.Smart, StockPersonality.Normal],
            Conflicts = [Troublemaker, GrudgeHolder],
            WarmthBias = 12,
        },
        new()
        {
            Id = Deferential, Name = "Deferential",
            Summary = "Gains respect faster toward capable fighters, medics, and leaders, and speaks with open deference.",
            Social = true,
            AllowedPersonalities = [StockPersonality.Fearful, StockPersonality.Honorable, StockPersonality.Kind, StockPersonality.Dumb, StockPersonality.Normal],
            Conflicts = [Cynical],
            PrideBias = -12,
        },
        new()
        {
            Id = Cynical, Name = "Cynical",
            Summary = "Shrugs off casual pleasantries and only shifts trust or respect through costly deeds, though once earned it holds.",
            Social = true,
            AllowedPersonalities = [StockPersonality.Smart, StockPersonality.Traitorous, StockPersonality.Cruel, StockPersonality.Fearful],
            Conflicts = [Gullible, Deferential],
            WarmthBias = -10, PrideBias = 8,
        },
        new()
        {
            Id = Protective, Name = "Protective",
            Summary = "Takes harm or slights against close friends personally and pushes back sharply against whoever wronged them.",
            Social = true,
            AllowedPersonalities = [StockPersonality.Brave, StockPersonality.Honorable, StockPersonality.Kind],
            Conflicts = [Fickle],
            BoldnessBias = 10, WarmthBias = 8,
        },
    ];

    static readonly object s_gate = new();
    static readonly Dictionary<string, LivingTrait> s_byId = BuildIndex();
    static readonly List<LivingTrait> s_custom = [];

    static Dictionary<string, LivingTrait> BuildIndex()
    {
        var map = new Dictionary<string, LivingTrait>(StringComparer.Ordinal);
        foreach (var t in BuiltIn) map[t.Id] = t;
        return map;
    }

    public static bool RegisterCustom(LivingTrait trait)
    {
        ArgumentNullException.ThrowIfNull(trait);
        if (string.IsNullOrWhiteSpace(trait.Id) || string.IsNullOrWhiteSpace(trait.Name)) return false;
        lock (s_gate)
        {
            if (s_byId.ContainsKey(trait.Id)) return false;
            s_byId[trait.Id] = trait;
            s_custom.Add(trait);
            return true;
        }
    }

    public static LivingTrait? Find(string? id)
    {
        if (string.IsNullOrEmpty(id)) return null;
        lock (s_gate) return s_byId.GetValueOrDefault(id);
    }

    public static List<LivingTrait> All()
    {
        lock (s_gate)
        {
            var list = new List<LivingTrait>(BuiltIn.Count + s_custom.Count);
            list.AddRange(BuiltIn);
            list.AddRange(s_custom);
            return list;
        }
    }

    public static bool Conflicts(LivingTrait a, LivingTrait b)
    {
        if (string.Equals(a.Id, b.Id, StringComparison.Ordinal)) return true;
        if (Array.Exists(a.Conflicts, c => string.Equals(c, b.Id, StringComparison.Ordinal))) return true;
        if (Array.Exists(b.Conflicts, c => string.Equals(c, a.Id, StringComparison.Ordinal))) return true;
        return false;
    }

    /// <summary>
    /// Deterministically rolls 1 to 3 non-conflicting traits gated by stock Kenshi personality and robot status.
    /// </summary>
    public static List<TraitEntry> RollTraits(ulong worldSeed, ulong lastingId, RngPurpose purpose, int basePersonality, bool isRobot)
    {
        var all = All();
        var eligible = new List<LivingTrait>(all.Count);
        foreach (var t in all)
            if (t.EligibleFor(basePersonality, isRobot))
                eligible.Add(t);
        if (eligible.Count == 0) return [];

        // 1 trait (~25%), 2 traits (~50%), 3 traits (~25%), bounded by available non-conflicting traits.
        ulong countRoll = Rng.Hash(worldSeed, lastingId, purpose, 7301UL);
        int bucket = Rng.Int(countRoll, 4);
        int targetCount = bucket == 0 ? 1 : bucket == 3 ? 3 : 2;
        targetCount = Math.Min(targetCount, eligible.Count);

        var picked = new List<LivingTrait>(targetCount);
        for (int attempt = 0; attempt < 32 && picked.Count < targetCount && eligible.Count > 0; attempt++)
        {
            ulong h = Rng.Hash(worldSeed, lastingId, purpose, 7400UL + (ulong)attempt);
            int idx = Rng.Int(h, eligible.Count);
            var cand = eligible[idx];
            eligible.RemoveAt(idx);

            bool clash = false;
            for (int i = 0; i < picked.Count; i++)
            {
                if (Conflicts(picked[i], cand))
                {
                    clash = true;
                    break;
                }
            }
            if (!clash) picked.Add(cand);
        }

        var result = new List<TraitEntry>(picked.Count);
        foreach (var t in picked)
            result.Add(new TraitEntry { Id = t.Id, Known = false, Progress = 0 });
        return result;
    }
}
