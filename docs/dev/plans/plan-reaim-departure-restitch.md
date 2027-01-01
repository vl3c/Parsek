# Plan: the departure restitch of looped interplanetary missions (track S, step S3)

Status 2026-12-24: for a start straight from the ground the wait at the edge is replaced by the launch hour itself
(`plan-reaim-moon-launch.md` section 19); this plan still holds for the starts that section names as keeping whole days,
and for flights that start in orbit.

Status 2026-12-22: BUILT, steps P1 to P5, and switched ON (`OrbitDepartureTurn.DepartureTurnSwitch`);
the proving lanes of P6 are written, not flown on a build with the turn. Where the arrival turns too, the Sun leg may also bend in
mid-course (step S8's T5, `plan-reaim-transfer-plane.md` section 5): sections 2 and 5 measure the turn
with one arc, section 7 what ships. Section 5 is answered (owner ruling 2026-12-22, option
A). Todo REAIM-SOI-EDGE-DEPARTURE-JUMP, weakness W1 of
`docs/dev/research/reaim-loop-solver-weaknesses-2026-12-18.md`.

## 1. The fault and the answer

Each loop window solves a new Sun leg from the launch planet's CENTRE at departure D_k, and replays
the recorded escape as it was flown (`ReaimSegmentAssembler.ReplaceHeliocentricLeg`,
`ReaimSegmentAssembler.cs:371`, copies launch-body segments through). So at the launch planet's SOI
edge the ghost and its line jump by the recorded exit radius, 1.00 SOI (84,159 km at Kerbin) in every
window measured, and the escape leaves 2 to 179 degrees off the direction the new leg needs.

The candidate idea holds up. Per window:

1. Turn the launch-side orbits about the planet's spin axis by psiD, the angle that lines the
   recorded exit velocity's bearing up with the window's departure v-infinity.
2. Start the Sun leg at the turned SOI exit point, not at the centre.
3. Launch earlier by `(-psiD / 360 * day) mod day` (on top of today's advance), so the planet stands
   psiD further round when the recorded ascent replays, and wait that time out at the SOI edge: on
   the launch planet's own leg, 60 s of flight before its end (later when the ship still burned in
   that minute, section 7), so the ship moves with the planet while it waits and passes the edge at D_k.

Two parts of the idea needed correcting. The turn is only about the spin axis, so the up-down part of
the direction stays (section 5). And the move must be repaid at the SOI edge, not kept: the departure
instant is the window's key in the resolver, the cadence and the route clock (section 3).

## 2. Measurements

`OrbitDepartureTurnFixtureTests`, windows 0 to 20 of each fixture's real loop unit, two-body stock
planets, the product's Lambert solver. duna-direct-landing and duna-ike give duna-direct's numbers,
eve-gilly gives eve-orbit's. The eve-orbit flight spends 54 minutes inside the Mun's SOI on its way
out (UT 11838940 to 11842185), so section 6 declines it (`launch-moon`, found building P2): its column
stands for a flat-orbit Eve departure without that pass, not for what the fixture will do.

"Bend" is the angle between the escape's direction at the SOI edge and the Sun leg's.

| Fixture | Jump today | Bend today | Jump after | Bend after | Launch moved earlier by | Bend <= 30 | Declined |
|---|---|---|---|---|---|---|---|
| duna-direct | 1.000 SOI | 18 to 179 (median 113) | 0 | 0.0 to 0.8 | 0.3 to 5.6 h | 21 | 0 |
| duna-one | 1.004 | 2 to 171 (69) | 0 | 0.2 to 6.2 (1.3) | 0.2 to 6.0 h | 21 | 0 |
| eve-orbit | 1.000 | 65 to 114 (86) | 0 | 11 to 66 (63) | 0.5 to 6.0 h | 3 | 0 |
| eve3-landing-stock | 1.000 | 27 to 156 (85) | 0 | 0.6 to 32 (22) | 0.0 to 5.2 h | 19 | 0 |
| moho-orbit | 1.000 | 26 to 166 (104) | 0 | 1 to 47 (33) | 0.3 to 5.8 h | 10 | 0 |
| eeloo-orbit | 1.000 | 16 to 169 (74) | 0 | 2 to 67 (20) | 0.0 to 5.9 h | 14 | 0 |
| jool-orbit | 1.000 | 23 to 176 (95) | 0 | 1 to 41 (7) | 0.4 to 5.1 h | 16 | 0 |
| dres-orbit | 1.000 | 55 to 167 (93) | 0 | 1 to 76 (55) | 0.0 to 5.2 h | 6 | 1 |

167 of 168 windows close the jump (asserted under 1 m through `RotateLanForParkRephase`, at both ends
where the arrival turns too; the arrival is turned here whenever its own solve allows, also for units
whose arrival is not eligible in the product, such as duna-one and eve3). The one decline is Dres window 18, `departure-vinf-latitude` (87 degrees:
the direction has no usable bearing). No window hits the solver, outbound, inside-the-SOI or
endpoint gate; the closest the leg comes back is 1.029 exit radii (eve3).

Bend per window, today -> after, degrees:

| Window | duna-direct | duna-one | eve-orbit | eve3-landing | moho | eeloo | jool | dres |
|---|---|---|---|---|---|---|---|---|
| 0 | 81 -> 1 | 26 -> 1 | 108 -> 65 | 129 -> 11 | 104 -> 38 | 169 -> 10 | 90 -> 9 | 119 -> 39 |
| 1 | 135 -> 1 | 63 -> 0 | 78 -> 51 | 78 -> 7 | 166 -> 7 | 69 -> 16 | 176 -> 4 | 103 -> 73 |
| 2 | 179 -> 0 | 117 -> 2 | 65 -> 65 | 69 -> 24 | 40 -> 35 | 67 -> 67 | 63 -> 32 | 137 -> 30 |
| 3 | 144 -> 0 | 171 -> 2 | 72 -> 51 | 141 -> 28 | 95 -> 44 | 130 -> 24 | 50 -> 6 | 63 -> 52 |
| 4 | 113 -> 1 | 105 -> 2 | 106 -> 65 | 27 -> 28 | 142 -> 38 | 88 -> 11 | 134 -> 18 | 154 -> 21 |
| 5 | 76 -> 1 | 54 -> 1 | 112 -> 66 | 137 -> 14 | 55 -> 35 | 56 -> 56 | 116 -> 1 | 55 -> 26 |
| 6 | 18 -> 0 | 17 -> 6 | 86 -> 20 | 68 -> 5 | 83 -> 20 | 85 -> 40 | 36 -> 40 | 167 -> 12 |
| 7 | 53 -> 1 | 12 -> 1 | 67 -> 65 | 77 -> 23 | 135 -> 44 | 109 -> 6 | 97 -> 4 | 80 -> 70 |
| 8 | 113 -> 1 | 45 -> 1 | 70 -> 60 | 134 -> 29 | 74 -> 33 | 47 -> 41 | 169 -> 4 | 155 -> 1 |
| 9 | 161 -> 0 | 91 -> 0 | 102 -> 62 | 30 -> 30 | 68 -> 12 | 52 -> 39 | 56 -> 37 | 87 -> 76 |
| 10 | 160 -> 0 | 155 -> 2 | 113 -> 66 | 145 -> 16 | 129 -> 47 | 133 -> 2 | 58 -> 7 | 131 -> 14 |
| 11 | 129 -> 0 | 132 -> 3 | 98 -> 36 | 58 -> 2 | 95 -> 29 | 47 -> 29 | 141 -> 19 | 76 -> 55 |
| 12 | 96 -> 1 | 75 -> 2 | 69 -> 64 | 85 -> 22 | 53 -> 19 | 16 -> 11 | 106 -> 4 | 106 -> 33 |
| 13 | 48 -> 0 | 32 -> 1 | 68 -> 63 | 126 -> 29 | 126 -> 47 | 160 -> 3 | 34 -> 36 | 74 -> 75 |
| 14 | 21 -> 0 | 2 -> 1 | 99 -> 22 | 36 -> 31 | 117 -> 20 | 58 -> 20 | 104 -> 14 | 86 -> 55 |
| 15 | 89 -> 1 | 28 -> 1 | 114 -> 66 | 152 -> 19 | 38 -> 22 | 64 -> 65 | 160 -> 5 | 80 -> 71 |
| 16 | 142 -> 1 | 69 -> 0 | 103 -> 56 | 48 -> 1 | 124 -> 38 | 161 -> 13 | 51 -> 41 | 82 -> 74 |
| 17 | 176 -> 0 | 125 -> 0 | 72 -> 61 | 94 -> 20 | 139 -> 1 | 74 -> 14 | 65 -> 2 | 92 -> 59 |
| 18 | 143 -> 0 | 162 -> 3 | 66 -> 64 | 118 -> 29 | 26 -> 23 | 64 -> 65 | 148 -> 19 | declined |
| 19 | 114 -> 1 | 98 -> 3 | 84 -> 11 | 42 -> 32 | 114 -> 38 | 117 -> 29 | 95 -> 5 | 106 -> 48 |
| 20 | 74 -> 1 | 50 -> 1 | 112 -> 66 | 156 -> 21 | 145 -> 26 | 94 -> 9 | 23 -> 4 | 120 -> 64 |

What is left after the turn is the up-down part of the direction. It is large where the solved leg is
tilted steeply out of the planets' plane, which happens when the transfer spans close to 180 degrees
(weakness W7, step S8). S8's mid-course bend, built 2026-12-22, removes it on missions whose arrival also
turns: 0.0 to 0.2 degrees in the median window, at most 15.6, and Dres window 18 turns. The bend here (one
arc) is what the others keep. The bend comes out larger
than today's in 7 windows, by 4.6 degrees in jool window 6 and under 1.6 in the others, without the jump.

A second leftover: the recorded escape keeps its speed (862 m/s at the edge in duna-direct, where
window 0 needs 1,287), so the ghost changes speed at the edge. It does so today too.

## 3. The clock

What the launch-side clock is made of today:

- Re-aim units never use the phase lock of `MissionPeriodicity`: the builder sets
  `relaunchSchedule = null` (`MissionLoopUnitBuilder.cs:1657`). It plays no part here.
- Loiter cuts take out whole parking revolutions and move the anchor later by the amount cut before
  departure (`:1696`). A turned parking orbit still closes on itself, so they stay as they are.
- `PadAlignLaunch` (`ReaimWindowPlanner.cs:198`) snaps anchor, departure and cadence together to whole
  launch-planet days, only when cadence equals the synodic period (`:230`). The advance is then 0.
- The launch hold is on only when the pad snap declined (`MissionLoopUnitBuilder.cs:1778`). Instance N
  launches `delta_N` earlier and stands still at the recorded SOI exit for the same time
  (`ComputeSpanLoopFrame`, `GhostPlaybackLogic.SpanClock.cs:1593`, repay at `:1719`), so everything
  from the SOI exit on is on the unshifted schedule. eve-orbit, eeloo, jool and dres run it now.

The options:

| Option | Verdict |
|---|---|
| Launch earlier, repay at the SOI edge | RECOMMENDED. `delta'_N = (delta_N - psiD_N / 360 * day) mod day`, in [0, day). The machinery exists, flies in today's builds and is read by every clock. D_k, the arrival, every arrival hold and every delivery stay where they are. Cost: the ghost stands at the SOI edge up to one day (5.99 h at Kerbin, half that on average), as launch-hold loops do now. |
| Hold on the pad | Not a different answer. A later launch pushes D_k, or eats the parking time and breaks the parking orbit's phase. "Later by x" is "earlier by a day minus x". |
| Wait in the parking orbit | Rejected as the absorber. Only whole revolutions keep the orbit continuous: about 30 minutes each, 30 degrees of Kerbin's turn. Any wait between ascent and escape also puts the body-fixed escape burn over the wrong ground. |
| Launch earlier and leave earlier (no repay) | Looks cleanest and is feasible (six hours move Kerbin 0.84 degrees round the Sun), but D_k stops being `DepartureUTForWindow(k)`, the arrival moves with it, and the resolver window, arrival hold and route clock would each need the same shift. Keep as a later refinement if the wait at the SOI edge bothers anyone. |

Why the clock alone carries the ascent: with the planet psiD further round, everything near the
planet is the recorded picture turned rigidly by psiD. Data stored as latitude and longitude (ascent,
burns, falling stages) needs no turn. Only inertial orbits (orbit segments, checkpoints, predicted
tails) need LAN + psiD. This is the rule the landing turn already uses at the target.

One answer for every reader:

- psiD joins psiA in the window's cached entry (`TryGetOrBuildEntry`, `ReaimPlaybackResolver.cs:485`).
- `GhostPlaybackLogic.ArrivalTurnSource` (`GhostPlaybackLogic.ArrivalTurn.cs:33`) also answers the
  launch turn for a window. It already rides the loop unit into every clock call: flight
  (`GhostPlaybackEngine.LoopUnits.cs:194`), map, Tracking Station, KSC (`ParsekKSC.cs:1288`), the
  watch, the Missions countdown (`MissionsWindowUI.Periodicity.cs:412`), the render manifest and the
  route clock (`RouteLoopClock.cs:366`). The class and its argument keep their names (built in P3):
  `Logistics/RouteLoopClock.cs` names both, so a rename is an edit there. Its arrival answer must stay 0
  for an orbit arrival, whose clock does not wait (`ApplyArrivalTurnToHold`, `:190`).
- The turn is applied in one place, `ComputePerLoopLaunchAdvanceSeconds` (`SpanClock.cs:1235`), which
  the capped, overlap and first-instance advances all build on.

Five traps, each a build requirement (1 closed by P1, 3 by P2's decision, 2, 4 and 5 by P3, each with a
test that reds when its fix is taken out):

1. (Fixed by P1.) The resolver picks the window from the live time WITHOUT the launch advance
   (`TryResolveWindowEntry`, `ReaimPlaybackResolver.cs:469`). While copy N+1 is already launching, it
   answers window N, and before the anchor it answers none. Harmless now because launch-side segments
   are the same in every window; wrong as soon as they are turned per window. Readers must ask by the
   cycle of the copy being drawn, the early second ghost included. This has to land first.
2. Pad-snapped units (duna, moho, eve3) need the hold switched on. Their raw advance must be exactly
   0 there, not `Off_N mod day`, whose rounding can read as nearly a whole day. A declined window then
   keeps its clock bit for bit. Measured: of the 20 committed units that may turn, 10 are pad-snapped
   (all Duna, Moho and Eve units and the interbody route's) and 10 hold already.
3. `LaunchHoldEngaged` is also read as "this loop's cycles are not uniform": such units get no
   separate falling copies past the span (`GhostPlaybackLogic.LoopFalls.cs:104`,
   `GhostPlaybackEngine.LoopFalls.cs:412`, `ParsekKSC.cs:1572`). Switching the hold on must not change
   those: a unit with a fall past its span declines the launch turn (`fall-past-span`) at first. Of the
   10 committed pad-snapped units only 2 have uniform cycles today, and neither falls past its span.
   The builder test gives one of the two, duna-direct, a 5,000 s fall past its span
   (`TheBuilder_AFallPastTheSpan_KeepsTheHoldOff_AndAFallingCopyPerLaunch`).
4. The first copy may not launch while the real first flight is still going
   (`ComputeFirstInstanceLaunchAdvanceSeconds`, `:1378`), which can shorten its advance. A shortened
   advance with a full turn would put the ascent off the orbit, so when `phaseAnchorUT - spanEndUT`
   is under one day, window 0 declines (`no-room-before-first`). No fixture that turns is close: the
   least is moho with 434,542 s. Built: the builder stamps `DepartureTurnNoRoomBeforeFirst` on the plan
   once the anchor has settled, and the resolver refuses window 0 where it builds the window
   (`OrbitDepartureTurn.DeclineWindowBeforeSolve`), so the drawing and the clock read one answer.
5. The early-launch branch of `ComputeSpanLoopFrame` runs only when the CURRENT window's advance is
   above 0 (`GhostPlaybackLogic.SpanClock.cs:1770`). With trap 2 a declined window's advance is exactly
   0, so when the NEXT window turns, its early launch would be skipped: no ghost until the nominal
   start, then the ship 90 minutes into its flight at once (traced with advances 0 and 5,400 s), while
   the countdown (`ComputeNextRelaunchUT`) names the early launch. The branch must also run when the
   next window's advance is above 0.

The landing room reserve stays as it is and must not be given the launch day for these units: that
would change the cadence of existing missions and move route cursors. The two hold-room checks that
also add the launch day while the hold is on (the station and landing holds in
`MissionLoopUnitBuilder.cs`) must read the hold as it was before the turn switched it on, or a tight
unit loses its arrival hold. When the cadence has no slack
the existing early second ghost covers the early launch.

## 4. Both ends in one solve

`OrbitDepartureTurn.Solve`: the centre solution gives the first psiD and psiA; three passes each build
`r1 = launch + R(psiD) rExit` and `r2 = target + R(psiA) rEntry` from the previous pass and solve
once, reading both angles back. The leg is drawn with the angles that built its ends, so both gaps are
0 by construction. A fourth pass would move psiD by under 0.04 degrees in every turned window. Time of
flight, departure and arrival instants do not change.

psiA differs from today's arrival-only answer by at most 1.6 degrees (dres; 1.4 eve-orbit, 1.2 moho,
under 1 elsewhere). A landing's extra wait follows it through the same source object.

Order of answers for a window:

1. Launch turn eligible and solved: both ends (the arrival only if it is eligible and solves today).
2. Launch turn declined: exactly today's solve and clock, bit for bit, one logged reason.
3. Arrival not turned today (`vinf-latitude`, a station, a moon mission, a re-pinned plane): the
   launch side still turns and the leg ends at the target's centre as now. A re-pinned window has its
   plane re-pinned again through r1; its end lands 0.21 to 0.49 SOI off centre in duna-one, and a gate
   (`departure-endpoint`) requires it to stay in the SOI.
4. A window that takes another time-of-flight candidate declines both ends (`tof-candidate`), as the
   arrival does now. None of the 231 windows measured does.

5. Built with S8's T5: an arrival that may turn is also solved with a leg folded in mid-course
   (`OrbitDepartureTurn.SolveJoint`), and that leg is drawn when it turns an end this one does not or its
   largest corner is smaller. If the fold fails, answer 1 or 3 stands with the reason on the `transfer
   plane:` line.

## 5. The leftover bend

Owner ruling 2026-12-22 (card, 18:03Z, "No jump, short wait at the edge"): option A. Every window
turns, whatever bend is left; the ship lifts off up to a Kerbin day early and waits at the edge.

A turn about the spin axis cannot tilt the escape up or down. The options are to turn every window, or
only those whose bend ends up small.

- A (chosen; what the committed maths does): turn whenever the direction has a usable bearing
  (under 80 degrees of latitude) and the leg really leaves outward. The jump goes in 167 of 168
  windows, and the bend left is smaller than today's in 160 of them, at most 4.6 degrees larger in 7.
- B: turn only when the bend left is 30 degrees or less, otherwise today's look. 110 of 168 windows
  turn; at Eve from a flat parking orbit only 3 of 21 do, and the rest keep the jump and a larger bend.

Tilting the parking orbit as well is not an option: the ascent would no longer start at the pad.

## 6. Which missions turn

Decided once per loop unit, from stored data, reason logged once. Reasons already used by the arrival
keep their names. Built (P2, `OrbitDepartureTurn.DecideEligibility`), first failing reason in this
order: `no-transfer-member`, `not-heliocentric`, `solar-park`, `launch-moon`, `launch-station`,
`loop-anchor`, `launch-day`, `exit-state`, `launch-data-after-exit`, `no-coast-before-exit`,
`piece-not-turnable`, `debris-not-turnable`, `fall-past-span`.

| Case | Decision | Why |
|---|---|---|
| Direct or parked departure from a planet, burns inside the escape included | turned | orbits by LAN, burn points by the clock |
| Inclined parking orbit | turned | a turn about the pole keeps the inclination and moves the exit point and direction together; what does not fit is the bend of section 5 |
| Direct ascent, no parking orbit | turned if a launch-body orbit reaches the SOI exit (within 1 s) | the solve needs only the exit state; without such an orbit `exit-state` |
| A burn, or any stretch flown from samples, in the last minute before the exit | turned, the wait stands 1 s after it; declined, `no-coast-before-exit`, when under 1 s of coast is left before the exit | samples are drawn over the ground, right only until the early launch is repaid: drawn after the wait they would sit psiD off the turned orbit |
| Earlier recordings of the ship (ascent, circularization, orbit rows) | turned with it | duna-one and eve3 store the launch as 2 to 3 recordings; the mirror of the later-piece turn (`OrbitArrivalTurn.Pieces.cs`). A piece that cannot turn declines the unit, `piece-not-turnable` |
| Stages dropped near the launch planet | turned with the ship | by the orbit's node, like a piece, not by the landing riders' planet turn (`ResolveLandingTurnRiderBody`): a stage left in orbit is still drawn after the ship's exit, where the early launch is repaid and a turn by the clock would jump back. Every fixture read has them. Debris that holds a launch-planet orbit, or Relative data with no body-fixed cover, declines on a loop anchor or off the unit's clock, `debris-not-turnable`. A stage with body-fixed data only (Relative data with its body-fixed cover included) is carried by the planet and turns, on a loop anchor too; no production code sets that anchor, so no such stage exists today |
| Another controlled vessel of the mission with orbits at the launch planet | turned, its orbits after the ship's exit too (duna-one's probe stays at Kerbin, orbits only) | an orbit does not care where the planet stands. Ground or air data there after the exit declines, `launch-data-after-exit`: the advance is repaid by then and that data would sit psiD off the orbit. So do a burn recorded as points, a predicted fall still going then, and any data of the ship itself back there |
| Dock, undock or station at the launch planet; a supply route loading there | declined, `launch-station` | the live station is where it is. Cargo and delivery are untouched. A route that loads on the pad turns like any mission. Every dock and undock counts, a partner recorded in the mission's own tree too (a depot joins the tree as a background member, interbody-route), so a craft that turns round and docks with its own lander in Kerbin orbit declines as well; telling the two apart is a later refinement. A base on the ground is no such station since 2026-12-25 (`MissionPeriodicity.HappensOnTheGround`, `ConstraintExtraction.BaseMeetings`): it turns with its planet, as the climb from it does |
| Pass by a moon of the launch planet before leaving, or a mission whose FIRST recording starts at a moon | declined, `launch-moon` (eve-orbit and eve-gilly: 54 minutes in the Mun's SOI) | the moon would not be there after a turn; it is not there in today's loop either, whose windows do not wait for it. The rule reads the mission's launch body: the transfer row of a moon launch with a kept Kerbin parking orbit says Kerbin |
| Mission leaving a solar park | declined, `solar-park`, in an older loop or a route; turned in a loop switched on from 1.0.6 on (2026-12-23) | the kept first leg of `plan-reaim-two-arc-trips.md` section 8 |
| Launch from a moon | aimed by its own launch timing (`Reaim/MoonLaunchTiming.cs`: each window's copy leaves when the moon is back in place, one launch per window), with no launch hold and no early second copy; declined here, `launch-moon` | belongs to S5, `plan-reaim-moon-launch.md` |
| Moon-to-moon loops | declined, `not-heliocentric` | owner ruling: no per-leg solve inside moon systems |
| Mission whose recordings never touch the launch planet's air or ground (its selection starts in orbit) | turned where it stands since 2026-12-23 (`DepartureTurnInPlace`; declined before, `launch-orbit-only`) | its burn points are drawn where they were in space (the loop turn-back) and take the same turn, so nothing depends on the planet's day: no early launch, no wait, no coast needed before the exit. Older loops and routes keep their launch times and the wait before the exit |
| Launch planet that does not turn, or whose day is over 100,000 s and longer than the coast out to the exit (`LongestLaunchDay`, 2026-12-24) | declined, `launch-day` | Moho's day is 1.21 million s: up to 56 Kerbin days standing at the SOI edge. A loop or route from the ground there makes the launch time the turn instead (`Reaim/GroundLaunch.cs`, `plan-reaim-moon-launch.md` 19, 2026-12-24). Kerbin, Duna and Eve pass, and Outer Planets' Plock (a day of 106,310 s, four days out) |
| Something falls on past the loop's span | declined, `fall-past-span`, for a launch that waits before the exit; turned for one that waits nowhere (in place, or timed by its hour) since 2027-01-01 | trap 3 of section 3: its separate falling copies are not drawn while a launch is held |
| Live loop anchor, Drop alignment | `loop-anchor` declines; Drop alignment turns | Drop concerns the target's rotation, not the launch |

Per window: `exit-state`, `departure-vinf-latitude`, `departure-solver`, `not-outbound`,
`inside-exit-radius`, `departure-endpoint`, `tof-candidate`, `no-room-before-first`.

## 7. What the player sees

For every turned window: the ship lifts off from its own pad and flies its own ascent, parks, and
burns toward the planet it is going to this time. Just inside the edge of the launch planet's space it
waits (up to a Kerbin day, seconds under warp), moving with the planet, and then goes on. The launch
comes up to a day earlier than the countdown shows today; the countdown shows the new time. It reaches
the other planet when it does today. A landing that turns with its arrival may come down a few minutes
earlier than today (below).

| Mission | First window | Tenth window (number 9) |
|---|---|---|
| Kerbin to Duna | today: 84,000 km jump, escape 81 degrees off. After: no jump, 1 degree | 161 degrees off -> under 1 |
| Kerbin to Eve, tilted Eve 3 landing | 129 degrees off -> no jump, under 1; 1 in mid-course | 30 -> under 1; 2 in mid-course |
| Kerbin to Eve past the Mun | never turned (`launch-moon`): the jump stays, at the departure and no longer hours before it | the same |
| Kerbin to Moho | 104 -> no jump, under 1; 7 in mid-course | 68 -> 12, one arc |
| Kerbin to Eeloo | 169 -> no jump, under 1; 12 in mid-course | 52 -> under 1; 3 in mid-course |
| Kerbin to Dres | 119 -> no jump, under 1; 4 in mid-course | 87 -> under 1; 4 in mid-course |

Rules in plain words:

- A looped ship never jumps when it leaves its planet, or that window jumps once, when it leaves.
- It always starts from the pad it was launched from.
- The time it reaches the other planet does not move, and a dock and its delivery keep their instants.
- A turned landing can come a few minutes earlier: turning both ends in one solve changes the arrival's
  turn a little, and the ship waits that turn out before it comes down. Eve 3's first two windows land
  141 and 196 s earlier. The spot is the recorded one.
- A mission that starts by docking at a station near the launch planet, or that swings past the Mun
  on the way out, looks as it does now.

Where the wait stands (found by V10's control flight of 2026-12-22 and headless, fixed the same day).
The clock used to stand on the recorded exit instant itself. That instant reads as the Sun leg, so a
turned ship changed to the Sun leg at the START of its wait and stood there while the planet moved off,
0.4 to 3 spheres of influence, and joined it again at D_k. It now stands 60 s before the exit, inside
the last launch-side coast and at least 1 s after the last thing drawn over the ground
(`OrbitDepartureTurn.LaunchHoldUT`, stored on the unit's plan and read by every clock through
`GhostPlaybackLogic.LaunchHoldPhasePos`). A review found the second half of that rule: a fixed 60 s put
a burn of the last minute after the wait, the turn (psiD) off its path. 60 s is longer than the 30 s of game time the map's live orbit window
may run between two refreshes, so the line and the icon stay lit; a wait
moved under 30 s from the exit by such a burn may blink there above about 60x warp. Measured on seven flights, windows 0
to 3 (`DepartureHoldSeamTests`): 0.997 to 1.000 spheres from the planet through the whole wait, one
crossing, at D_k, with a gap of at most 1.5 km. Since 2026-12-23 the wait is the unit's, turned or not
(todo REAIM-UNTURNED-WAIT-LEAVES-PLANET, owner ruling 2026-12-23: wait beside Kerbin, jump once): a launch-held flight
that may not turn (eve-orbit, eve-gilly, duna-park) also waits beside its planet and jumps once, at D_k.
A unit whose last minute has no orbit to wait on waits on the exit, as before; launch and arrival
instants are the same in every case.

## 8. Build steps

Each is one PR, playback unchanged until P5.

| PR | Work | Tests |
|---|---|---|
| P1 (built 2026-12-22, todo REAIM-WINDOW-PICK-IGNORES-EARLY-LAUNCH) | The resolver answers by the drawn copy's cycle: `ResolveForFrame`, `TryResolveWindowSegments` and the piece twins take the cycle, called from `ParsekFlightPlaybackHost.cs:2601` and `:2642` and `GhostMapPresence.OrbitLines.cs:79` to `:175`; the early second ghost asks for its own cycle | primary and secondary in the borrow window get windows N and N+1; before the anchor, window 0; every other frame reads the same entry as before |
| P2 (built 2026-12-22) | The unit decision (section 6) and its log line; plan fields in the window digest; no solve yet | one cell per row of section 6, a census over the fixtures (`OrbitDepartureTurnEligibilityTests`: 20 of 23 re-aimed units eligible, duna-park `solar-park`, eve-orbit and eve-gilly `launch-moon`) |
| P3 (built 2026-12-22, switch `OrbitDepartureTurn.DepartureTurnSwitch` off) | The source answers both turns; the advance formula in `ComputePerLoopLaunchAdvanceSeconds`; raw advance exactly 0 on pad-snapped units; traps 2 to 5 of section 3. No unit carries a nonzero turn yet: `ReaimPlaybackResolver.WindowDecision.DepartureTurnDeg` is 0 until P5 solves it | a declined window followed by a turned one launches early and matches the countdown; every reader gives the same launch time for a fake turn (extend `ArrivalTurnSourceWiringTests`, `RouteLoopClockHoldArgWiringTests`); zero turn is bit-identical on all fixtures (`DepartureTurnClockTests`: an oracle worked out from the unit's numbers alone, windows 0 to 20, roomy and tight units) |
| P4 (built 2026-12-22, same switch, off) | Earlier pieces, dropped stages and probes at the launch planet turn with the window (`OrbitDepartureTurn.IdentifyLaunchPieces`, through the later pieces' own substitution and wrapper); the map line's anchor for turned launch orbits (`GhostMapPresence.ResolveLaunchTurnedMapOrbitSegments`). Live, not behind the switch: the flight ghost's recorded launch (`ReaimedTrajectory.DrawnSourceAt`) and the burn after a cut parking orbit (`GhostPlaybackLogic.ResolveLaunchCutShiftSeconds`) | `ReaimLaunchPieceTests`: on all 20 eligible units, windows 0 to 20, a made-up turn of up to 170 degrees: every turned launch orbit is as far from the recorded samples beside it as in the recording (worst recorded seam 12.75 m, worst change 2 mm; 168 to 399 hand-offs a unit), and the unturned orbit misses them; `LaunchCutShiftTests`, `ReaimRecordedLaunchTests` |
| P5 (built 2026-12-22, switch ON) | `BuildWindowSegments` calls the live solve (`ReaimPlaybackResolver.Departure.cs`), `ReplaceHeliocentricLeg` turns launch-body segments, decline = today; the early second ghost's map vessel, orbit and line on its own window; the Space Center's early launch on tight loops | `DepartureTurnResolverTests` (stock `Orbit` objects through the real resolver): the table of section 2 over windows 0 to 20 of eight fixtures, declined windows bit-identical, the early copy on its own window; `DepartureTurnClockTests` with the solved turn: every clock reader agrees on 20 units, windows 0 to 20; in-game cell `OrbitDepartureTurnInGameTest` (lane M2) for the sign on the live frame |
| P6 (written 2026-12-22, not flown) | Lanes | below; `DepartureTurnLaneSyncTests` holds each lane's warp targets and patterns to the units' own numbers and the code's own formatters |

Notes on what is built:

- P1 kept the recording for copy 0 before the anchor, because a window's flight trajectory had no climb.
  P4 gave every window its recorded launch (live, todo REAIM-LOOP-CLIMB-NOT-IN-WINDOW:
  `ReaimedTrajectory.DrawnSourceAt`) and deleted that rule, so copy 0 launches on window 0.
- P4, the pitfalls the arrival met, at the launch end. Framed checkpoints turned twice: a turned piece
  names its body (`ReaimedPieceTrajectory.TurnedConicBodyOf`), so the engine adds no turn of its own. An
  ending orbit made up from the unturned recording: refused for a launch piece too
  (`IsSwitchedOnLaterPiece`), and the wrapper turns the stored one. Turn-back bodies, wheels and nozzle
  glow: the same wrapper, unwrapped in the same places. A predicted fall to the ground: its node is left
  alone, because playback turns it with the planet by the replay offset, which holds the early launch
  (ruling R4b). A coast hole: refused by the unit decision. The pieces' link to the transfer member: set
  whenever either set is switched on. A recording named for a turn at both ends: the unit declines,
  `piece-not-turnable`.
- P4's live lanes, flown 2026-12-22 on 84fed2a33e: the second loop added to LH-1 (duna-park, the climb
  above the air) is green; LH-2 (dres-orbit, the burn between the parking orbits and the burn after the
  cut) is red on one pattern that took a coast flown under physics for a burn, corrected, re-flight owed.
- P4's cut shift is a function of recorded time (`LaunchCutClock`, one a loop unit): the draw stamps it on
  the ghost state, and every position read (far watch, zone distance and LOD, near-ghost rule) asks it for
  the time it reads. A new reader without a ghost state gets it from
  `GhostPlaybackLogic.ResolveLaunchCutOf`. The ghost CommNet node takes none: it stands for the real
  flight on the live clock, never for a loop copy.
- P5, the order inside a window: the centre solve and today's arrival solve run first and print their
  lines unchanged, then the joint solve of section 4 replaces the leg. A decline changes nothing. So the
  armed `sma`, `ecc`, `xfer-vs-X`, tilt, `soiEntryUT` and `departUT` readings of the arrival lanes do not
  move. The arrival-turn line keeps printing the arrival-only psiA; what is drawn, and a landing's wait,
  follow the joint one (1.6 degrees apart at most).
- P5, the early second ghost: its map vessel and orbit (`GhostMapPresence.ResolveCopyWindowSegments`)
  and its line (`GhostTrajectoryPolylineRenderer.cs`) ask for their own cycle's window.
- P5, the Space Center: it still never asks the resolver, and need not. It draws only recorded latitude
  and longitude near the pad, which the planet carries by the turn, and its clock already launches the
  turned window early. What was missing: on a loop so tight that the previous ship is still flying at the
  early launch, the pad stayed empty until the nominal start. The new launch is now drawn from the pad as
  a second copy there (`ParsekKSC.UpdateEarlyLaunchCopyKsc`).

Waits on: S2's parking-path arrival hold edits the same block of `MissionLoopUnitBuilder.cs`, so P2
and P3 come after it lands. The route's DELIVERY clock needs no edit: `RouteLoopClock`
passes the source and the hold arguments on whole, and a turned unit's docks keep their instants and
cursors (`DepartureTurnClockTests.ARoutesDeliveries_KeepTheirInstantsAndCursors`). One Logistics reader
does not follow: the Logistics window's next-launch countdown works out `anchor + k * cadence` itself
(`RouteOrchestrator.LoopClock.cs:229`), so it names the nominal start, up to a launch-planet day after the
ship leaves. It already does on every launch-hold route (todo ROUTE-COUNTDOWN-IGNORES-EARLY-LAUNCH).
P5 gives the pad-snapped routes an early launch too, so every turned route now has the wrong countdown
until the Logistics thread fixes it.

Proving lanes, no new flight needed. D0 is window 0's departure; the seam-crossing census measures a
re-aimed change only within a step of 600 s, so each lane crosses D0 at 1x. Bends are window 0's.

| Lane | Unit | What it adds |
|---|---|---|
| V10-dres-loop-arrival | launch hold, 119 -> 0 (39 with one arc) | 1x across D0 = 31,276,743 |
| V12A-eeloo-loop-arrival | launch hold, 169 -> 0 (10 with one arc) | 1x across D0 = 54,007,648 |
| V11A-moho-loop-arrival | pad-snapped, Moho, 104 -> under 1 | 1x across D0 = 3,361,722, launch 15,100 s early |
| V13A-jool-loop-arrival | launch hold, turned by 92 degrees | 1x across D0 = 34,417,886, launch 1,499 s early |
| V2-loop-arrival-dwell | pad-snapped, duna-direct, 81 -> 1 | nothing to fly: its departure dwell already crosses D0 at 1x with the map traced |
| V3L-eve3-landing-loop | pad-snapped, Eve, 129 -> 0 (11 with one arc) | 1x across D0 = 158,907,176, tracers on earlier; windows 0 and 1 both turned |
| V3L2-duna-landing-loop | pad-snapped, Duna landing | windows 0 and 1 turned at both ends; warp targets and the later pieces' psi moved |
| V3R-flight-arrival-reaim | duna-direct in flight | the engaged line only |
| M2-periodicity-solver | - | the in-game cell |

- The seam: `seam-crossing ... from=Kerbin to=Sun verdict=clean ... reaimed=true` with a ratio of at most
  0.005, and `census crossings=1 measured=1 jumps=0 ... unmeasured=0`. V10, V11A, V12A, V13A, V2 and V3L
  require it and forbid `verdict=jump` and `verdict=unmeasured` there. The control, the same steps with
  the turn off (`DepartureHoldSeamTests.TheLanesSteps_ReadTheLinesTheSpecRequires` flies them headless):
  a pad-snapped flight (V11A, V2, V3L, V3L2) reads `verdict=jump` with a ratio of 1.0001. A launch-held
  one (V10, V12A, V13A) changes to the Sun leg at the start of its own wait, hours before D0, so at the
  lane's steps it reads `verdict=unmeasured why=reaimed-seam-instant-unknown` (V10 flown that way
  2026-12-22_1951, V12A) or no crossing at all (V13A). Either is red.
- All but M2: `departure turn engaged member= window= psiD= left= advance=`, once per window, the
  numbers pinned from the unit; V10, V12A and V3L also the early `relaunchUt`.
- V3R does not read the flight-side `[ReaimSeam]` line at D0, as first planned here: its observer is
  parked at Duna, the ghost at Kerbin is hidden by distance there, and a hidden ghost is not sampled.
- Nothing armed at an arrival had to be loosened (see P5 above). Moved: V3L2's two `later piece turned`
  psi values, V3L's and V3L2's warp targets, M2's tally.
- V26T-interbody-route-ts-arrival: its Duna route turns, but the lane never moves the clock and pins no
  re-aim or delivery reading, so nothing moves. A turned route's delivery instants and cursors are held
  headless (`DepartureTurnClockTests`).

## 9. Not covered

- The bend of section 5 on missions whose arrival does not turn, and the speed change at the edge.
- What the two-body model leaves out: the live solve reads stock orbits. The arrival turn's live cell
  met the same model to rounding; the launch side's live cell is written, not flown.
