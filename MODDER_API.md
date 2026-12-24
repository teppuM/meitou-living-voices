# Living Voices Modder API (`LivingVoices.LivingVoicesApi`, `ApiVersion = 2`)

Other MeitouClient mods can read and call `LivingVoices.LivingVoicesApi` by reflection with zero hard dependency. Look up the type on first tick (assemblies load in any order) and call from the simulation thread.

## Reflection Lookup

```csharp
var lvApi = AppDomain.CurrentDomain.GetAssemblies()
    .FirstOrDefault(a => a.GetName().Name == "LivingVoices")
    ?.GetType("LivingVoices.LivingVoicesApi");

int version = lvApi?.GetField("ApiVersion")?.GetValue(null) is int v ? v : 0;
```

## Settled Surface (`ApiVersion = 2`)

- `const int ApiVersion = 2`
- `bool IsReady(World world)`: true when Living Voices is active for `world`.
- `IReadOnlyList<string> CoveredMemoryKinds()`: exact list of `MemoryKind` names Living Voices actively records and talks about in dialogue:
  `SavedMyLife`, `CarriedMeOut`, `PutMeToBed`, `FreedFromCage`, `FoughtTogether`, `FriendlyFire`, `SawMeFall`, `WitnessedCrime`, `TradedTogether`, `RecruitedTogether`, `SharedRoads`, `LostMutualFriend`, `UnresolvedExchange`, `GrewBolder`, `Hardened`, `WarmedUp`, `Humbled`, `SnappedAtAlly`, `FallenKin`, `PartedWays`.
- `bool IsMemoryKindCovered(string memoryKind)`: case-insensitive check against `CoveredMemoryKinds()`.
- `IReadOnlyList<string> CoveredTopics()`: live dialogue topics Living Voices speaks about:
  `PatchingUp`, `AfterBattle`, `RoadArrival`, `TavernChatter`, `Grief`, `CrimeReaction`, `CombatTaunt`, `AllyDown`.
- `void RecordEvent(World world, ulong observerId, ulong targetId, int dWarmth, int dTrust, int dRespect, MemoryKind memory = MemoryKind.None, string detail = "", int strength = 3)`: records a directional regard shift and optional shared memory by character lasting IDs.
- `bool RecordEventByName(World world, ulong observerId, ulong targetId, int dWarmth, int dTrust, int dRespect, string memoryKind = "", string detail = "", int strength = 3)`: reflection-friendly plain-string overload of `RecordEvent` (case-insensitive `MemoryKind` name, or `""` for regard-only). Never throws; returns `false` if `world` is not bound or `memoryKind` is unrecognized.
- `void NotifyHarmOrWrong(World world, ulong victimId, ulong culpritId, string detail = "")`: triggers `Protective` friend backlash and negative regard ripples by lasting IDs.
- `IReadOnlyList<ulong> GetCloseFriends(World world, ulong targetId, int minWarmth = 35)`: lasting IDs of characters with at least `minWarmth` effective Warmth toward `targetId`.
- `bool HasTrait(World world, ulong lastingId, string traitId)` / `bool RevealTrait(World world, ulong lastingId, string traitId)` / `bool NoteTraitActed(World world, ulong lastingId, string traitId, int steps = 1)`.
- `string GetKinRelationLabel(World world, ulong observerId, ulong targetId)`: returns the dynamic English kinship or found-family label for what `targetId` is to `observerId` (such as `"Sister"`, `"Uncle"`, `"Cousin"`, `"Clutchmate"`, `"Spouse"`, `"Mentor"`, or `""` when unrelated).
- `string GetRomanceStageName(World world, ulong actorId, ulong targetId)`: returns the active romance stage name between two characters (`"None"`, `"Courting"`, `"Partners"`, `"Spouses"`, `"ExAmicable"`, `"ExBitter"`).
- `bool IsLeader(World world, ulong lastingId)`: returns `true` when `lastingId` holds the sovereign `RankTier.Leader` rank.
- `bool RegisterDialoguePack(string jsonPath)` / `bool RegisterDialoguePackJson(string json, string sourceLabel = "external")` / `int RegisterDialogueFolder(string folderPath)`: load custom or override JSON dialogue packs. Register voices and `speciesGroups` before the first character is rolled (at mod start), so characters can be given them.

## Species kinship groups (`speciesGroups`)

Kinship and romance rules are data-driven rather than hardcoding Kenshi race names. `dialogue/00-voices.json` declares the default `speciesGroups`, and any pack can add or override groups by `id` (or clear earlier ones with `"replaceSpeciesGroups": true`):

```json
{
  "speciesGroups": [
    { "id": "human", "label": "Human", "model": "lineage", "races": ["Greenlander", "Scorchlander"] },
    { "id": "hiver", "label": "Hiver", "model": "clutch", "natalTerm": "Clutchmate", "organicRomance": false, "races": ["*Hive*"] },
    { "id": "skeleton", "label": "Skeleton", "model": "synthetic", "organicRomance": false, "races": ["*Skeleton*", "P4 Unit", "Soldierbot", "Screamer*"] }
  ]
}
```

- `model`: `"lineage"` (full blood, adoptive, marriage, and in-law family tree within the same `id` group), `"clutch"` (hive/brood `natalTerm` ties instead of biological parents/uncles/cousins, plus adoptive/sworn/mentor ties), `"synthetic"` (robots: zero blood ties and zero romance, while supporting adoptive, sworn-sibling, and mentor/apprentice ties), or `"none"` (excluded).
- Unlisted modded races infer automatically from engine race flags (`Race.IsRobot` -> `synthetic`, single-gender -> `clutch`, two-sex organic -> `lineage` per race).
- Line `when` conditions also support boolean `"speakerLeader"`, `"listenerLeader"`, `"adoptive"`, `"vendetta"`, `"overprotective"`, and comma-separated list conditions `"kin"` (`Parent`, `Child`, `Sibling`, `Clutchmate`, `ExtendedKin`, `Spouse`, `SwornSibling`, `Mentor`, `Apprentice`) and `"romance"` (`Courting`, `Partners`, `Spouses`, `ExAmicable`, `ExBitter`).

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
| `partnerTerm` | What an organic speaker calls a warm romantic partner or spouse (`"love"`, `"dear"`, or `""` for none) [none] |
| `usesSiblingTerms`, `usesApprenticeTerms`, `usesMentorTerms` | Whether the voice occasionally adds informal kin address terms (`"bro"`/`"sis"` on binary-gendered organic siblings/sworn kin, `"kid"` on organic apprentices, `"mentor"` on mentors) [false] |
| `usesNames` | Addresses people by name in friendly talk [false] |
| `interjections` | Its own wording for the game's short stock lines, keyed by the game's exact text (`"Hey!": "Oi."`) [none] |

## Lines in other languages

A pack's lines can be shown in the player's game language. Put the texts beside the pack's folder, one folder per language code (`ru_RU`, `fr_FR`, `es_ES`, `zh_CN` and so on) and one file per pack, with the pack's own file name:

```
MyMod/dialogue/20-my-pack.json
MyMod/translations/fr_FR/20-my-pack.json
```

```json
{ "language": "fr_FR", "packId": "my_pack", "properStarts": ["Admag"], "lines": { "my_line_01": "Salle calme.", "my_line_02": "On va à {town} ?" } }
```

- `lines` maps a line's id (or a moniker's id) to its text. A line without a text stays English. Which line is spoken never depends on the language, so saves and multiplayer are unaffected; in a shared game everyone reads the host's language.
- A text must use the same event names (`{town}`, `{enemy}`, `{dead}`, `{crime}`) as its English line, or it is refused and the log says so. `{listener}`, `{speaker}` and the other names work as in English. `{lex:...}` words are not used: write the word itself.
- `{me:beau|belle}` picks a word by the speaker's sex and `{you:beau|belle}` by the listener's, male first; `{subject:...|...}` and `{dead:...|...}` do the same for the person the line names. In memory lines (`memory.*`) the dead person's sex is not known and the male form is used.
- `{town:in}`, `{town:to}` and `{town:from}` give the town with its preposition, and other forms (`{town:gen}`) or faction cases (`{enemy:gen}`, `{hunter:gen}`) work the same way, from the tables below. Without an entry the plain name is used.
- Optional tables in the same language folder, each adding to what is loaded: `words.json` (`crimes` and `fallbacks`), `terms.json` (the English address term, such as `pal`, to its translation), `towns.json` (`towns`: the town's shown name to its forms; `other`: a pattern per form for every other town, with `{name}`) and `factions.json` (the faction's shown name to its forms, `name` being the form with its article). In French and Spanish a `de`, `a` or `à` written right before `{enemy}` or `{hunter}` is joined with that article where the language does (`du`, `des`, `au`, `aux`, `del`, `al`), so a text writes `de {enemy}` and never the joined word itself.

This works for a folder or a file registered through the calls above. A pack registered as a JSON string stays English.

## Regions, money and growth

Where the speaker is and what the player's faction holds are pack data too:

- `regions` maps a key to the game regions it covers, each named by its region (BIOME_GROUP) name or its record id; ids keep matching in a game whose region names are translated. Outdoors and away from towns, idle talk and arrivals then draw on `situation.biome.<key>`. A later pack's claim on a region wins.
- `wealth` maps a key to the least money the player's faction must hold for it (`{"broke": 0, "getting_by": 1500, "loaded": 35000}`); the highest tier reached gives `situation.wealth.<key>` to the player's own people. Only money counts, not gear.
- `"replacePlaces": true` withdraws every region and tier declared before the pack.

Someone carrying a person draws on `situation.carrying.ally` (their own faction or an allied one), `situation.carrying.bounty` (anyone else with an unclaimed bounty) or `situation.carrying.captive` (anyone else), and falls back to `situation.body.carrying` when that pool is empty or the carried one is dead.

Lines can also require `"hours": "5-23"`: game hours from the first up to the second, wrapping past midnight when the first is later (`"23-5"`). The broad `night` condition covers 19:00 to 4:59.

Personalities grow from lived events unless the player turns it off in Mod Settings: surviving a fight raises Boldness (more against worse than 1.3 enemies each), being knocked out or losing a limb in a fight lowers Pride, a friend's death or enslavement lowers Warmth, and first aid or a rescue from a warm squadmate raises it. Each step shrinks as an axis nears the end it moves toward. When an axis first crosses into a new band (in past 30, out past 20), squadmates nearby remember it, offered through `memory.grew_bolder`, `memory.hardened`, `memory.warmed_up` and `memory.humbled` (`{listener}` is the one who changed).
