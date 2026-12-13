# Living Voices Modder API (`LivingVoices.LivingVoicesApi`, `ApiVersion = 1`)

Other MeitouClient mods can read and call `LivingVoices.LivingVoicesApi` by reflection with zero hard dependency. Look up the type on first tick (assemblies load in any order) and call from the simulation thread.

## Reflection Lookup

```csharp
var lvApi = AppDomain.CurrentDomain.GetAssemblies()
    .FirstOrDefault(a => a.GetName().Name == "LivingVoices")
    ?.GetType("LivingVoices.LivingVoicesApi");

int version = lvApi?.GetField("ApiVersion")?.GetValue(null) is int v ? v : 0;
```

## Settled Surface (`ApiVersion = 1`)

- `const int ApiVersion = 1`
- `bool IsReady(World world)`: true when Living Voices is active for `world`.
- `IReadOnlyList<string> CoveredMemoryKinds()`: exact list of `MemoryKind` names Living Voices actively records and talks about in dialogue:
  `SavedMyLife`, `CarriedMeOut`, `PutMeToBed`, `FreedFromCage`, `FoughtTogether`, `FriendlyFire`, `SawMeFall`, `WitnessedCrime`, `TradedTogether`, `RecruitedTogether`, `SharedRoads`, `LostMutualFriend`, `UnresolvedExchange`.
- `bool IsMemoryKindCovered(string memoryKind)`: case-insensitive check against `CoveredMemoryKinds()`.
- `IReadOnlyList<string> CoveredTopics()`: live dialogue topics Living Voices speaks about:
  `PatchingUp`, `AfterBattle`, `RoadArrival`, `TavernChatter`, `Grief`, `CrimeReaction`, `CombatTaunt`, `AllyDown`.
- `void RecordEvent(World world, ulong observerId, ulong targetId, int dWarmth, int dTrust, int dRespect, MemoryKind memory = MemoryKind.None, string detail = "", int strength = 3)`: records a directional regard shift and optional shared memory by character lasting IDs.
- `bool RecordEventByName(World world, ulong observerId, ulong targetId, int dWarmth, int dTrust, int dRespect, string memoryKind = "", string detail = "", int strength = 3)`: reflection-friendly plain-string overload of `RecordEvent` (case-insensitive `MemoryKind` name, or `""` for regard-only). Never throws; returns `false` if `world` is not bound or `memoryKind` is unrecognized.
- `void NotifyHarmOrWrong(World world, ulong victimId, ulong culpritId, string detail = "")`: triggers `Protective` friend backlash and negative regard ripples by lasting IDs.
- `IReadOnlyList<ulong> GetCloseFriends(World world, ulong targetId, int minWarmth = 35)`: lasting IDs of characters with at least `minWarmth` effective Warmth toward `targetId`.
- `bool HasTrait(World world, ulong lastingId, string traitId)` / `bool RevealTrait(World world, ulong lastingId, string traitId)` / `bool NoteTraitActed(World world, ulong lastingId, string traitId, int steps = 1)`.
- `bool RegisterDialoguePack(string jsonPath)` / `bool RegisterDialoguePackJson(string json, string sourceLabel = "external")` / `int RegisterDialogueFolder(string folderPath)`: load custom or override JSON dialogue packs. Register voices before the first character is rolled (at mod start), so characters can be given them.

## Dialogue packs and voices

A pack is a JSON file in Living Voices' `dialogue` folder or one registered through the calls above. Its fields: `packId`, `version`, `pools` (pool key to a list of lines), `replacePools` (pool keys emptied before this pack's lines go in), `replaceAll` (empties every pool first), `properStarts` (words that keep their capital at the start of a line), `voices` and `replaceVoices`, and `regions`, `wealth` and `replacePlaces` (below).

Speaking voices are pack data too, so a conversion or a voice pack adds or replaces voices without code. The built-in nine are declared in `dialogue/00-voices.json`; pack `13-new-voices.json` declares four more beside its lines. A voice's `id` (letters and digits) is what lines name in `when.voice`, and in lower case it is the voice's part of the voice-keyed pool keys (`tavern.<id>.open`, `combat.taunt.<id>` and the rest; copy the list from any built-in voice). Declaring an id that already exists changes that voice in place; `"replaceVoices": true` withdraws every voice declared before the pack, and the pack's own `voices` then stand alone. Saves store voice ids: a character whose voice no loaded pack declares speaks as the active voice nearest their own four axes, and gets their voice back if the pack returns. At most 63 voices load. A line that names a voice no pack declares never plays, and the log says so.

Voice fields (defaults in brackets):

| Field | What it does |
|---|---|
| `id`, `label` | The name lines use, and the name shown in the inspector and character editor [label: the id] |
| `centre` | Warmth, Boldness, Pride and Cadence the voice's characters roll around, each -100 to 100; rolls land up to 35 either side [0, 0, 0, 0] |
| `rollWeights` | Chance weight per Kenshi stock personality (`Honorable`, `Traitorous`, `Smart`, `Dumb`, `Brave`, `Fearful`, `Kind`, `Cruel`, `Normal`, `Maniacal`), and `default` for characters with none of those; heavier voices are tried first, ties in load order [0] |
| `cultureWeights` | Weight added for a speech culture (`Neutral`, `Shek`, `Hive`, `Skeleton`, `HolyNation`, `Swamp`, `UnitedCities`) [none] |
| `rareOneIn` | A rare voice, rolled before the weighted pick with one chance in this many (Literally Silent: 35) [0, not rare] |
| `silent` | Never speaks or starts talk [false] |
| `tauntMinBoldness` | Lowest Boldness at which it taunts in combat; -100 always, 101 never [25] |
| `warmsToAllies` | Warms to strangers from an allied faction [true] |
| `defiesSuperiorsWhenDisrespected` | No deference to a superior it holds in low respect [false] |
| `kindToSlaves` | Speaks kindly to slaves [false] |
| `holdsBackWithStrangers` | Holds back its introduction from strangers who are not allies [false] |
| `staysOpenWithColdFactions` | Still introduces itself to strangers from a cold faction (such a voice never uses `intro.hold.<id>` unless it also holds back) [false] |
| `defiantAsSlave` | Talks back as a slave [false] |
| `sharpTerm` | What it calls someone it disrespects when pushing back [none] |
| `petName`, `petNameRespected` | What it calls a warm, trusted friend, and one it also respects (`""` uses `petName`) [`pal`, `old friend`] |
| `usesNames` | Addresses people by name in friendly talk [false] |
| `interjections` | Its own wording for the game's short stock lines, keyed by the game's exact text (`"Hey!": "Oi."`) [none] |

## Regions, money and growth

Where the speaker is and what the player's faction holds are pack data too:

- `regions` maps a key to the game regions it covers, each named by its region (BIOME_GROUP) name or its record id; ids keep matching in a game whose region names are translated. Outdoors and away from towns, idle talk and arrivals then draw on `situation.biome.<key>`. A later pack's claim on a region wins.
- `wealth` maps a key to the least money the player's faction must hold for it (`{"broke": 0, "getting_by": 1500, "loaded": 35000}`); the highest tier reached gives `situation.wealth.<key>` to the player's own people. Only money counts, not gear.
- `"replacePlaces": true` withdraws every region and tier declared before the pack.

Someone carrying a person draws on `situation.carrying.ally` (their own faction or an allied one), `situation.carrying.bounty` (anyone else with an unclaimed bounty) or `situation.carrying.captive` (anyone else), and falls back to `situation.body.carrying` when that pool is empty or the carried one is dead.

Lines can also require `"hours": "5-23"`: game hours from the first up to the second, wrapping past midnight when the first is later (`"23-5"`). The broad `night` condition covers 19:00 to 4:59.

Personalities grow from lived events unless the player turns it off in Mod Settings: surviving a fight raises Boldness (more against worse than 1.3 enemies each), being knocked out or losing a limb in a fight lowers Pride, a friend's death or enslavement lowers Warmth, and first aid or a rescue from a warm squadmate raises it. Each step shrinks as an axis nears the end it moves toward. When an axis first crosses into a new band (in past 30, out past 20), squadmates nearby remember it, offered through `memory.grew_bolder`, `memory.hardened`, `memory.warmed_up` and `memory.humbled` (`{listener}` is the one who changed).
