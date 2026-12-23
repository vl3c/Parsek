# A route ship circles until Station B is in place

Status: OWNER RULING 2026-12-23 11:31Z (card, "Yes, extra fuel up to 2%"): every supply route between two stations
round one body flies this way. Task T2.7, sequence row R9. It replaces, for such routes, the rulings of 2026-12-19
"lookahead, else fly at once" (R-1) and "at most +10% or 5 m/s", and it makes rung 4 a last resort. The first design
of this file (a small hop for stations on nearly one orbit) is in the git history (cb1cf05a); its fuel section is
carried over below. Steps G1 to G3 are built, with the switch `StationLadder.CirclingEnabled` off; G4 to G6 are open.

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
| G4 | The fuel charge (section 5) | `Logistics/RouteCirclingFuel.cs`, debit planner, gate, event row |
| G5 | Switch on, re-pin the headless numbers of the route lanes, docs, CHANGELOG | |
| G6 | Lanes: higher, lower, stretched, tilted, almost equal; save and load while circling; warp over the whole wait | |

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

Not built. It waits for PR 3557 (a stop is filled until it is full and the origin pays for each stop when the ship arrives
there); agreed with that work on 2026-12-23.

Only a lap with a cost is charged; the recorded flight's own fuel stays free, as today. `v_e` = vacuum Isp (from the
installed part) * 9.80665 over the parts that fired on the leg, `m0` = dry mass of the leg's snapshot plus its start
manifest, extra propellant = `m0 * (1 - exp(-cost / v_e))`, split as the leg burned it.

- Paid once a run, at its first dock, beside the origin's first share. A run that is held pays nothing.
- Never in `Route.CostManifest` and never in a row's resource manifest: it has an optional key of its own on the row, which
  the readers of the manifests skip and a retired row takes along.
- The gate counts it: `LiveRouteRuntimeEnvironment.OriginHasCargo` adds it to what the first stop asks of the origin, and
  the escrow reserves it. A source short of it holds the run like short cargo.
- A source with no tank for that resource, or an engine that does not resolve: the ship flies on what it had aboard and
  nothing is charged (as the recorded fuel is not).

## 6. Saves and commitment

One sparse child per launch beside the ladder keys: `CIRCLE { of = base|next, at, laps, lap, dv }`, additive, no format
bump; the orbit is rebuilt from the recording, `at` and `lap`. A run under way keeps its numbers whatever B does. An
announced run keeps its launch and laps; when B's reading moves a little T_p and P are solved again; past a limit it is
let go, as rung 2's is. P gone after a trim: one Warn, drawn as recorded.

## 7. Left out here

The way back and the hop from B to C keep their own waits (docked laps at B, owner ruling 2026-12-20; coast laps). On the
recorded round trip that wait can be long, as it already was: 23 laps of B where B is 10 degrees on, 807 where it is 180.
A next step is to let the way back circle too, by the same sums from its own undock.
Stations round different bodies, landed endpoints and looped missions that are not routes are not touched.
