# Parsek

[![tests](https://img.shields.io/endpoint?url=https%3A%2F%2Fraw.githubusercontent.com%2Fvl3c%2FParsek%2Fmetrics%2Fbadges%2Ftests.json)](https://github.com/vl3c/Parsek/actions/workflows/tests.yml)
[![version](https://img.shields.io/github/v/release/vl3c/Parsek?label=version&color=green)](https://github.com/vl3c/Parsek/releases/latest)
[![code: MIT](https://img.shields.io/badge/code-MIT-lightgrey)](LICENSE)
[![CKAN: Available](https://img.shields.io/badge/CKAN-Available-green)](https://github.com/KSP-CKAN/CKAN)

![Parsek](img/parsek%20banner%20-%202x.png)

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

Many mods not listed here work too; those that change careers, contracts, saves or time warp are the most likely to conflict. The ones we know we do not support, and why, are under [Not supported yet](#not-supported-yet).

### Parts

On replays, these parts look and move like the real ones, in the size, shape and colours you picked. Most were compared one by one; whole flights with them are not tested yet.

| For | Mods |
|-----|------|
| Rockets and spacecraft | [Bluedog Design Bureau](https://github.com/CobaltWolf/Bluedog-Design-Bureau), [Tantares](https://github.com/Tantares/Tantares), [SpaceY](https://github.com/linuxgurugamer/SpaceYLifters), [Tundra Exploration](https://github.com/TundraMods/TundraExploration), [Starship Expansion Project](https://github.com/Kari1407/Starship-Expansion-Project), [Starship Launch Expansion](https://github.com/SAMCG14/StarshipLaunchExpansion) (its launch tower), [Kerbal Reusability Expansion](https://github.com/TundraMods/Kerbal-Reusability-Expansion), [Shuttle Orbiter Construction Kit](https://github.com/benjee10/Shuttle-Orbiter-Construction-Kit), [Near Future](https://github.com/post-kerbin-mining-corporation) (Solar, Electrical, Propulsion, Construction, Spacecraft, Launch Vehicles, Aeronautics, Exploration), [CommNet Antennas Extension](https://github.com/yalov/CommNetAntennasExtension), [Far Future Technologies](https://github.com/post-kerbin-mining-corporation/FarFutureTechnologies), [Kerbal Atomics](https://github.com/post-kerbin-mining-corporation/KerbalAtomics), [Cryo Engines](https://github.com/post-kerbin-mining-corporation/CryoEngines), [Cryo Tanks](https://github.com/post-kerbin-mining-corporation/CryoTanks), [SystemHeat](https://github.com/KSPModStewards/SystemHeat), [SXT Continued](https://github.com/linuxgurugamer/SXTContinued), [Sterling Systems](https://github.com/JadeOfMaar/SterlingSystems), [Modular Launch Pads](https://github.com/AlphaMensae/Modular-Launch-Pads), Raidernick's packs ([Soviet Rockets](https://github.com/KSP-RO/SovietRockets), [US Rockets](https://github.com/KSP-RO/USRockets), [Soviet Spacecraft](https://github.com/KSP-RO/SovietSpacecraft), [Soviet Probes](https://github.com/KSP-RO/SovietProbes), [US Probes](https://github.com/KSP-RO/USProbesPack)), [FASA](https://github.com/KSP-RO/FASA-RO), [Knes](https://github.com/AstroWell/Knes), [Pasiphae Launch Systems](https://github.com/Adiri-KSP/Pasiphae-Launch-Systems), [KIU Pack](https://github.com/Armo00/KIU-Pack), [Fuel Tanks Plus](https://github.com/linuxgurugamer/FuelTanksPlus), [Munar Industries](https://github.com/linuxgurugamer/ModularFuelTankExpansion), [USI Nuclear Rockets](https://github.com/UmbraSpaceIndustries/NuclearRockets), [USI Sounding Rockets](https://github.com/UmbraSpaceIndustries/SoundingRockets), [Tea Kettle RCS](https://github.com/JadeOfMaar/TeaKettleRCS), [Impulse Party](https://github.com/JadeOfMaar/ImpulseParty) (without Blueshift), [Heat Control](https://github.com/post-kerbin-mining-corporation/HeatControl), [Lithobrake Exploration Technologies](https://github.com/linuxgurugamer/LithobrakeExplorationTechnologies), [Mk-33](https://github.com/Angel-125/Mk-33) (also with [Decals](https://github.com/Angel-125/Decals)), [DSEV](https://github.com/Angel-125/DSEV), [Recycled Parts](https://github.com/linuxgurugamer/RecycledParts), [PLANA](https://github.com/Proxima-Ch2426/PLANA) |
| Aircraft | [Mk2 Expansion](https://github.com/SuicidalInsanity/Mk2Expansion), [Mk3 Expansion](https://github.com/SuicidalInsanity/Mk3Expansion), [OPT](https://github.com/StoneBlue/OPT_Streamlined), [Airplane Plus](https://github.com/net-lisias-ksp/AirplanePlus), [Mark IV](https://github.com/post-kerbin-mining-corporation/MkIVSystem), [Firespitter](https://github.com/snjo/Firespitter), [Kerbal Aircraft Expansion](https://github.com/net-lisias-ksp/KAX), [B9 Aerospace](https://github.com/blowfishpro/B9-Aerospace), [Mk2 Lobes](https://github.com/JadeOfMaar/Mk2Lobes), [KARE](https://github.com/JadeOfMaar/KARE), [Kerbonov](https://github.com/linuxgurugamer/Kerbonov), [KerBalloons Reinflated](https://github.com/linuxgurugamer/KerballoonsReinflated), [Airships](https://github.com/Angel-125/Airships), [Retro Future](https://github.com/linuxgurugamer/RetroFuture) |
| Stations, surface and science | [Station Parts Expansion Redux](https://github.com/post-kerbin-mining-corporation/StationPartsExpansionRedux), [HabTech2](https://github.com/benjee10/HabTech2), [Kerbal Planetary Base Systems](https://github.com/n116-software/KerbalPlanetaryBaseSystems), [Planetside Exploration Technologies](https://github.com/benjee10/Benjee10_MMSEV), [Universal Storage 2](https://github.com/linuxgurugamer/universal-storage-2), [Station Science](https://github.com/linuxgurugamer/StationScience), [Orbital Material Science](https://github.com/mwerle/OrbitalMaterialScience) (without its KEES parts, which need KIS), [Utility Weight](https://github.com/yalov/UtilityWeight), [PicoPort](https://github.com/linuxgurugamer/PicoPort), [DMagic Orbital Science](https://github.com/DMagic1/Orbital-Science), [Impact!](https://github.com/linuxgurugamer/kerbal-impact), [USI Exploration Pack](https://github.com/UmbraSpaceIndustries/ExplorationPack), [Freight Transport Technologies](https://github.com/UmbraSpaceIndustries/FTT), [Karbonite](https://github.com/UmbraSpaceIndustries/Karbonite), [Asteroid Recycling Technologies](https://github.com/UmbraSpaceIndustries/ART), [Malemute Rover](https://github.com/UmbraSpaceIndustries/Malemute), [Konstruction](https://github.com/UmbraSpaceIndustries/Konstruction), the parts of [MKS](https://github.com/UmbraSpaceIndustries/MKS), [Feline Utility Rovers](https://github.com/Nils277/FelineUtilityRovers), [Rational Resources Parts](https://github.com/JadeOfMaar/RationalResources), [Moldavite Machines](https://github.com/JadeOfMaar/MoldaviteMachines), [HabTech Robotics](https://github.com/benjee10/htRobotics), Raidernick's [Salyut Stations](https://github.com/KSP-RO/SalyutStations) and [Skylab](https://github.com/KSP-RO/Skylab), [Kerbal Foundries](https://github.com/shadowmage45/KerbalFoundries2), [MOLE](https://github.com/Angel-125/MOLE), [Pathfinder](https://github.com/Angel-125/Pathfinder), [Buffalo 2](https://github.com/Angel-125/Buffalo2), [Sunk Works Maritime](https://github.com/Angel-125/SunkWorks), [REKT](https://github.com/linuxgurugamer/REKT), [Critter Crawler](https://github.com/linuxgurugamer/CritterCrawlerRetractingVectoringEngines), [Stockalike Mining Extension](https://github.com/linuxgurugamer/Stockalike-Mining-Extension) |
| Custom looks, sizes and shapes | [ReStock](https://github.com/PorktoberRevolution/ReStocked) / ReStock+, [Ven's Stock Revamp](https://github.com/Kerbas-ad-astra/Stock-Revamp), [B9PartSwitch](https://github.com/KSPModStewards/B9PartSwitch), [Textures Unlimited](https://github.com/KSPModStewards/TexturesUnlimited) (tested with [ReStock Recolour](https://github.com/likeproblem/RestockRecolour)), [ReStockPBR](https://github.com/PorktoberRevolution/ReStockPBR) with the Technicolor paint of [Resurfaced](https://github.com/Tantares/Resurfaced), [TweakScale Rescaled](https://github.com/JonnyOThan/TweakScale), [Interstellar Fuel Switch](https://github.com/sswelm/KSP-Interstellar-Extended/tree/master/FuelSwitch), [Procedural Parts](https://github.com/KSP-RO/ProceduralParts), [Procedural Fairings](https://github.com/KSP-RO/ProceduralFairings), [B9 Procedural Wings](https://github.com/B9-Procedural-Wings/B9-PWings-Modified), [Decoupler Shroud](https://github.com/linuxgurugamer/DecouplerShroud), [RealChute](https://github.com/ChrisViral/RealChute), [NRAP](https://github.com/linuxgurugamer/NRAP) test weights, the parachutes of [Ferram Aerospace Research](https://github.com/KSPModStewards/Ferram-Aerospace-Research), [Procedural Tiled Heatshield](https://github.com/timduebi/Procedural-Tiled-Heatshields) |
| Robotics and links | [Infernal Robotics Next](https://github.com/meirumeiru/InfernalRobotics) with its [Canadarm](https://github.com/meirumeiru/IR-Canadarm), [ConnectionSystem](https://github.com/meirumeiru/IR-ConnectionSystem) and [Kinematics](https://github.com/meirumeiru/IR-Kinematics) packs, [KAS](https://github.com/ihsoft/KAS), [KSP Tethers](https://github.com/CritZitGaming/KSP-Tethers), [Flexible Docking](https://github.com/linuxgurugamer/KSP_Flexible_Docking), [Dock Rotate](https://github.com/peteletroll/DockRotate) |
| Lights | [Aviation Lights](https://github.com/net-lisias-ksp/AviationLights), [Surface Mounted Lights](https://github.com/ihsoft/SurfaceLights), [Engine Lighting Relit](https://github.com/linuxgurugamer/EngineLightRelit) |

A few parts do not move or glow on replays, see the [user guide](docs/user-guide.md#supported-mods-in-detail). Supply routes need a docking port or a claw, not a KAS link.

### Everything else

| For | Mods | Good to know |
|-----|------|--------------|
| Flying, warp and cameras | [MechJeb](https://github.com/MuMech/MechJeb2), [Kerbal Engineer Redux](https://github.com/jrbudda/KerbalEngineer), [Trajectories](https://github.com/linuxgurugamer/KSPTrajectories), [PersistentRotation](https://github.com/MarkusA380/PersistentRotation), [Better Time Warp](https://github.com/linuxgurugamer/BetterTimeWarp), [Physics Range Extender](https://github.com/jrodrigv/PhysicsRangeExtender), [Easy Vessel Switch](https://github.com/ihsoft/EasyVesselSwitch), [Kerbal Alarm Clock](https://github.com/linuxgurugamer/KerbalAlarmClock), [Haystack Continued](https://github.com/linuxgurugamer/HaystackContinued), [Tracking Station Evolved](https://github.com/linuxgurugamer/KSP_BetterTracking), [HullcamVDS Continued](https://github.com/linuxgurugamer/HullcamVDSContinued), [Camera Tools Continued](https://github.com/BrettRyland/CameraTools), [Seamless](https://github.com/S4mpsa/ksp-seamless), [Loading Screen Manager](https://github.com/linuxgurugamer/KSPLoadingScreenManager), [Space Weather and Atmospheric Orbital Decay](https://github.com/Aebestach/SpaceWeatherAndAtmosphericOrbitalDecay) | Hull cameras and Camera Tools can film replays. Trajectories is off while you watch one. |
| Looks and sound | [Waterfall](https://github.com/post-kerbin-mining-corporation/Waterfall) (also with config packs like [Stock Waterfall Effects](https://github.com/KnightofStJohn/StockWaterfallEffects)), [RealPlume](https://github.com/KSP-RO/RealPlume), [Avalanche](https://github.com/Adiri-KSP/Avalanche-Plumes), [Firefly](https://github.com/M1rageDev/Firefly), [Losket](https://github.com/Wylgrif/Losket), [Contrails](https://github.com/AMAYORI-git/Contrails), [Scatterer](https://github.com/LGhassen/Scatterer), [EVE](https://github.com/LGhassen/EnvironmentalVisualEnhancements), [Parallax](https://github.com/Gameslinx/Parallax-Continued), [TUFX](https://github.com/KSPModStewards/TUFX), [Deferred](https://github.com/LGhassen/Deferred), [Distant Object Enhancement](https://github.com/net-lisias-ksp/DistantObject), [PlanetShine](https://github.com/PapaJoesSoup/ksp-planetshine), [Chatterer](https://github.com/Athlonic/Chatterer), [Lonapse](https://github.com/D3rpyy/KSP-Lonapse) | Replays show the plumes, flames, scorch marks and vapour trails too. |
| Planets and launch sites | [Kopernicus](https://github.com/Kopernicus/Kopernicus), [Outer Planets Mod](https://github.com/Poodmund/Outer-Planets-Mod), [Minor Planets Expansion](https://github.com/ExosLab/Minor-Planets-Expansion), [JNSQ](https://github.com/Galileo88/JNSQ), [Sigma Dimensions](https://github.com/R-T-B/Sigma-Dimensions), [Kronometer](https://github.com/linuxgurugamer/Kronometer), [ResearchBodies](https://github.com/JPLRepo/ResearchBodies), [Kerbal Konstructs](https://github.com/KSP-RO/Kerbal-Konstructs) (not its hangars), [KSC Enhanced](https://forum.kerbalspaceprogram.com/topic/225356-ksc-enhanced/), [KSC Switcher](https://github.com/KSP-RO/KSCSwitcher) | Looped missions and supply routes work there too. Add or change a planet pack only for a new game. |
| Career | [Community Tech Tree](https://github.com/post-kerbin-mining-corporation/CommunityTechTree), [Contract Configurator](https://github.com/KSP-RO/ContractConfigurator), [Strategia](https://github.com/jrossignol/Strategia), [ReStrategia](https://github.com/MegaPiggy/ReStrategia), [State Funding](https://github.com/linuxgurugamer/StateFundingContinued), [Bureaucracy](https://github.com/R-T-B/Bureaucracy), [Mission Controller 3](https://github.com/malkuth1974/MissionController2), [ScrapYard](https://github.com/zer0Kerbal/ScrapYard), [KRASH](https://github.com/linuxgurugamer/KRASH) | What they pay or charge is counted once, also after a rewind. KRASH's practice flights stay off your timeline. |
| Crew | [Crew Manifest](https://github.com/linuxgurugamer/CrewManifest), [Ship Manifest](https://github.com/PapaJoesSoup/ShipManifest), [TRP-Hire](https://github.com/linuxgurugamer/PHS), [Crew R&R](https://github.com/linuxgurugamer/CrewRandR), [FreeIva](https://github.com/FirstPersonKSP/FreeIva), [G3 Magnet Boots](https://github.com/misterblusky9/G3MagnetBoots), [DeepFreeze](https://github.com/linuxgurugamer/DeepFreezeUpdated), the CryoTank of [USI Life Support](https://github.com/UmbraSpaceIndustries/USI-LS) | A kerbal a later flight needs stays reserved in these mods too. |
| Scanning, resources and building | [SCANsat](https://github.com/KSPModStewards/SCANsat), [Background Resource Processing](https://github.com/Phantomical/BackgroundResourceProcessing), [SpaceDust](https://github.com/KSPModStewards/SpaceDust) with [SpaceDustNext](https://github.com/NerdyBoy709/SpaceDustNext), [BonVoyage](https://github.com/net-lisias-ksp/BonVoyage), [Konstruction](https://github.com/UmbraSpaceIndustries/Konstruction), [Extraplanetary Launchpads](https://github.com/taniwha/Extraplanetary-Launchpads) (in orbit), [Kaboom!](https://github.com/zer0Kerbal/Kaboom) | Maps, drives and new ships follow your timeline. |
| Fixes and speed | [KSP Community Fixes](https://github.com/KSPModdingLibs/KSPCommunityFixes), [BurstPQS](https://github.com/Phantomical/BurstPQS) | BurstPQS is not tested together with Parallax yet. |

What they do with Parsek is in the [user guide](docs/user-guide.md#supported-mods-in-detail).

Built in but not tested in a flight yet: [StageRecovery](https://github.com/linuxgurugamer/StageRecovery), [Kerbin Environmental Institute](https://github.com/linuxgurugamer/KSP-KEI) and the original TweakScale.

### Not supported yet

We may support some of these in the future. Most were never tried with Parsek, so keep a backup of your save if you try one.

| Kind | Mods | Why not |
|------|------|---------|
| Other stars and planet packs | [Kcalbeloh System](https://github.com/jcyuan06/Kcalbeloh-System), [Real Exoplanets](https://github.com/andiemk/Real-Exoplanets), [Grannus Expansion Pack](https://github.com/OhioBob/Grannus-Expansion-Pack), [Promised Worlds](https://github.com/PromisedWorlds/PromisedWorlds), [Cosmic Serenity](https://github.com/ProximaCentauri-star/Cosmic-Serenity), [Real Solar System](https://github.com/KSP-RO/RealSolarSystem), [Galileo's Planet Pack](https://github.com/Galileo88/Galileos-Planet-Pack), [Kerbal Powers Interstellar](https://github.com/KerbalPowers/KP-Dynamics) | Not tested, and travel between stars has to work first. |
| Interstellar and warp drives | [KSP Interstellar Extended](https://github.com/sswelm/KSP-Interstellar-Extended), [Alcubierre Warp Drive](https://github.com/UmbraSpaceIndustries/WarpDrive), [Blueshift](https://github.com/Angel-125/Blueshift), [FTL Drive](https://github.com/linuxgurugamer/FTLDriveContinued), [Persistent Thrust](https://github.com/sswelm/PersistentThrust), [Background Thrust](https://github.com/Phantomical/BackgroundThrust) | They bring their own physics or move ships in ways Parsek does not record. |
| Building, storing or moving ships | [Simple Construction](https://github.com/zer0Kerbal/SimpleConstruction), the colonies of [MKS](https://github.com/UmbraSpaceIndustries/MKS), [Global Construction](https://github.com/allista/GroundConstruction), [Kerbal Colonies](https://github.com/KerbalColonies/KerbalColoniesCore), [Hangar](https://github.com/allista/hangar), [Sandcastle](https://github.com/Angel-125/Sandcastle), [VesselMover](https://github.com/jrodrigv/VesselMover), [HyperEdit](https://github.com/Ezriilc/HyperEdit) | A ship that appears or moves without a flight breaks the timeline. |
| Inventories | [KIS](https://github.com/ihsoft/KIS), [OSE Workshop](https://github.com/linuxgurugamer/Workshop) | Use the stock inventories and EVA construction. |
| Weapons | [BDArmory](https://github.com/BrettRyland/BDArmory), [Kerbal Powers Armory](https://github.com/KerbalPowers/KP-Armory) | Combat is outside what Parsek is made for. |
| Overhauls of the whole game | [Realism Overhaul](https://github.com/KSP-RO/RealismOverhaul), [RP-1](https://github.com/KSP-RO/RP-1), [Real Fuels](https://github.com/KSP-RO/RealFuels), [Kerbalism](https://github.com/Kerbalism/Kerbalism), [Kerbal Construction Time](https://github.com/linuxgurugamer/KCT), [Principia](https://github.com/mockingbirdnest/Principia) | They replace the systems Parsek builds on. |
| Other multiplayer mods | [Luna Multiplayer](https://github.com/LunaMultiplayer/LunaMultiplayer), [DarkMultiPlayer](https://github.com/godarklight/DarkMultiPlayer) | They keep ships and time on a server, which a rewind can't take back. |
| Supply runs and stage recovery | [Routine Mission Manager](https://github.com/linuxgurugamer/RoutineMissionManager), [Kerbal Space Transport System](https://github.com/linuxgurugamer/KSTS), [Davon Supply Mod](https://github.com/linuxgurugamer/DavonSupplyMod), [FMRS](https://github.com/linuxgurugamer/FMRS) | They do a job of Parsek's their own way, outside your timeline. |

We support only mods whose source is public.

## Installation

Install Parsek with [CKAN](https://github.com/KSP-CKAN/CKAN): search for **Parsek** and CKAN adds everything it needs. Requires KSP 1.12.x. Open the Parsek window from the toolbar at the Space Center or in flight.

Manual install: copy the `Parsek` folder into `GameData/`, together with [HarmonyKSP](https://github.com/KSPModdingLibs/HarmonyKSP), [ClickThroughBlocker](https://github.com/linuxgurugamer/ClickThroughBlocker) and [ToolbarControl](https://github.com/linuxgurugamer/ToolbarControl).

**To uninstall**, delete `GameData/Parsek`. Your saves still open in plain KSP; recordings just stop playing, and the `<Name> (pre-Parsek ...)` backup in the Load menu is your career as it was before Parsek. Details: [user guide](docs/user-guide.md#uninstalling).

## Save Compatibility

Parsek is now in public beta: features may still change, and any change that affects saves is in the release notes. Parsek backs up an existing save the first time it opens it.

## What's Next

In development for version 1.1.0: an asynchronous multiplayer space race mode, with rivals' flights replaying in your game. Every player needs the same folder, synced by a program such as Dropbox, OneDrive, Google Drive or Syncthing: [how it works](docs/user-guide.md#play-multiplayer). See the [roadmap](docs/roadmap.md).

## Building from Source

`cd Source/Parsek && dotnet build` - needs the .NET SDK and KSP's assemblies in `Kerbal Space Program/KSP_x64_Data/Managed/`.

## License

MIT

## Acknowledgements

Parsek learned from these mods and their authors: [FMRS](https://github.com/linuxgurugamer/FMRS) (linuxgurugamer / dtobi), [Persistent Trails](https://github.com/JPLRepo/KSPPersistentTrails) (JPLRepo), [PersistentRotation](https://github.com/MarkusA380/PersistentRotation) (MarkusA380), [KSP Community Fixes](https://github.com/KSPModdingLibs/KSPCommunityFixes) (gotmachine / KSPModdingLibs), [VesselMover](https://github.com/jrodrigv/VesselMover) (jrodrigv / BDArmory team), [StageRecovery](https://github.com/linuxgurugamer/StageRecovery) (linuxgurugamer / magico13), [Kerbal Alarm Clock](https://github.com/TriggerAu/KerbalAlarmClock) (TriggerAu), [ClickThroughBlocker](https://github.com/linuxgurugamer/ClickThroughBlocker) and [ToolbarControl](https://github.com/linuxgurugamer/ToolbarControl) (linuxgurugamer), [Camera Focus Changer](https://github.com/linuxgurugamer/camerafocuschanger) (linuxgurugamer), [Dark Multiplayer](https://github.com/godarklight/DarkMultiPlayer) (godarklight), [CommNetManager](https://github.com/DBooots/CommNetManager) (DBooots / KSP-TaxiService), [RemoteTech](https://github.com/RemoteTechnologiesGroup/RemoteTech) (RemoteTechnologiesGroup), [Module Manager](https://github.com/sarbian/ModuleManager) (sarbian), [Harmony (HarmonyKSP)](https://github.com/KSPModdingLibs/HarmonyKSP) (KSPModdingLibs / pardeike) and [Better Time Warp](https://github.com/linuxgurugamer/BetterTimeWarp) (linuxgurugamer).

Special thanks to **[linuxgurugamer](https://github.com/linuxgurugamer/)** for maintaining so many essential KSP mods, and to the KSP modding community for making this kind of project possible.
