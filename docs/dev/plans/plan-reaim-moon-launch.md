# Plan: looped missions that leave a moon for another planet (track S, step S5, first shape)

Open steps of this page are ordered in `plan-one-launch-planner.md` section 4 (2026-12-23), the one plan
for loops and routes; this page keeps the detail.

Status 2026-12-22: steps 1 to 4 are BUILT for a flight that starts in orbit round the Mun or Minmus
(and from the ground of the Mun), section 12; the loop lanes flew red once on a live-only defect, fixed
since, green 2026-12-23. Step 5 (from Minmus's ground) is BUILT and on since 2026-12-23, and since the same day
turns with the ground and waits only as a fallback (section 14); its loop lane V49G is green
(`2026-12-23_1207`). Step 6 is closed. Step 7 (the turn: no jump at
Kerbin's edge) is BUILT 2026-12-23 for the Mun and for Minmus from orbit, their flights owed (section 13).
Sections 1 to 7 are the design as measured before that, on a synthetic flight; section 12 says
what the recorded flights corrected.

**Owner ruling 2026-12-22** (18:04Z): a looped ship from Minmus leaves "when Minmus is back in place".
Its launch may be up to 25 days off the best day, one launch per window. And for every trip: a looped
ship leaves its planet with "No jump".

Todo REAIM-MOON-LAUNCH, weakness W3a (and W3g, section 9) of
`docs/dev/research/reaim-loop-solver-weaknesses-2026-12-18.md`. Every number in sections 1 to 7 is from
`ReaimMoonLaunchTests` (stock 1.12.5 bodies, a synthetic flight built by `MoonLaunchFixture`,
committed through the real commit and split pass, built by the real loop-unit builder) unless a line
says otherwise. "Day" is a Kerbin day of 6 h.

## 1. What happens today

There are two cases, and they fail in different ways.

| Flight | Rows after the commit | Today |
|---|---|---|
| Mun or Minmus, pad or orbit, straight to Duna | one space row Moon > Kerbin > Sun > Duna | refused, loops un-aimed |
| The same with a burn at a low Kerbin periapsis on the way | one space row, the same bodies | refused, loops un-aimed |
| The same with a kept Kerbin parking orbit | cut at the capture burn: Moon > Kerbin, then Kerbin > Sun > Duna | AIMED, but the moon side is ignored |

**The refusal.** `ReaimClassifier.Classify` takes the first ancestor of the launch body as the common
ancestor. From a moon that is Kerbin, so the "target" is the Sun:
`target 'Sun' is not a direct child of the common ancestor 'Kerbin' (deep/multi-hop, deferred)`
(`ReaimClassifier.cs:203`). The phase lock declines too (`UnsupportedCrossParent`). The unit then
runs on the bare recorded span: a new copy every 14 days, up to 20 in the air, starting when the
recording ends. Duna is 719 to 864 of its SOI radii away from the point where each copy's Sun arc
ends, and the moon is wherever it happens to be when a copy leaves it.

**The half-aimed case is new information.** Split rule 4 cuts at a braking burn into a kept Kerbin
orbit, so the row that carries the transfer starts at Kerbin and classifies `Kerbin -> Duna`. The
builder then snaps the launch to whole KERBIN days (`MissionLoopUnitBuilder.cs:1710`, log
`PAD-ALIGN launch to Kerbin rotation: siderealDay=21549.4s`) although the pad is on a moon. The Sun
leg meets Duna. The moon side does not line up: over 20 loops the moon stands up to 41.3 of its SOI
radii (92,756 km) from its recorded place when the ghost leaves Minmus, up to 9.8 (23,885 km) for the
Mun, and the pad's turn is up to 168 degrees off the recorded climb. No log line says so.

A Kerbin launch that swings past the Mun on the way has the same blind spot: it classifies, and the
Mun's place is not looked at (read from code, not tested here).

## 2. Classify in the frame of the two planets

- `LaunchBody` becomes the PLANET (the ancestor of the first body whose parent is the root). A new
  field `LaunchMoon` holds the moon, null for every plan of today. `CommonAncestor` stays the Sun.
- Everything before the first Sun segment belongs to the replayed launch side: the moon's segments,
  the climb round Kerbin, a Kerbin parking orbit or periapsis burn. Nothing there is re-solved.
- The recorded departure stays the start of the Sun leg, `RecordedSoiExitUT` stays the Kerbin SOI
  edge. Lambert's first point stays Kerbin.
- The launch moon is read from the MISSION (its first recording's body), not from the transfer row,
  so the half-aimed case above gets the same plan as the one-row case.

Refused, each with its own reason: a launch body two levels below the planet (none in stock); any
other moon before the Sun leg (a Mun fly-by from Minmus); a return to the launch moon; a moon whose
planet is not a child of the root.

## 3. What the launch must meet

| Period | Kerbin launch | Mun launch | Minmus launch |
|---|---|---|---|
| Pad: the launch body's rotation | 21,549 s | 138,984 s | 40,400 s |
| The moon's place round Kerbin | none | 138,984 s, the same period | 1,077,310 s |
| The planets' window | synodic | synodic | synodic |

The Mun is tidally locked, and stock sets a locked body's rotation period to its orbit period
(`CelestialBody.CBUpdate`, decompiled 1.12.5: `if (tidallyLocked) rotationPeriod = orbit.period`). So
for the Mun one whole orbit restores the pad and the place at once. Minmus is not locked. Three
Minmus orbits are 80 Minmus days within 68.5 s, but that grid is 150 days wide, too coarse for a
window.

Sensitivity: one SOI radius of displacement is 11.6 degrees (1.2 h) of the Mun's orbit and 2.7
degrees (2.3 h) of Minmus's.

## 4. How closely they can be met

Worst value over windows 1 to 20 after the recorded one. "Place" is the moon's displacement from its
recorded place when the ghost leaves it, in moon SOI radii. "Off" is how far the Kerbin departure is
from the exact window. The pad column is the pad's turn against the recorded climb.

Mun:

| Schedule | Place | Pad | Off: Duna / Eve / Dres / Jool |
|---|---|---|---|
| Exact window, no other rule | 9.9 | 173 to 178 deg | 0 |
| Today's fixed cadence, whole Kerbin days | 9.6 to 9.9 | 152 to 178 deg | 6.8 / 9.0 / 6.2 / 5.3 d |
| Fixed cadence, whole Mun days | 0 | 0 | 45.3 / 42.0 / 3.5 / 50.9 d |
| Each window its own launch, whole Mun days | 0 | 0 | 3.1 / 3.1 / 3.2 / 3.1 d |
| The same, waiting in a recorded Kerbin parking orbit | 0 | 0 | 0 |
| Each window its own launch, departure turned (section 6) | 0 | 0 | 2.9 / 3.1 / 3.1 / 3.0 d |

Minmus:

| Schedule | Place | Pad | Off: Duna / Eve / Dres / Jool |
|---|---|---|---|
| Exact window, no other rule | 41.8 | 18 to 179 deg | 0 |
| Today's fixed cadence, whole Kerbin days | 41.8 | 170 to 177 deg | 6.8 / 9.0 / 6.2 / 5.3 d |
| Fixed cadence, whole Minmus days | 41.8 | 0 | 10.5 / 17.2 / 0.1 / 8.4 d |
| Fixed cadence, whole Minmus orbits | 0 | 37 to 177 deg | 235 / 366 / 424 / 366 d |
| Each window its own launch, whole Minmus orbits | 0 | 159 to 179 deg | 24.0 / 24.7 / 24.6 / 24.9 d |
| The same, plus whole revolutions in the Minmus parking orbit (best of the last four pad days, up to 52 revolutions) | 0.10 | 0 | 24.0 / 24.7 / 24.6 / 24.9 d |
| The same, waiting in a recorded Kerbin parking orbit too | 0.10 | 0 | 0 |
| Each window its own launch, departure turned (section 6) | 0 | not read, see section 6 | 23.2 / 24.9 / 21.3 / 22.0 d |

The zero place of the per-window rows is by construction (the launch is chosen for it). What the
days off the window cost the drawn transfer, as extra change of the excess speed against the
exact window (planar solve, recorded flight time): Mun per window, at most 24 m/s at either end;
Mun fixed cadence by loop 20, up to 1,020 m/s (Jool departure) and 654 m/s (Eve arrival); Minmus per
window, up to 259 / 33 / 869 / 953 m/s at departure for Duna / Eve / Dres / Jool and 193 / 386 / 47 /
70 m/s at arrival. The path still meets the planet: the leg is solved for the real departure.

Reading:

1. A fixed cadence is never right for Minmus. For the Mun it is exact at the moon and drifts off the
   window by 2.3 d per loop to Duna (Kerbin launches drift 0.34 d per loop today, W12).
2. A launch time chosen per window is the answer for both. Minmus also needs the parking wait.
3. A recorded Kerbin parking orbit takes back everything: it is the shape that can be met exactly.
4. The Dres and Jool rows are the grid only. Those flights last longer than one window, so the loop
   runs every 2nd (Dres) or 4th (Jool) window, and `PadAlignLaunch` declines them today.

The Minmus parking wait needs a recorded stable orbit of at least one revolution there. A pad launch
straight to escape has no wait place: pad and place cannot both be met, so it stays as today.

## 5. What the player sees

| Mission | Today | After the build |
|---|---|---|
| Mun to a planet | 20 copies going nowhere | one copy per window, off the pad as flown, meets the planet; leaves up to 3.2 d from the best day |
| Minmus to a planet, with an orbit round Minmus | the same | the same, up to 25 d from the best day. From its ground the ghost also circles Minmus up to 13 times more than recorded and leaves within 0.19 SOI of its place |
| Either, with a Kerbin parking orbit | meets the planet; jumps by up to 9.8 (Mun) or 41 (Minmus) SOI radii on leaving the moon | the same as without one; no extra wait round Kerbin (step 6, closed) |
| Minmus pad straight to escape | refused | refused, as today, with a reason that names the missing parking orbit |

Step 7 removed the jump of a Kerbin SOI radius at Kerbin's edge, and the escape in the recorded direction,
from the Mun and from Minmus orbit (section 13). From Minmus's ground both stay.

Reader surfaces. The moon and Kerbin segments stay body-relative and unchanged, so the map, the
Tracking Station, flight and the watch draw them as they do now; the loop clock alone moves. What
needs a look:

| Surface | Change |
|---|---|
| Window clock (all scenes) | a per-window launch and a per-window parking wait, answered by the one clock every reader asks |
| `ReaimPlaybackResolver` (`:677`) | the departure per window from a list, not `first + k * synodic` |
| `ReaimWindowDigest` (`:40`) | mix in the launch moon and the launch list, so a cached window is not reused |
| Render manifest (`RenderCompositionRecorder.cs:991`) | `LaunchBody` reads Kerbin; add the moon |
| Flight positioner (`ParsekFlightGhostPositioner.Loop.cs:120`) | trace only, no change |
| Missions window countdown | reads the clock; its period text must not promise an even interval |

## 6. The departure turn (`plan-reaim-departure-restitch.md`)

**A turn on its own is not possible here.** S3 turns the launch side about Kerbin's axis and keeps the
departure instant. From a moon the turned escape would start where the moon is not. S3 must decline
these missions with its `launch-moon` reason, and it must ask the MISSION's launch body: the
half-aimed case of section 1 has no moon in the transfer row (S3's plan section 6 says so since
2026-12-22).

**A turn together with the launch time is possible.** The moon goes round Kerbin by itself. If the
ghost leaves later by `theta / 360 * P_moon`, the moon, its climb and the escape have all turned by
theta. So the launch shift IS the turn.

- Mun: exact, because its orbit lies in Kerbin's equator and its pad turns with it. Each window has an
  instant within half a Mun orbit at which the escape points where the new leg goes: at most 3.2 d off
  the window, bearing met to 0.1 degree (the scan step). The up-down part of the direction stays, as
  in S3 section 5.
- Minmus: turn about MINMUS's orbit axis (6 degrees off Kerbin's), or the exit misses the moon. That
  tips the escape, so some bend stays (5 to 13 degrees estimated here, at most 4.8 measured, section
  13). At most 25 d off. The pad still needs the parking
  wait, whose half revolution of rounding adds up to 0.1 SOI of place.
- The stored orbits then need a turn by theta. For the Mun that is a node turn, as in S3. For Minmus it
  is a full rotation about Minmus's orbit axis, inclination and argument of periapsis included: a node
  turn alone misses Minmus by up to 4.4 of its SOI radii. Pad and climb data need none.

**The repay does not carry over.** S3 launches earlier and stands still at the SOI edge for up to six
hours. Half a Mun orbit is 19 h and half a Minmus orbit is 150 h: too long to stand still. A moon
launch has to leave earlier AND not wait, which is the option S3 keeps "as a later refinement". It
needs the per-window departure of step 3 below. Build S3 first; S5 then supplies the shift instead of
the repay.

## 7. Why the classifier part was not built now

The Mun with whole-Mun-day launches is the only case whose windows line up with today's planner. It
was left out for four reasons:

1. It drifts 2.3 d per loop, 45 to 51 d by loop 20, and step 3 replaces it.
2. A route built on such a flight runs on the bare span clock today. Aiming it moves it to the window
   clock, and its saved cycle counters would point at the wrong loops (section 10).
3. A parking orbit at the moon is cut to one revolution by the loiter cut. The cut is not a whole
   number of moon orbits, so it would break the very thing the schedule had lined up.
4. No recorded flight of the shape exists to check any of it.

## 8. Build steps

1. **Fixture and lanes** (section 11), with the refusal pinned as flown. DONE 2026-12-22 for the
   recording lanes: B49 (`2026-12-22_1806`), B49K (`_1828`) and B50 (`_1904`) flew green and gave
   `minmus-duna-recorded`, `minmus-kpark-duna-recorded` and `mun-duna-recorded`. The loop lanes V49M,
   V49K and V50M: first flights 2026-12-22 red, see section 12; green 2026-12-23
   (`_0049`, `_0052`, `_0054`): the moon's edge crossed within 22 m, Duna's within 36 km.
2. **Classifier.** DONE 2026-12-22 (section 12). `LaunchMoon` and the refusals of section 2, reported but not acted on: the builder
   keeps today's unit and logs `[Reaim] ... moon launch recognized moon=Minmus planet=Kerbin
   target=Duna`. Every existing fixture's plan must be bit-identical.
3. **Per-window departures.** DONE 2026-12-22 as an offset on the even step (section 12), not as a
   list; the design text: Give `ReaimWindowSchedule` a list of departures instead of
   `first + k * synodic`. The relaunch schedule cannot carry it as it is: the schedule branch of
   `ComputeSpanLoopFrame` (`GhostPlaybackLogic.SpanClock.cs:1629`) returns before the loiter cuts, the
   arrival hold, the arrival turn and the launch hold, the resolver passes `schedule: null`, and
   `DescentTrigger` counts `anchor + N * cadence`. So the list goes into the WINDOW clock: one function
   answers the launch UT of window k (the even value when there is no list), and the span clock's
   ordinary branch, the resolver (`GhostPlaybackLogic.ResolveReaimWindow`), the descent trigger, the
   countdown and the route clock all ask it, holds and cuts applied as today. Fill it with today's
   even values first and prove every unit bit-identical. S3's later refinement and S10 (W12, slow
   drift) need the same list.
4. **Mun.** DONE 2026-12-22, and Minmus from orbit with it (section 12). Launch k = the whole number of Mun orbits nearest window k, never before the first-play
   floor. Refuse the loiter cut at the launch moon unless the cut is a whole number of moon orbits
   within half a parking revolution (0.27 SOI for the Mun, 0.19 for Minmus).
5. **Minmus from its ground.** DONE 2026-12-23 and checked on the recorded flight
   (`minmus-ground-duna-recorded`, section 12, "From the ground of Minmus"). Since then only the
   fallback of section 14; the loop lane V49G is green.
   The pad is on a whole Minmus day and the ship then makes whole extra revolutions in its parking
   orbit, so that the exit falls near a whole Minmus orbit. The last whole day that leaves room is
   taken unless it leaves Minmus more than 0.18 SOI out of place; then a day up to three earlier is.
   Always taking the best of the four days gives the 0.10 of section 4 at up to 52 revolutions, not
   taken: 0.18 SOI is small beside the old 41.
6. **Kerbin parking orbit.** CLOSED 2026-12-23, not built: the numbers do not carry it. The idea was
   to take the moon orbit BEFORE the window and spend the rest in whole revolutions round Kerbin.
   Measured on the one recorded flight of the shape, `minmus-kpark-duna-recorded`, windows 0 to 20
   (`ReaimMoonLaunchLoopTests.WaitingAtKerbinForTheBestDay_WouldNotRemoveTheBend`):

   | | Now | Leaving on the best day |
   |---|---|---|
   | Off the best day | up to 24.8 d | up to 0.8 d (half a revolution of 33,794 s) |
   | Angle between the recorded escape and the new leg at Kerbin's edge | 107 deg mean, 177 worst | 107 deg mean, 178 worst |
   | Speed leaving Kerbin against the best day's | off by 177 m/s mean, 531 worst | 0 |
   | Speed at Duna against the best day's | off by up to 130 m/s | 0 |
   | Duna met | 21 of 21 windows | 21 of 21 |

   So the ship already meets Duna, and what a player sees at Kerbin's edge (the jump of one SOI radius
   and the bend) does not change: it comes from where the window falls round the Sun, not from the 25
   days. What would change is a transfer a few percent slower or faster. The price is up to 32 more
   revolutions (50 days) round Kerbin before every departure, in a flight that recorded 2, and a second
   per-window wait in the window clock beside the loiter cuts of the same orbit. For the Mun the gain is
   at most 3.2 d. The owner accepted the 25 days on 2026-12-22.
7. **Turn.** DONE 2026-12-23 for the Mun and for Minmus from orbit, the lanes' flights owed (section 13). The shift is
   picked by bearing instead of by whole orbits (section 6). This, not step 6, is what takes the bend and
   the jump at Kerbin's edge away.
8. **Flights longer than a window** (Dres, Jool). DONE 2026-12-22 (the cadence takes the synodic
   multiple with room for the span and one moon orbit; the launch hold stays off); no recorded flight
   checks it. Choose among the windows the loop really flies. The
   launch hold must be refused for a moon launch: its repay would be up to a moon day.

Each step keeps a refused shape exactly as it is, with its reason logged.

## 9. Arrivals with no captured orbit (W3g)

Checked by reading and by one test each. The research doc's reading was right and
`design-mission-periodicity.md` was wrong: the approach hyperbola is an orbit segment at the target,
so it IS the arrival leg.

| Arrival | Classifier | Rotation hold | Orbit-arrival turn | Landing turn |
|---|---|---|---|---|
| Aerocapture, then an orbit | accepts | taken, on Duna's rotation | declines, `landing` | ~~declines, `not-landing`~~ ELIGIBLE since 2026-12-23 |
| Direct entry and landing | accepts | taken | declines, `landing` | ELIGIBLE |
| Either, never on rails inside the target's SOI | DECLINES, `no target arrival leg after the heliocentric coast` | none | none | none |

The gap was aerocapture: it was aimed and entered the air over the recorded ground, but both turns
passed it by, so the one-SOI jump at the target's edge stayed. It fell between two rules: an air pass,
so no plain orbit arrival; an end in orbit, so no landing.

**BUILT 2026-12-23** (todo REAIM-AEROCAPTURE-ARRIVAL-JUMP): the landing turn takes it
(`OrbitArrivalTurn.AirPass.cs`). Two answers were traced first.

- (A) As an orbit arrival, everything turns by the window's angle psi and nothing waits. The pass then
  goes over ground psi degrees from the recorded one, although the arrival hold has just waited up to a
  target day to put the recorded ground there. It would break the hold's rule and make the wait useless.
- (B) As a landing, taken. The hold waits psi / 360 of a target day longer (never more than one day in
  all, as before), so the planet stands turned by psi. The pass is recorded over the ground and needs no
  change; the approach, the coasts between passes and the captured orbit get psi on their node. After the
  edge recorded-to-live time is ONE constant, so the whole scene is the recorded one turned about the
  pole, and every orbit still meets its pass. No written rule collides. The constant holds because nothing
  flown at the target is cut (below): the turn declines any loop that cuts there.

| Shape | What happens |
|---|---|
| Several passes | the same constant; each pass over its recorded ground, the coasts between them turned |
| The pass and what follows cut into their own row at the commit | later piece, use `landing` |
| Engine capture and a parking orbit first, then the pass | the same; the parking orbit is played WHOLE (below) |
| Orbit raised after the pass, then a parking orbit | the same; the parking orbit is played WHOLE (below) |
| Capture in the air, a landing later | a landing as before, parking orbit whole |
| A heat shield or stage dropped in the air or left in orbit there | the landing's rider rule, unchanged |
| A pass of a moon of the target | turned since 2026-12-27, with the moon in place where one turn has both (`Reaim/PassedMoonClock.cs`, todo LOOP-LANDING-PAST-A-MOON-GOES-THROUGH-THE-PLANET); `moon-pass`, the look of 1.0.6, only for the run an older loop still finishes |
| Burned up, docked, or left the planet again after the pass | `not-landing`, today's look |
| Landed, then lifted off to orbit | `not-landing`, today's look; not covered here |
| Low pass over an airless planet (no air section) | as an air pass since 2026-12-23, for a flight that ends in orbit (todo REAIM-AIRLESS-LOW-CAPTURE-ORBIT-JUMP); a flight that lands after it is timed for the landing |
| Straight from the Mun or Minmus with no Kerbin parking orbit | aimed and timed to the moon, as a landing there is (section 15) |

**The parking orbit beside a pass.** The re-timer (`DestinationLoiterTrim`) lines the clock up on the first
part flown over the target's ground, which here is the pass, and then cut whole revolutions AFTER it. From
that cut on the planet stood elsewhere under everything recorded over the ground: on the synthetic flight
that captures, circles 3.3 times and lands, stored in one row, the ship was 2,169 km off its place at the
next burn, before this change too (rows cut at the pass by the current commit rules were not re-timed). A
parking orbit flown BEFORE the pass is the same fault the other way round: until its cut ends the planet
stands off by the cut's rotation, and the capture burn in front of it is recorded over the ground. With a
capture burn at 80 km, 6.5 revolutions, the periapsis lowered and one pass, the ghost stepped 452 km into
that burn and 452 km out of it (found in review 2026-12-23, fixed the same day). Every parking orbit of a
flight that goes through the air and back to space now stays whole, on either side of the pass, whether it
ends in orbit or lands (`KeepLoiterAfterAirPassWhole`); the cadence already keeps room for it. If it ever
has no room, a flight that stays in orbit keeps today's look (`cut-at-target`: any cut after the arrival)
and a landing keeps the answer it had. No committed fixture's loop changes. A landing with no air pass
before it still cuts its parking orbit, and what was recorded before the cut is turned back by the time cut,
so its burn stays on its orbit (todo REAIM-LANDING-CAPTURE-BURN-STEP, fixed 2026-12-23). Over a planet with
no air a low capture burn is itself a part over the ground and came first, so the clock served it and not the
landing; the re-timer now serves the part after the cut there, with the same turn back before it (todo
REAIM-AIRLESS-CAPTURE-SETS-LANDING-CLOCK, fixed 2026-12-23).

**Measured** (`ReaimTurnedArrivalBurnTests.AirPass`; synthetic Kerbin to Duna: one pass, three passes, a
raised orbit, a landing after it, and the first and last of these after an engine capture and a parking
orbit; in one row and cut by the real commit; windows 0 to 5): the gap at Duna's edge goes from 47,922 km
(one SOI radius) to at most 5 m; the ship is within 55 m of its recorded ground track between samples 5 s
apart, within 7 m of the turned path in space, and the map's legs within 0.1 m. Four recorded arrivals whose
capture burn is read as an air pass (Duna direct, Minmus to Duna over Kerbin, Jool, Eve) join their turned
approach within 100 m and stay on their ground track.

**Live.** B17A (the pass) and B17P (the landing after a cut parking orbit, todo
REAIM-LANDING-CAPTURE-BURN-STEP) flew green 2026-12-23 and are the fixtures `duna-aerocapture-recorded` and
`duna-long-park-landing-recorded`. Their loop lanes V3A and V3P are written on them, not flown.

### B17A: the flight and its numbers

The craft is B17's DD1, not `Duna Rocket` on `b18-dres-pad`: its trip is flown green (912 s), its drag is
measured, and the 12 t `Duna Rocket` would need a pass near the ground (Duna peaks at 8.3 km). All five DD1
arrivals recorded come in at 1,479 m/s at infinity (about 2,000 m/s at the periapsis), at 2.71 t with about
1,720 m/s left, and miss the 300 km they aim at by hundreds of km (periapsis 90 to 1,220 km), so a correction
inside Duna's sphere is not optional.

1. 25,000 km up: 577 m/s brake the arrival to 900 m/s at infinity and put the periapsis at 20.5 km; trims at
   8,000 and 1,500 km. One m/s across the path moves the periapsis 24, 7.9 and 1.7 km there; the last trim
   must land within 300 m, and the pass is flown only from 18.8 to 23 km.
2. Engine off, engine first, at 1x from 150 km down and out again, about 300 s under 60 km.
3. Unbound, or apoapsis over 1,700 km (Ike's sphere starts near 1,730 km up): a retrograde burn right after
   the exit, to 1,500 km. Then 20 to 50 m/s at apoapsis lift the periapsis to 100 km, and the tree is
   committed.

Drag comes from the recorded B17L descent (engine off and first, 50 to 10 km at 1.05 to 1.1 km/s; deceleration
over speed squared 1.2e-8 /m at 44.6 km, 3.2e-7 at 28.9, 2.0e-6 at 19.1). First pass only, 2.29 t, no
correction after it; the number is the apoapsis in km, `H` = still unbound, then the burn (m/s) that brings it
to 1,500 km:

| Periapsis, arrival speed | 0.6x drag | 0.8x | 1.0x | 1.25x | 1.5x | falls in at |
|---|---|---|---|---|---|---|
| 19.5 km, 900 m/s | H, 133 | 2,968 | 968 | 321 | 54 | 1.49x |
| 20.0 km, 900 | H, 154 | 5,538 | 1,428 | 508 | 157 | 1.62x |
| **20.5 km, 900** | H, 173 | 18,195 | 2,192 | 762 | 299 | 1.77x |
| 21.0 km, 900 | H, 192 | H, 125 | 3,711 | 1,129 | 483 | 1.92x |
| 22.0 km, 900 | | | | | | 2.30x |
| 17 km, 1,479 (no brake) | | | H, 129 | | | 1.69x |

20.5 km is not the altitude that captures best without help, it is the one with room on both sides: too little
air costs at most about 200 m/s afterwards, too much costs the craft. The lowest periapsis that comes back out
at 900 m/s is 17.3 km (18.3 at 1.2x drag). The whole tail flown headless from the edge
(`harness/missions/lib/test_aerocapture.py`, the mission's own decisions, node and attitude errors included):

| Drag | 0.3x | 0.6x | 0.8x | 1.0x | 1.25x | 1.5x | 1.7x | 1.9x |
|---|---|---|---|---|---|---|---|---|
| Apoapsis at the exit, km | unbound | unbound | unbound | 5,530 | 1,339 | 543 | 253 | 79 |
| Parked apoapsis, km | 1,470 | 1,496 | 1,487 | 1,492 | 1,339 | 543 | 253 | 79 |
| Used of about 1,720 m/s | 915 | 811 | 743 | 674 | 597 | 609 | 618 | 621 |

(The first table lowers the drag with speed as stock does, from its curve as remembered; the second does not.
They agree inside the corridor.) No shield: by the stock heating formulas a bare skin tends to about 2,100 K in
the braked pass, 1,710 K in the landing the DD1 survived whole, 2,720 K without the brake; the Terrier is good
for 2,000 K, the pass is short and the formula reads high. That is the least certain number here, and the
`aerocapturePass` row says how many parts came out. Ike stays about 2,900 km from the path at the recorded
arrival times (its sphere is 1,050 km); a moon in the way ends the flight by name.

### B17P: the park

The re-timer keeps 1 to 10 revolutions, whichever leaves the shortest wait, so a cut of two is certain only from
12 whole revolutions. The recorded parks are 864 to 1,220 km up, where one revolution is 14,700 to 22,000 s, not
5,588 s: 30,000 s hold two at most and cut nothing. 360,000 s hold 12 or more up to the gate's 1,500 km. The
dwell is one rails warp (36 s of real time above 600 km, 360 s at 300 km).

### The two loop lanes: V3A and V3P

WRITTEN 2026-12-23 on the harvested flights, stops and lines checked headless by `DunaAirLoopLaneSpecTests`,
`DepartureTurnLaneSyncTests` and `ArrivalHoldSeamTests`; not flown. They watch launch 0; launch 1 is read by its log lines.
The table is what they were derived from.

Both are V3L2's shape (Jumping Flea on the pad, `StartLoopPlayback`, map to the arrival, far watch, tracers on)
with V49M's seam census. Read the fixture's tree id and recorded UTs, then take the live stops from the build
lines of a headless replay, windows 0 and 1.

| | On `duna-aerocapture-recorded` | On `duna-long-park-landing-recorded` |
|---|---|---|
| Stops, each window | 300 s either side of Duna's edge and of the end of the wait at 50x; far watch from before the last trim; 1x to 4x from 60 km down to 60 km up; through the lift burn; stop in the parked orbit | the same at the edge and the wait; far watch from 10 min before the capture burn, 1x to 4x through it; 50x to past the end of the cut; 10x through the deorbit burn to the touchdown |
| Must be there | `landing turn ELIGIBLE (Kerbin->Duna)` ending in ` airPassUT=<recorded UT of the pass>` | `landing turn ELIGIBLE (Kerbin->Duna)`; `target parking orbit cut by <s>s: recorded samples before it shifted to stay on their orbit from arrival=`; `target side before a cut parking orbit: #<i> rec=.. cycle=<n> bodyFixedShift=<s>s`, once per window, `<s>` the same as in the cut line |
| Must be there, both | `later piece turned:` with `use=landing` when the commit gave the later rows a Duna conic; `seam-crossing ... from=Sun to=Duna verdict=clean` per window; the census with every crossing measured and `jumps=0`; ghost deviation over the watch | same |
| Must not be there | `cut-at-target`, `not-landing`, any `target parking orbit cut by` (the park beside a pass is whole) | `drawn as before (`, `keepRevs=<n>/<n>` with nothing cut |
| Must not be there, both | `icon-jump`, `line-blink`, a ghost spawn or teardown between the edge and the end | same |

## 10. Supply routes (needed from Logistics, not touched here)

- A route whose recorded flight is a moon launch to a planet: when step 4 aims it, the unit's clock
  changes from the span to the windows. `RouteOrchestrator.ReconcileCursorClock` carries cursors over
  only for the landing reserve. It needs the same service for this change, or the step must keep an
  EXISTING route on its old clock and aim only new ones. DECIDED (owner, 2026-12-23 21:04): a route
  that already runs takes the new timing from its next launch, so it needs the service. BUILT
  2026-12-24: `RouteLoopClock` forwards the moon launch, and the hand-over (missions design 7.5a)
  finishes the run under way first. `DecideDecline` is the same for loops and routes; it refuses a
  station or a landing at the end, which every route has, so step 4 for those is what is left.
- Deliveries then come once per window, not once per recorded span. Uneven intervals must read well
  in the route's period text.

## 11. The recorded fixture and the lanes

No committed save or lane starts at a moon and goes to another planet. The nearest are
`minmus-park-kerbalx` (Kerbal X upper stage, 38 km Minmus orbit, about 2,110 m/s, UT 277,205; flown
by B46), `mun-park-kerbalx` (B30) and the relay lanes B28 / B29.

**Ship.** `minmus-park-kerbalx` (Kerbal X upper stage, 2,421 m/s from its part masses and tanks) and
`mun-park-kerbalx` (2,263 m/s) are both enough. Whole flight, computed: B49 847 m/s, B49K 1,063, B50
939. A low circular Kerbin orbit on the way costs about 907 m/s more and is not flown; a loose one
(150 x 8,000 km, under the Mun) costs about 100 m/s to enter, most of which the escape burn gets back.

**Mission script** `harness/missions/b49_moon_kerbin_planet.py`, one for all three lanes, over the
pure machine `mkp_decide` in `harness/missions/lib/mlib.py`:

1. orbit start gate (B5's), then the moon return of B27 with MechJeb (`mor_*`: plan, burn, coast);
2. a gate on the Kerbin periapsis it bought (90 to 350 km) and on the date of the node: a flight that
   misses either stops there, not a hundred days later;
3. one or two B5 legs through the tour composer (`mtour_decide`): B49K's first leg is the brake and
   the three revolutions at Kerbin; the last leg is the escape burn at the periapsis, sized for the
   Sun orbit that meets Duna, the Sun-frame corrections and the capture at Duna.

The capture is 300 x 1,500 km. MechJeb's interplanetary planner is not usable here: it refuses a moon
start (MECHJEB-INTERPLANETARY-PLANNER-REJECTS-MOON-ORIGIN).

**Recording lanes** (tier operator, `harness/scenarios/`; the numbers are the headless calculation in
each spec's header, stock bodies, checked against MechJeb's measured return from the Mun, 217.5
against 216.9 m/s):

| | `B49-minmus-duna-transfer` | `B49K-minmus-kerbin-park-duna-transfer` | `B50-mun-duna-transfer` |
|---|---|---|---|
| Product | `minmus-duna-recorded`, the refused shape | `minmus-kpark-duna-recorded`, the half-aimed shape | `mun-duna-recorded` |
| Clock jump before `StartRecording` | 5,278,500 | 5,275,600 | 5,289,500 |
| Moon return burn | 5,281,193, 158 m/s | 5,278,281, 158 m/s | 5,292,373, 224 m/s |
| Moon exit | 5,290,911 | 5,287,999 | 5,298,725 |
| Kerbin periapsis | 5,475,344 | 5,472,432, brake 101 m/s | 5,317,927 |
| Escape burn | at the periapsis, 152 m/s | 5,573,820, 264 m/s | at the periapsis, 214 m/s |
| Speed at Kerbin's SOI edge | 941.4 m/s | 976 m/s | 898.2 m/s |
| Kerbin exit | 5,556,671 | 5,652,636 | 5,402,613 |
| First correction (MechJeb's place for it) | 7,258,000, 15 m/s | 7,362,000, 3 m/s | 7,305,000, 21 m/s |
| Duna entry, about | 11,555,000 | 11,679,000 | 11,091,000 |
| Duna capture | 524 m/s | 533 m/s | 475 m/s |

**First flight and what it changed** (2026-12-22, `2026-12-22_1232_B49-minmus-duna-transfer` and
its retry `2026-12-22_1248_B49-minmus-duna-transfer_a2`, both driver-INVALID). The burns were on
plan and the Sun orbit was right: the model gives its high point to 2,000 km in 20 million (escape
speed 940.2 for a planned 940). No correction got a node, because the ship still had the target its
save holds, Minmus. The mission now targets Duna. The same model, which also gives B17's two flown
Duna periapsides (716 and 863 km against 718 and 864), was then run on to Duna:

- A correction leaves up to 2 m/s. With B17's two rounds that put 20 to 80 percent of B49's arrivals
  under 120 km or into the ground. A third round 20,000 s before Duna gives 176 to 438 km on all three.
- When the ship reaches Duna follows the speed at Kerbin's SOI edge, one Ike orbit per 4.1 m/s. The
  900 m/s first written for B50 meets Ike; 898.2 does not. B49 moved from 940 to 941.4, the middle of
  its clear stretch.

The wait for the window comes BEFORE the recording starts, or 1,600 Minmus revolutions go into it. It
is the seam's `TimeJump`, not `WarpToUT`: stock holds warp to 1,000x at 38 km over Minmus, so the 5
million seconds would take 5,000 s of wall time.

Each lane must log `SOI change boundary suppressed in tree mode: <moon> to Kerbin`, `... Kerbin to
Sun`, `... Sun to Duna`, `terminalState=Orbiting terminalOrbitBody=Duna`, and `Organized:` with
nothing pending. Expected rows: 1 for B49 and B50 (no cut), 2 for B49K; the specs take a window until
the first flight, then the number is pinned. The lane forbids a pass through Ike; the escape speeds
above are chosen clear of it, and a flight that still meets it needs another speed, not a retry.

**A flight from Minmus's ground** (step 5). Its recording lane flew green 2026-12-23 (`2026-12-23_0726`,
attempt 2 of 2) and gave `minmus-ground-duna-recorded`: `B49G-minmus-ground-duna-transfer`, mission `b49g_moon_ground_planet` over `mkg_decide` (mlib). A spec
holds one mission step, so the landing, the jump, the start of the recording, the climb and B49 are one
script; the two seam verbs are sent from inside it. Each part is the machine that flew before, run
unchanged:

| Step | What | UT, computed |
|---|---|---|
| 1 | Host `minmus-park-kerbalx`. B14's landing (the save is the ship and the orbit B14 lands from), nothing recorded, both auto-record settings off | 277,220 to 278,620 |
| 2 | On the ground, upright within 30 degrees: `TimeJump` | to 5,280,000 |
| 3 | Settled again: `StartRecording`, 15 s standing | about 5,280,030 |
| 4 | MechJeb climb (CS-7's block) into a 38 km orbit | to about 5,280,560 |
| 5 | One warp on rails, 1.88 revolutions of 4,620 s | to 5,289,250 |
| 6 | B49 unchanged: the moon return planned at 1x, burn 158 m/s | about 5,291,567 |
| | Minmus exit; Kerbin periapsis burn 152 m/s; Kerbin exit | 5,301,281; 5,485,561; 5,566,886 |
| | first correction 38 m/s; Duna entry; capture 553 m/s | 7,608,000; 11,690,500; 11,737,375 |

About 1,430 of the 2,421 m/s aboard, landing and climb included. What the numbers changed:

- **The jump is to 5,280,000, not 5,270,000.** This text first kept B49's burn date. But Minmus turns in
  40,400 s and the ship climbs due east from about 5.7 N, so the date of the climb sets the tilt of its
  orbit. From 5,270,000 the fall to Kerbin is inclined 57 degrees and the first correction costs 67
  m/s; from 5,280,000 to 5,285,000 the plane is close to B49's. The climb and the coast then put the
  burn 10,400 s after B49's.
- **The coast is one warp that ends before the departure is planned.** The loop repeats the last whole
  revolution recorded on rails all the way, and MechJeb's planning, its turn and the burn run at 1x. So
  the revolution must lie before them. The mission measures the unbroken stretch on rails: 1.05
  revolutions or more at the end, or the attempt stops (`park-coast-under-one-revolution-on-rails`); a
  drop out of warp with less than 1.3 revolutions ahead stops it at once
  (`park-coast-dropped-out-of-warp`).
- The burn may fall between 5,289,900 and 5,293,200: over that span the arrival stays clear of Ike (2.7
  to 3.7 of its SOI radii in every variation of landing site, climb time, altitude and escape speed
  tried). Outside it the node gate stops the flight.

As flown: climb into 45.8 x 30.2 km, burn 159.7 m/s at 5,291,966, Minmus exit 5,301,702, Kerbin exit
5,571,786, Duna entry 11,731,180. The commit made three rows: ground, climb, space.

The loop lane `V49G-minmus-ground-duna-player-loop` is V49M with the ground and the burn out of Minmus orbit
added on launches 0 and 1 (14 stops, two of them watched from beside the ship). Its first flight was of the
older design that waited in orbit (`2026-12-23_0924`, 0cc6514495, PARSEK-FAIL): the edges read as modelled
(Minmus 0.158 and 0.136, Kerbin's edge 1.00 of a sphere on both launches), but the two watches started after the
climb took the climb's row, already over, so nothing was seen at Duna (todo WATCH-PICKS-ENDED-LOOP-ROW). Written
again for section 14 it flew `2026-12-23_1045` (b320cf9271, attempt 1, 311 s): INVALID, and all it reached was right.
`turn=56.248deg`; Minmus's edge at 0.0047 of its sphere (10,471 m), Kerbin's at 0.0002, Duna's at 0.0008; the watch on
the ground and the one over the burn good (row #2, within 2.1 m). Its third watch, before the capture burn at Duna,
handed back at once (`reason=GhostNearShip`: the save's own ship orbits Duna near the ghost there), so the stop after it
was refused and launch 1 was never reached. That watch is removed: V49M flies the capture burn on a turned arrival. The
lane must prove:

- `moon launch Minmus->Kerbin->Duna TIMED to the moon` with ` padDay=40400.0s parkOrbit=`, no `PAD-ALIGN`, then
  `moon turn ELIGIBLE (Minmus, about its own orbit, from its ground): window 0 turn=56.248deg`;
- `departure turn engaged member=.. window=0` and `window=1` with `moon=Minmus offBest=`, and no
  `launch side after a wait at the moon`;
- the ship watched on the ground (`[FarWatch] follow body=Minmus recordingBody=Minmus match=True rec=#0`), and over
  the burn out of Minmus orbit (`rec=#2`, the row that flies), no watch with `samples=0`;
- `seam-crossing ... from=Minmus to=Kerbin` with `ratio=0.00` on both launches (0.0046 and 0.0007 headless; the
  census calls 0.005 clean), `from=Kerbin to=Sun verdict=clean` on both, `from=Sun to=Duna verdict=clean`.

**Loop lanes** (OC-2's shape: load, map view, `MissionConfig loop=true`, then `TimeJump` and 12 s at 1x
at each stop). The stops are seconds after the unit's first launch (`${mc.phaseAnchorUt+N}`), taken from
the unit the real builder makes of each fixture; `MoonLaunchLaneSpecTests` recomputes every one of them
and runs each log pattern over the lines the code writes.

| Lane | Stops | Must prove |
|---|---|---|
| `V49M-minmus-duna-player-loop` | launch 0: after the launch, 60 s before and after the Minmus exit, 20,000 s before and 600 s after the Kerbin exit, 60 s before and 180 s after the Duna entry, 100 s into the capture burn (added 2026-12-23, todo REAIM-MAP-LEG-TURN-LEFTOVERS); launch 1: 60 s before and after the Minmus exit | `moon launch Minmus->Kerbin->Duna TIMED to the moon`, `ENGAGED re-aim Kerbin->Duna via Sun` with `moon launch: moon=Minmus`; the crossing census reads `from=Minmus to=Kerbin verdict=clean` on launches 0 and 1 and `from=Sun to=Duna verdict=clean`; no `PAD-ALIGN` |
| `V49K-minmus-kerbin-park-duna-player-loop` | the same | the same |
| `V50M-mun-duna-player-loop` | the same for the Mun | the same with `moon=Mun` |

Launch 1 is the one that shows the per-window offset: on even steps the moon would be out of place
there.

Since step 7, all three lanes also stop 20,000 s before and 600 s after the Kerbin exit of launch 1 and must show, on
launches 0 and 1: `moon turn ELIGIBLE (Mun): window 0 turn=` (`(Minmus, about its own orbit)` from Minmus),
`departure turn engaged member=.. window=0`
and `window=1` with `moon=<moon> offBest=`, and `from=Kerbin to=Sun verdict=clean`, beside the clean moon exit
they already had. They forbid `moon turn not eligible`, `departure turn declined` and a jump at Kerbin's edge.

## 12. What the recorded flights corrected, and what is built

Read from the three fixtures with `ReaimMoonLaunchLoopTests` (the real builder, stock bodies, windows 0
to 20).

**Corrections to the design above.**

- The recorded flights start in orbit, leave their moon after less than one revolution and touch no
  ground. So they have no pad to restore, and Minmus needs no extra revolutions: the Minmus row "each
  window its own launch, whole Minmus orbits" of section 4 is the whole answer for them. Step 5 is only
  for a launch from Minmus's ground (below).
- Section 7 feared the loiter cut of a parking orbit at the moon. For a start in orbit the cut is
  counted in the schedule, so the moon exit stays exact whatever is cut. For a start from the Mun's
  ground the parking before the exit is not cut.
- The loop turn-back (PR 3098) already covers the Mun, Minmus, Kerbin and Duna on all three flights,
  so the burns drawn from recorded points need no turn of their own.

- The first flights of the loop lanes (V49M `2026-12-22_2056`, V49K `_2059`, V50M `_2103`) were all red:
  no moon launch was read. Stock's `CelestialBody.get_referenceBody` (1.12.5 IL) returns `this` when the
  body has no OrbitDriver, so the live Sun is its own parent and the test "the star has a parent" took
  Minmus and the Mun for moons of a moon. Every headless table answers null there, so no test showed it.
  `FlightGlobalsBodyInfo.ReferenceBodyName` now answers null for the root. V49M and V50M logged no moon
  line at all, because a refused reading was only logged for a flight the classifier had aimed.

**What is built.**

| Piece | Where |
|---|---|
| Read the vessel's whole line as moon, planet, Sun, target | `Reaim/ReaimClassifier.MoonLaunch.cs` |
| The declines, the per-window offsets and the schedule | `Reaim/MoonLaunchTiming.cs` |
| The builder's half, one log line per build | `Missions/MissionLoopUnitBuilder.MoonLaunch.cs` |
| Launch and departure of window k: `k * cadence` plus an offset that lands on a whole moon orbit; window 0 has offset 0 | `ReaimWindowPlanner.ReaimWindowSchedule.MoonLaunch`, read by the resolver, the window digest, the span clock (`LoopUnit.MoonLaunch`, `PhaseAnchorForCycle`), the descent trigger, the falls and the Missions countdown |

**Measured.**

| Fixture | Cadence | Moon out of place at the exit | Off the best day, worst | Duna met by the arrival turn |
|---|---|---|---|---|
| `minmus-duna-recorded` | 19,645,699 s | under 0.001 s | 24.0 d | 21 of 21 windows, 0.001 m |
| `minmus-kpark-duna-recorded` | the same | under 0.001 s | 24.8 d | 21 of 21, 0.001 m |
| `mun-duna-recorded` | the same | under 0.001 s | 3.1 d | 21 of 21, 0.002 m |

Every other committed fixture's unit is unchanged to the bit (the digest over all of them in
`ReaimLandingCensusTests` did not move).

**What keeps today's look, bit-identical, with `keeps today's look: reason=` in the log:** a mission
behind a supply route (section 10), another flight that starts first, a station visit, a launch from the
ground of Minmus whose windows do not turn (since 2026-12-24, section 16; before that any such launch) with no whole
recorded revolution round it before the exit
(`launch-from-the-ground-of-a-turning-moon-with-no-parking-orbit`), with a drop out of warp inside every
one that could be repeated (`no-parking-revolution-at-the-moon-flown-on-rails-all-the-way`) or with a member standing on the ground
or in air between that revolution and the exit (`ground-part-after-the-parking-orbit-at-the-moon`), any part in air, near the ground or on it after the moon exit
(a landing or an aerocapture at the target, an aerobrake at Kerbin), a moon at the target that has to be
in place, another moon on the way out, a return to the launch moon. A refused flight that did go round the
Sun to another body writes one line per build, `moon launch <moon>-><planet>-><target> keeps today's
look: reason=...`; a flight that stays round the planet is no moon launch and writes none. Forced
faithful playback is not touched.

**From the ground of Minmus** (step 5, built and on since 2026-12-23). One function answers launch, wait and
departure of window k, `MoonLaunchTiming.WindowAt(k)`:

- exit shift X = the whole Minmus orbits of the row above; launch shift = the last whole Minmus day
  (40,400 s) at or before X; wait = the whole parking revolutions nearest the rest. When that leaves
  Minmus more than 0.18 of its SOI radii out of place (`MoonLaunchPlanner.MaxMoonExitMissSoi`), up to three
  days earlier are tried and the first that keeps to it is taken, else the closest of the four. The
  recorded flight needs this: its parking orbit takes 4,587 s, so half a revolution is 0.28 SOI, not
  the 0.19 of the synthetic 3,072 s orbit the plan was measured on.
- The wait repeats the last whole revolution recorded on rails before the burn
  (`MissionLoopUnitBuilder.FindParkingRevolution`). The clock goes round it (`ApplyMoonWaitToPhase`, over
  the coast-stretch function the relaunch schedule already uses), so the ghost is on its recorded orbit
  on every lap, in every scene, and each lap starts where the last one ended.
- Only a revolution flown on rails all the way is repeated. Samples taken inside it (a drop out of warp,
  the ship's or a dropped stage's) lie over the ground of the recorded lap, and the shift below goes by
  the recorded instant, so it cannot tell one lap from the next: the ghost would stand up to half an
  orbit off for them on every extra lap. The last revolution of each orbit piece is tried, the latest
  first, then of each run of pieces; when all of those hold samples, the flight keeps today's look.
- An orbit piece that also stores samples (the recorder adds them to some long coasts) is drawn from its
  orbit, turned with the ground in a loop. Round the launch moon it is not turned
  (`LaunchCutClock.InertialConicBody`): the moon turns under it through the wait, lap by lap.
- Read by: the span clock and its inverse (`ComputeSpanLoopFrame`, `TryComputeCycleSpanEndLiveUT` through
  `PhaseAnchorForCycle`), the early second copy, the descent trigger, the Missions countdown
  (`LaunchUTForCycle`), the resolver (`DepartureUTForWindow`), the window digest, the watch's own row
  clock (`UnitInstanceLoopUT`).
- The burn after the wait is recorded as points over Minmus's ground, which has turned on by the wait, and
  the loop turn-back does not cover a body the flight touches. So the launch-cut shift
  (`LoopUnit.LaunchCutForCycle`) carries the wait from the end of the orbit to the moon exit, per launch.

Measured on the recorded flight (`minmus-ground-duna-recorded`, `MoonGroundLoopFixtureTests`, real builder,
stock bodies, windows 0 to 10, frame angles 0 and 137 degrees):

| Window | 0 | 1 | 2 | 3 | 4 | 5 | 6 | 7 | 8 | 9 | 10 |
|---|---|---|---|---|---|---|---|---|---|---|---|
| Extra revolutions of 4,587 s | 9 | 26 | 23 | 14 | 14 | 14 | 2 | 2 | 2 | 2 | 8 |
| Minmus out of place at the exit, SOI radii | 0.158 | 0.136 | 0.119 | 0.176 | 0.126 | 0.076 | 0.167 | 0.117 | 0.067 | 0.017 | 0.108 |

The ground and the climb are drawn where they were flown (0.00 m), the ship's place changes by at most 0.44 m
in the wait and at its ends, Duna's edge is met at 0 m, the launch is at most 23.6 days off the best day.
Without the earlier days window 3 left Minmus 0.275 SOI (618 km) out of place, and windows 1, 2, 4 and 5 were
over 0.18 too. Kerbin's edge keeps its step of 84,160 km in every window. Both are gone where the window turns
(section 14).

Measured on the synthetic flights (straight, with a burn at Kerbin, with 4.3 revolutions round Kerbin),
windows 0 to 20: 2 to 13 extra revolutions of 3,072 s, the ghost's place changes by at most 0.3 m
anywhere in the wait or at its ends, the exit is off Minmus's place by at most 0.18 SOI, the launch is off
the best day by at most half a Minmus orbit and half a revolution, Duna is met in every window.

**Where it meets S3 and S8.** S3 (`claude/s3-p5-turn-on-1797963144`) edits the same places of
`ReaimWindowDigest`, `MissionLoopUnitBuilder.ApplyReaim`, the span clock's arguments and the loop
turn-back. After the merge its launch hold and its departure turn must both stay off when
`unit.MoonLaunch` is set (it declines `launch-moon` from the mission's launch body, which these flights
have). S8 edits only the resolver, the assembler and the arrival turn; it reads the moved departure
through `DepartureUTForWindow` and shares no line.

## 13. The turned launches (step 7)

**Measured** on the three recorded flights (real builder, stock bodies, the resolver's own solve), windows
0 to 20. All 21 windows solve in every row and none needs the mid-course bend.

| Flight | Launch chosen by | Gap at Kerbin's edge | Bend there (mean) | Gap at the moon's edge | Off the best day, at most |
|---|---|---|---|---|---|
| Mun (`mun-duna-recorded`) | whole Mun orbits (before) | 84,160 km | 9 to 179 deg (110) | 0 | 3.1 d |
| | node turn, BUILT | under 1 m | 0 to 1.8 deg (0.9) | 0 (11 m as recorded) | 2.9 d |
| Minmus (`minmus-duna-recorded`) | whole Minmus orbits (before) | 84,159 km | 4 to 172 deg (108) | 0 | 24.0 d |
| | node turn | under 1 m | 0.3 to 3.8 deg (2.3) | up to 9,046 km | 23.7 d |
| | full rotation about Minmus's orbit axis, BUILT | under 1 m | 0.3 to 4.8 deg (2.6) | 0 | 23.7 d |
| Minmus with a Kerbin parking orbit (`minmus-kpark-duna-recorded`) | whole Minmus orbits (before) | 84,160 km | 7 to 176 deg (107) | 0 | 24.8 d |
| | node turn | under 1 m | 0.2 to 3.7 deg (2.2) | up to 8,980 km | 24.4 d |
| | full rotation, BUILT | under 1 m | 0.2 to 4.8 deg (2.7) | 0 | 24.4 d |

So a node turn is exact for the Mun (orbit in Kerbin's equator, not eccentric) and wrong for Minmus: the
ship would leave up to four SOI radii beside it, against the ruling.

**Built for the Mun.**

- `Reaim/MoonLaunchTurns.cs`: the launch time is the turn. The angle the window asks for moves with the
  departure day and the day moves with the angle, so the two are settled together
  (`MoonLaunchTurns.Settle`, a few rounds, 1e-4 s). The angle comes from a trial build of the very window
  that is drawn later (`ReaimPlaybackResolver.SolveMoonTurnAt`), so the clock and the path cannot disagree.
- `MoonLaunchTiming.WindowAt(k)` stays the one answer to launch and departure; it now adds the window's shift
  and names its `TurnDegrees`. Window 0's shift moves the unit's anchor and first departure. There is no
  early launch and no wait at the edge.
- The recorded orbits round the Mun and Kerbin, those of dropped stages too, are handed out turned
  (`OrbitDepartureTurn.LaunchTurnBodies`). Burns recorded as points over a body the flight only orbits take
  the turn as a longitude (`LaunchSideTurn`, per launch on `LoopUnit.LaunchCutForCycle`), in flight, on the
  map, in the Tracking Station and at the Space Center.
- A launch from the Mun's ground needs no turn of its points: the Mun keeps one face to Kerbin, so the pad has
  turned with the orbit.
- A window whose solve declines or does not settle leaves on its whole Mun orbit, bit-identical to before, with
  `departure turn declined: ... leaves Mun on a whole orbit of it this window`. A unit that may not turn says
  `moon turn not eligible reason=...` once per build and keeps every bit.

**Built for Minmus** (2026-12-23, from orbit round it). The launch time is the turn here too, settled by the
same loop; what differs is the axis. Everything recorded inside Kerbin's sphere before the exit is turned by
the window's angle about the normal of Minmus's own orbit.

- Which moons: `ReaimClassifier` gives the plan the moon's own orbit normal (`MoonTurnAxis`,
  `Trajectory/LaunchTurnAxis.cs`) when a node turn would miss the moon. The Mun gets none and keeps the path
  above, bit for bit.
- Stored orbits: `ReaimSegmentAssembler.TurnLaunchConic` turns inclination, node and argument of periapsis
  together (`TrajectoryMath.AxisTurn`), for the ship, dropped stages and the end orbit.
- Samples over the ground: `LoopTurnBack` no longer hands out seconds but one `BodyFixedTurn` (seconds of the
  body's spin, and the tilt where there is one). It does not turn back into a number, so a reader cannot take
  the longitude and drop the tilt. The tilt is made in the body's own frame as it stood at the recorded instant,
  so the result does not depend on the game's frame angle.
- Attitude: the Mun turn shifts a recorded surface attitude by the same longitude as the place. The tilted turn
  does the matching thing: the attitude is turned with the place, then shifted.
- Readers, all through that one value: the flight ghost (single point, point pair in Update and again in
  LateUpdate, the point fallback of an orbit section, the coast arc between two points, an orbit piece drawn
  over the ground), position reads (watch, far watch, markers), the anchor pose that relative pieces and dropped
  stages hang on, the Space Center (draws Kerbin only), the map lines (fixed, in space and anchored to an orbit),
  the map and Tracking Station icon and marker.
  `MoonLaunchTiltReadTests` holds each beside an independent sum on both flights at frame angles 0 and 137
  degrees: they agree within 0.3 mm. A source gate in it lets only the turn itself call the longitude shifters.
- The loops of windows 0 to 20 are the "full rotation" rows above: every window solves.

What keeps whole orbits, bit for bit, with `moon turn not eligible reason=...`:

- a flight that touches the ground or air of the moon or of Kerbin before the exit
  (`touches-ground-a-tilted-turn-would-move`): the turned path would leave the ground it was flown over. A start on
  Minmus's own ground is no longer one of them (section 14);
- a moon whose orbit is too eccentric for a turn to keep it in place (`moon-orbit-not-round`).

A flight that returns to Kerbin after the planet declines too (`launch-data-after-exit`): its return leg would
be turned with the launch.

## 14. From Minmus's ground, turned (2026-12-23)

Section 12 waited in orbit and left the step at Kerbin's edge. Asked again after V49G's first flight: can the
whole recorded flight turn, ground and climb included, by launching when the ground has turned as far as Minmus's
place? Yes, and it needs no wait.

- **When.** The ground turns once in 40,400 s and Minmus goes round Kerbin once in 1,077,311 s, so both have
  turned by the same angle every 1 / (1/40,400 - 1/1,077,311) = 41,974 s, 14.03 degrees further each time
  (`MoonPadWait.TurnStepSeconds`). `MoonLaunchTurns.Settle` finds the launch the window wants, as for a start in
  orbit; `OnStep` moves it to the nearest step, or to the next nearest when that one does not solve. The window is
  then solved with the exit where that launch puts it (`ExitFixed`), and what is left is a bend.
- **Two axes.** The ground turns about Minmus's pole; Minmus's place turns about the normal of its orbit, 6 degrees
  away. So what was flown round Minmus (climb, parking orbit, burn, exit) turns about the pole. That is what the
  ground does by itself: the climb is over its pad by the clock alone, with no drawn shift. What was flown round
  Kerbin turns with Minmus and then swings, along the shortest arc, onto the point the ship really leaves Minmus
  at (`LaunchTurnAxis.Turn`). The mismatch ends up at Minmus's edge: a difference in distance from Kerbin of
  at most 0.0091 of Minmus's sphere (20 km), and a bend. **Replaced on 2026-12-26**: up to 0.1 of the sphere was measured on
  other flights, so the ship is aimed there with one burn as in section 17 (`MoonLaunchAim`), at the hour that suits it best, on
  no step of the ground. This turn is left for the flights that cannot be aimed (todo LOOP-STEP-AT-THE-EDGE-OF-MINMUS).
- **Extra laps** are not used. One more parking revolution moves Minmus on by 1.53 degrees while the ship leaves it
  in the old direction: up to 0.027 of its sphere of step a lap, to trim a bend that is no jump.

Measured on `minmus-ground-duna-recorded` (`MoonGroundLoopFixtureTests`, real builder, stock bodies, windows 0 to 20,
frame angles 0 and 137 degrees; "before" is the same test with the turn switched off):

| | Before (section 12) | Turned |
|---|---|---|
| Extra parking revolutions | 1 to 26 | 0 |
| The climb from the ground it was flown over | 0.00 m | 0.00 m |
| Minmus's edge, of its sphere | up to 0.177 | 0.0005 to 0.0091 |
| Bend at Minmus's edge | under 1 deg | 0.5 to 9.0 deg |
| Kerbin's edge | 84,160 km | under 1 m |
| Bend at Kerbin's edge | up to 177 deg | 2.4 to 8.8 deg |
| Duna's edge | 0 m | 0 m |
| Off the best day, at most | 24.1 d | 24.0 d |

| Window | 0 | 1 | 2 | 3 | 4 | 5 | 6 | 7 | 8 | 9 | 10 |
|---|---|---|---|---|---|---|---|---|---|---|---|
| Turn, deg | 56.2 | 112.5 | 140.7 | -177.1 | -144.2 | -102.0 | -31.7 | 38.6 | 80.8 | 123.0 | 165.2 |
| Bend at Minmus, deg | 5.7 | 9.0 | 8.7 | 5.8 | 2.5 | 1.4 | 2.3 | 3.9 | 7.7 | 9.0 | 7.3 |
| Bend at Kerbin, deg | 6.0 | 2.4 | 7.7 | 3.1 | 6.0 | 8.8 | 3.6 | 7.2 | 5.1 | 2.9 | 6.4 |
| Off the best day, d | -4.0 | -7.9 | -15.8 | -21.7 | 21.0 | 15.0 | 13.0 | 11.0 | 5.1 | -0.9 | -6.8 |

The samples beside an orbit lie as near the drawn one as they did to the recorded one (0.01 m over 357 of them), and
`MoonLaunchTiltReadTests` holds every reader of section 13 to an independent sum on this flight too.

**The wait of section 12 stays as the fallback:** a window that solves on neither step, and a unit whose turn is
declined (`touches-ground-a-tilted-turn-would-move Kerbin`, `moon-exit-orbit-not-recorded`, `launch-data-after-exit`),
still launches on a whole Minmus day and waits. On the recorded flight no window needs it.

## 15. Flights that end at a station, on the ground or at a moon of the target (2026-12-24)

Built for loops and supply routes alike. No recorded flight of these shapes is committed yet; the tests fly the
synthetic flights of `MoonLaunchFixture` for 20 windows each (`ReaimMoonLaunchTests.Arrivals.cs`).

**The rule.** The launch belongs to the moon the ship leaves; the wait at the target belongs to what it meets there.
Both are the existing pieces: `MoonLaunchTiming` answers when window j leaves, and `ArrivalHoldPlanner` (or the later
arrival of `LandingTurnHold`) how long it waits. What was missing is that they did not know of each other:

- **Every window arrives by its own time.** A moon launch leaves up to half a moon orbit from its even step, so the
  wait is worked out from that window's arrival (`HoldArrivingLater`, the moon's `DepartureOffsetSeconds` and the
  first wait round the moon), not from the cadence.
- **Room.** The cadence keeps room for one period of each thing the ship may wait for (`LongestWaitAtTarget`) on top of
  the span and the spread of the launches (`SpreadSeconds`). In the tests it costs no window.
- **Which row the trip is read from.** A tour of two moons of Jool that began at the Mun was read as a trip from Laythe
  to Vall. A plan that starts at another body than the planet of the moon gives way to the row that starts at the moon.

**When the moon's times are not taken.** `MoonArrivalRefusal` works the unit out unseen with and without them. They are
refused only when something would be out of place that is in place without them (`nothing-times-its-arrival`,
`air-or-ground-part-after-the-moon`); a part nothing can time either way is no reason, because the moon at least is then
right. A third body on the way (`timed-to-<body>`) is still refused: it needs a tour of its own.

**What counts more when no wait suits all.** A place over the ground under it: the moon over a landing place on it
(Gilly, whose day does not fit its month), a station over a landing after the dock. The loop's amber text says so.
A landing after a dock leaves the landing's own trigger off (`DescentTrigger.DecideDirectPathTrigger`): it knows no dock
and played the landing, and delivered the cargo, up to days before it. Found by the review of PR 3643.

**Measured** (tests, whole orbits and turned launches): a station exact to 0.01 s, one moon exact, a landing place as
exact as the flight from a planet has it. Laythe and Vall together drift 126 s a launch, inside their tolerance for 9
launches, the same as from Kerbin.

## 16. From the ground with no parking orbit (2026-12-24)

Section 12 asked every launch from Minmus's ground for a parking orbit to wait in, and section 14 made that wait
unnecessary: a turned window leaves when the ground and Minmus have turned by the same angle and waits for nothing. The
orbit is only needed by a window that does not turn. So a flight without a revolution it could repeat (none flown, one
with a drop out of warp inside, or something on the ground after it) is taken all the same, with
`MoonPadWait.WithoutParking`, when its launches turn: `MoonArrivalRefusal` settles the launch side on a copy
(`TurnsWithItsMoon`) and refuses with the old reason when they do not.

- The build line says `parkOrbit=none` in place of the orbit and its laps.
- A later window that does not solve launches on the moon day nearest its whole moon orbit and waits for nothing: right
  over its pad, off Minmus by at most half a day of its travel, for that launch only. None of the first 21 windows of
  `minmus-ground-duna-orbit` does; of 150 windows, 2 to 5 do on trips to Moho, to the ground of Duna and to Laythe and
  Vall (review of PR 3653).
- Measured (`minmus-ground-duna-orbit` of `ForgedFlights`, three launches): 0.8 m at Minmus's edge, 3.1 m at Kerbin's,
  0.9 m at Duna's; it was 293 spheres off at Duna. Lane FFL-7.

## 17. From a moon of a moon (2026-12-24, todo OPM-MOON-OF-A-MOON-NOT-TIMED)

Tal goes round Wal, and Wal round Urlum. A launch from Tal has two moons to find in place, and their rounds have no
common multiple worth waiting for. The rule is that of the wait at such a moon (`ArrivalHoldPlanner.TwoPeriods.cs`):
the inner one exactly, the outer one as near as whole rounds of the inner one bring it.

- `MoonOrbits` holds both rounds; one round alone converts to it, so every flight from a plain moon counts as before.
- `NearestFrom` counts Wal's miss from the RECORDED flight, not from the launch before or from window 0: counted from
  window 0, whose own launch already misses Wal a little, the misses add up launch by launch (found by the test that
  walks 100 launches).
- A launch stays within half a round of Wal of the best way home, as a launch from Wal itself does.
- Laps round Wal between the two exits are flown out, never cut: a lap cut there moves the ship off Tal's place as it
  leaves. Laps round Tal before them are cut as from any moon.
- No turn follows both rounds (`starts-at-a-moon-of-a-moon`), so the ship is aimed on the way out, as in section 18,
  twice: from Tal's edge to Wal's and from there to Urlum's (`MoonLaunchAim.Around`). For the outer aim Wal is the moon
  and Tal's place round it is its ground: what was flown round Wal turns by where Tal stands. The launch is the one, at
  most half a round of Wal and half a round of Tal from the best way home, where both course changes together cost
  least. Such times come once per round of Tal and are short, so the search follows every low sample down, not only the
  lowest. Measured: burns up to 12.4 m/s after Tal and 6.2 m/s after Wal, no step above 3 m at any of the three edges.
- Every ship is aimed, also one that leaves Tal after the first has left Wal's space.
- Not aimed: a flight that also touched the ground or the air of Wal (no known flight needs it).
- A start deeper than that is refused by name; no known pack has one.

## 18. From a moon no turn carries along (2026-12-24)

Sections 13 to 16 turn the whole launch side, moon and all, by one angle. That needs a moon that goes round at an even
pace at one distance. On a stretched orbit (Ike 0.03, Gilly 0.55, Bop 0.24, Pol 0.17, Tekto) it does not, and on a
tilted orbit over ground a tilted turn would move the turn is refused too. Such a flight launched on whole orbits of its
moon and jumped at the planet's edge. `MoonLaunchAim` replaces that, with the coasts of `MoonBends` (todo MOON-TURN):

- **The path past the planet turns** about the planet's pole by psi, the angle the departure solve asks for. The solve
  has all of the turn to itself (`exitFixed` false).
- **The part at the moon turns** by psi too from an orbit, and by the turn of the moon's own ground since the recorded
  launch when the flight touched that ground.
- **Between the moon's edge and the planet's** each ship flies a new coast, as long as the recorded one, that starts
  where the moon really is and ends on the turned path. One course change where they meet; a step in speed, not in
  place, at the moon's edge.
- **The launch time is free**: nothing but the cost ties it to psi. `Settle` takes the cheapest time within half a lap
  of the best day, asks the solve again for that time, and so on until the time moves by less than a second (at most
  six rounds; the turn flown is always the one of the time flown). No round leaves that half lap: the cadence keeps
  room for one lap (`MoonLaunchTiming.SpreadOf`), and a launch 0.54 laps off overlapped the one before.
- **What it may cost**: a burn of three quarters of the ship's speed at the planet's edge (`MaxBurnShare`) and a step at
  the moon's edge as large as the ship's speed there (`MaxEdgeStep`). The limits of the moon paths, the change of plane
  plus 100 m/s and three quarters, decide whether a launch is taken; here a window has no other launch, and the
  alternative is a jump of one sphere. With their edge step a third of the launches from Bop to Dres jumped (0.87 at
  most). With their burn 14 to 19 of 100 launches from Gilly to Duna are left, with gaps of up to 23 Kerbin years, and
  another lap of Gilly turns psi by only some 25 degrees (rules file section 16).
- **How low the coast may dip**: two radii of the planet (`MoonBend.ClearRadius`). A moon path may not go under 0.9 of
  the recorded low point; past Bop and Pol that point is virtual, far above Jool, and refused good launches.

A window's coasts are written into the recorded surfaces, pre-turned by what the moon's part turns more than the path
(`AimedMoonExit`), and then turned with everything else by psi. So the assembler, the pieces, the map and the watch know
one turn, as before. A window that cannot be aimed (`launch-aim-too-dear`) or solved launches on a whole orbit.

What else of the flight is drawn there:

- **A stage dropped at the moon** turns with the moon's part, and so does the orbit it is left in. A predicted fall to
  that ground stays as recorded (`OrbitArrivalTurn.GroundTailBody`): whoever draws it turns it with the ground.
- **A second ship that leaves the moon with the first** is aimed too, and the map takes its orbits as the flight does
  (`GhostPlaybackLogic.AimsItsCoasts`). An orbit about the Sun that is not the recorded one is still refused for it.
- **Samples recorded on an aimed coast** are not drawn on the map: `ReaimedLegFilter` holds the aimed coasts next to the
  transfer. Samples between the orbits past the course change stay.

**A hole at every sphere's edge.** The recorder ends one orbit a physics frame (0.02 s) before it starts the next where
the body changes. A head in that hole is drawn at the recorded samples, which a turned or aimed path does not pass: the
map icon jumped away for one frame at Bop's and Jool's edges (FFL-17's first flight, 2026-12-24). The drawn orbits of
every re-aimed window, piece and aimed moon path are joined there (`TrajectoryMath.CloseEdgeHoles`), and the samples in
the hole are put on the aimed coast. It was so before this section too, at the planet's edge of every re-aimed launch.

**An arrival on a whole orbit's window.** A window that keeps a whole orbit of its moon declines the departure turn, and
`TryAimAtTurnedEntry` took that for a departure given up for the arrival, so the landing lost its aimed way in. It asks
the moon's own decision first now.

**From such a moon to another one.** The aim on the way out (`MoonLaunchAim`, `ReaimMissionPlan.MoonExitAim`) and the
aim on the way in (`MoonArrivalAim`, `ReaimMissionPlan.MoonAim`) are independent: the path round the Sun is solved
between them. Both read their ships' passings with `MoonTrip.ReadNear`. From Ike's ground to Gilly and from an orbit
round Bop to a landing on Ike every launch leaves with its moon and meets the other within metres; what is left is
the wait at the target's edge where arriving later costs more than 100 m/s.

Read from numbers alone, never from a moon's name. A flight kept up to a burn round the Sun (`KeptLeg`) is refused.

Measured over 200 launches each (`ForgedFlights`, `OuterPlanetsFlights`):

| Flight | Dearest course change | Largest step at the moon's edge |
|---|---|---|
| Ike to Kerbin, ground / orbit | 6 / 3 m/s | 0.06 / 0.02 |
| Bop to Dres, ground / orbit | 74 / 63 m/s | 0.87 / 0.85 |
| Gilly to Dres, ground / orbit | 1,664 / 1,448 m/s | 0.24 / 0.39 |
| Tekto to Kerbin, ground | 23 m/s | 0.25 |
| Pol to Kerbin, orbit | 59 m/s | 0.18 |
| Bop to Kerbin, ground | 75 m/s | 0.61 |
| Gilly to Kerbin, ground | 727 m/s | 0.37 |
| Gilly to Duna, orbit | 1,064 m/s | 0.47 |

Of 7,200 launches of 48 flights (Gilly, Bop, Pol and Ike to every planet and the Mun, from the ground and from orbit)
four find no flight time (`tof-candidate`) and two, from Gilly's ground to Dres, no coast; they leave on a whole orbit. Gilly's cost is the
recorded coast time: Gilly stands 14 to 48 million metres from Eve, and the ship covers the rest in the same time.
Tests `MoonLaunchAimTests`, rows in the loop rule matrices. Lanes FFL-17 (Bop's ground) and FFL-18 (Gilly's orbit).

**From a station round the moon (2026-12-25, todo LOOP-STATION-ROUND-A-MOON-LEAVES-UNTURNED).** The same aim serves every start at a station that no turn
carries along with its moon: any station round a moon on a stretched orbit, and one on a tilted, stretched or backward
orbit round any moon. A level, round station round the Mun, Minmus, Laythe, Vall or Tylo keeps the turned launches.

- The station stands in the place of the ground: what was flown round the moon turns by how far the station has gone round
  since the recorded undock, its lateness counted (`LaunchStation.DegreesSince`). The launch time still is the cheapest
  within half a lap of the moon; the search looks 16 times per lap of the station.
- A tilted station goes round about its own normal, not the pole, so the part at the moon takes a rotation and the rest an
  angle (`AimedMoonExit.AtTheMoon`). Orbits, checkpoints, the last orbit of a dropped stage and recorded samples
  (`LaunchSideTurn.FromTheStation`) all take it.
- A station over about 2.5% stretched has no turn at all; the flight leaves it on whole laps, the cheapest of them.
- The step at the moon's edge has no limit for the last two (`AnyEdgeStep`): the station's plane, or the recorded direction,
  is the only way out, and a launch without an aim jumps by a whole sphere.
- `MoonArrivalRefusal` gives the station up only when none of the first three windows can be aimed.

## 19. From the ground of a planet (2026-12-24, todos LOOP-LAUNCH-FROM-A-SLOW-PLANET and REAIM-SOI-EDGE-DEPARTURE-JUMP)

A start on the ground of Moho has the shape of a start on a moon: its climb is drawn over ground that turns with the
clock (once in 14 Kerbin days), so the launch time says where the ship leaves. `MoonLaunchTiming.Ground` (`GroundLaunch`)
puts the planet and its day in the place of the moon and its round; everything drawn up to the planet's edge turns by
the ground's own angle, and nothing waits there. Built first for Moho alone; since step 5.1 of `plan-one-launch-planner.md`
(owner 2026-12-24, no wait at the edge when leaving) for every start from the ground whose launch side can turn.

Where the day is short (Kerbin, Duna, Eve, Eeloo, Plock) every direction comes round within half a day of the best hour, so
the launch turns exactly, as from the Mun. The best hour is the one of the window's own path (`WindowPaths`, rule G7): the
path is chosen first, on whole days, then the launch goes to the hour nearest it at which the ground points the climb
along it, and the ship flies that path's time. `WindowPathLaunches` reads its offsets from `MoonLaunchTiming` then.
The loop needs one day of the launch planet between two flights, as the wait did.

A flight that leaves whole turns round the Sun out (todo REAIM-SUN-STAY-CUT) gets the hour too: its windows are moved by what is
left out before the hour is looked for, and the room it needs is counted from what it plays, not from what was recorded.

Starts that keep whole days and the wait are named in the log (`keeps whole days: reason=`): `launch-station` and `launch-moon`
(a station in orbit or a moon of the launch planet on the way out; a base on the ground is none, 2026-12-25), `launch-data-after-exit`, and `no-room`: a flight so long that the day of room would make it skip a window. That one is found out
by working the unit out a second time on whole days, asked only when the day costs a window, and it keeps whole days when those
give more launches. The day is counted from the planet's edge (the laps cut before it come back as room), with the wait at the
target that this unit asks for. `RoomToWaitTests` has rows on both sides. A dropped stage still falling when the mission ends
(`fall-past-span`) is no such start since 2027-01-01: nothing is held here, so it is drawn for each launch until
it ends or the next one leaves.

### On a planet with a long day

Different from a moon: a whole turn would put the launch up to half a day (28 Kerbin days) from the window's best hour,
where the path round the Sun is dear or does not exist. So the exit is held where the ground points it (`ExitFixed`)
and the rest stays as a corner of at most 90 degrees, the owner's limit. `GroundLaunch.Settle` asks 31 hours, up to
0.3 of a day either side of the best one, and takes the one whose path changes course least: at both edges and at the
fold together (`OrbitDepartureTurn.BendMetersPerSecond`). The first hour that solves would not do: a window near half a
round of the Sun has hours whose path is tilted far out of the planets' plane. The cadence keeps 0.6 of a day free.

Not for a flight whose big burn was made round the Sun (`KeptFirstLeg`): its path up to that burn turns with the planet's place
round the Sun, whatever the hour, and the ground of Moho would stand 8 to 168 degrees away from it. Such a flight is not aimed
(`loop=refused reason=launch-launch-day`), as before this step; on a short day the two agree and it gets its hour.

Measured on `moho-ground-kerbin-orbit`, launches 0 to 4: no jump at either edge (before: one sphere at Moho each time),
corners at Moho of 41, 14, 26, 33 and 63 degrees, one launch per window. `GroundLaunchTests`, lane FFL-27.
