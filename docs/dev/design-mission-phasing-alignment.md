# Mission Phasing Alignment: looped rendezvous + the general loiter re-timer (M-MIS-4)

*Design note for the M-MIS-4 milestone (`docs/dev/todo-and-known-bugs.md`): aligning a looped
mission's relaunch phase to a TARGET VESSEL (station resupply, the logistics headline
profile), and the general per-cycle phasing-loiter knob that makes those windows frequent.
Scoped, per the milestone, as a general Missions looping tool with the station route as the
prime consumer. This note records the decisions; implementation follows in separate phases.*

**Status:** decisions recorded; M4a (Tier 1 `VesselOrbital`, section 5) SHIPPED (branch
`mission-vesselorbital-tier1`, plan `docs/dev/done/plans/mission-vesselorbital-tier1.md`); M4b (the
loiter knob) SHIPPED 2026-06-11 (branch `mission-loiter-knob`, plan
`docs/dev/done/plans/mission-loiter-knob.md`); M4c (Tier 2, section 6) SHIPPED 2026-06-12 (branch
`mission-station-arrival-hold`, plan `docs/dev/done/plans/mission-station-arrival-hold.md`; the
section-8 anchor-orbit signature input, deferred from M4a, shipped with it). The D8
post-M4c follow-up (wiring `DestinationArrivalSolver.SolveArrivalWindow` for the
landing+station dual) SHIPPED 2026-07-07 (branch `mmis4-solve-arrival-window`; see the D8
row update and section 6). Looped docking to a live station (todo LOOPED-DOCK-LIVE-STATION, sections
5.5 to 5.9) steps 1 to 7 merged 2026-12-10 to 12-12 (#3145 to #3172).
Parent doc: `docs/parsek-missions-design.md`
(sections 7.4 / 7.5 / 14). Consumers: logistics supply routes
(`docs/parsek-logistics-supply-routes-design.md`), M-MIS-2 P4 (the destination-loiter
re-timer shares the knob built here).

---

## 1. Problem

Three coupled gaps, all forms of "the loop relaunches at an arbitrary phase":

1. **Rendezvous missions never align.** Any Relative track section anchored to another
   vessel inside the included window flags the whole mission
   `Support.UnsupportedRendezvous` (`MissionPeriodicity.HasRendezvousWithinWindow`,
   `MissionPeriodicity.cs:1474`; consumed at `:351`/`:464`): no phase-lock, no re-aim, the
   loop relaunches at whatever phase the cadence lands on. As written (2026-12-10), the
   docked/approach Relative sections did NOT render against the live station: loop playback
   follows a live anchor only through `Recording.LoopAnchorVesselId`
   (`GhostPlaybackLogic.ShouldUseLoopAnchor`), and no recorder writes that field (only the
   codec, copies and synthetic test recordings set it), so a loop drew a Relative section
   from its body-fixed shadow, at the recorded place; and the recorder opened a Relative
   section only against a vessel of its own tree, so an approach to another mission's
   station was recorded Absolute (the committed `bdock-recorded` shape). Every leg of the
   loop, the final approach included, therefore replayed at the recorded station phase while
   the live station was elsewhere. Since looped-docking step 4 (#3151) the recorder anchors
   a new recording's approach to a live station outside its tree
   (`Recording/ForeignAnchorSelection.cs`), and since step 5 (#3156) a station-LOCKED unit
   (5.5) draws its carrier's approach and dock against the live station
   (`Missions/StationApproachPlanBuilder.cs`, `Ghost/LoopStationAnchor.cs`,
   `Ghost/GhostPlaybackEngine.StationApproach.cs`; section 5.7); a unit that is not
   station-locked still draws from the body-fixed shadow, at the recorded place. This is the rendezvous twin of the Mun desync. The fix is
   todo LOOPED-DOCK-LIVE-STATION (its step 1 measures the meeting point and the live
   station's pass, step 3 times the launches to the live station, section 5.5, step 5
   draws the approach and dock against the live station, section 5.7, and step 6 stops the
   loop while the station is off the recorded orbit, section 5.8, and step 7 holds a supply
   route's runs the same way, section 5.9; see also
   WATCH-LANE-BDOCK-APPROACH-RECORDED-ABSOLUTE).
2. **Recorded phasing loiters poison the loop.** A recorded LKO resupply that loitered ~100
   parking revs before rendezvous (the player's own phase-matching) replays all ~100 revs
   every cycle (days of dead time per loop) AND makes joint faithful windows astronomically
   rare (the pad + station + 100-rev geometry almost never recurs). The player's loiter
   existed precisely to phase-match an arbitrary launch time; the loop should re-derive it,
   not replay it.
3. **Logistics needs this.** Route delivery FIRES correctly today (the loop-clock
   `RecordedDockUT` marker is phase-independent), so v0 routes are functionally unaffected -
   but the route's VISUAL is the product: a resupply route whose ghost teleports onto the
   station every cycle undercuts the headline profile. Station resupply is the canonical
   route; this milestone is the faithfulness layer under it.

## 2. Decisions (summary)

| # | Decision |
|---|----------|
| D1 | Anchor-source policy: the anchor vessel must EXIST in the save (loaded or on-rails); the constraint reads its live orbit. Identity resolves via the section pid or, in the recorder's normal anchor-recording-only shape, through the committed anchor recording (pid + launch guid). A vanished anchor or a different launch of the same craft fails closed to faithful. No recorded-orbit derivation (section 3) |
| D2 | Loop playback keeps the live-PID-only anchor contract; loops do NOT gain the recorded-anchor-trajectory fallback in this milestone (section 3.3) |
| D3 | Divergence policy: constraint re-derives from live every build; amber-flag when live vs recorded station orbit diverges past tolerance; composition/mass changes are ignored for phasing (section 3.4) |
| D4 | The phasing-loiter knob is a GENERAL Missions looping tool and FULLY AUTOMATIC: the kept-rev count is DERIVED from the solved relaunch schedule, never a player choice; no toggle ships (opt-out only on playtest demand); first play is always the faithful full recording (section 4) |
| D5 | Per-cycle kept-rev count k_N: a NEW small two-variable enumeration (pad window x kept revs) built ON the existing zero-drift primitives (anchor-pinned window scan + CircularPhaseError + schedule machinery); no new solver math; whole-rev quantization only (section 4.2) |
| D6 | k_N bounds: cutting down to 1 rev AND extending past the recorded rev count are both allowed, extension capped (default +10 revs); unreachable phase within bounds = amber + faithful phase (section 4.3) |
| D7 | Tier 1 = a new `VesselOrbital` constraint kind fed to the existing solver; `HasRendezvousWithinWindow` flips from blanket reject to extraction for the supported shape: exactly ONE same-parent closed-orbit vessel anchor; later same-vessel rendezvous events align automatically by timeline rigidity, which restricts knob cuts to before the FIRST rendezvous (sections 4.3, 5.2) |
| D8 | Tier 2 = the shipped per-loop arrival hold with T_station substituted for T_rot; M4c SHIPPED with dual-constraint (landing rotation + station) rejection; the post-M4c follow-up then WIRED `DestinationArrivalSolver.SolveArrivalWindow` for that dual (SHIPPED 2026-07-07): a JOINT per-loop hold - station-lattice-exact plus up to 64 whole station periods until the rotation is within its mode tolerance, re-solved per loop (zero drift), engage-gated by the hold-aware window solve + the lattice run-length feasibility scan, mode-aware via the solver's Drop contract, fail-closed (amber naming the tolerance miss) otherwise; station+moon and moon-orbiting-station stay fail-closed (section 6) |
| D9 | Build order: Tier 1 first (smallest, immediate logistics value), then the knob (lifts the rare-window + dead-time problems, shared with M-MIS-2 P4), then Tier 2 (section 9) |

## 3. The moving-target / anchor-lifecycle policy (decided first, per the milestone)

A station is not a celestial body: it drifts (the player boosts it), changes (docked
traffic, assembly), and can vanish (recovered, deorbited). The recorded anchor data is the
recording's truth; the live vessel is the render truth. The policy below covers the three
anchor classes from the milestone investigation.

### 3.1 Anchor classes

- **(a) A recorded Parsek vessel** (the station has its own recording/tree): live PID
  usually resolves; the anchor recording's OrbitSegments exist as a derivation fallback.
- **(b) A save-unique LIVE-ONLY object with no recording**: rescue-contract derelicts,
  asteroids/comets (both are vessels; a claw grab is the couple). No recorded fallback
  exists. A VANISHED anchor (recovered pod, redirected asteroid) must fail closed.
- **(c) A station that changes BETWEEN loops**: multi-launch assembly, other docked
  traffic. Orbit drift and composition change are different things (3.4).

### 3.2 Constraint source (D1)

The `VesselOrbital` constraint's period (and phase reference) derives, per loop-unit build:

1. **The anchor vessel must EXIST in the save** (resolved via the same
   `FlightGlobals.FindVessel` path loop playback uses; loaded OR on-rails both count - an
   existing vessel always carries an orbit). Read T_station and the phase reference from
   its CURRENT orbit. The live station is where the approach will visually land, so the
   live orbit is the alignment truth.
   **"Carries an orbit" is not "carries a phase reference."** THE CONTRACT IS
   PHYSICAL: the anchor's orbit must not intersect the surface or the atmosphere -
   periapsis strictly above `atmosphereDepth` on a body with an atmosphere, strictly
   above 0 on an airless one - checked by the pure
   `MissionPeriodicity.IsPhaseAnchorEligible(periapsisAltitude, bodyHasAtmosphere,
   atmosphereDepth)` against the live `Orbit.PeA` and the reference body's
   `atmosphere` / `atmosphereDepth`. An orbit that comes back down cannot be met
   repeatedly at the same place, whatever finite period stock reports for it, and
   three shapes carry exactly such an orbit: a LANDED / SPLASHED / PRELAUNCH vessel
   (its pseudo-orbit is an extreme-eccentricity ellipse, e ~0.9948, whose period is a
   finite few hundred seconds and drifts while the craft settles, and whose periapsis
   sits hundreds of kilometres below the surface), an aircraft FLYING, and an
   ascending SUB_ORBITAL rocket. All three pass both the `ecc >= 1` and the
   degenerate-period filters, so the orbit test is what rejects them. The classifier
   then takes its existing `UnsupportedRendezvous` reject and the mission keeps its
   built cadence. This mirrors the periodicity design's "a surface-only /
   atmospheric-only config imposes NO phase constraint" rule on the live-anchor side
   (PERIODICITY-LANDED-ANCHOR-PHASE-LOCK, 2026-09-03; the situation-list form of the
   guard shipped first and was replaced by the orbit test, which subsumes it, once the
   review observed that an aircraft locks a mission just as meaninglessly).
   A cheap situation pre-check, `MissionPeriodicity.IsSurfaceAnchorSituation`, runs
   first for ONE reason: so a surface rejection names itself in the flight log
   (`TryGetVesselOrbit: skipped landed anchor ...`, the line harness lane RVR-9 reads)
   without the pseudo-orbit being read first. It decides nothing - the orbit test
   already rejects every craft it matches. The atmosphere-intersecting rejection logs
   its own line, `TryGetVesselOrbit: skipped atmosphere-intersecting anchor ...`,
   carrying `peA`, `body`, `atmosphere` and `atmosphereDepth`. Both are rate-limited
   Verbose, keyed per anchor pid.
2. **Identity resolution (corrected by the 2026-06-11 playtest)**: the recorder
   deliberately ZEROES the section's `anchorVesselId` whenever it stamps an
   `anchorRecordingId` (FlightRecorder serialization checkpoints), so the
   anchor-recording-only shape is the NORMAL recorded form of a station rendezvous, not an
   edge case. The pid therefore resolves in order: the section's `anchorVesselId` when
   non-zero, else THROUGH the committed anchor recording (its recorded pid plus launch
   guid). The guid rides along into the live lookup because persistentId is craft-baked,
   not launch-unique: a fresh launch of the same craft reuses the pid and must not read as
   the recorded station (the VesselLaunchIdentity contract).
3. **Fail closed otherwise** (vanished class-b anchors, recovered stations, an anchor
   recording id that resolves to nothing committed, a different launch of the same craft):
   no constraint; the mission stays on the existing `UnsupportedRendezvous`-style faithful
   path with an amber reason. Never guess a period from stale Relative offsets, and never
   derive one from the anchor RECORDING's OrbitSegments: the recording resolves the
   anchor's IDENTITY, never its orbit - a window display computed from recorded orbit data
   while the live anchor is gone would advertise an alignment whose approach member loop
   playback skips/retires (the anchor-unloaded contract), an incoherent UX.

Asteroid-redirect missions are one-shot by nature: looping one replays it faithfully (the
asteroid is class b; once moved/expended, the vanished-anchor rule applies). No re-aim of an
already-moved asteroid is attempted.

### 3.3 Loop playback anchor contract unchanged (D2)

Loop playback today resolves Relative sections through the live PID ONLY
(`Recording.LoopAnchorVesselId`; an unresolvable anchor skips/retires the member via the
engine's `loop-anchor-unloaded` / `unit-member-anchor-unloaded` paths). The recorded-anchor
trajectory fallback (`TrackSection.anchorRecordingId`) exists only on non-loop paths. This
milestone does NOT extend the recorded-anchor fallback to loops.

What production does today (re-read 2026-12-10, todo LOOPED-DOCK-LIVE-STATION): the
live-PID path runs only for a recording with `LoopAnchorVesselId != 0`
(`GhostPlaybackLogic.ShouldUseLoopAnchor`), and no recorder sets that field, so for every
real recording the loop positioner hides the Relative stretch as anchor-retired and the
engine draws it from the section's body-fixed shadow: at the recorded place, not at the
live station. The bullets below are the intended contract, which that todo builds:

- The point of alignment is that the LIVE station is at its recorded-relative phase when
  the approach plays, which makes the live-PID contract MORE correct, not less.
- A recorded-anchor loop fallback would render an approach onto a ghost station while a
  live station sits elsewhere - worse than hiding.
- Revisit only if playtest shows missing finals that matter (then as its own decision).

Step 5 (section 5.7) leaves `LoopAnchorVesselId` and this path untouched. It adds a second,
narrower live anchor: for the carrier of a station-locked mission unit only, each Relative
section is decided on its own (`LoopStationAnchor.Decide`: a section anchored to the locked
station's pid, guid-matched when both guids are known, draws against the live station; any
other section keeps the body-fixed shadow). It never falls back to a recorded-anchor
trajectory.

### 3.4 Divergence and change-between-loops (D3)

- **Re-derivation cadence**: the constraint re-derives from the live orbit on every
  loop-unit build (builds are already signature-gated; the signature gains the anchor's
  orbit identity inputs, section 8).
- **Orbit drift**: when the live orbit's period diverges from the RECORDED rendezvous-time
  orbit (when class-a data exists to compare) past tolerance (default: the same relative
  tolerance family the periodicity solver already uses; concretely a period delta whose
  accumulated phase error over one cadence exceeds the station phase tolerance of section
  5.3), keep aligning to LIVE but surface amber in the period cell ("station drifted").
  Alignment to live is always at least as good as faithful replay.
- **Composition/mass change**: ignored for phasing. Phase alignment depends only on the
  anchor's orbit; a heavier or re-shaped station changes nothing in the constraint. The
  docked-approach VISUAL against a changed station is accepted (the recording is immutable;
  rendering it against the live station is the intended contract, section 3.3).
- **Player boosts the station mid-loop (within a cycle)**: the in-flight cycle finishes on
  the old schedule (units are rebuilt next build; the schedule snaps forward per the
  zero-drift scheduler's existing never-accumulate property). No special handling.

## 4. Design A: the general phasing-loiter knob (the per-cycle keepRevs re-timer)

### 4.1 What exists and what generalizes

`ReaimLoiterCompressor.ComputeCuts` (`ReaimLoiterCompressor.cs:58`) is ALREADY pure and
general: it detects same-body closed-orbit loiter runs in any startUT-sorted OrbitSegment
list and emits whole-period `LoopCut`s from the run START (exit phase preserved, seamless by
the whole-rev argument of `docs/dev/done/plans/reaim-loiter-compression.md` section 2.1), with
`keepRevs` as a parameter. Today it is invoked ONLY inside `MissionLoopUnitBuilder`'s
cross-parent re-aim branch (`MissionLoopUnitBuilder.cs:441`), with fixed
`keepRevs = DefaultKeepRevs = 1`, and the resulting cuts are a single per-unit list applied
identically to every cycle.

Two generalizations make it the shared knob:

1. **Promote the invocation** from re-aim-only to a general step for ANY looping mission
   with a detected compressible loiter (same-parent missions waiting in LKO for a Mun
   window have the identical dead-time + rare-window problems; the existing `Orbital(C)`
   constraint plays the role of `VesselOrbital`).
2. **Make the kept-rev count PER-CYCLE (k_N)**: the quantized subtractive twin of the
   per-loop arrival hold W_N. Each relaunch window chooses how many parking revs to keep so
   the phase target (station, or celestial window) is met at the exit burn.

### 4.2 The per-cycle solve (D5): reuse the near-coincidence search

Per window, solve (launch window w, kept revs k) so the constraint body/vessel sits at its
recorded-relative phase at the constraint UT, over the achievable set
`{w*T_anchor + k*T_park + const}`. Honest scope: this is a NEW (small) two-variable
enumeration, not a drop-in call of the existing search. The structure:

- OUTER: candidate pad windows, exactly the anchor-pinned whole-multiple scan
  `TryFindNextScheduleK` already implements (`MissionPeriodicity.cs:901`); the pad
  (T_anchor) stays exact at every candidate.
- INNER (new): for each pad window, enumerate k_N in the section-4.3 bounds and score the
  station/window phase residual with the existing `CircularPhaseError`
  (`MissionPeriodicity.cs:841`). Accept the first (w, k_N) within tolerance; else the
  bounded-best pair (min residual, ties to the earlier window then the smaller |k_N -
  recorded|), mirroring the existing scheduler's never-accumulate acceptance shape.

No new solver MATH is built (the milestone's reuse mandate: the window scan, the residual
metric, the schedule machinery, and the pure compressor are all existing primitives); the
new CODE is this inner enumeration plus the plumbing of the chosen k_N (4.5).

Whole-rev quantization is mandatory: an extra (or one fewer) whole rev on a closed orbit is
visually identical to the recorded loiter and keeps the cut/extension seam exact (same
argument as the shipped loiter compression). The residual phase error after quantization is
absorbed by the constraint tolerance (the station capture tolerance, section 5.3).

### 4.3 k_N bounds and failure (D6)

- Lower bound: `keepRevs >= 1` (never cut the loiter to zero; the recorded exit geometry
  needs at least the final rev).
- Upper bound: extension PAST the recorded rev count is allowed (windows that cutting alone
  cannot reach), capped at recordedRevs + `MaxExtraLoiterRevs` (default 10, a constant, not
  a setting). Justification for 10: an LKO parking rev is ~32-45 min, so the cap bounds the
  added per-cycle dead time to roughly 5-7 hours, about one pad day; a phase unreachable
  within +10 revs is usually reachable at one of the NEXT pad windows instead (the outer
  loop compensates), so a larger cap buys little and inflates worst-case cycle length.
  Extension inserts whole-period dead time on the SAME closed orbit, which is the
  loiter-shaped equivalent of the arrival hold and renders seamlessly by construction.
- Cut placement (rigidity guard, mirrors `ArrivalHoldPlanner`'s destination-side-cut
  rejection): knob cuts and extensions apply only to loiter runs that END BEFORE the
  mission's FIRST vessel-rendezvous UT (and, for re-aim missions, before the SOI-entry
  boundary as today). Cuts BETWEEN two same-vessel rendezvous events would break the
  timeline rigidity that auto-aligns the later events (5.2); those loiters stay
  uncompressed until the M-MIS-2 P4 re-timer handles re-timed interior loiters.
- Unreachable within bounds: amber in the period cell, launch on cadence with the faithful
  (uncompressed, k_N = recorded) loiter phase - fail closed, never a partial rev.

### 4.4 Fully automatic (D4), first play faithful

- The knob engages AUTOMATICALLY for a looping mission when `ComputeCuts` detects a
  compressible loiter, matching the shipped re-aim behavior (which already compresses with
  no toggle), and the kept-rev count is DERIVED per cycle from the solved relaunch
  schedule (4.2): the loiter is a consequence of the decided cadence/window, never an
  independent player choice.
- NO per-mission opt-out toggle ships. The recorded loiter was the player's own
  phase-matching instrument, not content; shipped re-aim has auto-compressed with no
  toggle since PR #982 without demand for one; and the project direction is to cull
  speculative settings (0.10.1 removed four settled ones). Correctness against
  mis-detected loiters is the job of the fail-closed detection rules plus the 4.3
  cut-placement guard, not a setting. An opt-out is an additive one-bool change to add
  later IF playtest produces a recording where automatic compression is wrong.
- The FIRST play (the pre-loop live flight and the first-play-floor render) is always the
  faithful full recording; compression and k_N apply to loop cycles only. This matches the
  existing first-play floor invariant.

### 4.5 Engine seam: per-cycle cuts (the one real engine change)

Today `LoopUnit.loiterCuts` is one list applied identically every cycle, and
`MissionRelaunchSchedule` (the zero-drift schedule) carries per-launch UTs. Per-cycle k_N
needs the cuts to vary by cycle. Design:

- Extend the relaunch-schedule entry with the chosen per-launch k_N AND its PRECOMPUTED
  per-launch cut list (cuts are derived once at unit build by the pure compressor, never in
  the hot clock path). The span clock (`GhostPlaybackLogic.TryComputeSpanLoopUT`) already
  takes schedule + cuts; the schedule path resolves "this launch's cuts" by the schedule
  index it already computes, an O(1) lookup. Uniform-cadence units and schedule entries
  without per-launch cuts keep the existing single-list path byte-identical.
- The chosen k_N surfaces through the loop state (`RouteLoopClock` /
  `TryGetRouteLoopState`) so routes can stamp it into the cycle id (M-MIS-11 item 3 is the
  typed-exposure hardening; this design only ensures the value is THERE).

This is the implementation-risk center of the milestone: it touches the span-clock contract
shared by flight/KSC/TS. It ships in the knob phase (M4b in section 9) with its own plan.

### 4.6 Relation to M-MIS-2 P4 (build the knob once)

M-MIS-2 P4's destination-loiter re-timer is the SAME knob pointed at the destination-side
loiter: today `ArrivalHoldPlanner.ComputeArrivalHold` REJECTS any destination with
post-arrival loiter cuts (`ArrivalHoldPlanner.cs:70-75`, the deferred L8 case) because a
destination-side cut breaks the entry-referenced hold's rigidity. With per-cycle k_N, the
destination loiter is RE-TIMED (k_N chosen so the deorbit lands at the recorded rotation
phase) instead of refused. The keepRevs API and the per-cycle schedule seam built here are
exactly what P4 consumes; P4 then only adds the destination-side constraint wiring.

## 5. Design B Tier 1: same-parent station alignment (`VesselOrbital`)

### 5.1 The constraint

New `ConstraintKind.VesselOrbital`. `PhaseConstraint` gains the anchor identity (the
anchor vessel PID + optional anchor recording id; `BodyName` stays the orbited body for
display). `PeriodSeconds` = T_station from the section-3 policy source;
`PhaseOffsetSeconds` = the recorded rendezvous UT minus UT0, as for existing kinds.

### 5.2 Extraction flip (D7)

`HasRendezvousWithinWindow` currently returns "reject" on the first vessel-anchored
Relative section. It becomes an EXTRACTOR for the supported shape and keeps rejecting the
rest:

Supported (extract `VesselOrbital`):
- Exactly ONE distinct vessel anchor across the included window. Several Relative sections
  anchored to the SAME vessel (approach, dock, undock, a later redock) collapse into ONE
  constraint at the FIRST rendezvous UT. This is correct, not lossy, by TIMELINE RIGIDITY:
  a replayed recording advances on its recorded clock, so the interval between the first
  rendezvous and any later same-vessel event is exactly as recorded; with the station's
  period unchanged (drift is 3.4's gate) the station's phase advance over that interval is
  also as recorded, so aligning the FIRST event aligns every later same-vessel event
  automatically - PROVIDED no loop-clock cuts land between them, which 4.3's cut-placement
  rule guarantees.
- The anchor resolves per section 3.2 (exists in the save).
- **Self-partition (measured correction, 2026-06-11 retest):** the dock merge pulls the
  foreign partner's segments INTO the tree, and the recorded anchoring is MUTUAL: the
  partner's sections anchor the mission's own craft (the BG recorder records the nearby
  partner relative to the ACTIVE vessel), while the craft's sections anchor the partner. Raw
  anchors are therefore partitioned against the mission's SELF launch line (the earliest
  member's pid + launch guid): a section whose anchor resolves to SELF is REATTRIBUTED to
  its owning member's vessel (the partner the rendezvous was with, at that section's UT); a
  foreign-anchored section is a direct target; both directions merge to one target keeping
  the FIRST rendezvous UT. A mission whose vessel-anchored sections are ALL intra-self pairs
  has no foreign target: no constraint, and NOT a reject (Support untouched).
- The anchor's orbit is CLOSED (elliptical), CLEARS the surface and the atmosphere
  (section 3.2's physical contract), and is around the SAME parent body the mission's
  constraint set already operates in (the LKO-resupply shape: pad Rotation(Kerbin) +
  VesselOrbital(station around Kerbin)).

- A vessel met on the ground is no anchor at all: it is taken out before this classification
  (`MissionPeriodicity.LeaveOutBases`, 2026-12-24, `docs/parsek-missions-design.md`).

Still rejected (fail closed, reason string preserved):
- Two or more DISTINCT vessel anchors in one window (multi-rendezvous tours).
- Cross-parent vessel anchors (station around the destination body): Tier 2.
- Unresolvable anchors (section 3.2 case 3) and non-closed anchor orbits.
- Anchors whose orbit INTERSECTS the surface or the atmosphere (section 3.2): the
  surface pseudo-orbit of a LANDED / SPLASHED / PRELAUNCH craft, an aircraft FLYING,
  an ascending SUB_ORBITAL rocket, and any orbit whose periapsis is inside the air.
  None is a phase reference, so the seam refuses it and the reject reason is the same
  "not in save / no closed orbit" string.

### 5.3 Solving and tolerance

The `VesselOrbital` constraint feeds the EXISTING machinery unchanged: dominant-constraint
lock, joint best-fit, and the zero-drift schedule (`TryBuildRelaunchSchedule`) with the pad
as the exact anchor and the station as an "other" constraint. Window frequency, honestly
stated: WITHOUT the knob the schedule has no free variable, so a pad window must land
within the station tolerance by luck. For a ~6 h sidereal day, a ~33 min LKO orbit, and the
1-degree default tolerance, roughly 0.5% of pad windows qualify - an aligned launch every
~150-200 pad windows, i.e. tens of Kerbin days. Correct and fail-closed, but far too rare
for a route. WITH the section-4 knob, k_N is the free variable and nearly every pad window
becomes alignable (per-cycle dead-time cost bounded by 4.3), and the recorded-loiter span
inflation disappears with the same stroke. This is why the knob is load-bearing for the
logistics profile rather than an optimization.

Tolerance: a station phase tolerance expressed in seconds,
`T_station * (StationPhaseToleranceDegrees / 360)`. It was 1 degree at design time (the window
frequency estimate above uses it) and is 3 degrees as built (about 20 s on LKO;
`MissionPeriodicity.StationPhaseToleranceDegrees`), which sustains several consecutive daily
windows instead of one. Without a station lock the approach does not follow the live station
in a loop (section 3.3): it replays at the recorded place, so at the tolerance edge the replayed
final approach can miss the live station visibly (up to tens of km on LKO; the dock's loop-clock
marker is unaffected). A locked station (5.5) uses its own, tighter tolerance, and since step 5
(#3156) its approach and dock are drawn against the live station (5.7,
`Missions/StationApproachPlanBuilder.cs`, `Ghost/LoopStationAnchor.cs`). Not a player setting;
revisit with the Loose/Tight pattern only if playtest needs it.

### 5.4 UI

- Period cell basis label: `"~2.1h (station window)"` when the dominant/locking constraint
  is `VesselOrbital`; `"varies"` zero-drift display unchanged; amber states for drifted
  (3.4) and unreachable-k (4.3). No new toggles or controls (4.4).

### 5.5 The live station lock (todo LOOPED-DOCK-LIVE-STATION, step 3)

The period-only rule above assumes the station sits where the recording left it after
whole live periods. Step 3 replaces that assumption with the live station's phase when the
live station still passes the recorded meeting point (`StationOrbitMatch` class `Match`);
a mission that meets two or more different vessels outside it leaves the unit exactly as
5.1 to 5.4 describe, and any other class builds no unit at all (step 6, section 5.8). `Missions/StationPhaseLock.cs` runs once per loop-unit build that has a live
geometry source (`IStationGeometrySource`), after the extraction, with one live read.

- **The lock.** The `VesselOrbital` constraint carries `LivePhaseBiasSeconds` (the match
  bias, `E - passUT` in (-T/2, T/2]), `StationLocked` and `StationToleranceSeconds`.
- **Tolerance (owner decision Q1).** `MissionPeriodicity.ComputeStationToleranceSeconds`:
  the smaller of the 3-degree bound `T * 3 / 360` and the leftover the approach's lead skew
  can absorb, `0.05 * lead / 1.55` (`LoopStationAnchor.MaxAbsorbableLeftoverSeconds`, the
  same limit the skew clamp reads, so an admitted leftover is never left to the hand-over;
  the lead is the contiguous in-space stretch of a mission vessel other than the station,
  on the station's body, ending at the meeting instant, capped at one station period and
  cut at the docking member's own window start, where the approach's ramp is cut too,
  `StationPhaseLock.ClipLeadToCarrierWindow`), floored at 1 s. No lead found leaves the
  3-degree bound.
- **A second source: the Dock branch point.** A mission whose only evidence of the station
  is a foreign Dock branch point (an Absolute approach such as `bdock-recorded`, an old
  recording, owner decision Q3) gets the same locked constraint from it: period from the
  live vessel, offset = dock UT - UT0, when the station orbits the launch body or a body the
  mission enters. A dock is foreign when no recording of the tree claims its target (the
  same-tree claim: the mission's own launch line and its other own vessels) and no debris
  recording of the tree that existed before the dock carries the target pid with a launch
  guid that does not conclusively differ (debris never claims a dock, so such a dock is
  ambiguous and fails closed). A relative section and a dock naming the same vessel give
  ONE constraint. Two or more different vessels (two foreign dock targets, or a dock target
  other than the relative section's station) lock nothing: the lock reads no live station
  and leaves the extraction as today's (`MultipleStations`). Today's extraction sees no Dock
  branch point, so such a mission phase-locks today on its other constraints; rejecting it
  here would turn it into a free loop whatever the stations do. The relative-section
  multi-rendezvous rule of 5.2 is unchanged.
- **One station, two identities (LSD-1).** "The same vessel" is decided by identity, not by
  pid: two anchors (or a relative-section station and a dock target) are one vessel when
  they share a pid whose guids do not conclusively differ, or when their guids are joined by
  an identity link row (`MissionPeriodicity.IsSameAnchorIdentity`, read by the extraction's
  merge and by `StationPhaseLock`'s foreign-dock check). An undock re-keys the station piece
  it leaves behind (fresh pid and guid, a link row to the station's guid), and the dock merge
  reattributes the piece's self-anchored section to that new identity, so without the link a
  tree that docked and undocked read as two rendezvous. The merge keeps the earliest
  rendezvous's identity (the vessel the mission first met); the live lookup follows the link
  to the piece. Two vessels with no link stay two (multi-rendezvous, `MultipleStations`).
- **Scoring.** The schedule pins the anchor at `UT0 - bias_anchor + k * P_anchor` and
  scores constraint j at `CircularPhaseError(k * P_anchor [+ d * T_park] + bias_j -
  bias_anchor, P_j)`. With every relative bias 0 the bias lists are null and the scored
  expression is the one above, bit for bit.
- **No bounded-best for the station.** A launch that misses the station tolerance is never
  scheduled; the other constraints (the pad, a moon) keep today's rule, so inside a window
  the scan takes the first launch where every constraint passes, else the bounded-best over
  the launches whose station is within tolerance. When the look-ahead window holds no such
  launch the schedule is pending ("no launch scheduled yet", the T- cell reads "not
  aligned"); the scan resumes from the window end as the queried UT moves, one whole window
  per call while the scan start is below one window past the queried UT. Windows are whole
  and aligned to the search start, so the launch it finds does not depend on the chunking
  (the rolling horizon). A station that is the schedule's anchor is pinned exactly, so its
  scan is today's. The unit parks at the scanned-to UT while nothing is scheduled.
- **Commitment (LSD-2).** The unit is re-derived from scratch on every rebuild, and the
  first-fit search can change its pick on a small re-read of the station (a packed versus a
  loaded reading): an earlier window that a re-read now admits would move the launch earlier,
  possibly into the past, a smaller rev shift at the same k changes the cycle's content, and
  a bounded-best pick can move either way. So each build publishes the launches its schedule
  resolved (launch UT and rev shift d, `StationLaunchCommitment`, per mission, with the
  relaunch spacing they were resolved under), and the next build keeps them in order, each
  while it lies on the new schedule's anchor grid at or after the search start and the
  locked station is within its tolerance at that (k, d) under the new reading (the strict
  search's own admissibility rule; the other constraints are scored as the search scores
  them, so a bounded-best launch stays one). The first one that is not is released with every
  later one (each was spaced from the one before it), and the search runs from there. A
  changed relaunch spacing (the player's loop period, a changed span) does not use the
  commitment at all. One Verbose `station lock window: ... kept (committed by the previous
  build)` line for a kept launch, `station lock commitment released: launch#i launchUT=...
  d=...: <why>` for a release, `station lock commitment not used: ... relaunch spacing
  changed` for a spacing change. Every scenario load clears it
  (`StationLaunchCommitment.ResetForLoad`), since a load starts another timeline, and the first build after it takes
  up what the save has (`LOOP_RUNS`, `MissionLoopUnitBuilder.SaveRuns`). A launch is
  never kept outside the station tolerance: a station that really moved in phase moves the
  launch (off its orbit it is read as recorded by a loop, 5.8, and holds a route, 5.9). With the first-fit search a launch still
  admitted by every constraint can only move EARLIER on a re-read (or take another rev shift
  at the same k), never later; a launch that moves later was released.
- **Leftover.** Each scheduled launch stores the station's signed leftover in (-T/2, T/2]
  seconds (positive: the ghost reaches the meeting point after the live station passed
  it), what step 5's approach skew must absorb.
- **Arrival hold.** The station hold of section 6 aligns to the recorded arrival less the
  locked bias (`ArrivalHoldPlanner.StationHoldReferenceUT`); still a hold on the station's
  own period, never a per-leg Lambert.
- **Rebuild signature.** `SL:<pid>=<class>@<bias to 0.1 s>` for an on-rails station
  (`StationLockMemo`, cached on its exact elements), `live` for a loaded one (its elements
  move with physics every frame), `G` gone, `nm` no meeting point, `-` no station.
- **A forward jump keeps the station's phase (LSD-2).** `TimeJumpManager.ExecuteForwardJump`
  (the loop's fast-forward to a launch, the Missions "Warp to...") puts loaded vessels on
  rails, moves the clock and takes them off rails in one frame. With no FixedUpdate between,
  a loaded vessel unpacked at its pre-jump position and velocity (`GoOffRails` and
  `Part.ResumeVelocity` read `orbit.GetVel()`, decompiled) and re-derived its orbit from them
  at the new UT, its phase set back by the jumped time modulo the period: the LSD-2 station
  read `bias=-148.39s` after a jump of about 56071 s, from the loop start at 8953.09 to about
  15 s before the launch (56071 mod 1997.25 is about 148 s), which moved the launch the jump had targeted (k=3 d=9 at
  65039.35) to the next window (k=4 d=2 at 86588.77). The jump now places, between the clock
  move and any unpack, every vessel it put on rails whose current conic provably holds through
  the target UT (`TimeJumpManager.DecideForwardJumpPlacement`, pure): OrbitDriver UPDATE mode
  (a landed or splashed vessel is IDLE); elliptic with the apoapsis inside the reference body's
  sphere of influence; periapsis above the atmosphere (airless: the surface); no rotating
  reference frame active, and, for the active vessel, a periapsis above its body's
  rotating-frame threshold (`inverseRotThresholdAltitude`, 100 km on Kerbin); and no possible
  encounter, proven either by the orbit's radius range [PeR, ApR] missing every moon's
  sphere-of-influence band [moon PeR - SOI, moon ApR + SOI] (a moon on its fixed conic can then
  never come within its SOI of the vessel, at any UT), or by the vessel's own computed patch
  reaching the target UT; a computed patch that ends in an encounter, escape or impact before
  the target refuses. The rotating frame is excluded because `Planetarium.Zup` follows the
  clock there only at the next `CelestialBody.CBUpdate` (decompiled: `InverseRotAngle =
  (rotationAngle - directRotAngle) % 360`), so a placement in the jump frame would read a stale
  frame; stock's own orbit set clears the rotating frame first (`PrepForOrbitSet`'s
  `clearInverseRotation`), which a jump cannot do without changing the frame of every vessel
  it keeps. The patch fields are not enough on their own: stock attaches a patched conic
  solver to the active vessel only (`Vessel.MakeActive` -> `AttachPatchedConicsSolver`, and
  only once patched conics are unlocked), so a non-active station has no computed patch, and a
  FINAL patch proves one period only (`EndUT = StartUT + period`). The placement is stock's
  `OrbitDriver.updateFromParameters` (not `UpdateOrbit`, whose dominant-body check reads body
  positions the jump frame has not moved yet). Then the jump follows stock's teleport tail,
  `FlightGlobals.PostOrbitSet` (decompiled): `updateFromParameters()`, `CollisionEnhancer.bypass
  = true`, `FloatingOrigin.SetOffset(ActiveVessel.transform.position)` while everything is
  packed, `OrbitPhysicsManager.CheckReferenceFrame()`, `OrbitPhysicsManager.HoldVesselUnpack(10)`,
  then `IgnoreGForces(20)` / `IgnoreSpeed(20)` on each placed vessel (the SOI-changed event of
  `PostOrbitSet` never applies: the gate keeps the body). A placed vessel is not taken off
  rails by the jump: stock's `OrbitPhysicsManager.LateUpdate` unpacks it once the hold expires
  and it is in range of the active vessel, near the moved origin, so no part is unpacked up to
  twice the semi-major axis from the origin and rounded to float spacing. A kept vessel goes
  off rails at once, as before, ahead of the origin step (`ForwardJumpStepsAfterPlacement`,
  pure, pins the order); while the active vessel stays packed, the Krakensbane frame is zeroed
  first (`Krakensbane.ResetVelocityFrame(false)`), since `Part.ResumeVelocity` subtracts the
  frame velocity and the next `Krakensbane.FixedUpdate` zeroes it without moving unpacked
  vessels while the active one is packed (a kept vessel would lose about 2.1 km/s in low
  Kerbin orbit); with nothing placed the jump is exactly as before. One Verbose line per
  vessel (`Forward jump: placed pid=...` or `kept pid=... reason=...`), one summary, the origin
  and hold lines. A loaded station's token carries no bias, so that re-phase showed only at the
  next pack (the warp), not at the jump. Open: the timing change (a placed vessel unpacks about
  10 physics ticks after the jump instead of in its frame) is unit-tested by its step order
  only. In a rotating frame (under 100 km on Kerbin), or for an active vessel whose periapsis
  is under the threshold, a vessel whose orbit holds stays on rails under the same hold and
  stock places it from its orbit at its first fixed update (`PlaceAtFirstFixedUpdate`), and so
  does a vessel already on rails before the jump; taking it off rails in the jump frame turned
  its orbit with the body (todo FORWARD-JUMP-ROTATING-FRAME-TURNS-KEPT-ORBITS).
- **A lone station (owner ruling Q6, 2026-12-19; lock plan
  `docs/dev/plans/plan-route-destination-lock.md` step 2a).** A looped mission that starts in
  orbit and meets one station has the locked station as its only constraint (no pad, no moon).
  The zero-drift schedule needs two constraints, so such a mission used to loop on the
  station-period lattice with no schedule. It now builds the lone station schedule
  (`MissionPeriodicity.TryBuildLoneStationSchedule`, reached from `TryBuildRelaunchSchedule`
  by its `loneStation` flag before the two-constraint guard): the station is the only pinned
  anchor, launches at `UT0 - bias + k * T_station`, leftover 0 at every launch, never pending,
  the commitment kept as above. A run flies at the station's first window at or after it comes
  due (the previous launch plus the relaunch spacing, or the floor), never later (owner ruling
  R-1: no wait past that window). `MissionLoopUnitBuilder.ShouldBuildLoneStationSchedule` sets
  the flag for every mission but a supply route's backing mission (id suffix `-backing`):
  a route's cursors count the station-period lattice, so a route keeps it until the route
  ladder (lock plan step 2b), with one Verbose `lone station <pid>: a supply route keeps the
  station-period cadence` line. One Info line per mission and station, rate-limited:
  `MissionLoopUnit: mission='<name>' tree=<id> lone station schedule: station=<pid>
  period=<s>s bias=<s>s spacing=<s>s firstLaunch=<ut> leftover=<s>s source=<dock|relative>`.
  The timing equals the lattice's whenever the relaunch spacing is under one station period
  (both launch on every station pass); what the schedule adds is the measured leftover, the
  commitment and the schedule's own pending, warp and drift readings. Unlike every other
  schedule it has no `MaxScheduleSteps` cap: its launches are uniform, so it caches only the
  build's prefix (the first launch and the launches kept from the previous build) and resolves
  every later launch in closed form, byte-identical to the cached walk inside the old 8192
  launches and still launching past them (a cached schedule parked after about 1.7 Kerbin years
  at one launch per lap in low Kerbin orbit).
- **What it does not change.** Missions with no station, whose station does not match, or
  that meet two or more different vessels outside them, build exactly as before; the
  Missions window's display extraction (basis label, drift amber) has no live source and
  does not see a dock-sourced constraint (for the two-vessel shape it and the unit agree).

### 5.6 Looped docking to another mission's live station: owner decisions (2026-12-10)

**Replaced for loops by the owner on 2026-12-24 (11:08, 11:16 and 11:17Z):** the pause of Q2 (built, 5.8), and
"docks and disappears" of Q4 (the ship is shown again when it undocks; built). A loop is timed to the real station and docks with it while that one still flies where the
recording left it; when it was moved or is gone the loop goes on with a ghost of the station, without a wait, a stop or a message. Near the
station the ship is drawn relative to it coming, docked and going, and then flies on to its end (built: docked, it stands on the station's port up to its undock; going, it is drawn beside it; `parsek-ghost-trajectory-rendering-design.md` 7.10.1). A supply route keeps the hold (5.9): it
needs the real station, because the cargo has to arrive there. The rule and its cases: "Ghosts for loops, real ships for routes" in
`route-and-loop-rules.md`. What follows are the decisions of 2026-12-10.

The owner's request of 2026-12-10 (todo LOOPED-DOCK-LIVE-STATION): a looped launch that docks
with a station launched by another mission launches when the live station and the launch site
line up as recorded, the way a moon mission waits for its moon. Decided:

- **Q1, a loose line-up.** About 20 s of station phase is close enough; a launch every day or two
  is acceptable. As built: the locked tolerance of 5.5.
- **Q2, pause and resume.** A loop whose station no longer matches pauses, and resumes by itself
  when the station matches again.
- **Q3, old recordings.** Recordings made before this work get the timing fix only (the Dock
  branch point source of 5.5); nothing is re-recorded.
- **Q4, the docked ship.** The looped ship docks and disappears; staying docked or flying home is
  later work.
- **Q5 and its amendment are replaced (owner ruling 2026-12-29):** a station is in place while it passes
  the meeting point within what a push of 5 m/s, or 5% of its speed, can do there, in metres and in m/s
  (`StationOrbitMatch.ReachOfAPush`, `MostPushMetersPerSecond`, `MostPushShare`): about 6 km and 15 m/s in low
  Kerbin orbit. Farther off it is in place while the ship's last coast reaches it (`StationReach`, 2026-12-30). The rule and its reasons: `route-and-loop-rules.md`, "When a station counts as moved". The two
  points below say what stood until then; how the velocities are read has not changed, and the 0.4 m/s
  (`StationMoveToleranceDeltaV`) is left for the limits of a turned launch.
- **Q5, how far the station may move (until 2026-12-29).** The limit is orbit-scaled, not a flat distance: the miss
  at the meeting point that a worst-direction impulse of about 0.4 m/s can make
  (`StationOrbitMatch.StationMoveToleranceDeltaV`, `ComputeMoveLimitMeters`), about 500 m in low
  Kerbin orbit and more around the Mun. A phase shift alone never counts as moved (it is the
  bias). A station moved to a new orbit (miss above the limit, class `Moved`) holds a supply
  route (5.9); a loop flies on to the recorded one (5.8).
- **Q5 amended, the speed at the meeting point** (owner ruling 2026-12-12, fable review E1). A
  station that burned AT the meeting point still passes it, so the miss alone cannot see it.
  Where the live orbit passes nearest the meeting point (the pass instant of 5.5), its velocity
  is compared with the recorded station's velocity at the meeting instant, and a difference
  above the speed limit is class `Moved` too (`StationOrbitMatchResult.SpeedDeltaMetersPerSecond`,
  `MovedBySpeed`). The speed limit is its own constant,
  `StationOrbitMatch.StationMoveToleranceSpeedMetersPerSecond` = **2 m/s** (owner ruling
  2026-12-12 by card, over the distance limit's 0.4 m/s). Why 2 m/s: an undock
  push or a docking contact is ordinary play and moves a station about 1 m/s (the LSD-1 host's
  station took 1.26 m/s from the undock after its recorded dock and would read Moved under
  0.4 m/s), while a real burn is tens of m/s. The distance limit keeps the 0.4 m/s impulse
  (`StationMoveToleranceDeltaV`); a far-side burn small enough to keep the path inside it
  changes the speed at the meeting point by about 3 times its size, under 2 m/s. A phase shift
  keeps the speed difference near zero (the nearest point of the same orbit is the meeting
  point, at the same velocity). The recorded velocity is the STATION's, in the stored frame of
  the meeting point (`StationMeetingPoint.InertialVelocity`, `VelocitySource`), never the
  docking ship's (at contact it still closes on the station). Every sample-based velocity is
  read by `StationMeetingPointMath.TryRobustSampleVelocity`: up to 8 samples of the station
  spread over at most 10 s around the instant (the section's own first and last samples left
  out while two others remain: the recorder writes them a physics frame off their UT, todo
  ROUTE-STATION-SPEED-CHECK-FALSE-MOVED), one reading per pair (`TryCoastingVelocity`: the
  chord less the point-mass gravity and its rate of change, carried to the instant on its
  conic), the reading closest to the others kept when at least half agree within 1 m/s, and
  the mean of those weighted by span squared; with no agreement there is no velocity. A
  Relative section gives the reconstructed station's samples around the meeting sample; a Dock
  branch point gives the docked stack's coasting samples (or checkpoint conic) in the 10 s
  after the dock, carried back to the dock UT (`TryStationVelocityAfterDock`; the stack moves
  with the station, the docking ship's share of the closing speed being its mass fraction),
  else a recording of the station itself from another tree around the dock UT
  (`TryStationVelocityAround`), else none. A section that does not coast (`ExoPropulsive`)
  gives none. With no velocity the distance alone decides. Fixture readings: LSD-2
  (`bdock-recorded`) dock source 0.087 m/s from the docked stack (the docking
  ship's own velocity read 0.93 m/s); LSD-1 (`bdock-relative-recorded`) relative source
  1.255 m/s (the undock push), dock source 0.152 m/s from the docked stack; all Match. On
  `interbody-route-recorded` (no station moved) the Mun Depot reads 0.03 m/s and the Duna
  depot 0.56 m/s; the single-pair reading before the robust read gave 38.8 and about 67 m/s.

Built: step 1 (the meeting-point measurement), step 2 (the live orbit match,
`StationMeetingPoint` / `StationOrbitMatch`), step 3 (the live timing lock, 5.5), step 4 (the
recorder's foreign live anchor), step 5 (the loop replay handed over to the live station,
5.7), step 6 (the cancel and resume wired into the unit build, 5.8, where Q2 and the
`Moved` cancel act) and step 7 (the Logistics read side, 5.9).

### 5.7 The live station approach and dock (step 5)

Step 5 spends the leftover of section 5.5 on the approach and draws the final against the
live station. The player-facing rule, the stretches, the decompile facts and the dock end
rule are in `docs/parsek-ghost-trajectory-rendering-design.md` section 7.10.1; this
section records only how it hangs off the station lock.

- **Plan.** `StationApproachPlanBuilder` builds one plan per station-locked unit at the
  unit build, on the first dock with a foreign locked station, else the first dock with that
  station in the flight's own tree: `LiveApproach` when the carrier's recording has a run of Relative sections
  anchored to the locked station that reaches the dock (the recorder cuts one approach into
  pieces at a burn; the meeting is the run's first start, `FindApproachRun`; the dock and the
  sections match the station by the lock's own link-aware rule); else `LiveApproach` with a
  re-anchored run when the carrier's last Relative run to the dock is anchored to another
  vessel and the recording has the station's pose on that anchor at the dock (a supply
  route's tug that flew from Station A to Station B; rendering design 7.10.1, "re-anchored
  approach"); else `LiveApproach` turned round, when the station's own recording holds it
  relative to the ship up to the dock (`StationApproachInversion`, 2026-12-25; the same section,
  "Approach recorded the wrong way round"); `TimingOnly` when it has none of these or when the
  guids show a different launch of the station. No plan for a unit with no station lock.
- **Skew.** The carrier's playback clock is skewed by up to 0.05 s per second (the
  schedule's admissible rate, `MissionPeriodicity.MaxApproachSkewRate`) across the lead
  stretch before the approach (the station lock's lead stretch, at most one station
  period, started no earlier than the carrier's window), so the ghost arrives at the live
  station's phase; what the rate cannot absorb is left to the hand-over blend.
- **The knob's extra parking revs (LSD-1 / LSD-2 flights of 2026-12-11).** A station-locked
  launch whose rev shift d is positive keeps d more parking revs than the recording: the loop
  clock plays the recording's last parking rev d more times, so from that rev on it runs
  d * T_park behind `launch + (recorded UT - span start)` (LSD-2: d=9, 17242.73 s; LSD-1:
  d=3, 5747.62 s). That is the wait the schedule chose: the leftover is scored at
  `k * P_anchor + d * T_park + bias`, and over the fixtures the station's phase against the
  skewed ghost at the dock is 0.00 s (LSD-2) and within 0.06 s at the meeting (LSD-1). The
  approach reads the launch's own timeline (`GhostPlaybackLogic.LoopApproachTimeline`, rendering
  design 7.10.1),
  so it runs once per cycle on the pass that meets the station, not once per wrapped rev.
  Every lane or tool that predicts a looped dock instant adds `d * T_park` for a plan instant
  at or after the wrapped rev's start. A route between two orbiting stations flies extra laps
  the same way (rung 2 of its station ladder, `parsek-logistics-supply-routes-design.md` 7.2):
  each launch carries its own lap count, so the span end and the dock move by `laps * lap` for
  that run alone.
- **Rebuilds keep the approach.** `SetLoopUnits` with a new unit set keeps each carrier's
  stretch runtime when the new set's plan for that carrier draws the same approach
  (`LoopStationApproachPlan.IsSameApproach`: the recorded values to the microsecond, the ramp
  start, which reads one lap of the live station, to 1 percent of the lead), and drops the rest;
  a kept runtime whose cycle
  launch moved resets at the next frame (`StationApproachRuntime.IsCycleOf`). A rebuild
  mid-hand-over therefore keeps the stretch, the dock line, a station lost this cycle and the
  seam witness.
- **End.** From the dock to its undock the looped ship stands on the station's port in flight (5.6; a timing-only ship disappears); the docked pair and the station's own pieces
  are hidden while the live station exists and drawn as before when it does not (owner
  decision). The ship is drawn again from its undock on, for loops and routes alike.
  A timing-only ship that reaches the dock early is hidden there only while the live
  station exists. A watch on the docking ship ends at the dock: a member the rule hides
  is not live for the watch hand-off or the end of the watched line, so the camera takes
  the ordinary end hold (the ship undrawn, the camera where it was last drawn) and the
  watch's post-hold step, instead of moving to a hidden merged ship.
- **Station lost.** A station that vanishes mid-cycle ends the live drawing for that cycle
  (`station lost mid-cycle:`) and the body-fixed shadow takes over.
- **Finding the live station.** The lock of 5.5 (`FlightGlobalsBodyInfo.ReadStationOrbit`
  and `TryGetVesselOrbit`) and the approach (the flight positioner's live lookup) share one
  rule, `LiveStationIdentity` (`Core/`, pure over a live vessel set) behind
  `LiveStationVessels.Find` (`Ghost/`, the `FlightGlobals.Vessels` scan, ghost map vessels and
  the drone skipped). In order of preference: the live vessel carrying the recorded launch
  guid, on any pid; else one whose guid continues the recorded guid through an identity link
  row, either direction (`VesselLaunchIdentity.GuidsPositivelySameIdentity`; an undock
  returns the station under a fresh pid and guid and writes an `UndockReturn` row); else the
  recorded pid when a guid is unknown on one side; else the vessel that carries the part which
  was the station's root when a dock put it into a ship that kept its own id
  (`VesselLaunchIdentity.RootPartsOfDocked`, the `DOCK_ABSORB` rows, a part flightID; the
  reading keeps the station's guid and its attitude, and the approach measures from that part).
  A pid whose guid conclusively differs with
  no link is another launch, and `StationOrbitMatch.Classify` reads the guids with the links
  variant (`GuidsConclusivelyDifferAllowingLinks`). An all-zero guid is unknown on both
  paths (`VesselLaunchIdentity.KnownGuidOrNull`). The rule that found the station is logged
  once per change (`Live station identity: rule=Guid|Link|Pid|Part|None`). Cost: each call site
  keeps a `LiveStationIdentityCache` keyed by the recorded (pid, guid) (capacity 1024, least
  recently used half evicted past it; an identity re-created after an eviction logs its first
  outcome at Verbose), because the per-frame loop signature probes every anchor of every
  looping mission and route through the shared `FlightGlobalsBodyInfo`. An identity reads the
  guids joined to its recorded guid once per link-row version (`VesselLaunchIdentity.JoinedGuidsRule`,
  never while there are no rows, never when a live vessel carries the recorded guid), so the
  scan of the live vessels is Guid compares and allocates nothing.

### 5.8 A loop flies to its stations as its flight knows them

Owner ruling 2026-12-24 (it replaces the stop of step 6, owner rulings V and Q2 of 2026-12-10,
which built no unit while the station was off its orbit and said so on screen):

> a mission can be continued by moving the vessel when it becomes real at the tip of the
> recordings; a station with which a mission interacted is made a ghost up to its recording tip;
> so a loop always works with ghosts, not real vessels, which means that loops by definition
> don't have to wait; routes on the other hand - they're sending ghosts to vessels which can be
> real; this is by design, so the player can actually use the resources delivered at any time

**Why the two differ.** A recorded station is a ghost until the end of its recordings; there the
real vessel takes over, and what the player does with it from then on is a new part of its
story. A loop replays the old part. Nothing that happens after the recordings can make that
replay wrong, so nothing the player does to the real station may stop it, delay it or announce
anything. A supply route is not a replay of its station: its ship is a ghost, but the station it
fills is the real one, whose tanks the player uses, so the route has to go where that station is
and waits while it is somewhere else (5.9).

**The one question a loop asks the real station**: is it still on the orbit its recording left
it on (`StationOrbitMatch.Classify`, class Match, the limits of Q5)? Routes ask the same. The orbit at
the meeting is compared first; a station off that one is compared with the last orbit the repeated
pieces of the flight hold of it (`StationLeftOrbit`, at the end of the repeated part or 60 s after the
undock): the station's own piece, or the docked pair when it has none. So a push by the recorded
flight is part of the flight, and a later Fly in the same tree is the player's own.

| The real station | The loop is timed by | At the dock |
|---|---|---|
| on that orbit (a phase shift included) | the real one: it is the continuation of its own ghost | the ship closes in on the real one and docks with it (5.7); the recorded one is not drawn beside it |
| moved, landed, round another body, gone, or not readable | the recorded orbit, its phase carried on from the recording | recorded ghosts alone: no live approach, and the station's own recorded pieces and the docked pair are drawn |

- **The seam** is `Missions/StationsAsFlown.cs`, handed to the unit builder in place of the live
  source when `LaunchSettings.ReadsStationsAsFlown` is on (every loop, no route). It is the one
  place a loop's build reads a live station; whatever comes after it (the periodicity
  extraction, the lock, the start station, the way on to a third one, the ground launch, the
  approach plans) reads the station as the flight knows it and has no rule of its own.
- **The recorded orbit** is the latest one the recordings hold of the station (the one a
  recording ends on, or a coast in it) that passes every meeting the loop is timed by. An
  untouched real station is on that very orbit, so moving it moves no launch: the launch times
  of the committed station flights are the same to 0.1 s before and after
  (`StationsAsFlownTests`). What a later flight recorded of the station somewhere else does not
  pass the meetings and is not read. A station with no recorded orbit is put on the orbit
  through its recorded place and velocity at the meeting; with neither, the loop is not timed by
  it and flies on.
- **The ship arrives where the station is** (loops and routes): a launch fits its station within some
  seconds, and a turned launch or a pushed station leaves a gap of up to many km. The coast before the
  approach is aimed anew for each launch so that it ends beside the station of that second, and the
  braking burn and the approach move along with it (`StationApproachCoast`, drawn through
  `IAimedLaunch` like an aimed trip to a moon). It changes the ship's speed by at most 100 m/s, all
  aimed coasts together; with no coast, or beyond that, the ship slides over in the 5 minutes before the dock
  (30 m/s at most where time allows). At every dock of the flight since 2026-12-30.
- **The ship leaves from where the station is** (loops and routes; todo LOOP-LEAVES-A-STRETCHED-STATION-ACROSS):
  the same run backwards. A station on a slightly stretched or tilted orbit stands some km beside its place on
  the turned recording, and the seconds recorded beside it are too few to slide over. The first coast after the
  undock is aimed so that it starts at the real station and ends on the ship's own path
  (`StationLeaveCoast`, at most 100 m/s over up to four coasts); the seconds before it, and a burn, move along
  with the station. Where no coast joins the flown path the ship slides back to it (2026-12-30). When the flight ends on that coast it is flown on from the station, at no cost.
  - A recording that ends beside the station (the player switched away and flew the ship on later) has no coast of its
    own to aim: the ship's next recordings are read on behind it, eight at the most, and the gap between two is flown
    too (`BesideStationPaths.TryReadPathOn`, 2027-01-01).
  - It is put last on whatever path the launch has (as recorded, aimed at a moon or a station, a re-aimed
    window; only the way over to a new path after a push, `PathCrossOver`, goes on top), by `GhostPlaybackLogic.LeaveOf`: the flight scene through `SubstituteLeaves`, the map through
    `ResolveEffectiveMapOrbitSegments` and `DrawnRecording`. A new reader of a launch's path takes it from one of these.
  - It moves no clock: launches, waits, docks and landings are those without it, and it joins the path at least
    a second before the next wait, because a ship that waits goes round on the orbit it is on.
  - The station is looked at again until the undock. From there on the launch keeps its coast, also when the loop
    is built anew (`StationsLeft`, dropped on a load from the main menu).
  - Also on flights whose launches are searched for and have a path each (tours, long waits in orbit; 2026-12-31): such a path
    begins where the station was when the launch was found. None for a station round the Sun: the launch is aimed at that one itself. A slide ends before the ship leaves the body the station goes round.
  - Without it (too dear, no coast, overlapping ships) `StationLeaveBlend` takes the ship over to its own path beside the
    station, as before. Whether the ship is at the real station is asked of the dock that the stretch beside it belongs to
    (`LoopUnitSet.DockOfStretch`), since a flight may come to one station twice.
- **A vessel the flight brought along** and parted from on the way to another body (the ship a lander
  comes back to) is no station once the real one is gone or elsewhere: the loop replays it on the
  ship's own clock and turns it with the ship, so nothing waits for it and a landing after or before
  the meeting keeps its aimed way in (`StationsAsFlown.CameAlong`, `LandingCompanionTests`; log
  `it came along with the ship: nothing to wait for`).
- **Each station is judged alone**: with A moved and B in place the ship leaves the recorded A
  and docks with the real B. A mission that only meets one station is judged by the one meeting
  the lock times it by (`JudgeBy`), a flight between stations by all of its meetings.
- **Moved past where a path aimed once leads** (2026-12-31): between planets and on a tour nothing aims the last coast of a
  launch again, so a loop whose station is more than 1 km from its place by the end of the run finishes that run and docks
  with the recorded one (`LeftBehindByAStation`; the pushes since the launch are added up, `LoopRun.StationsAtLaunch`).
- **Moved during a run**: the next build marks the station as recorded, on the same launches, so
  the run goes on where it is; only its dock is now drawn with ghosts. A station that was on its
  orbit but out of step with the recording (moved along it) timed the loop where it really was;
  when it then leaves that orbit the launches do change, and the run in the air is finished on
  the clock it was started with (`MissionLoopUnitBuilder.FinishesItsRun`). What it flew is kept
  for the session alone: a load in the middle of exactly such a run forgets it and the ship
  moves to the new clock once.
  A supply route between moons, or one that turns its path at each dock, keeps its launches and its cursors and
  draws the ship under way on the path it left on, until its next dock (`MissionLoopUnitBuilder.KeepsShipOnItsWay`),
  for the session alone as well. Docked, the ship is drawn by the stations as they are now.
- **Ghosts recorded beside the station** are placed beside the recorded one while it is read as
  recorded (`LoopUnitSet.IsStationAsRecorded`, asked by
  `ParsekFlight.TryResolveLiveLaunchMatchedAnchorPoseForResolver`), never beside the moved real
  one. The real station keeps being drawn by the game wherever it is, as any real vessel is.
- **The rebuild signature** holds `pid=Match[@bias]` for a station in place and `pid=R` for one
  read as recorded, wherever it is, so a moved station that moves on builds nothing again.
- **Nothing is stored and nothing is said**: no save key, no screen message, no hover reason. The
  log has one line per station and state (`Station of a loop: ... inPlace=true|false class=...
  -> the loop flies to the real one | to the recorded one (from=recording|meeting sma=...
  epoch=...)`), and the approach plan reads `mode=Recorded`.

### 5.9 A supply route to a station off its orbit (step 7)

A supply route's backing mission (`RouteBackingMission.BuildMission`, id `<route>-backing`)
gets the same station lock as a mission (5.5, dock-sourced or relative-section sourced), and
reads the live station (`LaunchSettings.ReadsStationsAsFlown` is off for it):
`StationLoopCancel.ObserveRouteBacking` keeps the verdict (not matched, class, miss in 100 m, station pid / guid / name; a meeting on
the ground is never not matched) in a runtime map, cleared on every load. The backing mission
keeps its unit: it is the route's delivery clock, and the clock has to consume every
dock crossing while the station is away as a held run. A dropped unit would leave those
crossings unconsumed, and the first unit after the resume would fire a delivery for an owed
crossing with no ghost; the route's countdown and its hold reason need the unit too.

The Logistics module reads the reading (`Logistics/RouteStationOrbitGate.cs`, Logistics ->
Missions, never the reverse) and does no orbit math. When the reading says not matched and its
station is one of the route's orbital stops (same pid with a guid that does not conclusively
differ, links allowed, or the same identity through a link row), the per-crossing eligibility
check answers the existing `EndpointLost` kind with the detail
`stop-<i>-endpoint-station-off-orbit:<Class>`, with `:speed` appended for a Moved by the speed
check alone: no dispatch, no debit, no delivery, one `RouteHeld` row per hold episode and
reason (the cause, never the miss, so a station drifting further writes nothing new), no
`RouteEndpointLost` row and no status change. The ghost driver selector leaves the route out of
the render union, and the Logistics Status cell names the cause from the moment the reading
says so (owner request 2026-12-12): "station moved off its orbit" (hover: "destination station
was moved off the orbit this route was recorded to - deliveries resume when it is back on it"),
"station at a different speed" ("destination station now passes the docking point at a
different speed - deliveries resume when it is back on its recorded orbit"), "station orbits
another body", "station not in a stable orbit" and "station gone" ("destination station is gone
- the route cannot deliver without it"); a detail whose cause does not parse (another build's
word) keeps the generic "station off its recorded orbit". A base on the ground that was driven away
(class `LeftItsPlace`, logistics design 7.2) reads "base moved from its place" and says "<base> was
moved away from its place on this route. Put it back within 100 m of it to resume deliveries.", then
"<base> is back in its place.". The route also posts one screen
message at its transition into the hold and one out of it, at most one per route every 10 real
seconds (a transition inside that window is logged as suppressed and never posted later)
(`StationLoopCancel.ObserveRouteHold`, called by the route tick right after the unit resolves
through `RouteStationOrbitGate.ObserveHold`, which alone knows whether the station is one of
the route's stops): "Supply route <route> paused: <station> was moved off the orbit the route
was recorded to. Put it back to resume deliveries." (the other causes as in the hold clause,
with ". Put it back on its recorded orbit to resume deliveries.", Gone with ". The route cannot
deliver without it.") and "Supply route <route> resumed: <station> is back on its recorded
orbit.". The paused message, the Status hover and the route's details name the orbit the route expects the
station on, the last two also the one it is on (owner, 2027-01-01; `StationOrbitShape`, the rule in
logistics design 7.2, "The limits and the messages of the station holds"). The first tick after a load, or after the route stopped running (paused, broken), seeds
without a message (`ForgetRouteHold`); a route never held never posts; a change of cause while
held posts nothing. Logs: `Station route hold seeded:`, `Station route hold screen message:` /
`... suppressed`, `Station route hold reading changed:`, `Station route hold memory dropped:`. The route runs again at the first crossing after the station matches (Q2). The route clock
resolves its unit, and so re-reads the station, before it checks a crossing, so the check reads
a current verdict; the selector reads the last build's verdict, so right after a load the ghost
can show for the one frame before the first build. Timing is unchanged by step 7: the lock of
5.5 already applies to a backing mission. A route that STARTS docked at an orbital station (a
Stop start, or an older mid-tree docked origin; owner ruling 2026-12-12) is held the same way for
that start station: the backing mission's build also reads it at the route's recorded undock
(`StationOriginLock`: the tree's Undock branch point within 1 s of `RecordedOriginUndockUT`,
position from the docked stack, velocity from the station piece after the undock, else the
stack), kept apart from the destination reading, and the gate answers detail
`origin-endpoint-station-off-orbit:<Class>` (checked before the stops'), with the same text and
messages naming the start station. Not covered: the route candidate list (a candidate has no
backing mission, so no reading).

## 6. Design B Tier 2: cross-parent station (destination-orbit rendezvous)

The shipped per-loop arrival hold already aligns ONE destination phase by inserting
loop-clock dead time at the heliocentric-to-capture boundary: `ComputeArrivalHold` aligns
the destination ROTATION (T_rot) for landings. Tier 2 substitutes the STATION'S orbital
period: a hold in `[0, T_station)` lands the SOI entry at the recorded station-relative
phase exactly as W_N lands the deorbit at the recorded rotation phase. T_station is short,
so the hold is cheap and achievable every window.

- `DestinationConstraintExtractor` learns the `VesselOrbital`-at-destination shape (anchor
  policy of section 3 applies unchanged; the live station around Duna is still class a/b).
- The rigidity precondition is the same: a destination-side loiter cut breaks the
  entry-referenced hold, so Tier 2 BEFORE the P4 re-timer keeps the existing
  fail-closed-on-destination-cuts guard; after P4 the re-timer replaces the refusal.
- A destination with BOTH a landing-rotation constraint AND a station constraint has no
  SINGLE hold satisfying both periods (D8). M4c SHIPPED with this case fail-closed (amber,
  faithful). The post-M4c follow-up (SHIPPED 2026-07-07, branch `mmis4-solve-arrival-window`)
  then wired `Reaim/DestinationArrivalSolver.SolveArrivalWindow` as its first justified
  consumer and the dual now ALIGNS: the JOINT hold keeps the station-lattice snap exact
  every loop (the shipped per-loop formula) and extends by whole station periods (bounded,
  `MaxJointHoldWholePeriods = 64`, slack-clamped) until the rotation phase is within its
  mode tolerance, with the extension re-solved per loop from the absolute offset so neither
  alignment drifts and the synodic cadence is preserved. Engage is double-gated fail-closed:
  the hold-aware `SolveArrivalWindow` pick must land within tolerance AND
  `PlanJointHoldLattice` (the run-length coverage scan over `i*T_sta mod T_rot`) must prove
  every loop offset reachable within the budget - a miss keeps the amber, naming the
  measured tolerance miss. Drop degrades the dual to the plain station hold (the solver's
  own rotation-scoped Drop contract - the mode-aware D8 resolution M4c deferred here); a
  tidal pair collapses the same way. Station+moon and moon-orbiting-station remain
  fail-closed (a third coupled period the joint model does not cover; their amber reasons
  now name that scope).

## 7. What does NOT change

- Recorded data: immutable, as always. All re-timing is loop-clock-side (cuts, holds,
  schedules); first play is untouched.
- Loop playback's live-PID anchor contract (D2) and the engine's unresolvable-anchor
  retire/skip semantics.
- Route delivery semantics: delivery still fires at the `RecordedDockUT` loop-clock marker;
  this milestone changes WHEN cycles launch and how the loiter replays, not the marker.
- The faithful path: every unsupported/degenerate shape keeps today's behavior with a
  logged reason (fail closed to faithful, the Missions design principle 6).

## 8. Logging and observability

- `[MissionPeriodicity]` extraction lines gain the `VesselOrbital` constraint with anchor
  pid/recording id, period source (live/recorded), and the reject reasons for the
  still-unsupported shapes (batch-counted per build, suppressible via the existing
  `SuppressLogging` flags).
- `[Mission]` knob lines: loiter detected (runs, revs), per-window chosen k_N + residual
  (VerboseRateLimited per mission).
- Amber states (drifted anchor, unreachable k_N, dual-constraint destination) log once per
  transition at Info with the reason string the UI shows.
- Build-signature inputs grow (anchor orbit identity), so the signature gate keeps
  suppressing rebuild spam; the route-side resolve stays under the existing suppression
  flags.
- The `[MissionPeriodicity] StationMeeting:` line (todo LOOPED-DOCK-LIVE-STATION) carries
  the lock: `lock=<state> lockSource=dock|relative|- lead= tolerance= leftover=
  noLaunchYet=` (and `lockReason=` when the lock could not hold a constraint);
  `residualAccepted` uses the locked bias. A station-locked schedule logs
  `station lock window:` per accepted launch and `station lock: no admissible launch`
  while pending (both rate-limited Verbose), and the builder logs
  `station-locked: no launch scheduled yet` (Info, `[Mission]`) when it attaches a pending
  schedule.

## 9. Build order and phasing (D9)

- **M4a - Tier 1 `VesselOrbital`** (smallest; the constraint layer the knob solves
  against): constraint kind + extraction flip + solver/tolerance + period-cell label +
  tests. No engine changes; the zero-drift schedule already handles the added constraint.
  Honest standalone value: structural (extraction, amber states, display) plus
  occasional aligned windows - alignment stays RARE until M4b supplies the free variable
  (5.3), so M4b follows promptly.
- **M4b - the phasing-loiter knob** (the cadence unlock): general ComputeCuts invocation +
  per-cycle k_N solve + the per-cycle cuts engine seam (4.5) + k_N exposure to routes. Own
  plan doc before building (the span-clock contract change earns it). Shared deliverable
  with M-MIS-2 P4 (the keepRevs API).
- **M4c - Tier 2 destination-station hold**: extractor shape + T_station hold; wire
  `SolveArrivalWindow` only if the dual-constraint case is actually pursued.

Each phase lands as its own PR with unit tests (pure: extraction shapes, k_N solve/bounds,
tolerance math, hold substitution; the span-clock seam gets the full clock-test treatment
`MissionSpanClockTests` already models) plus an in-game scenario test per tier (synthetic
LKO-station resupply recording via the generators; the route runtime tests already cover the
delivery half).

## 10. Open questions (deliberately deferred)

- A per-mission compression opt-out ("Replay full loiter"): deliberately NOT shipped (4.4);
  add only on playtest evidence of a recording where automatic compression is wrong.
- Recorded-anchor trajectory fallback on LOOP paths (D2 says no for now; revisit on
  playtest evidence of missing finals).
- Multi-rendezvous windows (two distinct stations in one mission): rejected in v1; would
  need the multi-constraint window pick generalized beyond destination (post-M4c at the
  earliest).
- A player-facing station-phase tolerance setting (5.3 fixes a 3-degree default).
- Fleet/parallel shipments interaction (per-instance k_N) - parked with M-MIS-11 item 7.
