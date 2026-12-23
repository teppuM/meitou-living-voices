# Living Voices

A standalone MeitouClient code mod that gives every living humanoid character in Kenshi a deterministic personality, behavioral and social traits, directional relationships, shared memories, and dynamic multi-speaker dialogue (no large language model required).

## Features
- **Deterministic personalities:** Every humanoid rolls one of 13 speaking voices (including `Earnest`, `Fatalist`, `Smooth`, `Eccentric` and the rare `Literally Silent`), four continuous temperament axes (`Warmth`, `Boldness`, `Pride`, `Cadence`), a cultural speech tag, and live mood driven by wounds, hunger, battle, and loss. Ships with 59 dialogue-verified canonical presets (`presets/vanilla-uniques.json`) plus a stable-seed fallback for all unique characters.
- **Personality growth:** Hard fights make characters bolder, knockouts and lost limbs humble them, losing friends hardens them, and kindness warms them; squadmates notice when someone changes (Mod Settings `Personality growth`).
- **Talk about the world:** Lines for ten regions out on the road, the town a character is in, the faction just fought, the friend who died, the crime seen, the squad's money, and who is being carried.
- **38 behavioral and social traits:** Characters roll 1 to 3 non-conflicting traits that start hidden and reveal organically through behavior and conversation.
- **Directional regard and shared memories:** Characters track separate `Warmth`, `Trust`, and `Respect` toward each individual they interact with, along with topic-gated shared memories (life-saving first aid, carrying allies out of danger, cage rescues, shared combat, friendly fire, witnessed crimes, lost friends, shared roads, and unresolved arguments).
- **Hierarchy and faction standing:** Supports `RankTier` deference and command (`Auto`, `Slave`, `Recruit`, `Member`, `Officer`, `Commander`), stranger introductions, nameless-NPC bond gating, and live faction-standing tone bias.
- **Overridable JSON dialogue packs:** Ships with 17,721 templates across 1,921 pools in 75 JSON packs (`dialogue/*.json`, including 57 unique character packs) supporting `merge`, `replacePools`, and `replaceAll` for mods and total conversions. Voices, regions, money tiers, concept lexicons, earned monikers, and hour limits are pack data too (`MODDER_API.md`).
- **Character editor and in-game inspector:** Customize Base Personality, Voice, Speech Culture, Vocabulary, Stress Style, Rank, Personality Axes, and up to three Traits on the Face tab (both at character creation and at any Plastic Surgeon); right-click any character for `Personality & bonds` to inspect their profile, revealed traits, bonds, and chatter log.
- **Multiplayer (MeitouClient 0.27.1 or newer):** Runs on the server; joined players see the same talk, the inspector and their own clan's chatter log, and can only change characters in squads their clan commands.
- **Modder interop:** Exposes a zero-dependency reflection API (`LivingVoices.LivingVoicesApi`, `ApiVersion = 1`, documented in `MODDER_API.md`), an optional write-only `PZAMeitouChronicle` bridge (`src/ChronicleBridge.cs`), and an optional read-only `The Wasteland Remembers` (`WastelandApi`) bridge (`src/WastelandBridge.cs`) for town heat, active hunts, and named rivals in road and tavern banter.
- **Languages:** The settings, the character editor's choices and descriptions, the character panel lines and the `Personality & bonds` window show in Russian, French, Spanish and Simplified Chinese when the game is set to one of them, and so does every spoken line (`translations/<language code>/`, one file per pack). Other mods' packs can carry translations the same way (`MODDER_API.md`).

## Building
Requires .NET 11 SDK and two official MeitouClient releases. The mod is two DLLs so one build runs on MeitouClient 0.27.0 and on 0.27.1 or newer: `LivingVoices.dll` (`src/`) is compiled against `0.27.0`, and `LivingVoices.Net.dll` (`net/`, the multiplayer commands and the view sent to joined players) against `0.27.1-nightly.20261213` or newer. The mod loads the second DLL itself, only on a game that has the multiplayer pieces it needs (`src/NetPlay.cs`); on 0.27.0 it logs that multiplayer support is off and everything else runs.

```bash
dotnet build net/LivingVoices.Net.csproj -c Release -p:MeitouBin=/path/to/MeitouClient-0.27.0/ -p:NetMeitouBin=/path/to/MeitouClient-0.27.1/
```

Building `net/` builds `src/` first. Put both DLLs, `meitou.json`, `dialogue/`, `presets/` and `locale/` in the mod folder.
