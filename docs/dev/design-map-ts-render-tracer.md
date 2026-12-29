# Design: Map / Tracking-Station Render Tracer (`MapRenderTrace`)

> **Design body replaced (2026-06-25) by section 14 of
> [`design-map-ts-render-architecture.md`](design-map-ts-render-architecture.md). Appendix A of this doc
> is CURRENT:** it is the authority for `MapRenderTrace.cs`, `MapRenderProbe.cs` and the stamp sites. The
> body between here and Appendix A is history, except the Tier C section, which the architecture doc
> still cites.

Related: `docs/dev/done/observability-audit-2026-04-26.md`,
`docs/dev/done/plans/plan-observability-logging-visibility.md`,
`Source/Parsek/Ghost/GhostRenderTrace.cs` (the model), `Source/Parsek/Recording/TraceSeparation.cs`
(pre-event window prior art).

> **STATUS (2026-06-06): IMPLEMENTED and instrumenting BOTH scenes.** `MapRenderTrace` /
> `MapRenderProbe` ship behind the `mapRenderTracing` setting (off by default) and cover the
> flight map view AND the Tracking Station: the structural / lifecycle / first-position emits,
> the Tier-B change-based truth, the Tier-C anomaly predicates (icon-jump, line-blink,
> icon-off-orbit), the decision-vs-truth + polyline-orbit-overlap reconciliation, and the IMGUI
> marker-surface coverage. The Tracking-Station render-tracer coverage was completed in #1064:
> GAP-1 (the TS overlap marker-decision line now carries the REAL `ride` field, was hardcoded
> `ride=not-attempted`), GAP-2 (a first-class `surface=Polyline` leg-draw trace covering both
> scenes), and C-1 (the finer TS skip reason on the per-ghost decision line), plus a 4096-entry
> cap on the marker-decision change-detection (decision-signature) dict. All per-frame /
> per-cycle trace and log lines use WARP-STABLE rate-limit keys (the #1063/#1064 lesson: never
> key a rate-limit on a value that advances every frame at warp - cycle / UT / seed / frame -
> it mints a fresh key per frame and defeats the throttle). The shared `RenderTraceWindow` /
> recordingId-keyed window and the per-pid pre-event ring buffer stay DEFERRED (the "optional
> second cut" notes below remain accurate for those two pieces). The design body below is
> unchanged.*

---

## Why this exists

The flight-scene mesh tracer (`GhostRenderTrace`) instruments essentially ONE
per-frame placement path: the engine's `RenderInRangeGhost`. "What we decided" and
"what rendered" are the same thing there, because the engine sets the ghost
`Transform` and that transform IS the truth.

The map / tracking-station render path is the opposite. It is smeared across about
six Harmony patches, two OnGUI passes, and a 0.25 s lifecycle tick, each running at a
different execution order and cadence, and each carrying its OWN ad-hoc diagnostic
logging under a different tag:

- `GhostMap` (orbit-update decision, icon-pos-delta, lifecycle summary, body-frame
  cache, destroy decision)
- `GhostOrbitLine` (line.active / drawIcons decision)
- `GhostOrbitArc` (arc clip)
- `TrackingStation` (atmospheric-marker summary, per-marker draw)
- `GhostRenderProbe` (the opt-in end-of-frame probe prototype)
- `ReaimSeam` (map-apply seam)

Investigating one wrong icon today means grepping six tags and hand-stitching frames
across patches that fire at different times. The fragmentation is the problem, and it
is why one-off probes keep getting hand-added: the `fix-ghost-map-icon-frozen-arc`
branch alone added "icon-orientation truth", "orbit-line vs vessel-transform
longitude divergence", "per-frame ghost icon-position truth", and a whole new
`GhostRenderStateProbe` MonoBehaviour; two sibling worktrees added "change-based +
stall" draw logging on top.

A second, structural reason the map needs this more than the mesh: on the map, for the
proto-vessel surfaces, "what Parsek decided" and "what KSP rendered" genuinely
DIVERGE, and the divergence IS the bug class. The doc comment already on
`GhostRenderStateProbe` states it precisely: `GhostOrbitLinePatch` logs a steady
"line.active=True", but KSP or another patch can toggle `orbitRenderer.line.active`
BETWEEN our Postfix invocations, so the orbit line blinks on screen while our decision
log shows no change at all. Reading the actual rendered state at end-of-frame catches
that directly. This is exactly what the prototype `GhostRenderStateProbe` already does,
which is why the first cut below is "fold the probe in and gate it" rather than the
heavier reconciliation layer.

---

## Goals

1. One tracer, one tag namespace, one gating switch, one `key=value` line schema for
   the entire map / TS render surface. A single grep filter lights up every surface
   around an event.
2. Log every discrete render lifecycle / structural event, always, when the tracer is
   enabled (the explicit comprehensiveness requirement):
   - every new ghost map vessel created (and destroyed)
   - the ghost's first (init) position placed on its orbit / trajectory
   - every new orbit segment applied to a ghost (segment transition, source change,
     SOI change, loop epoch shift application)
   - every orbit-line / icon / polyline / marker visibility transition
3. Capture continuous per-frame rendered truth WITHOUT per-frame spam: change-based
   (`VerboseOnChange`) plus window-gated detail, so every transition is recorded but
   steady state is not re-logged each frame.
4. (Optional second cut) Reconcile decision-vs-truth for the PROTO-VESSEL surfaces:
   when Parsek's intended state and KSP's actual rendered state disagree, emit a
   mismatch line.
5. Off by default. Read-only. Zero idle cost beyond a null-check plus a bool check
   when disabled, matching `GhostRenderTrace` and `TraceSeparation`.
6. Fully unit-testable: pure gate, pure anomaly predicates, pure reconciliation,
   Unity-ECall isolation, `ForceEnabledForTesting` + frame-counter override seams.

## Non-goals

- Not a performance profiler. Frame timing stays in the `Diagnostics/` subsystem
  (`RollingTimingBuffer` etc.); the tracer may READ a count from there for context but
  does not own timing.
- Not always-on. It is a forensic tool, like `ghostRenderTracing`. The warning label
  ("huge logs") carries over.
- Pure observation for the tracer itself (no recording-format or decision changes).
  The one production change it requires is completing the `vesselPidToRecordingId`
  reverse map for chain ghosts (see Identity key): a latent-gap fix that, as a side
  effect, makes chain ghosts correctly participate in polyline-ownership icon hiding
  (the same behavior timeline ghosts already get). That is a small, intended
  rendering-behavior change for chain ghosts and must be validated in a playtest.

---

## Recommended first cut (probe-only MVP)

The original draft led with a decision-hook + reconciliation layer. The review
correctly flagged that as the riskiest, least-grounded part. The motivating bug class
(line blinks / icon teleports while our decision log shows nothing) is detectable from
the END-OF-FRAME TRUTH READ ALONE, which the prototype already implements. So the
recommended sequence is:

- MVP (Phases 1-3): fold `GhostRenderStateProbe` into `MapRenderProbe`, gate it on the
  new `mapRenderTracing` setting, emit Tier-A structural events + Tier-B change-based
  truth + the Tier-C jump / line-blink / orbit-discontinuity anomalies. This is
  pid-keyed and does NOT need recordingId, the reverse-map fix, the shared window, or
  reconciliation. It already captures the blink/jump bug class.
- Optional second cut (Phases 4-7): decision hooks + intended-state capture +
  `decision-vs-truth` reconciliation + the shared window with `GhostRenderTrace`. Build
  this only if a real bug needs the "why we decided X" attribution that the truth read
  alone cannot give.

The rest of this doc specifies the full system; the phased plan marks the MVP cut.

---

## What gets logged

Three tiers, matching the `GhostRenderTrace` gate model (force / important / windowed):

### Tier A: structural events (always emitted when enabled)

These are the user-enumerated "every new ghost / segment / init position / all
rendering" events. Each is `important = true` (emits regardless of window) AND opens a
detailed window so the surrounding frames get full per-frame detail.

| Event phase | Fired when | Opens window |
| --- | --- | --- |
| `GhostCreated` | a ghost map vessel is created (lifecycle tick / first map appearance) | InitialWindow |
| `GhostDestroyed` | a ghost map vessel is destroyed / retired | (short) |
| `FirstPosition` | the ghost's first world position is placed on its orbit/trajectory | InitialWindow |
| `SegmentApplied` | a new `OrbitSegment` is applied (segment index change, source change Segment/TerminalOrbit/StateVector, SOI/body change, loop epoch shift applied) | SegmentChangeWindow |
| `LineVisibilityChange` | `line.active` or `drawIcons` decision transitions | SectionChangeWindow |
| `PolylineLegChange` | a polyline leg activates / deactivates for a recording, or `IsRenderingNonOrbitalLeg` flips | SectionChangeWindow |
| `MarkerVisibilityChange` | an IMGUI / atmospheric marker starts or stops drawing, or its skip-reason changes | SectionChangeWindow |

`FirstPosition` has two emit paths for the same phase: in the MVP it is probe-derived
(emitted on the first end-of-frame truth read for a pid, needs no recordingId or
decision hook); in the second cut it is also decision-derived at the orbit-apply caller,
carrying the applied `OrbitSegment`. Same phase tag, two sources. The MVP emits
`GhostCreated` / `GhostDestroyed` from the lifecycle path and `FirstPosition` from the
first probe read; `SegmentApplied` and the decision-derived variants are second-cut.

### Tier B: per-frame rendered truth (change-based, PROTO surfaces only)

The end-of-frame probe samples the ACTUAL state per tracked ghost and emits one line
per field only when that field changes (`VerboseOnChange`), so a one-frame toggle out
and back is two lines, not silence, and steady state is one line then quiet:

- renderer: `OrbitRendererBase.{enabled, drawMode, drawIcons}`
- line: `VectorLine.active`, read directly via the public `OrbitRendererBase.OrbitLine` property (no reflection: the field is `orbitLine`, exposed by `OrbitLine`)
- orbit: `OrbitDriver.orbit.{referenceBody, semiMajorAxis, eccentricity}`
- world position: `Vessel.GetWorldPos3D()` (jump detector, not on-change)

Inside an open detailed window, the probe additionally emits a full per-frame snapshot
line (ungated) so a window captures continuous motion, not just transitions.

Limitation (explicit): the probe runs in `LateUpdate` at execution order 10000, which
is BEFORE the OnGUI phase. The two IMGUI surfaces (`DrawMapMarkers`,
`DrawAtmosphericMarkers`) draw in OnGUI, so the probe cannot read their rendered truth.
This is acceptable because for IMGUI the decision and the draw are the SAME call: the
marker is blitted at exactly the world position the code computed, so there is no
decision-vs-truth gap to reconcile. IMGUI surfaces are therefore decision-only (Tier A
visibility transitions + the existing `meshVsTraj` gap diagnostic), and Tier B / the
reconciliation layer cover only the proto-vessel surfaces, where KSP or another patch
can mutate state between our decision and the render.

### Tier C: anomalies (always emitted + open window + flush ring buffer)

Pure predicates, each with explicit suppression rationale (cf. the mesh tracer's
floating-origin / zero-velocity carve-outs):

- `icon-jump`: position delta exceeds expected motion. (Shipped refinement, branch
  `maprender-iconjump-warp`: the delta is measured in the orbit's BODY-RELATIVE frame
  `GetWorldPos3D - referenceBody.position`, NOT the raw world frame - comparing a
  raw-world delta against a body-centered orbital speed flagged smooth fast coasts of
  distant ghosts at high warp as false positives, because the reference-body's own
  world motion dominates the raw delta.) Expected motion is
  orbit-derived (orbital speed * dt * warpRate), an improvement over the prototype's
  fixed 1000 km/frame threshold which was warp-tuned rather than warp-aware. Pin the
  `dt` source explicitly (`Time.unscaledDeltaTime` for the visual frame) and read
  `TimeWarp.CurrentRate`; keep the prototype's fixed threshold as a floor for
  degenerate / near-zero-velocity orbits. Suppressed on floating-origin shift frames
  (reuse `ReFlySettleStabilityTracker.LastFloatingOriginShiftFrame`, as
  `GhostRenderTrace` does) and on the first frame after a per-pid state reset (see
  scene-transition clearing below).
- `line-blink`: `line.active` toggled within N frames. Detectable from the truth read
  alone (no decision needed), so it is in the MVP.

  FIVE PRINCIPLED EXEMPTIONS, each a POSITIVE fact about a real transition rather
  than a widened threshold, and each added only after its own measured pass:
  `bodyChanged` (the toggle pair straddles a reference-body / segment seam),
  `offWindowCovered` (every frame of the dark window had an actual trajectory-polyline
  line painted for the same recording — nothing went dark), since
  LINE-BLINK-JUMP-STRADDLE-DETECTOR-GAP was closed `windowTransitionExempt` — **the pair
  left the recording's rendered body-frame window and came back onto a clock the
  recording COVERS** — and since V15M-LINEBLINK-IS-TRACEDPATH-HANDOFF-CADENCE was closed
  `tracedPathHandoffExempt` (its own sub-section below). The last two read the DECISION
  side rather than the truth side. `GhostOrbitLinePatch` stamps a three-state
  `RenderWindowCoverage` onto each frame's `LineRenderIntent`, and only where the branch
  condition IS the measurement: `Outside` at `past-body-frame-end` /
  `before-body-frame-start` and at `parking-conic-loiter-hold`, `Inside` at
  `director-stockconic-visible` and `visible-body-frame`, `Unknown` everywhere else.
  `ClassifyLineToggle` reduces one toggle to `WindowExitOff` / `InsideWindowOn` /
  `Other`; `ResolveWindowTransitionExempt` exempts only when BOTH halves are proven, one
  of each kind, with the probe stamping each toggle's verdict per pid so whichever edge
  the detector catches has the other half on record.

  BOTH HALVES, because one is never enough — in either direction.
  `parking-conic-loiter-hold` holds the line LIT while the clock is outside the window
  and sits in the same `pastEnd || beforeStart` block as the window-exit OFF, so a pair
  pivoting on it has nothing inside the window and is a real on-screen flash: dark →
  hold (caught on the lit edge) and hold → dark one frame later (caught on the dark edge,
  where its partner has already aged past the frame window, so a dark-half-only rule made
  the whole flash raise NOTHING). The coverage is also deliberately NOT a generic "clock
  outside whatever bounds this site logged": `stale-segment-awaiting-reseed` reads
  outside-bounds but those are the APPLIED SEGMENT bounds lagging INSIDE the window, and
  `terminal-visible` is LIT past the recorded window while stamping nothing — which is
  why `Inside` must be a positive fact rather than "not `Outside`".

  CANNOT-MASK CONTRACT (the house analogue is the log validator's
  `ParseSuppressionList` refusing to suppress FMT/WRN). Every conjunct is fail-closed:
  anything unproven lands in `Other`, and `Other` never exempts on either edge — so the
  exemption fires only on a pair whose two halves were each MEASURED by the site whose
  branch condition is that measurement, never on absence of evidence. Every within-window
  OFF reason (`polyline-owns-phase`, `below-atmosphere` /
  `terminal-below-atmosphere`, `stale-segment-awaiting-reseed`,
  `post-polyline-release-grace`, `director-terminal-suppress`) still raises through THIS
  exemption, as do a frame where the Postfix never ran, a decision that disagrees with the
  truth read, and a degenerate line read. (`director-traced-path-suppress` used to be
  named in that list and still leaves coverage `Unknown`, so it still earns nothing here —
  it is exempted, conditionally, by the separate handoff rule below.) Pinned by
  `LineBlinkWindowExitExemptionTests`, whose
  `CoverageStamps_AreConfinedToTheFourMeasuringDecisions` cell is a SOURCE gate — the stamp
  is an ENUM VALUE, so any widening must spell `RenderWindowCoverage.Inside` / `.Outside`
  and is counted, catching the trailing POSITIONAL argument a string grep would miss — and
  `CoverageStamp_DefaultsToUnknown_AndHasOneWriter` pins `RecordLineIntent` to one
  production call site.

  THE TRACEDPATH-HANDOFF EXEMPTION (`tracedPathHandoffExempt`,
  V15M-LINEBLINK-IS-TRACEDPATH-HANDOFF-CADENCE). The Director's StockConic → TracedPath
  descent handoff kills the proto line PERMANENTLY — the line never comes back, the ghost
  retires — so it is ONE correct transition, not a flicker; but under high warp
  (~130 s/frame across a ~170 s terminal window) the OFF can land within the 8-frame
  window of the ON that opened the same window, and the detector cannot tell the two
  apart from the truth read. None of the three exemptions above reaches it: the bodies
  match, the suppress site stamps NO `RenderWindowCoverage` (correctly — it hides the line
  because the spine handed the leg away, not because a clock left a window), and the
  measured lane is map-CLOSED flight, where the polyline's ownership/paint publish sits
  past `MapView.MapIsEnabled` and never runs, so no coverage bit exists on either edge.
  The positive fact is the OFF edge's own branch condition,
  `ShadowRenderDriver.IsTracedPathOwnedThisFrame`, carried on the intent as a second
  enum-valued stamp (`LineHandoffKind.TracedPathOwned`, exactly one write site, the same
  single-writer `RecordLineIntent` channel as the coverage stamp).
  `ResolveTracedPathHandoffExempt` is fail-closed on six conjuncts: a DEFINITIVELY dark
  edge; a fresh decision AGREEING with the truth; the handoff stamp; a prior toggle that
  is a proven `InsideWindowOn` (the same both-halves discipline); and TWO anti-masking
  conjuncts. **(5)** Whenever the ownership/paint PUBLISH SURFACE ran this frame, the
  polyline must ALSO actually have covered the ghost (`polylinePainted || polylineOwns`),
  so a map-OPEN handoff that claims the leg and then draws nothing keeps raising.
  **(6) The selector-alone lane is itself a POSITIVE fact**: when the publish surface did
  NOT run, the exemption requires a positively measured CLOSED map (`mapWasOpen` false),
  never the absence of the publish. `publishSurfaceRan == false` is a NEGATIVE fact and is
  strictly broader than "map closed" — the Driver's walk also misses its epilogue on the
  TRACKSTATION / FLIGHT controller-not-yet-awake defers (both sit AFTER the
  `MapView.MapIsEnabled` gate), on any exception escaping the walk body, and when no Driver
  exists — and in all three the map can be OPEN with nothing drawn. The alone-lane's whole
  justification is `ownership-publish-surface-never-ran` meaning *no line on screen for
  anyone to see blink*, which only the closed map actually establishes. "Did the publish
  surface run" is the EXISTING `pendingDrawsFrame` walk-completed stamp read through
  `GhostTrajectoryPolylineRenderer.DidOwnershipPublishRunOnFrame`, not a new per-frame
  signal; that stamp is written BEFORE `NoteOwnershipPublish` (~50 lines above it, no early
  return between), and what makes the reuse sound is that the probe's actual inputs — the
  ownership and paint sets — are populated during the per-recording walk, ahead of the
  stamp. Source-gated alongside the coverage stamps in
  `LineBlinkWindowExitExemptionTests` (one-spelling count on the handoff stamp, plus a pin
  that the publish-surface signal keeps reusing that walk-completed stamp and that the
  stamp still precedes the publish), with a dedicated cell for the map-OPEN-but-walk-deferred
  state asserting it still raises; the two
  exemptions constrain each other, since the suppress site must never ALSO become a fifth
  coverage stamp.

  THE TRACEDPATH-RETURN EXEMPTION (`tracedPathReturnExempt`, LINE-BLINK-ON-A-LEG-SHORTER-THAN-A-FRAME).
  The other way round: the line went dark on a leg the trajectory line draws, and one frame at high
  warp was longer than the whole leg, so the next frame is already on the conic behind it (a 26 s
  climb, a frame of 40 s). `TracedPathDarkUT` keeps the clock of the dark frame, only from a definitively
  dark edge with a fresh decision that carries the `TracedPathOwned` stamp. `ResolveTracedPathReturnExempt`
  needs three facts: the ON edge is a proven `InsideWindowOn`; the window it came on in STARTS after
  the clock of the dark frame (`LineRenderIntent.LitFromUT`), so the leg is over and the line did not
  come back into the window it left; and the map was closed on every frame since, so no trajectory line
  could have been on screen. With the map open the trajectory line must be painted on each dark frame,
  which is `offWindowCovered` and stays as strict as it was.

  All four decision/coverage suppressions log a `line-blink-suppressed` line carrying
  every guard flag (`offWindowCovered=` / `windowTransitionExempt=` /
  `tracedPathHandoffExempt=` / `tracedPathReturnExempt=` / `bodyChanged=`), the two toggle
  verdicts (`toggleVerdict=` / `priorToggleVerdict=`, so a reader sees WHICH proof was
  missing), the decision's `intentReason=`, and — since the handoff exemption landed —
  `intentHandoff=` / `publishSurfaceRan=` / `mapWasOpen=` (the last two together separate
  "coverage proof missing" from "walk never reached its epilogue while the map was open"),
  because a silent guard on a gated token is undebuggable. Read the
  attribution precisely: `bodyChanged` short-circuits AHEAD of all of them and never reaches
  that line, so a toggle pair a body change would also have exempted is attributed to
  whichever other guard is true. That overstates those guards' reach rather
  than hiding it, which is the safe direction for an over-firing audit.
- `orbit-discontinuity`: sma / ecc / body changed between truth reads without a
  `SegmentApplied` (second cut) or SOI change explaining it. In the MVP this degrades
  to a plain change-log; the "without an explaining event" qualifier needs the decision
  layer.
- `polyline-orbit-overlap`: `IsRenderingNonOrbitalLeg(rec)` true AND `line.active`
  true for the same ghost on the same frame (the seam the `map-trajectory-polyline`
  worktree fought; both surfaces drawing at once).
- `decision-vs-truth` (second cut only): a same-frame intended-state recorded by a
  decision hook disagrees with the end-of-frame truth read. See the staleness rule
  under Two-layer capture.

On any anomaly, flush a short pre-event ring buffer so the frames LEADING UP to the
blink/jump are dumped too, not just the ones after. This is modeled on
`TraceSeparation`'s pre-event window, but note `TraceSeparation` keeps a single global
ring (`TraceSeparation.cs:29`); the map tracer needs a small per-pid ring, which is new
code, not a drop-in reuse.

---

## Core architecture

A static `internal` class `MapRenderTrace`, structurally a sibling of
`GhostRenderTrace`, plus one MonoBehaviour for the end-of-frame truth pass (fold in
`GhostRenderStateProbe`).

### Identity key

Two different keys for two different purposes, which resolves both the chain-ghost gap
and the recordingId-collision concern the review raised:

- Per-ghost STATE (prevWorldPos, prev field snapshots, per-pid ring buffer, frame
  intent) is keyed by `Vessel.persistentId`. This is the map world's native key
  (`GhostMapPresence.ghostMapVesselPids`) and covers EVERY ghost population with no
  gap: timeline (`vesselsByRecordingIndex`), chain (`vesselsByChainPid`), loop, and
  overlap. The MVP uses only this key.
- The detailed WINDOW (and, in the second cut, the shared registry with the mesh
  tracer) is keyed by `recordingId`, which is coarse on purpose: opening a window for a
  recording should light up all of that recording's surfaces. recordingId is mostly 1:1
  with a live proto-vessel on the map side because a looped mission replays through a
  single re-pinned proto (`GhostMapPresence` per-pid epoch shift +
  `ghostOrbitLoopShiftedPids`), unlike the flight mesh where loop members spawn
  multiple ghosts per recording (which is why the mesh tracer keys state by
  `(recordingId, ghostIndex)`).

recordingId is needed only for the window/second-cut, and is resolved per pid via
`GhostMapPresence.vesselPidToRecordingId`. That reverse map is currently INCOMPLETE: it
is written only inside `TrackRecordingGhostVessel` (`GhostMapPresence.cs:9032, 9044`),
which runs on the recording-index path; the chain create path (`CreateGhostVessel`,
around `GhostMapPresence.cs:2203-2206`) registers the pid in `ghostMapVesselPids` via
`BuildAndLoadGhostProtoVesselCore` (`:9455`) and sets `vesselsByChainPid[...] = vessel`,
but never writes `vesselPidToRecordingId`. So chain-tip ghosts have no reverse entry
today. The second cut must complete it: in `CreateGhostVessel` (where both `vessel` and
`traj` are in scope) write `vesselPidToRecordingId[vessel.persistentId] =
traj.RecordingId`, keyed by the live ghost `vessel.persistentId` (the same key
`TrackRecordingGhostVessel` uses at `:9032`), NOT `chain.OriginalVesselPid` (the
`vesselsByChainPid` key). This is a latent-gap fix worth making regardless, and it is
the ONLY production code the tracer touches. Until it lands, the MVP is unaffected
because it keys state by pid and does not need recordingId.

### RenderSurface enum

Mirror `GhostRenderTrace.RenderSurface`. Every emitted line carries `surface=` so a
grep slices by surface:

- `ProtoOrbitLine` - the scaled-space Vectrosity orbit line
- `ProtoIcon` - the native KSP map icon driven by the OrbitDriver
- `Polyline` - the non-orbital `GhostTrajectoryPolylineRenderer` leg
- `ImguiLabeledMarker` - the flight-scene `ParsekFlightMapMarkers.DrawMapMarkers` labeled marker
- `AtmosphericMarker` - the TS `ParsekTrackingStation.DrawAtmosphericMarkers` marker

### Two-layer capture (second cut)

1. Decision layer: gated emits at each Parsek decision site recording WHAT we decided
   and WHY (the reason strings already in the scattered logs). Each decision hook also
   stores the per-pid intended state into a frame-scoped map, STAMPED with the Unity
   `frameCount` at which it was written.
2. Truth layer: one observer MonoBehaviour at `[DefaultExecutionOrder(10000)]` (after
   every patch and the polyline Driver at -50 have run) reads the ACTUAL rendered state
   and (a) emits Tier-B change-based truth, (b) runs Tier-C anomaly predicates, and
   (c) for proto surfaces only, runs `ReconcileMapRenderState(intended, actual)`.

Cadence / staleness rule (addresses a real false-positive risk): decision hooks fire at
four different cadences - a ~0.25 s lifecycle tick (`UpdateTrackingStationGhostLifecycle`),
per-physics `OrbitDriver.updateFromParameters` (icon-drive Prefix), per-render
`OrbitRendererBase.LateUpdate` (line Postfix), and per-OnGUI (markers). Reconciliation
compares intended-vs-actual ONLY when the stored intent was stamped on the SAME Unity
frame as the truth read (`IntentFreshnessFrames = 0`). As implemented, intent is recorded
only from the per-render line Postfix (same LateUpdate frame as the order-10000 probe), so
no slack is needed; allowing slack would reconcile a STALE intent against a later
grace-defer frame that legitimately changed the rendered state without re-recording it (a
false positive). Intent older than that is dropped, not flagged: a lifecycle-tick
intent that is 0.24 s (many frames under warp) stale is NOT a mismatch, it is just old.
Lifecycle-tick state changes are surfaced as Tier-A structural events, not as per-frame
reconciliation inputs. `ReconcileMapRenderState(intended, actual)` is a pure function
returning a list of mismatch tokens and is the unit-test surface for this layer.

### Detailed-window + ring buffer

Reuse the mesh tracer's window machinery: `detailedUntilByRecording` keyed by
recordingId, `OpenDetailedWindow(recordingId, ut, seconds, reason)`,
`IsDetailedWindowOpen`. Add a small per-pid pre-event ring buffer (new code) that
flushes on Tier-C anomalies.

### Shared window with `GhostRenderTrace` (second cut, re-specified)

The first draft called this "a pure move (no behavior change)". It is NOT, as written,
because `GhostRenderTrace.OpenDetailedWindow` early-returns on `!IsEnabled`
(`GhostRenderTrace.cs:234`) with `IsEnabled` hard-wired to `ghostRenderTracing`
(`:871-873`), and `GhostRenderTraceTests.cs:259` asserts the window does not open when
disabled. The correct, behavior-preserving design:

- Extract ONLY the registry (the `detailedUntilByRecording` dictionary plus a gate-free
  `Open` / `IsOpen` pair) into a shared `RenderTraceWindow` helper.
- Each tracer keeps its OWN gated wrapper: `GhostRenderTrace.OpenDetailedWindow` retains
  its `if (!IsEnabled) return;` then calls the shared `Open`. So the mesh tracer's
  disabled-behavior and the `:259` test contract are preserved.
- Cross-leak is already prevented at the EMIT site, not the window: `GhostRenderTrace`
  emits go through `ShouldEmitPhase`, which checks `IsEnabled` FIRST
  (`GhostRenderTrace.cs:617-620`) before consulting the window. So `mapRenderTracing` on
  with `ghostRenderTracing` off cannot make the mesh tracer emit, even if a map-opened
  window is visible in the shared registry. The window being open is necessary but not
  sufficient to emit; the per-tracer `IsEnabled` is the sufficient gate.

With that, the payoff is real and safe: a mesh anomaly opens the window and the map
tracer also emits full detail for that recording on the same frames, and vice versa,
giving full-stack mesh+map correlation from one grep, with neither tracer emitting when
its own setting is off. This depends on the completed reverse map (above), so it is
second-cut only.

---

## Settings toggle: `mapRenderTracing`

Wired like `ghostRenderTracing`. The first draft under-counted the mirror sites; the
COMPLETE set (verified against every `ghostRenderTracing` occurrence) is below. Missing
the save block in particular ships a setting that loads and restores but never persists.

1. `Source/Parsek/Config/ParsekSettings.cs` (next to `ghostRenderTracing`, ~line 54):

   ```csharp
   [GameParameters.CustomParameterUI("Map/TS render tracing (Warning: huge logs)",
       toolTip = "When enabled, write detailed map and tracking-station ghost render diagnostics to KSP.log. Leave off for normal playtests.")]
   public bool mapRenderTracing = false;
   ```

2. `Source/Parsek/Config/ParsekSettingsPersistence.cs` - mirror EVERY `ghostRenderTracing`
   site:
   - `private const string MapRenderTracingKey = "mapRenderTracing";` (~line 45)
   - `private static bool? storedMapRenderTracing;` backing field (~line 60)
   - load parse alongside `ghostRenderTracingStr` (~line 166), including the
     no-value-uses-default verbose line (~line 174)
   - debug-summary fragment in the load summary (~line 231)
   - restore block mirroring `:316-323`
   - `internal static void RecordMapRenderTracing(bool value)` mirroring
     `RecordGhostRenderTracing` (`:398`), including the dedup early-out (`:407`)
   - SAVE / `AddValue` block mirroring `:522-523` (REQUIRED for persistence; omitted in
     the first draft)
   - debug-summary fragment in the save summary (~line 546)
   - `ResetForTesting` clear mirroring `:569`
   - test accessor `GetStoredMapRenderTracing()` (`:635`) and setter
     `SetStoredMapRenderTracingForTesting(bool?)` (`:682`) - needed by the persistence
     round-trip unit test

3. `Source/Parsek/UI/SettingsWindowUI.cs`:
   - a `GUILayout.Toggle` in `DrawDiagnosticsSettings` immediately after the
     `ghostRenderTracing` toggle (`:446-454`), calling
     `ParsekSettingsPersistence.RecordMapRenderTracing(...)` and logging
     `Setting changed: mapRenderTracing=...`
   - the reset-to-defaults path that sets `s.ghostRenderTracing = false` (`:194/204`)
     also sets `s.mapRenderTracing = false` and records it

4. `MapRenderTrace.IsEnabled`:

   ```csharp
   private static bool IsEnabled =>
       ForceEnabledForTesting
       || (ParsekSettings.Current != null && ParsekSettings.Current.mapRenderTracing);
   ```

5. Fold `GhostRenderStateProbe.Enabled` (`GhostRenderStateProbe.cs:59`, currently a
   hardcoded `false`) into this setting: the end-of-frame probe's `LateUpdate`
   early-returns unless `MapRenderTrace.IsEnabled`. Delete the standalone `Enabled`
   flag.

Both representations were required to match the existing pattern at the time: the
`[GameParameters.CustomParameterUI]` attribute drove the stock difficulty-settings
screen, and the manual `SettingsWindowUI` toggle drives the Parsek settings window.
`ghostRenderTracing` carries both; `mapRenderTracing` does too. SUPERSEDED 2026-09-14
for the attribute half only: `ParsekSettings.GameMode` now returns
`GameParameters.GameMode.NONE`, so no `CustomParameterUI` on this node draws anywhere and
the `SettingsWindowUI` toggle is the sole surface. The attribute is kept (inert, and its
`autoPersistance` default is what keeps the value in the save); a NEW setting needs the
`SettingsWindowUI` half and the persistence mirror, not a difficulty-screen control.

---

## Hook placement

Decision-layer hooks (second cut: record intended state + emit gated decision line).
Anchors are current-as-of this branch; treat as "around":

| Site | File:anchor | Surface | Contributes | recordingId in scope? |
| --- | --- | --- | --- | --- |
| `GhostOrbitIconDrivePatch.Prefix` | `Patches/GhostOrbitLinePatch.cs:107` | ProtoIcon | clamped `driveUT`, epoch shift, on-arc decision, propagated lat/lon/alt + mna, divergence-from-line | via pid reverse map |
| `GhostOrbitLinePatch.Postfix` | `Patches/GhostOrbitLinePatch.cs:534` | ProtoOrbitLine / ProtoIcon | intended `line.active` / `drawIcons` + reason | via pid reverse map |
| `GhostOrbitArcPatch.Prefix` | `Patches/GhostOrbitLinePatch.cs:919` | ProtoOrbitLine | arc bounds `fromE`/`toE`, ecc, sma, clipped draw range | via pid reverse map |
| `GhostMapPresence.UpdateGhostOrbitForRecording` | `GhostMapPresence.cs:6736` | ProtoOrbitLine | `SegmentApplied` + `FirstPosition`: applied `OrbitSegment`, source, world pos, body-frame bounds cache write | yes (recordingIndex -> id) |
| `GhostMapPresence.UpdateGhostOrbit` (chain) | `GhostMapPresence.cs:2248` | ProtoOrbitLine | chain-pid `SegmentApplied` + `FirstPosition` | via reverse map (post-fix); no `traj` in scope at :2248 |
| `GhostMapPresence.Update*GhostLifecycle` | `GhostMapPresence.cs:5801` | (lifecycle) | `GhostCreated` / `GhostDestroyed` | yes |
| `GhostTrajectoryPolylineRenderer.Driver.LateUpdate` | `Display/GhostTrajectoryPolylineRenderer.cs:921` | Polyline | which legs drew, head-UT gate, `IsRenderingNonOrbitalLeg` transition | yes (rec.RecordingId) |
| `ParsekFlightMapMarkers.DrawMapMarkers` | `ParsekFlightMapMarkers.cs` | ImguiLabeledMarker | marker pos source (mesh vs traj), `meshVsTraj` gap, skip reason (decision-only) | yes |
| `ParsekTrackingStation.DrawAtmosphericMarkers` | `ParsekTrackingStation.cs:304` | AtmosphericMarker | per-marker draw + `AtmosphericMarkerSkipReason` transition (decision-only) | yes |

Hook `SegmentApplied` / `FirstPosition` at the two CALLERS
(`UpdateGhostOrbitForRecording`, `UpdateGhostOrbit`) rather than at the shared private
`ApplyOrbitToVessel` (`GhostMapPresence.cs:7715`), which is `private` and keyed by a
bare `Vessel`. `UpdateGhostOrbitForRecording` has the recordingIndex (hence id) in
scope; `UpdateGhostOrbit(uint chainPid, ...)` at `:2248` has only `chainPid` and must
resolve the id through the completed reverse map (`vesselPidToRecordingId`) or the
chain's tip recording id, so this caller hook is second-cut, after the reverse-map fix.
The callers already log "Orbit updated" today, so the hook lands where the existing
diagnostic is.

Truth-layer hook (the folded `GhostRenderStateProbe`):

| Site | Order | Contributes |
| --- | --- | --- |
| `MapRenderProbe.LateUpdate` (was `GhostRenderStateProbe`) | `[DefaultExecutionOrder(10000)]` | Tier-B change-based proto truth, Tier-C anomalies, and (second cut) proto-surface reconciliation vs the frame's same-frame intent |

Two fold-in fixes for the probe (both from the review):
- Clear per-pid state (`prevWorldPos` at `GhostRenderStateProbe.cs:74`, plus the
  on-change snapshots) on scene transition, otherwise a stale `prevWorldPos` carried
  across a TS <-> flight switch fires a spurious `icon-jump` on re-entry. Subscribe a
  scene-switch clear, or clear whenever `ghostMapVesselPids` is rebuilt.
- Iterate `ghostMapVesselPids` directly and resolve each pid to its `Vessel` (cached
  lookup) instead of scanning all of `FlightGlobals.Vessels` and filtering
  (`GhostRenderStateProbe.cs:99-109`). Enabled-path cost becomes O(ghosts), not O(all
  vessels). Idle cost is already zero (gated off).

---

## Log schema

Reuse `GhostRenderTrace`'s `key=value` line format and helpers (`FormatVector3`,
`FormatVector3d`, `FormatQuaternion`, `FormatDouble`, `Token`, `ShortId`, `Bool`).
Single subsystem tag `MapRenderTrace`. Prefix on every line:

```
phase=<Phase> surface=<Surface> rec=<shortId> recId=<full> pid=<persistentId>
frame=<unityFrame> currentUT=<liveUT> effUT=<recordedClockUT>
```

(rec/recId are `<none>` for chain ghosts until the reverse-map fix lands; pid is always
present.)

Representative lines:

```
phase=GhostCreated  surface=ProtoIcon      pid=100037 frame=1182 currentUT=1234.500 effUT=1234.500 vessel=Munar_Probe body=Mun
phase=FirstPosition surface=ProtoOrbitLine pid=100037 frame=1183 worldPos=(...) sma=... ecc=... reason=first-apply
phase=SegmentApplied surface=ProtoOrbitLine pid=100037 segIndex=3 source=Segment body=Mun sma=... ecc=... soiChanged=true loopShift=0.000
phase=LineVisibilityChange surface=ProtoOrbitLine pid=100037 lineActive=true drawIcons=OBJ reason=visible-body-frame bounds=[...]
phase=Reconcile     surface=ProtoOrbitLine pid=100037 reason=line-toggled-after-decision intended=lineActive:true actual=lineActive:false  (IMPORTANT)
phase=Anomaly       surface=ProtoIcon      pid=100037 reason=icon-jump dPos=34211883m expectedDP=2860m warpRate=1000  (IMPORTANT)
```

Tier-A / Tier-C lines go to `ParsekLog.Info` (important). Tier-B and in-window detail
go to `ParsekLog.Verbose` / `VerboseOnChange` / `VerboseRateLimited`.

---

## What this consolidates / replaces

The tracer is a net SIMPLIFICATION of the current logging, not an addition on top:

- Absorbs and deletes the inline frozen-arc diagnostics: per-frame icon-position
  truth, icon-orientation truth fields, orbit-line vs vessel-transform longitude
  divergence, frame-to-frame jump detector. These move out of the decision hot paths
  into the gated probe.
- Folds `GhostRenderStateProbe` in entirely (its `Enabled` bool becomes the
  `mapRenderTracing` setting; its sampling becomes Tier-B; its jump detector becomes a
  Tier-C anomaly).
- Re-homes the existing scattered logs under one tag and one window: `GhostMap`
  orbit-update / icon-pos-delta / body-frame-cache, `GhostOrbitLine` decision,
  `GhostOrbitArc` clip, `TrackingStation` atmospheric-marker summary, `ReaimSeam`
  map-apply. Lifecycle COUNT summaries (created/destroyed/updated per tick) STAY as the
  existing `GhostMap` aggregate lines (they are not per-ghost detail); the tracer owns
  the per-ghost structural events.

The reconciliation layer (second cut) is genuinely new; the MVP is mostly
consolidation plus the existing probe.

---

## Performance and gating discipline

Per the project Visual and Recording Design Principle, many ghosts render at once and
the probe does per-frame, per-ghost truth reads (`OrbitRendererBase.OrbitLine.active`
plus the renderer / orbit fields) plus position sampling. That is forbidden in normal
play. Mitigations, all already established:

- Off by default. When disabled, every entry point is a `null`-check plus a bool check
  and returns. No truth reads, no sampling, no allocation. This matches
  `GhostRenderTrace` (`if (!IsEnabled) return;`).
- The line truth is read directly through the public `OrbitRendererBase.OrbitLine`
  property (no reflection). `VectorLine.active` is a compile-time member, the same
  access `GhostOrbitLinePatch` uses to toggle the ghost orbit line.
- Tier-B is change-based, not per-frame dumps. Full per-frame detail only inside open
  windows.
- Probe runs only in `FLIGHT` and `TRACKSTATION` and only when `ghostMapVesselPids` is
  non-empty (already gated this way in the prototype, `:92-97`). Enabled-path iteration
  is O(ghosts) after the fold-in fix above.
- Soft rate-limit on runaway anomalies (e.g. a hyperbola fling), as the prototype does
  on the jump detector (`:171-175`).

---

## Testability

Mirror `GhostRenderTrace`'s test design (`GhostRenderTraceTests`):

- `ForceEnabledForTesting` flag and `FrameCounterOverrideForTesting` /
  `FloatingOriginFrameOverrideForTesting` seams so xUnit drives deterministic frames.
- Pure predicates with no Unity dependency, unit-tested directly:
  `EvaluateGate(...)` (reason strings), `IsIconJump(dPos, expectedMotionMeters, currentFrame, floatingOriginShiftFrame, justReset, bodyChanged)` (dPos is the body-relative delta; `bodyChanged` suppresses SOI-crossing frames),
  `IsOrbitDiscontinuity(...)`, and `ReconcileMapRenderState(intended, actual)` (second
  cut).
- Unity-ECall isolation: any method that touches `Time.frameCount`,
  `Transform.position`, `Vessel.GetWorldPos3D`, or `VectorLine.active` (via the
  `OrbitRendererBase.OrbitLine` property) is isolated in its own helper so the JIT
  verifier in the xUnit runtime never walks an ECall on an unreachable branch.
- Log-assertion tests using `ParsekLog.TestSinkForTesting` to confirm each structural
  event and anomaly emits the expected `phase=` and `reason=` tokens.
- Persistence round-trip unit test for `mapRenderTracing` using the
  `Get/SetStoredMapRenderTracingForTesting` accessors and `ResetForTesting`, mirroring
  the existing `ghostRenderTracing` persistence tests (NOT an in-game test; the first
  draft mis-cited `RuntimeTests.cs:3702`, which is a Trace-Sep separation test, not a
  setting round-trip).
- Optional in-game smoke test (`InGameTests/RuntimeTests.cs`): flip `mapRenderTracing`
  on, spawn a ghost in the TS, assert the probe emits `GhostCreated` and at least one
  Tier-B truth line, restore the setting. There is no existing round-trip in-game test
  to mirror; write it fresh.

---

## Coordination and migration risks

1. Two sibling worktrees already added map/TS draw logging on a NEWER `origin/main`
   than this base branch: `add-map-ts-draw-logging` (touches
   `GhostTrajectoryPolylineRenderer.cs`, `GhostMapPresence.cs`,
   `ParsekPlaybackPolicy.cs`) and `map-ts-draw-logging` (collapses the per-frame
   GhostMap "Orbit updated" log to on-change). The tracer must SUBSUME these, not stack
   on them, or we double-log. Decision: implement on a branch off `origin/main` and
   land it after (or instead of) those worktrees, migrating their change-based logs
   onto the tracer.
2. `GhostRenderStateProbe` and the inline icon-truth diagnostics live on
   `fix-ghost-map-icon-frozen-arc`, which is not yet on `origin/main`. The implementing
   branch needs that code (sequence the frozen-arc PR first, or cherry-pick the probe).
3. The `RenderTraceWindow` extraction touches `GhostRenderTrace`. Keep it a registry-only
   move with the gate left in each tracer's wrapper (see Shared window) so
   `GhostRenderTraceTests` stays green, in its own commit.
4. `[ERS-exempt]` scope: `GhostMapPresence.cs`, `ParsekUI.cs`,
   `ParsekTrackingStation.cs`, `GhostTrajectoryPolylineRenderer.cs` are already
   allowlisted (`scripts/ers-els-audit-allowlist.txt`). The new probe reads
   `ghostMapVesselPids` + `FlightGlobals.Vessels`, NOT `RecordingStore.CommittedRecordings`,
   so `MapRenderTrace.cs` / `MapRenderProbe.cs` likely need no exemption. If any new
   read of `CommittedRecordings` is added, route through `EffectiveState` or add the
   file to the allowlist with a rationale, or `GrepAuditTests` fails the build.

---

## Open questions / decisions to confirm

1. Build the second-cut reconciliation layer at all, or stop at the probe-only MVP?
   Recommendation: MVP first, add reconciliation only if a real bug needs decision
   attribution that the truth read cannot give.
2. Complete the `vesselPidToRecordingId` reverse map for chain ghosts as part of this
   work (needed by the second cut, useful regardless), or treat it as a separate
   prerequisite fix? Recommendation: include it, scoped as a one-line latent-gap fix.
3. Expected-motion model for the jump detector: orbit-derived
   (orbital speed * dt * warpRate) with the prototype's fixed threshold as a floor.
   Confirm the `dt` and warp-rate sources.
4. Single setting vs two: one `mapRenderTracing` covering both map view and TS, or
   split. Recommendation: one setting; map and TS share the same render surfaces and
   code paths.

---

## Phased implementation plan

MVP (probe-only, no recordingId / reverse-map / reconciliation):

1. `mapRenderTracing` setting wiring (the full set in Settings toggle above) +
   `MapRenderTrace.IsEnabled` + the `RenderSurface` enum + reused formatters. No hooks.
   Pure-predicate + persistence-round-trip unit tests.
2. Fold `GhostRenderStateProbe` into `MapRenderProbe`: Tier-B change-based proto truth
   + the jump / line-blink anomalies, gated by `mapRenderTracing`; delete the standalone
   `Enabled` bool; add the scene-change state clear and the O(ghosts) iteration fix.
3. Tier-A structural events that are observable WITHOUT decision hooks
   (`GhostCreated` / `GhostDestroyed` from the lifecycle path; `FirstPosition` from the
   first truth read for a pid). Migrate / delete the inline frozen-arc diagnostics.

Optional second cut (decision attribution + reconciliation):

4. Complete `vesselPidToRecordingId` for chain ghosts; add the
   recordingId-keyed window; extract the shared `RenderTraceWindow` (registry-only,
   gate in wrappers, `GhostRenderTraceTests` green).
5. Decision hooks for the proto-vessel surfaces (`SegmentApplied`, `FirstPosition`,
   `LineVisibilityChange`, arc) at the callers, recording same-frame-stamped intent.
6. `ReconcileMapRenderState` + `decision-vs-truth` (proto only) + the same-frame
   staleness rule + `polyline-orbit-overlap` + the per-pid pre-event ring flush.
7. Decision hooks for the IMGUI surfaces (`DrawMapMarkers`, `DrawAtmosphericMarkers`,
   decision-only) and the polyline Driver (`PolylineLegChange`); migrate the two sibling
   worktrees' change-based logs onto the tracer.

Always:

8. CHANGELOG + `todo-and-known-bugs.md` + `.claude/CLAUDE.md` file-layout entry for
   `MapRenderTrace.cs` / `MapRenderProbe.cs` (+ shared `RenderTraceWindow` if built).

## Post-change checklist (when implemented)

- `ParsekScenario` OnSave/OnLoad: not needed; the setting persists via
  `ParsekSettingsPersistence`, not the scenario.
- Test generators: not needed; the tracer reads live render state, not recording data.
- Settings persistence round-trips (`mapRenderTracing` load / record / SAVE / restore /
  reset).
- `dotnet test` green, including the `GhostRenderTrace` tests after the (registry-only)
  window extraction.
- `.claude/CLAUDE.md`: add the new files to the key-files list; note the shared
  `RenderTraceWindow` and the completed `vesselPidToRecordingId` reverse map.

---

## Review history

- First draft: clean-context Opus review returned NEEDS REWORK. Findings addressed in
  this revision: (MUST-FIX) chain-tip keying gap in `vesselPidToRecordingId` -> key
  state by pid, complete the reverse map for the second cut; incomplete persistence
  spec -> added the save/`AddValue` block, `ResetForTesting`, and test accessors;
  "pure move" shared window -> re-specified as a registry-only extraction with the gate
  retained in each tracer wrapper and cross-leak prevented at the emit site. (SHOULD)
  reconciliation cannot see IMGUI truth (probe runs before OnGUI) -> stated explicitly,
  IMGUI is decision-only; decision-vs-truth cadence staleness -> same-frame intent rule;
  stale `prevWorldPos` across scene transitions -> scene-change clear; `ApplyOrbitToVessel`
  private/`Vessel`-keyed -> hook at the callers; wrong in-game-test reference ->
  corrected to a persistence round-trip unit test. (CONSIDER) probe-only MVP ->
  promoted to the recommended first cut and reflected in the phased plan; O(all vessels)
  iteration -> O(ghosts) fold-in fix; "reuse TraceSeparation" -> softened to "modeled
  on" (per-pid ring is new code).
- Second review (revised doc): verdict SHIP WITH CHANGES, no MUST-FIX. Applied the
  SHOULD-ADDRESS clarity fixes: reverse-map keyed by `vessel.persistentId` (not the
  chain pid); `UpdateGhostOrbit` (chain) at `:2248` has no `traj` in scope so its caller
  hook is second-cut via the completed reverse map; `FirstPosition` documented as
  MVP-probe vs second-cut-decision variants of one phase; tightened the
  `ghostMapVesselPids` registration site to `BuildAndLoadGhostProtoVesselCore` (`:9455`).
  All other revision claims verified correct against the source.

---

## Appendix A: pinned implementation contracts (moved from `.claude/CLAUDE.md`, 2026-09-01)

These are the load-bearing invariants of the shipped tracer and probe. They used to live in
the agent instruction file; they were moved here so that file stays short, and this doc stays
the authority for anyone touching `MapRenderTrace.cs`, `MapRenderProbe.cs`, or the stamp
sites in `GhostOrbitLinePatch`. Source-gated by `LineBlinkWindowExitExemptionTests`.

### `MapRenderTrace.cs`

- Gated map/TS ghost render observability, sibling of the flight-scene `GhostRenderTrace.cs`;
  off by default behind the `mapRenderTracing` setting.
- Tier-A structural events (`EmitStructural`: GhostCreated / GhostDestroyed / FirstPosition ->
  Info). Tier-B change-based truth (`EmitOnChange` -> Verbose; routes straight to `Verbose`
  with caller-owned change detection, NOT through `ParsekLog.VerboseOnChange`, whose identity
  dict is not cleared on scene switch and would drop the first post-re-entry transition).
  Tier-C anomalies (`EmitAnomaly`; pure Unity-ECall-free predicates `IsIconJump` /
  `IsLineBlink`).
- `IsLineBlink` carries FIVE principled exemptions, each a POSITIVE fact about a real
  transition and never a widened window:
  1. `bodyChanged` (SOI / segment seam);
  2. `offWindowCovered` (the dark window was polyline-painted end to end);
  3. `windowTransitionExempt` (the pair left the recording's rendered body-frame window and
     came back onto a clock it COVERS - `ClassifyLineToggle` + `ResolveWindowTransitionExempt`);
  4. `tracedPathHandoffExempt` (the OFF was the Director's DESIGNED StockConic -> TracedPath
     descent handoff - `ResolveTracedPathHandoffExempt`);
  5. `tracedPathReturnExempt` (one frame passed the whole traced leg with the map closed, and the
     line came on in the window behind it - `ResolveTracedPathReturnExempt`).
- The THIRD exemption reads a 3-state `RenderWindowCoverage` stamped by `GhostOrbitLinePatch`
  at EXACTLY four sites whose branch condition IS the measurement (`Outside`:
  `past-body-frame-end` / `before-body-frame-start`, `parking-conic-loiter-hold`; `Inside`:
  `director-stockconic-visible`, `visible-body-frame`). It requires BOTH halves proven - one
  half is never enough in EITHER direction, because `parking-conic-loiter-hold` holds the line
  lit OUTSIDE the window. Do NOT derive coverage generically from whatever bounds a site logs
  (`stale-segment-awaiting-reseed`'s "outside bounds" is the applied segment bounds lagging
  INSIDE the window), and keep `Inside` POSITIVE, never "not Outside" (`terminal-visible` is
  lit past the recorded window and stamps nothing).
- The FOURTH exemption reads a second enum-valued stamp, `LineHandoffKind.TracedPathOwned`,
  written at EXACTLY ONE site (the `director-traced-path-suppress` branch, whose condition IS
  `IsTracedPathOwnedThisFrame`) on the SAME single-writer `RecordLineIntent` channel; that
  site must NEVER also stamp coverage (the two exemptions stay disjoint). It is fail-closed on
  a definitively dark edge, a fresh AGREEING decision, the handoff stamp, a prior proven
  `InsideWindowOn`, AND two anti-masking conjuncts:
  - (a) whenever the ownership/paint publish surface RAN this frame
    (`GhostTrajectoryPolylineRenderer.DidOwnershipPublishRunOnFrame`, which reuses the
    Driver's existing `pendingDrawsFrame` walk-completed stamp - do NOT add a new per-frame
    signal; the stamp is written BEFORE `NoteOwnershipPublish`, and the reuse is justified
    because the probe's real inputs are populated during the walk ahead of it), the polyline
    must ALSO have covered the ghost, so a map-OPEN handoff that never draws keeps raising;
  - (b) the selector-alone lane requires a POSITIVELY measured closed map (`mapWasOpen`
    false), NEVER the mere absence of a publish: `publishSurfaceRan == false` is a NEGATIVE
    fact strictly broader than map-closed (the TS/FLIGHT controller-not-yet-awake defers, an
    exception escaping the walk body, and a null Driver all land there with the map possibly
    OPEN), and resting the lane on it would exempt a genuinely dark handoff.
- Source-gated by enum-value spelling + count (BOTH stamps) and a single-writer pin on
  `RecordLineIntent`, in `LineBlinkWindowExitExemptionTests`.
- `RecordLineIntent` + `ReconcileLineState` / `ReconcilePolylineOverlap` reconcile
  intended-vs-actual line/icon state (`decision-vs-truth` / `polyline-orbit-overlap`).
  `ReconcilePolylineOverlap` takes the ghost's placement record of this frame
  (`GhostIconPlacement`, map icons step 6; null without one): a `Placed` icon (`drawIcons = OBJ`)
  while the polyline owns the phase is the intended state and is not an overlap; the stock line
  active, any icon on a `Conic` / `Fallback` / `Hidden` frame or with no record, and any icon set
  other than `OBJ` on a `Placed` frame still are (the raise names `mode=`).
- Every line carries `pid=` + `recId=`. Formatters are SELF-CONTAINED (duplicated from
  `GhostRenderTrace`; do NOT refactor a shared formatter out or touch `GhostRenderTrace.cs`).

### `MapRenderProbe.cs`

- End-of-frame truth probe for the map/TS render path (`[DefaultExecutionOrder(10000)]` DDOL
  addon, FLIGHT/TRACKSTATION + `ghostMapVesselPids` gated, on only when
  `MapRenderTrace.IsEnabled`). Reads renderer/line/orbit truth per tracked ghost and emits
  Tier-B truth + Tier-C `icon-jump` / `line-blink` anomalies.
- The `icon-jump` delta is measured in the orbit's OWN reference-body frame
  (`GetWorldPos3D - referenceBody.position`), NOT raw world: KSP builds an on-rails position
  as `referenceBody.position + orbitRelative`, so the body-relative delta is the actual
  orbital arc; comparing a raw-world delta against body-centered orbital speed
  false-positives smooth fast coasts at high warp (the body's own world motion dominates).
  SOI-crossing frames suppressed via `bodyChanged`.
- Loops with several launches under way: a recording's own map vessel is always the newest launch's, so
  it goes from launch to launch, and the launch it leaves gets a vessel of its own at the same place.
  Such a step is not judged (pure `MapRenderTrace.IsHandedToANewerLaunch`; Verbose `icon-teleport step
  not judged, the icon went to a newer launch`): the vessel's loop shift grew, and an older launch's
  vessel replays at the shift it had (`GhostMapPresence.AnOlderLaunchReplaysAtShift`). A step back to an
  older launch, or one that leaves its ship without an icon, is judged as before.
  The faithful-parity reference is likewise of the launch the vessel stands for
  (`TryGetOverlapCycleForPid` -> `TryGetOwnLegOfTheLaunch`): each launch flies orbits of its own.
  Both found by lane FFL-153 (`2026-12-29_0823`).
- Rotating world frame (todo TRACER-ROTATING-FRAME-FALSE-TELEPORT). With the active vessel on
  the pad or below the inverse-rotation threshold (`FlightGlobals.RefFrameIsRotating`) the world
  axes turn with the main body about world Y, so an inertially fixed position (an orbit icon, a
  held heliocentric ghost) sweeps round the main body between two samples and a raw difference
  reads that chord as motion (lane V3L `2026-12-21_0952`: 216 false `icon-teleport`). Each
  stored sample carries a `RotatingFrameSample` (`RotatingFrameReader.Read`: the flag, the main
  body's name and position, `Planetarium.InverseRotAngle`), and a pair of rotating samples with
  one main body carries the previous vector forward by the `InverseRotAngle` difference about
  world +Y before differencing (pure `RotatingFrameCompensation`; sign from the decompiled
  `CBUpdate` / `Planetarium.Rotation` and `GetSrfVelocity`, pinned against the V3L line by
  `RotatingFrameCompensationTests`). The conic step here and the flight loop seam
  (`loop-seam-teleport`) are inertial and use the carried difference; the `Placed` step and the
  flight `large-delta` check cannot tell an inertial ghost from one fixed to the main body's
  surface (which the rotating world holds still), so they take the smaller of the raw and the
  carried difference. A pair across a regime or main-body change is neither compensated nor
  raised on (the `Placed` check treats it as a reset; a rate-limited Verbose `... not judged
  across a world-frame regime change` names it); two non-rotating samples take the old
  expression unchanged. A compensated raise ends with ` frameRot=<deg>`. This is the motion
  check only: no stamp site and no shared formatter moved.
- The `icon-jump` expected motion is the conic's maximum speed times the clock span the step's
  two positions cover (pure `MapRenderTrace.ResolveIconStepDeltaUT`), normally the clock advance
  since the previous sample. A time jump sets the clock in `Update`, but every on-rails position
  (each ghost's `CoMD`, every body) was computed by the fixed update before it and stays at the
  pre-jump clock until the next one, so a previous sample taken on or after the jump frame that
  still read the clock the jump left shows its icon at the pre-jump clock; the step from it is
  measured from `TimeJumpManager.LastClockSetPreJumpUT` (every jump path stamps it with
  `LastClockSetUT` and `LastClockSetFrame`; Verbose `icon-teleport step measured across a time
  jump:`). The previous sample must also sit at most `TimeJumpStepSpanFrameWindow` (8) frames
  after the jump frame: Unity runs a fixed update once 0.02 s of game time has gathered, so a
  later sample has seen one (up to 400 fps at 1x) and a clock that still equals the jump's target
  is a coincidence (a load to the same UT). Every scene switch also clears the jump record
  (`TimeJumpManager.ForgetLastClockSet`, from the scenario's `onGameSceneSwitchRequested`
  handler, the event on which the probe drops its per-pid samples), so no jump outlives its
  scene. Without the span a 120 s jump read as a 1.4 Mm teleport in 0.02 s (todo
  V8F-ICON-TELEPORT-AFTER-INERTIAL-JUMP). In a turning frame a step that spans the jump or ends on its
  settle frames is not judged (`MapRenderTrace.IsJumpStepInTurningFrame`): stock places an icon with
  the new clock's turn at once (`Orbit.UpdateFromUT`, `Planetarium.ZupAtT`), and
  `Planetarium.InverseRotAngle` follows on the next fixed update, which can be two frames after the
  jump (todo TRACER-JUMP-TURN-READ-A-FRAME-LATE). The off-orbit checks wait for that fixed update too
  (`IsTimeJumpSettling`). The check stays live across the jump. Note that the
  floating-origin skip mutes this check on every fixed update while the active vessel flies in
  physics above Krakensbane's threshold (stock shifts the origin each step through
  `FloatingOrigin.SetOutOfFrameOffset`); it is live while the active vessel is packed.
- The frame an icon's suppression lifts: the delta (and the off-orbit angle) compare against a
  hidden position the player never saw, so both checks skip it. Where the icon SITS is judged
  instead when the drive did not place it on that very frame (drive record at freshness 0):
  `CheckUndrivenLift` measures it against the Director's fresh seed with the loop shift baked,
  sampled at the live clock, and raises `icon-teleport` with `LIFT-UNDRIVEN misplaced=` past the
  jump threshold (pure `MapRenderTrace.IsUndrivenLiftMisplaced`). The driver's own orbit is no
  reference there: stock propagated it, so the icon sits on it exactly. A ghost with no seed is
  stock-placed and is not judged. The line Postfix drives every reveal it makes
  (`EnsurePlacedForReveal`, architecture doc Appendix A), so a raise is a regression of that gate.
- A `Placed` icon (map icons step 6; architecture doc Appendix A, "One placement record per ghost
  per frame") is judged against its placement record, never an orbit: its orbit is a carrier the
  Placed writer seeds from the pose at the live clock (the line is off), and the drive's Placed
  re-apply returns before it records a propagate UT, so the orbit-reference checks would evaluate
  the carrier at `currentUT - loopShift` for a looped ghost. The pure selector
  `MapRenderTrace.ResolveIconPositionCheck` sends a `Placed` record of this frame (suppression-lift
  frame included) to `PlacedPose` and everything else to the orbit rule as before
  (`OrbitReference` for a shown, unlifted icon with an orbit). `PlacedPose` skips `icon-off-orbit`,
  both orbit parity lenses and the seam-endpoint lens, and raises `icon-off-orbit` with a
  `PLACED-OFF-POSE misplaced=` lead when the icon's world position is off the record body's
  position plus the record pose by more than `PlacedIconPoseToleranceMeters` (10 m floor, 2^-21 of
  the world distance; rebase and time-jump settle frames skipped; pure `IsPlacedIconOffPose`). A
  `Placed` lift is never judged by `CheckUndrivenLift` (no seed places it).
- `icon-teleport` across `Placed` frames (map icons step 6b): the carrier's speed cannot bound a
  `Placed` step, because the Placed writer reseeds the carrier with the pose's own finite-difference
  velocity, so the step itself is in the bound and no jump could ever raise. The probe keeps a pose
  history per pid (`PlacedMotionState`: was the last sample `Placed`, the icon position it showed,
  the record's `SampleUT`, a history speed) and splits each step with the pure
  `MapRenderTrace.ClassifyIconMotionStep`. `Conic` -> `Conic` stays the old check (`IsIconJump`,
  the conic's own maximum speed). Every step that touches a `Placed` frame goes to the pure
  `JudgePlacedIconStep`: `Placed` -> `Placed` compares the previous record pose with this one;
  `Conic` -> `Placed` compares where the conic put the icon last frame with this record pose;
  `Placed` -> `Conic` compares the previous record pose with this frame's conic icon. The speed
  reference is the larger of the escape speed at the previous pose's radius
  (`ComputeEscapeSpeedMeters`, no bound motion is faster), the history speed (the fastest step of
  this `Placed` run, seeded by the conic's maximum speed when the run began on a conic) and, on
  `Placed` -> `Conic`, the new conic's maximum speed; the threshold is the conic check's own
  `max(IconJumpFloorMeters, ExpectedMotionMultiplier * speed * dt)`, so a placement that follows
  the recorded motion never trips it. Skips (named, in this order): `just-reset`, `suppressed`,
  `suppression-lift`, `body-changed`, `non-finite`, `floating-origin`, `time-jump`, and for
  `Placed` -> `Placed` only `clock-wrap` (the record's `SampleUT` ran backward by more than
  `PlacedMotionClockWrapSlackSeconds`, a loop wrap) and `no-history` (no speed known for the
  previous pose; the step seeds the history instead: a hyperbolic pose can outrun the escape
  speed). `NextPlacedMotionHistorySpeed` carries the history: a passed step raises it, a raised
  step keeps it, any other skip forgets it. A raise is `icon-teleport` with a
  `PLACED-TELEPORT step=` lead (`dPos`, `threshold`, `expected`, `speedRef`, `dt`, `branch`, `pose`,
  `recordUT`, `sampleUT`, `prevSampleUT`). The state is per-pid instance state, cleared with the
  probe's other per-pid maps; the check runs only under `MapRenderTrace.IsEnabled`.
- The faithful-parity and seam-endpoint lens summaries count a `Placed` frame as
  `skip.placed-icon=N` (`MapRenderTrace.LensSkipPlacedIcon`): its orbit is a carrier, so no orbit
  lens measures it, and a lane whose ghost is `Placed` for most of a phase reads why its sample
  count is low. The faithful summary counts a ghost nothing draws (record `Hidden`, and the renderer
  reads line off and icons NONE) as `skip.nothing-drawn=N` (`MapRenderTrace.LensSkipNothingDrawn`):
  a looped ship's kept map vessel holds the last launch's orbit until it is shown again. The faithful summary line is built by the pure `FormatFaithfulParitySummary`
  (invariant) and its rate key is class-split like the seam one
  (`ResolveFaithfulParitySummaryRateKey`: `faithful-parity-summary` for a pass that sampled,
  `faithful-parity-summary-skip-only` for one that only skipped), so a skip-only pass cannot
  shadow a `sampled=[1-9]` reading for 5 s. The appended skip token keeps every committed
  `faithful-parity summary` / `seam-endpoint summary` pin's prefix.
- The map seam census has two readings of a sphere-of-influence change on a replayed ghost.
  Neither raises for the other.
  - AHEAD OF TIME, `seam-endpoint` (`SeamEndpointOracle`, `MapRenderProbe.ComputeSeamEndpointGeometry`):
    does the drawn conic reach the next body's sphere at the seam? Arrivals only. Every ghost the
    pass looked at lands in exactly one counter of the summary, so `evaluated` plus the skips is the
    number of map ghosts. Ghosts whose orbit was not asked about read `vessel-unresolved`,
    `no-reference-body`, `no-orbit`, `icon-hidden` or `icon-lift-frame`; a pass of only those has its
    own rate key. The next body is looked for in the vessel's next recording too
    (`GhostMapPresence.TryResolveNextRecordingOfVessel`; `next-recording-no-orbit`,
    `next-recording-same-body`, also for a next recording with no orbit whose first point is there,
    `next-recording-gap` past 600 s). `exit-seam`: the next body has a
    finite sphere the ghost is already inside; the Sun stays `no-usable-ratio`. Only a re-aimed unit's
    seed can be `reaimed-seed`; on any other, a seed equal to another recorded leg is
    `seed-not-at-clock` and a cut or turned one is measured as `adjusted-seed`, under the recorded
    leg's own tolerance (the PhaseLock allowance on the shifted clock). Legs are the ones the map
    draws (`MapRenderProbe.DrawnLegs`: pieces of one coast joined), in this lens and in the
    faithful-parity one. Only a leg that leads into the seam is measured: with another orbit around
    the same body before it (a burn ahead) the ghost reads `orbit-changes-before-seam`; a re-aimed
    arc stands for the whole trip and is always measured. One
    `seam-endpoint-outside-soi` line per ghost, seam and launch: the raise ends with
    `cycle=o<copy>|u<unit cycle>|r<restarts>` and that token is in its once-only signature, so a hold
    does not repeat it and the next loop does. `orbit-behind-seed`: a ghost whose drawn orbit
    is not yet its seed's (the icon drive puts a new seed on the orbit on the next physics tick: a new
    leg, the frame of a clock jump, a new map orbit on its stored piece's epoch), at most 30 drawn frames
    in a row; after that the orbit drawn is measured whatever it is.
  - AT A JOIN, `seam-join pid= recId= cycle= body= verdict=clean|gap gap=<m> tol=1000m recordedUT= liveUT=`:
    a re-aimed ghost went from one built orbit to the next of the SAME body (the mid-course fold), both
    read at the instant they meet, so a clock jump over it measures too. It is not a crossing and moves no
    count above.
  - AT THE CHANGE, `seam-crossing` (`SeamCrossingTracker`, pure; live half
    `MapRenderProbe.SeamCrossing.cs`): both orbits are read at the recorded instant of the change
    (`readAt=seam`) and the distance between them is taken over the smaller finite sphere of the two
    bodies. `seam-crossing pid= recId= cycle= from= to= verdict= [why=] ratio= tol= gap= soi= soiBody=
    recordedUT= liveUT= readAt= reaimed= [fromRecId=]`, then `seam-crossing census crossings=
    measured= jumps= phaseLocked= clean= unmeasured= [unmeasured.<why>=]`, running totals since the
    scene opened. Clean is at most 0.005 of the sphere; `phase-locked` is a larger gap inside the
    loop's own PhaseLock allowance. Read `jumps=0` together with `unmeasured=0` and `crossings=` at
    least 1. `fromRecId` is the recording the ghost was last drawn in on its own leg, when it is
    another one. A launch past several planets (`LaunchLegs`) is read the same way on the legs aimed for
    it, with no PhaseLock allowance: they meet at the recorded instants.
  - THE RULE. A ghost's flight is one ordered list of recorded legs: its recording's, then those of
    the vessel's next recordings (`TryResolveNextRecordingOfVessel`, one no ghost was seen in
    included) as the ghost enters them, each from its own first leg on, so what a predicted tail had
    after that leg's start is not in it. From the first frame the ghost is drawn on an orbit, every body
    change its clock passes in that list is counted exactly once, wherever the recordings and map
    vessels meet: `crossings` = `measured` + `unmeasured` = the changes passed. The drawn orbit's body
    alone never makes a change (a new launch's first frame still shows the last one's orbit).
  - One change in the step is measured when both sides were drawn on their own legs: an orbit belongs
    to a leg by body and epoch, stored pieces of one coast count as one leg, and the leg must cover the
    ghost's clock (600 s past its end at most). Until the new leg's orbit is there the change waits, up
    to 30 drawn frames (the orbit and its seed can be the previous leg's for a frame or two), then it is
    `body-not-changed`, `new-leg-not-drawn` or `orbit-clock-unknown`. The other reasons:
    `several-seams-in-step`; `old-leg-not-drawn`, last drawn on an earlier orbit of that body;
    `recorded-gap`, a hole over 600 s before the change, between recordings too; `not-drawn-after-seam`,
    the ghost left first; `no-geometry`.
  - The clock an orbit is read on is told from its epoch: moved by the shift, it is read at the live
    instant; still the recorded one (a map vessel's first frame, before the icon drive), at the
    recorded instant. An epoch that is neither is never guessed.
  - ONE LIVE INSTANT for the bodies, and the `liveUT=` printed: the change's recorded instant on the clock
    of the frame drawn around the OUTER body (the one whose sphere is not the measure). The two frames'
    clocks differ where the loop waits between them. A looped landing waits on the first instant of its
    planet's leg, and at 10000x the first frame there can be hundreds of seconds into the wait; read then,
    the planet has moved on from the ship's last place around the Sun, and a clean crossing read
    `verdict=jump ratio=0.0616` (V3L2 `2026-12-22_2233`). A ship that waits on the OUTER orbit is left
    behind by its planet for real, and still reads the jump. A re-aimed landing that ARRIVES LATER
    (`parsek-missions-design.md`, "Arrives later") does not wait: it flies on round the Sun on a lead over
    the loop's clock. Its sample is taken on the clock (`SeamCrossingTracker.OnStandingClock`: the head is
    the clock's, `LeadSeconds` the ship's lead), and the last arc before the edge is read as many seconds
    later as the path was solved for (`Sample.ArrivesLater`). `seam-endpoint` adds the same term
    (`GhostPlaybackLogic.ArrivesLaterSecondsAt`), measures a trip shorter than recorded too, and while
    the clock stands looks the drawn leg up at the instant it stands at, as the lead is not in the
    map's shift (`MapRenderProbe.ResolveSeamLookupUT`, V4 `2026-12-25_1349`). A re-aimed arc still on
    its own unshifted epoch, the first frame of a new map orbit, has its end read on the recorded clock
    and the destination on the live one (`ResolveSeamInstants`, LCO-2 `2026-12-25_1351`).
  - A flight goes on when the recorded clock has not run back and either its offset from the live clock
    is the same, whatever the launch token, or the loop's own token is (a hold moves the offset). An
    `r` token counts restarts per map vessel, so it names no launch on another one. Ghosts that left the
    map are settled before the frame's ghosts are read, so a vessel replaced within one frame keeps its
    change. A map vessel's offset is registered each half second, so while its clock waits the recorded
    instant read from it runs on and falls back (25 s at 50x): on one map vessel the loop's own token
    names the flight across a fall of up to 60 s (twice the reseed interval), as long as the live clock
    has not run back. A longer fall is a loop restart, under the same token too: the token changes with
    the live clock, a few frames before the offset does.
  - A RE-AIMED loop's legs do not meet at the recorded instants, so its drawn body, not its clock, says
    which leg it is on. The changes up to the first leg ahead around that body are counted when it is
    drawn, read on that frame (`readAt=frame`) against the ghost's fresh seed; a step over 600 s is
    `reaimed-seam-instant-unknown`. Between a planet and its moon, where the drawn coast ends at the instant the next
    body's leg starts and the clock did not stand between the frames, both are read there (`readAt=seam`):
    a coast aimed at the moon turns a corner of up to some hundred m/s there.
    Any other change that reads as a jump on that frame is read once more at the instant the
    old seed ends and the new one starts, and is clean when the two meet there (`readAt=seam`): a ship aimed
    on its way from a moon changes its speed at the edge, and a frame later that alone is a gap.
    A map vessel that goes over to another launch can show the last
    one's orbit, and its seed, for a frame or two: until the orbit changes, or is the one of the leg the
    new launch is due on, or 30 drawn frames have gone, such a frame places nothing. A change the clock
    passed meanwhile is `old-leg-not-drawn`. When the ghost goes, the ones its clock had passed undrawn are
    `not-drawn-after-seam`, and the same change drawn later on another map vessel is not measured.
  - KNOWN LIMITS. A ghost placed from its recorded points, or on an orbit built from them, has no
    registered loop shift: its last one stands in, for how far it has come only, and that orbit is not
    measured. A hold inside such a stretch makes it look further on, so a ghost that is gone before its
    next recorded orbit can count a change it had not reached (`not-drawn-after-seam`, so toward
    `unmeasured`). A loop ghost BORN on such a stretch has no earlier shift: until its first recorded
    orbit, live time is taken for recorded time, so it does not go on with an earlier flight before
    that. A recording with no recorded orbit has no legs, so nothing in it is counted; an orbit no leg
    has the epoch of (a terminal coast) is on no leg. A flight reads its recordings' legs once, when it
    enters them. A re-aimed launch whose first frame on a kept map vessel
    is not on an orbit, and whose first drawn frame still shows the last launch's, is placed by that
    orbit and can lose its changes. A burn inside a hole of up to 600 s before a change is not known, so its distance
    counts in the gap (toward `jump`), and a predicted tail that changes body before the next
    recording's first orbit counts its own changes (toward `unmeasured`).
  - REPORT-ONLY: the crossing lines are plain Verbose lines under `mapRenderTracing`, not
    `phase=Anomaly`, so the harness `anomalySweep` does not see them; a lane gates on them only
    through its own `logContracts`. `seam-endpoint-outside-soi` stays in
    `hlib.ANOMALY_REASONS_RAISED_UNGATED`. A re-aimed loop leaves its launch planet where the recorded
    flight left, so about one sphere of `jump` there is its normal value.
- The `body-orbit` truth line keys a `Placed` frame on its
  body alone (`MapRenderTrace.BuildBodyOrbitTruthKey`, `placedCarrier=True` on the line): the
  writer reseeds the carrier every frame, so keying it on sma / ecc would log one rebind per frame.
- Also emits the Tier-A `FirstPosition` event per pid and reconciles intended-vs-actual
  line/icon state each `Sample`.

### `LedgerTrace.cs` (sibling tracer, for the shared formatter rule)

- Gated, EVENT-DRIVEN observability for the ledger apply boundary; off by default behind
  `ledgerTracing`. NO per-frame probe, no window registry - the read-back reconcile runs
  synchronously inside each `KspStatePatcher` Patch*.
- Tier-A: one grep-stable `phase=Structural ...` line per recalc (emitted ONCE from
  `LedgerOrchestrator.ApplyRecalculatedStateToKsp` after `PatchAll`, never inside a Patch*).
  Tier-B: per-identity change lines reusing the patch-site changed-sets. Tier-C: read-back
  `ledger-vs-truth` anomaly via pure predicates (NaN/Inf actual not flagged, NaN/Inf target
  flagged - RewindReadbackGuard semantics). Monotonic `recalcSeq` stamped on every line so
  one recalc burst is grep-sliceable.
- `ledgerTracing` also gates the ledger walk's Verbose row lines
  (`LedgerOrchestrator.RunWalkWithRowLinesGated`); a harness lane that reads one turns it on
  (`harness/README.md`, "Ledger walk row lines").
- Formatters SELF-CONTAINED (do not refactor a shared formatter out of the render tracers).

### `GhostPartEventApplyLog.cs` (flight-scene applier family lines, P8 step 1, 2026-09-02)

The third sibling in this family, and the one that is NOT behind a tracer setting: it
rides the ordinary `verboseLogging` gate, because it answers "did the recorded event
reach the ghost?", which is a question every flight log should be able to answer.
Closes todo PART-EVENT-APPLIER-IS-UNLOGGED, where `GhostPlaybackLogic.ApplyPartEvents`
emitted ONE aggregate line per call (`Applied N part events for ghost #N`) and every
per-family handler emitted nothing, so six D7 registry cells were unclaimable by any
log-reading lane.

THE LINE, one per (recording, family, surface) actually touched, flushed after the
consume loop:

```
[Parsek][VERBOSE][GhostPartEvents] apply family=<PartEventType member> surface=<token>
    rec=<int> pid=<uint> applied=<int> skipped=<int> reason=<token>
```

- `family` is the `PartEventType` MEMBER NAME verbatim, so a spec pins a family by
  name and a renamed member breaks the spec loudly rather than silently.
- `surface` is the ghost sub-surface the counters describe, from a closed vocabulary
  (`visibility`, `parachute`, `engine-fx`, `engine-audio`, `rcs-fx`, `deployable`,
  `jettison-panel`, `fairing`, `heat`, `light`, `colorchanger`, `blink-state`,
  `converter-loop`, `eva`, `robotic`, `inventory`). Two surfaces exist where a family
  drives two independent things (a light event writes Unity `Light` components AND
  Pattern-A colour-changer materials; an engine event writes FX and audio) or where a
  family CASCADES (a cargo bay tries the animated deployable, then jettison panels).
  Reporting one boolean for such a pair is exactly what made
  SHOWCASE-COLORCHANGER-APPLY-UNOBSERVABLE unanswerable.
- `reason` is from a closed vocabulary too: `applied` (no skips), `already-in-state`,
  `deferred-to-driver`, `legacy-event-ignored`, `no-family-state`, `no-info-for-part`,
  `no-cabin-light-entry`, `no-resolved-visual`, `pose-not-sampled`,
  `unhandled-event-type`. Only `applied` counts toward `applied=`; the two deliberate
  no-ops are SKIPS with their own reason, so "nothing moved" can never hide inside the
  applied count.
- `pid` is the representative part: the first pid that SKIPPED when there was any skip,
  otherwise the first that applied. A skip is what a reader hunts, so it wins the slot.
- Every token is whitespace-free by construction, so a harness parser splits on
  whitespace - it does not need `ghostlife.py`'s free-text-tail cut.

CONTRACTS THAT MUST NOT DRIFT:

- **The precondition classifiers ARE the handlers' early returns.** Each family has an
  internal `Classify*Apply` pure function that the handler CALLS; there is no second
  copy of a guard. Two reasons: the standing rule against duplicating a predicate, and
  a measured testability constraint. Some Unity writes make their whole enclosing
  method un-JIT-able under xUnit - it throws `SecurityException: ECall methods must be
  packaged into a system module` on ENTRY, before any branch runs - so a guard inside
  such a body is unreachable from a headless test whichever branch it would take.
  MEASURED, not assumed, and the boundary is narrower than "any Unity write": the
  `GameObject.SetActive` / `Light.enabled` shape throws, while plain Transform property
  writes do NOT - `ApplyHeatStateWithOutcome` and `ApplyDeployableStateWithOutcome`
  both run headlessly. The classifier split is applied uniformly anyway, because the
  boundary is a property of the JIT rather than of the family and a handler that gains
  a `SetActive` later would otherwise silently lose its test coverage.
- **The historical signatures are wrappers.** `SetEngineEmission`, `ApplyDeployableState`,
  `ApplyHeatState`, `ApplyConverterLoopState` and the rest keep their void/bool
  signatures and delegate to a `*WithOutcome` core, so no existing caller changed. The
  converter wrapper deliberately maps BOTH `Applied` and `AlreadyInState` back to true,
  which is its historical contract ("a loop was reached").
- **The rate-limit policy is PER FAMILY, not uniform.** `IsPerFrameFamily` names the
  only three rate-limited families - `EngineThrottle`, `RCSThrottle` and
  `RoboticPositionSample`, the ones the recorder samples continuously rather than on a
  state change, whose line count is unbounded in the flight length. Those flush through
  `VerboseRateLimited` at 15 s keyed per (recording, family, surface). EVERY OTHER
  FAMILY flushes as plain `Verbose`, one line per occurrence, because it is bounded and
  event-driven (a stage fires once, a bay opens once, a chute cuts once) and an
  occurrence is already one AGGREGATED line per `ApplyPartEvents` call. A UNIFORM 15 s
  limiter was measurably wrong and is the thing not to reintroduce: a batch that applied
  pid A at t=0 and SKIPPED pid B at t=5 suppressed the second line outright, so the skip
  the instrument exists to surface survived only as a `suppressed=N` counter on some
  later emission. Guarded by `ABoundedFamilysSecondOccurrenceIsNotSuppressed_TheSkipMustSurvive`
  and its per-frame mirror.
- **Cost.** The tally is allocated LAZILY on the first CONSUMED event, so a ghost whose
  event cursor is caught up (the overwhelmingly common frame) pays nothing at all.
- **`UpdateBlinkingLights` must stay on the CLASSIFY-FREE driver path.** It calls
  `SetLightState` once per blinking light per ghost per frame, and that cost multiplies
  across every ghost in the scene. `SetLightState` therefore calls the two writers
  (`WriteUnityLightState` / `WriteColorChangerLightState`) DIRECTLY; only
  `SetLightStateWithOutcomes`, reached from a recorded light event, runs the light
  classifier and the nested colour-changer scan (a per-part list walk with a
  per-material walk inside it). Routing the driver through the outcome variant would
  run both every frame only to discard the answer, and would also tally driver writes
  that no recorded event produced. One write loop per surface serves both paths.
- One behaviour note, deliberate: the pre-existing `Part pid=N: applied color changer
  cabin light state=<bool>` line now fires only when a live material was actually
  written (it previously fired for a cabin-light entry with zero live materials). It
  claimed an apply that had not happened.

Headless guards: `Source/Parsek.Tests/GhostPartEventApplyLogTests.cs`.
