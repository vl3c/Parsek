# Plan: instant docks (docked time out of a supply route's run)

Status: PLAN rev 1, 2026-12-13, on main 5bbe8f6. Todo `ROUTE-DOCKED-TIME-IN-RUN`. Owner rulings of
2026-12-13 are binding (section 1). Step 1a OPEN; nothing in this plan is built yet.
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

## 1. Owner rulings (2026-12-13)

- O1 (19:30Z). Docked time must not count in a route's length; loading and unloading are
  instantaneous events.
- O2 (19:38Z, card "Legs now, instant docks next"). The window change ships first (#3236); the
  engine change is planned and flown separately. This plan is that second part.
- O3 (19:41Z). Docked time is also one of the places where the route may spend time flexibly so the
  interplanetary trajectory solver can find a window, like parking orbits and the wait at a sphere of
  influence boundary.
- O4 (19:42Z). Open whether that belongs to mission looping or to routes. This plan: the mission
  loop engine owns it (clock, cuts, holds, schedules), a route supplies only where its docks are.

Defaults this plan builds on until the owner changes one (asked in the owner doc, "Decisions"):

- D1. Every existing route gets the shorter run at once (no old / new split).
- D2. A dock where no cargo moved is skipped like any other and shown as a grey line.
- D3. A stop at a station in orbit keeps up to one orbit of that station.
- D4. Supply routes only; other looped missions that dock are unchanged.

## 2. The player rule

1. A run is flight time. Docking, loading and unloading happen in an instant.
2. Recorded docked time is not replayed, however long it was.
3. A stop may still hold the ship for a reason: leaving a station at the right point of its orbit,
   meeting another station, landing on a chosen spot, catching a transfer window. The route waits
   docked for as long as that takes and no longer.
4. The wait is computed, not recorded. It can be shorter or longer than the recorded stay and can
   differ from run to run.
5. The Trim window's grey docked line says what the route keeps of the recorded stay.
6. When no safe skip exists, nothing is skipped: the stay is replayed as recorded and the window
   says so.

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
| landed | stays on the ground | nothing |
| landed | flies to empty orbit | under one rotation of the body |
| landed | meets a station | the shortest wait that lines the station up |
| at a station in orbit | anything | under one orbit of the station, plus whole orbits a later leg needs |
| before a transfer to another body | the transfer | what the window needs (step 4) |

Reasons: a landed ghost is body-fixed; an orbit is inertial, so the climb from the ground joins its
recorded orbit only at the recorded rotation phase (whole body days); a ghost leaving a station
starts where the station was at the recorded undock, and the live station is there only after whole
station orbits. These are a reading of the playback code, not flown with a docked stop. Step 1
measures them; this table is corrected there before step 2 builds on it.

## 5. The wait slot (owner ruling O3)

Each docked stay inside a run becomes a wait slot: the recorded stay, the shortest seamless stay
(section 4) and the step by which it may grow (none on the ground, one station orbit at a station).
The scheduler picks the stay per run: the shortest that satisfies every later leg. Steps 2 and 3
only shorten a stay. Step 4 lets the scheduler lengthen one (a second station, a landing spot, and
on a re-aimed route the wait for the transfer window, which today fixes the departure at the window
and places the launch a fixed lead before it). Step 4 gets its own design pass with scenarios after
steps 1 to 3 have flown.

## 6. Scenarios

1. Ground relay, 35 s docked at the middle depot (the owner's screenshot route): run 4m 39s -> 4m 4s;
   the ghost reaches the depot, the load fires, it drives on.
2. Ground relay recorded over three years with the rover docked at the middle base: a run takes the
   minutes of driving.
3. Depot start: the stay at the start depot is already outside the run. No change.
4. Two stations in low orbit, two days docked at the first: step 3 keeps under one orbit of the
   first station; step 4 adds the whole orbits that bring the second into place.
5. Ground depot, then a station: step 3 keeps the shortest whole-day wait that puts the station where
   the recorded climb meets it; none inside the search limit -> the recorded stay is kept.
6. Launch, dock at a station, 200 days docked, transfer: step 4 makes the stay the wait for the
   window.
7. A dock where nothing was loaded: skipped like any other (D2).
8. A route already running when the change loads: its next run is shorter, its repeat interval is the
   same multiple of the shorter run counted from now, and the change itself fires no delivery (D1).
9. No safe skip (no orbit data for the station, a stay recorded in pieces that disagree): nothing is
   skipped, the line reads "kept as recorded".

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
  with the whole stay cut, and a stop at a station with a whole-orbit cut (and, as the control, a cut
  that is NOT whole orbits, expected to jump).
- Result: section 4 confirmed or corrected.

### Step 2: ground docks are instant

- The loop builder adds a cut per landed stay whose remaining run stays on the ground (first use of
  cuts on the FlatInterval basis).
- Run length, repeat interval, the next-delivery countdown and Route History times read the
  shortened run; the countdown counts across cuts.
- The Trim window drops "N of it docked" for a skipped stay; the grey line says what happens to it.
- The middle-stop station ghost has nothing to draw for a skipped stay: lane RVR-22 is re-pinned.
- New lane on `rover-relay-c-recorded`: a two-stop route sent once; the second delivery lands at the
  launch plus the two flights (the 57 s stay at the middle stop gone), cargo amounts unchanged.
  RVR-7 / RVR-24 / RVR-25 re-fly as regression.
- Existing routes (D1): the shorter run applies on load; loop cursors re-baselined with no fire.
- Rides along: a depot with no name of its own reads "Kerbin (surface)"; name it by its vessel.

### Step 3: orbit docks skip whole orbits

- Whole-station-orbit cuts for stays at a station; whole-body-day cuts for landed stays before a
  flight to orbit; on a scheduled route the schedule counts the cut as a shift of every later leg.
- A stay the rules cannot handle is kept as recorded, reason logged and shown.
- `station-pair-lko` holds a 6.5 s stay (under one orbit): it proves "nothing to skip" only. A
  fixture with a stay of several orbits is recorded for the real case.
- Waits for todo `ROUTE-STATION-READS-MOVED-AFTER-TIMEJUMP` (its lane needs two stations that stay
  put).

### Step 4: the flexible wait

- Design pass first. The scheduler may add whole steps to a stay within a limit; a re-aimed route
  treats a stay before its transfer as the wait for the window. Needs a recorded interplanetary
  fixture with a docked stop (none committed).

## 8. What does not change

- Recordings: never rewritten; a skip is computed when the loop is built.
- The save shape: no stored key renamed or removed; a stored number, if one is needed, is a new
  optional key.
- Cargo, the trim choice stored on a route, logistics never touching money.
- Looped missions that are not routes (D4).

## 9. Findings

(Step 1a and 1b append here.)
