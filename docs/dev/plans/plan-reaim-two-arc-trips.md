# Plan: looped trips with a big burn, a long stay or a fast path round the Sun

Open steps of this page are ordered in `plan-one-launch-planner.md` section 4 (2026-12-23), the one plan
for loops and routes; this page keeps the detail.

Status: designed and measured 2026-12-23 on `9ae535b76f`. Steps 1 to 3 are BUILT 2026-12-23 and on for loops
switched on in 1.0.6, step 4's landings and long stays the same day (section 8). No released version writes the key that says so
(`loopTrueWindowsFromUT`). V20M flew green on both launches with the ship's attitude in the burn
(`2026-12-23_1202`), V20K and OC-2 green the same day; V20T is owed (section 8). Step S5 of
`plan-1-0-6-loops-and-routes-sequence.md`, todo FLYBY-SEAM-CENSUS-MISSES-JUMPS, weaknesses W3b, W3c and W3d
of `docs/dev/research/reaim-loop-solver-weaknesses-2026-12-18.md`.

## 1. The answer

One rule covers the shapes: **fly the recording as it is up to its last big burn round the Sun, and aim only
the arc after that burn.**

- The flight up to the burn is turned as a whole with the launch planet. It meets that planet's edge
  exactly as recorded, so there is no jump and no bend there.
- The burn stays at its recorded moment. Its direction and strength change a little per launch. The engines
  run there, so a small corner looks right.
- The arc after the burn is solved to the target planet with the solver we have
  (`OrbitArrivalTurn.SolveShell`, with the mid-course fold of `plan-reaim-transfer-plane.md`).
- A launch with no good answer keeps today's look and logs why.

## 2. What is refused today

`ReaimShapeCensusTests` runs every committed fixture recording that holds a Sun leg (29 rows) through
`ReaimClassifier.Classify`. 24 are aimed. Five are refused (since step 3 the loop builder aims
`kerbin-return-recorded` from its burn; the plain classifier still answers as below, and the forced faithful
setting and older loops go by that answer):

| Fixture | Flight | Reason logged | What it really is |
|---|---|---|---|
| `duna3-landing-stock` | Kerbin to Duna, lands | "transfer departs from a heliocentric parking orbit or mid-course correction" | leaves Kerbin at 88 m/s, waits 27 days (0.06 turn), burns 953 m/s |
| `moho2-landing-stock` | Kerbin to Moho, lands | same | leaves at 245 m/s, waits 5.4 turns, burns 2256 m/s |
| `kerbin-return-recorded` | Jool to Kerbin orbit | same | leaves Jool at 450 m/s, waits 42 days (0.01 turn), burns 1455 m/s |
| `mun-duna-recorded`, `minmus-duna-recorded` | moon launches | "target 'Sun' is not a direct child" | W3a, aimed by the moon path of `MissionLoopUnitBuilder` already |

`duna-park-recorded` (1.4 turns, burn 955 m/s) is aimed today by the parking rule. That rule turns only the
parking orbit, and both turns refuse it (`solar-park`). In 21 of 21 launches it still jumps at both planets
(bend 102 degrees at Kerbin, 76 at Duna, medians).

So all recorded W3b flights are one shape: leave the planet slowly, wait round the Sun, make one big burn.
No fixture holds a true mid-course burn over 5 percent, a transfer over 1.5 turns, or a hyperbolic one.
The largest correction in an aimed flight is about 3 percent (`eve3-landing-stock`). Those shapes are
measured on synthetic flights below.

### The three owner fly-bys

From the todo entry only; the logs are on the owner's PC and were not read for this plan.

| Mission | Under the W3f ruling? |
|---|---|
| Moho by way of another planet | yes: it passes a second planet (jumps at Eve and at Moho) |
| Jool to Tylo | yes, by the same entry: "Moho and Jool-Tylo pass more than one planet" |
| Dres, started from an orbit round the Sun | **no**: one planet, no assist. Section 6 |

One thing to confirm on the PC for Jool to Tylo: a plain Kerbin to Jool to Tylo flight is NOT refused
(`jool-tylo-recorded` is aimed). So the owner's flight must hold something else, a second planet as the entry
says or a big burn. Its log has the line with the reason; if it reads "mid-course correction", the flight belongs
to this plan and not to the ruling.

The ruling, in `docs/dev/done/todo-and-known-bugs-v13.md`, "Explicitly out of scope (faithful replay is the
accepted, UI-surfaced behavior; revisit only on playtest demand)":

> **Gravity-assist / multi-heliocentric-leg transfers** - `ReaimClassifier` rejects more than one
> heliocentric leg (ReaimClassifier.cs:141-146); re-aiming a chained assist is a different problem class (the
> assist geometry constrains every leg jointly).

The weaknesses document repeats it as W3f. Nothing here designs for those two.

## 3. The rules, as the player meets them

1. The ship leaves its planet as recorded, with no jump. It may lift off up to 6 hours early and wait at
   the edge of the planet's sphere (owner ruling 2026-12-22, already built).
2. It flies its recorded path round the Sun, and burns when it burned.
3. The burn points a few degrees off the recorded one, so the ship meets the planet where it is now.
4. On the way to a tilted planet the path may bend once more, slightly (owner ruling 2026-12-22).
5. It arrives at the recorded place and angle on the edge, turned with the planet. A small bend may stay.
6. If one launch has no good path, that launch looks as it does today.

## 4. How it works

**Which flights.** The classifier finds the transfer run as today. Where it now refuses with a Sun segment
before that run, it answers a "kept first leg" plan: launch planet, SOI exit, every Sun segment before the
burn, the burn instant, the arc after it. Corrections under 5 percent after the burn are absorbed in the
solved arc, as today.

**When.** The planets must stand at the burn and the arrival as they did in the recording. That is the
schedule of `ReaimWindowPlanner.Plan`, fed with the burn instant and the burn-to-arrival time. Launches are on
the exact best day (no snap to whole launch-planet days). The first launch, not only its burn, waits for the
first play to end. The turned liftoff uses the clock of the departure turn
(`TurnedLaunchAdvanceSeconds`): earlier within one day, paid back by the wait at the sphere's edge.

**Turn of the first leg.** psi = the launch planet's direction of travel at the live exit minus that at the
recorded exit, about the pole. It needs no solver. As built there are two ways to turn, chosen by whether the flight
touches the launch planet. From the ground: the launch goes up to a day early (`launch=early`), so the ground
carries every piece round, and the wait stands at the edge. A flight that starts in orbit there (the Jool
return) has no ground to line up with: nothing moves and nothing waits (`launch=in-place`), and the recorded
samples round the planet take psi through the unit's shift clocks (`LaunchSideTurn`), as a moon launch's do. For Kerbin, whose orbit is round and flat, the turned leg is
exactly the recorded one. For Jool or Duna as the launch planet the orbit is slightly oval, so the leg is flown
on from the live planet's position and velocity plus the turned recorded exit. Burns inside the stay keep
their recorded strength, turned by psi. Every launch-side orbit takes the same psi, as in the departure turn.

**The solve.** From the burn point: `SolveShell` with `R1` = the point where the kept leg ends,
`LaunchVelocity` = the ship's velocity before the burn, the recorded burn-to-arrival time, the recorded entry
point turned with the arrival, fold policy `WhereSmaller`.

**Waits.** No new wait. The only one is at the launch sphere's edge (`SoiHold` in the wait schedule of PR
3526). Whole turns round the Sun that are left out (step 5) are a parking-orbit cut, not a wait.

**An arrival that may not turn.** A landing the arrival turn refuses (`moho2` drops a stage that leaves Moho; `duna3`, which
passes Ike, until 2026-12-27) still gets the aimed trip, with the jump at the target's edge an aimed flight has today
when its arrival is refused. That is at most the size of the sphere, not millions of kilometres.

**When a launch is refused.** Keep today's look and log one line per launch when: the solver has no answer;
the ship would not be entering the sphere; the arrival is too steep for the turn; or the burn turns the path
by more than 30 degrees from the recorded burn. A refusal known when the loop is built (for example a burn
later than 80 percent of the trip) refuses the whole loop, so launches do not mix looks. A loop that is not
aimed keeps today's clock and segments bit for bit.

As built: "more than 30 degrees from the recorded burn" is the bend of the path at the burn, at most the
recorded burn's own bend plus 30 (`KeptFirstLeg.BendsTooFar`). Whole turns of the stay are left out of the 80
percent: `moho2` burns at 95 percent of the clock but 58 percent of the trip, and aims in every launch. The loop
is first worked out unseen on copies of its values, so a refused one never differs from today's; its one line is
`kept first leg: mission='<name>' member=<id> loop=aimed|refused reason=<r> exitUT= burnUT= burnAt= stayTurns= orbits=`.
Loop reasons: `burn-late`, `arrival-<why>` (a landing the descent trigger times, a station, a moon tour; any other
landing is aimed, below), `launch-moon`, `cut-in-the-stay`, `launch-<why>` (`other-recording-round-the-sun` among them: only the ship's own
Sun leg is turned; a stage that left the target for the Sun after the arrival is let be). Launch reasons: `burn-turn`, `kept-leg-state`, `assemble`, and the solver's own.

## 5. Measurements

Windows 0 to 10. Every number is the largest of the 11, in degrees, unless two are given (median / largest).
Launch edge: 0 jump and 0 bend, by construction. Every solved arc ends on the target's edge within 1 m, and
no fixture launch enters the sphere before its recorded entry.

| Fixture | refused | recorded burn | turn at the burn | mid-course corner | arrival bend | loops every |
|---|---|---|---|---|---|---|
| `duna3-landing-stock` | 0 | 953 m/s, 0.0 | 2.0 / 4.8 | 0 | 0.9 / 3.0 | 2 windows |
| `moho2-landing-stock` | 0 | 2256 m/s, 7.0 | 7.2 / 13.5 | 5.7 / 6.4 | 5.9 / 13.1 | 18 windows |
| `kerbin-return-recorded` | 0 | 1455 m/s, 3.2 | 5.1 / 12.5 | 2.4 / 3.7 | 2.5 / 21.8 | 4 windows |
| `duna-park-recorded` | 0 | 955 m/s, 0.0 | 2.5 / 4.4 | 0 | 0.5 / 0.9 | 2 windows |

The burn is 840 to 1119 m/s for `duna3`, 1933 to 3384 for `moho2` and 1425 to 1742 for the Jool return. The game
code gives the same table on stock orbit objects (`ReaimKeptFirstLegTests.TheResolversSolve_GivesThePlansNumbers`,
the first three rows). The Jool return's own loop starts two windows later (the first launch waits for the first
play): burn 6.2 / 12.7 degrees and 1423 to 1743 m/s, corner 2.6 / 4.4, arrival 2.4 / 12.2, largest gap 15 m, at
Jool's edge. Without the fold Moho arrives 45
to 80 degrees off and 6 of 11 launches are refused, so the fold is needed.

**Whole turns round the Sun left out.** Each launch then moves so both planets still stand as recorded at the
burn: x (n_target - n_launch) = n_launch * turns * period, modulo a full circle.

| Fixture | turns kept | loops every | turn at the burn | arrival bend |
|---|---|---|---|---|
| `moho2-landing-stock` | 5.42 (all) | 18 windows (about 2430 days) | 13.5 | 13.1 |
| | 2.42 | 9 | 13.9 | 14.4 |
| | 0.42 | 3 (about 405 days) | 6.4 | 24.2 |
| `duna-park-recorded` | 1.39 (all) | 2 | 4.4 | 0.9 |
| | 0.39 | 1 | 4.4 | 0.9 |

**Mid-course burn (W3b), synthetic**, a burn that changes the orbit's size by 6 percent, at a fraction of the
trip. Cells: refused launches, turn at the burn, arrival bend.

| Route | 0.1 | 0.3 | 0.5 | 0.7 | 0.8 | 0.9 |
|---|---|---|---|---|---|---|
| Kerbin to Duna | 0, 6, 2 | 0, 4, 1 | 0, 9, 1 | 0, 13, 1 | 0, 18, 1 | 0, 61, 2 |
| Kerbin to Eve | 0, 10, 63 | 0, 3, 9 | 0, 3, 36 | 0, 3, 28 | 0, 3, 70 | 5, 5, 58 |
| Kerbin to Moho | 0, 15, 64 | 0, 13, 52 | 0, 12, 40 | 0, 14, 27 | 4, 13, 17 | 7, 16, 23 |
| Kerbin to Dres | 0, 13, 28 | 0, 16, 32 | 0, 20, 37 | 3, 24, 30 | 5, 41, 42 | 9, 68, 61 |
| Kerbin to Jool | 0, 4, 4 | 0, 10, 5 | 0, 16, 8 | 0, 31, 12 | 3, 28, 14 | 6, 64, 11 |
| Jool to Kerbin | 0, 10, 21 | 0, 19, 34 | 0, 10, 26 | 0, 12, 12 | 4, 8, 5 | 7, 9, 4 |
| Duna to Kerbin | 0, 6, 4 | 0, 7, 2 | 0, 7, 1 | 0, 8, 1 | 0, 11, 1 | 3, 13, 1 |

A burn in the first half of the trip works on every route. After 80 percent the short last arc cannot make up
for where the target is. Those keep today's look.

**One arc over the whole trip, ignoring the burn**, was measured too. For the slow-exit fixtures it is wrong: the
ship would leave Kerbin at 811 to 1190 m/s instead of 88, Jool at 1652 to 1903 instead of 450, and its big
burn would bend nothing. For a small mid-course burn it is no worse than the kept leg (Jool at 0.7: 9 against
31) and is never refused, but its burn changes nothing on the map. Not chosen, for one rule instead of two. If
a real flight with a late mid-course burn turns up, it is the fallback to measure first.

**Turning the first leg a little more or less** to suit the burn (up to 30 degrees) gains half a degree and costs
a bend at the launch planet. Not chosen.

**Long transfers (W3c), synthetic.** Fly the N whole turns as recorded, aim the last part turn. Refused: 0 in every
row.

| Route | turns | corner where the last turn starts | arrival bend | one multi-turn arc instead: bend leaving / arriving |
|---|---|---|---|---|
| Duna | 1, 2, 3 | 4, 4, 4 | 1, 4, 1 | 2, 4, 1 / 1, 3, 1 |
| Eve | 1, 2, 3 | 4, 3, 3 | 7, 16, 16 | 51, 41, 42 / 60, 46, 51 |
| Moho | 1, 2, 3 | 17, 10, 18 | 44, 7, 47 | 47, 62, 46 / 68, 114, 53 |
| Dres | 1, 2 | 10, 10 | 8, 7 | 48, 81 / 26, 22 (5 of 11 launches no answer for 2 turns) |

The corner stands where no engine burned, like the fold. It needs no new solver. The multi-turn arc needs one and
is worse.

**Fast transfers (W3d), synthetic**, flight time at 0.6 to 0.2 of the usual. Every launch of all 24 rows has an
answer and ends on the edge. A hyperbolic one appears at 0.45 for Dres and Eeloo, 0.3 for Moho and Jool, 0.2 for
none of Duna or Eve. One arc without a fold leaves: Jool at 0.3 a bend of 6 leaving and 2 arriving, Moho 10 and
17, Dres 18 and 9, Eeloo 32 and 12. The faster the trip, the smaller the bend.

**Model limits.** The planets are the stock elements; they carry the recordings' edges within 0.1 to 51 km. The
numbers above come from the solver, not from the game. The full sweep is commit `afdd298cbd` on this branch
(`ReaimTwoArcTripTests`); the kept cells pin the fixture rows, four mid-course burns and section 6. The long
and fast tables have no pinned cell yet; steps 6 and 7 bring theirs.

## 6. A flight that starts in orbit round the Sun (the owner's Dres mission)

It has no launch planet. Today the classifier can find no trip in it: the Sun is the first body, and nothing is
above the Sun. Two ways to loop it:

- **A. As recorded, once a target year.** The planet's orbit never changes, so after one Dres year (about 2217
  days) Dres is exactly where it was. Nothing is solved, nothing bends at Dres. The loop is rare.
- **B. At any launch time, the whole flight turned with Dres.** Nothing ties the starting orbit to a planet, so it
  may be turned as a whole. Synthetic, starts at 15.5e9 m: refused 0 of 11 for Dres, Duna and Moho; turn at the
  burn 11 to 20 degrees; arrival bend 8 to 18 for Dres, 1 for Duna, 57 for Moho.

Recommended: B, with A as the fallback for a loop B refuses. B lets the player choose the interval, as for any
flight with nothing to wait for. A start from a station round the Sun must use A: the station does not turn. This
is the last step, because no committed recording has the shape.

## 7. Who reads it

| Reader | Today | Needed |
|---|---|---|
| `ReaimMissionPlan`, `ReaimWindowDigest` | one Sun leg; the digest hashes the inputs | the kept leg and burn instant, added to the digest |
| `ReaimPlaybackResolver.BuildWindowSegments` | one solved orbit, optional second | kept Sun segments turned by psi before the solved one or two |
| `ReaimSegmentAssembler.ReplaceHeliocentricLeg` | every Sun coast collapses into the solved leg | only coasts from the burn on |
| `OrbitDepartureTurn.DecideEligibility` | refuses `solar-park` | accepts the kept leg; every other refusal stays |
| `GhostMapPresence.ExpandStoredBoundsAcrossEquivalentSegments`, `IsLegSupersededByReaimedConic` | know the fold | the same two traps at the burn: the line before it must not run on past it |
| Seam census, `SeamCrossingTracker` | measures the fold as `seam-join` | the burn is a second `seam-join` |
| Parking rule of `duna-park` (`DepartedFromHeliocentricPark`, S4 landing restitch) | its own path, geometric flight time | older loops and routes only since step 4 (section 8) |
| Flight and map ghosts, Tracking Station, far camera, CommNet, `RouteLoopClock` | read the segment under the clock | nothing expected; the lanes prove the map and Tracking Station |
| Solar arcs over e = 1 (step 7) | `IsSaneTransferConic` and four callers | accept a hyperbola; check the map line draws an open Sun orbit |

A supply route over such a flight reads the same loop unit. No edit under `Logistics/`. A route that delivers on
today's clock must keep its days: new behaviour only for loops switched on in the version that ships it, as for
REAIM-PAD-ALIGNED-WINDOWS-DRIFT.

## 8. Build steps

One builder each. Steps 1 and 2 shipped behind a constant switch; step 3 deleted it.

| Step | Work | Files | Tests | Lane |
|---|---|---|---|---|
| 1 BUILT | Plan and clock: the classifier returns the kept-leg plan; psi and the early liftoff from the closed form; eligibility. Switch off | `Reaim/ReaimClassifier.cs`, `Reaim/OrbitDepartureTurn*.cs`, `Reaim/ReaimWindowDigest.cs`, `Missions/MissionLoopUnitBuilder.cs` | the three fixtures give the plan; all other units keep their digest with the switch on and off | none |
| 2 BUILT | Per launch: turn the kept Sun segments, solve from the burn, fold, assemble, refuse with a reason | `Reaim/ReaimPlaybackResolver*.cs`, `Reaim/ReaimSegmentAssembler.cs`, a new `Reaim/KeptFirstLeg.cs` | section 5's rows through `BuildWindowSegments`; gaps between segments under 1 km; a refused launch gives today's segments | none |
| 3 BUILT | Map traps and the census join at the burn (proven, no code needed); switch on for flights that end in orbit, for loops switched on in 1.0.6; refused launches on the build line | `Missions/MissionLoopUnitBuilder*.cs`, `Reaim/KeptFirstLeg.cs`, `Reaim/ReaimPlaybackResolver.KeptLeg.cs` | the line before the burn ends at the burn; one join per launch; the ship moves every second through the burn; loops switched on in a released version, and routes, bit for bit as before | V20M, V20T, V20K and OC-2 re-authored on `kerbin-return-recorded`, flights owed |
| 4 BUILT | Landings and stays of a turn or more, flown whole, the `duna-park` shape included | the above, `Reaim/OrbitArrivalTurn*.cs`, `Reaim/OrbitDepartureTurn.Eligibility.cs` | `duna3` and `moho2` aimed with the arrival refused by name: `ReaimKeptFirstLegLandingTests` | V3S on `duna3-landing-stock`, green 2026-12-23; LH-3 on `duna-park-recorded`; AT-1, TP-4, TP-9, V25M, LH-1 on the older clock |
| 5 BUILT | Leave out whole turns round the Sun, launches moved by x | `Reaim/KeptFirstLeg.cs`, `Reaim/ReaimWindowPlanner.cs`, `Reaim/ReaimPlaybackResolver.KeptLeg.cs`, `Missions/MissionLoopUnitBuilder.KeptFirstLeg.cs` (owner 2026-12-23: yes, section 10 question 1) | `moho2` loops every 3 windows, `duna-park` every one; the join of the cut stay closes | LP-6 on `moho2-landing-stock`, LH-3, LH-1, FFL-3, FFL-13 re-authored, green 2026-12-24 |
| 6 BUILT | W3c: a transfer of more than a turn becomes a kept leg of N turns with no burn, and the turns are left out | `Reaim/KeptFirstLeg.cs` (`AimedFrom`), `Reaim/ReaimClassifier.cs` | `duna-slow-trip-recorded` aimed at every window, both edges within a metre | LP-15, green 2026-12-24 |
| 7 BUILT 2026-12-24 | W3d: hyperbolic Sun arcs. Not here: such a flight is flown by the slingshot code (`plan-slingshot-missions.md`), which draws open orbits already | `Reaim/TourPlan.cs`, `Missions/MissionLoopUnitBuilder.Tour.cs` | `TourSearchTests.AnOpenPathRoundTheSun_IsFlownAgainAtEveryWindow`, the matrix row of `jool-fast-trip-recorded` | FFL-90, green 2026-12-24 |
| 8 | A flight that starts round the Sun (section 6) | `Reaim/ReaimClassifier.cs`, `Missions/MissionLoopUnitBuilder.cs` | the pinned Sun-start cells through the builder | needs a recording lane first |

**Built 2026-12-23 (steps 1 and 2).** `Reaim/KeptFirstLeg.cs` (the leg, the refusals, both lines),
`Reaim/ReaimPlaybackResolver.KeptLeg.cs` (fly, solve, assemble), `Missions/MissionLoopUnitBuilder.KeptFirstLeg.cs`
(the unseen trial, the in-place turn's clock), and a few lines each in the classifier, digest, assembler, departure
eligibility and `GhostPlaybackLogic.LaunchCutShift`. Tests: `ReaimKeptFirstLegTests`. With the switch on only
`kerbin-return-recorded` changes of 99 fixtures; `duna3` and `moho2` are refused `arrival-landing`. With it off every
unit, digest and window of the 99 is the same to the last bit as on `2538a9cdbf`. The launch from the ground is
proven on `duna3` cut to end in Duna orbit: earlier rows and the dropped stage turn with it.
The kept leg replaces the few minutes of recorded samples round the burn by its orbit, which runs to the burn's end;
a re-aimed window never draws samples round the Sun.

**Built 2026-12-23 (step 3).** Corrections to the plan above, from the code and `ReaimKeptFirstLegReaderTests`:

- The map needed no code. The turned leg ends and the solved arc starts at the same instant, so the rules built for
  the fold already stop the line at the burn (`IsBuiltOrbitChange`) and keep the recorded burn hidden
  (`IsLegSupersededByReaimedConic`). The chain has no traced piece round the Sun and no hole. The flight map and the
  Tracking Station read the same lists.
- The census needed no code. It measures every pair of built arcs that touch, so the burn is its own `seam-join`. Its
  `recordedUT` (37099419.3) tells it from the fold's.
- The burn's samples: an aimed launch has none. The ship, the map icon and the far camera fly on along the turned leg
  to the end of the burn (863 s of physics samples, of which the engine runs the last 260 s) and from there on the solved arc: no step off one second of flight over 1 km in windows
  0 to 10. The engines still fire at their recorded moment.
- The switch is deleted: every loop and route takes the turn from its next launch
  (`docs/parsek-missions-design.md` 7.5a). A run already under way when an older save is first loaded ends on the
  clock and look it was started with (`UnitTiming.Earlier`, `reason=finishes-earlier-run`).
- A launch that turns in place is not moved by its turn, so the first launch may go as soon as the loop is on:
  the first-launch floor leaves out the day an early liftoff can take (`FirstDepartureNotBeforeUT`).
- The loop's build line ends in `refusedLaunches=<n>/11`: the first 11 launches solved unseen, nothing kept.
- Of the committed fixtures only `kerbin-return-recorded` changes (`OnlyTheTripsWithABigBurnChange`). A committed
  fixture that launches from the ground, burns round the Sun and ends in orbit does not exist; the first real flight of
  that shape is a recording lane or waits for step 4.

- **An F9, revert or rewind to before the switch-on** moves the loop's start back to the new "now"
  (`MissionStore.RestampLoopsAheadOfClock`). The key moves with it, or the loop would read as switched on in an older
  version: one ship every 40,363,607 s became 20 copies with jumps. The other writers of the start (the switch, a
  copy, a load) already kept the two together; a rename and a link never touch them, a route has its own start.
- **The ship's attitude** follows the recording, not the drawn path alone. The recorded nose stands 0.00 degrees off
  the recorded push of the burn, so the drawn one must stand on the drawn push. Per launch the recorded attitude
  against the path is turned by the rotation that takes the recorded push to this launch's
  (`KeptFirstLeg.ThrustTurn`: 5.2 to 19.6 degrees in windows 0 to 10), from the first sample of the burn to its end.
  The coasts before and after it lead with the recorded end of the ship (here: engines ahead). The rule for every
  turned arrival is section 5.5 of `docs/dev/design-ghost-attitude-seams.md`.

**Built 2026-12-23 (step 4, landings).** `ReaimKeptFirstLegLandingTests`, `ReaimKeptFirstLegReaderTests`.

- A landing no longer refuses the loop. `KeptFirstLeg.ArrivalRefusal` answers what may still refuse it, and the build
  line of an aimed loop says `arrival=turned`, or why the arrival keeps its place (`arrival=moon-pass` for `duna3` until 2026-12-27, `turned` since).
- An arrival that may turn meets the solved arc at the sphere's edge, with the landing turn's own wait: `duna3` without
  its pass of Ike and the stage it left there reads 0 m at the edge in launches 0 to 10.
- An arrival that may not is aimed at the target's centre (`ShellInputs.ToCentre`, the fold included), as every aimed
  flight is whose arrival is refused. `duna3`, launches 0 to 10, today against now: Kerbin's edge up to 27,000,000 km
  against 0; Duna's edge 4,800,000 to 41,400,000 km against 47,920 km, one sphere of Duna; the burn and the kept joins 0.
  One ship every 2 windows instead of 20 at once. The burn turns the path by at most 4.9 degrees at 843 to 1125 m/s.
- The landing comes down over the recorded ground: the arrival hold lines Duna's day up with the recorded one, and the
  whole descent is flown at whole Duna days after the recording (0.00000 degrees off in 11 launches).
- A window of a kept first leg names its samples at the target although its arrival did not turn
  (`ReaimPlaybackResolver.ResolveForFrame`): the capture burn is flown instead of the ship standing still, and the plan
  of the ship's attitude reads the recording. The nose stays within 0.05 degrees of the drawn push through `duna3`'s burn.

**Built 2026-12-23 (step 4, long stays).** `moho2` waits 5.4 turns and is aimed in launches 0 to 10.

- The stay is flown whole: no loiter cut may fall in it (`MissionLoopUnitBuilder.OutsideTheStay`), and `stay-of-a-turn` is
  gone. The loop launches every 18 windows (52,530,235 s, 2432 Kerbin days), one ship instead of 20 at once.
  Leaving whole turns out is step 5.
- Launches 0 to 10, today against now: Kerbin's edge up to 27,100,000 km against 0; Moho's edge 238,000 to
  10,500,000 km against 9645 km, one sphere of Moho (`arrival=debris-leaves-target`); the burn and the joins 567 km
  against 0. Burn turn 6.1 / 13.2 degrees at 1945 to 3440 m/s, mid-course corner 6.0 / 6.5, arrival 5.3 / 10.3. The
  landing is over the recorded ground (0.00000 degrees), and the wait for Moho's day (710,000 s) is at the edge.
- The recorded burn steers: its nose is up to 18.4 degrees off the push, and every launch draws the same 18.4.
- Two launch rules had to give way for it, on a kept first leg only. A dropped stage that leaves the target for the
  Sun after the arrival no longer reads as `other-recording-round-the-sun`; its own 60 s round the Sun are drawn
  where they were recorded, as on every aimed landing. And a stage still flying when the ship has landed (42 minutes
  here) no longer refuses the early liftoff (`fall-past-span`): the engine draws that fall once per launch, in the
  wait before the next (`GhostPlaybackLogic.TryComputeFallLoopUT`). A launch turned in place has no such wait and
  was refused until 2027-01-01; it draws the fall of each older launch beside the next one instead.

**Built 2026-12-24 (step 5).** `ReaimKeptFirstLegTests`, `ReaimKeptFirstLegReaderTests`, `LoopHandOverLaneSpecTests`.

- One cut an orbit, whole turns of the RECORDED orbit's period, in the middle of its recorded coast with at least an
  hour of coast on each side (`KeptFirstLeg.TryCutWholeTurns`): the ship is still seen leaving its planet's edge and
  drifting up to its burn. The clock's other cuts keep one turn and start at the front; they do not touch the stay.
- The windows move by x (`ReaimWindowPlanner.WindowOffsetSeconds`), so both planets stand at the burn as recorded.
  The cadence is counted from the played span, not the recorded one.
- A launch from a planet on a stretched orbit leaves with another speed, so its own orbit takes another time round than
  the recorded one. The orbit is then drawn as two pieces that meet where the cut starts, each on its own clock
  (`OrbitSegment.aimedClockSeconds`); one piece would hop by up to 260 km at the burn (`moho2`).
- Numbers, launches 0 to 10, before against now: `moho2` every 18 windows against 3, burn turn 13.2 / 13.8 degrees at
  most, arrival bend 13.2 / 6.1, the step at Moho 1.9 / 1.4 spheres; `duna-park` every 2 windows against 1. The made-up trips:
  to Duna (4.6 turns) every 4 windows against 2, to Jool (1.46 turns) every 100.9 Ms against 70.6 Ms. No launch refused.
- A loop from before 1.0.6 finishes the run under way or the launch it announced, then takes the first launch of its own
  windows after that: they are other windows, so half a window's distance (`SameWindowSeconds`) no longer applies.
- What the ship left behind goes on over the turns left out (`LeftBehindShips.RunOnOverTheCuts`, for every cut of the loop clock): a probe or stage in orbit
  round the launch planet has the ship's clock, and the turns are no whole laps of its orbit. Its orbit is drawn as two
  pieces that meet at the cut, like the ship's. Lane LH-3 found it (`2026-12-24_1336`): a probe round Kerbin moved
  2,554 km on the map in one frame. Its icon in that frame is driven at the live clock
  (`GhostMapPresence.ReplaceSeedOfAnotherClock`; `2026-12-24_1448` stood 1,066 km off). A piece with no orbit round the launch planet, such as a probe left at the Mun, is
  not covered.
- Not touched: a flight the loop does not aim from its burn (`kept first leg: ... loop=refused`, `leftOut=0.0`), a small
  course correction inside the wait (two orbits, each cut by its own whole turns, so up to two part turns are flown).

**The `duna-park` shape (step 4, measured and moved 2026-12-23).** A loop switched on from 1.0.6 on takes this path
(`ReaimClassifier.Classify`: the parking rule stands only when there is no kept leg). Aimed in launches 0 to 10:

| | parking rule (before) | on this path |
|---|---|---|
| Kerbin's edge | jump of 20,700 to 167,000 km | 0 |
| end of the burn round the Sun | hole of 136 s, 1206 km apart | 0 (burn turn 0.1 to 4.4 degrees, 946 to 1246 m/s) |
| Duna's edge | one sphere, 47,921 km | the same |
| the drawn Duna arrival | 33 days early, then a wait in the parking orbit | when recorded, then 0.1 to 16 h at the edge |
| ground under the landing | 0.00 degrees | the same |
| launches | every 2 windows, the same clock, the same cuts | the same |

It follows the owner's ruling of 2026-12-22 that no trip jumps where it leaves (question 2, section 10). More of the
recorded flight is kept: the leg after the burn takes the recorded time, not 33 days less. The landing leaves the
descent trigger (`left path=direct reason=hold`), and `duna-park-recorded` is the only fixture that flies the
trigger's parking path, which older loops and routes stayed on until 2026-12-24 and now fly only for the run under way
at the first load. So the lanes that guard that path (AT-1, TP-4, TP-9) and the older look (V25M) switch their loop on
with the seam's `olderClock` at a UT inside such a run, LH-1 flies the switch itself, and LH-3
flies the new look on two launches, with a far watch through the burn and down to the ground.

**Step 6, as built (2026-12-24).** The transfer is the kept leg itself, from Kerbin's edge to two hours and a second past
the end of its whole turns: room for the cut with an hour of coast on both sides. The ship is there where it was two hours after
it left, so the arc from that instant is an ordinary one of less than a turn. It is aimed like the arc after a burn;
corrections on the way are left to it, and the ship turns no engine (`thrustTurn=0`). A slow trip after a stay and a burn
is both: the stay and the trip are each cut by their own turns. The turns are counted piece by piece, each piece by its own
period (`WholeTurnsOfTransfer`): counted by the first piece alone, a trip of just under a turn with a small correction early
on lost a whole turn and most of its launches. The bend limit of a burn does not hold here, since the ship turns no engine;
with it, 3 to 4 of 11 launches of a 1.3 turn trip from Eeloo were refused. A trip of up to a turn, and one of a few hours more, is aimed
from its start as before. The unit's windows, cadence and refusals are those of steps 1 to 5.

Recording lanes for
steps 6 to 8 came first: a slow Duna trip of 1.6 turns, a Jool trip at 0.3 of the usual time (about 4.8 km/s
leaving Kerbin), a ship cheated onto a Sun orbit that burns for Dres.

**What a lane must prove.** One line per launch, next to the existing `transfer plane:` line:
`kept first leg: member=<id> window=<k> verdict=aimed|refused reason=<r> psi=<deg> burnUT=<ut> burnTurn=<deg> burnDv=<m/s> thrustTurn=<deg>`.
Then, for two launches running:

- `kept first leg: ... window=0 verdict=aimed` and the same for the next window;
- `seam-crossing ... from=Jool to=Sun verdict=clean` and `from=Sun to=Kerbin verdict=clean`, `reaimed=true`;
- `seam-join ... body=Sun verdict=clean` at the burn;
- the census line with `jumps=0 unmeasured=0`, and no `icon-jump` or `line-blink`.

The lanes (2026-12-23; V20M flown once on this shape, the others not). `ReaimKeptFirstLegLaneSpecTests` recomputes every stop and runs
every pattern over the code's own lines.

- **V20M** proves the list above: launches 0 and 1, stops on both sides of Jool's edge, of the burn, of launch 0's
  fold (launch 1 has one arc) and of Kerbin's edge, and a far watch through the end of the burn on launch 0.
  PASS `2026-12-23_1051` (b320cf9271, attempt 1, 274 s): both launches aimed, psi 133.910 and -82.159,
  `refusedLaunches=0/11`; Jool's edge 1 m, both burns joined at 0 m, Kerbin's edge 41 and 62 km (0.0005 and 0.0007 of
  its sphere); 4 crossings of 4 clean; the watched ship within 22.9 m over 3558 samples; no `icon-jump`, no
  `line-blink`. That build drew the ship nose first in the burn. Owed: a re-flight that reads
  `Coast attitude: ... run=[..,37099419.3] lead=engines-ahead source=as-recorded cos=-0.9x`.
- **V20T** opens the Tracking Station 60 s before Kerbin's edge on launch 0 and crosses it there.
- **V3S** (step 4, green `2026-12-23_1710`) loops the landing `duna3-landing-stock` with V20M's stops: Kerbin's edge clean and the burn
  joined on launches 0 and 1, Duna's edge `verdict=jump ratio=1.000` and nothing else (its arrival keeps its place), and
  launch 0 watched through the burn, the capture burn and the way down to the touchdown.
- **V20K** stands on launch 0's Kerbin coast; the Space Center still draws nothing of a flight that starts at Jool.
- **OC-2** turns `forceFaithfulLoopPlayback` on and keeps its stops, its two copies and its three jumps.

## 9. Risks

- **The exit is not measured.** SETTLED 2026-12-23: V50M, V49M and V49K read
  `unmeasured why=reaimed-seam-instant-unknown` at Kerbin's edge before, and read it clean in every crossing on
  `9ae535b76f` (crossings=5 measured=5 jumps=0 clean=5 unmeasured=0). The first lane here must read `verdict=clean`
  at Jool's edge too.
- **The launch turn covers more pieces.** Dropped stages and earlier recordings must turn by the same psi. One that
  cannot is refused by the existing rule, and the loop keeps today's look.
- **Mixed looks.** A loop with some launches refused changes its look between launches. Section 5 has none for the
  fixtures; the 80 percent rule removes most others. The count of refused launches is on the loop's build line.
- **`duna-park` was aimed and flown before.** The path it left still serves older loops and routes; its lanes fly it
  on the older clock (section 8).
- **Eve and Moho.** A few launches arrive 30 to 70 degrees off after an early burn. They are aimed and do not jump,
  but the bend shows.

## 10. Owner questions

1. **A ship that circled the Sun several times before its burn.** Leave out the whole circles in the loop, as we do
   for other parking orbits? Moho 2 would then launch about every 405 days instead of about every 2430.
   ANSWERED 2026-12-23 (card): yes, a loop's long waits are cut to one lap for every kind of wait; round the Sun only the
   last part turn stays. Built 2026-12-24 as step 5, for the style "as flown" (`docs/dev/route-and-loop-rules.md`), simulator first.
2. **Loops that already work with a one-circle stay round the Sun (the Duna parking flight).** Move them to this look,
   which removes the jump at Kerbin? DONE 2026-12-23 for loops switched on after the update, under his ruling of
   2026-12-22 that no trip jumps where it leaves.
3. **A big burn in the last fifth of the trip.** Keep today's look, jumps included? The alternative is a sharp bend of 30
   to 70 degrees at the burn. Recommended: keep today's look.
4. **A mission that starts in orbit round the Sun, like your Dres flight.** Let it loop at any interval, with its
   starting orbit drawn turned to suit Dres each time? The alternative is exactly as flown, once every Dres year
   (about 5 years). Recommended: any interval, and once a Dres year when it starts from a station.
