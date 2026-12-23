# Plan: the transfer plane of looped interplanetary missions (track S, step S8)

Status 2026-12-22: steps T1 to T5 BUILT, not flown. A looped flight whose arrival turns, into orbit
or to a landing, folds its Sun leg where that makes the largest corner smaller, and the same solve turns
its departure (step T5, `OrbitDepartureTurn.SolveJoint`). The owner ruled on the mid-course corner
(section 7). Todo
REAIM-TRANSFER-PLANE-KINK; weaknesses W7 and W6 of
`docs/dev/research/reaim-loop-solver-weaknesses-2026-12-18.md`. It builds on the arrival turn
(`OrbitArrivalTurn`) and the departure turn (`plan-reaim-departure-restitch.md`, step S3).

## 1. The fault and the answer

Each loop window draws the Sun leg as ONE conic between two points. Its plane is the plane through
those points and the Sun. When the leg sweeps close to 180 degrees, a target a little above or below
the launch planet's plane makes that plane stand steeply, so the leg leaves the launch planet and
meets the target going steeply up or down. The two turns about the spin axis cannot remove an up/down
angle: it stays as a kink at each SOI edge, and above 60 degrees the arrival is not turned at all and
keeps today's one-SOI jump.

All six recorded flights to a tilted planet were flown another way: flat in Kerbin's plane, then a
correction burn that changed the plane (Eve at 0.60 of the flight, Eve 3 at 0.14, Moho 0.49, Eeloo
0.28, Jool 0.29, Dres 0.38).

The answer: draw the leg as it is flown, two arcs. Take one flat conic that sweeps the right angle in
the right time and fold it about the line from the Sun through a chosen point. The first arc stays in
the launch planet's plane; the second goes from the fold to the target. Both arcs have the same size,
shape and speed at the fold. Departure instant, time of flight and arrival instant do not change.
What is added is one corner in mid-course.

## 2. Measurements

Two-body stock planets, the product's Lambert solver, windows 0 to 20 of each fixture's real loop
unit, both ends on their turned SOI shells (three passes). `BrokenPlaneTransferTests` pins the counts.

Tilt of today's leg against each planet's orbit plane, centre to centre, degrees, median / largest:

| Fixture | Against launch plane | Against target plane |
|---|---|---|
| duna-direct | 0.1 / 0.1 | 0.1 / 0.1 |
| duna-one | 0.4 / 16.7 | 0.4 / 16.7 |
| eve-orbit | 14.1 / 25.2 | 14.4 / 25.1 |
| eve3-landing-stock | 2.3 / 3.5 | 2.3 / 3.4 |
| moho-orbit | 11.5 / 77.8 | 15.0 / 78.9 |
| eeloo-orbit | 7.7 / 23.3 | 6.9 / 27.4 |
| jool-orbit | 3.3 / 9.0 | 3.6 / 9.3 |
| dres-orbit | 16.8 / 88.1 | 17.1 / 91.1 |

Corners the player would see with both turns built, degrees, median / largest. Folded, the first arc
is in the launch planet's plane, so the departure corner is 0.1 or less (duna-one 1.3, eve3 0.3: what
the recorded escape itself points up or down).

| Fixture | One arc: departure | One arc: arrival | Folded: mid-course | Folded: arrival | Fold sits at (fraction of the flight) |
|---|---|---|---|---|---|
| duna-direct | 0.6 / 0.8 | 0.4 / 0.7 | 0.1 / 0.1 | 0.1 / 0.6 | not used by the rule |
| duna-one | 3.1 / 64.9 | 1.9 / 49.1 | 0.1 / 0.3 | 0.1 / 1.2 | 0.03 to 0.12 |
| eve-orbit | 63.2 / 66.4 | 52.8 / 58.0 (16 of 21 not turned) | 2.0 / 2.1 | 1.7 / 14.7 | 0.11 to 0.96 |
| eve3-landing-stock | 21.8 / 31.7 | 25.4 / 38.3 | 1.8 / 2.1 | 2.0 / 24.2 | 0.05 to 0.97 |
| moho-orbit | 33.4 / 47.0 | 26.5 / 66.9 (8 not turned) | 5.7 / 7.5 | 5.9 / 23.8 | 0.12 to 0.98 |
| eeloo-orbit | 20.4 / 67.1 | 16.0 / 24.2 | 4.2 / 12.8 | 8.4 / 24.4 | 0.03 to 0.62 |
| jool-orbit | 16.6 / 41.4 | 4.1 / 17.0 | 1.0 / 1.9 | 1.1 / 6.0 | 0.02 to 0.82 |
| dres-orbit | 53.6 / 76.3 (1 not turned) | 29.9 / 44.9 | 4.2 / 6.0 | 4.1 / 19.2 | 0.02 to 0.76 |

"One arc" here is the solver's own conic. On windows where today's tilt guard re-pins the leg flat
(8 of duna-one, 7 of jool, 1 of eve-orbit), the departure plan's leg is flatter than this at the
start, and the arrival is then not turned.

Compared with doing nothing, over the 168 windows:

| | One arc, both turns | With this plan's rule |
|---|---|---|
| Every corner at most 10 degrees | 40 | 152 |
| Every corner at most 30 degrees | 100 | 168 |

All ordered pairs of stock planets (42 pairs, 21 windows each, a Hohmann time of flight, recorded
exit and entry level with the equator, centre to centre): every corner at most 10 degrees in 72 of 882
windows with one arc and 822 folded; at most 30 degrees in 276 and 877. A fold exists in every one. The
departure corner is then at most the launch planet's own tilt (7 at Moho, 6.2 at Eeloo). Arrivals at
Dres and Eeloo from the outer planets keep the largest corners (up to 44).

### What limits it

- A few arrivals keep a corner over 10 degrees (16 of 168). They are windows where the ship meets the
  target near the line where the two orbit planes cross: the plane change then belongs at the target
  itself. Eeloo has 10 of them: its recorded arrival came in 15 degrees up.
- A fold exactly on the crossing line puts the second arc in the target's plane, but 31 of 168 windows
  have no usable crossing on the way. The best-point scan covers those too.
- Folding at the recorded burn's instant would match the engine plume but leaves arrival corners up to
  82 degrees at Moho and 28 at Eve. Not recommended.
- Moho past window 130 has no fold in 13 of windows 131 to 200: the whole-day window spacing (W12, step
  S10) has by then drifted the sweep to 10 degrees. Such a window keeps one arc.

### One plane, but another time

Moving the departure or the flight time instead (centre to centre, the best choice in the range, windows
with a departure corner at most 10 degrees, of 21):

| Fixture | Today | Flight time 6% | Flight time 20% | Departure 1 day | Departure 20 days | 20 days and 20% |
|---|---|---|---|---|---|---|
| eve-orbit | 1 | 3 | 11 | 0 | 3 | 16 |
| eve3-landing-stock | 4 | 5 | 14 | 4 | 12 | 21 |
| moho-orbit | 2 | 8 | 20 | 3 | 19 | 21 |
| eeloo-orbit | 5 | 6 | 9 | 5 | 5 | 5 |
| jool-orbit | 6 | 9 | 17 | 7 | 17 | 21 |
| dres-orbit | 1 | 2 | 5 | 1 | 3 | 6 |
| duna-one | 14 | 21 | 21 | 15 | 21 | 21 |

(The pick was the smallest departure corner and arrival corner together, so a count can fall.) The
window rules allow none of these on the direct path: D_k keys the resolver, the cadence and the route
clock, and the leg is drawn over the recorded span, so another flight time ends off the planet. What
helps would need shifts of weeks. Rejected.

## 3. W6, the Lambert solver: closed

Nothing is lost to it today. `UvLambert` (Newton with the bracketed fallback of #3308) against an
independent solver (the Lancaster-Blanchard time equation by bisection, written for the test), all 42
stock pairs:

| Scale | Windows 0 to 200, one time each | Refused | Different answer | Windows 0 to 20, 80 other times up to 20% off | Refused | Different answer |
|---|---|---|---|---|---|---|
| 1 | 8,442 | 0 | 0 | 70,560 | 0 | 0 |
| 2.5 | 8,442 | 0 | 0 | 70,560 | 0 | 0 |
| 10 | 8,442 | 0 | 0 | 70,560 | 0 | 0 |

- Largest relative difference 8.3e-7. The bracketed fallback served about 50 and 3,900 of them.
- The guard within 1e-6 of 0 or 180 degrees was never hit.
- On the real schedules of seven fixtures, windows 0 to 200, the recorded time of flight is accepted
  every time: no faithful fallback and no other flight time.
- A rescaled system (lengths x s, gravity parameter x s squared) is the same problem in other units, so
  the answers match by construction; the run checks the absolute thresholds.

A Gooding or Izzo port would recover no window. It would also not touch W7: every single-revolution
solver returns the same plane. The parking-departure path and in-game stock orbits were not part of
this run.

## 4. The rule per window

1. Solve the centre leg as today, with today's guards. A window that fails them keeps today's look.
2. Build the one-arc leg with both turns. If every corner of an end that turns is at most 5 degrees and
   no end is left unturned for its latitude, keep one arc.
3. Otherwise choose the fold once, on the centre points: scan the launch planet's plane in 1 degree
   steps, 5 to 175 degrees of arc on each side, 2 to 98 percent of the flight, and take the point whose
   larger one of mid-course corner and arrival corner is smallest. Measured, it stays about 2 SOI
   radii or more from both planets.
4. Move both ends onto their SOI shells in the usual three passes with the fold direction held, so it
   cannot hop between passes.
5. Take the folded leg only when its largest corner is smaller than the one-arc leg's. Otherwise, or
   with no fold, or when a gate of either turn fails: one arc, as step S3 draws it, with a logged reason.
   Two arcs that turn an end one arc leaves unturned are taken whatever their corners. A window whose
   fold fails never loses its departure turn: no jump comes before a small corner.

The rule is a pure function of the window, so every reader gets the same answer from the cached entry.
A Duna window under step 2 is bit-identical to a build without the fold.

## 5. How it composes with the two turns

The fold hands both turns ordinary departure and arrival velocities, so neither needs a new idea. psiA,
psiD, their gates and the clock rules stay.

As built (T5): the centre solve and the arrival's own solve run first and print their lines. Then
`OrbitDepartureTurn.SolveJoint` solves one arc with both ends turned, and, where section 4 asks for it,
`OrbitArrivalTurn.TryFold` with the first arc starting at the turned SOI exit; section 4 picks. The
joint answer replaces the leg, both turns and the `transfer plane:` line. Both ends declined: the
arrival's own answer stands, bit for bit. A mission that turns at one end only gets that end's own
answer, bit for bit: an arrival that may not turn (a moon mission, a station) never folds, and a
departure that may not turn (a pass by the Mun) leaves the fold of T4 as it was.

### Measured together

`JointTransferResolverTests`: the real resolver on stock `Orbit` objects, read back from the drawn
segments, windows 0 to 20. "Jumps" are windows with a jump of one SOI radius at the launch edge / at
the target edge. Bends are degrees, median / largest, the whole angle between the ship's direction and
the leg's (section 2's corners are the up/down part). The seven missions that may turn at both ends:

| Fixture | Build | Jumps | Bend at the launch edge | Bend at the fold | Bend at the target edge | Largest bend of a window |
|---|---|---|---|---|---|---|
| duna-direct | departure alone | 0 / 0 | 0.6 / 0.8 | - | 0.4 / 0.7 | 0.6 / 0.8 |
| | fold alone | 21 / 0 | 113.8 / 179.2 | - | 0.4 / 0.7 | 113.8 / 179.2 |
| | both (0 folded) | 0 / 0 | 0.6 / 0.8 | - | 0.4 / 0.7 | 0.6 / 0.8 |
| duna-direct-landing | departure alone | 0 / 0 | 0.6 / 0.8 | - | 0.5 / 0.7 | 0.6 / 0.8 |
| | fold alone | 21 / 0 | 113.9 / 179.2 | - | 0.4 / 0.7 | 113.9 / 179.2 |
| | both (0 folded) | 0 / 0 | 0.6 / 0.8 | - | 0.5 / 0.7 | 0.6 / 0.8 |
| eve3-landing-stock | departure alone | 0 / 0 | 21.8 / 31.7 | - | 25.4 / 38.3 | 28.1 / 38.3 |
| | fold alone (T4: no landing folds) | 21 / 0 | 86.4 / 156.5 | - | 25.1 / 37.7 | 86.4 / 156.5 |
| | both (20 folded) | 0 / 0 | 0.2 / 0.5 | 2.0 / 2.1 | 2.0 / 24.1 | 2.1 / 24.1 |
| moho-orbit | departure alone | 0 / 8 | 33.4 / 47.0 | - | 40.2 / 116.3 | 40.2 / 116.3 |
| | fold alone | 21 / 0 | 106.8 / 175.8 | 6.2 / 7.4 | 5.8 / 16.9 | 106.8 / 175.8 |
| | both (20 folded) | 0 / 0 | 0.0 / 11.7 | 6.2 / 7.5 | 5.9 / 16.4 | 6.2 / 16.4 |
| eeloo-orbit | departure alone | 0 / 0 | 20.4 / 67.1 | - | 16.0 / 24.2 | 24.2 / 67.1 |
| | fold alone | 21 / 0 | 74.1 / 175.2 | 5.0 / 12.8 | 8.3 / 24.2 | 74.1 / 175.2 |
| | both (15 folded) | 0 / 0 | 0.0 / 15.6 | 5.0 / 12.8 | 8.4 / 24.2 | 8.5 / 24.2 |
| jool-orbit | departure alone | 0 / 7 | 6.7 / 41.4 | - | 14.4 / 153.8 | 35.4 / 153.8 |
| | fold alone | 21 / 0 | 92.0 / 176.9 | 1.2 / 1.9 | 1.1 / 5.0 | 92.0 / 176.9 |
| | both (19 folded) | 0 / 0 | 0.0 / 2.1 | 1.2 / 1.9 | 1.1 / 5.0 | 1.7 / 5.0 |
| dres-orbit | departure alone | 1 / 0 | 54.7 / 92.7 | - | 29.9 / 44.9 | 54.7 / 92.7 |
| | fold alone | 21 / 0 | 85.8 / 167.4 | 4.3 / 6.0 | 4.0 / 19.2 | 85.8 / 167.4 |
| | both (19 folded) | 0 / 0 | 0.0 / 11.8 | 4.3 / 6.0 | 4.1 / 19.2 | 4.3 / 19.2 |

| 147 windows of those seven | Departure alone | Fold alone | Both |
|---|---|---|---|
| No jump at either edge | 131 | 0 | 147 |
| Every bend at most 10 degrees | 47 | 3 | 133 |
| Every bend at most 30 degrees | 93 | 19 | 147 |

- In no window is the largest bend over either feature's alone. One bend of it can be: in 8 windows the
  arrival bends 1 to 7 degrees more than with the departure turn alone, and the departure far less.
- Dres window 18, the one the departure turn declines (straight up out of Kerbin's plane), turns when
  folded: `reason=fold-turns-departure`. No window of these missions declines now.
- Landings fold: Eve 3 goes from 28 to 2 degrees (median of the largest bend) with the wait at the edge,
  the dropped stages and the touchdown following the drawn turn through the same source. Duna landings
  keep one arc, `corners-small`.

The other five missions keep one feature's own answer:

| Fixture | Why | Jumps | Launch edge | Fold | Target edge |
|---|---|---|---|---|---|
| duna-one | the arrival may not turn (`landing`) | 0 / 21 | 1.3 / 5.8 | - | 83.7 / 171.9 |
| duna-ike | the arrival may not turn (`moon`) | 0 / 21 | 0.6 / 0.8 | - | 105.0 / 170.9 |
| eve-orbit | the departure may not turn (`launch-moon`) | 21 / 0 (21 / 17 without the fold) | 85.9 / 175.9 (85.9 / 113.5) | 2.0 / 2.1 | 1.7 / 14.3 (82.3 / 101.1) |
| eve-gilly | neither end | 21 / 21 | 85.6 / 113.5 | - | 89.2 / 102.2 |
| duna-park | neither end | 21 / 21 | 102.5 / 178.6 | - | 75.9 / 166.3 |

On eve-orbit the departure keeps its jump, and the angle across it is larger with the fold than without
in 10 of 21 windows (window 0: 108 to 137, at most 176) and smaller in 9: the rule there weighs only the
up/down corner, because a departure that is not turned points any way round. The fold takes the arrival
jump away in 17. T4 already did this; T5 does not change it.

### By the solve alone

Windows 0 to 20 whose end is left at the planet's centre (it keeps the jump), whether or not the product
lets that mission turn there:

| Fixture | Arrival today | Arrival folded | Departure (S3, one arc) | Departure folded |
|---|---|---|---|---|
| duna-direct | 0 | 0 | 0 | 0 |
| duna-one | 8 (tilt-repin) | 0 | 0 | 0 |
| eve-orbit | 17 (16 vinf-latitude, 1 tilt-repin) | 0 | 0 | 0 |
| eve3-landing-stock | 0 | 0 | 0 | 0 |
| moho-orbit | 8 (vinf-latitude) | 0 | 0 | 0 |
| eeloo-orbit | 0 | 0 | 0 | 0 |
| jool-orbit | 7 (tilt-repin) | 0 | 0 | 0 |
| dres-orbit | 0 | 0 | 1 (latitude 87) | 0 |

So all 40 arrivals that keep a jump turn, Eve's 17 and Moho's 8 among them. 32 of them are on missions
whose arrival the product turns; duna-one's arrival is not eligible (its row is what the solve would say). The other gates (inbound, outbound,
inside the entry or exit radius) never fire on a folded window.

- The tilt guard exists to hide the steep plane. A folded window bypasses its re-pin and the
  `tilt-repin` decline; its log lines stay, because the centre solve still runs first.
- S3's open question (turn windows whose kink stays over 30 degrees?) loses its subject: folded, no
  departure corner is over 1.3 degrees.
- psiA and psiD move in folded windows. A landing's extra wait follows psiA through the same source.
- The arrival latitude limit is 60 degrees in code (`ArrivalRestitch.MaxEntryLatitudeDeg`); the comment
  on `OrbitArrivalTurn.MaxVinfLatitudeDeg` says 80. Correct the comment in step T2.

## 6. Who assumes exactly one Sun segment

Read in code on `4075d61db9`, and again after the build on main of 2026-12-22.

| Reader | Assumes one? | What to do |
|---|---|---|
| `ReaimPlaybackResolver.BuildWindowSegments` | YES: one `transferOrbit` | carry an optional second orbit and the fold instant |
| `ReaimSegmentAssembler.ReplaceHeliocentricLeg` (`:371`) | YES: one `transferSegment`, every Sun coast in the window collapses into it | overload with a second arc; first arc ends and second starts at the fold; no second arc = today's path untouched |
| Coalescing, `TrajectoryMath.CoalesceSameOrbitFragments` (called by the assembler, `ChainAssembler`, `PhaseFactory` and the polyline) | merges neighbours whose angles differ by 0.01 degree or less; both arcs share size and shape, so only the angles keep them apart | a pair it would merge is refused as `fold-too-small` before it is stored (only a target in almost the same plane, Duna, can come near) |
| `GhostTrajectoryPolylineRenderer.IsLegSupersededByReaimedConic` | YES, a trap: it hides a recorded correction-burn leg only when ONE Sun segment spans it. A fold inside the burn would leave the old leg drawn, far off the path | test the union of touching Sun segments |
| `GhostMapPresence.ExpandStoredBoundsAcrossEquivalentSegments` (the clip of the drawn line and the icon's window) | YES, a second trap, found in the build: it widens the applied window over the recorded coast's equal fragments. The recorded coast starts with the first arc and runs past the fold, so the first arc was drawn on past it (9 of 20 folded Eve windows, 4 of 20 Moho, 14 of 15 Eeloo, 14 of 19 Jool, 15 of 19 Dres) | not widened when the window ends where a built window changes orbit around the same body (`ReaimPlaybackResolver.IsBuiltOrbitChange`: two touching pieces around one body that are not the same orbit to the map, so a line still runs on over a split predicted descent) |
| `ReaimEndToEndInGameTest` (`AssertSaneWindowSegments`) | 3 segments, but its hand-built plans are not turn-eligible, so they never fold | nothing |
| `ReaimWindowDigest` | hashes inputs only | nothing: no plan flag was added. The switch is a constant, and the turn flags, the parking orbit and the exit instant it reads are hashed already |
| Seam census, `MapRenderProbe.ComputeSeamEndpointGeometry` | no: `FindCrossBodySuccessorIndex` steps over a same-body split. On the first arc it answers `reaimed-seam-instant-unknown`, so the arrival seam is judged only from the second arc. YES, found by the flights of 2026-12-22: the drawn orbit follows its seed one frame late, so on the frame after the fold it read the first arc at the arrival (`outsideSoi=1`, ratios 57.1 Moho, 3.35 Eve, 1.02 Jool, 108 Dres, 39.9 Eeloo, the first arc's own numbers to the digit; the second arc reads 0.909 to 1.000). The path drawn was right | the census waits until the orbit has its seed (`MapRenderProbe.WaitsForSeedOrbit`, at most 30 frames, then it measures what is drawn) |
| `SeamCrossingTracker` | no: counts body changes | measures the fold too, as a hand-over between two orbits of one body: `seam-join ... body=Sun verdict=clean|gap gap= tol=1000m`. Not counted as a crossing |
| `ForwardRenderWindow`, `SelectForwardArcSegmentIndices` | no: runs to the next body change, any number of arcs | nothing; the arc ahead of the fold is drawn by the forward pass |
| `ChainAssembler`, `ShadowRenderDriver` | no: marks generated segments by body | nothing |
| Flight ghost, map ghost, Tracking Station | no: they pick the segment under the clock | the icon must not jump at the fold: position is continuous, the orbit reseeds |
| Route clock, `RouteLoopClock` | no: reads recorded instants and the arrival turn | nothing; no edit under `Logistics/` |
| S4 landing restitch (parking departure) | reads `transferOrbit` at the SOI entry | parking departures stay one arc at first |

Also read, nothing to do: the far camera (follows the ghost's position; its orbit maths use the
segment under the clock or the recorded predicted tail), ghost CommNet (positions only), the
faithful-parity lens (skips a re-aimed seed), `TryResolveReaimedCoveringSegment` (finds the segment
under the clock).

Two things to check when building: an arc in Kerbin's plane has zero inclination, so its LAN is
arbitrary and `ReaimOrbitSegmentConverter.ToSegment` must round-trip it; and the engine plume of a
recorded correction burn plays at its recorded instant, not at the fold (today it plays on a leg with no
corner at all).

## 7. What the player sees

- A looped ship leaves its launch planet level, along the planets' plane, as it was flown, with no jump
  at the edge of the planet's space. (A flight that passes the Mun on its way out still jumps there.)
- Part way to a tilted planet its line has one small corner: about 2 degrees for Eve, 1 for Jool, 4 to 6
  for Moho, Dres and Eeloo, at most 13.
- It arrives without the jump at the edge of the planet's sphere in every window measured of the
  missions whose arrival turns, and mostly without a visible kink: 133 of 147 windows have no bend over
  10 degrees, none is over 24 (Eeloo arrivals keep 10 to 24 in 10 of 21).
- Landings too: a looped Eve landing meets its planet with a bend of 2 degrees, not 25, and still comes
  down on its recorded spot.
- Duna loops look as they do now, except windows where the line stood steeply.
- Arrival and delivery times do not change. The launch time of a folded window moves with its departure
  turn (still up to a day early), a landing by as much as the drawn arrival turn moves (Eve 3: 42 s in
  window 0). No recording changes. No new UI.

OWNER RULING 2026-12-22 (18:05Z): option A. A looped flight to a tilted planet may bend slightly in
mid-course where that makes the path smoother. The options he chose from:

- A (chosen): yes, wherever it makes the largest corner smaller. 168 of 168 measured windows then
  stay under 30 degrees, and no arrival jumps.
- B: only where the ship would otherwise jump at the arrival (32 of 168 windows). Fewer changed lines,
  but steep kinks stay at most departures.
- C: no. The kinks at the planets stay up to about 75 degrees, and Eve arrivals jump in 17 of 21 windows.

## 8. Is a second segment per window worth it

Yes, for tilted targets. It costs one more orbit segment per folded window, at most 171 more Lambert
solves for each scan, two scans in a window that turns at both ends (cached), and changes in four
production places. It removes the largest corner left after S3 and the last 32 arrival jumps of missions
whose arrival turns. For Duna alone it would not be.

## 9. Build steps

| PR | Work | Tests | Lane |
|---|---|---|---|
| T1 (built) | Two-arc overload of `ReplaceHeliocentricLeg` with the `fold-too-small` test; `IsLegSupersededByReaimedConic` over the union. No caller passes a second arc | assembler cells: gap 0 at the fold, one-arc output bit-identical; a burn leg across the fold is hidden | none |
| T2 (built) | The folded solve inside `OrbitArrivalTurn` and the rule of section 4, behind a switch that ships off; the 60 / 80 comment | fixture windows through the product's own solve, same counts as section 5 | none |
| T3 (built) | Resolver: second stock orbit, endpoint accept on the fold and on the SECOND arc's end (a miss is solved again as one arc, `reason=fold-<which>`), one log line per window (below) | `ReaimResolverStockOrbitTests`: the real build headless on stock `Orbit` objects, zero-inclination round trip; worst gap 0.0 m at the fold, 13 m at the arrival | M2: the Moho cell folds its first window |
| T4 (built, not flown) | Switch on for orbit arrivals (`OrbitArrivalTurn.ShippedFoldPolicy`; landings `ShippedLandingFoldPolicy`, on since T5); the drawn line of the first arc ends at the fold | the shipped policy per fixture, the line bound over 21 windows, each new lane pin against the line the code writes | V11A, V10, V12A, V13A, V8 |
| T5 (built, not flown) | Both ends and the fold in one solve (`OrbitDepartureTurn.SolveJoint`, applied by `ReaimPlaybackResolver.ApplyDepartureTurn`); landings fold (`ShippedLandingFoldPolicy = WhereSmaller`) | `JointTransferResolverTests` (section 5's tables, Moho window 0, a fold that fails keeps the departure turn, one-end missions bit-identical), `DepartureTurnResolverTests` with and without the fold, `DepartureTurnClockTests` with the solved turn, `DepartureTurnLaneSyncTests` | V10, V12A, V13A, V11A, V3L, V3L2 |

Log line for T3, so a lane can prove it: `transfer plane: member=<id> window=<k> legs=two|one
reason=<..> foldUT=<ut> mid=<deg> arrive=<deg> depart=<deg>` (Info, tag `Reaim`). `reason` is
`fold-turns-arrival`, `fold-turns-departure`, `fold-smaller`, `corners-small`, `one-arc-smaller`, the
fold's refusal (`fold-too-small`, `fold-<gate>`), or why no turn applies. The line speaks of the drawn leg:
`depart` is the bend left after the departure turn where the window has one.

Folded windows as shipped, of windows 0 to 20: Eve 20, Eve 3 landing 20, Moho 20, Dres 19, Jool 19,
Eeloo 15, Duna 0 (bit-identical to the build without the fold). Missions with a moon part or a Sun park
keep one arc.

What each lane must prove:

- All of V8, V10, V11A, V12A and V13A: `seam-join ... body=Sun verdict=clean`, the two arcs meeting within
  1000 m in the game, and no `verdict=gap`.
- V11A (Moho window 0, today `centre(vinf-latitude)`): `legs=two`, `arriveAnchor=shell`, the arrival seam
  census `outsideSoi=0` read on the second arc, no `icon-jump` and no `line-blink` across the fold. Its
  mid-transfer jump (4,584,797) is on the first arc, so the lane now also plays the fold (5,497,743)
  with the clock running and stops once on the second arc, where the census can read.
- V10, V12A, V13A (window 0 folds in the model): `legs=two` and the same census and trace rows. These
  three and V11A with the clean crossing of Kerbin's edge onto the first arc. Their `tilt-correction` and
  `departUT=` tokens should stand, because the centre solve still runs.
- V8 (Eve): `arriveAnchor=shell` on a window that declines today.
- V3L (Eve 3): `legs=two reason=fold-smaller` in windows 0 and 1, both edges clean, both dropped stages
  turned with the ship, no anomaly across the fold (passed at 100000x) and down to the touchdown.
- V3L2 (Duna): `legs=one reason=corners-small` and every other token unchanged.
- To pin from the first green runs: `foldUT`, `mid`, `arrive`, `depart` of each lane, and the `psiD`,
  `left` and `advance` of V10, V12A and V3L.

## 10. Not covered

Parking departures, moon systems (owner ruling: no per-leg solve there), and a second fold for
arrivals near the crossing line. All numbers are from the two-body model.
