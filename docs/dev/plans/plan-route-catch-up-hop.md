# A route ship circles until Station B is in place

Open steps of this page are ordered in `plan-one-launch-planner.md` section 4 (2026-12-23), the one plan
for loops and routes; this page keeps the detail.

Status: OWNER RULING 2026-12-23 11:31Z (card, "Yes, extra fuel up to 2%"): every supply route between two stations
round one body flies this way. Task T2.7, sequence row R9. It replaces, for such routes, the rulings of 2026-12-19
"lookahead, else fly at once" (R-1) and "at most +10% or 5 m/s", and it makes rung 4 a last resort. The first design
of this file (a small hop for stations on nearly one orbit) is in the git history (cb1cf05a); its fuel section is
carried over below. Steps G1 to G5 and the way back (section 7) are built and switched on
(`StationLadder.CirclingEnabled`); G6 (lanes) is under way. Section 9, launches from the ground, is built. The player's rules are in the design doc,
`docs/parsek-logistics-supply-routes-design.md` 8.3 and 8.4. Second ruling 2026-12-23 14:00Z (card "Yes, after the
same-planet routes"): the same rule for routes between planets and moons, section 8.

## 1. The rule, in player words

1. The ship always leaves the real Station A, at the place of its orbit where it left in the recording.
2. It makes the recorded departure burn in two parts. After the first part it is on an orbit between A's orbit and the
   way to B, and it circles there for whole laps.
3. The number of laps and the length of a lap are picked so that B is at the recorded meeting place when the ship gets
   there. The launch that docks soonest is taken.
4. Then it makes the rest of the burn and flies on as recorded. It docks at the real Station B.

Two part burns together cost what the one recorded burn did, so this needs no extra fuel. Where the two orbits are
almost equally high there is no room between them: the ship then goes a little lower or higher than both, for at most
2% of A's orbital speed in all (45 m/s at 100 km over Kerbin), charged to Station A.

Why it holds for every pair: a KSP orbit never turns or shrinks. A is at the departure place D once per lap of A, B is
at the meeting place M once per lap of B. Height, shape and tilt only change three numbers: A's lap, B's lap and the
length of the trip. No transfer is solved and no part of the recording is changed.

Calculated averages, one ship at a time (page and script: project files `routes-loops/station-pairs-page/`):

| Pair | Deliveries a Kerbin day before | after | Laps |
|---|---|---|---|
| Kerbin 100 to 250 km (also tilted 30 degrees) | 0.8 | 2.8 | 1 to 2, free |
| Kerbin 100 to 1,000 km | 0.9 | 3.2 | 1 to 2, free |
| Kerbin 100 to 150 x 3,000 km | 0.6 | 2.0 | 1 to 2, free |
| Kerbin 100 to 101 km | 9.7 (4% of the ships leave the real A) | 1.3 | up to 17, up to 45 m/s |
| Jool 250 to 260 km | 3.5 (3%) | 0.35 | up to 27, up to 134 m/s |

## 2. The sums

`e` = seconds the ship is late at B on a launch at step k of A's grid (`LadderStrictError`), `T_B` = B's lap.

    e + n * T_p = m * T_B,   n >= 1 whole laps of the circling orbit,   T_p its lap

P, the instant the recorded clock waits at, lies between the undock and the arrival: never within 2,500 m of where the
recording has B (a ship that has arrived would leave a station that is not there yet), nor in the last 120 s before the
dock where the recording does not say how fast B went. The first half of the leg always counts: a short hop between two
near stations is beside B all the way. At every
recorded instant the ship was on some orbit; through the departure burn the lap of that orbit runs from A's to the
transfer's. **For a wanted T_p, P is the recorded instant whose own orbit has that lap**: position and speed are then
the recorded ones and the wait costs nothing. Where no instant has it, P is the instant with the smallest speed step:

    v_p = sqrt(mu * (2 / r_P - 1 / a_p)),   a_p = (mu * (T_p / 2 pi)^2)^(1/3),   cost = 2 * |v_p - v_P|

The circling orbit goes through the drawn position at P, along the recorded velocity direction, with speed v_p. After
n laps the ship is at P again. It must be flyable whole (`StationLadderCoast.JudgeWholeOrbit`: air, ground, sphere of
influence, moons). A launch that has B within the tolerance as recorded needs no lap (n = 0, rung 1).

**The pick.** Over launches k from the due time on, all free (rung 1, rung 2, which may also leave recorded laps out)
and circling candidates: the soonest pass of B (m counted on B's own passes, not seconds, so a launch 3 s early is not
"sooner"), then the least fuel, then the fewest laps, then the latest launch (the ship waits at A rather than in orbit).
Rung 4 only when no circling orbit exists at all (named refusal on the build line).

## 3. The parts

| Step | What | Where |
|---|---|---|
| G1 | The departure table: the recorded instants of the first leg with their orbit, lap, radius, speed; for a T_p the best P, cost, orbit, refusal. Pure | `Missions/CirclingDeparture.cs` (replaces `CatchUpHop.cs`, whose sums it reuses) |
| G2 | Rung 3 in the ladder: the pick, spacing, event shifts, pins, save node, signature, log line; later waits (A to B to A, A to B to C) solved after the circling with its seconds as the first leg | `MissionRelaunchSchedule.Ladder.cs`, `StationLadder*.cs`, `MissionLoopUnitBuilder.cs`, `RouteCodec.cs`, `RouteLadderChain.cs` |
| G3 | Drawing the held ship on the circling orbit in flight, map, Tracking Station, Space Center; engines off while it circles | `GhostPlaybackLogic.LaunchInserts.cs` / `.CoastLead.cs`, `GhostMapPresence.*`, `ParsekFlightGhostPositioner.*`, `ParsekKSC.Playback.cs`, `ShadowRenderDriver.cs` |
| G4 | The fuel charge (section 5) | `Logistics/RouteCirclingFuel.cs`, the run's gate and payment (`RouteOrchestrator.Debits.cs`), row `RouteFuelDebited` |
| G5 | Switch on, re-pin the headless numbers of the route lanes, docs, CHANGELOG | `StationLadderCircling.cs`; lanes LSD-6, -7, -8, -10, -11, -12, RDK-1, -2, -5, -6 |
| G6 | Lanes: higher, lower, stretched, tilted, almost equal; save and load while circling; warp over the whole wait | LSD-7 (almost equal, two laps, warp over the wait), LSD-11 (lower, three laps, save and load on the second). LSD-7's Station A is staged with a MonoPropellant tank and pays 3.02 units (section 5). Stretched and tilted are headless only (`RouteStationLadderCirclingFixtureTests`) |

**The interface between G2 and G3**: a launch's `LoopInsert` with `Holds = true`, `AtUT = P`, `Seconds = n * T_p`,
`LapSeconds = T_p` and `Circling = true` with `Orbit`, an `OrbitSegment` in the recording's stored element frame whose
state at UT P is the ship's position at P and v_p along its recorded velocity. The loop clock keeps standing at P and
counts the lead, as today; the ship's place is `Orbit` at `P + lead`. Unset on every other insert, so nothing else moves.

## 4. Drawing

- The held ship is on points at P (the burn was flown in physics). A new question beside the coast lead,
  `TryGetCirclingOrbit(unit, member, now, loopUT, out orbit, out orbitUT)`, true only inside such an insert, for the ship
  that flies the leg and debris on its clock, routes it to the orbit path in every scene.
- Map and Tracking Station: `ResolveEffectiveMapOrbitSegments` returns the list with the circling orbit over P; the list
  changes identity at both burns so the chain cache rebuilds.
- No jump: position equal at P before, at lead 0, at lead `n * T_p` and after, to 1 mm in every scene's reader.
- Attitude: held against velocity and radial from P on. Engines and RCS: at P the recorded engine is running. While the
  ship circles its flames and sound are off; they come back with the clock.
- Station A's own recorded piece at P is hidden while the ship circles, and a section anchored to it is placed by its
  body-fixed shadow after P, turned with the added seconds.
- Beside the live station at P (since 1.0.7): when the wait begins before the stretch recorded beside the station has ended, the
  ship is still drawn from the real one, up to some kilometres from its own path. It stays beside the station up to P, goes on
  from there, and moves over to the circling orbit during the wait (`LoopCircling.AsideAt`, smooth, 0 at the end of the wait). "Beside" is where
  that station is and as it is turned when the wait begins; that start is kept when the route is built anew during the wait.

As built (G3; `GhostPlaybackLogic.Circling.cs`, `LoopCircling.cs`, one `.Circling.cs` partial per scene, cells
`CirclingOrbitDrawingTests`):

- Every scene draws the ship at its recorded place at P and then carries it round (`LoopCirclingCarry`: the move along the
  orbit plus a turn about its normal by as much as the velocity turned). At lead 0 and after whole laps the carry is no move
  at all, so the small error between the samples and the orbit never shows as a step, the attitude is held against velocity
  and radial, and debris keeps its place beside the ship.
- The ship is the member recorded within metres of the orbit's state at P (`TryGetCirclingOrbit`); other members keep the
  coast lead. Debris on the ship's clock rides.
- From the stop of the clock to the start of the approach's section, a Relative section is read from its body-fixed shadow
  and turned like the rest of the flight (`LoopTurnBack.ShadowSections`): the real station A is laps away by then. Station
  A's recorded piece, known by its recorded vessel pid, is hidden from the same instant to the end of the launch.
- The map vessel leaves the Placed mode for the wait (`GhostMapPresence.RunCirclingMapPass`, every frame, because both burns
  can fall between two lifecycle ticks) and is handed back when the clock runs. The Director's chain key takes a digest of
  the circling list.
- An overlapping loop's extra copies do not circle.

## 5. Fuel

BUILT (step G4). The rule in player words is design 8.3 rule 7. `RouteCirclingFuel` works out the amount:

- Only a lap with a cost is charged; the recorded flight's own fuel stays free, as today. Both circlings of a run (the way
  out and the leg after it, section 7) are one charge.
- `m0` = the dry parts of the ship's snapshot plus its start manifest, from the ship's recording of that leg
  (`CirclingDeparture.Ship`; a row the optimizer cut has no manifest, the row before it does). `v_e` = vacuum Isp of the
  installed part * 9.80665, over the engines that fired between the undock and the approach (RCS only when no engine did),
  weighted by thrust. Extra propellant = `m0 * (1 - exp(-cost / v_e))`, split by the engines' mass flow and mixture. A
  propellant without mass (electric charge) and an amount under 0.01 units are not charged.
- Paid once a run, beside its Sent row, which is written when the run's first dock fires (`PayCirclingFuel`). A run that is
  held pays nothing. The payment comes before the run's cargo is reserved, so the reservation needs no change.
- It is a row of its own, `RouteFuelDebited`, never part of `Route.CostManifest` and never of a cargo row: `RouteRunCargo`
  counts a cargo payment as cargo aboard. A rewind retires and stashes it like a cargo payment (`RetiredRouteCargoStore`).
  The Route History adds ", extra fuel ..." to the run's Sent row.
- The gate counts it: `CheckRunEligibility` puts it on `Route.PendingCirclingFuel` and
  `LiveRouteRuntimeEnvironment.OriginHasCargo` adds it to what the origin has to hold. A source short of it holds the run
  like short cargo.
- A source with no tank for that resource, or an engine that does not resolve: the ship flies on what it had aboard and
  nothing is charged (as the recorded fuel is not); one log line says so.

## 6. Saves and commitment

The way back: one more entry of the launch's later waits (`LADDER_WAIT` of kind `CirclingLaps`: `at` = P, `steps` = laps, step
seconds = the lap), so the base, the announced launch and the pins carry it as they carry the docked laps.

One sparse child per launch beside the ladder keys: `CIRCLE { of = base|next, at, laps, lap, dv }`, additive, no format
bump; the orbit is rebuilt from the recording, `at` and `lap`. A run under way keeps its numbers whatever B does. An
announced run keeps its launch and laps; when B's reading moves a little T_p and P are solved again; past a limit it is
let go, as rung 2's is. P gone after a trim: one Warn, drawn as recorded.

## 7. The way back, and the leg on to a third station

The docked wait at B alone fits badly where A and B have almost one lap: on the recorded round trip (LSD-14) 23 laps of B
when B is 10 degrees on, 207 at 50 and 807 at 180. So the leg that follows circles too, by the sums of section 2 taken
from its own undock:

    e + j * T_dock + n * T_p = m * T_S     j docked laps (most first), n laps of the circling orbit, T_S the next dock's station

- `CirclingDeparture` is read a second time, from the ship's last undock before the next dock to that dock
  (`MissionLoopUnitBuilder.ReadCirclingBack`); its limit is 2% of B's speed.
- `MissionRelaunchSchedule.LadderCirclingBack.cs`: whole laps alone (docked, coast) are searched as before; circling is
  taken where it meets the next station at least one pass sooner. Within a pass: least fuel, fewest laps, longest docked
  wait. It applies to every rung, because the docked wait is the same on all of them.
- With no docked laps and no coast to change, the circling orbit alone is a place with no laps of its own, so the next
  dock is still timed. With none of the three the return is not timed and is flown as recorded: beside a circling way
  out it would hold every launch until both stations stand as recorded (`StationLadder.TryBuildInput`).
- `LadderLaunch.CirclingBack` beside `Circling`; two circling inserts on one launch's clock.
- Drawing: the stop of section 4 reads the insert at the drawn instant, so it holds for both. After the second P the
  sections recorded against Station B come from the shadow until the next approach
  (`GhostPlaybackLogic.HasCircledAwayFromStation`, asked leg by leg).
- Fuel (G4): both legs' costs are one charge, paid by Station A.

On the recorded round trip, first run: B 10 degrees on, 1 lap back; 50 degrees, 4; 180 degrees, 15 (the way there takes
6 and 17). At most 44 m/s each way, because A and B are 1,000 m apart in height there.

Not touched: landed endpoints, and looped missions that are not routes.

## 8. Between bodies (ruled 2026-12-23 14:00Z, not built)

Player's rules: design doc 8.4. What it needs here, after G6:

| Step | What |
|---|---|
| H1 | The window of the pair as the base of the grid: re-aimed windows (two planets), the moon back in place (a planet and its own moon) or both moons back in place (two moons of one planet). Station A must become a constraint of these flights; today only the destination is one |
| H2 | Circling at A: the laps between A's undock and the departure, so that the ship leaves the real A and departs at the window. Free: a longer wait has a longer lap to choose from |
| H3 | Circling at B: the same between the arrival and the dock |
| H4 | A trip from or to a moon of another planet: departure and arrival a little early or late, within 2% of the trip's fuel, so that the moon is in place. Belongs to the re-aim solver (track S) |
| H5 | Drawing at both ends, fuel, lanes |

A planet and its own moon: section 10 replaces the "moon back in place" base of H1.

The calculated cadence of all 289 pairs of bodies is on the station page (project files `routes-loops/station-pairs-page/`).

## 9. From the ground: launch when the station passes (built)

Rulings of 2026-12-23: 17:13Z "No, wait for the exact moment" (no circling from the ground: a trial build moved a dropped
stage of `depot-route-recorded` 806 to 1,230 km off its recorded ground in 39 of 200 launches), 17:31Z "Yes, launch when it
passes". The player's rule is design doc 8.5.

**The sums** (`Missions/StationOverhead.cs`, pure). A launch `x` seconds after the recorded one flies every recorded point
turned about the planet's axis by `360 x / T_planet`. The station passes the turned meeting point every
`1 / |1/T_station - 1/T_planet|` seconds (minus becomes plus for a station that goes round backwards). For each pass the live
station's orbit is stepped to its nearest point: how early or late it is there (the leftover), and how far beside the turned
point it passes (the miss). Taken when the leftover is inside the station's own margin (`StationLockResult.ToleranceSeconds`)
and the miss is at most the larger of the station lock's own moved limit and `0.02 * speed * lead / 1.5`, where the lead is
the recorded approach (`StationLockResult.LeadSeconds`; 1.5 is the steepest part of the smooth curve the ship is moved over
on). On `depot-route-recorded` the lead is 2,434 s and the limit 67.3 km; the real misses there are 0.2 to 13.9 km.

**Which flights** (`MissionLoopUnitBuilder.Overhead.cs`, `ReadStationOverhead`): the only constraints are the launch body's turn
and one locked station round it; no recorded orbit round another body; no docked time left out; and the mean wait for a good
pass is no longer than the mean wait of today's windows, `T_planet * max(1, T_station / (2 * margin))`. Everything else keeps
its windows, with one log line naming why. Only routes ask (`Mission.RouteLaunchesFromGround`); for loops see
`docs/dev/route-and-loop-rules.md`, `ground-to-station`. The switch is `StationLadder.GroundLaunchesTurn`.

**The schedule** is a station ladder whose start grid is the station's passes (`StationLadder.TryBuildOverheadSchedule`,
`MissionRelaunchSchedule.LadderResolveOverhead`), with only rung 1. Base, pins, the run under way and the cadence work as for
every other ladder. With no good pass in 4,096 the chain parks and searches on.

**The drawing.** Ground-fixed samples need nothing. Every conic is turned by the planet's spin over the replay offset, as ruling
R4b already did for a predicted path that ends on the ground: `LoopTurnBack` names the unit
(`GhostPlaybackLogic.UnitPathTurn`), and flight, map, Tracking Station and Space Center ask it for each orbit. A state
query on such a conic goes through `GroundTurnedQueryState`.

**What is left over at the dock.** A flight with a recorded approach against the station closes on the live port as on every
station route. One without (`mode=TimingOnly`) ends beside the station by its miss: up to 13.9 km on the depot route, where
the old windows left up to about 42 km.

**The heading** (2026-12-24). A pass also needs the station's velocity there to be within `StationOverhead.SlantLimit` = 0.1 of the
turned one, as a share of its speed. A station tilted by 30 degrees met the ship 161 degrees of turn later in place and in time but
going the other way, about 2 km/s apart: a step of 199 m in 0.1 s. The limit costs
no launch up to a tilt of 2 degrees. From 3 degrees on it takes every second one when the meeting is over the equator, none up to
10 degrees when it is where the station is farthest north or south, and about one in three in between (150 km, 5 degrees; those
docked with a step of 29 to 34 m).

**On to a second station** (2026-12-24, `StationLegOn` in `StationLadderStay.cs`, `MissionLoopUnitBuilder.ReadGroundLegOn`). The
meeting with B turns with the planet as well, so B has passes of its own, read by the same `StationOverhead`: each strict station of
the ladder carries its `Passes`. For a launch `x` seconds after the recorded one, B is `leftover_B(x)` early or late, and the time
added after A's dock counts from there: `wrap(leftover_B(x) + added, T_B)`. That is the bias of B for this launch
(`StationLadderStrict.BiasAt`), so the search of section 7 finds the docked laps, coast laps and circling as for a run that starts
at a station. `LadderResolveOverhead` takes the first pass of A for which such a wait exists. Orbits after the wait stay turned
by the launch offset only. A run whose first station is not its destination, and one with a stop on the ground on the way
keep what they had. One that comes back to A, or flies on after B, times those docks too since 2026-12-24 (todo
ROUTE-LATER-STATIONS-NOT-TIMED). A loop from the ground hands in the same `StationLegOn`.

Not done: the leftover (up to 5.7 s on the depot route) could be made zero, because every launch instant is valid here. A run
under way on the old windows is dropped when a save is first loaded with this rule; the next one leaves on the next pass.
A landing after ADDED laps moves off its ground (LOOP-EXTRA-LAPS-MOVE-A-LATER-LANDING); this track owns that fix.

**Split with the path solver track** (agreed 2026-12-23): it builds the timing of trips between planets (H1, H2, H4 of section
8) in `Reaim/`, for routes and loops. This track builds everything round one planet, the landing after added laps included,
and the turned moon paths of section 10, with fuel, ledger, gates and the drawing of circling.

## 10. A planet and its own moons: turned paths (ruled 2026-12-23 17:08Z, card "Yes, turned paths"; built 2026-12-24; stations: section 11)

The player's rule: the ship leaves when launch place and moon stand to each other as in the recorded flight, and the whole
path is turned round the planet to where the moon is now. No waiting for the moon's old place, no extra fuel, the same shape.
Two stations round one body keep the 2% rule of section 1; at a station at the end of the trip the ship circles as in H3.

**Ground stays exact** (Vlad, 2026-12-23 17:10Z: "make sure that we keep the exact ground origin and destination points, for
accurate landing recording playback"). Every takeoff, landing, ground stay and fallen stage is replayed over the ground it
was recorded over. A launch at which that is not possible is not offered.

The sums. A launch `d` seconds after the recorded one finds the moon turned by `theta = 360 d / T_moon`. The path turned by
`theta` starts over the launch place when that has turned by the same: `d (1/T_A - 1/T_moon)` is a whole number, `T_A` the
planet's turn or station A's lap. Orbits round the planet and round the moon get `theta` on their node. The Mun, Laythe, Vall
and Tylo always show their planet the same side, so their ground turns by `theta` too and a base stays under the landing.

| Trip (calculated) | Exact ground | Steps |
|---|---|---|
| Ground to a Mun base | both ends | 25,504 s, 66.06 degrees |
| Station to a Mun base | the landing; the start only from a round, untilted station (at 5 degrees up to 122 km off A) | 1,986 s at 100 km |
| Mun base to a landing on Kerbin | only at whole steps of 25,504 s; 1 h off is 532 km | 25,504 s |
| Round trip | if the stay is as recorded, or longer by whole steps | 25,504 s |
| Ground to a Minmus base | **no** | - |

What the build must hold:
1. The step counts every ground touched on a body that turns against the moon, the landing planet included, not only the
   launch place.
2. A changed stay or circling before a landing on Kerbin is a whole step, or whole laps before the deorbit make it up.
3. Each leg has its own turn: circling at a Mun station changes the angle for the leg down to the base.
4. The turn is about the planet's axis and only for round, untilted orbits. Other stations and moons wait as in H1.
5. Minmus needs more than the turn (see "Tilted and oval moons" below): turned round Kerbin's axis the path misses it by up to 9,826 km (its area is 2,247), turned about its own
   orbit the launch site is up to 126 km off. It waits for its place (every 50 turns of Kerbin it is 44 km off), then the
   ship circles low until the base is under the descent, because Minmus turns by itself (40,400 s).
6. Tests measure every ground contact and every fallen stage in metres against the recorded ground.

| Trip (simulator) | Today | Moon back in place | Turned |
|---|---|---|---|
| Space Center to a 20 km Mun station | 94 d | 6.4 d | 2.4 d |
| Station at 100 km to a 20 km Mun station | 6.4 d | 6.4 d | 1.5 d |
| Space Center, Mun station, Mun base | 2.4 y | 6.4 d | 2.4 d |

**As built (2026-12-24), loops and routes alike.** `Missions/MoonTrip.cs` reads the two bodies, the grounds touched and every
instant a ship passes from one body to the other, dropped stages included. `Missions/MoonTurn.cs` has the steps and, for
each, how far the moon is from the turned path at the worst of those instants: at most a fifth of its reach, on at least a
quarter of the launches, read 1e9 s ahead, because a step that nearly closes on the moon's lap keeps a bad place for years.
The launches go through the ladder chain (`StationLadder.TryBuildMoonSchedule`), so a route's base,
kept launches and docked cuts work as for any other; `MissionLoopUnitBuilder.TimeByMoonTurn` decides. Drawing:
`Ghost/LoopPathTurn.cs` says by how much of a body's own turning the path turns there, 1 at every body it touches; no
trajectory wrapper was needed (the map's ellipse of a stay in orbit gets the same turn as its ghost,
`GhostTrajectoryPolylineRenderer.TurnStayOrbit`). A flight that touches nothing of its planet can leave at any time when the moon's orbit is
round. Lines: `turns to <moon> round <planet>:` and
`is not turned to a moon: <reason>`. A station round the moon, or a start at one round the planet: section 11.

**Tilted and oval moons (2026-12-24; owner 2026-12-23 20:02Z to 21:52Z, rules file section 16).** The turned path misses such
a moon, so each coast between planet and moon gets one burn. `Missions/MoonBends.cs` reads the coasts of every ship from the
recorded orbits and puts the burn (`JointUT`) where its dearest value over one lap of the moon is smallest; `Missions/MoonBend.cs`
solves the coast between that place and the recorded place on the moon's edge, in the recorded time. Ships that are together at
the edge or at the burn share one aim. A launch counts when every burn is under `1.5 sin(tilt) v_moon + 100 m/s` and the
velocity against the moon steps by at most 0.75 of itself at the edge (about 45 degrees). `MoonTurn.Drawing.cs` builds each launch's own coasts, samples and
orbits (`AimedCoast.cs`), and `Ghost/GhostPlaybackLogic.AimedLaunch.cs` hands them to flight, map, Tracking Station and Space
Center. Grounds are touched outside those coasts, so they stay exact. Lines: `aimed=[to ship=...` in the schedule and
`MoonTurn: rec=... is aimed again: ... burn=...`.

| Fixture (built loop) | Launches (first three) | Burn at most |
|---|---|---|
| Kerbin to Minmus | 285895 / 571756 / 857616 (were 1077506 / 2154977 / 3232448) | 32 m/s |
| Duna orbit to Ike | 9181691 / 9202985 / 9224278 (were 9225916 / 9291434) | 46 m/s |
| Eve orbit to Gilly | 16132112 / 16520699 / 16909286 (were 16152620 / 16541208) | 203 m/s |

Moon to moon of one planet: both ends move. Built 2026-12-24 as a turn with aimed coasts (`Missions/MoonTour.cs`, `MoonTurn.Tour.cs`): each pair
of moons is tried, the launches stand where the pair is as recorded, and the coasts to the other moons are aimed. The turning code belongs to
track S (`MoonLaunchTurns`, `LaunchCutClock.TurnAt`, PR 3551). Agreed with its thread 2026-12-23: this track builds it, after
PR 3551, and shows them any diff in `Source/Parsek/Reaim`. What to use:
- `LaunchCutClock.Turn`, one per run, turns the recorded ground-fixed samples; its `EndUT` is infinity for a trip that never
  leaves the planet's area. Bodies the flight stood on must be named as surface-coupled in `LoopTurnBack`, so they stay put.
- Orbits are not turned by that clock. A trip that is not re-aimed needs its own trajectory wrapper that hands turned
  `OrbitSegments` to flight, map, Tracking Station and Space Center (re-aimed trips have `ReaimedTrajectory`).
- `ReaimPlaybackResolver.MoonTurnMissesTheMoon` says whether a moon can be turned about the planet's pole. The Mun first.

## 11. Between a planet and a station round its own moon, both ways (ruled 2026-12-24 10:57Z, "yes" to leaving a low orbit at any point of the lap; built 2026-12-24)

Section 10 fits the launch site and the moon, about once a day. The station is then anywhere on its orbit. The third thing
that can move is the time the ship spends in the low orbit it flew first.

**The sums.** The ship leaves `d` seconds after the recorded launch and waits `t` in the low orbit, so it arrives `D = d + t`
later than recorded.
1. The arrival alone is timed. The path past the low orbit is turned to where the moon is `D` later (`MoonTurn`, which any time
   suits once the ground is out of it), aimed again on the way to a tilted or oval moon. Seen from the moon the meeting point goes round it
   as fast as the moon goes round the planet, so `StationOverhead` gives one `D` per lap of the station, as it does for a launch site.
2. Until the ship leaves the low orbit the path turns with the ground, by `w d` (`w` = the planet's turning). After it the path has the moon's
   turn, `theta(D)`. The ship goes round the low orbit at rate `n` against the stars, so `(n - w) t = theta(D) - w D`, modulo a whole lap: `t` is less than one lap.
3. `d = D - t`. A pass is dropped when the moon is out of reach, the burn on the way is too large or no wait fits.

**The parts.** `Missions/LowOrbitWait.cs` finds the orbit: flown by the ship before its first change of body, round and level to
within a gap it states, coasting to the last sample. `Missions/MoonMeeting.cs` solves the launches; `MissionLoopUnitBuilder.MoonMeeting.cs` is
the row `moon-station` of the launch table, tried before `turned-to-moon`. The launches go through the ladder chain (`MissionRelaunchSchedule.LadderMeeting.cs`), so
base, kept launches and "every N" of a route work as for any other. The wait is a `LadderCircling` without a burn, the clock of the 2% rule.
`Missions/LowOrbitCompanions.cs` says what the other pieces do while the ship waits: a dropped stage in orbit is carried round with
it; a ship left on one orbit goes on alone; a stage that comes down on the planet afterwards is left out of that launch.

**Both ends, both ways** (`MoonWay.cs`). A flight has up to two ways, out and home, and each joins the end at the moon, which is fixed first, to the
planet's end. What that end stands on is a `PlanetTie`: the ground, which turns the path by `w` a second and takes any time, or a station, which turns it
by nothing and takes one time a lap. In the low orbit both unknowns are free: the angle gives `t` within a lap as above (with `w` = 0 for a station), and for a
station `t` plus 0 to 8 laps is tried until what is left to its next or last pass can be flown on the coast. Without a low orbit only the coast is left: its
length changes by at most a twentieth in 16 steps a side, and the path may be bent up to 0.35 rad, as long as the burn is within the limit of `MoonBends`. Home is the way
out seen backwards: the same sums with the sign of `D` turned.

- A coast flown longer keeps its two pieces: the recorded one up to `HoldUT`, a tenth of the way on (at the edge of the moon's space the clock would stand
  where the icon changes body), and the aimed one after it. `MoonBend` aims the coast for its new length.
- `MoonLaunch` holds what one launch changes, for the drawing; `LoopPathLaunch` holds how late it is at every recorded instant.
- `MissionPeriodicity.FliesRoundBody` keeps the constraint of a station round the planet for a flight that starts at the moon.
- With the station constraint kept, such a flight would fall to the whole periods when `MoonMeeting` refuses it, and wait months until moon, ground and
  station all stand as recorded: `LeavesAMoonForAStationOfItsPlanet` refuses it there, so it launches at its interval as before. The clock an older
  save hands over is built with the same refusal, and is the one 1.0.5 ran.
- `ReadMoonMeeting` refuses a flight that stops at a third station.

**A station over the ground** (`PlanetTie.StationOverGround`, 2026-12-25). A flight that comes up to its station from the ground, or goes down from it, needs
both at the planet's end: they stand together once per pass, `StationOverhead.TryReadExactPass`. So that end does not take any time, or one time a lap of
a path that stands still, but one time and one turn per pass. `MoonWay.TryFlyOverGround` walks the passes from the one nearest to the moon's end away from it, 9 at
most: the low orbit between the station and the moon takes the turn `w_ground end - theta(D)`, less than a lap, and whole laps, and the coast takes the
rest, up to a twentieth. Without a low orbit the coast takes both. The part of the path before the way goes over is turned with the ground, like a launch
without a station. `AddNextStation` reads the station after the first dock (`ReadLaterStation`, what `MeetsBothStations` asks too), the first station is
the one a launch is late for (`MoonDock.WayOut`), and `LeftoverAtLaterDock` says how late it is at the second.
Only the ship's own stop on the ground between its station and the moon counts there (`StandsOnGround`): air it brakes in and a stage it drops do not hold the
station to the ground. A station that passes over the ground less than once in 20 years leaves the flight its old timing.

**The moon's own ground** (2026-12-25). When the ground of the moon turns against its planet, `MoonTurn` cannot take any time (`AnyTime`), so a flight that also meets a station there was refused.
`TryReadMoonGround` takes that ground out of the moon's turn and gives it the free way: a flight that ends on it after the station has no way home, one that starts on it before the
station has no way out. The way is a `MoonWay` like the others with the moon's day in its `PlanetTie`, and its low orbit is one round the moon, flown by the ship that stands there
(it is another vessel after the undock). `LowOrbitWait.TryFindOverGround` prefers a round, level orbit. Flights to Minmus come in tilted by some 7 degrees, and there
no lap can be left at another point, so the ship leaves at the recorded one once the ground is back under it: `LandingWait.TryRead` with `shift = ahead / w`, the wait the laps of a loop use too. The wait is flown
on the recorded orbit itself. The wait is looked for only on the ground's side of every crossing between the planet and the moon, so nothing flown to the planet and back is turned with that ground. No wait is longer than `LandingWait.TurnsLookedThrough` turns of the moon. `TryReadCompanions` leaves out a stage that falls on the moon on the other side of the wait, also on a flight that changes nothing on its way out (`MoonMeeting.LeavesStagesOut`). Not covered: a flight that needs a wait at the moon and one at the planet on the same way, except the round trip below.

**From a moon to a station of its planet and back** (`MoonRoundTrip`, `ReadMoonRoundTrip`, 2026-12-25). Here the station is the one thing in the middle, so the launches are its laps `D = n T`, and the offset at the
moon follows from each way: `leaves = D - wait - coast` and `comesBack = D + wait + coast`, two numbers where every other flight has one (`MoonLaunch.LaterSeconds`, `OffsetOf`). The moon goes on during the wait, so
`MoonWay.TryFlyFromStation` settles it in a few rounds (the moon's mean turn is part of every round, so it also settles when the station goes round slower than the moon); without a low orbit it tries the 33 stretches of the coast and takes the one with the least burn, the step at the edge counted in.
The path has up to five parts that turn by different amounts: the ground of the moon, the way there, the station, the way back, the ground again (`LoopPathTurn.Between` nested, `LoopPathLaunch` with `comesBackUT`).
On a moon whose ground turns against its planet `OrbitOfTheLander` looks for a low orbit on either side; where there is none, `PathTurnOverTheGround` turns the part at the moon with its ground right up to the edge
(`MoonBend.EndsWithGround`), and the bend is allowed while the step in speed there is below `MaxEdgeStep`. Dropped stages that come down on either body in between are left out.

A station round the moon at either end (2026-12-25, `TryReadRoundTripEnds`, `FourWays.LeavesStation` / `ComesToStation`, both a `StationOverhead`). The launches are then the passes of the first one over the turned path; the way to the
planet's station has both its ends given, and so has the way back to a pass of the last one: up to 16 passes are tried. `MoonWay.TryFlyBetween` flies such a way: the wait in the low orbit takes the turn and its laps, the coast the rest, up to 5%. The ship leaves its first station as
that stands (`StartStationAsItStands`), and the last dock is the unit's later dock (`LaterDockLock`, `LeftoverAtLaterDock`), so it gets its approach to the live station. Refused: a station round a moon whose ground turns under it, with a stop on that ground on the same side.

**Back at the moon's station on one visit** (2026-12-25). From a station round the moon down to its ground and back up to it, with a way out before or a way home after: each dock used to be a station of its own, and
a third one refuses the flight. `LeaveOutDocksBackAt` takes the docks out that come after the timed one with no change of body in between: the moon's turn carries the station's orbit and the ground alike, so the second dock is exact when the first
one is. `AddDocksBackHere` gives each its approach to the live station, also when the timed dock is itself the second one (after a station round the planet: `LaterDockLock`, `timedDock` 1). Refused, with the old timing kept, where the flight touches the planet's ground between two visits.

**Down to a ground that turns under the station, and on from there** (2026-12-25, `MoonMeeting.GroundVisit`, read by `MissionLoopUnitBuilder.ReadGroundVisit`). Three clocks on one visit: the station with the moon, the moon's ground, and the moon
again on the way home. The arrival D1 is the pass of the station as before; `Down` waits until the ground fits (X = D1 + down) and `Up` until the moon does (D3 = X + up), each a `MoonWay` tied to the moon's ground, so `MoonLaunch` carries
`LaterSeconds` = D1 - D3 and both ways are aimed from their own offset. `Down` is flown in the station's own orbit when the ship docks there again (`OrbitOfTheStation`): whatever it waits, the station waits beside it, and
the later dock is as exact as the first (`WaitsBesideItsStation`). Else it is the lander's last level orbit. `Up` is the last level orbit after the ground and the last dock back; without one the part at the moon is turned with
its ground up to the edge and the way home bends there. A flight that starts at the station has no `Down`: its launches are the passes of the station over the recorded ground. The docks back get their approach before the one at a
station further on (`AddDocksBackAtTheMoon`); on a flight that started at the station as start docks, whose time error is 0.

**Two stations of the planet on one way** (2026-12-25, `StationHop`). Seen from the first station the second is a station over a ground: the path between them turns as fast as the first goes round
(`StationTurn`: its rate, and what a stretched orbit runs ahead or behind), so the times the way can be flown are the passes of a `StationOverhead` whose ground is the first station. The hop hangs on the way next to the moon
(`PlanetTie.Hop`), whose own station is the one nearer to the moon. Out: the arrival at the moon's station gives the time at the second one as before, then the last pass that leaves time for it, and the docked wait beside the
first takes the rest; a start on the ground adds the passes of the first over the launch site, each tried with the passes after it. Home is the same the other way round, with the wait beside the first
station after the way home. `LoopPathTurn.Between` gives the part between the two its own turn. The wait beside the first station needs a level orbit flown after its undock. `MoonMeeting` tells how late a ship is at each of
them (`MoonDock.FirstOnTheWayOut`, `LastOnTheWayHome`), and every later dock is read as a further station with an approach of its own (`AddFurtherStations`), the dock back at the start station too.
Where the hop cannot be read on the way home, or on the way out from the ground, the flight is timed without the second station, so that the rest stays exact.
The wait beside the first station lasts as long as that station takes, laps of a stretched orbit too, which a circle through the ship's place does not: at 1% it was up to 1,485 km off after 30 laps.
The ship flies the orbit that starts at its place and is at the turned one in that time (`LowOrbitWait.TryMakeBeside`). About half a lap past some whole ones there is none near the
station's: the next time is tried. So is an earlier pass over the ground when the station would be over 45 km ahead or behind at the undock (`StationTurn.GapMeters`), where the ship could not go over to its own path.
The turn is read from the first station as it stands now, so a push of it would turn the way of a ship that has left it: `FlownWay.MovedSeconds` (how far it was moved since, read where the ship came
to it, else by the low orbit it left for the moon) takes that out again (`StationHop.TurnedFurtherSeconds`, `LoopPathLaunch`). A start station that stands on a tilted or stretched orbit is no hop
(`TurnsUnevenly`).

**A coast flown longer or shorter on the map** (2026-12-25). Such a coast is one orbit read on two clocks: past the wait, or the cut, the ship is that much further along at a recorded instant. The map joins
equal orbits before it draws them, and drew both halves on the first one's clock, so past the wait the ship stood behind by the whole change (FFL-66: 186 km at the Mun's edge). `MoonBend.TryAddSegments` gives the second
half its own clock (`OrbitSegment.aimedClockSeconds`, as the tours do), which keeps the halves apart. `ACoastFlownLongerOrShorter_IsDrawnOnTheMapWhereTheShipIs` and the dry flight of FFL-66 hold it.

**Drawing.** `LoopPathTurn.Between(fromUT, before, untilUT, after)` changes the turn where a way goes over, and `PathWait` carries the ship round while the clock stands. A head placed for the time
after the wait is turned back into one flown at the game's time, so map lines, markers, Tracking Station and flight view ask the same `LoopTurnBack`. An orbit that begins where
the turn changes takes the later one (`LoopTurnBack.For(OrbitSegment)`): read as the earlier one, the map drew the last coast to a Kerbin station 100 to 290 km off.

**A launch that has left** keeps its launch time and its wait when the station's orbit reads differently, for routes by the
chain's base and for loops by the launches of the last build (`StationLaunchCommitment`, told from those still to come by the
build's clock, `ILaunchClock`). Only the later launches are found again, never before now. A ship that no longer meets the moved
station flies on to where the station would have been: it is not drawn across to it. Every load forgets a loop's launches and finds them again.
LP-13's first flight showed the fault: every jump in time moved the loaded station along its orbit, and a ship in the air with it.

**Loops of older saves** are timed from another first launch, so their chain of kept launches is keyed by it too (`StationLaunchCommitment.LoopChain`).
A loop keeps a launch in the air also when it lies before the floor of the new timing.

**Docked time.** The schedule takes no docked time out: the moon would go on under what is flown afterwards. A loop that goes on to a base on
the moon plays its time there in full, and stays timed to its station.

**Lines.** `meets its station round <moon>: [...] firstLaunch=...` (`meets <moon> by its station round <planet>` without one at the moon) and `is not timed to a station round a moon: <reason>`.

| Fixture | Before | Now |
|---|---|---|
| `minmus-station-recorded`, loop | missed Minmus' edge by 0.06 to 0.23 of its space | launches 1062057.7, 2139876.2, 3217694.6, waits 1325, 1295 and 1266 s, no step at the edge |
| `interbody-route-recorded`, Mun route | launch 96298494 | launches 87628487 and 87719622, each in its own window (87672398 and 87814081 before the approach was turned round, 2026-12-25) |

| `kerbin-station-mun-station` (made up), route | Kerbin and Mun stations not timed together | launches 133698.5, 164799.3, 195900.2, waits 542, 1083 and 1625 s |
| `mun-station-kerbin-station` (made up), route | the same | launches 241003.9, 379471.5, 517939.0, coasts 290, 580 and 871 s longer, burns 4 to 12 m/s |
| `kerbin-station-mun-station` and `mun-station-kerbin-station`, loops | their own interval, both stations missed | the route's launches |
| `kerbin-ground-station-mun-station` (made up), loop and route | missed the Mun station by 1,480 km (loop) and 440 km (route) | launches 225580.07 and 266635.1 of the route, waits 184 and 1037 s of the loop, both docks within 3 m |
| `kerbin-ground-minmus-station-base` (made up), loop and route | 0.4 spheres off at Minmus' edge, a jump of 615 km, launches 9798061.9, 19494679.7 | launches 1162340.3, 2241798.2, 3317543.7, waits at Minmus 23299, 81 and 9804 s, all exact but a step of up to 606 m where the wait ends |
| `kerbin-ground-two-stations-mun-station` (made up), loop | docks 124 to 1,800 km off, 7.5 to 8.2 spheres at the Mun's edge, jumps of up to 1,246 km | launches 162790.0, 208675.1, 252145.1, all three docks and the edge exact |
| the same, route | the second dock 87 to 1,346 km off, launches 380142.5, 660285.1, then 63476859.5 | the loop's launches |
| `minmus-base-kerbin-station-and-back` (made up), loop and route | its own interval, 1,430 to 1,490 km off at the dock and 41 spheres at Minmus' edge | launches 1146990.0, 2237062.1, 3288259.0, both docks, the landing and the edge exact, the path bent 21 to 36 degrees at the edge on the way back |
| `kerbin-station-minmus-base` (made up), loop and route | first launch 128290491, one every 4 years or more | launches 309767.7 and every 9 to 15 days after |
| `kerbin-station-mun-base` (made up), loop and route | every 138984 s | every 28231 s or a little more |

**Loops.** A loop between a planet's station and one round its moon keeps its trip when `ReadMoonMeeting` can take it (`MissionLoopUnitBuilder.MeetsBothRoundAMoon`);
any other loop that needs more than its two stations in place is read again without them, as before. A route to a base is timed to the station it starts at.
A landing on the moon between the two stations changes nothing: from a station round the planet by the Mun's ground to a station
round the Mun or the planet, or from one round the Mun by its ground to one round the planet.
A loop from a station round the planet to the moon and back to the same station (`kerbin-station-mun-ground-and-back`, `-mun-orbit-and-back`,
`kerbin-station-minmus-ground-and-back`) is a trip without a destination: `MissionTrip.LockFocus` holds the reading to that station at the return dock, and
the start and the return are read as the two ends round the planet. Launches 182708.4, 265230.4 and 347752.4, one flight after the other.
A route from that station to a base on the moon and back to it (`kerbin-station-mun-base-and-back`, `kerbin-station-minmus-base-and-back`) is read the
same way: launches 171850.3 and 243514.1 for the Mun (before 241342 and 380327), every 4.2e5 s for Minmus (before 4 years). A flight from
a station to a base below it and back (`mun-station-mun-base-and-back`, `kerbin-station-kerbin-base-and-back`) has no moon to time it: it leaves when that
station passes over the recorded ground (`SameStationLaunch`, 2026-12-25). On the clock of version 1.0.5 a route has no station in focus, as before.

**What a launch is late for** (`MetLaunch.LeftoverSeconds`). The station the flight docks with: the one round the moon, or the one its way home ends at
(`MoonMeeting.DocksAt`). It is 0 as launched. A ship whose station was moved after it left reads as late, and so is not drawn across to it.

**Not built.** Three stations round the planet on one way, two at the same height, or a second beside the one between two visits to the moon. Between two stations round
one moon with a landing in between. A base on a moon whose ground turns by itself after the station (Minmus).
The recorded dock of the Mun route was up to 1.2 km off until 2026-12-25: todo MOON-STATION-DOCK-OFF-WITH-AN-OLD-RECORDING.
