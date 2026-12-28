# Plan: instant docks (docked time out of a supply route's run)

Open steps of this page are ordered in `plan-one-launch-planner.md` section 4 (2026-12-23), the one plan
for loops and routes; this page keeps the detail.

Status 2026-12-27: a looped mission from station to station round one body leaves out all but about one
lap of a docked stay in orbit (`TurnedStationsLaunch`, todo LONG-DOCKED-STAY-IN-ORBIT-NOT-CUT). Routes
that go on to another station turn their path at the dock too, where that is sooner (section 9.6; the owner,
2026-12-27 11:39: "Turn the path at each dock"); the others leave whole laps out, as before.
Status 2026-12-23: step 5 is BUILT for ground stops (branch `claude/mission-stays-local`, section
9.5): a looped mission that is not a route waits 10 s per ground stop too. Its stays in orbit
are replayed as recorded. Lane LSD-16 is green (2026-12-23).
Status 2026-12-22: step 2 is BUILT (branch `claude/instant-docks-local`): ground stops leave out the
docked time beyond 10 s per stop (per dock until 2026-12-24), for new and existing routes. Section 9.2 is the inert half, 9.3 the
switch-on. Its flights are owed (RVR-27, RVR-28 and the re-timed relay lanes). Step 3's core for a
round trip between two orbiting stations is built and switched on (section 9.4); its lane waits for the recorded
fixture T5.0c.
Status 2026-12-19, later (task T3.0 of `plan-routes-1-0-6.md`): main 49f9dd825 is merged into step
1a on branch `claude/route-docked-stays-1a` (branched from `claude/project-thread-y3qgsm`), the
three blockers of the Fable review of 2026-12-19 are fixed there (section 9.1, "Review fixes"), the
fixture tests read through `FixtureCorpus`, and section 9.1's numbers are re-derived on the merged
tree. Both owed steps are done: step 1a merged as PR #3320.
Status 2026-12-19 (main 12cd82b), older: PAUSED; nothing built since 2026-12-13. Owed before any
step 2 work, in order (owner's handoff of 2026-12-16): (1) merge main into branch
`claude/project-thread-y3qgsm` (77 commits behind main on 2026-12-19; a merge conflicts only in this
file, add / add, keep main's copy, and in the todo, keep-both at entry level; `Logistics/RouteBuilder.cs`
merges by itself, not compiled yet); (2) a Fable review of commit 3fdfcaa (step 1a), then one
clean-context review, then the checks re-run after the merge (xUnit, the arch suite with IL, the
harness lib); (3) open the PR from the PC with a clean body (the handoff's rule for this branch: no
"Requested by" line, no generated-with footer; the cloud tooling re-adds the footer). Step 1a is a
log and a reader only, so xUnit suffices for its merge once reviewed. Roles: section 1, "Process".
Since 2026-12-18 two blockers below moved: step 3's wait on todo
ROUTE-STATION-READS-MOVED-AFTER-TIMEJUMP is fixed (#3298), and the committed fixture
`bdock-redock-transfer-recorded` (#3311) holds docked stays in orbit (section 9.1). How this plan
meets the warp catch-up: section "A1 x A4" below.
Status 2026-12-18: still PAUSED; nothing here is redesigned. Since rev 2, PR #3297 (todo
ROUTES-FINISH-1-0-6 A7, design 5.5.1, `plan-route-repeated-docking.md`) made a stop a VISIT:
consecutive docks at one vessel are one stop with the net cargo, fired at the visit's first dock, and
an empty visit at another vessel is not a stop (owner decision 3 of 2026-12-17; the ship still docks
there as flown). What that changes here, when the work resumes:
- The step 1a reader (unmerged branch) lists "every stop's window"; a stop's window is now only the
  visit's FIRST dock, so the later docks of a middle visit (`RouteAnalysisStop.MemberWindows`) and the
  ignored empty dock must still be listed (the reader's other source,
  the source path's complete windows, may already cover them; pin it with a test). DONE 2026-12-19:
  the reader lists every member window and reads it as its visit's stop (section 9.1, "Review
  fixes"). Each of them is a docked stay inside the run and, by O7, is
  skipped like any other; the flight between a visit's undock and its re-dock is flight time and is
  kept. The 9.1 note that "a Default analysis keeps an empty docking-port window as a stop" is the
  pre-#3297 reading.
- A last stop of several docks ends the run at its FIRST dock, so its later docks are outside the
  run and hold no stay.
- Depot debit: PR #3296 (todo ROUTE-DEPOT-DEBIT-FIRST-STOP-ONLY) charges a Default depot origin for
  every stop's delivery; instant docks change no amount, so nothing here depends on it.
Status as first written: PLAN rev 2, 2026-12-17 (rev 1 2026-12-13 on main 5bbe8f6). PAUSED until the owner says go
(2026-12-16 22:15Z); built from the owner's other account (todo `ROUTES-FINISH-1-0-6` A4). Todo
`ROUTE-DOCKED-TIME-IN-RUN`. Owner rulings of 2026-12-13 and 2026-12-16 are binding (section 1).
Step 1a BUILT 2026-12-13 but NOT MERGED: it lives only on branch `claude/project-thread-y3qgsm`
(commit 3fdfcaa, unreviewed, no PR; findings in section 9). Step 1b OPEN. Rev 2 folds in the owner's
seven interview answers of 2026-12-16 (O5 to O11) and nothing else.
Resuming: the branch also adds this file (rev 1). Merge main into the branch and keep main's copy,
or the rev 1 text wins and drops O5 to O11. Index of all route material:
`docs/dev/supply-routes-index.md`.
Plan for the owner: https://claude.ai/artifact/2Lbo2gX2DgdNa2zi5xFEGa
Predecessor: `plan-route-loop-start-choice.md` ruling R15 (the Trim window as journey legs, #3236).

## 0. Problem

A supply route's run is the recorded time from its start to its last dock (`RouteBuilder`,
`TransitDuration`; the repeat interval is `N x TransitDuration`). Time docked at the last stop and at
a start depot is outside the run. Time docked at a MIDDLE stop is inside it: the loop replays the
whole recorded stay with the ghost sitting docked, and the stay counts in the run length and the
cadence. A ship may have stayed docked for years while the player did something else, so a route
recorded that way is useless as logistics. Cargo already moves at the instant of the dock
(`RouteLoopClock.IsDockCrossing`).

## 1. Owner rulings (2026-12-13 and 2026-12-16)

- O1 (19:30Z). Docked time must not count in a route's length; loading and unloading are
  instantaneous events.
- O2 (19:38Z, card "Legs now, instant docks next"). The window change ships first (#3236); the
  engine change is planned and flown separately. This plan is that second part.
- O3 (19:41Z). Docked time is also one of the places where the route may spend time flexibly so the
  interplanetary trajectory solver can find a window, like parking orbits and the wait at a sphere of
  influence boundary.
- O4 (19:42Z). Open whether that belongs to mission looping or to routes. This plan: the mission
  loop engine owns it (clock, cuts, holds, schedules), a route supplies only where its docks are.

Process (owner, 2026-12-13 19:43Z): Opus agents implement; a Fable session the owner opens plans,
supervises and does the final extra review; flights go through a copy lease on the PC. "Load from
base" is the launch leg (19:45Z; `plan-route-loop-start-choice.md` R15).

Owner answers of 2026-12-16 (22:15Z to 22:28Z, decision cards, one gameplay situation each):

- O5 (22:16Z). A ground stop: the ghost stays docked a short fixed pause of about 10 s, then
  leaves. Not zero. Every ground stop adds about 10 s to a run. The exact number, and whether it
  is a constant, is decided when step 2 is written. Asked as "leaves at once" (recommended) / "about
  10 s" / "the recorded stay capped at one minute"; the owner chose about 10 s, against the
  recommendation.
- O6 (22:17Z). A station stop in orbit: the ghost waits docked for the station's lap (under one
  station orbit, the same every run), so it leaves from where the station really is. No jump. The
  10 s pause is not added on top in orbit.
- O7 (22:19Z). A dock where no cargo moved is treated like any other stop (the stay is skipped:
  about 10 s on the ground, the station's lap in orbit).
- O8 (22:20Z). Every existing route shortens at once: the next run drops the docked time, the
  repeat interval shrinks with it, and the change itself delivers nothing.
- O9 (22:22Z). A stay that cannot be skipped safely is replayed as recorded, and the Trim window
  says so (the line is marked as kept, with an amber warning). No jump, no refusal.
- O10 (22:27Z, in words). Transfer windows: launch late. "every sync window can use the best
  buffer location for it; for example, if we're waiting for the Duna transfer window, ideally we
  launch at the right calculated time (later), but if we have to wait for the correct position of
  a moon or for the planet to be correctly rotated to align with the trajectory (and many other
  situations), then maybe waiting for a short time at the SOI entry point is best (like we already
  do); the point is that its a complex deterministic system which should be calculated from the
  start, to pick the most natural and optimal wait times and locations". So the schedule is solved
  once, up front, deterministically, over ALL wait places (launch time, parking orbits, docked
  stays, SOI-boundary waits), each constraint served by its most natural place. This is the brief
  for step 4's design pass.
- O11 (22:28Z). Routes first, looped missions later: looped missions that are not routes get the
  same rule in a later step (step 5), once the route change has flown well.

Rev 1 defaults, now settled: D1 (every existing route shortens at once) is O8; D2 (a dock with no
cargo is skipped like any other) is O7; D3 (a station stop keeps up to one station orbit) is O6;
D4 (routes only) is replaced by O11.

## 2. The player rule

1. A run is flight time. Docking, loading and unloading happen in an instant.
2. Recorded docked time is not replayed, however long it was. On the ground the ghost stays
   docked a fixed pause of about 10 s (O5); in orbit it waits for the station's lap (O6).
3. A stop may still hold the ship for a reason: leaving a station at the right point of its orbit,
   meeting another station, landing on a chosen spot, catching a transfer window. The route waits
   docked for as long as that takes and no longer.
4. The wait is computed, not recorded. It can be shorter or longer than the recorded stay and can
   differ from run to run.
5. The Trim window's grey docked line says what the route keeps of the recorded stay.
6. When no safe skip exists, nothing is skipped: the stay is replayed as recorded and the window
   marks the line as kept, with an amber warning (O9).

Cargo rules do not change.

## 3. What the engine has today (read 2026-12-13)

- `GhostPlaybackLogic.LoopCut` (`Ghost/GhostPlaybackLogic.SpanClock.cs`): a stretch of recorded time
  the span clock skips (`CompressSpanUT` / `DecompressSpanUT` / `TotalCutLength`). A cut of whole
  orbit periods is position- and velocity-continuous (`docs/dev/done/plans/reaim-loiter-compression.md`
  2.1, verified there for parking orbits).
- The uniform clock path honors a STATIC cut list (`LoopUnit.LoiterCuts`); the scheduled path
  (`MissionRelaunchSchedule`, zero-drift) carries per-launch cuts and a parking extension
  (`mission-loiter-knob.md`, M4b); the re-aim path compresses the parking loiters of the transfer
  member only and holds at arrival (`ArrivalHoldPlanner`).
- A route's clock is one of three bases (`RouteLoopClock.DeriveWindowBasis`): FlatInterval (ground
  routes and same-body routes with nothing to line up, no cuts), ZeroDriftSchedule, ReaimWindows.
- Missing: (a) cuts are detected only in the parking orbits of one recording
  (`ReaimLoiterCompressor.DetectRuns` over the transfer member's segments); a docked stay is recorded
  on the combined vessel, often the station's line, and is never found (the code names the gap at
  `MissionLoopUnitBuilder.cs`, "parking in a SEPARATE member"); (b) a FlatInterval route never gets a
  cut; (c) the route layer treats a unit with cuts as interplanetary:
  `RouteLoopClock.TryComputeSecondsToNextDockCrossing` returns false for it, and `TransitDuration`
  is the uncut span.

## 4. How much of a stay can be skipped (to be confirmed by step 1)

A skip is safe when the ghost is in the same place before and after it and every later leg still
lines up. A skip moves everything after the stop earlier in live time.

| The stop is | The rest of the run | Kept from the recorded stay |
| --- | --- | --- |
| landed | stays on the ground | nothing the orbit math needs; the run keeps a fixed pause of about 10 s (O5) |
| landed | flies to empty orbit | under one rotation of the body |
| landed | meets a station | the shortest wait that lines the station up |
| at a station in orbit | anything | under one orbit of the station (the station's lap, O6; no 10 s pause on top), plus whole orbits a later leg needs |
| before a transfer to another body | the transfer | what the window needs (step 4) |

Reasons: a landed ghost is body-fixed; an orbit is inertial, so the climb from the ground joins its
recorded orbit only at the recorded rotation phase (whole body days); a ghost leaving a station
starts where the station was at the recorded undock, and the live station is there only after whole
station orbits. The "kept" column is what the geometry needs; the 10 s ground pause of O5 is a
presentation rule step 2 adds on top, so a reader line `kept=0` on a ground row is not the rule.
These are a reading of the playback code, not flown with a docked stop. Step 1
measures them; this table is corrected there before step 2 builds on it.

Caveats per row from step 1a's code reading (section 9.1), to fold into the table before step 2:
- Row 1 (landed, stays on the ground): "on the ground" is read as body-fixed; an airless hop recorded
  `ExoBallistic` (a lander between Mun bases) reads as reaching orbit and keeps up to a Mun day (fail
  closed). The reader's `kept=0` is the geometry; the 10 s pause is added on top.
- Row 2 (landed, flies to empty orbit): needs only the body's day.
- Row 3 (landed, meets a station): cannot be computed from the recording; the station's live phase
  decides it (step 3).
- Row 4 (at a station in orbit, "anything"): does not hold when the run lands after the stop (the cut
  must be whole station orbits and whole body days at once, reader reason `landing-after-orbit`);
  needs the docked vessel on rails during the stay, else `no-orbit-data`; overlaps row 5 for a stay
  before a transfer.
- Row 5 (before a transfer): the reader also puts a station stay before a transfer here (step 4).

## 5. The wait slot (owner ruling O3)

Each docked stay inside a run becomes a wait slot: the recorded stay, the shortest seamless stay
(section 4) and the step by which it may grow (none on the ground, one station orbit at a station).
The scheduler picks the stay per run: the shortest that satisfies every later leg. Steps 2 and 3
only shorten a stay. Step 4 lets the scheduler lengthen one (a second station, a landing spot, and
on a re-aimed route the wait for the transfer window, which today fixes the departure at the window
and places the launch a fixed lead before it). Step 4 gets its own design pass with scenarios after
steps 1 to 3 have flown.

## 6. Scenarios

1. Ground relay, 35 s docked at the middle depot (the owner's screenshot route): run 4m 39s -> about
   4m 14s (35 s replaced by the 10 s pause); the ghost reaches the depot, the load fires, it waits
   about 10 s and drives on.
2. Ground relay recorded over three years with the rover docked at the middle base: a run takes the
   minutes of driving plus about 10 s.
3. Depot start: the stay at the start depot is already outside the run. No change.
4. Two stations in low orbit, two days docked at the first: step 3 keeps under one orbit of the
   first station; step 4 adds the whole orbits that bring the second into place.
5. Ground depot, then a station: step 3 keeps the shortest whole-day wait that puts the station where
   the recorded climb meets it; none inside the search limit -> the recorded stay is kept.
6. Launch, dock at a station, 200 days docked, transfer: the launch is late, timed so the stay is
   only what the up-front schedule gives it (O10, step 4).
7. A dock where nothing was loaded: a stop like any other (O7).
8. A route already running when the change loads: its next run is shorter, its repeat interval is the
   same multiple of the shorter run counted from now, and the change itself fires no delivery (O8).
9. No safe skip (no orbit data for the station, a stay recorded in pieces that disagree): nothing is
   skipped, the line reads "kept as recorded" with an amber warning (O9).

## 7. Steps (one PR each, flown before the next)

### Step 1a: the docked-stay reader (no behaviour change)

- A pure reader over a built route and its tree lists every docked stay inside the run: stop index,
  cargo window id, dock UT, undock UT, landed or in orbit (and the body), the docked vessel's orbit
  period when in orbit, whether cargo moved, and what the rest of the run does after that stop
  (ground only / reaches orbit / meets another stop in orbit / leaves the body).
- For each stay, the kept time each row of section 4 would give (a number or "cannot tell" with a
  reason). No consumer reads it yet.
- One Info log line per route build with the count and, per stay (bounded), those fields.
- xUnit over synthetic trees for every row of section 4 and every "cannot tell" reason, and over the
  committed fixtures `rover-relay-c-recorded`, `station-pair-lko`, `miner-rover-relay` when a test can
  read them headless (else the lane's log line in step 1b carries the fixture reading).
- Findings appended to this plan (section 9): what stays the committed fixtures hold, what clock
  basis each route gets, and every place that assumes "a unit with cuts is interplanetary".

### Step 1b: probe flights

- A test-command-seam probe applies a hand-made cut list to one route's loop unit (automation only,
  inert in a player build).
- Two flights read the ghost across the cut from the map dump and the render trace: a ground stop
  with the stay cut to about 10 s, and a stop at a station with a whole-orbit cut (and, as the control, a cut
  that is NOT whole orbits, expected to jump).
- Result: section 4 confirmed or corrected.

### Step 2: ground docks shrink to a short pause

- The loop builder adds a cut per landed stay whose remaining run stays on the ground, leaving the
  fixed pause of about 10 s (O5) (first use of cuts on the FlatInterval basis).
- Run length, repeat interval, the next-delivery countdown and Route History times read the
  shortened run; the countdown counts across cuts.
- The Trim window drops "N of it docked" for a skipped stay; the grey line says what happens to it;
  a stay that cannot be skipped keeps its line, marked as kept, with an amber warning (O9).
- The middle-stop station ghost has nothing to draw for a skipped stay: lane RVR-22 is re-pinned.
- New lane on `rover-relay-c-recorded`: a two-stop route sent once; the second delivery lands at the
  launch plus the two flights and the pause (the 57 s stay at the middle stop replaced by about
  10 s), cargo amounts unchanged.
  RVR-7 / RVR-24 / RVR-25 re-fly as regression.
- Existing routes (O8): the shorter run applies on load; loop cursors re-baselined with no fire.
- ~~Rides along: a depot with no name of its own reads "Kerbin (surface)"; name it by its vessel.~~
  DONE 2026-12-22, ahead of this step (todo ROUTES-FINISH-1-0-6 D14).
- Notes for step 2's brief (Fable review of step 1a, 2026-12-19):
  - Read the stays from a STORED route, not only inside a build: split the read from the build's
    log gate (`RouteBuilder.LogDockedStays` returns at once while logging is suppressed), because
    the Trim window's Quiet previews and the O8 re-baseline on load both need the stays.
  - Read "the rest of the run" from the backing mission's selected intervals, not the analysis'
    source path (with no active leaf that path is the whole tree, and an unrelated stage can make a
    landed stay read `orbit`).
  - A landed stay may hold brief non-surface sections (a bounce, a graze at dock or undock):
    `PiecesContradictPlace` reads any of them as `pieces-disagree`; give it a graze tolerance
    before step 2 cuts on its answer.
  - A stay already under the 10 s pause (O5) gets no cut.
  - The O8 re-baseline of existing routes is filed as a `CursorSeedPending` reset (the kind-2 reset
    of `plan-route-warp-catch-up.md`), not a new mechanism. SUPERSEDED 2026-12-22: that seed leaves
    the newest dock owed, so one delivery would fire at the load, which O8 forbids. The route
    finishes a run under way on its old timing and only then restarts its observation.
  - A ground visit of several docks at one vessel pauses about 10 s once, at its first dock (owner
    ruling 2026-12-19; built 2026-12-24, 9.2; until then at each dock).

### Step 3: orbit docks skip whole orbits

- Decided 2026-12-27 11:39 (card "Shorten how long supply ships stay docked at stations in orbit?", answer "Turn the path at each
  dock"): between stations round one body the rest under one lap goes too, with a path turned with the station the
  ship leaves. BUILT 2026-12-27, section 9.6.
- Whole-station-orbit cuts for stays at a station (the ghost waits for the station's lap, O6); whole-body-day cuts for landed stays before a
  flight to orbit; on a scheduled route the schedule counts the cut as a shift of every later leg.
- A stay the rules cannot handle is kept as recorded, reason logged and shown.
- `station-pair-lko` holds a 6.5 s stay (under one orbit): it proves "nothing to skip" only. A
  fixture with a stay of several orbits is recorded for the real case.
- Waited for todo `ROUTE-STATION-READS-MOVED-AFTER-TIMEJUMP` (its lane needs two stations that stay
  put): FIXED 2026-12-18 (#3298). A station-stay lane should still avoid the forward jump (FF, warp
  to a time), todo FORWARD-JUMP-ROTATING-FRAME-TURNS-KEPT-ORBITS.

### Step 4: the flexible wait

- Design pass first, with scenarios, starting from O10: one deterministic schedule solved up front
  over every wait place (launch time, parking orbits, docked stays, SOI-boundary waits), each
  constraint served by its most natural place, the launch late rather than a long docked wait. Not
  a docked-stay knob added to the re-aim path. Needs a recorded interplanetary fixture with a
  docked stop (none committed).

### Step 5: looped missions that are not routes (O11)

- The same rule for every looped mission that docks, after steps 2 and 3 have flown well on routes.
- Ground stops built 2026-12-23, section 9.5. Stays in orbit open: they are replayed as recorded.

## 8. What does not change

- Recordings: never rewritten; a skip is computed when the loop is built.
- The save shape: no stored key renamed or removed; a stored number, if one is needed, is a new
  optional key.
- Cargo, the trim choice stored on a route, logistics never touching money.
- The stays in orbit of looped missions that are not routes, until the second half of step 5 (O11).

## 9. Findings

(Step 1a and 1b append here.)

### 9.1 Step 1a (2026-12-13): the reader

What was built. `Logistics/RouteDockedStays.cs`: `RouteDockedStays.Read(stops, recordings,
sourcePathIds, spanStartUT, spanEndUT, bodyGravParameter, bodyRotationPeriod)` returns one
`RouteDockedStay` per docked stay inside the run. It takes the pieces (the analysis' stops, the
tree's recordings, the analysis' source path) rather than the tree, so it names no type of the
type knot and stays out of it (taking the tree and the analysis code put it in the semantic
residue, 123 -> 124; naming `ReaimLoiterCompressor` put it in the text-scan knot, 481 -> 483, so
the two-body period is a local copy pinned equal to the compressor's by a test); the tree-level
entry is `RouteBuilder.ReadDockedStays(analysis, tree, ...)`.
`RouteBuilder.LogDockedStays` writes one Info line under `[Route]` (`Docked stays: id=...
stays=N told=T cannotTell=C [stop=... window=... dock=... undock=... stay=... at=landed|orbit
body=... period=... cargo=yes|no rest=... lands=yes|no row=... kept=<s>|cannot-tell:<reason>]`, at
most 8 stays, then `more=K`). `RouteBuilder.BuildRoute` calls it after every successful build; it
returns at once while logging is suppressed, so the Trim window's Quiet previews and the dry row
probes (both inside `ParsekLog.SuppressScope`) neither read nor log, and the line is written by a
create (`RouteCreationService`) and by a Trim Apply (its Diagnostic preview builds the scratch
route, so that line carries `id=trim-scratch`). Nothing else reads the result. xUnit
`RouteDockedStaysTests`.

Which stays are listed. The analysis' own windows (the source path recordings' complete windows,
plus every dock of every stop's visit, `ConnectionWindow` and `MemberWindows`, deduplicated by
window id) whose dock is at or after the run's start and whose undock is before the run's end (1 ms
slack). The last stop (its first dock IS the run's end, so its later docks lie after it too) and a
start depot or mid-tree origin (its undock IS the run's start) are outside. A window whose dock is
after the run's end, or whose undock is before its start, is outside whatever its other end; any
other window with a non-finite end is listed as `window-non-finite`. Since #3297 a stop is a visit:
every dock of a visit reads the visit's stop index and its net cargo (`cargo=yes` when the visit
moves anything), and a dock where the route moves nothing is no stop: an empty visit at another
vessel (owner decision 3 of 2026-12-17) and an empty claw grab are listed from the source path with
`StopIndex=-1`, `cargo=no`. A window reaching across one end of the run is listed as
`straddles-run-start` / `straddles-run-end`.

Where the tree holds docked time. The window is captured on the dock-merged child
(`ParsekFlightSplitBrancher`, `mergedChild.RouteConnectionWindows`), the combined vessel's
recording, which runs from the dock to the undock; which line it belongs to follows the identity
that survived the dock (in `rover-relay-c-recorded` the merged child `39ac117a` keeps rover B's
identity: SurfaceMobile 155.86 to 159.56, SurfaceStationary 159.56 to 212.50). An optimizer cut
inside the stay keeps the window on the later piece (`Recording` split step: a window not closed
before the cut moves), so the reader reads the window's carrier and its chain siblings. Two
properties of that data decide what can be measured:
- A landed vessel packed in the background records no section and no orbit segment (the landed
  on-rails payload is `SurfacePos` only), so a long landed stay recorded in warp has no samples
  inside it. The landed rows do not need any.
- An orbiting stay has a period only where it was on rails (`OrbitSegment`s or
  `OrbitalCheckpoint` sections). A stay flown focused in physics has points only, and the reader
  never derives a period from point velocities: `no-orbit-data`.

The rest of the run. Read over (undock, run end] from the later windows' endpoints and from the
recorded data of the analysis' source path, every stop's carrier and their chain siblings: another
body anywhere (a later stop, an orbit segment, a point) is `leaves-body`; a later stop in orbit on
the same body is `meets-orbit-stop`; space sections (`ExoBallistic`, `ExoPropulsive`,
`OrbitalCheckpoint`) or orbit segments are `orbit`; otherwise `ground` (surface or atmospheric,
body-fixed). `lands=yes` when a later stop is on the surface or a surface section follows. No data
at all, or a later window with no endpoint, is `rest-unread`. The set is wider than the transport
alone, never narrower (an extra line can only make the rest read as more than ground, which keeps
more); with no active leaf the analysis' path is the whole tree, so an unrelated stage left in
orbit inside the run's time would make a landed stay read `orbit` (or `leaves-body` on another
body). Step 2 should read the rest from the backing mission's selected intervals instead.

The rows, as built. `landed` + `ground`: keep 0. `landed` + `orbit`: the stay less whole sidereal
days of the body (`bodyRotationPeriod`, absolute value). `landed` + `meets-orbit-stop`: cannot tell
`station-search-not-built` (the station's phase is live, step 3). Orbit stay, rest `orbit` or
`meets-orbit-stop`, not landing: the stay less whole periods of the docked vessel's recorded orbit
(`2 pi sqrt(a^3 / GM)` from the segments, all on the stay's body and within 0.1 % in semi-major
axis, else `pieces-disagree`), as long as every later orbit stop of the run on that body is at the
SAME station (`RouteVisits.MatchVessel` reads `Same`: a re-dock the visit rule kept apart, e.g. a
claw grab after a port dock); a later orbit stop at another station, or one that cannot be told
apart, is cannot tell `other-station-search-not-built` (whole orbits of the first station say
nothing about the phase of the second; step 3, like `station-search-not-built`). Since 2026-12-23
one such stop has a number: the start station of the route, with no other station between, is
`station-return`, and every launch picks its laps (`plan-one-wait-schedule.md` 4.3). Any
`leaves-body`: cannot tell `transfer-window` (step 4). Other reasons: `window-non-finite`, `body-unknown`, `pieces-disagree` (also a landed endpoint whose
recording flew during the stay, or the reverse), `orbit-not-closed`, `period-unknown` (GM or day
NaN or not positive), `body-lookup-failed` (the lookup threw), `landing-after-orbit`. The live
lookup is `FlightGlobalsBodyInfo` (`GravParameter`, `RotationPeriod`).

What the committed fixtures hold. Read headless (the save's `RECORDING_TREE` plus each recording's
`.prec.txt`):
- `rover-relay-c-recorded`, tree C (`88c012a6...`), the Default route: one stay, stop 0, window
  `dock-155.8200000000059-target-90564594`, dock 155.82, undock 212.54, 56.72 s, landed on Kerbin,
  cargo moved (the pickup at rover B), rest `ground`, row `landed-ground`, keep 0. Run 111.44 to
  274.18. The Stop start at rover B (lane RVR-24's trim) holds no stay: B is its start depot.
  Re-read on the merged tree 2026-12-19 (main 49f9dd825, visits in): unchanged; its two docks are
  at two vessels, so two visits of one dock each.
- `station-pair-lko` and `miner-rover-relay` hold no recordings (no `RECORDING_TREE`, no
  `Parsek/` folder): their lanes record the flight. The 6.5 s station stay named in step 3 exists
  only in a lane's produced save, so step 1b's log line carries it; whether it has an orbit
  segment (a focused 6.5 s stay most likely does not) decides whether it reads a period.
- Since 2026-12-18 (#3311) the committed fixture `bdock-redock-transfer-recorded` (ten recordings,
  three docks in low Kerbin orbit, harvested from RDK-0) holds recorded docked stays in orbit: the
  first committed host for the reader's orbit rows, readable headless like `rover-relay-c-recorded`.
  Read 2026-12-19 (xUnit `BdockRedockFixture_LastVisitReDockIsOutsideTheRun`): one tree, the
  route's origin is Station A (mid-tree docked origin, dock 465.05 to 471.57) and its one stop is
  a visit of two docks at Station B (633.95 to 640.41 and the re-dock 958.55 to 964.41, net Ore 45),
  so the run is 471.57 to 633.95 and holds no stay: the re-dock lies after the run's end. Read over
  the whole flight (357 to 3900) the three docks are 6.52 s, 6.46 s and 5.86 s in orbit, the re-dock
  reads stop 0 with cargo, and all three are `no-orbit-data`: each stay was flown focused in
  physics (`Relative` sections, points only), with no orbit segment or checkpoint inside it, so no
  period reads. The Tug's on-rails coast after the last undock (one orbit segment, sma 699.77 km)
  is outside every stay. A stay of several orbits on rails (step 3) was recorded on 2026-12-23 by the lane
  `STY-0-station-stay-round-trip-record` (fixture `station-stay-recorded`, five laps docked at the
  second station).
- The xUnit oracle tree `Fixtures/RoverRelayC/rover-c-tree.cfg` is the save node without
  sidecars, so the same stay reads `rest-unread` there: the reader needs the trajectories.

The clock basis (a reading of `RouteLoopClock.DeriveWindowBasis` and `MissionLoopUnitBuilder`, not
run). A two-stop ground route: `FlatInterval` (no rotation constraint, no phase lock, no relaunch
schedule, no cuts; the uncompressed span). A route that launches from Kerbin to a station in orbit:
the Missions layer emits a launch-pad rotation constraint and phase-locks (cadence quantized to
whole sidereal days) on the `FlatInterval` basis; with the station as a second constraint,
`TryBuildRelaunchSchedule` (it needs at least two, `MissionPeriodicity.cs` near line 1557) can
attach a zero-drift or station-locked schedule, and the basis is then `ZeroDriftSchedule`.
`ReaimWindows` is only for a cross-parent transfer. So step 2's ground routes are all
`FlatInterval`, the basis that has never carried a cut.

Places step 2 must change (a unit with cuts read as interplanetary, or `TransitDuration` read as
the uncut span; lines re-derived 2026-12-19 on the merge with main 49f9dd825, where only
`RouteAnalysisEngine.RecordedRun.cs` `ResolveRunSpanSeconds` and `RouteTrimService.cs` `DockedSecondsInsideSpan`
moved):
- `Logistics/RouteLoopClock.cs:634`: `TryComputeSecondsToNextDockCrossing` returns false for any
  unit with `LoiterCuts` ("a future inter-body / re-aim loop", doc at 596-601); `:646` and `:659`
  use the uncut span and dock phase (`recordedDockUT - SpanStartUT`). The `CycleIndexKind` remark
  (`:31`) and the class remarks (`:120-150`, "same-body routes carry null LoiterCuts") say the same.
- `Logistics/RouteBuilder.cs:231` (`transitDuration = recordedDockUT - spanStartUT`), `:266-311`
  (the interval clamp and the N rounding against it), `:1390` `ResolveRunSpanSeconds` (the Trim
  scratch interval).
- `Logistics/RouteCadence.cs:192` `DeriveDispatchInterval(N, TransitDuration)` and `:291`
  (`ApplyMultiplier`).
- `Logistics/RouteDispatchEvaluator.cs:119`: InTransit arrival at `CurrentCycleStartUT +
  TransitDuration`.
- `UI/RouteCreationDialog.cs` `ComputeRootToUndockSpan` (the default interval and the
  `Transit:` line, `Logistics/RouteCreationFormatters.cs:453-457`) and
  `UI/LogisticsWindowUI.Actions.cs:540` / `:589` `ResolveWindowCreateInterval`.
- `UI/LogisticsWindowUI.Rows.cs:459` (the Nx tooltip's transit) and `:492` (the interval edit
  snaps to multiples of `TransitDuration`); `UI/LogisticsWindowUI.Legibility.cs:410` (the run
  length cell).
- `Logistics/RouteTrimService.Apply.cs:131` (`preview.TransitSeconds`), `RouteTrimService.cs:871`
  `DockedSecondsInsideSpan` and `UI/RouteTrimPresentation.cs:383-428` (`DockedClause`, "One run
  takes X, Y of it docked").
- `Missions/MissionLoopUnitBuilder.cs:321-324`: the loop cadence floors at the uncut
  `spanEndUT - spanStartUT`; `:1071` is the only cut producer (the re-aim branch, a transfer
  member's parking loiters).
- `Logistics/RouteLoadReconcile.cs:316` compares `TransitDuration` in the clock definition, and
  `Logistics/RouteCodec.cs:118` / `:354` persist it (`transitDuration`): step 2 decides whether the
  stored number changes meaning or a new optional key carries the cut run (O8, section 8).
- The seam prints it (`TestCommands/ParsekTestCommandAddon.RouteCommand.cs:219`, `:234`, `:493`,
  `:504`, `:855`); lanes that pin `transit=` re-pin with step 2.
- Not a change: `GhostPlaybackLogic.TryComputeSpanLoopUT` already honors `loiterCuts` on every
  basis, and `RouteLoopClock.TryGetRouteLoopState` passes the unit's cuts through.

Where the code reading contradicts or cannot support section 4:
- Row 4 ("at a station in orbit: anything") does not hold when the run LANDS after the station
  stop: whole station orbits keep the station leg seamless, but the landing is body-fixed and
  arrives off by the body's rotation over the cut. The reader says `landing-after-orbit`; such a
  stay needs a cut that is whole station orbits and whole body days at once (a search like row 3).
- Row 4 and row 5 overlap for a station stay before a transfer; the reader puts it in row 5.
- Rows 2 and 4 need recorded orbit data: row 4 needs the docked vessel on rails during the stay
  (else `no-orbit-data`); row 2 needs only the body's day.
- Row 3 cannot be computed from the recording: the station's live phase decides it (step 3).
- Row 1's "stays on the ground" is read as body-fixed: an airless hop recorded `ExoBallistic`
  (a lander between Mun bases) reads as reaching orbit and keeps up to a Mun day (fail closed).

Open from the handoff's review brief (2026-12-16), for the owed Fable review of 3fdfcaa:
- the "rest of the run" set is the whole tree when there is no active leaf, so an unrelated stage in
  orbit can make a landed stay read as "reaches orbit" (errs toward keeping more; noted above;
  step 2 reads it from the backing mission's selected intervals, section 7);
- the callers of `RouteBuilder.BuildRoute` were not audited for how often they run (log frequency);
- the live body lookup (`FlightGlobalsBodyInfo`) is covered only headless, with injected functions.

Review fixes (Fable review of 2026-12-19, three blockers; branch `claude/route-docked-stays-1a`,
xUnit `RouteDockedStaysTests`):
- A window that docked after the run's end with no undock UT was listed as a stay
  (`cannot-tell:window-non-finite`): `IsInsideRun` now tests each finite end against the run first
  (`WindowOutsideTheRunWithAnUnknownEnd_IsNotAStay`, with the mirror: no dock UT, undock before the
  run).
- Since #3297 a stop is a visit, so the re-dock of a folded middle visit read `stop=-1 cargo=no`:
  the reader collects and matches every member window (`FoldedMiddleVisit_EveryDockReadsItsStop`,
  also with the re-dock on no source-path recording; `IgnoredEmptyVisitAtAnotherVessel_IsListedWithNoStop`;
  `LastVisit_LaterDocksAreOutsideTheRun`; on a real tree `BdockRedockFixture_LastVisitReDockIsOutsideTheRun`).
- A station stay followed by a stop at a DIFFERENT station got a kept-time number: it is now
  `other-station-search-not-built` (`StationStay_LaterStopAtAnotherStation_CannotTellOtherStationSearch`,
  two cases: two roots, and no root on either side), and the number stays for a later stop at the
  same station (`StationStay_KeepsUnderOneStationOrbit`, now with one root on both windows).
  Each of the three was mutation-checked: putting the old code back reds exactly its tests.

Architecture after the merge (Debug build, `PARSEK_ARCH_IL` suite, 672 tests OK, 10 skipped): no
pin moved and none re-pinned. Semantic knot 450, ratchet measure 123 (as on the branch before the
merge); text-scan knot 485, residue 224 (main's growth; the reader names no knot type); no new
backward layer pair, no unpinned method at complexity 45 or more, no untagged static.

### 9.2 Step 2, the inert half (2026-12-22)

Built in the order the switch-on needs it; until `RouteBackingMission.BuildMission` sets the cuts,
every route, loop and lane is unchanged.

**The stay reader over a stored route, and the cut plan.** `RouteBackingMission.ReadDockedStays(route,
tree, excludedIntervalKeys, ...)` reads the stays of a route that keeps no analysis: the cargo windows
on the transport's own line (`ResolveTransporterLine` back from the last dock), each told to its stop
by the recorded dock, a later dock at the same vessel to the visit before it. The rest of the run is
read from what the loop draws (the selected intervals, clipped to them), so a stage the route leaves
out no longer turns a drive into a flight. A landed stay may hold up to 5 s recorded off the ground
(`GrazeToleranceSeconds`, summed over the stay); recorded orbit inside one still reads
`pieces-disagree`. An orbit stay also reports its longest on-rails stretch of one orbit and that
stretch's own lap (`onRails=<start>..<end> lap=<s>`), for step 3.

`Logistics/RouteStayCuts.cs` turns the stays into cuts. Only the `landed-ground` row is cut: 5 s after
the dock and 5 s before the undock stay, so each STOP keeps 10 s (`GroundDockPause.SecondsPerStop`, the
one place that sets it, for loops too). Since 2026-12-24 a stop of several docks keeps them once (owner
ruling 2026-12-19, todo ROUTE-GROUND-PAUSE-PER-DOCK): its first dock takes the 10 s, where the cargo
arrives; a first dock shorter than that leaves the rest to the next; every later dock keeps 0.5 s
(`TouchSeconds`), because the recordings of the two halves end and start up to 0.06 s beside the dock and
the undock and a cut may not run into them. The flight between the docks is played as recorded. One stop is every dock in a row
of the same two ships within 100 m; another ship docked, or mining, in between starts a new one. A route
saved on the per-dock run ends its run that way (`RouteStayCutPlan.PausingAtEveryDock`), then the usual
switch between two runs (9.3) takes the shorter one. Everything else is kept with a reason
(`short-stay`, `row-not-cut`, `outside-run`, `overlaps-another-stay`, or the reader's own). A build
logs `[Route] Docked stay cuts: id=... run=... cuts=N cut=... shortRun=... [start..end] kept=K
[window=... reason]` after `Docked stays:`. On `rover-relay-c-recorded`: 160.82 to 207.54 is left out
(46.72 s) and the run is 116.02 s instead of 162.74 s.

**The clocks accept the same cuts in every launch.** `GhostPlaybackLogic.CarriesStaticCuts(unit)` names
a flat unit (no schedule, not re-aimed) with cuts, and `PlayedSpanSeconds(unit)` is how long one launch
of it plays. Every reader that asks "does the next launch start before this one ends" now compares the
cadence with the PLAYED run: `UnitMemberOverlaps` (flight, KSC, map sweeps, falls), the watch clock, the
"Warp to..." next launch, the map shadow driver and the overlap diagnostic. Without that a run repeating
every 116 s over a 163 s recording is drawn as two ships. The dock instant of such a unit stays exact:
`PhaseAnchorUT + k * cadence + (dock - start - cuts before the dock)`, in the closed form the warp queue
uses and in the countdown, so the runs of a warp keep folding. Two rounding traps are handled: the span
end put back through the cuts can land just short of it (about 1 unit in 12), which would count the last
dock a launch late, so the route clock reads the span end itself in the wait; and a cadence one rounding
under the played run would overlap, so the builder floors both cadences at it.

Deviation from the brief: `UnitHasUniformCycles` still refuses a cut unit. The overlap schedule it
admits plays each member 1:1 from its recorded offset after the launch, so a stage dropped after the
stop would fall late by the cut; the per-cycle fall path already reads the cuts.

**The loop builder takes the cuts.** `Mission.DockedStayCuts` (route-owned missions only, never saved,
set by nobody yet). `MissionLoopUnitBuilder.TryBuildMissionUnit` puts them on a flat unit once its
timing is final and lets it repeat as fast as the cut run plays (whole days on a pad-locked unit). It
refuses them, and leaves the unit's recorded length and timing alone, with one reason: `re-aimed-unit`,
`station-ladder`, `no-launch-window` (docked time before the flight on a loop that is not phase locked),
`timed-event-after-cut`, or `invalid-cuts` (unsorted, overlapping, outside the span, nothing left). Since
2026-12-23 a relaunch schedule takes them into each launch's timing entry (`plan-one-wait-schedule.md` 4.5);
`scheduled-unit` is left for a schedule that was built without them for no reason above, which no path does
today. A consumer learns that a unit took them from `LeavesOutDockedTime(unit)`. `BuildSignature` carries `SC:<start>+<length>,|` only when
cuts are set. With none set the unit and the signature are unchanged (`NoCutsSet_NothingChanges`).

Step 1b's probe seam and its two flights are replaced by cells: on the relay fixture the docked rover
moves 0.18 m across its cut (it settles on its wheels in the recording) while the same length taken from its drive jumps, and on an
orbit two whole laps leave the ship in place while one and a half do not. The first lanes of the
switch-on are the in-game proof.

What the switch-on needed (built the same day, section 9.3): `BuildMission` reads and plans the stays and sets `DockedStayCuts`,
cached on the route by its tree's signature (`RouteTrimService.LoopProbe` must save and restore that
cache); a stored run length (new optional key, written only once the live unit took the cuts) that the
interval, the countdown texts, the Trim window and the history read instead of `TransitDuration`; an
existing route finishes a run under way on its old timing before it switches, with nothing owed; a
rewind puts the run length back from the save before the clock is compared; the lanes re-pinned.

Decided at the switch-on: a combined vessel that DRIVES while docked stands in another place after the
cut, so its ghost would jump there; such a stay is kept as recorded (section 9.3).

### 9.3 Step 2, the switch-on (2026-12-22)

**Which number says how long a run is.** `Route.TransitDuration` stays the recorded run.
`Route.RunLengthSeconds` is the run the loop plays when it leaves docked time out, NaN when it plays the
recorded run; every reader (interval, countdown, dispatch window, Logistics rows, seam replies) reads
`Route.RunSeconds`. It is saved as the sparse key `runLength` (additive: absent = the recorded run, so no
format step). A stored value that is not a positive number under the recorded run is dropped with a Warn.
`dispatchInterval` is always written for the recorded run (N x `transitDuration`), and the interval of a
cut run is derived on load (N x `runLength`): an older 1.0.x build ignores `runLength` and plays the
recorded run, so the cut run's interval there would start ghosts before the last one finished. What an
older build still does: it reads cursors counted on the shorter clock, so it delivers nothing until its
own clock has caught up with them (a Pause and Activate there restarts it). A save that comes back from
it has no `runLength` and usually no cursor clock: the route runs the recorded run, `ReconcileCursorClock`
brings its cursors into the current cycle, and it switches again at its next run. A loop route stored with
an interval under its recorded run and no `runLength` (written by a build of this branch, then by an older
one) gets the recorded run's interval on load; nothing is delivered for it, because the loop clock never
repeated faster than the run.

**One switch for the clock, the ghosts and the numbers.** `RouteBackingMission.BuildMission` plans the
stays from the stored route (`ResolveStayCutPlan`, cached on the route by the middle-stop render's
signature) and sets `Mission.DockedStayCuts` only while the route has a run length. `RouteStaySwitch`
writes the run length and the interval (same multiple) only when a dry build of the loop unit, with the
live unit's own inputs, took the cuts. A unit that refuses them later goes back to the recorded run.

**When a route switches (O8).** A route with no run on the way (created, trimmed, activated, sent once,
paused) switches at once. A running one is looked at when a tick has flown every owed window, and
switches in the run AFTER the one it was first seen in, before that run's first dock: the loop restarts at
that run's own launch, so the ghost stands where it stood, nothing is owed before it and no dock is lost.
The next tick's `ReconcileCursorClock` therefore reads cursors that already count the new clock.
Between two runs the next launch keeps its distance from the last one.

**Going back in time.** `RouteLoadReconcile` gives a kept route the save's run length and interval back
before it compares clocks, when they are all that differs, so a load from before the switch replays the
same runs and switches again by the same rules. A route the player edited after the save keeps its own.

**A docked pair that drives.** Fail closed: the farthest the recorded pair got from where it docked is
measured per landed stay (`RouteDockedStay.MovedMeters`), and past `RouteStayCuts.MaxDockedMovementMeters`
(2 m; parked pairs in the fixtures settle up to half a metre) the stay is kept, `moved-while-docked` on
the `Docked stay cuts:` line. A pair that turned on the spot is kept the same way: its heading would snap
over the cut. The farthest it turned from its rotation at the dock is `RouteDockedStay.TurnedDegrees`, the
limit `RouteStayCuts.MaxDockedTurnDegrees` (5 degrees; the relay fixture's parked pair settles by 1.5).
A stay whose places or rotations were not recorded over the ground is `movement-unread`. A landed stay an EVA
or another departure split is played as recorded, `split-stay`; the owner has not ruled on it. So is one during
which another ship the run draws drives, flies, comes or goes, as for loops (`MissionStayCuts.AnotherShip`, the
`another-ship-*` reasons of 9.5, since 2026-12-24): all ships of a launch play on one clock.

**When the stays cannot be read.** The plan is asked for every rendered frame. A body that does not resolve
(not loaded yet, or its planet pack removed) leaves the plan unknown and is remembered with the plan's key:
each frame then only looks that body up, and the read repeats once it resolves or the key changes. A read
that throws gives a plan without cuts under the same key (the recorded run is kept) and one Warn, and an
exception for one route no longer ends the ghost selection for the routes after it
(`RouteGhostDriverSelector`).

**Debris still falling at the run's end.** Unchanged: each launch's copy falls on 1:1 from the instant its
own run ended. Not handled: a stage dropped before a stop and still falling DURING the time left out jumps
ahead in its fall by that time (rover flights drop nothing; a hop between ground stops could).

**The Trim window (O9).** `RouteTrimService.Preview` reads the run length and the stays from its scratch
route by the same plan and dry loop build. A stop whose wait is left out keeps its grey line, whose hover
says how long the route waits there, and leaves the "of it docked" clause; a wait the loop plays as
recorded (a stop in orbit, a pair that drove, a loop that refuses the cuts) reads `waiting time, kept`,
stays in the clause and gets the amber line, unless a cargo warning is shown. A route that touches a stop
in orbit is not built dry: its stays are all kept, and the build would leave the scratch route's station
reading in the session. While a body is not loaded the window reads as before.

**The candidate rows and an offered part (2026-12-22, after the merge with the direct hop).** A
candidate's `Transit` cell and the part a refused flight offers read the run as the created route flies
it, measured by the Create Route window's own dry build (`RouteTrimService.FlownRunSeconds`) at most
4 candidates per refresh and remembered until the committed recordings, the flight or the part change
(`Logistics/CandidateRunLengths.cs`); a row not measured yet shows the recorded run. Before, the row
said 162.74 s and the window it opened 116.02 s. The countdown and the arrival read `Route.RunSeconds`
for the next launch on every basis, a re-aimed early launch and a ladder launch's extra laps included.
The part "from B" of `rover-relay-c-trimmed-only` (lane RVR-26) holds no docked wait: 61.64 s recorded,
shown and flown.

**Numbers.** `rover-relay-c-recorded`: 162.74 -> 116.02 s, docks at launch + 44.38 and + 116.02.
`rover-relay-recorded`: 151.44 -> 103.66 s. No other committed route fixture holds a middle stop on the
ground.

Merged with the direct hop on 2026-12-22. A route on a relaunch schedule (timed to a station) is never
built dry: its unit takes no cuts at any run length, and that build published its launches at the cut
spacing under the route's name, so the next live build found none of the launches it had flown or announced
(xUnit `RouteStaySwitchTests.ScheduledRoute_IsNeverBuiltDry_AndKeepsItsAnnouncedLaunches`). The Trim window's
wait texts name the stop by its vessel (todo ROUTES-FINISH-1-0-6 D14, `TrimWindow_NamesTheStopOfAWaitByItsVessel`).

### 9.4 Step 3, the inert core for a round trip (2026-12-22)

`Missions/StationLadderStay.cs` and the station ladder take a docked wait at the destination of a round
trip A to B to A: `StationLadderStay` is one unbroken stretch on rails at B with its measured lap, and
every run leaves out the most whole laps of it that still bring A inside its tolerance at the return dock
(`StationLadder.SolveStayLaps`). Nothing hands a stay in: with none, every schedule, clock and lane is
unchanged.

- One number per schedule. A launch sits on A's own grid, so the return error is the same on every launch:
  `bias at the return - bias at the undock - n x lap`, wrapped into A's lap. What that gives (tolerance
  3 degrees of A's lap, about 16 s), in cells: laps 1957.1 / 1894.8 s leave out 0 of 11, 0 of 22 and 94 of
  113 for 1, 2 and 10 Kerbin days docked; 1958 / 2349 s give 5 of 9, 15 of 18 and 25 of 91; two stations on
  one orbit give nearly all of them (0.5 s apart: 11, 22 and 32 of 110). So the wait that stays is under one
  lap only when the two laps match, and nothing at all is left out for most pairs docked a day or two.
- Every launch carries a clock entry with the cut, rung 4 and the runs with as many laps as recorded
  included. Extra laps of the way out stay an independent part of the entry; a lap left out there is cut
  before the wait's, so the cuts are sorted. The next run is due after the played run, a dock after the wait
  comes earlier by it (the direct dock instant agrees with the drawn clock), and the body-fixed shift covers
  the flight after the wait.
- Refused, flown as recorded, with the reason on the schedule's line (`stay=[... skipped=0 why=...]`): no
  timed return dock, a later dock at another station (R8), a dock inside the stretch, a wait at another
  station than the destination, a stretch that overlaps the way out's coast, no lap that fits.
- A rebuild (lock plan 4.6 items 3 and 4): a launch let go is searched from the build's clock on with the
  wait still shortened, and a launch that has flown keeps its instant and its shortened wait.
- xUnit `StationLadderStayTests`.

Owed before it can be switched on:
1. The fixture (T5.0c). No committed fixture holds a middle stop in orbit (`bdock-redock-transfer-recorded`'s
   lies outside its run). Record A to B to A, docked at B about 5 laps on rails, A and B on ONE orbit some
   degrees apart, model PHC-0, harvested with `harvest_bdock_station.py --keep-parsek`.
2. DONE 2026-12-23: the stay reader's row `station-return` (`RouteDockedStays.ApplyRow`) and `RouteStayCuts` passing
   the stay to `MissionLoopUnitBuilder.TimeByBothStations` (`plan-one-wait-schedule.md` 4.3).
3. DONE 2026-12-23 (`plan-one-wait-schedule.md` 4.2): the spacing and the next launch follow each run's played
   length.
4. DONE 2026-12-23: the waits of the run under way and of the announced launch are saved with the route
   (`LADDER_WAIT`), so a drifting station cannot move a ghost already past its dock.
5. DONE 2026-12-23: each launch picks its docked wait and the laps of the way back for itself, extra laps of the
   way out included. `SolveStayLaps` and the one-number rule above are gone.

Ground stops before a flight to orbit and ground stops on a scheduled route: BUILT 2026-12-23, cut to 10 s with
the launch later by the cut, so no whole body days are kept (`plan-one-wait-schedule.md` 4.5). Still kept as
recorded: a ground stop between two flights, and one on a re-aimed route or a station ladder.

### 9.5 Step 5, ground stops of looped missions that are not routes (2026-12-23)

What the player sees: a looped mission waits about 10 s at each stop on the ground, as a route does,
and its run is that much shorter. Built in the one place every scene's loop units and the Missions
window's come from (`MissionLoopUnitBuilder.ResolveStayCuts`), so all of them play the same run. The
plan is `Missions/MissionStayCuts.cs`; the 10 s and the limits are shared with the routes
(`Missions/GroundDockPause.cs`). Nothing is saved: the plan is kept on the mission in memory and made
again when what the loop draws changes.

- Stays come from the tree's dock and undock branch points, not from cargo windows (those are
  Logistics'), so a dock that moved no cargo counts too.
- A stay is cut only over time in which everything the loop draws stands still on the ground. Anything
  else keeps it as recorded, with the reason on the line `[Mission] Docked stays of the loop:`: in orbit
  (`not-on-the-ground`), another drawn ship or a dropped stage flying, moving, starting, ending or
  unreadable during it (`another-ship-*`), the pair moved, no undock (the mission ends docked), a stay
  between two flights. A ship the player unticked is not drawn and holds nothing back.
- A stay after the flight, or on a run with none, changes no launch. One before the flight starts the
  run later by the time left out, so the flight is flown at the instants it had; that needs a loop
  timed to a launch window (`no-launch-window` otherwise). A drive to another mission's depot reads as
  a meeting the loop cannot time, so such a mission keeps its wait before a flight.
- Period: a period the player typed is never changed; it must be at least the short run, because the
  copies of a self-overlapping mission are placed ship by ship and read no cuts. A shorter one, the
  10 s a new loop starts with and Auto (the 30 s auto-loop setting) included, keeps overlapping on the recorded run (`overlapping-copies`). The other way round, a period
  between the short run and the recorded one no longer overlaps.
- The Missions window's period cell shows the short run where it shows the run.
- An old save: a loop with such a period stands at another point of its run after the load, once.
  Missions deliver nothing, so nothing is counted twice.
- Re-aimed loops keep their recorded time. Mission Rewatch and the Mission Profile read the recorded
  flight and are unchanged. A route's backing mission is marked (`Mission.IsRouteOwned`) and keeps its
  own plan.
- Committed fixtures with such stays: `rover-relay-c-recorded` (264.2 s -> 166.34 s),
  `rover-relay-recorded` (250.56 -> 150.4), `rover-route-recorded` (151.08 -> 80.34) and their copies.
  None changes at the default period.
- xUnit `MissionStayCutsTests`. Lane `LSD-16-mission-loop-ground-stop` green `2026-12-23_0910`.

Stays in orbit: built 2026-12-27 for loops whose path is turned with the station they leave. Open: loops that
wait for their stations at their recorded places, stays beside a leg to a moon or planet, and docked time
left out of copies that overlap.

### 9.6 Step 3, the path turned at each dock (2026-12-27)

The owner, 2026-12-27 11:39: "Turn the path at each dock". Loops did so since the same day (`TurnedStationsLaunch`);
a route does it from its first dock on (`Missions/TurnedAfterDock.cs`, `MissionRelaunchSchedule.LadderAfterDock.cs`).

- The ladder finds the launch, the way to the first station and the waits after it as before. Then, for that launch, the
  turned path is worked out: at each station the ship leaves with the first pass of the next one from 10 s after
  the dock on. It is flown when it ends the run at least 1 s sooner and the ship is docked no longer, else the launch
  stays as it was and is drawn where it was recorded (`LoopTurnBackBodies.AsRecorded`).
- Of the first eight launches of each forged route, seven turn round Zore, three round Slate and one or two round Kerbin
  and Havous. Where circling is short the ship keeps circling.
- Saved with the launch: `LADDER_WAIT` of kind `DockedLaps`, one step of the seconds the stay is longer or shorter,
  with the new optional key `turned`. A run launched before the update has none, so it ends on its old times; an older
  build that reads one finds no place for it and flies the stay as recorded.
- Left out, with the reason in the log: a ship of the flight that flies on beside the docked one (its replay would differ
  from launch to launch), a stop on the ground, another body on the way, a next station the turned path does not meet.
- xUnit `LoopRules/RouteTurnedAfterDockTests`: no run and no stop longer, unturned launches drawn as before, a route that ran
  before the update paid stop by stop over eight runs, a turned run over a load, a station away, the player's interval.

## A1 x A4: the warp catch-up and instant docks touch the same code

Proposed 2026-12-19 by the route docs audit, not an owner ruling. Both plans change how a run is
counted (`plan-route-warp-catch-up.md` R4, todo ROUTES-FINISH-1-0-6 A1 and A4), and neither plan
says what the other does to it:

- The closed form. Warp catch-up 4.1 takes the closed form (`PhaseAnchorUT + k * cadence + dock
  phase`) only for a flat unit with no loiter cuts, and bisects every other unit (up to 60 steps a
  window), counting on such units being few and their runs far apart (4.1, "Cost"). Instant docks
  step 2 puts cuts on exactly the flat ground routes (the first cuts on the FlatInterval basis), so
  after it every ground route with a middle stop leaves the closed form; at 100000x a 50 s route
  owes about 33 windows a frame (warp catch-up 4.4), each one a bisection.
- Folding. Warp catch-up 4.7 never folds the runs of a non-flat unit into a run-length row, the
  storage its risk 4 exists for; after instant docks step 2 those ground routes stop folding.
  Instant docks section 2 rule 4 (the computed wait can differ from run to run) also breaks the row's
  "first instant + period" encoding of run instants.
- Cursor resets. Warp catch-up 4.2 files every cursor reset as either a move of the anchor to the
  press or a `CursorSeedPending` reset. Instant docks step 2's O8 re-baseline (existing routes
  shorten at once, loop cursors re-baselined with no fire) is a new reset that keeps the anchor and
  changes the cadence; unless it sets `CursorSeedPending`, the warp queue reads the shorter cadence's
  cycle indices as an owed backlog on the first tick after the load (warp catch-up section 9,
  findings 2 and 3).
- The countdown. `RouteLoopClock.TryComputeSecondsToNextDockCrossing`, whose arithmetic warp
  catch-up 4.1 reuses for the closed form, is on instant docks' 9.1 list of readers that refuse a
  unit with cuts.

Built 2026-12-22: (a) and (b) below; a flat unit with docked time left out keeps the closed form
and its runs fold (section 9.2). For (c) see section 7 step 2: not a `CursorSeedPending` reset.

Rule: whichever of the two lands second owns (a) the closed form for a unit with cuts, (b) folding
of run rows on a unit with cuts, and (c) the O8 re-baseline filed under `CursorSeedPending`.
Proposed order (`docs/dev/supply-routes-index.md` section "Build order"): warp catch-up steps 1 and
2 before instant docks step 2, so instant docks adds one reset kind to a list the warp build has
already audited.
