# Rung 3b: the catch-up hop of a supply route

Status: DESIGN 2026-12-23, nothing built. Lock plan step 7 (`plan-route-destination-lock.md`), sequence row R9,
task T2.7. Code read at 184005c8. Numbers marked [model] come from a scratch script (two-body sums, Kerbin mu
3.5316e12, radius 600 km); its inputs are the committed fixtures. The two questions of section 9 come before step C1.

Settled before this plan and not reopened: the four rungs and their order, at most +10% delta-v or 5 m/s (the larger),
the extra fuel charged to the route's source, recordings never edited, ghosts never touching the game, no money.


STATUS 2026-12-23: DESIGN ONLY, NOT STARTED. The numbers below (about 11 runs a Kerbin day become 1 to 3,
and only drifts up to about 13 degrees fit in a day) put the question back to the owner: build it, keep
rung 4, or draw the last approach only. Recommended: keep rung 4. No code before his answer.

STEP C1 BUILT, INERT (2026-12-23): `Missions/CatchUpHop.cs`, `CatchUpHopTests`. The fuel share and the lap limit are
inputs (default share 2% of the speed at P for both burns; the lap limit has no default); nothing calls it. Correction
to 4.1 from its cell: the tug's own lap (1956.29 s) is under B's, so 5 m/s needs n = 8 (T_p = 1950.33 s, 4.61 m/s), not
9, and its orbit is not round (e 0.0107), so the low side is 89.6 km. The numbers of 4.1 below are the old ones.

## 1. The rule, in player words

Station A and Station B share an orbit, or nearly. Your recorded ship flew from A to B when B was right there. Since
then B has drifted ahead or behind. The route ship now leaves A as recorded, makes one small burn into a slightly
lower or higher orbit, goes round a few times until B has come to the right place, makes a second small burn back, and
docks as recorded. The extra fuel comes out of Station A. When B has drifted too far for a small burn, the ship flies
as today: on time at B, drawn leaving from where A was in the recording (rung 4).

What it costs the player is mostly TIME, not fuel: the ship circles for hours, and the next run cannot leave before.

## 2. The idea

Rung 2 already adds n whole laps of a coast, `n * T_c`, and moves the arrival by that much. On one shared orbit
`T_c` is B's own lap, so its laps move nothing (`DirectCoastRefusal.LapsDoNotHelp`, `StationLadderDirectCoast.cs`).
Rung 3b flies the same n laps with a slightly different lap, `T_p`. With `e` the seconds the ship is late at B on this
launch (`MissionRelaunchSchedule.LadderStrictError`, positive = late):

    e + n * T_p = m * T_B,   so   T_p = (m * T_B - e) / n,   m the whole number that keeps T_p nearest T_c

Both burns are at ONE point P of the recorded flight, along the velocity. After n laps the ship is at P again, and the
second burn gives it back its recorded velocity, so everything after P is the recording, `n * T_p` later: the approach,
the docking, the fuel of the flight itself. No transfer is solved and no leg after P is changed.

    a_p = (mu * (T_p / 2 pi)^2)^(1/3),   v_p = sqrt(mu * (2 / r_P - 1 / a_p)),   cost = 2 * |v_p - v_P|

Because T_p is not tied to whole seconds, B is met exactly (error 0), not within 3 degrees as on rungs 1 and 2.

## 3. The sums [model]

Circular 100 km orbit: lap 1958.1 s, 2246 m/s, 1 degree = 12.2 km = 5.44 s. Cost of both burns, B ahead (B behind is
the same or a little less):

| Drift | 1 lap | 2 laps | 5 laps | 15 laps | 22 laps (2 Kd) | 30 laps | Laps needed at 5 m/s |
|---|---|---|---|---|---|---|---|
| 1 deg, 12 km | 4.2 m/s | 2.1 | 0.8 | 0.3 | 0.2 | 0.1 | 1 (0.09 Kd), but rung 1 covers it |
| 10 deg, 122 km | 42.8 | 21.1 | 8.4 | 2.8 | 1.9 | 1.4 | 9 (0.8 Kd) |
| 50 deg, 611 km | 242 (below ground) | 112 (34 km) | 42.8 | 14.0 | 9.5 | 7.0 | 42 (3.8 Kd) |
| 180 deg | 504 (going up) | 300 | 136 | 48 | 33 | 24.5 | 150 (13.6 Kd) |

Up to 3 degrees rung 1 docks already. How much of the circle 3b can repair:

| Limit | 11 laps (1 Kd) | 22 laps (2 Kd) | 30 laps (2.7 Kd) |
|---|---|---|---|
| 5 m/s | 13 deg either way, 7% of all positions | 26 deg, 15% | 36 deg, 20% |
| 10 m/s (a leg that burned 100 m/s) | 26 deg, 15% | 52 deg, 29% | 72 deg, 40% |

Fuel is never what hurts: the fixtures' tug (1.60 t, RCS at 240 s) needs 0.85 units of MonoPropellant for 5 m/s.
Height is no limit either at 5 m/s: the low side of the orbit drops 3.1 km.

**What it does to deliveries.** On rung 4 the route of `bdock-redock-transfer-recorded` leaves every lap, 11 runs a
Kerbin day. Ten degrees out, a 3b run lasts 0.82 Kd: about 1.1 runs a day. At 26 degrees, less than one in two days.
**How long it helps.** That pair drifts 0.31 s a lap (`RouteStationLadderFixtureTests`: T 1956.82 and 1957.13): out of
rung 1 after about 5 Kd, out of a 22-lap 3b after about 42 Kd, back in step after about 570 Kd. So 3b keeps such a route
right for its first weeks, not for good. One phasing burn by the player on either station resets it.

## 4. Three traced scenarios [model on fixture inputs]

**4.1 One orbit, a short hop: `bdock-redock-transfer-recorded`, the case 3b is for.** The tug leaves A at 471.57 and
docks at B 80 m away at 633.95 (recording `1902b5ea`).
1. Today: B 10 degrees ahead, launch grid 4385.25 + k * 1956.82 (cell). `e` = +54.4 s, tolerance 16.3 s: no rung 1. No
   coast, so no rung 2. Rung 4: the ship appears where A was, 122 km from live A.
2. The recording has NO on-rails segment in this hop, it was flown at 1x: `FromDirect` answers `NoRailsCoast`. A 3b that
   needs a recorded rails coast would never run on the case it is for. The RCS is quiet from 502.03 to 564.83.
   P is the middle, 533.43.
3. Speed at P: a conic through the first and last body-fixed point of that stretch misses the 275 points between by at
   most 0.68 m; lap 1956.3 s.
4. n = 9 fits 5 m/s: T_p = 1951.09 s, 4.64 m/s in all, low side 96.9 km, 0.79 units of MonoPropellant.
5. Launch 4385.25, first burn 4447.1, second burn 22006.9, dock at live B 22107.4. Next launch at 23953.45, ten laps later.
6. B 50 degrees ahead: 42 laps at 5 m/s, over any limit of section 9. Rung 4. B 180 degrees away: 150 laps. Rung 4.

**4.2 Different orbits, a coast of whole laps: `station-phasing-recorded`.** Coast 3067.13 to 7788.39, SMA 692186, lap
1925.4 s against B's 1894.1 s: each free lap moves the arrival by 31.3 s, 6 degrees, and each lap waited at A by 63 s. With
B 1, 10, 50 or 180 degrees out, rungs 1 and 2 always find a launch in the 2 Kd cap (at 180 degrees: wait 15 A laps, n = 0,
3.0 s off). 3b is not asked. It could dock a little sooner on some launches (at -54 degrees 7 laps and 7.2 m/s
against waiting 4 laps and one free lap: no gain).

**4.3 Different orbits, a direct hop: `station-direct-recorded`.** Coast 1152.47 to 2022.99, 0.45 of a lap, SMA 692187.
Same answer as 4.2 by the same sum: B -54 degrees is lane LSD-12, one free lap. 3b is not asked.

The same sum gives LSD-12's one extra lap, which its headless cells pin, so the model agrees with the scheduler there.

**Who needs 3b.** Pairs with no useful coast whose orbits are close: a lap changes by 4.2 s per km of orbit size, and
the 2 Kd cap holds 22 launches. Laps 10 s apart (2.4 km): the cap sweeps 40 degrees, rung 1 finds a launch from 13% of
all positions, 3b with 22 laps makes that about 26%; such a pair comes round by itself every 18 Kd. Laps 63 s apart (15 km, 4.2's
pair) with a coast: nothing left to fix.

## 5. When it applies

Asked only on a ladder route (`StationLadder.TryApplyLadderRoles`: both stations locked, one body, nothing else timed),
only when `LadderScan` finds no launch of rungs 1 and 2 in `[due, due + cap]` (with later waits: when `LadderTrySearch`
comes back `OnDestinationGrid`), before rung 4.

**Order.** Rungs 1 and 2 first because they are free and the closest to the flown flight. A launch that could mix free laps and
bent laps needs no rule of its own: every one of the n laps is bent and T_p is taken nearest T_c, so a pair the free
laps nearly fix costs nearly nothing. Among 3b launches: smallest `launch + n * T_p`, then the fewest laps, then the
least fuel, the same comparison as `StationLadder.IsPreferred`. That means the fewest laps the fuel limit allows: more fuel for
fewer laps, up to the ruled limit and never past it. A pair on one orbit has the same `e` on every launch, so the
first launch wins and the scan is short (22 launches * 30 laps * 2 values of m).

**The delta-v limit.** `max(5 m/s, 10% of what the leg burned)`, the leg being undock at A to dock at B. What it burned
is read back from its propellant (section 7): 22.4 m/s for 4.1 (limit 5), 95.8 and 90.9 for 4.2 and 4.3 (limits 9.6 and
9.1). That counts attitude and docking thrust too, so it is a little generous; the orbit change alone is not what the
player paid. Unread propellant: 5 m/s.

**Where P is.** In this order, between the undock and the start of the station approach (its ramp and hand-over must be
after P, `StationApproachPlanBuilder`), never within 5 s of a burn, a dock or an undock:
1. A recorded coast on rails: the hold instant `ChooseHeldSegment` picks today (the coast's middle). A coast with whole
   recorded laps keeps them; the bent laps are added at the middle of its last lap.
2. Else the longest stretch with no engine and no RCS firing (`PartEvent` types 5 to 7 and 18 to 20), at least 20 s long,
   above the atmosphere, at its middle. Its conic is fitted to two recorded body-fixed positions (the section's frames,
   or its body-fixed shadow when it is Relative), checked against the points between (refuse over 5 m). Recorded point velocities are not
   trusted for it: their frame depends on altitude and packing (`OrbitReseed.IsRecordedVelocityInRotatingFrame`).

**Direct hops with no full lap** need nothing more: the n laps are all added, at P, as LSD-12's are.

**Refusals**, each a name on the ladder's build line, then rung 4: `NoQuietStretch`, `PeriapsisTooLow`,
`ApoapsisLeavesSphere`, `CrossesMoon` (all three from `StationLadderCoast.JudgeWholeOrbit` on the bent orbit; when
one way round is too low the other way, 360 - drift, is tried), `TooManyLaps`, `TooMuchFuel`, `ConicMisfit`, `NoEngineData`,
`SourceHasNoTank` (section 9, Q2), `KscStart`.

**Round trip A to B to A.** Arriving at B `n * T_p` later puts A off by `e` at the return dock, and on a shared orbit no
wait closes it. First version: B is met, the return dock is drawn as recorded, what rung 4 does today (`WaitChoice.Within`
false). A second hop on the way back would have to share the one limit, so each would reach half as far.
**A to B to C.** C stays strict: the docked laps at B are searched after the hop with the added seconds as the first
leg (`StationLadder.ToLaterWaitPlan`, `firstLegSeconds`, on the start station's grid).

## 6. The schedule and the drawing

**Schedule.** `LadderLaunch` gets rung 3 and a `CatchUpHop { AtUT, Laps, LapSeconds, DeltaV, Fuel }`; `Laps` of the coast
stays 0. The added seconds go everywhere rung 2's go: `LadderLapSeconds`, `LadderSpacingAfter`, `LadderEventShiftSeconds`,
`LadderExtraSeconds` ("arrives ... later" and the dock instant of `RouteLoopClock.TryGetDockInstant`). `WaitPlanSolver`
does not learn a new kind of place: its places are whole steps of a fixed length or free seconds, and this one is neither.
The ladder solves the hop first and hands the later waits their first-leg seconds. `WaitKind` is unchanged.

**Clock.** `LaunchTimingEntry.Inserts` gets one `LoopInsert` with `Holds = true`, `AtUT = P`, `Seconds = n * T_p`,
`LapSeconds = T_p` and one new field, `Orbit`, the bent conic. `RemoveInsertsFromPhase` already keeps the loop clock at P
and counts the lead. Unset on every insert of today, so nothing else moves.

**Placing the ship.** Today a held ship stands at `loop time + lead` on its RECORDED segment
(`GhostPlaybackLogic.ComputeUnitMemberCoastLeadSeconds`, `LoopTurnBack.OrbitUT`), and a member on points stays put
(`TryFindFlownOrbitAt`). 3b needs the bent conic at the same lead, for a member on points too. One new question beside it,
`TryGetHopOrbit(unit, member, now, loopUT, out segment, out orbitUT)`, true only inside such an insert and only for the
ship that flies the leg (and debris on its clock). Asked where the lead is asked today:

| Scene | Site | Change |
|---|---|---|
| Flight | `ParsekFlightGhostPositioner.Orbit.cs` and `.WorldPosition.cs`, the re-apply record in `ParsekFlight.cs` | place on the hop's conic; a member on points is routed to the orbit path while it holds |
| Map, Tracking Station | `GhostMapPresence.ResolveEffectiveMapOrbitSegments`, the resolver re-aim swaps its conics in | return a list with the segment over P replaced by the bent one (or one added over P for a leg on points); `windowIndex` carries the cycle and in / out, so `ShadowRenderDriver`'s chain cache rebuilds at both burns |
| Map icon and bounds | `ResolveMapLoopEpochShift`, `WidenCoastHoldBounds` | unchanged rule, the hop's segment is the one asked |
| Space Center | `ParsekKSC.Playback.cs`, `TryFindFlownOrbitAt` | the hop's conic; the 25 km cull hides it there anyway |

Reused from re-aim: the per-window segment list, its "another list reference means other geometry" contract and the cache
key. Not reused: `ReaimPlaybackResolver` itself (its windows, transfer search and heliocentric check have no part here).

**No jump at either burn.** The conic is built through the point drawn at P, so the position is the same before, at lead 0,
at lead `n * T_p` and after. Fixture 4.1: the conic misses a drawn point by up to 0.68 m mid-stretch; building it from P's own drawn
position and the fitted velocity makes the miss at P zero. Attitude: held against velocity and radial from P on, so it
too comes back after whole laps. The step in velocity is about 2.5 m/s.

**What the player sees.** The ship leaves live A, drifts, and starts to circle a few km above or below its old orbit. The
map ellipse changes by up to 6 km on one side at P (hard to see at map scale) and back again. No engine lights: at P
nothing was firing in the recording, and lighting one would be made up. Station A's own recorded piece, if it is still
drawn at P, is hidden for the hold: rung 2 lets it step back at the end, but these laps are not A's.

## 7. Fuel

**What the recordings really hold** [read, and checked on the fixtures]:

| Needed | Where it is | State |
|---|---|---|
| Propellant burned on the leg | `Recording.StartResources` / `EndResources` (`RESOURCE_MANIFEST`) | there: 79.36 to 75.56 MonoPropellant on 4.1. A leg docks nowhere between, so no cargo mixes in |
| Dry mass | `mass` of each PART in the leg's `_vessel.craft` (`VesselSnapshotOps`) | there: 14 parts, 0.535 t |
| Resource mass | the manifest times the density in `PartResourceLibrary` | the density is the game's, not the recording's |
| Isp and propellants | NOT in a recording or a snapshot (only the module's name, `ModuleRCSFX`) | read from the part prefab, as `GhostCommNetManager` derives antennas |
| Which engine | `PartEvent` of the leg: the parts that fired | there |
| Delta-v from the game (`DELTAV` node, `DeltaVSnapshot`) | `Unknown` on every leg read here | not used; documented as display data only |

**The sum.** `v_e` = Isp in vacuum * 9.80665, over the parts that fired, weighted by burned mass when there is more than
one kind. `m0` = dry mass plus the manifest at the start of the leg. Leg delta-v = `v_e * ln(m0 / (m0 - burned))`. Extra
propellant = `m0 * (1 - exp(-cost / v_e))`, split in the ratio the leg burned. 5 m/s: 0.85 units; 9.6 m/s: 1.63 units.
A part or engine that does not resolve: `NoEngineData`, rung 4, never a guess.

**The charge.** Transit fuel is free on a docked origin today (`RouteBuilder.BuildRouteCostManifests`); this is the
one exception, by the ruling. `Route.CostManifest` stays the recipe and is never changed. One function,
`RouteCatchUpFuel.CostFor(route, cycle)`, returns the recipe plus that launch's fuel; the gate
(`LiveRouteRuntimeEnvironment.OriginHasCargo`), the debit (`RouteOriginDebitPlanner.PrepareDebit(route, probe)` from
`ApplyOriginDebit`) and the row all read it, so they cannot disagree. A cargo that is the same propellant simply adds up.
**When.** With the cargo, at the recorded dock (the loop path charges there, `RouteOrchestrator.EmitLoopCycle`). A source
short of it holds the run like any short cargo and the existing Status text names the resource. No new wording.
**The row.** `RouteCargoDebited` keeps the total it took; a sparse node beside it names the part that was catch-up fuel.
**Free origins.** A Space Center start is never a ladder route (its launch pad times it), so 3b does not reach it, and it
is not charged anyway (`EmitDispatchDebit` returns early). Harvest and pickup starts have no source vessel to charge: refused.

## 8. Saves, loads, commitment

- One sparse child per launch beside the ladder keys: `CATCH_UP_HOP { of = base|next, at, laps, lap, dv, FUEL {..} }`
  (`RouteCodec`, next to `LADDER_WAIT`). Additive, no format bump. The conic is rebuilt from the recording, `at` and
  `lap`. An older build ignores the node: `ladderBaseLaps` is 0, so it draws that run as recorded.
- Fuel is saved with the launch, so a changed part mod never changes what an announced run costs.
- A run under way keeps n, T_p and fuel, whatever B does. If P is gone after a trim: one Warn, drawn as recorded, no fuel charged.
- An announced run keeps its launch and n. B's bias moved a little: T_p is solved again and the fuel with it. When that
  passes a limit, the launch is let go as rung 2's is (`LadderEvaluatePin`). `LadderEvaluatePin` and
  `LadderTryKeepLaunched` list rungs 1, 2 and 4 by hand; both must learn 3.
- Pure function of the readings, `due`, the recording, and the part facts, which are read once per build and
  sit in the unit's signature. The source's tank AMOUNTS are never an input: they change every tick.
- Rewind and revert need nothing new: the tanks come back with the loaded save, and the fuel is in the same row as the
  cargo, which is kept or retired whole (`RouteEventRetire.IsPhysicalRouteMutation` reads its manifest).

## 9. Questions only the owner can answer

**Q1. How long may a catch-up take?** While the ship circles, the route delivers nothing. Today (rung 4) it delivers every lap
but looks wrong at A.
- (a) Up to 1 Kerbin day: repairs B up to 13 degrees out; about one delivery a day at worst. **Recommended**: it covers the
  first 20 Kerbin days of section 3's drift and never makes a route look dead.
- (b) Up to 2 Kerbin days: up to 26 degrees, one delivery in two days at worst.
- (c) Up to 30 laps, as free laps are: 36 degrees, one delivery in about three days.
- (d) No catch-up hop: keep today's look, deliveries stay frequent. Nothing in this plan is built.

**Q2. Station A has no tank for the ship's fuel (an ore depot, say). What then?** Station A has none in the three
fixtures read here, and many small depots will not.
- (a) No catch-up, the route flies as today. **Recommended**: it follows "charged to the source" to the letter.
- (b) Catch up anyway and charge nothing.
- (c) The route holds until A gets a tank and fuel.

An EMPTY tank holds the run in all three, as short cargo does. (The lock plan's flight-time limit of 20% of the
coast was a proposal; no phasing lap fits it, and Q1 replaces it.)

## 10. Build steps

Each is one commit, inert until C6 (`StationLadder.CatchUpHopEnabled = false`). Sizes are code + tests.

| Step | What | Files | Tests | Size |
|---|---|---|---|---|
| C1 | The sum: P, the conic at P, T_p, cost, refusals. Pure | new `Missions/CatchUpHop.cs`; `StationLadderDirectCoast.cs` (share `JudgeWholeOrbit`, `ChooseHeldSegment`) | the table of section 3; both directions; too low one way; 4.1's conic under 1 m from the fixture | 400 + 400 |
| C2 | The fuel: mass, Isp, burned, leg delta-v, limit, split. Pure over a facts seam | new `Logistics/RouteCatchUpFuel.cs`, live part facts beside the CommNet reader | the three fixtures' numbers; two engine kinds; unknown part refuses | 350 + 300 |
| C3 | Rung 3 in the ladder, spacing, event shift, pins, save node, signature, log line | `MissionRelaunchSchedule.Ladder.cs`, `StationLadder.cs`, `StationLadderWaits.cs`, `MissionLoopUnitBuilder.cs`, `RouteCodec*.cs`, `RouteLadderChain.cs`, `Mission.cs`, `Route.cs` | switch off = byte-identical chains; one long tick = many short; cold load mid-hop; drift while announced; 1.0.5 save | 500 + 600 |
| C4 | Drawing in flight, map, Tracking Station, Space Center | `GhostPlaybackLogic.LaunchInserts.cs` / `.CoastLead.cs`, `GhostMapPresence.OrbitLines.cs` / `.CoastHold.cs`, `ParsekFlightGhostPositioner.*`, `ParsekKSC.Playback.cs`, `ShadowRenderDriver.cs` | position equal at both burns to 1 mm in every scene's reader; a leg on points and one on rails; the map list and cache key change twice a run | 450 + 450 |
| C5 | The charge: gate, debit, row, history | `LiveRouteRuntimeEnvironment.cs`, `RouteOrchestrator.Debits.cs`, `RouteOriginDebitPlanner.cs`, `RouteEvent.cs` | fuel same as cargo; short holds; held run charges nothing; a retired row takes its fuel along; warp catch-up charges each run its own | 250 + 350 |
| C6 | Fixture, lanes, switch on, docs, CHANGELOG | new builder in `harness/tools/`, two specs | headless numbers of the lanes, as `RouteStationLadderDirectLaneTests` | 50 + 500 |

**Fixture.** `bdock-redock-transfer-recorded` with MonoPropellant put on Station A in `persistent.sfs`, by a builder like
`build_depot_route_ground_stop_derived.py` (its Station A holds Ore and charge only). To check first: that KSP keeps a
resource written onto a part that has none in its config (else add a tank part), and that the route's own-parts scope
(`RouteEndpointPartScope`) counts it.
**Lanes** (next free ids, check the open PRs). `route-catch-up-hop`: B put 8 degrees ahead with `SetVesselOrbit op=phase`
(7 laps, 4.8 m/s), rung 3, both burns seen in flight and on the map with no `icon-jump`, `dock reached`, A's
MonoPropellant down by the pinned amount, a save and cold load mid-hop. `route-catch-up-short`: the same with A's tank
empty: held, nothing delivered, filled, delivered. LSD-7 (B 30 degrees out, rung 4) must stay as it is under Q1 (a) and (b).

## 11. Risks, and what is left to 3a

- **Worth.** On a shared orbit 3b repairs 7 to 20% of drift positions (rung 1's 2% included) and costs the route most of its deliveries while it does. Biggest risk
  of the step: a player reads "one run a day" as a broken route. The Next cell and "arrives ... later" do tell it.
- A leg on points drawn on an orbit is new in the flight scene (C4). A section anchored to Station A's recorded
  piece plays on after P; it must turn with the added seconds as rung 2's does (LOOP-KNOB-RECORDED-RELATIVE-ANCHOR-UNSHIFTED).
  4.1 is exactly that shape, so C4's first cell is that section after a hop.
- At P the ship is tens of metres from live A. The first bent lap parts them slowly; the ship and A may overlap on screen for minutes.
- A long hop at high warp: both burns can fall inside one frame. Placement is a function of the clock, so nothing accumulates.
- Tank capacity read for `SourceHasNoTank` is live: docking a tank to A turns 3b on at the next build. Intended; announced
  launches stay.
- Isp comes from the installed part, so a mod can change the cost of future runs, never of announced ones.
- **3a does not fill the gap.** A new transfer inside one lap must make up the same seconds in less time: 10 degrees in one
  lap is 43 m/s. On a shared orbit nothing within the ruled limit beats 3b, so beyond it rung 4 stays the answer until
  the player re-phases a station. 3a is for stations on DIFFERENT orbits whose transfer misses, where rungs 1 and 2 already
  find a launch in every case traced here (4.2, 4.3); measure that need before designing 3a.
- Not covered: stations round different bodies, looped missions that are not routes, a second hop on the way back.
