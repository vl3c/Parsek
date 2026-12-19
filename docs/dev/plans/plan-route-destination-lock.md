# Plan: a route between two orbiting stations is locked to its destination (todo ROUTES-FINISH-1-0-6 item C3)

Status 2026-12-19: rev 2, analysis and plan; step 0's characterization cells are merged
(`Source/Parsek.Tests/RouteDestinationLockTests.cs`, PR #3317); step 1a is BUILT on branch
`claude/route-destination-lock-1a` (not merged; built on the recommended answers to Q1, Q2 and Q4,
the choice in `RouteBackingMission.ChooseDestinationStopIndex`; lane LSD-6's hold half authored,
not flown, needs PR #3319); steps 1b, 2 and 3 are not built. Rev 1 was read on branch `claude/project-thread-12v8z1` at 658937c15 (main
12cd82b plus the route docs of PR #3313); rev 2 takes in the Fable review of 2026-12-19 (section 11
lists every change) and was re-read on main 59c45e928, whose `Source/` is identical to 658937c15's,
so every line number below still holds. Index: `docs/dev/supply-routes-index.md`; the 1.0.6 plan of
all the route work is `docs/dev/plans/plan-routes-1-0-6.md` (this plan is its feature F2, tasks
T2.0 to T2.3). Build order (index section 6, item 3): build after the trajectory solver thread's W1
orbit-arrival PR merges, because both change `Missions/MissionLoopUnitBuilder.cs` (section 8). The
owner questions of section 9 are open; the plan marks every choice that waits on them.

The owner's ruling (2026-12-16 decision card "Lock to the destination", todo ROUTES-FINISH-1-0-6 C3):
a route between two orbiting stations is locked to its DESTINATION station: the launch is timed to
it, the approach closes on the live station, and the route holds when that station is moved; the
start station only holds (pauses) the route. Also binding: looping is done "as close to the
original flown route structure as possible" (A3), cargo arrives when the route ship is seen to dock
(A2), and a moved start station pauses the route (R14, `plan-route-loop-start-choice.md` section 1;
T2 of the same plan: hold when either station is off its recorded orbit).

How to read the evidence tags:

- `[log]` a KSP.log line quoted in todo ROUTES-FINISH-1-0-6 A3 from LSD-5's archived flights
  `2026-12-18_1815` and `_1933` (results archive on the owner's PC; not re-read in this pass).
- `[scan]` a read-only scan of a committed fixture save, run in this pass.
- `[read]` read from the source at the cited file and line; NOT run.
- `[cell]` pinned by a step 0 characterization cell in `RouteDestinationLockTests` (run, green).
- `[doc]` a statement of a repo document (an owner ruling, an as-built note).
- `[proposal]` this plan's choice, not an owner ruling.

Source paths are relative to `Source/Parsek/` unless they start with `docs/`, `harness/` or
`Source/Parsek.Tests/`. Line numbers are those of 658937c15.

## 1. Summary

1. Today a two-station route is never timed to its destination `[log]`. Which lock it gets depends
   on what the recording holds: with a Relative section anchored to the START station in the
   route's windows the mission meets "two stations" (`StationLockState.MultipleStations`), no live
   read is taken, the extraction keeps a period-only `VesselOrbital` constraint on the START station
   and the loop is phase-locked to it with no live bias (`_1933`); with anchors on both stations the
   extraction rejects the rendezvous (`Support.UnsupportedRendezvous`), the loop is not phase-locked
   at all, and only the destination's reading survives (`_1815`).
2. Consequences today: in the `_1933` shape a moved destination does NOT hold the route (no reading
   names it); in the `_1815` shape the hold works but the launch is untimed. In both, no live
   approach is drawn.
3. A second gap the LSD-5 lines do not show, found in this read: a route that starts in orbit (a
   Stop start or a mid-tree docked origin, the whole two-station case) has no launch-pad constraint,
   so even a correct destination lock is its ONE constraint. `TryBuildRelaunchSchedule` needs two
   (`Missions/MissionPeriodicity.cs:1557-1558`), so no station-locked schedule is built, and without
   one no station approach plan is built (`Missions/MissionLoopUnitBuilder.cs:657`,
   `Missions/StationApproachPlanBuilder.cs:40-44`) and the engine draws no live approach
   (`Ghost/GhostPlaybackEngine.StationApproach.cs:250-256`). C3 has to close that too.
4. The fix, for a route's backing mission only `[proposal]`: the route names its destination
   station and its dock UT to the backing mission (runtime fields, nothing saved); the extraction
   and the station lock then consider only that station (other stations' anchors and docks are
   logged and ignored, and so is an anchor that does not resolve at all), and the lock picks the
   destination's Dock branch point by the stop's dock UT whether or not the tree docked with that
   station earlier (an in-tree destination, read like the origin undock), so the lock is `Locked`
   on the destination in both shapes; a lone locked station constraint builds a station-locked
   schedule; the approach plan uses the dock the lock chose. The start station keeps its read-only
   origin hold (`StationOriginLock`, unchanged). Every other looped mission keeps today's rules,
   `MultipleStations` included.
5. Build steps (section 7): step 0 (characterization cells, written) and 0b (a harness seam that
   moves a non-active station) need nothing; step 1a (the lock and the hold) and 1b (the reading's
   ` lock=` field) wait on W1; step 2 (the schedule and the plan) follows 1a; step 3 (several
   station stops, the round trip) waits on owner answers. Each step is a PR flown before the next.
   No save format change.

## 2. What happens today (the trace)

### 2.1 How a route's backing mission gets its constraints and lock

- The route builds a fresh `Mission` per call, id `<routeId>-backing`, never in `MissionStore`
  (`Logistics/RouteBackingMission.cs:1801` `MissionIdFor`, `:1830` `BuildMission`) `[read]`. It
  copies the excluded interval keys, the span floor (`SpanStartFloorUT`, `:1877`), the middle-stop
  render keys, and, when `HasOrbitalOriginStation` (`:1935`: not KSC, not harvest, not surface, a
  recorded origin undock), the runtime-only origin fields `RouteOriginStationPid` / `Guid` /
  `RouteOriginUndockUT` (`:1897-1903`; fields `Missions/Mission.cs:62-69`, never saved). Nothing
  names the destination.
- `MissionLoopUnitBuilder.TryBuildMissionUnit` runs the extraction
  (`Missions/MissionLoopUnitBuilder.cs:446-448`, the wrapper `ExtractPeriodicityConstraints` at
  `:1852-1867` over `MissionPeriodicity.ExtractConstraints`, `Missions/MissionPeriodicity.cs:430`).
  UT0 is the earliest member window start and SELF is that member's vessel (`:460-472`). Each member's
  Relative sections inside its window add a vessel anchor (`CollectVesselAnchorsWithinWindow`,
  `:508`). A route that starts in orbit has no surface segment, so no rotation constraint; its
  launch body is the body of the earliest orbit segment (`:528-531`).
- Step 5 of the extraction (`:701-728`) hands the anchors to `ClassifyVesselOrbitalConstraint`
  (`:2544`): each entry is resolved first (`ResolveAnchorCandidate`, `:2720`), and an entry that
  does not resolve (a pid-less section whose anchor recording is not committed or carries no pid,
  or a self-anchored section on a partner member with no pid) rejects the WHOLE rendezvous at once,
  inside the loop (`:2580-2583`), before any test of which vessel it is `[read, cell]`; anchors
  resolving to SELF are reattributed; the rest merge on identity
  (`IsSameAnchorIdentity`, `:2507`: same pid with guids not conclusively different, or a link row);
  two distinct foreign identities reject with "multiple distinct vessel anchors (multi-rendezvous)"
  (`:2640-2645`) and the extraction's Support becomes `UnsupportedRendezvous` (`:721-724`), which
  overwrites whatever the body rules set; one identity emits a `VesselOrbital` constraint with the
  LIVE period and offset = earliest rendezvous UT - UT0 (`:2686-2697`).
- `StationPhaseLock.Apply` (`Missions/StationPhaseLock.cs:89-220`, called at
  `MissionLoopUnitBuilder.cs:455-457` with the timing windows) picks the candidate
  (`StationMeetingDiagnostic.TryFindStation`, `Missions/StationMeetingDiagnostic.cs:70-96`): the
  earliest Relative section on the EMITTED constraint's station wins (an in-tree anchor counts:
  the section's anchor recording resolves to the station's pid); else the earliest foreign Dock
  branch point inside a member window (`FindForeignDocks`, `:184-249`: exactly ONE parent recording
  and it a member, target set, not claimed by the tree through
  `MissionCrossTreeDock.FindSameTreeDockClaims`, not the mission's own debris). So a dock with a
  station the tree already holds is never a candidate: a two-parent dock (the station's own
  recording is the second parent, the usual shape once an earlier undock put the station in the
  tree) or a single-parent dock whose target pid a tree recording carries from before the dock
  `[read, cell]`. `TryFindStation` has a second caller, `StationMeetingDiagnostic.Measure`
  (`:400`), the measurement line of a build whose lock did not run (`MissionLoopUnitBuilder.cs:800`). Then every foreign dock that
  is not the same station (`IsSameStation`, `StationPhaseLock.cs:240`) makes the state
  `MultipleStations`, with NO live read and the extraction untouched (`:125-136`). Otherwise the
  meeting point is read, the live station is classified once (`:148-158`), and on `Match` the
  emitted constraint is locked (bias, `StationLocked`, tolerance; `:170-177`) or, with none emitted,
  a dock-sourced constraint is added (`:178-214`) unless the extraction rejected the rendezvous, in
  which case the state is `NoConstraint` "the mission's rendezvous was rejected" (`:183-185`).
- `StationOriginLock.Read` (`Missions/StationOriginLock.cs:56-120`, called at
  `MissionLoopUnitBuilder.cs:463-469`) reads the start station at the tree's Undock branch point
  within 1 s of `RouteOriginUndockUT`, independently, and never constrains timing (state
  `NoConstraint` on Match, `:117-118`).
- `StationLoopCancel.Observe` (`Missions/StationLoopCancel.cs:385`) never cancels a backing mission
  (`AppliesTo`, `:135-138`); it keeps the destination reading (`ObserveRouteBacking`, `:499`, the
  shared `ObserveRouteReading`, `:540-597`) whenever the lock HAS a candidate; `notMatched` is true
  only for a live read that is not Match (`IsCancelled`, `:151-156`). The log line's tail is
  `FormatReading` (`:761-775`): `lock=<State>` when no live read ran, else `class= miss= ...`.
- Logistics reads the readings only: `RouteStationOrbitGate.TryGetHold`
  (`Logistics/RouteStationOrbitGate.cs:125`) checks the origin first (`TryGetOriginBlock`,
  `:104-114`), then a not-matched destination reading whose station is one of the route's orbital
  stops (`TryGetBlock`, `:77-91`, `FindStationStop`, `:189-202`, the FIRST matching stop).
- Timing: `MissionPeriodicity.Solve` (`MissionPeriodicity.cs:852`) refuses anything not Supported
  (`unsupported-no-lock`, `:860-864`); a single constraint is `single-vessel-orbital` with residual 0
  (`:933-940`), its window origin shifted by a locked bias (`:972-975`). `TryBuildRelaunchSchedule`
  (`:1538`) needs Supported and at least two constraints (`:1553-1558`, again after the Drop filter
  at `:1579`), and then refuses an empty list of other constraints (`:1642-1645`: "a uniform
  schedule == today's fixed cadence"), so a lone station constraint, locked or not, gets the fixed
  quantized cadence and no `MissionRelaunchSchedule` `[read, cell]`.
- Drawing: the approach plan is built only on a station-locked schedule
  (`MissionLoopUnitBuilder.cs:654-673`; `StationApproachPlanBuilder.TryBuild`, `:27-129`, refusing
  "no station-locked schedule" at `:40-44`). It calls `FindForeignDocks` again itself and takes
  the FIRST foreign dock on the locked station (`:52-61`), so an in-tree dock is invisible to it
  too; `LiveApproach` needs the carrier's FOREIGN-anchored Relative run reaching that dock
  (`IsStationSection`, `:220-226`), so an approach anchored in-tree to the station's own recording
  is `TimingOnly`. The engine reads the active launch and its stored leftover from the schedule,
  so without one the frame is `None` (`GhostPlaybackEngine.StationApproach.cs:250-256`).
- The station arrival hold `ArrivalHoldPlanner.StationHoldReferenceUT` (`Reaim/ArrivalHoldPlanner.cs:116`)
  is the cross-parent (re-aim) path only; a two-station route around one body never reaches it.

### 2.2 Why `_1815` and `_1933` differ

The route is the same in both flights (mid-tree origin Station A pid 2710512000, one stop at
Station B pid 2710513000), but each flight recorded its own tree `[log]`.

- `_1933`: `Station route reading seeded: ... station=2710512000 name='Station A' notMatched=false
  lock=MultipleStations -> the route runs`, then `Solve: dominant=Kerbin method=single-vessel-orbital
  ... lock=yes`, then `StationMeeting: ... source=relative station=2710512000 ... meeting=unresolved
  ... phaseLocked=True` `[log]`. Reading: the extraction emitted one `VesselOrbital` on Station A
  from a Relative section in the route's windows; `TryFindStation` took that section (relative
  wins); the foreign dock at B made it `MultipleStations` before any meeting read (hence
  `meeting=unresolved`); the extraction stayed as it was, so its single A constraint phase-locked the
  loop on A's period with bias 0 (the period-only rule) `[read, cell]`.
- The committed fixture `bdock-redock-transfer-recorded` (RDK-0's flight on the same host,
  `station-pair-lko`, stations 80 m apart) shows where an A anchor comes from `[scan]`: after the A
  undock the tug `1902b5ea` (pid 608498235) records Relative sections 471.61-474.97 and
  475.01-633.95 anchored IN-TREE to Station A's own piece `4d13592f` (pid 2710512000), all the way
  to the B dock at 633.95, because the recorder prefers an in-tree anchor in range (2300 m) over a
  foreign one, and A is 80 m away. The run ends at the B dock, so the windows hold only A anchors;
  the B dock is foreign (the B recordings start after it). That is exactly the `_1933` shape, and
  the fixture reproduces it headless over the tug's window alone `[cell]`
  (`Lsd5StartStationAnchorsOnly_MultipleStations_PeriodOnlyLockOnTheStartStation`: one unlocked
  `VesselOrbital` on A and no other constraint, `MultipleStations` with A as the relative-sourced
  candidate and no live read, no relaunch schedule).
- The same fixture also holds the review's P1 shape `[scan, cell]`: the tug undocks from B at
  640.41 and docks with B AGAIN at 958.55 (branch point `5b9fcfc5`), a dock with two parents (the
  tug `7377d372` and B's own recording `1533a138`, which the undock put in the tree), so
  `FindForeignDocks` drops it. Over that leg's window the tug's sections are anchored in-tree to
  `1533a138`, so today the extraction emits one `VesselOrbital` on B and the lock is `Locked` on B,
  relative-sourced, but its meeting is the first anchored instant (640.43, just after the undock),
  not the dock, and no lock, lead clip or approach plan can see the dock
  (`DestinationDockedEarlierInTheTree_TwoParentDock_NotForeign`).
- `_1815`: `MissionPeriodicity Solve: ... method=unsupported-no-lock ... support=UnsupportedRendezvous`
  and `StationMeeting: ... source=dock station=2710513000 ... class=Match miss=1.4m` `[log]`.
  Reading: the extraction rejected the rendezvous, so no constraint was emitted, `TryFindStation`
  fell to the dock at B (no other foreign dock in the windows, so not `MultipleStations`), the
  meeting point was read and matched, and the dock-sourced constraint was refused for
  `UnsupportedRendezvous` (`StationPhaseLock.cs:183-185`): state `NoConstraint`, with a live read.
  The destination reading therefore names B and a moved B WOULD hold this route; only the timing
  and the approach are missing `[read]`. The fixture with the tug's long approach section
  re-anchored to B by pid reproduces it `[cell]`
  (`Lsd5AnchorsOnBothStations_UnsupportedRendezvous_DestinationReadButNotLocked`: multi-rendezvous
  reject, dock candidate at B read live as `Match`, `NoConstraint` "rendezvous was rejected").
- What rejected the rendezvous in `_1815` is not in the quoted lines: the extraction's summary line
  (`ExtractConstraints: ... support=UnsupportedRendezvous` with its reason) in that KSP.log names it.
  The likely cause is two foreign identities in the windows (an A anchor and a B anchor, e.g. a tug
  section anchored foreign to B once the stock target was B), the "multi-rendezvous" reject; the
  other reject reasons (anchor not in the save, a station around a body the mission does not enter)
  fit the flight worse. That line is read on the owner's PC (task T2.0c of the 1.0.6 plan; a cloud
  agent cannot reach the results archive). It does not change the design: section 4.2 makes every
  non-destination anchor, and every anchor that does not resolve, irrelevant to a route.
- The realistic case (two stations kilometres apart) is the `_1815` shape: the departure is
  anchored to A (in range), the approach to B (A out of range), two identities, rejected.

## 3. Which station is "the destination" (proposal)

The rule `[proposal]`, computed by a new pure `RouteBackingMission.ResolveDestinationStation(route)`
over the BUILT route (a trimmed route's `Stops` are its kept stops; step 1a pins that with a test):

1. The destination is the route's LAST stop: the run ends at its first dock (A7 decision of
   2026-12-17: "a last stop ends the run there"), so it is the stop whose window the loop ends at,
   after any end trim. Its cargo direction does not matter (a last stop that only picks up still
   ends the run).
2. It is a station only when its endpoint is an orbital vessel: not surface (`Endpoint.IsSurface`
   false, the same test `FindStationStop` uses), pid set. A surface last stop gives no destination
   lock; the backing mission then keeps today's rule (one foreign station anywhere in the run still
   locks through step 3 as today).
3. The dock that is the meeting: the last stop's `RecordedDockUT` (`Logistics/RouteStop.cs:68`; the
   visit's FIRST dock since A7), else the route-level dock UT for a single-stop route. The lock
   matches the tree's Dock branch point within 1 s of it (the `StationOriginLock.UndockMatchSeconds`
   pattern), not the earliest dock on that station, so a route that visits the same station twice
   meets it at the last stop. The match is by UT among ALL Dock branch points of the tree, not
   among `FindForeignDocks`' result (review P1, 2026-12-19): a destination the tree docked with
   earlier is in the tree (its own recording is a parent of the dock, or the same-tree claim owns
   the dock), and `FindForeignDocks` drops exactly those docks (2.1). The dock found is checked to
   name the destination station (`IsSameAnchorIdentity` on its target pid / guid), and to have the
   route's carrier as a parent inside a member window.
4. A round trip whose last stop is the start station itself (A to B to A): OPEN, owner question Q2.
   The plan's recommendation is the last stop that is not the start station (B); the start station
   keeps its origin hold.
5. A route with stations at several stops (A start, B middle, C last): the destination is C. B is
   drawn as recorded; whether a moved B pauses the route is owner question Q1.
6. A trimmed route whose start is a station (a Stop start or a mid-tree docked origin): the start
   station is never the destination (rule 4 aside); `StationOriginLock` reads it as today (R14).

The route hands the result to the backing mission as three runtime-only fields beside the origin
ones: `Mission.RouteDestinationStationPid`, `RouteDestinationStationGuid`,
`RouteDestinationDockUT` (never saved, set in `BuildMission`, 0 / null / NaN = none). The Missions
module may not name Logistics, so this is the only way in, and it is the R14 precedent.

## 4. The design

### 4.1 Scope: route backing missions only

The route mode is on when `StationLoopCancel.IsRouteBackingMissionId(mission.Id)` and
`RouteDestinationStationPid != 0` (`[proposal]`). Every other looped mission, and a route whose last
stop is not an orbital station, builds exactly as today: a player mission that meets two stations
stays `MultipleStations` (no lock, extraction untouched), because the owner ruled the destination
lock for routes only, and a player mission has no recorded notion of which station is its
destination. The one generic change is 4.4 (a lone locked station builds a schedule), which also
reaches a non-route looped mission that starts in orbit and docks with one station; that side
effect is owner question Q6.

### 4.2 The extraction: only the destination counts as a rendezvous

`MissionPeriodicity.ExtractConstraints` gains an optional rendezvous focus (pid, guid; default
none, so the Missions window, the in-game finders and every existing test call stay byte-identical).
With a focus, `ClassifyVesselOrbitalConstraint` skips every resolved foreign candidate that is not
the focus identity (`IsSameAnchorIdentity`, links included) before the merge, counts them, and logs
one Verbose `ExtractConstraints: route destination focus pid=<p>: ignored <n> anchor(s) of other
vessels (<pids>), <u> unresolved` under the usual `SuppressLogging`.

An entry that does not resolve (`ResolveAnchorCandidate` returns `Rejected`: a pid-less section
whose anchor recording is not committed or has no pid, or a self-anchored section on a partner
member with no pid) is, with a focus, skipped and counted as unresolved instead of rejecting the
rendezvous (review P2, 2026-12-19). Today that return ends the whole classification inside the loop
(`MissionPeriodicity.cs:2580-2583`) before any test of which vessel the entry names `[cell]`. Its
identity is unknown, so it cannot be proven "not the destination"; it is ignored anyway because a
route's destination no longer comes from the anchors at all (the dock by UT, 4.3, names it), and an
anchor that cannot name a vessel cannot time one. Without a focus the reject stays as today. Then:

- `_1933` shape: the only foreign anchor is A, ignored: `NoForeignAnchor`, no constraint, Support
  untouched (Supported).
- `_1815` shape: A ignored, B kept: one identity, emitted on B with the live period; no reject.
- A cross-parent destination (a route to a Duna station): the focus is NOT applied when the body
  rules already set `UnsupportedCrossParent` (logged `route destination focus: cross-parent, left to
  the re-aim path`), so the re-aim arrival hold, which the W1 thread owns, sees exactly today's
  extraction. Such routes are B7's, after W1's landing step.

Threaded through `MissionLoopUnitBuilder.ExtractPeriodicityConstraints` (optional parameter) from
the one unit-build call site.

### 4.3 The station lock on the destination

`StationPhaseLock.Apply` gains the same focus (or the mission; `[proposal]`: a small
`StationLockFocus` struct, pid / guid / dock UT, `None` for every non-route caller). With a focus:

- Candidate: the destination's Dock branch point chosen by `RouteDestinationDockUT` among ALL the
  tree's Dock branch points (3.3, review P1), foreign or in-tree; a Relative section on the
  destination is the candidate instead only when it belongs to the foreign-anchored approach run
  that reaches that dock (the run rule of `StationApproachPlanBuilder.FindApproachRun`), so the
  lock's meeting instant and the plan's agree. An approach anchored in-tree to the destination's
  own recording is never that run (`IsStationSection` takes foreign-anchored sections only), so an
  in-tree destination is always dock-sourced. The relative-section search stays as today for focus
  `None`.
- Meeting point of an in-tree destination dock: read like the origin undock
  (`StationOriginLock.Read`): the position from the carrier at the dock UT, the station's velocity
  from the docked stack after it, else from the destination's OWN in-tree recording around it (the
  dock's second parent, or the recording the same-tree claim names). `FindStationRecording`
  (`StationMeetingDiagnostic.cs:290-303`) looks only in OTHER trees, so the in-tree recording is
  handed in by the focus path, not found there.
- The emitted constraint: with a dock candidate, the focus path sets the emitted constraint's
  `PhaseOffsetSeconds` to the dock UT - UT0 before locking it, so the constraint's phase reference
  and the lock's meeting are one instant. Today they agree only because the relative source meets
  at the earliest anchored instant, which is also the constraint's offset; in the P1 fixture shape
  that instant is 640.43, five minutes before the 958.55 dock `[cell]`.
- Other foreign docks (the origin's, a middle stop's) do not make `MultipleStations`: they are
  counted (`IgnoredDockCount` on `StationLockResult`) and logged.
- No destination dock found in the windows (a recording that never docked there, a broken route):
  state `NoStation` with reason `route destination dock not in the windows`; no lock, no reading;
  the route runs as an unlocked loop and Logistics resolves its endpoint as today.
- The rest is today's code: meeting point, one live read, `Match` locks, `NotMatched` holds through
  the existing reading. The emitted (relative-sourced) constraint is locked in place; with none
  emitted the dock-sourced constraint is added (its `UnsupportedRendezvous` refusal can no longer
  fire for a route, by 4.2).
- `ClipLeadToCarrierWindow` and `ComputeLeadSeconds` take the chosen dock's carrier, not the first
  dock on the station (`ClipLeadToCarrierWindow` reads the `FindForeignDocks` list today, so an
  in-tree dock is invisible to it too).
- The second `TryFindStation` caller: `StationMeetingDiagnostic.Measure`
  (`StationMeetingDiagnostic.cs:400`) writes the StationMeeting line for a build whose lock did not
  run (`MissionLoopUnitBuilder.cs:797-800`: `MeasureFromLock` when the lock has a candidate, else
  `Measure`). It gets the same focus, so a route's measurement line never names a station the lock
  would not; with focus `None` it stays as today.

Result per shape: `_1933` becomes `Locked` on B, dock-sourced, `TimingOnly` (the tug's approach is
anchored in-tree to A's piece, not to B); `_1815` becomes `Locked` on B, relative-sourced when its B
sections reach the dock (`LiveApproach`), else dock-sourced `TimingOnly`.

### 4.4 A lone locked station builds a schedule

`TryBuildRelaunchSchedule` gains one branch before the two-constraint guard (`MissionPeriodicity.cs:1557`)
(today a lone constraint returns false there, locked or not `[cell]`
`OneOrbitStartConstraint_BuildsNoRelaunchSchedule`):
exactly one effective constraint, `StationLocked`, Support Supported: build a station-locked
`MissionRelaunchSchedule` whose anchor IS the station (pinned at `UT0 - bias + k * T_station`, no
other constraints, no knob), throttled to `minSpacing` (the route interval, floored at the span),
leftover 0 at every launch. Everything else (`rawCount < 2` for an unlocked single constraint, two or
more constraints) is untouched, so every unit that builds today builds byte-identically. The scan
does NOT accept empty other / shift lists: past the two-constraint guards it returns false at
`:1642-1645` when the partition leaves no other constraint (the "uniform schedule == today's fixed
cadence" rule) `[read]`. So the branch builds a small dedicated schedule shape (the station as the
only pinned anchor, `IsStationLocked` true, the launch commitment honoured) before any of those
guards, instead of bending the scan; the step's tests pin that the scan path is unchanged.

With a station-locked schedule the 7g gate (`MissionLoopUnitBuilder.cs:657`) builds the approach
plan with no change there. `StationApproachPlanBuilder.TryBuild` takes the dock the lock chose
(`StationLockResult` carries its branch point id, step 2) instead of calling `FindForeignDocks`
again and taking the first foreign dock on the station (`StationApproachPlanBuilder.cs:52-61`),
which would miss an in-tree destination dock (review P1).

### 4.5 The live approach and the hold on the destination

- Approach: unchanged engine (`LoopStationAnchor`, the LEAD skew, HAND-OVER and FINAL stretches)
  once the plan exists. `LiveApproach` needs the carrier's foreign-anchored Relative run on the
  destination (a recording made since step 4 of LOOPED-DOCK-LIVE-STATION whose approach was out of
  the start station's 2300 m range); every older recording, and every recording whose approach was
  anchored in-tree to the start station's piece (the LSD-5 host), is `TimingOnly`, the owner's Q3
  rule of 2026-12-10 (old recordings get timing only).
- Hold: the destination reading now always names the destination, with a live read, so
  `RouteStationOrbitGate.TryGetBlock` holds on it in both shapes (today it does not in `_1933`).
  `FindStationStop` returns the FIRST stop matching the station; with the destination also at an
  earlier stop the hold detail names that earlier stop index. Step 1a makes it prefer the last stop
  when the reading is the destination's (detail text only).
- Ghost while held: hidden by `RouteGhostDriverSelector` as built for one-station routes; owner
  question Q3.
- Start station: unchanged. `StationOriginLock` reads it read-only, the gate checks it first, the
  route pauses while it is off (R14). It never sets the timing.

### 4.6 Timing effects

- Launch window: the route launches when the live destination is at its recorded phase. An
  orbit-start route (the two-station case) has the destination alone, so a window comes every
  destination period (about 30 to 40 minutes in low Kerbin orbit), the run interval becomes a whole
  number of destination periods at or above the player's interval, and the leftover is 0. A route
  launched from the pad to a station (pad plus station) keeps the step 3 schedule; in a two-stop
  pad route (A pickup, B delivery) it is now timed to B instead of the pad alone.
- Approach lead: the lock's lead (the in-space stretch before the meeting, capped at one station
  period and at the carrier's window start) feeds the tolerance and the skew ramp as today. With
  leftover 0 there is no skew.
- A2, cargo at the visible dock: the delivery still fires at the recorded dock phase of the loop
  clock the ghost is drawn on. With leftover 0 (orbit-start routes) or a `LiveApproach` whose skew
  returns to 0 at the dock, the ghost docks with the live station within one route tick of the
  delivery. A `TimingOnly` plan with a non-zero leftover reaches the dock up to the leftover early
  (hidden there, Q4 of 2026-12-10) or late; the tolerance bounds it at about 16 s in low Kerbin
  orbit. The recorded docking point may also sit up to the Match limit (about 500 m) off the live
  station in `TimingOnly`. B6's lane measures both.
- The departure from the start station: timed to the destination, the ghost leaves from where the
  start station was at the recorded phase. For two stations on one orbit (the LSD-5 host, a common
  station pair) the phases stay in step and both line up; for stations on different orbits the
  departure is drawn away from the live start station. Owner question Q4.
- Existing routes: the rule is derived on every build, so a route created before the change takes
  the new timing at its next build (the next run waits for the destination's window, as A5's
  Activate does). Owner question Q5.

### 4.7 Load, rewind, warp

- Load: nothing new is saved. The backing mission is rebuilt from the route; the readings and the
  launch commitment are cleared by every OnLoad (`StationLoopCancel.ResetForLoad`,
  `StationLaunchCommitment.ResetForLoad`) and the route clock rebuilds once after a load
  (`station-readings-reset`, keyed on `ReadingsEpoch`), so the first crossing after a load reads the
  destination again. Unchanged machinery.
- Rewind and Re-Fly: the route's anchor and the schedule are counted from `LoopAnchorUT` as today
  (A5's known shift). A route seals the Re-Fly of its destination (owner ruling 2026-11-30); nothing
  here changes it.
- Warp: today a single-stop loop route fires once per tick and snaps the cycle; with the lock each
  crossing still checks the reading at its tick. A1 (not built) reads a scheduled unit by bisection
  over the clock (`plan-route-warp-catch-up.md` 4.1), and an orbit-start route moves from the flat
  basis to a station-locked schedule, so A1's step 1 tests must include one (coordination note for
  the A1 builder; instant docks step 2 the same, `plan-route-instant-docks.md`, "clock basis").
- Time jumps: the epoch-shift jump keeps a loaded station's orbit (PR #3298); the forward jump in a
  low orbit may still turn a loaded station (FORWARD-JUMP-ROTATING-FRAME-TURNS-KEPT-ORBITS, open),
  which would move the destination's bias (and the launch) or read it Moved. Not fixed here; the
  lanes keep the destination unloaded across forward jumps or use the epoch shift.
- Rebuild signature: `BuildSignature` gains `RD:<pid>` for a route backing mission with a
  destination (`MissionLoopUnitBuilder.cs`, beside the `SO:` token at `:2138-2140`), so a changed
  destination rebuilds even where the excluded keys do not move.

### 4.8 Logging

- `RouteBackingMission.BuildMission`'s rate-limited line gains `destinationStation=<pid>|none`
  (`dockUT=`).
- `ExtractConstraints: route destination focus pid=... ignored N anchor(s) ...` (Verbose, 4.2) and
  `route destination focus: cross-parent, left to the re-aim path` (Verbose).
- `StationMeeting:` gains `focus=route-destination ignoredDocks=N` (Verbose, under the builder's
  suppression as today).
- `Station route reading seeded|changed:` (Info, not suppressed): `FormatReading` appends
  ` lock=<State>` after the live fields too, so `lock=Locked` is in the line the lanes read. Additive;
  the committed LSD-5 patterns end in `[^\r\n]*` and survive; six xUnit captures to re-check. This
  is step 1b, its own commit after 1a, so the captures and patterns it moves are reviewed apart
  from the lock change.
- `station approach plan: mode=... station=<destination pid>` (existing Info).
- Lone-station schedule: one Verbose `TryBuildRelaunchSchedule: lone locked station pid=... period=...
  bias=...` line.
- No new screen message: the paused / resumed messages of the station hold are the existing ones.

## 5. Tests (xUnit, headless)

Over committed fixtures where possible, through the `SaveStations` helper of
`LoopedDockFlightFixTests` (an `IBodyInfo` and `IStationGeometrySource` from the save's own orbits)
and `FixtureCorpus`.

Step 0, WRITTEN (`Source/Parsek.Tests/RouteDestinationLockTests.cs`, 7 cells, pure and headless,
today's behaviour pinned, no production change; each cell's comment names the step that flips it):

- `Lsd5StartStationAnchorsOnly_MultipleStations_PeriodOnlyLockOnTheStartStation`: the `_1933`
  shape over `bdock-redock-transfer-recorded`, the tug's leg 471.57 to 633.95 as the window.
- `Lsd5AnchorsOnBothStations_UnsupportedRendezvous_DestinationReadButNotLocked`: the `_1815` shape,
  the same leg with the long approach section re-anchored to B by pid.
- `DestinationDockedEarlierInTheTree_TwoParentDock_NotForeign`: the fixture's second B dock
  (958.55, two parents) is not foreign; the relative source locks B at 640.43, not at the dock.
- `DestinationDockedEarlierInTheTree_ClaimedSingleParentDock_NotForeign`: synthetic, the same-tree
  claim drops a single-parent dock; the lock reads `NoStation` with no live read.
- `AnchorThatFailsToResolve_RejectsTheRendezvous_BeforeAnyIdentityTest` (both orders, and the
  pid-less partner member) and `AnchorThatFailsToResolve_ThroughTheExtraction_UnsupportedRendezvous`.
- `OneOrbitStartConstraint_BuildsNoRelaunchSchedule`: one constraint, unlocked or locked, builds
  none, and the approach plan refuses "no station-locked schedule".

Not in step 0: the reading line (`Station route reading seeded: ... lock=MultipleStations`) goes
through `StationLoopCancel.ObserveRouteBacking` with a built route; step 1a pins it with the flip.

Later steps:

- `bdock-redock-transfer-recorded` (RDK-1's route: mid-tree origin A, one stop at B, the run ending
  at the B dock at 633.95): the flip of the step 0 cells (step 1a: `Locked` on B dock-sourced, A
  anchors ignored, reading B with a live read; step 2: lone-station schedule, leftover 0, plan
  `TimingOnly` with carrier `1902b5ea` and dock 633.95). The second B visit (window 640.41 to
  958.55, P1): step 1a `Locked` on B, dock-sourced at the 958.55 dock found by UT, meeting velocity
  from B's in-tree recording `1533a138`, offset moved to the dock; step 2 plan on that dock. Moved B in the fake source: reading `NotMatched`,
  `RouteStationOrbitGate.TryGetBlock` stop 0; moved A: the origin hold first, unchanged.
- The same tree as a plain looped Mission (not `-backing`): still `MultipleStations`, unit
  byte-identical (the "unchanged" pin).
- Synthetic `_1815` shape (a tug with an A-anchored and a B-anchored foreign Relative run, a dock at
  B): today `UnsupportedRendezvous` / `NoConstraint`; route mode `Locked` on B, relative-sourced,
  `LiveApproach`.
- `bdock-relative-recorded` and `bdock-recorded` as KSC routes (one station, the destination): the
  route mode gives the same lock, schedule and plan as today (the LSD-1 / LSD-2 pins, re-run with
  the focus on).
- `station-pair-lko` as the geometry source for synthetic multi-stop trees: A start, B middle, C
  last (focus C, B ignored); A to B to A per Q2's answer; a surface last stop (no focus).
- `ResolveDestinationStation` rule cells (last stop, surface last stop, end-trimmed route, dock UT
  match within 1 s, round trip).
- `TryBuildRelaunchSchedule`: one locked station builds; one unlocked constraint still returns false;
  two constraints byte-identical (the existing `StationPhaseBiasTests` and zero-drift cells).
- `BuildSignature` has `RD:` only for a route mission with a destination.
- A non-focus anchor that does not resolve: route mode `Locked` on the destination with the
  unresolved count in the focus line; without a focus still `UnsupportedRendezvous` (P2).
- `StationMeetingDiagnostic.Measure` with the focus names the destination (its second
  `TryFindStation` caller).
- Mutation checks to run: the focus removed reds the two flip cells; `FindForeignDocks` filtering
  removed reds the `_1933` flip; the lone-station branch removed reds the plan cell; the dock-UT
  choice replaced by first-dock reds the visited-twice cell; the dock search narrowed back to
  `FindForeignDocks` reds the P1 cell; the unresolved-anchor skip removed reds the P2 cell.

## 6. Flight lanes

- The push problem (B1, LSD-5): LSD5-SEPRATRON-NO-PUSH shows the fixture's Sepratron never moves
  Station A (two flights, SMA unchanged to 0.4 m). Proposal: a test-only seam verb that moves a
  NON-ACTIVE vessel's orbit, e.g. `StationOrbitNudge op=push pid=<p> dv=<m/s> dir=prograde` and
  `op=restore pid=<p>` (restores the elements it saved), applied to the vessel's on-rails orbit
  (`OrbitDriver`, unloaded or packed only; refused for a loaded unpacked vessel), armed only with
  `PARSEK_TEST_COMMANDS=1`, registered in `TestCommandVerbs.cs` and hlib's verb set (the
  `GuiCensusSeamVerbTests` sync), design authority `docs/dev/design-autotest-command-seam.md`. It
  makes the move deterministic, needs no load focused on the station, and gives B2 its "put it
  back". Alternative: a new host leaf with an RCS-equipped station that a mission translates (real
  physics; more flight time; the Sepratron's failure stays unexplained). This harness step touches
  no Missions file and can be built now (step 0b).
- LSD-5 (B1, the origin hold) re-aimed on the seam: push A, read `Station route origin reading
  changed: ... class=Moved`, the blocked crossing `origin-endpoint-station-off-orbit:Moved`, one
  RouteHeld row, the paused message; then restore, the resumed message, a FIRED run.
- New LSD-6 "route destination lock" (B2, the destination half; host `bdock-redock-transfer-recorded`,
  route as RDK-1 creates it, activated), flown in two halves. Hold half (step 1a): `Station route
  reading seeded: ... station=2710513000` (with ` lock=Locked` once step 1b lands); push B: held
  `stop-0-endpoint-station-off-orbit:Moved`, ghost hidden, paused message; restore: resumed, FIRED.
  Timing half (step 2): the lone-station schedule line, `station approach plan: mode=TimingOnly
  station=2710513000`, a FIRED run whose delivery UT falls on the schedule's window.
- B6 (A2) as LSD-6's last phase or its own lane: the player at Station B (B loaded), the route ghost
  watched to the dock: `dock reached: ... distance=` small and the `Delivery write:` line within one
  route tick of it.
- A `LiveApproach` two-station route needs a new recording whose approach to B is out of A's range:
  a host leaf with the stations a few km apart and an RDK-0-like record lane (later; the `_1815`
  shape in game).

## 7. Build steps (each its own PR, flown before the next)

- Step 0 (DONE as written, tests only, branch `claude/route-destination-lock-step0`): the seven
  characterization cells of section 5 (both LSD-5 shapes, the destination docked earlier in the
  tree, an anchor that fails to resolve, a lone orbit-start constraint). Files:
  `Source/Parsek.Tests/RouteDestinationLockTests.cs` (new) and `LoopedDockFlightFixTests.cs`
  (`CollectVessels` made internal). No production change. Step 0c (a PC session, 1.0.6 task T2.0c):
  read the `_1815` KSP.log's `ExtractConstraints` reason and note it in todo A3.
- Step 0b (now, harness): the seam that moves a non-active station (section 6), LSD-5 re-aimed on
  it, flown (B1). Files: `TestCommands/` (verb, applier), `harness/lib/hlib.py` verb sets,
  `harness/scenarios/LSD-5-route-start-station-moved.toml`, `docs/dev/autotest-status.md`.
- Step 1a (after W1 merges; the owner's answers to Q1, Q2 and Q4 first): lock to the destination.
  `Missions/Mission.cs` (three runtime fields), `Logistics/RouteBackingMission.cs`
  (`ResolveDestinationStation`, `BuildMission`), `Missions/MissionPeriodicity.cs` (focus in
  `ExtractConstraints` / `ClassifyVesselOrbitalConstraint`, the unresolved-anchor skip),
  `Missions/StationPhaseLock.cs` and `Missions/StationMeetingDiagnostic.cs` (focus, dock by UT among
  all the tree's docks, the in-tree meeting read, the offset at the dock, `Measure` focused),
  `Logistics/RouteStationOrbitGate.cs` (`FindStationStop` prefers the destination stop),
  `Missions/MissionLoopUnitBuilder.cs` (section 8). Check that W1's station-visit exclusion keys on
  the dock the lock chose (section 8). Flight: the HOLD half of LSD-6 only (reading B, push B, held,
  restore, resumed). Its timing half waits for step 2: an orbit-start route still has one
  constraint after 1a, so it keeps the fixed quantized cadence until step 2 replaces that path, and
  a timing assertion flown now would pin the path step 2 removes.
- Step 1b (after 1a, own commit or PR): the ` lock=` field of `FormatReading`
  (`Missions/StationLoopCancel.cs`) alone, with the six xUnit captures and the committed LSD
  patterns it touches.
- Step 2: the lone-station schedule and the plan's dock. `Missions/MissionPeriodicity.cs`
  (`TryBuildRelaunchSchedule`, the dedicated lone-station shape of 4.4),
  `Missions/StationApproachPlanBuilder.cs` (the dock the lock chose), `Missions/StationPhaseLock.cs`
  (`StationLockResult` carries the dock's branch point id; lead on the chosen carrier), the launch
  commitment. Flight: LSD-6's timing half and B6 together.
- Step 3 (waits on the owner's answers to Q1 and Q2; no ruling covers it yet: the trim plan's rule
  T2, `plan-route-loop-start-choice.md` section 3, holds a route on its start depot and its
  destination only, so a middle station's hold is Q1's second half): middle-station holds (if Q1
  says so: one origin-style reading per middle station, read only, kept by `StationLoopCancel`
  beside the origin and destination readings, gated by `RouteStationOrbitGate`), the round-trip
  rule (Q2). Flight: a two-station-stop lane on the three-station fixture of 1.0.6 task T5.0b (none
  committed has three stations).
- Every step: CHANGELOG `## 1.0.6` one entry for C3 (rewritten, not added to), design
  `docs/parsek-logistics-supply-routes-design.md` 7.2 (the "PLANNED" paragraph becomes as-built),
  `docs/dev/design-mission-phasing-alignment.md` 5.5 ("What it does not change"), 5.7 and 5.9, todo
  ROUTES-FINISH-1-0-6 C3 / A3 / B1 / B2 / B6, `docs/dev/supply-routes-index.md`, and the design PDF
  rebuild (D4) after the last step.

Save format: none. The destination is derived from the stored stops on every build; the Mission
fields are runtime only (the R14 precedent); the readings and the commitment are runtime maps that
every load clears; no new static (no `scripts/arch/lifetimes.toml` entry).

## 8. Coordination with the trajectory solver (W1)

W1's unpushed PR adds an orbit-arrival plan flag to `Missions/MissionLoopUnitBuilder.cs` (+48 lines)
and edits `Reaim*` files; station visits are excluded from its turn. C3 stays out of every `Reaim/`
file and touches `Missions/MissionLoopUnitBuilder.cs` in these places only:

1. `:446-448`, the `ExtractPeriodicityConstraints` call in `TryBuildMissionUnit`: pass the mission's
   rendezvous focus.
2. `:1852-1867`, the `ExtractPeriodicityConstraints` wrapper: one optional parameter passed to
   `MissionPeriodicity.ExtractConstraints` (other callers unchanged).
3. `:455-457`, the `StationPhaseLock.Apply` call: pass the focus.
4. `:2138-2140`, `BuildSignature`: the `RD:` token beside `SO:`.
5. `ClassifyStationConstraintState` / `LogStationMeeting` (`:748`, `:773`): the `focus=` and
   `ignoredDocks=` fields of the StationMeeting line, if they are formatted there (they may live in
   `StationMeetingDiagnostic.FormatLine` instead; prefer that).
6. `:797-800`, the `MeasureFromLock` / `Measure` choice: `Measure` (the second `TryFindStation`
   caller) gets the focus (rev 2, review P1).

Not touched: the 7g plan gate (`:654-673`), `ApplyReaim`, the arrival hold, the knob input.
Proposal: build steps 1a, 1b and 2 on top of W1's merged PR, re-run W1's tests in the C3 PR, and check
that W1's "station visit" exclusion keys on the same dock the lock chose (a route's destination dock
is a station visit; if W1 reads the `VesselOrbital` constraint or the station lock to find it, the
focus changes which station that is for a route, and W1's cells must say so). The cross-parent
exclusion of 4.2 keeps every interplanetary route on W1's path unchanged.

## 9. Open questions for the owner (proposals, not rulings)

- Q1. A route with two station stops (start at A, deliver at B, then at C, which ends the run). The
  launch can line up with only one station. Options: (a) time it to C, the last stop, and draw the B
  visit as recorded (the ship docks where B was in the recording); (b) time it to B. And if B is
  moved: (i) the route pauses, like the start and destination stations; (ii) it keeps running.
  Recommendation: (a) and (i).
- Q2. A round trip whose last stop is its start station (A to B, then back to A). Proposal: time it
  to B and let A only pause the route (the ship leaves and returns where A was in the recording),
  because the cargo is delivered at B and A2 asks that it arrive when the ship is seen to dock.
  Timing it to A instead (it leaves and returns at the live A, and the B dock is drawn where B was)
  is not a like option: the return dock at A is the dock the tree made with a station it already
  holds (review P1), and A's undock is the origin reading, so it is larger later work (a second
  in-tree lock on the start station, and an origin reading that also times), not a choice for
  1.0.6.
- Q3. What the route ship does while its destination is moved off its orbit. Options: (a) no ghost
  until the station is back (as built for one-station routes); (b) keep flying the recorded path to
  where the station was, without delivering. Recommendation: (a).
- Q4. Two stations on different orbits: timed to the destination, the ghost leaves from where the
  start station was at that point of the recording, which is not where the live start station is.
  Options: (a) accept it; (b) hide the ghost until it is some distance from the start station; (c)
  launch only when both stations line up (rare windows, days to months apart). Option (c) goes
  against the ruling "the start station only holds the route" (it would time the route to the start
  station too). Recommendation: (a) for 1.0.6 (two stations sharing one orbit, the usual pair, line
  up anyway), (b) as later work if it looks wrong in play.
- Q5. Existing two-station routes. Options: (a) take the destination timing at once (the next run
  waits for the destination's window, at most one station orbit for a route that starts in orbit);
  (b) only routes created or trimmed after the update. Recommendation: (a): nothing is stored, and a
  route that keeps today's start-station timing would keep docking where the destination was.
- Q6. A looped mission that is not a route, starts in orbit and docks with one station: the same
  change would let its ghost close on the live station too (today it is timed to the station but
  never handed over to it). Options: (a) yes; (b) routes only for now. Recommendation: (a). A looped
  mission that meets two stations keeps today's rule (no lock) either way.

## 10. Risks and unverified points

- Rev 1 was `[read, not run]`; rev 2's step 0 cells now run today's behaviour of both LSD-5
  shapes, P1 and P2 headless. The lone-station schedule (4.4) is the least certain piece: the scan
  refuses an empty other-constraint list (read), so it needs its own schedule shape.
- The in-tree destination meeting (4.3) reads the station's velocity from the in-tree recording;
  at the P1 fixture's second B dock the station was pushed by the 640.41 undock, so the live B
  classifies against the orbit after that push, which is the orbit the route meets. Step 1a's cell
  reads the `miss=` it gets.
- The tug's approach in `bdock-redock-transfer-recorded` is Relative to Station A's in-tree piece,
  which the route's members exclude; how a loop draws an in-tree Relative section whose anchor is
  not a member, at a later cycle, decides where the `TimingOnly` ghost reaches B. RDK-1 flew green
  but measured cargo, not the dock distance; LSD-6's `dock reached: distance=` is the check. If it
  misses, the fix is in loop playback of in-tree Relative sections, outside C3
  (LOOP-KNOB-RECORDED-RELATIVE-ANCHOR-UNSHIFTED is the nearest filed entry).
- The `_1815` reject reason is inferred (2.2) until its `ExtractConstraints` line is read.
- A1 and A4 read the route clock's basis; an orbit-start route moves to a scheduled basis (4.7).

## 11. Changes from rev 1 (Fable review 2026-12-19)

- P1 (sections 2.1, 2.2, 3.3, 4.3, 4.4): a destination the tree docked with earlier is not
  "foreign": `FindForeignDocks` drops a dock with two parents or one that
  `MissionCrossTreeDock.FindSameTreeDockClaims` claims. In route mode the lock picks the Dock
  branch point by the stop's dock UT among all the tree's docks, reads the meeting like the origin
  undock (velocity from the destination's in-tree recording), and moves the emitted constraint's
  offset to the dock; `StationApproachPlanBuilder.TryBuild` gets the same dock handed in instead of
  its own `FindForeignDocks` call; `StationMeetingDiagnostic.Measure` is a second `TryFindStation`
  caller and gets the focus too. Verified in the source and pinned by step 0 cells; the committed
  fixture already holds the shape (the second B dock at 958.55).
- P2 (sections 2.1, 4.2): `ResolveAnchorCandidate` can return `Rejected` inside the loop
  (`MissionPeriodicity.cs:2580-2583`) before any identity test, so an anchor that does not resolve
  rejects the rendezvous whatever else the windows hold. With a focus it is skipped and counted.
  Verified and pinned.
- Step split (section 7): step 1 became 1a (fields, focus, lock by dock UT including in-tree, the
  reading and the hold; LSD-6's hold half only) and 1b (the `FormatReading` ` lock=` change alone);
  step 2 carries the dock's branch point id on `StationLockResult` and flies timing, plan and B6;
  step 3 waits on the owner's Q1 and Q2 (the trim plan's rule T2 covers the start and the
  destination only).
- Section 9: all six questions kept; Q2 reworded (timing to A is larger later work, not a like
  option), Q4 marks "only when both line up" as against the ruling.
- Found in this pass (not in the review): the schedule scan's empty-others refusal (4.4), so the
  lone-station branch needs its own shape; the relative source's meeting instant and the dock
  differ for an in-tree destination (4.3, the offset rule).
