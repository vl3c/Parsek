# Parsek Ghost Trajectory Rendering — Design Document

> **PARTIAL SUPERSESSION (2026-06-25):** [`dev/design-map-ts-render-architecture.md`](dev/design-map-ts-render-architecture.md)
> supersedes ONLY the map-view and Tracking-Station draw / consumption layer (chain assemble -> sample -> decide -> treatment -> draw).
> THIS document remains the sole authority for the flight-scene ghost-geometry pipeline - smoothing, anchor correction,
> the anchor taxonomy + DAG propagation, terrain correction, and outlier rejection - which ships live in `Source/Parsek/Rendering/`
> and is documented nowhere else. For the map/TS draw layer read the architecture doc; for the flight-scene geometry pipeline read this one.

> **v0.9.3 retirement note:** A "co-bubble peer blending" stage (formerly Stage 5 / Section 10 / Section 7.8, plus a `.pann` `CoBubbleOffsetTraces` block, the `useCoBubbleBlend` toggle, the `CoBubbleBlender` / `CoBubbleOverlapDetector` / `CoBubblePrimarySelector` files, and the `AnchorSource.CoBubblePeer` producer arm) existed and was removed in v0.9.3 (PR #912). Close-formation accuracy is now delivered by the controlled-decoupled child parent-anchor contract (`Recording.ParentAnchorRecordingId` + `TrackSection.bodyFixedFrames`). The co-bubble sections have been excised from this document; the implementation prior to the retirement commit's parent is preserved in git history. The `AnchorSource` enum keeps slot 7 reserved (`Reserved7`) so the persisted `.pann` byte layout stays stable, and the pipeline stage list below is the four surviving stages.

*Comprehensive design specification for rendering ghost vessel trajectories during recording playback and re-fly sessions. Covers anchor correction, smoothing, multi-anchor interpolation, DAG propagation across vessel lineages, frame-of-reference handling per segment, terrain correction during playback, and edge-case handling.*

*Parsek is a KSP1 mod for time-rewind mission recording. This document extends the flight recorder, multi-vessel session, and ghost chain systems with the rendering-pipeline algorithm that converts recorded trajectory data into stable, geometrically faithful visual ghosts during playback. It assumes familiarity with the recording DAG, environment and reference-frame taxonomies, ghost chain model, and Rewind to Separation from `parsek-flight-recorder-design.md` and `parsek-rewind-to-separation-design.md`.*

**Status:** as-built design of record for the flight-scene ghost-geometry pipeline. The code of all four stages (Section 5) is shipped. What is drawn today: a ghost is placed on the straight line between two recorded points (a coasting pair follows its orbit's arc), with the ground correction of Section 13. The Stage 1 and 2 curves are fitted and saved in `.pann`, but `NormalPlaybackSplinePositioningEnabled = false` (`ParsekFlightGhostPositioner`) keeps them off the screen; only the anchor step reads them. The Stage 3 and 4 corrections exist only while a Re-Fly is live and are zero in every other playback. The code is in `Source/Parsek/Rendering/*` (`SmoothingSpline`, `SmoothingPipeline`, `AnchorCorrection`, `AnchorPriority`, `AnchorPropagator`, `AnchorCandidateBuilder`, `OutlierClassifier`, `OutlierFlags`, `TerrainCacheBuckets`, `RenderSessionState`, `SectionAnnotationStore`, `PannotationsSidecarBinary`) and in `Source/Parsek/Trajectory/TrajectoryMath.CatmullRomFit.cs`. They are consumed in `ParsekFlightGhostPositioner` (`RenderSessionState` lookups; the spline read sits behind the switch above) and at `RecordingSidecarStore` commit / load (LoadOrCompute / PersistAfterCommit). Persistence additions are the minimum needed for cache invalidation and raw-data capture for the surface-terrain and structural-event-snapshot phases:

- A new **annotation sidecar `<id>.pann`** (Section 17.3.1): separate binary file, optional, regenerable. Holds smoothing splines, outlier flags, and anchor-candidate UT lists. Recordings without it lazy-compute on first use.
- The current **`.prec` file is format 1 (row layout) or format 2 (column layout, every new recording), both at `recordingSchemaGeneration = 4`** (`RecordingSchema`; rules in `docs/dev/design-save-format-policy.md`), after the private-development schema reset (PR #916) and the later generation-4 bump that renamed the parent-anchor ConfigNode key from `debrisParentRecordingId` to `parentAnchorRecordingId` (the `Recording.DebrisParentRecordingId` field became `Recording.ParentAnchorRecordingId`; the loader reads only the new `parentAnchorRecordingId` key, and generation-3-and-older recordings carrying the old `debrisParentRecordingId` key are rejected on load as `generation-older`). Both layouts include the fields introduced by the older rendering phases (`recordedGroundClearance`, `flags`, body-fixed primary playback, parent anchors). The parent-anchor contract now covers both genuine debris (`IsDebris=true`) and controlled-decoupled children (`IsDebris=false`).

The pipeline changes no `.sfs` shape. Every recording made with the 1.0 save format or later loads in every later build. Only alpha recordings from before that format are rejected.

> **MAP / TRACKING-STATION RENDER POINTER (2026-06-06):** the map-view and Tracking-Station ghost render path described here is now driven by the modular Director pipeline (chain assemble -> sample -> decide -> treatment -> draw), which replaced the legacy Harmony-patch + OnGUI + lifecycle-tick smear. That render architecture is complete: it is the single render path (the legacy render fallbacks were deleted and the `mapRenderDirectorDrive` gate dropped). See `docs/dev/design-map-ts-render-architecture.md` for the design and `docs/dev/done/plans/maprender-rewrite-status.md` for the per-PR status. This document remains the trajectory-rendering (ghost geometry / anchor-correction) design; the Director pipeline consumes that output for the map/TS layer.

---

## 1. Introduction

This document specifies the algorithm and edge-case handling for ghost trajectory rendering. The core pipeline (Section 5, Stages 1-4) is render-time-only and does not modify recorded samples. The persistence additions are minimal and additive: a new annotation sidecar (`<id>.pann`, Section 17.3.1) for derived/recomputable data, and two narrow `.prec` schema additions (Section 17.3.2) for two specific phases that require new raw fields (surface ground clearance, structural-event snapshot flags). No new reference frame is introduced; the single current RELATIVE contract remains authoritative and the pipeline dispatches through the existing resolver (Section 7.4). Given the data already captured by the existing recorder, this document defines how ghost trajectories look on screen and the smallest sidecar surface that supports it.

The motivating problem: recorded absolute trajectory samples have multiple noise sources that produce visible artifacts on playback — high-frequency jitter, alignment errors at separation, and along-track drift across long burns. Naively rendering a ghost at the recorded ABSOLUTE position produces visible bouncing, misaligned attachment to live vessels at separation, and gradual drift through long propulsive segments. Naively rendering relative to a live anchor causes the ghost to follow live player input, breaking the canonical-trajectory invariant.

This document defines a rendering pipeline that resolves all three by combining smoothing, anchor correction, and (where applicable) interpolation between anchors. The pipeline is read-only against `.sfs` save files and game state. It is read-only against existing recorded samples (HR-1). The current `.prec` payload already carries the raw fields added by the earlier rendering phases. Derived data (splines, outlier flags, anchor candidates) lives in a separate annotation sidecar (`<id>.pann`); authoritative trajectory data remains in `.prec`.

It covers:

- The three failure modes of naive rendering and the common-mode cancellation principle that addresses them
- The pipeline stages: smoothing, frame transformation, anchor correction, multi-anchor interpolation
- Anchor taxonomy: every situation that produces a high-fidelity reference point
- Per-segment frame choice driven by the existing environment taxonomy
- DAG propagation: how anchor corrections flow across vessel lineages
- Discontinuities: SOI, TIME_JUMP, bubble entry/exit, environment changes
- Sample-time alignment at structural events
- Continuous terrain correction during surface playback
- Outlier rejection
- Edge cases from gameplay scenarios
- Performance profile
- Implementation map: concept-to-code, pipeline insertion points, sidecar layout, concrete file / type / line refs into the current Parsek codebase
- Implementation phasing: ordered phases naming files to create, types to add, hooks to wire, and per-phase done conditions (Phase 5, co-bubble overlap blend, was retired in v0.9.3; the remaining phases keep their original numbers)
- Diagnostic logging: per-stage subsystem tags, log lines, levels, and batch counters that make every pipeline decision observable in `KSP.log`
- Test plan: unit tests, log-assertion tests, in-game tests, synthetic recording fixtures, and a per-phase test-done checklist
- Loader policy: format 1 and 2 at generation 4 load (`docs/dev/design-save-format-policy.md`); `.pann` annotations are recomputed when missing or stale; alpha sidecars from before the 1.0 format are rejected
- Data lifecycle: storage classes for raw samples, annotations, derived caches, and session state
- Post-commit optimization opportunities for pure-ghost playback (no live vessel)
- Hard rules and risk surface across the recorder-to-renderer pipeline

---

## 2. Design Philosophy

These principles inform every decision in the rendering pipeline.

1. **Recordings are immutable.** The pipeline is a render-time transform. The on-disk recording is never modified by smoothing or anchor correction. All corrections are applied to a transient render-time copy.

2. **Common-mode cancels in differences.** Two vessels in the same physics bubble share float-precision regime, krakensbane shifts, body-rotation phase, and sample-tick alignment. The difference of their absolute positions is much higher fidelity than either individual position. This is the core mathematical insight the pipeline exploits.

3. **Anchors are universal.** Any moment with a high-fidelity reference is an anchor opportunity: separation events, dock/merge events, RELATIVE-segment entry, orbital-checkpoint boundaries, SOI transitions, bubble entry. The "live sibling at re-fly start" case is one instance of a general scheme.

4. **No smoothing across discontinuities.** Every frame change, environment transition, SOI crossing, TIME_JUMP, or bubble entry/exit is a hard segment boundary. Smoothing splines and anchor lerps respect these boundaries.

5. **Per-segment frame choice.** Body-fixed coordinates are natural for surface and atmospheric phases; body-centered inertial is natural for exo-atmospheric phases. The existing environment taxonomy already encodes the right answer.

6. **Vision over precision.** The goal is visual fidelity to the canonical trajectory, not bit-exact reproduction. Sub-meter jitter is the enemy; meter-scale rigid corrections that anchor correctly are acceptable.

7. **Determinism.** Same recordings, same re-fly markers, same UT produce the same rendered position. The pipeline does not introduce non-deterministic state.

---

## 3. Failure Modes of Naive Rendering

The pipeline exists to fix three concrete failure modes. Understanding them in isolation is essential before any optimization or change.

### 3.1 High-Frequency Jitter ("Bouncing")

Cause: physics-tick timing imprecision, single-precision float quantization, krakensbane origin shifts during recording.

Symptom: ghost mesh visibly vibrates frame-to-frame even on smooth coast trajectories. Worse at high orbital velocities — a few milliseconds of timing skew is meters of along-track position.

Scope: any ABSOLUTE-frame trajectory. Worst in EXO_PROPULSIVE at orbital velocities. Negligible in SURFACE_STATIONARY.

### 3.2 Initial Alignment Error ("Wrong Start Position")

Cause: U_abs and L_abs at the same UT each have several meters of common-mode noise. The noise cancels in their difference but not individually. So even though `U_abs - L_abs` at a separation event is accurate to centimeters, U_abs by itself is meters off from where it should be.

Symptom: at re-fly start, the ghost spawns visibly displaced from the live vessel by 1-10 meters, breaking the "they were attached one moment ago" illusion.

Scope: any case where a ghost should geometrically attach to a live vessel or another ghost at a known event UT.

### 3.3 Along-Track Frame Drift

Cause: ABSOLUTE recordings stored in body-fixed (rotating) coordinates are sensitive to the planet's rotational phase at the rendered UT. A small UT skew between recording and playback compounds at orbital velocities into meters of displacement.

Symptom: ghost trajectory progressively drifts ahead of or behind its expected path across a long burn or coast. Most visible when there's a downstream anchor — the ghost arrives at the wrong place at the wrong time and snaps into position.

Scope: any ABSOLUTE-frame segment in EXO_*. Driven by total elapsed time and velocity.

### 3.4 The Naive Relative Trap

If the rendering pipeline tries to compensate for the above by anchoring the ghost to a live vessel's *current* position and applying recorded relative deltas, the ghost moves with player input. Rotating the live vessel rotates the ghost. Translating the live vessel translates the ghost. This violates the canonical-trajectory invariant — the recorded ghost is supposed to be orthogonal to player decisions.

The pipeline must therefore use the relative information without coupling the ghost's motion to the live vessel's live state.

---

## 4. The Common-Mode Cancellation Principle

For two vessels A and B physically present in the same physics bubble during recording, their absolute samples can be modeled as:

```
A_abs(t) = A_true(t) + noise_common(t) + noise_A(t)
B_abs(t) = B_true(t) + noise_common(t) + noise_B(t)
```

`noise_common` is the shared float-precision frame, krakensbane shift, body-rotation phase, and sample-tick alignment. `noise_A` and `noise_B` are residual per-vessel sampling effects, typically much smaller.

The relative offset:

```
A_abs(t) - B_abs(t) = (A_true(t) - B_true(t)) + (noise_A(t) - noise_B(t))
```

The dominant `noise_common` cancels. What remains is the high-fidelity local relative offset.

**Validity condition.** Both vessels must be in the same physics bubble at the same UT. As they separate beyond bubble range, they enter different bubble regimes, common-mode breaks down, and the relative offset degrades to the same fidelity as standalone absolute.

This is the basis for all anchor corrections in the pipeline. Wherever the pipeline references "the recorded relative offset at event X," what it's exploiting is common-mode cancellation at that UT.

---

## 5. Pipeline Overview

The pipeline runs at recording-commit time (smoothing, anchor identification) and at render time (frame transformation, correction lookup). It produces a render-time `U_render(t)` for each ghost from its recorded `U_abs(t)` plus context.

Four stages:

1. **Smoothing**: fit a continuous curve through ABSOLUTE samples per segment. Removes Failure Mode 3.1 (jitter).

2. **Frame transformation**: render-time lift to body-centered inertial for orbital segments, stay body-fixed for surface and atmospheric segments. Removes Failure Mode 3.3 (long-track drift).

3. **Anchor identification**: at every high-fidelity reference point along the trajectory, compute the rigid-translation correction `ε` that aligns the smoothed trajectory with the reference. Addresses Failure Mode 3.2 (alignment error).

4. **Correction interpolation**: between two anchors bracketing a segment, lerp `ε` linearly along the segment. Bounds accumulated drift; further addresses 3.3 across long segments.

(A fifth stage, "co-bubble overlap blend," existed in earlier drafts and in the v0.9.x implementation; it was retired in v0.9.3. Close-formation accuracy is now delivered by the parent-anchored debris / controlled-decoupled child contract: see Section 7.4 and `Recording.ParentAnchorRecordingId` + `TrackSection.bodyFixedFrames`.)

The render-time output is `U_render(t) = U_smoothed_in_segment_frame(t) + ε(t)`, with the frame transform applied last.

---

## 6. Stage Details

### 6.1 Stage 1: Smoothing

Per-segment fit through recorded samples. Catmull-Rom or cubic Hermite splines are appropriate. If the recording stores velocity samples alongside position, prefer Hermite — known tangents produce strictly better fits than tangents estimated from positions alone.

Smoothing acts on the raw recorded samples. It does not cross segment boundaries (Section 11).

The smoother is conservative: it removes sub-meter jitter without flattening real dynamics. The acceleration profile of the smoothed curve must remain consistent with the recorded velocities and the physics regime of the segment — atmospheric burns can have high accelerations, orbital coasts cannot.

Smoothing is a one-time cost per recording, computed at commit time and cached alongside the recording in the sidecar file. Render-time cost is zero today: the curve is not drawn (see Status).

### 6.2 Stage 2: Frame Transformation

Per-segment frame choice driven by the existing environment taxonomy:

| Segment Environment | Render Frame | Rationale |
|---|---|---|
| ATMOSPHERIC | Body-fixed | Frame rotates with the body, atmosphere does too. Lat/lon/alt is the natural representation. |
| EXO_PROPULSIVE | Body-centered inertial | Orbital-velocity samples in body-fixed are sensitive to rotation timing. |
| EXO_BALLISTIC | Body-centered inertial (analytical from checkpoints) | Already inertial-frame Kepler propagation. |
| SURFACE_MOBILE | Body-fixed | Surface coordinate frame is natural. |
| SURFACE_STATIONARY | Body-fixed | Surface coordinate frame is natural. |

For inertial-rendered segments, the pipeline lifts smoothed samples by undoing the planet rotation at the recorded UT, performs all interpolation and correction in inertial coordinates, and re-applies rotation at the current render UT. Small UT skew between recording and playback no longer warps along-track position.

For body-fixed-rendered segments, no lift is needed — samples are stored and rendered in the same frame.

The frame transformation is a render-time operation, performed after spline evaluation and after correction application.

### 6.3 Stage 3: Anchor Identification

An anchor is a UT at which a high-fidelity reference position for the ghost is available. The pipeline computes one rigid-translation correction `ε` at each anchor.

Anchor types — see Section 7 for the complete taxonomy.

For each anchor at UT t_a:

```
P_target(t_a) := high-fidelity reference position from anchor source
P_smoothed(t_a) := Stage 1 spline evaluation in segment's render frame
ε(t_a) := P_target(t_a) - P_smoothed(t_a)
```

`ε` is a 3-vector translation. It does not include rotation — the canonical trajectory's orientation is preserved.

If multiple anchor sources exist at the same UT (e.g., a dock event involving a live vessel and a checkpoint boundary), they are reconciled by the priority order in Section 7.11.

### 6.4 Stage 4: Correction Interpolation

A segment may have anchors at one or both endpoints, or none.

| Anchor Configuration | Correction Applied |
|---|---|
| Anchor at start only | `ε(t) = ε_start` (constant) |
| Anchor at end only | `ε(t) = ε_end` (constant) |
| Anchors at both ends | `ε(t) = lerp(ε_start, ε_end, (t - t_start) / (t_end - t_start))` |
| No anchors | `ε(t) = 0` |

Interpolation is linear in UT. More sophisticated schemes (e.g., spherical interpolation along the trajectory) are not needed — the correction magnitudes are small and the difference is invisible.

"No anchors" is the normal case: it is every playback outside a Re-Fly. The ghost is then drawn where it was recorded, with no correction.

### 6.5 Stage 5: Co-Bubble Overlap Blend (retired)

Stage 5 was an optional co-bubble overlap blend that rendered a non-primary vessel as `primary_render(t) + relative_offset_trace(t)` over a window where two vessels were physically close in the recording. It was retired in v0.9.3 (PR #912). Very-close-range visuals (debris, separation effects, controlled-decoupled children) are now handled by the parent-anchored debris contract: see Section 7.4 and `Recording.ParentAnchorRecordingId` + `TrackSection.bodyFixedFrames`, which records a body-fixed primary surface for the close-formation window instead of a separate peer-relative trace. The git history before the retirement commit's parent preserves the original blend math.

---

## 7. Anchor Taxonomy

This section enumerates every situation that produces an anchor. Each entry specifies the trigger, the reference position source, and the segment(s) to which the resulting `ε` applies.

### 7.1 Re-fly Separation Anchor (Live)

**Trigger:** Player rewinds to a multi-controllable vessel separation (staging, decoupling, undocking; an EVA never carries a Rewind Point) and re-flies one sibling. The live sibling spawns at the split UT. The ghost siblings begin playback.

**Reference position:** Live sibling's spawn position plus the recorded relative offset between the two vessels at separation UT. The recorded offset is `ghost_abs(t_sep) - live_abs(t_sep)`, common-mode clean.

**Applies to:** The ghost segment beginning at the separation event.

### 7.2 Dock / Merge Anchor

**Trigger:** A recording contains a dock or merge event at UT t_m, joining two vessels A and B into A+B.

**Reference position:** The recorded relative offset `A_abs(t_m) - B_abs(t_m)` is common-mode clean. If either A or B has a known position at t_m (live, or already-anchored ghost, or analytical orbit), the other's position is determined by the offset.

**Applies to:** The segment of the unanchored side ending at t_m, and the segment of the merged result beginning at t_m.

### 7.3 Undock / EVA / Joint-Break Anchor

**Trigger:** Same shape as 7.1 but for events occurring within a recording rather than at re-fly start. Two vessels that were previously joined as one separate at UT t_s.

**Reference position:** The pre-separation single vessel has a known position at t_s (from its segment ending there). Both post-separation siblings inherit position via their recorded body-frame attachment offsets.

**Applies to:** Both sibling segments beginning at t_s.

### 7.4 RELATIVE-Segment Boundary Anchor

**Trigger:** A recording transitions between an ABSOLUTE-frame segment and a RELATIVE-frame segment (typically: approach to a docking range, departure after undock).

**Reference position:** The RELATIVE-frame segment is anchored to another vessel's recording and is resolved at render time through the existing resolver `TrajectoryMath.ResolveRelativePlaybackPosition` (in `Source/Parsek/Trajectory/TrajectoryMath.RelativeFrame.cs`, fronted by `Source/Parsek/Recording/RelativeAnchorResolver.cs`). There is one current RELATIVE contract (the per-format compatibility ladder was retired in the schema reset, PR #916), and playback dispatches per `TrackSection` along these paths:

- **Anchor-local offset:** the RELATIVE `frames` store an anchor-local Cartesian offset in `TrajectoryPoint.latitude/longitude/altitude` as metres along the anchor's local axes, resolved as `anchorWorldPos + anchorWorldRot * (dx, dy, dz)` via `TrajectoryMath.ApplyRelativeLocalOffset` (in `Source/Parsek/Trajectory/TrajectoryMath.RelativeFrame.cs`). The rotation step is mandatory; omitting it misplaces the segment whenever the anchor rotates. See `.claude/CLAUDE.md` -> "Rotation / world frame".
- **Non-loop Relative:** resolves through recorded anchor trajectories by `TrackSection.anchorRecordingId` (the recorder authors the anchor recording id; playback never reads the live vessel here, per HR).
- **Loop Relative with a live anchor:** only a loop that carries the old `Recording.LoopAnchorVesselId` (no player action sets it; flight recorder design 10.3) resolves a live vessel by PID, under explicit loop-only gates. A looped dock at another mission's station is Section 7.10.1.
- **Parent-anchored debris and controlled-decoupled children:** `TrackSection.bodyFixedFrames` is the primary playback surface; anchor-local Relative `frames` remain the secondary path for loop-anchored chains and diagnostics. Past the last track section the recording's own predicted tail is the authored surface: the ghost follows it to its end and a `Destroyed` one explodes there. Any other uncovered UT (before the first section, between sections, past the tail's end) hides the ghost, except a hole a coast bridge spans (the ghost is drawn on the bridge) and except a seam between two authored surfaces: a UT within 1e-6 s past a section's authored end (the orbit-tail dispatch's own wait), or inside a gap of at most 0.5 s (one debris sample interval, the gap the recorder's tail clamp leaves) between two sections whose surfaces reach it, is drawn from the flat points across it, a Relative endpoint through its body-fixed shadow (`DebrisRelativePlaybackPolicy.IsOnAuthoredSectionSeam`). The same gap between the last section's end and the recording's own end, with no orbit tail past the section, is a seam too (`IsOnRowEndSeam`, todo WATCH-LOST-IN-ROW-END-HOLE: a recording that ends at an EVA ends at the event, its section at the last sample before it). Inside a Relative section, past its last sample or before its first, the ghost is drawn too (`TryGetRelativeSectionEdgeSeam`, todo REWATCH-ENDS-IN-SECTION-TAIL-HOLE): towards the neighbour's nearest sample at most 0.5 s away, or, with no sample to draw towards, on along the section's own last stretch for one of its sample intervals (0.5 to 3 s). A first section that holds only the place kept from a split is drawn towards the next section's first sample, at most 1 s away (todo PROBE-FIRST-HALF-SECOND-MISSING).
- **A ship of its own past its last sample beside another ship, or before its first:** the ghost stays beside the other ship, and the map icon, the Tracking Station and the Space Center place the ship between its two samples around the hole when these are at most 8 s apart, or, with no sample to go towards, on along its last stretch for at most 3 s. The ghost is drawn the same way when the other ship's recording has ended or is gone (`DebrisRelativePlaybackPolicy.TryGetRelativeSectionEdgeSeam` for a recording without `ParentAnchorRecordingId`; todo LOOP-SHIP-FLASHES-AT-A-SECTION-EDGE). A longer hole shows no icon.
- **Before the first section:** a recording that begins with at most 30 missing seconds and then a stored orbit shows its ghost from the recording's start, on that orbit (`OrbitAcrossShortHole` with the lead-in start; flight recorder design, "Where the samples end and an orbit goes on"). On the map the plain icon shows it there; its map vessel and orbit line come when the orbit begins, never earlier on the recording's last orbit (skip reason `before-first-orbit`).
- **Between two recordings:** at a dock, undock, EVA or boarding, and between two pieces of a chain up to 0.5 s apart, the ending ghost is drawn on from its last sample at the speed it had, until the ghosts that take over are drawn (`SeamCarry`, todo SHIPS-BLINK-AT-DOCK-SEAM). A kerbal it shows in an outside seat goes in the frame his own EVA ghost is drawn, before the rest of the ship (todo SEAT-DISMOUNT-KERBAL-TWICE). A ship that breaks up is drawn on the same way when it goes on in a piece that is not debris: the parts it lost explode at its end and only the parts of that piece stay on the old ghost (`GhostPlaybackEngine.LosePartsAtSeam`, todo BREAKUP-EXPLODES-THE-WHOLE-SHIP-EACH-STEP); with no such piece it is gone at its end, and the Space Center holds no ship that broke up. The map, the Tracking Station and the Space Center, which see it from afar, hold it at that sample until the next recording starts (`GhostPlaybackLogic.HoldAtSeam`, `SeamCarryTable.TryHold`). After a longer pause in a chain the ghost coasts on its end orbit until the next piece starts, or stands where it ended when it has none: for a pause of up to 5 s in the air, for any pause on the ground (todo SHIP-GONE-IN-A-CHAIN-PAUSE). The same holds between two flights of a ship, where the later recording owns the end and may lie in another tree (the end spawn is marked as its, or the recording's switch link names it, both `GhostPlaybackLogic.LaterFlightOwnsTheEnd`, or a ghost chain refused the end spawn for it: then it is a recording of the same ship, or the joined ship of the docking the chain claims, `GhostCommNetMath.IsJoinedShipOfAClaim` (only a claim on this ship counts: a merged chain also holds dockings of the ship it flies on as); todo SHIP-GONE-UNTIL-ITS-NEXT-FLIGHT-UNMARKED): on its end orbit it coasts, and landed or splashed it stands, until that recording's ghost is drawn (`ContinuationCoast`, todo LANDED-SHIP-GONE-UNTIL-ITS-NEXT-FLIGHT). It waits there too when the scene began after its end or its model was unloaded by distance: then its model is built when the player comes near, unless a real vessel or the stand-in ghost of a held ship is there (todo WAITING-SHIP-GONE-AFTER-A-SCENE-CHANGE). A pause between two pieces of a chain that the ship stands through is no different: a scene that begins in it shows the ship standing (`ParsekPlaybackPolicy.TryStandThroughChainPause`). In a chain it stands until the next piece's start and at most 1 s more, whenever it began to stand, and the distance hide applies to it frame by frame as to a ghost inside its recording (`GhostPlaybackEngine.DrawStandingGhost`). A warp does not hide it, as it does not hide a parked ship, and the flight map marks it at its end however far it is (`StandsPastItsEnd`); the ghost chain's own map stand-in yields to it. The map vessel of a first flight whose end only a ghost chain holds is not yet dropped at the hand-over (todo MAP-VESSEL-STAYS-WHEN-ONLY-A-GHOST-CHAIN-HOLDS-THE-END). The end orbit is the one the piece was flown on: a stored terminal orbit dated after the piece's end belongs to a prediction a later flight replaced, and the coast, the map icon and the CommNet node read `RecordedEndOrbit` instead (todo CHAIN-PAUSE-COAST-ON-A-DROPPED-PREDICTION). The last stored orbit counts as flown to the end only when the last recorded points agree with it, in speed within 0.005 m/s: a smaller push than a probe's grows to kilometres over a pause of days (todo STAGE-COASTS-ON-ITS-ORBIT-FROM-BEFORE-THE-PROBE-LEFT).
- **A wait where two recordings meet, in a loop or a supply route:** the end of a recording belongs to its window and to that of the next one, and a launch can wait there for hours. One ship is drawn, by the later recording, in flight and at the Space Center as on the map (`GhostPlaybackLogic.IsTakenOverAtItsEnd`, todo LOOPED-SHIP-DRAWN-TWICE-IN-A-WAIT). The earlier ghost stays until all that take over are drawn, so there is no gap while they are built, and a watched one until the camera has moved on, which it does when the wait begins. `LoopUnit.MemberWindow.TakenOverBy` names them: the next piece of the chain, the recordings a dock, undock or EVA opens, or the one a ship is drawn on to. A docking ship and a landing on its own clock keep their own rules for the end.
- **From points to an orbit and back** (todos PROBE-JUMPS-300M-FROM-ITS-STAGE and REPLAY-STEPS-BETWEEN-POINTS-AND-ORBIT): far out round the Sun a stored orbit lies a few hundred metres aside of the points recorded next to it, about the same angle for a whole game session (stock `CelestialBody.GetLongitude`, which the recorder used before 1.0.7, makes an angle 1.17e-8 of itself too large; todo SUN-LEG-DRAWN-757M-ASIDE). Near a planet the two lie up to some 30 m apart, because a point is the place of the ship's root part and a stored orbit is the path of its centre of mass (stock `OrbitDriver` reads `Vessel.CoMD`). A ghost on an orbit is drawn moved by that gap: by the one at the last point before the orbit, by the one at the first point after it, and by a share of both in between (`OrbitPointJoin`, kept along the orbit's radial, forward and normal axes). Limits: past the recording's end 1000 m; between recorded points 50 m (the length of a ship) and 1e-7 of the distance to the body's centre. A drawn ghost is turned another way in mid-coast than the ship was at its ends (it points along its path, the real ship held its attitude in space), so the place of the root part alone would put the hull up to twice that gap beside the orbit. The gap at a point, read in the root part's own axes with the recorded attitude, is where the ship's centre of mass is (`OrbitPointJoin.TryMassCentre`), and the ghost is drawn with that centre on its orbit however it is turned (`GhostMassCentre`, todo HULL-ASIDE-IN-MID-COAST): the player sees the hull where the real ship was, and at both ends of the coast it stands on its points. It turns about the same centre when the attitude goes over from the coast to the points. More than 100,000 km from the body the gap does not tell the ship's shape, and the root part keeps its place there. The target marker is put on the drawn hull (`GhostHullMarker`). A ship turned at the end of a coast has another gap there, and the ghost slides from one to the other over the whole coast. In a Re-Fly a recording whose points the render anchors move onto the stored orbit (section 7.5) keeps the stored orbit near a planet, or the two would miss each other again (`OrbitJoinRequest.PointsMoved`). In flight the pose of an anchor on rails takes the join its own ghost is drawn with (`AnchorOrbitJoins`), and the recorders measure an offset from such an anchor at its root part, as they do from a live ship. The recording, a spawn, the map line, the anchor poses of the map and the Space Center, and a re-aimed launch keep the stored orbit. The far watch's camera on an end orbit takes the same gap.
- **Between two recordings, and after the last one, in a loop or a supply route** (owner ruling 2026-12-26: the ship is always drawn, and a jump in its position is fine): the row the scenes draw is a view of the recording with orbits behind its end (`Ghost/LoopTails.cs`). They are made as the finalizer makes a tail: the end orbit (`RecordedEndOrbit`) followed through patched conics, sphere by sphere (`EscapeTrajectoryTerminal`), written as predicted orbit segments, up to the ship's next recording or the end of the flight. An orbit that meets the ground ends there, and the ship stands. Flight, map, Tracking Station and Space Center draw the segments as any other predicted tail. The slide onto a predicted tail (5 s) is left out when the tail is over 1 km from the last sample (`LoopTails.MaxSlideMeters`): on a launch that is turned it would be a dash of many km away from the map marker. Contract: `docs/dev/source-file-contracts.md`, "PlaybackRows.cs".

The boundary value of the RELATIVE segment, computed via the resolver, is the reference for the adjacent ABSOLUTE segment. New pipeline code never re-implements the resolver formulas inline; it always calls the existing helpers, which remain the single source of truth for the dispatch.

**An anchor on rails at the boundary.** The reference is `anchorPos + anchorRot * offset` at the boundary UT `t_b`, compared with the ABSOLUTE segment's smoothed position placed through the body's rotation at the rebuild. Every anchor surface the resolver reads through a body-fixed sample (an ABSOLUTE anchor section, `bodyFixedFrames`) is placed the same way. An anchor in an ORBITAL_CHECKPOINT section is not: the recorders' and playback's shared pose (`ParsekFlight.TryComputeOrbitalCheckpointAnchorPose`) places the conic through the CURRENT `Planetarium.Zup` and body position, which is right where it is used (the recorders at the current UT, playback at the playback UT) but carries the body's rotation since `t_b` into a seed epsilon (about 1,350 km half a Kerbin day after an LKO boundary; todo REFLY-ANCHOR-EPSILON-1300KM). The render-anchor resolver therefore uses its own orbital pose (`ProductionAnchorWorldFrameResolver.TryComputeBoundaryInstantOrbitalAnchorPose`): the conic's stored-frame state at `t_b` is lowered to the body-fixed frame of `t_b` (section 7.5) and placed through the same surface placement as every other point, and its velocity and radial go through that placement as differences of placed points, so the orbital-frame rotation rides the same rigid map. At `t_b` = now it equals the shared pose. A loop anchor still reads the live vessel (section 7.10).

**Applies to:** The adjacent ABSOLUTE segment, at the boundary.

### 7.5 Orbital-Checkpoint Boundary Anchor

**Trigger:** A recording transitions between an ABSOLUTE-frame propulsive segment and an ORBITAL_CHECKPOINT segment (typically: end of burn into coast, end of coast into burn).

**Reference position:** Kepler propagation from the checkpoint at the boundary UT. Analytically clean.

**One instant, one frame.** The epsilon compares the Kepler point with the ABSOLUTE segment's smoothed position, both at the boundary UT `t_b` and both in the body-fixed frame of `t_b`, before either is placed in the world. The Kepler side is propagated in the STORED element frame (`TwoBodyOrbit.TryCreateFromSegmentStoredFrame`, LAN from `Planetarium.right`, no Zup) and lowered to body-fixed latitude / longitude / altitude by `TrajectoryMath.BoundaryFrame` (body-fixed longitude = inertial longitude - `rotationAngle(t_b)`, `rotationAngle = initialRotation + 360 t / rotationPeriod`, stock `CelestialBody.CBUpdate`); the spline side is lowered from its frame tag at `t_b`. Both points are then placed through the same surface lookup, so the magnitude does not depend on when the anchor map is rebuilt, and the stored vector is a world translation oriented by the body's rotation at the rebuild (its later drift is at most twice its magnitude, metres). Placing either side through live state (`Orbit.getPositionAtUT` with the current Zup, `GetWorldSurfacePosition` with the current rotation) mixes two instants and adds the body's rotation since `t_b`; that was todo REFLY-ANCHOR-EPSILON-1300KM (offsets of 64 km to 22,820 km). Implemented by `AnchorPropagator.TryResolveBoundaryInstantEpsilon`, which the world-frame resolver no longer serves for this source.

**Applies to:** The adjacent ABSOLUTE segment, at the boundary.

### 7.6 SOI Transition Anchor

**Trigger:** A recording crosses a sphere-of-influence boundary.

**Reference position:** The checkpoint at the SOI transition stores Keplerian elements in the new body's frame. Kepler propagation from this checkpoint provides the reference.

**One instant, one frame, across two bodies.** As in section 7.5, both sides are compared at the boundary UT `t_b` in a body-fixed frame of `t_b`; here that is the frame of the body the ABSOLUTE segment's spline is placed with (its first sample's body), in both directions (ABSOLUTE then checkpoint, and checkpoint then ABSOLUTE) and on either side of the crossing (into a moon or out of it). The checkpoint conic is propagated in its body's stored element frame, carried to the spline's body by the two bodies' own conics at `t_b` (each body's stored-frame position summed up its parent chain to the common root, `TrajectoryMath.BoundaryFrame.TryOrbitSegmentInBodyFixedOfAtUT`; stock body orbits use the same element conventions as a recorded segment), and lowered with the spline body's `rotationAngle(t_b)`. Two bodies with no common root are refused. Placing the conic through stock `Orbit.getPositionAtUT` (the other body's CURRENT position and the current Zup) against a spline placed with the current rotation added the other body's motion and the frame body's rotation since `t_b`: thousands of km. Implemented by `AnchorPropagator.TryResolveBoundaryInstantEpsilon`; the world-frame resolver no longer serves this source.

**Applies to:** Segments adjacent to the SOI checkpoint. SOI transitions are also hard discontinuities for smoothing (Section 11).

### 7.7 Bubble Entry / Exit Anchor

**Trigger:** A vessel that was previously outside the recording session's physics bubble enters it (becomes physics-active and starts producing high-fidelity samples) or exits it (becomes propagation-only).

**Reference position:** At entry, the first physics-active sample is high-fidelity for that vessel because subsequent samples will also be common-mode-correlated with the active focus. At exit, the last physics-active sample is the reference.

The epsilon compares that recorded sample with the checkpoint's Kepler point at the sample's own UT, both in the body-fixed frame of that instant, exactly as Section 7.5 describes (`AnchorPropagator.TryResolveBoundaryInstantEpsilon`). A physics neighbour in a RELATIVE section is deferred.

**Applies to:** The propagation-only segment adjacent to the entry or exit.

### 7.8 Ghost-Ghost Co-Bubble Anchor (retired)

This anchor source (`AnchorSource.CoBubblePeer`) was retired in v0.9.3 (PR #912) along with the rest of the co-bubble subsystem. The numbering and the persisted enum slot are preserved: in code, `AnchorSource` slot 7 is now `Reserved7` so the `.pann` `AnchorCandidatesList` byte layout stays stable (see `Rendering/AnchorCorrection.cs`). Close-formation ghost-ghost geometry is now handled by the parent-anchored debris contract (Section 7.4, `Recording.ParentAnchorRecordingId` + `TrackSection.bodyFixedFrames`), not by a separate peer-relative trace.

### 7.9 Surface Anchor (Continuous)

**Trigger:** A SURFACE_MOBILE or SURFACE_STATIONARY segment.

**Reference position:** The recorded ground clearance plus the current terrain height at the recorded lat/lon. Effectively a continuous anchor at every rendered frame.

**Applies to:** The whole segment. See Section 13.

### 7.10 Loop Anchor

**Trigger:** A looped recording that carries the old `Recording.LoopAnchorVesselId`. No player action sets it (flight recorder design 10.3); an ordinary loop is drawn on its recorded path and has no loop anchor.

**Reference position:** The anchor vessel's current position plus the recorded loop-relative offset.

**Applies to:** The looped segment for its full duration. Loops are continuous-anchor like 7.9.

### 7.10.1 Looped Station Dock (Live Station Approach)

**Player rule** (owner decisions of 2026-12-10 and 2026-12-24, todo LOOPED-DOCK-LIVE-STATION; `docs/dev/route-and-loop-rules.md`, "Ghosts for loops, real ships for routes"): when a looped mission docks with a station that is still flying where the recording left it (another mission's, or one of its own flight), the looped ship meets the real station and docks with it, lined up to within about 20 s; it stands on the station's port until its undock ("Docked" below), leaves from there and flies the rest of its flight. The recorded docked pair and the recorded station are not drawn while the real station is there (todo LOOP-HIDES-ITS-SHIP-AT-THE-FIRST-DOCK; a looped mission and a supply route follow the same rule). When the player moved the station, or it is gone, the loop goes on and everything is drawn as recorded: no approach to the real station, and nothing hidden for it. A recording that holds the station relative to the ship is turned round on replay ("Approach recorded the wrong way round" below); one that holds neither relative to the other keeps its recorded approach path and is fixed in timing only. Map view, the Tracking Station and the Space Center are unchanged.

**Trigger:** a station-locked mission loop unit (the schedule launches the mission when the live station will pass the recorded meeting point, `MissionPeriodicity` station lock, step 3) whose docking member (the carrier) has a Dock branch point with the locked station: a foreign one, else the first one with that station in the flight's own tree (`StationMeetingDiagnostic.TryFindDockWithStation`, todo LOOP-DOCK-WITH-OWN-STATION-NOT-LINED-UP), after which the ship is drawn again when it undocks, as on a route. The unit carries a `LoopStationApproachPlan` (`Missions/StationApproachPlanBuilder.cs`); a unit without one is drawn exactly as before.

**Reference position:** the carrier is drawn at a skewed recorded UT `u = loopUT + skew`, where the launch's stored leftover `L` (the station phase the schedule could not absorb, positive when the ghost is late) is brought in by three stretches (`Ghost/LoopStationAnchor.cs`):

- **Lead** (from the ramp start, the meeting instant `E` less the lock's lead stretch, to `B = E - L`): the carrier's own recorded track at `u`, the skew rising by a smoothstep from 0 to `L`. `L` is clamped so the skew's peak rate stays under 5 percent of the recorded rate (`L <= 0.05 lead / 1.55`); the rest stays to the hand-over.
- **Hand-over** (while `u < H`): inside the carrier's approach run (its contiguous foreign-anchored Relative sections on the station that reach the dock; the recorder cuts one approach into pieces at a burn), position lerp and attitude slerp, by a smoothstep weight, from the run's body-fixed sample to the live-anchored pose `stationPos + stationRot * offset(u)` (the recorder's frame, `TrajectoryMath.ResolveRelativePlaybackPosition`), both read across the pieces (`LoopStationAnchor.TryResolveRunBodyFixedSample`, `TryInterpolateRunOffset`). `E` is the run's first start, `H` the first recorded offset under 200 m over the run's frames (`DistanceThresholds.RelativeFrame.DockingApproachMeters`), else the run's end, at least `E + 20 s` and at most the dock.
- **Final** (to the dock): weight 1, the live-anchored pose itself; the skew returns to 0 by a smoothstep from `C = H - L` to the dock when that return stays under 0.9 of the recorded rate (else it is held: the docked pose is held, or, with a negative leftover, the ship is still short of the port at the dock and flies the rest of the final stretch while the docked stay already runs, `GhostPlaybackLogic.DockedHoldUT`). A flight that ends at the dock has no stay, so there a late ship's hand-over ends earlier when the final stretch is short (never under 20 s after `E`), and the skew returns while that stays under 1.5 of the recorded rate, 2.5 times as fast at most: it reaches the port as the flight ends (`LoopStationAnchor.EarlierHandOverEndUT`). The return never begins inside the hand-over, where the ship is still drawn partly on its own orbit and a second is kilometres. On an approach too short for that the ship ends short of the port (todo LOOP-BACK-TO-THE-SAME-STATION).

**One approach per cycle on the launch's own timeline:** a station-locked launch often keeps extra parking revs (the phasing knob's shift d > 0: the clock plays the last recorded parking rev d more times, so the loop reaches the meeting d * T_park after `launch + (recorded UT - span start)`; that wait is what lines the ship up with the station, and the leftover `L` already counts it). The stretches are therefore read on the launch's timeline, not on the recorded loopUT (`GhostPlaybackLogic.LoopApproachTimeline`, built by `ResolveLaunchApproachTimeline` from the launch's cuts and extension, the same mapping the clock uses): every plan instant inside or after the wrapped rev is its last pass, so a lead ramp that starts inside that rev runs once, on the pass that meets the station, and never restarts at a wrap; the drawn UT is mapped back through the clock's wrap (a skewed instant past a wrap draws the wrapped rev, never the recording past the rev's end), and the body-fixed shift follows it by the whole revs crossed (`WrapSeconds`). A launch with no knob timing, or a member drawn at another loop time, reads the recorded axis as before. A unit rebuild that keeps the approach (same carrier, station, mode, dock branch point, section and recorded instants, `LoopStationApproachPlan.IsSameApproach`) keeps the carrier's stretch runtime (its stretch, the dock line, a station lost this cycle, the seam witness); one that changes it, or moves the cycle's launch, starts it afresh.

Smoothstep slopes are zero at both ends, so the drawn position relative to the live station is continuous in position and velocity at every seam. The body-fixed frames are drawn with the phasing knob's frame shift less the skew, so they land at their recorded inertial positions of the drawn UT. The live station's pose (risk R2, decompile of KSP 1.12.5): a packed vessel is moved by `OrbitDriver.updateFromParameters`, which sets only its position, and its rotation is written only at `ProtoVessel.Load` and by the landed paths, so `transform.rotation` is read as is, and a packed station's position is read in doubles from its orbit. Per section, the live station is used only when `LoopStationAnchor.Decide` finds it through `LiveStationIdentity` (the live vessel carrying the recorded launch guid on any pid, else one whose guid continues it through an identity link row, such as the `UndockReturn` row an undock writes when the station comes back under a fresh pid and guid, else the section's pid with a guid unknown on one side; a pid whose guid conclusively differs with no link is another launch); a station missing, not matched or a different launch leaves the body-fixed frames, and a station lost mid-cycle keeps them for the rest of that cycle. A timing-only plan (no foreign-anchored section) draws the recorded Absolute path at the skewed clock; with a positive leftover the ship reaches the dock early and is hidden there while the live station exists (with the station gone it holds at its recorded dock spot to its window end). A hand-over or final frame is drawn against the live station from the approach section's start to the dock, also past the section's end (a section may end up to 1 s before the dock; the last recorded offset holds the ship on the port), unless the station was lost this cycle.

**Approach recorded against another vessel (re-anchored approach)** (todo ROUTE-APPROACH-ANCHORED-TO-START-STATION, 2026-12-20). Player rule: a ship that flew to the station from close to another vessel (a supply route's tug that undocked from Station A and flew to Station B) still docks at the live station's port, not where it would be relative to the vessel it left. When the carrier has no run anchored to the station but its last Relative run reaching the dock is anchored to something else (X: an in-tree recording or a live pid), and the recording has the station's pose on X at the dock (X is the station, or a recording that is the station, its docked stack first, has a frame on X within 1 s of the dock), the plan carries that run moved into the station's frame (`ReanchoredFrames`: offset `Inverse(q) * (p - s)`, rotation `Inverse(q) * r`, exact at the dock, assuming the station held its recorded pose to X before it) and is `LiveApproach`. Its stretches split the run in thirds from its start (or the window start when later): lead the first third, hand-over the middle third (at least 20 s, never past the dock), final the rest. The lead draws the ordinary way against X; the hand-over and final draw the ordinary way and blend that pose onto the live station plus the re-anchored offset by the stretch weight, so the final is the live-station pose; the skew returns to 0 at the dock as above. Where the run has a hole the ordinary draw cannot fill (up to 1 s before the dock, or between two pieces) the blend runs from the ghost's last drawn pose, so the final stays on the port. A station that is lost keeps the ordinary draw. A parent-anchored carrier is not re-anchored. Without the station's pose on X the plan stays `TimingOnly`.

**Approach recorded the wrong way round** (todo LEAVING-SHIP-RECORDED-ON-ITS-OWN-PATH point 6, 2026-12-25). Player rule: older flights dock at the real station too. A flight to a station of its own tree, recorded before `UndockStationHalf`, holds the ship on its own Absolute path and, for the last seconds, the station relative to the ship. When the carrier has no run anchored to the station and none to re-anchor, `Missions/StationApproachInversion.cs` looks for the station's recording among the dock's parents (the station's identity, never the ship's own line), walks its samples back from the dock to the first gap of over 1 s, and turns each round (`StationLeaveInversion.Invert`). The plan is `LiveApproach` with `IsTurnedRound`: the samples are its `ReanchoredFrames`, the ship's own sections its run, and the hand-over goes from the ship's own path to the live station plus the offset. Refused, with the reason logged: no recording of the station ends at the dock, it is not relative to the ship up to the dock, the ship has no path of its own there, fewer than two samples, or the dock is not in space. Such a run is 8 to 28 s long, too short to close a gap of kilometres, so the way there is made to lead to it:

- With a coast before it, the coast is aimed at the live station (`StationApproachCoast`). For a station round a moon the launch is aimed at the moon as well: `AimedApproach.After` returns one aim that flies the moon's first and the station's after it.
- After a wait that ends beside the recorded place (`WayDownCoast`) the launch's own path begins where the ship is. It is aimed last, over the two above. While the ship circles in that wait it is drawn from the place its own path has at the wait (`LoopCircling.DrawnFrom`, `IAimedLaunch.OrbitLeftOn`) and carried from there onto the circling orbit; a dropped stage, and the Space Center, are drawn from the recorded place.
- On the map a burn whose path turns otherwise than the orbit before it, as after a wait, is laid on the orbit after it alone (`LoopTurnBack.LeavesTheOrbitBefore`; the line and the published head read it alike).
- Where no coast is aimed at the station (one of another planet, or a schedule that gives every launch its own laps), the ship is guided along the station's orbit (`StationApproachGuide`, `docs/parsek-missions-design.md`), and the turned samples become `BesideFrames`: `LoopStationAnchor.TryResolveAlongOrbit` moves the guided place, over the whole way in, by what it lacks to the first of them, and from there they place the ship. A schedule with laps of its own has no fixed pass, so the pass nearest the dock is taken. Such a run belongs to no section of the recording (`LoopStationApproachFrame.IsBesideNoSection`): on the way in and while docked the ship is drawn on its own path first and taken to the station from there.
- At every dock of a run (2026-12-30; before, the first alone). Where no coast or guide can be made, the ship slides over in the 5 minutes before the dock, at 30 m/s at most, or in what is left since its last burn or dock (`StationApproachCoast`, `route-and-loop-rules.md`, "The limit"). After an undock whose first coast does not lead to the flown path it slides back to it the same way (`StationLeaveCoast`).

**Leaving a station** (todo LOOP-LEAVING-A-STATION-ENDS-IN-A-STEP, 2026-12-24). A stretch recorded beside a station of the flight's own tree is drawn beside the live station (the live-launch-matched anchor bind), and what follows it on its own recorded path. `Ghost/StationLeaveBlend.cs` runs the hand-over backwards at the end of that stretch: from the last instant within 200 m of the station, at least 20 s before the end, the anchor goes over (the same smoothstep) from the live station to the pose the ship's own body-fixed samples give it. It is not read from the station's recording, which often ends seconds after the undock. No hand-over for a stretch that ends its recording or goes straight over to another anchor. A station that is elsewhere takes no part (`ParsekFlightGhostPositioner.SettleBesideLiveStation`): the whole stretch is then drawn on the ship's own samples, as what comes before and after it is. Elsewhere means more than 50 km from its recorded place on a plain replay, and more than 200 m for a loop or route that does not bring its ship to it. A loop or route that does stays beside the live station however far that is: this launch has a live approach to it (`LoopUnitSet.VisitsLiveStation`), or the replayed span starts with that very stretch, so nothing was drawn elsewhere before. While the station takes no part its recorded ghost stays drawn: the bind that hides it as a double of the real one is taken back (`RelativeAnchorResolver.TakeBackLiveBind`). At the edge of a section the ship's own samples come from either side of it (`StationLeaveBlend.OwnSamplesAt`), because a coasting ship is sampled seconds apart. One rule for loops, routes and a plain replay, made where the anchor is resolved, so every reader of the place sees it. A stretch beside another mission's station that the loop keeps no time with is drawn from the ship's body-fixed samples and turns with its orbit like the coast around it (`GhostPlaybackLogic.FillLoopTurnBackDrawnWith`). A flight recorded before `UndockStationHalf` may hold the stretch the wrong way round, the station relative to the ship. `Ghost/StationLeaveInversion.cs` then makes the ship's Relative sections from the station's offsets (rotation `Inverse(r)`, offset `Inverse(r) * -p`), with the ship's own samples as their body-fixed frames. `ParsekFlightGhostPositioner.TryGetStationLeaveTarget` hands them out only while the station's launch-matched live vessel exists, to the draw (single and overlapping copies), the place read (far watch, zone distance, camera, CommNet) and the attitude trace. Their section index counts on from the recording's own, so the anchor resolver tells them apart; the station's own piece still resolves against the ship's stored sections, so no two anchor to each other, and it never binds the live ship (`IsStationOfTurnedLeave`). A piece of the ship's own path of at most a second between two stretches beside the same station (the recorder writes one of 0.02 to 0.04 s about 3 s after an undock) is drawn beside that station with them (`StationLeaveBlend.DrawnSectionAt`), and its samples on the map stand and turn with theirs.

**On the map** (todo MARKER-BESIDE-A-STATION-THAT-MOVED, 2026-12-24). The line, the icon and the marker of a loop's or route's ship, in the flight map and the Tracking Station, stand where the flight scene draws the ship: docked, leaving, and on the hand-over and final stretch of an approach. `Ghost/BesideStationPaths.cs` puts each body-fixed sample there, less the turn its reader adds, and `GhostPlaybackLogic.DrawnRecording` hands the path out as a read view; both scenes ask `StationLeaveBlend.Settle` whether the ship is beside the station or on its own path. The station is read from its live orbit and attitude (`IStationGeometrySource.ReadStationOrbit`). A path is kept, and with it the line made from it, while the station stays within 100 m of where the path has it. A stretch the ship is not on yet is renewed at most every 10 s of game time, since a loaded station's orbit trembles and a dock many orbits ahead magnifies it. While a route ship waits in extra laps the readers carry a sample round the orbit themselves, so only the two samples round the head are placed, less that carry, in the lists the path has: its key, and with it the line that is not drawn then, stands still. The Space Center draws the recorded place.

**Docked** (todo LEAVING-SHIP-RECORDED-ON-ITS-OWN-PATH point 3, 2026-12-24). Player rule: while the real station exists, the ship is seen sitting on its port from the dock to the undock, on a loop as on a route, and leaves from there. The merged recording of ship and station stays hidden, because it would show the station twice; the carrier's own ghost is drawn on after its window at `stationPos + stationRot * offset(dock)`, its last recorded offset (`GhostPlaybackLogic.TryGetStationDockedHold`, one predicate for the draw, the watch and every read of the place). It is the ship as it docked: recorded time pinned at the dock, engines, RCS and other effects off, no end-of-recording handling, no spawn. `Missions/StationDockedHoldBuilder.cs` sets how long on the plan: over every piece that holds ship and station together (chain cuts, another ship docking to the pair or leaving it, a kerbal going out), told apart by the parts in the snapshots, else by the event and the vessels' identities; to the undock, else to the last docked piece's end, and never past a cut of the run. It reads the shared loop clock, so a stay cut short or one that waits docked needs nothing of its own. The ship's next piece takes over in the frame it is first drawn; the carrier waits for a ghost still being built, at most 2 s of game time. Not held: a launch that does not meet the station, a station that is gone (the merged recording then plays as recorded), copies that overlap, and a timing-only plan, which has no recorded place on the station and does not guess one. Logged once each per cycle: `docked hold start`, `docked hold end`, or `docked hold refused ... reason=`. The map, the Tracking Station and the Space Center do not draw the held ship: the live station has its own icon there.

**A port turned since the recording** (todo TURNED-PORT-VISITS, 2026-12-28). Player rule: the ship docks with, stands on and leaves the port as it stands on the real station now. The recorded offset is from the station's root, so a port moved on that root (stock port rotation, Dock Rotate, a servo) would leave the ship beside it. `Ghost/StationDockPort.cs` names the port, the station's part on the one joint between ship and station in the docked pair's snapshot, and its recorded place on the root: from that snapshot for the approach and the hold, from the station's own snapshot after the undock for the way out (`Missions/StationLeavePort.cs`), since the flight may have turned it while docked. Docked is the ship's first place after the undock, also for a later piece of a ship that was cut beside the station. `ParsekFlightGhostPositioner.StationPort.cs` reads where the port is now (the part transforms while the station is loaded, its saved parts otherwise, through `SpawnIdentityMap` for a respawned station) and moves the station's pose with it before the offset goes on (`StationPortTurn.Apply`): in full up to 10 m farther from the port than docked, not at all from 100 m on, a smoothstep between, the shorter way round (near half a circle it keeps to one side, `StationPortTurn.WayRound`). Under 5 cm and 1 degree the port counts as unturned (a loaded station flexes). No port found, or not on the live station: drawn as before. Only a loop or route at the live station does this; a plain replay stands beside its recorded pair. Logged once per change: `station port turned since the recording`, `station port back where it was recorded`.

**Dock end rule:** the carrier's approach ends at the dock (its window end, or the skewed clock reaching the dock in timing-only mode) and logs one `[StationApproach] dock reached:` line per cycle with the ghost-to-station distance; while the live station exists, the members that are the docked pair are hidden (the stack, and a further dock, board or switch that keeps it one stack, also when only a kerbal left it), and so is every member that carries the station's own identity after an undock; the ship that undocked is drawn (`StationApproachPlanBuilder.CollectAfterDockMembers`, one rule for loops and routes). A watch on the docking ship (flight watch and far watch alike) stays on it while it is held docked and goes on with its next piece at the undock (`LoopStationApproachPlan.DockedHoldNextIndex`; the ship leaves under a new launch guid, so the plan names it). Where the hold ends with nothing drawn after it, or there was none, the watch ends, also when the ship is drawn again after a later undock (`DockedHoldLeadsOn`: the camera does not wait out a docked stay nothing is drawn in): a member the rule hides is not live for the loop unit's watch hand-off or for the end of the watched line, so the camera takes the ordinary end hold with the ship undrawn and the camera where it was last drawn (`unit watch: the watched line ended ... end=station-dock`), then the watch's post-hold step moves to the mission's next copy or ends; with no live station the hand-off follows the merged ship as before.

**Applies to:** the flight scene's loop unit engine only (`Ghost/GhostPlaybackEngine.StationApproach.cs`, positioner `Controllers/ParsekFlightGhostPositioner.StationApproach.cs`, LateUpdate re-apply through `ParsekFlight.GhostPosEntry.relativeStationApproach`). Events and FX of the carrier play at the drawn UT.

### 7.11 Anchor Priority

When multiple anchor types apply at the same UT, priority order:

1. Live reference (7.1)
2. Real persistent-vessel reference (7.4, 7.10)
3. Analytical-orbit reference (7.5, 7.6)
4. DAG-propagated reference from a higher-priority upstream anchor (7.2, 7.3, 9)
5. Bubble entry/exit (7.7)

(7.8 designated co-bubble reference was retired in v0.9.3; `AnchorPriority` keeps slot 7, `Reserved7`, at a fixed rank so the priority vector encoding stays stable.)

The highest-priority available source wins. The pipeline does not blend across sources at the same UT.

---

## 8. Multi-Anchor Interpolation

When a segment has anchors at both endpoints, the correction `ε` is interpolated linearly:

```
ε(t) = ε_start + (ε_end - ε_start) * (t - t_start) / (t_end - t_start)
```

This handles the long-track drift problem. A long EXO_PROPULSIVE segment ending at a dock event would, without end-anchor lerp, accumulate frame drift across the burn and snap into alignment at the dock. With lerp, drift is distributed smoothly across the segment — invisible to the player.

If `ε_start ≈ ε_end`, the interpolation is effectively constant. If they diverge significantly, it indicates either:

- A long segment with significant frame drift — lerp resolves it.
- A genuine recording-vs-playback inconsistency (e.g., physics-tick mismatch over thousands of seconds). Lerp distributes the resulting error across the segment, which is the best the pipeline can do without modifying the canonical trajectory.

The interpolated correction does not introduce visible motion artifacts — it's a slow, smooth, sub-meter-per-second shift that's invisible against the trajectory's actual motion.

---

## 9. DAG Propagation

Vessel lineages branch and merge across the recording DAG. A single live anchor at a re-fly point determines corrections for arbitrarily complex downstream ghost lineages.

### 9.1 Propagation Rule

When a segment ends at a structural event (split or merge) with another segment beginning there, the recorded relative offset between them at that event is common-mode clean. The end-anchor `ε` of the ending segment determines the start-anchor `ε'` of the beginning segment via:

```
ε' = ε + (recorded_offset_at_event - smoothed_offset_at_event)
```

Where `smoothed_offset_at_event` is the difference of the two segments' smoothed positions at the event UT. The second term corrects for any residual smoothing-induced offset at the event.

### 9.2 Example: Three-Stage Rocket Re-Fly

L1 → L2 → U with L1 re-flown live. Original session had U as active focus with L1 and L2 background-recorded.

Anchor chain:

- L1 is live. No correction needed (it's the reference).
- At t_1 (L1/L2+U separation): L1's position is live ground truth. L2+U's start-anchor is computed from `L1_live + recorded_offset(t_1)`. This produces `ε_{L2+U,start}`.
- L2+U is a single vessel until t_2. Its segment may have any other downstream anchor (e.g., engine start). If so, lerp; if not, `ε(t) = ε_{L2+U,start}`.
- At t_2 (L2/U separation): L2+U's end-anchor at t_2 is `ε(t_2)` from above. L2 and U each get their start-anchor at t_2 via the recorded offsets between L2+U (single ending vessel) and L2, U (two beginning vessels).
- L2 segment may end at crash or escape; U segment continues into orbit.

A single live anchor on L1 determines corrections for the entire downstream lineage — L2+U, L2, and U — via DAG edges.

### 9.3 Cross-Recording Propagation

When a recording R_A's chain tip docks into a vessel claimed by recording R_B, R_A's anchored position at the dock event determines a start-anchor for R_B's continuation segment. Same propagation rule.

This makes the multi-recording, multi-tree case work without special handling — every dock/merge event in the ghost chain walker is also an anchor opportunity.

### 9.4 Suppressed Subtree Handling

Ghost playback already filters by session-suppressed subtree (the existing Rewind to Separation mechanism). Suppressed segments are not rendered. They do not propagate anchor corrections: a suppressed segment's anchors are not consulted by downstream non-suppressed segments. If a non-suppressed segment had a suppressed predecessor, its start-anchor type falls back to whatever non-suppressed reference is available (live, or no anchor).

### 9.5 Cycles and Termination

The DAG is acyclic by construction. Anchor propagation walks edges in trajectory time-order from each anchor source outward. Each segment's `ε` is computed at most twice — once at start, once at end. No cycle protection is needed.

Propagation terminates at:

- Segments with no downstream successors (e.g., crashed vessels).
- Segments whose successor is suppressed (Section 9.4).
- Recording ends (terminal state).

---

## 10. Co-Bubble Overlap (retired)

This section described the co-bubble overlap blend (designated-primary selection, stored offset trace, trace validity boundaries, and the live-primary case). The subsystem was retired in v0.9.3 (PR #912): the `CoBubbleBlender` / `CoBubbleOverlapDetector` / `CoBubblePrimarySelector` files, the `.pann` `CoBubbleOffsetTraces` block, and the `useCoBubbleBlend` toggle are gone. The section number is preserved so existing cross-references do not silently retarget.

Close-formation accuracy (debris, separation effects, controlled-decoupled children that stay near a parent) is now delivered by the parent-anchored debris contract instead of a peer-relative trace: a recording with `Recording.ParentAnchorRecordingId != null` records `TrackSection.bodyFixedFrames` (a body-fixed primary surface) while close to its parent, and playback renders from that surface directly. See Section 7.4 and `.claude/CLAUDE.md` -> "Parent-anchored contract". The git history before the retirement commit's parent preserves the original blend math and the designated-primary selection rules.

---

## 11. Discontinuities

Hard discontinuities are points across which smoothing splines and correction interpolation must not cross. Each discontinuity is a segment boundary in the smoother and a fresh anchor opportunity.

| Discontinuity Type | Source | Anchor on Both Sides? |
|---|---|---|
| Structural event (split, merge, dock, undock) | DAG | Yes |
| Environment transition (e.g., ATMOSPHERIC -> EXO_PROPULSIVE) | Environment taxonomy | Where reference exists |
| Reference-frame transition (e.g., ABSOLUTE <-> RELATIVE) | Reference-frame taxonomy | Yes (RELATIVE side is exact) |
| SOI transition | Body change | Yes (SOI checkpoint) |
| Bubble entry / exit | Physics-active state change | Yes (last/first physics sample) |
| TIME_JUMP | Relative-state time jump | Each side has stored state vector |
| Recording start / end | Recording boundary | Start: depends on context. End: always (terminal state). |

Smoothing splines fit each region between discontinuities independently. Correction interpolation respects the same boundaries — no lerp crosses a discontinuity, even if anchors exist on both sides.

A hard discontinuity is generally invisible to the player — switching between body-fixed and inertial rendering produces no visible change because the world is in the same place; a TIME_JUMP is visible as a deliberate cut, not an artifact.

---

## 12. Sample-Time Alignment at Structural Events

For common-mode cancellation to produce a clean offset at a structural event, the two vessels' samples at the event UT must be synchronously taken.

In the recorder:

- Active recording samples at physics-tick rate.
- Background recording samples at proximity-based rate.
- Physics ticks for the active vessel and proximity-tick alignment for background vessels are not guaranteed to coincide with structural-event UTs.

Without alignment, the recorded `A_abs(t_event)` and `B_abs(t_event)` are interpolated from samples on either side, and the interpolation's noise is not common-mode.

**Rule:** at every structural event (split, merge, dock, undock, joint-break), the recorder produces a mandatory snapshot at the exact event UT for every involved vessel. If a tick boundary doesn't align, sub-tick interpolation is performed before recording — once, at recording time, where the interpolation can use the same physics state for both vessels.

This produces a single common-mode-correlated pair of samples at every structural-event UT. The anchor at that event is then computable to physics-precision.

This is a recorder requirement, not a renderer requirement, but it's listed here because the rendering pipeline depends on it. If recordings predate this rule, anchor corrections at events may have a few-tick worth of additional noise — degraded but not broken.

---

## 13. Surface and Terrain

### 13.1 Continuous Terrain Correction

For surface segments (SURFACE_MOBILE and SURFACE_STATIONARY), KSP's procedural terrain can shift sub-meter between sessions. The static spawn-time terrain correction (already specified in the flight recorder doc) is sufficient for endpoints. For continuous playback (a rover driving across terrain), every rendered frame needs terrain-aware altitude.

**Rule:** every sample of a surface segment carries a recorded ground-clearance value alongside altitude. At render time:

```
rendered_altitude = current_terrain_height(lat, lon) + recorded_ground_clearance
```

Lat and lon come from the recorded body-fixed trajectory.

### 13.2 Terrain Height Cost

The height comes from `body.TerrainAltitude` (the planet's height function), not from a raycast, and is cached by place (`TerrainCacheBuckets`, Section 22.2).

### 13.3 Terrain Failure Modes

When the height function gives no value (none on the body, or not ready yet), the recorded altitude is used.

---

## 14. Outlier Rejection

### 14.1 Pre-Smoothing Outlier Filter

Recorded samples may contain physics-glitch outliers (kraken events, transient single-frame teleports). Smoothing splines fitted through outliers produce visually catastrophic curves.

**Rule:** before fitting the smoothing spline, scan samples for physical implausibility using thresholds appropriate to the segment's environment:

- Implied acceleration substantially above the physical regime's plausible maximum (atmospheric chemistry-rocket maxima for ATMOSPHERIC, lower for EXO_*).
- Single-tick position delta exceeding bubble radius.
- Altitude outside the body's plausible range (slightly below sea level to body SOI radius).

Samples violating any threshold are rejected. The smoothing spline is fitted on the cleaned set.

Specific threshold values are tuning parameters and are deferred (Section 22.1).

### 14.2 Outlier Persistence

Rejection is render-time only. The on-disk recording is not modified — the outliers remain in the canonical record (they are part of what really happened in the original session). Replays of the same recording always reject the same outliers, deterministically.

### 14.3 Multi-Outlier Clusters

If a substantial fraction of a segment's samples are rejected, the segment is flagged as low-fidelity in diagnostics. The pipeline still renders it but logs a warning. Sustained outlier clustering indicates a recording quality issue worth investigating.

---

## 15. Edge Cases from Gameplay Scenarios

This section walks through scenarios from gameplay and maps each to the pipeline's handling. Each scenario is intentionally specific and tests a different combination of pipeline features.

### 15.1 Two Ghosts in Formation, No Live Vessel

Two committed recordings with vessels in a tight formation. Player rewinds before both, no re-fly.

Handling: each ghost renders standalone (Stages 1+2+3+4 with whatever anchors apply). The co-bubble peer blend that formerly tightened two same-bubble ghosts to centimeter fidelity was retired in v0.9.3 (Section 10); independent formation ghosts now render at smoothing-residual fidelity. Close-formation cases where one vessel is genuinely parent-anchored to the other (controlled-decoupled child / debris) are covered instead by the parent-anchored debris contract (Section 7.4).

### 15.2 Orbital Rendezvous Replay

R1 launches station S; R2 launches approach vessel A that coasts to S, switches to RELATIVE-frame within docking range, docks. Player rewinds during R2.

Handling:

- A's launch and ascent: ABSOLUTE, smoothed, anchored at separation from launch vehicle (live or ghost).
- A's coast to S: ABSOLUTE, smoothed, end-anchored at the RELATIVE-segment boundary.
- A's RELATIVE-frame approach: rendered exactly as `S_position + recorded_offset` per existing RELATIVE rules.
- A's dock event: anchor that propagates to S+A's continuation if any.

The lerp of the correction across A's coast eliminates the previous "snap into RELATIVE alignment" artifact.

### 15.3 Multi-Stage Rocket Re-Fly

L1 → L2 → U. Re-fly L1 live. See Section 9.2.

### 15.4 Surface Vehicles Near a Base

R1 launches base B. R2 drives a rover near B. Player re-flies a different rover near B; R2 plays as ghost.

Handling: R2's trajectory is SURFACE_MOBILE, body-fixed, with continuous terrain correction (Section 13). R2 renders standalone (the ghost-ghost co-bubble path was retired in v0.9.3, Section 10).

### 15.5 Long Coast With Boundary Anchors

EXO_PROPULSIVE burn → EXO_BALLISTIC coast (ORBITAL_CHECKPOINT) → EXO_PROPULSIVE burn → EXO_BALLISTIC coast.

Handling: each ORBITAL_CHECKPOINT segment is analytically clean — Kepler propagation, no smoothing. Each EXO_PROPULSIVE segment is bracketed by checkpoint anchors at both ends. Stage 4 lerp interpolates the correction across the burn. No accumulated drift visible.

**Placement rule inside an ORBITAL_CHECKPOINT section (flight scene).** Whenever one of the section's `checkpoints` conics covers the playback UT, the ghost is placed from that conic (Kepler propagation at the playback UT, lowered to body-fixed lat/lon/alt with the same instant's body rotation), whatever the section's `frames` hold: frames are never interpolated or held while a conic covers. The frames are a closing boundary sample or densified samples, and a single frame, or a UT outside the frames, used to hold the ghost at `frames[0]` (the coast's END point, up to 49,000 km away; todo COAST-CHECKPOINT-SINGLE-FRAME-HOLD), while densified frames carry the recorder-stop body rotation (todo COAST-CHECKPOINT-FRAME-ROTATION). The frames are used only when no conic covers the UT (a genuine segment gap). The decision is the pure `ParsekFlightGhostPositioner.DecideCheckpointPlacementSurface`, and one helper (`TryResolveCheckpointSectionOrbitPoint`) answers both the draw and the flight world-position read (`TryResolvePlaybackWorldPosition`, which the far-watch camera, the engine's LOD distance and ghost CommNet read), so they never disagree; the placement keeps the section's anchor epsilon (section 7.7) and the aligned attitude, decoded in the conic's own frame and turned with it in a loop. In a loop the conic is turned eastward with the planet by the loop's replay offset on a body that is not orbit-only (`ResolveCheckpointOrbitTurnSeconds`), so a looped coast keeps its place over the ground as the frames gave it. A section with no frames keeps its orbit-only path. The map, the Tracking Station and the Relative anchor pose already place a checkpoint section from its conic and read frames only in a segment gap; KSC playback still reads frames, but culls every ghost beyond 25 km, so an orbital coast never shows there.

### 15.6 SOI Transition Mid-Burn

EXO_PROPULSIVE burn straddling Kerbin/Mun SOI.

Handling: SOI checkpoint is a hard discontinuity. Pre-SOI samples are smoothed and anchored within Kerbin's inertial frame. Post-SOI samples are smoothed and anchored within Mun's inertial frame. The SOI checkpoint provides the anchor for both sides. The recorder makes that discontinuity a section boundary: an SOI change in physics closes the open section at the first sample on the new body, after a closing sample at the same UT expressed on the old body, so each section holds one body and no interpolation pair spans the crossing (RECORDER-PHYSICS-SOI-NO-SECTION-SPLIT). The background recorder's loaded (physics) vessels split the same way, through the same decision and closing-sample rule, so a vessel flying in formation with the active one through the boundary also gets one section per body; on-rails background vessels keep their orbit-segment rollover.

### 15.7 Brief Out-of-Bubble Excursion

Sibling drifts slightly beyond bubble radius and back during the original recording.

Handling: bubble exit is a hard discontinuity. The out-of-bubble period uses orbital propagation (existing checkpoint mechanism). Bubble re-entry is a fresh anchor opportunity (the resumed sample is high-fidelity).

### 15.8 Sample Alignment at Structural Events

See Section 12.

### 15.9 Very Brief Overlap

Sibling disintegrates a fraction of a second after separation due to aero stress.

Handling: Stage 3 anchor correction at separation (Section 7.1) is still valid for the few samples that exist, and the recording falls back gracefully to standalone smoothing for any remaining trajectory data. (The retired co-bubble blend, Section 10, would have terminated its window at vessel destruction; that path no longer exists.)

### 15.10 Kraken Outliers

Physics glitch teleports a vessel to an absurd distance for one frame.

Handling: outlier rejection (Section 14) drops the bad sample before smoothing. The spline fits through neighboring valid samples without distortion.

### 15.11 Time Warp Transitions

Player time-warps through a ghost playback.

Handling: TIME_JUMP events are hard discontinuities. At any warp rate the ghost is placed for the exact time of each frame, from the orbit where there is one, else between two recorded points. Above 50x moving ghosts are hidden; a watched ghost, a parked one and, up to 100x, at most three near ones stay. The per-frame anchor correction lookup is unchanged; the lerp interpolation evaluated at the current warp UT yields the right value.

### 15.12 Save/Load Mid-Playback

Player saves and loads while a ghost is mid-trajectory.

Handling: pipeline state is not persisted. Rebuild from recording data on every load. Anchor corrections are deterministic functions of (recordings, current re-fly markers, current UT) — same inputs, same outputs.

### 15.13 Many Ghosts in Bubble

Many ghosts simultaneously loaded in physics bubble (a base with traffic, a debris field, a constellation pass).

Handling: Stage 1 smoothing is precomputed at commit. Stage 2 frame transformation is a single matrix multiply per ghost. Stage 3 anchors are looked up. Stage 4 lerp is a single multiply. (There is no per-pair work since the Stage 5 co-bubble blend was retired in v0.9.3.)

Per-frame cost per ghost: one interpolation between two recorded points and one anchor lookup. Both are small and bounded.

The distance LOD (flight-recorder design 11.4; it replaced the ghost soft caps in 0.8.1) applies unchanged.

### 15.14 Looped Ghost Near Live Vessel

A looped recording (e.g., rover doing laps around a base) plays back while the player flies a real vessel near the base.

Handling: the loop is drawn on its recorded path, like the first run, with the ground correction of Section 13. It does not follow the live vessel. Only a looped dock at another mission's station does (Section 7.10.1).

### 15.15 Ghost in Atmospheric Re-entry

A ghost re-enters atmosphere during playback while no live vessel is nearby.

Handling: ATMOSPHERIC segment, body-fixed frame, smoothed. Heating/drag effects in the original recording are baked into the recorded trajectory shape — the ghost faithfully replays them. Plume effects, glow, etc. are existing rendering concerns separate from the trajectory pipeline.

### 15.16 Mid-Mission Save File Sharing

A player loads another player's saved game with committed Parsek recordings.

Handling: anchor corrections are recomputed from scratch on load (Section 16.2). The shared save's recordings produce the same rendered ghosts on both players' machines, modulo terrain height (Section 13). Visual consistency between players is therefore best-effort, not guaranteed at sub-meter precision.

### 15.17 Recording Predates Sample-Time Alignment

A player loads a save with recordings made before the recorder started producing structural-event-aligned snapshots (Section 12).

Handling: anchor corrections at structural events use whatever samples exist nearest the event UT. Common-mode cancellation is degraded by the inter-tick interval but still produces meter-scale rather than naive-tens-of-meters errors. No special handling — the pipeline degrades gracefully.

---

## 16. Performance

### 16.1 Cost Profile

| Stage | When | Cost |
|---|---|---|
| Smoothing | Recording commit | Linear in sample count, one-time per segment |
| Anchor identification | Recording commit + re-fly start | One vector subtraction per anchor |
| Frame transformation | Render time | One matrix multiply per ghost per frame |
| Spline evaluation | Not run today (see Status) | - |
| Lerp | Render time | One multiply-add per ghost per frame |
| Terrain height | Render time (surface) | One height lookup per surface ghost per frame, cached by place |

The total per-ghost per-frame budget is small and bounded. The distance LOD (flight recorder design 11.4: no mesh past 50 km) continues to dominate large-scene budgets.

### 16.2 Cached Data

Per recording (sidecar):

- Smoothing spline coefficients per segment.
- Outlier-rejection result per segment (which samples were rejected).

Per re-fly session (transient, in-memory):

- Anchor `ε` values per ghost per anchor.
- Frozen reference snapshots for live anchors.

Rebuilt on session entry. Not persisted.

### 16.3 Cache Invalidation

Cached splines and outlier results invalidate when:

- The recording's underlying samples change (commit time only — recordings are immutable post-commit, so this is once).
- The smoothing or outlier algorithm version bumps (would be a sidecar version-header change).

Anchor `ε` values invalidate when:

- Re-fly session starts, ends, or transitions.
- A live anchor's reference vessel respawns (terrain correction can shift the spawn slightly).
- A new committed recording adds a downstream anchor.

---

## 17. Implementation Map

> **Read this first (2026-12).** Sections 17 to 20 are the build plan of 2026-05, kept as history; phases 1 to 4 and 6 to 9 shipped. The save-format statements in 17.3 are kept current. Files have since moved into module folders (`git ls-files '*/<name>'` finds one), and some planned names, test classes, fixtures and log counters were never made under the names given here. For the code as it is, read `Source/Parsek/Rendering/` and `ParsekFlightGhostPositioner.*.cs`.

This pipeline is a rendering-layer addition. It does not modify any existing data structures or persisted formats beyond additive sidecar fields. The following tables anchor each abstract concept to a concrete type, file, or line range in the current Parsek codebase. New code is added to the named seams; existing types are extended only via additive fields.

### 17.1 Concept-to-Code Map

| Concept (this doc)                       | Concrete artifact                                                       | File / line                            | Notes                                                                                |
|------------------------------------------|-------------------------------------------------------------------------|----------------------------------------|--------------------------------------------------------------------------------------|
| Trajectory sample                        | `struct TrajectoryPoint`                                                | `Source/Parsek/TrajectoryPoint.cs:10`  | Field `latitude/longitude/altitude` is reused as anchor-local metres in RELATIVE sections; renderer must dispatch via `TrackSection.referenceFrame`. |
| Segment                                  | `struct TrackSection`                                                   | `Source/Parsek/TrackSection.cs:50`     | Fields `frames`, `bodyFixedFrames` (body-fixed primary), `checkpoints`, `boundaryDiscontinuityMeters`. |
| Environment taxonomy                     | `enum SegmentEnvironment`                                               | `Source/Parsek/TrackSection.cs:21`     | `Atmospheric`, `ExoPropulsive`, `ExoBallistic`, `SurfaceMobile`, `SurfaceStationary`, `Approach`. |
| Reference-frame taxonomy                 | `enum ReferenceFrame`                                                   | `Source/Parsek/TrackSection.cs:34`     | `Absolute`, `Relative`, `OrbitalCheckpoint`. Drives Stage 2 frame choice.            |
| Section provenance                       | `enum TrackSectionSource`                                               | `Source/Parsek/TrackSection.cs:10`     | `Active`, `Background`, `Checkpoint` — feeds outlier-threshold tuning.               |
| Structural event (split/merge/dock/etc.) | `class BranchPoint`                                                     | `Source/Parsek/BranchPoint.cs:18`      | Anchor opportunities. Types: `Undock`, `EVA`, `Dock`, `Board`, `JointBreak`, `Launch`, `Breakup`, `Terminal`. |
| Mid-segment events (controller, crew, time-jump) | `struct SegmentEvent`                                          | `Source/Parsek/SegmentEvent.cs:18`     | `TimeJump` is a hard discontinuity (Section 11). Other types do not break smoothing. |
| Orbital checkpoint                       | `struct OrbitSegment`                                                   | `Source/Parsek/OrbitSegment.cs:9`      | Already analytical. Carries `orbitalFrameRotation`, `angularVelocity`, `isPredicted`. |
| Recording                                | `class Recording` implementing `IPlaybackTrajectory`                    | `Source/Parsek/Recording.cs`           | Renderer accesses recordings only through `IPlaybackTrajectory`.                     |
| Trajectory boundary                      | `interface IPlaybackTrajectory`                                         | `Source/Parsek/IPlaybackTrajectory.cs:22` | Must extend additively for new annotation accessors.         |
| Positioning boundary                     | `interface IGhostPositioner`                                            | `Source/Parsek/IGhostPositioner.cs:32` | Pipeline lives behind these - engine itself does not change.              |
| Engine                                   | `GhostPlaybackEngine`                                                   | `Source/Parsek/GhostPlaybackEngine.cs` | Owns `ghostStates`, per-frame loop. Zero `Recording` references.                     |
| Flight-scene positioner                  | `ParsekFlightGhostPositioner : IGhostPositioner`                                  | `Source/Parsek/ParsekFlight.cs`        | Resolves world position. RELATIVE-frame entry points listed below.                   |
| Pure trajectory math                     | `static class TrajectoryMath`                                           | `Source/Parsek/TrajectoryMath.cs` (now split across `TrajectoryMath.*.cs` partials) | Existing helpers (line numbers omitted - approximate/volatile): `InterpolatePoints`, `BracketPointAtUT`, `FindWaypointIndex`, `FindTrackSectionForUT`, `IsSurfaceAtUT`, `SanitizeQuaternion`, `PureSlerp`. The RELATIVE-frame helpers `ApplyRelativeLocalOffset` / `ResolveRelativePlaybackPosition` now live in `Source/Parsek/TrajectoryMath.RelativeFrame.cs`, fronted by `Source/Parsek/RelativeAnchorResolver.cs`. New spline / lerp helpers added here. |
| Re-fly session marker (live anchor)      | `class ReFlySessionMarker`                                              | `Source/Parsek/ReFlySessionMarker.cs`  | Six durable fields: `SessionId`, `TreeId`, `ActiveReFlyRecordingId`, `OriginChildRecordingId`, `RewindPointId`, `InvokedUT`, `InvokedRealTime`. |
| RELATIVE-frame world resolver            | `TryResolveRelativeWorldPosition` / `TryResolveRelativeOffsetWorldPosition` | `Source/Parsek/ParsekFlight.cs` (line numbers omitted - approximate/volatile) | Dispatches the accepted v0 Relative contract through body-fixed primary, recorded-anchor, and loop-anchor paths. Stage 4 anchor-lerp must hook here, not before — RELATIVE positions are already exact. |
| Map / tracking-station ghosts            | `class GhostMapPresence`                                                | `Source/Parsek/GhostMapPresence.cs`    | Parallel path. Same trajectory inputs but ProtoVessel-driven; pipeline outputs feed both via `IPlaybackTrajectory`. |
| Camera follow                            | `class WatchModeController`                                             | `Source/Parsek/WatchModeController.cs` | Reads `U_render(t)` to position camera. Out of pipeline scope.                       |
| Recorder                                 | `class FlightRecorder`                                                  | `Source/Parsek/FlightRecorder.cs`      | Section 12 (sample-time alignment) lands here.                                       |
| Ballistic tail extension                 | `BallisticExtrapolator` + `IncompleteBallisticSceneExitFinalizer`       | `Source/Parsek/BallisticExtrapolator.cs`, `IncompleteBallisticSceneExitFinalizer.cs` | Produces `OrbitSegment`s for incomplete tails — feeds Stage 3 SOI / orbital-checkpoint anchors at scene exit. |
| Patched-conic snapshot                   | `PatchedConicSnapshot`                                                  | `Source/Parsek/PatchedConicSnapshot.cs` | Snapshots predicted-orbit chain. Already produces analytical anchor points consumed by Section 7.5/7.6. |
| Sidecar I/O                              | `TrajectorySidecarBinary` (binary `.prec` codec) + `RecordingSidecarStore` (load / commit orchestration) | `Source/Parsek/RecordingStore.cs` (format constants), `Source/Parsek/TrajectorySidecarBinary.cs` (`Write` / `Read` / `TrackSection` write+read), `Source/Parsek/RecordingSidecarStore.cs` (load probe / read, commit batch staging) | Current format is `CurrentRecordingFormatVersion=2` (the column layout for new recordings; format-1 row-layout recordings still load unchanged) with `CurrentRecordingSchemaGeneration=4` and `PSK0` sidecars. The current payload includes the fields once gated behind the now-deleted per-feature format-version ladder: `bodyFixedFrames`, boundary seam, `recordedGroundClearance`, point `flags`, `TrackSection.anchorRecordingId`, `Recording.ParentAnchorRecordingId`, and body-fixed primary debris playback. New annotation fields and the `.pann` sidecar gate on their own cache stamps (Section 17.3.1, 21.1). |
| Path validation                          | `RecordingPaths.ValidateRecordingId`                                    | `Source/Parsek/RecordingPaths.cs`      | All new sidecar files must route through `Build*RelativePath` helpers.               |
| Safe-write file I/O                      | `FileIOUtils`                                                           | `Source/Parsek/FileIOUtils.cs`         | Tmp + atomic rename. New cache file writes use this.                                 |
| Save / load wiring                       | `ParsekScenario` `OnSave`/`OnLoad`                                      | `Source/Parsek/ParsekScenario.cs`      | Pipeline session state is transient — nothing new persists here. Only marker recompute triggers go here. |
| Settings / pipeline config               | `ParsekSettings`                                                        | `Source/Parsek/ParsekSettings.cs`      | Now its own file. Holds pipeline tunables. The `useSmoothingSplines` / `useAnchorCorrection` / `useAnchorTaxonomy` / `useOutlierRejection` rollout flags were removed once the pipeline stabilized; there is no setting. Drawing the curve is off by a constant (see Status). |
| Logging                                  | `ParsekLog.Info` / `Warn` / `Verbose` / `VerboseRateLimited` / `VerboseOnChange` / `TestSinkForTesting` | `Source/Parsek/ParsekLog.cs` | Section 19.                                                                          |
| Test generators                          | `RecordingBuilder`, `VesselSnapshotBuilder`, `ScenarioWriter`           | `Source/Parsek.Tests/Generators/`      | Section 20.                                                                          |

### 17.2 Pipeline Insertion Points

Per-stage hook locations in the existing playback path. Each hook is additive; existing call sites remain unchanged.

| Stage                                    | Where it runs                                                         | Existing seam to hook                                                                  |
|------------------------------------------|-----------------------------------------------------------------------|----------------------------------------------------------------------------------------|
| 1. Smoothing (commit-time, cached)       | `RecordingStore` finalize path during commit                          | New private method, e.g. `FitSmoothingSplinesPerSection(Recording rec)`. Called once per recording at commit. Result stored in a new `TrackSectionAnnotations` sidecar (Section 17.3). |
| 1. Smoothing (lazy, missing annotation)  | `RecordingStore` load path, after `DeserializeTrackSections`          | Same routine triggered when annotation node is absent.                                 |
| 2. Frame transformation                  | Render-time, inside positioner                                        | New `TrajectoryMath.LiftToInertial` / `LowerFromInertial` helpers; called by `ParsekFlight.InterpolateAndPosition` for `EXO_PROPULSIVE` / `EXO_BALLISTIC` sections. |
| 3. Anchor identification (static)        | Commit-time pass over `TrackSections` + `BranchPoints`                | New `AnchorCandidateBuilder` populating `TrackSectionAnnotations.AnchorCandidateUTs`.  |
| 3. Anchor identification (dynamic, live) | Re-fly start (`ReFlySessionMarker` written) and on RP load            | Hook in `ParsekScenario.OnLoad` and `RewindInvoker.ConsumePostLoad`. Build `RenderSessionState.AnchorCorrections` map keyed by `(recordingId, sectionIndex, side)`. |
| 4. Correction interpolation              | Render-time, per ghost                                                | Wraps the spline evaluation inside `ParsekFlight.InterpolateAndPosition`. Reads `RenderSessionState.AnchorCorrections`; lerps by UT.    |
| Outlier rejection (Section 14)           | Smoothing prelude                                                     | Same routine as Stage 1; produces `OutlierFlags` annotation.                           |
| Surface terrain correction (Section 13)  | Render-time, after Stage 1                                            | Existing `ParsekFlight.PositionAtPoint` / `PositionAtSurface` already consult terrain via the standard `body.GetWorldSurfacePosition`/`PQS` path; pipeline adds a `recordedGroundClearance` field to `TrajectoryPoint` (additive, defaults to NaN for legacy points). |

### 17.3 Sidecar Layout

The pipeline persists data in two distinct ways. The split is deliberate: `.prec` is a high-frequency-loaded binary file with its own reset schema (`Source/Parsek/TrajectorySidecarBinary.cs`, magic `PSK0`, format 1 or 2, recording schema generation 4); pipeline annotations are derivable from raw recordings and live in a separate binary sidecar so the canonical `.prec` is touched only when actually new *raw* fields are needed.

#### 17.3.1 New Annotation Sidecar `<id>.pann`

A new binary sidecar parallels `<id>.prec`, written via a new `PannotationsSidecarBinary` static class (mirrors `TrajectorySidecarBinary`'s shape). Its existence is *optional* — a recording without `.pann` is loaded normally and the pipeline computes annotations on first use. The file lives under `saves/<save>/Parsek/Recordings/<id>.pann`; pathing routes through a new `RecordingPaths.BuildAnnotationsRelativePath` helper that reuses the existing `ValidateRecordingId` guard.

Binary schema (initial version `PannotationsBinaryVersion = 1`):

```
[0..3]    Magic "PNA0" (4 bytes ASCII)
[4..7]    PannotationsBinaryVersion (int32)
[8..11]   AlgorithmStampVersion (int32) — bumps when smoothing / outlier classifier algorithms change
[12..15]  SourceSidecarEpoch (int32) — matches the source .prec's SidecarEpoch (cache-key for self)
[16..19]  SourceRecordingFormatVersion (int32) — matches the source .prec's CurrentRecordingFormatVersion at write time
[20..51]  ConfigurationHash (32 bytes) — SHA-256 over the canonical-encoded tunable-parameters block; see "Configuration Cache Key" below
[52..]    RecordingId (length-prefixed UTF-8 string)
[..]      String table (count + strings) — mirrors .prec's table layout
[..]      SmoothingSplineList
            count : int32
            entries[count] :
              sectionIndex : int32
              splineType   : byte           (0=CatmullRom, 1=Hermite — extensible)
              tension      : float32
              knotCount    : int32
              knots        : double[knotCount]
              controlsX    : float32[knotCount]
              controlsY    : float32[knotCount]
              controlsZ    : float32[knotCount]
              frameTag     : byte           (0=body-fixed, 1=inertial — Section 6.2)
[..]      OutlierFlagsList
            count : int32
            entries[count] :
              sectionIndex   : int32
              classifierMask : byte
              packedBitmap   : length-prefixed byte[] (one bit per sample)
              rejectedCount  : int32
[..]      AnchorCandidatesList
            count : int32
            entries[count] :
              sectionIndex : int32
              utCount      : int32
              uts          : double[utCount]
              types        : byte[utCount]   (matches AnchorSource enum, Section 18 Phase 2)
```

(A `CoBubbleOffsetTraces` block followed `AnchorCandidatesList` in the v0.9.x layout. It was removed when the co-bubble subsystem retired in v0.9.3, Section 10. The on-disk `.pann` no longer carries it; `PannotationsSidecarBinary` reads/writes only the three blocks above.)

**Configuration Cache Key.** The `ConfigurationHash` field is SHA-256 over a canonical-encoded record of every tunable that affects derived output. The encoding is endian-fixed and field-order-fixed so the hash is reproducible across machines and runs. Tunables included:

| Tunable                                 | Owner                              | Affects                          |
|-----------------------------------------|------------------------------------|----------------------------------|
| `smoothingSplineType` (enum byte)       | `Rendering/SmoothingSpline.cs`     | `SmoothingSplineList`            |
| `smoothingTension` (float32)            | same                               | `SmoothingSplineList`            |
| `outlierClassifierThresholds` (float32 vector + bounds) | `Rendering/OutlierClassifier.cs` | `OutlierFlagsList`; canonical bytes `[21..24]` atmospheric accel, `[25..28]` exo-propulsive accel, `[53..56]` exo-ballistic accel, `[57..60]` SurfaceMobile accel, `[61..64]` SurfaceStationary accel, `[65..68]` Approach accel, `[69..72]` bubble-radius cap, `[73..76]` altitude floor, `[77..80]` altitude ceiling margin, `[81..84]` cluster-rate threshold. |
| `anchorPriorityVector` (byte[10])       | Section 7.11                       | `AnchorCandidatesList` ordering   |

Any code path that reads a tunable must contribute it to the canonical encoding. Missing one is the bug HR-10 names: a parameter change with no cache invalidation. Tests verify reproducibility (same inputs produce the same hash) and sensitivity (perturbing any tunable changes the hash); see Section 20.1's `PannotationsConfigHashTests`.

Properties:

- The file is regenerable. A reader encountering a non-matching `AlgorithmStampVersion`, `ConfigurationHash`, or `SourceSidecarEpoch` discards the entire `.pann` and triggers lazy recompute (HR-10). The three surviving blocks (splines, outlier flags, anchor candidates) all depend only on the source recording, so any whole-file freshness mismatch invalidates the whole file.
- Both probe and load go through a `PannotationsSidecarProbe` struct in the same shape as `TrajectorySidecarProbe`. Missing file surfaces as `Success = false, FailureReason = "file missing"`: expected, not an error. The orchestrator's whole-file invalidation reason for this case is `file-missing`, one of the canonical drift tokens listed in §19.2 Stage 1 row 2 and the Pipeline-Sidecar table: `file-missing`, `probe-failed`, `version-drift`, `alg-stamp-drift`, `epoch-drift`, `format-drift`, `recording-id-mismatch`, `config-hash-drift`, `payload-corrupt`. (The set has grown over time as new cache-key fields land; `recording-id-mismatch` was added when `.pann` files copied between recordings under the same filename had to be rejected.)
- Atomic writes via `FileIOUtils.SafeWriteBytes`, same pattern as `TrajectorySidecarBinary.Write`.
- Storage class per Section 24: `SmoothingSplineList`, `OutlierFlagsList`, `AnchorCandidatesList` are annotation (deterministic from raw + algorithm-stamp version).

#### 17.3.2 `.prec` Schema Changes (Phases 7 and 9 only)

Two pipeline phases require *raw* per-point fields and therefore need a `.prec` schema bump via `TrajectorySidecarBinary`. They are the only phases that touch the existing binary file.

| Phase | New raw field           | Placement                                | Format-version bump |
|-------|-------------------------|------------------------------------------|---------------------|
| 7     | `recordedGroundClearance : float32` (NaN sentinel for legacy points) | Per-point in `WritePointList` and per-section frames | `TerrainGroundClearanceBinaryVersion = 9` |
| 9     | `flags : byte`           | Per-point bit-packed (default 0; bit 0 = `StructuralEventSnapshot`) | `StructuralEventFlagBinaryVersion = 10` |

A new raw `.prec` field changes the binary layout, so it follows `docs/dev/design-save-format-policy.md` section 2: raise the recording format number by one, register the step in `SaveFormat.cs` and keep the old layout's decode branch, so every older recording still loads. The version names in the table above are labels of the original plan and do not exist in code. The existing `.prec` file shape is otherwise untouched: Stages 1-4 and Phase 8 (outlier rejection) require no `.prec` changes.

The shared format constants at `RecordingStore.cs` are the canonical values; `TrajectorySidecarBinary.cs` reads them. Trajectory data is binary-only after the `refactor-4-pass2` series; the `.prec.txt` mirror produced by `RecordingStore.cs` is a debug-only readable dump and does not need parallel field gating.

#### 17.3.3 What Sidecar Files Exist Per Recording

After all phases ship:

| File                       | Existing / new | Purpose                                                  |
|----------------------------|----------------|----------------------------------------------------------|
| `<id>.prec`                | existing       | Canonical trajectory + sections + events (binary; `TrajectorySidecarBinary.cs`). Format 1 (row layout) or 2 (column layout), generation 4 (`PSK0`); both carry the pipeline raw fields described in 17.3.2 and the debris body-fixed primary contract. |
| `<id>.prec.txt`            | existing       | Optional debug-only readable mirror of `.prec`. Not consumed at load time. |
| `<id>_vessel.craft`        | existing       | Vessel proto for spawn. Untouched.                       |
| `<id>_vessel.craft.txt`    | existing       | Optional debug-only readable mirror.                     |
| `<id>_ghost.craft`         | existing       | Ghost mesh snapshot. Untouched.                          |
| `<id>_ghost.craft.txt`     | existing       | Optional debug-only readable mirror.                     |
| `<id>.pann`                | **new**        | Pipeline annotations (this design). Optional, regenerable. |

(Note: `<id>.pcrf`, mentioned in earlier drafts of `.claude/CLAUDE.md`, was retired in the `refactor-4-pass2` series and now lives in `RecordingStore.LegacyRecordingFileSuffixes` for cleanup. New code does not write it.)

Recordings without `.pann` remain loadable when the source `.prec` loads (format 1 or 2, generation 4). The pipeline lazy-computes whatever annotations are missing (Section 21.3).

All new readers/writers route through `FileIOUtils.SafeWrite*` (atomic tmp + rename, HR-12) and through `RecordingPaths.Build*RelativePath` helpers (path-traversal validation).

### 17.4 What the Pipeline Does Not Touch

Explicit non-list, in case future work blurs the boundary:

- `ParsekScenario` `OnSave`/`OnLoad` save-file shape (`crewReplacements`, `Ledger`, `Tree*` keys, etc.). Pipeline state is transient.
- `RecordingTree` topology, `MergeState`, `SupersedeTargetId`. These are the recording-merge layer, not the rendering layer.
- `Ledger`, `RecalculationEngine`, `LedgerTombstone`. Pipeline is read-only against `Recording.CommittedRecordings`.
- `ReFlySessionMarker` durable fields. Pipeline reads them; never writes.
- `MergeJournal` and crash-recovery checkpoints. Pipeline never participates in journaled commits.
- KSP `Vessel` / `Part` / `Krakensbane` state. Pipeline reads positions only at frozen anchor UTs (HR-15).
- The grep gates (`scripts/grep-audit-ers-els.ps1`, `LogContractTests`). Pipeline's reads of `RecordingStore.CommittedRecordings` for trajectory data are not ERS/ELS-relevant; if any new code inadvertently classifies as ERS/ELS-touching, add `[ERS-exempt]` per the existing rule.

It produces:

- A `U_render(t)` per ghost per frame, consumed by the existing ghost mesh placement subsystem via `IGhostPositioner`.

It does not produce or consume:

- Persisted save-file data (no `.sfs` shape changes).
- Game state (no resource, science, contract, kerbal effects).
- Recording on-disk data outside the additive sidecar nodes listed in 17.3.

The recorder change required for Section 12 (sample-time alignment at structural events) is the only modification outside the rendering pipeline. Playback reads format 1 and format 2 recordings at generation 4; alpha recordings from before the 1.0 format are rejected. The annotation sidecar additions above remain additive: missing or stale `.pann` data is lazy-computed from an accepted source recording.

---

## 18. Implementation Phasing

History: all phases but the retired Phase 5 have shipped. The plan as written: each phase is independently shippable, produces a user-visible improvement, and ends in a green `dotnet test` plus an in-game smoke test before the next phase starts. Files / types / hooks listed against each phase reference the implementation map (Section 17). All phases obey the worktree workflow (`.claude/CLAUDE.md` -> "Worktree Workflow") - one feature branch per phase off `origin/main`, merge back via `git merge --no-ff`, leave the branch around unless asked to prune.

The first four phases together address the three naive-rendering failure modes (Section 3) for the most common gameplay shapes; phases 5-9 are refinements and edge-case coverage.

### Phase 1: Smoothing Splines (Stage 1 only)

**Goal:** eliminate the jitter failure mode (3.1) on `ABSOLUTE`-frame `EXO_*` segments. No anchor work, no frame change.

**New files:**

- `Source/Parsek/Rendering/SmoothingSpline.cs` — `internal struct SmoothingSpline` holding `KnotsUT`, per-axis control values, type tag (Catmull-Rom v1). Methods: `internal static SmoothingSpline Fit(IList<TrajectoryPoint> samples, SegmentEnvironment env)`, `internal Vector3d EvaluatePosition(double ut)` (returns body-fixed lat/lon/alt-equivalent vector or world delta — exact contract finalized in code review).
- `Source/Parsek/Rendering/SectionAnnotationStore.cs` — `internal static` accessors over a per-recording dictionary keyed by section index. Holds `SmoothingSpline?`, `OutlierFlags?`, `AnchorCandidate[]?`, all nullable.
- `Source/Parsek/PannotationsSidecarBinary.cs` - new binary annotation sidecar (Section 17.3.1). Mirrors the shape of `Source/Parsek/TrajectorySidecarBinary.cs`: magic `PNA0`, version int (`PannotationsBinaryVersion = 1` initial), `AlgorithmStampVersion` int, sidecar epoch matching the source `.prec`'s epoch, recording ID, string table. Phase 1 implements the `SmoothingSplineList` block; later phases append more blocks. Read / write through `FileIOUtils.SafeWriteBytes` (atomic tmp + rename).
- `Source/Parsek/RecordingPaths.cs` extension (additive helper, not a new file but listed here for visibility) — add `BuildAnnotationsRelativePath(string recordingId)` returning `"Parsek/Recordings/<id>.pann"`. Reuses the existing `ValidateRecordingId` guard.
- `Source/Parsek.Tests/Rendering/SmoothingSplineTests.cs` — round-trip / monotone-along-track / endpoint-value-preserved.
- `Source/Parsek.Tests/Rendering/PannotationsSidecarRoundTripTests.cs` — write / read / version-mismatch-discard / atomic-tmp-rename behaviour.

**Modified files:**

- `Source/Parsek/RecordingSidecarStore.cs` — wire the new annotation sidecar into the recording load / commit paths (this is the orchestrator added in `refactor-4-pass2`). On load: insert the `.pann` probe + lazy-compute call after the `.prec` deserialization succeeds (around `:235`, immediately after `RecordingStore.DeserializeTrajectorySidecar`). On commit: stage a parallel `.pann` write at the existing `SidecarFileCommitBatch.StageWrite` site (`:729`) so it lands alongside the `.prec` write under the same `rec.SidecarEpoch`. *No `.prec` schema bump in Phase 1* — the canonical recording file is untouched.
- `Source/Parsek/TrajectoryMath.cs` — add `internal static class CatmullRomFit` with `Fit(IList<TrajectoryPoint> samples, double tension) : SmoothingSpline`, `Evaluate(SmoothingSpline spline, double ut) : Vector3d`. Reuse `SanitizeQuaternion` (`:704`) shape for the coefficient defensiveness pattern.
- `Source/Parsek/ParsekFlight.cs` - at the existing `InterpolateAndPosition` body-fixed branch, swap the linear `BracketPointAtUT` call for `SmoothingSpline.Evaluate` when an annotation is present; fall through to the existing path on miss. As built, the swap is there but switched off by `NormalPlaybackSplinePositioningEnabled = false`; the ghost keeps the straight line between recorded points.

**Done condition:** new xUnit tests pass; `dotnet test --filter InjectAllRecordings` produces ghost playback with no visible per-frame bouncing on a recorded coast trajectory; KSP.log carries one `[Pipeline-Smoothing]` summary per loaded recording (Section 19).

### Phase 2: Live Separation Anchor (Stage 3 minimal — re-fly only)

**Goal:** address failure mode 3.2 for the staging re-fly case. Single live-anchor, constant ε across the affected segment. No DAG propagation yet.

**New files:**

- `Source/Parsek/Rendering/AnchorCorrection.cs`: `internal struct AnchorCorrection { string RecordingId; int SectionIndex; double UT; Vector3d Epsilon; AnchorSource Source; }` with `enum AnchorSource : byte { LiveSeparation, DockOrMerge, RelativeBoundary, OrbitalCheckpoint, SoiTransition, BubbleEntry, BubbleExit, Reserved7, SurfaceContinuous, Loop }`. (Slot 7 was `CoBubblePeer` before the co-bubble subsystem retired in v0.9.3; it is now `Reserved7` to keep the persisted byte layout stable.)
- `Source/Parsek/Rendering/RenderSessionState.cs` — `internal static class` holding the in-memory anchor map. Methods: `RebuildFromMarker(ReFlySessionMarker marker)`, `Lookup(string recordingId, int sectionIndex, double ut) : AnchorCorrection?`, `Clear()`. Lifetime tied to scene transitions and marker writes — populated by `RewindInvoker.ConsumePostLoad` and `ParsekScenario.OnLoad`, cleared on scene exit and re-fly clear.
- `Source/Parsek.Tests/Rendering/RenderSessionStateTests.cs` — anchor lookup before/after marker write, cleared on marker clear, deterministic across rebuild.

**Modified files:**

- `Source/Parsek/ParsekScenario.cs` — call `RenderSessionState.RebuildFromMarker(ActiveReFlySessionMarker)` after the existing marker-load path in `OnLoad`, and `Clear()` in `OnDestroy` / scene-transition exit.
- `Source/Parsek/RewindInvoker.cs` — `ConsumePostLoad` already runs `AtomicMarkerWrite`; immediately after, call `RenderSessionState.RebuildFromMarker`.
- `Source/Parsek/ParsekFlight.cs` — inside `InterpolateAndPosition`, after the spline evaluation from Phase 1, look up the anchor correction for the current section and add it. In the as-built pipeline this read is unconditional: the `useAnchorCorrection` rollout flag was removed from `ParsekSettings.cs`, so there is no off-path.

**Done condition:** in a re-fly scenario from a multi-controllable split, the ghost sibling spawns within centimetres of the recorded geometric attachment point at separation UT (replaces today's ~1-10 m offset). `[Pipeline-Anchor]` log emits one line per anchor evaluated.

### Phase 3: Multi-Anchor Lerp (Stage 4)

**Goal:** address failure mode 3.3 across long segments by lerping ε between two anchors.

**Modified files:**

- `Source/Parsek/Rendering/AnchorCorrection.cs` — add `internal struct AnchorCorrectionInterval { AnchorCorrection Start; AnchorCorrection? End; }` and the linear-lerp evaluator.
- `Source/Parsek/Rendering/RenderSessionState.cs` — extend the anchor map to a per-section interval. The existing `Lookup` returns the interval; the renderer evaluates lerp at the current UT.
- `Source/Parsek/ParsekFlight.cs` — at the call site from Phase 2, replace the constant ε with `interval.EvaluateAt(ut)`.
- `Source/Parsek.Tests/Rendering/AnchorLerpTests.cs` — single-anchor still constant; two-anchor segment lerps linearly; lerp respects hard discontinuities (Section 11).

**Done condition:** an end-anchored long burn with a downstream dock no longer shows the "snap into alignment" artefact at the dock event.

### Phase 4: Inertial Frame Transformation (Stage 2)

**Goal:** reduce along-track drift on `EXO_PROPULSIVE` and `EXO_BALLISTIC` segments.

**New files:**

- `Source/Parsek.Tests/Rendering/InertialLiftTests.cs` — body-rotation roundtrip (`Lift(ut)` then `Lower(ut)` is identity); Lift/Lower distributivity over add; numerical tolerance against KSP's body rotation matrix at multiple UTs.

**Modified files:**

- `Source/Parsek/TrajectoryMath.cs` — add `internal static Vector3d LiftToInertial(Vector3d bodyFixedWorldPos, CelestialBody body, double ut)` and the inverse `LowerFromInertial`. Implementation uses `body.bodyTransform.rotation` evaluated at `ut`, in the same shape as the rotation contract documented in `.claude/CLAUDE.md` ("Rotation / world frame"). Pure function; no side effects.
- `Source/Parsek/Rendering/SmoothingSpline.cs` — when fitting an `EXO_*` section, pre-lift samples to inertial coordinates, fit there, and tag the spline `frame = inertial`. Evaluation re-lowers at the current playback UT.
- `Source/Parsek/ParsekFlight.cs` — `InterpolateAndPosition` consults the spline tag and applies `LowerFromInertial` after `EvaluatePosition` if needed.

**Done condition:** an orbital coast played back across many minutes shows no progressive along-track drift relative to the recorded `OrbitSegment` propagation. Inertial-mode fits do not regress body-fixed playback for `Atmospheric` / `Surface*` sections (Phase 1 path unchanged for those).

### Phase 5: Co-Bubble Overlap Blend (Stage 5) (retired)

This phase delivered sub-metre fidelity at very close range via a co-bubble peer blend (`CoBubbleBlender`, `CoBubbleOverlapDetector`, the `.pann` `CoBubbleOffsetTraces` block, and the `useCoBubbleBlend` toggle). It shipped in v0.9.x and was retired in v0.9.3 (PR #912). The phase number is kept so Phases 6 through 9 retain their original numbers. Close-formation accuracy is now delivered by the parent-anchored debris contract (Section 7.4, `Recording.ParentAnchorRecordingId` + `TrackSection.bodyFixedFrames`), which the recorder authors directly; no separate render-time peer blend is required.

### Phase 6: Anchor Taxonomy Completion (Stage 3 full)

**Goal:** every anchor type in Section 7 produces an `AnchorCorrection`. DAG propagation per Section 9 walks `BranchPoint` edges (`Source/Parsek/BranchPoint.cs:18`) without per-event special-casing.

**New files:**

- `Source/Parsek/Rendering/AnchorCandidateBuilder.cs`: commit-time scan of `TrackSection`s, `BranchPoint`s, `OrbitSegment`s, and the body-fixed primary data. Emits `AnchorCandidate[]` per section.
- `Source/Parsek/Rendering/AnchorPropagator.cs` — DAG walk over `RecordingTree` edges starting from each live anchor. Produces ε for downstream segments per Section 9.1.
- `Source/Parsek.Tests/Rendering/AnchorPropagationTests.cs` — three-stage rocket re-fly (Section 9.2); cross-recording dock at chain tip (Section 9.3); suppressed predecessor (Section 9.4).

**Modified files:**

- `Source/Parsek/PannotationsSidecarBinary.cs` — extend the schema with the `AnchorCandidatesList` block per Section 17.3.1. Bump `AlgorithmStampVersion` for any classifier change so older `.pann` files are discarded and recomputed (HR-10). No `.prec` change.
- `Source/Parsek/Rendering/RenderSessionState.cs` — invoke `AnchorPropagator.Run(tree, marker)` during `RebuildFromMarker`.

**Done condition:** every anchor type from Section 7.1-7.10 is exercised by an in-game test (`InGameTests/RuntimeTests.cs`, see Section 20). Suppressed-subtree filtering verified.

### Phase 7: Continuous Terrain Correction (Section 13)

**Goal:** `SurfaceMobile` ghosts neither float nor clip when terrain mesh shifts between sessions.

**This phase bumps the `.prec` binary schema** because it captures a genuinely new raw field (`recordedGroundClearance`) at every sample. The bump follows the existing pattern in `Source/Parsek/TrajectorySidecarBinary.cs:38-43`.

**Modified files:**

- `Source/Parsek/TrajectoryPoint.cs` — additive field `public double recordedGroundClearance` (default `double.NaN` for legacy points; readers fill NaN when the field is absent in older binaries).
- `Source/Parsek/RecordingStore.cs`: the current payload includes terrain ground-clearance samples unconditionally. This phase originally advanced a per-feature format version; the current codebase carries the field in both layouts (format 1 and 2, generation 4) instead.
- `Source/Parsek/TrajectorySidecarBinary.cs` — append `TerrainGroundClearanceBinaryVersion = RecordingStore.TerrainGroundClearanceFormatVersion` to the version constants block. Extend `IsSupportedBinaryVersion` and `GetBinaryEncoding`. Gate the new field's read/write inside `WritePointList` / `ReadPointList` on `binaryVersion >= TerrainGroundClearanceBinaryVersion`. Trajectory data is binary-only (post `refactor-4-pass2`); the `.prec.txt` debug mirror is regenerated from the binary representation and inherits the new field automatically — no parallel text-codec changes required.
- `Source/Parsek/FlightRecorder.cs` — populate `recordedGroundClearance` for every sample in a `SurfaceMobile` section. Use `body.pqsController.GetSurfaceHeight(...)` minus the recorded altitude at recording time (or the equivalent KSP-API distance to surface).
- `Source/Parsek/ParsekFlight.cs` — `PositionAtPoint` and `InterpolateAndPosition` for `SurfaceMobile` sections use `body.pqsController.GetSurfaceHeight` plus `recordedGroundClearance` instead of stored `altitude` when `recordedGroundClearance` is non-NaN; otherwise fall through to today's altitude path.
- `Source/Parsek/Rendering/TerrainCacheBuckets.cs` — lat/lon-bucketed cache, evicted at scene transition.

**API substitution note:** the implementation calls `body.TerrainAltitude(lat, lon, true)` rather than `body.pqsController.GetSurfaceHeight(QuaternionD.AngleAxis(...) * radial)` directly. `TerrainAltitude` is the higher-level wrapper that calls `pqsController.GetSurfaceHeight` plus ocean clamping (the `withOcean=true` flag) and matches the prior art in `VesselSpawner.ClampAltitudeForLanded`. Both forms produce identical metres-above-mean-radius output for SurfaceMobile rover terrain; the wrapper is preferred for ocean-bearing bodies and code-path consistency. Future implementers should not "fix" this back to the lower-level call.

**Done condition:** a recorded rover replayed in a second session over the same terrain stays at constant ground clearance; no clipping at procedural-mesh seams. (Every recording since the 1.0 format carries the `recordedGroundClearance` field.)

### Phase 8: Outlier Rejection (Section 14)

**Goal:** kraken-event resilience.

**New files:**

- `Source/Parsek/Rendering/OutlierClassifier.cs` — environment-aware acceleration / bubble-radius / altitude-range thresholds.
- `Source/Parsek/Rendering/OutlierFlags.cs` — packed-bitset annotation type.

**Modified files:**

- `Source/Parsek/PannotationsSidecarBinary.cs` — extend the schema with the `OutlierFlagsList` block per Section 17.3.1; bump `AlgorithmStampVersion` on classifier change so older `.pann` files are discarded and recomputed (HR-10). No `.prec` change — outlier flags are derived data.
- `Source/Parsek/Rendering/SmoothingSpline.cs` — `Fit` consumes the flag bitset and skips rejected points.

**Done condition:** synthetic kraken-injected recording (`InjectAllRecordings`) plays back smoothly through the spike.

### Phase 9: Sample-Time Alignment at Structural Events (Section 12, recorder-side)

**Goal:** every `BranchPoint` UT carries a synchronized snapshot for every involved vessel. New recordings only — old recordings keep their existing fidelity (Section 15.17).

**This phase bumps the `.prec` binary schema** because it captures a genuinely new raw field (the `flags` byte tagging structural-event snapshots). Same pattern as Phase 7.

**Modified files:**

- `Source/Parsek/TrajectoryPoint.cs` — additive `flags` byte (default 0 for legacy points; bit 0 = `StructuralEventSnapshot`). A new `[Flags] enum TrajectoryPointFlags : byte` documents the bit assignments.
- `Source/Parsek/RecordingStore.cs`: the current payload includes structural-event point flags unconditionally. This phase originally advanced a per-feature format version; the current codebase carries the field in both layouts (format 1 and 2, generation 4) instead.
- `Source/Parsek/TrajectorySidecarBinary.cs` — append `StructuralEventFlagBinaryVersion = RecordingStore.StructuralEventFlagFormatVersion` to the version constants. Extend `IsSupportedBinaryVersion` and `GetBinaryEncoding`. Gate the new `flags` byte read/write inside `WritePointList` / `ReadPointList` on `binaryVersion >= StructuralEventFlagBinaryVersion`. No parallel text-codec change (trajectory is binary-only post-refactor; `.prec.txt` is the debug mirror only).
- `Source/Parsek/FlightRecorder.cs` — at the dock / undock / EVA / `onPartJointBreak` (`PartJoint joint, float breakForce`) handlers, call a new `AppendStructuralEventSnapshot(double eventUT, IEnumerable<Vessel> involved)` that interpolates each vessel's per-tick state to the exact event UT and writes one `TrajectoryPoint` per involved vessel into the corresponding section, with `flags |= TrajectoryPointFlags.StructuralEventSnapshot`. Both vessels' snapshots are taken from the same physics state (Section 12).
- `Source/Parsek/Rendering/AnchorCandidateBuilder.cs` — prefer `StructuralEventSnapshot`-flagged points over interpolated samples when computing event ε. Recordings without the flag fall through to today's interpolation behaviour.
- `Source/Parsek.Tests/Generators/RecordingBuilder.cs` — extend with `WithStructuralEventSnapshot(double ut, ...)` so test fixtures can produce v10 recordings.

**Done condition:** post-Phase-9 recordings show physics-precision eps at every structural event in `BranchPoint`-driven anchors. (Every recording since the 1.0 format carries the `flags` byte.)

### Phase Ordering Discipline

- Phases 1-4 are sequential and high-leverage. Each builds on the previous and unlocks a visible failure-mode fix.
- Phases 6-9 are independent and can ship in any order once 1-4 land. None block each other. (Phase 5, co-bubble overlap blend, was retired in v0.9.3; see its retired note above.)
- Format-version landings: Phase 1 introduces the `.pann` annotation sidecar at its own initial version `PannotationsBinaryVersion = 1`; later phases that touch `.pann` bump only the `AlgorithmStampVersion` inside the file, never `PannotationsBinaryVersion`. The canonical `.prec` file is format 1 or 2 at generation 4. The original pipeline plan accounted for historical raw-field additions for `recordedGroundClearance` and `flags` (Section 17.3.2); later work folded recorded-anchor Relative playback, debris parent ownership, and body-fixed primary debris playback into the single current contract. Phases 2, 3, 4, 6, and 8 do not touch `.prec`.
- Each phase ends with a CHANGELOG entry under the current Parsek version (per `.claude/CLAUDE.md` -> "Documentation Updates, Per Commit, Not Per PR") and the corresponding `docs/dev/todo-and-known-bugs.md` strikethroughs.

---

## 19. Diagnostic Logging

Per `.claude/CLAUDE.md` → "Logging Requirements", every action, state transition, guard skip, and FX lifecycle event must be logged. The pipeline is no exception. This section enumerates the log lines each stage and each anchor type emits, the subsystem tag to use, and the level.

All log calls go through the existing `ParsekLog` API (`Source/Parsek/ParsekLog.cs`):

```csharp
ParsekLog.Info(string subsystem, string message);                                      // state transition / one-shot
ParsekLog.Warn(string subsystem, string message);                                      // recoverable degradation
ParsekLog.Verbose(string subsystem, string message);                                   // gated by ParsekSettings.verboseLogging
ParsekLog.VerboseRateLimited(string subsystem, string key, string message,
                             double minIntervalSeconds = 5.0);                         // per-frame summaries
ParsekLog.VerboseOnChange(string subsystem, string identity, string stateKey,
                          string message);                                             // state-change-only
```

Format is fixed by `ParsekLog.Write`: `[Parsek][LEVEL][Subsystem] message`.

### 19.1 Subsystem Tags

The pipeline uses one tag per stage so a developer can grep a single concern in isolation. All tags are prefixed `Pipeline-` to keep them distinct from existing subsystems (`Engine`, `Recorder`, `Rewind`, `Marker`, `Spawner`, `MapPresence`, etc.).

| Tag                       | Owns                                                         |
|---------------------------|--------------------------------------------------------------|
| `Pipeline-Smoothing`      | Stage 1 spline fits, evaluations, fallback to legacy bracket |
| `Pipeline-Frame`          | Stage 2 inertial lift / lower decisions                      |
| `Pipeline-Anchor`         | Stage 3 anchor identification, type, source, ε magnitude     |
| `Pipeline-AnchorPropagate`| Section 9 DAG walk                                           |
| `Pipeline-Lerp`           | Stage 4 interval evaluation, both-end lerp vs constant       |
| `Pipeline-Outlier`        | Section 14 rejection counts, classifier hits                 |
| `Pipeline-Terrain`        | Section 13 raycast cache hits / misses                       |
| `Pipeline-Session`        | `RenderSessionState` rebuild / clear / invalidation          |
| `Pipeline-Sidecar`        | New annotation node read / write / lazy compute              |
| `Pipeline-Format`         | Format-version gating, degraded-mode entry                   |

### 19.2 Per-Stage Log Lines

For each stage, the table below lists the events that must produce a log line, the level, the tag, and the data the line must include. A reviewer should be able to reconstruct the stage's behaviour from the log alone — no source code reading required (per `.claude/CLAUDE.md`'s "if it didn't get logged, it didn't happen").

#### Stage 1 — Smoothing

| Event                                        | Level   | Tag                   | Data to include                                                           |
|----------------------------------------------|---------|-----------------------|---------------------------------------------------------------------------|
| Spline fit at commit                         | Info    | `Pipeline-Smoothing`  | `recordingId`, sectionIndex, env, sampleCount, knotCount, fit duration ms |
| Spline fit lazy (annotation absent / drift on load)  | Info    | `Pipeline-Smoothing`  | `recordingId`, sectionIndex, reason ∈ {`file-missing`, `version-drift`, `epoch-drift`, `format-drift`, `config-hash-drift`, `alg-stamp-drift`, `recording-id-mismatch`} |
| Fallback to legacy bracket (fit failure)     | Warn    | `Pipeline-Smoothing`  | `recordingId`, sectionIndex, reason, sampleCount                          |
| Spline evaluation per frame (rate-limited)   | Verbose | `Pipeline-Smoothing`  | `VerboseRateLimited` shared key, count summary                            |

#### Stage 2 — Frame Transformation

| Event                                        | Level   | Tag                   | Data to include                                                           |
|----------------------------------------------|---------|-----------------------|---------------------------------------------------------------------------|
| Section lift to inertial decision            | Verbose | `Pipeline-Frame`      | `recordingId`, sectionIndex, env, framing chosen                          |
| Lift / lower mismatch (round-trip > tol)     | Warn    | `Pipeline-Frame`      | `recordingId`, sectionIndex, ut, residual metres                          |

#### Stage 3 — Anchor Identification

| Event                                        | Level   | Tag                   | Data to include                                                           |
|----------------------------------------------|---------|-----------------------|---------------------------------------------------------------------------|
| Anchor candidate computed at commit          | Verbose | `Pipeline-Anchor`     | `recordingId`, sectionIndex, candidateUT, candidateType                    |
| Anchor ε computed at session entry           | Info    | `Pipeline-Anchor`     | `recordingId`, sectionIndex, side (start/end), source, ε magnitude m       |
| Anchor source priority resolution            | Verbose | `Pipeline-Anchor`     | UT, candidates considered, winner per Section 7.11                         |
| Anchor missing → constant ε = 0              | Verbose | `Pipeline-Anchor`     | `recordingId`, sectionIndex, reason                                       |
| Live anchor read at frozen UT                | Verbose | `Pipeline-Anchor`     | `recordingId`, anchorUT, frozenWorldPos                                   |
| Anchor ε exceeds bubble radius (sanity)      | Warn    | `Pipeline-Anchor`     | `recordingId`, sectionIndex, side, magnitude, anchorSource (HR-9)         |

#### Stage 3b — Anchor Propagation (Section 9)

| Event                                        | Level   | Tag                          | Data to include                                                    |
|----------------------------------------------|---------|------------------------------|--------------------------------------------------------------------|
| DAG walk start                               | Info    | `Pipeline-AnchorPropagate`   | rootRecordingId, treeId, marker.SessionId                          |
| Edge propagated                              | Verbose | `Pipeline-AnchorPropagate`   | parent → child recordingId, branchPointType, ε delta               |
| Suppressed predecessor skipped               | Verbose | `Pipeline-AnchorPropagate`   | recordingId, reason="suppressed"                                   |
| DAG walk summary                             | Info    | `Pipeline-AnchorPropagate`   | edges visited, anchors set, terminal reasons (no-successor / suppressed) |
| DAG walk boundary-instant bodies             | Info    | `Pipeline-AnchorPropagate`   | per body whose frame a boundary-instant seed (OrbitalCheckpoint / SoiTransition / BubbleEntry / BubbleExit) was compared in: resolved count and largest body-fixed residual (`Kerbin:resolved=N,maxEpsilonM=F3;Mun:...`, ordinal); only when one resolved |

#### Stage 4 — Correction Interpolation

| Event                                        | Level   | Tag                  | Data to include                                                    |
|----------------------------------------------|---------|----------------------|--------------------------------------------------------------------|
| Interval lerp evaluated (rate-limited)       | Verbose | `Pipeline-Lerp`      | shared `VerboseRateLimited` key; counts and avg ε per ghost        |
| Single-anchor → constant ε                   | Verbose | `Pipeline-Lerp`      | `recordingId`, sectionIndex, side held                             |
| ε divergence ε_start vs ε_end (Section 8)    | Warn    | `Pipeline-Lerp`      | `recordingId`, sectionIndex, divergence m, segment length s        |

#### Stage 5: Co-Bubble Blend (retired)

Stage 5 (co-bubble overlap blend) and its `Pipeline-CoBubble` tag were retired in v0.9.3 (Section 10). No log lines remain for this stage.

#### Outlier Rejection (Section 14)

| Event                                        | Level   | Tag                  | Data to include                                                    |
|----------------------------------------------|---------|----------------------|--------------------------------------------------------------------|
| Sample rejected                              | Verbose | `Pipeline-Outlier`   | `recordingId`, sampleIndex, classifier, value vs threshold         |
| Per-section rejection summary                | Info    | `Pipeline-Outlier`   | `recordingId`, sectionIndex, rejectedCount / total, classifier breakdown |
| Cluster threshold exceeded → low-fidelity tag| Warn    | `Pipeline-Outlier`   | `recordingId`, sectionIndex, rejectionRate                          |

#### Terrain (Section 13)

| Event                                        | Level   | Tag                  | Data to include                                                    |
|----------------------------------------------|---------|----------------------|--------------------------------------------------------------------|
| Cache miss + raycast                         | Verbose | `Pipeline-Terrain`   | lat/lon bucket, body, hit / miss                                   |
| Raycast miss → fallback to recorded altitude | Warn    | `Pipeline-Terrain`   | `recordingId`, lat, lon, body                                      |
| Cache eviction at scene transition           | Info    | `Pipeline-Terrain`   | bucket count cleared                                               |

#### Session State Lifecycle

| Event                                        | Level   | Tag                  | Data to include                                                    |
|----------------------------------------------|---------|----------------------|--------------------------------------------------------------------|
| `RebuildFromMarker` start                    | Info    | `Pipeline-Session`   | marker.SessionId, marker.ActiveReFlyRecordingId                    |
| `RebuildFromMarker` complete                 | Info    | `Pipeline-Session`   | recordings indexed, anchors, ε map size, duration ms               |
| `Clear`                                      | Info    | `Pipeline-Session`   | reason (scene-exit / marker-clear / re-fly-end)                    |
| Stale-state detection during render          | Warn    | `Pipeline-Session`   | what was stale, what triggered the rebuild request                 |

#### Sidecar I/O

| Event                                        | Level   | Tag                  | Data to include                                                    |
|----------------------------------------------|---------|----------------------|--------------------------------------------------------------------|
| New node read OK                             | Verbose | `Pipeline-Sidecar`   | `recordingId`, nodeName, version, byteCount                        |
| Node missing → lazy compute scheduled        | Info    | `Pipeline-Sidecar`   | `recordingId`, nodeName, reason                                    |
| Whole-file invalidation → discard + recompute| Info    | `Pipeline-Sidecar`   | `recordingId`, reason ∈ {`version-drift`, `alg-stamp-drift`, `epoch-drift`, `format-drift`, `recording-id-mismatch`, `config-hash-drift`, `payload-corrupt`, `file-missing`, `probe-failed`}, found vs expected |
| Atomic write success                         | Verbose | `Pipeline-Sidecar`   | `recordingId`, nodeName, byteCount                                 |
| Atomic write failure (HR-12)                 | Warn    | `Pipeline-Sidecar`   | `recordingId`, nodeName, IO error                                  |

#### Format Gating

| Event                                        | Level   | Tag                  | Data to include                                                    |
|----------------------------------------------|---------|----------------------|--------------------------------------------------------------------|
| Recording rejected for unsupported `.prec` format | Warn | `Pipeline-Format`    | `recordingId`, formatVersion, required baseline, rejection reason   |
| Annotation algorithm version drift           | Info    | `Pipeline-Format`    | `recordingId`, found version, current version, action taken       |

### 19.3 Batch Counter Convention

Per the project convention (`.claude/CLAUDE.md` → "Batch counting convention"), per-frame iterations log a single summary, not per-item. Pipeline counters (added in `GhostPlaybackEngine` next to the existing batch counters):

```csharp
// Per-frame summary, reset each frame
int frameSplineEvalCount;
int frameAnchorLookupCount;
int frameAnchorMissCount;
int frameLerpEvalCount;
int frameTerrainRaycastCount;
int frameTerrainCacheHitCount;
```

Logged via `VerboseRateLimited` with shared key `"pipeline-frame-summary"` at 1.0 s intervals: `splineEvals=N anchorLookups=M anchorMisses=X lerpEvals=L terrainRays=T (cacheHits=H)`.

### 19.4 Failure Visibility (HR-9)

The pipeline never silently substitutes a wrong-but-plausible result. Every fallback path emits at least one `Warn` line at `Pipeline-<Stage>` tag. Specific cases:

- Spline fit fails → `Pipeline-Smoothing` Warn, fall through to existing `BracketPointAtUT`.
  A sample that repeats the previous kept sample exactly (same UT, same latitude, longitude and altitude: a boundary or debris seed repeated at a section start, a structural snapshot at the UT of the last sample) is not a failure: the fit skips it (`CatmullRomFit.IsExactDuplicateSample`, counted as `exactDuplicatesSkipped=` on the `Spline fit:` line). A different position at the same UT, or a UT going back, still fails the fit (todo SPLINE-FIT-DUPLICATE-SAMPLE).
- Anchor `ε` magnitude exceeds bubble radius → `Pipeline-Anchor` Warn, ε kept (not zeroed) but flagged as suspect.
- Terrain raycast misses on `SurfaceMobile` → `Pipeline-Terrain` Warn, recorded altitude used.
- Outlier-cluster rate exceeds threshold → `Pipeline-Outlier` Warn, low-fidelity tag set on diagnostics screen.

The `Warn` lines are also covered by `LogContractTests` (`Source/Parsek/InGameTests/LogContractTests.cs`): each new tag added in this section gets a contract entry asserting the format is `[Parsek][WARN][Pipeline-<Stage>] ...`.

---

## 20. Test Plan

Every test in this plan has a "what makes it fail" justification. Tests without one would not catch a real bug — per `.claude/CLAUDE.md` → "Testing Requirements" they are forbidden as vacuous.

The Parsek test infrastructure offers three test layers; the pipeline uses all three:

1. **xUnit unit tests** (`Source/Parsek.Tests/`) — pure logic, data transformations, serialization round-trips. xUnit working dir is `Source/Parsek.Tests/bin/Debug/net472/`; classes touching shared static state need `[Collection("Sequential")]` and the corresponding `ResetForTesting()` calls (per `.claude/CLAUDE.md`).
2. **xUnit log-assertion tests** — capture log output via `ParsekLog.TestSinkForTesting` and assert specific lines exist. Verifies behaviour AND that diagnostic coverage survives refactoring.
3. **In-game tests** (`Source/Parsek/InGameTests/`) — `[InGameTest(Category = "...", Scene = GameScenes.FLIGHT)]`. Run via Ctrl+Shift+T. For things that require live KSP (PartLoader, terrain mesh, krakensbane).

Test fixtures use the existing generators (`Source/Parsek.Tests/Generators/`):

- `RecordingBuilder`: fluent recording fixtures. Extend with `WithTrackSection(env, refFrame, ...)` if not already present, `WithBranchPoint(BranchPointType, ut, ...)`, `WithSplineCoefficients(...)`, `WithOutlierFlags(...)`. Additive: existing tests continue to pass.
- `VesselSnapshotBuilder` — vessel ConfigNode fixtures. The PID convention `100000 + idx*1111` is mandatory for ghost part lookup (`.claude/CLAUDE.md` → "Ghost event ↔ snapshot PID"). Single-part showcase ghosts must use PID `100000`.
- `ScenarioWriter` — synthetic save fixtures including a `RenderSessionState`-friendly marker.

### 20.1 Unit Tests (xUnit, Pure Logic)

| Test                                                    | What makes it fail                                                                                          | File / location                                        |
|---------------------------------------------------------|-------------------------------------------------------------------------------------------------------------|--------------------------------------------------------|
| `CatmullRomFit` round-trip on uniform samples           | Linear ramps not exactly preserved → indicates fit destroys real dynamics                                   | `Source/Parsek.Tests/Rendering/SmoothingSplineTests.cs`|
| `CatmullRomFit` endpoint preservation                   | Spline at section start / end does not pass through the boundary sample → would misalign anchor             | same                                                   |
| `CatmullRomFit` no smoothing across hard discontinuities| Spline spans a `BranchPoint` UT → violates HR-7 (Section 11)                                                | same                                                   |
| `LiftToInertial` / `LowerFromInertial` round-trip       | `Lower(Lift(p)) - p` exceeds tolerance → frame transform numerically unstable                               | `InertialLiftTests.cs`                                 |
| `LiftToInertial` distributivity over add                | Inertial lift not linear → would bias lerp                                                                  | same                                                   |
| `AnchorCorrection` constant single-side                 | One-sided anchor produces non-constant ε → would visibly drift                                              | `AnchorLerpTests.cs`                                   |
| `AnchorCorrection` two-sided lerp                       | Lerp output not linear in `ut` → would distribute drift unevenly                                            | same                                                   |
| `AnchorCorrection` priority order                       | Higher-priority source not preferred at same UT → Section 7.11 violated                                     | `AnchorPriorityTests.cs`                               |
| `AnchorPropagator` three-stage rocket (Section 9.2)     | L2+U start ε differs from L1 live + recorded offset → propagation rule violated                             | `AnchorPropagationTests.cs`                            |
| `AnchorPropagator` cross-recording dock                 | Downstream recording's start ε ignores upstream's end ε at dock UT → Section 9.3 broken                     | same                                                   |
| `AnchorPropagator` suppressed predecessor               | Suppressed segment's ε leaks into non-suppressed successor → HR-8 violated                                  | same                                                   |
| `OutlierClassifier` rejects implausible accel           | Atmospheric-rocket-ceiling acceleration accepted → kraken sample fits into spline                           | `OutlierTests.cs`                                      |
| `OutlierClassifier` accepts plausible accel             | High-burn acceleration falsely rejected → recording loses real dynamics                                     | same                                                   |
| `.pann` round-trip `SmoothingSplineList`                | Save / load mutates coefficients → silent drift                                                             | `PannotationsSidecarRoundTripTests.cs`                 |
| `.pann` round-trip `OutlierFlagsList`                   | Bit-packing inconsistent → wrong samples rejected on second load                                            | same                                                   |
| `.pann` round-trip `AnchorCandidatesList`               | UT array misordered after save / load → anchor lookups skip valid candidates                                | same                                                   |
| `.pann` `AlgorithmStampVersion` mismatch discards file  | Stale annotations from old algorithm leak into new playback → silent wrong rendering                        | `PannotationsVersionGatingTests.cs`                    |
| `.pann` `SourceSidecarEpoch` mismatch discards file     | `.pann` from a previous `.prec` epoch is consumed → cache-key drift bug                                     | same                                                   |
| `.pann` `ConfigurationHash` reproducibility             | Same tunables produce different hashes on different runs → cache becomes useless or HR-10 violated silently  | `PannotationsConfigHashTests.cs`                       |
| `.pann` `ConfigurationHash` sensitivity (perturb each tunable) | Tunable mutated without changing hash → stale cache accepted as fresh, HR-10 broken                  | same                                                   |
| Current `.prec` schema round-trip                        | Body-fixed primary, recorded anchors, debris parent ids, ground clearance, and point flags corrupt on save / load | `PrecBinaryRoundTripTests.cs`                          |
| Pre-reset `.prec` probe rejection                        | Older recording sidecar is accepted partially instead of failing closed with `probe.Supported = false`       | same                                                   |
| Future `.prec` version probe rejection                   | Older Parsek build encounters newer `.prec` and refuses cleanly (`probe.Supported = false`) — no silent corruption | same                                              |
| `RenderSessionState.RebuildFromMarker` deterministic    | Same marker + same recordings → different ε map between runs → HR-3 violated                                | `RenderSessionStateTests.cs`                           |
| `RenderSessionState.Clear` invalidation                 | Anchor lookup after `Clear` returns stale value → would cause ghost to spawn at last-session position       | same                                                   |

### 20.2 Log-Assertion Tests (xUnit, `TestSinkForTesting`)

These verify both *behaviour* and *diagnostic coverage*. If the test passes today and a future refactor accidentally drops the log line, the assertion fails and the developer must restore the log. Pattern (per `RewindLoggingTests.cs`):

```csharp
public sealed class PipelineSmoothingLoggingTests : IDisposable
{
    private readonly List<string> logLines = new();
    public PipelineSmoothingLoggingTests() {
        ParsekLog.TestSinkForTesting = line => logLines.Add(line);
    }
    public void Dispose() => ParsekLog.ResetTestOverrides();
    // ... [Fact] methods asserting Assert.Contains(logLines, l => l.Contains("[Pipeline-Smoothing]") && l.Contains("..."))
}
```

| Test                                                | What makes it fail                                                                                       |
|-----------------------------------------------------|----------------------------------------------------------------------------------------------------------|
| Spline fit at commit logs once per section          | Refactor breaks `Verbose` per-section summary → silent loss of commit-time diagnostics                   |
| Anchor identification logs ε magnitude              | A future change drops the "ε=...m" formatting → reviewer cannot judge anchor health from logs            |
| Anchor priority resolution log                      | Multiple-source UT no longer logs the chosen winner → Section 7.11 becomes invisible                    |
| Anchor `ε` > bubble-radius emits Warn               | Sanity guard silently degrades to `Verbose` → bug masquerades as normal operation                       |
| Lerp divergence emits Warn                          | Long-segment frame mismatch loses its visibility                                                         |
| `RenderSessionState.RebuildFromMarker` start + end  | Either bookend missing → impossible to time session-state rebuild from logs                              |
| Sidecar version-mismatch logs `Info` and recomputes | Silent recompute → cache-key drift bug loses its only audit trail                                        |
| Outlier-cluster Warn at high rejection rate         | Threshold tuning loses telemetry; recordings of unknown fidelity ship without flag                       |
| Frame summary `VerboseRateLimited` shared key       | New per-item Verbose log added in pipeline hot path causes log spam → caught by absence of summary       |

### 20.3 In-Game Tests (`InGameTests/RuntimeTests.cs`)

Categories added (each appears in `parsek-test-results.txt`):

- `Pipeline-Smoothing` — load a synthetic recording with known jitter; assert per-frame position delta < threshold.
- `Pipeline-Anchor-LiveSeparation` — synthetic re-fly scenario; assert ghost spawn position within `ε_live ≤ 0.05 m` of recorded geometric attachment.
- `Pipeline-Anchor-RelativeBoundary` — RELATIVE / ABSOLUTE seam; assert no visible snap at the boundary.
- `Pipeline-Anchor-OrbitalCheckpoint` — burn-end / coast-start; assert ε bracketed by checkpoint-derived position.
- `Pipeline-Anchor-SOI` — synthetic SOI-crossing recording; assert correct body for each side.
- `Pipeline-Anchor-BubbleEntry` — recording with mid-record bubble exit / re-entry.
- `Pipeline-Terrain-Continuous` — `SurfaceMobile` ghost across a procedural-mesh seam; assert no clipping over a 30-second window.
- `Pipeline-Outlier-Kraken` — synthetic single-frame teleport sample; assert spline does not deflect.
- `Pipeline-Loop-Anchor` — anchored loop near a live vessel; assert no drift across cycles.
- `Pipeline-DAG-Three-Stage` — Section 9.2 scenario.
- `Pipeline-Determinism` — same recording loaded twice; assert byte-identical world positions across a 5-second sample.

Coroutine-style tests (multi-frame `IEnumerator`) are appropriate for any test that observes drift or stability over time.

### 20.4 Synthetic Recordings

The pipeline's edge cases are best exercised by synthetic recordings injected into a test save via `dotnet test --filter InjectAllRecordings` (per `.claude/CLAUDE.md`). The pipeline ships seven new fixtures, parallel to existing synthetic recordings (a `pipeline-cobubble-formation.prec` fixture existed for the retired co-bubble stage and was dropped in v0.9.3):

1. `pipeline-smoothing-coast.prec` — 60 s coast at LKO with synthetic jitter envelope.
2. `pipeline-anchor-separation.prec` — staging split with one ghost sibling, geometric offset known to the millimetre.
3. `pipeline-anchor-dock.prec` — dock event mid-recording.
4. `pipeline-soi-crossing.prec` — Kerbin → Mun SOI mid-burn.
5. `pipeline-terrain-rover.prec`: rover circumnavigating a 100 m radius near KSC.
6. `pipeline-outlier-kraken.prec`: single-frame 10 km teleport sample.
7. `pipeline-loop-rover.prec`: looped rover with persistent anchor at KSC pad.

Each fixture lives under `Source/Parsek.Tests/Fixtures/Pipeline/` and is built via `RecordingBuilder` so the fixture is re-derivable; the on-disk `.prec` is regenerated by a `dotnet test --filter "RegenerateFixtures"` target.

### 20.5 Per-Phase Test-Done Checklist

Maps to Section 18's phase ordering. A phase is not done until every box ticks.

| Phase | xUnit unit tests | Log-assertion tests | In-game tests | Sidecar round-trip | Synthetic fixtures |
|-------|------------------|---------------------|---------------|--------------------|--------------------|
| 1     | Spline fit + endpoint + no-cross-discontinuity | Smoothing fit + fallback + summary | `Pipeline-Smoothing` | `.pann` `SmoothingSplineList` | `pipeline-smoothing-coast` |
| 2     | `RenderSessionState` lifecycle, single anchor | Anchor identification + ε magnitude | `Pipeline-Anchor-LiveSeparation` | (none new) | `pipeline-anchor-separation` |
| 3     | Lerp linearity, divergence Warn | Lerp divergence Warn | `Pipeline-Anchor-RelativeBoundary` | (none new) | (reuse) |
| 4     | Lift / lower round-trip, distributivity | Frame mismatch Warn | `Pipeline-Anchor-OrbitalCheckpoint` | (none new) | (reuse) |
| 5     | Retired in v0.9.3 (co-bubble overlap blend) | n/a | n/a | n/a | n/a |
| 6     | Three-stage propagation, suppressed predecessor | DAG walk summary | `Pipeline-DAG-Three-Stage` | `.pann` `AnchorCandidatesList` | (reuse) |
| 7     | Terrain bucket cache hit / miss, eviction | Terrain Warn on raycast miss | `Pipeline-Terrain-Continuous` | `.prec` ground-clearance field round-trip | `pipeline-terrain-rover` |
| 8     | Classifier accept / reject, cluster threshold | Outlier rejection summary, cluster Warn | `Pipeline-Outlier-Kraken` | `.pann` `OutlierFlagsList` | `pipeline-outlier-kraken` |
| 9     | Structural-event snapshot tagged correctly | Recorder snapshot Info line | (recorder-side, in-game test verifies precision) | `.prec` `TrajectoryPoint.flags` byte round-trip | (regenerate fixtures with the flag) |

### 20.6 Test Anti-Patterns the Pipeline Avoids

- `Assert.NotNull(spline)` without checking values → vacuous.
- `Assert.True(logLines.Count > 0)` without checking the line content → vacuous.
- Tests that only exercise the happy path while Section 15 lists 17 edge-case scenarios → inadequate.
- Tests that mock the recording sidecar I/O → masks atomic-write bugs (HR-12). Always round-trip via real `FileIOUtils.SafeWrite` and `RecordingStore`.
- Tests that hard-code today's algorithm constants (smoothing tension, outlier thresholds) → break on Section 22.1's empirical re-tuning. Test the contract (monotonic, bounded, deterministic), not the constant.

---

## 21. Backward Compatibility & Format Evolution

The pipeline's persistent additions are sidecar annotation nodes (Section 17.3) plus the `.prec` trajectory file (format 1 or 2, generation 4). The compatibility promise is `docs/dev/design-save-format-policy.md`: every build loads every recording made with the 1.0 format or later. The older format notes in this section are history.

### 21.1 Format Version Chain

Two version stamps are relevant to the pipeline. Keep them distinct in any review or implementation discussion.

**`.prec` (canonical recording, `Source/Parsek/TrajectorySidecarBinary.cs`).** Sidecar magic `PSK0`; any other magic (a text file included) is rejected as `magic-mismatch`. Trajectory data is binary-only post-`refactor-4-pass2`; `.prec.txt` is a debug-only readable mirror, not consumed at load. The canonical format constants are defined on `RecordingSchema` (`RecordingSchema.cs`) and forwarded by `RecordingStore`: `CurrentRecordingFormatVersion = 2` (the column layout, `TrajectorySidecarV2`, written for every new recording; a format-1 recording keeps the row layout and is read through the v1 branch) and `CurrentRecordingSchemaGeneration = 4`. The generation-4 bump (from generation 3) renamed the parent-anchor ConfigNode key from `debrisParentRecordingId` to `parentAnchorRecordingId`; the loader (`RecordingTreeRecordCodec`) reads only the new `parentAnchorRecordingId` key, and generation-3-and-older recordings carrying the old key are rejected on load as `generation-older` (`RecordingStore.IsRecordingSchemaCompatible`).

The historical per-feature `*FormatVersion` ladder (the v4 through v13 constants for loop interval, predicted orbit segments, anchor-local Relative frames, body-fixed primary frames, boundary seam flag, ground clearance, structural-event flags, anchor chains, debris parent ownership, and the debris-frame contract) was deleted in the schema reset (PR #916). All of those fields are carried by both layouts (format 1 and 2, generation 4). There are no per-feature `*FormatVersion` constants in code. `RecordingStore.IsRecordingSchemaCompatible` accepts the current numbers and every older number since 1.0 that has a registered step; a committed tree with a newer number is kept untouched and written back.

**`.pann` (pipeline annotations, `Source/Parsek/PannotationsSidecarBinary.cs`).** Magic `PNA0` for section annotations and `PNC0` for canonical caches. Independent cache schema stamps.

| Constant                                          | Value | What it gates                                                                |
|---------------------------------------------------|-------|------------------------------------------------------------------------------|
| `PannotationsBinaryVersion` *(new, Phase 1)*      | 1     | Initial `.pann` schema (Section 17.3.1): `SmoothingSplineList`, `OutlierFlagsList`, `AnchorCandidatesList` blocks (the `CoBubbleOffsetTraces` block was removed with the retired co-bubble stage, Section 10). Phases 1, 6, and 8 each populate one block; the file's binary version itself does not bump until a structural schema change. |
| `AlgorithmStampVersion` *(file-internal int)*     | 1+    | Bumps every time a smoothing / outlier / anchor algorithm changes its output for the same input. Older `.pann` files with a non-matching stamp are discarded and recomputed (HR-10). |

The two chains are independent, but the current loader only accepts generation 4 `.prec` files in format version 1 (the row layout) or 2 (the column layout every new recording is written in since PR #2976; a recording keeps its own number, `docs/dev/design-recorder-format-step.md`). A current recording can have no `.pann` (lazy compute) or a current `.pann` cache (everything eager). Cache-key freshness is verified by matching the `.pann` `SourceSidecarEpoch` and `SourceRecordingFormatVersion` fields against the source `.prec`'s values.

### 21.2 What Each Older Recording Produces Through the Pipeline

| Loaded `.prec` baseline | Pipeline behaviour                                                                                                                         |
|--------------------------|--------------------------------------------------------------------------------------------------------------------------------------------|
| Alpha (generation below 4) | Rejected; its tree is kept in the save but not played. |
| Format 1 or 2, generation 4 | Loads and plays; each recording keeps its own layout. Parent-anchored debris renders from `bodyFixedFrames` first, loop-anchored chains use the explicit live-loop path with body-fixed fallback, and `.pann` annotations are lazy-computed when absent or stale. |

### 21.3 Lazy-Compute Path

For any recording without a current-stamp `.pann` on disk, the pipeline computes annotations on first read. The whole-file invalidation cases that trigger lazy compute are:

- File absent.
- `PannotationsBinaryVersion` not in the supported set (binary schema bumped).
- `AlgorithmStampVersion` mismatch (deterministic algorithm changed output for same input).
- `SourceSidecarEpoch` mismatch against the source `.prec` (source recording was rewritten).
- `SourceRecordingFormatVersion` mismatch (source `.prec` migrated across format versions).
- `ConfigurationHash` mismatch (any tunable in the canonical encoding changed — Section 17.3.1's "Configuration Cache Key" enumerates them).

The flow:

1. `RecordingStore.LoadRecording` reads `.prec` as today.
2. After deserialization, `PannotationsSidecarBinary.TryProbe(<id>.pann)` runs. On any whole-file mismatch above (returning `Success = false` with `FailureReason` set), the pipeline executes `FitSmoothingSplinesPerSection`, `OutlierClassifier.Run`, `AnchorCandidateBuilder.Run`.
3. Results land in an in-memory `SectionAnnotationStore` keyed by `recordingId`.
4. By default the pipeline persists the freshly-computed annotations back to `<id>.pann` via `PannotationsSidecarBinary.Write` (atomic tmp + rename, HR-12). The canonical `.prec` is *not* modified: only the new sibling `.pann` is written. Recordings remain immutable on disk per HR-1.

`Pipeline-Format` Info logs document each degraded-mode entry; `Pipeline-Sidecar` logs document each lazy compute and each `.pann` write (Section 19.2).

### 21.4 Cross-Version Re-Fly

A tree may hold format 1 and format 2 recordings side by side; both decode to the same points, so a Re-Fly treats them alike. Only alpha recordings are rejected at load.

### 21.5 Save-File Compatibility

The pipeline writes no annotation payloads to `.sfs` save files. A `.prec` file is format 1 or 2 at generation 4. Alpha versions fail the load gate with a named reason. The upgrade and downgrade rules are in `docs/dev/design-save-format-policy.md`.

### 21.6 What This Section Is Not

This section does not specify a runtime "compatibility mode" toggle visible to the player. There is no player setting; the diagnostic logs make degraded-mode entries observable. Section 22 (open questions) covers cases where the right behaviour is genuinely uncertain; that is not a compatibility concern.

---

## 22. Open Questions

These are areas where the design is intentionally underspecified pending implementation experience.

### 22.1 Smoothing Window Heuristics

The exact spline type (Catmull-Rom vs Hermite vs B-spline), tension parameters, and outlier threshold tuning are deferred. They can be tuned empirically once Increment 1 is in.

(Sections 22.2 "Designated-Primary Stability" and 22.3 "Trace Precomputation Strategy" were co-bubble open questions; both were retired in v0.9.3 with the co-bubble subsystem, Section 10. The remaining open questions are renumbered below.)

### 22.2 Surface Terrain Cache Granularity

Settled 2026-12-22 (todo REWATCH-LANDER-GHOST-FLOATS): 0.00001 degree, one bucket per recorded point. A bucket keeps its first height, so the original 0.001 degree (5.6 m on Duna) drew a lander that slid downhill up to 0.8 m above the ground. The renderer asks for the recorded points either side of the head, so frames still hit; a miss costs 0.01 to 0.03 ms.

### 22.3 Long Time Warps Across Mixed-Frame Segments

Time warp through a session containing both ABSOLUTE and ORBITAL_CHECKPOINT segments interleaved by short bursts of physics: does the rendering keep up across all warp rates, or do certain ghosts stutter? Depends on KSP1's warp-tick architecture. Empirical.

### 22.4 Cross-Session Visual Consistency

Section 15.16 (shared saves): what level of cross-machine visual consistency is achievable, and is it worth additional engineering to make it exact? Currently best-effort.

### 22.5 Anchor Conflicts

Section 7.11 establishes priority for multiple-source anchors. Whether any real-world recording produces a true conflict (e.g., a live vessel and an analytical orbit both sourcing the same UT and disagreeing meaningfully) is unclear. The priority order resolves it but the magnitude of typical disagreement is unknown until data exists.

---

## 23. Vocabulary

| Term | Meaning |
|---|---|
| Anchor | A UT at which a high-fidelity reference position for a ghost is available. |
| Common-mode noise | Sampling errors shared between two vessels in the same physics bubble; cancels in their difference. |
| ε (epsilon) / correction | Rigid-translation vector added to a ghost's smoothed position to align it with an anchor. |
| Frame transformation | Render-time switch between body-fixed and body-centered inertial representations. |
| Hard discontinuity | A point along a trajectory across which smoothing splines and correction lerps must not cross. |
| Lerp | Linear interpolation of correction values between two anchors bracketing a segment. |
| Pipeline | The four-stage process producing rendered ghost positions from recorded data (a fifth co-bubble stage was retired in v0.9.3, Section 10). |
| Smoothing | Catmull-Rom or Hermite spline fit through recorded samples per segment. |
| Snapshot | A reference vessel's position frozen at an anchor UT, used as a live-separation anchor. |

---

## 24. Data Lifecycle and Storage

### 24.1 Data Classes

The pipeline operates on data of four distinct provenance classes. Confusing them is the single most common source of correctness bugs in pipelines of this shape.

| Class | Source | Mutability | Persistence |
|---|---|---|---|
| Raw recorded | Captured by recorder during gameplay | Immutable after commit | Persistent (sidecar) |
| Annotation | Computed from raw at commit time | Append-only across versions | Persistent (sidecar) |
| Derived cache | Pure function of raw + annotation + configuration | Recomputable on demand | Persistent or transient (implementation choice) |
| Session state | Computed from raw + annotation + live game state | Transient | In-memory only |

Every byte the pipeline reads or writes belongs to exactly one class. A reviewer should be able to identify the class of any data by its location and access pattern. If a value is hard to classify, that is a design smell — usually it means raw data and derived data have been conflated.

### 24.2 Raw Recorded Data (Immutable)

What the recorder captures and what is saved to disk as canonical truth:

- **Trajectory samples**: position and velocity at recorded UTs, in their original recording frame.
- **Sample timing**: the exact UT each sample was taken.
- **Structural event snapshots**: synchronized samples at split, merge, dock, undock, joint-break UTs (Section 12).
- **SegmentEvents and BranchPoints**: with their exact UTs, types, and metadata.
- **Environment and reference-frame designations**: per track section, as captured at recording time.
- **Ground clearance**: per surface sample, captured at recording time.
- **Terminal state**: how the recording ended.
- **Vessel identity metadata**: controller list, persistent IDs.
- **Antenna specs**: for CommNet.
- **Recording start/end UTs**.

After commit, none of this changes. There is no migration, no normalization, no "fixing" of recorded data. If the recorder wrote a sample with a known imperfection, the imperfection stays in the raw record. The pipeline corrects for it at render time via annotation and session-state layers.

The recorder writes raw data to memory during a session, then flushes it to disk at commit. The flush is the only moment raw data crosses from volatile to persistent. Once persisted, it is read-only.

### 24.3 Annotation Data (Append-Only, Versioned)

Annotations are facts derived from raw data that augment it without contradicting it. They are computed at commit time (or lazily at first read) and stored alongside raw data in the sidecar.

Examples:

- **Outlier-rejection markers**: which raw samples are physically implausible (Section 14). The samples themselves remain in raw data; the annotation is a parallel array of flags.
- **Smoothing spline coefficients**: per-segment fit through non-rejected samples. The spline is an annotation; the samples it was fitted from are unchanged.
- **Anchor candidate index**: per-segment list of UTs that are anchor opportunities. Pre-computed for fast lookup.
- **Pre-lifted inertial-frame samples**: lifts of raw samples into the segment's render frame, for hot-path performance. The raw body-fixed values remain alongside.

Annotations are append-only across format versions. New annotation types may be added; old ones never have their semantics changed silently. If an annotation type's algorithm changes, it is a new annotation type with a new version, and old data either remains valid or is recomputed on demand.

If annotations are not present (e.g., the recording predates this pipeline), they are computed lazily on first read and cached. The recording remains valid; the pipeline degrades to compute-on-demand.

### 24.4 Derived Cache (Recomputable)

Caches are pure functions of raw + annotation + configuration constants (smoothing tension, outlier thresholds, terrain bucket size, etc.). They exist for performance.

Properties of a valid cache entry:

- Recomputable from inputs at any time, deterministically.
- Bit-identical to a fresh recompute, given the same inputs and configuration.
- Safe to delete at any time without losing information.

Examples that may be cached:

- Outlier rejection results under a fixed threshold configuration.
- Pre-lifted inertial-frame sample arrays.
- Anchor candidate UT lists.

Caches may be persisted to the sidecar for performance, but the sidecar format must distinguish caches from raw and annotation data. A reader encountering a cache it cannot validate (version mismatch, configuration mismatch) discards it and recomputes.

### 24.5 Session State (Transient)

Anything that depends on live game state is session state. It lives in memory for the duration of a session and is never persisted.

Examples:

- Anchor `ε` values: depend on live vessel positions.
- Frozen reference snapshots: depend on when re-fly started.
- Per-frame rendered ghost positions.

Session state is rebuilt on every session entry from raw + annotation + cache + current game state. If a save/load cycle happens, session state is reconstructed from scratch.

### 24.6 The Memory-to-Disk Boundary

During an active recording session, raw samples are accumulated in memory at recorder rate. No annotation, cache, or session state exists for the in-progress recording — the recording is incomplete.

At commit, raw samples are finalized and written to disk; annotations are computed and written alongside; caches may be eagerly written or deferred to first-read. The recording transitions from in-progress to immutable.

Between sessions, raw and annotation data persist on disk, caches may persist on disk, and session state is gone.

On load, raw and annotation data are read; caches are validated against current algorithm version and configuration and used if valid (otherwise recomputed); session state is rebuilt from scratch based on the loaded game state.

### 24.7 Format Evolution

Sidecar files carry a version header. The format evolves additively per the existing additive-format-evolution rule from the flight recorder doc.

For pipeline-related additions:

- New raw fields: a new recording format number with a registered step, and the old decode branch kept (`docs/dev/design-save-format-policy.md`). Older recordings still load, without the new field.
- New annotation types: additive. Computed lazily for every recording whose `.pann` sidecar is absent or stale.
- New cache types: additive. Computed on demand if absent.

Sidecar version bumps for pipeline additions follow the existing scheme.

---

## 25. Post-Commit Optimization Opportunities

This section is forward-looking. The base pipeline (Sections 1-23) is correct without any of these. They are opportunities to be considered after the base pipeline is shipping and stable.

### 25.1 The Live-Anchor Coupling

Most of the pipeline's complexity comes from the possibility of a live vessel existing alongside ghosts:

- Anchor `ε` values depend on the live vessel's spawn position.
- The live-separation anchor (Section 7.1) is read once from live state at the anchor UT.
- The propagation chain through the DAG often starts from a live anchor.

When no live vessel is in the relevant ghost network (pure-ghost playback after a recording is committed and no re-fly is active), this coupling vanishes. The remaining pipeline operates entirely on raw + annotation data.

This is the regime where the most aggressive optimizations are safe.

### 25.2 Static Anchor Closure

Without a live anchor, every anchor in a connected ghost network is one of:

- An analytical-orbit anchor (orbital checkpoint, SOI transition).
- A recorded anchor (RELATIVE-frame docking).
- A DAG-propagated anchor from one of the above.

These are pure functions of raw + annotation data. Their `ε` values are fixed and can be computed once when the ghost set is determined, then reused across all frames until the ghost set changes.

The "ghost set changes" trigger is rare in pure-ghost playback: typically only at zone transitions (a ghost enters or exits the bubble) or at chain-tip spawn (a ghost materializes as real). Between such triggers, the entire `ε` map is constant. A re-fly start invalidates it.

### 25.3 Pre-Computed Render Tracks

Taking Section 25.2 further: without a live anchor, the rendered position of a ghost at any UT is a deterministic function of (recording, UT). The full render track for a recording can be precomputed and cached as a closed-form expression in UT.

For ABSOLUTE-frame segments, this collapses to spline + constant `ε` (or lerp `ε`) + frame transform. For ORBITAL_CHECKPOINT segments, it is already analytical. For non-loop RELATIVE-frame segments, the anchor resolves from recorded trajectories (via `TrackSection.anchorRecordingId`) and stays deterministic; loop RELATIVE playback remains the live-anchor exception.

A pre-computed render track is a function `render_position(UT)` evaluated in constant time. Re-fly start invalidates any track whose segments are touched by the new live anchor.

### 25.4 Aggregation Across Recordings

Multiple committed recordings forming a single ghost network (linked by dock/merge events) share a common anchor closure (Section 25.2). The aggregated network has a single set of anchors and a single set of pre-computed render tracks.

When the player loads a save, the entire visible ghost network can be aggregated into one rendering data structure with shared cache. More efficient than per-recording caches when many recordings interact.

### 25.5 Per-Distance-Zone Sample Reduction

A committed recording's raw samples are stored at the rate they were captured. For ghost rendering at distance, this is over-sampled — a ghost at 50 km does not need physics-tick-rate position data.

A safe optimization: per-distance-zone reduced sample arrays. Compute reduced-resolution arrays at commit time (Zone 2 lower rate, Zone 3 lower still) by uniform sub-sampling. Use the reduced arrays for distant rendering; full-resolution only when in physics bubble.

This is annotation, not modification of raw data. The full-resolution samples remain available for any computation that needs them, including a hypothetical zoom-in or a re-load into the bubble.

### 25.6 Cross-Recording Smoothing Independence (Non-Optimization)

Smoothing splines are computed per-segment per-recording. There is no opportunity to smooth across recording boundaries even when their geometry is geometrically continuous (e.g., a docking event linking two recordings).

The recorded relative offsets at boundaries are exact (Section 4); the splines on each side terminate at the boundary value. Smoothing across the boundary would introduce error — the boundary is exactly where the two recordings agree.

This is called out as a non-optimization to forestall the temptation. Do not be tempted.

### 25.7 Cache Sharing Across Sessions

If a player saves and loads, derived caches (Section 24.4) remain valid as long as the algorithm version and configuration match. Session-entry cost reduces to: read raw + annotation + cache, validate, rebuild only session state.

Cache keys must include (algorithm version, configuration hash). A cache with a non-matching key is discarded silently and recomputed.

### 25.8 Risks of Aggressive Optimization

Each optimization removes a recompute. If the recompute is wrong (algorithm bug, configuration mismatch), the cached result perpetuates the wrong answer indefinitely. Mitigations:

- Every cache must be recomputable at any time. Discarding caches and recomputing must be cheap and routine, not a recovery operation.
- A "cache verification" mode (debug/test only) recomputes from scratch and compares against the cache, flagging mismatches.
- Cache keys hash not just version but also a content-derived signature of inputs that detects accidental skew.

The base pipeline ships without these optimizations. Each is added incrementally with verification scaffolding around it.

---

## 26. Hard Rules and Risk Surface

This section enumerates correctness invariants that must hold across the full pipeline (recorder → processor → save → load → post-processor → renderer). Violations are bugs by definition; many are easy to introduce and hard to debug.

### 26.1 Hard Rules

The pipeline is bound by the following non-negotiable rules. Every line of pipeline code must be auditable against this list.

**HR-1. Raw samples are immutable after capture.** The recorder writes a sample once. After it lands in raw data, it is never modified, normalized, transformed, or interpolated in place. Any "improvement" to a sample produces an annotation or a derived cache, never a change to the raw value.

**HR-2. No lies about provenance.** Any value the pipeline produces that did not come directly from a recorded sample must be tagged as derived. Smoothed positions are not samples. Interpolated positions at non-sample UTs are not samples. Anchor-corrected positions are not samples. Every consumer must be able to distinguish "what was recorded" from "what we compute for display."

**HR-3. Determinism.** Given the same raw data, annotation data, configuration, and (where applicable) live game state, the pipeline produces the same output bit-for-bit. No randomness, no thread-ordering dependencies, no time-of-day dependencies, no uninitialized memory.

**HR-4. Idempotence.** Running any pipeline stage twice on the same input produces the same output. Computing annotations on already-annotated data produces the same annotations. Building session state on top of session state already built produces the same state.

**HR-5. Read-only against game state and recordings.** The pipeline does not mutate game state, vessel state, save files, or recording data. Its only writes are to its own annotation, cache, and session-state stores.

**HR-6. No retroactive modification of past renders.** Once a frame has been rendered, the rendering of subsequent frames does not depend on the previous frame's render output. Each frame is computed from current inputs alone. Stored carryover is limited to configuration constants and cached annotations, neither of which is "previous frame state."

**HR-7. No smoothing or anchoring across hard discontinuities.** Sections 11 and 6.1 are absolute. A spline does not span a structural event, environment transition, frame transition, SOI crossing, bubble entry/exit, TIME_JUMP, or recording boundary. An anchor lerp does not span any of the same.

**HR-8. No suppressed-data influence.** Suppressed segments (Rewind to Separation session suppression) do not contribute to any computation that affects non-suppressed output: not anchors, not splines, not aggregation.

**HR-9. Failure is visible, not silent.** If the pipeline cannot produce a correct rendering (missing data, version mismatch, algorithm error), it falls back to a clearly-labeled degraded mode and logs the failure. It does not produce a plausible-looking-but-wrong result.

**HR-10. Configuration changes invalidate caches.** Any tunable parameter (smoothing tension, outlier threshold, terrain bucket size, etc.) is part of the cache key. Changing a parameter without invalidating affected caches is a correctness bug.

**HR-11. Annotations are append-only across versions.** New annotation types may be added; old annotation semantics are never silently changed. If an algorithm changes, it is a new annotation type or a version bump.

**HR-12. The recorder commits or aborts atomically.** A partially-committed recording is a corrupted recording. Either all of (raw samples + annotations + format header) lands on disk, or none does. The reader must be able to detect partial commits and reject them.

**HR-13. No DAG cycles.** The DAG is acyclic by construction; the pipeline assumes it. Any code path that walks the DAG must terminate even if a cycle is somehow introduced (programmer error). Cycle protection in the walk is defensive.

**HR-14. No cross-recording sample contamination.** Smoothing splines, outlier rejection, and per-segment computations operate on a single recording's data. They do not borrow samples from other recordings even when those recordings shared a physics bubble. Cross-recording information enters only as anchor offsets (Section 9 DAG propagation), stored as separate annotation, never as substituted samples.

**HR-15. Live state is read at anchor UT only and frozen.** Any time the renderer reads live vessel state for use as a reference, it reads it once at the appropriate anchor UT and freezes the value. Reading live state every frame and using it as the reference re-introduces the naive-relative trap (Section 3.4).

### 26.2 Risk Surface by Pipeline Stage

The pipeline has seven stages. Each has characteristic failure modes.

#### Stage A — Recorder

- **Mutating samples after capture.** Forbidden by HR-1.
- **Missing structural-event snapshots.** Section 12 requires synchronized samples at every structural event. Missing them silently degrades anchor fidelity at exactly the moment the pipeline most needs it.
- **Sample-time inconsistency.** If different vessels' samples claim the same UT but were taken at different real ticks, common-mode cancellation breaks. Snapshots must use a single physics state.
- **Buffering loss.** Samples held in memory between physics tick and flush may be lost on crash. The commit-or-abort rule (HR-12) bounds the damage to in-progress recordings.

#### Stage B — Processor (commit-time)

- **Writing derived data into raw fields.** A processor that "normalizes" sample positions and stores normalized values in raw arrays violates HR-1.
- **Outlier deletion.** Removing rejected samples from the raw array (instead of marking them in annotation) loses data permanently.
- **Non-deterministic ordering.** Processing samples in an order that depends on thread scheduling produces different annotations on different runs. Violates HR-3.
- **Configuration drift.** If outlier thresholds or smoothing parameters are not pinned to the annotation's version, recomputing later with different parameters produces inconsistent results.

#### Stage C — Optimizer (post-commit consolidation)

- **Lossy aggregation.** Merging multiple recordings' data into a shared structure may lose per-recording provenance. The optimizer must preserve traceability from any aggregated value to its source recording.
- **Sample reduction without preservation.** Section 25.5's distance-zone sample reduction must keep the full-resolution data accessible. Discarding it is a permanent loss.
- **Premature optimization.** Optimizations that bet on what the renderer will need (e.g., "this segment will never be in physics bubble again") are bets, not facts. They can be wrong.

#### Stage D — Save to Disk

- **Partial writes.** A crash mid-write leaves a corrupted sidecar. Mitigation: write to a temporary file, then atomic rename (HR-12).
- **Format-version drift.** Writing a new format version's data with an old version's header. The header must be the last thing written, or a checksum must verify body matches header.
- **Cache poisoning.** Writing caches without including the cache key (algorithm version + configuration). Future loads pick up stale caches and apply them to new code.

#### Stage E — Reader

- **Silent unknown-field tolerance.** Forward compatibility allows ignoring unknown fields, but ignoring a field that affects correctness produces wrong results. The reader must distinguish "unknown field, safe to ignore" from "unknown field, correctness-relevant" via format-version gating.
- **Cache trust without validation.** Loading a cache and using it without verifying the cache key matches the current algorithm version + configuration produces wrong results indistinguishable from correct ones. Every cache load is gated on a key check; mismatches discard the cache.
- **Partial-load tolerance.** Reading a recording where some sidecar fields are missing should produce a known degraded state, not undefined behavior. The reader fills missing fields with sentinel values that the rest of the pipeline knows to handle.

#### Stage F — Post-Processor (load-time)

- **Re-derivation differs from original derivation.** If the post-processor recomputes annotations using a different algorithm than the one that produced the saved annotations, the result is inconsistent. Mitigation: annotation algorithm versions are pinned; if an annotation is present and its version matches, it is trusted; otherwise it is recomputed from scratch using the current algorithm.
- **Transitive cache invalidation.** Changing a low-level parameter that affects many caches must invalidate all of them. The cache dependency graph must be explicit.

#### Stage G — Renderer

- **Stale session state.** Session state may become stale during a session (e.g., a new ghost enters bubble). The renderer must detect state-changing events and rebuild affected session state.
- **Frame-to-frame drift.** Accumulating any per-frame quantity (e.g., "smoothed velocity from last frame") instead of recomputing from inputs produces drift over many frames. Violates HR-6.
- **Live state coupling that escapes the snapshot rule.** Reading live state every frame as the anchor reference re-introduces the naive-relative trap. Violates HR-15.
- **Correction propagation lag.** When session state changes, the rebuild must complete before the next render. A render with partially-rebuilt state shows visible jumps. State rebuilds are atomic from the renderer's perspective — either the old state or the new state is in effect, never a half-updated mix.

### 26.3 Diagnostic Checklist

When debugging a pipeline failure (visual artifact, ghost in wrong place, ghost missing), walk this checklist top-down. Each step isolates one class of bug.

1. **Is the raw data correct?** Read the raw samples directly, bypassing all pipeline stages. Are positions and UTs as expected? If no, recorder bug (Stage A).

2. **Are structural events correctly recorded?** Check that every dock/undock/separation has a synchronized snapshot pair at the exact event UT for both involved vessels. If no, Stage A bug or pre-Section-12 recording.

3. **Are annotations correct?** Read the annotation data directly. Are smoothing splines fit to the right samples? Are outlier flags consistent with the samples? If no, processor bug (Stage B).

4. **Are caches matching the configuration?** Check cache keys against current algorithm version and configuration. If mismatched, cache invalidation bug (Stages D/E).

5. **Are anchors identified correctly?** For each segment, list the anchor UTs and their reference-position sources. Is each anchor type from Section 7? If wrong, anchor-identification bug (Stage F or session state).

6. **Are anchor `ε` values reasonable?** Each `ε` should be small (sub-bubble-radius). Large ones indicate either a frame mismatch (Stage G) or a propagation bug (Section 9).

7. **Is the lerp configuration correct?** For segments with two anchors, the lerp should be smooth. If it jumps, the lerp formula is wrong or the anchor UTs are mis-ordered.

8. **Is session state stale?** Check whether the artifact persists across a full session-state rebuild. If a rebuild fixes it, session-state invalidation logic is missing a trigger (Stage G).

9. **Is suppression honored?** If a ghost from a suppressed segment is visible, suppression filtering is broken (HR-8).

10. **Is determinism preserved?** Render the same scene twice with the same inputs. If results differ, HR-3 is violated somewhere.

A bug not isolated by this checklist is likely either in the rendering layer below the pipeline (mesh placement, material setup) or in interaction with KSP itself (frame timing, physics state). Those are outside the pipeline's risk surface.

### 26.4 Forbidden Operations (Quick List)

A one-line summary of operations that must never appear in pipeline code. Suitable as a grep checklist for code review.

- Modifying a raw sample's position, velocity, or UT after commit.
- Deleting a raw sample (outliers are flagged in annotation, not removed).
- Storing a smoothed or interpolated value in a raw-data field.
- Reading live game state every frame as an anchor reference (must be a frozen snapshot).
- Smoothing across a hard discontinuity (Section 11).
- Propagating anchors through a suppressed segment.
- Borrowing samples from another recording for a per-segment computation.
- Computing any annotation with thread-order or time-of-day dependence.
- Writing a sidecar non-atomically.
- Trusting a cache without validating its key.
- Filling a missing sample by inventing a position; either skip the frame or use a sentinel.
- Modifying ghost game-state (resources, science, contracts, kerbals) in any way.
- Smoothing across a recording boundary even when geometry is continuous.
- Discarding full-resolution samples when computing reduced-resolution arrays.

A code review surfacing any of these in pipeline code is a probable bug.

### 26.5 What This Section Is Not

This section does not describe a runtime enforcement mechanism. The hard rules are correctness obligations on the implementing code, not assertions to be checked at runtime (with rare exceptions, e.g., sidecar format validation on read). Most rules are not amenable to runtime checks — there is no efficient way to verify "we did not modify a raw sample" at every access; the obligation is on the structure of the code.

The diagnostic checklist (26.3) is for debugging a known artifact, not for routine validation. Routine validation is the test suite's job, scoped per stage.

---

## 27. Quick Reference for Coding Agents

This section is a non-normative summary intended as a code-base navigation aid. The normative content is in Sections 1-26.

**To answer "where should smoothing live?":** Stage 1, applied at recording-commit time, output cached in the recording sidecar. See Sections 5 and 6.1.

**To answer "what frame should this segment render in?":** Look up the segment's environment in the existing taxonomy and consult the Section 6.2 table. The pipeline is driven by the taxonomy, not by new metadata.

**To answer "where do anchors come from?":** Section 7. Every entry has a trigger and a reference-position source. New code that introduces a new structural event or boundary type should add an entry here.

**To answer "how do I propagate anchors through the DAG?":** Section 9. The propagation is a single tree walk along DAG edges, with one rule per edge (Section 9.1).

**To answer "what about save/load?":** Pipeline state is transient. Rebuild from recording data on every session entry. See Sections 16.2 and 16.3.

**To answer "should I change the recording format?":** No, except for Section 12's sample-time alignment (recorder-side) and Section 16.2's sidecar caches (additive sidecar fields). A raw `.prec` field change follows `docs/dev/design-save-format-policy.md`: raise the format number, register the step, and keep reading every older recording.

**To answer "where do I detect frame discontinuities?":** Section 11 lists every type. Each is already represented in existing data (DAG events, taxonomy fields, checkpoints). The pipeline is a consumer of these signals, not a definer.

**To answer "how do I handle a new ghost type?":** If it has a continuous-reference anchor (like loops or surface mobile), it goes into Section 7 as a continuous-anchor entry and the pipeline treats it the same. If it's a new discontinuity type, it goes into Section 11.

**To answer "what is allowed to mutate state?":** Render-time computations are read-only against recordings and game state. The only mutations are to transient pipeline caches (Section 16.2) and to the rendered ghost mesh transforms. Hard rules are in Section 26.1.

**To answer "what data is recorded vs derived vs cached?":** Section 24. Four classes — raw recorded (immutable), annotation (append-only, on disk), derived cache (recomputable, optional on disk), session state (transient, in-memory only). Each byte the pipeline reads or writes belongs to exactly one class.

**To answer "what can I optimize after commit?":** Section 25. Biggest wins come when no live vessel exists alongside ghosts — the `ε` map becomes static and full render tracks can be precomputed as closed-form functions of UT. Per-distance-zone sample reduction (25.5) is the next-biggest. Cross-recording smoothing is explicitly forbidden (25.6).

**To answer "what must I never do?":** Section 26.4 has the forbidden-operations grep list. Section 26.1 has the 15 hard rules. Section 26.3 is the diagnostic checklist for debugging an artifact.

**To answer "I'm adding a new pipeline stage / changing the recorder / introducing a new annotation type":** Read Section 26.2 (Risk Surface by Pipeline Stage) for that stage's known failure modes before writing code. Each stage has a characteristic set of bugs.
