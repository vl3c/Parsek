# The rival world (rival store and rival ghost lane) - implementation plan

Status line: IN PROGRESS (2026-11-14; reviewed 2026-12-22 against the merged main: see section 9
items 14 to 20 and R3W-33). R3W-33 replaced the build and the cell of
R3W-17. By 2026-12-23 every task is merged but R3W-32 (in review, #3548), R3W-11, R3W-12, R3W-22 to
R3W-26, R3W-29 and R3W-30. Anchors without a note are from 2026-11-14; find a site by the name beside it. Design sections covered: 6.4, 7.6 (rival store
side), 7.7, 15.5, 15.6, 15.7 (rival store row), 15.13 (scene load and per frame), addition
A5. Phase R3, the "see your rivals" half (import of the payload into memory, display,
isolation gates).

## 1. Goal and scope

Built here:

- `RivalFlight`, the immutable rival recording type that implements `IPlaybackTrajectory`,
  and the loader that fills it from the local rival cache. The loader and `RivalFlight`
  itself (whose interface members are typed with `Recording`-module value types) are the
  only places in `RaceWorld` that name a `Recording` module type. The loader reads metadata
  at store build and the trajectory file only when a ghost first needs it.
- The rival store, rebuilt whole at every scene load from the applied standings in the
  cache (one `RivalStandingVerdict` per rival), keyed by (player id, recording id). There is
  no rival catalog type: the rival engine gets the empty `RecordingPlaybackCatalog.None`
  (OV-47).
- The rival ghost lane in the flight scene (flight view and map view) and in the Tracking
  Station: a second `GhostPlaybackEngine` in flight, `RecordingPlaybackCatalog.None`,
  `RivalPlaybackPolicy` (no spawn, no resource delta, no chain, no CommNet: only the
  player's own ghosts relay or act as control points, owner, 2026-11-15),
  `RivalMapPresence` on the P3 primitive (P3-04, P3-05); a rival ghost can be targeted like
  an own ghost (owner, 2026-11-15).
- Leftovers as entries of the rival engine held at their last moment, inside the window the
  owner's standing declares; the launch-area filter on leftovers and flags.
- Rival flags as plaque replicas with a click target that opens the stock plaque dialog
  (spike S7).
- Show or hide per rival (the reader side; the setter is R4-10's).
- The scene calls on R1-08's `RaceRuntime` facade (scene ready, tick, scene exit).
- Addition A5, rival side: the rival lane's style source (on R5-03's
  `PlaybackTrajectoryStyle`) and one ghost-count budget object shared by the two engines, own
  ghosts first, leftovers last.
- Optional watching of a live rival ghost (on P3b), last in the order and deferred with P3b.
- The isolation gates of 6.4 that belong to the lane: the rival-store grep gate and the
  loader entries of R1-06's loader cell, the headless byte-identity test, the in-game
  "changes nothing" categories. The whole-save harness lane is T-27's RACE-4, which this
  slice's acceptance names (OV-05).

Explicitly not built here:

- The standing codec, the copy step, the rival cache layout, the witness log, the chain
  check and the choice of each rival's applied standing (R3E-01, R3E-04, R3E-18, R3E-19).
- The export side (R3E tasks). The board and the Space Race window (R4). The A5 style type
  and the sites that draw it (R5-03, R5-04, R5-05), the look colors themselves and ghost
  kerbal looks (R5-07 onward). The "uses parts you do not have" and "not checked here" notes
  (R4 / R6); this slice only records the facts they read.
- The whole-save harness lane (T-27 RACE-4) and the host lanes of this slice's in-game
  categories (T-35 RACE-10, T-36 RACE-11).
- Anything in the Space Center scene (7.7: rivals show there as scenery only; no rival
  ghosts there in the first build, rival buildings show, owner, 2026-11-15).
- Any change to the own lane's behavior. Every task is inert in a single-player save.

## 2. Starts after

Prerefactors (15.11), all landed and green with no behavior change:

- **P2c**: P2c-01 (`LoopSyncParentIdx` off `IPlaybackTrajectory`), needed by R3W-02 (an
  immutable `RivalFlight`); P2c-03 (per-engine diagnostics sink), needed by R3W-06 and by
  R3W-01's order; P2c-04 (`GhostSpawnFrameBudget`, a spawn budget an engine can share),
  needed by R3W-09 and R3W-14.
- **P2a**: P2a-05 (creates `IPlaybackCatalog` and `RecordingPlaybackCatalog`, module
  `Recording`, with the members it calls; P2a-01 is a specification, not a pull request),
  P2a-02 (the engine's catalog argument), P2a-06, P2a-07 (the other catalog sites).
  Needed by R3W-09, which adds `RecordingPlaybackCatalog.None` with its first caller.
- **P2b**: P2b-10 (per-lane state handed to `ParsekFlightGhostPositioner` and the
  late-update helpers, window closed). Needed by R3W-09.
- **P6**: P6-05 (trajectory decode into a plain value plus a production load-from-path).
  Needed by R3W-04. P6 is built in parallel with the other prerefactors and merged when
  green. Until it lands, R3W-04 can use the design's fallback (a private `Recording` inside
  the loader, filled through `TrajectorySidecarBinary.Read`), but only the P6 form keeps
  `RecordingStore.SuppressLogging` out of the read (`TrajectorySidecarBinary.cs:349`).
- **P3**: P3-04 (the ghost-map-vessel primitive in `GhostMapVessels`) and P3-05 (the neutral
  "whose ghost is this" query). Needed by R3W-17 to R3W-20 and R3W-33.
- **P3b**: P3b-04 (lane-qualified watch query). Needed only by R3W-26. P3b is deferred out of
  R0b until watching a rival flight is scheduled, so R3W-26 is deferred with it.
- **P12**: P12-01 (the list form of `[forbidden]`). Needed by R3W-02, which registers the
  `RaceWorld` module and writes its edges in that form. (P12-02 is dropped: the folder is the
  module since pull request #2611.)

Other slices:

- **R1**: R1-03 (the `RaceCore` registration; R1-01 is dropped, and this slice registers `RaceWorld`
  itself in R3W-02); R1-04 (the race gate); R1-06 (the race grep gates, its shared scanner and the
  "`Recording` types only in the loader" arch cell with its allowlist file
  `scripts/race-loader-files-allowlist.txt`); R1-08 (`RaceSession` with the one static,
  `RaceRuntime`, the `RaceLocal` codec for `Race/local.cfg` including the `SHOW` key); R1-10 (a way
  to create a race save on the dev install: the P10 core and `RaceSetup action=create`).
- **R3E**: R3E-01 (`StandingCodec` read side: `RECORDINGS`, `TREES`); R3E-02 (the tree
  payload exported in the production `RecordingTree` node shape, one key list agreed with
  R3W-03); R3E-04 (the rival cache layout, the standing format, the value type
  `RivalStandingVerdict` and `IRacePayload`, whose rival read half is this slice's);
  R3E-14 (`LEFTOVERS` with `vtype`, and `FLAGS`); R3E-18 (the live import, needed by R3W-22
  only). This slice reads only what R3E has copied and accepted ("a complete rival standing
  and its payload are in the local cache").
- **R2**: R2-01's `SiteRow.LaunchAreas`, read through P1-02's
  `LaunchAreaGeometry.Contains`. Needed by R3W-12 and R3W-23 only; earlier tasks run
  without the filter.
- **R5**: R5-03 (`PlaybackTrajectoryStyle`, `IPlaybackStyleSource`, the engine argument;
  lands before R3W-15); R5-04 (`ComposeGhostVesselName` and the map vessel color helper,
  used by R3W-18); R5-07 (`RaceLookTable`: the color of each look and
  `IsKerbalEvaPartName`). R3W-15 ships a neutral placeholder color until R5-07.
- **Test and harness**: T-01 (`SaveWriterDriver`) and T-16 (`RaceFolderBuilder`), used by
  R3W-05 and R3W-29; T-27 (RACE-4, the whole-save lane); T-35 and T-36 (host lanes RACE-10 FLIGHT
  and RACE-11 TRACKSTATION for this slice's categories).

Spikes:

- **S10** (relative stretches from their body-fixed copy) before R3W-04 is merged. Its count
  decides whether the "fewer than two samples: not drawn" rule is rare or common.
- **S7** (plaque replica, stock plaque dialog with supplied text, click range) before
  R3W-24 and R3W-25.
- **S11** (ghost cost per frame at race scale) before R3W-14; it sets that budget's cap.
- S8 does not gate this slice: the lane opens files in the local cache only, never in the
  shared folder.

## 3. What the code looks like today

### 3.1 The playback interface and the engine

- `IPlaybackTrajectory` is declared at `Source/Parsek/Core/IPlaybackTrajectory.cs:22`. It carries
  `Points`, `OrbitSegments`, `TrackSections` (:25-28), `StartUT` / `EndUT` (:34-35, an outer
  envelope that may be wider than the payload, comment :29-33), `PartEvents` and
  `FlagEvents` (:39-40), `GhostVisualSnapshot` and `VesselSnapshot` (:43-44), the loop
  fields (:59-64), `TerminalStateValue`, `SurfacePos`, `TerrainHeightAtEnd`,
  `PlaybackEnabled`, `IsDebris`, `ParentAnchorRecordingId` (:79), the setter
  `int LoopSyncParentIdx { get; set; }` (:82, removed by P2c) and the terminal orbit fields
  (:85-94).
- `GhostPlaybackEngine` is an instance class (`GhostPlaybackEngine.cs:33`) with ghost state
  keyed by slot index (`ghostStates`, :41), constructed from an `IGhostPositioner` (:362).
  `UpdatePlayback(IReadOnlyList<IPlaybackTrajectory>, TrajectoryPlaybackFlags[],
  FrameContext)` is at :379 and writes the global `DiagnosticsState.playbackBudget`
  (:388-398; P2c gives it a sink).
- Lifecycle events: `OnGhostSpawnPending`, `OnGhostCreated`, `OnGhostDestroyed`,
  `OnPlaybackCompleted`, `OnLoopRestarted`, `OnOverlapExpired` (:267-273), `OnSeamMarker`
  (:281), `OnAllGhostsDestroying` (:283). Policy hooks: `Func<int,bool> IsGhostHeld` (:290),
  `Func<int,int> ResolveChainNextIndex` (:303, null means no chain),
  `IsWatchedGhostStateResolver` (:331).
- `UpdatePlaybackEntry` (:449): a set `skipGhost` goes to `HandleSkippedPlaybackEntry`
  (:468); the entry's `Points` and `HasRenderableGhostData` are read at :472-476, BEFORE the
  activation check at :542. So an entry that has not loaded its payload must be skipped by
  the host, not left to the engine's own before-activation path.
- `HandleSkippedPlaybackEntry` (:751) counts the skip, destroys a live ghost, and fires the
  hidden past-end completion only when `ShouldFireHiddenPastEndCompletion` is true
  (`GhostPlaybackLogic.SpawnDecision.cs:30`), which requires `PlaybackEnabled == false`
  (:39). A rival flight that always reports `PlaybackEnabled = true` never reaches it.
- Skip reasons: `enum GhostPlaybackSkipReason : byte` at `GhostPlaybackEvents.cs:5`, members
  0 to 16 (:7-36); `ToLogToken` at :60; per-reason counters in `CountFrameSkip`
  (`GhostPlaybackEngine.Diagnostics.cs:173`).
- `struct TrajectoryPlaybackFlags` (`GhostPlaybackEvents.cs:141`): `skipGhost`, `skipReason`,
  `isMidChain`, `chainEndUT`, `needsSpawn`, `isActiveChainMember`,
  `isChainLooping`, `segmentLabel`, `recordingId`, `vesselPersistentId`, the session flags,
  `anchorReFlyUnstable`, `isChainSeamSuccessor`. `externalGhostCount` (:227-228) is written
  and never read; `GhostPlaybackState.simplified` (`GhostPlaybackState.cs:134`) is never set.
  There is no ghost-count cap anywhere.
- In range: `GhostPlaybackEngine.InRangeRender.cs:325` calls
  `GhostPlaybackLogic.ApplyFlagEvents` for every in-range ghost; :345 applies zone rendering;
  :366 reserves a spawn slot; :415-456 dispatch positioning (orbit tail, interpolate,
  point, surface, orbit).
- Orbit tail: `TryFindOrbitTailPlaybackSegment`
  (`GhostPlaybackEngine.SectionPositioning.cs:637`) plays an orbit segment that starts after
  the last point (:653-671). Past the end: `HandlePastEndGhost`
  (`GhostPlaybackEngine.Completion.cs:107`) positions at the endpoint and queues completion
  (:173); `ResolveRecordingEndpointPlaybackUT` (:513) holds the last sampled pose when the
  explicit end extends past it (:515-517). These two facts make the leftover hold a matter
  of data, not of a new engine mode.
- The one store read in the engine: `TryFindPlaybackRecordingTree`
  (`GhostPlaybackEngine.SectionPositioning.cs:354`, reads `PendingTreeSlot` at :364 and
  `RecordingStore.CommittedTrees` at :371), reached only from
  `ShouldUseLoopAnchoredDebrisChain` (:268), which returns early when
  `ParentAnchorRecordingId` is empty (:272-276).
- Spawn throttle: `TryReserveSpawnSlot` (`GhostPlaybackEngine.SpawnDestroy.cs:436`) against
  `MaxSpawnsPerFrame = 2` (`ParsekConfig.cs:179`), per instance until P2c.
- Ghost build fallback color: `GhostPlaybackEngine.GhostVisuals.cs:84`, sphere at :165.

### 3.2 Flag replay: the side channel

- `GhostPlaybackLogic.ApplyFlagEvents` (`GhostPlaybackLogic.PartEvents.cs:1217`) first calls
  `ApplyFlagPickUps`, returns when `FlagEvents` is empty, else walks a cursor to
  `TrySpawnFlagVessel` (:1498), which calls `GhostVisualBuilder.SpawnFlagVessel` (:1525). That
  builds a real ProtoVessel in `flightState` (`GhostVisualBuilder.cs:1803`), which is saved.
- `ApplyFlagPickUps` (`GhostPlaybackLogic.PartEvents.cs:1371`) reads segment events through
  `(rec as Recording)?.SegmentEvents` (:1373; also :1320) and writes
  `RemovedReplayFlags.RecordRemoval` plus a live removal. A trajectory that is not a `Recording`
  reaches neither.
- Test seams: `SetSpawnFlagOverrideForTesting` (`GhostPlaybackLogic.cs:28`, used at :105) and
  `SetRemoveStandingFlagOverrideForTesting` (`GhostPlaybackLogic.PartEvents.cs:1359`).
- `FlagEvent` (`FlagEvent.cs`) holds ut, site name, placed by, plaque text, `flagURL` (a
  GameDatabase path of the writer's install), lat, lon, alt, rotation, body name.
- Flags are stored only inside the trajectory file: `TrajectorySidecarBinary.Read`
  (`TrajectorySidecarBinary.cs:290`) fills `FlagEvents` at :316 and segment events at :317.

### 3.3 The own lane being mirrored

Policy, `ParsekPlaybackPolicy.cs`:

- The constructor (:103) subscribes to eight engine events.
- `engine.IsGhostHeld = idx => heldGhosts.ContainsKey(idx) || CurrentWatchedRecordingIndex()
  == idx` (:119); `engine.ResolveChainNextIndex = ResolveChainNextSlotIndex` (:127).
- `HandlePlaybackCompleted` (:771) does mid-chain holds and watch auto-follow, retires at the
  KSC (`VesselSpawner.TryRetireEndedFlightAtKsc`, :841), queues spawns
  (`pendingSpawnRecordingIds`, :859), holds ghosts (`heldGhosts`, :879 / :934), spawns
  (`host.SpawnVesselOrChainTipFromPolicy`, :906), activates
  (`DeferredActivateVesselFromPolicy`, :916), counts failures
  (`DiagnosticsState.health.spawnFailures++`, :933), and finally destroys the ghost (:1038).
- Also `RunSpawnDeathChecks` (:165), `FlushDeferredSpawns` (:447), `RetryHeldGhostSpawns`
  (:1047), `HandleGhostCreated` (:1504), `Dispose` (:1964).

Host, `ParsekFlightPlaybackHost.cs` (`class` at :14):

- `ComputePlaybackFlags` (:1532) reads the committed list, ghost CommNet inputs and the
  session suppression state.
- `UpdateTimelinePlaybackViaEngine` (:1870) runs chain positioning, claimed-vessel holds,
  `policy.RunSpawnDeathChecks`, `FlushDeferredSpawns`, `ComputePlaybackFlags`, builds the
  `FrameContext` (:1913-1928: `protectedIndex` from the watch index, `externalGhostCount`,
  `activeReFlyMarker`), drives mission loop units and Reaim substitution, calls
  `host.engine.UpdatePlayback` (:1958), `RetryHeldGhostSpawns` (:1996), the spawn-blocked
  chain tips, `host.mapViewScene.DriveMapPresence` (:2006), `DriveGhostCommNet` (:2012; it
  constructs `new GhostCommNetManager("FLIGHT", ...)` at :2058), the MapRender shadow
  driver, and the watch validation.
- `ApplyGhostPosEntries(phase)` (:69) re-applies `host.ghostPosEntries`;
  `ClampGhostsToTerrain` (:611).

Composition, `ParsekFlight.cs`:

- The positioner is built lazily from the scene object (:950).
- `Start` (:1152): the S9 inert gate (:1157), event subscriptions, `Camera.onPreCull +=
  OnCameraPreCull` (:1198), the watch controller (:1207), `engine = new
  GhostPlaybackEngine(Positioner)` (:1210), engine delegates (:1213-1218), `policy = new
  ParsekPlaybackPolicy(engine, this)` (:1219), the map presence driver (:1222), the
  committed-list index events (:1227-1229).
- `Update` (:1257): returns while a scene change is in progress (:1268); clears
  `ghostPosEntries` (:1288-1289); calls `PlaybackHost.UpdateTimelinePlaybackViaEngine()` in
  TWO places, the pending-split branch (:1324) and the normal path (:1339).
- `LateUpdate` (:1350): `ApplyGhostPosEntries(LateUpdate)` (:1357),
  `ClampGhostsToTerrain` (:1359), `watchMode.UpdateWatchCamera` (:1364).
- `OnCameraPreCull` (:1367): re-apply and clamp (:1399-1401).
- `OnGUI` (:1417): map markers (:1435), watch overlay, `SpawnHost.DrawGhostLabels` (:1444),
  which draws labels for chain ghosts only (`ParsekFlightSpawnHost.cs:688`).
- `OnDestroy` (`ParsekFlight.cs:1489`): CommNet shutdown (:1532),
  `GhostMapPresence.RemoveAllGhostVessels( "scene-cleanup", sceneTeardown: true)` (:1577),
  `policy?.Dispose(); engine?.Dispose();` (:1587-1588), positioner cache clear (:1591).

Tracking Station, `ParsekTrackingStation.cs`: no engine. `Start` (:250) runs the inert gate
(:254) and `GhostMapPresence.CreateGhostVesselsFromCommittedRecordings()` (:262); `Update`
(:286) ticks every `LifecycleCheckIntervalSec = 0.25f` (:40) into
`UpdateTrackingStationGhostLifecycle` (:360) and `DriveGhostCommNet` (:361, method :385);
`OnGUI` (:658); `OnDestroy` (:1285) removes all ghost map vessels (:1301).

### 3.4 Map presence and the guard set

- `GhostMapPresence.ghostMapVesselPids` (`GhostMapPresence.cs:196`) and
  `IsGhostMapVessel(pid)` (:733); test hook `RegisterGhostMapVesselPidForTesting` (:739).
- `BuildAndLoadGhostProtoVesselCore`
  (`GhostMapPresence.ProtoVesselLifecycle.cs:1748`) registers the pid (:1770) before
  `pv.Load`, then hardens physics. `BuildGhostProtoVesselNode` (:1903) builds a one-part
  (`sensorBarometer`), `Ghost: `-named, ORBITING node; the vessel type comes from
  `traj.VesselSnapshot` through `ResolveVesselType` (:2038; `Ship` when null). There is no
  landed variant, and there must be none (R3W-33). `StripFromSave` (:1293, called from
  `ParsekScenario.Save.cs:37`) drops every guarded pid from the saved flight state.
- Index-keyed own presence: `CreateGhostVesselForRecording(int recordingIndex, ...)`
  (`GhostMapPresence.ProtoVesselLifecycle.cs:544`), `TrackRecordingGhostVessel` (:1313). P3 extracts
  the build / register / remove / strip primitive from this.
- Patches that read the guard set: `GhostVesselLoadPatch.cs` refuses orbit casts
  (:197-208), routes icon clicks by own index (:256-266), refuses `GoOffRails` (:414-424),
  and on `SetActiveVessel` posts "will materialize when its timeline reaches the spawn
  point" for an unknown index (:519-533). `GhostTrackingStationPatch.cs:1008-1020` selects by
  own index or id. `FlightStateGhostBudgetPatch.cs` raises the vessel budget by the guarded
  count. P3's neutral query replaces the three own-timeline assumptions.
- Map icon color: fixed grey (`MapMarkerRenderer.cs:106` `StockVesselIconColor`, drawn at
  :350). Trajectory polyline color: fixed grey
  (`Display/GhostTrajectoryPolylineRenderer.LegDraw.cs:420`).

### 3.5 Recording files the loader reads

- Tree file: `RecordingTree.Load(ConfigNode)` (`RecordingTree.cs:217`). Per recording it
  carries what a header needs (`RecordingTreeRecordCodec.cs`): `vesselName` (:16),
  `explicitEndUT` (:28), `terminalState` (:31), `endpointBodyName` (:35), the terminal orbit
  (:45-52, `tOrbBody` at :52), `TERMINAL_POSITION` (:58-59), `terrainHeightAtEnd` (:64),
  `SURFACE_POS` (:67-70), `loopPlayback` (:123), `isDebris` (:387). No vessel type.
- Trajectory file: `TrajectorySidecarBinary.Read(string path, Recording rec,
  TrajectorySidecarProbe probe)` (:290). A section-authoritative file rebuilds the flat
  lists with `TrajectoryTextSidecarCodec.RebuildPointsFromTrackSections`
  (`TrajectoryTextSidecarCodec.cs:417`, called at `TrajectorySidecarBinary.cs:346`).
- `TrackSection` (`TrackSection.cs:50`): `referenceFrame` (enum at :34: Absolute,
  Relative, OrbitalCheckpoint), `anchorVesselId`, `anchorRecordingId`, `frames`,
  `bodyFixedFrames` (:59), `isBoundarySeam` (:72).
- Missing part prefabs: the ghost build skips them (`GhostVisualBuilder.cs:200-203`) and
  warns once per part (`GhostVisualBuilder.Parsing.cs:121`, "ResolveAvailablePart failed").
  The build node is `GhostVisualSnapshot ?? VesselSnapshot` (`GhostVisualBuilder.cs:460`).
- Test-only loaders today: `RecordingSidecarStore.LoadRecordingFilesFromPathsForTesting`
  (`RecordingSidecarStore.cs:190`), `LoadTrajectorySidecarForTesting` (:2092). P6 gives
  the production entry.

### 3.6 Gates the slice touches

- Module placement: the folder is the module (pull request #2611); `scripts/arch/modules.toml`
  has one `[[module]] name / folder` rule per module and no name rules, and a `.cs` file in
  the root of `Source/Parsek` reds the arch suite. `Core` is the folder `Core/` (8 files, pinned
  by `test_archview.py` `test_phase_two_catch_all_count` and `test_kernel_files_resolve_to_core`).
  Layers at :162-170; `[forbidden]` at :213-217;
  `[headless.modules]` at :182.
- Grep gates: `Source/Parsek.Tests/GrepAuditTests.cs:47-212`, each a
  `scripts/grep-audit-*.ps1` with allowlist and managed fallback.
- In-game test tallies: `CommittedBatchTallySourceSyncTests` and the lane catalog (a new
  in-game category needs `python harness/tools/lane_catalog.py`).
- Static lifetimes: `scripts/arch/lifetimes.toml`; statics written by another type,
  uncalled methods and headless leaks: `scripts/arch/facts_pins.toml`,
  `scripts/arch/headless_pins.toml`.

## 4. Tasks

Milestone MS-1d ("two games, one folder, one flight, one board"; README "Milestones") holds
R3W-09, the step where one hand-made rival folder plays as a ghost in flight. Tasks
R3W-01 to R3W-09 are its path; R3W-01 (after P2c-03), R3W-02 and R3W-06 start as soon as
their prerefactor and R1 dependencies have landed; R3W-08 follows R3W-05 and R3W-06.

Uncalled-method ratchet (`uncalledInAssembly`, ruling A5): the live set starts from every
non-production method (`docs/dev/arch/README.md:292-295`), so a member is live when an in-game
test in `Source/Parsek/InGameTests/` or a TestCommands seam verb calls it; an xUnit test does
not count (it is in the other DLL). Every task here is its own pull request. R3W-01 adds no
method (an enum member and cases in existing switches). R3W-02 to R3W-08, whose production
caller is R3W-09, each ship an in-game cell of `RaceRivalLane` (FLIGHT) that calls every member
the task adds and asserts on the result; T-20's `ListHandles kind=rivals` cannot serve, as it
depends on R3W-09. Their input is a scratch rival cache written by the in-game helper
`RivalScratchCache` (`InGameTests/`): whichever of R3W-03 and R3W-04 lands first creates
it (neither depends on the other). R3W-03's part writes the current save's first committed
recording's tree through the production tree writer (the standing is built in memory),
R3W-04's part adds a copy of its `.prec` and `_ghost.craft`, and R3W-05 writes the standing
through R3E-04's `StandingCodec.Write` into a one-rival cache folder in the save's scratch
directory; the folder is deleted after the cell. R3W-02's cell reads the recording directly. A
cell skips, naming the context, when the save has no committed recording. `RivalCacheBuilder`
(created by R3W-05) lives in the test project, so it serves the xUnit tests only. None of these
members is a pure wiring hook, so none moves to R3W-09. R3W-17 and R3W-23 also ship their own
cells and stay their own pull requests; the one member that waits for a later task is
`ApplyOrbitStyle` (R5-04's specification), added by R3W-18's pull request.

### R3W-01 Neutral skip reason for host-filtered entries

- **Change:** `GhostPlaybackEvents.cs`: add `HostFiltered` to `GhostPlaybackSkipReason` at
  the next free value when this task lands (expected today: 20, after `ChainBridgeHeld` 17,
  `MissionLoopUnitInactive` 18 and `HistoricalNotReplayed` 19; README rules 5 and 10: the
  branch renumbers if main takes it first) (additive, runtime-only enum, never persisted),
  its `ToLogToken` token `host-filtered`,
  and a counter case in `CountFrameSkip` (`GhostPlaybackEngine.Diagnostics.cs:171`). The
  flags carry no cause (main removed `skipReasonDetail`): the lane logs its own cause (`window`,
  `hidden`, `pending`, `not-drawn`, `unplayable`) when it changes. The own host never sets the
  reason.
- **Proof:** xUnit `GhostPlaybackSkipReasonTests.HostFiltered_*`: token, counter, and that
  `HandleSkippedPlaybackEntry` with a fake trajectory (`PlaybackEnabled = true`, past end)
  destroys a live ghost and fires no completion.
- **Registers:** none beyond the test (the enum is not saved; no save format change).
- **Size:** S. **Depends on:** none; lands after P2c-03 (it edits files P2c-03's source gate
  reads, so it is written against that gate). **PC:** no. Its own pull request (no new
  method, so nothing for the ratchet to count).
- **Risk:** low; one additive enum member read by switch statements that have defaults.
- **As built (2026-12-22, #3412, merged):** `HostFiltered = 20`, token `host-filtered`, counter
  `frameSkipHostFiltered`. The per-frame reset of the counters is in `GhostPlaybackEngine.cs`, so
  that file changed too. The frame summary prints ` hostFiltered=N` only when the count is above 0,
  so single-player logs do not change. `skipReasonDetail` no longer exists: R3W-07 returns the cause
  and the lane logs it. Left for R3W-09: the engine's frame summary is rate limited under one static
  key (`Engine` / `frame-summary`), so two engines in one scene would share it and one would
  silence the other. The flight ghost census (main, #3461) is settled: an engine writes its
  `[GhostCensus]` lines only when its diagnostics sink answers `WritesGhostCensus`, and R3W-09's
  sink answers no.

### R3W-02 `RivalFlight` value type

- **Change:** new `Source/Parsek/RaceWorld/RivalFlight.cs` (module RaceWorld). `internal sealed
  class RivalFlight : IPlaybackTrajectory` with two parts: a `RivalFlightHeader` (player id,
  recording id, tree id, start and end UT, vessel name, terminal state, endpoint body, terminal
  orbit, terminal and surface position, terrain height, `IsDebris`, leftover window, a `Playable`
  verdict with reason) set at construction, and a payload slot (points, orbit segments, sections,
  part events, ghost snapshot, not-drawn windows) filled once by the loader through an internal
  `AttachPayload` and never changed after. Fixed answers: `FlagEvents` an empty shared read-only
  list; `LoopPlayback` false, loop interval 0, `LoopAnchorVesselId` 0, loop start and end 0;
  `ParentAnchorRecordingId` null; `VesselSnapshot` null; `PlaybackEnabled` true;
  `RecordedVesselGuid` null. `QuietDestroyedEnd` (on the interface since main's staged-parachute
  work) is a header field, read from the tree file's `quietEnd` key: without it a rival's quietly
  landed stage explodes. Before the payload is attached every list getter returns an empty list,
  never null and never a file read. Not a `Recording` subclass. Its `IPlaybackTrajectory` members
  are typed with `Recording`-module value types (`PartEvent`, `FlagEvent`, `SurfacePosition`,
  `LoopTimeUnit`), so this task adds `RaceWorld/RivalFlight.cs` to
  `scripts/race-loader-files-allowlist.txt` with that reason (R1-06's "`Recording` types only in
  the loader" cell reads the list). This task (wave 1) usually lands before R1-06 (wave 3), so it
  creates the file with this one line if it does not exist yet: a data file that no cell reads
  breaks no rule, and R1-06 adds the reader.
- **Proof:** xUnit `RivalFlightTests`: each fixed answer, empty lists before attach, attach
  twice refused (logged), `StartUT` / `EndUT` an outer envelope of the payload, and a
  reflection check that `RivalFlight` does not derive from `Recording`. A source gate lists every
  `as Recording` read of an `IPlaybackTrajectory` in the playback code (found 2026-12-22:
  `CoastBridgePlayback`, `GhostHeldPart`, `GhostPlaybackLogic.PartEvents`,
  `GhostPlaybackLogic.NozzleGlow`, `GroundPartPlacement`, `GhostMapPresence.*`,
  `GhostIconPlacementPass`), each marked "own only", "covered by the loader" (R3W-04) or
  "accepted loss for a rival"; a new one reds until it is marked.
- **Registers:** the `RaceWorld` module, in this commit because `RaceWorld/RivalFlight.cs` is its
  first file (R1-01 is dropped; each race module registers with its first file): in
  `scripts/arch/modules.toml` the `[[module]] name = "RaceWorld" folder = "RaceWorld"` rule
  before the Core rule, `RaceWorld` in `[layers.modules]` features and in
  `[size].runtimeCoupled`, and the `[forbidden]` edges whose two ends exist now, in P12-01's
  list form (21: RaceWorld added to the 13 lower modules' lists, RaceWorld -> GameActions, Crew,
  Rewind, Missions, Logistics, SwitchIntent, Reaim, Timeline; 22 with RaceCore -> RaceWorld if
  R1-03 landed first); its `scripts/arch/atlas.toml` summary and its row in the module table of
  `docs/dev/arch/README.md`.
- **Live:** in-game cell `RaceRivalLane.RivalFlightFromOwnRecording` (ratchet, section 4
  intro): builds a `RivalFlight` through the constructor and `AttachPayload` from the
  current save's first committed recording (fields and lists copied in the cell), asserts
  the fixed answers and that a second attach is refused.
- **Size:** S. **Depends on:** P2c-01, P12-01. **PC:** yes (one run of the cell). Its own
  pull request. The category `RaceRivalLane` already exists: R3W-17 created it (one FLIGHT cell,
  lane catalog and inventory regenerated there), so this cell only adds a declaration.
- **Risk:** low; a value type with no callers yet beyond its tests and R3W-03.
- **As built (merged, #3406; the tasks below follow it):**
  - `RivalFlight.RecordingId` is the pair `<recording id>/<player id>`, unique over players and what
    the engine keys on; the bare id is `Header.RecordingId`, which every file name, standing row
    and cache path uses.
  - `QuietDestroyedEnd` is true when the header flag is set AND the terminal state is `Destroyed`.
  - `AttachPayload(payload, bodies, out reason)` refuses `already-attached`, `no-payload`,
    `unplayable` and `relative-section`: a payload that still holds a `Relative` section never gets
    in, so R3W-04 flattens first and attaches after.
  - Coast bridges are laid at the attach (`RaceWorld/RivalCoastHoles.cs`), from the bodies handed in.
  - `IsNotDrawnAt(ut)` answers for the not-drawn windows; both ends of a window are drawn.
  - The source gate is `TrajectoryRecordingCastGateTests`. Accepted losses for a rival: a held part,
    the glow a nozzle carries over, a placed ground part before its first sample.
  - `scripts/race-loader-files-allowlist.txt` exists with this file's line. The in-game cell passed
    on 2026-12-22 (`RaceRivalLane`, 2 of 2). The recording it used had no orbit segments, so a coast
    bridge on a rival's flight has a cell of its own, `RaceRivalLane.RivalCoastIsBridged` (T-47).

### R3W-03 Header loader from the tree file

- **Change:** new `Source/Parsek/RaceWorld/RivalFlightLoader.cs`, the first of the two loader files
  allowed to name `Recording` module types. `TryReadHeaders(treeNode, Standing, treeRow, out
  List<RivalFlightHeader>, out reason)`, where `treeRow` is a `Standing.Trees` row (`TREE { id hash
  proof }`): calls `RecordingTree.Load` on the rival's tree file, copies the header fields of each
  recording that has a `Standing.Recordings` row (`REC` in the standing, R3E-01) with that `treeId`,
  and drops the `Recording` objects before returning. The tree file is the one
  R3E-02 exports: a filtered tree in the production `RecordingTree` node shape, written by the
  production writer with the terminal and endpoint keys included, so this production reader loads
  it (OV-35). The key list is one list, agreed with R3E-02 in R3E-02's pull request; the header
  fields above are this task's side of it. The vessel name shown is the one in the standing's
  `NAMES` block when it has one (the tree node holds the recorded name, so a renamed vessel would
  show its old one). Classifies `Playable`, per recording: body unknown to this install (a
  body-name lookup port, live in game, a fake in tests), format newer than this build (through
  `SaveFormat.Classify` on the row's `recordingFormatVersion` and `recordingSchemaGeneration`; one
  save can hold both layouts), or a tree that fails to load. `RecordingTree.Load` drops a whole
  tree whose ROOT recording it cannot read, so the rows are judged first and the unreadable
  recordings are cut from the node before the load, with a readable one put in as root when the
  root itself is cut: only the flights this build cannot read are missing (design edge case 14). A
  header field that is not a finite number gives `unplayable:bad-number`.
  Two header fields the payload loader and the engine need, from the tree file (R3W-04 as built):
  - `ParentAnchored`: true when the recording has a `ParentAnchorRecordingId` (a decoupled piece).
    R3W-04 then plays its copy as recorded and hides it exactly where an own piece is hidden; left
    false, such a piece is drawn in places where it was never recorded.
  - `EndIsLinkedOldTip` (new): true for the old end of a flight that goes on in another recording
    (`LinkedOldTip.Is(rec, recordings)`, which needs the whole tree, so it is answered here while the
    `Recording` objects exist). For an own ghost the host sets
    `TrajectoryPlaybackFlags.endIsLinkedOldTip` from it and the engine plays no explosion there;
    without it a rival's craft explodes where it only went on. R3W-09 passes it into the flags.
  Every orbit read here (the terminal orbit) is asked of `StockOrbitLimits` (module Trajectory, R3W-04):
  stock's own orbit code loops without end on some values.
  One Verbose line per tree and one summary line per rival.
- **Proof:** xUnit `RivalFlightLoaderHeaderTests` over trees built with `RecordingBuilder`:
  fields copied (a decoupled piece reads `ParentAnchored`, a flight continued elsewhere
  `EndIsLinkedOldTip`, an ordinary one neither), a `NAMES` entry wins over the recorded name, a tree
  whose root is of a newer format loads the rest, a missing body gives `unplayable:missing-body`, a
  newer generation gives `unplayable:newer-format`, and a file-open counting port records zero `.prec`
  and zero `.craft` opens.
- **Registers:** `RaceWorld/RivalFlightLoader.cs` in `scripts/race-loader-files-allowlist.txt`,
  the file R1-06's loader arch cell reads. R1-06 lands first, so the entry lands in this
  change or that cell reds; R3W-27 owns the rival loader entries and checks them.
- **Live:** in-game cell `RaceRivalLane.RivalHeadersFromScratchTree`: `TryReadHeaders` over the
  scratch cache's tree file and standing; the header fields equal the own recording's.
- **Size:** S. **Depends on:** R3W-02, R3E-01 (standing rows). **PC:** yes (one run of the
  cell). Its own pull request; it logs the first `RivalStore` line, so it adds the plain tag
  `RivalStore` to R1-06's `RaceLogTags` (`GrepAuditTests.Race.cs`) and refreshes
  `scripts/arch/log_tags.json` (`logtags.py --write`).
- **Risk:** low; reads an existing format through its existing reader.

### R3W-04 Payload loader and the flattening of relative stretches

- **Change:** `Source/Parsek/RaceWorld/RivalFlightLoader.Payload.cs` (second loader file).
  `TryLoadPayload(RivalFlight, payloadPaths, out reason)`: decodes the trajectory through
  P6-05's plain value (fallback: a private `Recording`), then:
  - every `Relative` section with at least two `bodyFixedFrames` becomes an `Absolute`
    section whose `frames` are those body-fixed frames, anchor fields cleared;
  - a `Relative` section with fewer than two becomes a not-drawn window [startUT, endUT], and so
    does every stretch of a parent-anchored piece that its own surfaces do not cover: the rival's
    `ParentAnchorRecordingId` is null, so main's retire rule
    (`DebrisRelativePlaybackPolicy`) never runs for it;
  - an unrecorded coast is bridged by R3W-02's `AttachPayload`, not here: the loader passes it
    `CoastBridgePlayback.LiveBodies` (without the bridges the ghost is drawn through the planet,
    which main fixed for own ghosts);
  - the flat points and orbit segments are rebuilt from the sections by the rule of the
    recording's own layout: `TrajectoryTextSidecarCodec.RebuildPointsFromTrackSections` for
    format 1, `TrajectorySidecarV2`'s frozen rebuild for format 2, each with its orbit sibling;
  - flag events and segment events are not copied into the flight (R3W-23 reads them for
    flags);
  - the ghost snapshot is read from the payload's `_ghost.craft` and its missing parts
    taken out. Its unpacked size is bounded by
    R3E-30, the trajectory's by its codec (`MaxBodyBytes`); a file over either is
    `unplayable:too-large`, and the flight is kept out, never half read;
  - last, with no `Relative` section left, `RivalFlight.AttachPayload` is called; one of its
    refusals makes the flight unplayable with that reason. So does a point, orbit element or event
    time that is not a finite number (`bad-number`): one NaN position moves the whole scene. A load
    that fails must always mark its flight unplayable, never leave it without a payload: R3W-07 as
    built calls such a flight `pending`, keeps offering it to `SelectOpens`, and it would hold the
    one open per frame for good.
  Logs one line per load: sections, flattened count, not-drawn count, point count.
- **Proof:** xUnit `RivalFlightFlattenTests`: a recording with a relative docking stretch that has
  a full body-fixed copy plays positions equal to the copy; one with a one-sample copy yields a
  not-drawn window; a parent-anchored piece with a hole is not drawn in it; a coast hole is bridged
  as main bridges it for the same recording; both layouts give the points main gives; no `Relative`
  frame survives; `FlagEvents` stays empty when the file has flags; a ghost file that unpacks past
  its declared length, a trajectory over its limit and one with a NaN altitude are refused with a
  reason, the flight is no longer `pending`, and the rest of the rival's flights load. A source gate
  pins that the loader files never call the `TryHeal...` path with `markDirty: true` and never write
  a file.
- **Registers:** CHANGELOG nothing yet (inert); `RaceWorld/RivalFlightLoader.Payload.cs` in
  `scripts/race-loader-files-allowlist.txt` (same reason as R3W-03).
- **Live:** in-game cell `RaceRivalLane.RivalPayloadFromScratchCache`: `TryLoadPayload` on the
  scratch cache's `.prec` and `_ghost.craft`; no `Relative` section survives and the point
  count is the own recording's.
- **Size:** M. **Depends on:** R3W-02, R3E-30, P6-05 (or its fallback); soft: spikes S10a, S10b.
  **PC:** yes (one run of the cell). Its own pull request. P6-05's
  `RecordingSidecarStore.TryLoadTrajectoryPayloadFromPath` already has a production caller
  (`TrySummarizeExistingTrajectorySidecar`), so P6-05 does not wait for this task.
- **Risk:** medium; a flattened stretch may wobble against its partner (design 15.5),
  measured by S10.
- **As built** (`38c4b597b`, `c018bd464`, in review; todo id `MP-RIVAL-PAYLOAD-LOADER`):
  - `RivalFlightLoader.TryLoadPayload(flight, RivalPayloadPaths, bodies, hasPart, out reason)`;
    production passes `CoastBridgePlayback.LiveBodies` and `GhostVisualBuilder.IsPartInstalled`. The
    flattening is `RaceWorld/RivalRelativeSections.cs`.
  - **The part strip is here**, not in R3W-21: a part this install lacks keeps its place in the list
    (the others name their parent by position) and loses its name and modules. A kerbal on EVA always
    stays.
  - **Ends of a stretch.** The last sample of a section comes up to one interval early: the gap is
    computed when it is 0.5 s at most, else filled from the next section's first sample when that is 8
    s away at most, else not drawn. A first or last sample that holds the place of the physics frame
    beside its own (a recorder defect, todo `RELATIVE-END-SAMPLE-ONE-FRAME-OFF`) is moved by that one
    frame when it lies behind; one that lies ahead stays, since no recorded section has one. Over nine committed saves the rival's ghost stays within 0.5 m of the own one, and
    within 0.05 m a frame at contact.
  - **Refusals:** `missing-file`, `too-large`, `newer-format`, `unreadable`, `wrong-recording`,
    `bad-number`, `missing-body`, `empty`, `no-parts`, `too-much-work`. Each writes one line and calls
    `RivalFlight.MarkUnplayable(reason)`, so a failed open leaves the queue at once; none throws.
  - A hostile ghost file is measured as text before stock parses it
    (`SnapshotSidecarCodec.TryReadUntrusted`): deep nesting would end the game, and long runs of blank
    lines would hang it.
  - **Cost:** 40 to 60 ms for the largest committed flight (92 parts, 171 sections), about 30 of them
    stock's own parse of the ghost file; 14 to 20 ms for a craft of 14 parts. A trajectory file inside
    every limit costs about a third of a second at the worst. R3W-10 spread the work over frames.
  - **One work budget per load** (`RivalWorkBudget`, 3 million units): a file that would need more is
    refused before the work is done. The first build could be frozen for half a minute by a 340 KB file.
    Four steps of a search count as one unit (R3E-26), so a flight of an hour and a half at 20 samples
    a second beside a station loads.
  - **Orbits stock cannot solve** are refused as `bad-number` (`StockOrbitLimits`): a negative
    eccentricity or one next to 1, an axis of the wrong sign or under 1 m, an endless mean anomaly.
  - For others: R3W-03 fills `ParentAnchored`; the exporter (R3E-03) must write a `_ghost.craft` for
    EVERY recording, since 42 of 737 committed recordings have none because the ghost equals the
    vessel, and this loader reads no other file. `RaceRivalLane.RivalPayloadFromScratchCache` has not
    flown.

### R3W-05 `RivalStore`

- **Change:** new `RaceWorld/RivalStore.cs`. It is built by
  `RivalStore.Build(IReadOnlyList<RivalStandingVerdict>, IRacePayload, IBodyLookup)` from
  each rival's verdict (R3E-04's value type; it replaces the name `AppliedRival`, OV-37)
  plus the tree headers of R3W-03. The verdicts come from the local rival cache, not from
  a sync: this task adds `RaceCore/RivalCache.cs` with
  `ReadVerdicts(IRaceFolder) -> IReadOnlyList<RivalStandingVerdict>`, pure over the port:
  it reads `rivals/index.cfg`, and per rival the cached `player.cfg`, the `REFUSED` rows of
  `witness.cfg` (R3E-19) and the highest standing in `standings/` that no such row names (only
  complete standings are ever moved there), and returns one
  verdict per rival with status Applied, or KeptPrevious with the refusal's mark when a newer one
  was refused, and its `manifest` (display name, look, slot). So a file refused once stays refused
  after a scene load, with no shared folder at hand (2026-12-22, second review). A
  scene load in FLIGHT, or a session that starts offline, has no import to ask; the cache
  is the one source, and R3E-18's import builds its Applied verdicts through the same
  reader. The rival cache layout of `RacePaths` (R3E-01 specified it) lands with whichever
  of this task and R3E-18 merges first. The store keeps each rival's display name and look
  from the verdict's manifest (`RivalStore.PlayerOf(playerId)`, added with its first
  reader, R3W-15); it holds `RivalFlight`s keyed by
  (player id, recording id) in a stable order (player id, then start UT, then recording
  id), replaced whole, never edited. Flights whose standing row names no tree, or a payload
  missing from the cache, are kept out with a reason. The name and look are the standing's
  `Look` block first, the cached `player.cfg` second (R3E-18). The payload port is R3E-04's
  `IRacePayload`; this task adds its rival read half (`RaceWorld`, id plus hash to a path in
  the local rival cache, no file opened at build). There is no `RivalCatalog` type (OV-47):
  the rival engine gets the empty `RecordingPlaybackCatalog.None`, which R3W-09 adds with its
  first caller.
  Fixture: this task creates `Source/Parsek.Tests/Generators/RivalCacheBuilder.cs`, which
  writes a hand-made rival
  cache folder (a `player.cfg`, one standing, one tree file, one `.prec` and `_ghost.craft`)
  whose content is built through T-16's `RaceFolderBuilder` (production codec writers,
  `RecordingBuilder` / `VesselSnapshotBuilder` payload), so no second folder builder exists
  (OV-17).
- **Proof:** xUnit `RivalStoreBuildTests`: two rivals, ordering, a removed recording absent, a refused
  newest standing skipped twice in a row with its mark kept, a standing whose payload is still on
  its way (verdict there, flight kept out),
  key collision across players kept apart, zero `.prec` / `.craft` opens during the build
  (counting port), one summary line `[RivalStore] built rivals=N flights=M
  unplayable=K`. xUnit `RivalCacheBuilderTests`: the built folder round-trips through
  `RivalStore.Build`.
- **Harness:** this pull request adds the rival-store accessor to T-29's `RaceTestContext`
  (the host helper no longer waits for this task, 2026-11-15).
- **Registers:** the store's type names are covered by R3W-27's gate (derived from the
  store's files).
- **Size:** M. **Depends on:** R3W-03, R3E-04 (cache and standing format,
  `RivalStandingVerdict`, `IRacePayload`), T-16. **PC:** yes (one run of the cell). Its own
  pull request, with in-game cell `RaceRivalLane.RivalStoreBuildsFromScratchCache`:
  `RivalStore.Build` over the scratch cache through the rival read half of `IRacePayload`
  (both added here), one flight, zero `.prec` / `.craft` opens during the build.
- **Risk:** medium; the verdict's fields are R3E-04's, so a change there moves this build.
- **As built** (branch `mp/r3w-05-rival-store`; todo MP-RIVAL-STORE), where the text above is wrong or silent:
  - **There is no `IRacePayload`** (R3E-04 as built made none). `IRaceFolder.PathOf` gives the place of a file
    on the disk, `RivalStore.PathsOf(flight)` the two files `TryLoadPayload` asks for, and
    `RivalPayloadFiles` says by one listing which files are here. `Build(verdicts, folder, bodies)`.
  - **`rivals/index.cfg`** is `indexVersion = 1` and one `RIVAL { playerId folder }` per rival; `folder` is the
    start of the player id (`RaceIds.ShortId`), checked on every read. R3E-18 writes it.
  - **`witness.cfg`**: of a `REFUSED` row only `seq`, `proof` and `reason` are read; the reason is the mark.
    Every row that is there restores its mark, whatever its number and with or without its file, and the
    outcome is then `KeptPrevious`: a changed file under the number in effect leaves this PC's good copy in
    effect, and nothing here can tell it from a repaired one. So R3E-19 must take a row away once it is
    settled.
  - **A verdict without a standing** is `Refused` when a refusal is why, else `KeptPrevious`: nothing has
    arrived whole yet. `NewerFormat` keeps the newest older standing this build reads in effect.
  - **Names are cleaned in `ReadVerdicts`** (display name, vessels, missions), so R3E-18, which reads its
    applied verdicts back through it, must not clean them again. Marks' details and the share note are not.
  - The log line also carries `ms` and `keptOut[<reason>]`: `no-tree`, `tree-on-its-way`, `files-on-their-way`,
    `too-much` (over 32 MiB of mission files of one rival), `tree:<why the file did not open>`.
  - No accessor in `RaceTestContext` (T-29 has not landed) and no `PlayerOf` (R3W-15 adds it).

### R3W-06 `RivalPlaybackPolicy`

- **Change:** new `RaceWorld/RivalPlaybackPolicy.cs`. Constructed with a
  `GhostPlaybackEngine` and a watch query delegate. Sets `engine.IsGhostHeld = idx =>
  isWatched(idx)` and `engine.ResolveChainNextIndex = null`. Subscribes to
  `OnPlaybackCompleted` (destroy the ghost; if it is the watched one, ask the host to exit
  watch), `OnGhostCreated` and `OnGhostDestroyed` (Verbose lines with player and recording
  ids). It names no spawner, no `heldGhosts`, no pending-spawn set, no CommNet, no ledger.
  `Dispose` unsubscribes.
- **Proof:** xUnit `RivalPlaybackPolicyTests` with an engine built on a fake positioner (as
  `LoopFirstRunSpawnTests` does): completion destroys and fires nothing else;
  `ResolveChainNextIndex` is null; `IsGhostHeld` is false for any unwatched index;
  `DiagnosticsState.health.spawnFailures` unchanged. The source-sync gate of R3W-28
  forbids the spawn names in this file.
- **Registers:** none.
- **Live:** in-game cell `RaceRivalLane.RivalPolicyOnTestEngine`: builds the policy over an
  engine on an in-game test positioner, asserts `ResolveChainNextIndex` null and `IsGhostHeld`
  false, then `Dispose` (the handlers are bound when it subscribes).
- **Size:** S. **Depends on:** P2c-03 (engine diagnostics sink), R3W-02 (the `RaceWorld`
  module rule). **PC:** yes (one
  run of the cell). Its own pull request; its Verbose lines are the first under `RivalLane`.
  The tag is registered in `RaceLogTags` by R1-06, which creates the list with `RivalLane`
  in it because this task can land first (wave 2 against wave 3); this task only refreshes
  `log_tags.json`.
- **Risk:** low; it subscribes to existing events and does less than the own policy.
- **As built** (`fbe68bed9`, #3446): no watch query at all, since nothing can watch a rival in the
  first build. `IsGhostHeld` and `ResolveChainNextIndex` are both null and the constructor takes the
  engine alone. R3W-26 adds the query, together with "leave the watch before the ghost is
  destroyed". The in-game cell has not flown.

### R3W-07 Rival frame: flags and the open queue (pure)

- **Change:** new `RaceWorld/RivalLaneFrame.cs`, pure. `ComputeFlags(IReadOnlyList<RivalFlight>,
  double ut, Func<string,bool> isShown, TrajectoryPlaybackFlags[] into)`: for each flight,
  `skipGhost = true, skipReason = HostFiltered` with a cause: `unplayable`, `hidden`, `window` (ut
  outside [start - lead, displayEnd]), `pending` (payload not attached) or `not-drawn`
  (`RivalFlight.IsNotDrawnAt(ut)`, the one reader of the not-drawn windows). The playback flags have
  no field for the cause (R3W-01), so it goes into a second reused array that the lane reads to log
  one line per flight when its cause changes. Otherwise unskipped
  with `needsSpawn = false`, `isMidChain = false`, `chainEndUT = EndUT`, all session flags false,
  `recordingId` set. `SelectOpens(flights, ut, lead, max)` returns at most `max` unopened flights
  whose window starts within `lead`, nearest first.
- **Proof:** xUnit `RivalLaneFrameTests`: a truth table over the five causes; no flag ever
  sets `needsSpawn`; `SelectOpens` respects `max` and order; zero allocation per call
  after warm-up (array reused).
- **Registers:** none.
- **Live:** in-game cell `RaceRivalLane.RivalFrameFlagsAndOpens`: `ComputeFlags` and
  `SelectOpens` over the R3W-02 cell's flight at UTs before, inside and after its window.
- **Size:** S. **Depends on:** R3W-01, R3W-02. **PC:** yes (one run of the cell). Its own
  pull request.
- **Risk:** low; pure.
- **As built** (`e2bbb3ed7`, `1228bac1d`, #3446 with R3W-06): `ComputeFlags(flights, ut,
  leadSeconds, isShown, TrajectoryPlaybackFlags[] flags, RivalLaneVerdict[] verdicts)` and
  `SelectOpens(flights, ut, leadSeconds, isShown, max, List<RivalFlight> into)`. The verdicts are
  `Play`, `Unplayable`, `Hidden`, `Window`, `Pending`, `NotDrawn` (and `NotJudged`). Corrected against
  the text above: a flight whose payload is open is NOT skipped once the clock is past its end,
  because the engine has to see the end itself to finish the ghost. The caller owns both arrays, one
  entry per flight, and passes the SAME lead to both calls, else a flight is offered and refused in
  turn. The in-game cell has not flown. Two losses against the own lane are known and left to R3W-09:
  at a cut between two pieces of one flight (a chain seam), and where a kerbal leaves a seat, the next
  ghost appears only after a short blank, because the header names no previous piece and so nothing
  hands the ghost over.

### R3W-08 `RaceRuntime` scene calls

- **Change:** extends R1-08's `RaceWorld/RaceRuntime.cs` (OV-26). R1-08 owns `RaceSession`
  and `RaceRuntime` and the one static, on `RaceSession`; the runtime is an instance owned by
  the session and `internal static RaceRuntime Current => RaceSession.Current?.Runtime`
  forwards (no backing static of its own). Calls added here: `SceneReady(scene)` rebuilds
  the `RivalStore` from the cache (R3W-05's `RivalCache.ReadVerdicts`, then
  `RivalStore.Build`; no sync and no import is needed); `SceneExit()` drops it. No `Tick()`
  or `Sync()` hook is added (a no-op with no caller would move the ratchet): R3E-17's
  `RaceSyncDriver.Tick` is
  the sync entry point. Exposes `Rivals` (the store),
  `CreatePlaybackPolicy(engine)` (R3W-06 as built takes no watch query), `IsRivalShown(playerId)`
  (from the `SHOW` key of R1-08's `RaceLocal` codec; default shown). During a Mission Rewatch the
  store is built from the cache like at any scene load, so rivals show as they were known when
  Rewatch was pressed; nothing is written or imported (R1-25). While Parsek is inert there is no
  session and no lane.
- **Proof:** xUnit `RaceRuntimeTests`: `Current` is null with no session; scene ready builds
  once per call; scene exit clears; a hidden rival reads hidden. The headless test of
  R3W-29 uses this facade.
- **Registers:** `scripts/arch/lifetimes.toml` only if a static is added (the plan adds
  none).
- **Live:** in-game cell `RaceRivalLane.RaceRuntimeSceneCalls` (race save only, else skip
  naming it): `SceneReady(FLIGHT)` builds `Rivals`, `IsRivalShown` reads the `SHOW` key,
  `CreatePlaybackPolicy` over a test engine, `SceneExit` clears.
- **Size:** S. **Depends on:** R1-08 (`RaceSession`, `RaceRuntime`, `RaceLocal`), R3W-05,
  R3W-06. **PC:** yes (one run of the cell). Its own pull request.
- **Risk:** low; one null check per call site in single player.
- **As built** (branch `mp/r3w-08-rival-scene-calls`; todo MP-RIVAL-SCENE-CALLS), where the text above is
  wrong or silent:
  - `SceneReady(scene, bodies)`; the runtime takes the session's `IRaceFolder`. `Rivals` is null before
    the first `SceneReady` and after `SceneExit`; a second `SceneReady` makes a new store, and whoever took
    the old one keeps it whole.
  - `SHOW { RIVAL { playerId show } }`, read by `RaceManifestCodec.ReadHiddenRivals`; a row that does not
    read shows the rival. R4-10's setter writes the same row and must clear the ids the runtime
    remembers.
  - A hidden rival's flights were in the store; since R3W-13 the scene's store is built without him.
  - **No `CreatePlaybackPolicy`**: the lane writes `new RivalPlaybackPolicy(engine)`.
  - The cell opens a session of its own over a scratch folder with a made-up rival, so it runs in any save
    with a mission to share, not in a race save only.
  - **For R3W-09:** the race session can be attached, or replaced, one frame after the load, later than
    `ParsekFlight.Start` (`ParsekRaceBoot.DecideWhenLoaded`), and a replaced session has a new runtime. So
    the lane is built, and built again, when `RaceRuntime.Current` changes, not in `Start` alone.

### R3W-09 Flight composition (milestone MS-1d)

- **Change:** new `Source/Parsek/Controllers/ParsekFlightRivalLane.cs` (module Controllers, by its
  folder), `internal sealed class ParsekFlightRivalLane`, constructed with the `ParsekFlight` host
  and the `RaceRuntime`. It owns: a P2b lane-state object, `new ParsekFlightGhostPositioner(host,
  laneState)`, `new GhostPlaybackEngine(positioner, ...)` in the constructor form that the earlier
  constructor changes leave (P2c-02, P2c-04, P2a-02, R5-03; OV-48) with the empty catalog
  `RecordingPlaybackCatalog.None` (P2a-02's catalog argument), the shared spawn budget below
  (P2c-04's external-budget overload) and its own diagnostics sink (P2c-03),
  its own rate keys (this task: the engine's `frame-summary` line and its iteration trace line are
  limited under static keys today, which two engines would share, R3W-01; each engine gets its own),
  `race.CreatePlaybackPolicy(engine)`, the flight list (`race.Rivals` flights of shown rivals, fixed
  for the scene), and the two reused arrays of R3W-07, flags and verdicts, one entry per flight. One
  field holds the open lead and goes to `ComputeFlags` and `SelectOpens` alike. Empty catalog: this
  task adds `RecordingPlaybackCatalog.None` to P2a-05's `RecordingPlaybackCatalog.cs` (module
  `Recording`), a stateless instance that answers "none" to every lookup (no pending tree, no tree,
  no recording), together with this first caller, so the uncalled-method ratchet does not move
  (OV-47). The lane sets it on its own lane object (`lane.Catalog`, P2b-09's lane member), so the
  positioner and the context builder read it from there. Rival flights carry no parent anchor, so
  the one engine caller, `ShouldUseLoopAnchoredDebrisChain`, returns before it asks. Shared spawn
  budget (OV-46): in a race save `ParsekFlight.Start` builds one `GhostSpawnFrameBudget` before the
  own engine (:1406) and hands it to both engines through P2c-04's external-budget overload; neither
  engine owns it, so `ParsekFlight.Update` calls `ResetForFrame()` once per frame before the first
  `UpdateTimelinePlaybackViaEngine()` (P2c-04 has no frame number to reset itself, playback 9.9).
  Outside a race save the own engine keeps the one-argument constructor and its owned budget, so
  single player is unchanged. This budget counts spawns per frame; R3W-14's `PlaybackGhostBudget`
  counts live ghosts and is a different budget. Methods and their Unity callbacks in
  `ParsekFlight.cs` (lines of the merged main, 2026-12-22):
  - `Start` (:1337), after the own `policy` is built (:1427): `rivalLane =
    RaceRuntime.Current == null ? null : new ParsekFlightRivalLane(this,
    RaceRuntime.Current, spawnBudget)`, which calls `race.SceneReady(FLIGHT)` and logs one
    line (flights, shown, hidden).
  - `Update`: `spawnBudget?.ResetForFrame()` before the first playback call, then
    `rivalLane?.Tick()` right after BOTH `UpdateTimelinePlaybackViaEngine()` calls (:1570
    and :1589), so own ghosts take the budget first. `Tick` runs
    `SelectOpens` (at most one open per frame in this first form), `ComputeFlags`, builds a
    `FrameContext` with `protectedIndex = -1`, `externalGhostCount = 0`,
    `activeReFlyMarker = null`, and calls `engine.UpdatePlayback`. It clears its own
    lane's position entries at the start of its own tick.
  - `LateUpdate` (:1600) and `OnCameraPreCull` (:1626): `rivalLane?.ReapplyAndClamp(phase)`
    after the own lane's re-apply and clamp.
  - `OnDestroy` (:1797), before `policy?.Dispose()` (:1900): `rivalLane?.Dispose()`
    (policy, engine, lane state, `race.SceneExit()`).
  What P2b-07 and P2b-08 leave to this task (2026-12-22):
  - the re-apply takes the lane AND the positioner built on it (`ApplyGhostPosEntries`,
    `Reapply*Entry`, `ApplyGhostReapplyTransform`), so `ReapplyAndClamp` passes this lane with this
    lane's own positioner; the own positioner would place rival ghosts through the own caches;
  - `lane.Watch` is an `IGhostLaneWatch` that answers "nothing watched" (`WatchedGhostObject` null, no
    anchor) and judges the zones without any watch protection; `lane.GhostWorlds` is the rival engine;
  - the re-apply's and the positioner's own rate-limited lines need this lane's keys as well, or one
    lane's lines hide the other's;
  - the rival engine's `CoastLineEndGhost` stays unset. It is a hook `ParsekFlight` sets on the own
    engine and it answers for the ghost the player watches; R3W-28 pins it.
  Two short blanks that R3W-07 leaves are closed here, or said out loud in the design: the next ghost at
  a chain seam, and the ghosts that follow when a kerbal leaves a seat, appear a moment late. The own
  lane hands the ghost over there; a rival's header would first have to name its previous piece (chain
  id, index and branch are in the shared tree file, R3E-02). One cell for each.
  An open that fails is marked from the first day: `TryLoadPayload` marks it (`MarkUnplayable`), and an
  exception on the way to it is caught here and marked `payload`. Left unmarked, such a flight stays
  `pending` and holds the one open per frame for good. `Header.EndIsLinkedOldTip` (R3W-03) goes into
  `TrajectoryPlaybackFlags.endIsLinkedOldTip`.
  Not called by the lane (each pinned by R3W-28): `RunSpawnDeathChecks`,
  `FlushDeferredSpawns`, `RetryHeldGhostSpawns`, `DriveMapPresence`, `DriveGhostCommNet`,
  `GhostCommNetManager`, `DriveMissionLoopUnits`, `SubstituteReaimTrajectories`, the
  committed-list events, `ParsekFlightMapMarkers`, `DrawGhostLabels`, and the skip
  `HistoricalNotReplayed` (`ParsekFlight.TimelinePlayback.cs:364`): it is the own host's rule for
  flights before a career's Parsek start and must never hide a rival.
  Injector: `RivalCacheBuilder` and its fixture are created by R3W-05; this task adds the
  injector test
  `InjectRivalCache` (like `InjectAllRecordings`), which drops R3W-05's folder into a race
  save on the dev install made through R1-10.
- **Proof:** xUnit `RecordingPlaybackCatalogTests` gains cells: `None` answers "none" to
  every variant and holds no state; two engines logging in one frame both print their frame summary;
  an open that fails or throws is offered once and the flight behind it opens next frame; the
  linked-old-tip bool reaches the flags.
  In-game category `RaceRivalLane` (FLIGHT only, OV-09),
  `[InGameTest(Scene = FLIGHT)]`
  `RivalFlightPlaysAsGhost`: skips unless the save is a race save with the injected
  folder; warps to inside the flight's window; asserts a ghost GameObject exists in the
  rival engine, none in the own engine for that id, `FlightGlobals.Vessels` count
  unchanged, and the log line `[RivalLane] ghost created player=... rec=...`.
  Live: T-35's RACE-10 hosts the category; this pull request moves RACE-10 onto a race staged
  from T-17's fixtures (T-48's overlay), since the cell needs rivals, and adds its
  `RaceRivalLane` cells to the batch. T-26's RACE-3 asserts the seam view. The owner's look
  at the ghost is on the one owner list (test-and-harness section 1).
- **Registers:** `CHANGELOG.md` (first entry: rival flights from a race folder play as
  ghosts in flight), todo entry, the in-game category in the lane catalog
  (`python harness/tools/lane_catalog.py`); the category's host is T-35's RACE-10
  (FLIGHT), so once T-35 has landed, every new `RaceRivalLane` test re-pins RACE-10's batch
  tally (`CommittedBatchTallySourceSyncTests`) in the same change; `design-gui-inventory.md`
  not touched (no new surface); the plain log tags `RivalStore` and `RivalLane` are already
  listed (R3W-03, R3W-06).
- **Size:** M (T-20 lands in this pull request). **Depends on:** R3W-04, R3W-05, R3W-06, R3W-07,
  R3W-08, P2a-02, P2a-05,
  P2a-06, P2a-07, P2b-09, P2b-10, P2c-04, R1-10 (race save creation), R3E-04 (cache format
  and `RivalStandingVerdict`), T-17 and T-19 (RACE-10's staged race and its `sync` step),
  T-48 (the race overlay RACE-10 is staged from). **PC:** yes (the in-game test).
- **Risk:** medium; first time two engines share a scene; P2b is the protection, and the
  in-game test plus a normal single-player flight lane prove both lanes.
- **As built** (branch `mp/r3w-09-flight-rival-lane`; todo MP-RIVALS-IN-FLIGHT), where the text above is wrong or
  silent:
  - **`Drive`, not `Start`**: the session can come or be replaced a frame after the scene, so one static
    call per frame builds the lane when `RaceRuntime.Current` changes and drops the old one. The scene's
    end is in `OnSceneChangeRequested` as well as in `OnDestroy`.
  - **One log lane instead of keys per engine.** `ParsekLog.EnterLane` gives everything logged inside it a
    rate-limit and on-change memory of its own and ends each line in ` | lane=rival`. So the engine's, the
    positioner's, the re-apply's and the zone code's lines are all covered, and none of them changed.
  - **A fault stops the rivals, never the player's flight**: an exception in the build, the tick or the
    re-apply is logged once as an error, the ghosts go, and the lane rests until the next scene.
  - The re-apply of the own lane moved into two methods of `ParsekFlightPlaybackHost` that take the lane
    and its positioner; both lanes call them. `ApplyZoneRenderingImpl` has a `watchable` argument.
  - The pause menu silences the rivals' ghosts too, and nothing of the rivals is drawn while a Re-Fly's
    load is pending, as for the own ghosts.
  - The lead was 60 s of game time and a flight was opened in one frame; R3W-10 replaced both.
  - The rival engine has a silent diagnostics sink of its own: the ghost counters and the playback budget
    of the Diagnostics tab stay those of the player's engine.
  - **The two short blanks are said out loud, not closed** (todo MP-RIVAL-SEAM-BLANK; closed by R7-12, `RivalSeams`).
  - **No `InjectRivalCache`.** The cell makes its rival from what the loaded save shares and picks the
    moment itself, so it needs no race save, no injected folder and no warp, and runs in any save with a
    flown mission. RACE-10 still moves onto the staged race with T-17 and T-48.


### R3W-10 Lazy open budget and payload lifetime

- **Change:** `ParsekFlightRivalLane.Tick` and `RivalLaneFrame.SelectOpens`: open lead
  `RivalOpenLeadSeconds` (game seconds, scaled by the current warp rate so a 1000x warp
  opens far enough ahead), at most one open per frame, a per-scene cap on opens logged when
  hit. The scaled lead goes to `ComputeFlags` too (R3W-07). A failed open is already marked (R3W-04,
  R3W-09). Payloads stay attached until scene exit.
  **One flight's open is spread over frames** (settled 2026-12-22): done in one piece a big craft
  costs 40 to 60 ms, a visible stall. The load becomes a small state machine over R3W-04's steps
  (decode, check, flatten, unpack and measure the ghost text, parse it, strip and attach), one step a
  frame, and it starts early enough that the ghost is ready at its window. Stock's parse of the ghost
  file is about 30 ms by itself, so it is cut at the craft's own `PART` blocks, a few parts a frame;
  the pieces joined must equal the whole parse. A flight whose window opens while it loads stays
  `pending`; a scene exit or a flight marked unplayable drops the half-done work. Target: no frame
  spends more than about 5 ms on it on the PC (S11 measures the first open).
- **Proof:** xUnit: lead scales with warp; one open under way at a time; a failure is not retried in
  the scene; the spread load gives a flight equal to R3W-04's one-piece load over the committed saves,
  a ghost parsed in pieces equals one parsed whole, and every refusal reason still comes out of the
  step that finds it. In-game `RaceRivalLane.LazyOpenAtWindow`: log shows no open at scene ready and
  one open when the window nears.
- **Registers:** none.
- **Size:** M (was S; the spreading is added). **Depends on:** R3W-09. **PC:** yes (in-game check).
- **Risk:** medium; a load cut into steps must refuse a bad file as the one-piece load does. Worst
  case a ghost appears a few frames late.
- **As built** (branch `mp/r3w-10-lazy-open`; todo MP-RIVALS-IN-FLIGHT), where the text above is wrong or
  silent:
  - **The lead** is `RivalLaneFrame.OpenLeadSeconds`: 60 s of game time plus 5 s of real time at the
    current warp (65 s at 1x, 5060 s at 1000x). `SelectOpens` and `ComputeFlags` get the same one.
  - **`RivalOpenQueue`** (in `RivalLaneFrame.cs`) opens one flight at a time, one step a frame. A flight
    under way is finished also when another became more urgent or the player hid it: its work is nearly
    done and no second half-done load is ever held. A throw, or an end with the flight still wanted, marks
    it unplayable. The cap is 300 opens a scene (`MaxOpensPerScene`), said once.
  - **`RivalFlightLoader.PayloadLoad`** is the one load there is: `TryLoadPayload` runs its steps to the
    end, so the one-piece load and the spread one cannot differ, and every refusal test covers both. A
    flight has no payload before the last step.
  - **The ghost text is cut at the craft's nodes** (`SnapshotPieces`), pieces of at least 64 KB of text.
    A text not laid out as the codec writes it stays in one piece, so it reads as before; a test compares
    the two over 6000 damaged texts, and over every committed ghost with a piece per node.
  - **Cost** in the cloud test run (mono): 8 to 15 steps for a big flight, 2 to 8 ms the longest, where one
    load was 40 to 60 ms. Decoding a long trajectory is one step (up to 7 ms at 140 KB). The
    `Payload loaded` line ends in `steps=N longestStepMs=X`, which the PC run reads.
  - An exception to the target stays: a hostile trajectory inside every limit still costs up to a third of a second
    in its flatten step.

### R3W-11 Leftovers held at their last moment

- **Change:** `RivalFlightLoader` and `RivalStore`: the `Standing.Leftovers` rows (R3E-14's
  `LEFTOVERS { L { recordingId fromUT untilUT vtype } }`) set the header's leftover window
  [fromUT, untilUT]. This task is the one that reads the row's `vtype` key: it is copied onto
  the header's leftover (`LeftoverVesselType`, empty when unknown), which R3W-18 uses for the
  map icon. An empty `untilUT` maps to the named constant
  `RivalFlight.OpenLeftoverEndUT` (a large finite UT, never infinity). Debris and terminal
  states Recovered / Destroyed never get one: leftovers are flyable vessels only, and rival
  debris is not shown (owner, 2026-11-15). With a leftover:
  - the display end becomes `untilUT` and `EndUT` widens to it (allowed by the envelope rule,
    `IPlaybackTrajectory.cs:29-33`);
  - an orbit leftover appends one orbit segment built from the terminal orbit, from the last
    point to `untilUT`, so the engine's orbit tail (`SectionPositioning.cs:637-671`) moves
    the ghost along its orbit;
  - a surface leftover appends nothing: the endpoint hold
    (`Completion.cs:513-517`) keeps the last pose.
  `RivalLaneFrame` treats a leftover as `window` filtered while the clock is in [EndUT of
  the flight, fromUT) and drops it after `untilUT`. A leftover in the far past whose end
  point is outside visual range stays `pending`: its payload is opened only when the
  header's end position is within the lane's open radius of the point the player looks from: the
  active vessel, or the camera drone while a far watch runs (`FarWatchPlayerVessel.Resolve` names
  the player's own vessel then). On the map a landed leftover is drawn through R3W-33's pose.
  **Opens for leftovers come last.** `SelectOpens` takes the flights under way first, then the soonest
  to start; a leftover's start is long past, so it would count as under way and a career's worth of
  leftovers would hold back the flight that is about to launch. This task ranks them behind both.
- **Proof:** xUnit `RivalLeftoverTests`: `ShouldUseOrbitTailPlayback` true inside an orbit
  leftover; `ResolveRecordingEndpointPlaybackUT` equals the last point for a surface one;
  debris and destroyed flights get no leftover; open-ended window stays finite; with one leftover
  and one flight about to start pending, the flight opens first. In-game
  `RaceRivalLane.LeftoverStaysInOrbit` and `LeftoverStandsOnSurface` (PC).
- **Registers:** todo entry; CHANGELOG entry of R3W-09 updated.
- **Size:** M. **Depends on:** R3W-09, R3E-14 (`LEFTOVERS`). **PC:** yes.
- **Risk:** medium; the in-range dispatch past the last point with a widened end has to
  behave as the two static helpers say; the in-game tests are the proof.
- **As built** (branch `mp/r3w-11-leftovers`, with R3W-12), where the text above is wrong or silent:
  - The header gets `LeftoverUntilUT` (nullable) and `LeftoverType`, both set by `RivalLeftover.TryAdd`
    from `RivalStore.Build`; the loader is not touched. `fromUT` is not read: a row's vessel stands from its
    flight's end. The open end is `RivalLeftover.OpenEndUT` (1e12 s).
  - `RivalFlight.FlightEndUT` is the flight's own end, `EndUT` the leftover's. Whoever asks "is the flight
    under way" asks the first: the scan for uncovered spans of a decoupled piece ran to `EndUT` and would have
    hidden its leftover for good.
  - The map takes the place from the header (`RivalMapPresence.LeftoverPlace`), so no file is opened for it. The flight
    scene opens a leftover's files within 80 km of the active vessel (`RivalLeftoverRange`, asked twice a second;
    verdict `far` until then). The camera drone IS the active vessel during a far watch, so nothing resolves it.
  - The orbit tail starts at the last point or at the end of the last recorded orbit and keeps that orbit's
    attitude. It ends where the orbit leaves the body's sphere of influence, worked out from the elements
    (`RivalLeftover.LeavesBodyUT`), because a ghost has one body per segment.
  - On the ground the header's place decides. A flight whose points stop more than 1 km from it gets a not-drawn
    window for the leftover, so the ghost is missing instead of standing in the air.
  - `RivalGhostRoom` keeps eight of its 24 places from leftovers.
  - The `built` line says what was left out: `leftovers=N notLeft[ending|no-place|orbit|launch-area|over|too-many]=N`.
  - Each leftover is a stock vessel on the map with no file opened, so the cap of opened files no longer bounds them:
    300 a rival (`RivalStore.MaxLeftoversPerRival`). While many are being built the Tracking Station's list is made
    again every three seconds, not after each two.
  - Not followed, and written in the todo: past the edge of a sphere of influence, and encounters with a moon.

### R3W-12 Launch areas kept clear

- **Change:** `RivalStore.Build` drops a leftover whose end position (terminal position or
  surface position) lies inside a launch area: `SiteRow.LaunchAreas` of R2-01's `SiteTable`,
  read through P1-02's `LaunchAreaGeometry.Contains` (no `RaceLaunchAreas.cs`, OV-41), one
  Verbose line per dropped leftover and a count in the summary. Flags get the same test in
  R3W-23. Replays are never filtered.
- **To decide here: stock's other launch sites.** `SiteRow.LaunchAreas` holds the pad and the runway of
  the four space centers only. The areas of Making History's launch sites (the desert, the woomerang and
  the island among them) are NOT in the site table (R2-01), so in a game that shares them a rival's
  leftover could stand on such a pad. The design says nobody sees one there (section 1 and 7.3), so
  adding their areas beside the site rows is the first choice; leaving them out changes the design's
  promise and has to be said there.
- **Proof:** xUnit `RivalStoreLaunchAreaTests`: a leftover on a pad dropped, one 1 km away
  kept, the flight itself kept.
- **Registers:** none.
- **Size:** S. **Depends on:** R3W-11, R2-01 (`SiteRow.LaunchAreas`), P1-02
  (`LaunchAreaGeometry.Contains`).
  **PC:** no.
- **Risk:** low; a pure predicate owned elsewhere.
- **As built** (same branch as R3W-11): `SiteTable.IsInLaunchArea`, asked by `RivalLeftover.TryAdd` for a craft on
  the ground; a count in the `built` line, no line per leftover. **Decided:** stock's other launch sites are in,
  as `SiteTable.OtherLaunchAreas`, in every race alike. Their places are `LaunchSiteExclusionZones`' measured
  ones; a test holds the two together. The pads get the 100 m circle. The strips of the two airfields
  are not measured, so each gets a circle of 2 km. The cases are in `RivalLeftoverTests` and
  `RivalStoreBuildTests`.

### R3W-13 Show or hide a rival (reader side)

- **Change:** `ParsekFlightRivalLane` builds its list from shown rivals only at scene ready
  (a hidden rival costs nothing: no flight in the list, no open, no map object); a toggle
  read mid-scene through `race.IsRivalShown` skips that rival's entries as `hidden` until
  the next scene. The `SHOW` key is in R1-08's `RaceLocal` codec; the setter lands with its
  first production caller, R4-10 (OV-27).
- **Proof:** xUnit: a hidden rival contributes zero entries and zero opens.
- **Registers:** none.
- **Size:** S. **Depends on:** R3W-09, R1-08 (`RaceLocal` and its `SHOW` key). **PC:** no.
- **Risk:** low.
- **As built** (branch `mp/r3w-28-rival-lane-gates`): the filter is in `RaceRuntime.SceneReady`, before
  the store is built, so every scene that draws rivals has it and not one file of a hidden rival's flights is
  read. The line is `scene ready scene=S flights=M hiddenRivals=H`. `ReadRivals` (the automation read) still
  lists him. The skip as `hidden` during the scene was built with R3W-07.

### R3W-14 A5: one ghost budget for both engines

- **Change:** new floor type `Source/Parsek/Core/PlaybackGhostBudget.cs` (module Core, beside
  `IPlaybackTrajectory.cs`). Three priority classes
  (own, rival flight, leftover), a per-frame `Begin(frame)`, `TryTake(class)` and a cap.
  The own engine takes from it without a limit, so single player is unchanged; the rival
  engine gets `max(0, cap - ownInRange)`, flights before leftovers. The engine is handed
  the budget at construction (default: an unlimited instance; the argument is the last
  constructor change, after P2c-02, P2c-04, P2a-02 and R5-03, and this task updates both
  construction sites, the own engine and R3W-09's rival engine) and consults it where it
  reserves a spawn slot (the throttle in
  `GhostPlaybackEngine.SpawnDestroy.cs`, :447 on 2026-12-22); a refused entry is
  skipped like a spawn throttle. Logs a rate-limited summary when the rival lane is cut.
  This budget counts live ghosts; P2c-04's `GhostSpawnFrameBudget` counts spawns per frame
  and is a different object with a different job (OV-46).
- **Proof:** xUnit `PlaybackGhostBudgetTests`: own never refused; leftovers refused before
  flights; reset per frame. Existing engine suites unchanged (default instance).
- **Registers:** the Core count and kernel list in `test_archview.py`
  (`test_phase_two_catch_all_count`, `test_kernel_files_resolve_to_core`, adding
  `Core/PlaybackGhostBudget.cs`) and README's Core count (`docs/dev/arch/README.md:1492`);
  `modules.toml` is not edited; headless pins re-pinned if the type moves a count;
  `lifetimes.toml` none (instance).
- **Size:** S. **Depends on:** P2c-04 (the spawn-slot check it extends), R5-03 (the
  constructor form before it), R3W-09, spike S11 (ghost cost per frame at race scale; its
  measurement sets the cap). **PC:** no.
- **Risk:** low; inert for own ghosts by construction.
- **As built:** simpler than planned, with the same rules. No Core type and no constructor argument: the
  engine has one hook, `MayBuildGhost(slot)`, asked in `TryReserveSpawnSlot` after the spawn
  throttle, and null on the player's own engine, which is never refused by construction. The rival lane
  answers it from `RaceWorld/RivalGhostRoom.cs`: a new rival ghost is built while the ghosts that stand
  or are being built, own and rivals' together (`CountBuiltGhosts`), are fewer than `MaxGhosts`. One that
  stands stays, also when the own ghosts fill the scene behind it. "Leftovers after flights" came with
  R3W-11: a leftover's ghost is built only while eight places stay free. The cap is 24, from spike S11 (`r0-spikes.md`): a scene that full
  still runs at about 60 frames a second on the owner's PC.
  - Most rivals are far away, and a far ghost stops being built halfway. Under a limit the engine drops such a
    build when it hides the ghost, or it would hold a place until its flight ends; the player's own engine keeps
    it as before, and there only standing ghosts count.

### R3W-15 A5: per-trajectory style

- **Change:** shrunk to the rival lane's style source (OV-43). R5-03 owns the type
  `PlaybackTrajectoryStyle` (a sealed class, null = no style), `IPlaybackStyleSource.StyleFor`
  and the engine's optional constructor argument; R5-03, R5-04 and R5-05 own the sites (the
  fallback sphere, the map vessel name and orbit color, the Parsek-drawn overlays). This
  task adds `RaceWorld/RivalStyleSource.cs : IPlaybackStyleSource`, which maps a flight to
  its player and returns one style per player: `LabelPrefix = "<display name>: "` (the one
  prefix format, a designer choice, OV-45; display name from the rival store, which holds
  it from the verdict's manifest, R3W-05) and the color of that rival's look, a neutral
  grey placeholder until R5-07's `RaceLookTable` provides the colors. It is handed to the rival
  engine through R5-03's
  argument, to `RivalMapPresence` (R3W-18) and to the flight labels (R3W-16). The own lane
  passes no source, so every own site keeps its present color.
- **Proof:** xUnit `RivalStyleSourceTests`: one style per player, the prefix `Ana: ` for
  display name `Ana`, the placeholder color while no look color is supplied, the same
  instance for two flights of one player.
- **Registers:** `design-gui-inventory.md` note that rival objects carry the prefix and are
  tinted (the tint when R5 fills the color). No placement change (R5-03 creates
  `Core/PlaybackTrajectoryStyle.cs`; this task's file is under `RaceWorld/`).
- **Size:** S. **Depends on:** R3W-09, R5-03 (lands first). **PC:** no.
- **Risk:** low; the own lane has no source.
- **As built:** `RivalStore.Looks` (name, look and site per player, from the standing in effect) feeds
  `RivalStyleSource`; the colors are `RaceLookTable`'s at once, so there is no placeholder. The rival
  engine gets it, so a ghost that falls back to the sphere has its rival's color.

### R3W-16 Labels on rival ghosts in flight

- **Change:** `ParsekFlightRivalLane.DrawLabels()` called from `ParsekFlight.OnGUI` beside
  `SpawnHost.DrawGhostLabels` (`ParsekFlight.cs:1746`): the existing label drawing of
  `ParsekFlightSpawnHost.DrawGhostLabels` (:1449) lifted into a shared helper that takes a
  position, text and color; rival text is `<style.LabelPrefix><vessel name>`, for example `Ana -
  Kerbal X` (OV-45). Drawn only for live rival ghosts inside the label range, in the rival's color.
  Question 10.3 is answered yes (owner, 2026-11-15; see section 10).
- **Proof:** xUnit on the helper's text and culling decision; on RACE-10 the GUI-tree dump
  (`.gui.json`) holds a label entry with the rival's prefix (a key assertion, not a
  picture); the look stays on the owner list.
- **Registers:** `design-gui-inventory.md` (label kinds); UI-scale gate if the helper moves.
- **Size:** S. **Depends on:** R3W-15. **PC:** yes.
- **Risk:** low.
- **As built:** the shared helper is `SpawnWarningUI.TryPlaceGhostLabel` (where a label goes, or
  that the ghost is out of view); each lane draws its own. There was no label range, so stock's rules for
  a ship's label are taken (`VesselLabels.ProcessLabel`): `ShipLabel.maxDrawDistance` from the flown
  vessel, `GameSettings.FLT_VESSEL_LABELS` (F4), not on the map; F2 hides them too. Debris has none. The
  names are drawn without markup. `RaceRivalLane.RivalFlightPlaysAsGhost` turns the camera once around
  and checks that a label in range is drawn, and none with the labels off. The GUI-tree key on
  RACE-10 waits for that lane's staged race (R3W-09's note).

### R3W-17 Landed variant of the ghost map vessel primitive

Superseded in part (2026-12-22): R3W-33 deleted `BuildLanded` and rebuilt the cell. The text down to
"After main was merged" is the record of what #2698 shipped.

- **Change:** in the P3 service `GhostMapVessels` (module Ghost, P3-04): `BuildLanded(body,
  lat, lon, alt, name, vtype)` beside the orbit build: the same one-part, guard-registered,
  physics-inert vessel with a LANDED situation. Neutral; no caller in single player except a
  test before R3W-18. Its own pull request: the in-game cell below calls `BuildLanded`, so
  it is live (ratchet, section 4 intro). `GhostMapVessels.cs` order (OV-48): P3-02 to P3-05,
  this task, R3W-33, `ApplyOrbitStyle` (R3W-18's pull request), then R3W-19.
- **Proof:** xUnit on the node builder (situation, lat/lon/alt, name prefix). In-game
  `RaceRivalLane.LandedMapVesselIsInert`: registered in the guard set, not loaded off rails
  near the active vessel, absent from the saved game after a save. This cell is what makes
  `BuildLanded` live in this pull request.
- **Registers:** `headless_pins.toml` if it moves a Ghost leak (it is live code).
- **Size:** S. **Depends on:** P3-04, P3-05. **PC:** yes.
- **Risk:** medium; a landed proto vessel near the active vessel is in physics range and
  relies on the `GoOffRails` refusal (`GhostVesselLoadPatch.cs:464-489`, the Prefix at `:467`).
- **As built (2026-11-17):** stacked on P3-04. The signature carries the owner, a log context and
  the result the way the orbit build does: `bool BuildLanded(CelestialBody body, double lat, double
  lon, double alt, string vesselName, VesselType vtype, GhostMapVesselOwner owner, string logContext,
  out GhostMapVesselLoad load)` (R3W-18 registers under a foreign owner, so the owner cannot be
  left out). It sits at the end of `GhostMapVessels`, after `FindBodyByName`; P3-04's code is
  untouched. Split: the pure input check `ClassifyLandedRefusal` (`no-body`, `no-name`,
  `lat-invalid`, `lon-invalid`, `alt-invalid`; one Warn `BuildLanded refused:` line before any game
  call), the live `BuildLandedCore` (`NoInlining`; `no-flight-state` / `body-index-unresolved`
  refusals, then `CreatePartNode("sensorBarometer", 0)`, register before `Load`, harden,
  driver normalization, the map icon as `DrawIcons.OBJ` with no forced orbit line mode, the type
  restore, one Info `Created landed ghost map vessel:` line) and the pure node builder
  `BuildLandedGhostVesselNode`, which writes stock `CreateVesselNode`'s key set by hand (stock's needs
  an `Orbit` and reads the live clock): `sit` LANDED, `landed` True, `splashed` False, lat / lon /
  alt in invariant "R", `rot` identity (`VESSEL.rot` loads as `srfRelRotation`; stock writes a
  random one), the canonical surface ORBIT through `VesselSnapshotOps.WriteCanonicalSurfaceOrbitValues`
  (body index through `LiveVesselSnapshot.TryResolveBodyIndex`), the orbit build's `vesselSpawning`
  False / `prst` True / `cln` False, and `skipGroundPositioning` True. xUnit
  `GhostMapVesselsLandedTests` (21). In-game cell `RaceRivalLane.LandedMapVesselIsInert` (class
  `RaceRivalLane`, a partial class so the other R3W cells can add files): builds the marker 40 m
  from a landed active vessel under a foreign owner, waits for KSP to load it, asserts it stayed
  packed with the `Blocked GoOffRails` line and no enabled collider, saves to a scratch slot and
  reads FLIGHTSTATE back, then removes the vessel (`BeginTeardown` / `Die` / `EndTeardown` /
  `Unregister`) and the slot; it skips without a landed active vessel or under warp. New category,
  no committed spec pins it: no tally moves; `flight-profiles.md` regenerated and the
  `autotest-ingame-category-inventory.md` row added (bucket B). Pins unchanged: 374 unreached, no
  headless, layer or lifetime re-pin. PC: passed on 2026-12-22, rebuilt by R3W-33.
  Review note for R3W-18: if anything after `Load` throws, `BuildLandedCore` unregisters the pid and
  drops the ProtoVessel but leaves the live Vessel without `Die()` (P3-04's orbit builder behaves the
  same; no post-load call can realistically throw today). The cell's cleanup deletes the scratch
  slot through `QuickloadResumeHelpers.TryDeleteSaveSlot`, which also removes `<slot>.loadmeta`.
- **After main was merged (2026-12-22):** the cell passed on the owner's PC in this first form
  (`RaceRivalLane` 2 of 2, the other cell is R3W-02's, on a build without R3W-33). R3W-33 then
  deleted `BuildLanded`, `BuildLandedGhostVesselNode`, `ClassifyLandedRefusal` and
  `GhostMapVesselsLandedTests`, because the pose of a landed vessel cannot be given from outside
  (R3W-33, As built). `RaceRivalLane.LandedMapVesselIsInert` keeps its name and is rebuilt on
  `GhostMapVessels.TryLoadGhostProtoVessel`: a foreign lane's ghost on a carrier orbit whose pose, on
  the ground 40 m from a landed active vessel, comes from the lane's provider. It asserts the pid is
  in the guard set at `onVesselCreate`, a one-part marker, `FLYING` or `SUB_ORBITAL` and never
  landed, never loaded or unpacked in 120 frames, the icon placed at the pose, and absence from a
  real save. The rebuilt cell passed on 2026-12-22 (`RaceRivalLane` 2 of 2).

### R3W-18 `RivalMapPresence`

- **Change:** new `RaceWorld/RivalMapPresence.cs`: instance state keyed by (player id, recording
  id). Pure `Decide(flight, ut, shown)` returns `None`, `Orbit(segment)` (a live flight inside an
  orbit segment, or an orbit leftover from its terminal orbit) or `Placed(pose)` (everywhere else
  from the pad to the landing, and a landed leftover: the pose R3W-33 hands to main's icon pass); a
  hidden rival, a filtered leftover or a flight whose `IsNotDrawnAt(ut)` is true (R3W-02) is `None`,
  so no icon stands where the ghost is not drawn. `Tick(ut)` diffs the decisions against what exists
  and creates or removes through the P3 service `GhostMapVessels`: always the orbit build
  (`TryLoadGhostProtoVessel`), for a placed pose on a carrier orbit. This type is the lane's
  `IForeignGhostPose` (R3W-33) and registers itself with `RegisterForeignPoseProvider`; the slot
  holds one provider. It answers `Recorded` on the pad, in the air and on the ground, `BeforeStart`
  before the start, and `Tail` for an orbiting rival: `Recorded` turns the orbit line off.
  "Ended" is `PastEnd`, which gives no pose but leaves the icon on the vessel's conic, so to hide an
  ended rival this type removes the map vessel. `TryGetPose` runs every frame and must not allocate.
  The style comes from R3W-15's source: the name is composed by
  `GhostMapPresence.ComposeGhostVesselName` (R5-04, beside `GhostVesselNamePrefix`; live through
  the own path), giving `Ana: Kerbal X`, and passed to the service finished (P3-04's
  reading, OV-44); the orbit color is set by this tick through
  `GhostMapVessels.ApplyOrbitStyle(Vessel, PlaybackTrajectoryStyle)` and its pure
  `NeedsOrbitColor`. This task's pull request adds `GhostMapVessels.ApplyOrbitStyle` and
  `NeedsOrbitColor` (specified by R5-04), with their xUnit cells and R5-04's in-game cell
  `GhostMap.StyledGhostMapVesselKeepsColor` (S1.6 and H44 re-pinned here), because
  this tick is their first production caller (the service has no per-tick pass). Never touches
  `GhostMapPresence`'s own collections: its rename refresh rewrites every name in them with no style
  (R5-04 as built), so a rival's vessel in there would lose its owner's name. It never puts one in,
  never constructs `GhostCommNetManager`. Vessel type: for a leftover the header's `LeftoverVesselType`
  (the `vtype` key R3W-11 reads, R3E-14, OV-36), else from the ghost snapshot once the payload is open,
  else `Ship`. Map spawn throttle (OV-46): P2c-04's spawn budget does not cover map presence and P3
  plans none, so this type owns its own per-tick create budget (a fixed small count of map vessel
  creates per tick, the rest wait for the next tick, one rate-limited line when it cuts).
  `RemoveAll(reason)` at scene exit. Flight wiring: `ParsekFlightRivalLane` calls `Tick` every 0.25 s
  and `RemoveAll` in its `Dispose`. A rival has one icon from its pad to its landing, in the owner's
  name and color, like an own ghost (question 10.2, settled 2026-12-22); it draws no path line inside an
  atmosphere in the first build. The pose needs the trajectory, so there is no icon until R3W-10 has
  opened the file.
- **Proof:** xUnit `RivalMapPresenceDecideTests` (truth table: pad, ascent, orbit, descent, landed
  leftover, filtered, inside a not-drawn window and at its two ends) and a throttle case (more
  creates than the per-tick budget spread over ticks) and the pose answers (`Tail` in orbit, an ended
  flight's vessel removed). In-game
  `RaceRivalLane.RivalMapVesselIsGuarded`: `IsGhostMapVessel` true; not in the saved `FLIGHTSTATE`
  after a quicksave; not a CommNet node; targetable (both owner, 2026-11-15).
- **Registers:** todo entry; CHANGELOG entry updated.
- **Size:** M. **Depends on:** R3W-09, R3W-11, R3W-15, R3W-17, R3W-33, P3-04, P3-05, R5-04.
  **PC:** yes.
- **Risk:** medium; stock walks over the vessel list are guarded only through the set,
  which R3W-29 and R3W-30 prove.
- **As built** (branch `mp/r3w-18-rival-map`), where the text above is wrong or silent:
  - Before R3W-11, so without leftovers: a flight past its end is `None`. R3W-11 brings the leftover arms and
    the header's `vtype`.
  - `Decide` returns a place (`Orbit`, `Slide` for the last stretch from the orbit to the last sample, `Sample`),
    not a world position: those axes turn, so the pose is worked out when it is asked for.
  - Stock sits behind `IRivalMapVessels`, so the ticks are tested without a game. Two creates per tick; one
    that fails is not tried again in the scene.
  - An ended or hidden flight answers `BeforeStart` until the next tick removes its vessel: `PastEnd` would show
    the icon on its last orbit for a quarter second.
  - `Tail` only once the vessel is on that very segment; until the tick has moved it the icon is placed.
  - Stock focuses a far vessel by its index in the saved list, which has no ghosts, so the rivals' map vessels
    leave with the own ones when the player switches to an unloaded vessel (`ClearMapForFarSwitch`); the scene
    reloads. The Tracking Station's Fly has the same rule: R3W-20 clears them there.
  - Removal is `GhostMapPresence.RemoveForeignGhostVessel`: the map camera leaves the ghost first, and the
    own collections are not touched.
  - Color: stock's `OrbitRenderer.Start` colors the vessel a frame after its build, so every tick asks.

### R3W-19 "Whose ghost" answers for rivals

- **Change:** this task adds the provider method on `GhostMapVessels` (OV-49): a
  register / unregister pair for the rival provider of P3-05's neutral query, its slot
  written only by `GhostMapVessels`' own methods (never a static field written from
  RaceWorld), lifetime `scene`. P3-05's `TryGetForeignOwner` and its branch at the three
  patch sites stay as they are; this task replaces the branch's plain refusals with the
  provider's answers. `RivalMapPresence` registers at scene ready and unregisters at scene
  exit. The three patch sites then answer for a rival map vessel, and so does every other place
  that acts on a ghost's pid (found 2026-12-22): the stock rename dialog
  (`Patches/VesselRenameCapturePatch.cs`, `Missions/VesselNameGhostRename.cs`: a rival's ghost is
  never renamed), the Tracking Station's Fly, Delete and Recover messages
  (`GhostTrackingStationPatch`), `AlarmJumpSwitch`, `Patches/RewatchMapFocusPatch.cs` (a rival
  already reads as another ghost there and Focus is refused; the cell pins it) and the cheat
  menu's vessel rows (`Patches/DebugCheatMenuPatches.cs`). `SetActiveVessel` is refused
  with the message "<vessel> is
  <rival>'s ghost and cannot be flown" in place of the "will materialize" text
  (`GhostVesselLoadPatch.cs:519-533`); the TS selection shows the name and no Fly; the map
  watch menu offers Watch only when R3W-26 is in (deferred with P3b) and the ghost is live.
- **Proof:** xUnit on the provider; a source gate: every refusal message behind an
  `IsGhostMapVessel` check asks `TryGetForeignOwner` first; in-game
  `RaceRivalLane.RivalGhostCannotBeFlown` (the click is refused and the message names the rival)
  and a rename attempt that changes nothing.
- **Registers:** `design-gui-inventory.md` screen-message count +1; `lifetimes.toml`: the
  provider slot on `GhostMapVessels` tagged `scene` (cleared at scene exit); lifetimes
  re-pin.
- **Size:** S. **Depends on:** R3W-18, P3-05. **PC:** yes.
- **Risk:** low.

- **As built** (branch `mp/r3w-19-whose-ghost`), smaller than planned:
  - No provider and no slot: a rival's map vessel is already named `Ana: Kerbal X`, so the text is
    `Ana: Kerbal X is a rival's ghost and cannot be flown.` (`ForeignLaneGhostRefusal.RefusedText`; also deleted,
    recovered, renamed) and the owner record alone decides.
  - The map click on a rival's ghost opens the ghost menu with Focus and Set As Target and without Watch.
    P3-05 had it do nothing, and stock's own target menu is held back for every ghost, so a rival could not be
    targeted by hand.
  - Rename: the dialog opens as for every ghost; the accept already recorded nothing, now it says so.
  - Checked and left as they are: the alarm Jump, the KSC marker, the cheat menu and the rewatch map focus refuse
    every ghost with texts that promise nothing about a timeline. The Tracking Station's selection text names the
    rival through the vessel's name and its buttons are off.
  - The in-game proof is in `RaceRivalLane.RivalMapVesselIsGuarded` (it already stands a rival's vessel up).

### R3W-20 Tracking Station composition

- **Change:** new `Source/Parsek/Controllers/ParsekTrackingStationRivalLane.cs` (Controllers). In
  `ParsekTrackingStation.Start` (`ParsekTrackingStation.cs:299`) after the own creation: `rivalLane
  = RaceRuntime.Current == null ? null : new ...(race)`, which calls `SceneReady(TRACKSTATION)` and
  builds a `RivalMapPresence`. In `Update` (:337) at the existing 0.25 s tick
  (`LifecycleCheckIntervalSec`): `rivalLane?.Tick(ut)`. In `OnDestroy` (:1369) before the own
  removal: `rivalLane?.Dispose()`. No engine and no CommNet drive. Nothing opens a rival's
  trajectory in this scene today, and an icon from pad to landing needs it, so this task queues the
  opens here with R3W-10's budget (at most one per frame, the flights running at the clock first,
  then landed leftovers); until one is open it has no icon.
- **Proof:** in-game `RaceRivalLaneTrackingStation.TrackingStationListsRivalOrbit` (a
  TRACKSTATION-only category, OV-09, hosted by T-36's RACE-11): the rival orbit leftover is
  in the vessel list under the ghost filter; removed at scene exit.
- **Registers:** lane catalog regen for the new category; RACE-11's batch tally re-pinned
  once T-36 has landed. This pull request also moves RACE-11 onto a race staged from T-17's
  fixtures (the cell needs a rival orbit leftover) and adds the Tracking Station step to
  T-24's RACE-2 (`LoadGame scene=trackstation`, the rival map objects present and guarded).
- **Size:** S. **Depends on:** R3W-18, R3W-19, T-17, T-19, T-48 (the race overlay RACE-11
  is staged from). **PC:** yes.
- **Risk:** low.

- **As built** (branch `mp/r3w-19-whose-ghost`, one pull request with R3W-19):
  - The lane is driven from `Update` in every frame (the map vessels keep their own 0.25 s step) and follows
    `RaceRuntime.Current`, as in flight: a race session comes up after the scene's `Start`. It has the flight lane's
    open queue and opens a flight the same way.
  - Stock lists a loaded vessel only when told, so a step that built one refreshes the station's list.
  - Stock flies a ship by its place in the live list. `RemoveAllGhostVesselsBeforeStockFly` took out the own ghosts
    only, so with a rival in front the Tracking Station's Fly and the alarm's jump would have flown another ship; it now
    takes every lane's.
  - Clicking a rival lets go of an own ghost that was selected.
  - The cell shows any flight of a scratch cache, not an orbit leftover: leftovers come with R3W-11, RACE-11 and
    RACE-2's Tracking Station step with their own tasks (T-36, T-24).

### R3W-21 Missing parts

- **Change:** the strip itself is built (R3W-04, 2026-12-22): a part this install lacks keeps its
  place and loses its name and modules, and a kerbal on EVA stays, so R5's dresser sees a DLC suit's
  kerbal (OV-56, DC-048). `RivalFlight.MissingParts` holds the distinct names (2026-12-22), and the
  loader writes one line for a flight that has any
  (`[RivalLane] Missing parts: player=... rec=... count=N names=...`, ten names at most). The ghost
  builder therefore never warns per part for a rival.
- **Proof:** xUnit: the names reach the flight; live,
  RACE-10's `logContract` pins the `[RivalLane] Missing parts:` line and the absence of a
  `ResolveAvailablePart failed` WRN against T-47's unknown-part rival (each literal with a
  source-sync cell).
- **Registers:** none (the R4 / R6 note reads `MissingParts` later; the summary line above
  is its first production reader, so the ratchet does not move).
- **Size:** S (a few lines since R3W-04). **Depends on:** R3W-04. **PC:** yes (log check).
- **Risk:** low; a missing part may leave a floating child; acceptable for a ghost.

### R3W-22 Removal and replacement at scene load

- **Change:** none in code beyond R3W-05 and R3W-08 if they hold: the store is rebuilt from
  the applied standing at every scene ready, so a recording the latest standing no longer
  names is gone with its ghost, its leftover and its flags. This task adds the tests and
  makes an import (R3E-18, run from R3E-17's `RaceSyncDriver.Tick`) during a flight leave
  the lane untouched (log one line "rival store changes wait for the next scene").
- **Proof:** xUnit `RivalStoreReplaceTests`: standing seq 5 then seq 6 without one id; the
  id is absent after the next `SceneReady`; the lane list is unchanged until then.
- **Registers:** none.
- **Size:** S. **Depends on:** R3W-09, R3E-18 (the live import). **PC:** no.
- **Risk:** low.

- **As built:** no code, as expected: a store never changes and a scene keeps the one it took. The proof is
  `RaceRuntimeTests.ANewerStandingWithoutAFlight_ReplacesTheStoreAtTheNextScene`. No line of its own is logged: the import
  says `rival's standing applied`, and the next scene's `built` line says what is there.

### R3W-23 Rival flag records

- **Change:** new `RaceWorld/RivalFlags.cs` data half: a `RivalFlagRecord` (player id,
  recording id, site name, placed by, plaque text, flag URL, body, lat, lon, alt, rotation,
  fromUT, untilUT). Source: `Standing.Flags`, the `FLAGS` block written and parsed by R3E-14
  (`F { recordingId site placedBy plaque flagUrl body lat lon alt rot ut pickupUT }`,
  OV-36, see 9.1): `fromUT` is the row's `ut`, `untilUT` the row's `pickupUT` (computed by
  the exporter from its own model; empty means standing, mapped like an open leftover). No
  pick-up matching on this side and no trajectory open. A flag inside a launch area is not
  created (`SiteRow.LaunchAreas` through `LaunchAreaGeometry.Contains`, as in R3W-12). A
  missing local texture falls back to the default flag.
- **Proof:** xUnit `RivalFlagRecordTests`: `pickupUT` ends the window, an empty one stays
  open; launch area drops the flag; unknown texture falls back.
- **Live:** in-game cell `RaceRivalLane.RivalFlagRecordsFromStanding`: writes a standing with
  one `FLAGS` row at the scratch cache (`StandingCodec.Write`), reads it back, builds the
  records through every member this task adds, and asserts the window from `pickupUT` and
  that a flag on the home pad is dropped. So the data half is its own pull request (ratchet,
  section 4 intro); no merge with R3W-24.
- **Registers:** none.
- **Size:** S. **Depends on:** R3W-05, R3W-12, R3E-14 (`FLAGS`). **PC:** yes (one run of the
  cell).
- **Risk:** low; the block and its pick-up UT are R3E-14's (9.1).
- **As built** (branch `mp/r3w-23-rival-flags`, one pull request with R3W-11, R3W-12, R3W-24 and R3W-25):
  `RaceWorld/RivalFlag.cs`, read in `RivalStore.Add` into `RivalStore.Flags`. Also dropped: a body this install lacks and an
  impossible latitude, each counted in the `built` line. 300 a rival. The texts are cleaned by `RaceText.Clean` at stock's own
  lengths (name 64, plaque 1000), and the plaque ends with `Planted by <kerbal>`, `Player: <player>` and the date in the
  race's calendar (owner, 2026-12-23): stock's dialog has no place for them. The export takes the date off that Parsek
  writes behind the text in the planter's own game (`FlagEvent.TypedPlaque`), so it is not there twice. The picture is looked up when the flag is drawn, not here.

### R3W-24 Plaque replicas in flight

- **Change:** `RivalFlags` live half: per flag inside its window and within a draw radius of
  the active vessel, a GameObject with the flag model and the texture R3W-23 resolved (the
  rival's `flagUrl` when this install has that texture, else the default flag), parented to
  the body transform so the floating origin moves
  it, with a trigger collider on a layer vessels do not collide with, used only for the
  click raycast. No ProtoVessel, no `FlagSite`, no entry in `flightState`. Created and
  destroyed by `ParsekFlightRivalLane` at 0.25 s ticks; destroyed in `Dispose`. The model is an
  ordinary ghost clone of the stock `flag` part, painted by the code that already paints flag
  textures on ghosts (`GhostVisualBuilder.FlagDecals.cs`): stock's own `FlagSite.CreateFlag`
  instantiates `PartLoader.getPartInfoByName("flag").partPrefab` (decompiled, KSP 1.12.5), so the
  part does have a model. The code comment above `GhostVisualBuilder.SpawnFlagVessel` that says
  otherwise is wrong, and OV-55's `FlagDecalBackground` build is dropped with it.
  **Changed by S7 (2026-12-23):** the ghost clone lies folded on the ground. The model is the part's own
  children, posed by the end of stock's planting animation (r0-spikes S7 has the steps), and it carries no
  collider: the click is the pointer's ray against its box, within 50 m, at least 24 px wide.
- **Proof:** in-game `RaceRivalLane.RivalFlagIsNotAVessel`: vessel count unchanged, no
  `FlagSite` part, saved game has no flag vessel, a kerbal walks through it. The
  `SetSpawnFlagOverrideForTesting` counter stays 0 across the whole category.
- **Registers:** `design-gui-inventory.md` (world object, not a window); CHANGELOG entry.
- **Size:** M. **Depends on:** R3W-23, spike S7. **PC:** yes.
- **Risk:** low to medium; a clone of a stock prefab, stripped of its modules like every ghost.
- **As built:** `RaceWorld/RivalFlags.cs`, driven by `ParsekFlightRivalLane.TickPlaques`. Drawn from 2.5 km, dropped at 2.7 km,
  one built per tick, at most 40 at once. The planets outlive the scene, so `Dispose` takes their children away.

### R3W-25 Reading a rival plaque

- **Change:** a click on the replica's trigger (within the click range S7 decides) opens the stock
  plaque dialog with the rival's site name, placer and text, through the entry point S7 finds.
  **S7 passed (2026-12-23): no popup.** The dialog reads text tags, so the rival's text goes in without them.
  Expected from the decompile: `FlagPlaqueDialog.Spawn(siteName, plaqueText, onDismiss)` shows
  exactly the strings it is given, and stock's own caller sets a control lock before it and clears
  it on dismiss, so the rival's click does the same. The popup below is then not needed; S7
  confirms by eye. Logged once per open. If S7 shows the stock plaque window cannot show a rival's
  text, the same click opens one small stock-styled `PopupDialog` with the plaque text instead
  (question 10.1, owner, 2026-11-15). That popup is a new-window exception of its own (README rule
  8), so this task then also adds it to the list "The other owner-ruled exceptions" in
  `.claude/CLAUDE.md` (then `cp .claude/CLAUDE.md AGENTS.md`), with the full ruling in
  `docs/dev/design-gui-inventory.md` section 8; when S7 passes, no popup is built and nothing is
  added.
- **Proof:** in-game `RaceRivalLane.RivalPlaqueOpensStockDialog` (the dialog's GameObject
  exists with the supplied text), plus the owner's look.
- **Registers:** `design-gui-inventory.md` (a stock dialog reused, no new surface; or, if
  S7 fails, the popup as a new dialog); with the popup only, `.claude/CLAUDE.md` +
  `AGENTS.md`.
- **Size:** S (S to M with the popup). **Depends on:** R3W-24, spike S7. **PC:** yes.
- **Risk:** medium; S7 decides which of the two is built.
- **As built:** a left or a right click (stock's own plaque is behind a right click), released within 5 pixels of
  where it was pressed, with nothing solid before the flag, no window under the pointer, and not on the map or in
  the pause menu. The dialog and its lock end with the lane.

### R3W-26 Watching a live rival ghost (optional)

Deferred with P3b: planned work, built when watching a rival flight is scheduled (with the
camera half of R4-11 and R5-06). The first race build shows rivals on the map, in the
Tracking Station and as ghosts nearby, without the Watch camera.

- **Change:** with P3b's lane-qualified target, `ParsekFlightRivalLane` exposes its engine,
  list and index to the watch controller; the rival policy gains its watch query here (R3W-06 as
  built has none), which reads the target, and the rule that a watched ghost is left before it is
  destroyed. Entry point: `TryWatchRivalFlight` on R1-08's `RaceRuntime` facade, called by the
  map watch menu answer of R3W-19 and by R4-11's board cell, which this task turns into a click
  target. Both the method and the click land here; R4-11 ships only the hover, with no stub
  (2026-12-22). Watching
  ends when the ghost completes (the policy asks the controller to exit). No watch of a
  past flight.
- **Proof:** xUnit on the policy's exit; in-game `RaceRivalLane.WatchRivalGhost`.
- **Registers:** todo; CHANGELOG.
- **Size:** M. **Depends on:** P3b-04, R3W-19 (not on R4-11; R4-11's camera half waits on
  this task instead). **PC:** yes.
- **Risk:** medium; the watch controller is shared with the own lane.

### R3W-27 Grep gates: rival store names and the loader boundary

- **Change:** one script in the `GrepAuditTests` family with an allowlist and a managed
  fallback, on R1-06's shared race scanner: `scripts/grep-audit-rival-store.ps1`. The names
  it guards are derived from the rival store's files (every type declared in
  `RaceWorld/RivalStore.cs`, `RivalFlight.cs` and `RivalFlags.cs`, read from those files),
  so a new store type is covered without an edit (OV-13); they appear only in the files of
  `scripts/rival-store-allowlist.txt`: the RaceWorld lane files, the two `*RivalLane.cs`
  controllers, the board / window files R4 adds and the race in-game test files under
  `Source/Parsek/InGameTests/` (the `RaceRivalLane*` cells and `RivalScratchCache` name the
  store's types). Comment-stripped scan.
  The loader boundary is not a second script (OV-12): R1-06's "`Recording` types only in
  the loader" arch cell owns the rule and reads `scripts/race-loader-files-allowlist.txt`;
  this task owns the rival loader entries there (`RaceWorld/RivalFlightLoader.cs`,
  `RaceWorld/RivalFlightLoader.Payload.cs`, which R3W-03 and R3W-04 add as they land) and
  checks that the only other RaceWorld file listed is `RaceWorld/RivalFlight.cs` (R3W-02's
  entry, for the interface's member types). The recorder ban lives once, in R1-06's
  `race-no-recorder`.
- **Proof:** `GrepAuditTests.GrepAudit_RivalStore*`, mutation check (add a name in a
  non-listed file: red; add a type to `RivalStore.cs` and use it outside: red); R1-06's
  arch cell reds on a planted `Recording` type in a non-loader RaceWorld file.
- **Registers:** `scripts/rival-store-allowlist.txt`; the rival entries of
  `scripts/race-loader-files-allowlist.txt`; CLAUDE.md grep-gate list if it names them.
- **Size:** S. **Depends on:** R3W-05, R1-06. **PC:** no.
- **Risk:** low.
- **As built** (R3W-08's pull request): no script. Like R1-24's reader table it is a managed gate alone,
  `GrepAuditTests.RivalStore_*` on R1-06's lexer, over every file of `Source/Parsek`; a second copy in
  PowerShell would only be a thing to keep in step. The names come from `RivalStore.cs`, `RivalFlight.cs`
  and `RivalLaneFrame.cs` (R3W-07 as built; there is no `RivalFlags.cs`): R3W-23 adds its flag file to
  `RivalStoreFiles`. A line of the list may end in `*` (the `RaceRivalLane.*` cells). A line no file needs
  is red. `RivalLoaderFiles_AreTheseFour` pins the loader list.

### R3W-28 Source gate: what the rival lane never calls

- **Change:** xUnit `RivalLaneWiringGateTests`, comment-stripped source reads of
  `RivalPlaybackPolicy.cs`, `RivalLaneFrame.cs`, `RivalMapPresence.cs`, `RivalFlags.cs`,
  `ParsekFlightRivalLane.cs` and `ParsekTrackingStationRivalLane.cs`: none names
  `VesselSpawner`, `SpawnVesselOrChainTip`, `TryRetireEndedFlightAtKsc`, `heldGhosts`,
  `pendingSpawn`, `spawnFailures`, `GhostCommNetManager`, `DriveGhostCommNet`,
  `CheckPendingMapVessels`, `CoastLineEndGhost`, `SetLoopUnits`, `Reaim`, `PlaybackScopeTracker`,
  `RemovedReplayFlags`, `Ledger`, `GameStateRecorder`, `CommittedRecording`, nor the static
  caches keyed by bare recording id (OV-50, playback 9.6): the tail-lift plan caches
  (`ParsekFlight.cs:1126-1135`), `s_previewRecordingForTailLift`, `SectionAnnotationStore`,
  `RenderSessionState`; the flight lane's `FrameContext` sets `activeReFlyMarker = null`;
  `ResolveChainNextIndex` is assigned null. Lands as soon as the files exist (with R3W-09)
  and grows with them. The id rule this rests on: playback 9.6 finds those caches safe while
  a rival trajectory never reaches them (flattened, no tail lift); R3W-04 leaves no
  Relative section in a rival flight (`RivalFlightFlattenTests` pins it), so the lane must
  not reach them by name either, and this gate pins that. Rival ids are not assumed to
  differ from own ids.
- **Proof:** the gate itself with a mutation check per name group.
- **Registers:** none.
- **Size:** S. **Depends on:** R3W-09. **PC:** no.
- **Risk:** low.
- **As built** (branch `mp/r3w-28-rival-lane-gates`): `RivalLaneWiringGateTests` over the three files that exist,
  with `RecordingStore` and `IsGhostHeld` added to the names; a file named like the lane's that the list does
  not hold is red, so R3W-16, R3W-18 and R3W-24 must join theirs. The shared positioner does ask for a
  tail lift by the rival's playback id, which names the player too: it finds no own recording, and stores nothing
  (`CacheInactiveTailLiftPlanIfStable` keeps no `recording-missing`); since 2026-12-29 the rivals' lane asks
  `RivalGroundLift` instead (todo MP-RIVAL-TAIL-LIFT).

### R3W-29 Headless byte-identity test

- **Change:** xUnit `RivalIsolationByteIdentityTests` (`[Collection("Sequential")]`), the
  one isolation byte-identity test (OV-20; T-23 is dropped into it): one race-save state
  (T-01's `SaveWriterDriver` plus the race mark) loaded twice through the scenario load
  path, once with an empty rival cache and once with a populated one (`RivalCacheBuilder`
  over T-16's `rival-station` content: three rivals, flights, leftovers, flags, an orbiting
  station); `RaceRuntime.SceneReady` is called in both; then the ledger walk
  (`LedgerOrchestrator` recalculation over the headless seam the ledger tests use) and the
  save writers run through the driver; the pools, the action list and the two saved PARSEK
  nodes are compared byte for byte. T-23's flag case: a third case adds rival flag events
  and asserts no flag vessel is planned and none reaches the flight-state writer.
- **Proof:** the test; a mutation (write one rival id into a store) must red it; a log
  capture of the rival store's `built` line proves the full case was really full
  (anti-vacuity).
- **Registers:** none.
- **Size:** M. **Depends on:** R3W-08, R3W-11, R3W-23, T-01, T-16. **PC:** no.
- **Risk:** low; it can only see what a headless run reaches, which is why R3W-30 and
  T-27's RACE-4 exist.
- **As built** (branch `mp/r3w-23-rival-flags`): `Race/RivalIsolationByteIdentityTests`, over `SaveWriterDriver`'s state, with the
  rivals of the committed folders `rival-station` and `three-rivals`. Every file of every rival is opened and played
  over at the start, middle and end of each flight before the walk and the save. Compared: the save's node, every file of the
  save folder, the pools and the ids of the effective recordings and rows; the rivals' own files stay as they were too. A second
  case is a rival whose flights carry the ids of the player's own (a copied save), and the last one puts a rival's
  flight among the own ones and must be seen. The flags' case is inside the first: the seam that plants a flag is never called.

### R3W-30 In-game isolation category

- **Change:** the in-game isolation cells are this slice's (OV-21), split by scene because a
  host lane runs one batch in one scene (OV-09). Category `RaceRivalIsolation` (FLIGHT,
  hosted by T-35's RACE-10):
  - `RivalSoiCrossingChangesNothing` and `RivalLandingChangesNothing`: snapshot
    `ProgressTracking` nodes, the ledger action count, the game-state event count, contract
    states and funds / science / reputation; warp a rival ghost and its map vessel across an
    SOI and onto a surface; compare;
  - `RivalIsNotACommNetNode`: no `CommNetNode` for any rival map vessel or ghost;
  - `RivalFlagIsNotAVessel` (shared with R3W-24);
  - `RivalLeftoverHasNoColliders`: no non-trigger collider under a rival ghost root;
  - `RivalMapVesselStrippedAtSave`;
  - `RivalIconFollowsThePose`: a rival's icon on the ground and in the air sits on its pose
    (R3W-33) and changes nothing the snapshot above holds;
  - `FrozenRaceShowsRivals`: with R1-25's freeze probe answering "rewatch", the lane draws from
    the cache and no file under `Parsek/Race/` changes.
  Category `RaceRivalIsolationTrackingStation` (TRACKSTATION, hosted by T-36's RACE-11): the
  Tracking Station runs of `RivalIsNotACommNetNode` (map vessels) and
  `RivalMapVesselStrippedAtSave`. T-26 keeps only its seam assertions.
- **Proof:** the categories; results in `parsek-test-results.txt`.
- **Registers:** lane catalog regen; once T-35 and T-36 have landed, the RACE-10 and RACE-11 batch
  tallies re-pinned in the same change (`CommittedBatchTallySourceSyncTests`).
- **Size:** M. **Depends on:** R3W-18, R3W-20 (the TS cells), R3W-24. **PC:** yes.
- **Risk:** medium; stock progress events can lag a frame, so each test waits a fixed
  settle window and says so.
- **As built** (branch `mp/r3w-23-rival-flags`): category `RaceRivalIsolation` with `RivalSoiCrossingChangesNothing`,
  `RivalLandingChangesNothing` (both also ask at every date that the map vessel is no node of the network) and
  `FrozenRaceShowsRivals`. The others are not written twice; the cells that hold them already:
  - `RivalFlagIsNotAVessel` is in `RaceRivalLane` (R3W-24);
  - no working collider under a rival's ghost: `RaceRivalLane.RivalFlightPlaysAsGhost`;
  - not in the save: `RaceRivalLane.RivalMapVesselIsGuarded`, and in the Tracking Station
    `RaceRivalLaneTrackingStation.TrackingStationListsARival`, so there is no `RaceRivalIsolationTrackingStation`;
  - the icon sits on its pose: `RaceRivalLane.LandedMapVesselIsInert` and the two leftover cells.

### R3W-31 Whole-save harness lane

Dropped: replaced by T-27 (OV-05).

### R3W-32 Per-frame cost check

- **Change:** `ParsekFlightRivalLane` logs one rate-limited line per 10 s of game play:
  entries, live ghosts, opens, budget refusals, and the lane's `Tick` time in ms. An
  in-game test `RaceRivalLane.RivalLaneFrameCost` with three rivals of 200 flights each
  (T-47's scale folder, hosted by RACE-10) asserts the median tick under a bound written down
  BEFORE the first run, from S11's measured cost per ghost (PC review I6: a limit taken from the
  first run passes whatever that run costs); a run may only lower it; the frame cost with real sync
  clients running stays on the owner list.
- **Proof:** the test and the log line.
- **Registers:** none.
- **Size:** S. **Depends on:** R3W-14; soft: T-47 (the scale folder). **PC:** yes.
- **Risk:** low.

- **As built** (branch `mp/r3w-32-lane-cost`):
  - `RivalLaneCost` sums the lane's `Tick` over ten seconds of real time; the line has the mean and the longest frame.
    The placement again in `LateUpdate` and before the camera draws is not in it.
  - The cell needs no fixture: three rivals each share the loaded save's missions, 816 flights on H15's save. T-47's
    scale folder stays useful for a committed race and is not waited for.
  - Limit of the median frame, written on 2026-12-23 before any run: 1 ms for the bookkeeping and 0.5 ms a standing
    ghost (S11's dearest step was 0.44 ms, for a 73-part ship near the player).
  - First run (2026-12-23, H15's save, the PC at 92 to 98 % of its processor): 1.746 ms with 24 rival ghosts and 218
    open flights. The lane was still opening flights: one second without a change was no sign of rest on a busy PC. The
    cell now also waits until `RivalOpenQueue.Idle`. The limit is not lowered from that run.
  - Second run (2026-12-23, the same save, the lane at rest): 0.954 ms with 24 rival ghosts and 300 open flights, 1.64 ms
    at the 99th percentile, the PC at 36 to 40 %. Few own ghosts stood that time (4, against 247). The limit stays.

### R3W-33 A foreign lane's ghost gives its own map pose

New 2026-12-22. Main places every ghost map icon each frame (`Controllers/GhostIconPlacementPass.cs`):
the stock conic icon in space, otherwise the recorded position (`GhostIconMode.Placed`), so an own
ghost has one icon from the pad to the landing. The pass reads the pose from the committed
recording of the pid, and `ResolvePose` answers `Refused` when there is none, which is always so
for a rival. A rival landed on Duna would have no icon at all.

- **Change:** on `GhostMapVessels` (module Ghost, beside the foreign owner map of P3-03), a pose
  provider slot for foreign owners: `RegisterForeignPoseProvider(IForeignGhostPose)` /
  `Unregister...`, and `TryGetForeignPose(uint pid, double ut, out ForeignGhostPose pose)` with
  `{ body, body-relative position, sample UT, kind (before start, recorded, tail, ended) }`.
  `GhostIconPlacementPass.ResolvePose` asks it first for a pid with a foreign owner and turns the
  answer into the same `PoseResolution` an own recording gives, so the mode decision, the placed
  writer and the flicker rules are main's, unchanged. `GhostMapSituationPolicy` needs no edit: it
  reads the pass's pose. No provider and no foreign owner (single player): one dictionary miss,
  nothing else. The names are neutral; no race type is named.
  `BuildLanded` (R3W-17): with a placed pose an ordinary orbit-built map vessel may serve a landed
  leftover too, and `BuildLanded`'s `landed = True` makes the situation policy log a warning
  ("seen with a surface state"). This task decides: either `BuildLanded` stays and writes no
  surface state, or it is deleted with its tests. It changes R3W-17's cell either way: the
  situation is FLYING or SUB_ORBITAL, never LANDED.
- **Proof:** xUnit on `ResolvePose`'s foreign branch through a fake provider (before start, on the
  pad, in the air, in orbit, landed, ended; a foreign pid without a provider keeps today's
  answer; an own pid never asks the provider). In-game `ForeignPoseIsDrawn`, category
  `GhostMap` (FLIGHT, on S1.6: it needs no race save, README rule 7): a map
  vessel under a foreign owner with a fixed pose on the ground of the active body shows its icon
  there (`drawIcons` OBJ, position within the grid tolerance of `InGameFixtureMath`), and none
  after the provider answers "ended"; `LandedMapVesselIsInert` with the new assertion.
- **Registers:** `scripts/arch/lifetimes.toml` (`scene`, with the slot's clear at scene exit) and
  the reset allowlist if the reset audit asks; `design-gui-inventory.md`: the ghost icon row says
  "own and foreign ghosts".
- **Size:** S-M. **Depends on:** P3-05, R3W-17 (both merged). **PC:** yes (the two cells).
- **Risk:** medium; it edits a pass that runs every frame for every own ghost, so the own path is
  proven unchanged by its existing suites.
- **As built (2026-12-22, #3413, merged):** the choice left open above is made: `BuildLanded` is
  deleted with its helpers and its tests. Stock `ProtoVessel.Load` idles the orbit driver of a
  LANDED vessel and `VesselPrecalculate.SetLandedPosRot` puts it back at its own latitude and
  longitude every tick, so a pose given from outside would not hold. One slot on `GhostMapVessels`:
  `IForeignGhostPose.TryGetPose(GhostMapVesselOwner owner, double ut, out ForeignGhostPose pose)`,
  called every frame, so it must not allocate. `RegisterForeignPoseProvider` returns the provider it
  replaced, `UnregisterForeignPoseProvider` frees the slot only for the provider that holds it, and
  `RemoveAllGhostVessels` clears it at scene teardown. The answer is `{ Kind, Body, BodyRelative,
  SampleUT }`, and the kinds are main's `GhostIconPoseKind`: `Recorded` places the icon at the pose,
  `Tail` keeps the icon and the line on the vessel's orbit, `BeforeStart` draws nothing, `PastEnd`
  ("ended") has no pose and leaves the icon on the conic, so the lane removes the vessel to hide it.
  A `Recorded` or `Tail` answer without a body or with a position that is not finite is a refusal,
  and so is a foreign pid with no provider, as before. `GhostIconPlacementPass.TryResolveForeignPose`
  is asked first in `ResolvePose`. xUnit `ForeignGhostPoseTests`. In-game
  `GhostMap.ForeignPoseIsDrawn` (new, so S1.6 and H44 are re-pinned to 29 cells) and the rebuilt
  `RaceRivalLane.LandedMapVesselIsInert`; neither has flown.

## 5. Parallel tracks

- Track A (data, headless): R3W-02, R3W-03, R3W-04, R3W-05, R3W-11 (data half), R3W-12,
  R3W-21, R3W-22, R3W-23. Files: `RaceWorld/RivalFlight*.cs`, `RivalStore.cs`,
  `RivalFlags.cs`, `Generators/RivalCacheBuilder.cs` (R3W-05).
- Track B (lane rules, headless): R3W-01 (after P2c-03), R3W-06, R3W-07, R3W-08. Files:
  `GhostPlaybackEvents.cs`, `GhostPlaybackEngine.Diagnostics.cs`, `RaceWorld/Rival*Policy`,
  `RivalLaneFrame.cs`, `RaceRuntime.cs` (R1-08's file). A and B run at the same time;
  R3W-08 waits for R3W-05 (track A) and R3W-06.
- Track C (composition): R3W-09, R3W-10, R3W-13, R3W-16 in that order, one agent; R3W-26
  last, deferred with P3b.
- Track D (map): R3W-33 now (no dependency left); R3W-18, R3W-19, R3W-20 after R3W-09; parallel to
  track C except for `ParsekFlightRivalLane.cs` (R3W-18 adds one tick call).
- Track E (A5): R3W-14 and R3W-15 in parallel to each other after R3W-09; R3W-15 after
  R5-03.
- Track F (flags): R3W-23 to R3W-25 after S7.
- Track G (gates): R3W-27 after R3W-05; R3W-28 with R3W-09; R3W-29, R3W-30 and R3W-32
  last.

Hot files that force an order:

- `ParsekFlight.cs`: R3W-09 (wiring, the only task in this slice that touches `Start`),
  R3W-16 (`OnGUI`). Only these two touch it.
- `ParsekFlightRivalLane.cs`: R3W-09, then R3W-10, R3W-13, R3W-16, R3W-18, R3W-24, R3W-26,
  R3W-32 each add a call; rebase in task order.
- `GhostPlaybackEngine` constructor (OV-48): P2c-02, P2c-04, P2a-02, R5-03 land before
  R3W-09, which builds the rival engine on their form; R3W-14 then adds its budget argument
  and updates both construction sites.
- `RecordingPlaybackCatalog.cs`: P2a-05 (creates it), then R3W-09 (adds `None`).
- `GhostMapVessels.cs` (OV-48): P3-02 to P3-05, then R3W-17, then R3W-33, then `ApplyOrbitStyle`
  (R5-04's specification, in R3W-18's pull request), then R3W-19.
- `ParsekTrackingStation.cs`: R3W-20 only.
- `GhostPlaybackEvents.cs`: R3W-01 only, after P2c-03.
- `scripts/arch/modules.toml`: R3W-02 (the `RaceWorld` registration) only. `test_archview.py`
  (the Core count and kernel list): R5-03 (`Core/PlaybackTrajectoryStyle.cs`), then R3W-14
  (`Core/PlaybackGhostBudget.cs`), after P7-01, P1-01 and P1-02.
- `GrepAuditTests.cs`: R3W-27 (one change).
- `scripts/race-loader-files-allowlist.txt`: created by R3W-02 or R1-06, whichever lands
  first; R3W-03, R3W-04 add their entries; R3W-27 owns them.
- `RivalFlightLoader*.cs`: R3W-03, R3W-04, R3W-11, R3W-21 in order.

## 6. Tests and proof

| Kind | Name pattern | Proves | Owner's PC |
|------|--------------|--------|------------|
| xUnit | `RivalFlightTests`, `RivalFlightLoaderHeaderTests`, `RivalFlightFlattenTests` | the fixed answers (no flags, no loop, no anchor); flattening; header without payload opens | no |
| xUnit | `RivalStoreBuildTests`, `RivalCacheBuilderTests`, `RivalStoreReplaceTests`, `RivalStoreLaunchAreaTests` | build from the cache with zero `.prec` / `.craft` opens; the fixture round-trips; removal; launch areas | no |
| xUnit | `RecordingPlaybackCatalogTests` (cells added by R3W-09) | `RecordingPlaybackCatalog.None` answers "none" to every lookup | no |
| xUnit | `RivalPlaybackPolicyTests`, `RivalLaneFrameTests`, `GhostPlaybackSkipReasonTests` | no spawn, no chain, no hold; flags never ask for a spawn; skip path fires no completion | no |
| xUnit | `RivalLeftoverTests` | orbit tail and endpoint hold inside the leftover window | no |
| xUnit | `PlaybackGhostBudgetTests`, `RivalStyleSourceTests`, `RivalMapPresenceDecideTests` | own ghosts never limited; one style per player with the `Ana: ` prefix; map decisions and the map create throttle | no |
| xUnit | `RivalLaneWiringGateTests`, `GrepAudit_RivalStore*` (plus R1-06's loader arch cell over the rival entries) | the left-out calls and bare-id caches stay left out; store names stay in their files; the loader boundary | no |
| xUnit | `RivalIsolationByteIdentityTests` | an empty and a full rival cache give the same ledger and save bytes; rival flags plan no flag vessel | no |
| In-game | `RaceRivalLane.*` (FLIGHT, host RACE-10) | the per-task cells that keep R3W-02 to R3W-08, R3W-17 and R3W-23 live; the ghost plays (R3W-09), lazy open, leftovers, map vessels guarded, labels, flags, plaque, watch, frame cost | yes |
| In-game | `RaceRivalLaneTrackingStation.*` (TRACKSTATION, host RACE-11) | the TS list holds the rival orbit leftover | yes |
| In-game | `RaceRivalIsolation.*` (FLIGHT, host RACE-10), `RaceRivalIsolationTrackingStation.*` (host RACE-11) | SOI and landing change nothing; no CommNet node; flag not a vessel; no colliders; stripped at save | yes |

Every in-game test skips (naming the context it needs) when that context is missing (a
race save with the fixture; for the scratch-cache cells of R3W-02 to R3W-07 and R3W-23, a
committed recording in the save), so single-player batches stay green. The host lanes are
T-35's RACE-10 (FLIGHT) and T-36's RACE-11 (TRACKSTATION). A category no committed spec pins
yet needs no batch-tally re-pin when a cell is added; T-35 and T-36 pin the tallies when they
land, and only after that does a new cell re-pin its host's tally in the same change. The
whole-save proof is T-27's RACE-4 (whole saved game identical
with and without rivals), which this slice's acceptance names (OV-05).

## 7. Gates and registrations

- **Architecture map:** a new file's module is the folder it is created in
  (`Source/Parsek/<Module>/<Name>.cs`); no `modules.toml` edit places it, and a file in the root of
  `Source/Parsek` reds the arch suite. `RaceWorld/` files take the rule R3W-02 adds with the
  module's first file (`RivalFlight.cs`); `Controllers/ParsekFlightRivalLane.cs` and
  `Controllers/ParsekTrackingStationRivalLane.cs` need nothing; `Core/PlaybackGhostBudget.cs` moves
  the Core count and kernel list in `test_archview.py` and the README count;
  `Core/PlaybackTrajectoryStyle.cs` is R5-03's. `RecordingPlaybackCatalog.None` stays in P2a-05's
  `Recording` file; the rival lane names it only from Controllers, so no RaceWorld file names it.
  The foreign pose slot (R3W-33) and the rival provider slot live in P3's Ghost file
  `GhostMapVessels.cs`.
- **Forbidden edges:** the three race module registrations (R1-03, R3W-02, R3E-02) add 15.4's
  lists. This slice must not add a `RaceWorld ->`
  edge to GameActions, Crew, Rewind, Missions, Logistics, SwitchIntent, Reaim, Timeline or
  RaceExport; the `Ghost` and `Controllers` edges it adds are allowed (Controllers ->
  RaceWorld is downward; RaceWorld -> Ghost is same layer). Layer pins re-pinned where a
  new same-layer pair appears (`scripts/arch/layer_pins.toml`).
- **Statics:** the plan adds none in RaceWorld (`RaceRuntime.Current` forwards to R1-08's
  one static on `RaceSession`). The rival provider slot R3W-19 adds on `GhostMapVessels` is
  tagged `scene` in `scripts/arch/lifetimes.toml` and written only through its own type's
  methods. `RecordingPlaybackCatalog.None` holds no state (tag it `process` only if
  `test_static_lifetimes` flags it, as P2a-05 does for `Own`).
- **Uncalled-method ratchet (A5):** every task is its own pull request and every member is
  live in it (section 4 intro): R3W-02 to R3W-08, R3W-17 and R3W-23 through their in-game
  cells (InGameTests is non-production, so its calls count; xUnit does not);
  `RecordingPlaybackCatalog.None` lands with R3W-09's rival engine; `ApplyOrbitStyle` lands
  in R3W-18's pull request; the show setter waits for R4-10; `TryWatchRivalFlight` lands with R3W-26.
- **Headless pins:** RaceWorld is not headless. Core additions must stay leak-free (Color is
  inert, `scripts/arch/facts.toml:22`).
- **Grep gates:** R3W-27 (one new gate, `GrepAuditTests.RivalStore_*`, on R1-06's lexer;
  the rival entries of R1-06's loader allowlist), the existing GUI mock write-set gate
  untouched.
- **Save format:** no change. Nothing of this slice is written into the save; R3W-29 and
  T-27's RACE-4 prove it. The new enum member is runtime only.
- **GUI gates:** no new window, tab or overlay. `design-gui-inventory.md` gets: the rival
  refusal screen message (R3W-19), the label kind (R3W-16), the plaque dialog reuse
  (R3W-25). No `UiSurface` key.
- **Harness:** the four new in-game categories (`RaceRivalLane`,
  `RaceRivalLaneTrackingStation`, `RaceRivalIsolation`,
  `RaceRivalIsolationTrackingStation`) need `python harness/tools/lane_catalog.py`; their
  host lanes are T-35's RACE-10 and T-36's RACE-11, so after they land each new test re-pins its
  host's batch tally in the same change. No spec is added by this slice.
- **Docs:** CHANGELOG entry opened at R3W-09 and edited by R3W-11, R3W-18, R3W-24, R3W-26;
  todo entries per task; CLAUDE.md "Key source files" gains one line for the rival lane
  files (with `cp .claude/CLAUDE.md AGENTS.md`). The "zero `Recording` references" claim of
  9.8 is corrected by P2a-02 (DC-133), not here.

## 8. Risks

- **Two engines, one scene.** A missed host field after P2b would let the lanes overwrite
  each other's positions. Noticed by: R3W-09's in-game test plus every flight lane passing with
  a race save loaded; a log line per lane with its entry count.
- **Engine reads before activation.** If a later engine change reads trajectory data for
  skipped entries, unopened rival flights read as empty. Noticed by: `RivalFlight` returns
  empty lists, never null, and `RivalLaneFrameTests` pins the skip.
- **Widened end and the in-range path.** If the in-range dispatch past the last point does
  something other than the two static helpers say, leftovers jump. Noticed by: the two
  leftover in-game tests.
- **Map vessels on the ground in physics range.** Relies on the zeroed load ranges and the refused
  `Vessel.Load` (`GhostMapLoadPolicy`). Noticed by: `LandedMapVesselIsInert`.
- **Stock walks over the vessel list.** A walk the guard set does not cover could count a
  rival map vessel (progress, contracts). Noticed by: `RaceRivalIsolation` and T-27's
  whole-save lane RACE-4.
- **Frame cost with hundreds of flights.** The engine walks every entry each frame.
  Noticed by: R3W-32's measured bound; if exceeded, the list is cut to flights whose
  window intersects the scene's plausible clock range and rebuilt on a warp jump.
- **Log noise.** Per-part warnings for missing parts; per-frame skip traces. Mitigated by
  R3W-21 and by the rate-limited summary of R3W-32; checked by the log validator in the
  in-game runs.

## 9. Corrections and gaps

1. **Flags are inside the trajectory file only.** The standing says so (design 6.1, "Flags
   are inside the recordings"), and `TrajectorySidecarBinary.cs:316` reads them there. But
   7.6 and 15.13 forbid opening payload at store build, and 7.7 shows a flag from its plant
   date anywhere. The plan assumes an additive `FLAGS` block in the standing (site, placer,
   text, URL, body, position, rotation, ut, and the pick-up ut when known), written by the
   export slice and parsed by the codec slice. Fallback: a budgeted open of each past
   flight's trajectory at scene ready, one per frame. Settled: R3E-14 adds `FLAGS` as an
   additive block with `pickupUT` and R3W-23 reads it; no fallback is planned (OV-36).
2. **"Built from the standing alone" is not enough for leftovers.** End position, terminal
   orbit, endpoint body, terminal state and the debris flag are not in `RECORDINGS`; they
   are in the tree file (`RecordingTreeRecordCodec.cs:16-70`, :387). The plan reads the
   trees' small cfg files at store build and never a `.prec` or `.craft`; the "no payload
   opened" test is scoped to those two suffixes. Settled: R3E-02 exports the tree in the
   production `RecordingTree` node shape with the terminal and endpoint keys, and R3W-03
   loads it with the production reader; one key list is agreed in R3E-02's PR (OV-35).
3. **No vessel type for map icons.** The tree file has none and `ResolveVesselType` reads
   `VesselSnapshot` (`GhostMapPresence.ProtoVesselLifecycle.cs:2038`), which a rival never
   shares. The plan reads it from the ghost snapshot once opened and uses `Ship` before;
   an additive `vtype` on `LEFTOVERS` rows would make leftover icons right at scene load.
   Settled: R3E-14 adds `vtype` to `LEFTOVERS` rows; R3W-11 reads it onto the header and
   R3W-18 uses it (OV-36).
4. **The P3 primitive is orbit-only** (`BuildGhostProtoVesselNode`, :1903). Landed
   leftovers in map view and the TS need a landed variant; the design is silent. R3W-17. Turned
   around 2026-12-22: the orbit build with a placed pose serves them (R3W-33).
5. (Withdrawn 2026-12-22, see item 18.) **The flag part has no mesh file** (comment in
   `GhostVisualBuilder.cs` near `SpawnFlagVessel`, :1803), so "the stock flag model" is not a
   prefab clone. S7 must also say how to build the replica's model. Settled: the replica is built
   through `FlagDecalBackground` at runtime, as the code builds flag meshes
   (`GhostVisualBuilder.cs:1800-1801`), and S7 tests that build (OV-55).
6. **The catalog interface shape.** If P2a's `IPlaybackCatalog` returns `RecordingTree`,
   `RivalCatalog.cs` must name a `Recording` type outside the loader. The plan asks P2a for
   a neutral return (or a bool and an id), else `RivalCatalog.cs` joins the loader
   allowlist. Settled: `IPlaybackCatalog` stays in `Recording` and returns `Recording` /
   `RecordingTree`; there is no `RivalCatalog`; the rival engine gets the empty
   `RecordingPlaybackCatalog.None`, added by R3W-09 with its first caller (OV-47, DC-111).
7. **"Hold mode" needs no engine mode.** The engine already holds the last pose when the
   end extends (`GhostPlaybackEngine.Completion.cs:513-517`) and plays an orbit tail after
   the last point (`SectionPositioning.cs:637-671`), while a held completed ghost is not
   repositioned. The plan widens `EndUT` and appends a tail in the loader. An empty
   `untilUT` maps to a finite named horizon.
8. **CLAUDE.md says the engine has zero `Recording` references.** It reads
   `RecordingStore.CommittedTrees` and `PendingTreeSlot`
   (`GhostPlaybackEngine.SectionPositioning.cs:354-371`). P2a removes it; the plan
   corrects the sentence when the lane files are added. Settled: P2a-02, the change that
   removes the reads, rewrites the sentence (DC-133); this slice does not.
9. **Lazy load is unstated against the engine's order.** The engine reads `Points` before
   activation (`GhostPlaybackEngine.cs:472-476`). The plan skips unopened entries from the
   host with a new neutral reason (R3W-01); `PlaybackDisabled` is avoided because its skip
   fires the hidden completion.
10. **Missing parts flood the log.** One Warn per missing part
    (`GhostVisualBuilder.Parsing.cs:120`). The loader strips them first and logs once.
    Settled for kerbal EVA parts: the strip keeps every name
    `RaceLookTable.IsKerbalEvaPartName` accepts, so the dresser sees them (OV-56, DC-048).
11. **Colors are split between R3 and R5.** The brief puts style in this slice; the phase
    table puts colors on labels, icons and lines in R5. The plan builds the A5 seam and a
    grey placeholder; R5 fills the color. Settled: R5-03 owns `PlaybackTrajectoryStyle` and
    the engine argument, R5-04 and R5-05 the sites; R3W-15 is only the rival style source,
    grey until R5-07, and R5-03 lands first (OV-43, DC-118).
12. **The show toggle's setter has no R3 caller.** The window is R4, and the uncalled-method
    ratchet forbids an early setter. R3 reads `SHOW` only. Settled: the `SHOW` key is in
    R1-08's `RaceLocal` codec and the setter is R4-10's (OV-27).
13. **A custom rival flag texture is not shared.** `flagURL` is a path in the writer's
    install. The plan uses it when it resolves in this install (every stock flag does) and
    falls back to the default flag when it does not; the design says the same (7.7), so
    `flagUrl` stays in the `FLAGS` row.

Changed by the review of 2026-12-22 (the merged main read against this plan):

14. **Main owns every ghost map icon each frame** (`GhostIconPlacementPass`) and knows no rival:
    `ResolvePose` refuses a pid with no committed trajectory, so a landed rival on a body with an
    atmosphere has no icon at all. R3W-33 gives it the pose.
15. **An icon from pad to landing** replaces "nothing inside an atmosphere" (question 2).
16. **Playback rules that need a `Recording`** (coast bridges, held parts, the parent-anchored
    retire rule) pass a rival by. The loader covers what it can (R3W-04), a source gate lists the
    rest (R3W-02).
17. **"Whose ghost" has more sites than the three patches** (R3W-19).
18. **The flag part has a model** (R3W-24), and the stock dialog takes any text (R3W-25).
19. **A rival's flight inside a Mission Rewatch** is drawn like the player's other missions; the
    `[` and `]` keys never land on it, Watch and Focus answer "Not available while rewatching" and
    Set As Target is hidden for the visit, as for every ghost. No code beyond R1-25's freeze and
    the cell of R3W-19.
20. **The rival engine must not take the own host's `HistoricalNotReplayed` skip** (R3W-09).

## 10. Questions for the owner

1. **If the stock plaque dialog cannot show a rival's text (spike S7 fails), how does a
   player read a rival's plaque?** Options: (a) a small Parsek dialog with the plaque text,
   opened by the same click (a new dialog, needs a ruling like the Route History one);
   (b) the flag stands but cannot be read; (c) no rival flags in the first build.
   Recommendation: (a), sized as one stock-styled `PopupDialog`.
   Answered (owner, 2026-11-15): (a), one small popup, only if S7 shows the stock plaque
   window cannot show the text; it is the fourth new-window exception (README rule 8).
2. **Should a rival ghost flying inside an atmosphere show anything in the flight map
   view?** Own ghosts get a Parsek-drawn marker there; the design says none for rivals in
   the Tracking Station and is silent about flight. Options: (a) nothing, as in the TS;
   (b) the same marker as own ghosts, tinted later by R5. Recommendation: (a) in R3,
   revisit with R5.
   Assumed until the owner says otherwise: (a), no marker for a rival inside an atmosphere,
   as design 15.6 has it; this is one question with R5-05's condition (OV-58).
   Settled (2026-12-22): neither. The owner's ruling of 2026-11-15 already says rival ghosts show
   in flight, on the map and in the Tracking Station, with no exception for low flights, and main
   now gives every own ghost one icon from the pad to the landing. A rival gets the same, in the
   owner's name and color, on both maps (R3W-33, R3W-18, R3W-20); no path line inside an
   atmosphere in the first build.
3. **Should rival ghosts in flight carry a floating name label ("Ana - Kerbal X")?** Today
   only chain ghosts have one. Options: (a) yes, within the existing label range; (b) no
   label until R5. Recommendation: (a), so a player can tell whose ghost is beside them.
   Assumed until the owner says otherwise: (a) yes, with one prefix format (a designer
   choice, to be listed in design 13.B): `LabelPrefix = "<display name>: "`, so the
   floating label in flight reads `Ana - Kerbal X` and the map and Tracking Station name
   `Ghost: Ana - Kerbal X`. Merged with r5's label question (OV-45, OV-58).
   Answered (owner, 2026-11-15): (a), the owner's name and color on the label and the
   `Ghost: Ana - Kerbal X` name on the map and in the Tracking Station. Since 2026-12-23 all of them read `Ana: Kerbal X`.
