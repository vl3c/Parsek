# Map and Tracking Station lines by Mission Profile section

Status: BUILT (2026-12-03 design, revised after a clean review the same day); steps 1 and 2 BUILT
2026-12-04, step 3 BUILT (log only) 2026-12-04 and its three lanes flown green the same day, step 4
BUILT 2026-12-04 (the group decides the forward window), its three lanes flown green the same day,
step 5 BUILT 2026-12-04 (legs drawn from the head to the stop), step 6 BUILT 2026-12-04 (the arc
patch clip and the full stay), their nine lanes flown green on the step 6 build the same day,
step 7 BUILT 2026-12-04 (forward arcs from the head, the stay ellipse with no stock line, the
leg-less entry) and its fix-up flown green 2026-12-05 with FRM-3 live-proven, step 8 (docs and
test pins) 2026-12-05 (7.4). Shipped in PRs #3021, #3025, #3031 and #3038 and the step 8 docs PR.
2.6 (the line runs across branch points) and 3.8 BUILT 2026-12-21, lanes FRM-5 (Tracking Station) and FRM-6 (flight map) green 2026-12-22.
Todo MAP-LINES-BY-PROFILE-SECTION (closed). Owner ruling of 2026-12-03
(`design-mission-profile.md` 4.10). It replaced the draw-window clause of
`design-map-ts-render-architecture.md` Appendix A ("a later orbit or transfer appears only once the
ghost is on it") and its "NEXT, not built" section; that doc now states the rule as built ("The map
line follows the Mission Profile section") and points here for the detail.

This file says what the map and the Tracking Station draw for a ghost under the new rule, in terms
of the mechanisms that exist today, and in which order to build it. It adds no line kind, no
colour, no marker and no UI; it moves where existing lines start and stop, and for one case (an
orbit with no stored conic, 3.5) draws an orbit the way the forward pass already draws arcs.

File and line references are against `origin/main` at 39f404bc unless they name the table-headers
working tree (`/home/user/Parsek-table-headers`, uncommitted, still changing).

## 1. Goal, non-goals, the ruling

### 1.1 The ruling, quoted

From `design-mission-profile.md` 4.10 (owner, 2026-12-03, then the card "One Profile section at a
time"):

> "from launch to after circularization burn.. thats one renderable trajectory; then comes first
> orbit + burn to change orbit; then comes new orbit; then when we get to the start of the transfer
> burn.. we have all the trajectory up to SOI exit; then in Minmus SOI we have the trajectory up to
> when we have an ellipse orbit (at the end of the capture burn)"

> "do you think we should hide segments where the ghost passed, so its cleaner? I tend to say yes..
> people care about where the ghost is going, not where it has been"

The exception, stated back to him and confirmed ("absolutely"): an orbit the ghost stays in keeps
its full ellipse, as stock draws every ship.

Restated as rules (R1 to R7 are referenced through this file):

| # | Rule |
|---|------|
| R1 | The map draws one Mission Profile section at a time: a GROUP. |
| R2 | A section is cut further only at a change of body and, inside an orbit section, where a maneuver changes the orbit. |
| R3 | A maneuver that ends in a fall or a departure (deorbit, descent, transfer, return, escape, injection) belongs to the group AFTER it: that group opens at the maneuver's first burn's start. It is not drawn on the orbit before it. |
| R4 | A maneuver that ends in an orbit belongs to the group BEFORE it: that group closes at the maneuver's last burn's end. An orbit-change maneuver (orbit to orbit) is drawn ahead on the orbit it ends. |
| R5 | Only the part of the group AHEAD of the ghost is drawn; an open arc is drawn from the ghost forward. |
| R6 | Exception to R5: every stay with known bound, clear elements keeps its full ellipse, whatever its length. |
| R7 | Nothing of the next group is drawn. No new line kind, colour, marker or UI. |

It replaces one clause of the 2026-12-01 rule: a transfer or escape arc now shows from the start of
its own departure burn (the burn and the arc are one group). "Never a future orbit" still holds
between groups (R7).

### 1.2 Defaults taken from rulings (not questions)

| Default | Source |
|---------|--------|
| A departure burn is not drawn on the parking orbit before it; it appears with its transfer. | R3; the owner's "when we get to the start of the transfer burn.. we have all the trajectory up to SOI exit". |
| Every stay with known bound, clear elements draws its full ellipse, even under one lap. | The exception ("absolutely"); supervisor decision on this design. |
| Loops, overlap copies and supply route units keep their own rules (today's window): every looped playback, a mission loop unit, a re-aim unit, a supply route unit and a standalone (Recordings-tab) loop alike, with any interval unit (auto included), overlapping or not, in every cycle including the first. | 4.10: "loops and re-aimed arrivals (their units keep their own rules until looked at separately)". |
| A direct ascent onto a transfer (an injection) is a departure: the launch group closes at the injection maneuver's first burn's start and the transfer group opens there. | The owner's "from the start of the transfer burn ... all the trajectory up to SOI exit"; supervisor decision. |
| A rendezvous is cut like an orbit: the phasing and approach burns are orbit changes. | 4.8.3 rule 1 ("a burn that keeps you in the stay belongs to the stay (orbit change, plane change, phasing)"); supervisor decision. |
| A deorbit burn, the fall and the atmosphere entry are ONE line to the ground. | The owner's grouping of his own flight: the deorbit burn, the fall and the landing "rendered continuous together". |
| While a ghost burns to change its orbit, the old orbit stays on screen until the burn ends. | The owner's "first orbit + burn to change orbit" as one group, and the full-ellipse exception. |
| The map ignores a mission's include set: a vessel a mission hides in its Profile still gets its ghost line by section. | Supervisor default (hiding is a Profile-window choice; the ghost still flies). The owner may overrule it. |

### 1.3 Goal

A player looking at the map or the Tracking Station sees, for every ghost, where that ghost is
going in the part of the flight it is in now (the climb, this orbit and its next change, the whole
transfer to the SOI edge, the descent to the ground), cut where the Mission Profile cuts the flight,
not where time warp started or a recording row ended.

### 1.4 Non-goals

- No change to which ghosts get a stock map vessel or a Tracking Station entry
  (`IsTerminalStateEligibleForMapPresence`), to marker authority, to the debris rule, to dock and
  undock edges or to the below-surface rule for a conic.
- No change to loops (mission loop units and standalone Recordings-tab loops), re-aimed arrivals,
  overlap copies or supply route units (2.8, 5).
- No "full path for the watched or selected ghost" (Fable's option D, todo MAP-FUTURE-ORBITS-DRAWN): not built.
- No change to the Profile window, the Recordings table or any recording, save or split rule.
  Groups are computed when drawn and stored nowhere.
- No change to the Director's own phase labels (5).

## 2. The group model

### 2.1 Source: the shared lookup, as it stands

The lookup is being built for the Recordings table section headers (`design-mission-profile.md`
4.9) in the table-headers working tree. What is there now
(the answer types and the reader interface in `Source/Parsek/Recording/RecordingSectionTypes.cs`,
the builder and the cache in `Source/Parsek/Missions/RecordingSections.cs`):

| Type / member | Shape |
|---------------|-------|
| `RecordingSection` | `LineId`, `Index`, `StartUT`, `EndUT`, `Label`, `Kind` (`ProfilePhaseKind`), `Body`, `TargetBody` |
| `RecordingSectionLine` | `LineId`, `Sections` (every section of the line, first to last) |
| `RecordingSectionSlice` | `RecordingId`, `Line`, `StartUT`, `EndUT`, `Sections` (the recording's own covering sections), `NoneReason` (explicit "none" answer, one of `RecordingSectionReason`: no-recording-id, tree-not-committed, build-failed, not-on-a-line, partner-leg, collapsed-to-event, merged-into-another-line, hidden-line, no-plan, line-has-no-section) |
| `RecordingSections.SectionsOfPlan` | Top-level `plan.Phases` only; a Prelaunch is folded into the next section; sub-phases (Flyby, Drive, AtmosphericFlyby) stay inside their section |
| `RecordingSections.BuildForTree(MissionProfileRequest)` | Calls `MissionProfileBuilder.BuildAnalyzedLines` (the first half of `BuildProfile`: lines and plans only), never `BuildProfile` and never the row emission, so the map pays for the analyzer and nothing of the window's rows |
| `RecordingSectionCache` | An INSTANCE per consumer: `Sync(RecordingSectionCacheKey)` (StateVersion, supersede version, DisplayNames version) drops every tree when the key moves; `ForRecording(treeId, recordingId)` builds a tree on its first question, then answers with two dictionary reads |

The map reads `Slice.Line.Sections` (the whole line), not `Slice.Sections`.

How the map builds its request (decisions, each with its reason):

| Decision | Reason |
|----------|--------|
| Per committed TREE, the whole tree as the mission (`MissionProfileRequest.Mission = null`), as the table does. | The map draws every committed recording; a recording is in at most one tree. |
| No `ExcludedSpans`. | A mission's include set is a Profile-window choice; the ghost still flies an excluded span (1.2). |
| Recording ids are ERS-effective (`EffectiveState.ComputeERS()`). | A superseded recording draws nothing; the ERS / ELS grep gate forbids a raw `CommittedRecordings` read. |
| Body facts from the live bodies through `RecordingOptimizer.BodyFacts`, filled by the caller. | `MissionPhaseAnalyzer` names no live type; Missions is a headless module and stays one. |

### 2.2 Where the code lives (no new cycle, no new static)

Missions already references Display (`MissionLoopUnitBuilder.cs:1282`, `:1292`, `:1591` name
`Parsek.Display.GhostTrajectoryPolylineRenderer` types), so Display may not reference Missions:
that would close a module cycle, which the knot-residue ratchet (`scripts/arch/test_semantic.py`)
reds. Both are in the features layer (`scripts/arch/modules.toml:168`).

- The lookup's PLAIN DATA types (`RecordingSection`, `RecordingSectionLine`,
  `RecordingSectionSlice`, `RecordingSectionReason`) and one reader interface
  `IRecordingSectionSource { RecordingSectionSlice ForRecording(string treeId, string recordingId); }`
  move to the Recording module (model layer, beside `ProfileElementKinds.cs` and `PhasePlan`,
  which already live there). The builder (`RecordingSections`) and the cache
  (`RecordingSectionCache`, which implements the interface) stay in Missions. The move was done
  as the first part of 7.4 step 1 (`Source/Parsek/Recording/RecordingSectionTypes.cs`); the
  cache's `ForRecording` is public because an interface member is implemented by a public one.
- Each scene controller owns one cache instance for the map, as an instance field, the way it owns
  `cachedLoopUnits` (`ParsekFlight.cs:1185`, `ParsekTrackingStation.cs:120`), and exposes it typed
  as the interface. The renderer already resolves the controller each frame
  (`GhostTrajectoryPolylineRenderer.cs:1450-1475`) and reads it there; the arc Prefix (Patches,
  entry layer) reads it from the same controller. Display then names only Recording types and the
  controller it already names.
- The pure group builder `MapLineGroups` (`Source/Parsek/Display/MapLineGroups.cs`) reads the
  Recording-module types only (as built, also `MissionPhaseAnalyzer.FromSegment` and
  `RecordingOptimizer.BodyFacts`, both in Recording, for G2b's opening conic). Groups are cached
  per line id inside the controller's instance (beside the section cache, dropped with it), so
  there is no new mutable static and no `scripts/arch/lifetimes.toml` entry. The one new cached drawing (the stay ellipse, 3.5) goes
  into the renderer's existing `forwardArcCache` (`GhostTrajectoryPolylineRenderer.cs:162`), a
  static of a type `lifetimes.toml:772` already tags.

As built (step 3, 2026-12-04): each controller (`ParsekFlight`, `ParsekTrackingStation`) holds two
instance fields, a `RecordingSectionCache` over `RecordingsTableUI.BuildSectionMap` (the Recordings
table's own tree builder, now `internal static`) and a `MapGroupLookup`
(`Source/Parsek/Display/MapGroupLookup.cs`) over it, both created on the first read of the
controller's `CurrentMapGroupLookup`, which also syncs the cache with
`RecordingsTableUI.CurrentSectionCacheKey()` and drops the groups when it moves. The controller
exposes the lookup (a Display type), not the cache: the lookup reads the cache only through
`IRecordingSectionSource`, which gained `CollectTree(treeId, into)` (every answer of one tree, the
tree built on its first question as `ForRecording` builds it). The groups are kept per line object
inside the lookup. No new static, no new backward layer pair (the controller already sits above
Display; a separate host type in Controllers added one, so the logic lives on the controllers). The
text-scan knot grows by the two Display types (453 to 455, `scripts/arch/test_archview.py`, because
`MapLineGroups` names `MissionPhaseAnalyzer` and `RecordingOptimizer`); the IL residue holds at 124.
The arc Prefix was wired in step 6 (2.8 "As built (step 6)").

### 2.3 What the map needs added to the lookup (all additive)

| Where | Field | Meaning | From |
|-------|-------|---------|------|
| `PhasePlan` | `ManeuverSpans` (list; `PhasePlan.Maneuvers` is already an int counter, `MissionPhaseAnalyzer.cs:199`) | `FirstBurnStartUT`, `LastBurnEndUT`, `Burns`, `BurnKind`, `Before`, `After` (`ProfileOrbit`), `Body` | The analyzer's private `Maneuver` (`MissionPhaseAnalyzer.Burns.cs:26`) and the kind its burns carry, exported read-only |
| `RecordingSection` | `Maneuvers` | The spans inside the section | `PhasePlan.ManeuverSpans` |
| `RecordingSection` | `SoiChanges` | `UT`, `FromBody`, `ToBody` | The plan's `SoiExit` / `SoiEntry` events |
| `RecordingSection` | `FirstOrbit`, `LastOrbit` | `ProfileOrbit` (kind, tier, elements when known) | `ProfilePhase.FirstOrbit` / `LastOrbit` (`MissionPhaseAnalyzer.Grouping.cs:466-486`) |
| `RecordingSection` | `UnclassifiedReason` | Why an Unclassified section is one | `ProfilePhase.UnclassifiedReason` |
| `RecordingSectionLine` | `LineStartUT`, `LineEndUT`, `IsEva`, `TilingProblem` | The line's span, an EVA line, a plan that does not tile | `PhasePlan` |

One shared pure helper, `ProfileOrbitShape.Classify(a, e, radius, atmosphereDepth, soiRadius)`,
is factored out of `MissionPhaseAnalyzer.FromSegment` (`MissionPhaseAnalyzer.Facts.cs:657-686`:
bound = closed and apoapsis inside the SOI; clear = periapsis above `radius + atmosphereDepth`),
so the analyzer, the group builder and the arc Prefix call a segment "bound and clear" by one
formula.

As built (step 1, 2026-12-04):

- `PhasePlan.ManeuverSpans` holds `ProfileManeuverSpan` (`MissionPhaseAnalyzer.cs`), filled by
  `ExportManeuvers` at the end of `Analyze` from the analyzer's maneuvers: every maneuver, single
  burns included, in UT order, before the include set clips; `BurnKind` is the name its burns
  carry. A floor burn (a landing burn in the low band) is no maneuver and is in no span.
- `ProfileEvent.FromBody` / `ToBody` are set on the SOI events; a section's `SoiChanges` are its
  own and its sub-phases' (`RecordingSoiChange`).
- `RecordingSections.SectionsOfPlan` fills the section fields; a section's `Maneuvers` are those
  whose first burn starts in it (the line's last section closed at its end).
  `RecordingSections.LineOfPlan` fills the line fields from the plan.
- One field the table does not name: `RecordingSection.Conics`, the line pieces' `OrbitSegments`
  (predicted included, one per start UT, the later piece winning) that start in the section. G2b
  compares them; the section fields above carry no conic.
- A second such field, added for Q2 (8.1): `RecordingSection.AirPasses` (`RecordingAirPass {
  EntryUT, ExitUT }`), the line's atmosphere passes whose entry lies in the section. An entry is a
  `Pass` or pass `AtmosphereEntry` event, paired line-wide (`RecordingSections.LineAirPasses`) with
  the first `AtmosphereExit` after it and before the next entry, so an exit placed in the next
  phase still closes its pass; a pass that lands has `ExitUT` NaN.
- The Unclassified reasons are constants (`MissionPhaseAnalyzer.ReasonFallingNoAscent`,
  `ReasonOrbitUnknown`, `ReasonNoRuleClaimedLine`, `ReasonNoRuleClaimedIt`).
- `LineStartUT` is the plan's start (the first piece's), which can be up to about 0.5 s before
  the first section (19 fixture lines, PROFILE-STEP2-REVIEW-LEFTOVERS); the groups tile the
  sections.
- `ProfileOrbitShape.Classify` (`Recording/ProfileOrbitShape.cs`) is for a known body;
  `FromSegment` keeps its own no-facts branch. A measured orbit is not read through it: its
  thresholds carry the margin (`FromMeasured`), and the map reads a measured orbit only through
  `ProfileOrbit.Kind`, which is margin-aware (8.2 A19).
- Not built in step 1: the controllers' cache instances (2.2); built with the wiring in step 3
  (2.2 "As built").

### 2.4 Groups from sections

`MapLineGroups.Build(RecordingSectionLine) -> MapLineGroup[]`. A group is `{ StartUT, EndUT, Kind,
Body, OpenedBy, ClosedBy, Maneuvers }`, half-open `[StartUT, EndUT)`. The sections are the plan's
top-level phases (2.1); a sub-phase never cuts a group. The map takes each section edge as it is,
EXCEPT the merges and moves the rules below name.

Orbit-change maneuvers (the set every rule below calls "orbit change"): `BurnKind` OrbitChange,
PlaneChange, Phasing, Approach. Phasing and Approach count because both are read with an orbit
(or an unknown orbit) on both sides (`MissionPhaseAnalyzer.Burns.cs:107`, `:168-173`) and keep the
ship orbiting (4.8.3 rule 1). Circularization, Capture, CaptureAerobraking and PeriapsisRaise
arrive in an orbit and are already section edges (`MissionPhaseAnalyzer.Grouping.cs:346-351`).
Transfer, Return, Escape, Injection, Deorbit and Descent leave (R3). Correction and Unknown are not
cuts.

| Rule | Sections | Groups |
|------|----------|--------|
| G1 Launch | Prelaunch (already folded), Ascent, Circularization, on one body | ONE group from the line's start to the circularization maneuver's last burn's end, where the Profile already opens the Orbit (`Grouping.cs:350`). The Profile lists Ascent and Circularization as two phases (`ProfileElementKinds.cs:12-13`); the ruling makes them one. SuborbitalHop and Flight: see G4b and G6. |
| G1b Injection | Ascent, Injection, Transfer | The launch group closes at the injection maneuver's FIRST burn's START and the transfer group opens there (1.2). The Profile places its edges differently: an Injection phase from the ascent exit or the burn's start (`Grouping.cs:253-254`, `:262-268`) and the Transfer from the injection's last burn's END (`Grouping.cs:352-353`). The map moves that edge back to the first burn's start and folds the Injection phase into the two groups around it. |
| G2 Orbit and Rendezvous | Orbit, Rendezvous on one body | Cut at the last burn's END of every orbit-change maneuver inside the section (R2, R4). Each piece between two orbit changes is its own group. An Orbit <-> Rendezvous edge on the same body is NOT a cut by itself: the Profile opens the Rendezvous at the first phasing or approach burn's START (`Grouping.cs:366-371`) and resumes the Orbit after an undock (`Grouping.cs:413-415`); the map cuts only at the end of those maneuvers. A maneuver that leaves (R3) ends the section anyway, so it is never inside one of these groups. |
| G2b Implicit cut | Inside a G2 group, two adjacent stored conics with no maneuver between them that are not the same stay (as built: a change of semi-major axis, or the semi-major axis times the change of the eccentricity vector or of the unit orbit normal, of 50 m or more, `MapLineGroups.IsSameStayShape`; 8.2 A24) | A cut at the second conic's start. Needed for burnless shapes (the FRM-2 preset, 4.7) and for an orbit change the analyzer read as `Unknown`. |
| G3 Transfer | Transfer (and its Flyby sub-phases) | One group per body: cut at every SOI change. Corrections stay inside. The arriving capture maneuver ends the section (R4), as the Profile already does. |
| G4 Fall | Deorbit, Descent, Reentry, consecutive on one body | ONE group from the first one's start to touchdown, splashdown or the line's end (a default from the owner's grouping, 1.2). |
| G4b Falling coast | A section that ends falling with no maneuver to open a fall (Unclassified with `UnclassifiedReason` "falling with no ascent or deorbit recorded", `Grouping.cs:299-300`; or a SuborbitalHop, whose coast is falling by definition, `Grouping.cs:144-145`) followed on the same body by the fall's own Reentry or Descent | Merges with that Reentry / Descent (and any G4 run after it) into one falling group to the ground or the line's end. This follows the owner ruling that descents are read back from the landing (4.8.3 (iii)); once Profile step 2 names such a stretch a Descent itself, G4b is a no-op. |
| G5 Air passes | Aerobraking, Aerocapture, AtmospherePass | One group each, from its first pass to the section's end (an Aerocapture or Aerobraking ends at the PeriapsisRaise maneuver's last burn's end, `Grouping.cs:346-351`, or at the Reentry). As written, an Aerobraking group draws every pass and coast ahead of the ghost up to that end; Q2 is taken as (b), up to the next dip's exit (8.1). |
| G6 Surface and air | SurfaceStay (its Drive sub-phases inside), Flight | One group each. |
| G7 Docked | Docked | Never merged with the orbit beside it; the section's edges are the Profile's (not moved): the dock, and the undock or the maneuver that takes the joined ships away (`design-mission-profile.md` 4.5). In between it is a stay like G2 (since 2026-12-29, S11-G1): its full ellipse is drawn, and it is cut at every orbit change, as in G2 and G2b. A dock on the ground has no orbit and draws as before. |
| G8 Other Unclassified | Unclassified for any other reason ("orbit unknown", "no rule claimed it") | One open group. |
| G9 No groups | An EVA line, a plan with `TilingProblem`, a "none" slice | The recording keeps today's window (2.8). |

Edges:

- Half-open: a head exactly on an edge belongs to the NEXT group, so the hand-over happens once.
- A group's `EndUT` is clamped to the drawing end: the run's data end over every piece it draws
  (2.6), predicted tail included (5).
- A head before the first group finds no group (`before-line`): the recording draws today's
  window, which the wiring step takes as it is (FRM-1). It is NOT the forward pass's before-data
  skip: on 19 fixture lines `LineStartUT` (the data's start) sits up to 0.54 s before the first
  section, so the data has started there.
- A head at or past `LineEndUT`, or before `LineStartUT` with a loop or overlap in play, finds no
  group: the recording falls back to today's rules and the fallback is logged
  (`groupSrc=fallback:outside-line`). There is no silent "last group" catch.

`MapLineGroups.Find(groups, headUT) -> index` is a binary search over the start UTs.

As built (step 2, 2026-12-04, `Source/Parsek/Display/MapLineGroups.cs`, not wired):

- A group is `MapLineGroup { Index, StartUT, EndUT, Rule (MapGroupRule: Launch, Orbit, Transfer,
  Fall, AirPass, SurfaceOrAir, Docked, Other), Phase (its first section's), Body, OpenedBy,
  ClosedBy (MapGroupEdge: start, end, section:<phase>, maneuver:<kind>, soi, implicit), Maneuvers
  (first burn starts in it), ClosingManeuver / ArrivedBy (the span ending at EndUT / StartUT),
  StartOrbit, HasOpeningConic / OpeningConic (G2b), IsLast, HasStayElements, AirPasses (the
  sections' passes whose entry lies in it, Q2), LapSeconds (Q1) }`.
- Two stages: sections merge into drafts (G1, G1b, G2's run, G4, G4b), then each draft is cut at
  every SOI change inside it (all rules, not only G3) and an Orbit or Docked draft
  (`IsOrbitStayRule`; the per-group question is `IsOrbitStay`) also at each orbit change
  AND each arrival (Circularization, Capture, CaptureAerobraking, PeriapsisRaise) at its last burn's
  end, at each departure at its first burn's start, then G2b. Cuts are ordered by UT, then
  maneuver, SOI, implicit (an insertion sort: `List.Sort` is not stable); cuts within 1e-6 s are
  one, the first names the edge and takes an SOI change's new body and an implicit cut's conic. A
  zero-length group is dropped.
- G2b's shape test, `IsSameStayShape`: same body, and each of `StayShapeChangeMeters`' three
  changes (semi-major axis; semi-major axis times the change of the eccentricity vector; times the
  change of the unit orbit normal) under `SameStayShapeMeters` = 50 m. An argument of periapsis on
  a nearly round orbit, or a node on a nearly equatorial one, moves nothing. The fixtures' seven
  cuts under the old angle test: cs-career-mun4 (and its vessel-repair copy) 151284.4 at most
  0.24 m, depot-route (and its career copy) 17435.5 at most 13.9 m, both now one stay;
  interbody-route Mun 6738212.0 at 3757 m, Duna 72353071.4 at 232 m and 72353179.4 at 197 m, still
  cut. `TrajectoryMath.AreOrbitSegmentsEquivalentForMapDisplay` is unchanged for its own callers.
- A section's conics (2.3 `Conics`) leave out a predicted conic of a piece that is not the last
  when it runs past the next piece's start: the next piece flew that time.
- Departures as built: Transfer, Return, Escape, Injection, Deorbit, Landing, PeriapsisLowering
  (the Profile has no Descent burn kind, 8.2 A25).
- An Injection with no Transfer after it keeps its burn as a Transfer-rule group of its own.
- `StartOrbit` is `ArrivedBy.After` when known, else the opening conic read through
  `MissionPhaseAnalyzer.FromSegment` with the caller's body facts, else the first section's
  `FirstOrbit` when the group starts on it.
- `Build(line, bodyFacts, out reason)` is the one entry; the body facts are required (they give a
  G2b group its stay elements), and a null gives no groups with `no-body-facts`. It returns no
  groups with a reason (`MapGroupFallback`): `empty` (no sections, or every group zero-length),
  `eva`, `tiling` (a `TilingProblem`, or sections with a gap, NaN or overlap);
  `SliceFallbackReason` gives `none:<reason>` and `not-ready`. `Find` returns -1 before the first
  start and at or past the last end.
- Q1 and Q2 (8.1) take option (b), each in one function that names its option
  (`MapOwnerOption`): `UnknownShapeStayDrawStopUT` and `AirPassDrawStopUT`. Each returns the
  group's own stop, +infinity for none (option (a)); every draw decision reads them through one
  stop, `DrawStopUT` (2.8 "As built").
- Q1 (b), one lap ahead: the stop is the head (or the group's start, for a head before it) plus
  `LapSeconds`, the period `StayLapSeconds` reads for a stay with no stay elements: from the
  group's start orbit, else from the first and then last orbit of each section the group overlaps
  on its body; `OrbitPeriodSeconds` takes Kepler's period from the stored elements' semi-major
  axis, else the measured orbit's, else the circle at the held altitude, else the mean of the
  apoapsis and periapsis altitudes (an altitude counts only above 0, since a struct default is 0),
  and nothing from an unknown, falling or leaving orbit or another body. With no lap to read, (b)
  draws as (a): the group's end, which is what the rules gave before the answer; proposed, since
  the design does not say what one lap is when even the size is unknown.
- Q2 (b), up to the next dip: the stop is the exit of the group's first pass that starts after the
  head, so a head inside a dip draws through it and the dip after; with no later pass, or a next
  pass that never exits (it lands), the group's end. On the committed fixtures no group is an air
  pass (the passes the sweep finds are landing entries inside Fall groups), and the one stay with
  no shape (refly-a-recorded, `Orbit Kerbin [191.0,1049.7)`) reads a 4064.8 s lap, longer than its
  group, so neither answer moves a fixture's draw.

### 2.5 Pieces and the full-ellipse test

A group draws its pieces: stored conics, traced legs and, for an orbit with no stored conic, its
elements (3.5). The full-ellipse test is PER PIECE, never per group:

- A stored conic is a STAY PIECE when it is elliptic, bound and clear (2.3's helper) and it lies in
  a G2 group. Only a stay piece draws stock's full ellipse (R6).
- A conic in a G2 group that is falling (periapsis in the air or below the surface) or leaving is
  an OPEN piece: drawn from the ghost forward only, like any other open arc. This covers a fall
  and a burn back to orbit inside one Orbit section (4.8.3 (iii): both maneuvers are orbit changes,
  so the falling piece is its own group, and it is open).
- A points-only stretch in a G2 group is a stay piece when the section (or the maneuver that opened
  the piece) carries bound, clear elements, stored or measured (Profile step 3); else it is drawn
  as its traced line ahead of the ghost (3.2). As built (step 7, then the measured tier of
  2026-12-06): stored elements first; a measured set is drawn from the Lambert state behind it,
  lowered to the stored frame with the body's initial rotation added back to the node, and a set
  that cannot be lowered is refused and the stretch keeps its traced line (3.5 "As built", todo
  MAP-STAY-ELLIPSE-FROM-MEASURED-ORBIT).

### 2.6 Lines, chains and branch points

The rule in player words: the line ahead of a ghost ship runs to the next real change of its path
(the end of its group: a burn, a change of the body it flies around, a landing) and does not stop
because the recording was cut there. A kerbal going out and back in, a dropped stage or an undock
cuts the ship into a new recording; none of them changes where the ship goes.

A Profile line follows one vessel across pieces and across branch points (a staging keeps the
vessel's line on the recording that continues it). The forward pass starts from one CHAIN RUN: the
committed recordings sharing the head recording's `ChainId` (`CollectChainRunMembers`). A recording
past a branch point is on a chain of its own, so until 2026-12-21 the line ended at the chain run's
data end: before an EVA it stopped at the EVA, and during one the ship had only its own short
recording ahead, a few kilometres that do not show at map scale (todo MAP-LINE-ENDS-AT-EVA).

As built (2026-12-21, `TakeLinePieces`, pure half `MapLinePieces`):

- The group answer carries the line's pieces, one per recording, in flight order
  (`MapGroupAnswer.Pieces`, filled with the group cache, 2.7).
- The piece the head is on (`FindHeadPiece`) is the last one started that has not ended; in the one
  or two physics frames a branch point leaves between its sides, the next one if it starts within
  1 s (`MaxPieceGapSeconds`).
- The run whose recording is that piece takes the pieces after it as members, up to the group's end
  (`AddLinePiecesAhead`), and reads its window, its legs and its arcs over all of them. The walk ends
  at a hole of more than 1 s (flown time this line does not hold: a docked leg shown on the partner's
  line), at a piece no longer committed, and at one replayed on a loop clock.
- One run draws each piece. A run whose pieces are all still ahead, while another run's piece holds
  the head, draws nothing (`MapLineRunRole.NotReached`); a run whose pieces overlap the head piece
  draws its own only. When the head crosses the branch point the next recording's run takes over
  with the same group, the same stop and the same pieces ahead.
- A piece taken from further along gets no stored head-leg / arc answer (`IsOwnRunMember`): its own
  run, once reached, gives it.
- Unchanged: a `SurfaceOrAir` group (a stay on the ground, a drive, a flight in the air) keeps its
  chain run, and a run with no group (loops, re-aim, overlap copies, routes, an EVA recording, 2.8)
  is not extended. It is not limited to a rewatch: any non-looped ghost had the same cut.
  For a route this leaves the run to the dock out of the line ahead when the docking recording hangs
  on a branch point (todo MAP-ROUTE-LINE-STOPS-BEFORE-THE-DOCK, waits for a ruling).

Every member of a chain run belongs to the same line, so the run takes its groups from the member
that holds the head (falling back to the other members' answers in order); a group may cross a
member boundary, and the forward pass's concatenated segments (`chainRunConcatScratch`) already
let it clip there.

### 2.7 Group caching

Groups are built when a tree's section map is built (the first question after `Sync` drops it),
lazily, at most one tree per frame; until a tree is ready its recordings use today's window
(logged once per tree). Nothing per frame allocates.

As built (step 3): `MapGroupLookup.Resolve(logRecordingId, candidates, facts, headUT, frame)` builds
a tree on the first question for it (`CollectTree`, then `MapLineGroups.Build` per line not yet
held) and refuses a second tree in the same frame (`not-ready`, built on a later frame). A group
build that throws gives its line the none answer's `none:build-failed` and never reaches the draw
pass. It logs one Warn, `Map groups: build failed tree= line=`, once per tree build, so once per
section cache-key change, and that Warn lands on the harness WRN surface. A Warn alone reds no lane,
so FRM-2, FW-23 and RF-7M forbid `Map groups: build failed` outright: a build that really fails reds
them, by design, and a healthy tree never prints it.

Cost model. Verbose logging is ON by default in player builds (`ParsekSettings.verboseLogging`),
so the lookup runs for every player on every map frame; at step 3 the renderer skipped it with
verbose off (the lookup was null and the forward pass returned before asking), and from step 4 it
runs with verbose off too (below). After each move of the section
cache key, every tree a forward run touches gets one Profile / section build (`Recording sections
built:`) and one group build (`Map groups built: ... ms=`), at most one tree per frame. Before this
step those builds ran only for an expanded Recordings-table block. On a ready tree a question is
one hash-set read, one or two dictionary reads per candidate, `Find`'s binary search and the
per-frame fallback, and on a frame whose lines are rate-limited away it allocates nothing:

- the `Render run:` line is a struct state (`RenderRunLogState`) behind
  `VerboseRateLimitedComposed`, formatted only on the frame it prints (one per recording per 2 s),
  byte-identical to the eager line the lanes pin;
- `Map group:` is the struct-state `VerboseOnChangeComposed` (every string built once per line or
  group), and `Map group fallback:` prints only when the recording's fallback reason changes (a
  string compare on a stable frame, `MapGroupLookup.ShouldLogFallback`);
- a body's facts are read once per lookup (`MapGroupLookup` caches them by name until
  `Invalidate`), so the piece test does not name a Unity object each frame;
- the overlap fact is asked only without a loop unit (the fallback reads the loop unit first) and
  only of a looped member (step 3 memoized it for up to 60 frames; step 4 replaced the memo with
  the exact per-frame fact below).

At step 3 the answer was logged and read by nothing else (7.4 step 3); from step 4 it decides the forward window (3.1). The step 3 flights read the `ms=` of
`Map groups built:` (with the `Recording sections built:` line beside it); step 4 waited for that
number on a large tree (a career save with several long missions), because step 4 makes the build a
draw dependency rather than a log one. Both readings are below.

Read 2026-12-04 on the three small fixture trees (draft PR #3025 at 2922756bf): `ms=4.24`
(1 line, 1 recording, 4 groups), `ms=4.17` and `ms=4.13` (2 lines, 3 recordings, 4 groups), each
the first build of its process. Read the same day on the owner's career save (18 trees, 114
recordings; an uncommitted reading run on the operator-local fixture, a Mission Rewatch of the
Minmus lander's tree with the map open twice for 30 s): one `Recording sections built: ... lines=1
sections=7 recordings=6 ... ms=5.34` and one `Map groups built: ... lines=1 recordings=6 groups=8
fallbackLines=0 ms=4.96`, both on the first map frame that drew the tree; the second map window
built nothing, and no fallback, invalidation or failure line printed. About 10 ms once per tree per
move of the section cache key, one tree per frame: the gate on step 4 is met.

As built (step 4): the group is now a draw input, so the lookup runs on every map frame whether
verbose logging is on or off (the controllers hand the renderer their lookup unconditionally), and
the bullets above change as follows.

- Logging formats nothing on a frame that prints nothing. Every Verbose the lookup writes is behind
  `ParsekLog.IsVerboseEnabled` (`Invalidate`, the tree build's `Map groups built:`, the kept-stale
  line), `LogAnswer` returns on its first statement when verbose is off and composes its on-change
  identity lazily, and the renderer reads `IsVerboseEnabled` once, after the seam bridges, before
  the `Render run:` piece test and line (`MapGroupDrawGateTests.CheckLookupLogging`).
- The overlap fact is exact, not memoized. `MapGroupFactMemo` and its 60-frame window are gone (a
  queue change could hold a stale `overlap` for up to 60 frames, about 1 s, and the stale answer
  would now move a draw). `GhostMapPresence.IsStandaloneOverlapRecording(rec, index, committed)`
  (`GhostMapPresence.OverlapSchedule.cs`, beside the predicate, so no new type joins the type knot)
  answers per frame: outside the auto-loop queue it is `GhostMapPresence.IsOverlapRecording`
  itself (which allocates nothing there); inside it, it counts the queue instead of building it
  (`ResolveLoopInterval(...) * queueCount`, then `IsOverlapLoop`), O(committed) for an auto-queue
  loop member only, allocation-free. `MapGroupOverlapFactTests` checks it against the predicate
  over gaps NaN / 30 / 45 s, queues of 1 to 8 and every index.
- The not-ready frame keeps the last groups. `Invalidate` moves each recording's last answered
  entry to a stale slot; while the recording's tree is not ready (one tree built per frame), the
  answer is the stale entry, still passed through `FrameFallbackReason` with this frame's facts, so
  a loop unit or overlap that appeared meanwhile still falls back. A cache-key move therefore
  draws no frame of today's window between two grouped frames. One Verbose per recording says so
  (`Map group kept while its tree is rebuilt:`). The one case with no stale entry is the first map
  frame of a scene (nothing answered yet): a recording in the k-th tree touched draws today's
  window for up to k-1 frames, then its group, once. On the owner's 18-tree career save that is at
  most 17 frames (about 0.3 s at 60 fps) on map entry, a single switch, never a toggle. It is not a
  `line-blink`: the forward pass draws Parsek's own VectorLines, which the detector does not
  measure, and no stock line changes visibility because of it (3.7).
- Cost per frame per recording on a ready tree: per candidate member until one answers, one
  hash-set read (`readyTrees`), `ForRecording` (two dictionary reads) and one dictionary read of
  the line's groups; then `FrameFallbackReason` (a binary search in `Find`) and one dictionary read
  of the recording's log state. The facts add `TryGetUnitForMember` per member and the overlap fact
  (O(1), or the O(committed) count for an auto-queue loop member). `Sync` with the cache key runs
  once per frame per controller. Nothing allocates, except the one log state per recording created
  the first time it is asked and the once-per-reason strings. With verbose on, the composed log
  calls add their rate-limit checks.

### 2.8 Fallbacks are decided per frame at lookup, never at build

Loop playback, mission loop units, overlap copies and supply route units can be switched on or off
after a tree's groups are built, so `Build` never looks at them. Each frame, before a group is used:

- the renderer falls back when `loopUnits.TryGetUnitForMember(recordingIndex, ...)` names a unit
  for any chain-run member (`GhostTrajectoryPolylineRenderer.cs:1685-1686` reads it the same way),
  when the recording is an overlap recording (`GhostMapPresence.IsOverlapRecording`,
  `GhostMapPresence.OverlapSchedule.cs:23`), or when any chain-run member replays on a loop clock
  of its own (a standalone Recordings-tab loop, `GhostPlaybackEngine.ShouldLoopPlayback`) or of
  its loop-synced parent;
- the arc Prefix falls back when the pid is loop-shifted (`ghostOrbitLoopShiftedPids`, read as at
  `GhostMapPresence.OrbitLines.cs:510`), when `GhostMapPresence.GetGhostOrbitEpochShift(pid)` is
  not zero, or when the pid is an overlap instance vessel;
- the head is outside the line's UT range (2.4).

Each fallback is logged with its reason (`groupSrc=fallback:<reason>`).

As built (step 2): `MapLineGroups.FrameFallbackReason(MapGroupFrameFacts, groups, headUT, out
index)` reads, in order, `not-ready`, the line's own reason, `loop-unit`, `overlap`, `loop`
(added with the step 4 fix-ups),
`loop-shifted` (a loop-shifted pid or a non-zero epoch shift), `empty`, then `before-line` (today's
window for the wiring step, not the forward pass's before-data skip, 2.4) or `outside-line`. The
draw decisions of 3.1 to 3.4 are `ResolveMapDrawWindow`, `ResolveLegClip` plus
`ResolveLegDrawIndexRange`, `ResolveArcClip` plus `IsStayConic`, and `ForwardArcSampleIndex`. The
window, the leg clip and the arc clip read ONE stop, `DrawStopUT(group, head, runDataEnd)`: the
earlier of the group's own stop (`GroupDrawStopUT`: the Q2 switch for an air pass, the Q1 switch
for a stay of unknown shape, +infinity for every other group) and the group's drawing end (its
end, clamped to the chain run's data end; on the line's last group the data end itself, 5), so an
answer that stops earlier holds on the last group too, and the stop is never before the head: a
head past the data end gets an empty window (`Stop == From`). A leg wholly behind the
head is not drawn. A test swaps the owner answers through the optional `groupStop` argument.
Logging is step 3's.

As built (step 3): the renderer fills the facts for the chain run (`LoopUnit` when
`loopUnits.TryGetUnitForMember` names any member, `Overlap` when `GhostMapPresence.IsOverlapRecording`
holds for any member) and asks the members in order, the one whose `[StartUT, EndUT]` holds the head
first (2.6); the first candidate whose slice is on a line with groups answers. The boundary-overlap
secondary run (a re-aim loop unit's second head) answers `fallback:loop-unit` without asking, so it
cannot flip the primary run's change-logged state every frame. A none slice answers
`none:<NoneReason>` (debris, `not-on-a-line`). The `loop-shifted` facts are the arc Prefix's (step 6).

As built (step 4 fix-ups): the run's loop facts are one pure, allocation-free function,
`GhostTrajectoryPolylineRenderer.ResolveRunLoopFacts(members, loopUnits, committed)`
(`ForwardArcs.cs`), read every frame for every forward run. Every way a recording is drawn on a
looped clock falls back, derived from the loop-set publishers (`ParsekFlightPlaybackHost`,
`ParsekTrackingStation`, `ParsekKSC`, the Tracking Station map lifecycle) and from
`ShouldLoopPlayback` and its callers (the engine's loop dispatch, the standalone loop clock, the
flight host's `ResolveLoopingLike`):

| Looped playback | Fact | Reason |
|---|---|---|
| A live mission loop unit member, a re-aim unit member, a supply route's backing unit (routes reach the set through `RouteGhostDriverSelector`) | `LoopUnit` | `loop-unit` |
| A re-aim unit's boundary-overlap second head | answered without asking | `loop-unit` |
| A standalone loop whose period is shorter than its duration (overlap copies) | `Overlap` (asked only of a looped member, `IsStandaloneOverlapRecording`) | `overlap` |
| A standalone (Recordings-tab) loop, any `LoopTimeUnit` (auto included), not overlapping, in every cycle including the first; a chain run with any looping member | `Loop` (`IsOnOwnOrSyncedLoopClock`: `ShouldLoopPlayback`) | `loop` |
| A loop-synced child (booster debris on its parent's clock, `LoopSyncParentIdx`) whose parent loops or is a unit member | `Loop` | `loop` (the line's own reason, a `none:` slice for one, comes first) |

The mirrors get their group: a loop switched off (`LoopPlayback` false), a loop flag on a
trajectory too short to loop (`ShouldLoopPlayback` false; it plays at its recorded time), and a
mission unit before its first instance (left out of the live set, operator ruling 2026-09-24: its
first run plays as an ordinary recording everywhere). A standalone loop's first pass is NOT a
mirror: it is cycle 0 of the loop clock (the engine plays it as a loop, the standalone clock hides
the ghost before its schedule start and in the pause window, where no forward pass runs), so it
falls back like every later cycle and never hands over at the first wrap. A paused supply route
publishes no unit; its members play as ordinary recordings and get their group.

As built (step 6): the arc Prefix asks no lookup. It reads the answer the forward run stored for
the ghost's recording this frame (`GhostTrajectoryPolylineRenderer.Driver.GetRunArcAnswer`, through
the pure `ReadRunArcAnswer`: the run's group, the head it was decided at, the run's data end and the
map vessel whose stock line the stay test counted as drawn whole, kept in `runLegClips` with the
frame), so one resolve per run per frame serves the window, both leg callers and the arc. The
recording is the pid's (`GhostMapPresence.FindRecordingIdByVesselPid`). The Prefix's facts are one
pure function, `MapLineGroups.ArcFallbackReason`, in order: `overlap` (the pid is a live overlap
instance vessel, `GhostMapPresence.IsOverlapInstanceVesselPid`), `loop-shifted` (the pid is in
`ghostOrbitLoopShiftedPids` or `GetGhostOrbitEpochShift(pid)` is not zero), `no-run` (no answer
stored for this frame) and `other-head` (the stored head is not the Prefix's clock: a looped run's
head). The three pid facts are one live read, `GhostTrajectoryPolylineRenderer.ReadArcPidFacts`
(`MapLineGroups.ArcPidFacts`), shared by the Prefix and the forward pass's stay test. A fallback
reads no group and no stored stay, so the line is today's, and logs `Arc group fallback: pid= rec=
reason= scene=` once per change of reason (or scene) per pid, never on a timer. `no-run` covers the frames where the Prefix runs
before the forward pass (`OrbitRendererBase.Start` calls `UpdateSpline` before the Driver's
LateUpdate of that frame; the LateUpdate call that frame reads the answer, so the drawn line is the
grouped one) and every recording the forward pass does not reach: a recording with no traced legs
(the walk skips it before the forward pass, `frameSkippedNoLegs`), a hidden or suppressed one, a
scene or frame the Driver does not run (map view off, a mission game). Those keep today's clip.

## 3. The draw rule in today's mechanisms

### 3.1 The window: what replaces `ResolveDrawFromUT` / `ResolveDrawStopUT`

Today (`GhostTrajectoryPolylineRenderer.cs:3021-3037`): `winStart = ResolveDrawFromUT(runStart,
head) = max(runStart, head)` (`ForwardRenderWindow.cs:385`), `winStop = ResolveDrawStopUT(...)`
(`GhostTrajectoryPolylineRenderer.ForwardArcs.cs:59-90`: the first non-equivalent, above-surface
conic after the head, else the run stop), and `if (!window.HasForwardRange) return;` (line 3012),
which fires for an icon on a full-loop closed orbit (`ForwardRenderWindow.cs:297-313`), for a run
with no orbit segment at all (`ForwardRenderWindow.cs:224-230`, `NoCurrentElement`) and for a head
no element brackets or follows (`ForwardRenderWindow.cs:251-285`).

New, one pure function:

```
MapDrawWindow ResolveMapDrawWindow(MapLineGroup? group, double headUT,
                                   double fallbackFrom, double fallbackStop)
  group == null -> { From = fallbackFrom, Stop = fallbackStop, Src = fallback }
  otherwise     -> { From = headUT, Stop = group.EndUT, Src = profile }
```

- `ComputeForwardWindow` still runs: it feeds the fallback, `curIdx`, the logging and the
  `BeforeDataStart` skip, which stays an early return in both paths. The walk gives the same
  answer earlier (`IsRunNotStarted`, before the content hash) for a run no loop drives, once its
  legs are built (todo PER-FRAME-COSTS-2026-12-22).
- With a group, none of the other early returns fires: not `IconOnClosedOrbit` (the stay's ellipse
  is stock's, and the pass goes on to draw the orbit change ahead on it, R4), and not
  `NoCurrentElement` or the no-bracket case (a line flown all in physics has no orbit segment, and
  the group ahead across the chain members must still draw: the legs of every member inside
  `[head, group end]`). Without a group all three fire as today.
- The C4 descent clamp (the re-aim descent-trigger member cap) still applies after, as a `min`; it
  never binds for a grouped run, because a chain with a loop unit falls back (2.8).

As built (step 4): the forward pass (`DecideForwardWindowForRecording`) runs, in order, the chain
members and `ComputeForwardWindow`, the `BeforeDataStart` return (both paths, before the lookup),
the lookup (`ResolveMapGroupForDraw`, the chain run's facts and candidates of 2.8), then
`DecideForwardRunWindow(window, group, windowSegs, head, runDataEnd, surface)`
(`GhostTrajectoryPolylineRenderer.ForwardArcs.cs`), the one place the window is decided:

- `BeforeDataStart`, or no group and `!window.HasForwardRange` (`MapLineGroups.KeepsForwardRun`):
  no run. With a group, `IconOnClosedOrbit`, `NoCurrentElement` and the no-bracket case go on.
- Otherwise `MapLineGroups.ResolveMapDrawWindow(group, head, fallbackFrom, fallbackStop,
  runDataEnd)`, whose fallback pair is today's `ResolveDrawFromUT` / `ResolveDrawStopUT` and is
  computed only when there is no group; so no group is today's window exactly (C8), the infinities
  included.

`winStart` and `winStop` are written from that answer only (`winStop` once more by the C4 clamp),
and every run leg, run arc and bridge reads them. The run data end passed in is the chain run's
`chainDataEndUT`, the per-member C4-clamped maximum. A head past the run data end that still has a
group gets `Stop == From`, so nothing ahead draws. The source gate `MapGroupDrawGateTests`
(replacing step 3's `MapGroupLogOnlyGateTests`) holds this shape: the group reaches the draw only
as `DecideForwardRunWindow`'s argument, that decision calls only `KeepsForwardRun` and
`ResolveMapDrawWindow`, today's window reads appear nowhere else in the pass, and the `Render run:`
log tail (the piece test included) comes after the bridges behind the one verbose read; mutated
sources red it (7.4). The answer cannot leave the two helpers through a renderer field, a static
of any type, or an instance field outside the lookup's own state (the lookup and the groups,
drafts, section maps and slices its build constructs). The limit the review of 2026-12-04 found (a
static added to an owner type, `MapLineGroups.ReviewLeakStop`, written in `Resolve` and read by
`DecideSeamBridges`, passed) is closed since step 5: the IL allow-list takes only the owners'
INSTANCE fields, `LookupOwners_DeclareNoMutableStatic` reds on a mutable static any owner type
declares in the built assembly, and the source gate reds on one declared in the owners' files (its
mutation cell carries the reviewer's case). Still out of reach, read by a reviewer: a write into an
array element (`stelem`, or an element address `ldelema`), a write through a BCL collection held in
a field (`List<T>.Add` on an owner's list is a call into the BCL, not a field store), and a Parsek
body reached only through a BCL call (a comparer or a delegate the BCL invokes), which the walk does
not follow. The gate reads every write in the helpers and in each renderer method they call, unqualified or
qualified by the renderer class (`CSharpWriteScan`: a target that is not one of the method's own
locals, or a member of a local that is not a value type, reds), and
`CompiledHelpers_WriteNoFieldButTheLookupsAndTheLogsOwnState` walks the BUILT IL of the helpers
and of every Parsek method they reach (interface and virtual calls followed to every body): no
`stfld`, `stsfld`, `ldflda` or `ldsflda` but a value-type local's field, a compiler-generated
closure or delegate cache, the log's own state, and the lookup's own instance state written by the
lookup and its build. The gate reads its sources with line endings made LF
(`SourceScanText.ReadSourceText`, and `Check` normalizes what it is handed), so a Windows checkout
(`core.autocrlf=true`) gets the verdicts of a Linux one (`Checker_ReadsACrlfCheckoutLikeAnLfOne`).
C8 is held by the behaviour cells named in 6, not by this gate. Since step 5 a group's stop also
decides how much of each leg is drawn (3.2).

### 3.2 Legs: draw from the head on

Today the head's leg is drawn whole: `ShouldDrawLegAtHeadUT` (`LegDraw.cs:86-88`) gates it and
`TryDrawLeg` sets `drawStart = 0, drawEnd = m - 1` (`LegDraw.cs:305-307`). Legs ahead are added by
the forward pass when `ShouldDrawForwardLeg` (`ForwardArcs.cs:35-45`) puts them in the window.

New: `TryDrawLeg` gains `clipFromUT` / `clipToUT` (NaN = whole leg, today), passed by BOTH of its
callers: the Driver's head-gated pass (through `PendingLegDraw`, `GhostTrajectoryPolylineRenderer.cs:1133`)
and the Director's owned draw `TracedPathTreatment.TryDrawOwnedLeg`
(`MapRender/TracedPathTreatment.cs:63-67`), which calls `TryDrawLeg` directly and so gains the same
two parameters. `TryDrawLeg` keeps filling `points3` and `scratchScaledSpace` for ALL `m` samples
and only narrows the VectorLine's window:

```
(drawStart, drawEnd) = ResolveLegDrawIndexRange(recordedUTs, clipFrom, clipTo)
  drawStart = index of the last sample at or before clipFrom, clamped to [0, m - 2]
  drawEnd   = index of the first sample at or after clipTo, clamped to [drawStart + 1, m - 1]
```

| Leg | ClipFrom | ClipTo |
|-----|----------|--------|
| The head's leg, open group or open piece | head | group end |
| A leg ahead, inside the group | NaN (its start) | group end if it straddles it, else NaN |
| Inside a stay drawn as an ellipse (stock's or 3.5's): a leg ahead | the closing orbit change's first burn's start (not drawn when the group closes with no maneuver) | group end |
| Inside a stay drawn as an ellipse: the leg the head is on | the bracket sample before the head | the bracket sample after the head |
| A stay piece with no usable elements (points only) | head | group end |
| No group | NaN | NaN (today) |

Why:

- The rows for a stay drawn as an ellipse keep a same-orbit fragment from doubling the ellipse: a
  thrust-free coast inside a stay is the ellipse itself, so only the orbit change that ends the stay
  is drawn ahead (R4). The leg the head is on still draws its bracket pair (the two samples around
  the ghost, a stretch hidden under the marker), so the marker ride and the ownership publish stay
  exactly as today.
- The marker ride: `TryAnchorMarkerToPolyline` (`Anchoring.cs:537-647`) lerps `scratchScaledSpace`
  between the bracket samples by `recordedUTs` and requires `lastDrawnFrame == frame`. A partial
  draw still sets `lastDrawnFrame` and leaves every sample valid, and the bracket at the head is
  inside `[drawStart, drawEnd]` in every row above.
- Ownership: `drewNonOrbitalLegRecordings` is published on will-draw (`WillLegDraw` = body and
  `pointCount >= 2`); every clip keeps at least two drawn samples.
- The parity oracle (S1.6) compares the filled arrays, which do not change.

As built (step 5):

- `TryDrawLeg(..., clipFromUT, clipToUT)` fills every sample as before and sets `drawStart` /
  `drawEnd` from `ResolveLegDrawWindow` (`LegDraw.cs`): the whole leg with no clip, with no
  per-sample UTs or UTs of another length, else `ResolveLegDrawIndexRange`.
  `TracedPathTreatment.TryDrawOwnedLeg` takes the same two parameters and passes them on; the
  precull draw hands a pending leg's clip to whichever host draws it.
- One run answer, three readers. `DecideForwardRunWindow` returns, with the window, the group, the
  run data end and `StayEllipse`; `DecideRunLegClip(run, headOnLeg, legStart, legEnd, head)`
  (`ForwardArcs.cs`) is `ResolveLegClip` over exactly those, so a clip's stop is the window's stop.
  A leg ahead takes its clip at enqueue (`DecideRunLegClip(runWindow, false, ...)`); a leg it does
  not draw is not enqueued, counted or made a bridge candidate. The head-gated legs are enqueued by
  the walk BEFORE the forward pass runs for their recording (and a chain's run is decided once, by
  its first visible member), so the forward pass stores its answer for every chain run member for
  the frame (`runLegClips`, after the C4 clamp, never for the boundary-overlap secondary) and
  `ApplyHeadLegClips`, after the walk and before the draw handoff, clips each head-gated leg from
  the stored answer at the same head. The lookup is asked once per run per frame
  (`ResolveMapGroupForDraw`), the loop facts read once (`ResolveRunLoopFacts`); the source gate
  counts both, and the head clip reads nothing but the stored answer.
- A stay drawn as an ellipse, at step 5: `StayEllipse` is a group with the head on a stored conic
  that spans a full period (`IconOnClosedOrbit`), whose ellipse stock draws (or, with no map vessel,
  the forward pass's current arc over the same span). The other stays the rows name (3.5's ellipse
  from known elements, a bound clear ellipse under a lap, R6) come with steps 6 and 7; until then
  such a stay takes the open rows (the head's leg from the head to the stop).
- The head's leg always draws, at least the two samples around the head (`ResolveLegClip` answers
  the head-leg rows before its past-the-stop test), so the marker ride and the ownership publish
  are as today (C3, C4). The bracket pair is `ResolveLegClip(..., bracketBefore = bracketAfter =
  head)`: through `ResolveLegDrawIndexRange`, the sample at or before the head to the one at or
  after it. The ride's bracket is `ResolveMarkerBracket` (`Anchoring.cs`, the same arithmetic,
  extracted), and `MapLegDrawRangeTests.MarkerRide_StaysOnTheDrawnRange` holds its point inside the
  drawn range for every head-leg clip, a head on a sample included.
- Drawn whole, as today: a leg with no group, and a head leg with no stored answer this frame (the
  run's gap-hold or before-data return, the boundary-overlap secondary's head leg) or a deorbit-tail
  leg (gated on its own re-anchored head; a loop unit, so it has no group anyway).
- The C4 clamp narrows `winStop` but not the stored answer: it binds only in a chain with a loop
  unit, which never has a group (2.8), so a grouped clip and the grouped window agree.
- Seam bridges read each leg's full `scratchScaledSpace` ends, unchanged: a bridge at a clipped-away
  leg start would reach a conic behind the head, and one at a leg end cut at the stop a conic at or
  past the stop, and `IsBridgeConicOutsideDrawWindow` drops both; a full-loop closed orbit is never
  bridged.
- Log: `Leg clipped: rec= leg= kind=head|run from= to= drawStart= drawEnd= m=` (tag `GhostMap`), per
  recording every 2 s, composed (nothing built on a suppressed frame), only for a drawn leg whose
  range is narrower than the leg.

As built (step 6): a stay stock draws full under one period stands for the stay too.
`DecideForwardRunWindow` takes a last argument, `stockLineFullAtHead`, and `StayEllipse` is a
group with `IconOnClosedOrbit` or that flag. The renderer's `StockLineFullAtHead(group, head, out
stockLinePid, out staySma, out stayEcc)` computes it only for an orbit group: the chain run member whose span holds the head
(half-open, the last member's end inclusive, the map display's rule, so at a member boundary only
the later member's vessel can be named), its map vessel, that vessel's fallback facts
(`ReadArcPidFacts`, the Prefix's own read) and its visible bounds, read only (C2). The pure
`DecideStockLineFullAtHead` then answers: no fallback fact, bounds holding the head, and
`ResolveGhostArcClip` on the map display's conic at the head (`TrajectoryMath.TryGetOrbitWindowForMapDisplay`
on the member's own segments, the rule the bounds use) gives `FullEllipse`. This is the ONE stay
decision: the vessel's pid is stored with the run answer (`RunLegClipEntry.StockLinePid`, with the
shape of the conic it read, `StaySma` / `StayEcc`) and the arc Prefix draws the stay whole exactly
when the stored pid is its own and its live orbit has that shape (3.3 "As built (step 6)"; on a
frame where the map vessel still carries another orbit, until the map lifecycle applies the stay
conic, that orbit is clipped from the head as without a stay, and the forward pass, which is not
told, keeps the head's leg on its stay clip).
So a same-orbit coast ahead inside such a stay is not drawn over the ellipse, and the orbit change
that closes it draws from its first burn's start, exactly as for a full loop. The window itself
does not move.

Step 6 fix-up (the review's reachable disagreement): the visible bounds widen over a brief gap
between two equivalent conics, so with the head in that gap the old Prefix decided a full ellipse
on its own while the old stay test, reading only a stored conic holding the head, said no, and the
head's leg and the ellipse were both drawn. Two ways were open: the stay test reads the widened
window, or the Prefix follows the stored answer. Both are taken, for different reasons: the stay
test reads the map display's conic (in a gap, the conic before it, which is the conic the stock
line is built from), so it answers what the line shows; and the Prefix no longer decides a stay at
all, it follows the stored pid, so the two can never disagree again, at a gap, at a chain member
boundary (where an inclusive pick named the earlier member's vessel for one frame) or anywhere
else. Cell: `DecideStockLineFullAtHead_HeadInAGapBetweenEquivalentConics_ReadsTheConicBefore`.

### 3.3 `GhostOrbitArcPatch`: the clip starts at the later of segment start and head

Today `GhostOrbitArcPatch.Prefix` (`GhostOrbitLinePatch.cs:1436-1542`) reads the visible bounds from
`TryGetVisibleOrbitBoundsForGhostVessel` (line 1442), keeps stock's full ellipse when the orbit is
not hyperbolic and the span is at least one period (line 1470), else samples
`OrbitArcSampler.SampleSegmentArc(orbit, start, end)` (line 1498).

New, a pure decision called ONLY from the arc Prefix, in this order:

```
ArcClip ResolveArcClip(segStart, segEnd, headUT, MapLineGroup? group, period, hyperbolic,
                       boundClearEllipse)
  1. group == null                        -> today: [segStart, segEnd]
  2. head outside [segStart, segEnd)       -> today: [segStart, segEnd]
  3. boundClearEllipse and group is G2     -> stock full ellipse (R6)
  4. not hyperbolic and segEnd - segStart >= period -> stock full ellipse (today's rule)
  5. otherwise (open)                     -> from = max(segStart, head), to = min(segEnd, group.EndUT)
                                             if to - from < 1 s: from = to - 1 s (still from < to)
```

- `boundClearEllipse` is 2.3's helper on the proto's orbit (semi-major axis, eccentricity, the
  reference body's radius, atmosphere depth and SOI radius).
- The hazard on an ellipse is `from > to`, not a short span: `SampleSegmentArc` treats a start
  true anomaly past the end one as a periapsis crossing (`OrbitArcSampler.cs:104`,
  `NeedsPeriapsisWraparound` = `fromV > toV`, `GhostOrbitLinePatch.cs:1358-1359`) and draws nearly
  the whole ellipse. Step 2 keeps the head inside the segment and the group end after the head
  (half-open groups), so `from < to` holds, and step 5's guard keeps a 1 s floor against rounding.
  As built, a head at or past the stop (past the chain run's data end, or past an owner answer's
  stop, `DrawStopUT`) gets `to` = the head, so the floor makes a 1 s arc BEHIND the head, never an
  empty one: it keeps the sampler safe, not the drawing right. The wiring (step 6) reads
  `To <= head` as "nothing ahead" and draws no arc (`MapGroupLeftoverTests`).
  A zero-length sample is still `Sampled` (all points equal), so it is no flash risk.
- The bounds helper `TryGetVisibleOrbitBoundsForGhostVessel` is NOT changed: it is shared with the
  icon drive (`GhostOrbitLinePatch.cs:217`) and with `GhostOrbitArcCheck`; clipping there would move
  the icon and the line visibility (check C2).
- The drawn-arc tap for the `DumpMapGeometry` verb records what was drawn, so map-geometry dumps
  follow without change.

As built (step 6, `GhostOrbitLinePatch.cs` `GhostOrbitArcPatch`, after the fix-up): after the
bounds read and the parabolic check, the Prefix reads the stored answer (2.8 "As built (step 6)")
and the vessel's facts, and takes ONE pure decision, `MapLineGroups.DecideGhostArcDraw(pid, facts,
answer, head, segStart, segEnd, period, hyperbolic, liveSma, liveEcc)`, returning an
`ArcDrawPlan`:

- `StockStay`: no fallback fact, the stored `StockLinePid` is this pid (the forward pass's stay
  test, 3.2 "As built (step 6)"), and the live orbit stock would draw has the shape of the conic
  that stay test read (the answer carries its `StaySma` / `StayEcc`; `MapLineGroups.IsSameConicShape`,
  shape only, with the sma and ecc tolerances of the map display's same-orbit rule: sma within
  max(10 m, 1e-6 of it), ecc within 1e-5; the rule's body and angle checks are not taken on
  purpose, since a false refusal would cost the ruled full ellipse while a false pass after a pure
  plane change costs at most one lifecycle tick of the old orbit's full ellipse, which is what
  stock drew before the check):
  `return true`, stock draws the complete ellipse; when the stored span is under one period it
  logs `Arc full stay: pid= rec= span= period= scene=` (every 5 s per pid). The Prefix decides no
  stay of its own. A live orbit of another shape (the map vessel's creation seed, or the previous
  conic until the map lifecycle applies the head's one on its own cadence: FRM-2's first flight read
  the terminal orbit's `period=78508.2` on the parking stay, 7.3) is never drawn whole for the
  stay: the plan is `Sample` as without a stay, flagged `StayNotLive` and logged `Arc stay not live:`.
  What is drawn on such a frame is the STALE live orbit, clipped as any non-stay line: a head-to-stop
  arc (`clipFrom=head`; FRM-2's guard flight `2026-12-04_2133` read `Arc clip ... sma=8200000 ...
  clipFrom=head clipTo=segment clipFromUT=281.2 clipToUT=581.2` 1 ms after its first not-live line)
  or the stored segment. It lasts until the map lifecycle applies the head's conic, at most one
  lifecycle tick: 0.25 s of real time in the Tracking Station (`ParsekTrackingStation.cs`
  `LifecycleCheckIntervalSec`), 0.5 s in the flight map, shortened under warp
  (`ParsekPlaybackPolicy.ResolveMapOrbitReseedIntervalSec`). Before step 6 the same frames drew the
  same stale orbit clipped to the segment, so this is no new wrong line. Fixed 2026-12-06 (todo
  MAP-GHOST-ORBIT-APPLIED-ON-A-TICK): the flight reseed and the Tracking Station lifecycle also run
  in the Update of the frame a head crosses an edge of its applied conic
  (`GhostMapPresence.AnyGhostHeadCrossedAppliedSegmentEdge`, an edge, so a head past its last conic
  never runs them every frame; a loop-shifted ghost fires once per conic end and is armed again only
  over a second inside a conic, since a span clock held at a conic's end rewrites its live-frame
  bounds to the live clock every tick, todo LOOP-MAP-LINE-DARK-AT-JOIN), so the conic is applied before this LateUpdate. A burn has no
  applied conic to cross; its end is the start of the next one, noted by the state-vector update
  (`AnyGhostHeadReachedItsNextConic`, todo MAP-LINE-DARK-AFTER-A-BURN, 2026-12-25). A creation seed
  whose applied bounds the head never crosses (a map vessel seeded on another orbit before its head
  reaches a conic) is no edge and may keep its one tick; FRM-2 shows which.
- `StockFullPeriod`: a line stored over a period or more (today's rule), fallback or not.
- `Sample`: the sampler draws `[FromUT, ToUT]` (mapped to the recorded clock exactly as today's
  bounds; the facts guarantee a zero epoch shift on a grouped line): the clip of
  `MapLineGroups.ResolveGhostArcClip` with the answer's group and run data end and no stay
  (`ResolveArcClip`, except that an open clip with `To <= head` keeps today's segment span), or the
  segment itself on a fallback. That keeps today's shape where 3.3 above says "draws no arc":
  hiding the line would change a stock line's visibility, which 3.7 leaves to today's branches.

After the plan the Prefix never reads the bounds again (source gate): the sampled window, the
drawn-arc tap and the `Arc clip` line all read `plan.FromUT` / `plan.ToUT`. The line ends with
`clipFrom=head|segment clipTo=group|segment clipFromUT= clipToUT=`, where `clipFrom=head` means
the sampled start is after the stored segment's start and `clipTo=group` that the sampled end is
before its end, both computed from the sampled values. The arc lines build nothing on a frame that
prints nothing: each line's rate key is composed once per pid (`ArcLog`, a log-only per-pid state
capped at 512 pids, lifetime `process`), and the text is formatted only on a print
(`ParsekLog.VerboseRateLimitedComposed` with a static formatter).

The bounds helper, the icon drive and `GhostOrbitArcCheck` are unchanged (C2), and no
`RecordLineIntent` stamp is added (C5): only the shape of a line the bounds already show changes.
The forward pass reads the same decision for its stay test (3.2 "As built (step 6)").

### 3.4 Forward arcs: the transfer arc while the ghost is on its burn

Today `SelectForwardArcSegmentIndices` (`ForwardArcs.cs:287-309`) picks conics inside
`[winStart, winStop]` other than the head's, the renderer draws each cached arc whole
(`GhostTrajectoryPolylineRenderer.cs:3240-3266`), and `ShouldForwardDrawCurrentArc`
(`ForwardArcs.cs:272`) adds the head's own conic for a ghost with no map vessel.

New:

- Selection runs over `[head, group.EndUT]`. On a transfer burn leg the transfer conic(s) up to the
  SOI change are in the head's group (R3), so they are selected and drawn ahead of the burn: the one
  clause of the 2026-12-01 rule the ruling replaces. A conic in the next body is in the next group
  and is never selected (R7). Inside a stay group, same-orbit conics are not selected (the ellipse
  is already drawn).
- Cached arcs keep the UT of each sample, computed once at sampling. A partial draw sets the arc
  line's `drawStartIndex` by binary search on those UTs (the forward arcs already use
  `drawStartIndex` / `drawEndIndex`, `GhostTrajectoryPolylineRenderer.cs:3755-3756`); the cache key
  (`BuildForwardArcKey`) is unchanged, so nothing is re-sampled per frame.
- The current arc of a ghost with no map vessel (Destroyed and the other ineligible terminals): an
  open piece is drawn from the head; a stay piece is drawn as 3.5's ellipse.

### 3.5 The ellipse of a stay with no stock line

A stay piece shows its full ellipse even when stock draws none: the ghost has no map vessel, or the
head is on a traced stretch of the stay (stock's line hides there, because the visible bounds do not
hold the head).

- Elements: the stay piece's own, stored (a conic of the piece, or the section's `FirstOrbit` /
  the opening maneuver's `After` with `HasElements`) or measured (the Profile's measured tier,
  4.8.1, built as Profile step 3). A measured set is lowered without the body's initial rotation
  ("it turns the whole frame about the polar axis, which moves the node and nothing the analyzer
  reads", 4.8.1), so its node is not stock's: the map adds the body's initial rotation back to its
  longitude of the ascending node before drawing, and a cell proves it on a stored orbit read
  through the measured path. A piece with no bound, clear elements draws no ellipse, only its
  traced line ahead of the ghost (3.2), one lap ahead (Q1 taken as (b), 8.1).
- Who samples it: the forward pass, once per stay piece, `OrbitArcSampler` over one full revolution
  of the elements, into `forwardArcCache` under a key of the recording id, group index, piece index
  and an elements hash.
- Which pass draws it: the forward pass, as a forward arc, so it never touches
  `drewNonOrbitalLegRecordings` (forward draws are kept apart from the ownership publish,
  `GhostTrajectoryPolylineRenderer.cs:158-161`).
- No double with stock: it is drawn only when no stock line can show this stay this frame, read
  with the same predicates the line uses: the ghost has no map vessel, or
  `TryGetVisibleOrbitBoundsForGhostVessel(pid, head)` (read only) does not hold the head. When the
  head is on a stored conic of the stay and a map vessel exists, stock draws it (made full by 3.3)
  and this ellipse is not drawn.

As built (step 7, branch `mapline-step7-local`, 2026-12-04). 3.4:

- The selection runs over the run window (3.1), which in a group is `[head, group.EndUT]`; a conic
  of the next group is past the stop and is never selected. Inside a stay the forward pass passes
  the stay's elements to `SelectForwardArcSegmentIndices` (`skipStayOrbit`, `stayOrbit`), which
  leaves out every conic of the same shape and place (`IsSameStayShape`, 50 m) only when the run
  window counts the stay as drawn (`StayEllipse`: stock's full line or the forward ellipse).
- `RefreshForwardArcs` fills `ForwardArc.sampleUTs` once, at sampling, from the sampled eccentric
  (or hyperbolic) anomalies by Kepler's equation (`FillArcSampleUTs`; a buffer allocated only on a
  cache miss; null when the conic cannot be timed). `DecideForwardArcDrawStart(grouped, sampleUTs,
  head)` sets `drawStartIndex` by binary search (`MapLineGroups.ForwardArcSampleIndex`), only for a
  member with a group; a fallback, a loop and an arc with no sample UTs draw from 0 as before.
  `BuildForwardArcKey` is unchanged. A seam bridge's join clip keeps the later of its own start and
  the head's, and its end never falls below start + 1 (`TrimArcUnderBridge`, step 7 fix-up). A
  conic stored over a revolution or more draws whole with no head clip (`ArcSpansARevolution`, step
  7 fix-up): its samples cover one lap only, so a head index would have pinned the clip at the last
  pair. A clipped arc logs `Forward arc clipped:` (7.1).
- The current arc of a ghost with no map vessel: an open piece is that arc drawn from the head; on a
  stay piece the stay's ellipse (3.5) is drawn and the same-shape current arc is left out.

3.5:

- Who has no stock line (`DecideStayEllipse`, pure; read by `StockLineFullAtHead` with the same
  member pick and pid facts as the stay test): pid 0 with an ending that can never have a map vessel
  (`ShouldForwardDrawCurrentArc`, reason `no-map-vessel`); a map vessel whose stock line does not
  show at the head this frame (`traced-stretch`, read as in the next bullet); or a stock line the
  stay test counted as full whose live orbit is another conic (`stock-not-live`). Not drawn: a pid of 0 whose ending will get a map vessel
  (`map-vessel-pending`), a map vessel with an arc fallback fact (`fallback-fact`), stock's own full
  line (`stock-line`), a head past the closing change's first burn (`orbit-change`), an open piece
  (`open-piece`), a non-orbit group (`not-orbit`).
- When the stock line shows (step 7 fix-up, review blocker). The stay test counts a stock line only
  when it shows at the head this frame, decided by the pure `DecideStockLineShowsAtHead` from the
  line Postfix's own predicates in its order: hidden when a Director traced path owns the pid this
  frame or the member's head leg draws (the walk's own publish, `IsPolylineOwningGhostPhase`, once
  the walk has passed the member; before that, the member's cached legs read the way the walk gates
  its head leg); shown when the applied visible bounds hold the head and the Director drives the
  pid; with body-frame bounds, hidden past or before them except the parking hold past the end on a
  finite ellipse, hidden when applied bounds exist and do not hold the head, else shown
  (`visible-body-frame`); with none, hidden while the Director tracks the pid. It does not read the
  post-polyline-release grace (a Patches constant the Display module may not name). It reads the
  below-atmosphere hide since 2026-12-06 (`StockLineShowFacts.BelowAtmosphere`, through the
  Postfix's own predicate `GhostMapPresence.IsOrbitLineBelowAtmosphere`, before the Director's
  show as the Postfix checks it): a closed conic stored over a period counts as a full stay
  whatever its periapsis (`ResolveArcClip`'s full-period branch), so an atmosphere-dipping one (a
  packed background vessel, `packedInsideAtmosphere`) was read as shown while the Postfix hid it,
  and the same-stay skip then dropped the later conics of its shape (todo
  MAP-STAY-TEST-IGNORES-BELOW-ATMOSPHERE-HIDE, closed). A line that does not show is never counted as the stay
  (`StockLineFullAtHead` returns false), so the ellipse draws (`traced-stretch`), and the forward
  pass's same-stay conic skip applies only when the stay is drawn by one of the two. Before the
  fix-up a traced stretch whose visible bounds were carried across the gap
  (`TryGetOrbitWindowForMapDisplay` carries across equivalent conics) counted the hidden line as
  full: neither the line nor the ellipse drew, and the skip dropped the later conic (cell
  `MapGroupStep7Tests.StayEllipse_TracedStretchInsideCarriedBounds_IsDrawn`, group Orbit [100, 1000)
  closing burn at 900, conics [100, 300) and [400, 600) of one shape, head 350). The mirror (no
  applied bounds, body-frame bounds holding the head, no leg drawn) shows the line and draws no
  ellipse (`DecideStockLineShowsAtHead_FollowsTheLinePostfixsBranches`). The one frame kind left
  with neither: the release grace, at most `PolylineReleaseGraceSeconds` (1.5 s) after a polyline
  releases the pid, in the Postfix's no-bounds branch, where the stay test is never full.
- Not-live frames, decided: the Driver runs before `OrbitRendererBase.LateUpdate` and the map
  lifecycle sets ghost orbits only in Update, so the Driver's live read
  (`GhostMapPresence.TryGetGhostMapOrbitShape`) and the arc Prefix's are the same orbit object in
  the same frame. The ellipse is drawn exactly on the frames the Prefix refuses the whole-ellipse
  stay draw (`Arc stay not live:`), and an unread live orbit counts as stock's line (no ellipse),
  so the stay ellipse is never drawn twice. Stock still draws its STALE live orbit beside it on such
  a frame, for up to one lifecycle tick where no edge is crossed, such as at creation (todo
  MAP-GHOST-ORBIT-APPLIED-ON-A-TICK applies the conic in the crossing frame since 2026-12-06):
  clipped to the
  visible bounds, or, when the bounds span is at least the stale orbit's period (the full-period
  path of `DecideGhostArcDraw` or `ResolveGhostArcClip`), the stale orbit's full ellipse. FRM-2's
  `Stay ellipse drawn:` (stock-not-live) and `Arc full stay:` lines 17 ms apart are two frames, not
  one: the ellipse frame is a not-live frame, and on the next the live orbit is the stay's, so stock
  draws the full stay and the ellipse is not enqueued. No new `RecordLineIntent` stamp site.
- Cut at the closing burn (found by the step 7 review, fixed 2026-12-06): the ellipse stops at the
  closing maneuver's `FirstBurnStartUT` (`orbit-change`), and so does stock's full stay:
  `MapLineGroups.StayPieceEndUT` is the one stay end, read by `DecideStayEllipse` and by
  `ResolveArcClip`'s bound-and-clear FullEllipse branch (so by `DecideStockLineFullAtHead` too);
  past it the conic is drawn from the head. The over-a-period branch is today's rule and is not
  cut. Reachable only when a stored conic overlaps the burn; no lane shows it. Todo
  MAP-STAY-FULL-NOT-CUT-AT-CLOSING-BURN (closed).
- Elements: stored first (a stay conic of the piece, else the group's start orbit with
  `HasElements`), else measured (built 2026-12-06, todo MAP-STAY-ELLIPSE-FROM-MEASURED-ORBIT,
  closing step 7's departure). The measured tier keeps the Lambert state of the pair's first point
  (`MeasuredOrbit.Elements.StatePosition` / `StateVelocity` at `StateUT`, the position and the
  solved velocity, never a stored point velocity, finding F3); `MeasuredOrbitStoredFrame.TryToStoredFrameSegment`
  turns it into full classical elements (`TwoBodyOrbit.TryCreate`: node from the angular momentum,
  argument of periapsis from the eccentricity vector, mean anomaly at `StateUT`, the epoch), adds the
  body's initial rotation to the node (stock `CelestialBody.initialRotation`, read live by
  `ReadBodyInitialRotationDeg`; the measurement frame drops it, 4.8.1) and checks the result by a
  round trip: its stored-frame position at the epoch is the state turned by that rotation. The
  result is a stored-frame `OrbitSegment` (the frame of `TwoBodyOrbit.TryCreateFromSegmentStoredFrame`,
  so the one Zup crossing stays in `TwoBodyOrbit`'s segment I/O). `TryMeasuredStayElements` takes it
  only when the start orbit reads in orbit by the Profile's margin-aware `ProfileOrbit.Kind` (2.3)
  and the lowered elements pass the stay test on the group's body; it is drawn exactly like stored
  elements and logs `tier=measured`, with one difference: a measured stay draws with no map vessel
  even while its ending will get one (`reason=no-map-vessel`, never `map-vessel-pending`), because
  no map vessel can show a stay that has no conic (the Tracking Station makes none before the
  terminal orbit, `before-terminal-orbit`; FRM-4's first flight drew nothing for the whole stay).
  The lowered segment's `startUT` / `endUT` are the measurement pair's (about
  180 s), not the stay's; the ellipse is drawn whole regardless, so they show only on the
  `PolylineForwardArc` render-trace marker. A refusal logs `Stay ellipse refused: ... reason=measured-only
  measured=<why>` (`no-rotation-source`, `initial-rotation-unknown`, `not-in-orbit`, `no-state`,
  `not-stay`, `round-trip`, a `MeasuredOrbit` refusal) and keeps its traced line (3.2). A stay with
  no elements of either kind logs `reason=no-elements`. Live proof owed: lane
  `FRM-4-measured-stay-ellipse` (preset `measured-stay-map`, a Kerbin parking orbit flown as
  physics points only; authored 2026-12-06; its first flight 2026-12-06_1838 was the pending
  case above).
- Sampled once per stay piece by `OrbitArcSampler.SampleFullRevolution` (E from 0 to 2 pi) into
  `forwardArcCache` under the recording's own stay key (`StayEllipseDictKey`), keyed by
  `StayEllipseKey` (group index, piece index, `StayElementsHash` of the shape and place); a steady
  frame compares the key as a value and resamples only on rotation drift. Drawn as a forward arc
  (`fullRevolution`), never touching `drewNonOrbitalLegRecordings`, counted apart (`stays=` on
  `Forward arcs drawn:`, never in `count=` or the run census `runArcs+=`, so FRM-2's, FRM-3's and
  FW-23's census clauses do not read it). Logged `Stay ellipse drawn:` / `Stay ellipse sampled:`.

### 3.6 Seam bridges

`DecideSeamBridges` keeps its rules; `IsBridgeConicOutsideDrawWindow(segStart, segEnd, head,
drawStop)` (`SeamBridges.cs:433-438`) receives the group's end as `drawStop`. So the bridge from the
transfer burn leg to the transfer conic is armed (both are in the group), and a bridge into the
next group's conic is not. A full-loop closed orbit is still skipped by `DecideSeamBridges`.

As built (step 4): `DecideSeamBridges(scene, surface, drawFrame, head, winStop)` is called with the
window's stop, so a grouped run passes the group's drawing stop (`DrawStopUT`, 2.8) and a fallback
run today's stop; nothing else in the bridge code changed. Cells:
`IsBridgeConicOutsideDrawWindow_GroupEnd_ArmsTheBurnToArcBridge` (a transfer burn's bridge into
the transfer conic is armed with the group's stop and not with today's) and
`RunDrawWindow_GroupedTransfer_DrawsNothingInTheNextBody`.

As built (step 6), the step 5 review's carry-over: a bridge leaves a leg at its first or last
sample, and step 5's note (3.2) that `IsBridgeConicOutsideDrawWindow` catches every clipped-away
end does not hold for every clip. Read from the code:

- The head leg's bracket pair (a stay drawn as an ellipse, the head on the leg) is reachable only
  at an instant: `StayEllipse` needs the head on a stored conic, and the leg builder splits legs at
  the orbital cover of the above-surface conics, so a head strictly inside a leg is on no such
  conic. At the shared instant (head = leg end = conic start) the end sample is the bracket's and is
  drawn.
- The orbit change ahead of a stay drawn as an ellipse IS reachable: a leg that starts with a
  same-orbit coast (the stored conic ends, physics resumes, the burn starts later) is drawn from its
  first burn's start, so its sample 0 is not drawn, while the conic before it (a stay conic that
  ends ahead of the head and starts before the stop) passes `IsBridgeConicOutsideDrawWindow`
  (`IsBridgeConicOutsideDrawWindow(1100, 2000, 1000, 3040)` is false): the bridge would float. Step
  6 widens `StayEllipse` (3.2), so more stays reach it.

So every bridge candidate carries its leg's clip (a run leg its `fwdClip`, the head leg the clip
`ApplyHeadLegClips` gives it, none for the boundary-overlap secondary), and `DecideSeamBridges`
skips a side whose end sample the clip leaves undrawn (`IsBridgeLegSideDrawn`, through the same
`ResolveLegDrawWindow` the leg draw uses), logging `Seam bridge skipped (leg end not drawn): rec=
leg= side= clipFrom= clipTo=`. Nothing changes for a leg drawn whole. Cell:
`GhostOrbitArcClipTests.IsBridgeLegSideDrawn_OnlyADrawnEndBridges`.

As built (smooth curves, todo MAP-SEAM-BRIDGE-SMOOTH-CURVES, 2026-12-06): the bridge's shape, length
and geometric gates changed; the window, adjacency, clip and intervening-leg rules above did not.

- Where the seam is measured. `DecideSeamBridges` arms a bridge for every adjacent conic and runs no
  geometric gate: it runs before the legs draw and cannot know where a leg will be drawn. The draw
  (`TryDrawSeamBridge`) measures the seam on the leg's DRAWN end (its fresh `scratchScaledSpace`,
  conic-anchored when the anchor took the leg, body-fixed otherwise, turned to its seam when it is
  a forward leg after an orbit: see "As built (forward seam turn)" below) through
  the pure `MeasureDrawnSeam`. The decide pass used to read the leg end through
  `GetWorldSurfacePosition` at the body's current rotation, while an anchored future leg is drawn at
  its own UT on its conic: for Mun 6 (a future leg 4040 s ahead on Kerbin) the angle read Kerbin's
  spin over 4040 s, 67.5 deg, and the bridge was refused as "angle too large" or "overshoot", or a
  redundant one armed. Measured as drawn, an anchored leg meets its conic and draws no bridge.
- Bands, on the drawn seam: an angle above 45 deg (`BridgeMaxAngleRadians`, or non-finite) skips as
  discontinuous data; a gap of at most 0.1 deg (`BridgeMeetFloorRadians`, gap length over the local
  radius, so a purely radial gap counts too) skips as already meeting; the signed-gap rule
  (`IsSeamGapAhead`) skips an overshoot; everything else draws one curve. The 5 deg merge-slice
  floor and the 0.5 deg chord floor are gone with the two shapes they chose between.
- Length. The bridge joins the conic `ComputeBridgeJoinLength` along it: 3 x the seam gap
  (`BridgeJoinGapFactor`) plus the conic's travel over the recorded seam time gap, clamped to
  [0.01, 1] x the local radius; `ResolveBridgeJoinIndex` walks the conic's samples to that length
  (at most `BridgeMergeSampleCount` = 60). A drawn bridge trims its cached arc to that join index
  (`TrimArcUnderBridge(atLegStart, len, joinIndex, ...)`), so the conic's lead-in is replaced, never
  double-drawn.
- Samples close enough for the length (todo MAP-BRIDGE-OVER-A-LONG-COAST, 2027-01-01). The samples
  follow the coast (a third of its duration, of one lap at most, in 60 steps; the 180 of a cached arc),
  so a coast of two days has one every 1,029 s, and the first one past the seam was 2,278 km away for a
  wanted 33 km: the bridge was then a straight line through empty space beside the orbit. A join
  more than 1.25 x the wanted length away (`IsBridgeJoinWithinLength`) is therefore not taken: the
  conic is sampled again close to the seam, over that span halved until it covers twice the time the
  length needs at the conic's speed (`ResolveBridgeSpanHalvings`, `ConicSpeedAtRadius`; cached per
  halving, because the length changes a little every frame), at a conic's start and at its end alike.
  The span only gets shorter, so a conic of many laps stays inside a third of one. If even that gives no near
  join, no bridge draws (`Seam bridge skipped (no join near the wanted length)`). Such a join lies between
  two samples of a cached arc, so the arc's drawn end is moved to the join (`TrimArcToJoinPoint`); a
  whole-sample trim would leave a hole as long as the wrong bridge was. A coast whose samples were close
  enough keeps them and its join. The orbit the ship is on is drawn by stock and cannot be trimmed: the
  bridge lies on it over the join length (within 100 m for the flight of the report).
- Shape. `TryBuildSeamBridgeCurve`, a cubic Hermite from the leg's drawn end to the join point: it
  leaves along the leg's last drawn direction and enters along the conic's drawn direction at the
  join (the central difference of the neighbouring samples), both tangents scaled to the chord. A
  radial blend sets each point's radius to the Hermite of the end radii and radial rates, which
  keeps both ends and both end tangents exact while keeping the curve off the body (floor: the
  body radius) and from bulging past the conic. A tangent pointing back across the gap refuses
  the bridge (`Seam bridge skipped (no smooth curve ...)`). Every bridge draws 61 points from fixed
  buffers.
- Logs: every skip and draw rate-limit key carries the side. `Seam bridge drawn:` adds
  `shape=hermite join= gapKm= joinLenKm= joinAtKm= halvings= seamDt= tangentKm= curveDevKm= anchored=`; the angle, meet
  and overshoot skips add `measured=drawn anchored=`.
- Cells: `SeamBridgeCurveTests` (endpoints, tangent continuity at both ends, no dip into the body,
  length monotonic and bounded, join walk, the Mun 6 measurement and a source gate on where the seam
  is measured), the reworked `GhostTrajectoryPolylineBuildTests.SeamBridge*` cells and
  `MapGroupStep7Tests.TrimArcUnderBridge_TrimsToTheJoinIndex`.

As built (forward seam turn, todo MAP-FORWARD-ONESIDED-LEG-ROTATED, 2026-12-20): a forward leg
with an orbit before it and none after it (a descent after an incoming hyperbola, a reentry after a
suborbital coast) is not taken by the conic anchor (one-sided, `TryAnchorLegToConicSeam`) and was
drawn body-fixed at the live rotation. The orbit before it is inertial and ends where the ship was at
the seam, so the leg's start sat omega * (seam - head) around the body from it, and the bridge
spanned that turn as a bend (the second Duna rewatch: 10 to 26 deg, 52 to 552 km on the Kerbin
approach) or was refused and the line broke. Frames: the conic is the inertial side; a body-fixed
point at longitude lon is drawn at world azimuth lon + theta(t) with theta growing with time (the stock
bodies turn prograde, eastward), so drawing it at the head's rotation puts it where it was at the
head, not where it is at the seam.

- Which legs turn (`ResolveForwardLegSeamUT`, pure): the forward pass walks the run's legs in time
  order, the head leg included, and carries one state (`ForwardSeamCarry`). A leg with a conic of
  its own recording on both sides is the anchor's (no turn). A leg on the previous leg's body with
  no conic of the run between them continues its stretch and takes its seam, so the reentry piece
  after a descent turns with it and the two still meet. A leg that starts where a same-body conic of
  the run ends (within `BridgeMaxSeamGapSeconds`, the bridge's adjacency; the run's conics, because a
  deorbit opens its own chain piece) takes its own start as the seam. Anything else (a launch ascent,
  a stretch with no orbit before it) has none. A skipped member breaks the stretch.
- How much (`ForwardLegSeamSpinSeconds`, `SeamTurnedLongitude`): `seam - head` seconds of the body's
  spin while the seam is ahead of the head, added eastward to each point's drawn longitude
  (`BodyFixedLongitudeAtUT` with the seam as basis and the head as clock, the same rule the two-sided
  anchor's inertial recapture uses per point). The whole stretch turns rigidly: it keeps its body-fixed
  shape and its landing site, placed where the site will be when the ship reaches the seam. The turn is
  exactly 0 once the head reaches the seam (the leg is then the head's own, drawn at the live rotation
  like the ghost on it), so nothing jumps at the crossing. The head, not the live clock: in a looped
  replay the leg and its conic are drawn for the head (the loop turn-back and the turned map tail);
  the two coincide outside a loop.
- Only forward legs turn (`PendingLegDraw.seamSpinSeconds`, set at the one forward enqueue; every other
  leg passes 0 and draws byte-identically). An anchored leg ignores it (the anchor recaptures from the
  raw points).
- The mirror: a leg with an orbit after it (an ascent, a deorbit burn the head is on) is not turned
  rigidly. At the live rotation its END is omega * (end - head) from the next conic's start (lane
  MAPBR-1 read 10.4 to 10.1 deg, 124 to 120 km on the B4 deorbit leg), and turning it rigidly to its
  end seam would only move the gap to the ghost. A grouped run draws it in space instead, sample by
  sample (3.8); a run with no group (a loop, 2.8) keeps the live rotation and the bridge.
- Logs: `Forward leg turned to its seam: rec= leg= [start,end] body= seamUT= headUT= spinS= turnDeg=`
  (rate-limited per recording), and every seam bridge skip and draw line ends with `seamTurnDeg=`, the
  turn of the leg as it was measured.
- Cells: `ForwardSeamTurnTests` (the gap is 0 at any head before the seam in an independent frame
  model, the Duna 2.40 deg / 52 km reading reproduced and closed, the turn exactly 0 at and past the
  seam, the sign, which legs turn and the source gate on the wiring). Lane: MAPBR-1's extended tokens.

### 3.7 Group edges: the hand-over

At the frame the head crosses a group edge, the old group's last piece leaves the window and the
new group's pieces enter it. The design adds no proto line toggle of its own:

- A stock line's visibility is decided by the same branches as today (the bounds helper is
  unchanged); only the SHAPE of a visible line changes (clip start, or full ellipse for a stay).
  `MapRenderTrace.IsLineBlink` (`MapRenderTrace.cs:1115-1152`) measures toggles through the pinned
  `RecordLineIntent` stamp sites, so a shape change is invisible to it, and no stamp site is added
  (check C5).
- The leg-to-conic and conic-to-leg hand-overs inside a group are today's, covered by the
  `offWindowCovered` exemption; the conic-to-conic hand-over at an SOI change is today's
  `bodyChanged`. `windowTransitionExempt` and `tracedPathHandoffExempt` are untouched.
- Polylines and forward arcs (3.5's ellipse included) are Parsek's own VectorLines, outside the
  blink detector; they move from one group to the next in one frame because the window is computed
  once per frame from one head UT. The stock-ellipse / 3.5-ellipse hand-over at the edge of a stored
  conic inside a stay is decided by the same bounds read the stock line uses that frame.
- Under high time warp a frame can jump over whole groups; skipped groups are never drawn, and the
  change line counts them (`skipped=n`, 7.1).

The architecture doc's section 14 said `line-blink` carries THREE exemptions
(`design-map-ts-render-architecture.md:734`); the code has four (`MapRenderTrace.cs:1115-1149`).
Fixed in step 8: it now names all four.

### 3.8 A coast flown under physics lies on its orbit, and a climb or a burn ends on the orbit after it

The rule in player words: a stretch of a coast that was recorded point by point (a kerbal outside, a
moment out of time warp) is the same path as the coast around it, so it is drawn on that orbit, and
the kerbal's icon and the ship's icon share the one line. And (owner ruling 2026-12-22): the line of a
ghost that climbs or burns into an orbit runs smoothly from its icon into that orbit.

A traced leg is body-fixed: drawn at the live rotation of the planet, only the point at the head is
where the ship is, and the rest is off its orbit by the planet's spin over the time to it (at Duna
about 6 km for the 18 s of the EVA in todo MAP-LINE-ENDS-AT-EVA). The conic anchor corrects a leg
whose own recording has a conic on both sides; a ship cut into short recordings by an EVA has none.

- Which legs (`DecideLegInSpace`, pure): a leg of a grouped run whose group's nearest conic before it
  and nearest conic after it, on its body and whichever recordings hold them, are the same orbit
  (`MapLineGroups.IsCoastOnOneOrbit` over `MapLineGroup.Conics`,
  `TrajectoryMath.AreOrbitSegmentsEquivalentForMapDisplay`), or a leg of the group that leads into an
  orbit the group draws after it (`MapLineGroups.LeadsIntoOrbit`: a conic on its body starts at or
  after its end and none lies inside it, whatever came before; todo MAP-HEAD-LEG-END-BEFORE-ORBIT).
  Neither when its own recording's conics bracket it (the anchor places that one).
- What the second rule covers: the climb from the pad to the first orbit of the launch group (its end
  was 39 to 70 km from that orbit seen from the pad on the committed launches), a deorbit or injection
  burn whose orbit before it lies in another recording or group, and every stretch of a climb split
  over several recordings, so the pieces still meet. The cost, accepted with the
  ruling of 2026-12-22: that line no longer lies over the ground the ship will pass.
- What it leaves: a landing or a reentry (no orbit after it: seam-turned, 3.6), a climb whose group
  ends with it (the orbit after it is not drawn yet), a surface stay, and a run with no group.
- How: each sample is turned by `its own UT - head` seconds of the body's spin
  (`LegPointSpinSeconds`), so it stands where the ship was in space at that moment. The turn is 0 at
  the head, so the line passes through the icon. No seam turn (3.6) is added on top. The same turned
  points feed the seam bridges and the published head, so both agree with the drawn line.
- The kerbal: an EVA recording has no group of its own (`none:collapsed-to-event`, 2.8). While his
  ship's run (`ParentRecordingId`) has an answer for the same head and his stretch lies on that
  coast, his leg is drawn in space too, from the head on. He gets no line ahead of his own: the
  ship's line passes through him, so there are never two different lines at one spot.
- An EVA straight after a capture burn (cs-career-mun4 at UT 151275.8: an orbit after it, the burn
  before it) is covered by the second rule. Not covered: a stretch with an orbit before it only.
- A burn between two orbits in a loop or route (2026-12-29, todo MAP-BURN-LINE-BESIDE-THE-SHIP-ON-A-TOUR).
  Rule in player words: the burn the ship is on is drawn where the ship makes it, and a burn this
  launch does not make is not drawn. The conic anchor fits a leg between the orbits on both sides, which
  a launch turns by different angles or meets at another place; so the head's own leg takes the ship's
  samples with the launch's turn, in space round the head (`IsDrawnAsFlown`, `Anchor leg: ... basis=flown`),
  and its published head with it. A leg ahead keeps the fit: its place in space is not known across a
  wait. `ReaimedLegFilter` drops a leg the launch flies an arc in place of. Cell: `MapBurnLineTests`.
- Logs (tag `GhostMap`, InvariantCulture, composed, every 2 s per recording, only while true):
  `Line runs past its branch points: rec= headPiece= (<i>/<n>) headUT= ownMembers= added= groupEnd=`;
  `Forward pass skipped (line piece not reached): rec= headPiece= (<i>/<n>) headUT=`; and
  `Leg clipped:` ends with ` inSpace=1` for a leg drawn this way.
- Cells: `MapLinePiecesTests`, `MissionProfileSectionsMapTests.Line_*` and
  `Climb_SeenFromThePad_EndsOnTheOrbitAfterIt`, the wiring gates of `MapGroupDrawGateTests`. Lanes:
  FRM-5 (7.3), MAPBR-1 (the deorbit burn's end on its orbit).

## 4. Worked shapes

What is drawn at each moment, today and after. "Today" is what section 3's "today" paragraphs
produce for the shape, not a flight reading; the fixture profiles are `design-mission-profile.md`
Appendix A, and the synthetic shapes are written out here. Times are mission elapsed (T+) for
fixtures and seconds for synthetic shapes. "Arc" is a stock line clipped by `GhostOrbitArcPatch`;
"leg" is a traced polyline; "ellipse" is a full orbit (stock's, or 3.5's).

### 4.1 Shape A: launch to orbit (mun-landing-recorded, Appendix A.2)

Profile: Ascent from T+0:00:04, circularization burn T+0:03:57 (27 s), Kerbin orbit T+0:04:25 to
T+0:30:37, transfer burn T+0:30:37 (25 s). Groups: G-A1 launch to the circularization burn's end
(G1); G-A2 the Kerbin orbit to T+0:30:37 (the transfer burn leaves it, R3).

| Moment | Today | After |
|--------|-------|-------|
| T+0:01:00, climbing | The ascent leg whole (from the pad, passed part included) and every leg ahead up to the first orbit conic | The ascent from the ghost to the end of the circularization burn |
| T+0:04:10, on the circularization burn | The burn leg whole; the parking orbit not drawn (next orbit) | The burn from the ghost to its end; the parking orbit not drawn (next group) |
| T+0:15:00, in the parking orbit | If its stored segment spans a full period: the ellipse, nothing ahead (icon on a closed orbit). Otherwise the arc of the segment, the same-orbit fragments after it and the transfer burn leg ahead | The full ellipse (a stay piece); nothing ahead |

What else is in G-A2 at T+0:15:00, and what the design does with it: a traced coast right after the
circularization burn (passed, not drawn), the same-orbit conic fragments (`CoalesceSameOrbitFragments`
makes them one; under the ellipse, not selected, 3.4), and the traced stub from leaving time warp to
the transfer burn's start, which ends at the group end. That stub is a thrust-free coast of the same
orbit, so 3.2's stay row does not draw it: no fragment doubles the ellipse, and the transfer burn
itself is the next group's.

### 4.2 Shape B: a parking orbit with a plane change

Synthetic: Kerbin, `a = 700 km` circular (period about 1,958 s), stored conic `[0, 3000)`, a
plane-change burn `[3000, 3040)` (PlaneChange, InOrbit to InOrbit), stored conic at 6 degrees from
3040 on. Groups: G-B1 `[0, 3040)` (the plane change closes it, R4); G-B2 from 3040.

| Moment | Today | After |
|--------|-------|-------|
| 1000, before the burn | The ellipse (span 3000 s over one period); nothing ahead | The ellipse and the plane-change burn leg ahead on it |
| 3020, on the burn | The burn leg whole; the old line hides (its bounds no longer hold the head); the new orbit not drawn | The burn from the ghost to its end; the new orbit not drawn (next group). The old ellipse: 3.5 would draw it (no stock line on a traced stretch), a default from the owner's grouping (1.2) |
| 3500, after | The new ellipse if its segment spans a period, else its arc | The new ellipse |

Fixture form: cs-career-mun4 (Appendix A.1), Mun orbit from T+8:46:46, orbit changes at T+9:59:29
(8 s) and T+10:38:16 (8 s), return burn T+11:13:05. Groups: `[8:46:46, 9:59:37)`,
`[9:59:37, 10:38:24)`, `[10:38:24, 11:13:05)`; the return opens the next group. At T+9:30:00 the map
shows the first Mun ellipse and the first orbit-change burn ahead; today it shows the ellipse alone
(or the arc and the burn, if the segment is shorter than a period).

### 4.3 Shape C: transfer, SOI change, capture (mun-landing-recorded, Appendix A.2)

Profile: transfer burn T+0:30:37 (25 s), corrections T+1:21:02 (19 s) and T+2:12:07 (1 s), Mun SOI
entry T+4:33:10, capture T+5:58:54 (23 s), Mun orbit from T+5:59:18 for 3m1s, Descent from
T+6:02:19, landing burn T+6:24:11 (51 s), touchdown T+6:25:08. Groups: G-C1 `[0:30:37, 4:33:10)`
Kerbin side of the Transfer; G-C2 `[4:33:10, 5:59:17)` Mun side to the capture's end; G-C3 the Mun
orbit to T+6:02:19; G-C4 the descent to touchdown (G4); G-C5 surface.

| Moment | Today | After |
|--------|-------|-------|
| T+0:30:50, on the transfer burn | The burn leg whole (from leaving time warp, passed part included); the transfer conic not drawn (next orbit) | The burn from the ghost, the transfer conic(s) with the correction legs, up to the SOI exit |
| T+1:00:00, on the first coast | The coast's arc from its segment start, the correction leg ahead, stop at the next conic | The coast from the ghost, both corrections and the later conics, up to the SOI exit; nothing in the Mun SOI |
| T+5:00:00, inside the Mun SOI | The hyperbola's arc (segment bounds) and the capture leg ahead | The hyperbola from the ghost and the capture leg to its end; the Mun orbit not drawn |
| T+6:00:30, in the 3-minute Mun orbit, stored conic | The short arc (span under a period) and, since a below-surface descent conic does not stop the line, every descent leg ahead to touchdown | The full Mun ellipse (R6, under one lap); the descent not drawn (next group, R3) |
| T+6:00:30, same, flown in physics (no stored conic) | The leg the head is on, whole: from the capture's end through the descent to the next conic or the leg's end | With known elements (stored on a side, or measured): the ellipse from 3.5, the head's leg as its bracket pair; with none: the traced line from the ghost to T+6:02:19 |
| T+6:10:00, descending | The descent leg whole (passed part included) | The descent from the ghost to touchdown |

### 4.4 Shape D: hand-flown orbit, descent, landing, no time warp

Synthetic: Mun, all points, no stored conic: about 1.5 laps in a 20 km orbit, a 30 s deorbit
maneuver, 600 s of descent, touchdown, all in one recording. Groups: the orbit (G2) to the deorbit
maneuver's first burn's start, then the fall (G4) to touchdown. The orbit is a stay piece only with
elements: today the Profile has none for a points-only coast (Profile step 3, the measured tier,
gives them); a held altitude (Inferred tier) gives no elements.

| Moment | Today | After, with measured elements | After, with no elements |
|--------|-------|-------------------------------|-------------------------|
| Orbiting, first lap | The whole recorded leg the head is on (with no conic, likely the whole flight: orbit and descent) | The ellipse from 3.5; the head's leg as its bracket pair; the descent not drawn | Q1 taken as (b) (8.1): the traced line from the ghost one lap ahead (the circle's period at the held 20 km, about 2540 s), never past the deorbit burn's start; under (a) every remaining lap, overlapping |
| Descending | Same | The descent from the ghost to touchdown | Same |

The orbit run in Shape D crosses no conic, so `ComputeForwardWindow` returns `NoCurrentElement`;
3.1 lets the grouped run draw anyway. The same holds for a hand-flown deorbit whose reentry was cut
into its own row by the version-2 split rule: one falling group (G4) across two chain members, both
drawn from the head to the ground (cell in 7.2).

### 4.5 Shape E: rendezvous and dock (bdock-recorded, Appendix A.3, second tree)

Profile: Circularization ending T+0:05:01, Kerbin orbit from T+0:05:01, Rendezvous from T+2:02:33
(the phasing burn, 8 s; the Profile opens the Rendezvous at that burn's start, `Grouping.cs:366-371`),
Approach burns (3) from T+2:17:16 (20 s in all), Docked T+2:22:38, undock T+2:22:39, End Orbiting.

Groups by G2 (the Orbit -> Rendezvous edge at T+2:02:33 is not a cut; each orbit change closes its
group at its last burn's end): the parking orbit to the phasing burn's end (about T+2:02:41); then
each approach maneuver's end closes a group (the row at T+2:17:16 stands for three burns; how many
maneuvers they form, and their ends, come from `ManeuverSpans`, not from the row); the last piece
runs to the dock (G7's edge); the docked second, a stay of its own; the orbit after the undock. Ships
that fly on together leave the docked group at their transfer maneuver's first burn, as from an orbit
(R3).

| Moment | Today | After |
|--------|-------|-------|
| T+1:00:00, parking | Ellipse alone, or arc plus the phasing leg (by segment span) | Ellipse and the phasing burn ahead |
| T+2:10:00, after phasing | Ellipse alone, or arc plus the approach legs | Ellipse and the first approach burn ahead |
| T+2:20:00, after the approach burns | The approach legs whole as the head reaches them | Ellipse; nothing ahead to the dock |
| After the undock | Stock's ellipse (Orbiting terminal) | Stock's ellipse |

The dock and undock edges are not moved (check C6).

### 4.6 Shape F: crash with a predicted tail (refly-a-recorded-replay-scope pod)

The line is one chain of two members (same `chainId`, `persistent.sfs:697-720` and `:1099-1120` in
`harness/fixtures/saves/refly-a-recorded-replay-scope/`): `32ca5546...` from the Launch Pad
(`startSituation = Prelaunch`, `explicitStartUT = 32.94`, `explicitEndUT = 191.04`), then the pod
`8da7c2c2...` (`191.04` to `2348.55`, Destroyed, no map vessel): predicted coast `[1078.05,
2186.58]` (periapsis below the surface), atmospheric descent `[2186.58, 2348.55]`.

Groups: the stretch before the atmosphere entry reads either SuborbitalHop (a launch whose coast
never reaches orbit, `Grouping.cs:144-145`) or Unclassified "falling with no ascent or deorbit
recorded" (`Grouping.cs:299-300`, the review's reading); the entry reads Reentry. Either way G4b
merges them with the Reentry into one falling group that ends at the line's end, 2348.55 (the
chain's data end). The step 3 flights read the falling group (`group=Fall groupEnd=2348.5
groupSrc=profile`, 7.3).

| Moment | Today (FW-23 / RF-7M readings) | After |
|--------|-------------------------------|-------|
| 1500, on the coast | The current arc drawn whole by the forward pass (`arcs=1`, `[1078.05, 2186.58]`), the descent leg ahead, `drawStop=Infinity` | The arc from the ghost to 2186.58, the descent leg ahead, `drawStop=2348.5` |
| 2250, descending | The descent leg whole; `runArcs+=0 drawFrom=<head>` | The descent from the ghost to the impact; `runArcs+=0 drawFrom=<head>` |

### 4.7 Shape G: the FRM-2 burnless preset (`frm-passed-orbits`)

Synthetic (`SyntheticRecordingTests.cs:8716-8840`): ascent points to 281.16, then four burnless
Kerbin conics `[281.16, 581.16)` `a = 700 km`, `[581.16, 881.16)` 720 km, `[881.16, 1781.16)`
8,000 km e 0.9, `[1781.16, 2681.16)` 8,200 km e 0.88; Orbiting. All bound and clear (the third's
apoapsis is about 15,200 km, inside Kerbin's SOI), no burn, so the Profile reads one Orbit section
after the ascent (`BeginFromOrbit`, `Grouping.cs:293-294`), and G2b cuts it into four groups.

| Moment | Today | After |
|--------|-------|-------|
| 400, first conic | Its arc `[281.16, 581.16]`, `drawStop=581.2`, `runArcs+=0` | Its full ellipse; `drawStop=581.2`, `runArcs+=0` |
| 1200, third conic | Its arc, `drawStop=1781.2` | Its full ellipse; `drawStop=1781.2` |

If the plan gives no usable answer for this preset, the recording falls back to today's window and
FRM-2's pins hold the same way (7.3).

## 5. Interactions and exclusions

| Area | Decision | Reason |
|------|----------|--------|
| Loops (loop units, mission loop units, standalone Recordings-tab loops of any interval unit, overlapping or not, loop-synced children, loop-shifted bounds) | Fallback, decided per frame (2.8) | The Profile's UTs are recording UTs; a loop cycle shifts them. Ruled: loops keep their own rules. Toggling a loop after the groups are built takes effect the same frame. |
| Re-aim and descent-trigger members (`IsDescentTriggerMember`, `ForwardArcs.cs:169`; the C4 clamp) | Fallback (they are loop units) | A re-aimed conic is not the recorded one the Profile read; the C4 clamp stays the guard. |
| Overlap copies | Fallback, per frame (2.8) | They are loop playback. |
| The predicted tail | Part of the last group: a group's end is clamped to the chain's data end, predicted tail included; if the Profile line ends before the tail, the last group extends over it | The tail is the authored surface past the last section (rulings Q1a / Q2); the endpoint ends it where it ends. |
| Ghosts with no map vessel | Same rule; the forward pass draws what stock would (3.4, 3.5) | Destroyed ghosts must read the same as eligible ones; no new ProtoVessel (check C1). |
| The Tracking Station | Same rule, same code | The renderer and the arc patch already serve both scenes (FRM-2 flies in the Tracking Station); the ruling names both. |
| Far watch and Mission Rewatch | Same rule; no special case for the watched ghost | The ruling has no exception for it; option D stays a possible follow-up. A rewatch replays committed recordings at their own UTs. |
| Supply routes | Fallback, per frame (2.8) | A route run is re-timed like a loop unit; ruled with loops. |
| Air passes (Aerobraking, Aerocapture) | G5: up to the next dip's exit (Q2 taken as (b) by the supervisor, 8.1) | Not ruled by the owner; Q2. |
| High time warp | Groups the head jumps over are never drawn; the hand-over is one frame; counted in `skipped=` | R5 and R7 leave nothing to catch up. |
| Performance with many ghosts | Per drawn recording per frame: one dictionary read for the slice, one for the line's groups, one binary search; per proto ghost in the arc Prefix: the same; zero per-frame allocations. A tree is built through `BuildAnalyzedLines` (no rows), lazily, at most one per frame, when `RecordingSectionCacheKey` moves | The rule draws fewer lines than today; the analyzer run is the only cost and it is bounded and cached. |
| The Director's phase labels (`PhaseKind`: Ascent, DepartureLoiter, SoiDeparture, ...) | Unchanged; groups do not read them and they do not read groups | They are cosmetic, outside the parity set. |
| A ghost the player cannot see (the flight engine would not show it now, for example because its vessel is the live one) | No line at all | `GhostPlaybackLogic.ResolveMapLineGhostHideReasonForRecording`; `design-map-ts-render-architecture.md`, "No ghost line for a ghost the player cannot see". |
| EVA kerbals | Fallback | The Profile's EVA lines group differently (`GroupEva`); nothing in the ruling names them. A kerbal out in the middle of his ship's coast is drawn on that coast (3.8). |
| Debris | Fallback unless the debris recording is a piece of a drawn line | Debris has no line of its own in most trees (`not-on-a-line`); the debris rule is not moved. |

## 6. What must not move (checks)

| # | Check | How it is held |
|---|-------|----------------|
| C1 | Map vessel and Tracking Station entry eligibility (`IsTerminalStateEligibleForMapPresence`) is unchanged; no new ProtoVessel. | Existing cells; no edit to `GhostMapPresence` (step 6 adds one read-only predicate, `IsOverlapInstanceVesselPid`). |
| C2 | `TryGetVisibleOrbitBoundsForGhostVessel`, the icon drive and `GhostOrbitArcCheck` are unchanged. | A source gate: the head clip is called from `GhostOrbitArcPatch.Prefix` only; the renderer calls the bounds helper read-only. Step 6: no edit to the bounds helper, the icon drive or `GhostOrbitArcCheck`; `MapGroupDrawGateTests` holds the Prefix to its one bounds read and the arc decision to the Prefix and the forward pass's stay test (which reads the bounds only). |
| C3 | Marker authority (`ShouldDrawNonProtoMarkerForGhost`, the icon floor, `ghostsWithSuppressedIcon`, `IsIconSuppressed`) is unchanged; the marker rides the leg at the ghost. | `points3` and `scratchScaledSpace` stay full; the head's leg always draws its bracket pair; existing anchoring cells. Step 5: `MapLegDrawRangeTests.MarkerRide_StaysOnTheDrawnRange`, `ResolveLegClip_HeadLeg_AlwaysDraws`; no marker code changed but the extracted `ResolveMarkerBracket`. |
| C4 | `drewNonOrbitalLegRecordings` is published on an actual draw only; a partial draw keeps at least two samples; forward arcs (3.5's ellipse included) never publish. | `ResolveLegDrawIndexRange` cells. Step 5: the head leg's enqueue and publish (`WillLegDraw`, `anyDrawn`) are untouched, the clip is applied after them and only narrows the range (`ResolveLegDrawWindow_WholeLegWithoutAClip`, `ResolveLegClip_HeadLeg_AlwaysDraws`). |
| C5 | No new `RecordLineIntent` stamp site; `IsLineBlink`'s four exemptions untouched; no `line-blink` on the non-loop lanes RF-7M, RF-7T, RF-8, S1.6-render-parity, V1-map-dwell-mun-orbit, VN-13. | `LineBlinkWindowExitExemptionTests`; the lanes flew PASS on the step 5, 6 and 7 builds and the step 7 fix-up build (7.3). Step 6: the Prefix changes only the shape of a line the bounds already show (a full ellipse returns to stock, as the full-period branch always did); the gate reds a `RecordLineIntent` in `GhostOrbitArcPatch`. |
| C6 | The debris rule, dock and undock edges, and the below-surface conic rule (`IsOrbitSegmentBelowSurface`) are unchanged. | Existing cells. |
| C7 | Loops (mission loop units and standalone Recordings-tab loops, any interval unit, overlapping or not, every cycle), re-aim, overlap copies and routes are byte-identical, including when toggled after the groups were built. | Per-frame fallback (2.8); the existing loop cells pass unchanged; the toggle-after-build cell; `MapGroupLoopRunTests` (a standalone loop on its replay cycle and its first pass, a non-overlapping auto-interval loop, a chain with one looping member, a loop-synced child, and the mirror: the loop switched off gets its group) and `MapGroupFallbackTests.LoopFact_FallsBack_AfterUnitAndOverlap`. |
| C8 | A recording with no group draws exactly today's window. | Every existing `ResolveDrawStopUT_*`, `ResolveDrawFromUT_*`, `RunDrawWindow_*`, `IsBridgeConicOutsideDrawWindow_*`, `ShouldDrawLegAtHeadUT_*`, `ShouldDrawForwardLeg_*`, `SelectForwardArcSegmentIndices_*`, `PredictedTail_*` cell passes unchanged, plus `MapGroupWindowTests.NoGroup_IsTodaysWindow`. C8 is held by these behaviour cells, not by the source gate: the gate pins where the window is decided, not what the no-group pair computes. Measured on the step 4 fix-ups: replacing the no-group stop with `window.StopUT` passes the gate and reds `MapGroupForwardRunWindowTests.NoGroup_IsTodaysWindowForEveryReason`, `GhostTrajectoryPolylineBuildTests.RunDrawWindow_GroupedTransfer_DrawsTheTransferArcFromTheBurnStart`, `GhostTrajectoryPolylineBuildTests.IsBridgeConicOutsideDrawWindow_GroupEnd_ArmsTheBurnToArcBridge` and `MissionProfileSectionsMapTests.Step4_Frm2Preset_GroupedWindowIsTodays`; replacing the no-group from with the bare head reds `NoGroup_IsTodaysWindowForEveryReason` (its sweep holds a head in the gap before a new SOI's first conic, the one reachable shape where the run starts after the head). |
| C9 | Nothing draws before a recording starts. | FRM-1; `FutureRecordingMap_DrawsNoRunBeforeItsStartAndOneAfter`. |
| C10 | No new line kind, colour, marker, window, setting or screen message. | Review; `design-gui-inventory.md` tallies unchanged. |
| C11 | No save, recording or split-rule change; groups stored nowhere. | No codec edit; `SaveFormatTests` unchanged. |
| C12 | The parity oracle reads the same arrays. | Step 5 fills `points3` / `scratchScaledSpace` whole; only `drawStart` / `drawEnd` move, which the map geometry dump's drawn points follow (xUnit `MapLegDrawRangeTests.ResolveLegDrawWindow_WholeLegWithoutAClip`, `MarkerRide_StaysOnTheDrawnRange`). Flown: S1.6-render-parity (the GhostMap batch in FLIGHT with the map-render tracer on; its faithful-parity summary read `overTolerance=0` on the step 7 and fix-up builds) on the step 5, 6 and 7 builds and the step 7 fix-up build, and H44-ghost-map-trackstation (the same category's Tracking Station slice: the parity baseline on a faithful ghost, the polyline leg builders and the TracedPath owned-leg draw) on the step 5, 6, guard, 7 and fix-up builds, every run `failed=0` (7.3, `autotest-status.md`). The faithful-parity summary compares the live orbit with the recorded conic, not the leg arrays; the rendered-vs-recorded leg lens (`CaptureRenderedVsRecordedLegGeometry`) reads `points3`, which stays full. |
| C13 | The Director's ownership is unchanged. | `PolylineDriverWalkDeleteGateTests`; the clip reaches `TryDrawOwnedLeg` as two parameters and changes no ownership decision (`MapGroupDrawGateTests` pins the pass-through). |
| C14 | Architecture: Display does not reference Missions (no cycle: the knot-residue ratchet, `scripts/arch/test_semantic.py`), no new backward layer pair (`test_semantic_layers.py`), no new headless leak in Missions or Recording (`test_ilheadless.py`), no new untagged mutable static (`test_static_lifetimes.py`). | `scripts/arch` suites after a Debug build. |

## 7. Logging, tests, lanes, build order

### 7.1 Logging and tracing

All on the existing map tags, InvariantCulture where a test reads them.

- `Render run:` gains, after `drawStop=`: `group=<kind> groupStart=<ut> groupEnd=<ut>
  piece=<stay|open|none> groupSrc=<profile|fallback:<reason>>`. Appended at the end, so the pinned
  prefixes (FRM-1, FRM-2, FW-23, RF-7M; 7.3) still match.
- `Map group:` (`ParsekLog.VerboseOnChange` per recording): `rec= idx=k/n kind=<group rule>
  phase=<ProfilePhaseKind> body= span=[a,b] openedBy=<start|maneuver:<BurnKind>|soi|implicit|merge>
  closedBy=<...> src= skipped=<n>`.
- `Map groups built:` (Verbose, one per tree build): `tree= lines= recordings= groups=
  fallbackLines= ms=`, beside the lookup's own `Recording sections built:` line.
- `Map group fallback:` (Verbose, when the recording's fallback reason changes): `rec= reason=`
  (loop-unit, overlap, loop-shifted, outside-line, eva, tiling, none:<NoneReason>, not-ready).
- The arc patch's clip line gains `clipFrom=segment|head clipTo=segment|group`; a stay logs `Arc
  full stay: pid= rec= span= period=` (rate-limited per pid).
- `Stay ellipse drawn: rec= group= piece= tier=<stored|measured>` (VerboseRateLimited; `measured`
  since 2026-12-06).
- `Leg clipped: rec= leg= drawStart= drawEnd= m=` and `Forward arc clipped: rec= key= from=`
  (VerboseRateLimited, per-recording keys).
- As built (step 3, all on tag `GhostMap`, the run line's own): the four
  lines above, exactly, InvariantCulture (`MapGroupLookup.FormatMapGroupLine`,
  `FormatFallbackLine`, `FormatRenderRunTokens`). A fallback prints `Map group:` too, with
  `idx=-1/<n> kind=none phase=none body=- span=[NaN,NaN] openedBy=none closedBy=none
  src=fallback:<reason>`, and the run line `group=none groupStart=NaN groupEnd=NaN piece=none`.
  `skipped=` counts the groups between the last logged one and this one on the same line. `piece=`
  is `stay` on a conic `IsStayConic` passes (or on no conic in an orbit group with stay elements),
  `open` for any other head with a group, `none` with no group. `Map group fallback:` prints when a
  recording's fallback reason changes, a profile answer in between counting as a change (until
  2026-12-19 it repeated every 5 s per recording and reason; todo DUNA4-LOG-NOISE). Two lines beyond 7.1: `Map groups invalidated: trees=` when the
  cache key moves, and the build-failed Warn (2.7). No `LogContractTests` entry: those in-game cells
  check the log pipeline's structure, not single lines, and an added in-game cell would move the
  pinned batch tallies. The lanes pin the shapes (7.3).
- As built (step 5): `Leg clipped: rec= leg= kind=<head|run> from=<ut> to=<ut> drawStart= drawEnd=
  m=` (tag `GhostMap`, `FormatLegClipLine`, InvariantCulture, every 2 s per recording, composed),
  printed only for a drawn leg whose drawn range is narrower than the leg. No lane pins it yet.
- As built (step 6, tag `GhostOrbitArc`, InvariantCulture): the `Arc clip pid=` line ends with
  `clipFrom=<head|segment> clipTo=<group|segment> clipFromUT=<ut, F1> clipToUT=<ut, F1>`, all four
  from the window actually sampled (the plan, 3.3 "As built (step 6)"); `Arc full stay: pid= rec=
  span=<s, F1> period=<s, F1> scene=` (every 5 s per pid) when a stay is drawn full under one
  period; `Arc stay not live: pid= rec= staySma= liveSma= stayEcc= liveEcc= scene=` (every 5 s per
  pid) when the stored stay is refused because the live orbit is another conic (3.3); `Arc group
  fallback: pid= rec= reason=<overlap|loop-shifted|no-run|other-head> scene=` on a change of reason
  (or scene) per pid (a return to no fallback is remembered silently), under a floor: within a
  pid's 5 s window, opened by its first print, a reason it already printed in that window is not
  printed again (`MapLineGroups.DecideArcFallbackPrint`), so a reason that flips every frame prints
  at most once per reason per 5 s. Known log-only gap of that floor (the f4724b909 re-review):
  reasons A, B, A inside one window with A then holding print A and B but never the return to A,
  so the log can show B as the last reason while A holds. The three arc lines build nothing on a frame that prints nothing: the
  rate keys are composed once per pid and the text is formatted only on a print. On tag
  `GhostMap`: `Seam bridge skipped (leg end not drawn): rec= leg= side= clipFrom= clipTo=` (every
  5 s per leg). FRM-2 pins `Arc full stay:`; V1-map-dwell-mun-orbit pins `clipFrom=head` (7.3).
- As built (step 7, tag `GhostMap`, InvariantCulture, composed, built only on a frame that
  prints): `Forward arc clipped: rec= key= arc= from=<first drawn sample's UT, F1> drawStart= m=`
  (every 2 s per recording) for a forward arc drawn from the head (the head's own arc of a map
  vessel logs it from the draw pass, only on a frame the stock line is held, and is not counted
  in `runArcs+=`: todo MAP-TRANSFER-COAST-FORWARD-ARC-AFTER-ICONS-STEP7); `Stay ellipse drawn: rec=
  group= piece= tier=stored reason=<no-map-vessel|traced-stretch|stock-not-live>` (every 5 s per
  recording); `Stay ellipse refused: rec= group= reason=<measured-only|no-elements>`, with
  ` measured=<why>` after a refused measured orbit (every 5 s);
  `Stay ellipse sampled: rec= key= body= sma= ecc= outcome=` (Verbose, on a sample);
  `Forward pass skipped (no legs, no group): rec= src=` (every 5 s per recording, 7.4 row 7); and
  `Forward arcs drawn:` gains `stays=<n>` at its end, the ellipses counted apart from `count=`.
  FW-23 pins `Forward arc clipped:`; FRM-3 pins the step 6 lines on its preset (7.3).
- Tracer (`mapRenderTracing`): a Tier-B `map-group` EmitOnChange key per pid (group index, kind,
  span, src). Optional Tier-C `group-leak`: a drawn line whose span reaches past the head's group
  end; it needs a `LogContractTests` entry before any lane may forbid it.

### 7.2 Tests (xUnit)

New classes and cells:

- `MapLineGroupsTests`: `Build_LaunchToOrbit_IsOneGroupToTheCircularizationEnd`,
  `Build_Injection_LaunchGroupClosesAtTheInjectionFirstBurnStart`,
  `Build_OrbitWithOrbitChange_CutsAtTheLastBurnEnd`,
  `Build_OrbitToRendezvousEdge_IsNotACut`, `Build_PhasingAndApproach_CutAtTheirEnds`,
  `Build_FallAndBurnBack_FallingPieceIsItsOwnOpenGroup`,
  `Build_StayBurnless_ImplicitCutAtANewConic`, `Build_TransferAcrossSoi_OneGroupPerBody`,
  `Build_TransferFlybySubPhase_CutsOnlyAtTheSoiChanges`, `Build_DeorbitDescentReentry_IsOneGroup`,
  `Build_UnclassifiedFallingThenReentry_IsOneFallingGroup`,
  `Build_SuborbitalHopThenReentry_IsOneFallingGroup`, `Build_Aerobraking_IsOneOpenGroup`,
  `Build_Docked_KeepsTheDockEdges`, `Build_DockedInOrbit_IsAStayWithItsFullEllipse`, `Build_Eva_FallsBack`, `Build_TilingProblem_FallsBack`,
  `Build_NoneSlice_FallsBack`, `Find_HeadOnEdge_IsTheNextGroup`, `Find_BeforeLineStart_IsNone`,
  `Find_AtOrPastLineEnd_IsNoneAndLogged`.
- `MapGroupFallbackTests`: `LoopToggledAfterBuild_FallsBackTheSameFrame`,
  `OverlapToggledAfterBuild_FallsBack`, `RouteUnitAfterBuild_FallsBack`,
  `LoopShiftedPid_ArcPrefixFallsBack`.
- `MapGroupWindowTests`: `NoGroup_IsTodaysWindow`, `OpenGroup_DrawsFromTheHeadToTheGroupEnd`,
  `StayOnAClosedOrbit_DrawsTheOrbitChangeAhead` (no IconOnClosedOrbit return),
  `GroupedAllPhysicsLine_BypassesNoCurrentElement`,
  `HandFlownDeorbit_ReentryRowCut_DrawsBothMembersToTheGround` (two chain members, all points, one
  G4 group), `BeforeDataStart_StillSkips`.
- `GhostTrajectoryPolylineBuildTests` additions: `ResolveLegDrawIndexRange_HeadInsideTheLeg`,
  `_HeadOnTheLastSample_KeepsTwoSamples`, `_GroupEndInsideTheLeg`, `_NaN_IsTheWholeLeg`,
  `_StayHeadLeg_IsTheBracketPair`, `_StayLegAhead_StartsAtTheOrbitChange`;
  `RunDrawWindow_GroupedTransfer_DrawsTheTransferArcFromTheBurnStart`;
  `RunDrawWindow_GroupedTransfer_DrawsNothingInTheNextBody`;
  `IsBridgeConicOutsideDrawWindow_GroupEnd_ArmsTheBurnToArcBridge`;
  a source cell that `TracedPathTreatment.TryDrawOwnedLeg` passes the clip to `TryDrawLeg`.
- `GhostOrbitArcClipTests`: `ResolveArcClip_NoGroup_IsTheSegment`,
  `_HeadOutsideTheSegment_IsTheSegment` (checked before the stay branch),
  `_StayBoundClear_IsTheFullEllipseUnderOnePeriod`, `_StayFalling_IsOpen`, `_StayLeaving_IsOpen`,
  `_OpenSpanOverOnePeriod_IsTheFullEllipse`, `_Open_StartsAtTheHead`, `_Open_StopsAtTheGroupEnd`,
  `_Open_FromIsAlwaysBeforeTo` (head one tick before the end), `_Hyperbolic_NeverFull`.
- `ProfileOrbitShapeTests`: the helper agrees with `MissionPhaseAnalyzer.FromSegment` on bound /
  clear for every fixture conic.
- Stay ellipse: `StayEllipse_DrawnWithNoMapVessel`, `StayEllipse_NotDrawnWhenStockHoldsTheHead`,
  `StayEllipse_DrawnOnATracedStretch`, `StayEllipse_NoElements_DrawsTheTracedLineAhead`,
  `MeasuredElements_NodeRebasedToStock` (a stored orbit read through the measured path draws on top
  of its stored conic). As built (step 7, `MapGroupStep7Tests`): the first four, plus
  `StayEllipse_NotLive_DrawsTheEllipseOnlyWhileThePrefixRefusesTheStay`,
  `StayEllipse_OnlyInsideTheStayPiece` (mirrors: a stay entered and left, arriving and leaving
  burn), `SelectForwardArcs_InsideADrawnStay_LeavesTheStayConicsOut`,
  `FillArcSampleUTs_Elliptic_FollowsKepler` / `_Hyperbolic_FollowsKepler` /
  `_RefusesWhatCannotBeTimed`, `DecideForwardArcDrawStart_DrawsFromTheHeadWithAGroupOnly` (mirror:
  head before the run and past it), `StayElementsHash_IsTheEllipsesShapeAndPlaceOnly`,
  `StayEllipseDictKey_IsItsOwnNamespace` (with the dump's `CachedForwardArcOwner`),
  `SampleFullRevolution_RefusesWhatIsNotAnEllipse`, `Step7Lines_AreInvariant` (de-DE).
  `MeasuredElements_NodeRebasedToStock` is built as `MeasuredStayEllipseTests`
  (`StoredOrbit_ReadThroughTheMeasuredPath_LandsOnItsOwnElements` over seven conics on four bodies,
  `NodeRebase_AddsTheInitialRotationToTheNodeOnly`, `Lowering_RefusesWhatItCannotPlace`) and
  `MeasuredStayDecisionTests` (the stay decision draws the measured ellipse with the node rebased,
  the stock line's conic wins when the stay test counted it, every refusal keeps the traced line).
- Forward arc sample UTs: `ForwardArcSampleIndex_Elliptic_BinarySearch`,
  `ForwardArcSampleIndex_Hyperbolic_BinarySearch`.
- Fixture lookup cells (`MissionProfileSectionsMapTests`, over the committed fixtures, no live
  KSP): mun-landing-recorded (4.1, 4.3), cs-career-mun4 (4.2), bdock-recorded (4.5, the phasing
  edge), the refly-a chain (one falling group to 2348.55, 4.6; the cell prints the plan's reading of
  the coast), the FRM-2 preset (four groups or a fallback, 4.7), and the FRM-3 preset (7.3). As
  built (step 7): `SyntheticRecordingTests.ProfileSectionsMap_ProfileReadsTheIntendedSections` (the
  injected preset, loaded as at load, read by the real analyzer into six groups, and no version-1
  split candidate), `ProfileSectionsMap_ConicsMeetAtTheSoiChange`, and
  `MissionProfileSectionsMapTests.Step7_Frm3Preset_MarkReadings` (the lane's six marks); the
  hand-built sequence cell is renamed `ProfileSectionsSequence_HandBuilt_ReadsTheIntendedSections`.
- `LogContractTests` entries for `Map group:`, `Map groups built:`, `Map group fallback:`, `Stay
  ellipse drawn:` and the appended `Render run:` tokens (and `group-leak` if built).
- A source gate: `TryGetVisibleOrbitBoundsForGhostVessel` and the icon drive name no group type
  (C2); no file in `Source/Parsek/Display` names a Missions type (C14).

### 7.3 Lanes

Pinned regexes quoted from the spec files as they are at 39f404bc.

FRM-2-map-draws-no-passed-segments (`harness/scenarios/FRM-2-map-draws-no-passed-segments.toml`):

- line 92: `Render run: rec=frm-passed-orbits pid=[0-9]+ curIdx=0 runStart=-Infinity stopUT=Infinity
  reason=EndOfData runLegs\+=0 runArcs\+=0 drawFrom=(?:[34][0-9][0-9])\.[0-9] [^\n]*headUT=(?:[34][0-9][0-9])\.[0-9]
  [^\n]*drawStop=581\.2[\s\S]*MISSIONMARK label=frm2-on-parking ut=`
- line 93: the same on `curIdx=2` with `drawFrom=(?:1[12][0-9][0-9])\.[0-9]`, `headUT=(?:1[12][0-9][0-9])\.[0-9]`,
  `drawStop=1781\.2`, between the `frm2-on-parking` and `frm2-on-transfer` marks.
- line 98 (forbidden): `Render run: rec=frm-passed-orbits [^\n]*curIdx=[0-2] [^\n]*runArcs\+=[1-9]`.

Expected unchanged: `curIdx`, `runStart`, `stopUT` and `reason` still come from
`ComputeForwardWindow`; `drawFrom` is the head in both paths; G2b's cuts end the groups at 581.16 and
1781.16 (printed `581.2`, `1781.2`); no conic lies ahead inside a group, so `runLegs+=0 runArcs+=0`;
the appended tokens come after `drawStop=`, which line 92 and 93 follow with `[\s\S]*`. A fallback
gives today's tokens. After the step 3 flight, add a `groupSrc=` pin (done in step 4: the group
clause is pinned to the step 3 readings, `groupSrc=profile`).

FW-23-far-watch-predicted-tail-rendered (`harness/scenarios/FW-23-far-watch-predicted-tail-rendered.toml`;
the map marks are `fw23-map` after `WarpToUT 1500`, line 105-106, and `fw23-map-done` after 2300):

- line 152: `(?s)MISSIONMARK label=fw23-map .*?Forward pass draws the current arc \(no stock line: no
  map vessel, terminal=Destroyed\): rec=8da7c2c2a6d84505b4bc121fdb9f528f headUT=[0-9]+\.[0-9]
  arcs=1(?![0-9]).*?Forward arcs drawn: scene=FLIGHT count=[1-9][0-9]* .*?follow on the predicted
  tail rec=#[0-9]+ id=8da7c2c2a6d84505b4bc121fdb9f528f segment=[0-9]+ segUT=2186\.6`. Holds: the
  coast is an open piece of the falling group, still the one current arc, now drawn from the head.
- line 153: `Forward-arc sample: rec=8da7c2c2a6d84505b4bc121fdb9f528f key=\S+ selected=1 sampled=1
  routedToStock=0 bodyMissing=0`. Holds: the arc is still sampled whole once; only
  `drawStartIndex` moves.
- line 155: `(?s)follow on the predicted tail rec=#[0-9]+ id=8da7c2c2a6d84505b4bc121fdb9f528f
  segment=[0-9]+ segUT=2186\.6.*?Render run: rec=\S+ [^\n]*runArcs\+=0
  drawFrom=2(?:18[7-9]|19[0-9]|2[0-9][0-9]|3[0-4][0-9])\.[0-9] .*?MISSIONMARK label=fw23-map-done `.
  Holds: on the descent the coast is behind the head, `drawFrom` is the head, and the token after it
  is still `members=` (a space follows the value).
- line 159 (forbidden): `(?s)follow on the predicted tail rec=#[0-9]+ id=8da7c2c2a6d84505b4bc121fdb9f528f
  segment=[0-9]+ segUT=2186\.6(?:(?!MISSIONMARK label=fw23-map-done ).)*?Forward arcs drawn:
  scene=FLIGHT count=[1-9]`. Holds: no arc of the falling group lies ahead of a head on the descent.
- line 183 (forbidden): `Forward-arc sample: rec=8da7c2c2a6d84505b4bc121fdb9f528f key=\S+
  selected=[0-9]+ sampled=0 `. Holds.

So FW-23 needs no re-pin. Add, after the step 7 flight, `Forward arc clipped: rec=8da7c2c2a6d84505b4bc121fdb9f528f`
between `fw23-map` and the `segUT=2186\.6` follow line.

As built (step 7): the clause is PRE-REGISTERED before the flight instead (the coordinator's
brief), read against the last green readings (`2026-12-04_2040`: the coast arc sampled whole once,
`selected=1 sampled=1`; every run line `drawStop=2348.5`, so the pod chain answers with a group):
`(?s)MISSIONMARK label=fw23-map .*?Forward arc clipped: rec=8da7c2c2a6d84505b4bc121fdb9f528f
key=\S+ arc=0 from=(?:1[0-9]{3}|2[01][0-9]{2})\.[0-9] drawStart=[1-9][0-9]* m=[0-9]+.*?follow on
the predicted tail ... segUT=2186\.6`. Lines 152, 153, 155, 159 and 183 are unchanged: the arc is
still one current arc, sampled whole once (only `drawStartIndex` moves), the stay ellipse is not
counted in `count=`, and on the descent the coast is behind the run's start.

RF-7M-predicted-tail-map-render (`harness/scenarios/RF-7M-predicted-tail-map-render.toml`):

- line 291: `Render run: rec=32ca55469ac1400da66fcebb3c791d65 [^\n]* runLegs\+=[1-9][^\n]*drawStop=Infinity`.
  Moves: with the falling group the stop is the group end. Re-pin, pre-registered, to
  `Render run: rec=32ca55469ac1400da66fcebb3c791d65 [^\n]* runLegs\+=[1-9][^\n]*drawStop=2348\.[56] [^\n]*groupSrc=profile`
  after the step 3 (log only) flight confirms the chain head answers with the line's groups. If that
  flight reads `groupSrc=fallback:<reason>` for the chain head, the pin stays `drawStop=Infinity`
  and the reason is filed as a lookup gap. Done in step 4: the step 3 flights read
  `groupSrc=profile` and RF-7M was re-pinned; it matched on every build since.
- The other required lines (`Polyline build: rec=8da7...`, `excluded 2 below-surface orbit segments
  from cover rec=8da7...`, `Polyline legs: rec=8da7... count=2 `, the leg span line) are build lines
  and do not move; its forbidden `line-blink` and `icon-jump` hold (C5).

FRM-1, RF-7T, RF-8, S1.6-render-parity, V1-map-dwell-mun-orbit, VN-13: no change; must fly green
with no `line-blink` (C5, C9, C12). RF-7T, RF-8, S1.6-render-parity, V1-map-dwell-mun-orbit and
VN-13 flew green on the step 7 build and the step 7 fix-up build (below); V1 gained one clause in
step 6.

As built (step 6): FRM-2 gains two mark-ordered required clauses, pre-registered from the preset
(`MissionProfileSectionsMapTests.Step6_Frm2Preset_ArcIsTheFullStay`, 4.7): `Arc full stay:
pid=[0-9]+ rec=frm-passed-orbits span=300\.0 period=195[0-9]\.[0-9] scene=TRACKSTATION` before
`frm2-on-parking` (the first parking arc, period 1958.1 s), and `span=900\.0
period=7565[0-9]\.[0-9]` between the two marks (the transfer-sized arc, 75653.5 s). They stand in
for FRM-3's `frm3-on-short-stay` (a stored span under one period drawn full), because FRM-3 and its
preset were not built yet (they came in step 7, and the short-stay mark matched on the fix-up
build). Its other clauses do not move: no run arc and no leg is ahead inside either
group. The other C5 lanes are not edited.

As built (step 6 fix-up, PRE-REGISTERED, then MATCHED on the first flight `2026-12-04_2020`):
the grouped open clip is pinned on V1-map-dwell-mun-orbit, the one committed lane whose
head rides a grouped non-stay stock conic. Its SOI dwell replays the flown B11 ghost on its
Kerbin -> Mun transfer conic and then the Mun hyperbola, each stored over less than a period with
the head inside it, so the required clause is `Arc clip pid=[0-9]+ hyperbolic=(?:True|False)
[^\n]*scene=FLIGHT clipFrom=head clipTo=(?:group|segment) clipFromUT=[0-9]+\.[0-9]
clipToUT=[0-9]+\.[0-9]`. A fallback prints `clipFrom=segment`, so the clause also proves the run
answer reached the arc. The other candidates do not carry such a conic: RF-7M engages no ghost at
all (its header: `vesselsTracked=0`, "NO GHOST IS ENGAGED AT ALL"), RF-7T's pod is
`reason=already-spawned`, FW-23's pod is Destroyed with no map vessel (its clause reads "no stock
line: no map vessel"), and FRM-2's arcs are all stays. A first flight that reads a fallback on V1
is reported with its `Arc group fallback:` reason, not edited away.

Flown (step 6 build, PR #3031 at `1e5acd08c`, 2026-12-04). V1 `2026-12-04_2020`: 16 `clipFrom=head
clipTo=segment` lines on pid 2275844337 (the transfer conic to clipToUT=7968.4, the Mun hyperbola to
21417.5) and no `clipTo=group`: both conics end at or before their group's stop, so the window ends
at the stored segment, as designed. Its three `clipFrom=segment` lines each follow a
`reason=no-run` fallback 0 to 1 ms earlier on that pid's first frame: `OrbitRendererBase.Start`'s
call before the forward pass (2.8). A conic change does not recreate the map vessel, so it makes no
such frame (pid 2275844337 changed conic twice with no second fallback line; `Arc group fallback:`
prints again on any return to a reason after a frame without one). The clause names no pid, so it
proves the answer reached an arc line in FLIGHT, not which ghost's. FRM-2 `2026-12-04_2018`: 15
`Arc full stay:` lines and no fallback: `span=300.0 period=1958.1` before the parking mark, one
`span=300.0 period=2042.6` on the middle parking conic (an orbit group of its own, bound and clear:
a stay drawn whole by design; not pinned on the lane, because the 300 s conic is crossed in about
6 s of real time at 50x, barely over the 5 s rate window, so it is pinned in xUnit
`Step6_Frm2Preset_ArcIsTheFullStay` instead), and `span=900.0 period=75653.5` before the transfer
mark. The first line read `period=78508.2`: the recording's terminal orbit (sma 8,200 km), which by
the code seeds the map vessel during the ascent (no track section covers it, so the
sparse-orbit-gap terminal fallback creates it), still on the vessel on the first stay frame until
the Tracking Station lifecycle (a 0.25 s real-time tick) applied the parking conic. Nothing bounded
that window to one frame, so the arc Prefix now draws a stay whole only while the live orbit has
the stay conic's shape (3.3 "As built (step 6)").

Flown on the guard build (PR #3031 at `64b3671ff`, 2026-12-04; FRM-2 `2026-12-04_2133`, V1 `_2136`,
RF-7M `_2152`, RF-7T `_2152`, H44 `_2153`, all PASS attempt 1, 0 `line-blink`, 0 `icon-jump`). FRM-2 read 15 `Arc full stay:` lines, every one at period 1958.1 (7), 2042.6 (1) or 75653.5 (7), with no `78508.2`, and three `Arc stay not live:` lines, each followed 1 ms later by an `Arc clip` on the stale live conic: at creation (`staySma=700000 liveSma=8200000`, then `Arc clip ... sma=8200000 ... clipFrom=head clipTo=segment clipFromUT=281.2 clipToUT=581.2`), at the change to the middle parking conic (`staySma=720000 liveSma=700000`, `| suppressed=1`) and at the change to the transfer conic (`staySma=8000000 liveSma=720000`). V1 read 19 `Arc clip` lines (16 `clipFrom=head clipTo=segment`, 3 `clipFrom=segment`), 1 `Arc full stay:` (`span=1561.6 period=1874.5`), 0 `Arc stay not live:` and 3 `Arc group fallback: ... reason=no-run`. RF-7M, RF-7T and H44 print none of the four arc line kinds; H44's batch is now `total=26 passed=9 failed=0 skipped=17` (the FLIGHT-only cell `ProbeLens_SamplesLiveFaithfulGhostAcrossFrames` came from main, PR #3030).
So the refusal fires where 3.3 says it should: at the map vessel's creation and at each conic change,
until the lifecycle tick (MAP-GHOST-ORBIT-APPLIED-ON-A-TICK).

NEW FRM-3-map-lines-by-section (check `harness/scenarios/` on every open PR branch for the id before
claiming it; only FRM-1 and FRM-2 exist on `origin/main` at 39f404bc):

- Tier `operator` (as FRM-2), Tracking Station, host save `gloops-airshow` (FRM-2's host, its
  injection step reused), one injected, non-looped single-recording tree from a new preset
  `profile-sections-map` in `SyntheticRecordingTests`.
- The preset is physically shaped and has burns the analyzer reads (engine ignition and shutdown
  part events on every burn leg): ascent points (0 to 180 s), circularization burn (180 to 210 s),
  Kerbin parking orbit `a = 700 km` stored over more than one period, a plane-change burn (30 s), a
  SHORT second parking orbit stored over about 1,200 s (under its period of about 1,958 s), a
  transfer burn (140 s), a Kerbin transfer conic to the SOI change, a Mun hyperbola, a capture burn
  (30 s), a Mun orbit over one period, Orbiting. Its numbers are fixed in step 1 and a cell
  (`ProfileSectionsMap_ProfileReadsTheIntendedSections`) runs the real analyzer on it and pins the
  groups, so the lane never reads a preset the Profile disagrees with.
- Marks, each by an explicit-UT `WarpToUT` and a minimal dwell (one `Render run:` emission):
  `frm3-on-parking` (`piece=stay`, `runLegs+=1` for the plane change ahead, the case today's
  closed-orbit return forbids); `frm3-on-short-stay` (`Arc full stay:` for the second parking orbit,
  whose stored span is under one period: today's code clips it, so this mark is red until step 6);
  `frm3-on-transfer-burn` (`group=` the transfer, `runArcs+=1` for the transfer conic, the clause the
  ruling replaces); `frm3-on-transfer-coast` (`clipFrom=head`; forbidden: a run arc in the Mun
  group); `frm3-in-mun-soi` (`clipFrom=head`, `runLegs+=1` for the capture); `frm3-on-mun-orbit`
  (`Arc full stay:`, `runLegs+=0 runArcs+=0`).
- Forbidden: `[ERROR]`, `line-blink`, and a `Render run:` whose `groupEnd` is past the mark's group.
- Written to the fast-lane checklist (`harness/README.md` -> "Authoring a fast lane"): reuse a
  host's flight, explicit-UT waits, minimal dwells, fail fast, tight count windows, tier by measured
  p50, a `flight_efficiency.py` check after the first green flight. `harness/tools/lane_catalog.py`
  and the `autotest-status.md` row in the same commit.

As built (step 7, `harness/scenarios/FRM-3-map-lines-by-section.toml`; flown below). The preset
`profile-sections-map` (`SyntheticRecordingTests.ProfileSectionsMapRecording`, recording
`frm-profile-sections`, opening at the host's 21.16 + 60 = 81.16) fixes what step 1 found
unfixed: the ascent goes from the pad to the first parking conic's ground track at 80 km (not
phased to the Space Center); a Kerbin parking orbit a = 700 km, inc 6, 210 to 2500 s; plane change
2500 to 2530; a second parking orbit inc 0, 2530 to 3730 (1200 s under its 1958 s period);
transfer burn 3730 to 3870; the transfer conic a = 6,600 km, periapsis 700 km, argument of
periapsis 341.6 deg, which meets the stock Mun's sphere of influence (sma 12,000 km, mean anomaly
1.7 at epoch 0) at 16697.1 s; the hyperbola is that crossing's Mun-relative state (a = -465.2 km,
e = 1.7445, periapsis 346 km at 21705.4 s); capture 21690.4 to 21720.4; a Mun orbit a = 349.9 km
to 27720.4 (over its 5095 s period); Orbiting. Times are seconds after the start; all conics are
on-rails checkpoint sections, every burn an ExoPropulsive section sampled every 5 s from the conic
before into the conic after, with an engine ignition and shutdown on the snapshot's Spark. The
ascent's coast section carries the seam flag: every split-rule version (1, 2 and 3, measured on the
loaded preset with the flag cleared) cuts the ascent at the atmosphere exit (persisted phase change
at 150 s) into a second row with a fresh id, so no stamped version keeps it one recording; neither
the Profile nor the map reads the flag. Every point carries a recorded velocity (step 7 fix-up: the
first flight's PARSEK-FAIL was a reseed from a zero velocity, todo
GHOST-MAP-RESEED-FROM-ZERO-VELOCITY). Those velocities are inertial everywhere, where a recorder
writes the co-rotating frame below the inverse-rotation altitude (100 km on Kerbin); the cell that
reads the preset (`SyntheticRecordingTests.ProfileSectionsMap_EveryPointCarriesARecordedVelocity`)
pins `SampleWasRotatingFrame == false`, so the lane exercises only the inertial
branch of the seed velocity's pair resolver, never the rotating-frame one. Like the seam flag, this
is a preset shape, not a product rule; a lane that needs the rotating branch needs a preset whose
low points are written co-rotating. The marks and every clause are pre-registered from
`MissionProfileSectionsMapTests.Step7_Frm3Preset_MarkReadings`: `frm3-on-parking` (UT 1081 to
1093: `runLegs+=1 runArcs+=0 ... drawStop=2611.2 group=Orbit groupStart=291.2 ... piece=stay`),
`frm3-on-short-stay` (3081 to 3093: `Arc full stay: ... span=1200.0 period=195x.x` and the group
to 3811.2 with nothing ahead), `frm3-on-transfer-burn` (3881 to 3893: `runArcs+=1 ...
group=Transfer groupStart=3811.2 groupEnd=16778.3`), `frm3-on-transfer-coast` (8081 to 8093: `Arc
clip ... hyperbolic=False ... clipFrom=head clipTo=segment ... clipToUT=16778.3`, no run arc or
leg), `frm3-in-mun-soi` (19081 to 19093: `runLegs+=1`, the capture, and `Arc clip ...
hyperbolic=True ... clipToUT=21771.6`), `frm3-on-mun-orbit` (24081 to 24093: `runLegs+=0
runArcs+=0 ... group=Orbit groupStart=21801.6`). DEPARTURE: the Mun orbit is stored over more than
one period, as listed above, so stock draws it whole through the full-period path, which prints no
`Arc full stay:`; that mark pins the census and the group instead. Forbidden: `[ERROR]`, a failed
group build, a run arc on the transfer coast (head past the burn, group `Transfer groupStart=3811.2`),
and an orbit or transfer group's run whose `drawStop=` is not its `groupEnd=` (a backreference).
The launch group is not pinned (the ladder crosses it in about 4 s). Registered in `run.py`,
`hlib.py`, `scripts/inject-recordings.ps1` and the operator-tier table of `test_hlib.py`.

Flown (step 7 build, upstream `6c790b756`, 2026-12-05). FW-23 `_0222` PASS: 13 `Forward arc
clipped: rec=8da7c2c2... key=1|-1 arc=0` lines, `drawStart` 57 to 177 of `m=180`, head 1493.7 to
2177.8, so the pre-registered clause matched; `Map groups built: ... lines=2 recordings=3 groups=4
ms=3.61`; fallbacks d096297d `none:not-on-a-line` and rec_d4b696b6 `outside-line`. FRM-2 `_0226`
PASS: 3 `Stay ellipse drawn` (`tier=stored reason=stock-not-live`, groups 0, 1, 2), 3 `Stay ellipse
sampled`, 3 `Arc stay not live`, 15 `Arc full stay` (periods 1958.1, 2042.6, 75653.5), 3 `Arc
clip`, 0 refused; each ellipse is a not-live frame and the full stay the next frame (3.5 "As
built"). V1 `_0228` PASS (941 s): 1 `Arc full stay` (period 1874.4), 19 `Arc clip`, 3 `Arc group
fallback ... reason=no-run` (the step 6 reading's shape: by the code a pid's first frame, where
`OrbitRendererBase.Start` runs the Prefix before the Driver's LateUpdate stores an answer; a
leg-less recording with no group would also print `Forward pass skipped (no legs, no group):`, which
the reading does not list), and 141 `Map group fallback` lines for the b9-* recordings
`none:line-has-no-section`. RF-7M `_0244`, RF-7T `_0245`, RF-8 `_0246`, VN-13 `_0247`, S1.6
`_0248` (`total=26 passed=15 skipped=11`, parity `overTolerance=0`) and H44 `_0249` (`total=26
passed=9 skipped=17`) PASS attempt 1. No `icon-jump`, one suppressed `line-blink` in V1, no
`[Parsek][ERROR]` outside FRM-3. FRM-3 `_0215` PARSEK-FAIL on its first flight: all six `Render
run:` clauses matched (`Map groups built: tree=tree-frm-profile-sections lines=1 recordings=1
groups=6 fallbackLines=0 ms=5.33`), and the ERRORs came from the preset: every point carried a zero
velocity, the map vessel was reseeded from one and lost its orbit (todo
GHOST-MAP-RESEED-FROM-ZERO-VELOCITY, fixed in the preset and in the reseed). The step 7 fix-up
(branch `mapline-step7b-local`) re-owes FRM-3, FRM-2, V1, FW-23, RF-7M, RF-7T, S1.6-render-parity
and H44, with RF-8 and VN-13 (the reseed guard and the stay test sit on their map paths).

Flown (fix-up build, draft PR #3038 at `0128d69e6`, 2026-12-05; stock-minimal copy lease, DLL
sha256 `3eb445ce1bc5...`): all ten lanes PASS attempt 1, with 0 `state-vector-refused`, 0
`icon-jump` and 0 `[Parsek][ERROR]` in every lane. FRM-3 `_0407` (437 s), its first green flight:
`Map groups built: ... lines=1 recordings=1 groups=6 fallbackLines=0 ms=3.34`; the six marks'
`Render run:` lines all `groupSrc=profile` with the pre-registered groups (parking Orbit
291.2-2611.2 stay, short stay Orbit 2611.2-3811.2, transfer burn and coast Transfer
3811.2-16778.3, Mun SOI Transfer 16778.3-21801.6, Mun orbit Orbit 21801.6-27801.6); 11 `Arc full
stay` all `span=1200.0 period=1958.1`; 0 `Arc stay not live`; 35 `Arc clip` (18 on the transfer
conic from the head to 16778.3, 15 on the hyperbola to 21771.6, 2 on the short stay's conic);
2 `Stay ellipse drawn`, both `traced-stretch` (Kerbin group 2 at UT 2611.4, Mun group 5 at UT
21801.6); 0 `Forward arc clipped`; 1 `Map group fallback reason=before-line`, 1 `Arc group
fallback reason=no-run` (first frame), 1 `Forward pass skipped (Director gap-hold)` at head 303.1;
100 `OrbitReseed` lines, all with a nonzero velocity (about 2291 m/s). On group 2's ellipse frame
an `Arc clip` also draws on the stale live conic (sma 728997, ecc 0.0417), and `Arc full stay`
follows 32 ms later: the stale piece of todo MAP-GHOST-ORBIT-APPLIED-ON-A-TICK, beside the
ellipse for one frame. FW-23 `_0414` (13 `Forward arc clipped`, `drawStart` 57 to 177 of `m=180`);
FRM-2 `_0418` (15 `Arc full stay`, 2 `Arc stay not live`, was 3; group 0's ellipse at UT 281.16
now reads `traced-stretch`, was `stock-not-live`, and that frame still clips the stale 8,200 km
conic); V1 `_0420` (942 s; 1 `Arc full stay` `span=1561.9 period=1874.5`, 19 `Arc clip`, 1 `Stay
ellipse drawn` on rec bac5a866 group 1 piece 1 `traced-stretch`, 3 `reason=no-run`); RF-7M
`_0436` (1 `Forward arc clipped`), RF-7T `_0437`, RF-8 `_0438`, VN-13 `_0439`, S1.6 `_0440`
(`sampled=1 overTolerance=0`, `total=26 passed=15 failed=0 skipped=11`), H44 `_0441`
(`total=26 passed=9 failed=0 skipped=17`).

V1's `reason=no-run` lines, settled from both runs' logs (`_0228`: 07202316, 6aa664a0, 63bf225e;
`_0420`: 874b3fb4, bac5a866, b6b68b79): each is the pid's first arc line, about 18 ms after
`Created ghost vessel`, so it is the first-frame case (the map vessel's `OrbitRendererBase.Start`
runs the Prefix before the Driver's LateUpdate stores that frame's answer), not the leg-less
entry. Why no `Render run:` or `Map group` line ever names those recs: the forward pass runs once
per chain per frame (`chainRunProcessedThisFrame`), under the first visible member the walk
reaches, and both lines name that driving recording, while the run's answer is stored under
every member's id (`runLegClips[member]`) and the stay ellipse line names the head member
(`stayRead.MemberId`), which is how bac5a866 appears on `Stay ellipse drawn:` and on no run line.
So from the second frame on the Prefix reads its chain's answer; the `Arc group fallback:` print
is change-based, and a return to no fallback is silent. Not a gap worth a todo: the one
uncovered frame draws today's segment clip, the shape every frame had before step 6. The case
that would be a gap, a recording with a map vessel that never gets an answer, is a recording the
walk skips statically (no trajectory points at all, 7.4 row 7 "not covered"); a debris recording
gets no map vessel (`GhostMapPresence` declines `isDebris`), and no lane shows the no-points
case.

FRM-5-map-line-across-eva (2026-12-21; first flight `2026-12-22_0113` found todo TS-EVA-HIDES-SHIP) and its
flight-map twin FRM-6-flight-map-line-across-eva (2026-12-22, same marks and clauses), green `_0222` / `_0228`: FRM-3's host with the preset `eva-coast-map`, its
Mun flight with a kerbal out and back in during the Kerbin transfer, so the ship is three recordings.
At a mark before, during and after the EVA the ship's run stops at the transfer group's end
(`drawStop=16778.3`) with the transfer ahead as an arc, and the ship's and the kerbal's own short legs
log `inSpace=1` (2.6, 3.8). Pre-registered by `MissionProfileSectionsMapTests.Line_Frm5Preset_MarkReadings`.

FRM-7-map-docked-pair-leaves (2026-12-29, flown PASS `2026-12-29_2131`; G7, todo S11-G1): FRM-3's host with the preset
`docked-pair-map`, its Mun flight docked with a tanker in the second Kerbin parking orbit and never undocked.
At a mark on the docked stay the group is `Docked [2731.2,3811.2)`, ending at the transfer burn, and its 1,074 s
of a 1,958 s orbit are drawn whole (`Arc full stay:`); at a mark on the burn the group is the Transfer.
Pre-registered by `MissionProfileSectionsMapTests.Frm7Preset_MarkReadings`.

### 7.4 Build order (small, shippable, each with its proof)

| Step | What | Proof |
|------|------|-------|
| 0 | Prerequisites (built since: Profile steps 2 and 3, todo PROFILE-SECTION-EDGE-UNKNOWN-ORBIT; the table headers' lookup, 4.9): Profile step 2 (4.8.3's rules and 4.8.4's names, which place the edges this design takes) and Profile step 3 (the measured tier, 4.8.1, which gives a points-only stay its elements), both under todo PROFILE-SECTION-EDGE-UNKNOWN-ORBIT; and the shared lookup (4.9, the table-headers change) | Their own cells and lanes. This design builds on whatever they give: before step 3 a points-only stay draws its traced line (3.2). |
| 1 | Additive exports: `PhasePlan.ManeuverSpans`, the section and line fields of 2.3, `ProfileOrbitShape`; the move of the lookup's plain types and the reader interface to Recording (2.2) if the table change did not; the controllers' cache instances; the `profile-sections-map` preset | `MissionProfileSectionsMapTests`, `ProfileOrbitShapeTests`; the analyzer's existing cells unchanged; `scripts/arch` suites. BUILT 2026-12-04 (2.3 "As built"; cells `ProfileOrbitShapeTests`, `MissionProfileSectionsMapTests.Exports_*`) except the cache instances (moved to step 3) and the preset (not built then: 7.3 fixed no host UT or Mun phase for the transfer conic and hyperbola, no conic elements and no ascent path; its sequence was read by the analyzer in a cell instead, step 2; built in step 7, 7.3 "As built (step 7)"). |
| 2 | Pure functions, not wired: `MapLineGroups.Build` / `Find`, the per-frame fallback predicate, `ResolveMapDrawWindow`, `ResolveLegDrawIndexRange`, `ResolveArcClip`, the arc sample index | 7.2's new cells. BUILT 2026-12-04 (2.4 and 2.8 "As built"; `MapLineGroupsTests`, `MapGroupDrawTests.cs`, the fixture cells in `MissionProfileSectionsMapTests`, every fixture line tiling). The `ResolveLegDrawIndexRange` cells are in `MapLegDrawRangeTests`; the `RunDrawWindow_*`, bridge, stay-ellipse, source-gate and `LogContractTests` cells need the wiring (steps 3 to 7). |
| 3 | Wired LOG ONLY: `Map group:`, `Map groups built:`, `Map group fallback:`, the `Render run:` tokens; nothing drawn differently | FRM-2, FW-23, RF-7M fly green with the new tokens; their readings set the pre-registered values of steps 4 to 7 (RF-7M's chain-head answer, the refly-a plan's reading). BUILT 2026-12-04 (2.2, 2.7, 2.8 and 7.1 "As built"; xUnit `MapGroupLookupTests`, the source gate `MapGroupLogOnlyGateTests`: in the forward pass the lookup and its verbose-only return follow every draw and the bridge decide, the answer reaches only the `Render run:` tokens, and no production file but `MapLineGroups.cs` names a draw decision; the lookup helper and every renderer method it calls name no draw state, any verbose read before the last draw reds, and the overlap fact goes through its memo; nine mutated sources red it). The three lanes carry shape-only clauses (any answer matches), forbid `Map groups: build failed`, and flew green on stock-minimal 2026-12-04 (`_1051`, `_1053`, `_1055`, all attempt 1): FRM-2 reads `groupSrc=profile` with groups ending 581.2, 881.2 and 1781.2, the RF-7M chain head reads `group=Fall groupEnd=2348.5 groupSrc=profile` (so 7.3's `drawStop=2348.[56]` re-pin applies), `ms=` 4.1 to 4.2 on these small trees and 4.96 (sections 5.34) on the six-recording Minmus tree of the owner's career save, read the same day (2.7), which meets the gate on step 4. Step 2's leftovers fixed with cells (`MapGroupLeftoverTests`): `ResolveLegClip` draws no orbit change ahead of a stay whose stop is at or before the change's first burn (it gave `From > To`); 3.3's 1 s arc behind a head at or past the stop is documented; `RecordingSections.LineConics` skips a null piece when it looks for the next piece, and a piece with no later non-null piece keeps its predicted tail. |
| 4 | The forward-pass window, the early-return bypass and the seam bridges (3.1, 3.6) | FRM-2 green; RF-7M re-pinned; C8 cells; the all-physics cells. BUILT 2026-12-04 (2.7, 3.1 and 3.6 "As built"; branch `mapline-step4-local`). xUnit: `MapGroupForwardRunWindowTests` (C8 over every `ComputeForwardWindow` reason, R4 on a full-loop orbit, A2 across members with no conic, the before-data skip, a head past the data end, the career ascent reading), the transfer cells in `GhostTrajectoryPolylineBuildTests` (R3, G3, the bridge), `MissionProfileSectionsMapTests.Step4_*` (the FRM-2 and refly-a fixture windows: FRM-2's grouped window is today's at both marks, the pod chain's stop moves from Infinity to 2348.55), `MapGroupOverlapFactTests`, `MapGroupLookupTests` (the stale carry, the verbose-off answers), and the source gate `MapGroupDrawGateTests` with its mutation cell. Fix-ups (review of `a1547995a`): every looped playback falls back, a standalone Recordings-tab loop included (`ResolveRunLoopFacts`, reason `loop`, 2.8 "As built (step 4 fix-ups)"; `MapGroupLoopRunTests`, `MapGroupFallbackTests.LoopFact_FallsBack_AfterUnitAndOverlap`); the gate reads every write of the helpers and their renderer callees (`CSharpWriteScan`) and the built IL of everything they reach (`CompiledHelpers_WriteNoFieldButTheLookupsAndTheLogsOwnState`), its mutation cell adds the scalar side channels; C8 is held by the behaviour cells (6), and the C8 sweep gains the run that starts after the head. Lanes: RF-7M re-pinned to 7.3's `drawStop=2348.[56] ... groupSrc=profile`; FRM-2's map group clause pinned to the step 3 readings (`group=Orbit`, `groupStart=281.2` / `881.2`, `groupEnd=581.2` / `1781.2`, `piece=stay`, `groupSrc=profile`); FW-23 not re-pinned (7.3). All three flew green on the step 4 build (f729ac0b1, stock-minimal, 2026-12-04: RF-7M `_1434`, FRM-2 `_1436`, FW-23 `_1438`). |
| 5 | The partial leg draw, both callers (3.2) | S1.6-render-parity, RF-7T, RF-8, VN-13 green; the marker ride cells. BUILT 2026-12-04 (3.1 and 3.2 "As built (step 5)", 7.1; branch `mapline-step5-local`). xUnit: `MapLegDrawRangeTests` (`ResolveLegClip_HeadLeg_AlwaysDraws`, `ResolveLegDrawWindow_WholeLegWithoutAClip`, `MarkerRide_StaysOnTheDrawnRange`, `FormatLegClipLine_IsInvariant`), `MapGroupForwardRunWindowTests.RunLegClip_*` (a clip's stop is the window's stop; the stay drawn as an ellipse draws its bracket and the orbit change), `MapGroupLoopRunTests.CollectMapGroupCandidates_HeadMemberFirst` (the candidate order, now one pure function the cells read), and the source gate `MapGroupDrawGateTests` (one lookup ask and one loop-facts read per run, the clip decided only in `DecideRunLegClip` and indexed only in `ResolveLegDrawWindow`, the head clip read from the stored answer after the walk, both precull hosts and the TracedPath pass-through carry the clip; mutated sources red it, the reviewer's static leak among them). Step 4 carry-overs: the IL allow-list takes the lookup owners' instance fields only, and the gate reads LF text on a CRLF checkout (`Checker_ReadsACrlfCheckoutLikeAnLfOne`). No spec changed. Lanes owed a flight on the step 5 build: S1.6-render-parity (no parity drift, no `line-blink`), RF-7T, RF-8 and VN-13 green with no `line-blink` or `icon-jump`, and FRM-2, RF-7M and FW-23 still green. Flown 2026-12-04 on draft PR #3025 (`autotest-status.md`): S1.6-render-parity, RF-7T, VN-13, FRM-2, RF-7M and FW-23 PASS attempt 1, then RF-8 on its re-aimed spec and H44. |
| 6 | The arc patch clip and the full stay (3.3) | V1-map-dwell-mun-orbit and the C5 lanes with no `line-blink`; `GhostOrbitArcClipTests`; FRM-3's `frm3-on-short-stay` turns green. BUILT 2026-12-04 (2.8, 3.2, 3.3, 3.6, 7.1 and 7.3 "As built (step 6)"; branch `mapline-step6-local`). The arc Prefix reads the forward run's stored answer for the frame and shapes the line: a bound, clear conic in an orbit group is stock's full ellipse, another grouped conic is drawn from the head to the group's stop, a fallback or a missing answer is today's clip; a clip with nothing ahead of the head keeps today's segment (a departure from 3.3's "no arc", 3.3 "As built"). The forward pass's `StayEllipse` follows the same decision, and a seam bridge leaves only a drawn leg end. xUnit: `GhostOrbitArcClipTests` (`ResolveGhostArcClip_*`, `ArcFallbackReason_FallsBackOnEveryArcFact`, `DecideStockLineFullAtHead_ShortStayWithAStockLine_IsFull`, `StockLineFull_StandsForTheStayLikeAFullLoop`, `IsBridgeLegSideDrawn_OnlyADrawnEndBridges`), `MissionProfileSectionsMapTests.Step6_Frm2Preset_ArcIsTheFullStay`, and the source gate `MapGroupDrawGateTests` (the Prefix reads this frame's stored answer once, decides once under its facts, drops the group on a fallback and names no lookup, loop-facts read or stamp; the arc decision is named only by the Prefix and the stay test; the bridges skip an undrawn end; the deorbit-tail head legs stay unclipped; mutated sources red it). Step 5 carry-overs: the deorbit-tail exemption is pinned by the gate and a mutation; the CRLF cell writes a real CRLF copy of every production file and reads it through the gate's own reader (`ProductionSources(dir)`), so a raw reader reds on any host. FRM-3 not built: FRM-2 pins `Arc full stay:` at both marks instead (7.3). Lanes owed a flight on the step 6 build: FRM-2 (its new clauses), V1-map-dwell-mun-orbit, RF-7M, RF-7T, RF-8, S1.6-render-parity and VN-13 with no `line-blink`. Fix-up (review of `c6fd4fd72`: seven production mutations stayed green, a stay decided twice): the arc Prefix's whole decision is one pure function, `MapLineGroups.DecideGhostArcDraw` (3.3 "As built (step 6)"), whose plan the sampler, the `Arc clip` tokens (now with `clipFromUT=` / `clipToUT=`) and the dump tap all read; the stored answer is read through the pure `Driver.ReadRunArcAnswer`; the stay is decided once, by the forward pass's stay test, which reads the map display's conic (a head in a brief gap between equivalent conics reads the conic before it) and the shared facts read `ReadArcPidFacts`, and the Prefix follows its stored pid (3.2 "As built (step 6)"; the chain member pick is half-open); `Arc group fallback:` prints on a change of reason per pid; the arc lines build nothing on a frame that prints nothing. Cells: `GhostOrbitArcClipTests.DecideGhostArcDraw_*`, `ReadRunArcAnswer_CarriesTheStoredAnswerForItsFrameOnly`, `DecideStockLineFullAtHead_HeadInAGapBetweenEquivalentConics_ReadsTheConicBefore`, `DecideStockLineFullAtHead_FallbackFacts_AreNeverFull`, and the gate's plan, stay-pid, member-boundary and logging checks with mutations 25 to 29j. V1-map-dwell-mun-orbit gains a pre-registered `Arc clip ... clipFrom=head` clause (7.3). FLOWN 2026-12-04 on draft PR #3031 at `1e5acd08c` (stock-minimal copy lease, deployed DLL sha256 `8d01dab39190...`), all nine lanes PASS attempt 1 with 0 `line-blink`, 0 `icon-jump`, 0 `[WARN][GhostMap]`: FRM-2 `2026-12-04_2018` and V1 `_2020` matched their pre-registered clauses on the first flight, RF-7M `_2036` (`drawStop=2348.5 ... groupSrc=profile`), RF-7T `_2037`, RF-8 `_2038`, VN-13 `_2039`, FW-23 `_2040` (all 21 `Render run:` lines `drawStop=2348.5`), S1.6-render-parity `_2043` (parity unchanged, matched deviations 0 m) and H44 `_2045` (readings 7.3). Flight follow-up (same branch): FRM-2's first stay line read the map vessel's creation orbit (`period=78508.2`), so the Prefix draws a stay whole only while the live orbit has the shape of the conic the stay test read (`MapLineGroups.IsSameConicShape`, else that frame is clipped, `Arc stay not live:`; cells `DecideGhostArcDraw_StayOnAnotherLiveConic_IsClipped`, `IsSameConicShape_IsTheMapDisplaysSameOrbitRule`, mutation 29k); `Arc group fallback:` keeps its change-based print under a 5 s floor per pid. Guard build FLOWN 2026-12-04 (PR #3031 at `64b3671ff`, DLL sha256 `85c7d6aaf634...`): FRM-2 `_2133`, V1 `_2136`, RF-7M `_2152`, RF-7T `_2152`, H44 `_2153` all PASS attempt 1; FRM-2's 15 full stays all on a stay conic's period (no `78508.2`), its three `Arc stay not live:` lines at creation and at the two conic changes, each followed by an `Arc clip` on the stale conic (7.3). Closing docs commit: `IsSameConicShape` documented as shape only, its cell renamed `IsSameConicShape_UsesTheDisplayRulesSmaAndEccTolerances`; 3.3 / 7.1 state what a not-live frame draws and the fallback floor's log-only gap. |
| 7 | The forward current arc clip and the stay ellipse with no stock line (3.4, 3.5) | FW-23 (plus its new token); FRM-3 first full flight, then armed. Owned here, from the step 6 review: a recording with no traced legs (`frameSkippedNoLegs`, an orbit-only recording that is not a member of a chain with legs) never reaches the forward pass, so no run answer is stored for it and its stock line keeps today's clip (`Arc group fallback: ... reason=no-run`, once per pid): it misses the ruled full stay and the head clip. Not done in step 6 because it is not small: the answer is decided in the forward pass, after the leg walk that skips such a recording, so it needs a second entry to the window decision and the stay test outside the run, the source gate's one-lookup-ask-per-run shape re-cut, and the chain dedupe re-ordered (a leg-less member can be walked before its chain's member with legs, which today gives the chain its answer). Step 7 already opens the forward pass to recordings with no stock line (3.5); the leg-less recording with one is the same door. BUILT 2026-12-04 (3.4, 3.5, 7.1, 7.2 and 7.3 "As built (step 7)"; branch `mapline-step7-local`). The forward arcs are drawn from the head inside a group (sample UTs kept from sampling, binary search, `Forward arc clipped:`); the stay's ellipse is drawn by the forward pass when no stock line can show the stay (stored elements only: a measured set has no node, so it is refused, a departure); stay conics are left out of the selection while the stay is drawn. Row 7's leg-less recording: a recording the walk skips for no legs (`frameSkippedNoLegs`) whose primary ghost renders is queued and, after the walk and the chain dedupe, enters the window decision once per recording per frame (`leglessEntry`); with a group it gets the same run answer, stay test, full stay and head clip as one with legs; with no group it returns before anything is stored (`Forward pass skipped (no legs, no group):`), so its stock line keeps today's clip and its `Arc group fallback: ... reason=no-run`. Not covered: a recording static-skipped before the walk (no trajectory points at all). Loops, overlap copies and loop-shifted ghosts fall back as before and keep today's lines. The source gate `MapGroupDrawGateTests` is re-cut (the leg-less entry after the walk loop and before the head-leg clips, one queue add behind `primaryRenders`, one loop, the fallback return, the stay decision once, its stored pid, the draw start from the group, the sample UTs taken at sampling, a stay ellipse counted apart) with mutations 32 to 42. FRM-3 authored with every clause pre-registered; FW-23 gains its `Forward arc clipped:` clause. Owed flights: FW-23, FRM-3 (first), FRM-2, V1-map-dwell-mun-orbit, RF-7M, RF-7T, RF-8, VN-13, S1.6-render-parity, H44. FLOWN 2026-12-05 (7.3 "Flown (step 7 build)"): nine lanes PASS attempt 1, FRM-3's first flight PARSEK-FAIL from its preset's zero velocities. Fix-up (branch `mapline-step7b-local`): the preset's points carry recorded velocities; the ghost map refuses a state-vector seed that would build a NaN orbit (todo GHOST-MAP-RESEED-FROM-ZERO-VELOCITY); the stay test counts a stock line only when the line Postfix would show it (`DecideStockLineShowsAtHead`, 3.5 "As built", the review blocker); a conic stored over a revolution draws whole (`ArcSpansARevolution`); the review's ten production mutants are pinned by cells or gate lines. Owed flights on the fix-up: FRM-3, FRM-2, V1-map-dwell-mun-orbit, FW-23, RF-7M, RF-7T, RF-8, VN-13, S1.6-render-parity, H44. FLOWN (fix-up build) 2026-12-05 on draft PR #3038 at `0128d69e6`: all ten PASS attempt 1, FRM-3 LIVE-PROVEN on `2026-12-05_0407` (7.3 "Flown (fix-up build)"). |
| 8 | Docs: replace the draw-window clauses of `design-map-ts-render-architecture.md` Appendix A and its "NEXT" section, fix its "THREE exemptions" line, close the todo, update the 2026-12-01 todo entry (line 274), CHANGELOG | Doc-spec sync cells. DONE 2026-12-05 (not flown: docs, comments and test pins only). The architecture doc states the rule as built ("The map line follows the Mission Profile section", replacing the 2026-12-01 section and "NEXT, not built"), its Appendix A renderer section names `MapLineGroups` and the four decisions, and its exemption line names all four; todo MAP-LINES-BY-PROFILE-SECTION closed and MAP-FUTURE-ORBITS-DRAWN points at it; the CHANGELOG's 1.0.5 map-line entries re-read against what shipped (unchanged); `CLAUDE.md` names `MapLineGroups` and `OrbitReseed.ClassifyDegenerateStateVectorSeed`. Test pins from the step 7 re-review: the update refusal's early return and the create refusal's `retryLater` (`StateVectorOrbitUpdatePhaseTests`), the parking-hold and live-orbit inputs of `DecideStockLineShowsAtHead` (`MapGroupDrawGateTests` gate line, mutation 48) and `CachedHeadLegDraws` (`MapGroupCachedHeadLegTests`, in `MapGroupStep7Tests.cs`). Filed: MAP-STAY-TEST-IGNORES-BELOW-ATMOSPHERE-HIDE, FLIGHT-GHOST-CREATED-MAP-SEED-NO-RETRY, STATE-VECTOR-SOI-INFO-REPEATS-ON-REFUSAL; the FRM-3 preset's inertial velocities noted in 7.3. |

Each step is its own PR; steps 4 to 7 can each be reverted alone because the fallback is today's
window.

## 8. Owner questions and ambiguities

### 8.1 Owner questions (plain player words)

| # | Question | Options | Recommendation |
|---|----------|---------|----------------|
| Q1 | A ghost circles a moon flown by hand, with no time warp, and Parsek could not work out the shape of that orbit. What should the map show ahead of it? | (a) Its own recorded path for every lap it still flies (the laps draw over each other). (b) One lap ahead. (c) Nothing until it leaves the orbit. | (b). It shows where the ghost is going without piling up the same circle; (a) is what the rules give with no change. |
| Q2 | A ghost slows down by dipping into the air again and again (aerobraking). Should the map show every future dip ahead of it, or only up to the next dip? | (a) Every dip up to the final orbit or the landing (the rules as written). (b) Only up to the next dip. | (b). Every future dip draws nested ovals over each other; the next one is where the ghost is going now. |

Taken: both as (b), by the supervisor on 2026-12-03 as defaults, told to the owner that evening
(21:45Z), with no objection so far. Each answer lives in one function
(`MapLineGroups.UnknownShapeStayDrawStopUT`, `MapLineGroups.AirPassDrawStopUT`, 2.4 "As built"),
whose one-line default names its option; an owner answer of (a) flips that line and nothing else.
Two choices inside (b) are the builder's, open to the owner: with no orbit size to read, Q1 draws
as (a); and "the next dip" is the first pass that starts after the ghost, so inside a dip the map
shows that dip's rest and the next one (the other reading, the current dip only, would draw almost
nothing while the ghost is in the air).

### 8.2 Where the ruling and today's code or pinned contracts disagree

| # | Where | What |
|---|-------|------|
| A1 | `ForwardRenderWindow.cs:297-313` with `GhostTrajectoryPolylineRenderer.cs:3012-3025` | The icon on a full-loop closed orbit ends the pass: nothing ahead. R4 draws the orbit change ahead on it. |
| A2 | `ForwardRenderWindow.cs:224-230` and `:251-285` with `GhostTrajectoryPolylineRenderer.cs:3012` | A run with no orbit segment (or no element at the head) ends the pass, so an all-physics group ahead across members never draws. |
| A3 | `GhostTrajectoryPolylineRenderer.ForwardArcs.cs:59-90` (`ResolveDrawStopUT`) and the comments at `GhostTrajectoryPolylineRenderer.cs:3033-3037` | The line stops before the next new orbit, so a transfer arc never shows while the ghost is on its burn. R3 shows it from the burn's start. |
| A4 | `GhostTrajectoryPolylineRenderer.LegDraw.cs:86-88` and `:305-307`; `MapRender/TracedPathTreatment.cs:63-67` | The head's leg is drawn whole, its passed part included, on both draw paths. |
| A5 | `GhostTrajectoryPolylineRenderer.ForwardArcs.cs:16-45` | Comment and rule "the current leg drawn in full". |
| A6 | `GhostOrbitLinePatch.cs:1470` and `:1498`; `OrbitArcSampler.cs:104` | The arc is clipped to `[segment]` and is full only when the span is a period or more; a clip with `from > to` on an ellipse draws nearly all of it. R5 clips from the head (with `from < to` held), R6 makes every bound, clear stay full. |
| A7 | `GhostTrajectoryPolylineRenderer.ForwardArcs.cs:287-309` with `GhostTrajectoryPolylineRenderer.cs:3240-3266` | Forward arcs are cached and drawn whole; no per-sample UT. |
| A8 | `design-map-ts-render-architecture.md` Appendix A (lines 1035-1054) and `todo-and-known-bugs.md:274` | The pinned 2026-12-01 player rule ("a later orbit or transfer appears only once the ghost is on it"). |
| A9 | `ForwardRenderWindow.cs:90-97` | The `ForwardWindow` comment ("past + current + future ... persist") is stale even for today. |
| A10 | `design-map-ts-render-architecture.md:734` vs `MapRenderTrace.cs:1115-1149` | The doc says three `line-blink` exemptions; the code has four. |
| A11 | `design-map-ts-render-architecture.md` "NEXT, not built" (since step 8: "The map line follows the Mission Profile section") | Read "with the maneuver that ends it drawn ahead on it" for every stay; corrected with this design to R3 / R4 / R6 as `design-mission-profile.md` 4.10 states them. |
| A12 | `ProfileElementKinds.cs:12-13` | Ascent and Circularization are separate phases; the ruling makes launch to the circularization burn's end one group (G1). |
| A13 | `MissionPhaseAnalyzer.Grouping.cs:253-254`, `:262-268`, `:352-353` | The Profile's Transfer after an injection starts at the injection's last burn's END, with an Injection phase before it; the map takes the first burn's START as the departure (G1b). Holds as built (now `Grouping.cs:288-289`, `:301-302`, `:379-380`); `MapLineGroupsTests.Build_Injection_*` pins the move. |
| A14 | `MissionPhaseAnalyzer.Grouping.cs:366-371` | The Profile opens a Rendezvous at the first phasing or approach burn's START, an edge inside a stay; the map ignores that edge and cuts at the orbit change's end (G2). Holds; the lines are now `Grouping.cs:401-402`. |
| A15 | `MissionPhaseAnalyzer.Grouping.cs:299-300` | A falling coast with no maneuver reads Unclassified; the map merges it with its own Reentry or Descent (G4b) until Profile step 2 names it. Profile step 2 is built: the reason is now `Grouping.cs:334-335`, and the refly-a pod reads SuborbitalHop then Reentry (one Fall group to 2348.55, `ShapeF_*`); G4b is still needed for both. |
| A16 | `MissionPhaseAnalyzer.Burns.cs:26`; `MissionPhaseAnalyzer.cs:199` | `Maneuver` is private and `PhasePlan.Maneuvers` is already a counter; the export is `PhasePlan.ManeuverSpans`. Built in step 1 (2.3 "As built"). |
| A17 | `MissionLoopUnitBuilder.cs:1282`, `:1292`, `:1591` | Missions references Display, so the map cannot read the lookup's Missions types directly (2.2). |
| A18 | `MissionProfileBuilder.BuildProfile` (`MissionProfileRequest.Mission`, include set) | The Profile is per mission and include set; the map is per recording over all committed trees (2.1, 1.2). |
| A19 | 4.8.1 (the measured tier drops the body's initial rotation) | Fine for the analyzer, wrong for drawing: the map re-bases the node before drawing a measured ellipse (3.5). Premise changed (Profile step 3 as built): `MeasuredOrbit.Elements` keeps semi-major axis, eccentricity, inclination and the apsis radii only, no node, argument of periapsis or anomaly, so there is no node to re-base and no measured ellipse can be drawn from the plan. The group builder reads a measured orbit only through `ProfileOrbit.Kind` (margin-aware: a periapsis inside its margin is an unknown kind, so no stay); a measured stay is a stay for the window (3.1) and draws like a stay with no elements until 3.5's measured branch has a full element set (step 7 needs the Profile to keep one). Resolved 2026-12-06: the measurement keeps its Lambert state, and the map lowers it to full elements and re-bases the node (3.5 "As built", todo MAP-STAY-ELLIPSE-FROM-MEASURED-ORBIT). |
| A20 | `SyntheticRecordingTests.cs:8761-8768` | The FRM-2 preset has no burns, so the Profile reads one Orbit section; only G2b's implicit cut (or the fallback) keeps FRM-2's pins. As built G2b gives the four groups (`ShapeG_Frm2Preset_FourGroupsAtTheConicEdges`). |
| A21 | `harness/scenarios/RF-7M-predicted-tail-map-render.toml:291` | Pins `drawStop=Infinity`; a group end is finite. |
| A22 | `GhostOrbitLinePatch.cs:217` | The visible-bounds helper is shared with the icon drive; the head clip must not go there (C2). |
| A23 | `GhostTrajectoryPolylineRenderer.ForwardArcs.cs:105-156` | A chain run stops at a branch point although the Profile line continues; the map drew nothing past it. Closed 2026-12-21: the run holding the head takes the line's next pieces (2.6, todo MAP-LINE-ENDS-AT-EVA). |
| A24 | `TrajectoryMath.AreOrbitSegmentsEquivalentForMapDisplay` (argument of periapsis compared to 0.01 deg at any eccentricity) | G2b as first written cut a near-circular orbit where only the argument of periapsis moved (cs-career-mun4 151284.4: e about 6e-5, argPe 19.38 vs 19.10, 0.24 m of shape) and a recorder re-seed (depot-route 17435.5, 13.9 m). Fixed inside the group builder: a shape test in metres (`IsSameStayShape`, 50 m; 2.4 "As built"); the `TrajectoryMath` helper keeps its own callers' behaviour. `ShapeB_CsCareerMun4_MunOrbitGroups` pins the design's three Mun groups. |
| A25 | `ProfileElementKinds.cs:68-87` | The Profile has no Descent burn kind (2.4's "leave" list); the departures as built are Transfer, Return, Escape, Injection, Deorbit, Landing and PeriapsisLowering. Arrivals inside an orbit run cut at their last burn's end like an orbit change. |
