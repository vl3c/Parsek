# Science data on the Steam install, session of 2026-11-28

Read-only evidence for the thread "Track where science data is kept". Sources:

- the collected bundle `logs/2026-11-29_0125_steam-c1-1128/` (umbrella root): `KSP.log` (135092 lines, byte-identical in size to the Steam install's own `KSP.log`), `ModuleManager.log`, `MMPatch.log`, save `saves/Parsek C1/` (persistent.sfs, quicksave.sfs, 9 rewind-point saves, 82 recording sidecar sets including `_quarantine/2026-11-28/`);
- the Steam install's `GameData` (listed, not modified);
- a decompile of `GameData/ForScience/Plugins/ForScience.dll` (ilspycmd, kept outside the repo under `logs/decompile/forscience-1.6.0/`).

The Parsek build in that session was branch `steam-session-1128` at `7e01f1efa` (`git-state.txt` of the bundle).

Raw excerpt files next to this report:

| file | what |
|---|---|
| `kind-counts.txt` | count per search kind over the whole KSP.log |
| `first-occurrences.txt` | 25 lines of context around the first occurrence of each kind |
| `science-summary.txt` | every flight start, merge choice, recovery dialog, tech spend and transmission, with the science captures grouped per recovery |
| `experiment-state.txt` | `Deployed` / `Inoperable` / data count of every `ModuleScienceExperiment` in each vessel snapshot |

## 1. The mod: ForScience 1.6.0

The automatic collector is **For Science!** (`ForScience`), version **1.6.0**, by linuxgurugamer (assembly company "M Corey Thompson", the original author).

- Folder `GameData/ForScience/`: `Plugins/ForScience.dll` (15360 bytes, 2023-11-02), `Plugins/ForScience.dll.mdb`, `ForScience.version`, `ChangeLog.txt`, `Icons/FS_active.png`, `Icons/FS_inactive.png`. No `.cfg` file.
- `ForScience.version`: NAME ForScience, VERSION 1.6.0.0, KSP_VERSION 1.12.3 (min 1.12.0), URL `http://ksp.spacetux.net/avc/ForScience`, DOWNLOAD `https://github.com/linuxgurugamer/ForScience/releases`, GITHUB linuxgurugamer/ForScience.
- KSP.log startup: `Load(Assembly): ForScience/Plugins/ForScience` (line 132), `KSPAssembly 'ForScience' V1.6.0` (134), assembly table row `ForScience 1.6.0.0 / 1.6.0 / 1.6 sha256 338695a9...68951` (10355), `[ForScience] Version ForScience, Version=1.6.0.0` (903).
- Dependencies (from the decompile): `ToolbarControl` (001_ToolbarControl) for the button, `KSP_Log` (SpaceTuxLibrary) for its log.

No other mod in `GameData` collects science. Top-level folders: 000_ClickThroughBlocker, 000_Harmony, 000_KSPBurst, 001_ToolbarControl, AutoAGL, B9PartSwitch, BetterBurnTime, BetterTimeWarp, Chatterer, CommunityDeltaVMaps, CommunityResourcePack, CommunityTechTree, DistantObject, EnvironmentalVisualEnhancements, Firefly, FireflyAPI, ForScience, HideEmptyTechTreeNodes, IndicatorLights, KSPCommunityFixes, KSPTextureLoader, Kopernicus, ModularFlightIntegrator, ParallaxContinued (+3 Parallax texture packs), Parsek, PersistentRotation, PlanetShine, ReStock, ReStockPlus, ReentryParticleEffectRenewed, RestockWaterfallExpansion, RocketSoundEnhancement(+Default), SHED, SafeChute, Scatterer (+cache, StockScattererConfigs), Shabby, SmokeScreen, SpaceTuxLibrary, Squad, SquadExpansion, StockVolumetricClouds, StockWaterfallEffects, SystemHeat (+4 packs), TUFX, TooManyOrbits, TrackingStationEvolved, Trajectories, UtilityWeight, VolumetricVaporCones, Waterfall, WaterfallRestock, WaypointManager, zzz_Deferred, plus `ModuleManager.4.2.3.dll`.

### What it does (from the decompile)

ForScience is a single `[KSPAddon(Flight)]` MonoBehaviour. It adds **no part module and no ModuleManager patch** (section 4). Every 0.5 s of real time in `FixedUpdate`:

1. If the ACTIVE vessel has no `ModuleScienceContainer`, it greys its button and does nothing. It also does nothing outside Career / Science mode.
2. Otherwise, with auto-collection on (the default every flight scene; the toolbar button toggles it, not persisted), it picks **the active container = the first `ModuleScienceContainer` of `FlightGlobals.ActiveVessel.FindPartModulesImplementing<>()`** (part-list order, so normally the root part's).
3. **TransferScience**: when the container's count differs from the vessel's data count, it calls `activeContainer.StoreData(experiments, dumpRepeats: true)` for every `ModuleScienceExperiment` that is `rerunnable` (or every experiment when a Scientist is aboard), then `StoreData(otherContainers, dumpRepeats: true)`, pulling every other container's data into the active one and discarding duplicates.
4. **RunScience**, only when vessel / situation / body / biome changed: for each experiment it builds `new ScienceData(baseValue * subject.dataScale, xmitDataScalar, 0, subject.id, subject.title)` and calls `activeContainer.AddData(...)` **directly**, skipping data already held, surface samples before they unlock, non-rerunnable experiments with no Scientist aboard, experiments unavailable in the situation, and subjects worth under 0.1 science. The experiment part is never deployed: no animation, no `ModuleScienceExperiment.DeployExperiment`, no `GameEvents.onExperimentDeployed`, and the experiment's own `Deployed` flag stays False.

Its own log lines ("Transfering science to container.", "Running experiment: ...", "Skipping: ...") are written at Info level through `KSP_Log` and **none of them reached KSP.log** (0 hits each). The only `[ForScience]` line is the version line at startup. So ForScience leaves no trace in the log of what it collected; the evidence is the saved data (section 3).

## 2. KSP.log lines by kind

Counts over the collected KSP.log (`kind-counts.txt`; contexts in `first-occurrences.txt`):

| kind | count | what the hits are |
|---|---|---|
| `ForScience` | 45 | assembly load, version line, MM pass names, addon instantiation per scene (`ForScience` x6 in FLIGHT, `Statics` per SPACECENTER), toolbar icon loads. No collection line. |
| `[ForScience]` tag | 1 | `[LOG 22:20:24.002] [ForScience] Version ForScience, Version=1.6.0.0` |
| `ScienceData` | 0 | (case-insensitive: 1, the KSPedia bundle `kspedia_sciencedata`) |
| `experiment` (any case) | 590 | stock `[Experiments]: Setting FX Modules` (144+144), EXPERIMENT_DEFINITION config loads (56), `[R&D]: No Experiment definition found with id ` (37), IndicatorLights hints, Parsek `[Recorder]` GooExperiment deploy / retract part events (50), texture and part-load lines |
| `Collect` (any case) | 423 | all Parsek: OnSave / OnLoad "collections", `[FileCollector]`, `[LoadPolicy]` phase traces. No stock "Collect All" line exists. |
| `Store` (word) | 0 | the stock "Store Experiments" action logs nothing |
| `store` (substring) | 16978 | Parsek type names (`RecordingStore`, `GameStateStore`, `SettingsStore`, `FitAndStorePerSection`, `restore`); no science meaning |
| `Take Data` | 0 | |
| `ModuleScienceContainer` | 0 | |
| `ModuleScienceExperiment` | 1 | `GetSubclassesOfParentClass: Found 0 types with ModuleScienceExperiment parent in 79 assemblies.` (22:22:45.987): no mod subclasses the stock experiment |
| `transmit` | 3 | KSPedia bundle and `Found 0 types with ModuleDataTransmitter parent` |
| `Science recovered` | 0 | |
| `ScienceExperimentRun` | 0 | |
| `Experiment run` | 0 | |
| Parsek `[Recorder]` + experiment | 50 | GooExperiment AnimateGeneric deploy / retract events and seeds only; Parsek records no experiment or science-data event |
| Parsek `Science subject captured` | 51 | `[GameStateRecorder]` per-subject credit at a recovery or transmission |
| Parsek `Game state: ScienceChanged` | 79 | `+N (Progression)`, `+N (VesselRecovery)`, `+N (ScienceTransmission)`, `-N (RnDTechResearch)` |
| Parsek `OnScienceReceived` | 16 | 3 kept-pending notes plus `skipped - non-positive amount` for re-recovered, already-full subjects |
| stock `[R&D]: No Experiment definition found with id ` | 37 | one per save load (empty id, between `Loading Planet Nodes` and `[ScenarioDestructibles]`), on every load; not tied to any experiment run |

Stock KSP and ForScience log nothing when data is created, moved by Collect All / Store Experiments / Take Data, or reviewed. The log sees science only when it is credited: at a recovery (`reason='VesselRecovery'`) or a transmission (`ScienceTransmission`).

Science credited during the session (`science-summary.txt`):

| real time | flight (tree) | reason | subjects credited |
|---|---|---|---|
| 22:40:39 | Untitled Space Craft (0d4e0560) | VesselRecovery ut=565 | 9: crewReport x4, mysteryGoo x4, recovery@KerbinFlew; 18.1 sci |
| 22:51:23 | Untitled Space Craft (f4828ea7) | VesselRecovery ut=1069 | 10: temperatureScan x5, crewReport x2, mysteryGoo x2, recovery; 34.9 sci |
| 23:03:57 | Untitled Space Craft (571b5d62) | VesselRecovery ut=2040 | 9: barometerScan x5, temperatureScan, mysteryGoo x2, recovery; 32.6 sci |
| 23:32:53 | R1 (5348b957) | VesselRecovery ut=4390 | 9: crew / baro / temp at Shores, mysteryGoo x2, recovery@KerbinOrbited; 19.2 sci |
| 23:43:14 | Untitled Space Craft (ce9bfcff) | VesselRecovery ut=4691 | recovery@KerbinFlew 0.5 |
| 23:47:05 | R1 | VesselRecovery ut=4746 | mobileMaterialsLab@KerbinSrfLandedLaunchPad 4.5 |
| 23:56:06 | R1 | VesselRecovery ut=4843 | mysteryGoo 0.1, mobileMaterialsLab 1.0 (both LaunchPad) |
| 23:59:10 | R1 (d17a6cc4) | VesselRecovery ut=5137 | mysteryGoo x2, mobileMaterialsLab@KerbinFlyingLow 10.5, recovery; 12.2 sci |
| 00:19:07 | R1 (177125e1) | VesselRecovery ut=6028 | mysteryGoo@KerbinInSpaceLow 1.4, mobileMaterialsLab@KerbinInSpaceLow 15.0, recovery; 16.5 sci |
| 01:09:54 to 01:10:33 | P1 (8b70448b tree) | ScienceTransmission ut=21898-21937 | temperatureScan@MunInSpaceHigh 6.7, barometerScan@MunInSpaceHigh 10.1, mysteryGoo@MunInSpaceHigh 5.0 |

Two flights were reverted with nothing credited: R1 `9a9947fc` (23:47-23:51) and P1 `4f466a92` (00:37-00:46, `Unstashed pending tree 'P1' on revert ... 0 pending science subject(s) cleared`); a third P1 `997404fa` (00:54-00:57) likewise. P1 `8b70448b` was merged at 01:11:58 with `spawnable=1` and is the vessel still in orbit in persistent.sfs.

Science-box parts: `restock-sciencebox-stack-1` was bought at 23:53:35 (`PartPurchased`, cost 0), and stock `ScienceBox` at 23:54:27 (cost 2200); `deleting part restock-sciencebox-stack-1` appears in the editor at 23:53:42, 00:07:41, 00:23:01 and 00:47:19 ("and all children"). The only snapshot carrying a science box is the reverted P1 flight `4f466a92`, where it is the ROOT part.

## 3. Every `ScienceData` node in the collected save

51 nodes. Snapshot kinds: `_ghost.craft` is the recording's ghost snapshot (taken when the recording starts), `_vessel.craft` the vessel snapshot a spawn would use (the recording's end state). The `container` field of every node equals the flight id of the part holding it (all 51 read `self`), so it records the current holder, not the part that produced the data. The `quicksave.sfs` and 7 of the 9 rewind-point saves hold no `ScienceData`. Recording ids are shortened to 8 characters; UT ranges come from the recording metadata in persistent.sfs.

| # | file | recording / vessel | UT range | snapshot | holding part | holding module | subjectID | data |
|---|---|---|---|---|---|---|---|---|
| 1 | 0d4e0560_ghost | Untitled Space Craft | 306-552 | ghost (start) | mk1pod.v2 (pid 3944047996) | ModuleScienceContainer | crewReport@KerbinSrfLandedLaunchPad | 5 |
| 2 | 0d4e0560_ghost | Untitled Space Craft | 306-552 | ghost (start) | GooExperiment (pid 1497224848) | ModuleScienceExperiment | mysteryGoo@KerbinSrfLandedLaunchPad | 10 |
| 3 | 0d4e0560_ghost | Untitled Space Craft | 306-552 | ghost (start) | GooExperiment (pid 2524190073) | ModuleScienceExperiment | mysteryGoo@KerbinSrfLandedLaunchPad | 10 |
| 4 | 8de6a400_ghost | Untitled Space Craft | 552-565 | ghost (start) | mk1pod.v2 (pid 3944047996) | ModuleScienceContainer | crewReport@KerbinSrfLandedLaunchPad | 5 |
| 5 | 8de6a400_ghost | Untitled Space Craft | 552-565 | ghost (start) | GooExperiment (pid 1497224848) | ModuleScienceExperiment | mysteryGoo@KerbinSrfLandedLaunchPad | 10 |
| 6 | 8de6a400_ghost | Untitled Space Craft | 552-565 | ghost (start) | GooExperiment (pid 2524190073) | ModuleScienceExperiment | mysteryGoo@KerbinSrfLandedLaunchPad | 10 |
| 7 | parsek_rw_34351f.sfs | Untitled Space Craft | - | rewind-point save | mk1pod.v2 (pid 3944047996) | ModuleScienceContainer | crewReport@KerbinSrfLandedLaunchPad | 5 |
| 8 | parsek_rw_34351f.sfs | Untitled Space Craft | - | rewind-point save | GooExperiment (pid 1497224848) | ModuleScienceExperiment | mysteryGoo@KerbinSrfLandedLaunchPad | 10 |
| 9 | parsek_rw_34351f.sfs | Untitled Space Craft | - | rewind-point save | GooExperiment (pid 2524190073) | ModuleScienceExperiment | mysteryGoo@KerbinSrfLandedLaunchPad | 10 |
| 10 | f4828ea7_vessel | Untitled Space Craft | 608-1053 | vessel (end) | mk1pod.v2 (pid 1767044736) | ModuleScienceContainer | temperatureScan@KerbinFlyingLowShores | 8 |
| 11 | f4828ea7_vessel | Untitled Space Craft | 608-1053 | vessel (end) | mk1pod.v2 (pid 1767044736) | ModuleScienceContainer | crewReport@KerbinFlyingHigh | 5 |
| 12 | f4828ea7_vessel | Untitled Space Craft | 608-1053 | vessel (end) | mk1pod.v2 (pid 1767044736) | ModuleScienceContainer | temperatureScan@KerbinFlyingHigh | 8 |
| 13 | f4828ea7_vessel | Untitled Space Craft | 608-1053 | vessel (end) | mk1pod.v2 (pid 1767044736) | ModuleScienceContainer | crewReport@KerbinInSpaceLow | 5 |
| 14 | f4828ea7_vessel | Untitled Space Craft | 608-1053 | vessel (end) | mk1pod.v2 (pid 1767044736) | ModuleScienceContainer | temperatureScan@KerbinInSpaceLow | 8 |
| 15 | f4828ea7_vessel | Untitled Space Craft | 608-1053 | vessel (end) | GooExperiment (pid 242411775) | ModuleScienceExperiment | mysteryGoo@KerbinFlyingHigh | 10 |
| 16 | f4828ea7_vessel | Untitled Space Craft | 608-1053 | vessel (end) | GooExperiment (pid 3917229018) | ModuleScienceExperiment | mysteryGoo@KerbinFlyingHigh | 10 |
| 17 | 571b5d62_ghost | Untitled Space Craft | 1140-1236 | ghost (start) | mk1pod.v2 (pid 1767044736) | ModuleScienceContainer | crewReport@KerbinSrfLandedLaunchPad | 5 |
| 18 | 571b5d62_ghost | Untitled Space Craft | 1140-1236 | ghost (start) | mk1pod.v2 (pid 1767044736) | ModuleScienceContainer | barometerScan@KerbinSrfLandedLaunchPad | 12 |
| 19 | 571b5d62_ghost | Untitled Space Craft | 1140-1236 | ghost (start) | mk1pod.v2 (pid 1767044736) | ModuleScienceContainer | temperatureScan@KerbinSrfLandedLaunchPad | 8 |
| 20 | 571b5d62_vessel | Untitled Space Craft | 1140-1236 | vessel (end) | mk1pod.v2 (pid 1767044736) | ModuleScienceContainer | crewReport@KerbinSrfLandedLaunchPad | 5 |
| 21 | 571b5d62_vessel | Untitled Space Craft | 1140-1236 | vessel (end) | mk1pod.v2 (pid 1767044736) | ModuleScienceContainer | barometerScan@KerbinSrfLandedLaunchPad | 12 |
| 22 | 571b5d62_vessel | Untitled Space Craft | 1140-1236 | vessel (end) | mk1pod.v2 (pid 1767044736) | ModuleScienceContainer | temperatureScan@KerbinSrfLandedLaunchPad | 8 |
| 23 | 571b5d62_vessel | Untitled Space Craft | 1140-1236 | vessel (end) | mk1pod.v2 (pid 1767044736) | ModuleScienceContainer | barometerScan@KerbinFlyingLow | 12 |
| 24 | 571b5d62_vessel | Untitled Space Craft | 1140-1236 | vessel (end) | mk1pod.v2 (pid 1767044736) | ModuleScienceContainer | temperatureScan@KerbinFlyingLowShores | 8 |
| 25 | 571b5d62_vessel | Untitled Space Craft | 1140-1236 | vessel (end) | mk1pod.v2 (pid 1767044736) | ModuleScienceContainer | crewReport@KerbinFlyingLowShores | 5 |
| 26 | 571b5d62_vessel | Untitled Space Craft | 1140-1236 | vessel (end) | mk1pod.v2 (pid 1767044736) | ModuleScienceContainer | barometerScan@KerbinFlyingHigh | 12 |
| 27 | parsek_rw_ac73c0.sfs | Untitled Space Craft | - | rewind-point save | mk1pod.v2 (pid 1767044736) | ModuleScienceContainer | crewReport@KerbinSrfLandedLaunchPad | 5 |
| 28 | parsek_rw_ac73c0.sfs | Untitled Space Craft | - | rewind-point save | mk1pod.v2 (pid 1767044736) | ModuleScienceContainer | barometerScan@KerbinSrfLandedLaunchPad | 12 |
| 29 | parsek_rw_ac73c0.sfs | Untitled Space Craft | - | rewind-point save | mk1pod.v2 (pid 1767044736) | ModuleScienceContainer | temperatureScan@KerbinSrfLandedLaunchPad | 8 |
| 30 | bd232235_ghost | Untitled Space Craft | 1236-1823 | ghost (start) | mk1pod.v2 (pid 1767044736) | ModuleScienceContainer | crewReport@KerbinSrfLandedLaunchPad | 5 |
| 31 | bd232235_ghost | Untitled Space Craft | 1236-1823 | ghost (start) | mk1pod.v2 (pid 1767044736) | ModuleScienceContainer | barometerScan@KerbinSrfLandedLaunchPad | 12 |
| 32 | bd232235_ghost | Untitled Space Craft | 1236-1823 | ghost (start) | mk1pod.v2 (pid 1767044736) | ModuleScienceContainer | temperatureScan@KerbinSrfLandedLaunchPad | 8 |
| 33 | 992c9eca_ghost | Untitled Space Craft | 1823-2014 | ghost (start) | mk1pod.v2 (pid 1767044736) | ModuleScienceContainer | crewReport@KerbinSrfLandedLaunchPad | 5 |
| 34 | 992c9eca_ghost | Untitled Space Craft | 1823-2014 | ghost (start) | mk1pod.v2 (pid 1767044736) | ModuleScienceContainer | barometerScan@KerbinSrfLandedLaunchPad | 12 |
| 35 | 992c9eca_ghost | Untitled Space Craft | 1823-2014 | ghost (start) | mk1pod.v2 (pid 1767044736) | ModuleScienceContainer | temperatureScan@KerbinSrfLandedLaunchPad | 8 |
| 36 | 125883ea_ghost | Untitled Space Craft | 2014-2040 | ghost (start) | mk1pod.v2 (pid 1767044736) | ModuleScienceContainer | crewReport@KerbinSrfLandedLaunchPad | 5 |
| 37 | 125883ea_ghost | Untitled Space Craft | 2014-2040 | ghost (start) | mk1pod.v2 (pid 1767044736) | ModuleScienceContainer | barometerScan@KerbinSrfLandedLaunchPad | 12 |
| 38 | 125883ea_ghost | Untitled Space Craft | 2014-2040 | ghost (start) | mk1pod.v2 (pid 1767044736) | ModuleScienceContainer | temperatureScan@KerbinSrfLandedLaunchPad | 8 |
| 39 | 5348b957_vessel | R1 | 2126-2237 | vessel (end) | mk1pod.v2 (pid 517633341) | ModuleScienceContainer | crewReport@KerbinSrfLandedShores | 5 |
| 40 | 5348b957_vessel | R1 | 2126-2237 | vessel (end) | mk1pod.v2 (pid 517633341) | ModuleScienceContainer | barometerScan@KerbinSrfLandedShores | 12 |
| 41 | 5348b957_vessel | R1 | 2126-2237 | vessel (end) | mk1pod.v2 (pid 517633341) | ModuleScienceContainer | temperatureScan@KerbinSrfLandedShores | 8 |
| 42 | 5348b957_vessel | R1 | 2126-2237 | vessel (end) | mk1pod.v2 (pid 517633341) | ModuleScienceContainer | barometerScan@KerbinInSpaceLow | 12 |
| 43 | 5348b957_vessel | R1 | 2126-2237 | vessel (end) | mk1pod.v2 (pid 517633341) | ModuleScienceContainer | crewReport@KerbinInSpaceLow | 5 |
| 44 | d17a6cc4_vessel | R1 | 4868-5107 | vessel (end) | mk1pod.v2 (pid 517633341) | ModuleScienceContainer | mobileMaterialsLab@KerbinFlyingLow | 25 |
| 45 | 177125e1_vessel | R1 | 5358-5518 | vessel (end) | mk1pod.v2 (pid 517633341) | ModuleScienceContainer | mysteryGoo@KerbinInSpaceLow | 10 |
| 46 | 177125e1_vessel | R1 | 5358-5518 | vessel (end) | mk1pod.v2 (pid 517633341) | ModuleScienceContainer | mobileMaterialsLab@KerbinInSpaceLow | 25 |
| 47 | _quarantine/4f466a92_vessel | P1, reverted flight (quarantined, not in persistent.sfs) | - | vessel (end) | restock-sciencebox-stack-1 (pid 2654644307) | ModuleScienceContainer | barometerScan@KerbinInSpaceHigh | 12 |
| 48 | _quarantine/4f466a92_vessel | P1, reverted flight | - | vessel (end) | restock-sciencebox-stack-1 (pid 2654644307) | ModuleScienceContainer | temperatureScan@KerbinInSpaceHigh | 8 |
| 49 | 8b70448b_vessel | P1 | 6104-6247 | vessel (end) | sensorThermometer (pid 3121327437) | ModuleScienceExperiment | temperatureScan@KerbinInSpaceHigh | 8 |
| 50 | 93013366_vessel | P1 | 8040-23021 | vessel (end) | sensorThermometer (pid 3121327437) | ModuleScienceExperiment | temperatureScan@KerbinInSpaceHigh | 8 |
| 51 | persistent.sfs | P1 (live vessel, ORBITING) | - | live save | sensorThermometer (pid 3121327437) | ModuleScienceExperiment | temperatureScan@KerbinInSpaceHigh | 8 |

Experiment state in the same snapshots (`experiment-state.txt`), which tells who moved what:

- In every mk1pod.v2 vessel the barometer and thermometer read `Deployed=False, data=0` while the pod's container holds their `barometerScan` / `temperatureScan` subjects (rows 20-26, 39-43). Stock deployment sets `Deployed=True`; ForScience's direct `AddData` does not, so this data was created by ForScience straight into the pod.
- `GooExperiment` and the Materials Bay (`science.module`) are not rerunnable, and no Scientist ever flew (crews were only Jebediah Kerman and Valentina Kerman, both Pilots; Bob Kerman, the save's Scientist, never launched). ForScience therefore neither ran nor moved them. When their data is in an experiment part, the part reads `Deployed=True, Inoperable=False, data=1` (rows 15-16, the player's own manual run). When it is in the pod container (rows 44-46), the goo part reads `Deployed=True, Inoperable=True, data=0` and the Materials Bay was jettisoned as `R1 Debris` (`c7589ff3`, `db212d42`) with `Deployed=True, Inoperable=True, data=0`: the stock "collect from a non-rerunnable experiment" result, so the player's Collect All on the pod put it there.
- P1 (probe, no crew, no `ModuleScienceContainer` on the final vessel): ForScience stays off, and the thermometer keeps its own data (`Deployed=True`, rows 49-51). The three Mun subjects were transmitted, not kept.
- The reverted P1 flight `4f466a92` had `restock-sciencebox-stack-1` as its root part, so ForScience's "first container" was the science box: the barometer and thermometer read `Deployed=False, data=0` while the box holds both `InSpaceHigh` subjects (rows 47-48). That flight was reverted and its sidecars quarantined; none of that data was credited.

## 4. ModuleManager patches and part modules

None. ForScience ships no `.cfg`; `ModuleManager.log` and `MMPatch.log` show only the automatic `:BEFORE[FORSCIENCE]` / `:FOR[FORSCIENCE]` / `:AFTER[FORSCIENCE]` passes with no patch applied (0 lines naming a `ForScience/` file), and `GetSubclassesOfParentClass` found 0 subclasses of `ModuleScienceExperiment` and of `ModuleDataTransmitter` in the 79 loaded assemblies. It works only through the stock `ModuleScienceContainer` (`StoreData`, `AddData`, `HasData`, `GetScienceCount`) and `ModuleScienceExperiment` (`rerunnable`, `experiment`, `xmitDataScalar`) members, so every ScienceData it creates is a plain stock node on a stock module.

## 5. What happened in practice

1. ForScience 1.6.0 was on in every crewed flight: every 0.5 s it moved every rerunnable experiment's data, and every other container's data, into the vessel's FIRST `ModuleScienceContainer` (the mk1pod.v2 command pod; on the reverted P1 flight, the root science box).
2. On every situation or biome change it also created new crew report / barometer / thermometer data directly in that container, without deploying the experiment parts, which stay `Deployed=False`. None of this appears in KSP.log, because its Info lines are not printed.
3. Goo and Materials Bay results (not rerunnable, no Scientist aboard) were run by the player by hand and stayed in their parts, until the player's Collect All on the pod moved them into the pod (goo and bay left `Inoperable`, the bay then jettisoned as debris).
4. Parsek saw the science only when it was credited: 51 `Science subject captured` lines at 9 recoveries and 3 Mun transmissions, all read from what the recovered pod held. Parsek's `[Recorder]` logs no experiment or data-transfer event at all; the data's location over time exists only in the ghost and vessel snapshots.
5. At session end the one live vessel, P1 in orbit, holds a single `temperatureScan@KerbinInSpaceHigh` in its thermometer. The science-box data from the reverted P1 flight survives only in the quarantined sidecar.
