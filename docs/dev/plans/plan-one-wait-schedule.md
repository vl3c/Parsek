# R7 / S6: one up-front schedule over every place a loop can wait

Open steps of this page are ordered in `plan-one-launch-planner.md` section 4 (2026-12-23), the one plan
for loops and routes; this page keeps the detail.

Status 2026-12-23: DESIGN; of section 11, commit 1 (the search), commit 2 (the clock) and the first half of
commit 3 (the station ladder searches the docked wait and the way back per launch) are BUILT, INERT: no route hands
a docked wait in yet. What they do differently from the text below is in sections 3.1, 4.1 and 4.2. The switch-on
(3b, section 4.3), R8 (4.4) and commit 4 (ground stops, 4.5) are BUILT the same day, never flown; commits 5 and 6
are open. Read at cc102e53 (`claude/instant-docks-local`). Covers sequence
step R7 (T3.4, T5.0d) and solver step S6 (W4); R8 (A to B to C) and L5 (looped non-route missions) build on it.
Rulings used: O1, O3, O4, O5, O6, O9, O10, O11 (plan-route-instant-docks.md 1), Q1, R-1, R-3, R-4
(plan-route-destination-lock.md 2, 5.5). Labels: [read] = read in the code, [cell] = pinned by a test today,
[model] = computed by scripts from fixture numbers, never flown, [assumed] = invented where no fixture exists.

## 1. The shape in one paragraph

A run is an ordered list of WAIT PLACES and an ordered list of MEETINGS. Each place adds a whole number of its
own steps (a lap, a day) or, at a sphere-of-influence edge or a ground stop, any number of seconds. A meeting's
error is the sum of all waits before it plus the live reading's offset, wrapped into the period of what is met.
One pure solver picks the waits of one launch, leg by leg in recorded order: the soonest first dock, then the
soonest next dock, and so on, taking only a launch whose every strict meeting fits. The result is one timing
entry per launch, which the clock, the dock instants and the route store already read. Paths with a single
flexible wait keep the code they have today; the solver is proven equal to them, it does not replace them.

## 2. What the traces show (details in section 9)

1. The A-B-A core on the branch (`StationLadderStay`) is one lap number per schedule. For two stations on
   different orbits that is not enough, and neither is choosing the docked laps per launch: 9 of 12 runs still
   miss A at the return. Adding the RETURN coast's laps as a place makes all 12 fit, most of them at no extra
   time (one lap more on the way out, one fewer on the way back). [model] So R7 must include that place.
2. Whole laps docked at B alone cannot be relied on to meet C. A near-resonant pair (9 laps of B = 7 laps of C
   less 1.3 s) finds no fit within 2 Kerbin days for 52 of 60 tries; with extra laps of the B to C coast as
   well, 33 of 60; the other pair tried goes from 27 of 60 to 0 of 60. [model] R8 needs both places.
3. A ground stop before a flight to orbit should not wait docked for the launch day: the run starts later and
   the stop keeps its 10 s (O10, "launch late"). Same arrival at the station. [model]
4. A planet landing after a station dock, refused today, always has a schedule when the hold at the edge serves
   the station and whole docked laps serve the ground: 0 to 6.2 Kerbin days in five windows. [model]
5. Cost is small: at most about 30000 tries for one launch, typically 1000 to 5000, once per launch. [model]

## 3. Data model

New file `Missions/WaitPlan.cs` (pure, headless, no KSP types):

```
enum WaitKind { StartGrid, FreeStart, CoastLaps, DockedLaps, ParkingLaps, GroundPause, SoiHold }
enum WaitObject { Station, BodyRotation, MoonConfiguration }

sealed class WaitPlace {
  WaitKind Kind;
  double AtUT;            // recorded instant the wait is inserted or cut at; identity with Kind
  double StepSeconds;     // lap / day; 0 = continuous (FreeStart, SoiHold, GroundPause)
  long RecordedSteps;     // whole laps in the recording
  long MinSteps, MaxSteps;// relative to the recording; MinSteps = -RecordedSteps (docked), 1 - recorded (coast)
  double MinSeconds, MaxSeconds; // continuous kinds only
  double WrapStartUT;     // NaN = hold the clock and let the ship coast on (coast lead)
  int Rank;               // tie-break only, section 4 step 5
}
sealed class WaitMeeting {
  WaitObject Kind; string Role; uint Pid;    // Role: Destination, Return, Next, Landing, LaunchDay
  double UT, PeriodSeconds, BiasSeconds, ToleranceSeconds;
  bool Strict;            // not met = the launch is not taken; best effort = reported only
  int AfterPlace;         // the last place that moves it
}
sealed class WaitPlanInput { double UT0; IReadOnlyList<WaitPlace> Places; IReadOnlyList<WaitMeeting> Meetings;
                             double CapSeconds; WaitOrder Order; string Tag; }
struct WaitChoice { long[] Steps; double[] Seconds; double[] Errors; double AddedSeconds; bool Within; string Why; }
```

Error at meeting j: `wrap(sum(places 0..AfterPlace: steps * StepSeconds + Seconds) + Bias, Period)`. This is
the formula the ladder uses today (`k*T_g + n*T_c - stayCut + (bias - b_g)`) with every term a place. [read]

| Kind | Step | Min / max against the recording | Serves | Shown as |
|---|---|---|---|---|
| StartGrid | start station's lap, pad day, synodic window in whole days | 0 .. cap | exact start | the launch |
| FreeStart | any instant | 0 .. | start on the ground with no sky to match | the launch |
| CoastLaps | the coast's lap | 1 - recorded .. +30 routes, +10 pad knob (today's limits) | the next dock | extra laps |
| DockedLaps | the lap of the station docked at | -recorded .. +1024 | the next dock, a landing | docked |
| ParkingLaps | the parking orbit's lap | 1 - recorded .. +10 | the next dock, departure | orbiting |
| GroundPause | none | exactly 10 s, or 10 s + the wait to a launch day | flight to orbit | docked |
| SoiHold | none | 0 .. one period of what is met | landing spot, station at a planet | waiting at the edge |

A docked stay or a coast shorter than one lap has no lap to repeat: the clock holds and the ship coasts on
(`HoldUT` + `CoastLeadSeconds`, built for direct hops). The docked ship must stay on the live station meanwhile;
a commit 3 cell pins that. For a free ship it is lane LSD-12, not flown at this head.

### 3.1 Clock output

As built (commit 2, 2026-12-23): `LaunchTimingEntry.Inserts` is a list of `LoopInsert { AtUT, Seconds, LapSeconds,
Holds }` in recorded order, the counterpart of its list of cuts. A wait repeats the recorded lap that starts at `AtUT`,
or (`Holds`) keeps the clock at `AtUT` while the ship flies on. `EffectiveSpanSeconds = span - cuts + sum(inserts)`.
One pair of functions maps both ways for every reader (`GhostPlaybackLogic.LaunchInserts.cs`:
`RemoveInsertsFromPhase`, `AddInsertsToPhase`); the span clock, the station approach's timeline, the end of a fall and
the map's hold window go through it. The knob and the ladder still add at most one wait, so nothing plays differently
yet; `LaunchInsertsTests` pins one wait bit for bit against the old mapping and runs two waits with a cut.
Since commit 3a the ladder hands the list over sorted by instant, with every wait off the cuts, and the dock instant
after a wait (`LadderEventShiftSeconds`) sums every wait before the event. A wait at a cut's start or inside it would
share that place with the cut: a dock there would read as after the wait. A wait lies strictly after the dock and
before the undock, so cargo still moves once.

## 4. The search

New file `Missions/WaitPlanSolver.cs`, one entry `TrySolve(input, dueUT, notBeforeUT, out WaitChoice, out LaunchUT)`.
Deterministic: no clock, no random, integer steps, fixed tie-breaks. Same inputs give the same bits.

1. Launches in time order from `max(due, built-at clock)`, on the start grid. The cap (R-1, 43200 s) needs one
   launch inside `[due, due + cap]` whose whole chain fits; then the scan goes on until a later launch cannot
   dock sooner (today's `DocksSoonest`). None in the cap: rung 4, the same search with the destination as the
   grid and the start station not exact.
2. For each launch, coast laps in today's order (0, -1, +1, -2, ...). Keep those that meet the first dock.
3. For each of those, the next leg: its places (docked laps at B, coast laps, edge hold) by added seconds, the
   smallest total that meets the next strict meeting. Then the leg after it. No fit in a later leg goes back to
   the next candidate of the leg before.
4. Order of preference: soonest first dock, then soonest second dock, then the rest. Waits therefore ADD per
   leg (Q1), and cargo for B is never held back for C's sake while a fit exists.
5. Ties, only between choices that reach the same pass of the station met (same whole number of its periods,
   an integer, so the order is transitive): launch later before anything else, then fewest changed coast laps,
   then parking laps, docked laps, edge hold (O10 and the W4 text); last the earlier launch.
6. Continuous places are not searched: the last continuous place before a meeting is solved in closed form
   (`(-shift) mod period`), one value per combination of the counted places. FreeStart is solved backwards from
   the first fixed instant after it (section 9, case 6).

Bounds and cost: per launch `launches in cap (22) x coast laps (32)`, times `docked laps x coast laps` only for
the about 1 in 60 that meet the first dock (3 degrees each way). Measured in the model: A-B-A 5700 tries at most,
A-B-C 28500 at most inside the caps, plus up to about 38000 when the wait at B has no cap. A budget of 200000
tries per launch ends the search as "no fit" with one log line; a cell holds the fixtures under 50000. Launches
are solved lazily and cached per cycle as the ladder does; the frame path never searches.

A third station multiplies survivors, not the full product; a cell runs a synthetic 4-dock chain at the budget.

### 4.1 As built (commit 1, 2026-12-23)

Where this section and sections 3, 4 or 7 disagree, this one is what the code does.

Types: `WaitPlace` has also `EndUT` (the end of the recorded stretch; overlaps and a meeting inside cannot be told
without it) and `BiasSeconds` (the launch grid's own bias, so launch k is at `UT0 - bias + k * step` and the two grids
of a ladder come from one input). `Rank` is gone: the order of `WaitKind` (coast, parking, docked, ground, edge) IS the
tie order. `MinSeconds` / `MaxSeconds` count against the recording like every step (a stop of 57 s held to 10 s is
-47), so one sum gives every error. `WaitPlanInput.FallsBackToDestinationGrid` switches rung 4 on. `WaitOrder` has two
members, `DocksSoonest` and `FirstLaunchFewestLaps` (which is R-2's "earliest launch, fewest laps" too).
`TrySolve` takes the previous launch as well (`afterUT`): the ladder needs "strictly after it" when the spacing is 0.

Order, where today's ladder and section 4 differ (today's wins, pinned over 200 launches):
- Two launches of a start grid are compared as the ladder does: launch plus the coast laps' seconds, a lap left OUT
  counted like one added, in whole steps of 0.1 ms (launches that wait for one pass would otherwise be told apart by the
  rounding of a double); then the earlier launch; then fewer changed laps, of equal numbers the laps left out first; then
  the shorter wait. "Launch later" (step 5) and "the same
  pass" hold only for a free start and for the legs after the first.
- A strict return in the same leg as the first dock (no place between them) is tested with it, as today. So "two
  strict meetings after the last flexible place" refuses a plan only where one wait of any length would have to
  serve two different periods; with counted laps beside it the search tries them all.
- Rung 4 takes the destination's first window at or after due, with recorded coast laps, and tests nothing else of the
  first leg, as today. A later leg that only returns to the start station is met when it can be and is flown as
  recorded when it cannot (`Within` false). A later leg to another station stays strict. The grid is the first station
  of the leg that is not the way back, in whatever order the meetings are listed.

Order of the work: with later legs, every launch of the cap that meets the first dock is listed and sorted before any
later leg is searched. The answer is the same as searching launch by launch, but a later leg is searched only for the
launches that win; the near-resonant pair of case 3 fell from 123001 tries to 23792.

Fail closed: a meeting whose period, bias or tolerance does not read refuses the whole plan (the plan text dropped the
place): with it unread there is no telling whether the run flies past an empty dock. Also refused: an unread start, a
moon configuration with a station. A place is dropped for an unread step or limit, for leaving out more laps than were
recorded, for cutting more seconds than its stretch took, for overlapping the place before it, and for a meeting on
the wrong side of it.

Tries: every launch looked at costs one, also one whose wait does not fit, so a cap with no end stops at the budget. A
first leg with two coasts of 32 laps each AND later legs spends the budget before the first chain is tried, and rung 4
is then not tried either; commit 3 checks its real inputs for that shape.

Measured tries for one launch (budget 200000): case 1 at most 80, case 2 at most 1181, case 3 at most 23792 over sixty
runs of either pair with no cap at B (734 for the traced run), cases 4 to 6 at most 79, the 4-dock chain 6598.

The unreached-method pin (`scripts/arch/facts_pins.toml`) went from 399 to 406 for it: seven methods only tests call
until commit 3 calls the search; lower it again there.

Not in the core: reading places from a recording, the clock, the save, the announced launch (commits 2 and 3).

### 4.2 The ladder as built (commit 3, first half: 3a, 2026-12-23)

- `StationLadderStay` hands the ladder one stretch on rails at the destination with its lap, and
  `StationLadderDirectCoast` or the recorded parking laps of the way back hand it a second place. Both are
  `LadderPlace`s (`StationLadderStrict.LaterPlaces`). The search of section 4 runs only when a ladder has such a place;
  every ladder without one keeps today's scan, untouched, so today's routes cannot move.
- Per launch: the docked wait may lose all its recorded laps and gain up to 1024; the way back changes by the ladder's
  own coast limits. The number is picked for that launch, extra laps of the way out included.
- Rung 4 (no launch in the cap meets both stations): the destination is met, and the return is met when it can be.
  When it cannot, nothing is waited for: every whole docked lap is left out and the way back is flown as recorded.
- A run is as long as its own waits make it. The next launch is due after the played run, and the spacing scales with
  the shorter run.
- An announced launch keeps its departure and its first coast; only the later waits are solved again. A run under way
  is drawn from its saved waits (`RouteLadderChain`, `LADDER_WAIT` nodes, `RouteCodec.LadderWaits.cs`). The places are
  read from the recording alone: a start station that no longer matches its recorded orbit only stops new launches from
  searching (`SearchesLater`). An announced launch on rung 4 whose waits no longer fit keeps them as shown.
- A saved wait of the run under way is not used, with one Warn that names why, when its place is gone, its lap changed, or its number lies
  outside the limits: that place is then drawn as recorded.
- `PhaseGrid` holds the three pure grid helpers the ladder and the search share, so neither the search nor its types
  join the type knot.
- The unreached-method pin fell back from 406 to 399.

### 4.3 Switched on for a route that goes back (commit 3, second half: 3b, 2026-12-23)

- `RouteDockedStays` reads a stay at a station whose only later stop is the start station as `station-return` and gives
  its stretch on rails and its lap. A later stop at the stay's own station (a re-dock) may stand before the return;
  any other station, a surface stop, another body or a landing after the stay breaks it, and it reads as before.
- `RouteStayCuts` keeps such a stay on a scheduled route (`timed-per-launch`) and hands the longest one on
  (`Mission.RouteLadderStay`, `RouteGoesBack`). Only stays at the station the run is timed to count, from its timed
  dock on: A to C to B to A is timed to C, so its wait at B is kept as recorded (`not-the-timed-station`). Its laps are no fixed cut: every launch picks its own.
- `MissionLoopUnitBuilder.WayBack.cs` reads the way back: the last run of whole laps between the last undock and the
  return, only when laps there move the return, else a coast of under one lap (`StationLadderCoast.FromDirect`), else
  none, with the reason in the ladder's line (`stay=[..] coastBack=[..]`). Recording data only, so a drifting station
  never changes which places a saved run is read with. The unit's signature names all of it (`WB:`).
- Cost, measured on the shape of `station-stay-recorded` (five laps docked, direct hops both ways), eight launches a
  build, twelve random skies each, on the cloud machine: two stations on one orbit 0.3 s apart in lap 101 ms on average
  and 248 ms at worst with both coasts; laps of 1957 / 1894 s and 1957 / 2349 s at most 12 ms. Both stations were met
  on every launch of the last two pairs; on the first pair, whose line-ups hardly move, on 72 of 96 launches with
  the coast back and 24 of 96 with none. The rest are rung 4: the destination is met and the return is not.
- The ship closes on the live start station at the return dock too, on every launch that meets it (4.4).

### 4.4 A to B to a different C, and the second approach (R8, as built 2026-12-23)

Built and on. `StationLadder.NextStationWaitsEnabled` (read once, by `RouteBackingMission.ResolveStayCutPlan`) is the
switch: with it off `Mission.RouteNextDockUT` is never set and the later docks are flown as recorded. Proven headless
only: no lane has flown it.

- Since 2026-12-24 every dock after C is timed too (todo ROUTE-LATER-STATIONS-NOT-TIMED); see "Further legs" below.
  Where this section says a later dock is refused or flown as recorded, that note replaces it.
- Shape. `RouteDockedStays` tells `RouteDockedStay.NextStation` for a stay in orbit whose next dock at another vessel is
  the run's last one, in orbit round the same body, at a vessel with a pid and a launch guid. A re-dock at the stay's own
  station may stand before it. Refused, each with its reason on the `Docked stays:` line (`next=cannot-tell:...`): a
  surface stop, another body, any dock after C (one more at C too), a vessel that may be the stay's own, no pid or
  guid, a landing or a flight elsewhere on the way, an unread rest. The start station next is the way back (4.3).
- Handed over: `RouteStayCuts.Plan` takes the longest stay at the timed station (most whole laps, else the longest
  stretch on rails), `RouteBackingMission.HandOverWaits` sets the stay and C on the mission. A stay under one lap
  waits too: the clock holds in the middle of its longest recorded piece (`StationLadderStay.HoldUT`). The coast of the leg
  to C is read by the same `ReadCoastBack` as a way back. All of it is recording data only.
- C's own reading: `StationNextLock.Read`, once per build, the return dock's reader (`StationOriginLock.ReadDock`).
- Ladder: C is one more strict station (`StationRole.Next`) on every rung, behind the docked laps (0 to +1024) and the
  coast laps. B's dock stays the soonest one: the ship waits for C at B, never at A.
- No launch that meets C (none within 1024 laps, the try budget spent, C gone or unread): none is taken. The chain
  parks as "no launch scheduled yet", with its recheck date, and is searched again from the cap's end, one stretch
  each time the clock gets there. A run under way and an announced launch that still fits keep their waits (section 6).
- A recording with nowhere to wait before C (no stretch on rails at B, no coast, no circling orbit on the leg) flies to C as recorded, as today,
  with `nowhere-to-wait` on the schedule line.
- A dock at C the recording cannot name (`NoStation`, `NoMeetingPoint`) flies on as recorded too, with one line: no later
  reading could change it, so the route would stay parked for ever without a reason.
- Saved and announced as in 4.2 (`LADDER_WAIT`). The signature names C, its dock, the stay and C's live class and bias
  (`NS:`).

**Further legs (built 2026-12-24).** `MissionLoopUnitBuilder.ReadFurtherLegs` reads one `StationLegOn` per stop after
C (`StationLadderInput.FurtherLegs`), up to the first stop on the ground, round another body, or whose dock the
recording does not tell. `MissionRelaunchSchedule.LadderWithFurtherLegs` times them after the launch, C and the way
there are settled: each leg starts from the error the last one left and takes the fewest laps, docked at the station
before it or coasting on the leg, that bring its station in (no search over products). A turned launch is only tried
where every such station passes near enough (`LadderCanMeetLater`); a leg that then finds no wait is flown as recorded. A stop at a station the run was at is a leg like any other; only when a dock
before it has nowhere to wait is nothing waited for (`FurtherStations.MayWait`), because the way back relies on the
recorded phase. Every further station has its own live reading (`StationLoopCancel`, keyed by leg), so a gone or moved
one holds a route, and its own approach plan (`LoopStationApproachPlan.LaterDock` counts the docks). Loops take the
same path. Saved and announced waits: the places of the further legs follow those of C in `LADDER_WAIT`.

**The rule for a C that is gone or moved, in player words:** a route flies only while every station it visits is on the
orbit it was recorded on. When C is destroyed or moved, no new run leaves, the cargo for B included, and the route
pauses with the same message and status line as for A and B, naming C. The ship is not drawn while it lasts. A run that
has already delivered at B finishes (section 6): its cargo for C has left A, so a C that only moved still gets it, as on every
route with two drops; a C that is gone gets nothing. When C is back on its orbit, the route goes on by itself. While C is there, cargo for B never waits for C's sake.

**The second approach.** A unit closes its ghost on every live station its ship is timed to: the destination, then the
next station C, or the start station on a way back (4.3).

- Shape: `LoopStationApproachPlan.Next` links the later dock's plan behind the first one, in recorded order;
  `IsLaterDock` marks it. `StationApproachPlanBuilder.TryBuildLater` builds it from that dock's own live reading
  (`StationOriginLock.ReadDock`), refused when its station does not match or its ship never left the station before.
- In force: the member decides (`LoopUnit.StationApproachOf`). A Dock ends the recording that flies to it, so no member
  flies two approaches and no recorded UT is needed. Every reader asks it: placing, hiding, the log, the map and
  Tracking Station clock, the coast lead, the Space Center.
- Time correction: the later dock's own error (`MissionRelaunchSchedule.TryGetLaterStationLeftoverSeconds`:
  `NextErrorSeconds`, else `ReturnErrorSeconds`). Its ramp starts at the lead before that meeting, never before the
  undock from B, on the launch's own clock, so the waits before the leg lie outside it.
- A launch that does not meet the return dock (rung 4) has no approach there: ship and docked pair are drawn as recorded.
- Hidden after a dock: by member too, not by the plan in force at the clock. B's own piece, left behind by the undock,
  stays hidden beside live B while the ship flies on; each docked pair asks its own station only.
- Log: the first plan's lines are unchanged. The later one has its own `station approach plan:` line, and its
  `dock reached:` line ends in ` station=<pid>`; a refused one says `no approach at the later dock: <reason>`.

Limits: at the undock from B the ship is drawn where the recording had it, off live B by what the launch missed B by.
On a leg too short to absorb C's whole error at 5 percent the rest closes in the hand-over.

Flown green 2026-12-23: LSD-18 (T2.6, on `station-trio-recorded`) and LSD-14 (the return dock, on `station-stay-recorded`).
Owed: a look at the docked pair beside live Station B during a wait whose clock holds (a stay under one
lap), which no flight has shown.

### 4.5 Ground stops on a timed route (commit 4, as built 2026-12-23)

Shape: case 6. A stop on the ground is a LEAD stop when the run was on the ground, round one body, up to it and flies
away after it, and a TAIL stop when the rest of the run stays on the ground (`landed-ground`, 9.3 of the instant docks
plan). Both keep 10 s per stop (O5; per dock until 2026-12-24).

- Not the solver: no FreeStart or GroundPause place is searched. With S = the seconds left out before the flight, a
  relaunch schedule is built with its launch grid at `ut0 + S` (`MissionRelaunchSchedule.StayCuts.StartLater`). Scoring reads only
  `k * period`, so launches, leftovers and laps are today's and every published launch is today's + S; the floor and
  the spacing count published launches (O10, launch late). A tail stop shifts no launch.
- Before the stop: `RouteDockedStay.Before` (`Ground` / `Flight` / `Unknown`), read over [span start, dock] of what the
  loop draws plus the earlier docks. No recorded surface time, or an earlier dock with no endpoint, is `Unknown`. Row
  `landed-lead`, keep 0. The plan carries `LeadCuts` (the leads are always the first cuts), handed over as
  `Mission.DockedStayLeadCuts`.
- Clock: every launch has a `LaunchTimingEntry`, without the phasing knob one for all launches; with it the cuts are
  merged with the knob's in recorded order. The unit's own `LoiterCuts` stay null (INV-3).
- Body-fixed shift: the seconds left out before the instant are added back
  (`MissionRelaunchSchedule.StayCutSecondsBefore`), so the flight stands against the ground exactly as today: it is
  played whole days (and laps) after the recording. The ground legs are fixed to the body anyway.
- Spacing: an automatic or shorter interval may repeat as fast as the run is played; a longer one keeps its meaning.
  The unit's cadence stays at least the recorded span, so a scheduled unit never reads as overlapping itself.
- Flat but phase locked (pad to orbit and back down): the static cuts, first launch = the first faithful window + S at
  or after the loop's floor. With tail stops only it is what it was.
- Refused, recorded wait kept, reason on the `stay cuts refused:` line: `re-aimed-unit`, `station-ladder`,
  `no-launch-window` (flat, not phase locked, lead cuts), `timed-event-after-cut` (a tail cut before something the
  schedule times, or a schedule that does not know its timed instants), `invalid-cuts`. Kept in the plan:
  `flight-before-and-after`, `run-before-unread`, and moved / turned / unread stays as before.
- `RouteStaySwitch` asks the running schedule (`RefuseScheduledStayCuts`, the builder's own rule) instead of a dry
  build, which would announce launches under the route's name. A scheduled route, and a flat one with lead cuts,
  switches before its first run or parked between two, never in a run (`mid-run`).
- The Trim window reads a run that touches an orbiting station off the plan (`RouteTrimService.TimedRunTakesCuts`): cut
  when it starts on the ground and every stop is at the start body or one of its moons. A stop whose schedule then
  refuses (the station's lock is refused, so nothing times the run) would show the short run while the route keeps the
  recorded one; the run length line of the log says which.
- xUnit `ScheduleStayCutsTests` (50 launches, knob on and off, station bias), `RouteLeadStayTests` (a whole route: a
  ground stop put before the launch of `depot-route-recorded`), `RouteDockedStaysTests.LandedStay_WhatTheRunDidBefore`,
  `RouteStayCutsTests`, `MissionPeriodicityTests.Build_RouteStayCuts_*`.

Lane `LSD-15-route-ground-stop-then-station` (green `2026-12-23_0904`) on the DERIVED fixture
`depot-route-ground-stop-derived` (`harness/tools/build_depot_route_ground_stop_derived.py`): `depot-route-recorded`
with 300 s on the pad written in before its liftoff, 200 s of them docked at a landed rover. Recorded run 16358.0 s, left
out 190 s, launch 44409.10 (190 s after the recorded run's), ground delivery 44469.10, station dock 66158.98 as before;
pinned by `RouteGroundStopFixtureTests`. The ship and the rover were never one vessel there, so the lane proves the
clock, the launch and the cargo, not how a docked pair on the ground is drawn.

Owed: the lane's first flight, and a flown recording of the shape. No FLOWN fixture holds a middle stop on the ground on
a timed route: the ground stops of
`rover-relay-recorded` and `rover-relay-c-recorded` (and its copies) are on runs that stay on the ground, and every
timed route fixture docks in orbit only. The smallest one: one ship on the pad beside a landed depot, dock over 10 s
with cargo moved, undock, launch, dock at a station in low orbit.

## 5. What is saved

All additive, no format bump (absent = the recorded number, as today).

- Beside `ladderBase...` and `ladderNext...`, one child node per changed place after the first coast:
  `LADDER_WAIT { of = base|next, kind = DockedLaps, at = <recorded UT>, steps = -2, step = 1894.1222 }`.
  The first coast keeps `ladderBaseLaps` / `ladderBaseCoastLap`, so saves of today read unchanged.
- `at` + `kind` name the place, not a list index, so a rebuild that finds one more place cannot shift them.
- An older build ignores the nodes and draws the run under way with recorded waits, once.
- `runLength` stays the usual run; per-launch extra time is `LadderExtraSeconds`, which may now be negative.
- Looped missions that are not routes and re-aimed loops save nothing: their schedule is re-derived from the
  recording and the window number (as today); a station's live orbit is not an input there except through the
  session commitment.

## 6. Announced launches and a run under way

- A run under way keeps launch instant, every wait and every step length it was launched with, whatever the
  stations do now: read from the base row, drawn from those numbers, its errors recomputed for the log only.
  This closes item 4 of plan-route-instant-docks.md 9.4.
- The announced next launch is kept when its SAVED waits still meet every strict meeting under the new reading,
  with today's rule for the grid point (`CommitmentMoveSlackSeconds`, at or after due). It is not re-optimised.
- If only a later leg fails, the later leg alone is solved again and launch and first coast stay: the player was
  shown a departure and a first arrival, and both still hold. If the first dock fails, the launch is let go and
  searched from the build's clock on, as today.
- Once the ship has docked at B, the wait there is fixed. A station of the route that moves holds the NEXT run
  (all stations of the route, 5.5), never the one under way.
- A saved wait whose place is gone (tree edited by an older build): that place is drawn as recorded, one Warn,
  as `ABaseWithLapsItsCoastCannotFly_IsDrawnAsRecorded_WithAWarn` does.
- Next run due = launch + the played length of THAT run. Trim is allowed only while Paused, and clears both rows.

## 7. Fail closed

| Case | Result |
|---|---|
| A period, bias or step is not finite, or a lap length was not read | the place is dropped: recorded wait kept (O9), reason on the schedule line |
| Places overlap, or a meeting lies inside a place's stretch | that place is dropped, reason named |
| A strict meeting has no place before it that can move it | meeting stays, no launch fits: today's outcome for that shape |
| Return to A never fits in the cap | rung 4 (B exact), as today |
| C not found within 1024 docked laps of B, or the try budget is spent | the route stays at A, existing "no launch scheduled yet" state, searched again from the cap's end |
| Two strict meetings after the last flexible place | refuse the plan, keep today's path |
| A re-aimed window has no fit within its slack (cadence less played run) | today's result for that window, amber as now |
| Moon configuration plus a station | closed as today until S6 commit 6 proves it |
| Moon tours inside one moon system | no re-solved legs ("no per-leg Lambert inside moon systems"); places only |

## 8. The rules in player words (for the docs and the existing hovers)

1. A run is flight time. A ship waits only when waiting makes it meet something: a station, a landing spot, a
   launch day, a transfer window.
2. It leaves as late as it can. It waits in orbit, docked, or at the edge of a planet's space only when leaving
   later would not help.
3. In orbit it waits whole laps: it leaves a station from the same point of the orbit as in the recording.
4. On the ground it stays about 10 seconds at each stop.
5. On a route with two stations to visit, it docks at the first as soon as it can, then waits docked there until
   the second lines up.
6. The next departure shown does not change once it is announced, unless a station moved.
7. If nothing lines up, the route stays at its start and tries again. It never flies past an empty dock.

No new window or label. The Logistics detail's existing hover may say "waits docked at B for 5 laps".

## 9. Traced cases

Scripts: `/tmp/Parsek-r6/cal_cases*.py`, `cases5.py`, `cases6.py` (scratch, short-lived; commit 1's
oracle rebuilds them).
Check of the model against cells: phasing fixture launches 61666.36 / 120380.18 / 179093.99 / 237807.80 with
errors -4.16 / -8.13 / -12.11 / +15.23 (cell: 61666.38 / 120380.19 / 179094.00 / 237807.81, -4.16 / -8.14 / -12.12
/ +15.21); stay table 0, 0, 94 / 5, 15, 25 / 11, 22, 32 identical to `StationLadderStayTests`.

**Case 1, A-B-A, same orbit** (`bdock-redock-transfer-recorded`, T_A 1956.82, B 0.30 s per lap slower).
Recorded: leave A 471.57, dock B 633.95, leave 640.41, dock A 958.55. Docked 6.5 s: no whole lap, so one place.
1. Launch grid: 4385.25, 6342.08, 8298.90 [cell]; dock B 4547.63; dock A 4872.2, error 0.
2. B drifts 0.30 s per lap and leaves its tolerance at cycle 15, rung 4 at 33742.89 [cell]. Unchanged by R7.
3. Same two orbits docked 2 Kerbin days [assumed]: 22 laps recorded, all 22 left out, return error 6.6 s, 143 s
   of the stay left. Docked 10 days: 54 of 110 (the drift adds up); the rest stays, or R7 closes it with the
   return coast.

**Case 2, A-B-A, different orbits** (`station-phasing-recorded`: T_A 1957.127, T_B 1894.122, coast lap 1925.43,
2 whole laps; return leg mirrored and 5 laps docked [assumed], until `station-stay-recorded` exists).
1. Leaving A at 61666.36 meets B at -4.16 s; stay and return as recorded meet A at 0. Runs 1 to 3 the same.
2. Run 4 (237807.80) needs one more lap out (+15.23 s at B). It reaches A 31.7 s off: past 16.3 s, so today's
   core refuses it and takes rung 4. No number of docked laps fixes an odd lap (docked laps move the return by
   63.0 s each, coast laps by 31.7 s: only even extra laps have a partner).
3. With the return coast: one lap fewer on the way back, error 0.00, run 21055 s, exactly as long as recorded.
4. Twelve runs: 9 on rung 4 with a fixed or per-launch stay alone, 0 with the return coast.
5. The price is the ladder's own: run 1 docks at B at 67109, where rung 4 would dock at 19760. This is the
   built order (the start station exact first, R-1, R-2), not a new choice.

**Case 3, A-B-C** (A, B as case 2; C = the depot of `depot-route-recorded`, T_C 2435.48; leg of 4000 s whose
coast lap is 2159.0 s [assumed]). Run 1: leave A 61666.36, dock B 67108.7, error -4.16.
1. Docked laps only: +5 laps (9471 s, 0.44 days), C at -9.0 s.
2. Docked laps and coast laps: 0 docked, 1 coast lap (2159 s), C at -14.2 s. The solver takes this one.
3. 60 tries, both caps 2 days: section 2 item 2. With T_C = 2349 s [assumed]: 60 of 60 fly, mean 0.8 days after B.
4. No cap at B: median 2.0, mean 6.3, worst 38.0 days for the resonant pair; 0.9 / 1.0 / 2.2 for the other.
   Holding at A instead: worst 66.3 days for the resonant pair, 2.3 for the other. So wait at B (Q1 as ruled).

**Case 4, pad to a station** (`depot-route-recorded`: launch 1420.25, coast lap 2790.94, 3 whole laps, dock
17478.25, day 21549.425, T_C 2435.48, tolerance 20.3 s).
1. Day 1 (22969.67): -369.9 s; one more lap -14.4 s: taken, dock 41818.6.
2. Day 2: nothing in -2..+10. Day 3: ten more laps, +9.5 s, dock 110036.
3. Without coast laps the first day that fits is day 79. About 23 days in 100 fit with them.
4. Two flexible places, but the rule today is "first day that fits, then fewest laps", not "docks soonest".
   `WaitOrder.FirstLaunchFewestLaps` keeps it. This shape stays on its scanner (section 10).

**Case 5, re-aimed Duna landing** (`duna-direct-landing-recorded`: launch 4653504.30, SOI entry 9128242.10, down
9169647.49, Duna turn 65517.859, window spacing 912 days = 19653076 [cell: `ReaimLandingCensusTests`]).
1. Window 1: launch 24306580.1. Turned 2281.9 s short: hold 2281.9 s at the edge, down at 28825005.
2. Windows 2 to 5: 4563.9, 6845.8, 9127.7, 11409.7 s. One place, closed form, today's numbers exactly.
3. Launching 1, 2 or 3 days later inside the window makes the hold 46250, 24701, 3152 s: never shorter here, so
   the launch day is not worth searching for this shape.
4. A Duna depot (lap 4791.8 s, `interbody-route-recorded`) docked at first, then the landing, tolerance 5 degrees
   (910 s) [assumed mix]: the edge hold meets the depot (2919.7, 1047.6, 3967.2, 2095.1, 223.0 s), then 0, 28,
   28, 15, 16 laps docked (0, 6.2, 6.2, 3.3, 3.6 days) meet the ground. Refused today.

**Case 6, ground start, ground stop, flight to a station** (leg 1 `rover-relay-c-recorded`: 44.38 s to the dock,
stay cut to 10 s; leg 2 = case 4's flight [assumed mix]). Due 20000.
1. Leg 2 can leave at 22969.7 (day 1, one more lap, C at 41818.6).
2. Leaving at once: dock B 20044.4, docked 2925 s. Solved backwards: start 22915.3, dock B 22959.7, docked 10 s,
   C at the same instant. The second is taken (O10, O5).
3. Next run: day 3 (66068.5), ten more laps.

## 10. What each existing path becomes

"Kept" = the code stays, the solver is run beside it in a test and must give the same launches.

| Path today | After | Pin |
|---|---|---|
| Ladder rungs 1, 2, 4 (`MissionRelaunchSchedule.Ladder.cs`) | calls the solver when a later place exists (3a); without one the old scan stays | `StationLadderScheduleTests`, `StationLadderExtraLapsTests.Chain_MatchesTheOracle`, `RouteStationLadder*FixtureTests` |
| Stay core (`StationLadderStay.SolveStayLaps`) | DELETED in 3a; a DockedLaps place, per launch | `StationLadderStayTests`; the old table as literal numbers in `WaitPlanSolverTests` |
| Direct hop laps (`StationLadderDirectCoast`) | a CoastLaps place with a hold | `RouteStationLadderDirectLaneTests` |
| Lone station closed form | kept | `LoneStation_ClosedForm_ByteIdenticalToTheIteratedGrid_ForTheFirst8192Launches` |
| Pad + moon / station scan, phasing knob | kept (order of case 4) | `ScheduleWindowScanTests.RandomShapes_EveryLaunch_IsTheOldScans`, `MissionLoiterKnobTests` |
| Uniform clock, static ground cuts | kept | `SpanClock_NullSchedule_ByteIdenticalToUniformPath`, `NoCutsSet_NothingChanges` |
| Arrival hold, landing or station alone | kept, closed form | `ArrivalHoldPlannerTests.Landing_NeedsHold_AppliedWithMinimalForwardDelay`, `StationOnly_HoldComputedFromStationPeriod` |
| Joint landing + station hold | kept when it fits; the solver adds docked laps where it refuses | `DualLandingPlusStation_JointEngages_WhenLatticeFeasible`; `..._IncommensuratePastBudget_NoneWithAmber` changes on purpose |
| Launch-side loiter cut, departure turn, pad day snap, descent trigger, destination loiter trim | inputs: fixed offsets before the first place | `ReaimLandingCensusTests`, `ParkingPathLandingHoldTests` |
| `scheduled-unit` / `re-aimed-unit` stay refusals | `scheduled-unit` lifted for ground stops (4.5); `re-aimed-unit` and `station-ladder` stay, O9 | `Build_RouteStayCuts_OnAScheduledUnit_AndRefusedOnAReaimedOne`, `ScheduledRoute_IsNeverBuiltDry_AndKeepsItsAnnouncedLaunches` |

The INV-3 guard stays: a unit has per-launch entries, or static cuts and a hold, never both.

## 11. Commits

Each is one PR with CHANGELOG, todo, plan rows, one clean-context review. "Routes" and "Solver" name the thread.

1. **Core, inert: BUILT 2026-12-23** (section 4.1; Routes; Solver reads the types before merge). `WaitPlan`, `WaitPlanSolver`. Tests: a brute
   force oracle over random small plans; the six cases above as cells; the ladder rows compared over 200
   launches (the other "Kept" rows, pad scanner and arrival hold, only through cases 4 and 5: their comparison is owed
   before any of them is switched); tie-break, budget, 4-dock chain. No lane, nothing calls it.
   xUnit `WaitPlanSolverTests`, `WaitPlanOracleTests`.
2. **Clock inserts: BUILT 2026-12-23**, section 3.1 (Routes; shared file, Solver reviews). `LaunchTimingEntry.Inserts` and its readers (span
   clock, coast lead, map resolver, loop falls, dock instants). Tests: one insert is bit-identical to the old
   fields; two inserts with cuts between are continuous; cargo crosses once. Lanes LSD-11 and LSD-12 (12 must be green first).
3. **A-B-A switched on** (Routes; needs `station-stay-recorded`, T5.0c). First half (3a: the ladder, the save, the
   announced launch, the played length) BUILT 2026-12-23, inert, section 4.2. Second half (3b: the stay reader's row,
   the stay and the way back handed to the builder) BUILT 2026-12-23, section 4.3; left: the lanes. The ladder calls the solver; docked laps
   and return coast per launch; stay reader row for "back to the start station"; `LADDER_WAIT`; per-run length
   in `RouteStaySwitch` / spacing. Closes 9.4 items 2 to 5. Tests: save and load mid-stay, an announced launch
   kept, station moved while docked, old save without nodes. Lanes: new LSD lane on that fixture (route created,
   two runs, save and load while docked), LSD-6 and LSD-10 again.
4. **Ground stops before a flight to orbit: BUILT 2026-12-23** (section 4.5; Routes), by a later launch grid, without
   FreeStart or GroundPause places. Left: a small new fixture (rover stop, then a launch to a station; none exists).
   Lane: one run, docked 10 s, station met.
5. **Re-aimed windows carry timing entries** (Solver). One entry per window from the solver with the edge hold
   alone, equal to today to 1e-6 s on every re-aim fixture. This is also what W12 and overlapping copies (S7) need.
6. **Mixed shapes at a planet** (Solver). Dock then landing, landing then dock, station with one moon: edge hold +
   parking laps + docked laps. Routes hands over the docked stretch, Solver places it. Lane on T5.0d
   (interplanetary flight with a docked stop, not recorded); today's landing lanes unchanged.

Then R8 = places of commit 1 per leg + a second station approach (today one per unit) + C's reading and hold,
on fixture T5.0b; L5 = commits 3 and 4 with places read from any looped mission's docks. Order: 1, 2, then 3 and 5
in parallel; 4 after 3; 6 after 5. R8 can start after 3.

Not in this plan: rung 3 (R9), overlapping copies (S7), W12's day wait, re-solved legs in moon systems.

## 12. Who owns which file

- Solver thread: `Reaim/*` (`ArrivalHoldPlanner`, `DestinationArrivalSolver`, `ReaimWindowPlanner`, loiter trim,
  descent trigger, turns), `ApplyReaim` and its helpers in `MissionLoopUnitBuilder.cs`, the uniform and re-aim
  branch of `GhostPlaybackLogic.SpanClock.cs`, `MissionRelaunchSchedule.WindowScan.cs`, zero-drift parts of
  `MissionPeriodicity.cs`.
- Routes thread: `WaitPlan*.cs`, `StationLadder*.cs`, `MissionRelaunchSchedule.Ladder.cs`,
  `MissionLoopUnitBuilder.StaticCuts.cs`, `TimeByBothStations`, the scheduled branch of the span clock, `Logistics/*`.
- Shared, one PR at a time, the other thread reviews: `LaunchTimingEntry`, `WaitPlan.cs` once commit 5 uses it.

## 13. Risks

- Case 2's return leg is mirrored from the way out. If the recorded return has no whole-lap coast, the direct hop
  coast (hold) serves; if it has neither, 9 of 12 runs keep rung 4. The T5.0c fixture decides; check it first.
- The live approach is anchored to one station per unit; a docked wait of days must not drift off it. Commit 3
  measures the ghost against the live station over the whole stay.
- A near-resonant A-B-C pair can hold one run for weeks. The hover must show the date, or it reads as stuck.
- Case 5 step 4 assumes each window's flight takes the recorded time; the real re-solved arrival shifts it a
  little, and the hold is computed after that solve, as today.

## 14. Questions for the owner

1. **A ship reaches Duna, docks at a depot there, then lands at a base. The depot and the landing spot rarely line
   up together, so it waits up to about 6 days somewhere. Where?**
   a. Docked at the depot (recommended): under one lap at the edge of Duna's space, then docked. The depot's
      cargo arrives days earlier, and it is the same rule as A to B to C.
   b. At the edge of Duna's space, then dock and land without a stop. Cargo for the depot comes up to 6 days later.
   Total time is about the same (6.26 days in the example's second window either way: 0.05 at the edge plus 6.21 docked). O10 asked for a SHORT wait at the edge.
2. **A to B to C, when C will not line up with B for a long time.** Ruled on 2026-12-20 as "wait docked at B"; the
   numbers are new, so this confirms it. Usually under 2 days; for a rare pair of orbits, up to 38 days.
   a. Wait docked at B as long as it takes (recommended, as ruled): B's cargo is delivered at once.
   b. Stay at A until both line up within 2 days: the ship is not stuck at B, but B gets nothing meanwhile, and
      the worst wait is longer (66 days).

Not asked: R-2 is already with the owner and stays as built (docks soonest); W12's day wait is its own question.
