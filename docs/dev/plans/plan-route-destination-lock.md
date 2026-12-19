# Plan: a route between two orbiting stations is timed by a fallback ladder (todo ROUTES-FINISH-1-0-6 item C3)

Status 2026-12-19: rev 3. Step 0 (characterization cells) merged in PR #3317; step 0b (the seam
verb `SetVesselOrbit`, LSD-5 re-aimed) merged in PR #3319 and LSD-5 flew green
(`2026-12-19_1702_LSD-5-route-start-station-moved`); step 1a (the destination lock and its hold) is
BUILT on branch `claude/route-destination-lock-1a`, draft PR #3323, not merged, lane LSD-6's hold
half authored and never flown. The trajectory solver's W1 orbit-arrival PR this plan waited on is
merged (#3315). Rev 3 records the owner's rulings of 2026-12-19 (section 2), which replace rev 2's
"timed to the destination only" with a per-run fallback ladder (section 4), and re-plans the build
(section 8). Rev 2 (commit 664d2cde22, `git show 664d2cde22:docs/dev/plans/plan-route-destination-lock.md`)
holds the full trace of today's code (its sections 2 and 4.2 to 4.7); rev 3 keeps only what the
ladder changes. Index: `docs/dev/supply-routes-index.md`; this plan is feature F2 of
`docs/dev/plans/plan-routes-1-0-6.md`. Inputs: the two Fable analyses of 2026-12-19,
`destination-lock-case-analysis.md` and `destination-lock-flexible-options.md` (project files
`routes-1-0-6/`, outside the repo; the waits quoted below are their arithmetic and simulations,
never run through the scheduler or flown).

Tags: `[read]` read from source, not run; `[cell]` pinned by an xUnit cell; `[fable]` a number or
claim of the Fable analyses; `[ruling]` an owner ruling; `[proposal]` this plan's choice. Source
paths are relative to `Source/Parsek/`; line numbers are main 24f8e3a03b unless marked "1a".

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

Open, not ruled (section 3): Q1 (A to B to C), F3 (does the moon-system Lambert ruling cover a
one-planet transfer), and the points this plan found (R-1 to R-4).

## 3. Open questions

- Q1 (card asked, open): "Route A to B to C: how should the ship meet station C?" Recommended: the
  ship waits docked at B whole laps of B until C lines up, each leg on its own ladder, built with
  instant docks' docked wait (`plan-route-instant-docks.md` 5 "The wait slot", O3 / O6, its step
  4). The plan uses the recommendation as its default and marks every place it decides
  (sections 5.5, 6, 8 step 6).
- F3 (for rung 3a, not needed before it): the ruling "no per-leg Lambert inside moon systems"
  (multimoon design, todo M-MIS-7; restated in `design-mission-phasing-alignment.md` 5.5 "still a
  hold on the station's own period, never a per-leg Lambert" and
  `plan-reaim-fixed-vinf-transfer-search.md` 5, `reaim-loop-solver-weaknesses-2026-12-18.md` W-list
  "an owner ruling"). Does it also forbid a solver-made transfer between two stations round ONE
  planet? Rung 3b (the catch-up hop) uses no Lambert solve and is not affected.
- R-1 (found here) The cap's reading. The card says "after about 2 Kerbin days with no earlier
  rung". The schedule is computed up front, so at the moment a run comes due it is already known
  whether rung 1 or 2 has a launch inside the next 2 Kd. Proposal: the cap is a SEARCH HORIZON:
  with no rung-1/2 launch inside it, the run takes rung 4 at the first destination window after
  the due moment, at once. The literal reading (the run first waits out the 2 Kd, then takes rung
  4) makes a drifted same-orbit route run at most once per 2 Kd for ever and gains nothing. Needs a
  one-line confirmation.
- R-2 (found here) Rung order when rung 2 is sooner: rung 1 inside the cap is taken even when a
  rung-2 launch (extra laps) would leave earlier. Proposal: strict order, closest first (the
  ruling's wording). The existing phasing knob (pad + station missions) picks the earliest launch
  and then the fewest laps; it keeps that rule.
- R-3 (found here, corrects Fable) A round trip A to B to A on a rung-2 run: the extra laps delay
  everything after the coast, so A is no longer in place at the return dock unless the delay is a
  whole number of A's laps. Fable's "start exact makes the return line up for free on rungs 1 and
  2" holds for rung 1 only. Proposal in 5.4: the return dock is a second scored constraint, so a
  rung-2 run is taken only when A is also inside its tolerance at the return.
- R-4 (found here) Q1's default changes which station times a three-station route's launch: per
  leg, the first leg is A to B, so the launch is timed to B; step 1a times it to C (the last stop,
  `RouteBackingMission.ChooseDestinationStopIndex`, 1a). Section 5.5 proposes the switch with the
  Q1 default; until Q1 is ruled either is a guess.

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
  (section 6, step 3). A looped mission that meets two stations keeps `MultipleStations` (no lock).

### 4.2 The two readings and "lined up"

Both readings exist today and are taken once per unit build from the stations' live on-rails
elements, never sampled per frame `[read]`:

- Start station S: `StationOriginLock.Read` (`Missions/StationOriginLock.cs:56-120`) at the tree's
  Undock branch point within 1 s of `RouteOriginUndockUT`.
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

### 4.3 The rungs, per run

A run comes DUE at `due = max(previous launch + minSpacing, floor)`: minSpacing is the route
interval floored at the run's span (today's throttle), floor is the activation, resume or
first-play floor the builder already passes (`referenceUT`). The cap is measured from `due`:
`cap = 2 Kerbin days = 43200 s` (2 x 6 h, a constant `StationLadderWaitCapSeconds`, independent of
the 24 h calendar setting) `[proposal]`. Per run, the first rung with a launch in
`[due, due + cap]` wins, and inside a rung the earliest launch (R-2):

1. Rung 1, as recorded: n = 0, S exact, D within tolD.
2. Rung 2, free laps: S exact, D within tolD after shifting the coast by n whole laps. Eligible
   coast: a coast of the carrier's own line between the S undock and the D meeting, recorded on
   rails with at least one whole lap (the phasing knob's run, `ReaimLoiterCompressor.DetectRuns`,
   `wholeRevs >= 1`); n in `[1 - R, +30]` (R recorded whole laps; at least one lap kept, as the
   knob does), ties by fewest |n|. Step 5 extends it to a coast under one lap (the usual direct
   transfer, section 8). The run is longer by `n * T_c`; burns and fuel are unchanged.
3. Rung 3, near-copy (after 1.0.6, section 7): a solver-made run inside +10% delta-v or 5 m/s,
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

- The choice is a pure function of (the readings' periods and biases, UT0, the coast, due, cap):
  rebuilt identically after a load (readings re-taken; `StationLoopCancel.ResetForLoad`,
  `StationLaunchCommitment.ResetForLoad`, unchanged) and across warp.
- The chosen launch, rung and n are one schedule entry each (`LaunchTimingEntry`,
  `MissionPeriodicity.cs:3017`, carries per-launch cuts and extensions today); a resolved launch is
  kept by `StationLaunchCommitment` while still admissible, so a rebuild does not move a run already
  announced in the Next cell.
- The build signature gains the origin bias beside the destination one (`SO:` token,
  `MissionLoopUnitBuilder.cs:2244`, carries the class today; the bias to 0.1 s as `SL:` does), so a
  start station that drifts rebuilds the unit.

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

## 5. The cases

### 5.1 Two stations on one orbit (the LSD-5 / RDK hosts: 80 m apart)

In step, every S lap is a rung-1 window. Real laps are never exactly equal, so the pair drifts
(10 m of orbit size difference is about 1 km a Kerbin day, 250 m about 26 km `[fable]`) and, once
out of tolerance, takes about 1 to 10 Kerbin years to come back `[fable]`. A direct hop has no
coast to wait on, so rung 2 does nothing; rung 4 takes every run until the stations are put back
in step (the player's phasing burn) or rung 3b exists. With exactly equal laps the relative phase
never changes: always lined up or never; today's equal-lap shortcut treats that as "always"
(gap 3, section 6). This is the case rung 3b (the catch-up hop) is for: 100 km apart costs about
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

Timed to B (1a's choice, the last stop that is not the start); A is the start and exact. On rung 1
A is also in place at the return: it is on its recorded orbit (the hold guarantees that) and the
run replays on the recorded clock, so the return dock lines up with no extra wait `[fable]`. On
rung 2 it does not (R-3): the return dock is added as a second scored constraint, A's period with
A's tolerance, in the shiftable group the knob already scores at the shifted time, so a rung-2 run
is taken only when A is inside its tolerance at the return as well `[proposal]`. On rung 4 the
return dock is drawn where A was. The return dock is timing only (no live approach on the start
station; larger later work, rev 2 Q2). Instant docks: a cut of the docked stay at B must also keep
A in place ("plus whole orbits a later leg needs", `plan-route-instant-docks.md` table row "at a
station in orbit"); the instant docks build owes that rule for a round trip.

### 5.5 A to B to C (Q1, open; default = the recommendation)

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
   `StationLocked` constraint as the scored station. Change: the anchor's bias comes from the
   origin (exact), the scored strict station is the destination-role constraint (and, for 5.4,
   the return dock as a second scored entry in the shift group).
4. The equal-lap shortcut: `TryBuildRelaunchSchedule` returns false when no other constraint has a
   distinct period (`!anyDistinct`, `:1642`, set at `:1723`; 1a ~1679; `Solve`'s tidal-lock collapse near `:944` is the same assumption), right for a
   moon's spin and orbit, wrong for two stations with one period and a different place `[read, not
   reproduced]`. Change: for a station pair, decide by the relative error: inside tolD -> every S
   lap is a rung-1 launch; outside -> no rung-1 launch (rungs 2 and 4 decide). Never the fixed
   cadence.
5. A lone locked station builds no schedule (`rawCount < 2`, `:1557-1558`; the empty-others
   refusal at `:1642-1645`) `[cell]` (`OneOrbitStartConstraint_BuildsNoRelaunchSchedule`). Change:
   rev 2's dedicated lone-station shape (D the only pinned anchor, `IsStationLocked`, leftover 0)
   is rung 4's schedule and the Q6 path; built before the two-constraint guards so every other unit
   builds byte-identically.
6. The cap: the look-ahead is 4096 anchor laps (`ScheduleLookaheadMultiples`, `:810`) with a
   "no launch scheduled yet" state (`IsPendingNoLaunch`, `:3156`). Change: a ladder route searches
   rungs 1 and 2 only to `due + cap` and then takes rung 4, so it never reaches the pending state
   and the scan is short.
7. No UI reads the no-launch state: `IsPendingNoLaunch` is read only in Missions
   (`MissionLoopUnitBuilder.cs:560`, `StationMeetingDiagnostic.cs:467`) `[read]`. A ladder route
   cannot reach it (6), but a pad + station route can. Change: a characterization cell of what the
   Next cell and hover show then (likely "No run scheduled. Activate runs this route...", wrong for
   an active route); the fix maps it to the existing re-check branch ("Tries ... again on <date>",
   the date the scan resumes), extra wording inside the existing hover only.
8. The phasing knob for a route with no pad: engaged by `BuildPhasingKnobInput`
   (`MissionLoopUnitBuilder.cs:2772`, rules 2 and 5) and rules 3 / 4 in `TryBuildRelaunchSchedule`
   (`:1590-1630`): rule 3 needs the anchor's event before the coast, which the S undock is.
   `MaxExtraLoiterRevs = 10` (`:817`). Change: a route-only limit of 30, and the strict rung order
   (rung 1 searched first with the knob off, then with it on). Read, not run: whether the knob
   engages with S as the anchor is step 4's first cell.
9. The approach plan takes the first FOREIGN dock on the station
   (`Missions/StationApproachPlanBuilder.cs:52-61`), blind to an in-tree destination dock. Change
   (rev 2, kept): `StationLockResult` carries the chosen dock's branch point id and the plan uses
   it.

## 7. Step 1a (PR #3323): what stays, changes, is dropped

Stays: the three runtime `Mission.RouteDestination*` fields; `ResolveDestinationStation` (dock UT
from the stop); the extraction focus (only D's anchors count, others and unresolved anchors skipped
and counted, cross-parent left unfocused); `StationPhaseLock` focus with the dock found by UT among
all the tree's docks and the phase offset at the dock; `RouteStationOrbitGate.FindHeldStop`; the
`Route destination lock:` Info line; the `RD:` signature token; its CHANGELOG line (pauses while
the destination is moved), rewritten when the timing lands; the cells beside step 0's; LSD-6's
hold half. All of it is rung 4's lock and the hold every rung needs.

Changes: `ChooseDestinationStopIndex`'s comment (Q2 is answered by the ladder: A to B to A is
timed to B with A exact; the index does not move) and, with the Q1 default, its rule for three
stations (R-4: the first-leg station). Proposal: make that one-function change in #3323 before it
merges, with a cell; a different Q1 answer flips one function. The design doc's 7.2 paragraph
("the start station only holds the route") changes with step 2.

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

- Step 1a: PR #3323. Owed: its clean review; the R-4 change if taken; LSD-6's hold half flown
  (PR #3319 is merged, so the lane can fly; its patterns were dry-checked against the C# formats,
  status row on the branch). Then merge.
- Step 1b: the ` lock=` field of `FormatReading` (`Missions/StationLoopCancel.cs`) alone, with the
  six xUnit captures and the committed LSD patterns it touches.
- Step 2 (rungs 1 and 4, pure): gaps 1 to 6 in `Missions/StationOriginLock.cs` and
  `Missions/MissionPeriodicity.cs` (origin constraint, forced anchor, two strict stations, the
  equal-lap rule for a station pair, the cap, rung 4's lone-destination shape), one
  `Route station ladder: mission=... launch=<k> due=<ut> rung=<1|2|4> extraLaps=<n> destErr=<s>
  tol=<s> wait=<s> cap=<s>` line per resolved launch (Info, rate-limited per mission and rung).
  xUnit: rung 1 chosen in step; rung 4 out of step (one orbit, 30 degrees apart, Match); the cap
  boundary (a rung-1 window at `due + cap - 1 s` taken, at `+ cap + 1 s` rung 4); exactly equal
  periods in and out of tolerance; S forced as anchor when D is tighter; determinism (two builds,
  one schedule); a pad + station mission, every `StationPhaseBiasTests` and zero-drift cell, and a
  non-route two-station mission byte-identical; rung 4 never pending. Mutation checks: the forced
  anchor removed reds the anchor cell; the equal-lap rule reverted reds both equal cells; the cap
  removed reds the boundary cell.
- Step 3 (wiring, approach, Q6): gap 9 (the plan's dock); the builder passes the origin role and
  the cap; the lone-station schedule for a non-route orbit-start mission with one station (Q6);
  gap 7 (pad + station pending state in the Next cell). Lanes: LSD-6's timing half (host in step:
  `rung=1`, `station approach plan: mode=TimingOnly station=2710513000`, a FIRED run on the
  window); new LSD-7 "stations out of step" (same host, a new `SetVesselOrbit op=phase dDeg=<deg>`
  that moves a station along its orbit without changing it: reading Match, `rung=4`, a FIRED run,
  no hold; the seam op touches `TestCommands/` and hlib's verb sets, merged one after the other
  with other seam PRs); B6 (A2) as LSD-6's last phase (Station B loaded, `dock reached: distance=`
  and `Delivery write:` within one route tick); a Q6 lane (a looped player mission over
  `bdock-redock-transfer-recorded` whose excluded keys leave one station leg; that the fixture can
  give such a mission is read in the step's first hour, else a fixture task).
- Step 4 (rung 2 on recorded whole-lap coasts): gap 8; the A to B to A return constraint (5.4).
  xUnit: the knob engages with S as anchor; extra laps chosen inside the cap; rung 1 preferred
  over an earlier rung-2 launch (R-2); a round trip whose rung-2 shift would miss A at the return is
  not taken. Lane: needs a new fixture, two stations on different orbits with a recorded
  whole-lap phasing coast between them (an RDK-0-style record lane, harvested at once; new task
  T5.0f in the 1.0.6 plan).
- Step 5 (rung 2 on a coast under one lap): hold the ship on the coast's own orbit for the extra
  laps (a stored orbit segment, else one derived from the coast's samples, a vacuum coast being one
  orbit), joined to the recorded arrival; flight, map and tracking station drawing. About two PRs
  `[fable]`. The last 1.0.6 step: if it slips, rung 4 covers those routes and nothing else moves.
  Lane on a direct-hop different-orbit fixture (the step 4 fixture recorded twice, or one flight
  with both shapes).

After 1.0.6:

- Step 6 (A to B to C, Q1): after Q1 is ruled and instant docks' docked wait (its step 4) exists:
  the per-leg ladder, the docked wait at each middle station, every station's hold (one
  origin-style reading per middle station). Lane on the three-station fixture (T5.0b).
- Step 7 (rung 3): 3b catch-up hop first (stations on one orbit out of step; the textbook phasing
  sum, no Lambert): two added small burns, a synthesized phasing orbit, joins at both ends, a live
  departure from S, per-launch run length; then 3a, the bent transfer (one-planet Lambert, F3),
  with the solver thread's one-schedule design. Limit: extra delta-v at most max(10% of the
  recorded burns, 5 m/s) per run `[ruling]`; never fewer burns, at most two added burns (3b only),
  flight time within 20% of the recorded coast `[proposal, Fable F1]`. The extra delta-v is turned
  into propellant by the rocket equation over the carrier's recorded mass and engines, in the
  recorded propellant ratio, and charged to the route's source per run (a per-run addition to the
  `CostManifest` draw and its `RouteEventLog` row; held like any short source). Design pass first.

Save format: none through step 5 (readings, schedules, rungs and commitments are rebuilt at every
build; the Mission fields are runtime only). Step 7's per-run charge is the first stored change.

## 9. Lanes at a glance

| Lane | Step | Host | What it proves | State |
|---|---|---|---|---|
| LSD-5 | 0b | `station-pair-lko` | start station moved holds, resumes | green `2026-12-19_1702` |
| LSD-6 hold half | 1a | `bdock-redock-transfer-recorded` | destination moved holds, resumes; `lock=Locked` | authored on #3323, never flown |
| LSD-6 timing half + B6 | 3 | same | rung 1, approach plan on B's dock, cargo at the visible dock | to write |
| LSD-7 | 3 | same | out of step: rung 4, no hold | to write (seam op) |
| Q6 lane | 3 | same or new | non-route orbit-start mission timed to its station | to write |
| rung 2 lane | 4, 5 | new fixture (T5.0f) | free laps on a different-orbit pair | fixture owed |
| three-station lane | 6 | T5.0b fixture | per-leg ladder | after 1.0.6 |

## 10. Risks and unverified points

- Every wait in this plan is Fable's arithmetic or simulation, never the scheduler's; step 2's
  cells are the first real numbers.
- A TimingOnly plan (every committed station fixture: the approach was anchored in-tree to the
  start station's piece) docks up to tolD off on rung 1 and 2 (about 16 s in low Kerbin orbit), not
  closed to zero; rung 4 has leftover 0. B6 measures it. If it misses, the fix is in loop playback
  of in-tree Relative sections (LOOP-KNOB-RECORDED-RELATIVE-ANCHOR-UNSHIFTED, nearest entry).
- How a rung-4 departure is drawn when the recorded stretch near S is anchored to S's own in-tree
  recording: maybe at the live S, then a jump, rather than "where S was" (rev 2 risk; Fable 12).
  LSD-7 looks at it.
- A per-launch run length (rung 2) reaches the warp catch-up's dock instant (F1 bisects the drawn
  clock, `plan-route-warp-catch-up.md` 4.1) and instant docks' cuts (F3); both plans need a
  scheduled-unit cell with extra laps.
- The forward jump may still turn a loaded station's orbit (FORWARD-JUMP-ROTATING-FRAME-TURNS-KEPT-ORBITS,
  T6.3), which moves a bias or reads Moved; lanes keep the stations unloaded across forward jumps
  or use the epoch shift.
- The scan cost of 30 laps per S lap inside a 2 Kd cap: about 22 S laps x 61 shifts per run in
  low Kerbin orbit, small; checked in step 4.
- Drifted same-orbit pairs run on rung 4 on every run until rung 3b: the start drawn off is the
  common pair's look in 1.0.6.

## 11. Changes from rev 2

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
