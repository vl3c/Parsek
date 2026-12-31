# Plan: one launch planner for looped missions and supply routes

Written 2026-12-23. Owner decision of the same day (card "Yes, one planner"): one planner decides
when a looped flight launches, how it waits and how its path is turned, for looped missions and
supply routes alike. The rules of every situation are in `docs/dev/route-and-loop-rules.md`, kept
with the simulator; this page is how the code gets there.

## 1. The decision (owner, 2026-12-23)

One planner, one design rule for loops and routes: **the player's own flight is the design**. "isn't
it really most accurate for what we want to achieve gameplay-wise to set an optimized version of
'as-flown' as the default for routes? if the player doesn't like how long it takes, they can fly a
different profile" (20:43Z), "yes, lets make it a clear design rule" (20:44Z).

- **Kept from the recording, in the same order:** launch, landing, docks, and every orbit, slingshot
  or air braking on the way.
- **Adjusted by Parsek:** each part is turned to fit, waits are added or trimmed, and the arcs
  between the parts are aimed so that everything is in place on arrival.
- **Never:** a part left out, or another route invented.

**Ideal** is his word for the direction of these adjustments (2026-12-23 20:59Z, instead of
"Optimized"): "Ideal is basically the direction certain abstract paths can be optimized, and we try to
adjust the as-flown paths in that direction, per mission segment" (21:00Z). So the planner takes each
segment of the flown mission, knows the ideal path or timing for that kind of segment, and moves the
flown one toward it as far as the rule of that segment allows. Ideal is never a second path to choose.
What it may change, in his words (21:02Z): "we should be trying to keep the mission profile largely the
same but adjust and add/remove parameters, correction burns, orbit loiter counts, wait times etc."

What a supply route has on top of a looped mission: between stations it may circle for up to 2% more
fuel, where a loop waits until the stations line up. The 2% belongs to such segments; a newly aimed
trip between planets is a separate rule, "which can use more or less fuel than what the flown
mission did; i consider them separate" (19:51Z). The player sees the time between deliveries when
creating a route: a slingshot route may have a window only every 6 years.

This replaces three rulings of the same evening: that new routes start on a separate cleaner path
(19:51Z), that a drop-down per route picks between the two (19:49Z), and that a route skips the orbit
round Duna on the way to Ike (20:36Z).

The rules of each situation, with their dates and what is still open, are in
`docs/dev/route-and-loop-rules.md` and only there. For the code this means:

- One method and one set of rules. What differs, the circling, is a setting of the trip, never "is a
  route" or "is a loop".
- No cleaner path of its own and no drop-down: "this way we don't need to add both optimized and
  as-flown in a dropdown, we just optimize the as-flown mission" (20:45Z).
- Fuel, cargo, holding a run and the announced launch belong to the route. A loop pays no fuel.
- Loops and routes that already run take the new timing from their next launch (21:04Z, section 6
  question 2): no old clock is kept for loops switched on before 1.0.6. A run already under way is finished as it was
  started. This said until 2026-12-28 that a route gets no new key either: its saved clock told old from new.
  That holds while a rule moves the launches. A rule of 1.0.7 that changes the path alone (a landing past Ike)
  leaves them where they are, so a route saves the same date as a loop, `loopRules107FromUT`.
- The simulator shows today's game and the planned path of a route. A change of a looped mission
  that the simulator does not show is described to the owner in words before it is built (19:25Z).

## 2. What is shared today and what is not

A route builds a `Mission` (`RouteBackingMission.BuildMission`) that goes through the same
`MissionLoopUnitBuilder.TryBuildMissionUnit`, the same `LoopUnit`, the same playback and the same
transfer solver as a loop. Since step 2a the choice of the launch is one table for both
(`MissionLoopUnitBuilder.LaunchMethods`, chosen from by `LaunchPlanner`), and what a loop and a route
do differently is a value of `LaunchSettings`. The settings still differ (step 2b), and the choice
ends in one of two results, a `RelaunchSchedule` round one planet or a `ReaimSchedule` between
planets. A unit carries only one of them.

## 3. Target

1. One description of the trip (`MissionTrip`), read from the recording for any mission.
2. One planner with one ordered table (built, step 2a: `LaunchPlanner.Choose` over
   `MissionLoopUnitBuilder.LaunchMethods`): each row is a method that times the launches and names the
   situations of the rules file it serves; the first that applies wins, and one that refuses leaves the
   plan as it was. What differs between a loop and a route is a named value of `LaunchSettings`, never
   "is a route" inside a method.
3. Two calculation methods inside it: round one planet (`Missions/`) and between planets (`Reaim/`).
4. One result per launch: launch time, waits, cuts, turn and extra fuel. `LaunchTimingEntry` is the
   one to extend. Its fields are the planner's only settings, those of the table "What the planner may
   change" in the rules file: launch time and turn, laps in each flown orbit, the aim of each transfer,
   a small correction burn, circling between stations, waits and stop times.

The replay, the unit builder's member work and the path mathematics are not rewritten.

### 3.1 How to add a row

1. The rule first: its situation in `docs/dev/route-and-loop-rules.md`, decided on the simulator.
2. Write the method on `MissionLoopUnitBuilder`, in a file of its own:
   `string Name(in LaunchPlanRequest, LaunchPlan)`. It fills in the plan and returns null, or returns
   why the flight is not its own, a word of `LaunchRefusals`. Its numbers go in its own log line; the
   word goes in the `Launch plan:` line.
3. Add it to `MissionLoopUnitBuilder.LaunchMethods` with its situations, before every row that would
   take the same flight and time it worse.
4. Something new to read goes into `LaunchPlanRequest` and into `BuildSignature`. A difference between
   loops and routes goes into `LaunchSettings`.
5. In `LaunchPlannerTests`: the order, and one refusal per word.

## 4. Steps

This is the one order of every loop and route step that is still open in 1.0.6. It replaces the order
in `plan-1-0-6-loops-and-routes-sequence.md` (tracks R, S and L) and `plan-routes-1-0-6.md`. Those two
(finished, in `docs/dev/done/plans/` since 2026-12-26)
and the plan of each feature stay as the detail of what was built; a number such as T5.7 or R9b below
is theirs.

| Step | Work | What the player sees | State |
|---|---|---|---|
| 0 | PR 3584, ground launches of routes leave when the station passes over the launch site | route launches from the ground | MERGED 2026-12-23 |
| 0b | A run from the ground on to a second station times that dock too (`StationLegOn`, `plan-route-catch-up-hop.md` section 9); the third dock of a run from a station is timed when more follow; a tilted station is not met on its other pass | such a ship docks at the real second station | BUILT 2026-12-24, no lane flown: no recording has the shape |
| 1a | `MissionTripReader` reads the trip; each loop-unit build writes it as a `Mission trip:` line and says whether it agrees with the route | nothing | MERGED 2026-12-23 (PR 3595) |
| P | The departure turn of flights that start in an orbit, a two-lane fix of the path solver | no jump when such a loop leaves its planet | MERGED 2026-12-23 (PR 3593) |
| 1b | The station fields of `Mission.Route*` are replaced by the trip | nothing | BUILT 2026-12-24 (PR 3613), eight route lanes green |
| 2a | The planner and its table (3.1), every launch as before; a `Launch plan:` line names the method and what the others refused | nothing | BUILT 2026-12-24, no lane flown yet |
| 2b | Loops get the line-up of two stations | loops leave the real station; the turned ground launch for loops too | BUILT 2026-12-24 (PR 3684), six lanes green (todo LOOPS-FOLLOW-STATIONS); a loop already running at the update finishes its run first. Chosen, the owner may change them: an interval nobody set asks for no ships side by side, so the stations time it (`UntouchedIntervalAsksForCopies = false`); stations that can take more than 20 Kerbin years to line up get the closest launch of the next 20 (`StationLadder.LoopLongestWaitSeconds`, the owner's ruling of 12-24 11:15); a turned flight may stand up to 15 km from a station on a stretched orbit at the dock (LSD-2, as LSD-19 for routes). A loop with Station A's own row left in is timed like the others. A station the player moved or lost is read as recorded and the loop goes on at the same launches (owner ruling 2026-12-24, `StationsAsFlown`, `LaunchSettings.ReadsStationsAsFlown`); a route holds. Since 2026-12-25 a loop's path is turned with the station it leaves (`TurnedStationsLaunch`): a launch once per beat of the two instead of about every 40 to 60 hours, no lane flown |
| 2c | Flights between a planet and its own moon are turned to where the moon is (`MoonTurn`, row `turned-to-moon`), loops and routes, without stations; then the tilted moons with one burn on the way | such loops and routes launch when the launch site and the moon line up | BUILT 2026-12-24: untilted moons (PR 3631), then tilted and oval ones (PR 3646); from the ground to a station round the moon, with a wait in the low orbit (row `moon-station`, `plan-route-catch-up-hop.md` section 11, PR 3677); stations round the planet at the start or the end, the way home, and a coast up to 5% longer or shorter where no low orbit was flown (`MoonWay`), PR 3711, lanes FFL-63, FFL-64 and LP-13 green |
| 2d | A flight from the ground by a low, round, level orbit to a high, stretched or tilted station leaves that orbit at any point of a lap (`LowOrbitLaunch`, row `longer-low-orbit`), loops and routes. It shares the wait, the turned path and the rule for the other ships with the moon stations of 2c (`LowOrbitMeeting`, `LowOrbitWait`, `LoopPathTurn.Between`, `LoopPathLaunch`, `LowOrbitCompanions`) and the way down with changed laps (`LandingAfterLaps`) | a launch every 1.7 to 2.4 hours instead of every 6 to 33 | BUILT 2026-12-24, lane FFL-40 (made-up flight) green 2026-12-25 (todo LONGER-LOW-ORBIT). Not timed: a flight on to further stations, a tilted low orbit |
| 2e | A flight from one station by the ground to another round the same body (row `ground-between-stations`) leaves when the first one passes over the recorded ground (`StationOverhead.TryReadExactPass`) and waits for the second in its low orbit after the climb (`LowOrbitLaunch` with a start station), or on the ground (`GroundWaitLaunch`), loops and routes | such a flight leaves the real A, lands on its place and docks with the real B; it jumped 170 to 990 km | BUILT 2026-12-24, lane FFL-41 (made-up flight, a loop) green 2026-12-25 (todo STATION-GROUND-STATION). Down to a base or the ground and back to the same station since 2026-12-25 (`SameStationLaunch`: one pass repeats the whole flight), lane FFL-43 owed. Not timed: a third station. Down to the ground with no station after it since 2026-12-25 (row `station-to-ground`, `MissionLoopUnitBuilder.StationToGround.cs`, the same passes; it stands after `turned-ground-launch`, which keeps the loops that leave no docked time out), lane owed (todo MUN-STATION-TO-GROUND-BASE-FEW-LAUNCHES) |
| 2f | A long wait of a flight round one planet (row `long-wait`, first in the table): the parts before and after it are each timed for themselves, loops and routes | a flight with 200 days at a base or in orbit launches every 6 hours to 4 days, not every 200 days | BUILT 2026-12-29, lanes FFL-157 and FFL-158 green (todo LOOP-WAIT-BETWEEN-TWO-FLIGHTS-PLAYED, with the shapes still long) |
| 2g | A flight that docks with stations and lands between two of those docks (row `ground-on-the-way`, after `long-wait`): turned with its stations up to its last orbit, a wait there for the ground, a wait on the ground for the station it goes up to, loops and routes | such a flight meets every station and lands on its place; it missed them by up to 2,370 km | BUILT 2026-12-31, lane FFL-174 green (todo LOOP-STATIONS-GROUND-STATION) |
| 2h | A flight from the ground over two or more stations is turned at each of them (row `ground-on-the-way`), or keeps the turn of its launch (`turned-ground-launch`), whichever launches more often; the wait before a landing looks on for a pass from which a coast leads onto the way down, loops and routes | such a flight leaves up to several times as often (back at its first station: every 2 days, not every 9), and does not step before its landing | BUILT 2026-12-31, lanes FFL-44, FFL-171 and FFL-175 green (todo ROUTE-BACK-AT-ITS-FIRST-STATION-LEAVES-RARELY) |
| 2i | A flight near one planet with more in place than one turn at one time can do (row `each-stop`, after `tour`): it is split at its stops, each part is turned and timed by itself, backwards from the last one, and the ship waits at each stop, or in the low orbit on its way home, for the next part (`TourWayThere.SplitAtHome`), loops and routes | two or three stations round one moon, or a station, that moon's ground and another station: every dock and landing in place, every 2 to 14 days for most; it missed them by up to 520 km | BUILT 2026-12-31, lanes FFL-188 and FFL-189 green, FFL-192 (the low orbit on the way home) owed (todo TWO-STATIONS-OF-ONE-MOON) |
| 3 | True transfer windows for routes (`trueWindowsFromUT`), for every route from its next launch, and routes that start on a moon; loops switched on before 1.0.6 take the new timing too | routes stop drifting off the window | BUILT 2026-12-24, ten lanes green; a route or loop from a moon that ends at a station, on the ground or at moons of the target BUILT the same day, its own lanes green; starts on the ground of Minmus without an orbit there, and on moons with a stretched orbit, BUILT the same day; from a moon of a moon (Outer Planets Tal) the ship is aimed past both moons, BUILT the same day, lanes FFL-14 and FFL-15 owed |
| 3b | Each window between planets flies its own path: the cheapest within 20% of the recorded flight time (rule G7) | launch days and flight times of loops and routes between planets; fast trips on an open path loop clean | BUILT 2026-12-24, about 35 lanes re-timed; not yet for starts on moons, burns or stops round the Sun, and landings timed from an orbit round the target |
| 4 | One result per launch between planets too (section 7) | time between deliveries when a route is created | PR 1 to 5 and the time between deliveries of PR 6 BUILT 2026-12-24 |
| 5 | The design rule in full (4.3) | no standing at the edge of a planet's space, except as the last resort; shorter waits | open; whole turns of a wait round the Sun before a big burn are left out (2026-12-24); a start straight from the ground of a planet leaves at the hour that turns it, with no wait (step 5.1, 2026-12-24); a landing on Moho or on a costly window turns its way in, other planet landings arrive later instead of waiting, with the other ships of the mission there, a dock with a base on the ground counts as such a landing, and a flight to one moon of the target arrives when that moon has come round, aimed at it once more on its last coast (part C, 2026-12-24), at both of them for a moon of a moon (Tal, the same day; lane FFL-6 green), one to several moons when all of them can be flown to (`Missions/MoonsArrivalAim.cs`, 2026-12-24), a station round one moon in place too, and stations round several (a supply route skips a launch that would miss one; 2026-12-25, lane FFL-45 green; where they are not in place together the ship waits docked at each until the next is, 2026-12-30, todo SEVERAL-MOON-STATIONS-DOCKED-WAIT); a real station there is met up to one lap later and the real start station is left (4.3 item 2, 2026-12-24, no lane flown); and the few launches that cannot arrive as late as the moon needs still wait there |
| 6 | New arcs round the Sun between kept parts, for slingshot missions | slingshot missions loop and can be routes | the pieces, the search, the launches and the drawing of one are built (`Reaim/Tour*.cs`, `Missions/MissionTour.cs`, `plan-slingshot-missions.md`) and loops fly them, as the row `tour` of the table of launch methods; a stay on the way is as long as the way on needs, and a round orbit is left at any point of a lap; a pass that hardly turned the path is left out; where the ship stays at every planet each trip takes about its flown time; a flight past a moon of its first planet leaves when that moon is in place; a station it leaves or docks with is in place at every launch, ships that split up round the Sun each meet their own planet and moon, so routes have it too; a moon passed before a dock round its planet is in place with the station (2026-12-25, lane FFL-94 green); a station round the Sun is timed like a planet (2026-12-25, lane FFL-95 green); next are several moons on the way that are all met exactly, and a station with a landing or another station at one planet |
| 7 | Copies that overlap, moon tours (4.4) | far planets are served at every window | loops and routes between planets BUILT 2026-12-24 (`plan-ships-at-every-window.md`), lanes FFL-28, FFL-29, FFL-30 (loops), FFL-50, FFL-51 and FFL-52 (routes) green; moon tours BUILT 2026-12-24, round one planet (`Missions/MoonTour.cs`) and after a flight from another one (`Missions/MoonsArrivalAim.cs`), with stations and bases too (`MoonTour.Stations.cs`: routes meet the real ones, loops their stations as flown) |
| 8 | Proving flights and documents (4.5) | - | runs beside the steps |

Every step that changes a time follows the owner's order: simulator, design docs, game. The bugs of
4.2 touch little else and may go between the steps, the exact landing first.

### 4.1 Order and reasons

- Step 1b comes before 2, so that the planner reads one description of the trip. Kept on `Mission`:
  `RouteLaunchesFromGround`, which `StationLadder.GroundLaunchesTurn` reads.
- Step 4 comes before planet trips from a real station: such a trip needs the station timing and the
  transfer window in one launch, and today a unit carries only one of the two results.
- Aimed arrivals (step 5) need step 4 too: today the arrival is fixed on the loop clock.
- Overlapping copies (step 7) read the launches of step 4.
- Step 3 ends the old clock of loops switched on before 1.0.6 (section 6, answer 2). What guards it
  changes in the same PR: `EngageDepartureTurnClock` in `MissionLoopUnitBuilder.cs`, the descent trigger,
  `ReaimKeptFirstLegLaneSpecTests`, and the lanes AT-1, TP-4, TP-9, V25M and LH-1 (`olderClock`). Done: missions design 7.5a.
- To check in steps 3 and 7, read in the code and never seen in a flight: with two copies in the air, the
  marker of an early second copy takes the turn of the launch that is flying.

### 4.2 Open bugs of this area

Each is a todo entry of that name in `docs/dev/todo-and-known-bugs.md`, which holds the detail.

| Todo | In short |
|---|---|
| ~~`LOOP-EXTRA-LAPS-MOVE-A-LATER-LANDING`~~ | BUILT 2026-12-24, not flown: after changed laps the ship waits in its last orbit until its place is under it, on a pass in the recorded direction (`LandingAfterLaps.cs`); a depot left in orbit flies on, a dock in orbit after the landing refuses changed laps; a running route's cursor comes down to the new launch list; a dropped stage that would come down beside its place is not drawn; its map line (`LOOP-LANDING-WAIT-MAP-LINE-JUMPS`) fixed the same day |
| ~~`ROUTE-GROUND-PAUSE-PER-DOCK`~~ | BUILT 2026-12-24: a ground stop with several docks waits 10 s once; no fixture has the shape, its recording lane is described in the todo |
| ~~`ROUTE-GROUND-SECOND-STATION-NOT-TIMED`~~, ~~`ROUTE-GROUND-LAUNCH-ON-THE-OTHER-PASS`~~ | fixed 2026-12-24 (step 0b); the recording lane is described in the todo |
| ~~`ROUTE-LATER-STATIONS-NOT-TIMED`~~ | BUILT 2026-12-24, not flown: every station of a run round one body is timed, in routes and loops, ways back included |
| `ROUTE-NEXT-STATION-ROUND-ANOTHER-BODY` | the next station of a run is timed round one body alone; one round another body is flown to as recorded (step 5.2) |
| `ROUTE-STATION-FLOWN-IN-THE-RECORDING-READS-MOVED` | a station the flight itself pushed is compared with the orbit on which the recordings leave it, so it needs no ceiling (rules file, 2026-12-24) |
| ~~`ROUTE-COUNTDOWN-IGNORES-EARLY-LAUNCH`~~ | the ladder half fixed 2026-12-24 with step 4 |
| ~~`LOOP-TIMED-FROM-REPLACED-ATTEMPT`~~ | fixed 2026-12-24: after a Re-Fly the loop, the tab and the Log read the attempt that counts; lane LX-3 green |
| ~~`STATION-APPROACH-RUNTIME-DROPPED-BY-REBUILD`~~ | done: a rebuild just before a looped dock keeps the approach |
| ~~`ROUTE-SPLIT-STAY-WINDOW-NEVER-CLOSED`~~ | fixed 2026-12-24: the undock closes the dock's window on the earlier recording; lane RDK-7 green |
| ~~`ROUTE-BACKGROUND-UNDOCK-NOT-READ`~~ | fixed 2026-12-24: the undock of a ship nobody flies closes its dock like the flown ship's |
| ~~`ROUTE-REDOCK-STATION-LEG-DRAWN`~~, ~~`ROUTE-TRIM-REDOCK-STATION-LINE-CUT`~~ | a ship that docks twice at a station on its way; fixed 2026-12-24; no fixture has the shape, its recording lane is described in the todo |
| `REAIM-LATER-PIECE-TURN`, `REAIM-LANDING-ARRIVAL-TURN` | the arrival shapes that still jump at the target's edge: ~~past a moon~~ (built 2026-12-27), at a station, on a moon, ~~several ships that all stay in orbit~~ (built 2026-12-29) |
| `LOOP-MOON-TOUR-DRIFTS` | a moon may be a whole sphere off at a launch; done 2026-12-24 for tours round one planet, with stations too, and after a flight from another planet; the rest with steps 2, 5 and 7 |
| ~~`LOOP-LEAVING-A-STATION-ENDS-IN-A-STEP`~~ | BUILT 2026-12-24: the ship goes over from the live station to its own path in 20 s or more |
| ~~`ROUTE-RETURN-TO-START-STATION-OLD-PHASE`~~ | BUILT 2026-12-24: back at Station A the ship reads its phase at that dock |
| ~~`LOOP-MAP-MARKER-OFF-BESIDE-A-STATION`~~ | BUILT 2026-12-24: the marker beside a station of the same flight turns with the loop |
| ~~`MAP-MARKER-OFF-THE-AIMED-COAST`~~ | BUILT 2026-12-24: the marker is on the orbit of the launch in the air, copies included; `MarkerMatrixTests` holds it to the ship on every row |
| ~~`MARKER-BESIDE-A-STATION-THAT-MOVED`~~ | BUILT 2026-12-24: line, icon and marker stand beside the live station with the ship |
| ~~`FAR-WATCH-READS-ANOTHER-PLACE-IN-A-WAIT`~~ | BUILT 2026-12-24: in a wait the far watch reads the drawn place |
| ~~`LOOP-DOCK-WITH-OWN-STATION-NOT-LINED-UP`~~ | BUILT 2026-12-24: a loop's dock with a station of its own flight is made at the live one; lane LSD-13 re-pinned, not flown |
| ~~`ROUTE-SHIPS-SENT-TO-A-STATION-THAT-WILL-BE-FULL`~~ | BUILT 2026-12-24: a route ship leaves only for room that ships on the way will not fill; a ship that stays home is not drawn; counted by run, ready for copies of one route between planets; H60 green |
| ~~`ROUTE-DENSER-LAUNCH-LIST-OWES-OLD-LAUNCHES`~~ | BUILT 2026-12-24: a launch list that gets more launches owes none of those that never flew; not flown |
| ~~`MOON-STATION-DOCK-OFF-WITH-AN-OLD-RECORDING`~~ | BUILT 2026-12-25: flights recorded the wrong way round come in to the real station, round a moon and at another planet too |
| ~~`LOOP-SHIP-BLINKS-BESIDE-A-STATION`~~ | BUILT 2026-12-24: the frame or two on its own path 3 s after an undock is drawn beside the station |
| ~~`ROUTE-STOPS-FAR-APART-SKIP-WINDOWS`~~ | BUILT 2026-12-24: a route keeps a list of its runs under way, so stops far apart leave no window out; step 7 |
| ~~`FAR-WATCH-LOOPED-DEBRIS-HELD-AT-END`~~ | done: the watch reads a dropped stage's place from its ship's loop clock; lane FW-39 green |
| ~~`ROUTE-ENDS-BEFORE-ITS-DOCK`~~ | done 2026-12-24: a station may be behind only by the recorded final approach, so the ship is at its port when the run ends |
| ~~`ROUTE-LOW-STATION-READS-AS-GROUND`~~, ~~`REAIM-LOW-BURN-DRAWN-OVER-THE-GROUND`~~ | done 2026-12-24: a low pass or orbit over a body without air is an orbit unless the mission comes down there |
| ~~`LOOP-CUT-TRANSFER-NEVER-AIMED`~~ | done 2026-12-24: a transfer in several rows, cut at a planet's edge or at burns round the Sun, is read whole and each row draws its part |
| ~~`LOOP-LAUNCH-FROM-A-SLOW-PLANET`~~ | done 2026-12-24: from Moho's ground the launch hour is the turn; lane FFL-27 green |
| `LOOP-FROM-AN-OVAL-PLANET-TIME-DOES-NOT-FIT` | home from Outer Planets' Plock |
| ~~`RENDERCOMPOSE-DESCENT-ON-EVEN-STEPS`~~ | done: the render check reads a moon launch's own window; harness only |

### 4.3 What step 5 holds

Rules: `docs/dev/route-and-loop-rules.md`. The detail is in the plan named.

1. Waits between planets in the ruled order: turn, laps in a flown orbit, aim the arrival, the edge
   last. This takes in commits 5 and 6 of `plan-one-wait-schedule.md` (rows R7 and S6). S6 is only the
   mapping from a mission to `WaitPlanInput`; `WaitPlan.cs` and `WaitPlanSolver.cs` are reused, there
   is no second search. Commit 6 needs a recorded planet trip with a docked stop (T5.0d; since
   2026-12-24 `duna-two-stations-recorded`, which has two, and `duna-station-ike-recorded`, which goes on
   to Ike and as a loop misses it by 1.2 to 6.1 spheres).
   A direct landing that cannot be aimed for its ground (Moho, costly windows) does not wait at the edge:
   the recorded way in is turned until it ends at its landing place, "basically identical to how it was
   recorded, but rotated to align" (owner, 2026-12-23 21:15Z). `OrbitArrivalTurn.SolveShell` already aims
   at a turned entry point; the turn then comes from the ground instead of the arriving path, and the hold
   is 0. A corner at the edge is left and costs no extra fuel: "there's really no line which continues, so
   its easy to hide" (21:20Z). Every window keeps its cheapest path, or since 2026-12-25 the cheapest
   one inside rule G7's limits that comes in on the side its ground asks for. When the ship comes from the opposite
   side (the code refuses such a window today: `not-inbound`, `inside-entry-radius`), its path round the
   Sun ends where it meets the edge and the icon moves to the point where the turned way in begins: "we
   just teleport / change the position of the icon to the acceptable place at SOI entry" (21:22Z, after
   21:21Z "don't accept ones which go through the planet"). Reading, not his words: only above about 90
   degrees of corner, below that the path is aimed at that point.
2. Planet trips from the real start station and to a real station (`plan-route-catch-up-hop.md`
   section 8, H1 to H5, row R9b). Built 2026-12-24 for the first dock at the other planet and the start
   station, a station round a moon of the launch planet too, and a flight from the ground up to a station, which
   waits docked there for the window; no lane flown. A docked stay at the other planet waits
   for the one moon the flight goes on to (lane FFL-39). A landing after a dock at a tilted
   station waits docked for the ground (built 2026-12-26, lanes FFL-124 and FFL-125 green). Left: circling. For H2: leave the real A at most one A lap before the window; the
   rest of a lap is no longer spent at the edge.
3. A planet and its own moon: the whole path turned (same plan, section 10, its six conditions). To a station round the
   moon the rest is waited out in the low orbit, or flown on a longer or shorter coast (section 11, built 2026-12-24 both ways, stations round the
   planet included, for loops and routes). Open: a station between two visits to the moon.
   Tilted moons (Minmus, Pol, Gilly, Bop) have their own rule: one burn on the way corrects the tilt,
   not in the low orbit (owner, 2026-12-23 21:52Z, "mid-flight correction burn?"). In the simulator's
   model it costs at most 41 m/s for Minmus, 130 Pol, 160 Gilly, 560 Bop from a low orbit round the planet.
   A landing on the moon comes down up to 168 km beside its place after laps changed round the planet
   (`kerbin-mun-landing` in `ForgedMatrixTests`): `LandingAfterLaps` moves landings on the planet only.
4. Shorter waits, one lap for every kind: ~~whole turns round the Sun left out~~ built 2026-12-24, for a wait
   before a big burn (`plan-reaim-two-arc-trips.md` step 5, lanes LH-3 and LP-6) and for a trip of more than a
   turn with no burn (step 6 there, lane LP-15); waits round one planet are open.
5. ~~Landings, stations and moons at the other planet for flights that leave a moon.~~ Built 2026-12-24
   (`plan-reaim-moon-launch.md` section 15); a recorded flight of that shape and its lanes are owed.
6. Docked stays in orbit cut to the station's lap in every shape, not only the round trip, A to B
   to C (both cut below a lap where a turned path is sooner, loops and routes, built 2026-12-27) and the stay before a flight to another planet (T3.3), and a lane for a ground stop before a flight to orbit (its fixture is not recorded).
7. ~~The rest of a launch that fits its station within seconds, loops and routes: up to about 10 s late, so the
   run says docked while the ship is still on its last 200 m, or up to 16 km off a stretched orbit.~~ Built 2026-12-24:
   the coast before the dock is aimed at the station for each launch (`Missions/StationApproachCoast.cs`), and a
   station counts as moved against the orbit the flight left it on (`Missions/StationLeftOrbit.cs`). Left: a
   later dock of a launch with laps added on the way.
8. The day snap of the pad for flights that start in orbit (T4.1e).
9. A moon of one planet to a moon of another (Mun to Ike): leave when the first moon is back in place,
   on a path aimed so that the second one is in place on arrival. Items 3 and 5 together.
10. ~~Two ships of one mission that part and meet again (a lander and its mother ship): they stay together
    as recorded, so laps are added or trimmed for both at once.~~ Built 2026-12-24
    (`Missions/LapsBesideOtherShips.cs`, todo LOOP-CUTS-A-LANDING-BESIDE-ITS-MOTHER-SHIP); lane FFL-23
    is green. A new place that changes laps or lets the clock wait asks
    `MissionLoopUnitBuilder.ShipsBeside`; trips between two stations do too (todo
    TWO-STATION-LAPS-BESIDE-A-LANDER).

11. A direct landing on a moon of another planet: the Mun, Ike and Jool's five moons always show their
    planet the same side, so once the moon is in place its landing place is too. Gilly and Minmus turn on
    their own, so there each launch takes a turn of the recorded way in that has both the moon and the
    landing place in place. The second half is a reading of the Moho rule, not the owner's words. Built
    2026-12-24 for all of them.
12. A landing from a level orbit: within one lap, on the first pass over the landing place (owner,
    2026-12-23 23:15Z), instead of laps for up to 56 days at Moho. Tilted orbits: see the rules file. Built 2026-12-27 for a
    looped flight that begins in the orbit (`Missions/MissionLoopUnitBuilder.FirstPassLanding.cs`), and 2026-12-28 for
    a landing on another planet, loops and routes, also past a moon of it (`Missions/LevelOrbitLaps.cs`). Open: the
    waits before a landing between two stations of one body, rows of owner `S5Landing`.
13. A flight that circled round the other planet before it went on to its moon waits there for the moon
    (owner, 2026-12-24 10:57 and 2026-12-23 20:36). Built 2026-12-24 for the moon alone
    (`Missions/OrbitWaitArrivalAim.cs`, lane LP-16). The same docked at a station of
    the planet: built 2026-12-24 (lane FFL-39), for a second station there 2026-12-25 (lane FFL-42), and for a station round that moon the same day (lane LP-17). A dock back at the first station fits too (lane FFL-96). Open: for a ground that turns by itself, and for a station round the moon where the orbit on the way has no station; a tilted orbit keeps arriving later.

Items 9 and 10 were decided on 2026-12-23 (21:33Z "sounds good", 21:49Z "35-38 look good"), with the two
cases added to step 6 below: examples 35 to 38 of the simulator, for loops and routes alike.

Stops in orbit of a looped mission are a wait like any other: about one lap (item 4; owner, 2026-12-23
19:16Z). An earlier line here, "stay as recorded apart from item 4 (row L5)", told what was built then.
Built 2026-12-27 for loops from station to station round one body.

### 4.4 What steps 6 and 7 hold

- Step 6 (design: `plan-slingshot-missions.md`): slingshot missions (`FLYBY-SEAM-CENSUS-MISSES-JUMPS`), and steps 6 to 8 of
  `plan-reaim-two-arc-trips.md`: transfers of more than 1.5 turns, fast open paths round the Sun,
  flights that start round the Sun (past more than one planet: built 2026-12-24, `TourPlan.FreeStart`). The last three each need a recording lane first, authored
  2026-12-24 and all three recorded: TOF-1 (Duna in 1.6 turns, `duna-slow-trip-recorded`: built
  the same day, its whole turn is left out and the rest is aimed, 4.3 item 4), TOF-2 (Jool on an open Sun path in 0.39 of the usual time, `jool-fast-trip-recorded`:
  built 2026-12-24, it is flown as a tour of one arc (`TourPlan.FliesAnOpenArc`), leaves at every window and meets both planets
  within 6 m, with corners up to 6 degrees and up to 950 m/s; the re-aim drew closed orbits only, so three launches of five
  stepped 96 to 255 spheres at Kerbin's edge; the re-aim keeps an open path too since rule G7, 2026-12-24) and SUN-1 (from a Sun orbit to Dres,
  `sun-orbit-dres-recorded`). The last loop already replays with no break: it leaves once per Dres year
  (5.2 Kerbin years), when Dres is back in its place, and flies the recorded path as it is. The
  re-aim would only let it leave more often.
  A loop that passes the Mun first leaves up to 3.3 days earlier or later, when the Mun is in place (built 2026-12-24).
  A station or ship in an orbit round the Sun, at either end of the trip, is timed like a planet, with a
  new path for every window (example 36, built 2026-12-25). A slingshot past a moon, such as Tylo on arrival at Jool, needs
  that moon in place too, like a slingshot past a planet (example 38). A loop whose planets or moons
  rarely line up waits at most 20 years for a clean launch, 30 for a pair with a window less often than every 20 years, else it flies the best one of
  those years (owner, 2026-12-23 23:20Z and 23:21Z, replaces the 10 years of 22:23Z). Clean: corners of at
  most 10 degrees and speeds that differ by at most 1,000 m/s in all (23:15Z). The years count for every
  trip; corner and speeds only for flights that pass another planet or moon on the way. A direct landing
  flies every window, whatever its corner (item 1 of 4.3).
- Step 7: a mission longer than its window launches at every window (row S7: Dres was every 2nd,
  Jool every 3rd, Eeloo every 5th). Built for loops and for supply routes in every scene (`plan-ships-at-every-window.md`).
  Next: moon tours
  (row S9), with new paths aimed between the moons
  (question 3, answered yes).

### 4.5 Proving flights and documents

Fixtures to record: a depot and two stations (T5.0a), a planet trip with a docked stop (T5.0d), a
miner launched from the pad (T5.0e, for T5.11).

Lanes, each after the step it proves:

- T5.7a to T5.7d: a Duna route with a real delivery, a Minmus depot, a Duna or Ike station, a career
  twin. After steps 3 and 4 (T5.7a has IR-16 on today's windows, authored 2026-12-24). T5.8: a linked pair that takes turns
  (IR-16 too, two routes from Kerbin; a pair there and back needs a recording).
- T5.9: route lanes on the modded installs. T5.10: Rewind and Re-Fly through a running orbital route
  (LSD-20 and LSD-21, both green 2026-12-24). LSD-22, green the same day: the third and fourth
  delivery of one orbital route, its station moved, under one long warp.
- T5.14: GUI-26 and V18M. T5.15: a live claw route, `ROUTE-ORIGIN-PROOF-PRODUCER-UNREACHABLE`,
  `ROUTE-DELIVERY-IGNORES-DESCENT-TRIGGER`.
- Row S2: a controlled child, the re-fly half of a later piece, Moho, the parking path. Row S11: what
  is proven only in a model. LSD-1, LSD-2 and LSD-13 have new numbers since loops turn their ground launch, not flown yet.
- T2.0c: read one old reject reason in LSD-5's archived log (low).
- Read again before T5.7 and T5.10: `INTEGRATION-COVERAGE-LOGISTICS-REWIND-LEDGER`,
  `HARNESS-LEDGER-ORACLE-ROUTES-AND-REWIND`, `FIXTURE-CAREER-ROUTE-WITH-REWIND-POINTS`,
  `FIXTURE-DEPOT-ROUTE-RECORDED-LANE-PENDING`, `FIXTURE-DUNA-PARK-RECORDED-LANE-PENDING`,
  `FIXTURE-MOON-AND-INTERBODY-ROUTE-DISPATCH`, `TEST-GAP-AUDIT-2026-10-31-RESIDUE`.

Documents and close-out (T7.1 to T7.3, row R13): the two design docs, the user guide, the design PDFs
(todo `ROUTES-FINISH-1-0-6` D4), its other small items of section D, the owner's own career play (A6).

### 4.6 Who works on it

One thread, "Build one planner for loops and routes", builds every step above and keeps this page, the
handoff `docs\handoff\done\one-launch-planner\` on the owner's PC and the index. The thread "Route and loop
simulator" decides rules with the owner and keeps the simulator and the rules file. One leased KSP
copy at a time.

## 5. The trip (step 1)

`MissionTripReader.Read` takes the tree and the windows in which each recording is drawn, and
gives where the drawn part starts, each station stop in order, and a problem when part of it could
not be read. Nothing is saved.

- Every recording is given its contents: the mission's own ships, stations, or both while docked.
  The tree's root is the mission's own. A dock joins the contents of both sides.
- An undock divides them by the parts in the recorded snapshots: the ship's parts are those its
  recordings had while it flew alone, the rest of the stack is the station's. The half with most of
  the station's parts is the station; another craft that leaves it is another vessel.
- Without the snapshots it divides them by vessel identity (pid and launch guid). When no half has
  the station's identity, the half that flew as the mission's ship before the dock is the ship; the
  other is the station under a new identity, and stays the same station from then on.
- A Re-Fly's recording names its branch point without being in the branch point's list, and counts
  as the half it replaces.
- Docks in a row with one station are one stop. A dock counts only when the ship that flew into it
  is drawn at that time.
- The first stop in space that is not the start station is the destination, the next one at a third
  station is the next station, and a later dock at the start station is the return dock. These are
  the route's own rules.

State: built. The stations of a trip time the launches of supply routes and, since step 2b, of loops
that go from one orbiting station to another (`LaunchSettings.UsesTripStations`).
`TripTiming.KnowsItsStations` says which mission brings a trip of its own beside the one read.

- The build reads the trip once, near its top, and hands it to everything that needs a station: the
  destination lock, the start station's reading, the return dock, the next station, the departure
  turn and the log line.
- A route also hands over the trip it knows from its cargo (`Mission.KnownTrip`, built by
  `RouteBackingMission.KnownTripFor`). It is used when no trip was read, when the read one has a
  problem, and when the read one leaves its start station or first docks at its destination at another
  time than the route knows, or does not have the dock at the station the route flies on to
  (`MissionTrip.OtherVisitThan`; the log line says `route=used: ...`). So a
  route stays timed to the station it delivers to. Any other difference (a return dock, a later
  station) leaves the read trip in charge, and the log line says `route=differs: ...`. Both at Info.
- The route's trip does give one thing to the read one: the pid and guid of a station at the same
  undock or dock (`MissionTrip.WithIdentitiesOf`). The reader names a station as it was first met; when
  an undock gave it a new identity only the route's still finds the live vessel.
- On all 21 committed flights a route can be made from, and for every trim of them, the read trip
  gives the same loop unit and station readings as the known one, with the snapshots and without.
- The build signature holds the known trip and the version of the identity link rows. It does not hold
  whether a snapshot is loaded.

A trip with a `Problem` does not decide a launch. The problems are an undock whose halves cannot be told apart (two stations in one stack, or a second
craft leaving with no snapshots), an undock with no recorded dock in a flight not known to begin on
the ground, a start in a stack with several stations, a dock that names no vessel, a dock with the
mission's own debris, a vessel recorded twice at once that held different things (a flight and the
Re-Fly that replaced it), and recordings that name each other as parents.

Known limits:

- A station is known by its docks. A flight that starts docked to a station and has no recorded
  dock with it does not start at the station: the undock is an undock of an own ship when the flight
  began on the ground, and a problem otherwise.
- A stop without a Dock branch point (an old recording, or a claw) is no stop.
- The trip stops at every station the ship docks with, a route's only where cargo moved. A route
  flight that first visits a third station without cargo keeps the route's own stations, so that first
  visit is not timed.
- A dock between two ships the mission itself launched is no stop, also when the player thinks of
  one of them as a station.

## 6. Answers and open questions

The four questions asked by card on 2026-12-23 are all answered (21:04 to 21:05Z):

1. 21:04Z, "Yes, the same rules everywhere": loops and routes follow the same rules in every
   situation, apart from circling, the 10 s stops and one ship at a time (since 2026-12-24 several between planets). So loops get the turned
   ground launch and the turned Mun path, routes get true windows and the cut of long waits.
2. 21:04Z, "At once, from the next launch": loops and routes that already run take the new
   timing too, from their next launch. This replaces the ruling of 2026-12-23 12:09Z that a loop to
   another planet switched on before 1.0.6 keeps its old clock.
3. 21:05Z, "Yes, like between planets": a new path may be aimed between two moons. This
   replaces the ruling of 2026-11-07 against it.
4. 21:05Z, "Yes, keep the flown path": a wasteful flight up to a station is replayed as it was
   flown, which is what is built. No cleaner path is drawn; laps, waits and small burns may change.

5. 2026-12-24 10:57 to 11:17Z: the edge cases of `docs/dev/research/route-and-loop-edge-cases-2026-12-23.md` part B2
   are answered; the answers are in `docs/dev/supply-routes-index.md` 5.2 to 5.4. The largest changes to this plan: answer 1 holds
   for ground, moons and planets, while at a station a loop goes on with a ghost when the real one was moved or is gone (a route
   holds); a loop flies on after its dock; aiming may cost 100 m/s; no waiting at the edge when leaving.

A station pushed by the recorded flight itself (4.2) needs no ceiling: it is compared with the orbit on which the recordings leave
it (rules file, "When a station counts as moved").

Asked when their step starts: what the 2% is measured on, how far a ground launch may shift sideways for a tilted station (16 km
today).

**Aimed arrivals, checked** with a Lambert solve on the real orbits, 6 windows per planet: half a turn
of the target costs 0.1 m/s at Duna, under 0.3 at Jool and Eeloo, 1 to 3 at Eve, under 0.1 at Dres; a
launch 3 h off as well stays under 3. One window each at Eve (27), Jool (39) and Dres (3,800) is far
worse, so the cost is checked per window. Moho fails; moons are not checked.

Every decision of the owner on loops and routes, with what replaced it, is in
`docs/dev/supply-routes-index.md` section 5.

## 7. The launches of a unit (step 4)

A unit carries a launch list (`MissionRelaunchSchedule`), transfer windows (`ReaimWindowSchedule`,
with a `MoonLaunchTiming` when it starts at a moon) or an even step. A reader outside the builder asks
`LoopUnit.Launches` (`Missions/LaunchTimings.cs`) and never which of them it is:

| Question | Member |
|---|---|
| which launch is up at this time | `TryGetActive` |
| when does launch n leave | `LaunchUT` |
| when is the next launch, or when is the search for one resumed | `NextLaunchUT`, `TryGetRecheckUT` |
| what does the launch that is up wait and cut | `TryGetActiveTiming` |
| when has launch n played to its end | `EndUT` |
| how much later than recorded does it play this moment, so how far has the planet turned | `PlanetTurnSeconds` |
| by how much does it miss its station, and which one does it start from | `TryGetActiveStationLeftover`, `TryGetStartStation` |
| when does launch n reach a recorded moment, a dock say | `TryGetEventUT` (a station ladder; elsewhere a search on the clock) |
| what does a route's run cost on top | `NextExtraSeconds`, `TryGetCircling` |
| how far apart are the launches | `TryGetGaps` (usual and longest; the launches a list resolved when it was made) |
| can its launches leave out this docked time | `RefuseStayCuts` |
| the ladder whose numbers a route saves | `StationLadder` (null on every other kind) |
| what holds for all of them | `IsListed`, `EvenlySpaced`, `PathTurn`, `CarriesStayCuts`, `AllWithinTolerance` |

Three makers answer: `ListedLaunches` from a launch list, `EvenLaunches` and `MoonLaunches`
(`Ghost/UnitLaunches.cs`) from the step or the transfer windows. They are the only ones that read those,
beside the builder and the span clock itself (`GhostPlaybackLogic.UnitClock.cs`); a source gate keeps
the launch list to them (`LaunchTimingsTests.OnlyTheClockAndTheBuilder_ReadAUnitsLaunchList`). What is
still read off the transfer schedule elsewhere is its paths, not its launch times. A slingshot adds a
fourth maker or fills a list.

Rules the list must keep:

- **The number of a launch** is the span clock's cycle, which is also the transfer window's number.
  Routes save it (`lastObservedLoopCycleIndex`, `windowAnchorCycleIndex`, a stop's
  `LastFiredCycleIndex`). It starts at 0, except on a station ladder, whose chain keeps absolute
  numbers over a rebuild. A trip that moves from windows to the list keeps its window numbers, so no
  saved cursor changes. Its cycle kind does change, so `RouteOrchestrator.ReconcileCursorClock` must
  treat a listed window number as the same clock.
- **Never saved.** Schedules and units are rebuilt from the recording; a route saves only its cursors,
  the clock they were counted on and the ladder's base launch.
- **The path cache** (`ReaimMemberKey`, `ReaimWindowDigest`) is keyed by the window number and a digest
  of the schedule's fields. It lives in memory: a new shape costs one new search per window.
- **Early departures.** `LoopUnit.LaunchUTForCycle` is the window, `Launches.LaunchUT` the real launch.
- **No period needed.** A slingshot's launches repeat after no fixed time, so a list may have no
  shortest and longest gap (NaN). Whoever shows a gap asks for the launches it shows.
- **Not worked out yet.** A search for a slingshot's next launch runs over many frames. Until it ends
  the next launch is NaN and `TryGetRecheckUT` says when to ask again. No reader blocks on it, and none
  asks for launches ahead: `MissionRelaunchSchedule` works out its first 8 launches when it is made, for
  the shown gaps, which such a list must not do.
- **Cost.** No allocation in a frame. A list may remember the last launch asked for; it holds from that
  launch to the next one.

The PRs, each without a change in any time until the last:

1. `Launches`, the three adapters and the readers that move with no change. BUILT 2026-12-24.
2. The clock is asked of the unit: `ComputeUnitLoopFrame`, `TryComputeUnitLoopUT`,
   `DecideUnitMemberRenderAt` and `DecideUnitSecondaryRenderAt` (`Ghost/GhostPlaybackLogic.UnitClock.cs`),
   in place of 19 calls that copied the unit's settings; a source gate keeps it to one copy. The ghost
   census and the route clock left out the moon launch and now have it (no route starts at a moon yet,
   so no route time moves). BUILT 2026-12-24.
3. The turn of launch n, its station leftover and how long it plays, each worked out in one place. The
   flight ghost and the map had their own copy of the turn. The scenes ask the launches for all three.
   BUILT 2026-12-24.
4. Supply routes ask the launches for the dock time of launch n, the extra seconds of the next run and
   the circling it burns for. The schedule itself is left to its maker's side of a route: the ladder's
   saved base, the route's multiplier and whether a switch takes the stay cuts. BUILT 2026-12-24.
5. The makers above are the only ones: the last readers that told a list from a step themselves (even
   spacing for a falling stage, the arrival wait, the route's multiplier, its stay cuts and its cursor
   clock) ask the launches. The entry below was not widened: no reader needs a window's turn or fuel in
   it yet, and the clock still reads the unit's own fields for a window. BUILT 2026-12-24.
6. What the player sees. The time between deliveries, when the route is created: BUILT 2026-12-24
   (todo `ROUTE-TIME-BETWEEN-RUNS`). Left: a station and a window in one launch, which changes times.

The entry of one launch, once a method needs more than the cuts and waits `LaunchTimingEntry` has:

| Field | For | Today |
|---|---|---|
| number, launch time | every launch | the lists and the window arithmetic |
| cuts, waits: several of each, in recorded order | every launch | `Cuts`, `Inserts` |
| turn with the planet it starts from | ground launches, windows | `PlanetTurnSeconds`, `LaunchCutForCycle` |
| station error | launches timed to a station | `TryGetActiveStationLeftover` |
| wait before the landing | windows | the arrival hold, with `ArrivalTurnSource.ArrivesLaterSeconds(window)` (part C) for the seconds a turned or slowed arrival comes later |
| extra seconds, extra fuel | routes | `NextExtraSeconds`, `TryGetCircling` |
| slingshot part, one reference, null for every other method | step 6 | none |

A wait is a whole number of laps only where the ship goes round. On an open path, on the way out of a
planet's space say, it holds the clock for any time (`LoopInsert.Holds` without a lap).

The slingshot part, per launch:

- one turn for each kept part, a rotation about any axis (`TrajectoryMath.AxisTurn`), in place of the
  angles about the planet's axis that the other methods use;
- the orbits this launch draws between the kept parts;
- when each kept part starts, in game time;
- whether it is clean, and if not, the sharpest corner in degrees and the speed it misses by in m/s.

A drawn copy asks for the entry by its launch number, as it does for a window's path today, so two copies
in the air each fly their own.
