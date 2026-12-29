# The four sites (R2) - implementation plan

Status: BUILT, its three lanes green 2026-12-24 (planned 2026-11-14; reviewed 2026-12-22 against the merged main). The spikes that decide it flew
on 2026-12-22 and passed: the space center moves at a scene change, and three full copies cost
nothing measurable (`r0-spikes.md`, S4a, S4b, S5, "As flown"). By 2026-12-23
every task is merged (the last lane, SITES-2, flew green on 2026-12-24); R2-10 is dropped. Design sections covered:
`docs/dev/design-competitive-multiplayer.md` 7.3 in full, the site rows of section 12, 7.14 (science
parity), 15.6 and 15.7 where they name the sites, section 8 cases 16, 16a, 22, 23, 24, 25, 26 and 31,
prerefactor P1 (consumer side). Phase R2 ("the world of the race, still without rivals").

## 1. Goal and scope

Built in this phase:

- The site table `kerbin-equator-1`: four fixed sites on Kerbin's equator at their natural
  ground height, with each site's pad and runway points, its launch areas and the placement
  numbers every game uses for that site. Shipped with the mod, pure data in `RaceCore`.
- `RaceSites` in `RaceWorld`: one process-lifetime owner of everything a race changes on
  Kerbin, with one apply and one restore that are each other's inverse:
  - three terrain patches (sites 1, 2, 3) in every race save, whoever plays it;
  - the working space center moved to the local player's home site (only when the home site
    is not site 0), with every stock cache of its position refreshed;
  - three scenery copies of the KSC (fully built, solid, inert) at the three other sites;
  - the home position Parsek's own rules read (`HomeSpaceCenter`, P1) set to the home site.
- One reconcile at every scene load request, called by R1-04's `ParsekRaceBoot` (no second
  addon), and never inside a loaded scene (S4b: a live move leaves the camera behind): the wanted state
  (stock, or a race save's table and home slot) is compared with what is applied, and the difference is
  applied. A single-player save always finds stock Kerbin, whichever way it was reached.
- Launch rules: only the own space center and, when the race uses them, the stock alternate
  sites; a guard on the stock launch entry point and the matching stock control state.
- Science parity: the KSC area and building mini-biomes at the home site, none at a copy;
  a biome override only if spike S2 shows it is needed.
- The modified-Kerbin refusal (the Kerbin fingerprint), filling R1-10's refusal slot and
  checked at apply.
- In-game tests (one category per scene, hosted by the lanes RACE-9 (T-29), RACE-10 (T-35)
  and RACE-11 (T-36)
  and by the R2 lanes) and three harness lanes, SITES-1, SITES-2 and SITES-3, that prove a
  launch, a recovery and a Space Center visit at each site, and stock Kerbin after leaving a
  race save.

Not in this phase:

- Anything about rivals: ghosts, leftovers, flags, the launch-area filter on what is shown
  (R3). R2 ships the launch-area rows of the table; R3W-12 ships the filter that reads them.
- The setup dialog, the race mark, slot assignment, the manifest (R1). R2 reads the mark.
- Looks (R5), the board (R4), the Space Race window (R4; it shows each site's height from the
  table R2 ships).
- A marker drawn at a rival's site (owner ruling: none), a Space Center scene for a rival's
  site (design 7.3: never).
- Moving the stock alternate launch sites, or adding launch sites of any kind.

## 2. Starts after

Prerefactors and additions (design 15.11):

- **P1-01** (`HomeSpaceCenter` in `Core`, no setter). R2-05 adds `Apply` / `RestoreStock`
  on it and is its first non-stock writer. Hard dependency for R2-05.
- **P1-02** (the shared launch-area shape test, `LaunchArea` / `LaunchAreaGeometry` in
  `Core`). The site table's launch areas are `LaunchArea` values (R2-01).
- **P1-03** (the launch-site circle cache keyed on `HomeSpaceCenter`'s version and dropped at
  the main menu). Hard dependency for R2-05.
- **P12-02** is dropped (pull request #2611: the folder is the module). R1-04's
  `Controllers/ParsekRaceBoot.cs`, which R2-01 edits, is in Controllers by its folder.
- **P10-01** (create-and-start core) only indirectly, through R1-10's and R1-11's
  `RaceSetup` actions that the harness lanes use.
- **A7** (one "find a game's scenario node before its scenarios load" helper, R1-02 and
  R1-07), through R1-04's gate, which R2 calls while the next scene is not built yet.

R1 tasks:

- R1-03 and R3W-02: the `RaceCore` and `RaceWorld` registrations (each race module registers
  with its first file; R1-01 is dropped), with layers, headless and forbidden rules (every R2
  file lands in one of them);
- R1-03: `RaceLink` (fields `siteSlot`, `siteTableId`, `alternateSites`);
- R1-04: `RaceGate`, including a read of the mark from a `Game` whose scenario modules have
  not loaded yet, and `ParsekRaceBoot`, the one process-lifetime addon whose
  `onGameSceneLoadRequested` handler calls `RaceSites.Reconcile` (R2-01);
- R1-10: the refusal slot in `RaceInstallCheck` (R2-02 fills it with the Kerbin
  fingerprint), the manifest's DIFFICULTY carrying `AllowOtherLaunchSites = alternateSites`
  (R2-08 relies on it) and the seam action `RaceSetup action=create`;
- R1-11: the seam action `RaceSetup action=join` (a save at slots 1 to 3).

Test and harness tasks:

- T-03: the `[fixture.race]` block whose `${raceShared}` (`<instance>/rs/<n>`) is the
  temporary shared folder the lanes create and join against;
- T-07: the seam read `ListHandles kind=sites` and the lane RACE-0-stock-sites-baseline that
  pins the stock values (SITES-1, SITES-2);
- T-29, T-35, T-36: the host lanes RACE-9 (SPACECENTER), RACE-10 (FLIGHT) and RACE-11
  (TRACKSTATION),
  each one `RunTests` over a comma list of categories in a joined race save, which run R2's
  in-game categories `RaceSites`, `RaceSitesFlight` and `RaceSitesTrackingStation`.

Spikes. All five are answered (S4a, S4b and S5 on 2026-12-22, S1b and S2 on 2026-12-23) and hold nothing
back any more:

| Spike | What it says, or the outcome this plan assumes | Tasks |
|-------|-------------------------------------|---------------------------------|
| S1b (finer scan), done | Sites 1 and 2 stay at 106.7 E, 135 m and 18.8 E, 520 m; site 3 moves from 162.3 W, 676 m to 166.56 W, 716 m (`r0-spikes.md`, S1b, Result) | R2-12 pins the final numbers; R2-01 starts on the provisional ones, and a changed row before any release is an edit of R2-01's table |
| S2 (science), settled by R2-09's flight (2026-12-23) | At sites 1, 2 and 3 a craft on the own pad is at `LaunchPad` and one on the space center's ground at `KSC`, both from the tags; on a copy it is landed at nothing and gets the biome map's own (Shores at site 0, Grasslands elsewhere). No override is needed, so R2-10 is not built | R2-09, R2-10, R2-15 |
| S4a (probe), done | The scene load request comes before the space center is set up on every way in. At a request into FLIGHT `HighLogic.CurrentGame` is still the old game: the entered one is in `FlightDriver.FlightStateCache`, which R1-04 already reads. A race save can be turned back at the main menu | R2-01, R2-02 |
| S4b (move), done | The move is a change of fields at that request (under 1 ms); launch, recovery and Space Center work at all three sites; the camera must be lowered by the height difference; moving back is exact to the bit; a live move fails | R2-03, R2-04, R2-08, R2-11, R2-15 |
| S5 (scenery, terrain), done | Full copies from the max-level prefabs, stripped by allow list and untagged, are solid and inert; a cloned stock ground patch gives the same heights to the bit in every process; three copies cost 20 ms, 4 MB and no measurable frame time | R2-02, R2-03, R2-06, R2-07, R2-15 |

Two things R2 does were not flown together, so R2-04 and R2-07 check them: S4b moved the stock ground
patch along with the city, while R2 leaves it at site 0 and stands the moved city on a cloned patch;
and the copies of S5 stood beside the stock KSC, not beside a moved one.

## 3. What the code looks like today

### 3.1 Stock (decompiled `Assembly-CSharp.dll`, KSP 1.12.5, from `/home/user/ksp-refs`)

`ilspycmd` 8.2 ran with `DOTNET_ROLL_FORWARD=Major`; `ikdasm` gave the IL used for the
caller searches. Line numbers are in the decompiled text of each type (obfuscation noise
included), so they locate a statement, not a source line.

The working space center:

- `PSystemSetup.pqsTransformToCache = "KSC"` (PSystemSetup.cs:340); `SetupSystem` caches
  `scTransform = pqs.transform.Find("KSC")` (:724) and every scene setup sets the floating
  origin from it (`SetSpaceCentre`, :2386). The space center, its facilities, spawn points
  and the Space Center camera's start transform are all found under that one transform.
- `SpaceCenter.Start()` is public and caches `latitude`, `longitude` and `srfNVector` from
  its transform once (SpaceCenter.cs `Start`); the component lives for the process. Its
  `spaceCenterAreaTrigger` collider is switched off only in the Space Center scene
  (`OnGameSceneLoaded`).
- Stock methods that read that cache (IL caller search for `SpaceCenter::get_Latitude`,
  `get_Longitude`, `get_SrfNVector`, `GreatCircleDistance`, `Instance`):
  `VesselRecovery.OnVesselRecovered` (recovery value by distance, VesselRecovery.cs:49-63),
  `FinePrint.Contracts.SurveyContract.RandomizeNearKSC`, `KSP.UI.UIWarpToNextMorning.Setup`,
  `KSPAchievements.RecordsDistance.iterateVessels`, `CelestialBody.GetRandomLatitudeAndLongitude`,
  `MusicLogic`, `ConsoleCommands`. Every one reads it through `SpaceCenter.Instance`, so one
  `Start()` call after a move fixes all of them.
- `PQSCity.Orientate(bool)` (PQSCity.cs:735) places the city from `repositionRadial`,
  `repositionRadiusOffset` and, for the rotation,
  `FromToRotation(reorientInitialUp, radial) * AngleAxis(reorientFinalAngle, up)`. A city
  moved along the equator therefore turns about its own up axis by the longitude change
  unless `reorientFinalAngle` is corrected. `Orientate` also refreshes `lat` / `lon` and the
  spawn points of a linked facility, and fires `GameEvents.OnPQSCityOrientated`.
- `PSystemSetup.SpaceCenterFacility.SpawnPoint` caches `latitude` / `longitude` / `altitude`
  (`latlonaltSet`) in `SetSpawnPointLatLonAlt` (PSystemSetup.cs:83). Stock refreshes them
  only on a facility level change (`onUpgradeableObjLevelChange`, :634). The list is public
  (`SpaceCenterFacilityLaunchSites`, :367) and so is `SetSpawnPointsLatLonAlt` (:245).
- The launch itself reads the live transform: `FlightDriver` takes
  `spawnPoint2.GetSpawnPointTransform()` for the floating origin, the PQS target and the
  vessel (FlightDriver.cs:655-685). So a moved city launches from its new place.
- `SpaceCenterCamera2.Start` nests its pivot under
  `pqs.transform.Find(initialPositionTransformName)` (SpaceCenterCamera2.cs:155-177), fresh
  in each Space Center scene.
- The map's KSC marker (`KSCSiteNode.GetWorldPos`) returns the Runway facility's transform,
  so it follows the move.
- `CommNet.CommNetHome.CreateNode` caches `lat` / `lon` / `alt` from its transform
  (CommNetHome.cs, `CreateNode`), on network initialisation; whether the KSC home node sits
  under the "KSC" transform is not visible in code. S4b's mover re-reads every home node it finds
  under the city; R2-11 asserts it.

Terrain:

- The flattening patch is a `PQSMod_MapDecalTangent` (public `radius`, `position`, `angle`,
  `heightMap`, `heightMapDeformity`, `absolute`, `absoluteOffset`, `smoothHeight`,
  `removeScatter`, ...; PQSMod_MapDecalTangent.cs:1-103). `OnSetup` derives its rotation and
  inclusion angle from those fields.
- `PQS` keeps its mod list in a private array filled by `SetupMods` (PQS.cs:450, :4470),
  which collects child mods sorted by `order`. `SetupMods` runs from `StartSphere` on a first
  or forced start and from the internal `ResetModList` (:4625); `RebuildSphere` (:1357) is
  `ResetSphere` plus a non-forced `StartSphere`; `ForceStart` (:1363) forces it. Settled 2026-12-22:
  a change of FIELDS on the stock city or patch needs no rebuild, because stock runs the forced
  start itself at every Space Center (`PSystemSetup.SetSpaceCentre`) and every launch
  (`FlightDriver.setStartupNewVessel`), and that reruns `OnSetup` and `OnPostSetup`. The same
  start re-reads the list, so a patch added or removed at a scene request needs no rebuild either
  (R2-03), only `ResetModList` for the scenes that start no terrain.
  The Tracking Station starts no terrain. A rebuild inside a loaded scene can leave two terrain
  update loops running.

Building behaviour that a copy must not keep:

- `Upgradeables.UpgradeableObject` swaps level models: `UpgradeLevel.facilityPrefab` is
  instantiated at the facility transform's local pose (Upgradeables.UpgradeableObject.cs:39-60).
  A live clone carries the LOCAL player's current level; the max-level prefab is the one to
  use. `UpgradeableFacility.RegisterInstance` registers with
  `ScenarioUpgradeableFacilities` by id (Upgradeables.UpgradeableFacility.cs:61).
- `DestructibleBuilding` registers with `ScenarioDestructibles` by its string id in `Start`
  (DestructibleBuilding.cs:567, :774); two buildings with one id would share stock state.
- `SpaceCenterBuilding` is the click and context-menu host in the Space Center scene
  (SpaceCenterBuilding.cs:739-1078).
- Collider tags drive "where is this vessel": `Part.OnCollisionEnter` / `OnCollisionStay`
  call `vessel.SetLandedAt(c.gameObject.tag, ...)` for any collider not tagged
  `Untagged` (Part.cs:7787-7791, :9078-9085), and `Part.OnTriggerEnter` does the same for a
  trigger while landed (Part.cs:9488, :9561-9583). `Vessel.SetLandedAt` ignores `Untagged`
  (Vessel.cs:2293). `MiniBiome.ConvertTagtoLandedAt` maps tags containing Pad, LaunchPad,
  Runway, KSC and Grounds to landed-at names (MiniBiome.cs).
- Stock reads those names by substring: `ShipConstruction.FindVesselsLandedAt` (the launch
  site clear check, ShipConstruction.cs:1940-2015), `VesselRecovery` (full value on
  "LaunchPad" / "Runway", 98 % on "KSC", VesselRecovery.cs:84-109),
  `ModuleScienceExperiment` (biome = landed-at name, else the biome map,
  ModuleScienceExperiment.cs:2303-2320), `Vessel.LandedInKSC`, and the solar panel and
  ground science line-of-sight tests that ignore objects tagged "KSC"
  (`ModuleDeployableSolarPanel.CalculateTrackingLOS`, `ModuleGroundSciencePart`).
- The biome map path is `ScienceUtil.GetExperimentBiome` / `GetExperimentBiomeLocalized`
  (ScienceUtil.cs:118, :140), over `body.BiomeMap.GetAtt(lat, lon)`.

Launch sites and their rules:

- KSC pad and runway are `SpaceCenterFacility` entries; the Making History sites are
  `LaunchSite` entries in `PSystemSetup.LaunchSites` (:455), set up only when the expansion
  is installed (:516, :872).
- `GameParameters.DifficultyParams.AllowOtherLaunchSites` (GameParameters.cs:223) is what
  `EditorDriver.OtherLaunchSitesValid()` (EditorDriver.cs:1402) reads (:1528) to offer the
  other sites; `EditorDriver.ValidLaunchSite(string)` (:1148) checks a name.
- Every new launch passes `FlightDriver.StartWithNewLaunch(fullFilePath, missionFlagURL,
  launchSiteName, manifest)` (FlightDriver.cs:1093), the editor's and the Space Center launch
  window's (R2-08, decompiled).

Scene events:

- `HighLogic.SetLoadSceneEventsAndFlags` fires `GameEvents.onGameSceneLoadRequested(scene)`
  before Unity loads the scene (HighLogic.cs:793-795); `Game.Start()` calls
  `HighLogic.LoadScene(startScene)` (Game.cs:1752, :1857).

### 3.2 Parsek

Readers of the space center position or of launch-site names:

| Reader | Reads | After the move |
|--------|-------|----------------|
| `SpawnCollisionDetector` constants `KscPadLatitude/Longitude`, `KscRunwayLatitude/Longitude`, `DefaultKscExclusionRadiusMeters` (SpawnCollisionDetector.cs:216-232) | stock pad and runway threshold | wrong at sites 1-3; P1 routes them through `HomeSpaceCenter` |
| `SpawnCollisionDetector.IsWithinKscExclusionZone` (:240), `ClassifyKscExclusionZone` (:271), `DecideLaunchSiteEndOfFlightRetirement` (:353) | those constants | follows `HomeSpaceCenter` after P1 |
| `LaunchSiteExclusionZones.Classify` (LaunchSiteExclusionZones.cs:182), `GetAltSiteCircles` (:236), cache `cachedRuntimeCircles` (:133) | KSC via the detector, Making History sites from `PSystemSetup.LaunchSites` | the alternate sites do not move, and the KSC's own pad and runway are never in this list: stock keeps them in `SpaceCenterFacilityLaunchSites` (decompiled 2026-12-22, OV-52). Nothing to filter; P1-03 keys the cache on `HomeSpaceCenter`'s version all the same |
| `VesselSpawner.EvaluateKscEndOfFlightRetirement` (VesselSpawner.KscRetirement.cs:88, :127, :153) | the classifier above | follows `HomeSpaceCenter` |
| `LaunchSiteOnlyGhost` hidden set (LaunchSiteOnlyGhost.cs:36-39, :274) | classifier, cached against `RecordingStore.StateVersion` and the tree count | recomputed after a move: the key holds `LiveHomeSpaceCenter`'s version since #3463 |
| `FlightRecorder.ResolveLandedAtLaunchSite` (FlightRecorder.StartRecording.cs:336-342) and `CaptureStartLocation` (:247-272) | the live `landedAt` name, then `FlightDriver.LaunchSiteName` (:364) | stock names at the own site; a copy with retagged colliders gives no name |
| `RecordingOptimizer.IsLaunchSiteStart` (RecordingOptimizer.cs:647) and `IsLaunchSiteDepartureBoundary` (:724) | `LaunchSiteName` and `StartSituation` only, no position | no change |
| `RouteAnalysisEngine.IsKscOriginRecording` (Logistics/RouteAnalysisEngine.cs:1453) | a non-empty `LaunchSiteName` on Kerbin | a copy must never give a launch-site name, or a route from a rival's pad reads as a KSC origin |
| `ParsekKSC.IsGhostInCullRange` (ParsekKSC.cs:1779) and the KSC-scene playback (ParsekKSC.Playback.cs) | distance to the scene camera; recorded positions | follows the moved camera; no position constant |
| `GameStateFacilityRecorder` (GameStateFacilityRecorder.cs:47, :422), `GameStateBaseline` (GameStateBaseline.cs:128), `FacilityStatePatcher.PatchDestructionState` (GameActions/FacilityStatePatcher.cs:452) | `FindObjectsOfType<DestructibleBuilding>()`; the recorder's two reads go through its core `FindDestructibleBuildingsCore` (GameStateFacilityRecorder.cs:26-27) | a copy that kept the component would add buildings with the stock ids |
| `StockUiFacilityDecoration.HostOf` (StockUiFacilityDecoration.cs:263) | the `SpaceCenterBuilding` of a stock context menu | copies hold none, so no menu opens on them |
| `LiveVesselSnapshot.TryResolveBiome` (LiveVesselSnapshot.cs:720) | biome map at a lat / lon | the home site's own map biome; accepted as "the neighbourhood" (design 7.3) |
| in-game test `RuntimeTests` (InGameTests/RuntimeTests.cs:16444) | `IsWithinKscExclusionZone` | test only |

Hooks and patterns R2 reuses:

- `ParsekScenario.OnMainMenuTransition` (ParsekScenario.SceneTransitions.cs:247) is the main
  menu reset, subscribed as an INSTANCE method because a static `EventData` handler throws
  (:221-228). R1-04's `ParsekRaceBoot`, which calls R2's reconcile, follows the same rule.
- `LaunchSiteExclusionZones.IsMakingHistoryInstalled` (LaunchSiteExclusionZones.cs:103) is
  the expansion check the launch rules reuse.
- Harness: `SWS-1-save-switch-through-main-menu` (harness/scenarios/) already switches saves
  through the main menu in one process; `MC-4-making-history-desert` launches from an
  alternate site on `stock-minimal`; seam verbs `NewGame`, `LoadGame`, `GoToEditor`,
  `LaunchFromEditor`, `LaunchSiteProbe`, `Recover`, `ExitToSpaceCenter`, `RevertToLaunch`,
  `RunTests` exist (TestCommands/TestCommandVerbs.cs).

Module placement today (the folder is the module): `SpawnCollisionDetector.cs` sits in `Ghost/`,
`LaunchSiteExclusionZones.cs` in `Controllers/`, `LaunchSiteOnlyGhost.cs` in `Ghost/`, and the
`ParsekScenario*.cs` files in `Controllers/`. `RaceWorld` (features) therefore must not call
`LaunchSiteExclusionZones` (a backward edge into entry); it moves the space center, and
the Parsek readers follow that (`LiveHomeSpaceCenter`, R2-05).

### 3.3 How the known mods do it (from memory, every point to verify)

- **KSCSwitcher**: finds Kerbin's PQS, the `PQSCity` named "KSC" and the
  `PQSMod_MapDecalTangent` named "KSC"; per site it sets the city's `repositionRadial`,
  `repositionRadiusOffset` and `reorientFinalAngle` and the decal's `position`, `angle`,
  `absoluteOffset` and radius, rebuilds the sphere, re-runs `SpaceCenter.Start` and resets
  the Space Center camera. It keeps the chosen site per save in a scenario module and
  re-applies on load: the same per-save, per-process shape as `RaceSites`.
- **Kopernicus**: edits the same "KSC" city and decal from config while the planetary
  system is built, once per process; it does not undo. Until R7-17 a KSP with Kopernicus was
  "Kerbin modified" for the race; now only what it did to Kerbin counts.
- **Kerbal Konstructs**: places static objects as children of the body's PQS with a
  `PQSCity` each for placement and LOD, and registers launch sites with
  `PSystemSetup.AddLaunchSite`. Its stock-building statics are built from the
  `UpgradeLevel.facilityPrefab` objects of the stock facilities with the facility and
  destruction components removed: the same recipe R2-06 uses for a copy.

## 4. Tasks

### 4.0 The shape the tasks build

Files (all new unless stated):

| File | Module | Holds |
|------|--------|-------|
| `RaceCore/SiteTable.cs` | RaceCore | the table: `SiteRow` (slot, centre lat / lon, ground height, pad point, runway start spot and end, strip half-width, launch areas as P1-02 `LaunchArea` values) and `SiteTable.Get(siteTableId)`; derived values `HomePointsFor(slot)` (added by R2-05) and `LongitudeShift(slot)` (added by R2-04), each with its first production caller; `SiteRow.LaunchAreas` is a readonly field, read through `LaunchAreaGeometry.Contains`; no separate launch-area file (R3W-12 reads the rows, OV-41) |
| `RaceCore/SitePlacementMath.cs` | RaceCore | pure placement math over doubles: the radial for a lat / lon and the decal offset for a height (R2-03), the city offset and the `reorientFinalAngle` correction for a longitude shift (R2-04) |
| `RaceCore/RaceSitesPlan.cs` | RaceCore | `SitesState` (Stock, or table id + home slot) and the pure reconcile decision `Decide(applied, wanted)` |
| `RaceCore/RaceSitesSequence.cs` | RaceCore | the ordered apply and restore steps over a port `IRaceSitesWorld`, with rollback on a failed step |
| `RaceCore/KerbinFingerprint.cs` | RaceCore | expected stock Kerbin values and the pure comparison |
| `RaceCore/SceneryStripPolicy.cs` | RaceCore | pure keep / remove / retag decision per component type name, tag and trigger flag |
| `RaceCore/RaceLaunchRules.cs` | RaceCore | pure "may this game launch from site name X" |
| `RaceWorld/RaceSites.cs` | RaceWorld | the live owner: applied state, `Reconcile(wanted, scene)` |
| `RaceWorld/RaceSitesWorld.Terrain.cs` | RaceWorld | the live Kerbin behind `IRaceSitesWorld` (class `RaceSitesWorld`, one partial per kind of object): add / remove the three copies of the stock ground patch |
| `RaceWorld/RaceSitePatch.cs` | RaceWorld | such a copy: stock's patch, answering for its own side of Kerbin only |
| `RaceWorld/RaceSitesWorld.Move.cs` | RaceWorld | move / restore the "KSC" city, refresh the stock caches at the request and again at scene ready, lower the Space Center camera |
| `RaceWorld/RaceScenery.cs` | RaceWorld | build / destroy one KSC copy |
| `RaceWorld/RaceSitesWorld.Kerbin.cs` | RaceWorld | the live reads behind the fingerprint |
| `ParsekRaceBoot.cs` (R1-04's, edited) | Controllers | R1-04's one process-lifetime addon; its handler `OnSceneRequest(GameScenes)` runs on every `onGameSceneLoadRequested` request (the main menu included); R2-01 adds a call inside it: the wanted state from the gate decision the handler just applied, then `RaceSites.Reconcile` (OV-51; no second addon, no empty hook); it also hosts R2-04's scene-ready step |
| `Patches/RaceLaunchGuardPatch.cs` | Patches | prefix on `FlightDriver.StartWithNewLaunch`, postfix on `EditorDriver.OtherLaunchSitesValid` |
| `Patches/RaceLoadGatePatch.cs` | Patches | prefix on `Game.Start()`: the refused load and the first apply of a race save, before its first scene (R2-02) |
| `InGameTests/RaceSitesTests.<Area>.cs` | InGameTests | one category per scene (OV-09): `RaceSites` (SPACECENTER, race save), `RaceSitesFlight` (FLIGHT), `RaceSitesTrackingStation` (TRACKSTATION), `RaceSitesEditor` (EDITOR), `RaceSitesStock` (SPACECENTER, single-player save after a race) |

`RaceSites` state, all process lifetime (design 15.7, "the one piece of state that outlives
a save"):

- `applied` (`SitesState`): Stock, or (`siteTableId`, `homeSlot`). Written only inside
  `RaceSites` methods.
- `baseline` (`StockSiteBaseline`): the stock city's placement fields, the stock decal's
  fields, the facility spawn-point values and `SpaceCenter.Latitude/Longitude`, captured on
  the first apply of the process while Kerbin is stock, re-checked on every restore.
- `decals` (slot -> GameObject) and `copies` (slot -> GameObject): what apply added, so
  restore removes exactly that. Named `ParsekRaceSiteDecal<slot>` / `ParsekRaceSiteCopy<slot>`
  so tests and the fingerprint can find them.
- `lastFailure` (string): why the last apply failed, for the log and the tests.

When it applies and removes: R1-04's `ParsekRaceBoot.OnSceneRequest` calls `Reconcile` on
every `onGameSceneLoadRequested` request (the main menu included), which stock
fires before it loads the next scene (HighLogic.cs:795). The wanted state is Stock when the
next scene is the main menu or the game being ENTERED carries no race mark, and
(`siteTableId`, `siteSlot`) from `RaceGate` otherwise. The game being entered is the one
`ParsekRaceBoot` has just decided on: `FlightDriver.FlightStateCache` for a flight entered from it,
`HighLogic.CurrentGame` otherwise. Reading `HighLogic.CurrentGame` here for a quickload or a revert
would read the game being left (S4a). `RaceSitesPlan.Decide` gives one of:
`Nothing`, `Apply(slot)`, `Restore`, `RestoreThenApply(slot)`, `Refuse(reason)`. So:

- a race save's first scene, created or loaded: Apply;
- every scene change inside one race save (flight, quickload, revert, rewind, Re-Fly): Nothing;
- main menu: Restore;
- a single-player save reached from a race save by ANY route (main menu, the in-game load,
  a harness `LoadGame`): Restore before its first scene builds;
- another race save with another home slot: RestoreThenApply (case 31).

In a single-player session with nothing applied the call returns after one comparison
and logs nothing.

Logging (tag `RaceSites`, design section 10):

- Info `Sites applied: table=<id> home=<slot> lat=<f4> lon=<f4> height=<f1> ms=<f1>` (R2-07 adds
  its copies);
- Info `Sites restored to stock: scene=<s> ms=<f1>`;
- Info `Reconcile: scene=<s> applied=<state> wanted=<state> action=<action>` (only when
  either state is not Stock);
- Info per copy `Scenery copy built: slot=<n> objects=<n> removedComponents=<n>
  retaggedColliders=<n> removedTriggers=<n> levelPrefabs=<n>` (at most three per apply);
- Warn `Sites apply|restore failed at step=<step>: <reason>; standing=<state> ms=<f1>` and
  `Kerbin is modified: <reason>`; Warn `Stock baseline drift: <field>` on a restore that
  finds stock values changed;
- Verbose for each step of the sequence.

### 4.1 Task list

#### R2-01 Site table and the reconcile decision, wired log-only

- **Change:** `RaceCore/SiteTable.cs` with table `kerbin-equator-1`: site 0 from the stock
  numbers (pad -0.0972 / -74.5575, runway start spot -0.048685 / -74.724506 as in
  SpawnCollisionDetector.cs:216-225, footprint centre -0.074 / -74.64, ground 66 m); sites 1
  to 3 PROVISIONAL, the ones S4b flew on (106.7 E / 135 m, 18.8 E / 520 m, 162.3 W / 676 m, all at
  -0.074), until S1b. Pad, runway start spot and end of site k are site 0's points shifted by the centre
  longitude difference (same latitude, same orientation); launch areas per row as P1-02
  `LaunchArea` values (pad `LaunchArea.Circle` 100 m, runway `LaunchArea.Strip` plus 50 m;
  design 7.3, 13.C.7), the only race launch-area definition: R3W-12 tests a point against a
  row's areas with P1-02's `LaunchAreaGeometry.Contains` (OV-41; no `RaceLaunchAreas.cs`).
  Unknown table id answers null. `RaceCore/RaceSitesPlan.cs` with `SitesState` and
  `Decide`. `RaceWorld/RaceSites.cs` with `Reconcile(wanted, sceneName)` that in this task
  only logs the decision. R2-01 adds a call inside R1-04's handler
  `ParsekRaceBoot.OnSceneRequest(GameScenes)`, which runs on every
  `onGameSceneLoadRequested` request (the main menu included): it builds the wanted state
  from the gate decision the handler just applied, by `RaceGate.HasRaceMark` and never by
  `IsRaceActive`, and calls `RaceSites.Reconcile` (OV-51;
  no second addon; R1-04 leaves no empty hook). The mark decides because a race save in which
  Parsek is inert (teleport test mode, a backup hold, a load fault) still has its pads, runways and
  parked vessels at the home site: going by "race active" would put the stock space center back
  under them at the next scene change.
  Placement rules for the new files. Uncalled-method ratchet (`docs/dev/arch/README.md`
  :513-516): every member lands with a production caller. `SiteTable.Get`, `Decide` and
  `Reconcile` are reached from `OnSceneRequest`; the table itself is built in `SiteTable`'s
  static initializer (a root), so this task adds the `LaunchArea.Strip` factory to P1-02's
  `LaunchArea.cs` together with `SiteRow.LaunchAreas` (P1-02 does not create it; P1-02 is
  behavior-neutral since the owner's answer to Q-04, 2026-11-14, moved the longitude wrap
  itself to the launch pad fixes work on main, so `LaunchArea` and `LaunchAreaGeometry`
  always exist before this task); `SiteRow.LaunchAreas` is a readonly field (no method);
  `HomePointsFor` lands with R2-05 and `LongitudeShift` with R2-04, their first callers.
- **Proof:** xUnit `SiteTableTests` (four rows, slots 0-3, site 0 equal to the stock constants,
  derived points of site k at the same latitude and shifted longitude, longitude wrap at 162.3 W,
  unknown id null, every launch area contains its own pad and runway through
  `LaunchAreaGeometry.Contains`); `RaceSitesPlanTests` (truth table over Stock / race(slot) pairs,
  including same save, other slot, unknown table -> `Refuse`, and a marked save with Parsek inert
  -> Nothing); a cell that a quickload into flight is judged by the entered game, not the one being
  left; log-capture test of the `Reconcile:` line. Live: one `Reconcile:` line per scene
  change in a race save, none in a single-player save.
- **Registers:** nothing new in `scripts/arch/modules.toml` (the RaceCore rule is R1-03's, the
  RaceWorld rule R3W-02's; `ParsekRaceBoot.cs` sits in `Controllers/`); headless pins for
  the RaceCore files; `scripts/arch/log_tags.json` (`RaceSites` -> RaceWorld) via
  `logtags.py --write`; facts pins if a method crosses the complexity watch band.
- **Size:** M. **Depends on:** R1-03, R1-04, P1-02, R3W-02 (the RaceWorld module registration;
  `RaceWorld/RaceSites.cs` needs the rule).
  **Spike:** S4a is done: the hook is the scene request, and the wanted state comes from the
  decision `OnSceneRequest` just made (never a second read of `HighLogic.CurrentGame`, which is the
  game being left at a quickload or a revert). S1b, soft, changes the three rows' numbers and
  launch-area rows only; R2-12 waits for it.
- **PC:** yes, one look at the log in a race save and a single-player save.
- **Risk:** low; log-only.
- **As built** (#3466; todo id `MP-RACE-SITES`):
  - **The wanted state comes from the game being ENTERED.** `HighLogic.CurrentGame` is not always it. A
    Space Center save quickloaded in game (F9, the load dialog) and a revert to the editor ask for the
    scene while the old game is still current, and stock announces the new one through
    `onGameStatePostLoad` in the same call; so the race gate reads a game announced in the request's own
    frame first, then the flight cache (R1-04), then the current game.
  - **The save's folder and Parsek being off are read at the request too**, not carried over from the
    scene before: a game loaded from another folder, or one in which Parsek went inert, is judged as
    what it is at that moment.
  - The line reads `[RaceSites] Reconcile: scene=.. applied=.. wanted=.. action=..`, and nothing at all
    while Kerbin is stock and stays so. An unknown table logs `action=Refuse`; the turn-back is R2-02's (built since).
  - After each load `CheckLoadedGame` warns `Loaded game wants other sites` when a scene was built for
    the wrong game. No known way in causes it.
  - The places of sites 1 to 3 were provisional until S1b's scan, which moved site 3 (2026-12-23). The runway's half width stays 35 m, the paved
    strip; its solid box is 190 m wide (S4a). Its two ends are S4a's measured ones (R2-03).
  - **The areas of stock's other launch sites are NOT in the site table.** `SiteRow.LaunchAreas` is the
    pad and the runway of the four space centers. What a rival's leftover on one of the other sites does
    is R3W-12's to decide.

#### R2-02 Kerbin fingerprint and the modified-Kerbin refusal

- **Change:** `RaceCore/KerbinFingerprint.cs`: the expected stock values (radius 600000 m,
  rotation period, gravitational parameter, the "KSC" city and "KSC" decal present with their
  stock placement numbers, terrain heights at eight sample points away from every site and
  alternate site, each within a tolerance) and `Evaluate(observed) -> (ok, reason)`; a planet
  pack assembly (Kopernicus, KSCSwitcher) loaded is a reason too (KSCSwitcher alone since R7-17). `RaceWorld/KerbinProbe.cs`
  reads the observed values (`FlightGlobals.GetHomeBody()`, `pqsController.GetSurfaceHeight`,
  `AssemblyLoader.loadedAssemblies`), Unity reads kept in `NoInlining` cores (CLAUDE.md, mono).
  `RaceSites.CheckKerbinStock(out reason)` fills the empty Kerbin slot of R1-10's
  `RaceInstallCheck` refusal list (create and join; design 7.2, case 24): R2-02 owns the
  whole fingerprint, radius and rotation period included, and R1-10 keeps only the slot
  (OV-31); `Reconcile` returns `Refuse` before any change when it fails. Ratchet: the slot
  call and `Reconcile` are the production callers of `CheckKerbinStock`,
  `KerbinFingerprint.Evaluate` and `KerbinProbe`, all in this PR.
  - The refused load (question 10.1, owner, 2026-11-15: refuse to load). The refusal is
    decided before stock loads the save's first scene, in `Patches/RaceLoadGatePatch.cs`, a
    prefix on `Game.Start()`. Decompile facts (`r0-spikes.md` 3.3, "Game start"): every way
    into a saved game sets `HighLogic.CurrentGame` and then calls `Game.Start()`, which is
    what loads the first scene (Game.cs:1752-1865); a scene request made from inside
    `onGameSceneLoadRequested` cannot turn a load back, because `HighLogic.LoadScene` fires
    that event and then calls `SceneManager.LoadScene` itself (HighLogic.cs:690-705, 795),
    so `ParsekRaceBoot.OnSceneRequest` is not the refusal point. The prefix: when the game
    being started carries a race mark (read from its proto scenario node, R1-04's gate,
    `HasRaceMark`), it
    runs `RaceSites.Reconcile` for that game ahead of the scene request (the Kerbin check
    and, for Apply, the apply itself; the scene request's own `Reconcile` then finds
    Nothing). On `Refuse`, or an apply that failed and restored stock, it returns false:
    stock does not load the scene, `HighLogic.CurrentGame` is set back to null (flown in S4a: the
    main menu goes on working and another save loads), and one screen message names the reason (an
    event: the load did not happen). A game without a race mark passes after one check, with no log
    line. A mark that is there but newer than this build or unreadable (R1-04's `link-newer`,
    `link-invalid`) is refused the same way (2026-12-22): its home site is unknown, and a race save
    never loads on stock Kerbin (question Q-10). Continue greys such a save for the same reason (R1-26).
    R2-04's "restored to stock" outcome becomes this refusal, as an edit to R2-04's file in this PR.
    Log: Warn `Race load refused: reason=.. path=..`. What happens on each way in:
    - main menu, Resume Saved (the load dialog): the player stays at the main menu with the
      message. Stock has already rewritten `persistent.sfs` from the game it just read
      before it calls `Game.Start()` (MainMenu.cs:1497); no Parsek code and no scene runs,
      so the save's content is what was read. S4a's diff: the timestamp and one empty message node,
      nothing else;
    - main menu, new game, and Parsek's Create and Join: R1-10's `RaceInstallCheck` runs the
      same Kerbin check before anything is created, so a refusal there is the dialog's; an
      apply that fails at the new save's first start is refused by the prefix like a load;
    - scenarios: never race saves, the prefix passes;
    - the in-game quickload and its load dialog (F9, Alt+F9): the quicksave is of the same
      race save, so the decision is Nothing (the sites are applied in this process for the
      same mark). If it ever refuses (only a hand-edited quicksave naming another site
      table could), the prefix also requests the main menu, since the player is in a
      scene; stock has by then written the quicksave's game into `persistent.sfs`, as a
      stock quickload always does (`QuickSaveLoad.quickLoad`, `GamePersistence.SaveGame`
      before `Game::Start`);
    - Parsek's seam `LoadGame` and `NewGame` (`game.Start()`) go through the same prefix;
      rewind, Re-Fly, revert, a Mission Rewatch and the return from the teleport test mode stay
      inside one race save (`StartAndFocusVessel`) and never call `Game.Start()`.
    S4a proved the prefix (2026-12-22), so the fallback that let the load finish and then sent the
    player back is dropped.
- **Proof:** xUnit `KerbinFingerprintTests` (stock values pass; each changed value, a
  missing city or decal and a planet-pack assembly each fail with their own reason; culture
  invariant reason text); a pure decision cell that `Refuse` and an apply failure both give
  the refused load; an in-game check on the owner's PC that a refused race save stays at
  the main menu with the message, no scene loads, and `persistent.sfs` is unchanged (file
  hash before and after; a difference made only by stock's own rewrite before
  `Game.Start()` is shown by a diff, as in S4a). In-game test
  `RaceSitesStock.KerbinIsStock` (SPACECENTER of a
  single-player save, hosted by SITES-2) records the eight heights it reads, so the table of
  expected heights is taken from a real game once (S5 compares them across two processes on
  one PC; a second machine is a cross-check).
- **Registers:** the one call in R1-10's refusal slot; headless pins;
  `design-gui-inventory.md` (one screen message added, the refused load; and R1's dialog
  wording if it changes); `LoadReconcilePolicy` only if the turn-back needs a new load kind
  (expected: none, no `OnLoad` runs); the Harmony patch list in `.claude/CLAUDE.md` as a new
  bullet under the "ParsekHarmony.cs + Patches/" entry (README rule 10), then `cp
  .claude/CLAUDE.md AGENTS.md`; CHANGELOG under `1.1.0`.
- **Size:** M (was S to M; the refused load is added). **Depends on:** R2-01, R1-10. **Spike:** none
  open. S5: heights are equal to the bit in every process and on both installs, so the terrain check
  stays; S4a: the `Game.Start()` prefix works.
- **PC:** yes (expected heights, one in-game run).
- **Later edit:** R1-20 adds the tech tree and part-value check to this prefix, after the
  Kerbin check (a refusal with its own reason, or a warning with Continue or Cancel; owner
  rulings of 2026-11-15).
- **Risk:** medium; a too-tight tolerance refuses honest installs, which the two-process
  sample settles (S5: no difference at all; a second machine cross-checks it).
- **As built** (todo id `MP-RACE-SITES`):
  - **No `KerbinProbe.cs`.** The reads are a partial of the live world, `RaceWorld/RaceSitesWorld.Kerbin.cs`,
    behind `IRaceSitesWorld.ReadKerbin`, because the test world of `RaceSitesTests` answers there.
    `KerbinFingerprint.FindDifference` answers null or the first difference in words.
  - **The KSC's ground patch is checked by the ground it makes**, the height at the stock pad, not by its
    own numbers: what a race needs is the ground.
  - **Heights at the main menu.** A terrain that was never started answers height queries without its
    height map's coordinates (decompiled `PQS.StartSphere`, `SetupBuildDelegates`), so the reads set it up
    first through stock's own `SetupExternalRender`.
  - **Kerbin is read only while stock stands.** A moved space center is what a race made of a Kerbin that
    passed; planets are built once per process, so the answer still holds.
  - **A failed setup is a `Refuse` too**, with `site-setup-failed <step>: <why>`; `RaceSites.Reconcile`
    returns it, and `ParsekRaceBoot.AllowsStart` turns the load back.
  - **The start of a game just created or joined** can be turned back as well: `start-failed`, and the race
    and its save stay.
  - The seam's `LoadGame` answers `ERROR load-refused` for a load turned back at the main menu. Its flight
    route calls `StartAndFocusVessel` itself and never asks.

#### R2-03 The three terrain patches in every race save

- **Change:** `RaceSitesWorld.Terrain.cs`: for slots 1, 2, 3 a new GameObject under Kerbin's PQS
  holding a `PQSMod_MapDecalTangent` whose fields are copied from the stock "KSC" decal, with
  `position` = the site's radial and `absoluteOffset` = the site's height from
  `SitePlacementMath`; then the terrain reads its mod list again. S5's recipe: a new GameObject under the sphere
  with a `PQSMod_MapDecalTangent`, the stock patch's public fields copied, and only `position`,
  `angle` and `absoluteOffset` changed. The stock decal is never touched, so site 0 keeps its stock
  patch (design 7.3). Restore destroys the three objects and re-reads the list.
  `RaceSitesSequence` gets its first two steps (`add-ground`, `remove-ground`); `IRaceSitesWorld` is
  declared with them. `RaceSites.Reconcile` now applies and restores (decals only).
- **Proof:** xUnit `RaceSitesSequenceTests` with a fake world (order of steps, rollback after
  a failed step, restore removes exactly what apply added, a second apply is a no-op);
  `SitePlacementMathTests` (radial from lat / lon round trip, offsets). In-game
  `RaceSites.PatchHeights` (SPACECENTER, race save; hosted by RACE-9): `GetSurfaceHeight` at
  nine points of each site's footprint equals the table height within 0.5 m for all four
  sites; `RaceSitesStock.NoPatchesWhenStock` (single-player save; hosted by SITES-2): no
  `ParsekRaceSiteDecal*` object and natural heights at site 1 to 3 points.
- **Registers:** `scripts/arch/lifetimes.toml` entries for the `RaceSites` statics (process,
  with reasons) and `lifetime_pins.toml` if needed; CLAUDE.md key-file entry for
  `RaceSites` (process-lifetime Kerbin state, apply / restore as a pair), copied to
  AGENTS.md.
- **Size:** M. **Depends on:** R2-01. **Spike:** none open (S4b, S5): the added patches work, and
  removing them gives the natural ground back bit for bit.
- **PC:** yes.
- **Risk:** low since the spikes (was medium).
- **As built** (todo id `MP-RACE-SITES`):
  - **No terrain restart.** The plan had one `SetPQSActive` per apply (about 1.3 s, and a second terrain
    update loop beside the scene's own, S4b's "2 against 1"). Stock starts the terrain anew for every
    Space Center and every flight and reads the list of patches then (`PQS.StartSphere`, `SetupMods`),
    so the change at the request is enough. The Tracking Station and the editors start none, but height
    queries read the list there too, so it is re-read at once through the internal
    `PQS.ResetModList`, which only collects and sets up the parts.
  - **A patch does answer on the far side of Kerbin.** S5 looked for it at the wrong point. Stock's
    `OnVertexBuildHeight` tests only the sideways distance from the patch's axis; drawn ground is
    filtered per quad before that, a height query is not. The sites stand nearly opposite each other,
    so about 13 to 16 km from each space center the altitude above ground would have been another
    site's. `RaceSitePatch` refuses points on the far side. Stock's own patch keeps doing it, as in
    every game.
  - **The ground is compared with the stock KSC's, not with one number.** The stock ground is not flat
    to 0.5 m over the whole footprint, so `PatchHeights` asks that the pad, the runway's west end and
    the centre equal the stock KSC's, raised by the site's height, within 0.5 m. Elsewhere stock's patch
    lets some of the natural ground through (7 m off at site 1's worst point, first flight 2026-12-22);
    there the ground may not reach the paving, and each point is logged.
  - A failed step takes back what stood before it and leaves stock Kerbin; the next scene request tries
    again. The file that names `PQSCity` and `SpaceCenter` is R2-04's, so R2-03 needs no
    `race-no-writer` line.

#### R2-04 Move the working space center to the home site

- **Change:** `RaceSitesWorld.Move.cs`: when the home slot is not 0, capture the stock baseline
  (once per process), set the "KSC" city's `repositionRadial` to the home radial,
  `repositionRadiusOffset` to the home height plus the stock city-minus-decal difference
  read from the baseline, and `reorientFinalAngle` to the stock angle corrected by the
  longitude shift (`SitePlacementMath.FinalAngleFor` over `SiteTable.LongitudeShift`, both
  added here with the city offset, their first production caller); call `Orientate()`. Then refresh
  every cache of section 3.1: `SpaceCenter.Instance.Start()`, `SetSpawnPointsLatLonAlt()` on
  each of `PSystemSetup.Instance.SpaceCenterFacilityLaunchSites`, and the position of every
  `CommNetHome` under the city. Restore writes the
  baseline back and refreshes the same caches. New sequence steps `MoveCity`,
  `RestoreCity`, `RefreshStockCaches` in that order after the decals. What S4b adds:
  - **Only at a scene request.** Stock's own setup of the next scene places the city from the changed
    fields. A move inside a loaded scene is not offered by the code: it leaves the camera behind.
  - **The caches are read twice**, at the request and again when the scene is ready (about 5 frames
    in), because the launch-point transforms do not exist between the two. The second read is a
    scene-ready step on R1-04's `ParsekRaceBoot`.
  - **The camera.** Stock keeps the Space Center camera at its height above the stock KSC, so it hangs
    55, 363 and 488 m too high at sites 1 to 3. In each Space Center scene, about 10 frames after it
    is ready, `altitudeInitial` of `SpaceCenterCamera2` is lowered by the site's height minus the
    stock 66 m and `ResetCamera()` is called. The camera is new in every scene, so this runs every
    time and needs no undoing.
- **Proof:** xUnit `SitePlacementMathTests` extended (final-angle correction is zero for
  site 0, sign and size for each site, wraps); `RaceSitesSequenceTests` (the city moves
  only after the decals, restores before they go). In-game `RaceSites.HomeSiteMoved`
  (SPACECENTER, RACE-9): `SpaceCenter.Instance.Latitude/Longitude` within 50 m of the table
  centre; the LaunchPad and Runway spawn points equal the table's pad and runway start spot
  within 2 m; runway bearing (threshold to end) equal to stock within 0.1 degree (catches a
  wrong sign of the angle correction); `RaceSitesStock.StockRestored` (single-player save
  after a race save, SITES-2): every baseline field equal to stock.
- **Registers:** lifetimes for the baseline; CLAUDE.md entry extended (the stock caches
  refreshed and why); `CHANGELOG.md` only if race saves are player-reachable by then.
- **Size:** M. **Depends on:** R2-03. **Spike:** S4b, done. Its code (`SpikeS4Move.cs` on
  `mp/spike-s4-s5`) is the reference for the order and the numbers, not code to merge.
- **Checks S4b leaves to it,** each answered in this task's report from its own flight:
  - the camera was once 55.5 m off, at site 1 after a runway recovery, although it had been lowered;
    55 m is what an unlowered camera shows there. Recover from the runway and come back at least
    three times, and log the camera's height each time;
  - the ground's shape around the moved KSC, point by point against the stock KSC's, dry points only
    (S4b read 435 to 448 m of difference at its worst point, most likely sea floor against land);
  - the city standing on a CLONED patch, with the stock patch still at site 0 (S4b moved the stock
    patch);
  - a quickload and a revert into flight, which must be judged by the game being entered.
- **PC:** yes.
- **Risk:** medium (was high): the move is proven; a missed cache shows only in game (contracts, the
  morning warp).
- **As built** (todo id `MP-RACE-SITES`):
  - `RaceSitesWorld.Move.cs`, steps `move-home` (after `add-ground`) and `move-home-back` (before
    `remove-ground`, and both run whatever the other did). A failed move takes the ground away again.
  - **The stock numbers are read at each move**, because every apply starts from stock Kerbin, and dropped
    when they are written back. There is no baseline to check a restore against; `StockRestored` checks
    the numbers and the launch points in the game.
  - **The copies of the place are turned, not read again**, so there is one step, at the request, and no
    second one in the built scene. The space center's latitude and longitude, the launch points' and the
    ground stations' get the site's shift in longitude and rise in height, and the same taken off on the
    way back. Reading them from the objects fails twice: launch points have no object while a scene
    changes, and a flight near another planet rounds the space center's position to hundreds of metres
    (the origin is at the vessel), which stock never meets because it reads it once, on Kerbin.
  - **The camera's 55.5 m** (S4b, once): `SpaceCenterCamera2.Update` returns while a dialog holds the
    camera, and the one after a recovery does, so lowering its height changed nothing on screen until the
    dialog was closed. The code now has the camera place itself at once. The lowering is asked for from
    the first frame of the scene until the camera is there, not 15 frames in, so the jump is not seen.
  - S4b's 55, 363 and 488 m are 0.8 of the height differences: the space center object is scaled by 0.8,
    and `altitudeInitial` is counted in its scale too.
  - The runway's launch point depends on the building's level, and what stock remembers of it is from the
    first load, up to 150 m off, in every game. `HomeSiteMoved` therefore asks that the live points lie
    within 10 m of the pad's middle and of the runway's middle line.

#### R2-05 Parsek's own home position follows the home site

- **Change:** P1-01 lands `HomeSpaceCenter` with no setter; this task adds it (OV-53):
  `HomeSpaceCenter.Apply(HomeSpaceCenter)` (bumps `Version`) and
  `HomeSpaceCenter.RestoreStock()` on that type, over one private static that only those
  two methods write (`Current` returns it, after P1-03's `CurrentOverrideForTesting`).
  `RaceSites` calls `Apply` with `SiteTable.HomePointsFor(slot)` (added here, its first
  caller; `Apply`, `RestoreStock` and their caller land in one PR) at the end of apply and
  `RestoreStock` at the start of restore (the statics ratchet of design 15.14).
  `LaunchSiteOnlyGhost` adds `HomeSpaceCenter`'s version to its cache key
  (LaunchSiteOnlyGhost.cs:36-39, the recompute guard near :90); P1 does not. The circle
  cache needs nothing here: P1-03 already drops it on a version change, and it never holds the
  stock KSC's own pad and runway (`r0b-prep-small.md` section 9 item 5, OV-52), which come from
  `HomeSpaceCenter` through the detector. `RaceWorld` still never calls
  `LaunchSiteExclusionZones`.
- **Proof:** xUnit: the retirement predicate with `HomeSpaceCenter` set to site 2 retires a
  landed end on site 2's pad and not on the stock pad (`DecideLaunchSiteEndOfFlightRetirement`);
  `Apply` bumps the version and `RestoreStock` returns `Stock`; `LaunchSiteOnlyGhost`
  recomputes when only the version changes; the constants moved on main (2026-12-22:
  `SpawnCollisionDetector.cs:310`, `LaunchSiteExclusionZones.cs:79` and `:236`,
  `VesselSpawner.KscRetirement.cs:88`) and its two newer readers
  (`ParsekScenario.RewindVesselHold`, `ChainTipStaleVessel`) use the same predicate, so they are
  covered; `LaunchSiteExclusionZones.Classify` at the stock pad says "outside" after `Apply` to
  site 2 with P1-03's reader seam handing it the four expansion sites. In-game
  `RaceSitesFlight.RetirementCirclesAtHome` (FLIGHT, race save at slot 1 or above; hosted by
  RACE-10): the KSC zone classifier answers Pad at the home pad's spawn point. The
  single-player suite and lanes EX-1, LF-1, LF-2 stay green (stock value unchanged outside a
  race).
- **As built** (todo id `MP-RACE-SITES`): no code. Main solved it another way with the KSC Switcher support
  (#3463): `Recording/LiveHomeSpaceCenter.cs` reads where the game's own launch pad and runway stand, once per
  frame, and gives a new version when they moved; the circles, their cache and `LaunchSiteOnlyGhost` read
  that. A race's move is seen the same way, so `HomeSpaceCenter.Apply`, `RestoreStock` and
  `SiteTable.HomePointsFor` are not needed and nothing sets the home position. The proof is
  `RaceSitesFlight.RetirementCirclesAtHome`, flown at sites 1, 2 and 3 on 2026-12-23; the rest is held by `ModdedLaunchSiteTests` and lane KSW-1. One
  difference remains between players: at sites 1 to 3 the runway circle lies on the launch point itself, at
  the stock KSC on stock's constant beside it (todo entry of the runway circle, owner ruling 2026-09-23).
- **Registers:** `scripts/arch/lifetimes.toml`: `HomeSpaceCenter`'s static tagged `process`
  ("the home center of the loaded game; written only by Apply / RestoreStock, which
  `RaceSites` calls at every scene request that changes the sites") and
  `lifetime_pins.toml` re-pinned; facts pins (statics written by another production type
  stays flat: the write goes through `HomeSpaceCenter`'s own methods).
- **Size:** S. **Depends on:** R2-04, P1-01, P1-03. **Spike:** none. S4b measured why it is needed:
  with the KSC moved, Parsek's own pad position still named the stock pad, 918 to 1871 km away.
- **PC:** yes (one in-game test).
- **Risk:** low.

#### R2-06 One scenery copy of the KSC, built inert

- **Change:** `RaceCore/SceneryStripPolicy.cs`: allowlist of component types a copy keeps, S5's list
  (`Transform`, `MeshFilter`, `MeshRenderer`, `SkinnedMeshRenderer`, `LODGroup`, and the non-trigger
  `BoxCollider`, `MeshCollider`, `SphereCollider`, `CapsuleCollider`; no `Light`); everything else is
  removed, in passes, because some components need others and cannot go first; every kept GameObject is retagged
  `Untagged`; trigger colliders are removed. `RaceWorld/RaceScenery.cs`: `Build(slot)` clones
  the "KSC" hierarchy under an INACTIVE holder (so no `Awake` or `Start` runs on stock
  components), replaces each upgradeable facility's current level instance with an instance
  of its LAST `UpgradeLevel.facilityPrefab` at the level's local pose, applies the policy,
  parents it under Kerbin's PQS at a local position and rotation computed once from the slot
  (`SitePlacementMath`) and activates. As S5 built it the copy carries NO `PQSCity`: without one it
  is a plain object of the sphere, it never re-places itself, and no stock list knows it.
  `Destroy(slot)` removes it. In this task the copy is built only by an in-game test, not by apply: the
  attribute-rooted `CopyIsInert` (InGameTests is live for the ratchet, `docs/dev/arch/README.md`
  "Uncalled code") is the first caller of `Build`, `Destroy` and `SceneryStripPolicy`; R2-07 adds the
  apply caller.
- **Proof:** xUnit `SceneryStripPolicyTests` (each stock type named in 3.1 is removed:
  `UpgradeableFacility`, `UpgradeableObject`, `DestructibleBuilding`, `SpaceCenterBuilding`,
  `SpaceCenter`, `CommNetHome`, `PQSCity`, any unknown MonoBehaviour; tags always become
  `Untagged`; triggers removed). In-game `RaceSites.CopyIsInert` (SPACECENTER, RACE-9):
  builds a copy
  at slot 2, then asserts no component outside the allowlist under it, every collider
  untagged and non-trigger, `FindObjectsOfType<DestructibleBuilding>().Length` and
  `FindObjectsOfType<UpgradeableFacility>().Length` unchanged by the copy, the copy's pad
  spawn transform (found by the stock facility's `spawnTransformURL`) at the table's pad
  point of slot 2 within 2 m; destroys it. Added 2026-12-22: main casts rays at the ground on
  layer 15 (`VesselSpawner.EndOfRecording`, `FarWatchController`,
  `GhostPlaybackEngine.LaunchDust`), so the test also casts one onto the copy's pad and records
  what it hits: a copy's surface must read as ground at its true height, as the stock pad does.
- **As built** (todo id `MP-RACE-SITES`):
  - Every building is put to its top level's prefab, also one that stands there already, so a copy looks the
    same whatever the player has built or lost. A prefab's ruins are switched off by hand: stock does that
    in `DestructibleBuilding.Start`, which never runs on a copy.
  - Stock switches the KSC's drawn parts off while the view is far from it, and a copy taken then would
    inherit that. The copy is switched on as from near (`RaceScenery.DrawAsFromNear`).
  - One behaviour of our own is on the copy, `RaceSceneryCopy`, a terrain part without work per vertex: it
    draws the copy only within the range stock draws the KSC in. Without it a copy on the far side of Kerbin
    would show through the planet from orbit, where no terrain is drawn.
  - Stock's launch point lies 1.8 m from the table's pad, so the 2 m above would test nothing but luck: the
    test compares the copy's launch point with the real one's, turned, within 1 m.
  - `Build` takes the site the real space center stands at, so it can run before or after the move.
- **Registers:** headless pins; `scripts/grep-audit-*` none.
- **Size:** M. **Depends on:** R2-04 (shares `SitePlacementMath` angle correction).
  **Spike:** S5, done: the inactive clone with the prefab swap gives the full look, with 0 scripts,
  172 meshes and 272 solid shapes per copy. Reference code: `SpikeS5Scenery.cs` on
  `mp/spike-s4-s5`.
- **Checks S5 leaves to it:** a rocket flown INTO a copy's building, with the log naming what it hit
  (S5 saw no damage report, but not whether it hit the copy or the ground); the rocket set down on
  the copy's pad, not dropped from 1 m; the ray onto the pad above.
- **PC:** yes.
- **Risk:** medium (was high); a stock component the allowlist does not know may carry behaviour,
  which is why it is an allowlist.

#### R2-07 Copies at every other site, as part of apply

- **Change:** apply builds a copy at each slot other than the home slot (three copies; at
  site 0 when the home slot is not 0, design case 25 for empty slots); restore destroys them
  first. Sequence steps `BuildCopies`, `DestroyCopies`. All three are built at once: S5 measured 20 ms
  and 4 MB for the three, so there is no lazy build. The one terrain restart of R2-03 serves patches
  and copies together.
- **Proof:** in-game `RaceSites.CopiesPresent` (SPACECENTER, RACE-9) and
  `RaceSitesFlight.CopiesPresent` (FLIGHT, RACE-10), race save: exactly the three expected
  `ParsekRaceSiteCopy<slot>` objects, none at the home slot, the same pad-point checks as
  R2-06 for each; `RaceSitesStock.NoCopiesWhenStock` (single-player save, SITES-2). The
  `Sites applied` line reports copy count and milliseconds (S5's numbers, pinned loosely in
  SITES-1's logContract).
- **As built** (todo id `MP-RACE-SITES`):
  - Steps `build-copies` (last of apply) and `destroy-copies` (first of restore), in
    `RaceWorld/RaceSitesWorld.Scenery.cs`. No terrain restart: stock starts the terrain after the request.
  - Each copy logs its own `Scenery copy built:` line with its cost; the `Sites applied` line has the total ms.
  - `CopiesPresent` took over R2-06's `CopyIsInert`: apply is the caller now, and what is checked is what stands.
  - `RaceSitesFlight.CraftStandsOnEachCopy` puts the craft on every copy's pad. No flight into a copy's building:
    stock's damage goes to a `DestructibleBuilding`, and `CopiesPresent` finds none on a copy.
- **Registers:** lifetimes; CLAUDE.md entry (copies, the allowlist and why).
- **Size:** M (S in code). **Depends on:** R2-06. **Spike:** S5, done.
- **Checks S5 leaves to it:** the copies beside a MOVED space center, one of them at site 0 on the
  stock patch; daylight pictures of the space center at site 3 and of a copy at each of the sites 1,
  2 and 3 (seen at night, or not at all, in the spike).
- **PC:** yes.
- **Risk:** low since the spike (was medium).

#### R2-08 Launch rules: the own site and, when the race uses them, the alternate sites

- **Change:** `RaceCore/RaceLaunchRules.cs`: `Decide(alternateSites, makingHistoryInstalled,
  siteName) -> (allowed, reason)`: "LaunchPad" and "Runway" always; the Making History
  names only when `alternateSites` and the expansion is installed; any other name refused.
  The expansion has EIGHT sites, not the four `StockLaunchSiteNames` lists
  (LaunchSiteExclusionZones.cs:79): RACE-0's first flight (`2026-11-17_0035`) reads
  Cove_Launch_Site, Crater_Launch_Site, Desert_Airfield, Desert_Launch_Site,
  GlacierLake_Launch_Site, Island_Airfield, MahiMahi_Launch_Site and Woomerang_Launch_Site.
  `Patches/RaceLaunchGuardPatch.cs`: in a race save a prefix on `FlightDriver.StartWithNewLaunch`
  (asking `RaceGate.HasRaceMark`, so the rule holds while Parsek is inert too) skips a refused launch
  with a Warn line and one screen message (an event: the launch did not happen), and a postfix on
  `EditorDriver.OtherLaunchSitesValid` returns false when the race does not use the alternate sites.
  Decompile fact (`il/acs.il`, `EditorDriver::setupValidLaunchSites`): that method is the only caller,
  and when it reads false it does not add the alternate sites to the editor's list, so the postfix HIDES
  them from the editor's picker rather than greying them (the same thing a stock game with the option
  off shows; no annotation is needed for an entry that is not there). The race setting wins over a
  mid-game difficulty change (question 10.2, owner, 2026-11-15: launches from those sites stay refused
  and the stock option is greyed). Three parts, all reading one predicate,
  `RaceLaunchRules.AlternateSitesBlocked(link)`:
  - CERTAIN: the field itself is held off. In a race created without the alternate sites,
    `GameParameters.DifficultyParams.AllowOtherLaunchSites` (GameParameters.cs:223) is set
    to false at every load of the race save and again whenever the stock difficulty window
    applies its values. The window fires no `GameEvents.OnGameSettingsApplied` itself (the IL
    of `DifficultyOptionsMenu` holds no reference to it); it hands its values to the
    `OnDismiss` callback its opener passed, so the hold is a postfix on the window's method
    that calls `OnDismiss` (this task's first step names it by decompile). Holding
    the field, not only the picker, matters because stock reads it directly elsewhere:
    `CommNetHome.CreateNode` keeps the alternate sites' ground stations when it is on
    (CommNetHome.cs:212).
  - CERTAIN: the launch refusal above, whatever the field says.
  - IF REACHABLE: the greyed toggle. The option is a toggle of the stock difficulty window
    whose getter and setter are compiler lambdas (`DifficultyOptionsMenu.<>c__DisplayClass14_0
    .<CreateDifficultWindow>b__28` / `b__29`), so there is no named method to prefix. If
    the toggle's UI object can be reached after the window is built (a postfix on
    `DifficultyOptionsMenu.CreateDifficultWindow` finding the toggle by its label key), it
    is set not interactable with the reason appended to its own stock description (the
    stock-control annotation exception), and the click-block is the field hold above. If
    it cannot be reached, the fallback: the toggle stays live, the value snaps back to off
    when the window applies, and one screen message says why ("Other launch sites stay off:
    this game was created without them"); that message is an event (it changed a value the
    player had just set), which the screen-message rule allows. The report of this task
    states which of the two shipped.
  No change outside a race save.
- **Proof:** xUnit `RaceLaunchRulesTests` (matrix of setting x expansion x name, unknown
  names, empty name); log-capture test of the refusal line. In-game
  `RaceSitesEditor.LaunchRules` (EDITOR; hosted by SITES-3's one `RunTests` step):
  `OtherLaunchSitesValid()` follows the race setting and the editor's site list holds no
  alternate site; `AllowOtherLaunchSites` reads false after a load and after the difficulty
  window applies with it switched on (SPACECENTER, `RaceSites` on RACE-9), and either the
  toggle is greyed with its reason or the snap-back message was posted (whichever shipped).
  Harness SITES-3 (R2-14).
- **Registers:** `design-gui-inventory.md` (one screen message added, two with the
  snap-back fallback; the greyed difficulty option as a stock-control annotation when it
  ships); `TooltipEchoBudgetTests` untouched (no tooltip text); Harmony patch list in
  CLAUDE.md as a new bullet under the "ParsekHarmony.cs + Patches/" entry (README rule
  10).
- **Size:** M (was S to M; the greyed difficulty option is added). **Depends on:** R2-01,
  R1-03 (`RaceLink.alternateSites`), R1-10 (the
  manifest's `AllowOtherLaunchSites`). **Spike:** none open; S4b launched from the editor only, so
  this task first shows that the Space Center's own launch window also reaches
  `StartWithNewLaunch` (if not, a second prefix on that path).
- **PC:** yes.
- **Later edit:** R1-21 holds and greys the nine progression settings of design 7.12 beside this
  key, through the same window helpers (owner, 2026-11-15).
- **Risk:** low; there is no stock path to a copy's pad, so the guard is a backstop.

- **As built (2026-12-23, branch `mp/r2-08-launch-rules`):**
  - The first check is answered by the decompile: the Space Center launch window ends in
    `LaunchSiteFacility.launchVessel`, which calls `FlightDriver.StartWithNewLaunch` as the editor's
    `EditorLogic.goForLaunch` does. These are its only two stock callers, so one prefix is enough.
  - Correction to the eight names above: only the four of Making History's own bundle are the race's
    alternate sites (Desert_Launch_Site, Desert_Airfield, Woomerang_Launch_Site, Island_Airfield). The
    other four (Cove, Crater, GlacierLake, MahiMahi) are the ones stock offers after a visit, which
    design 7.3 leaves out of every race because they favor whoever lives nearest.
  - `AllowOtherLaunchSites` does not cover those four: `EditorDriver.setupValidLaunchSites` adds a visited
    one whatever the option says, and in a sandbox game even an unvisited one. So the postfix sits on
    `setupValidLaunchSites`, not on `OtherLaunchSitesValid`, and takes every site off the list that the
    launch rule refuses. That method also fills the Space Center launch window's list
    (`VSDSceneSpawner.onVSDSpawn`).
  - The greyed switch shipped, not the snap-back message. No patch on the window is needed: stock
    fires `OnDifficultySettingsShown` once the window is built and `OnDifficultySettingsDismiss`
    after its callback. `Controllers/ParsekRaceLaunchHold.cs` finds the switch by its label key and
    sets stock's own `OptionInteractableCondition` and `tooltipText`.
  - The value is held when the race scenario loads (before `CommNetScenario.Start` reads it for the
    ground stations) and when the window closes, applied or not. The second is a backstop behind the grey switch.
  - In a race that does use the other sites the option stays the player's own; turning it off costs
    only them.
  - The in-game cells are one category of their own, `RaceLaunch` (two at the Space Center, one in
    the editor), so SITES-3 drives it once per scene.
  - Proof: xUnit `RaceLaunchRulesTests`. Flown on 2026-12-23: `RaceLaunch` passes in a race save, and the
    switch is grey in the picture.

#### R2-09 Science parity: the KSC mini-biomes at home, none at a copy

- **Change:** none in production if S2 confirms the expectation; this task lands the proof.
  In-game tests in FLIGHT at the home site of a race save at slot 1 or above (category
  `RaceSitesFlight`, hosted by RACE-10):
  `RaceSitesFlight.HomePadMiniBiome` (the launched vessel's `landedAt` contains "LaunchPad"
  and the experiment biome stock would use is the LaunchPad mini-biome);
  `RaceSitesFlight.HomeKscAreaMiniBiome` (a probe placed on the KSC grounds of the home site
  gets the "KSC" landed-at name); `RaceSitesFlight.CopyGivesNoMiniBiome` (a downward raycast
  onto a copy's pad, VAB roof and grounds hits only `Untagged`, non-trigger colliders, which
  by Part.cs:7787-7791 and :9561-9583 cannot set `landedAt`).
- **Proof:** the three tests above; a note in the test file citing the stock lines.
- **As built** (todo id `MP-RACE-SITES`): one test, `RaceSitesFlight.HomeMiniBiomes`, stands the craft on the
  home pad and on the space center's grounds; it is also what S2 was to measure at a moved site. "None at a
  copy" is `CopiesPresent` (no tag, no trigger on any copy) and `CraftStandsOnEachCopy` (`landedAt` empty).
  The decompiled code leaves no third place: the name comes from the tag of the shape under the craft
  (`Part.LandedCollisionChecks`, `Part.OnTriggerEnter`), the rest from the biome map. So flying low over a
  site reads that site's natural biome, and R2-10 is needed only if a site's grounds turn out untagged.
- **Registers:** RACE-10's pinned tally (`CommittedBatchTallySourceSyncTests`), if T-35's
  spec is committed by then; until T-35 no spec pins the category and nothing is re-pinned.
- **Size:** S. **Depends on:** R2-04, R2-07. **Spike:** S2, which can fly now on S4b's and S5's
  code. If S2 finds the KSC area to be a
  biome-map biome, R2-10 applies.
- **PC:** yes.
- **Risk:** medium; the main fairness risk of Science and Career races (design 7.3).

#### R2-10 (conditional on S2) Biome override around the sites

- **Change:** only if S2 shows the KSC area biome comes from the biome map. A pure
  `RaceCore` rule "inside radius R of the home site's centre the area biome is the KSC
  biome; inside radius R of the stock KSC when the home slot is not 0 it is the biome the
  map gives just outside that radius" and a postfix on `ScienceUtil.GetExperimentBiome` and
  `GetExperimentBiomeLocalized` (ScienceUtil.cs:118, :140) applying it in a race save. Both
  directions are needed: the home site gains the biome, and the stock location (a copy in
  that game) loses it.
- **Proof:** xUnit for the rule (inside, outside, on the radius, both directions, site 0
  home is a no-op); in-game test at the home site and at the stock location.
- **Registers:** Harmony patch list; CLAUDE.md.
- **Size:** S to M. **Depends on:** R2-09, S2.
- **PC:** yes.
- **Risk:** medium; a biome rule in a stock read path touches every experiment.

#### R2-11 Every stock "home" surface at the home site

- **Change:** in-game tests for the surfaces design 7.3 names, and the fixes S4b asks for
  (none beyond R2-04's camera and caches). SPACECENTER: the camera pivot within 200 m of its stock
  place relative to the city, on the first visit and after a recovery from the runway; the morning warp
  target uses the home longitude (`SpaceCenter.Instance.Longitude` equals the table). TRACKSTATION: the
  KSC map node's world position (`KSCSiteNode`, the Runway facility transform) at the home runway.
  FLIGHT: `SpaceCenter.Instance.GreatCircleDistance` of the vessel on the home pad below 100 m; the KSC
  CommNet home node within 2 km of the home centre after network initialisation. The map and the
  Tracking Station go on showing the stock KSC painted into Kerbin's texture; nothing hides it (known
  and accepted, 2026-12-22).
- **Proof:** in-game `RaceSites.SpaceCenterCamera` (RACE-9),
  `RaceSitesTrackingStation.MapKscNode` (RACE-11), `RaceSitesFlight.RecoveryDistance` and
  `RaceSitesFlight.CommNetHome` (RACE-10).
- **As built** (todo id `MP-RACE-SITES`): `RaceSitesTrackingStation.MapKscNode`,
  `RaceSitesFlight.RecoveryDistance` and `RaceSitesFlight.HomeGroundStation` (the plan's `CommNetHome`), in
  `RaceSitesInGameTests.Home.cs`; no fix was needed so far. The recovery distance is read for the launch pads of
  all four sites, not for the craft, so the order of the tests does not matter. The Space Center's camera and
  the longitude of the morning warp are read by R2-04's `HomeSiteMoved`, in every Space Center visit.
  The camera's opening view must hang 459 m (within 20 m) over the space center, as flown at the stock KSC
  and at sites 1 to 3 on 2026-12-23 (458.1 to 459.2 m).
- **Registers:** the pinned tallies of RACE-9, RACE-10 and RACE-11, if their specs (T-29,
  T-35, T-36) are committed by then; the lane catalog (`python harness/tools/lane_catalog.py`) for a
  category's first test.
- **Size:** S. **Depends on:** R2-04. **Spike:** none open.
- **PC:** yes.
- **Risk:** medium.

#### R2-12 Harness lane SITES-1: a launch, a recovery and a Space Center visit at each site

- **Change:** `harness/scenarios/SITES-1-four-sites.toml` on `stock-tree` (Making History present;
  the stock tree, so R1-20's content check passes and no warning is asked; test-and-harness section
  4): with `RaceSetup action=create` (R1-10) create a race (slot 0) in the temporary shared folder
  `${raceShared}` (T-03), then `RaceSetup action=join` (R1-11) three times (slots 1, 2, 3, first
  free in order), each a new save. Per save: Space Center settles; `ListHandles kind=sites` (T-07)
  gives the working space center, the pad and runway spawn points, the recovery reference point and
  the patch heights, each compared with that slot's `kerbin-equator-1` row (values pinned in the
  spec, tolerances as in R2-03 and R2-04, read through T-46's `tolerance=` comparator);
  `GoToEditor` VAB; `LaunchFromEditor` a small craft to the pad; `ListHandles kind=sites` again in
  flight; `Recover`; back at the Space Center the recovery is logged with full value;
  `ExitToSpaceCenter` visit. One save also runs `RevertToLaunch` (a load inside a race save must
  reconcile to Nothing). No `RunTests` step: the per-site values come from `ListHandles` (OV-03);
  the `RaceSites`, `RaceSitesFlight` and `RaceSitesTrackingStation` cells run on the hosts RACE-9
  (T-29), RACE-10 (T-35) and RACE-11 (T-36) (OV-09). logContract pins `Sites applied:
  table=kerbin-equator-1 home=<slot>` once per save and no `Sites apply failed`.
- **Tier and tag:** `tier = "operator"`, tag `race` (every race lane; test-and-harness section 4).
- **The schedule row:** this task and T-50 (the race campaign generator) each name the other:
  whichever lands second adds the row of T-50's schedule table that puts player B at slot 2,
  so from MS-2 on the campaign's player B flies from a moved site (stage S3,
  test-and-harness section 4b). Done by T-50 (2026-12-23): its first table has player B at slot 2.
- **Sample points:** this task extends T-07's sample-point table of `ListHandles kind=sites`
  with the four patches of `SiteTable` (T-07 ships only the KSC pad and runway ends), and
  re-pins RACE-0's expected lines for the added points.
- **Proof:** the lane; pre-registered readings in its header (a `Sites apply failed` line,
  a `ListHandles kind=sites` value off its row, a launch that lands at the stock pad in a
  slot 1-3 save). No batch, so no `INTERIM_PIN_IDS` entry.
- **As built (2026-12-23, green the same day, `2026-12-23_0503`).** The values are regex windows, as in RACE-0
  (T-46's comparator does not exist yet): the lane's own site 0 turned to the site and raised to its height.
  The pad and runway differ from RACE-0's: stock remembers the launch points of the models that stood before
  the last placement, which are the fully built ones only in the first game of a process. xUnit
  `Sites1LaneLogTests` turns the same values by `SiteTable`, so a changed row is red there before a flight.
  The sample table gained three points, not four patches: the pads of sites 1 to 3 (site 0's is `pad`). The
  third reading is taken where `Recover` ends, so there is no `ExitToSpaceCenter` step. The launch is proven
  to stand on the player's own pad by stock's recovery line, "At LaunchPad" for 100.0%: only the working
  space center's pad carries that name (`CopiesPresent`).
- **Registers:** `docs/dev/autotest-status.md` row; `python harness/tools/lane_catalog.py`
  (new lane, `test_lanecatalog`); `harness/coverage/registry.toml` values if a new
  dimension value is used; check open PR branches for the `SITES-` prefix before taking it
  (`RS-1` is taken by `RS-1-relay-route-endpoint-lost-rescan`).
- **Size:** M. **Depends on:** R2-04, R2-05, R2-07, R2-08, R2-09, R2-11, R1-10, R1-11, T-03,
  T-07; soft: T-46 (the tolerance comparator). **Spike:** S1b: this lane pins the sites' final
  numbers, so the finer scan is in the table before it flies. (Conversion of recoveries or careers:
  none is needed. S4b's recoveries paid in full at every site.)
- **PC:** yes (a flight).
- **Risk:** medium; a long lane (four saves); tier by measured p50 after the first flight.

#### R2-13 Harness lane SITES-2: back to stock Kerbin, and race to race

- **Change:** `harness/scenarios/SITES-2-sites-restore.toml`, the one lane for stock Kerbin
  after a race save (it absorbs T-14's RACE-5, OV-04): create a race and join it twice as in
  SITES-1 (saves at slots 1 and 2); load the slot 2 save; `ListHandles kind=sites` shows
  slot 2's row. Then (a) `NewGame` SANDBOX with `as=` through the main menu (SWS-1's
  route): `ListHandles kind=sites` equals RACE-0's stock values (T-07's baseline, pinned in
  the spec); (b) back to the slot 2 save with `LoadGame`: applied again; (c) the slot 1 save
  loaded straight from the slot 2 save: `Sites restored ... reason=other-race-save` then
  `Sites applied ... home=1`, and `ListHandles kind=sites` shows slot 1's row; (d) a direct
  seam `LoadGame` of the single-player save straight from the slot 1 save's Space Center
  (no main menu; `harness/run.py:1978-1979`): `ListHandles kind=sites` equals RACE-0's stock
  values again. Last, the spec's one `RunTests category=RaceSitesStock` in that
  single-player save (`StockRestored`, `NoPatchesWhenStock`, `NoCopiesWhenStock`,
  `KerbinIsStock`). Design cases 23 and 31.
  - The warning path, on purpose: this lane runs on `stock-minimal`, whose CommunityTechTree
    and ProbesBeforeCrew make the tree differ from the race content table (R1-20; design
    7.2). The create and joins pass `unscoredConfirm=continue` and each race `LoadGame` the
    same; logContract pins `[Race] Content check: result=warn` and `Content warning:
    choice=continue source=seam` at each, and no second warning inside one save in one
    process. One extra `LoadGame` of the slot 1 save with `unscoredConfirm=cancel` stays at
    the main menu with `persistent.sfs` unchanged (hash before and after), and a create with
    `unscored=off` is refused (`content-differs`; since R1-28 `mods-not-allowed`, and every create says
    `mods=none`) with nothing written. The rest of the lane
    is unchanged by the warning (the sites do not depend on the tree).
- **Proof:** the lane, with logContract on the restore and apply lines in order and the
  `ListHandles` comparisons against RACE-0; never-flown pins (`total=` exact) and an entry
  in `IngameBatchWiringGroupTests.INTERIM_PIN_IDS` until the first flight.
- **Registers:** as SITES-1, plus `CommittedBatchTallySourceSyncTests` pins for
  `RaceSitesStock` and the new category in the lane catalog.
- **Flown 2026-12-24:** `2026-12-24_0051` PASS on its first flight, 87 s, `total=5 passed=5 failed=0 skipped=0`.
- **Size:** M. **Depends on:** R2-12, T-07, R1-20; soft: T-46 (the tolerance comparator).
- **PC:** yes.
- **Risk:** low.

- **As built** (2026-12-23, never flown): it needs a race content table (R1-19), which the build has: without one a
  race names none and nothing is compared. Where it differs from the text above:
  - "Unchanged `persistent.sfs`" is not read: the seam's `LoadGame` writes that file before it starts the
    game. The lane proves that the refusal comes with no site applied, and that Bob's game still opens.
  - The two refused creates come first, on the empty folder that the real one needs.
  - Bob's game is loaded once more while it runs, without an answer: no question, nothing moved.
  - Of the launch points only the pad is compared, at either building level: stock remembers the point of
    the model that stood when it last placed the space center (4.8 m apart).
  - Every load but the first is the player's own (`playerLoad=true`).

#### R2-14 Harness lane SITES-3: launch rules and the alternate sites setting

- **Change:** `harness/scenarios/SITES-3-launch-rules.toml` on `stock-tree` (as SITES-1): one race
  created with the alternate sites on (a launch from the Desert pad works, as MC-4 does it)
  and one with them off (the spec's one `RunTests category=RaceSitesEditor` in the editor:
  `LaunchRules`, the picker offers no other site; a forced launch to "Desert_Launch_Site"
  through the seam is refused with the `RaceLaunchGuard` line). Plus a vessel left on the
  home pad: `LaunchSiteProbe` reports the stock "launch site not clear" dialog at the home
  site (the tags moved with the city).
- **Proof:** the lane; never-flown pins and an `INTERIM_PIN_IDS` entry until the first
  flight.
- **Registers:** as SITES-2 (`RaceSitesEditor` pins). A forced-site launch arg on
  `LaunchFromEditor` if it has none (TestCommands; then `GuiCensusSeamVerbTests` / hlib
  sync if the verb grammar changes).
- **Size:** S to M. **Depends on:** R2-08, R2-12.
- **PC:** yes.
- **Risk:** low.
- **As built** (2026-12-23, green on its first flight, `2026-12-23_0453`): `LaunchFromEditor` had its `site` argument already, so no
  verb changed. The category is R2-08's own `RaceLaunch` (its Space Center cells and its editor cell),
  not `RaceSitesEditor`. The forced launch behind the seam's own check is that category's
  `OtherSiteLaunchRefused`, which calls stock's launch straight; the seam's desert launch in the editor
  is turned down one step earlier, because the site is no longer in the list. The player joins, so
  the pad that stock finds occupied is site 1's. A folder holds one race, so two `raceFolder` steps take
  the first race out before the second is created.
- **Added 2026-12-23** (todo RACE-RUNWAY-START-AFTER-UPGRADE): in the same game at site 1 a plane is recorded
  on the first-level runway's start spot, the flight rewound and the runway fully built; the replay's
  end puts the plane away. A race's space center now has the runway circles of the stock one
  (`HomeSpaceCenter.TurnedEastDegrees`), so an upgrade moves none. Green in `2026-12-23_1707`.

#### R2-15 Fold the findings into the design and the plan of record

- **Change:** docs only: design 7.1 and 15.7 (reconcile at every scene request, not only at
  the main menu), 7.3 (the stock patch never moves; every race save carries the three new
  patches; the orientation correction; the copy recipe; the KSC area as a mini-biome if S2
  confirms it), section 12 rows (the stock caches list of 3.1). Rebuild the design PDF with
  `scripts/build-design-pdfs.py` if the design is in its `DOCS` table.
- **Proof:** none (docs).
- **Registers:** `test_doc_spec_sync.py` reads `docs/dev` (keep lane ids consistent).
- **Size:** S. **Depends on:** R2-04, R2-09 (and S2's result; S4a, S4b and S5 are folded in since
  2026-12-22, design 7.1, 7.3, 12 and 15.13).
- **PC:** no.
- **Risk:** low.
- **As built:** design 7.3 (equal science settled, what follows a move as it is built, the grass plates),
  12 (the move, the camera, the copies and the science rows), 7.7 and 15.14 (where the 50 m circles come from), 15.11 (P1's row), 15.13 (no terrain restart).
  7.1 and 15.7 already said "every scene request" since 2026-12-22.

#### R2-16 The grass plates under the buildings take the colour of the ground around them

- **Change:** polish, found by S4b's and S5's pictures. Every KSC building stands on a grass plate
  that is part of its model, pale yellow-green with a hard edge. At the stock KSC it matches the
  ground; at sites 1 to 3 the natural grass is darker and the plates show, most at site 1. One tint
  per `SiteTable` row (new field, chosen from daylight pictures), applied to the plates' materials at
  the moved space center and at the copies. The task finds first which materials are the plates: one
  that also colours the buildings needs a copy of its own, and a stock material is never edited in
  place, since the stock KSC shares it. Restore gives the stock materials back.
- **Proof:** xUnit for the row's tint (site 0 has none); in-game `RaceSites.GrassPlates` (SPACECENTER,
  RACE-9): the plates' renderers at a site hold the tint, and after a restore every KSC renderer has
  the material it started with; daylight pictures of each site before and after.
- **Registers:** RACE-9's pinned tally; the lifetimes entry of the material copies.
- **Size:** S. **Depends on:** R2-07. **Spike:** none. Blocks nothing: the move and the copies ship
  without it.
- **PC:** yes (pictures).
- **Risk:** low.
- **As built** (todo id `MP-RACE-SITES`): `SiteRow.GrassRed` / `GrassGreen` / `GrassBlue`, a factor per
  channel, and `RaceWorld/RaceSitesWorld.Grass.cs`. The plates are the 13 materials
  `ksc_exterior_terrain_grass_*` with the shader `KSP/Scenery/Diffuse Ground KSC`, which holds the grass
  colour (`_GrassColor`) apart from the paving's, and no building uses it. So no material is copied: the
  colour is laid over the material per renderer and material slot (`MaterialPropertyBlock`), and the way back
  clears it. A building's new model, after a load or an upgrade, gets it at `OnUpgradeableObjLevelChange`.
  - The factors are ground over plate on the daylight pictures of the 2026-12-23 flights, divided by the same
    ratio at the stock KSC (1.02 / 1.03 / 0.91), so the faint difference stock has stays.
  - Tests: `SiteTableTests.GrassTint_DarkensEverySiteButStocks`; in-game `RaceSites.GrassPlates` and
    `RaceSitesStock.GrassPlatesWhenStock`.
  - Flown 2026-12-23 (ground over plate, red / green / blue): stock KSC 1.019 / 1.025 / 0.911, site 1
    1.018 / 1.024 / 0.918, site 2 1.028 / 1.033 / 0.922, site 3 at its new place 1.017 / 1.030 / 0.913. No
    factor needs a correction. In single player afterwards the plates have stock's colour again.
  - Known difference from stock: the glow under the mouse (`SpaceCenterBuilding.HighLightBuilding` sets a
    block on the whole renderer) does not reach a coloured plate, since a block on a material slot replaces
    the renderer's. The buildings glow as before. A block on the whole renderer is no way out: the first
    hover would wipe the colour.

### 4.2 Order

R2-01, then R2-02 / R2-03 / R2-08 (independent), then R2-04 (after R2-03), then R2-05 /
R2-06 / R2-11 (after R2-04), then R2-07 (after R2-06), R2-09 (after R2-07), R2-10 if needed,
then the lanes R2-12, R2-13, R2-14, then R2-15; R2-16 (polish) any time after R2-07.

Inert in single-player saves at every step: the only code that runs outside a race save is
the one reconcile comparison `ParsekRaceBoot` makes at a scene request (R2-01) and the two
Harmony patches' race-gate check (R2-08). Between R2-03 and R2-04 a race save at slot 1 to
3 still plays at the stock KSC with the new patches standing empty; race saves exist only in
development builds then.

## 5. Parallel tracks

- Track A (terrain and move): R2-03 -> R2-04 -> R2-05.
- Track B (launch rules): R2-08, any time after R2-01.
- Track C (fingerprint): R2-02, any time after R2-01 and R1-10.
- Track D (scenery): R2-06 can be written beside R2-04 (its own files `RaceScenery.cs`,
  `SceneryStripPolicy.cs`) but lands after R2-04 because it uses the angle correction in
  `SitePlacementMath.cs`; R2-07 wires it into the sequence.
- Track E (proof): R2-09, R2-11 after R2-04 / R2-07; lanes last.

Hot files that force an order: `RaceWorld/RaceSites.cs` and `RaceCore/RaceSitesSequence.cs`
(every step is added there: R2-03, R2-04, R2-05, R2-07), `RaceCore/SitePlacementMath.cs`
(R2-03, R2-04, R2-06), `InGameTests/RaceSitesTests.cs` (every task adds tests; split into
`RaceSitesTests.<Area>.cs` partials to avoid conflicts), the pinned tallies of the
RACE-9, RACE-10 and RACE-11 specs (once T-29, T-35 and T-36 commit them, each new test re-pins its
host's `total=`; before that there is nothing to re-pin, and the first test of a category
regenerates the lane catalog in its own pull request: R2-02, R2-03, R2-05, R2-08, R2-11),
`scripts/arch/lifetimes.toml`, `scripts/arch/headless_pins.toml`,
`docs/dev/flight-profiles.md` (generated by the lane catalog), `docs/dev/autotest-status.md`.
R2-01 adds one call to R1-04's `ParsekRaceBoot.cs`, and R2-05 edits P1-01's
`HomeSpaceCenter.cs` and P1-03's `LaunchSiteExclusionZones.cs`: each lands after the task
that created the file.

## 6. Tests and proof

Unit tests (xUnit, cloud or local, no game):

| Test class | Proves |
|------------|--------|
| `SiteTableTests` | the table's rows, derived points, wrap, launch areas |
| `RaceSitesPlanTests` | the reconcile truth table, including every load route of 4.0 |
| `RaceSitesSequenceTests` | step order, rollback on failure, restore is the inverse, idempotence, the log lines (log sink) |
| `SitePlacementMathTests` | radial, offsets, the final-angle correction |
| `KerbinFingerprintTests` | each reason, invariant text |
| `SceneryStripPolicyTests` | the allowlist and retag rule |
| `RaceLaunchRulesTests` | the launch matrix |
| retirement / `LaunchSiteOnlyGhost` tests (R2-05) | the single-player rule follows the home site |

In-game tests, one category per scene (OV-09), each `InGameAssert.Skip` with the context it
needs ("needs a race save at slot 1 to 3", "needs a single-player save"); a host lane runs
one batch in one scene, so each category has exactly one host:

| Category | Scene and save | Host | Tests |
|----------|----------------|------|-------|
| `RaceSites` | SPACECENTER, race save at slot 1 to 3 | RACE-9 (T-29) | `PatchHeights`, `HomeSiteMoved`, `CopyIsInert`, `CopiesPresent`, `SpaceCenterCamera` |
| `RaceSitesFlight` | FLIGHT, race save at slot 1 to 3, vessel on the home pad | RACE-10 (T-35) | `RetirementCirclesAtHome`, `CopiesPresent`, `HomePadMiniBiome`, `HomeKscAreaMiniBiome`, `CopyGivesNoMiniBiome`, `RecoveryDistance`, `CommNetHome` |
| `RaceSitesTrackingStation` | TRACKSTATION, race save at slot 1 to 3 | RACE-11 (T-36) | `MapKscNode` |
| `RaceSitesEditor` | EDITOR, race save without the alternate sites | SITES-3 (R2-14) | `LaunchRules` |
| `RaceSitesStock` | SPACECENTER, single-player save after a race save | SITES-2 (R2-13) | `KerbinIsStock`, `NoPatchesWhenStock`, `StockRestored`, `NoCopiesWhenStock` |

What they prove together: the working space center at each site (pad and runway spawn,
Space Center scene, recovery distance), terrain heights equal the table, scenery present and
inert, sites removed on leaving (design 11, in-game list).

Parity across games: a copy at slot k and the working center at slot k are placed by the
same `SitePlacementMath` calls from the same row, and both tests compare against the table's
numbers, so the SITES-1 readings of different saves (`ListHandles kind=sites`) compare with
each other through the table. S5 compares the same heights read in two processes on one PC;
a second machine is a cross-check, not a gate.

Harness lanes: SITES-1 (four sites, no batch), SITES-2 (restore, race to race, compared with
T-07's RACE-0 stock baseline, both load routes; hosts `RaceSitesStock`), SITES-3 (launch
rules; hosts `RaceSitesEditor`). Each spec here runs at most one `RunTests` step (a spec may
run several only when each names one category and the spec sets `batchVacuityOptOut = true`
with a reason, `hlib.py:8321-8343`; none here needs it); per-site values come from `ListHandles
kind=sites` (T-07). The three lanes are tier operator with the tag `race`. All need the owner's
PC (flights). Unit tests run anywhere.

## 7. Gates and registrations

- **Architecture map:** a new file's module is the folder it is created in
  (`Source/Parsek/<Module>/<Name>.cs`); no `modules.toml` edit places it, and a file in the root
  of `Source/Parsek` reds the arch suite. The reconcile call sits in R1-04's
  `Controllers/ParsekRaceBoot.cs`; `Patches/RaceLaunchGuardPatch.cs` is in Patches;
  RaceCore / RaceWorld files are placed by the rules R1-03 and R3W-02 add with their first
  files. Re-pin module counts if the suite asks.
- **Layers and forbidden edges:** RaceCore files name only the floor (LogIO, Core); RaceWorld
  files name RaceCore, Core (`HomeSpaceCenter`) and stock types, never `Controllers`,
  `GameActions`, `Recording` or `Ghost` (none needed). `ParsekRaceBoot` (Controllers) and
  the patch (Patches) name the `RaceWorld` facade and `RaceCore`; R2-05's edit of
  `LaunchSiteExclusionZones` (Controllers) reads only `HomeSpaceCenter` (Core).
  `layer_pins.toml` must not move; if it does, a file is in the wrong module.
- **Headless:** every RaceCore file stays leak-free (`headless_pins.toml` unchanged except
  for R1-03's module entry). Live reads live only in `RaceWorld`.
- **Static lifetimes:** every `RaceSites` static tagged `process` in
  `scripts/arch/lifetimes.toml` with the reason "Kerbin's objects outlive a save; reconciled
  at every scene request"; `HomeSpaceCenter`'s static (R2-05) tagged `process` the same
  way; `RaceLaunchGuardPatch` holds no state.
- **Code facts:** statics written by another production type: `HomeSpaceCenter` is written
  through its own `Apply` / `RestoreStock` (R2-05); `RaceSites` statics through its own
  methods. Uncalled methods:
  each pure piece lands with its production caller in the same task (4.1).
- **Log tags:** `RaceSites`, `RaceLaunchGuard` added to `scripts/arch/log_tags.json`.
- **Grep audits:** the background-thread gate is untouched (no threads). R1-06's
  `race-no-writer` allowlist names `RaceSitesWorld.Move.cs` (stock space center objects)
  explicitly (R2-04).
- **Save format:** none. R2 persists nothing; `siteSlot` and `siteTableId` are R1-03's
  `RaceLink`. A new site table is a new id, never an edited row (design 15.10).
- **LoadReconcilePolicy:** no new load and no new state category; the reconcile reads the
  mark, writes nothing to the save.
- **GUI:** two screen messages, R2-08's refused launch and R2-02's refused load (question
  10.1, owner, 2026-11-15), and a third, R2-08's snap-back message, only if the stock
  toggle cannot be greyed (R2-08's fallback; design 7.3) (`design-gui-inventory.md`
  counts); no window, no tooltip. The editor's site picker leaves the alternate sites out,
  as stock does with the option off (no annotation), and the greyed difficulty option,
  when it ships, uses the stock-control annotation exception (question 10.2, owner,
  2026-11-15).
- **In-game tests and harness:** five categories, one per scene (section 6) ->
  `lane_catalog.py`; `RaceSites`, `RaceSitesFlight` and `RaceSitesTrackingStation` hosted by
  RACE-9 (T-29), RACE-10 (T-35) and RACE-11 (T-36) (every new test re-pins that host's `total=`,
  `CommittedBatchTallySourceSyncTests`), `RaceSitesStock` by SITES-2, `RaceSitesEditor` by
  SITES-3; one `RunTests` step per spec here (several need the vacuity opt-out); never-flown
  SITES-2 and SITES-3 in
  `INTERIM_PIN_IDS` (SITES-1 runs no batch); `autotest-status.md` rows; lane ids `SITES-1`,
  `SITES-2`, `SITES-3` unique across open PRs.
- **Docs per commit:** CLAUDE.md "Key source files" entry for `RaceSites` (R2-03, extended
  by R2-04 and R2-07) and the Patches list (R2-08), then `cp .claude/CLAUDE.md AGENTS.md`;
  `CHANGELOG.md` entries only for what a player of a race save sees; todo entries for
  anything the spikes leave open.

## 8. Risks

- **Terrain rebuild timing** (R2-03; settled by S5, 2026-12-22): one terrain restart of about 1.3 s
  at the scene request, inside the load. Checked by `PatchHeights` (heights read through the mod
  chain) and a visual check in SITES-1.
- **A stock cache not on the list** (R2-04): something still reads the stock location
  (a contract, a dialog, a marker). The IL caller search of 3.1 covers `SpaceCenter`'s
  members; S4b's full visit and SITES-1 cover the rest. A new finding is one more refresh call.
- **Wrong orientation** (R2-04, R2-06): the city or a copy rotated by the longitude shift.
  The runway bearing assertion catches it.
- **A copy keeps behaviour** (R2-06): a stock component outside the known list. The strip
  is an allowlist, the census assertion counts what remains, and the registry counts
  (`DestructibleBuilding`, `UpgradeableFacility`) must not change.
- **Restore incomplete** (all): a single-player save on a changed Kerbin. Noticed by
  `StockRestored`, `NoPatchesWhenStock`, `NoCopiesWhenStock` and SITES-2, and by the baseline
  drift Warn.
- **Apply fails halfway**: the sequence rolls back to stock and logs the step, and the load
  is refused (R2-02; question 10.1, owner, 2026-11-15).
- **The refused load cannot turn back in time** (R2-02): a scene request cannot stop a load
  (HighLogic.cs:690-705), so R2-02 refuses in a prefix on `Game.Start()`, before the first
  scene, which S4a's turn-back step proved (2026-12-22). Stock itself rewrites `persistent.sfs` from the
  game it just read before `Game.Start()` on the load dialog and quickload paths; that is
  stock's round trip of the file, with no Parsek code and no scene. 
- **The set-up at `Game.Start()` runs while the old Space Center is still open** (R2-02):
  stock then holds the camera's carrier outside the KSC object (`SurfaceObject`,
  `SpaceCenterCamera2`) and puts it back at the scene request, after the move. Seen on
  2026-12-23, a load from one Space Center straight to a race's: the camera stood about
  120 m low. The move puts such parts back first (`RaceSitesWorld.ReturnLooseParts`).
- **Cost** (R2-07): three building sets. Measured by S5: none worth a fallback.
- **Another mod moves the KSC** (KSCSwitcher, a Kopernicus config, Kerbal Konstructs edits): the
  fingerprint refuses (R2-02); SITES lanes run on stock installs only, and RACE-62 checks the places under Kopernicus (R7-17).
- **Development race saves made before R2-04** at slot 1 to 3 have vessels at the stock
  pad; after R2-04 they load at the moved site. Delete them; nothing is released.

## 9. Corrections and gaps

1. **Removal only at the main menu is not enough.** Design 7.1 and 15.7 remove the sites
   "on every return to the main menu". Stock also loads another save from inside a game
   (and the harness `LoadGame` does), without passing the main menu. The plan reconciles
   at every scene load request (HighLogic.cs:795) against the mark of `HighLogic.CurrentGame`,
   which covers both routes and race-to-race (case 31). Settled: R1-04's one addon
   `ParsekRaceBoot` calls `RaceSites.Reconcile` on every scene request (OV-51).
2. **The stock flatten patch never moves.** Design 7.3 says the move takes "the stock space
   center object and its flattening terrain patch", and also "Site 0's stock patch stays
   where it is ... a player at another site gets a new patch there". The plan follows the
   second: the stock decal stays; EVERY race save, whatever its home slot, adds the three
   patches of sites 1 to 3 (design "The terrain is the same in every game").
3. **The KSC area is probably a mini-biome, not a biome-map biome.** Design 7.3 expects the
   KSC biome to stay at the stock location in Kerbin's biome map and asks for an override.
   Stock sets the landed-at name from collider and trigger TAGS (Part.cs:7791, :9583) and
   the experiment biome uses that name first (ModuleScienceExperiment.cs:2303-2320); the
   survey's biome map read finds no KSC biome at the KSC's longitudes
   (`kerbin-equator-survey-2026-11-14/biomes.csv`, though its README calls biome names
   unreliable). The plan makes the override conditional (R2-10) on S2.
4. **The move list in 7.3 is incomplete.** Beyond `SpaceCenter` and the spawn points:
   the city's rotation needs a longitude correction (PQSCity.cs:735); the facility spawn
   points refresh only on a level change (PSystemSetup.cs:634); `SpaceCenter`'s cache is
   read by survey contracts, the morning warp, the distance records, random surface points
   and music, not only recovery (3.1); `CommNetHome` caches its position at network
   initialisation. All are on R2-04 / R2-11 and S4b's list. S4b adds one more: the Space Center
   camera's height.
5. **A copy taken from the live KSC would show the local player's levels and register
   duplicate stock ids.** Design 7.3 asks for fully built copies; the recipe must use the
   last `UpgradeLevel.facilityPrefab` and strip before `Awake`, because
   `DestructibleBuilding` and `UpgradeableFacility` register by id
   (DestructibleBuilding.cs:774, Upgradeables.UpgradeableFacility.cs:61) and Parsek's
   facility code scans `FindObjectsOfType<DestructibleBuilding>()` at four production sites
   (3.2; the recorder's two go through `FindDestructibleBuildingsCore`).
6. **"Alternate sites off" and a mid-race difficulty change.** The race setting maps onto
   stock `AllowOtherLaunchSites` (GameParameters.cs:223, EditorDriver.cs:1528), which a
   player can change; case 21 allows and discloses difficulty changes. The plan's guard
   enforces `RaceLink.alternateSites` whatever the difficulty says. Settled: question 10.2,
   answered (owner, 2026-11-15); the option is greyed (R2-08).
7. **The launch-site circle cache does not need resetting for the move.** Design 7.3 lists
   it among what must follow the move; the cached circles are the Making History sites,
   which do not move (LaunchSiteExclusionZones.cs:236-275). P1's reset still fixes the
   partial-read freeze, a single-player matter. Settled 2026-12-22 by the
   decompile: right. The KSC's own pad and runway are in another stock list
   (`SpaceCenterFacilityLaunchSites`), so the name filter that admits them
   (LaunchSiteExclusionZones.cs:302-303) never meets them (OV-52).
8. **The optimizer's launch-site rule reads no position** (RecordingOptimizer.cs:648),
   confirmed; design 12 lists it as a reader to check. No work.
9. **`LaunchSiteOnlyGhost` caches against `RecordingStore.StateVersion` only**
   (LaunchSiteOnlyGhost.cs:36-39). P1's "version for caches to key on" must reach it; R2-05
   does it if P1 did not. Settled: P1 does not; R2-05 adds the key and the
   `HomeSpaceCenter` `Apply` / `RestoreStock` setter with its lifetime tag (OV-53).
10. **A recording's launch-site name does not say which site.** At every home site the
    stock names are "LaunchPad" / "Runway". R3 must take the site from the standing's
    player (`siteSlot`), never from `LaunchSiteName`.
11. **The footprint latitude.** The survey sampled longitudes on eleven latitude rows; the
    table needs each site's footprint centre at the KSC's latitude (-0.074) with the whole
    KSC footprint dry. S1b must check that row, not the nearest dry sample. S4b stood the KSC on that
    row at all three provisional longitudes: dry over 3 x 3 km.
12. **Two area sets.** Single player keeps 50 m circles at the home pad and runway
    threshold (`HomeSpaceCenter`, P1); the race's launch areas are wider (100 m pad, strip
    plus 50 m). Both come from the same site row; neither replaces the other. Settled: the
    race's launch areas are `SiteTable` rows built on P1-02's shape test, and R3W-12 calls
    them; there is no `RaceLaunchAreas.cs` (OV-41).

## 10. Questions for the owner

1. **A race save whose sites cannot be set up.** When a race save at sites 1 to 3 is loaded
   and Parsek cannot rebuild its space center (Kerbin was changed by a planet mod after the
   race started, or setting up the site fails), the player's vessels at their home site
   would stand on unflattened ground at the stock location's absence, and stock may destroy
   them. Options: (a) stop the load, go back to the main menu with one message naming the
   reason, the save untouched; (b) load it anyway on stock Kerbin with one warning.
   Recommendation: (a), because (b) can destroy vessels and the save would be written.
   Answered (owner, 2026-11-15): (a), refuse to load (R2-02).
2. **Alternate launch sites turned on mid-race.** In a race created without the alternate
   sites, a player can switch stock's "allow other launch sites" difficulty option on later.
   Options: (a) the race setting wins: launches from the alternate sites stay refused, and
   the option shows greyed; (b) allow it and only disclose it next to the player's name, like
   other difficulty changes. Recommendation: (a), because the setting decides how far every
   player has to travel, which is the point of the creator's choice.
   Answered (owner, 2026-11-15): (a). The race setting wins and the stock option is greyed
   (R2-08).
