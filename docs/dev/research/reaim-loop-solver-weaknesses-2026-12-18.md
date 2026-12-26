# Mission looping and route path solving: weaknesses and resources (2026-12-18)

Read-only research on main b8ede33 plus commit 2352101 (PR #3308), asked for by the owner on 2026-12-18.
Nothing in the repo was changed. "By code read" means I read the member named; "by doc" means
the claim comes from a design doc or todo entry and I did not re-derive it; "arithmetic" means
I computed it from stock orbital periods and it was not seen in a game.

## Summary

1. Every re-aimed interplanetary loop still jumps about one SOI radius at both SOI edges, and
   the recorded escape leaves the launch planet in the recorded direction, not the direction
   the new transfer needs (W1). This is the largest visible fault and it is in every window.
2. A mission longer than its synodic period launches only every Nth window: Dres 2, Jool 3,
   Eeloo 5 (W2). For a supply route that is 1/N of the possible deliveries.
3. A set of ordinary flight shapes loop un-aimed: a launch from a moon to another planet
   (a Minmus fuel base to Duna), a large mid-course burn, a fast (hyperbolic) transfer, a
   gravity assist (W3).
4. The waits are planned by separate planners in a fixed order, not as the one up-front
   schedule ruling O10 asks for; several mixed shapes fail closed because no single hold
   covers them (W4).
5. The solver itself (single-revolution Newton, plane taken from the two endpoints, linear
   scans with fixed horizons) is the cause of the two measured Moho / Eeloo defects and of
   several smaller ones (W5, W6, W7, W11).

Recommended next steps, in order: (a) build steps 1 to 3 of the fixed v-infinity plan as
written; (b) a departure restitch that mirrors the existing S4 arrival restitch, plus Lambert
endpoints on the SOI shells, for W1; (c) a design pass for O10 as a periodic scheduling
problem (W4) before more single-purpose holds are added; (d) admit the moon-launch shape in
the classifier (W3a); (e) decide whether W2 (self-overlap, a large map-render build) is in
1.0.6 or later. Items (a), (c) design and (d) need no new mathematics; (b) is textbook
patched-conic work.

## Status 2026-12-20

Every weakness below is 1.0.6 work by the owner's word of 2026-12-20; the order of what is still open is
`docs/dev/plans/plan-one-launch-planner.md` section 4 (since 2026-12-23), and the state of each step is
in the table of `docs/dev/done/plans/plan-1-0-6-loops-and-routes-sequence.md`, track S. Where each stood on 2026-12-20:

- W1: orbit arrivals done (#3315); looped landings mostly done (#3324, #3333, #3335, #3340, #3348,
  #3350, #3352, #3354, #3355, #3357), dropped stages turning with the ship in PR #3358, the rest of
  the landing build plan open (step S2); the departure restitch designed and measured, not built (S3,
  `docs/dev/plans/plan-reaim-departure-restitch.md`).
- W2: ruled 2026-12-20, build the overlapping copies in 1.0.6 (every window); step S7.
- W3: open. W3a, the moon launch, is designed and measured (2026-12-22,
  `docs/dev/plans/plan-reaim-moon-launch.md`, todo REAIM-MOON-LAUNCH), not built. W3g is read and
  tested (2026-12-22): aerocapture and direct entry ARE aimed; the jump of an aerocapture at the
  target's edge is fixed 2026-12-23 (todo REAIM-AEROCAPTURE-ARRIVAL-JUMP), its flight owed. The fly-by set is in `FLYBY-SEAM-CENSUS-MISSES-JUMPS`.
  W3b, W3c and W3d: `docs/dev/plans/plan-reaim-two-arc-trips.md`, its steps 1 to 3 built 2026-12-23 (a hard burn round the Sun on a
  flight that ends in orbit).
- W4: open, one design pass with the supply route waits (S6, routes R7).
- W5: done, #3308 (20 of 20 Moho and Eeloo windows on the planet).
- W6: CLOSED 2026-12-22 by measurement (S8): the solver loses no window. On all 42 stock planet pairs at
  1, 2.5 and 10 times scale, 237,006 solves, none refused and none different from an independent
  solver; seven fixtures take the recorded time of flight in every window 0 to 200. No Gooding or
  Izzo port (`docs/dev/plans/plan-reaim-transfer-plane.md` section 3, `BrokenPlaneTransferTests`).
- W7: DESIGNED and measured 2026-12-22 (S8), not built: two arcs with one small corner in mid-course.
  Same plan, todo REAIM-TRANSFER-PLANE-KINK.
- W8: open (S9). W9: the supply route station ladder (routes track).
- W10: the route warp catch-up (routes step R5). W11: done, 2026-12-22 (S10).
- W12: built 2026-12-23 for new loops (S10); supply routes and older loops still drift. W13: open (S11).

---

## Weaknesses, highest player impact first

### W1. The re-aimed transfer is spliced centre to centre, and the escape is not turned

- What: re-aim replaces only the heliocentric leg, solved from the launch planet's CENTRE to
  the target's CENTRE, and replays the recorded escape and capture hyperbolas as recorded.
  The player sees the icon and its line jump about one SOI radius when the ghost leaves the
  launch planet and again when it enters the target (about 84,000 km at Kerbin), and the
  escape path inside the launch SOI points where the original flight left, not where the new
  transfer goes.
- Evidence: `ReaimTransferSynthesizer.TrySynthesizeTransfer` (r1 =
  `launchBody.orbit.getRelativePositionAtUT(departureUT)`, r2 the target's, by code read).
  `ReaimSegmentAssembler.RotateLanForParkRephase` is called only for a heliocentric park and
  for the S4 arrival chain of a landing profile (grep, three production call sites), so on
  the direct path nothing turns the launch-side conics. Root-cause write-up:
  `docs/dev/done/reaim-map-render-overview.md` "Stream D" and the 2026-06-15 entry in
  `docs/dev/done/todo-and-known-bugs-v10.md` (96 percent of the jump is centre versus SOI
  edge, 4 percent orientation, measured on one Duna window). The fix was deferred as
  "option 3" in `docs/dev/done/plans/reaim-interplanetary-transfers.md` section 4.
  Arithmetic, not measured: Kerbin turns about 48.5 degrees round the Sun per Duna synodic
  period beyond whole years, so the recorded escape direction is that much further off the
  needed one at each later window. The self-overlap design quotes the same 48.5 degrees per
  window for the heliocentric park.
- How often: every re-aimed loop and every interplanetary route, every window. Seen when the
  player watches the map near either planet or follows the ghost through the SOI edge.
- Status against rulings: the ruling accepts stitching at the SOI edge and a moving entry
  point. It does not require the centre-to-centre jump. An orbit-only arrival keeps its seam
  by design (S4 restitch is for landings only).
- Status 2026-12-19: the arrival side is built for orbit arrivals (the SOI-shell solve and the
  turned arrival chain, todo REAIM-SOI-EDGE-ARRIVAL-JUMP); landings and the departure side are
  not.
- Candidates:
  - Departure restitch, the mirror of `ArrivalRestitch`: turn the launch-body parking orbit
    and escape about the spin axis so the escape asymptote's in-plane bearing matches the
    Lambert v-infinity, and move the launch by angle / spin rate so the body-fixed ascent
    still meets it. KSP bodies have no axial tilt, so this is exact, the same argument as
    S4. It replaces "snap to whole sidereal days" by "snap to the day fraction that points
    the escape the right way". Own code, no new solver.
  - Lambert endpoints on the SOI shells: solve from the escape's SOI-exit point to the
    capture's SOI-entry point instead of the centres, with two or three fixed-point passes
    (solve, read v-infinity, move the endpoints, solve again). Textbook patched conics:
    Curtis, "Orbital Mechanics for Engineering Students", chapter 8; Vallado, "Fundamentals
    of Astrodynamics and Applications", chapter 12; Battin, "An Introduction to the
    Mathematics and Methods of Astrodynamics", chapter 9. An earlier pass that trimmed the
    drawn leg at the SOI exit without moving the solve was reverted (comment in
    `ReaimPlaybackResolver`), so the solve has to move, not only the drawing.
  - B-plane targeting for the arrival side if the entry point should be chosen (Kizner 1961;
    Sergeyevsky and Snyder, JPL "Interplanetary Mission Design Handbook"; GMAT's B-plane
    targets, Apache-2.0, portable with its notice or rewritten from the handbook).
  - MechJeb's interplanetary planner refines a zero-SOI solution the same way; it lies
    outside MechJebLib and is GPL-3.0, so idea only.
- Size: medium for the departure restitch (pure maths plus the pad-align change), large for
  shell endpoints (touches the leg bounds the render reads). Both need flights (V10 to V13A
  arrival lanes must not move; a new lane reads the launch-side seam census).

### W2. A mission longer than its window launches every Nth window

- What: the loop cadence is the smallest whole number of synodic periods that holds the
  recorded span, and the loop is single-instance. The player sees a looped Eeloo mission
  launch every fifth window and wait years between launches; a route delivers at that rate.
- Evidence: `ReaimWindowPlanner.Plan` (`cadence = max(1, ceil(span / synodic)) * synodic`, by
  code read). `docs/dev/done/plans/reaim-self-overlap-scheduling-design.md`: Increment 1
  shipped, Increment 2 (overlapping instances, one per window) was never built because the
  per-instance map presence has no per-frame body-change refresh. The fixed v-infinity plan
  measured Moho at 1 period and Eeloo at 5.
- How often: arithmetic from stock periods and Hohmann times for a one-way trip: Eve 1,
  Duna 1, Moho 1, Dres 2, Jool 3, Eeloo 5. Any round trip that waits for the return window
  is at least 2. So every outer-planet route and every round-trip mission.
- Candidates: no new mathematics. It is the Increment 2 build: overlap gate at the synodic
  period, resolver keyed by (member, window), a body-transition refresh for overlap
  instances. The schedule side is plain interval scheduling.
- Size: large (shared map-render path). Needs flights in all three scenes.

### W3. Flight shapes that loop un-aimed

The refusal reasons of `ReaimClassifier.Classify` and the synthesizer guards, by code read.
The player sees "this mission loops un-aimed": the transfer replays where the target was.

- W3a. Launch from a moon to another planet (Mun or Minmus base to Duna). The first ancestor
  segment is the planet, the "target" then resolves to the Sun, and the single-hop guard
  refuses it ("not a direct child of the common ancestor"). By code read; I found no test or
  lane for this shape, so the exact reason string is unverified. Common for late-career play
  and the natural shape of a mining-base supply route. Candidate: classify in the frame of
  the two planets (the climb out of the launch moon belongs to the replayed launch side) and
  add the launch moon's phase as one more periodic constraint for W4. No new solver.
  Medium; needs a recorded fixture and a lane.
  CHECKED 2026-12-22 (`ReaimMoonLaunchTests`): the reason is `target 'Sun' is not a direct child of
  the common ancestor 'Kerbin' (deep/multi-hop, deferred)`. With a kept Kerbin parking orbit the
  commit cuts the flight there and the loop IS aimed, but the moon's place and the pad are off.
- W3b. A mid-course burn that changes the semi-major axis by more than 5 percent, a
  heliocentric park that is not near-circular and co-orbital for at least one whole
  revolution, or a park of more than one kept revolution ("transfer departs from a
  heliocentric parking orbit or mid-course correction (deferred)"). Lane V17M measured the
  park case missing by 0.87 of a revolution. Candidate: model the trip as two Lambert arcs
  joined at the recorded burn (the "one deep-space manoeuvre" leg model of Vinko and Izzo,
  "Global optimisation heuristics and test problems for preliminary spacecraft trajectory
  design", ESA ACT 2008), keeping the recorded burn's time fraction so the answer is
  deterministic. pykep implements it but is MPL-2.0: write from the paper. Medium to large.
- W3c. A transfer run of more than 1.5 revolutions is refused, and `UvLambert` is single
  revolution. Candidate: multi-revolution Lambert (Gooding 1990; Izzo 2015). Edge case.
- W3d. A fast transfer whose heliocentric conic is hyperbolic is refused by
  `IsSaneTransferConic` (e < 1 required), and `Prograde = true` is fixed in the schedule.
  Edge case in stock, more likely with high-thrust mod engines. Small to lift once the
  encounter check is trusted; needs one in-game window.
- W3e. No on-rails heliocentric segment (never warped), or the transfer split across two
  chain pieces by a burn across the SOI edge. Closed by owner ruling 2026-11-07 (no measured
  instance; the log line names the split). Accepted.
- W3f. Gravity assists and any second heliocentric leg. Out of scope by decision
  (todo "Explicitly out of scope"). Accepted by ruling.
- W3g. Arrival with no captured orbit (aerocapture, direct entry). Out of scope by decision
  in `design-mission-periodicity.md`. The docs say the classifier declines it; by my reading
  an on-rails approach hyperbola would still give an arrival leg, so which part declines is
  unverified. Aerobraking at Duna is common play, so this deserves one reading lane. BUILT 2026-12-23
  (todo REAIM-AEROCAPTURE-ARRIVAL-JUMP).
  CHECKED 2026-12-22 (`ReaimMoonLaunchTests`): the reading is right. Both are accepted and take the
  rotation hold; the classifier declines only a ship that was never on rails inside the target's SOI.

### W4. The waits are not solved as one schedule (O10)

- What: each wait place has its own planner, run in a fixed order: pad day snap, launch-side
  loiter cut, synodic window, launch borrow and repay at the SOI exit, arrival hold at the
  SOI entry, destination loiter trim, descent trigger, station phase lock with up to 10
  extra parking revolutions. Shapes that need two holds fail closed with an amber reason:
  landing plus a station ("leaves no whole-station-period joint hold budget"), a station
  plus moons, a planet landing plus a non-locked moon, any moon set that is not resonant.
  The player sees an amber "not aligned" mission, or a ghost frozen at an SOI edge for up to
  65 periods of the anchor body when a wait in a parking orbit or at the pad would look
  natural.
- Evidence: `ArrivalHoldPlanner` (constants `JointSolveLookaheadWindows = 8`,
  `ConfigAnchorLookaheadMultiples = 64`; the `NoneWithAmber` returns),
  `DestinationArrivalSolver` (`MaxJointHoldWholePeriods = 64`), `MissionPeriodicity`
  (`MaxExtraLoiterRevs = 10`), `design-mission-multimoon-alignment.md` D4 and D5,
  `plan-route-instant-docks.md` O10 and step 4 ("design pass first"; nothing built).
- How often: every looped mission that both lands and docks, every Jool tour beyond the
  inner three moons, every route with a docked stay before a transfer.
- Candidates (all deterministic, all small enough to write as own code):
  - Periodic Event Scheduling Problem (Serafini and Ukovich, "A mathematical model for
    periodic scheduling problems", SIAM J. Discrete Math. 1989): events with modular time
    constraints and tolerance windows, which is O10 word for word. Parsek's instances are
    tiny (a handful of constraints and wait places), so an exact branch and bound in fixed
    order is enough.
  - Simple Temporal Networks (Dechter, Meiri and Pearl, "Temporal constraint networks",
    Artificial Intelligence 1991) for the non-periodic part (leg order, minimum stays).
  - Interval sweep on the circle: each constraint is a periodic list of accepted intervals;
    intersect the lists with a sweep line. Exact, finds the least total wait, and a fixed
    tie-break (earliest, then lowest-rank wait place) makes it deterministic.
  - Objective in ranks, as O10 words it: wait at the pad first (launch late), then whole
    parking revolutions, then whole station laps while docked, then the SOI-edge hold.
  - A constraint solver as a test oracle only, never shipped: Google OR-Tools CP-SAT
    (Apache-2.0 by my memory, not checked today).
- Size: large as a whole; the design pass is small. The pure solver needs no flight; each
  wait place it starts to drive does.

### W5. Eccentric and inclined targets (the measured plan)

One line each, detail in `docs/dev/done/plans/plan-reaim-fixed-vinf-transfer-search.md`:

- Newton in `UvLambert.Solve` leaves the single-revolution branch on arcs over 180 degrees
  (5 of 20 Eeloo windows); plan step 1, a bracketed fallback.
- A tilt re-pin that then misses the planet drops the candidate (2 Moho, 3 Eeloo windows);
  plan step 2, keep the conic it came from.
- Not in the plan's repairs: the drawn departure speed varies by window (Moho 2.5 to
  10.4 km/s against about 3.2 flown), accepted in the plan's question 2; `EccGain` and
  `MaxHalfWidthFraction` in `ReaimTofSearch` are still unmeasured placeholders; any band
  candidate other than the recorded time of flight draws a leg that ends off the target.
- A small candidate the plan does not list: shift the WHOLE loop of one window by whole
  launch-body days (launch, transfer and arrival together, time of flight unchanged) and
  pick the day whose v-infinity is nearest the recorded one. That is one row of a porkchop
  plot at fixed flight time, a bounded scan of own Lambert solves, with no moving arrival
  relative to the loop. It needs per-window launch times, which the re-aim path does not
  have today (it sets `RelaunchSchedule` to null), and an owner view on whether a launch a
  few days off the exact synodic grid still counts as "cadence stays synodic". Medium.

### W6. The Lambert solver's remaining limits

Closed 2026-12-22, see the status section. The text below is the state before #3308's bracketed
fallback.

- What: `UvLambert` is universal-variable Newton from z = 0 with no bracket, single
  revolution, and returns false within `MinSinTransferAngle = 1e-6` of a 0 or 180 degree
  sweep. A false makes the window try other candidates or fall back to the recorded path.
- Evidence: `Trajectory/UvLambert.cs` (by code read); done plans
  `reaim-near-180-lambert-reliability.md`, `reaim-eccentric-tof-reliability.md`.
- How often: long-way arcs (Eeloo); near-Hohmann 180 degree sweeps are every Duna window but
  are handled today by the plane-normal hint.
- Candidates:
  - Plan step 1 (bracketing) first. It removes the measured failures.
  - Gooding 1990 ("A procedure for the solution of Lambert's orbital boundary-value
    problem"), the sanctioned swap: MechJebLib `Lambert/Gooding.cs` carries the header
    `LicenseRef-PD-hp OR Unlicense OR CC0-1.0 OR 0BSD OR MIT-0 OR MIT OR LGPL-2.1+` (read on
    GitHub today): port allowed.
  - Izzo 2015 ("Revisiting Lambert's problem", Celestial Mechanics and Dynamical Astronomy):
    Householder iterations with a proven starting guess, multi-revolution. poliastro (MIT,
    archived October 2023) and hapsira (MIT, its maintained fork) have it: port allowed with
    the notice. pykep / kep3 is MPL-2.0 (GitHub today): a translated file stays MPL, so
    write from the paper. lamberthub is GPL-3.0: paper only.
  - Battin's method (Battin and Vaughan 1984; Battin's textbook): no singularity in the
    time equation at 180 degrees. Russell 2019, "On the solution to every Lambert problem",
    for a complete robust formulation. Papers only.
  - `reaim-transfer-plane-tilt-plan.md` already judged that a solver swap cannot fix the
    tilt (W7): any single-revolution solver returns the same plane.
- Size: small (step 1); medium (a Gooding port behind `ITransferSolver`). xUnit only, then
  the arrival lanes re-flown to show nothing moved.

### W7. The transfer plane comes from the two endpoints

- What: near a 180 degree sweep the plane through both endpoints amplifies the target's
  small out-of-plane offset, so the drawn transfer is tilted (2 to 5 degrees for Duna, 23.6
  degrees accepted for Moho). The cure today is a correction with a 0.5 degree tolerance, an
  achievability gate and a "retain" outcome. The player sees a steep transfer where the
  flight was flat with a correction burn.
- Evidence: `ReaimTransferSynthesizer` (`InclinationToleranceDegrees`,
  `DecideTiltDisposition`, `ConstrainTransferPlane`), plan section 3 finding 8 and risk 2.
- How often: every inclined target (Moho, Eeloo, Dres), some windows of every target.
- Candidate: draw the transfer the way it is flown, as a broken-plane transfer: one arc in
  the launch planet's plane to the node line, a plane change there, a second arc in the
  target's plane (Fimple, "Optimum midcourse plane changes for ballistic interplanetary
  trajectories", AIAA Journal 1963; the JPL handbook above). Two conics per window, both
  from own code, playback only. alexmoon's launch window planner offers this option, but its
  code is CC BY-NC-SA 4.0, and TransferWindowPlanner (repo MIT) says its solver code is
  alexmoon's under that licence: idea only for both.
- Size: medium to large (a second drawn heliocentric segment per window). Needs flights.

### W8. Moon systems

- What: a multi-moon tour is aligned by one hold on the moons' joint period. It holds for
  about 40 windows for Laythe, Vall and Tylo, then leaves tolerance for centuries; any tour
  with Bop or Pol, and any tour that also docks, fails closed. Moon-to-moon hops are spaced
  by phase lock, so Mun to Minmus repeats about every 200 Kerbin days.
- Evidence: `design-mission-multimoon-alignment.md` section 2 and D4 to D6;
  `ArrivalHoldPlanner.ComputeMultiMoonConfigHold`; todo M-MIS-6 (built, "needs the in-game
  looped Jool playtest"), M-MIS-7 (gated).
- How often: Jool tours and moon-pair routes. Late game.
- Status: no per-leg Lambert inside moon systems is an owner ruling, so the finite horizon
  and the Bop / Pol refusal are accepted by ruling. Still open inside the ruling: the
  "align the resonant subset and show the rest as not aligned" option the design deferred,
  and W11's faster recurrence search for non-stock moon packs.
- Size: small to medium for the subset option; the Jool playtest is the missing proof.

### W9. Stations

- What: a loop or route is locked to one live station by launch time and whole parking
  revolutions. A flight that meets two outside vessels gets state `MultipleStations` and no
  lock; a station that was moved cancels the loop or holds the route; recordings made before
  the foreign-anchor recorder get the timing only and close on where the station was.
- Evidence: `Missions/StationPhaseLock.cs` (`StationLockState`), `StationLoopCancel.cs`,
  todo LOOPED-DOCK-LIVE-STATION, todo ROUTES-FINISH-1-0-6 items A3, C3 (decided: lock to the
  destination; not planned, not built), B1 and B2 (no green lane).
- How often: every station-to-station route, which is the 1.0.6 headline.
- Status: hold-and-resume for a moved station is owner ruling Q2 / Q5; accepted. C3 is the
  open work.
- Candidates: for C3 the start station's lap and the destination's lap are two periodic
  constraints, a direct input to W4, with the docked stay as the wait place (O6). The
  textbook phasing sums are in Curtis chapter 7 and Vallado chapter 6. Clohessy-Wiltshire
  relative motion is the standard tool if the live approach ever needs a synthesized closing
  path; today it replays recorded offsets and needs none.
- Size: medium (C3), after flight B1 shows which state a trimmed two-station route reaches.

### W10. Routes: counting and proof (known, planned)

- A warp delivers once per frame instead of every run that came due
  (`RouteOrchestrator.LoopCrossings`, plan `plan-route-warp-catch-up.md`, not built). The
  plan's game-time-ordered queue is a standard discrete-event simulation; nothing to add.
- Docked time counts in a run's length and cadence (ROUTE-DOCKED-TIME-IN-RUN, paused).
- `RouteLoopClock.TryComputeSecondsToNextDockCrossing` returns false for a scheduled unit, a
  unit with loiter cuts and a descent-trigger unit (by code read), so those routes have no
  "next delivery in" countdown from that function. What the player then sees in the
  Logistics window I did not trace.
- No gated lane flies a planet-to-planet route through real warp to a delivery (B7), and no
  orbital route has been through rewind, Re-Fly or a cold load (B10).

### W11. Recurrence searches are linear scans with fixed horizons

- What: the next aligned launch is found by stepping whole anchor periods and testing each
  (`ScheduleLookaheadMultiples = 4096`, `MaxScheduleSteps = 8192`,
  `JointLatticeScanHorizon = 8192`, `MaxJointMultiples = 16`). Past the bound the result is
  an amber best effort. The player sees "not aligned" on a system where an aligned launch
  exists further out, most likely on planet packs with other day lengths and periods.
- Evidence: `MissionPeriodicity.cs` constants and their comments (by code read). No measured
  failure on stock.
- Candidates: for two periods, the first k with |k * Pa mod Pb| under a tolerance follows
  from the continued fraction of Pa / Pb (three-distance theorem), exact and in a few steps.
  For three or more, simultaneous Diophantine approximation by LLL lattice reduction
  (Lenstra, Lenstra and Lovasz 1982) or the interval sweep of W4. Own code from textbooks.
- Size: small to medium, pure; proven by xUnit against today's scan. No flight.
- Measured 2026-12-22 (step S10): stock loses no aligned launch nearer than 342 years with two
  periods, so the exact search is not built; the real faults were a loop stopping for good at
  launch 8192 and the repeated scans, both fixed. Todo `LOOP-SCHEDULE-STOPS-AT-8192`,
  `LOOP-LAUNCH-SEARCH-HORIZON`.

### W12. Slow drift from the whole-day window spacing

- What: `ReaimWindowPlanner.PadAlignLaunch` rounds the window spacing to whole launch-body
  days and uses that as the cadence, so each window departs up to half a day further from
  the true synodic grid than the last. Arithmetic: at most 0.055 percent of a Duna synodic
  period per window, about 20 degrees of phase after 100 windows. The per-window solve still
  reaches the target; the transfer shape and speed drift from the recorded one.
- Evidence: by code read (`quantizedSynodic = Math.Round(synodic / day) * day`). No lane
  loops that long. Measured 2026-12-22 on moho-orbit-recorded (S8):
  the spacing is 135 days against a true 135.43, so the sweep falls from 197 degrees in window 0 to
  10 in window 130.
- Candidate: keep the remainder (window k departs at round(k * synodic / day) * day), which
  needs per-window launch times as in W5's last item. Small once that exists.
- Measured 2026-12-22 (step S10): 13.5 degrees at Duna, 23.7 at Eve and 113 at Moho after 100
  windows; every window still solves. The launch hold that flies Dres, Jool and Eeloo already
  has no drift, so no per-window launch times are needed. Todo `REAIM-PAD-ALIGNED-WINDOWS-DRIFT`.
- Built 2026-12-23 that way for loops switched on from that build. With the turn and the fold, a
  Moho loop on whole days reaches about twice its first transfer speed by window 50 and six times
  by 150; on the true windows it stays within about a fifth.

### W13. What is proven only in a model, or not at all

- The Moho / Eeloo numbers come from a headless two-body model, tied to the game at one
  window per body (plan step 3 is the in-game sweep).
- M-MIS-6 has an in-game gate but no looped Jool tour; an off-Kerbin launch has headless
  tests only (M-MIS-10 archetype 3); multi-cycle recurrence is called unmeasurable at seam
  pacing in `research/same-parent-reaim-jool-system.md` 9.3.
- Candidate: keep the measurement test's model as a permanent "many windows" property test
  per committed fixture (arrival inside the SOI, recorded time of flight taken, no faithful
  fallback, over 100 windows), and add golden Lambert vectors from an independent library
  as a development script (hapsira, MIT). Small; no flight.

---

## Already considered and rejected (do not re-propose as new)

- Time of flight as the lever to move the arrival: refuted, `design-mission-periodicity.md`
  "REJECTED approach: the tof-as-phase-lever".
- Fixed v-infinity transfer search, and the randomized kspmga search: not recommended,
  `plan-reaim-fixed-vinf-transfer-search.md` section 4 (kspmga is GPL-3.0 per that plan).
- Launching only at naturally aligned windows, or skipping a window: against the hard
  requirement in `design-mission-periodicity.md` ("preserve the synodic launch cadence").
- A dv-optimal porkchop grid for window choice: todo "Explicitly out of scope";
  `reaim-interplanetary-transfers.md` sections 12 and 13. (W5's last item is one fixed-tof
  row, not this grid, and still needs an owner view.)
- Per-leg Lambert inside a moon system: owner ruling; `research/same-parent-reaim-jool-system.md`
  section 6; M-MIS-7 gated.
- Rigidly turning the recorded transfer to the new target: not viable (fixes 4 percent of
  the seam), `done/reaim-map-render-overview.md` Stream D.
- Trimming the drawn heliocentric leg at the SOI exit without moving the solve: built and
  reverted (same place).
- Projecting the target onto the launch plane before the solve: replaced by the plane-normal
  hint (comment in `ReaimTransferSynthesizer`; `reaim-near-180-lambert-reliability.md`).
- A Gooding or Izzo swap as a cure for the tilt: rejected on merit,
  `reaim-transfer-plane-tilt-plan.md` (the licence was fine).
- A forward launch hold for the ascent seam: replaced by borrow at launch, repay at the SOI
  exit, `design-reaim-launch-hold-seam.md`.
- Moving the landing site to fit the re-aimed arrival: rejected, `reaim-s4-arrival-restitch.md`.
- A weighted hold-plus-trim cost: rejected, `reaim-destination-loiter-pretrim.md`.
- Per-element LAN or node rotation as a scheduling tool, lifting body-fixed paths to
  inertial, one joint resonance of all bodies at launch: the five dead ends in
  `design-mission-periodicity.md` "Dead-end compliance".
- Classifying over the union of a chain's pieces (Design C): closed 2026-11-07, no measured
  instance.
- Changing a recording's segment list per loop: rejected, committed recordings are immutable.
- TransferWindowPlanner's grid, KSTS, Principia: surveyed 2026-05-28, not needed or not
  applicable (todo "Reuse mandate").

## Licences checked today (Parsek is MIT)

| Source | Licence | Use |
| --- | --- | --- |
| MechJebLib `Lambert/Gooding.cs` | per-file choice incl. MIT, Unlicense | port allowed (sanctioned) |
| MechJeb2 outside MechJebLib | GPL-3.0 | ideas only |
| poliastro (archived), hapsira | MIT | port allowed, keep the notice |
| pykep / kep3 | MPL-2.0 | write from the papers |
| lamberthub | GPL-3.0 | papers only |
| Orekit, GMAT | Apache-2.0 | port keeps the Apache notice; simpler to write from the texts |
| Tudat | BSD-3-Clause | port allowed, keep the notice |
| Principia | MIT | allowed; n-body, little to reuse |
| Trajectories | GPL-3.0-or-later | ideas only |
| TransferWindowPlanner | repo MIT, solver code CC BY-NC-SA 4.0 | do not port |
| alexmoon launch window planner | CC BY-NC-SA 4.0 | do not port |
| KerbalAlarmClock | MIT | already used with credit |
| nyx | AGPL-3.0 | papers only |
| KSPTOT | licence file not readable from the page | treat as not portable |

Not checked today: MechJebLib `Izzo.cs` header (the repo's tilt plan records it as the same
permissive choice), kspmga (GPL-3.0 per the repo's plan), OR-Tools (Apache-2.0 from memory).
The GitHub API was not reachable from this session; licences were read from the project pages.

## Claims I could not verify

- W1: the 48.5 degrees per window is arithmetic from stock periods; the only measured seam
  split (96 / 4 percent) is one Duna window from June.
- W2: the cadence multiples for Dres and Jool are arithmetic; only Moho 1 and Eeloo 5 are
  measured.
- W3a: ~~the moon-launch refusal is a code read; no test, lane or log shows it.~~ Tested 2026-12-22;
  no lane yet.
- W3g: ~~whether the classifier or the hold planner declines an aerocapture arrival.~~ Neither, tested
  2026-12-22.
- W10: what the Logistics window shows when the dock countdown function returns false.
- W12: the drift was a code read and arithmetic; measured in a headless model 2026-12-22.
