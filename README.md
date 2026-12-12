# Parsek

[![tests](https://github.com/vl3c/Parsek/actions/workflows/tests.yml/badge.svg?branch=main&event=push)](https://github.com/vl3c/Parsek/actions/workflows/tests.yml)

![Parsek](img/ksp-parsek-stylized.jpg)

*Record, rewind and replay your parallel-sekuential adventures on a single timeline.*

**Time-rewind mission recording for KSP1.** Fly a mission, go back in time, and fly the next one while the first plays out alongside you.

> **Developed with AI assistance.** Parsek's code and documentation are written with AI (Claude Code) under human supervision, so treat everything in this repository as AI-generated.

> **Read this before installing.** Parsek changes many of KSP's core systems: career, crew, contracts, saving and loading, time warp and how vessels appear. **Most other mods are not supported** - only those under [Supported Mods](#supported-mods) are tested. Start a new career or keep a copy of your save (Parsek also backs up an existing save the first time it opens it).

## How It Works

Parsek keeps one timeline for your whole game. Every flight is recorded and added to it automatically, together with every contract, purchase and reward, in time order. You can rewind to any earlier launch: the date, research and buildings go back to that moment, and everything you already flew replays around you on schedule as ghost vessels, with their real parts, engine flames and staging. When a replay ends, a vessel that survived its flight becomes real again where it ended, crew and all.

In stock KSP you fly one mission at a time and the clock only moves forward. With Parsek you can:

- **Fly many missions in parallel** - a two-year trip to Duna no longer freezes your space program. Rewind to the day after it launched and fly a Mun landing, a station crew swap and a rescue; the Duna ship keeps flying through all of them, and they all happen in the same game.
- **Re-Fly a separation** - go back to a staging or an undocking and fly the piece you left behind: land the spent booster for recovery, or fly the other half of an undock. The original flight still plays out as recorded.
- **Build a logistics network** - fly a cargo run once and turn it into an automated supply route. It repeats on its own and delivers the same cargo every run, between bases on one planet or between planets, and routes chain into hub-and-spoke networks. A route can carry cargo its own run mined, and routes cost no funds.
- **Rewatch any mission** - replay a past mission from launch to the end with the camera following its ships, jump straight to any burn or landing from the mission's profile, then return to exactly where you were.
- **Watch any ghost** - follow any replaying flight with the camera. While your own ship is landed or in a stable orbit, the camera follows at any distance, even to another planet.
- **Keep a career that survives time travel** - funds, science, contracts and research are counted in time order, so a rewind never pays twice or breaks a flight you already flew. On KSP's own screens, anything a later flight needs is greyed out with a short reason.
- **See your whole history** - every flight is a mission with a profile of its phases and burns and a step-by-step log, and the Timeline lists every flight and career event in time order.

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
