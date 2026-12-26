# Plan: a route between two orbiting stations is timed by a fallback ladder (todo ROUTES-FINISH-1-0-6 item C3)

Open steps of this page are ordered in `plan-one-launch-planner.md` section 4 (2026-12-23), the one plan
for loops and routes; this page keeps the detail.

READ FIRST (2026-12-23): the owner ruled one method for every route between two stations: the ship circles until the
destination is in place, at most 2% extra fuel. Player's rules: `docs/parsek-logistics-supply-routes-design.md` 8.3 and
8.4; build: `plan-route-catch-up-hop.md`. R-1 ("lookahead, fly at once"), the "+10% or 5 m/s" limit and rungs 3a and 3b
below are superseded; rung 4 is the last resort.

Rev 4 (2026-12-19), after the Fable review of rev 3 (SOUND WITH CHANGES; project file
`routes-1-0-6/destination-lock-plan-rev3-review.md`, every code claim re-checked on main 93587c7aaf):

- New 4.6, the chain: one schedule in a ladder mode that owns both grids (rung 4 is on D's grid),
  a per-launch rung record and a rung on the commitment, launches already passed never
  re-derived, a commitment matched by cycle and nearest lap instead of 1 ms, a persisted rolling
  base so route cursors keep their numbering (no burst, no gap) and the 8192 ceiling never parks
  a route, the cap window whole per run, a direct dock instant for the warp catch-up, and the
  rules for a station Moved mid-wait and mid-run.
- The equal-lap special case is dropped (gap 4: scored normally); R-3's return dock is a strict
  constraint (the single `StationIndex` becomes a list) and is scored on rung 1 too.
- R-1 and R-2 asked on cards, R-2's recommendation changed to "earliest of rungs 1 and 2"; both
  DECIDED by the owner 2026-12-19 23:33Z as recommended (section 2); R-3 and R-4 taken as
  technical decisions (section 3).
- Step 2 split into 2a (rung 4 alone, Q6) and 2b (the ladder for routes, after #3336); T5.0f is
  recorded before step 4; new cells and lanes (section 8, 9).

Status 2026-12-21: step 4 (rung 2 on recorded whole-lap coasts, and the return dock of a round
trip, R-3) is BUILT on branch `claude/project-thread-3n1blr`, lane `LSD-11-route-extra-laps`.
Steps 5, 6 and 7 are open.

Status 2026-12-20: Q1 is RULED (owner card 2026-12-20 14:43Z, "Wait docked at B", section 2),
and the owner put every remaining step of this plan in 1.0.6, steps 6 and 7 included (2026-12-20
14:45Z: "these all look like things we can work during the next few days and integrate in this
version"). Step 4's fixture T5.0f is merged (PR #3359, PHC-0 green, fixture `station-phasing-recorded`). The
order of the remaining steps, beside the other 1.0.6 route, loop and solver work, is
`docs/dev/done/plans/plan-1-0-6-loops-and-routes-sequence.md`.

Status 2026-12-19: rev 4 (rev 3 text below unless the change log names it). Step 0 (characterization
cells) merged in PR #3317; step 0b (the seam verb `SetVesselOrbit`, LSD-5 re-aimed) merged in PR
#3319 and LSD-5 flew green (`2026-12-19_1702_LSD-5-route-start-station-moved`); step 1a (the
destination lock and its hold, with R-4 made) and step 1b merged in PR #3323 (e08c66c21a), lane
LSD-6's hold half green (`2026-12-20_0001_LSD-6-route-destination-lock`); the warp catch-up
(#3336) is merged. Step 2a (rung 4 alone, Q6) is merged (#3349), lane LSD-9 green
(`2026-12-20_0155`). Step 2b part 1 (the pure ladder) is merged (#3351); part 2 (the route wiring)
is merged (#3353), LSD-6 re-pinned for the ladder. Step 3 is merged (#3356, 880c1965f9), its
three lanes green (LSD-10 `2026-12-20_1047`, LSD-7 `2026-12-20_1124`, LSD-8 `2026-12-20_1035`).
The trajectory solver's W1
orbit-arrival PR this plan waited on is merged (#3315). Rev 3 records the owner's rulings of
2026-12-19 (section 2), which replace rev 2's "timed to the destination only" with a per-run
fallback ladder (section 4), and re-plans the build (section 8). Rev 2 (commit 664d2cde22, `git show
664d2cde22:docs/dev/plans/plan-route-destination-lock.md`) holds the full trace of today's code (its
sections 2 and 4.2 to 4.7); rev 3 keeps only what the ladder changes. Index:
`docs/dev/supply-routes-index.md`; this plan is feature F2 of `docs/dev/done/plans/plan-routes-1-0-6.md`.
Inputs: the two Fable analyses of 2026-12-19, `destination-lock-case-analysis.md` and
`destination-lock-flexible-options.md` (project files `routes-1-0-6/`, outside the repo; the waits
quoted below are their arithmetic and simulations, never run through the scheduler or flown).

Tags: `[read]` read from source, not run; `[cell]` pinned by an xUnit cell; `[fable]` a number or
claim of the Fable analyses; `[ruling]` an owner ruling; `[proposal]` this plan's choice. Source
paths are relative to `Source/Parsek/`; line numbers are main 24f8e3a03b unless marked "1a"
(`Missions/MissionPeriodicity.cs` is unchanged on main 93587c7aaf, so its numbers hold there).

## 1. Goal

A supply route between two orbiting stations replays the flight the player flew, "with stations
aligned in the same shape": the ship leaves the live start station and docks at the live
destination station, the same burns and the same fuel. When the stations do not line up soon, the
route gets some flexibility in steps, closest to the flown flight first, and no route ever stops
for good ("we can't create a completely new route just to help the player... stick close to that
design"; "i did not give any hard rule... we need some flexibility"; "use the path solver to
generate similar routes to the original, even if not exactly the same"). A moved station (off its
recorded orbit) still holds the route until it is back.

## 2. Owner rulings (as decided)

| Date | Ruling | Source |
|---|---|---|
| 2026-12-16 | A two-station route is locked to its DESTINATION: timed to it, the approach closes on the live station, it holds while that station is moved. (The same card's "the start station only holds the route" is superseded by the ladder's rung 1, below.) | card "Lock to the destination", todo C3 |
| 2026-12-12 | A moved START station pauses the route (R14); the hold reads both stations (trim plan rule T2). | `plan-route-loop-start-choice.md` 1, 3 |
| 2026-12-16 | Loop "as close to the original flown route structure as possible" (A3); cargo arrives when the route ship is seen to dock (A2). | todo A2, A3 |
| 2026-12-19 | Q3: no route ship is shown while the destination station is moved; the route holds. (As built for one-station routes, `RouteGhostDriverSelector`.) | card |
| 2026-12-19 | Q5: existing two-station routes take the new timing at once, and that is reconfirmed even where their waits grow. | cards (two) |
| 2026-12-19 | Q6: looped missions that are not routes, start in orbit and dock with one station change the same way, in 1.0.6. | card |
| 2026-12-19 | Q8: the warp catch-up for landing routes ships only with the solver's delivery-offset fix; no fallback instant. | card "Wait for the solver fix" |
| 2026-12-19 | Station timing is a per-run FALLBACK LADDER, all four steps: rung 1 as recorded when both stations line up (start exact, destination within its tolerance); rung 2 free extra whole laps on a coast the ship already flew (same burns, same fuel, up to about 30 laps); rung 3 a solver near-copy with at most +10% delta-v or 5 m/s, whichever is larger (after 1.0.6; new one-planet solver work); rung 4 after about 2 Kerbin days with no earlier rung, timed to the destination only. | card "Ladder, all four steps", words 17:12Z to 18:15Z |
| 2026-12-19 | Extra fuel a rung-3 near-copy burns is CHARGED to the route's source. | card "Charge the extra fuel" |
| 2026-12-19 | The earlier Q4 card (accept a ship leaving from where the start was recorded) is superseded by the ladder: that look is rung 4, only as the last rung. "Option A is not acceptable." | words, card |
| 2026-12-19 | R-1: the ~2 Kerbin day cap is a LOOKAHEAD, not a wait: when no rung 1 or rung 2 launch exists within the next ~2 Kd, the run flies at once on rung 4. | card "Lookahead, fly at once", 23:33Z |
| 2026-12-19 | R-2: when rungs 1 and 2 both have launches inside the cap, the EARLIEST of the two is taken, not strict rung order (fewest extra laps on a tie, so rung 1 wins at the same launch). | card "Earliest of the two", 23:33Z |
| 2026-12-22 | R-2 asked again with its cost (extra laps do not add deliveries, they turn waiting at A into circling): PENDING. Built meanwhile as recommended, "docks soonest": when `[due, due + cap]` holds a good launch, the smallest launch + changed laps x coast lap over ALL start-station laps from `due` on, a lap left out counted like a lap added; ties to the earlier launch, then the fewer laps. R-1 and rung 4 stay. | `StationLadder.LaunchRule` (`EarliestLaunch` is the 2026-12-19 ruling) |
| 2026-12-20 | Q1: a route A to B to C waits docked at B: the ship leaves A when B lines up (leg 1 on its ladder), stays docked at B whole B laps until C lines up, then flies the recorded B to C leg (its own ladder). Each leg waits for its own station, so the waits add instead of multiplying. | card "Wait docked at B", 14:43Z |
| 2026-12-20 | Every remaining step of this plan is in 1.0.6, steps 6 (A to B to C) and 7 (rung 3) included. | words, 14:45Z |
| 2026-12-20 | F3: rung 3a may fly a solver-made (Lambert) transfer between two stations round ONE planet; inside moon systems the "no per-leg Lambert" ruling still holds. | card "Yes, at one planet only", 14:57Z |
| 2026-12-23 | Rung 3 is circling, no solver transfer: a route between two stations round one body leaves the real start station and circles whole laps between the two parts of its departure burn until the destination is in place, for at most 2% of the start station's orbital speed in extra fuel. It is asked before the lookahead and rung 4, which stay for legs with no such orbit (plan `plan-route-catch-up-hop.md`). Replaces R-1, the +10% or 5 m/s limit and F3 for these routes, once it is switched on. | card "Yes, extra fuel up to 2%", 11:31Z |

Every owner question of this plan is ruled (above): Q1, F3, R-1 and R-2. R-3 and R-4 are taken here as technical
decisions.

## 3. Open questions

- Q1, RULED 2026-12-20 14:43Z (card "Wait docked at B", the recommendation): "Route A to B to C:
  how should the ship meet station C?" The ship waits docked at B whole laps of B until C lines
  up, each leg on its own ladder, built with instant docks' docked wait
  (`plan-route-instant-docks.md` 5 "The wait slot", O3 / O6, its step 4). The places that used
  it as the default (sections 5.5, 6, 8 step 6) now follow the ruling; nothing built changes.
- F3, RULED 2026-12-20 14:57Z (card "Yes, at one planet only"): rung 3a may solve a new transfer
  between two stations round one planet; moon systems keep the ban. The question was: the ruling "no per-leg Lambert inside moon systems"
  (multimoon design, todo M-MIS-7; restated in `design-mission-phasing-alignment.md` 5.5 "still a
  hold on the station's own period, never a per-leg Lambert" and
  `plan-reaim-fixed-vinf-transfer-search.md` 5, `reaim-loop-solver-weaknesses-2026-12-18.md` W-list
  "an owner ruling"). Does it also forbid a solver-made transfer between two stations round ONE
  planet? Rung 3b (the catch-up hop) uses no Lambert solve and is not affected.
- R-1, DECIDED by the owner 2026-12-19 23:33Z (card "Lookahead, fly at once"). The cap's reading
  ("after about 2 Kerbin days with no earlier rung"): the cap is a LOOKAHEAD, not a wait. When
  rung 1 or 2 has no launch inside `[due, due + cap]`, the run takes rung 4 at once (its first
  destination window at or after `due`). The literal reading (wait out the 2 Kd, then rung 4) is
  not built. Consequence written on the card: a pair whose lined-up launches are more than 2 Kd
  apart (most drifted same-orbit pairs, and different-orbit pairs with no whole-lap coast until
  step 5) flies nearly every run on rung 4 in 1.0.6. Step 2a's lone-station schedule follows the
  same reading: a run flies at the destination's first window at or after it comes due, never
  later.
- R-2, DECIDED by the owner 2026-12-19 23:33Z (card "Earliest of the two"). Rung order when a
  rung-2 launch is sooner than the first rung-1 launch: the EARLIEST launch of rungs 1 and 2
  inside the cap, fewest extra laps on a tie (so rung 1 wins at the same launch). Rung 2 is the
  same burns and fuel and differs only in laps on the map, and earliest-then-fewest is the phasing
  knob's existing rule, one search. Strict rung order (rung 1 anywhere in the cap first) is not
  built: no `StationLadderStrictRungOrder` flag.
  ASKED AGAIN 2026-12-22, answer pending; the code runs "docks soonest" (section 2's last row).
  Measured on a model that reproduces the code's own cells (120 station phases x 40 runs): on
  `station-phasing-recorded` both rules deliver 3.7 times per 10 Kerbin days, the earliest launch
  with 26.9 changed laps on average, docks soonest with 0.5 (at most 2); on orbits 200 km apart
  docks soonest delivers more.
- R-3, DECIDED (technical, per the review). A round trip A to B to A: a rung-2 run's extra laps
  delay the return, so A is off unless the delay is whole A laps; and even on rung 1 the return
  lines up only to A's live period error times the trip (0.4 m/s is about 1 s per lap in low Kerbin
  orbit, so a 20-lap round trip can be off by more than the tolerance). Rule: the return dock is a
  second STRICT constraint (A's period, A's tolerance), scored on rungs 1 and 2 (5.4, gap 3).
  Expect rung 2 to fire rarely on round trips until a docked wait at B exists.
- R-4, DECIDED (technical, per the review). Q1's default makes the first leg's station time a
  three-station route's launch: A to B to C is timed to B, not to C (the last stop, which step 1a
  picks). #3323 switches `RouteBackingMission.ChooseDestinationStopIndex` to "the first station
  stop after the start that is not the start station" before it merges, with one cell. Until
  step 6 a station after the first stop (C) has no reading of its own, so a moved C does not hold
  the route; the start (A) and the first stop (B) do. This follows Q1 (ruled 2026-12-20 as
  recommended), so the timing stays; step 6 adds C's own reading.

## 4. The ladder

### 4.1 Where it applies

A route's backing mission (`StationLoopCancel.IsRouteBackingMissionId`) whose start is an orbital
station (`RouteBackingMission.HasOrbitalOriginStation`: a Stop start or a mid-tree docked origin)
and whose destination is an orbital station (`RouteBackingMission.ResolveDestinationStation`, 1a),
both around the same parent body (the extraction is not `UnsupportedCrossParent`). Everything else
keeps its rules:

- A KSC, pad or surface start to a station: the existing schedule (pad exact, station strict,
  `MissionPeriodicity.TryBuildRelaunchSchedule` with the station lock input), unchanged; the step
  1a focus still names the destination.
- A cross-parent route (a station round another planet): the re-aim path and its arrival hold
  (`Reaim/ArrivalHoldPlanner.cs`), focus not applied (1a, logged), owned by the solver thread (B7).
  A start station there stays a hold only.
- A looped mission that is not a route and starts in orbit with one station (Q6): it has no
  recorded start-station reading, so its ladder is rung 4 alone: timed to the station, leftover 0
  (section 6, step 2a). A looped mission that meets two stations keeps `MultipleStations` (no lock).

### 4.2 The two readings and "lined up"

Both readings exist today and are taken once per unit build from the stations' live on-rails
elements, never sampled per frame `[read]`:

- Start station S: `StationOriginLock.Read` (`Missions/StationOriginLock.cs:56-120`) at the tree's
  Undock branch point within 1 s of the trip's start undock (`MissionTrip.StartFocus`).
- Destination D: `StationPhaseLock.Apply` with the route focus (1a): the Dock branch point by the
  stop's dock UT, in this tree or another (1a `StationMeetingDiagnostic.TryFindFocusedStation`).

Each reading classifies the live orbit against the recorded meeting point (`StationOrbitMatch`;
Moved beyond the 0.4 m/s miss, about 500 m in low Kerbin orbit, or 2 m/s off; a phase shift alone
never counts) and, on Match, gives `BiasSeconds` = how far the live station is ahead or behind its
recorded phase at that point (`Missions/StationOrbitMatch.cs:197`). Either reading not Match holds
the route (existing `RouteStationOrbitGate`, origin first); the ladder runs only when both match.

"Lined up" for a candidate launch, in the schedule's existing convention (anchor pinned at
`UT0 - anchorBias + k * T_anchor`, another constraint scored at `k * T_anchor + (bias_j - anchorBias)`,
`MissionPeriodicity.cs` `BuildStationLockScheduleInput` at `:1794`):

- S is the ANCHOR and is exact: launches are `L_k = UT0 - biasS + k * T_S`, so the live S is at
  its recorded undock phase to float precision.
- D's error is that score wrapped to (-T_D/2, T_D/2], plus `n * T_c` on a rung-2 run (n extra
  laps of the coast, period T_c). D lines up when |error| <= tolD.
- tolD is D's existing schedule tolerance, no new number: 3 degrees of D's lap, less when the
  recorded approach is short (`StationPhaseToleranceDegrees`, `:764`; `ScheduleToleranceSecondsFor`,
  `:1494`; about 16 s, 37 km of orbit, at 100 km over Kerbin `[fable]`). What is left of the error
  is closed by the existing approach skew (5% clock stretch, `MaxApproachSkewRate`, `:771`) and,
  on a `LiveApproach` plan, the live approach.
- Since 2026-12-24 the tolerance has two sides. A station ahead of its recorded place makes the ship
  wait at the port; one behind it makes the ship reach the port that much after the run says it
  docks. So D may be behind only by the time of the recorded final approach, the last 200 m
  (`MissionPeriodicity.LateLimitSecondsFor`, at least 1 s), and a docking recording that starts on
  that approach takes no error at all (`PhaseConstraint.StationHasNoLead`). An announced launch
  keeps the whole tolerance (todo ROUTE-ENDS-BEFORE-ITS-DOCK).

### 4.3 The rungs, per run

A run comes DUE at `due = max(previous launch + minSpacing, floor)`: minSpacing is the route
interval floored at the run's span (today's throttle), floor is the activation, resume or
first-play floor the builder already passes (`referenceUT`). The cap is measured from `due`:
`cap = 2 Kerbin days = 43200 s` (2 x 6 h, a constant `StationLadderWaitCapSeconds`, independent of
the 24 h calendar setting) `[proposal]`. Per run (R-1 as ruled 2026-12-19, R-2 as built
2026-12-22, section 2): a good launch is an S-grid launch at or after `due` at which some n puts
every strict station inside its tolerance. With a good launch in `[due, due + cap]` (both ends
inclusive) the run takes, over all of them, inside the cap or after it, the smallest
`launch + |n| * T_c`, ties to the earlier launch, then the fewest |n| (n = 0 is rung 1, n != 0
rung 2); with none in the cap, rung 4 at once. The window is always the whole cap, in S laps from
`ceil((due - ut0S) / T_S)`, never clipped by the queried UT or a horizon (4.6, item 6).

1. Rung 1, as recorded: n = 0, S exact, D within tolD (and A at the return, 5.4).
2. Rung 2, free laps: S exact, D within tolD after shifting the coast by n whole laps. Eligible
   coast: a coast of the carrier's own line between the S undock and the D meeting, recorded on
   rails with at least one whole lap (the phasing knob's run, `ReaimLoiterCompressor.DetectRuns`,
   `wholeRevs >= 1`); n in `[1 - R, +30]` (R recorded whole laps; at least one lap kept, as the
   knob does), ties by fewest |n|. Step 5 extends it to a coast under one lap (the usual direct
   transfer, section 8). The run is longer by `n * T_c`; burns and fuel are unchanged.
3. Rung 3, near-copy (step 7; in 1.0.6 since the owner's word of 2026-12-20, was after 1.0.6): a solver-made run inside +10% delta-v or 5 m/s,
   whichever is larger, extra fuel charged to the route's source.
4. Rung 4, timed to the destination only: the first launch at or after `due` with D EXACT
   (anchored on D, `L = UT0 - biasD + k * T_D`, leftover 0). The ship is drawn leaving from where S
   was in the recording, which is not where the live S is; the dock, the cargo and the fuel are
   right. Always has a launch within one D lap of `due`, so a ladder route never reads "no launch
   scheduled".

Rung 4 for a destination round a moon of the start's parent (a Kerbin-orbit S to a Mun station):
"the destination" is the moon plus D, the moon's own wait is its floor (6.4 Kd Mun, 50 Kd Minmus
`[fable]`), and only S is dropped. No lane covers it in 1.0.6 (no fixture).

### 4.4 Determinism, loads, commitment

- Each run's choice is a pure function of (the readings' periods and biases, UT0, the coast,
  `due`, cap); `due` comes from the launch before, so the chain is the same whether it is resolved
  in one tick or many, and across warp.
- What a rebuild may change is fixed in 4.6: a launch whose UT has passed never changes; an
  announced future launch keeps its cycle, rung and n and moves only by its grid's bias change
  while still admissible; a load restores both from the route (4.6, item 4). Rev 3's "rebuilt
  identically after a load" held only with no commitment in force; rev 4 makes it hold always.
- The build signature gains the origin bias beside the destination one (`SO:` token,
  `MissionLoopUnitBuilder.cs:2244`, carries the class today; the bias to 0.1 s as `SL:` does), so a
  start station that drifts rebuilds the unit, and an `LB:` token (4.6, item 5).

### 4.5 What the player sees (existing surfaces only)

- Every rung: the Logistics window's Next cell counts down to the chosen launch; its hover reads
  the existing "Next launch window on <date>." (`UI/LogisticsRoutePresentation.cs:433-453`), and
  the detail block's "Next launch window on <date>; arrives <transit> later." (`:575-596`).
- Rung 1: the ship leaves the live S and docks at the live D.
- Rung 2: the same, and on the map the ship goes round its coast extra times; the run and its
  "arrives ... later" are longer by those laps (step 4 checks the transit reads the per-launch run).
- Rung 4: the ship appears where S was in the recording. No new text `[proposal]`: a standing
  condition gets no screen message, and the hover stays as it is unless the owner asks for a few
  words after seeing it in play ("stations out of step: leaves from the recorded position", inside
  `TooltipEchoBudgetTests`).
- Held (a moved station): the existing Status cell text, the existing paused / resumed screen
  messages naming the station, no ship shown (Q3).

### 4.6 The chain: one schedule, two grids, a rolling base

All in `Missions/MissionPeriodicity.cs` unless named; every other schedule builds byte-identically
(the ladder is a mode, off unless the input carries both station roles).

1. **One schedule owns the mixed chain** (review 1). `MissionRelaunchSchedule` keeps its query
   surface, which is already a UT list (`TryGetLaunchUT`, `NextLaunchAfter`,
   `TryResolveActiveLaunch`, `TryGetLaunchTiming`, `TryGetStationLeftoverSeconds`; every consumer
   in Ghost/, Logistics/ and Missions/ keeps compiling). In ladder mode it gains a
   `StationLadderInput` (S grid `ut0S = UT0 - biasS`, `T_S`; D grid `ut0D = UT0 - biasD`, `T_D`;
   the strict station list, gap 3; cap; knob or none) and resolution leaves the k grid: `lastK`,
   the throttle snap (`ExtendOnce` :3323-3324) and `ut0 + k * anchorPeriod` (:3336) are not used.
   Instead `due = max(prev.LaunchUT + max(minSpacing, prev effective span incl. n * T_c), floor)` in
   UT, the rung-1/2 scan over the whole cap window on S's grid, else rung 4's
   `kD = GridCeil(due, ut0D, T_D)`. One `GridCeil` helper serves both grids and both rungs (today
   two ceilings use 1e-6 and 1e-9, :3238 and :3324). The rolling-horizon pending state
   (`tailPending`, `IsPendingNoLaunch`) is never entered in ladder mode: rung 4 always has a launch
   within one D lap.
2. **A rung has a home** (review 2). Derived, never stored in the save: a `LadderLaunch` list
   index-aligned with `launches`: `{ LaunchUT, Rung (1, 2, 4), Laps n, Grid (S or D), GridK,
   LeftoverD, LeftoverReturn }`, filled whether or not a knob exists (`timings` stays knob-only, as
   today). `TryGetLadderLaunch(cycle, out LadderLaunch)` is the one reader (span clock, the
   `Route station ladder:` line, the Next cell, the catch-up instant). `StationCommittedLaunch`
   gains `Cycle` (long, absolute) and `Rung` (byte); `ShiftRevs` is n.
3. **Passed launches never move; announced ones move only with their grid** (review 3). The launch
   at the chain's base (item 4) is the newest launch whose UT has passed, and it is installed
   exactly as recorded on the route (UT, rung, n), never re-derived; so a run in flight keeps its
   launch, rung and laps through any rebuild while both stations Match. A committed FUTURE launch is
   matched by its cycle, then mapped to the nearest point of ITS rung's grid under the new reading
   (`kNew = round((LaunchUT - ut0Grid') / T)`), and kept at that grid UT when (a) it moved by at
   most the grid's bias change + 1 ms, (b) it is at or after the new `due`, and (c) it is still
   admissible for its rung: rung 1 and 2, every strict station inside its tolerance at (kNew, n);
   rung 4, always. A kept rung-4 commitment survives a rung-1 launch appearing earlier (an announced
   run is not swapped for a better one). The first launch not kept releases it and every later
   commitment (today's rule, `TryKeepCommittedLaunch` :3413). The 1 ms grid check (:3447,
   `CommittedLaunchGridSeconds`) stays for non-ladder schedules only.
4. **Cycle numbers stay stable: a persisted base** (review 4). The route's cursors are cycle indexes
   into this chain, and the warp catch-up (#3336) flies every owed cycle, so the count of launches
   before now must not change when the chain is re-derived. Rule: launch indexes are absolute
   cycles, and the chain starts at a BASE: `Route.LadderBase` (sparse, additive keys `ladderBaseUT`,
   `ladderBaseCycle`, `ladderBaseRung`, `ladderBaseLaps`; no format bump per the save policy) plus
   `Route.LadderNext` (the next announced launch, same four keys, seeds the commitment list after a
   load). Every tick that resolves a ladder unit writes them from the unit (newest launch at or
   before the tick, next after it); `RouteBackingMission.BuildMission` copies them into runtime
   `Mission.RouteLadder*` fields like the `RouteDestination*` ones; the schedule adds `baseCycle` to
   every index it returns and subtracts it in every index accessor, and a UT before the base reads
   cycle `baseCycle - 1`, between cycles. Hence a bias change, a dropped commitment or a load
   re-derives only launches after the base, which are all in the future and none of them owed: no
   burst, no gap. Lifecycle: the keys travel with the cursors
   (`RouteLoadReconcile.RestoreLoopPositionFromSave` restores them together);
   `RestartLoopObservation` (Activate, Send once, rescan) and every reset that does not restore the
   save's cursors clear them; a base later than the build UT is dropped with one Warn. First ladder
   build with no base (the 1.0.5 to 1.0.6 move, ruling Q5, or after a clear): if the old flat
   cadence's launch for cycle `cursor + 1` has passed (a run in flight), it becomes the base (rung
   1, n = 0: a flat run is the recorded clock), else the base is virtual (`baseCycle = cursor`, no
   launch) and the first ladder launch is at or after the build UT. Either way at most one run is
   owed after the load. The no-unit seed (`MarkCursorSeedPending("no-loop-unit")`, #3336) keeps its
   meaning; the seed never lowers a cursor, so with the base no ladder re-derivation needs it.
   As built 2026-12-22 (review of step 5): "all in the future" needs the build's clock, which is not
   the loop anchor the chain's floor is made of. `Mission.RouteLadderBuildUT` carries it (the tick's
   UT, so after an F9, a revert or a rewind it is the earlier one). A launch the last build
   announced and that has flown by then is installed as it was; from the first announced launch still
   to come that is let go, every launch is searched from the clock on
   (`MissionRelaunchSchedule.LadderEarliest`), the wait still measured from the due time, so a launch
   let go under an unchanged reading comes back as it was. When the whole announced list has flown (one tick jumped
   past it), the runs after it are owed at their own times and the clock does not hold them back. A
   base with no announced launch, or one derived from cursors of another clock, is searched from the clock on
   too. A route that waits for its first run stores its announced launch without a base, and a save
   with several runs owed keeps the announced cycle (the ones between are derived from the base).
   Two more sparse keys, `ladderBaseCoastLap` and `ladderNextCoastLap` (seconds, only with changed
   laps), name the coast those laps are counted in, so a run under way keeps it across a load.
   A cadence change (`RouteCadence.ApplyMultiplier`) is no reset on a ladder: the cursors count the
   chain's launches, which the interval only spaces, so cursors and base stay and only the announced
   launch is forgotten (kept while the route waits for its first run). Clearing them kept the old
   loop anchor, so the new chain started in the past: a ship in mid-flight and one delivery at once.
5. **No ceiling stops a route** (review 5). `MaxScheduleSteps` (:824, 8192) counts launches since
   the chain's base, not since activation. The signature token `LB:<floor(ladderBaseCycle / 4096)>`
   rebuilds the unit every 4096 launches, re-based at the route's newest passed launch, so a chain
   never holds more than about 4096 launches plus the cap's lookahead, and a rebuild resolves from
   near now: its cost no longer grows with the route's age (rev 3: about 10^7 probes at a late-game
   rebuild).
6. **Determinism under warp** (review 6). The cap window is the whole `[due, due + cap]` for every
   run, never clipped by the queried UT or `horizonUT`: `TryGetLaunchUT(N)` after one far query
   equals N stepped `NextLaunchAfter` calls, launch UT, rung and n alike `[cell]`. Stated, not
   fixed: the readings and the unit are the tick's (2b 4.3), so owed runs inside one long tick are
   timed by the tick's bias; harmless because a station cannot be moved under rails warp. The
   catch-up's dock instant gets a direct form for ladder units instead of 2b's 60-step bisection
   (`RouteLoopClock.TryGetDockInstant`, 4.1 of `plan-route-warp-catch-up.md`): launch UT + recorded
   dock offset + n * T_c when the dock follows the coast, + the leftover the approach skew adds,
   read from `LadderLaunch`; a property cell holds it equal to the bisection to 1 ms on every rung,
   and a ladder unit where it differs falls back to bisection with one Warn. Ladder routes run
   about hourly, so at 100000x the bisection would be about 30 per frame inside 2b's 4 ms budget.
7. **Stations Moved mid-ladder** (review 7). While either reading is not Match the unit carries no
   ladder (today's shape) and the route holds; hold slots are still chain slots (2b: a hold is not
   a stop): one slot per `minSpacing` from the base, each a held run (owed, checked, held, cursor
   advanced, no cargo, no ship per Q3), so `due` keeps advancing and no cap goes stale. Cases:
   (a) Moved while a run waits for a rung-1 launch 1.9 Kd ahead: the Next cell's date is withdrawn
   (the hold Status shows); on return the rebuild re-bases at the newest passed slot and the next
   run's cap is measured from that `due`. (b) D Moved while a run is on its rung-2 extra laps: the
   ship is hidden (Q3); if D is back before the run's dock, the run keeps its (UT, rung, n) and
   docks (a bias change beyond tolD shows in the dock leftover, logged); if not, that dock is a
   held run, not resumed later. (c) S Moved, D Match, run on rung 4: the route holds (R14 reads
   both stations) although that run does not use S's position; same as (b) otherwise.

## 5. The cases

### 5.1 Two stations on one orbit (the LSD-5 / RDK hosts: 80 m apart)

In step, every S lap is a rung-1 window. Real laps are never exactly equal, so the pair drifts
(10 m of orbit size difference is about 1 km a Kerbin day, 250 m about 26 km `[fable]`) and, once
out of tolerance, takes about 1 to 10 Kerbin years to come back `[fable]`. A direct hop has no
coast to wait on, so rung 2 does nothing; rung 4 takes every run until the stations are put back
in step (the player's phasing burn) or rung 3b exists. With exactly equal laps the relative phase
never changes: always lined up or never; today's equal-lap shortcut treats that as "always"
(gap 4, section 6), and rev 4 removes the shortcut for a station pair so equal laps are scored
like any others. This is the case rung 3b (the catch-up hop) is for: 100 km apart costs about
5 m/s and 7 laps (4 h), the far side about 10 m/s and 75 laps (about 7 Kd) `[fable]`.

### 5.2 Two stations on different orbits round one body

Rung 1 alone waits 3 to 5 Kd on average, worst about 8 to 11 Kd; rung 2 with up to 30 laps
brings the mean under half a Kd `[fable, simulated]`, when the recorded flight has a whole-lap
coast (step 4) or, after step 5, on the transfer coast itself. Beyond the cap, rung 4.

### 5.3 A Kerbin-orbit station to a Mun or Minmus station

Same-parent, not re-aimed (`MissionPeriodicity`: "a same-parent destination stays Supported").
Rung 1 needs S, the moon and D: about 52 Kd (Mun), 240 Kd (Minmus) on average `[fable]`; the
knob's rendezvous-body loiter (`MissionLoopUnitBuilder.cs`, "phasing knob rendezvous-body loiter")
is rung 2 there and brings it to about one moon orbit. Rung 4 keeps the moon. No fixture; not
flown in 1.0.6.

### 5.4 Round trip A to B to A

Timed to B (R-4: the first station stop that is not the start); A is the start and exact. Fable's
"the return lines up for free" holds on rung 1 only to A's live period error times the trip, and not
at all on rung 2 (R-3). Rule (R-3, decided): the return dock is a second STRICT constraint, A's
period with A's tolerance, scored in the schedule's convention at the return dock's offset plus `n *
T_c` (A's live period, so its drift over the trip counts), so a rung-1 or rung-2 launch is taken
only when A is also inside its tolerance at the return; strict means it joins the strict list (gap
3), never the bounded-best group. On rung 4 the return dock is drawn where A was. The return dock is
timing only (no live approach on the start station; larger later work, rev 2 Q2). Instant docks: a
cut of the docked stay at B must also keep A in place ("plus whole orbits a later leg needs",
`plan-route-instant-docks.md` table row "at a station in orbit"); the instant docks build owes that
rule for a round trip.

### 5.5 A to B to C (Q1, ruled 2026-12-20: wait docked at B)

Per leg: leg 1 (A to B) runs the ladder with A exact and B in tolerance, so the launch is timed to
B (R-4: `ChooseDestinationStopIndex` becomes "the first station stop after the start that is not
the start station"); the ship waits docked at B whole laps of B until C lines up for the recorded
B to C leg, which runs its own ladder (rung 4 on that leg: leaves B on time, C drawn as recorded is
NOT taken; it waits for C's next window, at most one C lap). The docked wait is instant docks'
wait slot (its step 4, `plan-routes-1-0-6.md` T3.4), so this step follows it. Until it exists a
three-station route runs leg 1's ladder and draws the later docks as recorded. Every station of
the route that is moved holds it (Fable's recommendation; part of Q1). The waits add instead of
multiplying: about a week or two per run on rung 1, about 1 Kd docked at B with free laps
`[fable]`; strict "all three at launch" would be about one run per Kerbin year.

### 5.6 Cross-parent

Not C3 (4.1). Fable case 4: making the start station exact costs at most one of its laps against a
window days wide, so the solver thread can add it as one more small wait after its departure turn
(B7). Until then the start station only holds such a route.

## 6. Code gaps and the change for each

1. The start station emits no timing constraint: `StationOriginLock.Read` sets `NoConstraint` on
   Match (`Missions/StationOriginLock.cs:117-118`) `[read]`. Change: in a ladder route, on Match it
   emits a `VesselOrbital` constraint for S: live period, `StationLocked`, `LivePhaseBiasSeconds` =
   the reading's `BiasSeconds`, `PhaseOffsetSeconds` = undock UT - UT0, marked as the origin
   (`StationRole.Origin`). It is added after the focused extraction (1a: only D's anchors are
   rendezvous anchors, so S cannot be merged or rejected there). Non-route missions: unchanged.
2. The anchor is the tightest-tolerance constraint (`SelectAnchorConstraintIndex`, `:1456`,
   called at `:1585`), which may be D. Change: an origin-role constraint is forced as the anchor.
3. One strict station: `BuildStationLockScheduleInput` (`:1794-1845`; 1a ~1831) takes the FIRST
   `StationLocked` constraint as the scored station, and `StationLockScheduleInput.StationIndex`
   (`:3060-3069`) holds one index: one strict slot, every other constraint bounded-best. Change:
   the anchor's bias comes from the origin (exact), and the input carries a STRICT LIST
   (`StrictStations`: group, index, period, relative bias, tolerance per entry; leftover per entry
   per launch), holding D and, for 5.4, the return dock (R-3). Every existing schedule carries a
   one-entry list and builds byte-identically `[cell]`.
4. The equal-lap shortcut: `TryBuildRelaunchSchedule` returns false when no other constraint has a
   distinct period (`!anyDistinct`, `:1642`, set at `:1724`; 1a ~1679; `Solve`'s tidal-lock
   collapse near `:944` is the same assumption), right for a moon's spin and orbit, wrong for two
   stations with one period and a different place `[read, not reproduced]`. Change (rev 4, review
   8): no special case. A ladder pair skips the `!anyDistinct` return and the ordinary scan scores
   D at every k with its real period; "equal" is only `1e-6` relative (`PeriodEqualityRelTolerance`,
   `:829`), and a pair drifting up to that per lap must keep drifting in the score (a rule that
   froze it would change no signature token, so nothing would rebuild it). Truly equal periods then
   give a constant error with no extra rule. Never the fixed cadence.
5. A lone locked station builds no schedule (`rawCount < 2`, `:1557-1558`; the empty-others
   refusal at `:1642-1645`) `[cell]` (`OneOrbitStartConstraint_BuildsNoRelaunchSchedule`). Change:
   rev 2's dedicated lone-station shape (D the only pinned anchor, `IsStationLocked`, leftover 0)
   is rung 4's schedule and the Q6 path; built before the two-constraint guards so every other unit
   builds byte-identically.
6. The cap: the look-ahead is 4096 anchor laps (`ScheduleLookaheadMultiples`, `:810`) with a
   "no launch scheduled yet" state (`IsPendingNoLaunch`, `:3156`). Change: a ladder route searches
   rungs 1 and 2 over the whole `[due, due + cap]` and then takes rung 4 (4.6 items 1 and 6), so it
   never reaches the pending state. Cost per run: about 22 S laps x 61 shifts in low Kerbin orbit;
   per rebuild bounded by the base (4.6 item 5).
7. No UI reads the no-launch state: `IsPendingNoLaunch` is read only in Missions
   (`MissionLoopUnitBuilder.cs:560`, `StationMeetingDiagnostic.cs:467`) `[read]`. A ladder route
   cannot reach it (6), but a pad + station route can. Change: a characterization cell of what the
   Next cell and hover show then (likely "No run scheduled. Activate runs this route...", wrong for
   an active route); the fix maps it to the existing re-check branch ("Tries ... again on <date>",
   the date the scan resumes), extra wording inside the existing hover only.
8. The phasing knob for a route with no pad: engaged by `BuildPhasingKnobInput`
   (`MissionLoopUnitBuilder.cs:2772`, rules 2 and 5) and rules 3 / 4 in `TryBuildRelaunchSchedule`
   (`:1590-1630`): rule 3 needs the anchor's event before the coast, which the S undock is.
   `MaxExtraLoiterRevs = 10` (`:817`). Change: a route-only limit of 30 and one search, the
   ladder's rule (R-2, section 2); no strict rung order is
   built. Read, not run: whether the knob engages with S as the anchor is step 4's first cell.
9. The approach plan takes the first FOREIGN dock on the station
   (`Missions/StationApproachPlanBuilder.cs:52-61`), blind to an in-tree destination dock. Change
   (rev 2, kept): `StationLockResult` carries the chosen dock's branch point id and the plan uses
   it.
10. Everything keyed on `ut0 + k * anchorPeriod` assumes one grid (`lastK`, the throttle snap, the
    append, `ComputeStationLeftoverSeconds` `:3598-3611`, the commitment grid check `:3447`), and
    rung 4 is on D's grid. Change: the ladder mode, 4.6 items 1 to 3.
11. `MaxScheduleSteps = 8192` (`:824`) parks a schedule for good (`ExtendOnce` `:3297-3308`,
    `NextLaunchAfter` NaN), and the chain re-resolves from launch 0 at every rebuild. A route that
    runs every span reaches it in 1 to 5 Kerbin years. Change: 4.6 item 5.
12. Route cursors index the chain (`MissionLoopUnitBuilder.cs:500-506` re-derives it from
    `LoopAnchorUT` at every build), so a change in the count of launches before now owes a burst
    or leaves a gap under the warp catch-up. Change: 4.6 item 4.

## 7. Step 1a (PR #3323): what stays, changes, is dropped

Stays: the three runtime `Mission.RouteDestination*` fields (since 2026-12-24 `Mission.KnownTrip` and
the trip the build reads, `plan-one-launch-planner.md` section 5); `ResolveDestinationStation` (dock UT
from the stop); the extraction focus (only D's anchors count, others and unresolved anchors skipped
and counted, cross-parent left unfocused); `StationPhaseLock` focus with the dock found by UT among
all the tree's docks and the phase offset at the dock; `RouteStationOrbitGate.FindHeldStop`; the
`Route destination lock:` Info line; the `RD:` signature token (now in `KT:`); its CHANGELOG line (pauses while
the destination is moved), rewritten when the timing lands; the cells beside step 0's; LSD-6's
hold half. All of it is rung 4's lock and the hold every rung needs.

Changes: `ChooseDestinationStopIndex`'s comment (Q2 is answered by the ladder: A to B to A is
timed to B with A exact; the index does not move) and, with the Q1 default, its rule for three
stations (R-4, decided: the first-leg station, following Q1, ruled 2026-12-20). Made in
#3323 before it merges, with a cell (A to B to C timed to B; A and B hold, C has no reading until step 6); a
different Q1 answer flips that one function. The design doc's 7.2 paragraph ("the start station
only holds the route") changes with step 2b.

Dropped: nothing. Rev 2's step 2 ("a lone locked station builds a schedule" as THE timing of every
two-station route) shrinks to rung 4 and Q6; rev 2's Q2 and Q4 are answered or superseded.

## 8. Build steps

Each step is its own PR with its CHANGELOG (one C3 entry under `## 1.0.6`, rewritten, not added
to), the todo C3 line, `docs/parsek-logistics-supply-routes-design.md` 7.2,
`docs/dev/design-mission-phasing-alignment.md` 5.5 / 5.7 / 5.9 and this plan, flown before the
next. A new lane is dry-checked before its first flight: every required and forbidden pattern
matched by an xUnit or hlib cell against a line rendered from the C# format string, the harness
suites green, `python harness/tools/lane_catalog.py` regenerated, `docs/dev/autotest-status.md`
row; after the first green flight, `flight_efficiency.py`.

For 1.0.6 (rungs 1, 2, 4):

- Step 1a: PR #3323. R-4 made (2026-12-19: `ChooseDestinationStopIndex` names the first station
  stop that is not the start station; cell `RouteFocus_ThreeStations_TimedToTheFirstLegStation_StationsStillHold`:
  A to B to C timed to B, B and A hold, a later station has no reading until step 6). LSD-6's
  first flight (`2026-12-19_2244`, PARSEK-FAIL(expectations)) showed the lock and the hold working
  and the route never running after the restore: the lock is what times the loop (Locked: the
  station's period; NotMatched: no constraint, the plain clock), so the clock changes with the
  station, and the held crossing's cursor, snapped on the plain clock, was carried verbatim onto
  the locked one (cursor 22 there, about cycle 3 on the locked clock). Fixed on the PR: the route
  stamps the clock its cursors count on every lattice unit, not only a reserved one, and
  `RouteOrchestrator.ReconcileCursorClock` converts them at any clock change (both directions;
  a scheduled unit keeps today's rule), so held windows stay unowed, no window is owed twice and
  the route resumes at the next due window of its own timing. A route saved before the stamp
  (1.0.5) counted a clock that is not known, often not the one it loads on (Q5: a two-station
  route now runs the destination's period at once), so its first tick clamps its cursors into
  the load clock's current cycle (`RouteOrchestrator.ClampUnstampedCursorsToLoadClock`, review
  of the PR): it owes at most the current window, never stalls, and then runs each window once.
  Open beside it: ROUTE-SCHEDULED-CURSOR-AFTER-STATION-MOVE (a pad-to-station route). Owed: its clean review; LSD-6's hold half re-flown (PR #3319 is merged, so the lane can fly; its patterns were
  dry-checked against the C# formats, status row on the branch). Then merge.
- Step 1b: the ` lock=` field of `FormatReading` (`Missions/StationLoopCancel.cs`) alone, with the
  six xUnit captures and the committed LSD patterns it touches. BUILT 2026-12-19 in its own commit
  on PR #3323: ` lock=<State>` is the last token of every reading line; LSD-6 pins `lock=Locked` /
  `lock=NotMatched` on Station B's lines; no other committed pattern changes.
- Before step 2a starts (one hour, no PC turn): read whether `bdock-redock-transfer-recorded` can
  give a looped player mission whose excluded keys leave one station leg (the Q6 host); if not, a
  fixture task joins T5.0f. ANSWERED 2026-12-20: YES for the timing. The tree's mission with every
  interval excluded but the tug leg `7377d37224ef4c5c8e2ccf53568d9649` (640.41 to 958.55: undock
  from Station B, dock with B again) locks Station B as its only constraint (Match, bias -0.18 s,
  the relative source); xUnit `RouteDestinationLockTests.Q6Host_...` reads it headless and
  `LaneLsd9Keys_...` checks the two seam selects that build it. Not for the approach: the dock at
  958.55 has two parents (B was in the tree since the first visit), so `StationApproachPlanBuilder`
  finds no foreign Dock branch point and the unit has no station approach plan (gap 9, step 3).
  The host proves the schedule and the timing, not the ghost closed on the live station. No
  fixture task is added.
- Step 2a (rung 4 alone and Q6; routes untouched): gap 5, the lone-destination schedule (D the
  only pinned anchor, `IsStationLocked`, leftover 0), built before the two-constraint guards, and
  its wiring for a non-route looped mission that starts in orbit with one station (Q6). No route
  cursor is involved, so 2a does not wait on #3336. xUnit: the lone station builds a schedule
  (flips `OneOrbitStartConstraint_BuildsNoRelaunchSchedule`); leftover 0 at every launch; never
  pending; every other unit byte-identical. Lane: the Q6 lane.
  BUILT 2026-12-20 on branch `claude/route-ladder-2a`: `MissionPeriodicity.TryBuildLoneStationSchedule`
  (grid `ut0 - biasD + k * T_D`, the station the anchor, leftover 0, the commitment kept),
  reached from `TryBuildRelaunchSchedule` by a `loneStation` flag before the two-constraint guard;
  `MissionLoopUnitBuilder.ShouldBuildLoneStationSchedule` sets it for a lone locked station on any
  mission but a route's backing mission (routes keep the station-period lattice their cursors
  count until 2b, one Verbose line says so); one Info line per mission and station
  (`MissionLoopUnit: ... lone station schedule: station=<pid> period=... bias=... spacing=...
  firstLaunch=... leftover=<measured>s source=<dock|relative>`). Per R-1 a run flies at the
  station's first window at or after it comes due. The flipped cell is
  `OneOrbitStartConstraint_LockedBuildsTheLoneStationSchedule_UnlockedNone`; the rest in
  `LoneStationScheduleTests` (grid and leftover, R-1 due rule, never pending with a far query
  equal to the stepped walk, the commitment, the truth tables, ten other shapes byte-identical
  with the flag on and off). On the Q6 host the timing equals the lattice's (first launch
  4554.84, one launch per station lap); what changes is the schedule (`scheduled=yes`,
  `zeroDrift=yes`). Lane LSD-9 (`LSD-9-lone-station-loop`) authored, never flown.
- Step 2b (the ladder for routes, rungs 1 and 4): gaps 1 to 4, 6, 10 to 12 and 4.6 (origin
  constraint, forced anchor, strict list, no equal-lap special case, the cap, the ladder mode with
  the `LadderLaunch` list, the commitment rule, the route base and `LB:` token, the direct dock
  instant). Starts after #3336 merges: the unit kind of every two-station route changes here, so
  the catch-up interplay starts at 2b, not at rung 2 (rev 3 said rung 2); this plan owns review
  findings 4 and 6b and adds a row to `plan-route-warp-catch-up.md` Appendix B (the ladder base,
  its clear sites). One `Route station ladder: mission=... cycle=<c> due=<ut> rung=<1|2|4>
  extraLaps=<n> destErr=<s> tol=<s> wait=<s> cap=<s>` line per resolved launch (Info, rate-limited
  per mission and rung) and one `Route ladder base:` Verbose line per base write that changes it.
  xUnit, pure: rung 1 in step; rung 4 out of step (one orbit, 30 degrees apart, Match); the cap
  boundary (a rung-1 window at exactly `due + cap` taken, at `due + cap + 1 s` rung 4); `due`
  exactly on an S grid point and on a D grid point; equal periods in and out of tolerance, and a
  pair drifting 1e-7 per lap that leaves tolerance after the drift; S forced as anchor when D is
  tighter; a mixed chain (rung 1, rung 4, rung 1) whose rung-4 launch sits on D's grid and whose
  next `due` crosses back to S's grid; one far query equals N stepped queries (UT, rung, n); a
  rebuild with S's bias moved 0.2 s mid-run, on each rung, leaves the running launch's UT, rung and
  n unchanged; the same mid-wait moves the next launch by at most the bias change; a rung-4
  commitment survives an earlier rung-1 launch; a round trip on rung 1 whose return misses A is
  not taken, and one on rung 4 is taken; a three-station route timed to B with C drawn as
  recorded; 8193 launches since activation still resolve (no park), and a rebuild at launch 8000
  costs what one at launch 1 does (timing cell, bounded probe count); a pad + station mission,
  every `StationPhaseBiasTests` and zero-drift cell, and a non-route two-station mission
  byte-identical. xUnit, route side: a 1.0.5 save with
  cursor N loads and owes at most one run (flat run in flight, and none in flight); a bias change
  mid-game owes no backlog; save at cycle N of a mixed chain, cold load, launch N + 1 has the
  same UT, rung and n, and the same through an in-session F9 with a commitment in force; Activate
  and a rewind that does not restore cursors clear the base; the direct dock instant equals the
  bisection to 1 ms on each rung. Mutation checks: the forced anchor removed reds the anchor cell;
  the equal-lap skip removed reds the drift cell; the cap removed reds the boundary cell; the base
  ignored reds the 1.0.5 load and bias-change cells. The 1.0.6 plan's T5.10 (B10) lists a ladder
  route on rung 4 beside rung 1.
  Step 2b is built in two parts. Part 1 (the pure ladder, routes untouched) BUILT 2026-12-20 on
  branch `claude/route-ladder-2b`: `StationLadder.cs` (`StationRole` on `PhaseConstraint`, the
  origin constraint from a matched origin reading `TryBuildOriginConstraint`, gap 1;
  `TryApplyLadderRoles` marks the destination and appends the origin; the forced S anchor in
  `SelectAnchorConstraintIndex`, gap 2; the strict list, destination first and a `Return` role
  for a round trip, gap 3; no equal-lap special case, gap 4; the 2 Kd lookahead cap
  `WaitCapSeconds`, gap 6 and R-1; the earliest rung-1 S-grid launch in `[due, due + cap]`, else
  rung 4 at D's first grid point at or after `due`, on either grid never before the first step
  strictly after the previous launch, so a zero spacing still steps forward) and `MissionRelaunchSchedule.Ladder.cs` (the
  ladder mode: the `LadderLaunch` list with absolute cycles, `TryGetLadderLaunch` /
  `...AtOrBefore` / `...After`, the base installed verbatim or as a virtual base, 4.6 item 4's
  schedule side; the commitment kept per cycle on its rung's grid and released with every later
  pin when it no longer fits, item 3; the valve `MaxLaunchesFromBase` 65536 counted from the base
  and `BaseToken` for `LB:`, item 5; per-launch `Rung` / `Laps` / errors, item 6's data). Reached
  from `TryBuildRelaunchSchedule` only when every constraint carries a role, which no production
  caller sets yet, so every unit is byte-identical. One `Route station ladder: mission=... cycle=
  ... due=... rung=... extraLaps=... destErr=... tol=... wait=... cap=... launchUT=... from=...`
  Info line per resolved launch (rate-limited per mission and rung) and one Verbose
  `station ladder schedule:` line per build. xUnit `StationLadderScheduleTests` (35 cases: every
  pure cell of the list above but the three-station route, which is route side). Mutation
  checks run: cap x10 reds the cap boundary and mixed chain cells; the forced anchor removed reds
  the anchor and roles cells; the base ignored reds seven base / rebuild / long-route cells; the
  ladder skipped for equal periods reds sixteen, the drift cell among them; the release flag
  removed reds the released-with-the-rest cell; the due-time check disabled reds the at-or-after
  due cell; the old ladder without the strict-increase step reds the four zero-spacing cases.
  Part 2 (the route wiring) BUILT 2026-12-20 on branch `claude/route-ladder-2b-wire`: the
  route's sparse keys `ladderBaseCycle` / `UT` / `Rung` / `Laps` and `ladderNextCycle` / `UT` /
  `Rung` / `Laps` (`Route.cs`, `RouteCodec`: a half-written point, a next launch
  not after the base and a virtual next are dropped), copied by the load reconcile, taken from
  the scratch by a trim (cleared) and cleared at every reset site (catch-up plan Appendix B, the
  ladder base table); `RouteLadderChain` (pure: `ResolveForBuild`, the base a build starts from,
  and `ComputeRecord`, what a tick records); `RouteBackingMission.CopyLadderChain` (the runtime
  `Mission.RouteLadderBase` / `RouteLadderNext`); the builder's `TimeByBothStations` after the
  origin reading and ahead of the Solve gate (pins from the session's commitment, else the
  route's announced launch; the mission id as tag); `SO:` already carries the origin bias to
  0.1 s (the shared `StationLockMemo.SignatureToken`), and the `LB:` token; the `Route ladder
  base:` lines (Verbose on a recorded change and a derived base, Warn on a dropped future base,
  Info when a unit leaves the ladder); `ReconcileCursorClock`'s ladder case (records the base,
  drops the lattice stamp) and the first-build rule for an existing route (a stamped cursor `c`
  whose old clock's launch of `c + 1` has passed gives a real base at that launch, else a
  virtual base at `c` with the build UT as its floor; a cold-load UT of 0 defers, `LB:?`);
  ROUTE-SCHEDULED-CURSOR-AFTER-STATION-MOVE fixed beside it (`ClampStampedCursorsIntoSchedule`);
  the direct dock instant `RouteLoopClock.TryComputeLadderDockInstant` (method `Ladder`, checked
  against the drawn clock, else the bisection). Pre-first-launch rule: a fresh route stores no
  base before its first launch, only that launch as announced (4.6 item 4, as built), so the
  token reads `-` until cycle 0 launches and `0` after (one rebuild). Moved stations: no ladder,
  the existing hold applies, the base is cleared. xUnit `RouteStationLadderTests` (synthetic: one
  long tick equals 25 s ticks over 15 ladder runs on rungs 1 and 4, each once and in order; the
  pre-first-launch and virtual base across a codec round trip; the run in flight owed once; a bias
  change owes no backlog; a cold load keeps the announced launch; the dock instant equals the
  bisection on rungs 1 and 4; every reset clears the base; the lattice switch clears it; the cap
  at the smallest stop cursor; a future base dropped; the scheduled-unit clamp; the codec; the
  load reconcile) and `RouteStationLadderFixtureTests` (the LSD-6 host: a fresh route on rung 1
  every start lap drifting to rung 4 at cycle 15, the first base recorded, the LSD-6 restore's
  real base 23 at 7996.57 and next launch 24 at 8298.90, the same chain when the pre-move
  build's session commitment is still in force, a virtual base and a 1.0.5 save, the
  cold-load defer, the `LB:` token, the origin bias in the signature, moved stations, three
  stations timed to B). Mutation checks run (12, each reds at least one cell, 46 cells over three classes): the builder branch off, no
  record, no clamp, the record cap ignored, no run-in-flight base, the dock instant off by 1 s,
  the codec's next-after-base check, the reconcile copy, the Activate clear, the token constant,
  the future base kept, the lattice clear. LSD-6 re-pinned for the ladder (its header carries the
  arithmetic), re-flight owed.
- Step 3 (wiring, approach, lanes): gap 9 (the plan's dock); gap 7 (pad + station pending state in
  the Next cell). Lanes: LSD-6's timing half (host in step: `rung=1`, `station approach plan:
  mode=TimingOnly station=2710513000`, a FIRED run on the window) with a phase that moves D during
  a wait and back (next launch from the new `due`) and a save / load mid-wait (same next launch);
  new LSD-7 "stations out of step" (same host, a new `SetVesselOrbit op=phase dDeg=<deg>` that
  moves a station along its orbit without changing it: reading Match, `rung=4`, a FIRED run, no
  hold; the seam op touches `TestCommands/` and hlib's verb sets, merged one after the other with
  other seam PRs); B6 (A2) as LSD-6's last phase (Station B loaded, `dock reached: distance=` and
  `Delivery write:` within one route tick); LSD-8, an IR-6-style warp lane on `station-pair-lko`
  (the near-equal-lap pair in step: rung 1 every S lap): 1 s ticks against one long tick give the
  same rows, cycles and rungs.
  BUILT 2026-12-20 on branch `claude/route-ladder-3`. The seam op (its own commit):
  `SetVesselOrbit pid=<pid> op=phase dDeg=<deg>` (|dDeg| <= 180) adds dDeg to the vessel's mean
  anomaly at the current UT and keeps every other element, so the station stays on its orbit and
  is `ahead = dDeg / 360 * T` seconds ahead (`TestCommandSetVesselOrbit.ComputePhase` /
  `PhaseAheadSeconds`, the applied line's ` dDeg= ahead=` tokens; `op=restore` puts the original
  back as for `op=shift`). Gap 9: `StationLockResult.HaveDock` / `Dock` carry the dock the route
  focus chose and `StationApproachPlanBuilder` plans on it (else today's first foreign dock), so a
  route whose destination dock is in-tree (the second visit of `bdock-redock-transfer-recorded`)
  gets its approach plan. Gap 7: `MissionRelaunchSchedule.TryGetNoLaunchRecheckUT` (the UT the
  rolling scan looks again), `RouteOrchestrator.TryComputeSecondsToNextDispatchWindow`'s
  `secondsToRecheck` and `LogisticsCountdownPresentation.ResolveDetailCountdown`'s eighth argument
  show it as the existing recheck branch ("Tries the held run again on <date>"), never "No run
  scheduled", on an active pad + station route. Lanes (authored, never flown; ids LSD-6 already
  holds the hold half, so the timing half is a new id): `LSD-10-route-ladder-timing` (rung 1 at
  4385.25, the TimingOnly plan on dock 633.95, B6: B loaded at the dock 4547.63 with `dock
  reached:` and `Delivery write: ... path=loaded`; a save / load mid-wait keeps launch 6342.08;
  B 30 degrees ahead mid-wait moves cycle 2 to rung 4 at 8137.16, and back the kept commitment
  flies it at 8300.26), `LSD-7-route-stations-out-of-step` (B 30 degrees ahead before the
  activation: Match, `lock=Locked`, rung 4 at 4222.91, cycle 0 FIRED at 4385.29, no hold) and
  `LSD-8-route-ladder-warp-vs-jump` (on `bdock-redock-transfer-recorded`, not `station-pair-lko`,
  which holds no recorded route flight: a 50x warp across three runs against one jump of three
  start-station laps gives the same cycles, rungs, base and cargo). Every number is the headless
  build of the same host (`RouteStationLadderFixtureTests.LaneLsd10_*`, `LaneLsd7_*`,
  `LaneLsd8_*`). Read, by design: after D moves and returns, the committed rung-4 launches
  (every launch the build published, 8 here) stay rung 4 (4.6 item 3), so the ship leaves from
  where A was recorded for up to 8 runs while A is back in step.
- T5.0f (record before step 4 starts; needs a PC turn, can run beside 2b): two stations on
  different orbits with a recorded whole-lap phasing coast between them (an RDK-0-style record
  lane, harvested at once). Step 4 does not start without it, or step 4 has no lane in 1.0.6.
  Authored 2026-12-20 as `PHC-0-station-phasing-coast-record` on `station-pair-lko`: Station B is
  phased 0.2620 rad ahead of A by seam orbit shifts before the recording; the tug docks with A,
  burns down to SMA 692245.83, coasts 2.5 laps on rails (wholeRevs 2), burns down to 684745.83,
  and B is shifted to 150 m above it at the meet, so B ends on its own lower orbit (lap about
  1895 s against A's 1957 s); dock with B, 75 Ore delivered. FLOWN GREEN
  2026-12-20 (`2026-12-20_1335`, attempt 1) and harvested into `station-phasing-recorded`: the
  coast is one on-rails orbit segment of 4721.26 s at SMA 692185.95 (2.45 laps, wholeRevs 2), A
  on SMA 699745.83 and B on 684611.9, one committed unsealed tree of seven recordings.
  Step 5's fixture, flown green `2026-12-22_0559`: `PHC-1-station-direct-coast-record`, the
  same flight with no whole lap (870.5 s on rails, 0.45 of a lap), harvested into
  `station-direct-recorded` (committed 2026-12-22).
- Step 4 (rung 2 on recorded whole-lap coasts), BUILT 2026-12-21: gap 8; the A to B to A return constraint (5.4).
  xUnit: the knob engages with S as anchor; extra laps chosen inside the cap; negative n (fewer
  laps than recorded, at least one kept); the earlier of a rung-1 and a rung-2 launch taken, and
  rung 1 on a tie at the same launch (R-2); a round trip whose rung-2 shift would miss A at the
  return is not taken. Lane on the T5.0f fixture.
- Step 5 (rung 2 on a coast under one lap): hold the ship on the coast's own orbit for the extra
  laps (a stored orbit segment, else one derived from the coast's samples, a vacuum coast being one
  orbit), joined to the recorded arrival; flight, map and tracking station drawing. About two PRs
  `[fable]`. The last 1.0.6 step: if it slips, rung 4 covers those routes and nothing else moves.
  Lane on a direct-hop different-orbit fixture (the step 4 fixture recorded twice, or one flight
  with both shapes).
  Pure core and drawing BUILT 2026-12-22 (`StationLadder.DirectHopLapsEnabled` is the switch, on).
  The recorded clock waits at one instant inside the coast, its middle
  (`StationLadderCoast.HoldUT`), while the ship flies n in [0, +30] whole laps of the coast's own
  orbit; `SpanLoopFrame.CoastLeadSeconds` counts them, and a member in an orbit segment stands at
  loop time plus lead. The finder is `StationLadderCoast.FromDirect`
  (`Missions/StationLadderDirectCoast.cs`), read by `MissionLoopUnitBuilder.ChooseLadderCoast`: a
  whole-lap coast whose laps change the arrival wins, else the latest coast under one lap between
  the undock and the meeting, a transfer before a coast on A's own orbit. Refused, each by name in
  one `direct coast refused: <reason>` line: `NoRailsCoast` (flown at 1x or in physics warp),
  `OpenOrbit`, `PeriapsisTooLow`, `ApoapsisLeavesSphere`, `CrossesMoon` (the rest of the lap was
  never flown, so the whole orbit is checked), `OtherBody`, `LapsDoNotHelp` (30 laps move the
  arrival by less than the tolerance), `StartsBeforeUndock`, `EndsAfterMeeting`, `DockInside`,
  `WholeLapRecorded`, `UnusableInput`. Which good launch wins is one comparison,
  `StationLadder.IsPreferred`, its rule set by `StationLadder.LaunchRule` (section 2, R-2).
  Drawing: which segment, section, event and window applies is asked at the held loop time; only an
  orbit is read at loop time plus lead. One rule for every scene
  (`GhostPlaybackLogic.ComputeUnitMemberCoastLeadSeconds`): the lead of the launch that holds now, for
  a member (or debris on its clock) that stands on a recorded closed orbit there; a member on points
  or on a surface stays put. The flight engine stamps it on the ghost before its first placement, the
  plain markers and the Space Center take it with the loop turn-back, and the map orbit takes it as
  its epoch shift (`GhostMapPresence.ResolveMapLoopEpochShift`: one value through the hold, a hold
  longer after it) with the hold added to its stored bounds, so the icon glides and the whole
  ellipse stays up. The approach's time correction keeps its recorded length and ends at the later
  meeting. Station A's own left-over piece goes round during the hold too and steps back at its end.
  The Space Center reads the coast's orbit only while the clock is held (recorded points stand on
  both sides of the coast); its 25 km cull hides a ship in orbit there anyway.
  Whether laps help is read from the live stations at every build, so the coast a launch already
  counts laps in is kept across that limit (`StationLadder.RunningCoastLapSeconds`: the base, else
  the announced next launch). The save keeps that coast's lap beside the lap count; a save written
  before it did has the count only, and there a direct coast is kept without that test.
  Lane `LSD-12-route-direct-hop-laps` authored 2026-12-22 on PHC-1's fixture: one extra lap of a
  direct hop, its numbers from `RouteStationLadderDirectLaneTests`. Owed: its first flight.

Also in 1.0.6 (owner, 2026-12-20 14:45Z; until then these were after 1.0.6):

- Step 6 (A to B to C, Q1 ruled 2026-12-20: wait docked at B): after instant docks' docked wait (its step 4) exists:
  the per-leg ladder, the docked wait at each middle station, every station's hold (one
  origin-style reading per station after the first stop). Lane on the three-station fixture (T5.0b).
  BUILT 2026-12-23 and on (`StationLadder.NextStationWaitsEnabled`), never flown: exactly one further
  station C round the same body, its reading and its hold (`StationNextLock`), and the docked wait at B
  (`plan-one-wait-schedule.md` 4.4), and the ship's approach to live C (or, on a way back, to live A).
  More than one further station is still flown as recorded.
- Step 7 (rung 3): now `plan-route-catch-up-hop.md` (ruling of 2026-12-23); the rest of this item is the older idea.
  3b catch-up hop first (stations on one orbit out of step; the textbook phasing
  sum, no Lambert): two added small burns, a synthesized phasing orbit, joins at both ends, a live
  departure from S, per-launch run length; then 3a, the bent transfer (one-planet Lambert, F3),
  with the solver thread's one-schedule design. Limit: extra delta-v at most max(10% of the
  recorded burns, 5 m/s) per run `[ruling]`; never fewer burns, at most two added burns (3b only),
  flight time within 20% of the recorded coast `[proposal, Fable F1]`. The extra delta-v is turned
  into propellant by the rocket equation over the carrier's recorded mass and engines, in the
  recorded propellant ratio, and charged to the route's source per run (a per-run addition to the
  `CostManifest` draw and its `RouteEventLog` row; held like any short source). Design pass first.
  3b DESIGNED 2026-12-23, not built: `plan-route-catch-up-hop.md`. It repairs a drift of about 13 degrees
  (1 Kerbin day of circling) to 36 degrees (30 laps) at 5 m/s; two owner questions are open there (how long a
  catch-up may take, a source with no tank for the fuel). The 20% flight time proposal fits no phasing lap.

Save format: step 2b adds the route's sparse ladder keys (4.6 item 4; additive, no format bump
under `docs/dev/design-save-format-policy.md`; a save without them takes the first-build rule).
Readings, schedules, rungs and commitments beyond the base and the next launch are rebuilt at every
build; the Mission fields are runtime only. Step 7's per-run charge is the next stored change.

## 9. Lanes at a glance

| Lane | Step | Host | What it proves | State |
|---|---|---|---|---|
| LSD-5 | 0b | `station-pair-lko` | start station moved holds, resumes | green `2026-12-19_1702` |
| LSD-6 hold half | 1a, 2b | `bdock-redock-transfer-recorded` | destination moved holds, resumes; `lock=Locked`; from 2b the restore switches the route onto the ladder (base 23, cycles 23 to 25 FIRED) | green `2026-12-20_0001` on the lattice; re-pinned for the ladder |
| LSD-9 (the Q6 lane) | 2a | `bdock-redock-transfer-recorded` (the tug leg) | non-route orbit-start mission timed to its station by the lone station schedule | green `2026-12-20_0155` |
| LSD-10 (LSD-6's timing half + B6) | 3 | same | rung 1, approach plan on B's dock, cargo at the visible dock; D moved mid-wait; load mid-wait | green `2026-12-20_1047` |
| LSD-7 | 3 | same | out of step: rung 4, no hold | green `2026-12-20_1124` |
| LSD-8 | 3 | `bdock-redock-transfer-recorded` (`station-pair-lko` has no route flight) | warp across three runs = one jump of three start laps: same cycles, rungs, cargo | green `2026-12-20_1035` |
| rung 2 lane | 4, 5 | new fixture (T5.0f `station-phasing-recorded`, from lane PHC-0) | free laps on a different-orbit pair | fixture committed (PHC-0 `2026-12-20_1335`); step 4 lane `LSD-11-route-extra-laps` live-proven `2026-12-22_0045`; step 5 built, its direct-hop flight green (PHC-1 `2026-12-22_0559`); its lane `LSD-12-route-direct-hop-laps` authored 2026-12-22 on the fixture `station-direct-recorded` harvested from it, first flight owed |
| three-station lane | 6 | T5.0b fixture | per-leg ladder, docked wait at B | in 1.0.6 (owner 2026-12-20), not started; T5.0b recorded 2026-12-23 by `STY-1-three-station-stay-record` (`station-trio-recorded`) |

## 10. Risks and unverified points

- Every wait in this plan is Fable's arithmetic or simulation, never the scheduler's; step 2a's and
  2b's cells are the first real numbers.
- A TimingOnly plan (every committed station fixture: the approach was anchored in-tree to the
  start station's piece) docks up to tolD off on rung 1 and 2 (about 16 s in low Kerbin orbit), not
  closed to zero; rung 4 has leftover 0. B6 measures it. If it misses, the fix is in loop playback
  of in-tree Relative sections (LOOP-KNOB-RECORDED-RELATIVE-ANCHOR-UNSHIFTED, nearest entry, built
  2026-12-22: the section turns with its anchor by the phasing knob).
- How a rung-4 departure is drawn when the recorded stretch near S is anchored to S's own in-tree
  recording: maybe at the live S, then a jump, rather than "where S was" (rev 2 risk; Fable 12).
  LSD-7 looks at it.
- A per-launch run length (rung 2) reaches the warp catch-up's dock instant (4.6 item 6 gives
  ladder units a direct form, cell against the bisection) and instant docks' cuts (F3), which still
  need a scheduled-unit cell with extra laps.
- The ladder base (4.6 item 4) is the plan's one new persisted state; a cursor reset site added
  later that forgets to clear it leaves a base the next build drops only if it lies in the future.
  Step 2b adds the base to the catch-up plan's Appendix B audit, so every reset site names it.
- The forward jump may still turn a loaded station's orbit (FORWARD-JUMP-ROTATING-FRAME-TURNS-KEPT-ORBITS,
  T6.3), which moves a bias or reads Moved; lanes keep the stations unloaded across forward jumps
  or use the epoch shift.
- The scan cost of 30 laps per S lap inside a 2 Kd cap: about 22 S laps x 61 shifts per run in
  low Kerbin orbit, small; a rebuild resolves from the base (near now), so its cost does not grow
  with the route's age (step 2b timing cell).
- Drifted same-orbit pairs run on rung 4 on every run until rung 3b: the start drawn off is the
  common pair's look in 1.0.6.
- `MaxScheduleSteps = 8192` does not apply to the lone station grid (step 2a): its launches are
  uniform (the station is the only constraint and admits every window, leftover 0), so
  `MissionRelaunchSchedule` caches only the build's prefix (the first launch and the launches it
  kept from the previous build) and resolves every later launch, the active launch and the next
  launch in closed form, with no list and no cap. A Q6 mission that launches every station lap
  keeps looping past the 8192 launches (about 1.7 Kerbin years) where a cached schedule parked;
  inside that range every launch is byte-identical to the cached walk (cells
  `LoneStation_ClosedForm_ByteIdenticalToTheIteratedGrid_ForTheFirst8192Launches` and
  `LoneStation_PastTheOldCap_KeepsLaunching_AndTheSpanClockLoops`). Every other schedule keeps
  the cap; 4.6 item 5 lifts it for routes (step 2b).
- The schedule's first launch takes `k >= 1` on its grid: with a negative bias and a floor just
  past the span start, the first launch can be one station lap later than the lattice's. Read,
  not run.

## 11. Changes from rev 2 (rev 3; rev 4's are at the top)

- The ladder (section 4) replaces "timed to the destination only": the start station also times
  the launch (rung 1, exact), against rev 2's "the start station only holds the route".
- Owner rulings Q3, Q5, Q6, Q8, the ladder and the rung-3 fuel charge recorded (section 2); rev 2's
  Q2 and Q4 are answered by the ladder; Q1 stays open with its recommendation; F3 and R-1 to R-4
  added (section 3).
- Code gaps from the Fable analyses with a change each (section 6): the origin emits no timing
  constraint, the anchor choice, one strict station, the equal-lap shortcut, the cap, the
  no-launch state no UI reads, the knob without a pad.
- Steps re-cut (section 8): 1a built (#3323), 1b unchanged, 2 the pure rungs 1 and 4, 3 wiring,
  approach, Q6 and lanes, 4 and 5 rung 2, 6 three stations, 7 rung 3.
- The full trace of today's code (rev 2 sections 2, 4.2 to 4.7) is not repeated; it is in rev 2.
