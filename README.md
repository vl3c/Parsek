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

Many mods not listed here work too; those that change careers, contracts, saves or time warp are the most likely to conflict. The ones we know we do not support, and why, are under [Not supported yet](#not-supported-yet).

### Parts

On replays, the parts of these mods look and move like the real ones, in the size, shape, colours and variant you picked. Most were compared with the real parts one by one; whole flights with them are not tested yet.

| For | Mods |
|-----|------|
| Rockets and spacecraft | [Bluedog Design Bureau](https://github.com/CobaltWolf/Bluedog-Design-Bureau), [Tantares](https://github.com/Tantares/Tantares), [SpaceY](https://github.com/linuxgurugamer/SpaceYLifters), [Tundra Exploration](https://github.com/TundraMods/TundraExploration), [Starship Expansion Project](https://github.com/Kari1407/Starship-Expansion-Project), [Starship Launch Expansion](https://github.com/SAMCG14/StarshipLaunchExpansion) (its launch tower), [Kerbal Reusability Expansion](https://github.com/TundraMods/Kerbal-Reusability-Expansion), [Shuttle Orbiter Construction Kit](https://github.com/benjee10/Shuttle-Orbiter-Construction-Kit), [Near Future](https://github.com/post-kerbin-mining-corporation) (Solar, Electrical, Propulsion, Construction, Spacecraft, Launch Vehicles, Aeronautics, Exploration), [Far Future Technologies](https://github.com/post-kerbin-mining-corporation/FarFutureTechnologies), [Kerbal Atomics](https://github.com/post-kerbin-mining-corporation/KerbalAtomics), [Cryo Engines](https://github.com/post-kerbin-mining-corporation/CryoEngines), [Cryo Tanks](https://github.com/post-kerbin-mining-corporation/CryoTanks), [SystemHeat](https://github.com/KSPModStewards/SystemHeat), [SXT Continued](https://github.com/linuxgurugamer/SXTContinued), [Sterling Systems](https://github.com/JadeOfMaar/SterlingSystems), [Modular Launch Pads](https://github.com/AlphaMensae/Modular-Launch-Pads), Raidernick's packs ([Soviet Rockets](https://github.com/KSP-RO/SovietRockets), [US Rockets](https://github.com/KSP-RO/USRockets), [Soviet Spacecraft](https://github.com/KSP-RO/SovietSpacecraft), [Soviet Probes](https://github.com/KSP-RO/SovietProbes), [US Probes](https://github.com/KSP-RO/USProbesPack)), [FASA](https://github.com/KSP-RO/FASA-RO), [Knes](https://github.com/AstroWell/Knes), [Pasiphae Launch Systems](https://github.com/Adiri-KSP/Pasiphae-Launch-Systems), [Fuel Tanks Plus](https://github.com/linuxgurugamer/FuelTanksPlus), [Munar Industries](https://github.com/linuxgurugamer/ModularFuelTankExpansion), [USI Nuclear Rockets](https://github.com/UmbraSpaceIndustries/NuclearRockets), [USI Sounding Rockets](https://github.com/UmbraSpaceIndustries/SoundingRockets), [Tea Kettle RCS](https://github.com/JadeOfMaar/TeaKettleRCS), [Impulse Party](https://github.com/JadeOfMaar/ImpulseParty) (without Blueshift), [Heat Control](https://github.com/post-kerbin-mining-corporation/HeatControl), [Lithobrake Exploration Technologies](https://github.com/linuxgurugamer/LithobrakeExplorationTechnologies), [Mk-33](https://github.com/Angel-125/Mk-33), [DSEV](https://github.com/Angel-125/DSEV) |
| Aircraft | [Mk2 Expansion](https://github.com/SuicidalInsanity/Mk2Expansion), [Mk3 Expansion](https://github.com/SuicidalInsanity/Mk3Expansion), [OPT](https://github.com/StoneBlue/OPT_Streamlined), [Airplane Plus](https://github.com/net-lisias-ksp/AirplanePlus), [Mark IV](https://github.com/post-kerbin-mining-corporation/MkIVSystem), [Firespitter](https://github.com/snjo/Firespitter), [Kerbal Aircraft Expansion](https://github.com/net-lisias-ksp/KAX), [B9 Aerospace](https://github.com/blowfishpro/B9-Aerospace), [Mk2 Lobes](https://github.com/JadeOfMaar/Mk2Lobes), [KARE](https://github.com/JadeOfMaar/KARE), [Kerbonov](https://github.com/linuxgurugamer/Kerbonov), [KerBalloons Reinflated](https://github.com/linuxgurugamer/KerballoonsReinflated) (balloons fill, grow and burst on replays), [Airships](https://github.com/Angel-125/Airships) |
| Stations, surface and science | [Station Parts Expansion Redux](https://github.com/post-kerbin-mining-corporation/StationPartsExpansionRedux), [HabTech2](https://github.com/benjee10/HabTech2), [Kerbal Planetary Base Systems](https://github.com/n116-software/KerbalPlanetaryBaseSystems), [Planetside Exploration Technologies](https://github.com/benjee10/Benjee10_MMSEV), [Universal Storage 2](https://github.com/linuxgurugamer/universal-storage-2), [Station Science](https://github.com/linuxgurugamer/StationScience), [Orbital Material Science](https://github.com/mwerle/OrbitalMaterialScience) (without its KEES parts, which need KIS), [Utility Weight](https://github.com/yalov/UtilityWeight), [PicoPort](https://github.com/linuxgurugamer/PicoPort), [DMagic Orbital Science](https://github.com/DMagic1/Orbital-Science), [Impact!](https://github.com/linuxgurugamer/kerbal-impact), [USI Exploration Pack](https://github.com/UmbraSpaceIndustries/ExplorationPack), [Freight Transport Technologies](https://github.com/UmbraSpaceIndustries/FTT), [Karbonite](https://github.com/UmbraSpaceIndustries/Karbonite), [Asteroid Recycling Technologies](https://github.com/UmbraSpaceIndustries/ART), [Malemute Rover](https://github.com/UmbraSpaceIndustries/Malemute), [Konstruction](https://github.com/UmbraSpaceIndustries/Konstruction), the parts of [MKS](https://github.com/UmbraSpaceIndustries/MKS), [Feline Utility Rovers](https://github.com/Nils277/FelineUtilityRovers), [Rational Resources Parts](https://github.com/JadeOfMaar/RationalResources), [Moldavite Machines](https://github.com/JadeOfMaar/MoldaviteMachines), [HabTech Robotics](https://github.com/benjee10/htRobotics), Raidernick's [Salyut Stations](https://github.com/KSP-RO/SalyutStations) and [Skylab](https://github.com/KSP-RO/Skylab), [Kerbal Foundries](https://github.com/shadowmage45/KerbalFoundries2), [MOLE](https://github.com/Angel-125/MOLE), [Pathfinder](https://github.com/Angel-125/Pathfinder), [Buffalo 2](https://github.com/Angel-125/Buffalo2) |
| Custom looks, sizes and shapes | [ReStock](https://github.com/PorktoberRevolution/ReStocked) / ReStock+, [Ven's Stock Revamp](https://github.com/Kerbas-ad-astra/Stock-Revamp), [B9PartSwitch](https://github.com/KSPModStewards/B9PartSwitch), [Textures Unlimited](https://github.com/KSPModStewards/TexturesUnlimited) (tested with [ReStock Recolour](https://github.com/likeproblem/RestockRecolour)), [ReStockPBR](https://github.com/PorktoberRevolution/ReStockPBR) (an alpha, tested with 0.0.6) with the Technicolor paint of [Resurfaced](https://github.com/Tantares/Resurfaced), [TweakScale Rescaled](https://github.com/JonnyOThan/TweakScale), [Interstellar Fuel Switch](https://github.com/sswelm/KSP-Interstellar-Extended/tree/master/FuelSwitch), [Procedural Parts](https://github.com/KSP-RO/ProceduralParts), [Procedural Fairings](https://github.com/KSP-RO/ProceduralFairings), [B9 Procedural Wings](https://github.com/B9-Procedural-Wings/B9-PWings-Modified), [Decoupler Shroud](https://github.com/linuxgurugamer/DecouplerShroud), [RealChute](https://github.com/ChrisViral/RealChute), [NRAP](https://github.com/linuxgurugamer/NRAP) test weights, the parachutes of [Ferram Aerospace Research](https://github.com/KSPModStewards/Ferram-Aerospace-Research), [Procedural Tiled Heatshield](https://github.com/timduebi/Procedural-Tiled-Heatshields) |
| Robotics and links | [Infernal Robotics Next](https://github.com/meirumeiru/InfernalRobotics) with its [Canadarm](https://github.com/meirumeiru/IR-Canadarm), [ConnectionSystem](https://github.com/meirumeiru/IR-ConnectionSystem) and [Kinematics](https://github.com/meirumeiru/IR-Kinematics) packs, [KAS](https://github.com/ihsoft/KAS), [KSP Tethers](https://github.com/CritZitGaming/KSP-Tethers), [Flexible Docking](https://github.com/linuxgurugamer/KSP_Flexible_Docking), [Dock Rotate](https://github.com/peteletroll/DockRotate) |
| Lights | [Aviation Lights](https://github.com/net-lisias-ksp/AviationLights), [Surface Mounted Lights](https://github.com/ihsoft/SurfaceLights), [Engine Lighting Relit](https://github.com/linuxgurugamer/EngineLightRelit) |

On replays, Bluedog's Mariner scan platforms stand still, HabTech2's roll-out solar array stays rolled up, Pathfinder's dishes do not turn, the arms of Starship's launch tower move only when the tower belongs to that flight, Impulse Party's engines burn only in the colour you picked (in the game that mod lights its other colours too) and the shiny looks of Textures Unlimited are not shown. Heat shield tiles appear a moment after the ship, and tiles lost in flight stay on until the next recording. Supply routes need a docking port (Flexible Docking's tubes count) or a claw, not a KAS link.

### Everything else

| Kind | Mods | Notes |
|------|------|-------|
| Scanning | [SCANsat](https://github.com/KSPModStewards/SCANsat) | Its instruments unfold on replays, and its maps follow your timeline: after a rewind each part returns on the date it was scanned. |
| Cameras | [HullcamVDS Continued](https://github.com/linuxgurugamer/HullcamVDSContinued), [Camera Tools Continued](https://github.com/BrettRyland/CameraTools) | The V key also steps through the hull cameras on the ship you watch. Camera Tools' chase, fly-by and path cameras film it in a Mission Rewatch and when it is far from your own ship. |
| Flight and time warp | [MechJeb](https://github.com/MuMech/MechJeb2), [PersistentRotation](https://github.com/MarkusA380/PersistentRotation), [Better Time Warp](https://github.com/linuxgurugamer/BetterTimeWarp), [Trajectories](https://github.com/linuxgurugamer/KSPTrajectories), [Kerbal Engineer Redux](https://github.com/jrbudda/KerbalEngineer), [Kerbal Alarm Clock](https://github.com/linuxgurugamer/KerbalAlarmClock), [Easy Vessel Switch](https://github.com/ihsoft/EasyVesselSwitch), [Physics Range Extender](https://github.com/jrodrigv/PhysicsRangeExtender) | Flights flown by MechJeb are recorded like any other. Replayed ships keep spinning through time warp, as your vessel did; Better Time Warp's higher warp rates work too. Trajectories is off while you watch a replay. Kerbal Engineer shows the ship on screen in a Mission Rewatch and when you watch a ship from far away. With Physics Range Extender your recording stays on the ship you fly; its long range is off while the camera is away from it. |
| Crew | [Crew Manifest](https://github.com/linuxgurugamer/CrewManifest) | Its windows can't seat, move or rename a kerbal a later flight on your timeline needs. A kerbal it makes stays yours after a rewind. |
| Crew | [Ship Manifest](https://github.com/PapaJoesSoup/ShipManifest) | The same rules for its transfers, its roster and its hires. What it pumps between docked ships counts for supply routes. |
| Crew | [TRP-Hire](https://github.com/linuxgurugamer/PHS) | Its hires and their price are on your timeline, and it can't spend money a later flight needs. |
| Crew | [Crew R&R](https://github.com/linuxgurugamer/CrewRandR) | Works alongside Parsek: rest times go back with a rewind. |
| Moving around inside the ship | [FreeIva](https://github.com/FirstPersonKSP/FreeIva) | A kerbal a later flight needs can't leave by a hatch or take a seat in another part. |
| Loading screens | [Seamless](https://github.com/S4mpsa/ksp-seamless) | Its camera moves stay in place of the loading screens, with four exceptions: a switch to a far ship, a Mission Rewatch, the start of a Re-Fly, and an exit where Parsek asks Merge or Discard. |
| Ship lists | [Haystack Continued](https://github.com/linuxgurugamer/HaystackContinued), [Tracking Station Evolved](https://github.com/linuxgurugamer/KSP_BetterTracking) | Both show your replays as the Tracking Station does. Haystack's Go keeps your recording like any other switch, and a ship you terminate with it ends as one terminated in the Tracking Station. Tracking Station Evolved's eye button does not hide a replay's orbit line. |
| Fixes and tech tree | [KSP Community Fixes](https://github.com/KSPModdingLibs/KSPCommunityFixes), [Community Tech Tree](https://github.com/post-kerbin-mining-corporation/CommunityTechTree) | Fully compatible. |
| Tanks of ships you are not flying | [Background Resource Processing](https://github.com/Phantomical/BackgroundResourceProcessing) | Supply routes see what a far-away depot holds now, and a mining ship put back after a rewind goes on producing. Drills on those ships also work through a Parsek time jump. |
| Rovers that drive while you are away | [BonVoyage](https://github.com/net-lisias-ksp/BonVoyage) | Replays show the drive once you have visited the rover again, and a rover put back after a rewind drives on. A supply route waits while its depot stands more than 100 m from its place. |
| Orbit decay | [Space Weather and Atmospheric Orbital Decay](https://github.com/Aebestach/SpaceWeatherAndAtmosphericOrbitalDecay) | It lowers your real ships and leaves replays on the map alone. |
| Faster terrain | [BurstPQS](https://github.com/Phantomical/BurstPQS) | Tested on the Mun: a landed ship keeps its place while you watch a distant one, and replayed kerbals and placed science stand on the ground. Not tested together with Parallax yet. |
| Planets | [Kopernicus](https://github.com/Kopernicus/Kopernicus), [Outer Planets Mod](https://github.com/Poodmund/Outer-Planets-Mod), [Minor Planets Expansion](https://github.com/ExosLab/Minor-Planets-Expansion), [Sigma Dimensions](https://github.com/R-T-B/Sigma-Dimensions), [Kronometer](https://github.com/linuxgurugamer/Kronometer) | Replays, looped missions and supply routes work at the outer planets, the minor planets and their moons too, and in a stock system made larger with Sigma Dimensions (tested at 2.5 times). Add or change a planet pack only for a new game. Parsek's dates follow Kronometer's calendar. Other planet packs are not tested, see [Not supported yet](#not-supported-yet). |
| Hidden planets | [ResearchBodies](https://github.com/JPLRepo/ResearchBodies) | A planet you found comes back at the date you found it after a rewind, replays never find one for you, and what the mod pays and charges is counted once. |
| Contract packs | [Contract Configurator](https://github.com/KSP-RO/ContractConfigurator) | After a rewind, a contract you accept later on your timeline is not offered a second time, and is paid once. |
| Strategies | [Strategia](https://github.com/jrossignol/Strategia), [ReStrategia](https://github.com/MegaPiggy/ReStrategia) | After a rewind, a strategy you start later on your timeline keeps its slot and comes back at its date, and what it pays or takes is counted once. Tested with ReStrategia. |
| Practice flights | [KRASH](https://github.com/linuxgurugamer/KRASH) | A practice flight stays off your timeline: Parsek is off until it ends, and only the price KRASH takes stays in your career. |
| Budgets and missions | [State Funding](https://github.com/linuxgurugamer/StateFundingContinued), [Bureaucracy](https://github.com/R-T-B/Bureaucracy), [Mission Controller 3](https://github.com/malkuth1974/MissionController2) | After a rewind, what these mods pay or charge for a budget period or an event is counted once. A stage Mission Controller recovers ends recovered, and is paid once. |
| Used parts | [ScrapYard](https://github.com/zer0Kerbal/ScrapYard) | Its store of used parts and its build counts follow your timeline: after a rewind each part returns on the date you recovered it, and a part a later flight uses is kept for that flight. |
| Launch sites | [Kerbal Konstructs](https://github.com/KSP-RO/Kerbal-Konstructs), [KSC Enhanced](https://forum.kerbalspaceprogram.com/topic/225356-ksc-enhanced/), [KSC Switcher](https://github.com/KSP-RO/KSCSwitcher) | Added launch sites work like the stock ones, on other worlds too: a ship left on the pad is put away and a supply route can load there for free. A moved space center is followed. Storing ships in a Kerbal Konstructs hangar is not supported. |
| Frozen kerbals | [DeepFreeze](https://github.com/linuxgurugamer/DeepFreezeUpdated), and the CryoTank of [USI Life Support](https://github.com/UmbraSpaceIndustries/USI-LS) | A frozen kerbal counts as aboard his ship. After a rewind he is free, and when the ship comes back he is frozen in it again. |
| Ships built in orbit | [Konstruction](https://github.com/UmbraSpaceIndustries/Konstruction) and [Extraplanetary Launchpads](https://github.com/taniwha/Extraplanetary-Launchpads) | A ship built at a base is recorded from the build, together with the base. After a rewind the base is held until then, so its parts cannot be spent twice. Launchpads on the ground are not tested. |
| Visual mods | [Waterfall](https://github.com/post-kerbin-mining-corporation/Waterfall) (also with config packs like [Stock Waterfall Effects](https://github.com/KnightofStJohn/StockWaterfallEffects)), [Firefly](https://github.com/M1rageDev/Firefly), [Scatterer](https://github.com/LGhassen/Scatterer), [EVE](https://github.com/LGhassen/EnvironmentalVisualEnhancements), [Parallax](https://github.com/Gameslinx/Parallax-Continued), [TUFX](https://github.com/KSPModStewards/TUFX), [Deferred](https://github.com/LGhassen/Deferred), [Distant Object Enhancement](https://github.com/net-lisias-ksp/DistantObject), [PlanetShine](https://github.com/PapaJoesSoup/ksp-planetshine) | Used in daily play, no known problems. Replayed engines and thrusters show their Waterfall plume, and replayed ships burn with Firefly's flames. |
| Engine plumes | [RealPlume](https://github.com/KSP-RO/RealPlume), [Avalanche](https://github.com/Adiri-KSP/Avalanche-Plumes) | Replayed engines burn with RealPlume's plumes: short and bright at the pad, wide and thin in space. Replayed boosters burn with Avalanche's flames and smoke. |
| Scorch marks, soot and dust | [Losket](https://github.com/Wylgrif/Losket) | Replayed ships get scorched, sooty and dusty along the flight as the real ones did, also in flights you recorded before this update with the mod installed. |
| Vapour trails | [Contrails](https://github.com/AMAYORI-git/Contrails) | Replayed jets leave the mod's trails where the real plane would, by your own settings of the mod, also on flights you recorded earlier. The replay you watch and the nearest others get them, four at most. |
| Radio chatter | [Chatterer](https://github.com/Athlonic/Chatterer), [Lonapse](https://github.com/D3rpyy/KSP-Lonapse) | Used in daily play, no known problems. |

Built in but not tested in a flight yet: [StageRecovery](https://github.com/linuxgurugamer/StageRecovery) (a stage it recovers ends recovered, and is paid once), [Kerbin Environmental Institute](https://github.com/linuxgurugamer/KSP-KEI) (the science it pays is counted once, also after a rewind) and the original TweakScale.

### Not supported yet

Parsek does not support these mods today, and most were never tried with it. We may support some of them in the future, but not yet. If you try one anyway, keep a backup of your save.

| Kind | Mods | Why not |
|------|------|---------|
| Other star systems and planet packs | [Kcalbeloh System](https://github.com/jcyuan06/Kcalbeloh-System), [Real Exoplanets](https://github.com/andiemk/Real-Exoplanets), [Grannus Expansion Pack](https://github.com/OhioBob/Grannus-Expansion-Pack), [Promised Worlds](https://github.com/PromisedWorlds/PromisedWorlds), [Cosmic Serenity](https://github.com/ProximaCentauri-star/Cosmic-Serenity), [Real Solar System](https://github.com/KSP-RO/RealSolarSystem), [Galileo's Planet Pack](https://github.com/Galileo88/Galileos-Planet-Pack) | Not tested. Around another star, replayed solar panels would still turn toward the stock Sun. [JNSQ](https://github.com/Galileo88/JNSQ), a larger version of the stock system, comes first and is in work. |
| Interstellar | [KSP Interstellar Extended](https://github.com/sswelm/KSP-Interstellar-Extended), [Kerbal Powers Interstellar](https://github.com/KerbalPowers/KP-Dynamics) | The first brings its own rules for power, heat and resources, and a warp drive. The second is made for travel between stars, which has to work first. |
| Warp drives, and engines that burn during time warp | [Alcubierre Warp Drive](https://github.com/UmbraSpaceIndustries/WarpDrive), [Blueshift](https://github.com/Angel-125/Blueshift), [FTL Drive](https://github.com/linuxgurugamer/FTLDriveContinued), [Persistent Thrust](https://github.com/sswelm/PersistentThrust), [Background Thrust](https://github.com/Phantomical/BackgroundThrust) | They move the ship, or change its orbit, in ways Parsek does not record, so a replay would jump or follow the wrong path. |
| Building ships and colonies away from the space center | [Simple Construction](https://github.com/zer0Kerbal/SimpleConstruction), the colonies of [MKS](https://github.com/UmbraSpaceIndustries/MKS), [Global Construction](https://github.com/allista/GroundConstruction), [Kerbal Colonies](https://github.com/KerbalColonies/KerbalColoniesCore), [Hangar](https://github.com/allista/hangar), [Sandcastle](https://github.com/Angel-125/Sandcastle) | Parsek does not know which base built a ship, so after a rewind the same materials could be spent twice. A colony's own stock goes back with a rewind, while your flights stay on the timeline, and Parsek loses track of a ship stored in a hangar. Ships built with Konstruction or Extraplanetary Launchpads are supported (see above). KSP's own EVA construction works. |
| Moving or spawning ships by hand | [VesselMover](https://github.com/jrodrigv/VesselMover), [HyperEdit](https://github.com/Ezriilc/HyperEdit) | A ship that is somewhere it never flew to breaks the timeline. |
| Inventories | [KIS](https://github.com/ihsoft/KIS), and [OSE Workshop](https://github.com/linuxgurugamer/Workshop), which needs it | Parsek stays close to KSP's own systems: use the stock inventories and EVA construction. |
| Weapons | [BDArmory](https://github.com/BrettRyland/BDArmory), [Kerbal Powers Armory](https://github.com/KerbalPowers/KP-Armory) | Combat is outside what Parsek is made for. |
| Overhauls of the whole game | [Realism Overhaul](https://github.com/KSP-RO/RealismOverhaul), [RP-1](https://github.com/KSP-RO/RP-1), [Real Fuels](https://github.com/KSP-RO/RealFuels), [Kerbalism](https://github.com/Kerbalism/Kerbalism), [Kerbal Construction Time](https://github.com/linuxgurugamer/KCT), [Principia](https://github.com/mockingbirdnest/Principia) | They replace what Parsek builds on: the career, science, resources, launch dates or, in Principia, the orbits themselves. |
| Other multiplayer mods | [Luna Multiplayer](https://github.com/LunaMultiplayer/LunaMultiplayer), [DarkMultiPlayer](https://github.com/godarklight/DarkMultiPlayer) | They keep the ships and the time of all players on a server, which a rewind on your computer cannot take back. |
| Other supply mods | [Routine Mission Manager](https://github.com/linuxgurugamer/RoutineMissionManager), [Kerbal Space Transport System](https://github.com/linuxgurugamer/KSTS), [Davon Supply Mod](https://github.com/linuxgurugamer/DavonSupplyMod) | They do the job of Parsek's supply routes, but their deliveries do not follow your timeline. |
| Flying dropped stages back | [FMRS](https://github.com/linuxgurugamer/FMRS) | It does the job of Parsek's Re-Fly by saving and loading the game on its own, which can set back Parsek's timeline. |
| Mods without public source | Any mod that comes only as a closed download | We support only mods whose source we can read before we install them. |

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
