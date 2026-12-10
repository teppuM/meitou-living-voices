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
- `bool RegisterDialoguePack(string jsonPath)` / `bool RegisterDialoguePackJson(string json, string sourceLabel = "external")` / `int RegisterDialogueFolder(string folderPath)`: load custom or override JSON dialogue packs.
