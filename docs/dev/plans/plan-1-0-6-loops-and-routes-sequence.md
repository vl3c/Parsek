# Plan: the order of the remaining 1.0.6 route, path-solving and mission loop work

READ FIRST (2026-12-23): HISTORY of what was built. The order of everything still open, for loops and
routes, is `plan-one-launch-planner.md` section 4, and only there. A row or task below that is not
marked built is carried over there. Owner decisions: `docs/dev/supply-routes-index.md` section 5.

Written 2026-12-20 on main 8c707d52d. The owner listed what is left of supply routes, the loop
path solver and mission loops on 2026-12-20 and answered (14:45Z): "these all look like things we
can work during the next few days and integrate in this version; lets update the related todos
and plans so we know exactly what has been done and what comes next in which sequence". So
everything below is 1.0.6 work, including the items the plans had put after 1.0.6 (destination
lock steps 6 and 7, instant docks step 5).

This page is the ORDER only. Each item keeps its own plan or todo entry, which stays the authority
for the how:

- Routes: `plan-routes-1-0-6.md` (tasks T1.x to T7.x, rev 3), with `plan-route-warp-catch-up.md`,
  `plan-route-destination-lock.md`, `plan-route-instant-docks.md` and todo `ROUTES-FINISH-1-0-6`.
- Path solver: `docs/dev/research/reaim-loop-solver-weaknesses-2026-12-18.md` (weaknesses W1 to
  W13, each with a status line of 2026-12-20) and the re-aim todo entries.
- Mission loops: the todo entries named in track L.

## 1. Rulings and rules of 2026-12-20

- Q1, a supply route A to B to C (card 14:43Z "Wait docked at B"): the ship leaves A when B lines
  up, waits docked at B for whole B laps until C lines up, then flies B to C as recorded; each leg
  runs on its own station timing ladder. Lock plan step 6 (task T2.6), now in 1.0.6.
- Every remaining step on this page is in 1.0.6 (14:45Z, quoted above).
- No Fable review unless the owner asks for one (14:34Z). Every PR still gets one clean-context
  review before it merges, and a behaviour change still needs a green lane.
- One leased KSP copy in total, flights one after another, while the owner plays (14:35Z).
- W2, a mission longer than its window launching only every Nth window (Dres 2, Jool 3, Eeloo 5):
  build the overlapping copies so it launches every window, in 1.0.6 (14:56Z: "yes, this version").

- 2026-12-23 17:38Z, the order of work for every timing rule: the simulator
  (https://vl3c.github.io/Parsek/, `tools/route-simulator/`) first, then the design docs, then the
  game. A PR that changes route or loop timing updates the simulator with it.
- 2026-12-23, the decision on loops and routes (19:09Z to 20:44Z): one launch planner and one design
  rule. The player's own flight is the design: every part of it stays, in its order; Parsek turns
  the parts, trims the waits and aims the arcs between them, for looped missions and supply routes.
  Between stations a route may also circle for up to 2% more fuel. The rules of every situation are in `docs/dev/route-and-loop-rules.md`, the steps
  and their order against tracks R and S in `plan-one-launch-planner.md`; where that plan and this
  page differ, that one holds.

## 2. Questions answered on 2026-12-20

Nothing on this page waits on the owner now.

Ruled 2026-12-20 14:57Z (card "Same station stop"): T6.6, a re-dock flown from the station half
(the player flies the station back onto the tanker) is the same station: the flipped dock window is
mapped to its station by the part sets and treated like any re-dock there (folded into that
visit by the repeated-docking rules), never a stop named after the tanker itself. Built 2026-12-22.

Ruled 2026-12-20 14:57Z (card "Yes, at one planet only"): F3, when two stations round one planet
are out of step, the route may fly a new transfer the solver computes (a Lambert solve) from the
live start station to the live destination, rung 3a, within the rung 3 limit (at most 10% more
delta-v or 5 m/s), the extra fuel charged to the source. Inside moon systems the "no per-leg
Lambert" ruling still holds.

## 3. In flight now (2026-12-20)

| Work | Where | Next |
|---|---|---|
| Dropped stages turn with a looped landing ship (W1 riders) | MERGED, PR #3358 | the PARSEK-FAIL (anomaly) of lane W1E-eve3-landing-loop flown 2026-12-20 on an earlier head is still to be read and filed if it is real |
| Fixture T5.0f, two stations with a whole-lap phasing coast | MERGED, PR #3359 (fixture `station-phasing-recorded`) | the direct-hop flight for T2.5: lane `PHC-1-station-direct-coast-record` flown green `2026-12-22_0559`, fixture `station-direct-recorded` committed, its route lane `LSD-12-route-direct-hop-laps` authored, first flight owed |
| Close `SPLIT-RULE-MUTATIONS-UNCAUGHT` (docs only) | MERGED, PR #3361 | nothing |
| A two-station route's ghost docks a few hundred metres off the destination port | todo `ROUTE-APPROACH-ANCHORED-TO-START-STATION` | its own thread; fix and lane |
| A faithful looped Eve mission's map icons jump after a short time jump | todo `V8F-ICON-TELEPORT-AFTER-INERTIAL-JUMP` | its own thread; lane V8F red on main since #3298 |
| The Mission Profile shows three rows for one EVA on the surface | todo `PROFILE-EVA-ONE-ROW` | its own thread (outside routes and loops) |

## 4. Track R: supply routes

Done since 2026-12-16: warp catch-up steps 1 and 2 (#3316, #3321, #3336); destination lock steps 1
to 3 with the station timing ladder, rungs 1 and 4 (#3317, #3323, #3339, #3349, #3351, #3353,
#3356; lanes LSD-5, LSD-6, LSD-7, LSD-8, LSD-10 green); instant docks step 1a, the docked-stay
reader (#3320); the trim build fixes and mining windows on a resumed recording (#3318, #3322);
a refinery's input charged (#3331); the forward jump no longer turns orbits (#3332).

| Step | Tasks | What the player gets | Waits on |
|---|---|---|---|
| R1 | T5.0f (PR #3359, merged 2026-12-20; the direct-hop lane PHC-1 flown green `2026-12-22_0559`) | the fixture rung 2 is built on | nothing |
| R2 | `ROUTE-APPROACH-ANCHORED-TO-START-STATION` | the route ship docks at the destination's port, not beside it | nothing (in flight) |
| R3 | T2.4, lock step 4 | rung 2: a route waits extra whole laps of a coast it already flew, so two stations line up sooner (built 2026-12-21, lane LSD-11) | R1 |
| R4 | T2.5, lock step 5 | rung 2 on a direct transfer under one lap | R3 |
| R5 | T1.3, T1.4, T1.6, then T1.5 | warp catch-up rest: compact run rows, one Route History summary row for a long catch-up, cargo landing at each caught-up run's instant (built 2026-12-22), the rest of its lanes (T1.5: IR-6b and RVR-22's warp half authored 2026-12-22, flights owed) | nothing |
| R6 | T3.1, T3.2a, T3.2b, T3.2c, T5.0c, T3.3 | instant docks steps 1b to 3 (ground stops BUILT 2026-12-22, T3.2a to T3.2c, flights owed; stations: the round trip core built, inert; T5.0c recorded 2026-12-23 by STY-0, `station-stay-recorded`): docked time leaves the run, ground stops pause about 10 s, station stops wait whole orbits | R5's T1.3 for T3.2c |
| R7 | T5.0d, T3.4 | instant docks step 4: one up-front schedule over every wait place; one design pass shared with track S step S6: DESIGNED 2026-12-22, `plan-one-wait-schedule.md`; its commits 1 (the search), 2 (the clock) and 3 (a route that returns to its start station picks its docked wait per launch) built 2026-12-23; the lane of 3 (LSD-14) flown green 2026-12-23, commits 4 to 6 open (6 needs T5.0d) | R6 |
| R8 | T5.0b, T2.6 | lock step 6: A to B to C, waiting docked at B (Q1). BUILT 2026-12-23 and on (`plan-one-wait-schedule.md` 4.4): the timing, and a second live approach at C or back at A; the lane T2.6 (LSD-18) flown green 2026-12-23; T5.0b recorded 2026-12-23 by STY-1, `station-trio-recorded` | R4, R7 |
| R9 | T2.7 | lock step 7, rung 3: a solver near-copy of the transfer within +10% delta-v, extra fuel charged to the source; rung 3b (catch-up hop) first, then rung 3a (a new transfer round one planet, F3 ruled yes). OWNER RULING 2026-12-23 11:31Z (card "Yes, extra fuel up to 2%"): instead of 3b and 3a every such route circles whole laps between two part burns until its destination is in place, `plan-route-catch-up-hop.md`. Steps G1 to G4 (the pick, the drawing, the fuel charge) and the circling of the way back BUILT 2026-12-23, and switched on (G5); lanes G6 | R4 |
| R9b | T2.8 | the same rule for routes between planets and moons, OWNER RULING 2026-12-23 14:00Z (card "Yes, after the same-planet routes"): `plan-route-catch-up-hop.md` section 8, steps H1 to H5 | R9, track S for H4 |
| R9c | T2.9 | a route from the ground to a station round the same body leaves whenever the station passes, the whole flight turned with the planet, OWNER RULING 2026-12-23 17:31Z (card "Yes, launch when it passes"): `plan-route-catch-up-hop.md` section 9, design doc 8.5. BUILT 2026-12-23 for routes; for loops see `docs/dev/route-and-loop-rules.md` | R9 |
| R10 | ~~T4.1d~~ (built 2026-12-21), ~~T4.2~~ (built 2026-12-22, lane RVR-26 owed a flight) | trim: a loop unit that cannot be built is refused in the preview; flights that qualify only once trimmed are offered | nothing |
| R11 | ~~`ROUTE-SECOND-VISIT-DESTINATION-STATION-GHOST`~~ (fixed 2026-12-21), ~~T6.1~~ (same fix, pinned 2026-12-22; recorded 2026-12-22 by RDK-3; route lane RDK-5 green 2026-12-23), ~~T6.2~~ (same fix), ~~T6.4~~, ~~T6.5~~ (both fixed 2026-12-22), ~~T6.6~~ (built 2026-12-22; recorded 2026-12-22 by RDK-4; route lane RDK-6 green 2026-12-23), ~~T6.7~~ (closed 2026-12-22, step L4) | route bugs; T6.6 a re-dock flown from the station is that station's stop (ruled 2026-12-20) | nothing |
| R12 | T5.0a, T5.0e, T2.0c, T5.3, T5.4, T5.5, T5.7a to T5.7d, T5.8 to T5.15 | the proving lanes for every route feature; each lane right after the step it proves where it has one | the step it proves |
| R13 | T7.1 to T7.3 | docs, PDFs, the owner's career play (A6) | the rest |

R2, R5, R10 and R11 touch other files than R3 and R4 and may run beside them. Lane PRs merge one
at a time (`plan-routes-1-0-6.md` section 0).

## 5. Track S: the loop path solver (re-aim)

Done since 2026-12-18: eccentric Moho / Eeloo windows, 20 of 20 on the planet (#3308, todo
`REAIM-ECCENTRIC-FIXED-VINF-SEARCH`; its step 4 stays unbuilt and not recommended); W1 orbit
arrivals turned at the SOI edge (#3315); W1 looped landings: one window answer for every reader
(#3324), descent no longer early on the direct path (#3333), every second window when the wait does
not fit (#3335), holds for every landing (#3340), the arrival turn carried through every loop clock
(#3348), the landing turn (#3350), a stale cached orbit seam jump (#3352), the predicted-fall guard
(#3354), the parking-path capture shift (#3355), stock-part copies of the Eve 3 and Duna 3
landings (#3357).

| Step | Work | What the player gets | Waits on |
|---|---|---|---|
| S1 | PR #3358, W1 riders, MERGED 2026-12-20 | dropped stages turn with the landing ship | read the W1E-eve3 result (section 3) |
| S2 | W1 landings, the rest of the W1 landing build plan (outside the repo, PC handoff `w1-reaim-landings`): lanes V3L / V3LD on the stock copies, step D (a later-piece turn, todo REAIM-LATER-PIECE-TURN: built), step E2 (landing pieces switched on, the turned conics checked on the recorded moho2-landing-stock pieces; lane V3L2 on B17L's duna-direct-landing-recorded green `2026-12-22_0006`; moho2 itself is aimed since S5's step 4, its arrival standing as recorded because its transfer stage escapes Moho), the arrival hold on the parking path and the S4 site-align offset in the RC-DESCENT reading (both built 2026-12-22, todo REAIM-PARKING-PATH-ARRIVAL-HOLD; not flown, fences V25M / AT-1 / TP-4 / TP-9), step F; the wait at the target's edge proven to move with the planet, one rounding case fixed 2026-12-22 (todo REAIM-ARRIVAL-WAIT-READS-AS-JUMP; V3L and V3L2 owed again); a controlled child's turn | every looped landing lands on its recorded spot with no jump | S1 |
| S3 | W1 departure restitch, mirroring the arrival restitch: BUILT 2026-12-22 and switched on, `plan-reaim-departure-restitch.md` (todo REAIM-SOI-EDGE-DEPARTURE-JUMP): steps P1 (each copy reads its own window), P2 (which missions turn), P3 (every clock launches a turned window earlier), P4 (the recorded launch flown on every run, burns kept on a shortened parking orbit, earlier recordings and dropped stages turned) and P5 (each window solved, switch on; owner ruling 2026-12-22: every window turns, whatever bend is left); P6's lanes written; the control flight of 2026-12-22 found that a turned ship left its planet at the start of its wait, fixed (it waits on the planet's leg, after any burn of the last minute); since 2026-12-23 the few flights that launch early and may not turn wait there too (REAIM-UNTURNED-WAIT-LEAVES-PLANET, owner ruling 2026-12-23: wait beside Kerbin, jump once); flown with the turn and the fold 2026-12-22: V11A, V12A, V8 and V2 green, V10 and V13A red on one pin each, fixed; V10, V13A, V3L, V3L2 and V3R owed | the escape leaves the launch planet in the new transfer's direction | S2 |
| S4 | `FLYBY-SEAM-CENSUS-MISSES-JUMPS`, the census part: BUILT 2026-12-22 (PR #3427, with the overlap-copies fix), lane OC-2 green `2026-12-22_0936` | the map seam census flags every jump, so lanes can trust it | nothing |
| S5 | W3 shapes, the moon launch first (`plan-reaim-moon-launch.md`, todo REAIM-MOON-LAUNCH; B49 / B49K / B50 flew green 2026-12-22; BUILT 2026-12-22 for starts in orbit round the Mun or Minmus and from the Mun's ground: each window launches when the moon is back in place, owner ruling 2026-12-22; lanes V49M / V49K / V50M green 2026-12-23; a launch from Minmus's ground BUILT and on since 2026-12-23, checked on the recorded flight of B49G (green 2026-12-23), turned with its ground since the same day, so no wait and no step at Kerbin's edge (plan section 14), its loop lane V49G green 2026-12-23; the wait round Kerbin closed on its numbers; from the Mun and from Minmus orbit no jump at Kerbin's edge BUILT 2026-12-23, V49M / V49K / V50M green on it the same day (plan section 13); landings and supply routes open), W3g, an aerocapture that stays in orbit joins at the target's edge, BUILT 2026-12-23, todo REAIM-AEROCAPTURE-ARRIVAL-JUMP, its recorded flight B17A green 2026-12-23, loop lane V3A green the same day (the step in the capture burn of a landing that parks first fixed the same day, todo REAIM-LANDING-CAPTURE-BURN-STEP, its recorded flight B17P and loop lane V3P green 2026-12-23; the same step on the way down to a planet with no air after a low capture burn fixed the same day, todo REAIM-AIRLESS-CAPTURE-SETS-LANDING-CLOCK, a recorded flight owed); then the fly-by set (`FLYBY-SEAM-CENSUS-MISSES-JUMPS`'s missions): W3b, W3c and W3d designed and measured 2026-12-23, `plan-reaim-two-arc-trips.md`, eight build steps, steps 1 to 3 BUILT 2026-12-23 and on for loops switched on in 1.0.6, step 4's landings and long stays BUILT the same day, lanes V20M, V20T, V20K and OC-2 green 2026-12-23, V3S (step 4) not flown, four owner questions open | a Minmus base to Duna and similar shapes loop aimed | S4; the turned departure and the per-window launches go with S3 |
| S6 | W4, one schedule over every wait (ruling O10), one design pass with R7 | mixed shapes stop failing closed; a loop that lands after added laps comes down in place (`LOOP-EXTRA-LAPS-MOVE-A-LATER-LANDING`) | R7's design pass |
| S7 | W2, overlapping copies (every window; in 1.0.6, owner 2026-12-20) | outer-planet routes deliver every window | S6 (a large map-render build in all three scenes) |
| S8 | W6 and W7 (Lambert limits, the transfer plane): W6 CLOSED 2026-12-22, the solver loses no window; W7 BUILT the same day (`plan-reaim-transfer-plane.md`, steps T1 to T5; owner ruling 2026-12-22 on the mid-course bend): orbit arrivals, landings, and the departure turn of S3 in the same solve; first flights 2026-12-22: M2 green, V11A, V8, V13A, V10 and V12A red on their scripts and the arrival census, fixed; flown again with S3 the same day, V11A, V12A and V8 green; V10, V13A, V3L and V3L2 owed | loops to tilted planets leave and arrive level, with one small corner in mid-course, and no arrival keeps its jump | S3 |
| S9 | W8 moon tours | moon systems loop aimed | the moon-mission gate of S5 |
| S10 | W11, W12 (fixed search horizons, slow drift), MEASURED 2026-12-22. W11 done: loops no longer stop at launch 8192 (`LOOP-SCHEDULE-STOPS-AT-8192`), a longer or exact search closed as not worth it (`LOOP-LAUNCH-SEARCH-HORIZON`). W12 BUILT 2026-12-23 for loops switched on in 1.0.6 (`REAIM-PAD-ALIGNED-WINDOWS-DRIFT`): the true windows on the launch hold, no new wait since S3; loops switched on in a released version and supply routes keep whole days; V3L, V3L2 and V11 re-flights owed | long careers keep their windows | W12: keep the commit or drop it; the route key goes with the Logistics owner |
| S11 | W13 (what is proven only in a model) | lanes for the model-only proofs | each step it covers |
| S12 | `MAP-LINE-BLINK-CHAIN-HANDOFF-PREVIOUS-ORBIT`, `V8F-ICON-TELEPORT-AFTER-INERTIAL-JUMP`: closed 2026-12-22 (V8F green; one dark frame at 24,572x warp accepted) | no blink or icon jump on looped interplanetary ghosts | nothing |

W5 is done (#3308); W9 (stations) is the routes ladder of track R; W10 (route counting) is warp
catch-up, R5.

## 6. Track L: mission loops

| Step | Work | What the player gets | Waits on |
|---|---|---|---|
| L1 | `WATCH-HOLD-FAMILY-LEFTOVERS`, `LOOP-WATCH-HOLD-HAS-NO-LIMIT`, `FAR-WATCH-OLDER-COPY-EXTRA-TICKS-FALL` | a watched loop never pins a ship to the ground or holds forever | BUILT 2026-12-21 (branch `claude/project-thread-3n1blr`), lane FW-37 (2026-12-22) proves the end-orbit coast; and its 45 s limit (`2026-12-22_0512`), the third fix has unit tests only (the todo entries) |
| L2 | `LOOP-MAP-POLYLINE-PHASING-KNOB`, `LOOP-KNOB-RECORDED-RELATIVE-ANCHOR-UNSHIFTED` | with a phasing knob, the map path and an anchored section sit where the ghost flies | BUILT 2026-12-22 (branch `claude/loop-map-knob-local`), unit tests; lane LSD-13 (a pad-launched station mission looped past two added laps) green `2026-12-23_0148`. Its follow-up `LOOP-KNOB-CHECKPOINT-CONIC-UNSHIFTED` is fixed too (2026-12-22, same lane) |
| ~~L3~~ | `NEAR-WARP-ANCHORED-WATCH-LAG` | no flicker beside a live station at 50x to 100x (prove it first: read from code only) | CLOSED 2026-12-22 without a build: only an old save's `loopAnchorPid` reaches it |
| L4 | ~~`LOOPED-DOCK-LIVE-STATION` leftovers~~ (built 2026-12-22; flights owed: LSD-3, LSD-1, LSD-2) | a looped dock with an outside station meets it where it is, on the map too | nothing |
| L5 | T3.5, instant docks step 5 | looped missions that are not routes leave docked time out too. Ground stops BUILT 2026-12-23 (branch `claude/mission-stays-local`, lane LSD-16 green); stops in orbit stay as recorded | R7 |
| ~~L6~~ | `ABANDONED-STAGE-ASTEROID-AND-MULTI-SOI-LOOP` | asteroid captures and multi-SOI looped tails checked | DONE 2026-12-22 (branch `claude/loop-checks-local`): the Duna, Ike, Duna fall fixed, the other tails and asteroids needed nothing |

## 7. How the three tracks run together

- One build agent per track at a time, so R, S and L each move one step after another; the three
  tracks run side by side. Track R goes first where they compete for the one KSP copy, because it
  is the largest, then S, then L.
- R7 and S6 are one design pass (one schedule for route waits and loop waits), written once and
  built in both tracks.
- A step is done when its PR is merged, its lane is green, and its plan row and todo entry say so;
  this page is updated with the plan rows.
