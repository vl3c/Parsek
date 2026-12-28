# Parsek

[![tests](https://img.shields.io/endpoint?url=https%3A%2F%2Fraw.githubusercontent.com%2Fvl3c%2FParsek%2Fmetrics%2Fbadges%2Ftests.json)](https://github.com/vl3c/Parsek/actions/workflows/tests.yml)
[![version](https://img.shields.io/github/v/release/vl3c/Parsek?label=version&color=green)](https://github.com/vl3c/Parsek/releases/latest)
[![code: MIT](https://img.shields.io/badge/code-MIT-lightgrey)](LICENSE)
[![CKAN: Available](https://img.shields.io/badge/CKAN-Available-green)](https://github.com/KSP-CKAN/CKAN)

![Parsek](img/ksp-parsek-stylized.jpg)

*Persistent universe KSP with a timeline you can rewind: parallel and rewatchable missions, re-flyable dropped stages, automated supply routes, mission profiles and more.*

> **Developed with AI assistance.** Parsek's code and documentation are written with AI (Claude Code) under human supervision, so treat everything in this repository as AI-generated.

> **Read this before installing.** Parsek changes many of KSP's core systems: career, crew, contracts, saving and loading, time warp and how vessels appear. Check [Supported Mods](#supported-mods) for the mods tested with it. Parsek backs up an existing save the first time it opens it.

## Features

### A persistent universe with a timeline you can rewind

Every flight is recorded and placed on one timeline, along with every contract, purchase and reward. Move the timeline to any date: rewind to an earlier launch, or use Warp to time in the Timeline window to jump back or forward. Going back restores the date, research and buildings of that moment, and everything you already flew replays around you: full replicas of your ships flying their recorded paths, with engine flames and staging. When a replay ends, a ship that survived becomes a real vessel again where it ended, crew and all. Costs and rewards apply when the clock reaches them.

### Parallel missions

A two-year trip to Duna no longer freezes your space program. Go back to the day after it launched and fly a Mun landing, a crew swap and a rescue while the Duna ship keeps flying, all in the same game.

### Mission Rewatch

A special game mode for watching your past missions: pick any mission at the Space Center and it replays from launch with the camera on its ships, you can warp ahead to any later event, and when it ends you return to the Space Center at the moment you started it, with your save untouched.

### Re-Fly dropped stages

When you stage or undock, the piece you did not fly becomes an unfinished flight if it has a probe core or crew and crashed or was left coasting. Go back to the separation and fly it yourself: land the stage for recovery, or take the probe where it was meant to go. Your original flight still plays out as recorded.

### Automated supply routes

Fly a cargo run once and turn it into a supply route: a replay of that run that repeats on a schedule and delivers the same cargo to the vessels it docked with, on one body or between planets. Routes cost no funds, can carry cargo the run extracted or refined itself, and can chain, so a vessel one route supplies can be the start of the next.

### Mission Profile

Every mission gets a NASA-style profile, built from what you flew: its phases (Ascent, Kerbin orbit, Transfer to Mun, Mun orbit, Reentry) and each burn, separation, docking and landing, with its time, the delta-v spent and left, and the orbit reached. Each mission also keeps a step-by-step log.

### And more

- **Watch any flight** - follow any replaying flight with the camera. While your own ship is landed or in a stable orbit, the camera follows at any distance, even to another planet.
- **A career that stays consistent** - funds, science and contracts count in time order, and on KSP's own screens anything reserved by a later mission is marked with a short explanation.

The [user guide](docs/user-guide.md) explains every feature and window in detail.

## Supported Mods

Many mods not listed here work too; those that change careers, contracts, saves or time warp are the most likely to conflict.

### Parts

On replays, the parts of these mods look and move like the real ones, in the size, shape, colours and variant you picked. Most were compared with the real parts one by one; whole flights with them are not tested yet.

| For | Mods |
|-----|------|
| Rockets and spacecraft | [Bluedog Design Bureau](https://github.com/CobaltWolf/Bluedog-Design-Bureau), [Tantares](https://github.com/Tantares/Tantares), [SpaceY](https://github.com/linuxgurugamer/SpaceYLifters), [Tundra Exploration](https://github.com/TundraMods/TundraExploration), [Kerbal Reusability Expansion](https://github.com/TundraMods/Kerbal-Reusability-Expansion), [Shuttle Orbiter Construction Kit](https://github.com/benjee10/Shuttle-Orbiter-Construction-Kit), [Near Future](https://github.com/post-kerbin-mining-corporation) (Solar, Electrical, Propulsion, Construction, Spacecraft, Launch Vehicles, Aeronautics, Exploration), [Far Future Technologies](https://github.com/post-kerbin-mining-corporation/FarFutureTechnologies), [Kerbal Atomics](https://github.com/post-kerbin-mining-corporation/KerbalAtomics), [Cryo Engines](https://github.com/post-kerbin-mining-corporation/CryoEngines), [Cryo Tanks](https://github.com/post-kerbin-mining-corporation/CryoTanks), [SystemHeat](https://github.com/KSPModStewards/SystemHeat), [SXT Continued](https://github.com/linuxgurugamer/SXTContinued), [Sterling Systems](https://github.com/JadeOfMaar/SterlingSystems), [Modular Launch Pads](https://github.com/AlphaMensae/Modular-Launch-Pads), Raidernick's packs ([Soviet Rockets](https://github.com/KSP-RO/SovietRockets), [US Rockets](https://github.com/KSP-RO/USRockets), [Soviet Spacecraft](https://github.com/KSP-RO/SovietSpacecraft), [Soviet Probes](https://github.com/KSP-RO/SovietProbes), [US Probes](https://github.com/KSP-RO/USProbesPack)), [FASA](https://github.com/KSP-RO/FASA-RO), [Knes](https://github.com/AstroWell/Knes), [Fuel Tanks Plus](https://github.com/linuxgurugamer/FuelTanksPlus), [Munar Industries](https://github.com/linuxgurugamer/ModularFuelTankExpansion), [USI Nuclear Rockets](https://github.com/UmbraSpaceIndustries/NuclearRockets), [USI Sounding Rockets](https://github.com/UmbraSpaceIndustries/SoundingRockets) |
| Aircraft | [Mk2 Expansion](https://github.com/SuicidalInsanity/Mk2Expansion), [Mk3 Expansion](https://github.com/SuicidalInsanity/Mk3Expansion), [OPT](https://github.com/StoneBlue/OPT_Streamlined), [Airplane Plus](https://github.com/net-lisias-ksp/AirplanePlus), [Mark IV](https://github.com/post-kerbin-mining-corporation/MkIVSystem), [Firespitter](https://github.com/snjo/Firespitter), [B9 Aerospace](https://github.com/blowfishpro/B9-Aerospace) |
| Stations, surface and science | [Station Parts Expansion Redux](https://github.com/post-kerbin-mining-corporation/StationPartsExpansionRedux), [HabTech2](https://github.com/benjee10/HabTech2), [Kerbal Planetary Base Systems](https://github.com/n116-software/KerbalPlanetaryBaseSystems), [Planetside Exploration Technologies](https://github.com/benjee10/Benjee10_MMSEV), [Universal Storage 2](https://github.com/linuxgurugamer/universal-storage-2), [Station Science](https://github.com/linuxgurugamer/StationScience), [Utility Weight](https://github.com/yalov/UtilityWeight), [PicoPort](https://github.com/linuxgurugamer/PicoPort), [DMagic Orbital Science](https://github.com/DMagic1/Orbital-Science), [USI Exploration Pack](https://github.com/UmbraSpaceIndustries/ExplorationPack), [Freight Transport Technologies](https://github.com/UmbraSpaceIndustries/FTT), [Karbonite](https://github.com/UmbraSpaceIndustries/Karbonite), [Asteroid Recycling Technologies](https://github.com/UmbraSpaceIndustries/ART), [Malemute Rover](https://github.com/UmbraSpaceIndustries/Malemute), [Rational Resources Parts](https://github.com/JadeOfMaar/RationalResources), [HabTech Robotics](https://github.com/benjee10/htRobotics), Raidernick's [Salyut Stations](https://github.com/KSP-RO/SalyutStations) and [Skylab](https://github.com/KSP-RO/Skylab), [Kerbal Foundries](https://github.com/shadowmage45/KerbalFoundries2) |
| Custom looks, sizes and shapes | [ReStock](https://github.com/PorktoberRevolution/ReStocked) / ReStock+, [Ven's Stock Revamp](https://github.com/Kerbas-ad-astra/Stock-Revamp), [B9PartSwitch](https://github.com/KSPModStewards/B9PartSwitch), [TweakScale Rescaled](https://github.com/JonnyOThan/TweakScale), [Interstellar Fuel Switch](https://github.com/sswelm/KSP-Interstellar-Extended/tree/master/FuelSwitch), [Procedural Parts](https://github.com/KSP-RO/ProceduralParts), [Procedural Fairings](https://github.com/KSP-RO/ProceduralFairings), [B9 Procedural Wings](https://github.com/B9-Procedural-Wings/B9-PWings-Modified), [RealChute](https://github.com/ChrisViral/RealChute) |
| Robotics and links | [Infernal Robotics Next](https://github.com/meirumeiru/InfernalRobotics), [KAS](https://github.com/ihsoft/KAS) |

On replays, Bluedog's Mariner scan platforms stand still, HabTech2's roll-out solar array stays rolled up, the shiny looks of Textures Unlimited are not shown, and the pipes and cables of KAS links are not drawn. Supply routes need a docking port or a claw, not a KAS link.

### Everything else

| Kind | Mods | Notes |
|------|------|-------|
| Scanning | [SCANsat](https://github.com/KSPModStewards/SCANsat) | Its instruments unfold on replays, and its maps follow your timeline: after a rewind each part returns on the date it was scanned. |
| Cameras | [HullcamVDS Continued](https://github.com/linuxgurugamer/HullcamVDSContinued), [Camera Tools Continued](https://github.com/BrettRyland/CameraTools) | The V key also steps through the hull cameras on the ship you watch. Camera Tools' chase, fly-by and path cameras film it in a Mission Rewatch and when it is far from your own ship. |
| Flight and time warp | [MechJeb](https://github.com/MuMech/MechJeb2), [PersistentRotation](https://github.com/MarkusA380/PersistentRotation), [Better Time Warp](https://github.com/linuxgurugamer/BetterTimeWarp), [Trajectories](https://github.com/linuxgurugamer/KSPTrajectories), [Kerbal Engineer Redux](https://github.com/jrbudda/KerbalEngineer) | Flights flown by MechJeb are recorded like any other. Replayed ships keep spinning through time warp, as your vessel did; Better Time Warp's higher warp rates work too. Trajectories is off while you watch a replay. |
| Fixes and tech tree | [KSP Community Fixes](https://github.com/KSPModdingLibs/KSPCommunityFixes), [Community Tech Tree](https://github.com/post-kerbin-mining-corporation/CommunityTechTree) | Fully compatible. |
| Faster terrain | [BurstPQS](https://github.com/Phantomical/BurstPQS) | Tested on the Mun: a landed ship keeps its place while you watch a distant one, and replayed kerbals and placed science stand on the ground. Not tested together with Parallax yet. |
| Planets | [Kopernicus](https://github.com/Kopernicus/Kopernicus), [Outer Planets Mod](https://github.com/Poodmund/Outer-Planets-Mod), [Minor Planets Expansion](https://github.com/ExosLab/Minor-Planets-Expansion), [Kronometer](https://github.com/linuxgurugamer/Kronometer) | Replays, looped missions and supply routes work at the outer planets, the minor planets and their moons too. Parsek's dates follow Kronometer's calendar. Other planet packs are not tested. |
| Hidden planets | [ResearchBodies](https://github.com/JPLRepo/ResearchBodies) | A planet you found comes back at the date you found it after a rewind, replays never find one for you, and what the mod pays and charges is counted once. |
| Contract packs | [Contract Configurator](https://github.com/KSP-RO/ContractConfigurator) | After a rewind, a contract you accept later on your timeline is not offered a second time, and is paid once. |
| Strategies | [Strategia](https://github.com/jrossignol/Strategia), [ReStrategia](https://github.com/MegaPiggy/ReStrategia) | After a rewind, a strategy you start later on your timeline keeps its slot and comes back at its date, and what it pays or takes is counted once. Tested with ReStrategia. |
| Launch sites | [Kerbal Konstructs](https://github.com/KSP-RO/Kerbal-Konstructs), [KSC Enhanced](https://forum.kerbalspaceprogram.com/topic/225356-ksc-enhanced/), [KSC Switcher](https://github.com/KSP-RO/KSCSwitcher) | Added launch sites work like the stock ones, on other worlds too: a ship left on the pad is put away and a supply route can load there for free. A moved space center is followed. Storing ships in a Kerbal Konstructs hangar is not supported. |
| Visual mods | [Waterfall](https://github.com/post-kerbin-mining-corporation/Waterfall) (also with config packs like [Stock Waterfall Effects](https://github.com/KnightofStJohn/StockWaterfallEffects)), [Firefly](https://github.com/M1rageDev/Firefly), [Scatterer](https://github.com/LGhassen/Scatterer), [EVE](https://github.com/LGhassen/EnvironmentalVisualEnhancements), [Parallax](https://github.com/Gameslinx/Parallax-Continued), [TUFX](https://github.com/KSPModStewards/TUFX), [Deferred](https://github.com/LGhassen/Deferred), [Distant Object Enhancement](https://github.com/net-lisias-ksp/DistantObject), [PlanetShine](https://github.com/PapaJoesSoup/ksp-planetshine) | Used in daily play, no known problems. Replayed engines and thrusters show their Waterfall plume, and replayed ships burn with Firefly's flames. |
| Radio chatter | [Chatterer](https://github.com/Athlonic/Chatterer), [Lonapse](https://github.com/D3rpyy/KSP-Lonapse) | Used in daily play, no known problems. |

Built in but not tested in a flight yet: [StageRecovery](https://github.com/linuxgurugamer/StageRecovery) (a stage it recovers ends recovered, and is paid once), [Kerbin Environmental Institute](https://github.com/linuxgurugamer/KSP-KEI) (the science it pays is counted once, also after a rewind) and the original TweakScale.

Not supported: [KIS](https://github.com/ihsoft/KIS) (use KSP's own inventories and EVA construction), [VesselMover](https://github.com/jrodrigv/VesselMover) (moving a ship by hand breaks the timeline), [Kerbal Powers Armory](https://github.com/KerbalPowers/KP-Armory) (weapons) and, for now, [Kerbal Powers Interstellar](https://github.com/KerbalPowers/KP-Dynamics).

## Installation

Install Parsek with [CKAN](https://github.com/KSP-CKAN/CKAN): search for **Parsek** and CKAN adds everything it needs. Requires KSP 1.12.x. Open the Parsek window from the toolbar at the Space Center or in flight.

Manual install: copy the `Parsek` folder into `GameData/`, together with [HarmonyKSP](https://github.com/KSPModdingLibs/HarmonyKSP), [ClickThroughBlocker](https://github.com/linuxgurugamer/ClickThroughBlocker) and [ToolbarControl](https://github.com/linuxgurugamer/ToolbarControl).

**To uninstall**, delete `GameData/Parsek`. Your saves still open in plain KSP; recordings just stop playing, and the `<Name> (pre-Parsek ...)` backup in the Load menu is your career as it was before Parsek. Details: [user guide](docs/user-guide.md#uninstalling).

## Save Compatibility

Parsek is now in public beta: features may still change, and any change that affects saves is in the release notes. Parsek backs up an existing save the first time it opens it.

## What's Next

In development for version 1.1.0: an asynchronous multiplayer space race mode, with rivals' flights replaying in your game. See the [roadmap](docs/roadmap.md).

## Building from Source

`cd Source/Parsek && dotnet build` - needs the .NET SDK and KSP's assemblies in `Kerbal Space Program/KSP_x64_Data/Managed/`.

## License

MIT

## Acknowledgements

Parsek learned from these mods and their authors: [FMRS](https://github.com/linuxgurugamer/FMRS) (linuxgurugamer / dtobi), [Persistent Trails](https://github.com/JPLRepo/KSPPersistentTrails) (JPLRepo), [PersistentRotation](https://github.com/MarkusA380/PersistentRotation) (MarkusA380), [KSP Community Fixes](https://github.com/KSPModdingLibs/KSPCommunityFixes) (gotmachine / KSPModdingLibs), [VesselMover](https://github.com/jrodrigv/VesselMover) (jrodrigv / BDArmory team), [StageRecovery](https://github.com/linuxgurugamer/StageRecovery) (linuxgurugamer / magico13), [Kerbal Alarm Clock](https://github.com/TriggerAu/KerbalAlarmClock) (TriggerAu), [ClickThroughBlocker](https://github.com/linuxgurugamer/ClickThroughBlocker) and [ToolbarControl](https://github.com/linuxgurugamer/ToolbarControl) (linuxgurugamer), [Camera Focus Changer](https://github.com/linuxgurugamer/camerafocuschanger) (linuxgurugamer), [Dark Multiplayer](https://github.com/godarklight/DarkMultiPlayer) (godarklight), [CommNetManager](https://github.com/DBooots/CommNetManager) (DBooots / KSP-TaxiService), [RemoteTech](https://github.com/RemoteTechnologiesGroup/RemoteTech) (RemoteTechnologiesGroup), [Module Manager](https://github.com/sarbian/ModuleManager) (sarbian), [Harmony (HarmonyKSP)](https://github.com/KSPModdingLibs/HarmonyKSP) (KSPModdingLibs / pardeike) and [Better Time Warp](https://github.com/linuxgurugamer/BetterTimeWarp) (linuxgurugamer).

Special thanks to **[linuxgurugamer](https://github.com/linuxgurugamer/)** for maintaining so many essential KSP mods, and to the KSP modding community for making this kind of project possible.
