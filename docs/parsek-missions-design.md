# Parsek Missions - Design Document

*Design specification for the Missions subsystem: the abstraction layer above raw recordings, whole-mission looping, launch-window periodicity, and per-window interplanetary transfer re-aim.*

*Parsek is a KSP1 mod for time-rewind mission recording. Players fly missions, commit recordings to a timeline, rewind to earlier points, and see previously recorded missions play back as ghost vessels alongside new ones. This document specifies the Missions subsystem, which turns a tree of raw recordings into a named, selectable, loopable mission and replays it phase-locked to the live sky.*

**Status:** shipped. Mission abstraction + whole-mission looping (PR #958), launch-window periodicity / phase-locking (PR #963), zero-drift reschedule, mission/group name link (PR #977; folders saved by id since PR #3068, section 8), interplanetary transfer re-aim (PR #981 / #982), and destination-SOI arrival hold (PR #1024 / #1026 / #1030). The player-facing description (sections 1.2 and 9) is current to 2026-12-22 (Profile and Log at the right of the bar, caret under the number, Advanced-only loop grid).

**Out of scope:** logistics supply runs and supply routes are a DOWNSTREAM CONSUMER of this subsystem, not part of it (see `docs/parsek-logistics-supply-routes-design.md`; logistics depends on Missions, never the reverse). The recording / tree data model itself (forks, merges, branch points, the optimizer) is owned by `docs/parsek-flight-recorder-design.md` and `docs/parsek-recording-finalization-design.md`. Map and Tracking-Station ghost rendering is owned by `docs/parsek-ghost-trajectory-rendering-design.md`.

**Related docs:** `docs/dev/design-mission-abstractions.md` (the abstraction-hierarchy design note this consolidates), `docs/dev/design-mission-periodicity.md` (the periodicity design note this consolidates), `docs/dev/done/design-mission-tree.md` (the earlier mission-tree exploration), `docs/dev/done/plans/reaim-interplanetary-transfers.md` (the re-aim plan), `docs/dev/done/plans/mission-periodicity-phases.md`.

---

## 1. Introduction

A recording is a raw building block: one bounded trajectory plus events, scoped to a recording tree. A single flown mission produces many of them, structured as a directed graph (forks at controlled separations, merges at docks). Nothing in that raw graph says "this contiguous set of recordings is one logical, loopable unit." The Missions subsystem builds that missing middle layer so the unit is a defined, player-configurable thing.

The headline feature it enables: **loop a whole mission as one continuous repeating flight**, not a stutter of independently relaunching ghosts. A multi-leg, multi-branch mission (ascend, transfer, land, return) replays exactly as it was flown, then wraps as a unit, on a clock that can be **phase-locked to the live solar system** so each replay lines up with the sky (the orbit sits over the launch site, an interplanetary transfer reaches its target).

This document covers:

- The abstraction hierarchy (recording -> tree -> spine -> selection -> Mission).
- The Mission data model and its serialization.
- The Missions UI window.
- Mission-level looping over a shared span clock.
- Launch-window periodicity (phase-locking the relaunch).
- Interplanetary transfer re-aim and destination-SOI arrival alignment (high level; the deep math lives in the re-aim plan).
- Invariants, logging, tests, and the open gaps.

It deliberately does NOT cover logistics (the supply-run / supply-route layer above Missions), the recording / optimizer internals it consumes, or the map-rendering internals it drives.

### 1.1 What the player sees

| Situation | What happens |
|-----------|--------------|
| Commits a flown mission (a tree) | A default Mission (everything included) is auto-created, named after the tree's root group |
| Opens the Missions window (its first tab) | Each mission is a two-line bar (title, summary, `Profile` over `Log`, `Watch` over `Rewind`, a collapse caret under the index) over one row per physical vessel or EVA kerbal, indented by separation lineage, debris hidden |
| Double-clicks a ship row | Renames that ship everywhere (every row of it, its ghosts and the real vessel; the recordings keep the name they were recorded with); the mission keeps its name. EVA kerbal rows and another mission's rows refuse (owner ruling 2026-12-04) |
| Renames a mission | Only the mission and its folders change; no ship is renamed. The Timeline's Launch row reads `Launch: <Mission> (<Ship>)` while the two names differ |
| Unchecks a vessel or an interval (Advanced) | That part drops from the loop selection (start / end trim) |
| Toggles Loop on a Mission (Advanced) | The whole selected subtree replays together over its span and relaunches on a cadence |
| Loops a mission that docked on the ground | Each docked wait lasts about 10 s instead of as long as the player stayed, when the period is at least the shorter run (7.2); waits in orbit play as flown |
| Loops a celestial mission | The relaunch is phase-locked to the next launch window so the orbit / transfer lines up with the live sky |
| Loops an interplanetary mission | The heliocentric transfer is regenerated per launch window (re-aim) so it always intercepts the target; the arrival is held so the landing site recurs |
| Presses `Rewatch` (the mission's Watch button at the Space Center) | After a confirm, the mission's launch save loads in flight and the mission replays from its launch as ghosts, watch-only; leaving through the pause menu puts the save back exactly as it was (`docs/dev/design-mission-rewatch.md`). While a rewatch runs, every per-save edit in this window (Loop, period, include checkboxes, renames) is greyed, "Not available while rewatching" |
| Reads the period cell (Advanced) | A read-only value (`~6.4d`, or a range `~13d-19d` for a zero-drift schedule) when phase-locked or re-aimed, its basis (`Mun window`, `varies`, `Duna transfer`) in the hover; an editable interval plus a unit button otherwise |

### 1.2 Worked example (the drop-pod mission)

A mothership stack (controller M) carries a drop pod (controller D). At separation the recording graph forks: one branch continues as M (deorbit, recover), the other as D (transit, land). Debris shed by either rides along its parent leg.

```
#    Missions and vessels                                              Interact
1    Drop pod                          [  Warp to...  ] [Profile]    [  Watch  ]
v    Kerbin . 41m . Jebediah Kerman . Landed
                              Loop [x] every [30] [sec] [  Log  ]    [ Rewind  ]
[x]  \- M   Launch -> Decoupled (D) -> Recovered
[x]     \- D   Decoupled -> Landed                                   [Fly][Seal]
```

The bar's first line is the title, (Advanced) `Warp to...` and `Profile`; its second line is
the collapse caret under the index (`v` here: a down caret while the rows show, a right caret
while they are hidden), the summary, (Advanced) the `Loop ... every ...` row, and `Log` under
`Profile`. `Watch` and `Rewind` stack in the Interact column, one per line. Each vessel row carries an include
checkbox (Advanced); unchecking the pod (D) drops its stretch from the loop selection and greys
its row.

Turn Loop on with a period >= the span: one shared span clock sweeps `[earliest included start, latest included RECORDED end]` (a predicted fall is drawn past it but not timed, Section 7.2) and wraps as a unit. Each leg renders only while the clock is inside its own recorded window, so the multi-leg, multi-branch mission plays back exactly like the original flight, then restarts. Debris rides along.

---

## 2. Design Philosophy

1. **The Mission is a player-configured entity, not a machine-inferred one.** Earlier work tried to auto-detect loopable units from loop flags (`design-chain-auto-loop`); that detection is abandoned. The Mission selection IS the member set: no inference, no heuristics deciding what loops together.
2. **Read models are pure projections; recordings are never mutated.** Every derived structure (mission structure, through-line, composition, periodicity, loop units) is recomputed from the recording tree with no Unity calls, no shared mutable state, and no recording mutation. This makes them trivially unit-testable and keeps the immutable-recording rule intact.
3. **Boundaries fall between whole recordings, never mid-recording.** The atom is the post-optimizer recording. A selection is always a whole number of legs. The subsystem never operates on the recorder's raw in-flight buffer.
4. **Topology lives in one place (the tree DAG), expressed twice (Recordings tab and Missions tab).** Dock / undock are recorded entirely as `RecordingTree.BranchPoints`; the Missions window is a different VIEW of that same topology, not a second source of truth. No machine-generated Mission rows on dock.
5. **Looping reuses the span clock; periodicity only chooses WHEN.** Phase-locking and re-aim change the relaunch UT and (for interplanetary) regenerate the transfer geometry; they never change the recorded trajectory or the loop mechanics. Off / unsupported is byte-identical to plain looping.
6. **Fail closed to faithful.** Any unsupported geometry (moons that never line up again together, a flight past more than one planet, deep chains) leaves the mission on the faithful replay path, never half-applied. Periodicity that cannot align a given window still launches on cadence and shows the un-aligned state.
7. **Observable from the log alone.** Every store mutation, loop-unit build, phase-lock decision, and re-aim engagement logs its inputs and outputs so a KSP.log read reconstructs what looped, when, and why.

---

## 3. Terminology

| Term | Definition |
|------|------------|
| Mission | A persisted, named selection over ONE recording tree, plus loop settings. Stored as the SET of excluded interval keys, not as a frozen include list. `Mission.cs` |
| Mission tree | The committed branch topology a Mission projects over, scoped by `Recording.TreeId`. Always has at least one Mission. |
| Leg | One controlled (non-debris) recording, post-optimizer. The atom. Debris is excluded from the spine and rides along its parent at playback. |
| Node | A boundary point between two consecutive legs (including a path's start and end). NOT a recording. |
| Mission structure | The directed controlled-leg fork-tree (a DAG: forks split at controlled separations, same-tree Dock / Board merges join) derived from a tree. `MissionStructure.cs` |
| Through-line | The collapse of all legs of one continuous controlled vessel (env-split continuations + the vessel-continuation child at each branch) into one entry. `MissionThroughLine.cs` |
| Composition node / interval | A physical vessel during one structural interval (ends only when a controller separates), labelled "pod x1, probe x1, crew x3". The unit of interval-level start / end trim. `MissionComposition.cs` |
| Selection | The included set, DERIVED live from current topology as everything not excluded. Contiguous per path; choosing branches at each fork. |
| Loop unit | The span-clock descriptor a looping Mission compiles to: owner index + member indices + span + two cadences + optional schedules / re-aim plan. `LoopUnit` (`GhostPlaybackLogic.SpanClock.cs`) |
| Span clock | The single clock that sweeps a unit's whole span `[SpanStartUT, SpanEndUT]`, phased from `PhaseAnchorUT`, wrapping as a unit. `TryComputeSpanLoopUT` (`GhostPlaybackLogic.SpanClock.cs`) |
| Periodicity / P | The recurrence period at which the included config's celestial constraints all line up (best-fit within tolerance). The next faithful launch is the smallest `UT0 + k*P >= now`. `MissionPeriodicity.cs` |
| UT0 | The recorded launch UT = the trimmed mission's span start (earliest included member start). |
| Constraint | A phase requirement one included segment imposes: `Rotation(B)` (a surface segment must sit over its ground spot and connect to its inertial orbit) or `Orbital(C)` (an SOI entry must reach body C where C will be). |
| Re-aim | For cross-parent (interplanetary) missions where faithful recurrence is effectively centuries away, replacing the recorded heliocentric transfer with a per-window Lambert-solved transfer that intercepts the target every synodic window. `Source/Parsek/Reaim/` |
| Arrival hold | Loop-clock dead time inserted at the heliocentric-to-capture boundary so the in-SOI replay (and the deorbit) starts later in live time, aligning the landing-site rotation phase. The inverse of a loiter cut. The ship waits ON the first instant of the target planet's leg, at the edge of its sphere, and moves on with the planet, never on the Sun leg before it (`GhostPlaybackLogic.RecordedUTPastArrivalHold`, read by both copies of the clock). |
| Zero-drift schedule | A non-uniform relaunch schedule for drifting multi-constraint configs, anchored on the tightest constraint, so error never accumulates. `MissionPeriodicity.TryBuildRelaunchSchedule` |

Design-concept to implementation-class mapping (names diverge):

| Concept here | Class |
|--------------|-------|
| Mission | `Mission` (`Mission.cs`) |
| Mission store | `MissionStore` (`MissionStore.cs`) |
| Mission structure walk | `MissionStructureBuilder.Build` (`MissionStructure.cs`) |
| Through-line collapse | `MissionThroughLineBuilder.Build` (`MissionThroughLine.cs`) |
| Interval composition | `MissionCompositionBuilder.Build` (`MissionComposition.cs`) |
| Mission -> loop units adapter | `MissionLoopUnitBuilder.Build` (`MissionLoopUnitBuilder.cs`); single-selection entry point `MissionLoopUnitBuilder.TryBuildLoopUnitForSelection` (M-MIS-11 item 1, consumed by `RouteOrchestrator.ResolveLoopUnit`) |
| Span clock | `GhostPlaybackLogic.TryComputeSpanLoopUT` (`GhostPlaybackLogic.SpanClock.cs`) |
| Periodicity solve | `MissionPeriodicity` (`MissionPeriodicity.cs`) |
| Re-aim | `Source/Parsek/Reaim/*` |
| Name <-> group sync | `MissionGroupLink` (`MissionGroupLink.cs`) |
| Missions window | `UI/MissionsWindowUI.cs` |

---

## 4. Mental Model

### 4.1 The abstraction hierarchy (bottom-up)

```
6. Supply run / supply route   <- DEFERRED to logistics (downstream consumer)
   ------------------------------------------------------------------------
5. Mission        a saved, named selection + loop settings (the persisted entity)
4. Selection      a contiguous-per-path subset of legs; chooses branches at forks
3. Spine          one PATH through the graph from a start node to an end node
2. Mission tree   the directed graph for one played mission (forks + merges), scoped by TreeId
1. Recording      the post-optimizer atom; boundaries fall only between recordings
```

Layers 1 to 2 already exist in the recording data (topology in `RecordingTree.BranchPoints`, `IsDebris` discriminating spine legs from debris twigs). Layer 3 is reconstructable but not a first-class object. Layers 4 and 5 are what this subsystem adds: a persisted `Mission` object plus the Missions window. Layer 6 is logistics.

A single spine is one path. A selection may follow several forks at once, making it a SUBTREE of paths (each path independently contiguous) that loop together on one shared clock. The headline whole-mission case is the multi-path one.

### 4.2 The two clocks of a looped mission

```
                 OverlapCadenceSeconds (true launch-to-launch)
                 |     |     |     |        <- the mission overlaps itself when this < span
launch instances v     v     v     v
                 [=====mission span=====]   <- one instance sweeps the whole span (recorded part)
                 ^
                 PhaseAnchorUT (clamped to >= spanEnd: first-play floor)
                 |
                 CadenceSeconds (>= span: the clock of a mission that does not overlap itself)
```

- `CadenceSeconds` (span-clock cadence): the loop period RAISED to at least the span, so a single span instance never truncates. Every scene uses it for a mission that does not overlap itself.
- `OverlapCadenceSeconds` (true launch cadence): the loop period NOT raised to the span. When shorter than the span every scene relaunches the mission before the prior instance finishes, so several staggered instances play at once (self-overlap), capped by `GhostPlayback.MaxOverlapMissionInstances`.

### 4.3 Periodicity overlay (chooses WHEN cycle 0 lands)

```
plain loop:        relaunch at LoopAnchorUT + k * cadence   (arbitrary phase)
phase-locked:      relaunch snapped to UT0 + k * P          (faithful window, P quantized into cadence)
zero-drift:        relaunch on a non-uniform schedule       (drifting multi-constraint, tightest anchor)
re-aim (cross-parent): relaunch every synodic window; transfer REGENERATED per window;
                       arrival HELD so the landing-site rotation phase recurs
```

---

## 5. The hierarchy in detail

### 5.1 Recording (the atom)

"Recording" means the recording AS IT EXISTS AFTER the optimizer has run: exactly what the Recordings window shows. Atom boundaries come from two provenances, both already applied by the time the abstraction reads them:

- Recorder-side commits at discrete gameplay events (launch, dock `OnPartCouple`, undock `OnVesselsUndocking`, EVA / board, scene exit / recovery, controlled decouple).
- Optimizer-side splits at environment / body transitions (atmosphere / altitude / SOI), filtered (surface grazes, brief bracketed runs under 120s, cohesive cross-body coasts, and boundary seams are suppressed).

Boundaries do NOT exist at a general vessel switch (the spine continues on a new same-tree recording) or at staging.

### 5.2 Mission tree (a directed graph)

Scoped by `TreeId`. A DIRECTED GRAPH, not a linear spine: lines FORK at controlled separations (Undock / EVA / JointBreak whose child is `IsDebris=false`) and JOIN at same-tree Dock / Board merges (two `ParentRecordingIds`). A dock to a FOREIGN vessel (another tree) is a single-parent branch point; that cross-tree link is reconstructed at playback via PID linking in `GhostChainWalker`, not as a two-parent edge. Debris (`IsDebris=true`) are TWIGS: never spine-eligible, they only ride along their parent leg and are not shown in the Missions UI.

### 5.3 Spine (a path)

A PATH from a start node to an end node, choosing which fork to follow at each separation. Reconstructed by following `RecordingTree.BranchPoints` across forks / merges / switches, grouping a run's optimizer env-split legs by shared `ChainId`, ordering by `StartUT`. `ChainId` does NOT thread the whole spine (it resets at vessel switches and scene exits); `TreeId` is the stable scope. The derivation handles trees with multiple disconnected roots (a restore-completed post-switch recording can have `ParentBranchPointId == null`, joinable only by `TreeId` + `StartUT`). Contiguity is causal / chronological with UT gaps allowed (a switch-and-coast leaves a real gap until first modification).

### 5.4 Selection (a contiguous-per-path subset)

A selection of legs defining what is in the mission. Along each path it is a contiguous interval; at each fork it chooses which branch(es) to include.

- Including a leg pulls in its debris twigs automatically (twigs never get their own toggle).
- Trim rule (both edges): the START edge is the first included leg (everything before is greyed, pre-start). The END edge is set by exclusion: excluding a leg drops that leg AND everything downstream of it (its sequence-successors and, if it is a fork leg, that whole branch). At a merge, dropping this path's parent drops the merged child from THIS path only; the co-parent's own Mission is unaffected.
- Forks may select MULTIPLE branches: one branch = a single-path mission; both = the whole-mission subtree.
- tree : selection is 1 : many, and selections may OVERLAP (share the trunk or any legs). The engine already renders many concurrent ghost instances of one recording, so this is free.
- PERSISTED as the set of EXCLUDED interval keys (start / end trim); the included set is DERIVED live. An older whole-line list (`excludedHead`) was never written by any UI and was removed 2026-11-06; the key is dropped on the next save. An interval key is a composition interval (`MissionCompositionNode.HeadLegId`: a leg id, `<head>/segN` for a later structural interval, `<key>@dockM` for a docked sub-interval), derived from the recordings alone, so it names the same stretch of the same recording for every consumer (render windows, loop units, routes, the Log). The Missions vessel rows only group these intervals for display (a ship's row may cross from one composition run into its own post-undock run), and the per-vessel checkbox writes exactly the keys of the intervals its row draws; how the rows are grouped never changes which interval a stored key names. Because the optimizer preserves the earliest segment's id on split and merge, an excluded key keeps matching after a re-split / re-merge, so the selection survives topology churn (new sub-legs inside an included through-line auto-join and stay included).

### 5.5 Mission (the persisted entity)

A persisted, named object wrapping a selection: a `TreeId`, the excluded interval keys, the included partner links, loop on / off + period + time unit + anchor UT, a name, and the collapsed view state. A mission has no archived flag.

Invariant: every recorded tree has exactly one Mission. A default Mission (everything included) is auto-created when the tree is first recorded, and there is no way to add or delete one. Older builds let the player CLONE a Mission (a second selection over the same tree, inserted right after the first) and DELETE a clone; both were removed on 2026-11-22 (owner decision), and `MissionStore.Load` drops every Mission after a tree's first (`DropLegacyClones`), so a save that still holds a clone loads without it.

---

## 6. Data Model

### 6.1 `Mission` (`Mission.cs`)

All instance fields public (the class is `internal sealed`).

```
Id: string                                  - GUID; fresh on load if missing
TreeId: string                              - the recording tree this projects over
Name: string                                - display name (kept in sync with the root group name)
ExcludedIntervalKeys: HashSet<string>       - dropped composition intervals (start / end trim)
IncludedForeignDockLinkIds: HashSet<string> - included cross-tree dock links (M-MIS-8; foreign Dock/Board BranchPoint GUIDs)
LoopPlayback: bool                          - loop on / off
LoopIntervalSeconds: double = UntouchedLoopIntervalSentinel - period in seconds
LoopTimeUnit: LoopTimeUnit = Sec            - Sec / Min / Hour / Auto display unit
LoopAnchorUT: double = NaN                  - UT loop was last enabled at; span clock phases from this
LoopTrueWindowsFromUT: double = NaN         - the UT today's launch timing counts from: the switch-on, or the clock of the first load by a build that has it (7.5a)
Collapsed: bool                             - Missions tab view state: only the two-line bar draws
IsRouteOwned: bool                          - set on a supply route's backing mission only; never saved (its docked time is the route's to plan)
StayCutPlan: MissionStayCutPlan             - the docked time on the ground its loop leaves out (7.2); a cache, never saved
```

Ctors: default + `Mission(id, treeId, name)`. `Clone(newId)` duplicates the definition only, for transient probes that never enter the store.

Route-owned backing missions only (fields set by `RouteBackingMission.BuildMission` on the Mission a supply route builds for its loop; never saved, never in `MissionStore`, and a player mission never sets them; logistics design 0.4):

```
SpanStartFloorUT: double = -1               - the route's span floor: the UT a mining-site route's loop starts at, inside a recording
RouteHiddenPartPidsByRecordingId            - parts the loop ghost of a recording hides (a middle stop draws the transporter alone)
KnownTrip: MissionTrip                      - the stations the route knows from its cargo (see below)
RouteNextDockUT: double                     - the dock every launch waits for, docked at the destination (NaN = flies on as recorded)
RouteLadderBase / RouteLadderNext           - the base of the route's station ladder and the launch announced after it
```

**The stations of a trip (`MissionTrip`, 2026-12-24).** No field on a `Mission` names a station that the loop-unit build can read itself. The build reads the trip from the recording once, after the member windows are final (`MissionTripReader`), and `TripTiming` decides which trip times the launches: for a player mission the read one, when it goes from one orbiting station to another and the loop asks for no copies side by side (`MissionLoopUnitBuilder.LoopTripOf`; one that begins in space and docks with a station first counts as starting there, `MissionTrip.FromFirstStation`), the read trip for a route's backing mission (`TripTiming.KnowsItsStations`), and `KnownTrip` when the read one is missing, has a `Problem`, or shows another start, destination or next station than the route has (`MissionTrip.OtherVisitThan`). The two are never merged; a station merely keeps the pid and guid the route follows it by (`MissionTrip.WithIdentitiesOf`), because the live vessel is looked up by them. `MissionTrip.StartFocus`, `DestinationFocus`, `ReturnFocus` and `NextFocusAfter` hand the stations to the locks. The contract is `dev/plans/plan-one-launch-planner.md` section 5.

**The span floor (`SpanStartFloorUT`, 2026-12-12, logistics todo ROUTE-LOOP-TRIM).** A supply route the player starts at its mining site (logistics design 5.6) begins its loop at the first contributing harvest window's start, T, which is usually in the middle of a recording: not a separation, dock or board, so no interval key can express it. The route stores T (`Route.SpanStartFloorUT`, sparse key `spanStartFloorUT`) and copies it onto its backing Mission. Every member window is then clipped to start at or after the floor, and a member that ends at or before it is dropped (7.3 step 3), so the span clock starts at T and the ghost appears mid-recording in its recorded state; the exclusions logistics computes beside it remove the intervals that end by T and the vessels that are not on the transport's line. The floor is not a selection: it changes no interval key and no included set, the Missions tab never shows it, and every player-mission read (period cell, periodicity view, span, mission Watch) passes no floor. Only the route's own reads pass it: its loop unit build and the route Watch (`MissionsWindowUI.ComputeRouteWatchMemberWindows`); the render-composition manifest records it beside the route.

### 6.2 `MissionStore` (`MissionStore.cs`)

Static, survives scene changes. Holds `List<Mission> missions` and `SuppressLogging`.

- Seeding at commit: a tree commit (and a committed tree's update) creates the tree's default Mission at once through `EnsureDefaultForCommittedTree` (called from `TreeCommitService`), the same seeding the cold load runs, so the Mission's name matches and its id is saved from the first save on (todo MISSION-NOT-SEEDED-AT-COMMIT); the load-time `EnsureDefaultsForTrees` stays as the backstop.
- Lifecycle (run in this order on load): `Load` ends with `DropLegacyClones` (one Mission per tree), then `PruneOrphans`, `EnsureDefaultsForTrees` (seeds default name from `tree.AutoGeneratedRootGroupName`), `ReconcileSelections` (drops stale excluded interval keys and partner links after a topology change, warns), `NormalizeOneLoopPerTree`.
- Loop control: `SetLoopEnabled(target, on, currentUT)`.
- Lookup and rename: `FindById`, `FindOriginalMission` (the tree's one Mission), `RenameMission`. There is no add, clone or delete.
- Persistence: `Save` / `Load`.

### 6.3 Derived read models (never serialized)

All pure, rebuilt each build:

- `MissionStructure` + `MissionStructureBuilder.Build` (`MissionStructure.cs`) - the controlled-leg fork-tree DAG.
- `MissionThroughLine` / `MissionThroughLineView` + `MissionThroughLineBuilder.Build` (`MissionThroughLine.cs`) - through-line collapse.
- `MissionCompositionNode` + `MissionCompositionBuilder.Build` (`MissionComposition.cs`) - per-interval composition.

### 6.4 Loop-unit types (`GhostPlaybackLogic.SpanClock.cs`)

```
LoopUnit (internal readonly struct)
  OwnerIndex: int            - earliest-start member (camera / debris-parent representative)
  MemberIndices: int[]       - positional indices into RecordingStore.CommittedRecordings
  MemberWindow               - per-member trimmed [StartUT, EndUT]
  SpanStartUT / SpanEndUT    - [min trimmed start, max trimmed RECORDED end]: the timing span
  RenderSpanEndUT            - max trimmed DRAWN end (predicted tails included; >= SpanEndUT)
  PhaseAnchorUT              - cycle-0 reference (clamped to >= SpanEndUT: first-play floor)
  CadenceSeconds             - span-clock cadence (>= span)
  OverlapCadenceSeconds      - true launch cadence (Auto = global auto-loop interval)
  relaunchSchedule           - optional zero-drift non-uniform schedule
  reaimPlan / reaimSchedule  - optional re-aim per-window transfer plan
  loiterCuts / arrivalHold   - optional re-aim launch-loiter compression + arrival alignment
  ArrivalHoldSeconds         - re-aim arrival hold amount inserted at the heliocentric->capture boundary (0 when none)
  ArrivalHoldAtUT            - recorded-span UT the hold is inserted at (NaN when none)
  ArrivalAlignPeriodSeconds  - per-loop destination-side align period: T_rot (landing), T_station
                               (station rendezvous), or the M-MIS-6 config period T_config (2+-moon); NaN when none
  DescentMemberIndices       - committed indices of the re-aim looped-landing descent-set members
                               (S4 arrival re-stitch); null when the descent trigger is not engaged
  TransferMemberSegments     - the descent unit's transfer member's recorded orbit segments, so the
                               S4 site-align offset can build its window's answer on demand; null otherwise
  reaimMemberKeys            - per member recording id, its re-aim cache token (eligibility + plan
                               digest), computed once per unit build; null on a non-re-aim unit

LoopUnitSet                  - immutable per-frame snapshot, one unit per looping Mission;
                               OwnerByIndex maps each committed index to exactly one unit; Empty = nothing loops
LoopCut                      - one excised [start, len] span (loiter compression)
```

The INDEX CONTRACT is the seam tying scenes together: `OwnerIndex` / `MemberIndices` / `OwnerByIndex` are positional integer indices into `RecordingStore.CommittedRecordings`. Flight, KSC, and Tracking Station all key per-recording state on that same `int`, so one `LoopUnitSet` is valid in every scene.

### 6.5 Periodicity types (`MissionPeriodicity.cs`)

`ConstraintKind`, `PhaseConstraint`, `Support` enum (e.g. `Supported` / `UnsupportedCrossParent` / `UnsupportedRendezvous`), `TransitedBodyRotationMode { Drop, Loose, Tight }`, `ConstraintExtraction`, `PeriodicitySolution`, and the `IBodyInfo` seam with the FlightGlobals-backed `FlightGlobalsBodyInfo`. The seam keeps the solver pure and headless-testable.

### 6.6 Serialization

Mission state persists through `ParsekScenario` OnSave / OnLoad into the `.sfs` (lightweight; no sidecar). Derived read models are never serialized.

- Save (`ParsekScenario` -> `MissionStore.Save`): removes the node's old `MISSION` nodes, then writes one per mission via `Mission.Save`.
- Per-Mission keys (`Mission.Save`): `id`, `treeId`, `name`, `loopPlayback`, `loopIntervalSeconds` ("R" InvariantCulture), `loopTimeUnit` (enum name), `loopAnchorUT` ("R" InvariantCulture), `loopTrueWindowsFromUT` (same, only when set), `collapsed`, `selectionSchemaGeneration` (`Mission.CurrentSelectionSchemaGeneration` = 1; a newer build's number is written back as loaded, section 13), repeated `excludedInterval`, repeated `foreignDockLink` (M-MIS-8; SPARSE - written only when a cross-tree dock link is included).
- Load (`ParsekScenario.cs` -> `MissionStore.Load`): parses every `MISSION` node via `Mission.Load` (every loop field defended with TryParse + field default; missing id -> fresh GUID), then runs the four lifecycle passes in order.

---

## 7. Behavior

### 7.1 Creating and configuring a Mission

A default Mission (everything included) is auto-created when a tree is first committed, named after the tree's root group. In Advanced the player can trim the loop selection by unchecking vessels / intervals. Renaming a Mission renames the matching Recordings-tab group too (Section 8). The collapse caret hides a mission's rows under its bar; it changes nothing else.

### 7.2 Looping a Mission (the span clock)

When Loop is on, ALL included legs replay together over the span `[earliest included start, latest included recorded end]`, relaunching on the cadence:

- Period >= span (or Auto resolves to >= span): ONE shared span clock sweeps the whole span and wraps as a unit. Each leg renders only while the clock is inside its own recorded window. A multi-leg, multi-branch mission plays back exactly like the original flight.
- Docked time on the ground is left out (built 2026-12-23, `dev/plans/plan-route-instant-docks.md` step 5): a looped mission waits about 10 s at each stop on the ground, however long and however often the player docked there, exactly as a supply route does. "Span" above is then the shorter run; the period the player chose is kept. The wait is shortened only while everything the loop shows stands still on the ground: a second ship of the mission that drives or flies meanwhile keeps the whole wait, unless it is unticked. A wait before a flight starts the run later instead, so the flight still meets its launch window; without a launch window it stays as flown. Also as flown: waits docked in orbit, a mission that ends docked, interplanetary loops, and a loop whose period is shorter than the shorter run (its copies overlap, below; a new loop's 10 s period and Auto's 30 s are usually shorter, so set a period at least as long as the shorter run to see the short wait). Rewatch and the Mission Profile show the flight as it was flown.
- Period < span: the mission OVERLAPS ITSELF, relaunching every `OverlapCadenceSeconds` so multiple staggered instances play concurrently (in flight, at the Space Center, on the map and in the Tracking Station; capped by `MaxOverlapMissionInstances`).

Debris rides along its parent leg via `ShouldSourceDebrisFromUnitSpan` (`GhostPlaybackLogic.SpanClock.cs`). The mechanism reduces each member to a per-recording overlap loop over the EXISTING `UpdateOverlapPlayback` machinery, so the engine needed no new playback path: `UpdateUnitMemberPlayback` (`GhostPlaybackEngine.LoopUnits.cs`) routes a member through the overlap path when the unit overlaps and the single span-clock instance otherwise.

**Timing reads the recorded span, drawing keeps the predicted fall** (owner ruling 2026-11-24, R4c in `docs/dev/todo-and-known-bugs.md`: "A dropped stage's predicted fall plays in mission loops but does not count toward loop timing."). A stage the player stopped watching carries a predicted tail (a fall of minutes, days or the 50-year horizon, an escape to its final orbit, a chute descent). The span end is the latest RECORDED member end (`PredictedEndingTakeover.ResolveRecordedEndUT`, window-clipped), so a tail changes no cadence, overlap cap, Auto period, first-play floor, phase snap, KSC / Tracking Station clock, supply-route clock or route origin span. The member's own window keeps the tail:

| | no tail past the span | falling member, unit does not overlap itself | falling member, self-overlapping unit |
| --- | --- | --- | --- |
| Timing (all scenes, routes) | recorded span | recorded span | recorded span |
| Flight (mesh and map) | span clock | one copy per launch, each to its own end; a non-uniform unit (schedule, cuts, holds, descent trigger) plays the fall through the wait and keeps older cycles' falls beside it (its map draws one copy, through the wait); launch-aligned re-aim units draw one copy | one copy per launch, as every member, each to its own end |
| Space Center | span clock | one copy per launch, each to its own end, as the flight mesh (a non-uniform unit too); launch-aligned re-aim units and a descent-driven member draw one copy | one copy per launch |
| Tracking Station | span clock | one map vessel / marker per launch, each to its own end, as the flight map; a non-uniform unit draws one copy, through the wait, cut at the next relaunch | one copy per launch |

At most `MaxOverlapGhostsPerRecording` (20) copies of one recording are drawn; a fall's older copies end quietly and the cadence is never raised for a tail. A copy ends at its own end (with its explosion when it was destroyed): when the launch period is longer than the fall, nothing is drawn, on the mesh or the map, from that end to the next launch. Above the ghost warp limit (50x) copies are hidden and one that ends meanwhile just goes. Editing a loop (its period, its members, its route schedule) while copies are in the air ends quietly every copy whose launch moved; the new schedule draws its own. Debris is not a member: its predicted tail past the span plays to its impact in flight and is not drawn in loops elsewhere. The first run's fall still in the air at the anchor keeps playing on the real clock, in flight and at the Space Center; spawns at a recording's end and the non-loop tail are unchanged. The unit line's `overlaps=` still means launch copies overlap launch copies; a fall overlapping the next launch is `fallOverlaps=yes`.

**A looped fall turns with the planet** (owner ruling R4b, 2026-11-21). A copy's predicted path that ends on the ground of the body it falls to is turned about that body's spin axis by the replay offset, so it lands where the planet now is under it, not where the ground was at the recorded time: the flight mesh and the Space Center ghost since R4b, and since 2026-12-10 every map and Tracking Station line and icon of it too (the map vessel's orbit, the forward arcs, the seam bridges and the plain marker; `dev/design-map-ts-render-architecture.md`, Appendix A). A leg that passes a moon on the way down turns too when that moon stands still over the ground, as Ike does over Duna, so the path enters and leaves the moon where it is (2026-12-22). Every other leg around another body, an orbiting tail and non-loop playback are unchanged.

**A burn near a body the mission never lands on stays with its orbit** (owner ruling 2026-12-09, "Burn stays with its orbit"). A physics stretch recorded body-fixed near such a body (a capture burn, a correction) is turned back by that body's rotation over the replay offset, so in a looped replay it joins the conic it was flown on; only the ground passing below differs from the original flight. A body the mission lands on or flies through the air of keeps the launch-site rule and the phasing knob unchanged. Contract: `dev/design-mission-periodicity.md` (rule 2, the orbit-only exception).

**A loop that flies extra laps, or skips some, is drawn the same everywhere** (built 2026-12-22, todo LOOP-MAP-POLYLINE-PHASING-KNOB). When a looped mission waits in orbit for its meeting by flying more or fewer laps than it was recorded with, the rest of the flight happens later or earlier over a planet that has turned meanwhile. From there on the ghost, its map line, its map icon, its orbit line, the Space Center ghost, the pieces it dropped and the ship it docks with are all moved round the planet by the same amount, so the ghost stays on its line and beside its partner. A loop with its recorded laps is unchanged.

**A landing after changed laps comes down on its recorded place** (built 2026-12-24, todo LOOP-EXTRA-LAPS-MOVE-A-LATER-LANDING; loops and routes). The ship waits once more, at the end of the last whole orbit before its way down, until the place where that way down begins is under it again: less than about one lap from a round level orbit, a few from a stretched one, up to 24 hours from a tilted one (`LandingWait`: the first pass within 2% of the orbit's radius that also flies within 5 degrees of the recorded course, so the ship never turns on the spot). From there the flight stands over the ground it was recorded over, its orbits turned along, and the landing is exact. Numbers of laps that no wait makes good are not flown. Where the wait cannot be read at all, every launch flies its recorded laps, so launches come less often: no whole orbit on rails after the laps or after the last undock, an orbit that keeps its place over the ground, no pass that fits within those 24 hours, landings at two bodies, a dock or place the launch is timed to after the landing, any dock or undock in orbit after the landing (the station does not wait with the ship), another ship of the mission that burns, docks or comes down beside the waiting one. A ship or stage left in one orbit that nothing meets again (a depot after the undock) does not forbid the wait: it goes round beside the ship and flies on from there. Nor does a base that stands on the ground all the time: it is drawn on its recorded place throughout. A landing on a moon after laps round its planet needs no wait: the launch already has the moon back in place with those laps counted, so the stay there is not turned. A looped mission whose landing is not drawn (it follows a dock with a station that is still there) keeps its laps. A dropped stage cannot wait and must leave the ship where the ship is, so one that comes down after the laps began, and came off before the wait, is drawn only by launches that bring it down on its place (those with their recorded laps); one still in orbit that cannot fly on by itself is not drawn by a launch that waits beside it; a launch that does not logs `dropped stage #... not drawn` (Engine). Stages that come off after the wait land with the ship. A stage recorded in several rows goes whole. A rebuild during a launch gives it the same times. Code: `Missions/LandingAfterLaps.cs`, `MissionLoopUnitBuilder.KeepLandingInPlace`.

**Every copy of a self-overlapping mission ends at its own end** (owner ruling 2026-11-24; merged 2026-11-26, PR #2827; todo OVERLAP-PRIMARY-HELD-PAST-ITS-RECORDED-END). A row shorter than the period used to keep its newest copy frozen at its last frame until the next launch, beside the same vessel flying on as the next row; nobody asked for that (a clamp written for one recording's overlap, reused). The rule holds for members and ride-along debris alike, whether the end is recorded, trimmed or predicted:

- A Destroyed ending explodes there, once. Every other ending (Landed, Splashed, Orbiting, SubOrbital, Docked, Boarded, Recovered, a row that continues) just goes, and the next row's copy carries on. No landed copy stays parked.
- A member trimmed before its end ends quietly at its TRIMMED end: it is placed there, not at the recording's end, and explodes only when the trimmed window reaches the recording's end (within 0.05 s).
- The copy's part events run up to its end first (at the Space Center its flag walk too; the flight overlap path never walks flags).
- The flight mesh, the Space Center, the flight map, the Tracking Station and the watch clock read one end and one spacing (`GhostPlaybackLogic.HasOverlapCopyEnded`, `MemberOverlapCycleSeconds`, `OverlapCopyEnds`), so they agree on when a copy exists.
- Unchanged: a loop that does not overlap itself (its span clock already hides each member at its own end), a standalone recording loop (its period is always shorter than its loop when it overlaps, so it never had the hold), the first run and its end spawn, and the fall rules above.

The watch camera at an end (`WatchedCopyEnd`, decided by `DecideWatchedCopyEnd` alone):

| What ended under the camera | What the camera does |
| --- | --- |
| A row, and the same vessel's next row of the SAME launch has a copy to follow or starts within 3 s | The ended copy turns invisible and stays as the camera's target, at its end, until the handoff lands on that launch's own copy of the next row (never another launch's). The copy is built for the transfer, so this is normally one frame; after 120 frames with the row started it counts as none. High warp keeps the target |
| A row whose next row has no copy of that launch | As "anything else" below |
| A Destroyed row | The explosion hold (3 s of game time), and no row handoff while it lasts; then the restart below |
| Anything else (the launch's last row, a trim, a trimmed-out stretch ahead) | A quiet hold of the same 3 s, then the restart below |

Where the watched vessel goes on is asked in a fixed order. While the launch has ended or the camera holds, nothing hands it over. At a dock, boarding or undock the host's branch answer comes first (the ordinary end-of-recording follow rules with the session's watched identity, todo LOOP-WATCH-STAYS-ON-THE-DOCKED-SHIP): the camera follows the ship into THAT launch's copy of the docked vessel, and at an undock out with the ship, never onto the station leg that shares the merged vessel's guid. The branch member is tested like a next row (its copy of that launch exists, is the newest, or starts within 3 s, bounded by the 120 frames); when it cannot be followed the camera takes the quiet hold, it never falls to the same-guid row. Otherwise the same vessel's next row, else the row the unit's window picker names. A loop that does not overlap itself asks the branch answer over the members the span clock is in, ahead of its same-vessel handoff.

Whether the next row has a copy to follow is `DecideNextRowCopy`, in the engine's own terms, never from the row windows alone. The engine builds only each row's newest launch, so the copy exists, or is the newest one and is built now, or the row has not started. There is none when a warp went over the row's start (`SkippedAtStart`), the row draws no ghost (`NotDrawn`: unticked, suppressed, no data, its anchor not loaded), high warp hides the row (`WarpHidden`), the copy cap dropped it (`PastCopyCap`), or the wait ran out (`WaitedTooLong`). With several rows of the vessel the handoff names the latest to start that has one. An end whose anchor is gone raises the same quiet hold, where the camera is.

The restart after a hold picks a copy that is drawn now: the mission's first row, else the newest launch's live row (the watched vessel first), else any row's copy. While there is none the hold goes on, for at most 45 seconds as the player sees them (`WatchMode.MaxPendingHoldSeconds`: the same under physics warp, and the pause menu does not count): the mission relaunches, but the next copy may be hours away, so the watch then ends as it does in a loop that does not overlap itself, with the camera back on the ship (todo LOOP-WATCH-HOLD-HAS-NO-LIMIT). There is no distance limit: the hold's camera anchor does not move with a ghost, and the copy the watch goes to next is judged by the ordinary cutoff. An edit of the loop that ends the watched copy does the same once its bridge finds no copy of the row.

### 7.3 The build pipeline

The host pushes a fresh `LoopUnitSet` once per frame: `MissionLoopUnitBuilder.Build(...)` (`MissionLoopUnitBuilder.cs`) -> `GhostPlaybackEngine.SetLoopUnits(units)` (`GhostPlaybackEngine.LoopUnits.cs`). Per looping Mission, `TryBuildMissionUnit`:

1. Resolve the tree by `TreeId`.
2. Build read models: `MissionStructureBuilder.Build` -> `MissionThroughLineBuilder.Build` -> `MissionCompositionBuilder.Build`.
3. Compute trimmed member windows: `ComputeTrimmedMemberWindows` (`MissionMemberWindows.cs`) calls `MissionIntervalSelection.ComputeRenderWindows(compRoots, excludedIntervalKeys)` (`MissionIntervalSelection.cs`) for per-vessel `[StartUT, EndUT]`, intersects each member's recorded window, drops members entirely outside. On a route backing mission with a span floor (6.1) each window's start is also raised to the floor (`rStart = max(winStart, rec.StartUT, SpanStartFloorUT)`), and a member whose clipped window is empty is dropped, so a mining-site route's span starts at its floor. This is the single source of truth shared by the span clock, the periodicity extractor, and the UI. After a merged Re-Fly the members come from `MissionCountingFlight.BuildIndexById`, which leaves out the recordings a supersede row replaced, and every later step reads the tree and structure of `MissionCountingFlight` (edge case 8).
4. Sort members by trimmed start; timing span = `[min start, max recorded end]` (`ComputeTimingSpanEndUT`), drawn span end = `max end`.
5. Derive the two cadences (Section 4.2).
6. Owner = earliest-start member.
7. Phase anchor: `LoopAnchorUT` (NaN -> spanStart), then the FIRST-PLAY FLOOR clamps it to `>= spanEndUT` so a looped mission never relaunches before its first real play completes. A load that puts the clock back before `LoopAnchorUT` (a rewind, a Re-Fly, a revert, F9) moves it to the loaded clock (`MissionStore.RestampLoopsAheadOfClock`, one log line per loop; not during a Mission Rewatch) together with `loopTrueWindowsFromUT` where the two were equal, so the loop stays the loop it was; else the loop would stay silent until the date its box was ticked on. A loop with no `loopTrueWindowsFromUT`, or one the clock went back before, gets the loaded clock there (7.5a).
8. The launches when `bodyInfo != null`: `LaunchPlanner.Choose` (`LaunchPlanner.cs`) asks the methods of one ordered table, the same for loops and supply routes: both stations line up, a ground launch turned to the station's pass, whole periods (Section 7.4), between planets (Section 7.5). The first that applies fills in the `LaunchPlan` the unit is built from; one that refuses leaves it as it was, and with none the flight repeats as recorded. What differs between a loop and a route is a `LaunchSettings` value. A loop from one orbiting station to another waits docked in whole laps of the first until the second is where it was, never circling (`TimeLoopByBothStations`); past one Kerbin year the second alone times it, with one line that says why. Flying on to a third station it waits whole laps docked at the second, or on the coast after, until that one is in place too (`ReadWayOn`); when nothing brings it there, or the flight goes back to the first station, that leg is flown as recorded. A station the player moved or lost changes none of this: the loop reads it as recorded (`StationsAsFlown`, `VesselOrbital` below); should that change the launches all the same, a run under way is finished as it was started (`FinishesItsRun`). A loop's launches from the ground to one station turn onto the station's pass since 2026-12-24 (`LaunchSettings.LoopsFollowStations`, the one setting that holds a loop to its stations in both cases), counted from the loop's own switch-on (`CountsFromItsAnchor`), a run that has left pinned per mission, spacing and recorded start (`StationLaunchCommitment`). One `Launch plan:` Info line names the method and why the ones before it refused. Strict superset: no body-info or unsupported config keeps the raw cadences byte-identical.
9. Construct the `LoopUnit`.

A cheap `BuildSignature` gates the allocating `Build` so it only runs on input change; it folds a route backing mission's span floor (`SF:<UT>`), so a trim that moves the floor rebuilds the unit, and the supersede version and rows of a looping tree a merged Re-Fly touched (`RF:`), so the merge does.

### 7.3a Where the timing rules are written (owner, 2026-12-23)

A loop replays the mission that was flown: launch, landing, docks, orbits, slingshots and air braking stay in order, and Parsek adjusts each part toward the ideal (turns it, trims or adds waits, small corrections). Loops and supply routes follow the same rules for ground, moons and planets. At stations they differ (owner, 2026-12-24): a loop docks with the real station while that one is where the recording left it, and else goes on with a ghost of it, without a wait or a stop; a route sends a ghost to real vessels, so that the player can use the cargo, and holds while the real station is not in place ("Ghosts for loops, real ships for routes" in the rules file; the loop half is not built, 7.4 describes the stop that is built). The rule of each situation, with what is built and what is only decided, is in `docs/dev/route-and-loop-rules.md`; the steps are in `docs/dev/plans/plan-one-launch-planner.md`. Sections 7.4 and 7.5 describe what the game does today.

### 7.4 Phase-locking to a launch window (same-parent periodicity)

For a celestial mission, an arbitrary relaunch time means the replay no longer matches the live sky: the recorded inertial orbit no longer sits over the launch site (the body has rotated), and a recorded transfer aims at where the target USED to be. Periodicity fixes WHEN the loop relaunches so the bodies are back in their recorded-launch configuration.

`MissionPeriodicity.ExtractConstraints` walks the trimmed member set and emits:

- `Rotation(B)` only when the set has BOTH a surface / atmospheric segment of B AND an inertial orbit of B (the ascent-to-orbit hand-off).
- `Orbital(C)` for every SOI-entry body. Direct-child orbital target = `Supported`; sibling / cross-parent = `UnsupportedCrossParent`; a rendezvous / dock the station rule below does not cover = `UnsupportedRendezvous`.
- `VesselOrbital(station)` for a rendezvous with exactly one vessel outside the mission on a closed orbit around the same parent (M-MIS-4, `dev/design-mission-phasing-alignment.md` section 5). Since 2026-12-10 (todo LOOPED-DOCK-LIVE-STATION steps 1 to 3) the unit build reads the live station once: when it still passes the recorded meeting point, the constraint is locked to the live station's phase and a launch is scheduled only when the station is within its tolerance (owner decision Q1, about 20 s on LKO); a mission that only docks with it (an Absolute approach, an old recording) gets the same lock from its Dock branch point. Step 5 hands the looped approach to the live station (section 5.7 of that note). **A loop never waits for the real station and never stops because of it** (owner ruling 2026-12-24, section 5.8 of that note, which replaced the stop of step 6). A recorded station is a ghost up to the end of its recordings, and a loop replays that part, so what the player does with the real one afterwards cannot make the replay wrong. While the real station is still on the orbit its recording left it on, it is the continuation of its own ghost: the loop is timed by it and docks with it, so there are never two of them. When it was moved, landed or is gone, the loop goes on, on the same launches, timed by the station's recorded orbit and drawn with recorded ghosts alone. The one place a loop asks for its stations is `Missions/StationsAsFlown.cs`. A supply route sends its ghost to the real station, so that the player can use what it brings, and therefore does wait while that station is moved.
- Moon-rooted frame (rule 4a): when the launch body is a moon and the mission stays inside its planet's SOI (Laythe -> Vall, Mun -> Minmus, a moon -> planet return), each sibling moon emits a `Supported` `Orbital(C)`, the planet emits nothing, and the launch moon emits `Orbital(launch moon)` once the mission leaves it, so the loop waits until both moons are back in place. A moon launch that leaves the planet's SOI stays `UnsupportedCrossParent`.

`Solve` picks the dominant constraint, locks `P = m * dominantPeriod` (joint best-fit `FindBestJointMultiple`, up to 16 multiples), and returns the next window `UT0 + k*P >= now`. In the builder (`MissionLoopUnitBuilder.cs`), when `ShouldPhaseLock` the anchor SNAPS to `NextWindowUT` and the cadence is quantized to a multiple of P (`QuantizeCadenceToMultipleOfP`). Tolerance is physics-derived (orbital: roughly `SOI_radius(C) / orbital_velocity(C)`; rotation: a small fraction of a degree); a launch outside its tolerance puts `(!)` after the countdown, with the reason in the hover.

Drifting multi-constraint configs get a ZERO-DRIFT non-uniform schedule (`MissionPeriodicity.TryBuildRelaunchSchedule`), anchored on the tightest-tolerance constraint so error never accumulates, throttled to the player's period. `TransitedBodyRotationMode` (Drop / Loose / Tight) trades cadence against landing-handoff precision; it is fixed at Loose since 2026-08-27 (`ParsekSettings.LandingBodyAlignmentMode`), with no setting.

### 7.5 Interplanetary transfer re-aim (cross-parent)

For a cross-parent mission the exact recorded celestial configuration recurs only on the joint resonance of every transited body's period, which is effectively centuries away, so a pure replay-as-is loop would almost never launch. Re-aim removes that wall: the heliocentric transfer is REGENERATED per launch window with a Lambert solve so it always intercepts the target, while everything timing alone CAN make faithful (the launch-pad rotation lock, the recorded SOI-local arcs) stays as designed.

Engaged as the last row of `MissionLoopUnitBuilder.LaunchMethods` (`MissionLoopUnitBuilder.TimeBetweenPlanets`), so only when nothing phase-locked the flight. `ReaimClassifier.Classify` (`Reaim/ReaimClassifier.cs`) screens each member's SOI chain; supported single-hop interplanetary transfers get a synodic-window schedule from `ReaimWindowPlanner.Plan` (windows = `RecordedDepartureUT + k*synodic`, each re-solving Lambert for the target's actual position using the recorded time-of-flight). Supporting knobs:

- Repeated parking orbits are cut down to ~1 rev (launch side; `ReaimLoiterCompressor.DetectRuns`, `KeepOneLapEach`).
- Several ships in one mission (`LapsBesideOtherShips`, `MissionLoopUnitBuilder.LapsEveryShipLetsChange`, since 2026-12-24, todo LOOP-CUTS-A-LANDING-BESIDE-ITS-MOTHER-SHIP): all ships of a launch play on one clock, so a lap left out or added for one is left out or added for all. Every place that changes laps read from one ship's recorded orbits, but for the trips between two stations (todo TWO-STATION-LAPS-BESIDE-A-LANDER) and the flights past several planets (`MissionTour` refuses a cut that takes more than a stay from another ship), gets only the parts of them in which each other drawn ship (dropped stages aside) is not there, stands on the ground for good, or goes round one orbit; one that docks or boards with another ship later must also be back in its place, within 100 m, after those laps. A lander that lifts off again allows no change while it is on its way down, on the ground or on its way up. So a lander and its mother ship meet as they were recorded in every launch. Where this leaves the wait before a landing in parts, the part with the most laps is re-timed for the landing and the others keep one lap. Units that finish a run on an earlier timing keep their old laps.
- `PadAlignLaunch` snaps the launch to the recorded body-rotation phase (whole sidereal day). The snap also rounds the window spacing to whole days, so window k leaves k rounding errors off the true one. Every loop and supply route keeps only the first snap and flies the synodic period on the launch hold (`TryFlyTrueWindows`, todo REAIM-PAD-ALIGNED-WINDOWS-DRIFT) when the departure may turn and the window has room for a launch day and the longest wait at the target: a day of the planet for a landing on it, a lap of a lone station there, a lap of the one moon the flight goes to (more where the ground of that moon comes back later), for several moons the time after which all stand as recorded (`LongestArrivalWait`, which asks the arrival hold itself and which the landing room reserve reads too). Where that wait is not known before the unit is worked out (a landing beside a station, a station and a moon, two moons that never stand as recorded together, or less room than any moon hold needs) a day of the planet is asked for; one that cannot keeps the whole-day spacing with a logged reason (a station or a moon of the launch planet on the way, no room).
- Each window's own path (rule G7 of `dev/route-and-loop-rules.md`, owner 2026-12-24 11:04; todo LOOP-WINDOWS-FLY-THEIR-OWN-PATH; loops and routes alike). In player terms: every launch flies the cheapest path of its window that takes within 20% of the recorded flight time. The orbits of the planets are oval and tilted, so no window is like the recorded one, and the recorded flight time at the average window can cost thousands of m/s more.
  - The search (`Reaim/WindowPaths.cs`, costs in `Reaim/TripCost.cs`). Two searches per window: the cheapest path of all, and the cheapest within 20% of the recorded time. The second one is flown when it costs at most 10% of the trip more than the first, or as much more as the recorded flight itself did over the cheapest of its own window; else the path nearest to the recorded time that stays within that. Both are whole numbers of steps (a day of the launch planet; 1/400 of the flight), so a window gives the same answer whoever asks and in any order. The price of a path includes a bend a quarter lap before the target only where the ship may be drawn on one (`WindowPathTerms.MayBend`: its arrival turns). A flight to a station keeps its recorded way in, so only the flat path counts, and windows near half a lap, where that one crosses the poles, are left to the days beside them.
  - The side it arrives from (`Reaim/ArrivalSide.cs`, todo LOOP-WINDOW-PATH-ARRIVAL-SIDE). The recorded way in is turned about the target's pole until it lies along the path, which changes no height: a path that comes in too steeply from above or below would reach the planet on the side where the way in leaves it. A window whose path does that is settled once more over the paths that come in on the right side, and takes that answer when it falls under the same case of the rule and within the price limit. Where there is none it keeps the first path, and the ship steps at the edge as the log line `orbit-arrival turn declined ... reason=not-inbound` says. Left out for an arrival that does not turn.
  - The room. A window may leave up to 0.2 of a synodic period from its even step, and arrive later only as far as two launches of the unit stay apart (`MissionLoopUnitBuilder.WindowPaths.cs`). A window with no affordable path in that room flies the cheapest one there is room for.
  - The clock (`Ghost/WindowPathLaunches.cs`, a `SteppedLaunches`): launch k leaves at its even step plus its own offset, less the early launch. A longer flight holds the loop time on the last second of the transfer leg while the ship flies on, a shorter one goes over the recorded time between its own arrival and the recorded one. Drawing, far watch, map, debris, routes and the seam census read it through `unit.Launches` and the resolver.
  - Open paths. A recorded path that would have left the Sun (Jool in 0.36 of the usual time) may be flown on another such path (`ReaimMissionPlan.MayLeaveTheSun`). A longer flight than recorded is always a closed orbit.
  - The first launch. A window whose average day is over when the loop is switched on, but whose own launch is still to come, is flown: the unit is built again from the window before (`HandOver.cs`, `Build`), unless a landing would lose its turned way in by it.
  - Kept as before, each with one log line `every window flies the recorded flight time on the even step reason=...`: a start on a moon, a flight with a burn or a stop round the Sun, a landing timed from a parking orbit round the target, a flight against the planets, one over one lap round the Sun, no orbits to read, no room.
  - Known limits. A stage left round the Sun stands still while the clock holds, or skips ahead with it. A path of any window may dip to two radii of a planet it leaves or meets, as before.
- From the ground of a planet the launch time is the turn (since 2026-12-24, owner 11:12 and 11:15; `Reaim/GroundLaunch.cs`, `MissionLoopUnitBuilder.GroundLaunch.cs`, `docs/dev/plans/plan-reaim-moon-launch.md` section 19). In player terms: the ship lifts off at the hour at which its ground has turned to point it the right way, at most half a day of that planet from the best hour of the window's own path, climbs over the ground it was flown from, and leaves with no wait and no jump; the flight time of that path is kept. Where a day is very long (Moho, 56 Kerbin days) it launches up to 0.3 of that day before or after the best hour instead, with a bend of at most 90 degrees where it leaves.
  - Such a unit has no launch hold: its launches run on the clock of a start on a moon (`MoonLaunchTiming.Ground`), and everything drawn up to the planet's edge turns by the ground's own angle.
  - Not covered, each with one log line `ground launch ... keeps whole days: reason=...`: a flight that meets a station (`launch-station`) or passes a moon (`launch-moon`) of the launch planet on its way out, one with something recorded there after the ship left, a dropped stage that still falls when the mission ends, and one so long that the up to one day more between two launches would make it skip a window it flies on whole days (`no-room`). These leave as before: up to a day early, with the wait beside the planet described under "Departure turn".
- The first launch of a loop or a route stands after the switch-on: the departure is floored at the anchor (or the end of the flight's own first play, when later) plus the recorded lead plus 1.5 launch-planet days (`FirstDepartureNotBeforeUT`; a flight from a moon floors its launch with the moon shift in it), and the next window is taken otherwise. (todo REAIM-LAUNCH-BEFORE-LOOP-ANCHOR).
- Leaving the launch planet (owner rulings 2026-12-22; no wait at the edge any more, owner 2026-12-23 and 2026-12-24 11:12, built for a start straight from the ground on 2026-12-24): a looped ship leaves with NO jump. From the ground it lifts off at the hour that points it the right way. A start whose hour cannot turn it lifts off up to 6 hours early and waits that time at the edge of the sphere of influence; a steep bend there is accepted, and a flight to a tilted planet may bend slightly in mid-course. From the Mun it leaves up to 3 days from the best day, when the Mun stands where the same climb points the ship the right way, so there is no jump and no wait. From Minmus orbit it is the same, up to 25 days from the best day, one launch per window: the ghost leaves Minmus from where Minmus is at that time. From Minmus's ground it lifts off where it was flown, at the time nearest the window when the ground and Minmus's place round Kerbin have turned by the same angle (once per Minmus day as Kerbin sees it, 41,974 s); it does not wait in orbit and does not jump, and up to 9 degrees of bend is left at Minmus's and at Kerbin's edge. Only a window that cannot turn there waits in its own parking orbit (whole extra laps) until Minmus is back in place, and steps where it leaves Kerbin. A flight that never circled Minmus has no such orbit: it is timed as long as its windows turn, and else flies as recorded. From a moon on a stretched orbit (Ike, Gilly, Bop, Pol) it leaves where that moon is, near the best day, and changes its course once on the way out, with no jump (since 2026-12-24, `Reaim/MoonLaunchAim.cs`, `docs/dev/plans/plan-reaim-moon-launch.md` section 17). Owner rulings 2026-12-23: a trip that cannot be turned (it passes the Mun first, or parks round the Sun) waits beside Kerbin and jumps once, when it leaves; every loop and route keeps to the best windows, one that already runs from its next launch (7.5a); a loop switched on just after its launch time shows nothing until the next launch. State: the departure turn (`Reaim/OrbitDepartureTurn.cs`: the escape turns with the window, the early launch waits beside the planet, todo REAIM-SOI-EDGE-DEPARTURE-JUMP) and the mid-course bend (`docs/dev/plans/plan-reaim-transfer-plane.md`, todo REAIM-TRANSFER-PLANE-KINK) are on since 2026-12-22; a flight that cannot turn keeps the old look with a logged reason. The launch from the Mun or Minmus is timed to the moon since 2026-12-23 (`Reaim/MoonLaunchTiming.cs`, todo REAIM-MOON-LAUNCH; from Minmus's ground too, `MoonPadWait`), and since 2026-12-24 also when the flight ends at a station, on the ground or at moons of the target: each window waits there by its own arrival (`docs/dev/plans/plan-reaim-moon-launch.md` section 15). From the Mun the launch time is the turn (`Reaim/MoonLaunchTurns.cs`: a launch theta / 360 of a Mun orbit later turns the Mun, the climb and the escape by theta; from Minmus the turn goes about Minmus's own tilted orbit axis, `Ghost/BodyFixedTurn.cs`, and from its ground what is flown round Minmus turns about its pole, `Trajectory/LaunchTurnAxis.cs`).
- A departure from a parking orbit around the Sun that cannot be flown as "A big burn round the Sun" (below), and the run an older loop still finishes (7.5a), solves each window from the park's end for the geometric (Hohmann) flight time and moves the capture orbits earlier by the difference; the descent trigger times the landing from that. A unit with no trigger plays its arrival at the recorded times, so it tries the recorded flight time first, with no shift (`ParkingKeepsRecordedFlightTime`, todo REAIM-PARKING-APPROACH-GAPS).
- `ArrivalHoldPlanner.ComputeArrivalHold` defers the in-SOI replay (loop-clock dead time at the heliocentric-to-capture boundary, the inverse of a loiter cut) so the destination's deorbit rotation phase recurs and the landing lands on the recorded site, or, for a trip that goes on to the destination's moons, so the moon (or the moons' joint configuration) is back where the recording had it (`design-mission-multimoon-alignment.md`, sections 3 and 9).
- A plain hold refuses a loiter cut that ends after the arrival. When that refusal leaves a looped landing (rotation constraint, no station, at most one constrained moon, not Drop mode), a station dock or a dock with a landing after it with no hold, `MissionLoopUnitBuilder.RetryPlainHoldKeepingDestinationLoiterWhole` retries it with the destination loiter whole, if a whole align period still fits in the cadence; otherwise the unit keeps the faithful look and logs `whole-loiter hold declined reason=no-room`. Multi-moon and moon-pass holds are not retried, nor is a parking-path arrival whose descent trigger engages: the trigger lands it on its spot and would not wait for a hold. For the same reason such an arrival gives up a rotation hold it already has when the capture shift moves the parking orbit's end earlier but not past the SOI entry (`ParkingTriggerDisplacesArrivalHold`, `arrival hold given up path=parking`), and the ship waits in its parking orbit (todo REAIM-PARKING-PATH-ARRIVAL-HOLD). An arrival already aligned in window 0 stores one whole period, not 0, so the per-loop hold keeps every later window aligned (todo REAIM-LANDING-HOLD-EVERY-LANDING).
- Landing room reserve (W1 landings PR M, owner ruling 2026-12-19 "every second window"): a looped landing's arrival hold waits up to one target day, plus up to one launch-body day when the launch hold is engaged. When the compressed span (the destination loiter kept whole) plus those terms does not fit the synodic cadence, the span clock would clamp the hold and the landing would come down off its spot (Moho: 14 of 20 windows). `ReaimWindowPlanner.ReserveLandingHoldRoom` (pure) then raises the cadence to the smallest multiple k of the synodic period that fits (k from 2 to `MaxReservedCadenceMultiple` = 4; Moho flies every second window, 10 of 20, all on the spot). Since 2026-12-24 a landing on Moho takes the reserve only when its way in cannot be turned (next bullet). The raised cadence is not the synodic period, so `PadAlignLaunch` declines and the launch hold engages. Only a landing that takes the rotation hold (`ArrivalHoldPlanner.TakesLandingRotationHold`: supported plan, landing rotation, no station, no joint landing-station, not Drop, no moon configuration hold) is considered; an orbit-only unit, a dock and every unit whose hold already fits keep today's cadence byte-identically. No multiple within the bound fits: today's cadence, one `landing cadence reserve declined reason=` Info line. The reserve is chosen from the unit's shape before the arrival hold is computed; when the final hold is not applied (a landing that neither the plain hold nor the whole-loiter retry below covers), the build undoes it (`MissionLoopUnitBuilder.UndoLandingCadenceReserve`): today's cadence, anchor, pad alignment and launch hold come back, the unreserved clock is cleared, one `landing cadence reserve UNDONE reason=no-arrival-hold` Info line, all before the descent trigger's direct-path fence reads them. The unit keeps the clock it would have run without the reserve (`LoopUnit.UnreservedCadenceSeconds` / `UnreservedPhaseAnchorUT`, NaN when not reserved) so a supply route's loop cursors counted on it convert (`parsek-logistics-supply-routes-design.md`, M5 "Reserved landing cadence"). One Info line per build: `landing cadence RESERVED dest=... every k windows (was b)`.
- Arrival turn source (W1 landings PR C): `LoopUnit.ArrivalTurnSource` (`Ghost/GhostPlaybackLogic.ArrivalTurn.cs`; the transfer member's id, its recorded segments and its `ReaimMemberKey`) answers the per-window arrival turn psi_N, and every clock reader adds the same wait S_N = psi_N / 360 * T_rot to the per-loop hold: W'_N = (W_N + S_N) mod T_rot (`ApplyArrivalTurnToHold`, inside `ResolvePerLoopArrivalHold`; the joint landing-station hold reads no turn). The span clock, the dual-clock frame, the flight watch clock, KSC, the map / Tracking Station sample, the loop falls, the Missions T-, the render manifest and the route delivery clock all take it from the unit (`ArrivalTurnSourceWiringTests` gates every production call); its change token is text (member id + digest) in `RouteLoopClock.DescribeHoldArgs`. Only a landing-turn unit carries one (below); every other unit carries none (psi 0, every clock byte-identical, `ReaimLandingCensusTests`). The launch instants (Missions T-, the first instance) read it but do not move with the hold: the boundary-overlap advance is the raw per-loop delta whatever the slack.
- Turned way in (owner rulings 2026-12-23 20:23 and 21:15, `route-and-loop-rules.md` "A turned way in"; `Reaim/LandingAim.cs`, `ReaimPlaybackResolver.LandingAim.cs`; loops and routes alike). In player terms: a looped landing that goes down without an orbit planned for it does not wait at the edge of a planet that turns slower than once in 24 hours (Moho), nor on a window where arriving later would cost more than 100 m/s (`MaxAimExtraMetersPerSecond`, the simulator's value, the owner's number is open) or whose own path meets the edge nowhere. Its recorded way in, from the edge down, is turned about the planet's axis until it ends on its landing place, and the ship flies on through the edge. The turn is the one that leaves the clock no wait: `psi = -360 W_N / T_rot` (`LandingTurnHold.GroundTurnDegrees`, `Reaim/LandingTurnHold.cs`, the formulas the clock and the path share), so `W'_N = 0` and the body-fixed descent replays on its spot. No hold of such a unit is asked for the room of a whole target day (`LandingFits`): with a parking orbit cut after a low capture burn, asking for it left the clock on the burn and the landing off its spot. The path round the Sun is solved to the point where the turned way in begins (`OrbitArrivalTurn.ShellInputs.FixedPsiDeg`, through the same joint solve as the departure turn). Where that path would come through the planet's space (`not-inbound`, `inside-entry-radius`), is not solvable, would lose the departure's turn, or bends more than 5 degrees further out of its plane than the window's own path (`IsTooSteep`; one of 21 Moho windows would cross the planets' plane at 83 degrees), the path ends where it meets the edge by itself and the ship steps from there to the start of the turned way in, at most the width of the planet's space. No path ever passes through the planet's space. The unit's build stamps the clock terms on the plan (`ReaimMissionPlan.LandingHold`, folded into the window digest), so the drawing and the clock read one turn; one line per window, `landing place: member= window= way= psi= wait= aimCost= corner=`, ways `edge-wait`, `arrives-later`, `turned-way-in`, `turned-way-in-edge-jump`, `turned-way-in-centre-leg`, `turned-way-in-recorded-leg`. On a slow target every launch turns, so the unit needs no room to wait and takes no landing room reserve: it is first worked out unseen without the room (`MissionLoopUnitBuilder.LandsWithoutWaiting`), and flies every window when its landing turned out to be able to turn; a window whose build fails still answers that turn, so it lands on its spot. Moho, windows 0 to 20: 9 reach the turned way in with a corner, 12 step at the edge, none waits (`ReaimResolverStockOrbitTests.DirectLanding_TurnsItsWayInToTheGround`); Dres turns 2 of 21; Eve, Eeloo and Duna none, they arrive later (below). A landing the turn cannot carry (below) keeps the wait, and at Moho the reserve.
- Arrives later (owner ruling 2026-12-23 20:23, `route-and-loop-rules.md` "What aiming costs"; `Ghost/GhostPlaybackLogic.AimedArrival.cs`, `Reaim/ReaimPlaybackResolver.LandingAim.cs`; loops and routes alike). In player terms: a looped landing on a planet that turns at least once in 24 hours (Duna, Eve, Dres, Eeloo) does not stand at the edge of that planet's space; its ship flies on round the Sun and arrives up to one day of the target later, as the landing place comes round. The landing, its clock and the cadence do not move: the landing turn (below) already fixes how long window N waits, `W'_N`, and the window's path round the Sun is solved to arrive that much later than the clock's edge. `ReaimPlaybackResolver.WindowDecision` carries the answer (`LandingWay.ArrivesLater`, the seconds), the unit's `ArrivalTurnSource.ArrivesLaterSeconds(window)` hands it to every reader, so the clock and the path read one number. On the loop clock the head stands one second before the edge, on the ship's last arc round the Sun, instead of on the first instant of the target's leg (`AimedArrivalStandSeconds`), and the ship that crossed gets a coast lead (`SpanLoopFrame.CoastLeadSeconds`, the seam the departure wait uses) that grows to `W'_N - 1` as the wait ends: drawn it moves without a stop, its map orbit keeps one epoch through the whole arc, and it reaches the edge the instant the wait ends. Only the transfer member flies on; other ships of the mission stand as before. Two conditions, each window for itself: the extra fuel over the window's own path is at most `MaxAimExtraMetersPerSecond`, and the path is a closed orbit that does not pass through the planet's space; otherwise the recorded way in is turned to its place (above). The same when the later path is refused for any other reason (too steep, a departure that cannot turn on it): 7 of 401 Eve windows. So no window of such a unit stands at the edge. It covers every landing the landing turn admits, and the captures in the air and low captures that share its clock (V3A, V3P, LCO-1). It aims later only, not half a day either way: an earlier arrival would move the landing on the loop clock and with it the cadence. The window's line reads `landing place: ... way=arrives-later ... later=<s>`. On the map the edge is the one place where a ghost's orbit and its clock offset change in the same frame, by the whole wait: the orbit the Director drew last frame is dropped there (`ShadowRenderDriver.DropStockConicSeedOfAnotherClock`), or the icon stands for one frame on the old orbit read on the new clock (V3L2 `2026-12-24_0300`, 88,000 km). It is kept while the orbit is the same: a stage left in orbit round Kerbin stands with the clock through the wait, on a new offset at every refresh (LH-3 `2026-12-24_0442`), and its line keeps its own bounds, since the wait is not flown by it. The map checks read the same term: a crossing is measured at the arrival the path was solved for (`SeamCrossingTracker.OnStandingClock`, `GhostPlaybackLogic.ArrivesLaterSecondsAt`).
- Landing turn (W1 landings PR E1, owner rulings 2026-12-19): a looped DIRECT landing that holds at the SOI edge turns its arrival like an orbit arrival does, and waits for the planet to turn with it. At build, `OrbitArrivalTurn.DecideLandingEligibility` (`Reaim/OrbitArrivalTurn.Landing.cs`, pure, stamped on the plan as `LandingTurnEligible` / `LandingTurnDecline` and folded into the window digest) admits a unit only when the turn reaches everything inertial of the arrival: a transfer about the Sun on the direct path; the vessel line (the transfer member and its later pieces of the same vessel) ending Landed or Splashed on the target, or landing there and lifting off again, or another ship of the mission coming down there ("Other ships at the target" below); a plain single-period rotation hold of the target's day at the recorded SOI entry (the only hold the turn moves); no descent trigger; room for a whole target day (`compressedSpan + T_rot (+ T_launch) <= cadence`, so the turned hold is never clamped; not asked on a target whose day is over 24 hours, where nothing waits); no moon pass (a constrained moon, or line data on a moon: today's look by owner ruling); later pieces body-fixed only (an orbit segment, a checkpoint, a Relative section or a terminal orbit in flight on one: `piece-has-conic`); no Relative section on the transfer member after the arrival; every other member at the target after the arrival able to turn ("Other ships at the target" below); every dropped stage that holds inertial data at the target after the arrival turnable (below). Declined, first reason named, in one `landing turn not eligible reason=` Info line per build (` rider=<id>` when a stage declined it; a stage with only body-fixed data rides the clock unchanged and keeps its recorded ground track). Dropped stages (todo REAIM-LANDING-DROPPED-STAGE-TURN, owner ruling 2026-12-20 "Turn the stages with the ship"): after the hold, recorded-to-live time is one constant offset, so a stage looks right when it is drawn turned with the planet like the ship's body-fixed descent. `OrbitArrivalTurn.ClassifyLandingRider` classifies only the loop riders that hold inertial data (orbit segments, checkpoints, a terminal orbit, Relative sections) on the target after the arrival, so no landing that turned before is declined; it turns a stage that rides this unit's clock (its loop-sync parent is a member), is not loop-anchored, starts after the arrival and, unless the clock takes the cut back for it (`ArrivalCutShift`), after the end of every loiter cut that ends after the arrival, visits no moon of the target, and has every Relative section after the arrival covered by its body-fixed frames or anchored on body-fixed data, a stage left in orbit while the ship lands included. Otherwise the landing declines with the first of `debris-unlinked`, `debris-loop-anchor`, `debris-not-turnable`, `debris-released-before-arrival`, `debris-before-loiter-cut`, `debris-moon`, `debris-relative-anchor`. A stage that leaves the target again turns for as long as it is there and flies its recorded way after that (the recorded Moho 2 transfer stage). The loiter-cut rule exists because a destination parking cut that ends after the arrival leaves the planet short of psi_N by the cut's rotation until the cut ends (the moho-orbit shape: 2.3 deg, 381 km off the ship). The accepted ids ride the plan (`LandingTurnRiderIds`, one `turnedRiders=N [ids]` on the ELIGIBLE line) and the unit's `ArrivalTurnSource`; on a turned window the engine stamps each accepted rider's state before it is placed, and when the state is created (`GhostPlaybackEngine.SetLandingRiderScope`, cleared in a finally), and the flight positioner turns every orbit placement of a stamped ghost on the target about the spin axis by owner ruling R4b's offset `drawnUT - liveUT + bodyFixedShift` (`ParsekFlightGhostPositioner.PositionGhostFromOrbit`; the R4b value, never added to it): recorded segments, predicted tails, the frameless checkpoint, and the reported surface velocity; a framed checkpoint keeps its position and turns its attitude. The distance and zone query reads the same turn. Scope: the Space Center draws no rider on a loop clock and is unchanged; a continuation coast or orbit-only placement outside the engine's render has no rider in scope and no turn; a landing-turn unit never takes the overlap path; the orbit-arrival turn keeps `debris-at-target` for its riders (it has no hold, so this turn would not meet its LAN-turned conics). Released probes, landers and kerbals are not stages: they turn as "Other ships at the target". An eligible unit's window build solves the same SOI shell (`ReaimPlaybackResolver.ShouldSolveLandingTurn`), turns the transfer member's target conics by psi_N about the spin axis, and the unit's `ArrivalTurnSource` (`MissionLoopUnitBuilder.BuildWindowTurnSource`) reads psi_N from that window's one cached entry, so every clock waits S_N longer before the edge and the body-fixed descent and touchdown, unchanged, replay with the planet turned by psi_N: on the recorded spot, joining the turned conics. A window that cannot line up turns its way in (above); one whose build fails on a target that is waited for answers 0 to the drawing and the clock together and keeps today's look with one `landing turn declined: ... reason=` Info line. W'_N can come to 0: the unit-level gates read the base hold, so that is a 0-second wait, not "no hold". Parking-path landings keep the S4 restitch and the descent trigger (A3 later); stations and moon missions are not turned. No committed fixture is a turned landing (`ReaimLandingCensusTests`: duna-one passes Ike); `LandingTurnTests` proves windows 0 to 20 of five direct landings, including the hand-off itself: the turned deorbit arc the resolver caches (`ReaimPlaybackResolver.AssembleWindowArrival`, a +psi LAN advance) ends on the descent's first body-fixed sample placed at the held clock's UT (a +psi / 360 day wait), within 1 m; `LandingTurnInGameTest` (lane M2) checks the same turn and spin sense against live Duna; `LandingTurnTests.DroppedStage` proves the stage turn against the body-fixed oracle and `LandingRiderTurnInGameTest` (FLIGHT, run by hand) checks the real positioner on Kerbin.
- Braking in the air and staying in orbit (todo REAIM-AEROCAPTURE-ARRIVAL-JUMP, 2026-12-23, `Reaim/OrbitArrivalTurn.AirPass.cs`). Player rule: a looped ship that brakes in another planet's air flies every pass over the ground it was recorded over, like a landing; it waits for that ground at the edge of the planet's space, and its approach, the coasts between passes and the orbit it ends in turn to meet the passes, so it does not jump. The landing turn admits the line when it has an air section on the target after the arrival, is back in space there afterwards, never touches the ground and ends orbiting the target (or sub-orbital, which is what stock calls an orbit whose low point is still in the air); every other landing-turn condition holds as written above, and its later pieces are landing pieces. A parking orbit flown there before or after an air pass is played whole, also when the ship lands later: cutting it would move the planet under what comes before the cut (the capture burn) or after it (`KeepLoiterAfterAirPassWhole`; `cut-at-target` when the loop has no room). An airless low pass and a moon pass keep the old look.
- Departure turn (W1 step S3, todo REAIM-SOI-EDGE-DEPARTURE-JUMP, `docs/dev/plans/plan-reaim-departure-restitch.md`; owner ruling 2026-12-22, every window turns whatever bend is left): each window turns the flight's orbits at the launch planet about the planet's axis until its exit points as nearly as a turn can toward the new transfer (`Reaim/OrbitDepartureTurn.cs`, solved together with the arrival's turn in `ReaimPlaybackResolver.Departure.cs`), and the Sun leg starts at the turned exit point. Since 2026-12-24 a start straight from the ground needs no wait: its launch hour is the turn ("From the ground of a planet" above), and the rest of this entry holds for the starts named there as not covered and for the run an older loop still finishes. For the pad to stay under the ascent the launch comes earlier by the turn's share of the planet's day (`(-psiD / 360 * day) mod day`, one formula, `GhostPlaybackLogic.ComputePerLoopLaunchAdvanceSeconds`), and the ghost waits that time out just inside the SOI edge, on the launch planet's own leg (60 s of flight before the exit, or 1 s after the last burn when that is later, `OrbitDepartureTurn.LaunchHoldUT`, so it moves with the planet and everything recorded over the ground is flown before the wait), so nothing after the exit moves. In player terms: a looped ship no longer jumps where it leaves its planet; it always starts from its own pad; it lifts off up to a Kerbin day before the time shown in older versions, which the countdown shows, and waits at the edge of the planet's space; the time it reaches the other planet and every dock and its delivery stay, and a turned landing can come a few minutes earlier (Eve 3: 141 and 196 s in its first two windows), on the same spot; where the arrival turns too, a steep leg is drawn as two arcs that meet in mid-course (`OrbitDepartureTurn.SolveJoint`, todo REAIM-TRANSFER-PLANE-KINK, `docs/dev/plans/plan-reaim-transfer-plane.md`; landings included), so both edges are close to straight and the path bends slightly on the way; other windows keep a bend at the edge, up or down. A mission that docks at a station near the launch planet, passes one of its moons on the way out, or leaves from a parking orbit around the Sun with no kept first leg, keeps its recorded launch orbits and its jump where it leaves (`OrbitDepartureTurn.DecideEligibility`, one line with the reason per build), and so does a single window that cannot be lined up (one `departure turn declined` line). When such a flight launches early to line up with its pad it waits at the same place, beside its planet, and jumps once, at the departure (todo REAIM-UNTURNED-WAIT-LEAVES-PLANET). A flight that starts in orbit, with no recording on the ground or in the air of the launch planet, turns where it stands (`ReaimMissionPlan.DepartureTurnInPlace`, 2026-12-23): its whole path near the planet turns, burns included, it leaves at its own time, with no early launch and no wait, and it does not jump; this holds in older loops and routes too, whose launch times do not move.
- A big burn round the Sun (W3b, todo FLYBY-SEAM-CENSUS-MISSES-JUMPS, `docs/dev/plans/plan-reaim-two-arc-trips.md` steps 1 to 4): a flight that left its planet slowly, went round the Sun for a while, several times even, and then burned for its target is flown as recorded up to the end of that burn, and only the arc after it is aimed (`Reaim/KeptFirstLeg.cs`, `ReaimPlaybackResolver.KeptLeg.cs`). In player terms: the ship leaves its planet as recorded, with no jump; it flies its recorded path round the Sun, turned with the planet it left, and burns when it burned; the burn points up to about 20 degrees off the recorded one, so the ship meets the other planet where it is now; on the way to a tilted planet the path may bend once more, slightly; it arrives at the recorded place and angle on the edge, turned with the planet; and a launch with no good path looks as it did before. A flight that starts in orbit does not lift off early; one from the ground does, by up to a day, and waits at the edge as above. A landing is aimed the same way: where its arrival may turn it meets the path at the edge, and where it may not (it passes a moon, or a stage it dropped leaves the planet) it is aimed at the planet and stands at the edge as recorded, a step of one sphere at most; it comes down over the recorded ground either way. It holds in loops and supply routes alike; an arrival at a station, a tour of the moons, a burn in the last fifth of the trip and a start at a moon keep the recorded look, with the reason on the loop's one `kept first leg: mission=` line. That line also counts the launches out of the first 11 that keep it. A flight cut at its burns has the way round the Sun in several recordings (todo LOOP-CUT-TRANSFER-NEVER-AIMED, `Reaim/ReaimFlightRows.cs`): the plan is read over all of them, every one builds the same window from the whole flight, and each draws the part it recorded.
- Later pieces of the same ship (W1 step D, todo REAIM-LATER-PIECE-TURN): a later flight piece of the same ship at the target follows the turned arrival. When the ship's flight at the target is stored as several recordings of its vessel line (a deorbit, an atmosphere and a surface row; or a ship parked there and flown again after a switch back), those pieces turn with the transfer: their orbit data at the target takes the same turn as the arrival, and their ground-fixed data takes the turn less the planet's own turn during the clock's extra wait (none for a landing, whose wait is the turn; the whole turn for a parked ship flown again). The pieces are found at the unit build from stored data only (the same vessel by launch identity, reached forward from the transfer recording with no dock, undock, EVA or other controlled vessel leaving in between, all at the target), and the whole line turns or none of it; the landing turn reads the same vessel line when it checks the line ends on the ground. Landing pieces are switched on (W1 step E2): a looped landing that coasts or parks at the target as separate recordings before it comes down turns those orbits with its arrival, and because the clock waits the turn at the edge, the descent and the touchdown replay on their recorded spot and meet the turned orbits where the recording did (checked on the recorded Moho 2 landing in 20 windows: under 1 m from the recorded seam). A looped landing whose later flight at the target has a gap in its recording while the ship coasts in space keeps today's look: playback fills such a gap with an orbit the turn does not reach (`piece-coast-hole`). When the target's day length is unknown the pieces are not turned at all and the landing keeps today's look. A turned piece's map vessel is drawn from its turned orbits or its recorded positions, never from its unturned final orbit. A parked ship's later recording that holds orbits alone turns with the arrival (2026-12-24): the last orbit of a flight is often a recording of its own. With samples in it (a ship flown again) the pieces stay off until a recorded flight needs them; such a unit keeps today's look and writes one Info line saying it would have turned.
- Arrival at a moon of the target (todo REAIM-LANDING-ARRIVAL-TURN, 2026-12-24, `Reaim/OrbitArrivalTurn.MoonArrival.cs`, `Missions/MissionLoopUnitBuilder.MoonArrival.cs`; loops and routes alike). In player terms: a looped flight to one moon of another planet, into orbit or down to the ground, with or without an orbit round the planet on the way, does not wait at the edge of the planet's space and does not jump there; it arrives up to one lap of the moon later, when the moon has come round to where the flight leaves for it. It is the landing turn (above) with the moon's lap in the place of the target's day: window N turns the whole recorded arrival by psi_N about the planet's axis, the orbits round the planet and those round the moon alike (`TurnedBodies`: the planet, and the moon in `ReaimMissionPlan.ArrivalMoon`), and the clock waits psi_N / 360 of a lap longer, so a round, level moon stands where the turned arrival meets it (for the others see the next entry). The ground of a moon that keeps one side to its planet has turned by psi_N with it, so a landing comes down on its spot and a stay on the ground replays there. The wait itself is always "Arrives later": a moon's lap is never treated as a slow day (`LandingTurnHold.Terms.IsMoonOrbit`), and a window where that costs over 100 m/s turns its way in, as for a landing. `DecideMoonArrival` admits a unit whose arrival hold is the one of a single moon (`ArrivalHoldPlanner`, one moon in its configuration), under the landing turn's own clock conditions, and names the first thing that does not fit: `no-moon-hold`; `several-moons` (no one angle carries them all); `touches-target` (the planet's own air or ground, which turns by its day); `moon-off-the-turn:<why>`: the moon stands beside the turned arrival by more than `MoonOffTheTurnSoiFraction` (1%) of its sphere of influence (Tylo 0.55%; Ike 18%) and the ships cannot be aimed at it either; `body-stands-still` (a body without a day); `moon-spins`: the flight touches the ground of a moon that neither keeps one side to its planet nor turns at least twice per lap (`KeepsItsSide`, `LandingTurnHold.GroundComesRound`; none in stock). No body is known by name. The other ships and the dropped stages of the mission turn along as companions, whether they are round the planet or the moon; the first that cannot keeps today's look (`member-at-target:<why>`, `debris-at-target:<why>`). An orbit flown round the planet on the way is kept and turned with the rest, so the wait comes before it and not in it; the owner's ruling of 12-23 20:36 (wait in that orbit) needs a launch that does not wait for the moon and is not built. Tests: `FarMoonArrivalTests`, `FarMoonCompanionTests`, `MoonArrivalRuleTests`.
- Arrival at a moon on a stretched or tilted orbit (same todo, 2026-12-24, `Missions/MoonArrivalAim.cs`, `Reaim/ReaimPlaybackResolver.MoonArrival.cs`). In player terms: Ike, Bop, Pol and Gilly are met like Laythe, with one small burn on the last coast to the moon and one on the way back from it. Two angles take the place of one: the path turns by psi, and the clock lets the moon go on by the share of its lap that brings it over the turned path (`ClockDegrees`, a closed form of the moon's own orbit, and `PathDegrees`, the way back by Newton; a turn that leaves no wait leaves none to the clock's 1e-4 s). `LandingTurnHold.Terms.ClockDegreesOf` and `PathDegreesOf` are the only places the rule meets the clock; the clock's turn source answers in clock degrees. The orbits round the planet turn by psi. Those round the moon turn by psi too, except on a flight that touches the moon's ground: that ground has turned by the clock's angle, so they turn by it (`TurnedBodies.MoonExtraDegrees`, `DegreesOn`). What is left between the turned path and the moon, its height and its distance, the ships make up on their coasts to and from it, aimed again for every window with the loops' own step for flights between a planet and its moon (`MoonBends`, `docs/dev/design-mission-periodicity.md`; same burn limit, 1.5 times the tilt's sideways speed plus 100 m/s, same 0.75 step at the moon's edge). The aimed coasts replace the recorded ones both in the assembled orbits and in the samples the flight view draws (`PutInto`, `TrajectoryOf`). The re-aim code knows the class only as `IMoonAim`. A window whose own turn leaves the moon out of that reach, or whose way in is turned to its ground where its path does not lead, is settled by `MeetTheMoon`, first that can be flown: the nearest turn in reach on a path that arrives when the moon stands there, for at most 100 m/s; the nearest turn in reach on a path of the window's own length, then a wait at the edge; the same two with a burn above that limit (`IMoonAim.Reaches`; the build's choice, so that no launch jumps where a ship could have flown); next to no turn, a jump at the edge and the wait. Reach is judged for all ships at once. A flight too long to leave room for a lap of the moon before the next window leaves at every second one, by the landing room reserve (`TryReserveLandingHoldRoom`, `LongestArrivalWait`); one with room for the lap but not for a launch day beside it leaves at every window, on whole-day windows (`RoomToWaitTests`). Two log lines say it: `MissionLoopUnit: the ships are aimed at ...` per build and `last coast aimed: ...` per window. A ship that flies through the moon's edge under power, off rails, has no orbit there: its place and speed at the edge are read from its orbit round the planet (`MoonBends.TryFindEdge`), and the moon counts as entered all the same (`MissionPeriodicity.ExtractConstraints`). Tests: `MoonArrivalAimTests`, `FarMoonArrivalTests`.
- Landing on a moon that turns by itself (same todo, 2026-12-24, `Reaim/LandingTurnHold.Ground.cs`). In player terms: a looped flight down to Gilly, or to Minmus from another planet, comes down on its recorded spot when the moon is in place, without the wait of many laps that has both back as recorded. The moon stands under the turned path for any turn, once the clock has waited for it; its ground has gone round by an angle of its own by then, and the landing place is under the ship only where that angle is the turn too. As the turn goes once round, the ground passes it about as many times as the moon turns in its lap less one (13 at Gilly, 26 at Minmus). `Terms.TurnsOntoItsGround` lists those turns for a window, the shortest wait first, and `MeetTheMoon` takes its turns from that list alone, in the order above. It needs the moment itself, not only the moon's lap, so the terms carry how much later than recorded the first arrival comes (`FirstLaterSeconds`) and the moon's day (`GroundDaySeconds`), and the unit waits for the moon alone (`ArrivalHoldPlanner.ForOneMoon`). A moon that turns less than twice per lap may find no such turn in a window and keeps the wait for both. A window that gets no new path round the Sun still turns its way in to such a moment (`Terms.TurnWithoutAPath`, `TurnOnlyTheWayIn`), because its clock waits for the moon alone: it shows a step at the planet's edge and comes down on its spot. Tests: `LandingTurnHoldGroundTests`, `FarMoonArrivalTests`.
- Arrival at a moon of a moon (todo OPM-MOON-OF-A-MOON-NOT-TIMED, 2026-12-24, `Missions/MoonOfAMoonArrivalAim.cs`). In player terms: a looped flight to Tal, which goes round Urlum's moon Wal (Outer Planets Mod), meets both and waits at no edge. Two `MoonArrivalAim`, one for each moon, share one turn of the path. The clock can suit one moon exactly, and that is the inner one, whose space is small and whose lap is short; among its laps the ships take the one that has the outer moon nearest to its place over the turned path, within one lap of the outer moon (`MetLaterBySeconds`). The outer moon then stands up to half a lap of the inner one off, and the ships are aimed at it on their coast through the planet's space. So the clock's angle hangs on when the window arrives, not on the turn alone, and `LandingTurnHold.Terms.ClockDegreesOf` takes the window's arrival shift. For the outer moon a ship round the inner one is at the outer one (`MoonTrip.ReadNear`). Tests: `MoonArrivalAimTests`, `MoonArrivalRuleTests`, `OuterPlanetsMatrixTests`.
- Other ships at the target (todo REAIM-LANDING-CONTROLLED-CHILD-TURN, 2026-12-24, `Reaim/OrbitArrivalTurn.Companions.cs`, `Missions/MissionLoopUnitBuilder.Companions.cs`; loops and routes alike). In player terms: a looped landing with another ship along (a probe or relay left in orbit, a lander that leaves its ship, the ship it comes back to, two ships that split on the way in, a kerbal outside, a stage dropped at the capture) does not wait or jump at the edge any more; the ships stay as far apart as they were recorded, so a lander meets its ship again, and whatever stands on the ground stands on its recorded spot. The clock already waits the window's turn, so what is recorded over the ground needs nothing, and every orbit at the target turns by the ship's own angle through the substitution of the later pieces (one `LaterPieceSet`, on the map and in flight). A part recorded against another ship (the last minutes before a dock) is read from its own samples over the ground instead (`ReadRelativeOverTheGround`), because the other ship's recorded orbit does not turn. `ClassifyLandingCompanion` says for each member whether that reaches it; the first that it does not reach keeps the whole landing as it was, named in the log (`member-at-target:<why> ... piece=<id>`): `loop-anchor`; `moon` (it visits a moon of the target); `before-loiter-cut` (recorded over the ground before a cut of the parking orbit, on a clock that does not take the cut back for it); `released-before-arrival` (it came by itself, so its way in is one no window aims); `leaves-target`; `relative-anchor`; `coast-hole`. The landing turn also takes a ship that stays in orbit while another comes down (`AnotherShipComesDown`) and one that lifts off again (`LineLiftsOffAgain`: no time may be cut after its first moment on the ground). An arrival where nothing comes down keeps the orbit-arrival turn and its own rule: with another ship at the target it declines (`member-at-target`).

**Flights past several planets** (the row `tour`, `MissionLoopUnitBuilder.TimeByTour`): a gravity assist, the way there and back in one recording, or an end round the Sun. Everything near one planet is one piece, only turned about the planet's pole; the arcs round the Sun between the pieces are aimed anew for each launch, and the launch is searched among 20 years of them (30 for a planet as slow as Eeloo). Each launch is a `LaunchTimingEntry` with a path (`ILaunchPath`) that hands out the trajectory of every recording and the orbits for the map. Design: `docs/dev/plans/plan-slingshot-missions.md`.

Per-window playback substitution happens at runtime via `ReaimPlaybackResolver.Shared` -> `ReaimedTrajectory` (OrbitSegments only: its Points and TrackSections are empty; delegates identity / PartEvents). Before the recorded SOI exit, where no assembled segment covers the UT (the climb from the pad, a burn between two parking orbits), the window is drawn from the wrapped recording on the recorded clock, and it starts when the recording does (`ReaimedTrajectory.DrawnSourceAt`, todo REAIM-LOOP-CLIMB-NOT-IN-WINDOW). Where the loop has skipped revolutions of the launch parking orbit (`LoopUnit.LoiterCuts`), the ground-recorded samples after the skip and before the SOI exit are turned back by the time skipped, so the burn stays on its orbit (`GhostPlaybackLogic.ResolveLaunchCutShiftSeconds`, todo REAIM-CUT-PARKING-BURN-OFF-ORBIT); a mission that lands between the two keeps its samples on the ground. Where a looped landing has skipped revolutions of its parking orbit at the target, the samples between the arrival and the end of the skip are turned back by the time still to be skipped, so the capture burn stays on its orbit while the landing keeps its spot (`GhostPlaybackLogic.DecideArrivalCutShift`, todo REAIM-LANDING-CAPTURE-BURN-STEP); anything that touches the target's ground or air before the skip keeps its recorded ground and the old look. One more exception, read only by the flight positioner: a window with a turned arrival, in orbit or landing (`ReaimPlaybackResolver.LandingTurnSectionsBody`: psi not 0, no capture shift), also names the inner recording's Absolute sections on the target after the recorded SOI arrival (`ReaimedTrajectory.TryFindLandingTurnSection`), and where no assembled segment covers the UT the positioner places the 3D ghost on the covering one with the state's body-fixed shift. A landing needs no extra turn there, because its window waits until the ground is under the turned path; an orbit arrival does not wait, so every sample recorded over the target's ground after the arrival is turned back by the whole replay offset and on by psi, in flight, on the map, in the Tracking Station and at the Space Center alike (`LaunchCutClock.TurnAt`, one clock per loop unit; todos REAIM-SUBSTITUTED-MEMBER-FLIGHT-GHOST-STALLS, REAIM-MAP-LEG-TURN-LEFTOVERS). The resolver holds ONE entry per window, keyed by (member recording id, plan digest, window): the digest (`Reaim/ReaimWindowDigest.cs`) hashes everything a build reads besides the window and the bodies' rails orbits (the member's recorded segments, the plan, the schedule), so a supply route's own unit with another schedule, or an edited recording, gets its own entry. Every reader of a window's answer shares that entry: the flight substitution, the map / Tracking Station orbit path, the span clock's S4 site-align offset (`GhostPlaybackLogic.ResolveDescentSiteAlignOffsetSeconds`) and through it the route delivery clock and the warp catch-up's dock instant. A reader that finds no entry (a window no scene drew, an evicted one, KSC) builds it on demand from stored data (`TryGetWindowDecision`, which also carries the orbit-arrival turn angle for a later clock reader), so the answer is the same cold, warm and in every scene (todo REAIM-S4-DELIVERY-OFFSET-COLD-CACHE). An entry is never recomputed while cached: a loop-unit rebuild keeps it (`OnLoopUnitsRebuilt`), and the cache drops the least recently used window past 64 per member or 4096 in all. A first build inside a hidden walk (the clock's inverse search runs under `ParsekLog.SuppressScope`) holds its lines (`ParsekLog.CaptureScope`) and writes them at the next visible resolver call, so they print once. A build that throws (the bodies not loaded yet) answers faithful for the session (a negative entry for its member, digest and window, one `reaim window build failed` Warn; a new digest builds again). The (member, digest) half of the key is a token (`Reaim/ReaimMemberKey.cs`: eligibility plus digest) the loop unit builder computes once per member and carries on the unit (`LoopUnit.ResolveReaimMemberKey`), so a read hashes nothing and every reader of one unit reads the same entry. A Cold load drops the cache, the failed builds and the held-back lines (`ResetForColdLoad`, from `ParsekScenario.ResetSaveScopedSessionState`). The Lambert solve sits behind the `Reaim/ITransferSolver.cs` seam (`Trajectory/UvLambert.cs`, pure math shared with the Mission Profile's measured orbit). Everything fails closed to the faithful path. The deep derivation (the flexibility chain L0-L9, the arrival-hold / pre-landing-trim math, the destination-SOI arrival-UT solve and its feasibility envelope) lives in `docs/dev/design-mission-periodicity.md` and `docs/dev/done/plans/reaim-interplanetary-transfers.md`; this section is the overview.

### 7.5a A loop or route that already ran when the timing changed

Owner ruling 2026-12-23 21:04 (built 2026-12-24, plan `docs/dev/plans/plan-one-launch-planner.md` step 3). In player terms: a ship that is on its way when an older save is first loaded finishes its trip as it was started, on the same dates; every launch after it follows the timing above. No transfer window flies twice, and nothing launches while that ship still flies.

- **What is saved.** `loopTrueWindowsFromUT` (X), the UT from which today's timing counts. The switch-on writes it; a load gives it the loaded clock when it is absent (a save of 1.0.5) or when the clock went back before it (`MissionStore.RestampLoopsAheadOfClock`). A route saves nothing new: its cursor clock says which timing its cursors count (logistics design 8.2a).
- **The build.** `MissionLoopUnitBuilder.TryBuildMissionUnitHandingOver` is the one door to the unit build. A flight between planets (`TimingRulesMatter`) whose loop ran before X is built a second time by the rules of 1.0.5, frozen in `UnitTiming.Earlier`. If the two fly alike nothing happens. Else the run under way at X is finished on that older clock (`LoopUnit.EarlierRun`: the older unit, the UT its run ends, the UT from which new launches count) and today's clock starts at the first true window at least half a window after the older clock's last launch. With no ship on its way the older clock's next launch still flies when today's has none near it, so an announced launch is not lost. One line per build: `timing hand-over from=<X> finishes=run-under-way|announced-launch|none ... until=<UT> newLaunchesFrom=<UT>`.
- **The readers.** Every scene takes the live view (`LoopUnitSet.LiveAt` / `TimedAt`), which hands out the older unit until its run ends; both are worked out from saved data alone, so all scenes, the countdown and the route clock switch at the same instant after every load. A ghost whose member jumps from one run straight into the other is rebuilt (`GhostPlaybackLogic.MembersHandedOver`).
- **Known limit.** A save flown in 1.0.6, then in 1.0.5, then in 1.0.6 again keeps the first X, because 1.0.5 writes the key back unread: the run that 1.0.5 started is not finished, and the ship jumps once.
- Test lanes reach the older clock with the seam's `olderClock=<UT|true>` (AT-1, TP-4, TP-9, V25M: a run under way; LH-1: a wait, over a save and a load).

### 7.6 Concurrent missions and self-overlap

Multiple Missions loop concurrently, at most one per tree. Enabling loop on a Mission clears it only on other same-tree Missions (same-tree variants share trunk legs, so they would collide on the single-owner `OwnerByIndex`). Different-tree Missions have disjoint committed indices and never collide. Self-overlap (period < span) is drawn in every scene, one copy per launch (table in 7.2).

---

## 8. Mission name and group-name sync

A tree's main mission name (Missions tab) and its root folder name (Recordings tab) start equal and are linked: `MissionGroupLink.RenameMissionGroup` renames the mission, the root folder and the auto `/ Debris` and `/ Crew` subfolders in one step. Both UI rename commit paths (the Missions tab mission title, the Recordings tab root-folder rename) route through it; default names are seeded from `AutoGeneratedRootGroupName` so the two match from creation.

**A mission is a flight, a vessel is a ship** (owner ruling 2026-12-04). One mission can carry several ships, so a mission rename never renames a ship, and a ship rename never renames its mission. A ship is renamed from its own Missions-tab row (section 9) or its Recordings-tab row; both record a vessel name decision (`docs/dev/design-vessel-and-mission-names.md` ruling 9, 7.2). The Timeline's Launch row names the mission ahead of the ship when the two differ (`docs/parsek-timeline-design.md` 5.2).

**No manual folders** (owner ruling 2026-12-09, todo MANUAL-FOLDERS-REMOVED). The Recordings tab's folders are the missions' own auto folders (root, `/ Debris`, `/ Crew`) and the legacy standalone auto folders; there is no New Group button, no per-row or per-folder G (move to folder), S or X (disband), and no folder picker. A double-click renames only a mission's root folder (`RecordingsTableUI.CanRenameFolder`, through `MissionGroupLink`); any other folder header only expands or collapses. On a cold load, after the trees and their save membership are in memory, `ManualFolderFoldBack` (through `ParsekScenario.ApplyManualFolderFoldBack`, called by `ParsekScenario.HandFolderMembershipToLoadedRecordings`) folds an older save's hand-made folders back:

- A folder is an auto folder when it is any tree's root / `/ Debris` / `/ Crew` folder or any recording's standalone auto folder; a protected folder holds a recording this build did not load (an inert tree's member, a newer build's recording) or belongs to a tree with no mission folder, and passes through verbatim. Every other folder is manual.
- A recording loses its manual memberships. Of its OWN tree's three auto folders it keeps only its target (debris in `/ Debris`, an EVA kerbal in `/ Crew`, the rest in the root). A membership in another tree's auto folder stays, because orphan adoption (`RecordingGroupStore.AdoptOrphanedRecordingsIntoTreeGroup`) puts recordings there; the accepted cost is that a recording a player moved by hand into another mission's folder stays there. A recording left in no auto folder goes back into its target (or its own standalone folder). An auto folder named in another letter case is respelled to its own spelling.
- Nesting keeps only `/ Debris` and `/ Crew` under their own root (added when missing) and protected entries; a mission nested in a player folder comes back to the top. A hidden flag stays on every folder still named.
- A recording whose folders the fold changed gets `Recording.FolderMergeHold` (saved as the optional key `folderMergeHold = True`, an additive key, no format bump): different folders used to keep `RecordingOptimizer.CanAutoMerge` from joining two pieces of one flight, so the hold keeps them apart after the fold and later loads never join rows the player's folders kept separate. Splits and clones carry it, and a tree commit's replace keeps it.
- One Info line `[GroupHierarchy] Manual folders folded back into mission folders reason=cold-load: ...` when anything changed (a Verbose "nothing to fold" line otherwise); no screen message, no save format bump, and per-recording flags (playback, loop, hidden) are untouched. In-session loads keep memory's folders (`LoadReconcilePolicy` GroupHierarchy), so only a cold load folds.

Rules (owner, 2026-12-07):

- **A. Recordings hold ids, never folder names.** A folder (a mission's auto root / `/ Debris` / `/ Crew` folder, a legacy standalone auto folder, or a protected folder the fold-back keeps) has its own id and its own list of recording ids. Renaming a folder or a mission never edits a recording entry in the save.
- **B. A mission can take any name.** When the typed name is already a folder name (compared case-insensitively, the vacated names of the folders being renamed excluded; a folder that only recordings this build did not load are in, such as an inert tree's, counts as taken), the root folder takes the next free `Name #2`, `Name #3` (`RecordingGroupStore.GenerateUniqueGroupName`) and the mission keeps the exact typed name. A rename from the Recordings tab renames the mission to the typed name the same way. A numbered folder is never renumbered later, even when the original name frees up. The derived `/ Debris` and `/ Crew` children follow the root's new folder name (numbered too if taken); a child the player renamed by hand is left alone.
- **C. Older builds** (owner-accepted, corrected 2026-12-07). A save written by this build stores folders only in the save-wide `FOLDERS` node, which Parsek 1.0.4 and older ignore: there the save shows no folders at all (every recording in one flat list, the auto mission folders included, and the mission-to-folder link has nothing to act on), while recordings, missions and everything else still load. If 1.0.4 then saves, the folder layout is gone for good, even back on this build.

**Save shape (`parsekSaveFormat = 2`).** The PARSEK scenario node carries

```
FOLDERS
{
    hideActive = False        // only when the hide-active toggle is off
    FOLDER
    {
        id = <32 hex>
        name = Kerbal X
        parent = <parent folder id>   // nested folders only
        hidden = True                 // hidden folders only
        rec = <recording id>          // one per member, sorted
    }
}
```

`RECORDING` nodes no longer write `recordingGroup`; a tree writes `autoGeneratedRootGroupId` / `autoGeneratedDebrisGroupId` / `autoGeneratedCrewGroupId` instead of the three folder names; `GROUP_HIERARCHY` and `HIDDEN_GROUPS` are no longer written. In memory the folder model stays name-keyed (`Recording.RecordingGroups`, the hierarchy and hidden sets); `GroupHierarchyStore` (its "Folder identity" region) keeps the name -> id registry and derives `FOLDERS` at save time from every recording the save holds (committed, pending, the active tree). A `rec` id that names no loaded recording (an inert newer tree, a recording another build owns) is kept verbatim and written back.

**Upgrade (save format 1 -> 2).** `ParsekScenario.OnLoadFlowPrologue` classifies the PARSEK node's `parsekSaveFormat` and, for an Upgradable node, runs the registered step `RecordingGroupStore.UpgradeScenarioNodeToFolders` on a copy (every load kind runs the prologue: cold, plain rewind, Re-Fly start, in-session); the copy replaces the node for the rest of that load, while the backup and fault holds keep the original. The step turns each `recordingGroup` into folder membership, tree auto folder names into ids, and `GROUP_HIERARCHY` / `HIDDEN_GROUPS` into folder parents and hidden flags. The legacy readers stay as a permanent fallback, so a node the step could not upgrade still loads. Folder state is still read from the save only on a cold load (`LoadReconcilePolicy` GroupHierarchy: in-session loads keep memory); trees read on any load resolve their folder ids against the in-memory registry first, so a folder renamed after a quicksave stays renamed.

---

## 9. The Missions UI

`UI/MissionsWindowUI.cs` draws the Missions tab, the first tab of the `Parsek - Missions`
window (`UI/RecordingsTableUI.cs` owns the chrome). The measured layout - every column, width,
button and hover - is `docs/dev/design-gui-inventory.md` section 3.2; the Basic / Advanced split
is `docs/dev/design-ui-basic-advanced.md` section 4.5. In short:

- Rows: one per physical vessel or EVA kerbal (`MissionVesselRowBuilder.Build`), indented by
  separation lineage, never by time; debris is not a row (it rides its parent). Another
  mission's vessel recorded into the flight (a partner flown to a dock, or its half after an
  undock) is a row beside the ship, not under it. At an undock where the docked pair kept the
  other mission's identity, the ship's row continues into the ship's own post-undock leg
  (`MissionVesselRowBuilder.ResolveUndockSides`, the same own-side rule as the Log's Undocked
  row), and the row's `Fly` / `Seal` is that post-undock flight's. In Advanced a vessel with
  more than one interval expands into its interval rows. Chapter header rows group
  rows, and `Docked partner:` rows name a dock with another mission's vessel, each with a
  `Go to` that opens that mission.
- Ship rename (owner ruling 2026-12-04): a double-click on one of the mission's own ship rows
  opens an in-place field (the title editor's idiom: Enter or a click elsewhere commits, Escape
  cancels) that renames that ship through the vessel-name store, never the mission. EVA kerbal
  rows and partner rows (another mission's ship) refuse, with a log line and no message; the
  row's hover ends `Double-click to rename this ship.` where the rename is offered.
- Columns: `#`, `Missions and vessels`, `Start time`, `Start event`, `End event`, `End time`,
  and one `Interact` column that carries every per-row action. The header and every row kind
  lay out the same columns in both modes.
- The mission bar is two table rows. Line 1: index, bold title (double-click renames, through
  `MissionGroupLink`), then right-aligned (Advanced) `Warp to...` and `Profile`; dates
  and events; `Watch`. Line 2: the collapse caret in the `#` column under the index (a
  clickable glyph, down while the rows show and right while they are hidden, hover
  `Collapse this mission` / `Expand this mission`), the muted summary (body, duration, crew,
  outcome, and in Advanced the amber `Next launch T- ...` of a looping mission), then
  (Advanced) `Loop [x] every [N] [unit]`, then `Log` under `Profile`; `Rewind` or `Forward` in the Interact
  column under `Watch`, at the same width. A route-bound tree draws a `Route` button instead of the loop row (both modes, left of Log; it opens the Logistics window on that route).
- Loop toggle (`CommitMissionLoopToggle` -> `MissionStore.SetLoopEnabled(mission, on, UT)`) is
  not drawn on a route-bound tree (`RouteTreeGuard` mutual exclusion: logistics is the
  downstream consumer).
- Period cell (`DrawMissionLoopPeriodCell`): an editable launch-to-launch interval plus a unit
  button cycling `sec` / `min` / `hr` / `auto` when not locked; a read-only value (`~6.4d`, a
  range for a zero-drift schedule) when phase-locked or re-aimed, with the basis (`Mun window`,
  `varies`, `<target> transfer`) and the locked-state sentence in the hover.
- Include checkboxes (Advanced): per vessel, per interval and per chapter, bound to
  `Mission.ExcludedIntervalKeys` (start / end trim, no cascade); the partner-journey link
  toggle binds `Mission.IncludedForeignDockLinkIds`.
- `Warp to...` (`DrawMissionWarpToWindowButton`, Advanced): fast-forwards to the mission's next
  relaunch after a confirm dialog; drawn in every Advanced state and greyed with its reason
  until the mission loops, has a built unit and a relaunch ahead, in a warp-capable scene.
- The countdown on the summary targets the engine's ACTUAL next relaunch (off the real
  `LoopUnitSet`, not the next faithful P-window), also for a free loop and one that cannot line
  up (`BuildSummaryNextLaunchText`); a warned countdown and an unaligned one end in `(!)` with
  the reason in the summary's hover. No countdown while a station loop waits for its line-up.

- `Profile` (both modes, at the right end of the title line, `Log` under it): opens the
  mission's Mission Profile window, a read-only tree of the flight's phases, burns and events
  per vessel (`docs/dev/design-mission-profile.md`). The Recordings tab reads the same plan:
  under each vessel its rows are grouped under bold section headers named after the Profile's
  sections (`Ascent`, `Kerbin orbit - Transfer to Minmus`), derived at draw time and stored
  nowhere; every row stays one recording (owner ruling 2026-12-03, design-mission-profile.md
  4.9). The Recordings tab draws its tree like the Profile window (owner request 2026-12-04):
  rows one default button high, 14 px of indent per level and no tree connector glyphs, folder
  names and section headers bold, leaf names regular; the Missions tab and the Kerbals window
  keep their connectors.

The display computes periodicity via `ComputeMissionPeriodicity` and the real unit via
`GetLoopUnitSet` (built with `FlightGlobalsBodyInfo.Instance`, suppressing the pipeline log
flags).

---

## 10. Edge Cases

1. **Empty / single-leg selection.** A mission with one included leg loops as a degenerate span (member window == span). Handled by the same path; no overlap.
2. **Member id not in CommittedRecordings.** The adapter skips ids not currently committed; the unit is built from whatever resolves. Out-of-range indices are never handed to the engine (consumers guard bounds but assume positional alignment).
3. **Excluded interval key no longer resolves after topology change.** `ReconcileSelections` drops it and WARN-logs, so id churn fails loudly instead of silently re-including a dropped branch.
4. **Re-split / re-merge of an included through-line.** Safe: the optimizer preserves the earliest segment's id, so the excluded boundary keeps matching and new sub-legs auto-join (Section 5.4).
5. **A genuinely new branch (e.g. a re-fly supersede split).** Under the excluded-id model it defaults to INCLUDED. Accepted for v1 (14.1).
6. **Two looping Missions on the same tree.** Forbidden by `SetLoopEnabled` (clears same-tree siblings) and re-enforced by `NormalizeOneLoopPerTree` on load (keeps the first per tree, warns on clearing extras); a defensive first-claimant guard in the builder covers a hand-edited save.
7. **Period < span.** The mission overlaps itself in every scene, one copy per launch.
8. **A merged Re-Fly.** The tree keeps the replaced attempt, and nothing that is stored moves: `MissionStructureBuilder.Build`, the interval keys and a mission's or route's excluded keys stay over the whole tree. `MissionCountingFlight` (`MissionCountingFlight.cs`, `MissionCountingRows.cs`) is the one step that takes the replaced recordings out, by the supersede rows playback hides by, and joins the new attempt to the piece it flies on from. The loop unit, the Missions tab rows and summary, the mission Log and the digest read it; the tab, the Log and the digest say `Flown again from here` once, where the new attempt starts. A vessel that left the replaced attempt and was not flown again still counts and stays a member. A running Re-Fly has no row yet and changes nothing until it merges.
8. **Loop enabled mid-flight, before the span completes once.** The first-play floor clamps the anchor to `>= spanEndUT` (the recorded end), so the first relaunch waits for the first real play to finish; a predicted fall still in the air is not waited for and keeps playing in flight.
9. **Phase-lock config that is over-constrained.** The best-fit window's residual exceeds tolerance; the countdown carries `(!)`, still launched on cadence (fail closed to faithful).
10. **Rendezvous / dock at another planet.** Supported for one station (M-MIS-4): the arrival is held until the station is in place, jointly with the landing site when the mission also lands, or for the station alone when no wait of up to 64 of its laps suits both. Two different stations in one mission stay `UnsupportedRendezvous` and loop on a timer.
11. **2+-moon destination.** A 2+-moon RESONANT destination (Jool's inner three) is now SUPPORTED: it engages `ArrivalHoldPlanner.ComputeMultiMoonConfigHold` on the joint configuration period (M-MIS-6, Section 14.4). An incommensurate moon pack (Bop / Pol) finds no aligned window and ambers to the faithful replay. The retired 2+-moon reject was `DestinationConstraintExtractor`'s `MaxConstrainedMoons` gate, NOT `ReaimClassifier` (which only guards the heliocentric single-hop shape: the target must be a direct Sun child - Jool passes). A deep / multi-hop chain (target reached via another moon, or a second heliocentric leg) is still declined by `ReaimClassifier` and stays faithful (deferred, M-MIS-7).
12. **Re-aim window where the Lambert solve does not converge.** `BuildWindowSegments` returns null; that window degrades to the un-aligned faithful (Bug-2) render, surfaced as a distinct state, never garbage.
13. **Debris whose UT-covering leg is excluded while an overlapping leg is included.** It does not ride (it belongs to the leg it physically left). Acceptable v1; the adapter must not assume "parent leg" means the anchor parent.
14. **A save holding a legacy clone (a second Mission on one tree).** `MissionStore.Load` keeps the tree's first Mission and drops the rest, one `[Mission]` Info line naming them; a loop or selection set only on the clone goes with it.
15. **Rename collides with an existing folder name.** The mission takes the exact typed name and the root folder is numbered `Name #2` (rule B, section 8); the rename is never refused for a collision, and no folder is renumbered later.
16. **Cold load with UT not yet ready.** Periodicity display and loop scheduling read `Planetarium.GetUniversalTime()` only from live scenes; the store load itself does no UT-dependent pruning.
17. **A loop that starts inside a recording (a supply route's span floor, 6.1).** The ghost of the member that holds the floor is spawned at the floor UT, not at its recording start: its part events before the floor are applied silently (`PrimeLoadedGhostForPlaybackUT`, no transient FX), so it appears landed with its drills out and converters running and nothing puffs or explodes at the spawn.

---

## 11. What Doesn't Change

- The recording / tree data model, the optimizer, and `RecordingTree.BranchPoints`: consumed read-only. No mission code mutates a recording.
- The ghost playback engine's per-recording, non-unit playback path: a recording not in any active unit plays exactly as before.
- The Recordings window's own grouping (debris / crew / chain blocks): the Missions tab is an additional view, not a replacement.
- KSC / Tracking Station per-recording lifecycle and map presence: the span clock drives positioning, but the ghost / orbit-line lifecycle is the existing one.
- Save format for everything except the new `MISSION` nodes.

---

## 12. Out of Scope

- Supply runs and supply routes (logistics, the layer above Missions). Deferred to `docs/parsek-logistics-supply-routes-design.md`. Logistics consumes the Missions API read-only; the only mission-side coupling is the `RouteTreeGuard` mutual-exclusion check in the Loop toggle.
- True concurrent rendering of ONE recording on several Mission clocks (one ghost per Mission of the same recording). One-loop-per-tree sidesteps the single-owner conflict; deferred to logistics.
- Generalized destination-SOI alignment beyond the 2+-moon "mini star system" case: moons-of-planets and multi-hop chains (M-MIS-7).

---

## 13. Backward Compatibility

Save-format policy: `docs/dev/design-save-format-policy.md` (1.0 baseline `selectionSchemaGeneration = 1`; a newer generation is warned once per load and written back as loaded, and a `MISSION` node's unknown keys and child nodes round-trip verbatim). The Mission nodes are additive `.sfs` content; a save without them loads with default Missions auto-created per tree by `EnsureDefaultsForTrees`. There is no recording-format or schema-generation change in this subsystem (it reads the existing tree topology). `Mission.Load` defends every field with TryParse + a field-default fallback, so a partially-written or older `MISSION` node loads to sane defaults rather than failing. Derived read models are recomputed every build, so no derived state can go stale across a version change.

---

## 14. Open Questions (deferred gaps)

These were settled-as-deferred at design time; most have since shipped (14.1 / 14.2 / 14.3 / 14.4 are RESOLVED below, leaving M-MIS-7 intra-SOI re-aim as the sole remaining gap). See `docs/dev/design-mission-abstractions.md` open questions 1-8 and `docs/dev/design-mission-periodicity.md` Phase 4 for the design discussion. The ordered, investigated completion plan for these gaps (with requirements and reuse mandates) was the **M-MIS milestone roadmap**, now in `docs/dev/done/todo-and-known-bugs-v13.md` (what is left: "Missions feature completion milestones" in `docs/dev/todo-and-known-bugs.md`): 14.1 -> M-MIS-9, 14.2 -> M-MIS-5, 14.3 -> M-MIS-8, 14.4 -> M-MIS-3 (inclined / eccentric targets) + M-MIS-6 (multi-moon window alignment) + M-MIS-7 (intra-SOI re-aim); looped rendezvous / station-dock alignment (not in the original list) is M-MIS-4.

### 14.1 New branches default to included (RESOLVED - M-MIS-9, 2026-06-12)
Original gap: a genuinely new branch added after a Mission was defined (most realistically a re-fly supersede split) defaults to INCLUDED under the excluded-id persistence model - acceptable for Missions themselves, but risky once logistics persists routes on top of Missions. Shipped for that risky consumer: routes freeze their backing selection to the creation-time member set (`Route` creation-time member freeze, PR #1127, including the positional-key hole fix), and route recovery credit is scoped to the creation-time source tree (M-MIS-9-R1, PR #1129), so a post-creation branch can no longer silently join a route's backing selection. Mission selections deliberately keep the default-included excluded-id model; plan: `docs/dev/done/plans/plan-mmis9-route-branch-freeze.md`.

### 14.2 Dock is not an interval boundary (RESOLVED - M-MIS-5 P1, 2026-07-04)
Shipped: `MissionCompositionBuilder.BuildNode` now emits an interval edge at every Dock / Board MERGE UT on the continuing line (gated on the run member's `OriginBranchPointType`), so the docked stretch is its own selectable sub-interval, keyed `<parentIntervalKey>@dockM` so structural `/segN` keys never renumber. The docked interval's label rebases to the merge leg's own start-captured combined composition (undercount fixed; structural peels on a rebased base subtract the departing leg's crew too). Route render windows now end at the last DOCK (the realized route cycle re-aligns to DispatchInterval). Remaining logistics lift (accepting undock-to-undock shuttle runs) is M-MIS-5 P2a/P2b; plan: `docs/dev/done/plans/plan-mmis5-dock-interval-boundary.md`.

### 14.3 Cross-tree foreign dock (RESOLVED - M-MIS-8, 2026-07-07)
Shipped: a mission whose vessel was docked by a foreign tree's vessel can include that link's PARTNER JOURNEY (the docked stretch + its post-undock offshoot in the foreign tree) via an explicit "Partner journey" affordance in the Missions window. The Mission stays single-tree and persists only the included dock-link ids (`Mission.IncludedForeignDockLinkIds`, sparse `foreignDockLink` codec key - pre-existing missions round-trip byte-identically); the link and journey derive live via the same PID + launch-guid claim rule `GhostChainWalker` uses (`MissionCrossTreeDock`). Foreign members join the loop unit on ONE shared span clock; periodicity / re-aim fail closed to faithful for cross-tree units (two trees = two launches). Design note: `dev/design-mission-crosstree-dock.md`.

### 14.4 Destination-SOI alignment generalization (RESOLVED - M-MIS-6, 2026-07-08)
Shipped in 0.10.3 with `JoolConfigHoldInGameTest` as the automated merge gate: the 2+-moon "mini star system" case (Jool's resonant inner three) now aligns via a per-loop configuration hold, generalizing the earlier single-constrained-moon arrival hold. `DestinationConstraintExtractor` emits the full multi-moon set (all `MoonConfigs` plus the constrained moons' landing rotations in `MoonRotations`) instead of rejecting - the old `MaxConstrainedMoons` gate is retired - and `ArrivalHoldPlanner.ComputeMultiMoonConfigHold` owns the hold on the joint configuration period T_config (a whole number of anchor-moon periods, found by the joint recurrence scan) with the finite aligned horizon surfaced on engage. Incommensurate moon packs (Bop / Pol) find no aligned window and fail closed to the faithful replay with an AMBER arrival state (not a silent exclusion). Design note: `docs/dev/design-mission-multimoon-alignment.md`. A lone destination moon (Kerbin -> Duna -> Ike, no Duna landing) takes the same hold since 2026-11-07 (design note section 9). Loops that start at a moon and end at another moon of the same planet (Laythe -> Vall) wait for both moons since 1.0.2 (7.4, rule 4a). Loops from a moon to another PLANET are not aimed yet (todo REAIM-MOON-LAUNCH).

---

## 15. Diagnostic Logging

Log format is fixed: `[Parsek][LEVEL][Subsystem] message`. All mission builders carry a `SuppressLogging` flag toggled by per-frame UI / route callers to avoid flood.

| Tag | Owns |
|-----|------|
| `[Mission]` | Store lifecycle (defaults, legacy-clone drop, prune, reconcile, set-loop, normalize, rename), structure-build summary, loop-unit build summary + collision warns, group-link rename, Watch enter / exit |
| `[MissionPeriodicity]` | Phase-lock APPLIED (Info) / SKIPPED (VerboseRateLimited per-tree); constraint extract / solve summaries |
| `[Reaim]` | Re-aim ENGAGED / PAD-ALIGN / ARRIVAL HOLD (Info); eligible-but-invalid / not-re-aim (Verbose); per-loop hold (VerboseRateLimited, keyed on mission identity) |
| `[ReaimDiag]` | One-shot Verbose segment / cut dumps for save-reload diagnosis |
| `[RouteGuard]` | Loop toggle blocked when the tree is route-bound |

Key event sites: `SetLoopEnabled` (Info, `MissionStore.cs`), `ReconcileSelections` / `NormalizeOneLoopPerTree` (Warn), structure-build summary (`MissionStructure.cs`), loop-unit collisions, phase-lock decision, re-aim engage / pad-align / arrival hold (all `MissionLoopUnitBuilder.cs`). The engine counts inactive-unit frame skips under `MissionLoopUnitInactive` (`GhostPlaybackEngine.LoopFalls.cs`, `GhostPlaybackEngine.Diagnostics.cs`). Convention: per-build / per-frame summaries are batch-counted and logged once (VerboseRateLimited), never per-item.

---

## 16. Test Plan

### 16.1 Unit tests (`Source/Parsek.Tests/`)

- **MissionStructureTests** - leg fork-tree derivation: debris exclusion, sequence / branch edges, merges, roots, continuation flagging.
- **MissionCompositionTests** - composition intervals, structural vs crew peels, label formatting, atom expansion, event-name mapping.
- **MissionLoopUnitBuilderTests** - trimmed member windows, span / cadence derivation, owner selection, collisions, `ComputeTrimmedMemberWindows`, `BuildSignature`, `QuantizeCadenceToMultipleOfP`.
- **MissionStoreTests** - defaults, prune, reconcile, `SetLoopEnabled` (one-loop-per-tree + concurrent cross-tree), normalize, the legacy-clone drop on load, find / rename.
- **MissionGroupLinkTests** - main-mission <-> root-group rename, subgroup cascade, collision numbering (rule B), default-name seeding.
- **MissionSpanClockTests** - `TryComputeSpanLoopUT` math: phase anchor, boundary epsilon, inter-cycle tail, loiter cuts, arrival hold, schedule path.
- **MissionPeriodicityTests** - `ExtractConstraints` rules, `Solve`, dominant / anchor selection, joint best-fit, `NextWindow`, `CircularPhaseError`, transited-body modes.
- **MissionZeroDriftScheduleTests** - `TryBuildRelaunchSchedule`, near-coincidence search, throttle / anchor behavior.
- **MissionsWindowPeriodicityDisplayTests** - period / TTL display formatting, phase-locked vs scheduled vs re-aim labels, approx-period formatter.
- **MissionsWindowSortTests** - mission-row sort keys + tiebreakers.

Re-aim carries its own non-`Mission*` test files (Lambert, window planner, loiter compressor, arrival hold, playback resolver).

### 16.2 In-game tests (`InGameTests/`)

- Span-clock single-ghost wrap, watch-follows-member across a member boundary, debris-follows-span (lifted from `design-chain-auto-loop`).
- Zero-drift reschedule in-game verification.
- Re-aim Duna One (s15) arrival-hold playtest (manual; the cross-parent landing alignment that cannot be CI-verified).

### 16.3 Coverage gate

`ParsekScenario` OnSave / OnLoad cannot be driven from xUnit (needs live Planetarium / Unity); hookup is covered by the source-text gate pattern, with the round-trip exercised in-game.

---

## 17. Implementation Status

| Area | Scope | Status |
|------|-------|--------|
| Mission abstraction | Read models (structure / through-line / composition) + Missions window | Done (PR #958) |
| Whole-mission looping | Mission -> LoopUnitSet adapter, span clock lifted, flight / KSC / TS parity, self-overlap, concurrent (one per tree) | Done |
| Periodicity | Constraint extract + solve, single + joint best-fit, phase-lock, TTL / faithful-period UI, first-play floor, "Warp to..." | Done (PR #963) |
| Zero-drift reschedule | Non-uniform schedule for drifting multi-constraint configs | Done |
| Name / group link | Mission name <-> root group sync | Done (PR #977) |
| Folders by id | Folders saved by id with their recording ids (`FOLDERS`, save format 2); a mission may take a used name and its folder is numbered (section 8) | Done (PR #3068, 2026-12-07; lane MF-1) |
| Mission vs ship names | Ship-row rename in the Missions tab; mission name on the Timeline Launch row; a mission rename never renames a ship (sections 8, 9) | Done (PR #3035, 2026-12-04; lane VN-15) |
| No manual folders | The Recordings tab's hand-made folders removed; an older save's folded back into missions on a cold load (section 8) | Done (PR #3128, 2026-12-09) |
| Interplanetary re-aim | Per-window Lambert transfer, loiter compression, pad-align, arrival hold | Done (PR #981 / #982, #1024 / #1026 / #1030) |
| Dock as interval boundary | Isolate a docked stretch for looping | Done (14.2, M-MIS-5 P1) |
| Cross-tree foreign dock | Loop a shared docked journey from the partner side | Done (14.3, M-MIS-8) |
| Looped rendezvous / landing + station dual arrival | Joint arrival hold via `DestinationArrivalSolver.SolveArrivalWindow` / `ArrivalHoldPlanner.ComputeJointArrivalHold` | Done (M-MIS-4) |
| Inclined / eccentric targets | Non-equatorial / eccentric destination arrival alignment | Done (M-MIS-3, code-complete) |
| Destination-SOI 2+-moon alignment | Joint config-hold for a resonant "mini star system" (Jool) | Done (14.4, M-MIS-6) |
| Destination-SOI multi-hop / moons-of-planets | Arrival alignment for deep / multi-hop chains | Deferred (M-MIS-7) |
| Route span floor | A supply route's backing mission may start its span inside a recording (`SpanStartFloorUT`, the mining-site start; 6.1, 7.3); player missions unchanged | Done (PR #3193, 2026-12-12) |

New source files: `Mission.cs`, `MissionStore.cs`, `MissionStructure.cs`, `MissionThroughLine.cs`, `MissionComposition.cs`, `MissionIntervalSelection.cs`, `MissionLoopUnitBuilder.cs`, `MissionPeriodicity.cs`, `MissionGroupLink.cs`, `MissionCrossTreeDock.cs`, `UI/MissionsWindowUI.cs`, `Reaim/*`, plus the new span-clock partial `GhostPlaybackLogic.SpanClock.cs` (loop-unit types + `TryComputeSpanLoopUT`) and the loop-unit consumption additions to `GhostPlaybackEngine.cs`.

---

## 18. Code Layout / Implementation Map

| Concept | Code |
|---------|------|
| Mission entity | `Mission.cs` |
| Store + lifecycle + loop control | `MissionStore.cs` (`SetLoopEnabled`, `NormalizeOneLoopPerTree`) |
| Structure / through-line / composition | `MissionStructure.cs`, `MissionThroughLine.cs`, `MissionComposition.cs` |
| Interval start / end trim | `MissionIntervalSelection.cs` (`ComputeRenderWindows`) |
| The flight that counts after a merged Re-Fly | `MissionCountingFlight.cs`, `MissionCountingRows.cs` |
| Member windows from the selection | `MissionMemberWindows.cs` (`ComputeTrimmedMemberWindows`) |
| Mission -> loop units | `MissionLoopUnitBuilder.cs` (`Build`, `BuildSignature`) |
| Span clock + loop-unit types | `GhostPlaybackLogic.SpanClock.cs` (`LoopUnit`, `LoopUnitSet`, `LoopCut`, `TryComputeSpanLoopUT`) |
| Engine consumption | `GhostPlaybackEngine.LoopUnits.cs` (`SetLoopUnits`, `UpdateUnitMemberPlayback`) |
| Periodicity | `MissionPeriodicity.cs` (`ExtractConstraints`, `Solve`, `TryBuildRelaunchSchedule`) |
| Re-aim | `Reaim/ReaimClassifier.cs`, `ReaimWindowPlanner.cs`, `ReaimLoiterCompressor.cs`, `ArrivalHoldPlanner.cs`, `ReaimPlaybackResolver.cs`, `ReaimedTrajectory.cs`; the solver `Trajectory/UvLambert.cs` |
| Name / group sync | `MissionGroupLink.cs` (`RenameMissionGroup`) |
| UI | `UI/MissionsWindowUI.cs` (`DrawMissionsTabContent`, `DrawMissionHeader`, `ShowsLoopAuthoringControls`, `GetLoopUnitSet`), `MissionPresentation.cs`, `MissionVesselRows.cs` |
| Serialization | `Mission.Save` / `Load` (`Mission.cs`), `MissionStore.Save` / `Load`, `ParsekScenario.cs` |

---

## References

- [`design-mission-abstractions.md`](dev/design-mission-abstractions.md) - the abstraction-hierarchy design note (the 5-layer model, the Missions UI, span-clock integration, docking v1, open questions). Consolidated here.
- [`design-mission-periodicity.md`](dev/design-mission-periodicity.md) - the periodicity design note (constraint model, P-solve, the re-aim flexibility chain L0-L9, arrival hold / pre-landing trim, destination-SOI arrival-UT solve, feasibility envelope). Consolidated here; consult it for the deep re-aim derivation.
- [`done/design-mission-tree.md`](dev/done/design-mission-tree.md) - the earlier mission-tree exploration.
- [`done/plans/reaim-interplanetary-transfers.md`](dev/done/plans/reaim-interplanetary-transfers.md) - the re-aim implementation plan.
- [`parsek-logistics-supply-routes-design.md`](parsek-logistics-supply-routes-design.md) - the DOWNSTREAM consumer (supply runs / routes built on this subsystem). Logistics depends on Missions, not the reverse.
- [`parsek-flight-recorder-design.md`](parsek-flight-recorder-design.md), [`parsek-recording-finalization-design.md`](parsek-recording-finalization-design.md) - the recording / tree data model this subsystem reads.

*Consolidated 2026-06-09 from `design-mission-abstractions.md`, `design-mission-periodicity.md`, and the shipped implementation (PR #958 / #963 / #977 / #981 / #982 / #1024 / #1026 / #1030).*
