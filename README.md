# Parsek

[![tests](https://github.com/vl3c/Parsek/actions/workflows/tests.yml/badge.svg?branch=main&event=push)](https://github.com/vl3c/Parsek/actions/workflows/tests.yml)

![Parsek](img/ksp-parsek-stylized.jpg)

*Persistent universe KSP with a timeline you can rewind: parallel and rewatchable missions, re-flyable dropped stages, automated supply routes, mission profiles and more.*

**Time-rewind mission recording and logistics for KSP1.** A persistent universe on a single timeline: finish a mission and go back to fly a new one in parallel, turn a cargo run into an automated supply route that keeps delivering to the vessels it docked with, go back and fly the stages you dropped, rewatch any of your missions, and get a NASA-style profile of every mission.

> **Developed with AI assistance.** Parsek's code and documentation are written with AI (Claude Code) under human supervision, so treat everything in this repository as AI-generated.

> **Read this before installing.** Parsek changes many of KSP's core systems: career, crew, contracts, saving and loading, time warp and how vessels appear. **Most other mods are not supported** - only those under [Supported Mods](#supported-mods) are tested. Parsek backs up an existing save the first time it opens it.

## Main Features

### Timeline and rewind

Your whole game lives on one timeline. Every flight is recorded and added to it automatically, together with every contract, purchase and reward, in time order. Rewind to any earlier launch, or use Warp to time in the Timeline window to jump to any date, back or forward. Going back returns the date, research and buildings to that moment, and everything you already flew replays around you as ghost vessels: full replicas of your ships flying their recorded paths, with real parts, engine flames and staging. When a replay ends, a vessel that survived its flight becomes real again where it ended, crew and all. Nothing is ever paid twice, and a rewind cannot break a flight you already flew.

### Parallel missions

A two-year trip to Duna no longer freezes your space program. Rewind to the day after it launched and fly a Mun landing, a station crew swap and a rescue; the Duna ship keeps flying through all of them, and they all happen in the same game.

### Logistics and supply routes

Fly a cargo run once and turn it into an automated supply route. It repeats on its own and delivers the same cargo to the same vessels every run, on one planet or between planets, and routes chain, so one depot can feed others. A route can carry cargo its own run mined, and routes cost no funds.

### Re-Fly unfinished flights

When you stage or undock, a piece you did not fly that has a probe core or crew, such as a spent stage that crashed or a probe left coasting, becomes an unfinished flight. Go back to that separation and fly it: land the stage for recovery, or take the probe where it was meant to go. Your original flight still plays out as recorded.

### Mission Profile

Every mission gets a NASA-style mission profile, built automatically from what you flew. It lists the phases (Ascent, Kerbin orbit, Transfer to Mun, Mun orbit, Reentry) and names each burn, stage separation, docking and landing, with its time, the delta-v spent and left, and the orbit reached.

### Mission Rewatch

Rewatch any of your missions from the Space Center: it replays from launch to the end with the camera following its ships, you can warp ahead to any later row of its profile, and when it ends you are back exactly where you were.

### Also

- **Follow any ghost** - point the camera at any ghost vessel and follow it. While your own ship is landed or in a stable orbit, the camera follows at any distance, even to another planet.
- **Missions and Timeline windows** - every flight is a mission with a step-by-step log, and the Timeline lists every flight and career event in time order. On KSP's own screens, anything a later flight needs is greyed out with a short reason.

Full details: [user guide](docs/user-guide.md).

## Supported Mods

These are the only mods Parsek is tested with. Any other mod may work, or may conflict with Parsek.

| Mod | Notes |
|-----|-------|
| [PersistentRotation](https://github.com/MarkusA380/PersistentRotation) | Ghosts keep spinning through time warp, as your vessel did. |
| [KSP Community Fixes](https://github.com/KSPModdingLibs/KSPCommunityFixes) | Fully compatible. |
| [Waterfall](https://github.com/post-kerbin-mining-corporation/Waterfall) | Fully compatible, including config packs like [Stock Waterfall Effects](https://github.com/KnightofStJohn/StockWaterfallEffects); ghosts use simpler stock-style plumes. |
| [ReStock](https://github.com/PorktoberRevolution/ReStocked) / ReStock+ | Fully compatible, also with Waterfall packs; ghosts keep ReStock's plumes. |
| [Better Time Warp](https://github.com/linuxgurugamer/BetterTimeWarp) | Fully compatible, including its higher warp rates. |
| [Firefly](https://github.com/M1rageDev/Firefly) | Fully compatible. Your ship keeps Firefly's reentry effects; ghosts show stock-style reentry flames. |
| [B9PartSwitch](https://github.com/KSPModStewards/B9PartSwitch) | Fully compatible. Ghosts show the part variant you picked (tested with Utility Weight). |
| [Kopernicus](https://github.com/Kopernicus/Kopernicus) | Compatible with the stock solar system; planet packs are not tested. |
| [Community Tech Tree](https://github.com/post-kerbin-mining-corporation/CommunityTechTree) | Fully compatible. |
| [Distant Object Enhancement](https://github.com/net-lisias-ksp/DistantObject) | Fully compatible. |
| Visual mods: [Scatterer](https://github.com/LGhassen/Scatterer), [EVE](https://github.com/LGhassen/EnvironmentalVisualEnhancements), [Parallax](https://github.com/Gameslinx/Parallax-Continued), [TUFX](https://github.com/KSPModStewards/TUFX), [Deferred](https://github.com/LGhassen/Deferred) | Used in daily play, no known problems. |

## Installation

Requires KSP 1.12.x. Install [HarmonyKSP](https://github.com/KSPModdingLibs/HarmonyKSP) 2.2.1+, [ClickThroughBlocker](https://github.com/linuxgurugamer/ClickThroughBlocker) 2.1.10+ and [ToolbarControl](https://github.com/linuxgurugamer/ToolbarControl) 0.1.9+ first, then copy the `Parsek` folder into `GameData/`. Open the Parsek window from the toolbar at the Space Center or in flight.

**Uninstalling** removes only `GameData/Parsek`. Your saves still open in plain KSP; recordings simply stop playing, and the `<Name> (pre-Parsek ...)` backup in the Load menu is your career as it was before Parsek. Details: [user guide, Uninstalling](docs/user-guide.md#uninstalling).

## Save Compatibility

Saves from version 0.10.7 on keep loading in every later version. Parsek 1.0 is a public beta: features may still change, and any change that affects saves is in the release notes.

## What's Next

A competitive multiplayer space race, where rivals' flights play out as ghosts in your game, is planned. See the [roadmap](docs/roadmap.md).

## Building from Source

`cd Source/Parsek && dotnet build` - needs the .NET SDK and KSP's assemblies in `Kerbal Space Program/KSP_x64_Data/Managed/`.

## License

MIT

## Acknowledgements

Parsek learned from these mods and their authors: [FMRS](https://github.com/linuxgurugamer/FMRS) (linuxgurugamer / dtobi), [Persistent Trails](https://github.com/JPLRepo/KSPPersistentTrails) (JPLRepo), [PersistentRotation](https://github.com/MarkusA380/PersistentRotation) (MarkusA380), [KSP Community Fixes](https://github.com/KSPModdingLibs/KSPCommunityFixes) (gotmachine / KSPModdingLibs), [VesselMover](https://github.com/jrodrigv/VesselMover) (jrodrigv / BDArmory team), [StageRecovery](https://github.com/linuxgurugamer/StageRecovery) (linuxgurugamer / magico13), [Kerbal Alarm Clock](https://github.com/TriggerAu/KerbalAlarmClock) (TriggerAu), [ClickThroughBlocker](https://github.com/linuxgurugamer/ClickThroughBlocker) and [ToolbarControl](https://github.com/linuxgurugamer/ToolbarControl) (linuxgurugamer), [Camera Focus Changer](https://github.com/linuxgurugamer/camerafocuschanger) (linuxgurugamer), [Dark Multiplayer](https://github.com/godarklight/DarkMultiPlayer) (godarklight), [CommNetManager](https://github.com/DBooots/CommNetManager) (DBooots / KSP-TaxiService), [RemoteTech](https://github.com/RemoteTechnologiesGroup/RemoteTech) (RemoteTechnologiesGroup), [Module Manager](https://github.com/sarbian/ModuleManager) (sarbian), [Harmony (HarmonyKSP)](https://github.com/KSPModdingLibs/HarmonyKSP) (KSPModdingLibs / pardeike) and [Better Time Warp](https://github.com/linuxgurugamer/BetterTimeWarp) (linuxgurugamer).

Special thanks to **[linuxgurugamer](https://github.com/linuxgurugamer/)** for maintaining so many essential KSP mods, and to the KSP modding community for making this kind of project possible.
