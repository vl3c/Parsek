# Design: Unified Trajectory & Map/TS Render Architecture

> **STATUS: CURRENT** — the single design for Parsek's trajectory/phase model and the map +
> Tracking-Station ghost render. It replaces the MAP and Tracking Station part of
> `parsek-ghost-trajectory-rendering-design.md` (that doc stays the authority for ghost placement in
> the flight scene) and the design body of `design-map-ts-render-tracer.md` (that doc's Appendix A
> stays the authority for the tracer). The `docs/dev/done/plans/maprender-*` and
> `map-ts-render-rewrite-phases.md` plans are history. **Scope this cycle:** map + Tracking-Station implementation; the model is
> designed to be flight-adoptable, with the flight 3D-mesh path as an explicit later phase (§17).
> Derived from a read-only research sweep, a code-fidelity + architecture review, and a
> gameplay-completeness review. The detailed phased **migration plan is a separate follow-up doc**;
> §16 is the outline.

> **Cutover status (2026-07-04): EXECUTED.** The section-16 migration ran to completion (PR stack
> #1208-#1226, then the post-sign-off flag flip `643affb0f` and the Phase 5a `b13c7dba4` / 5b
> `1f9727fe3` deletes). The typed `PhaseChain` spine is the UNCONDITIONAL decision source (the
> migration plan's transitional `MapRenderPhaseSpineDrive` flag was deleted at 5b); the legacy
> line-visibility cascade and the `tracedPathByPid` side-channel are deleted; the descent retire and
> the `rigid-seam-tangent-discontinuity` raise are live at the draw site. The per-phase as-built
> record, including the two executed re-scopes (5a: fenced legacy fallback for undriven populations
> plus the retained icon floor; 5b: the polyline Driver walk retained as the fenced single draw
> host), is `docs/dev/done/plans/map-ts-render-overhaul-migration.md`. Statements below written in the
> present tense about the pre-cutover pipeline carry dated notes where the cutover changed them.

> **Template map** (per `development-workflow.md` §3): Problem = §1 · Terminology = §2 · Mental
> Model = §3 · Scope = §4 · Data Model = §5–§7 · Behavior = §8 · Producers = §9 · SOI/moon-rich =
> §10 · Edge Cases = §11 · What Doesn't Change = §12 · Backward Compatibility = §13 · Diagnostic
> Logging + Parity Oracle = §14 · Test Plan = §15 · Migration outline = §16 · Deferred = §17.

---

## 1. Problem & motivation

Parsek renders the recorded trajectory of past missions as "ghost" overlays in the **flight map**,
the **Tracking Station**, and (separately) the **flight 3D scene**. The map/TS render path was
already rewritten once into a clean modular pipeline (`Parsek.MapRender`) and that rewrite is
**design-complete and cut over** — it is NOT greenfield. But three structural problems remain, and
they are what this design addresses:

> (Cutover 2026-07-04: the three problems below describe the PRE-overhaul state, kept as the design
> rationale; all three are resolved in the shipped architecture.)

1. **The cutover is incomplete — ownership is data, not control.** A pure *decision* pipeline
   (`ShadowRenderDriver → ChainAssembler → ChainSampler → GhostRenderDirector → treatments`) decides
   what every ghost should look like, but a *legacy draw* pipeline (`GhostOrbitLinePatch` ~1,443 LOC
   + the autonomous `GhostTrajectoryPolylineRenderer.Driver` + IMGUI markers) still paints the
   pixels. The two are joined only by per-pid side-channel dicts (`seedByPid`, `tracedPathByPid`,
   `drewNonOrbitalLegRecordings`, `ghostsWithSuppressedIcon`) read with a ±2-frame freshness
   tolerance (`SeedFreshnessFrames = 2`). The treatments' `Apply`/`StandDown` were nearly inert (B7 deleted them). This
   is the single biggest source of map-render bugs and the hardest thing to debug. (Of these four,
   `seedByPid` is the one structural *survivor* of the cutover — KSP owns the stock icon-drive site, so
   the MANAGED `StockConic` treatment must keep a per-frame seed hand-off, §4/§8; the other three are
   eliminated.)

2. **The render atom is inert — every load-bearing distinction is re-derived from geometry.** The
   atom is a `readonly struct RenderSegment` keyed by a 2-value `Treatment` enum, a **cosmetic**
   `SegmentKind` (10 declared, only `Transfer`/`Loiter`/`Surface` ever assigned), and a bare
   `string FrameBodyName`. Which *phase* a segment is, whether it is *recorded or synthetic*, which
   *reference frame* it lives in, and what *continuity* its seam needs are all re-computed from raw
   geometry at three sites or threaded as 5-argument boolean predicates
   (`ShadowRenderDriver.ShouldSkipReaimSegment`). Provenance is decided by **reference equality**
   (`ReferenceEquals(effective, recorded)`) plus a body-name re-match — brittle.

3. **The phase vocabulary is missing.** The user's mission model is a composition of named phases —
   ascent, departure/destination loiter, SOI departure/arrival, SOI-exit/entry holds, heliocentric
   transfer (planet→planet, heliocentric-park→planet, →station), descent/landing — joined by seams.
   None of these is a first-class object; "phase identity" is split across **four** non-authoritative
   vocabularies (render `SegmentKind`, `ReaimMissionPlan` fields, `DescentHeadPhase`, the recorder's
   `SegmentPhase`/`SplitEnvironmentClass`). And several phases the model demands have **no producer**:
   the cross-SOI continuous chain, the orbit↔landing re-stitch, nested-SOI (Jool) navigation, and
   heliocentric-object (station) rendezvous.

**Goal:** one composable OOP model — phases as first-class polymorphic objects that own their
provenance, frame, seam contract, and draw — that the map and Tracking Station consume through a
single owned pipeline (no side-channel), with the model **designed to be flight-adoptable later**.
Make the recorded-vs-synthetic boundary an explicit, typed decision rather than scattered geometry
re-derivation. Define every phase in the user's taxonomy (so the model is complete and Jool/station
have a home) while building only the highest-value missing producer (descent re-stitch) in v1.

---

## 2. Terminology

- **Ghost** — a rendered overlay of a past recording (one orbit icon + line, or one polyline + marker).
- **Recording / member** — a stored trajectory (`Recording`). A mission spans several recordings
  (launch → transfer → landing) sequenced by the span clock.
- **Span clock** — the time-axis machinery (`GhostPlaybackLogic`: `ResolveTrackingStationSampleUT`,
  `TryComputeSpanLoopUT`, `LoopUnit`/`LoopCut`/`CompressSpanUT`/`InsertHold`) that maps a live UT to
  an assembled-chain UT, handling looping, loiter compression, and hold insertion. **Already shared**
  by flight, KSC, TS, and map-presence — the proven cross-scene contract.
- **Treatment** — *how* a segment is drawn: `StockConic` (KSP's own orbit line + icon, seeded by us)
  vs `TracedPath` (our Vectrosity polyline) vs (new) `SuppressedMarker` (an IMGUI marker when there
  is no conic to seed).
- **Provenance** — *where the geometry came from*: recorded, finalize-time-predicted,
  playback-time-synthesized, or faithful-fallback.
- **Phase** — a named composable trajectory unit (ascent, transfer, descent, hold, …). The new
  first-class abstraction this design introduces.
- **Seam / stitch** — the join between two adjacent phases, carrying a continuity contract (G0/G1).
- **Faithful** — replaying recorded geometry exactly (no re-aim). **Re-aimed** — a looped window
  whose heliocentric leg is re-solved to hit the moved target.
- **Fail-closed-to-faithful** — when a synthetic producer is unsupported, fall back to exact recorded
  replay rather than render a broken/synthetic guess.
- **MANAGED vs OWNED treatment** — OWNED = the treatment draws the pixels itself (TracedPath, marker).
  MANAGED = KSP draws (the stock orbit icon/line) and the treatment can only *seed/re-assert* state
  every frame (StockConic) because KSP re-propagates it at the live clock.

---

## 3. Mental model — the layered architecture

The design is a strict top-down layering. Each layer depends only on the ones below it. The existing
proven kernels (`OrbitSegment`, the span clock, the `Reaim/*` solvers, `OrbitArcSampler`,
`ChainAssembler`'s orbit-vs-polyline decision) are **kept and become the implementation** of the new
types — this is a re-typing and consolidation, not a rewrite.

```
LAYER 0 — PRIMITIVES (pure, Unity-free, KSP-API-free where possible)
  ITrajectorySample            split the frame-overloaded TrajectoryPoint into typed views
  SegmentProvenance (NEW enum) Recorded | FinalizedPredicted | Synthesized | FaithfulFallback
  AnchorFrame (NEW union)      Body | ParentGeneratedConic | LiveVessel | RecordedAnchor
  ReferenceFrame, SegmentEnvironment   (EXIST — reused)

LAYER 1 — TYPED SEGMENT VIEW  (in-memory typed read-view over the EXISTING substrate)
  OrbitalState (= OrbitSegment, reused)   the universal Keplerian currency
  ITrackSegmentView                        a typed read-view over TrackSection's 3 nullable lists
  IPlaybackTrajectory (EXISTS, reused)     the ~10-field playback slice of the Recording god-object
  --- NOTE: the persisted substrate (Recording / TrackSection / OrbitSegment structs) is NOT
      retyped here. See §4 (substrate out of scope) and §13.

LAYER 2 — PHASE  (the named composable unit — the heart of this design)
  TrajectoryPhase (abstract) -> Ascent | DepartureLoiter | SoiDeparture | HeliocentricTransfer
                              | SoiArrival | ArrivalLoiter | Descent | Surface | Hold
  PhaseSeam (NEW)             SeamKind + ContinuityOrder(G0/G1) + SoiCrossing? + onCamera
  a phase OWNS: its provenance, its anchor frame, its treatment choice, its seam contracts

LAYER 3 — COMPOSITES
  PhaseChain        (= GhostRenderChain++)  ordered phases for ONE (member, cycle-instance)
  MissionComposite  (NEW — DEFINED in full; v1 builds only the minimal cross-member stitcher)
                    owns CROSS-MEMBER seams (descent re-stitch, launch-rotation)
  NestedSoiSubtree  (NEW — DEFINED; v1 fail-closed)  moon-rich Jool body tree

LAYER 4 — ONE OWNED ENGINE + PER-SCENE ADAPTERS
  PlaybackResolver  (= ShadowRenderDriver, renamed)   resolve -> assemble -> sample -> decide
  GhostRenderDirector (EXISTS, reused)                 the single decision owner
  IPhaseTreatment    StockConic(MANAGED) | TracedPath(OWNED) | SuppressedMarker(OWNED)
  ISceneAdapter      MapViewScene | TrackingStationScene | (later) FlightMeshSceneAdapter
                     scene.Apply(intent) replaces the legacy Harmony-patch side-channel
```

**The one structural move that matters:** LAYER 2 makes the phase a first-class polymorphic object
(the GMAT "command-owns-behavior" pattern) that owns its provenance/frame/seam/draw, replacing the
`Treatment` enum + assembler `if/else` + director `switch` + 5-boolean predicates + reference-equality
provenance. Adding a new phase or treatment becomes one new subclass, not a five-site edit.

---

## 4. Scope (v1) — what we build vs define

> **Non-negotiable v1 acceptance criteria (gate every migration step, §16):**
> 1. **Do not regress anything that already works.** The §16 migration is parity-gated and reversible —
>    no working draw surface is deleted until the §14 parity oracle is green on it; §12 lists the
>    must-not-regress invariants.
> 2. **Full logging coverage through `MapRenderTrace`** (§14) — every new phase / treatment / seam /
>    provenance / anchor-resolve / lifecycle / retire / fail-closed event integrates with the existing
>    tracer's Tier-A/B/C model. If it isn't logged, it isn't done.
> 3. **Full test coverage** (§15) — every new pure method gets an xUnit test; everything runtime-only
>    gets an in-game test. A step is not complete until both are green.

| Area | Decision | Rationale |
|---|---|---|
| **Scenes** | **Map + Tracking Station only.** Flight 3D-mesh untouched; model designed flight-adoptable. | Map+TS already share the pure pipeline; flight is a different world (live GameObject in floating-origin space) with its own placement code (`docs/parsek-ghost-trajectory-rendering-design.md`). |
| **Cutover** | **Full collapse of OWNED surfaces.** TracedPath polyline + IMGUI markers + the 430-line line-visibility cascade become thin `scene.Apply(intent)` shims; delete `tracedPathByPid` + `drewNonOrbitalLegRecordings`. **StockConic stays permanently MANAGED**: keep `seedByPid` (re-homed as the re-assert channel) and `ghostsWithSuppressedIcon` (re-homed as the `SuppressedMarker` tier). (Cutover 2026-07-04: executed with one re-scope - `tracedPathByPid` was deleted at 5b, but `drewNonOrbitalLegRecordings` was RETAINED as the actual-draw ownership signal per the 8e S3b re-scope, and the autonomous Driver walk survives as the FENCED single draw host for populations the spine does not yet model.) | KSP re-propagates the stock icon at the live clock every FixedUpdate; the per-frame re-seed is structurally unavoidable. "Full collapse" applies to surfaces Parsek itself draws. |
| **Phase model** | **Polymorphic `TrajectoryPhase` hierarchy.** Replaces the struct+enum+switch+predicates. **No object pooling in v1.** | Chains are cached by `BuildChainSignature` (not rebuilt per frame), so phase-object allocation is an amortized chain-build cost, not a frame-loop cost. Add pooling only if a profile shows chain churn. |
| **Substrate** | **Out of scope.** Keep `Recording` / `TrackSection` / `OrbitSegment` / `TrajectoryPoint` as-is. | Their struct value-copy semantics are load-bearing for `RecordingOptimizer.SplitAtUT` and the Re-Fly `RecordingTreeSplitter` rollback. The phase layer reads them via a typed *view*; no retype needed. God-object split is a separate later effort. |
| **Descent re-stitch** | **v1 BUILD.** First-class `Descent` phase + a **minimal cross-member seam-stitcher** for the G1 orbit↔landing join. Full `MissionComposite` is *defined* in the model; only the minimal stitcher is *built*. | Highest-value visible fix (every landing). The seam is cross-member; the minimal stitcher is the smallest owner that makes it buildable, absorbable by the future `MissionComposite`. |
| **Cross-SOI ~62° kink** | **Define-only, no v1 fix.** Define `SoiCrossing`; render current `FlexibleSoi` behavior. | No bad bugs observed in current state; out of scope for this overhaul. The real whole-patched-conic-chain synthesis is a separate test-gated effort (built+reverted #1169–#1171; needs a clean direct no-park no-moon Kerbin→Duna validatable recording first). |
| **Nested-SOI / Jool** | **Define `NestedSoiSubtree`; v1 fail-closed-to-faithful.** | Recorded Jool tours already render faithfully; the only thing fail-closed disables is synthetic moon-to-moon re-aim, which doesn't exist. Generalize the 1-hop and 8-patch caps later. |
| **Station rendezvous** | **Define the moving-target phase; v1 fail-closed-to-faithful.** | Least-supported phase; the classifier requires a body target. Recorded approaches render faithfully; build the synthetic moving-target producer later. |

**Also built in v1 (not a row above):** the heliocentric-park→planet re-aim variant (§6) — a shipped
distinct producer (master-list item #10), not deferred. **Deferred known gap:** single-recording re-aim
*ascent re-time* — the `AscentPhase` class exists but its producer fail-opens (§11), so item #1 (ascent)
is not rendered for the single-recording re-aim path in v1.

---

## 5. Layer 0 — primitives & the recorded-vs-synthetic types

### 5.1 `SegmentProvenance` (NEW enum) — collapses the overloaded `isPredicted`

`OrbitSegment.isPredicted` is overloaded today (re-aim synthetic = `false`; recorded-extrapolated
tail = `true`). Replace the *render-view* provenance signal with an explicit enum (the persisted
struct is unchanged — see §13):

```
enum SegmentProvenance {
  Recorded,            // exact recorded geometry, immutable
  FinalizedPredicted,  // predicted-tail written ONCE at scene exit, then immutable
  Synthesized,         // re-aim / re-time / re-rotate, IN-MEMORY ONLY, never persisted
  FaithfulFallback     // a producer was unsupported -> we chose exact recorded replay
}
```

`Synthesized` is a **derived, in-memory-only** flag. It must never reach disk (§13). Provenance is
set **by the producer** that emits the phase (not re-derived by reference equality downstream).

### 5.2 `AnchorFrame` (NEW discriminated union) — kills the body-name string

`RenderSegment.FrameBodyName` is a bare string and the only render-layer notion of "which frame."
The depot-double / dock-renders-absolute bug exists because a string can't say "anchored to a *live
vessel* that is the same craft as a recorded anchor." Replace with:

```
abstract AnchorFrame
  BodyAnchor(string bodyName)                      // the v1 common case
  ParentAnchoredChild(RecordingId parentId)        // controlled-decoupled lander/probe (IsDebris=false)
  ParentGeneratedConicAnchor(PhaseId parentConic)  // moon riding a generated Jool-centric arc
  LiveVesselAnchor(Guid launchGuid)                // rendezvous / docking to a live same-craft vessel
  RecordedAnchorTrajectory(RecordingId anchorId)   // non-loop relative sections
```

v1 implements `BodyAnchor` + `ParentAnchoredChild` + (for fail-closed station/Jool) the *type* of the
others. Resolution contracts that must be honored (from the CLAUDE.md parent-anchored / Relative-anchor
invariants):

- **`ParentAnchoredChild`** (the controlled-decoupled lander/probe — `IsDebris = false`,
  `ParentAnchorRecordingId != null`; it passes the `IsDebris` gate and *does* render): the faithful phase
  reads `TrackSection.bodyFixedFrames` as the **PRIMARY** surface (`AbsoluteSample`: degrees lat/lon/alt +
  `srfRelRotation`) and `frames` (anchor-local metres) as the **SECONDARY/fallback** for loop-anchored
  chains. Body-fixed primary requires **≥2 samples** and a playback UT **inside the `bodyFixedFrames`
  endpoint range**; an out-of-range UT must **RETIRE** the ghost — never clamp to a stale child offset.
- **`RecordedAnchorTrajectory` under loop / re-aim:** the contract splits — a **non-loop** Relative
  section resolves through the recorded anchor trajectory (`TrackSection.anchorRecordingId`), while a
  **loop** Relative section with the old live-vessel anchor (`Recording.LoopAnchorVesselId`, set by no
  player action today) stays on the live-PID contract. When a
  re-aimed/looped mission shifts the anchor recording's UT out from under a dependent member, the member
  **fails closed to faithful** (rendezvous/station-approach re-fly needs Relative on — do not blanket
  disable it).
- **`LiveVesselAnchor`** resolution reuses the existing guid-gated docking patch (this is the dock-anchor
  / depot-double fix *and* the general live-vs-recorded same-craft dedup — see §11.2).
- **`BodyAnchor` failure** (a missing/renamed modded body name) fails closed (`SuppressedMarker` or hide),
  never NRE; never-visited stock bodies resolve normally.

### 5.3 `ITrajectorySample` — split the frame-overloaded `TrajectoryPoint`

`TrajectoryPoint.latitude/longitude/altitude` mean **degrees** in Absolute frames but **metres along
the anchor's local axes** in Relative frames, with no discriminator on the struct — the documented
"ghost inside the planet" trap. The persisted struct stays as-is (§13); the *typed view* the phase
layer reads is discriminated:

```
interface ITrajectorySample { double Ut; ReferenceFrame Frame; }
  AbsoluteSample  : lat/lon/alt are degrees; resolves via body.GetWorldSurfacePosition
  RelativeSample  : x/y/z are metres on the anchor's local axes; resolves via ApplyRelativeLocalOffset
  OrbitalState (= OrbitSegment)  the Keplerian currency
```

The view is produced once, at chain-assembly time, by resolving `TrackSection.referenceFrame` — so no
downstream reader can mis-read a Relative sample as lat/lon. For a `ParentAnchoredChild` member (§5.2),
the view also routes the dual surface: `bodyFixedFrames` → `AbsoluteSample` (primary), `frames` →
`RelativeSample` (secondary), with the ≥2-sample and in-range checks applied at this layer so an
out-of-range UT produces *no sample* (→ retire) rather than a clamped one.

---

## 6. Layer 2 — the `TrajectoryPhase` hierarchy

A phase is a polymorphic object owning a contiguous run of trajectory with one provenance, one anchor
frame, one treatment, and its seam contracts.

```
abstract class TrajectoryPhase {
  PhaseId           Id;                 // stable RUNTIME render-layer identity (NOT the persisted
                                        // Mission.ExcludedIntervalKeys / <head>/segN selection keys,
                                        // which remain a composition-layer persistence concern, §4)
  PhaseKind         Kind;               // Ascent | DepartureLoiter | SoiDeparture | ...
  SegmentProvenance Provenance;
  AnchorFrame       Anchor;
  double            StartUt, EndUt;     // assembled-chain clock
  PhaseSeam         LeadingSeam, TrailingSeam;

  abstract Treatment ResolveTreatment(); // was ChainAssembler's orbit-vs-polyline if/else
  abstract IEnumerable<RenderSegment> Emit(SampleContext ctx); // the geometry it contributes
  abstract bool CoversUt(double ut);
}
```

Concrete phases (each maps to existing code that becomes its implementation):

| Phase class | Treatment | Provenance (typical) | Implemented by (existing code reused) |
|---|---|---|---|
| `AscentPhase` | TracedPath | Recorded | `ChainAssembler.AppendTracedRuns/FlushRun` (single-recording re-aim ascent re-time is a **deferred known gap** — class present, producer fail-open; see §11) |
| `DepartureLoiterPhase` | StockConic | Recorded; **Synthesized** for heliocentric-park→planet (s15) | role-blind conic emit (departure-vs-arrival split is NEW, from `EnvironmentToPhase`); loiter cut via `ReaimLoiterCompressor`; **park-departure** LAN-re-phased via `RotateLanForParkRephase`, stamped by `DecideDepartureAnchor` |
| `SoiDeparturePhase` | StockConic/TracedPath | Recorded or Synthesized | `ReaimClassifier.RecordedSoiExitUT` |
| `HeliocentricTransferPhase` | StockConic | **Synthesized** (re-aim) or Recorded (faithful) | `ReaimSegmentAssembler.ReplaceHeliocentricLeg` + `UvLambert` |
| `SoiArrivalPhase` | StockConic/TracedPath | Recorded or Synthesized | `ReaimClassifier.ArrivalLeg`; intra-arc moon split |
| `ArrivalLoiterPhase` | StockConic | Recorded | same role-blind conic emit (departure-vs-arrival split is NEW, from `EnvironmentToPhase`); `DestinationLoiterTrim` |
| `DescentPhase` | TracedPath | Recorded | `DescentTrigger.*` (**v1: + cross-member stitcher, §9.1**) |
| `SurfacePhase` | TracedPath | Recorded | traced runs below surface |
| `HoldPhase` | (none — visible "parked" identity) | n/a (clock insertion) | `ArrivalHoldPlanner` / launch-hold; **promoted to a named phase** |

**`HoldPhase`** is promoted from the current invisible `InInteriorGap` clock insertion to a first-class
named phase, so "parked at the SOI boundary / arrival hold" has a real identity for debugging and
composition. It renders quietly (held prior intent), but it exists in the chain.

**Heliocentric-park → planet (the s15 case)** is a distinct shipped producer (master-list item #10),
**not** deferred: it is a `DepartureLoiterPhase` carrying `Provenance = Synthesized` — the recorded park
copy LAN-re-phased via `ReaimSegmentAssembler.RotateLanForParkRephase` and stamped by
`DecideDepartureAnchor` (admissibility-gated to near-circular co-orbital parks; fails closed on
non-equatorial) — whose `TrailingSeam` joins a `HeliocentricTransferPhase`. Built in v1.

**`SegmentKind` is retired.** The legacy 10-value cosmetic enum (`Eject`/`Approach`/`ArrivalOrbit`/
`Landing` etc. were never assigned; only `Transfer`/`Loiter`/`Surface` were) is subsumed by `PhaseKind`
(`Eject`→`SoiDeparture`, `Approach`/`ArrivalOrbit`→`SoiArrival`, `Landing`→`Descent`, …). `RenderSegment`
keeps only its geometry payload (treatment + UTs + frame + conic), so no fifth phase vocabulary survives
the overhaul.

**A faithful (non-re-aim) mission's leaf phase identity** does NOT come from the re-aim plan — it comes
from `SegmentPhaseClassifier.EnvironmentToPhase` + `Recording.SegmentPhase` +
`RecordingOptimizer.SplitEnvironmentClass`. The phase factory must read those for faithful members and
the `ReaimMissionPlan` only for re-aimed members. (This was under-stated in the dossier's model;
called out by the critique.)

### 6.1 `PhaseSeam` (NEW) — the stitch with a continuity order

```
class PhaseSeam {
  SeamKind        Kind;              // Rigid | FlexibleSoi | SwitchContinuation  (Rigid/FlexibleSoi EXIST)
  ContinuityOrder Continuity;        // G0 (position) | G1 (position + tangent)   (NEW)
  SoiCrossing?    Crossing;          // non-null at a body change (NEW, §10)
  bool            OnCamera;          // does it ever render in view?
}
```

- `Rigid + G1` = ascent↔orbit and **orbit↔landing (descent re-stitch)** — numerically enforced (a
  tangent mismatch raises a new reconciler anomaly `rigid-seam-tangent-discontinuity`). **v1 scope:** the
  ascent↔orbit seam is enforced only WITHIN a member (the chain-decomposed faithful case); the
  CROSS-member launch-rotation variant is the deferred `MissionComposite` responsibility (§17). The
  orbit↔landing seam is the ONE cross-member seam built in v1 (the minimal stitcher, §9.1).
- `FlexibleSoi + G0` = the two recorded↔synthetic SOI boundaries (the kink lives here; tolerated in v1).
- `SwitchContinuation + G0` = the **vessel-switch continuation** member boundary
  (`VesselSwitchContinuation`: mothership→lander, Fly/Switch-To) — an **accepted coverage-handoff**,
  *not* a position-match (vessel B's first sample need not meet vessel A's terminal). Like
  launch-rotation it is **not a built geometric seam in v1**: members render as independent span-clock-
  sequenced chains; the enforced cross-member version is deferred to `MissionComposite` (§17).

---

## 7. The recorded-vs-synthetic decision rule (explicit)

> **A phase replays RECORDED geometry unless it is the heliocentric / inter-moon transfer leg AND a
> re-aim window solve succeeds** (→ `Synthesized`, in-memory only). **Finalize-time predicted tails**
> are recorded-once-then-immutable (`FinalizedPredicted`). **Clock transforms** (loop / loiter / hold /
> descent-anchor) never mutate recorded DATA — but **per-window in-memory COPIES may be rotated or
> re-timed** (LAN re-phase, capture re-time, body-fixed derotation). The `Synthesized` flag is derived
> in-memory and never persisted. When a producer is unsupported, the phase is `FaithfulFallback`.

Two refinements the critique forced in:

1. The rule is **not** purely "clock never touches geometry": LAN re-phase and capture re-time change
   the **orientation/epoch** of recorded *copies*. The invariant is narrower — *recorded source structs
   are copied-then-transformed, never mutated in place, and copies are never written back to disk.*
2. Provenance is decided **per phase by the producer**, not per member/per window by a downstream
   5-boolean predicate. One member can contain a `Synthesized` transfer phase and a `Recorded` arrival
   phase. The factory stamps provenance at emit time; nothing downstream re-derives it.

The three immutability clauses, enforced by construction (not discipline):
(a) recorded structs are copied before any transform; (b) first play is exact-UT (window 0 = recorded
span, the re-aim schedule floors `PhaseAnchorUT` past `spanEndUT`); (c) no code path from a
`Synthesized` phase to disk.

---

## 8. Behavior — the per-frame flow

Per ghost, per frame, in one owned pipeline (no side-channel):

```
PlaybackResolver.RunFrame(ghost):                       (= ShadowRenderDriver.RunFrame, renamed)
  traj      = ResolveTrajectory(ghost)                  // faithful or ReaimedTrajectory
  chain     = GetOrBuildPhaseChain(traj, signature)     // CACHED by BuildChainSignature (+ |w{window}:{plan digest})
              -> PhaseFactory builds TrajectoryPhase[] from env-class (faithful) or ReaimMissionPlan
  sampleUt  = ChainSampler.Sample(chain, liveUt)        // span clock: ResolveTrackingStationSampleUT
  intent    = GhostRenderDirector.Decide(sample, prior) // 3-case switch: InSegment | InteriorGap | Outside
  scene.Apply(intent)                                   // <-- OWNED: replaces the legacy patch reads
```

`ISceneAdapter.Apply(GhostRenderIntent)` is the cutover's payoff. Per treatment:

- **`TracedPath` (OWNED):** the adapter draws the Vectrosity polyline directly (the `onPreCull` host
  stays the sanctioned shared draw site). No `tracedPathByPid` dict.
- **`SuppressedMarker` (OWNED):** the adapter draws the IMGUI marker. This is the promoted
  `ghostsWithSuppressedIcon` floor: the permanent fallback. Since map icons step 9 a no-conic ghost
  (below-atmosphere descent, off-arc/window-clamp, no-bounds loiter/ending) keeps its stock icon, and
  this marker shows only in a frame with no placement (Appendix A). Kept, re-homed, not deleted.
- **`StockConic` (MANAGED):** the adapter re-asserts the seed each frame via `SeedAndDriveLive`
  (epoch-bake) so KSP's live-clock icon re-propagation lands on the loop-shifted orbit. **`seedByPid`
  is KEPT — and so is its consume side:** the `GhostOrbitLinePatch` prefix still reads
  `TryGetFreshStockConicSeed(pid, Time.frameCount)` with the ±`SeedFreshnessFrames = 2` tolerance
  (`GhostOrbitLinePatch.cs:396`), because KSP — not Parsek — owns the icon-drive site, so the patch
  prefix is the only interception point. The cutover **renames** this read into the documented
  MANAGED-treatment contract; it does **not** remove it, and the ±2-frame freshness coupling persists.
  Both stamps outlive their frame by that tolerance and the readers ask for the traced one first, so
  a conic decision also removes the ghost's traced stamp (`ShadowRenderDriver.StampIntent`): in the frame a
  burn ends, the stale one left the ghost with no line and no icon (todo GHOST-ICON-OUT-ONE-FRAME-AT-BURN-END).
  The icon is on the orbit from its first frame, the stock line only when it will last: a line that was
  off and whose conic ends within 8 frames at the clock's step stays off (line rule `held-short-piece`,
  `GhostIconPlacement.IsConicTooShortToLight`) and Parsek's own line draws the arc
  (todo MAP-LINE-FLASH-ON-A-SHORT-ORBIT-PIECE). It holds only where the forward pass queued that arc this
  frame (`IsCurrentArcQueuedOnFrame`): inside a stay orbit the ellipse is the stock line's, so it is lit.
  A line already lit is never taken off by this rule.
  "Full collapse" applies only to the OWNED surfaces (TracedPath, markers), which lose their
  side-channels entirely.

The legacy `GhostOrbitLinePatch` Prefix/Postfix shrink to: (a) the StockConic icon-drive seed apply,
and (b) nothing else — the ~430-line line-visibility cascade and the autonomous polyline Driver's
ownership logic move into `DescentPhase`/`HeliocentricTransferPhase`/the director and are deleted.

(Cutover 2026-07-04: done. The cascade was deleted at Phase 5a, keeping a fenced legacy fallback for
populations the spine does not drive plus the retained icon floor; the ownership logic and the
side-channel died at 5b. The Driver WALK itself was retained as the fenced single draw host for
proto-less pid-0 recordings, Driver-direct StockConic bridge legs, the boundary-overlap secondary,
and the forward legs/arcs/bridges; its deorbit clock is consumed through
`CrossMemberSeamStitcher`.)

---

## 9. Producers — v1 build targets

### 9.1 Descent re-stitch (v1 BUILD) — the minimal cross-member stitcher

**Problem:** deorbit legs live in the **transfer** member; the landing lives in the **descent** member
(`DescentTrigger.TryComputeTransferDeorbitHead`, `DescentTrigger.cs:265-302`). The deorbit-tail legs
are already head-gated/re-anchored inside the transfer member today (`ResolveTransferLegHeadUT`, exposed
only during the `Loiter` phase), but they own no first-class `Descent`/seam phase — and the per-member
`PhaseChain` cannot see across members, so the G1 orbit↔landing seam has no owner.

**v1 design:** a focused `CrossMemberSeamStitcher` (the minimal slice of the future `MissionComposite`).
It must absorb BOTH the existing clock logic AND add the geometry seam:
- Input: the transfer member's terminal `SoiArrivalPhase`/deorbit run + the descent member's leading
  `DescentPhase`.
- **Re-home the existing UT-domain join** (the hard part, already shipped, today scattered in
  `DescentTrigger`): the swept deorbit head = `recordedDeorbitUT + (currentUT - triggerUT)`, the
  `captureShift` phase-alignment that lands the body-fixed descent on the parking orbit at the same
  rotation phase, and the per-leg head-gate (`ResolveTransferLegHeadUT`). This is what actually makes
  the deorbit legs sweep to the seam on the loop clock — it is what gives the seam an owner.
- **Add the G1 continuity assertion on top:** a numerical **tangent match** — the capture orbit's
  velocity direction at SOI/atmosphere entry matched to the recorded descent's first-sample tangent —
  over one `PhaseSeam { Rigid, G1, OnCamera=true }`. A tangent discontinuity beyond tolerance raises
  `rigid-seam-tangent-discontinuity`. (Cutover 2026-07-04: the raise is live at the owned descent
  draw site, `Driver.EvaluateDescentSeamTangents`, tracing-gated, once-per-onset.)
- It promotes the deorbit arc into a visible first-class phase (no longer hidden in the transfer member).
- It is designed as a standalone owner that the full `MissionComposite` (§17) absorbs unchanged.

So v1 takes ownership of the existing `captureShift`/swept-head clock logic, not just a new tangent
check — that re-homing is the cross-member work this decision budgets for. **Ordering:** the
swept-deorbit-head UT join must compose AFTER the arrival-hold + destination-loiter-trim span-clock remap
(periodicity Phase 3b/4), not before, so the deorbit alignment is neither double-applied nor bypassed.

**Not in v1:** the full `MissionComposite` (launch-rotation cross-member seam, mission-wide composite
ownership). Defined in the model; built later.

### 9.2 Define-only producers (v1 fail-closed-to-faithful)

- **`SoiCrossing` / cross-SOI kink** — defined (§10), rendered as today's `FlexibleSoi` G0 seam. No
  geometry fix. The whole-patched-conic-chain synthesis is a separate test-gated effort.
- **`NestedSoiSubtree` / Jool** — defined (§10). Recorded Jool tours render faithfully; no synthetic
  moon-to-moon re-aim (`ReaimClassifier` single-hop guard and 8-patch cap stay).
- **Station rendezvous** — the moving-target phase is defined: a `HeliocentricTransferPhase` whose
  arrival `AnchorFrame` is `LiveVesselAnchor` (a moving vessel, not a body center), joined by a
  `PhaseSeam { FlexibleSoi, G0 }` to an arrival-side **`HoldPhase`** that hosts the station-period hold
  (`ArrivalHoldPlanner`'s station-period branch — *not* an `ArrivalLoiterPhase`, since there is no body
  to loiter around). v1: recorded approaches render faithfully; the classifier returns unsupported (a
  free heliocentric station fails the direct-child-of-common-ancestor test) → `FaithfulFallback`. The
  synthetic moving-target producer is deferred.

---

## 10. SOI / moon-rich (Jool) model

`SoiCrossing` unifies the ≥4 places a body change is re-derived today (`GhostOrbitBodyChanged`,
`MapRenderProbe.bodyChanged`, the `lastLineToggleBody` blink guard, `SeamBetween`'s string compare):

```
class SoiCrossing {
  string fromBody, toBody;
  double crossingUt, soiRadius;
  StateVector exitState, entryState;   // for future continuity work; v1 records but doesn't enforce
}
```

`NestedSoiSubtree` models a moon-rich body as a tree (Jool → {Laythe, Vall, Tylo, …} → sub-SOIs).
`IBodyInfo.ReferenceBodyName` already gives the parent chain; `UvLambert` is body-agnostic (μ is a
parameter), so a future recursive per-leg solver reuses the existing pure kernels. v1 **defines** the
type and renders recorded tours faithfully; the recursive synthetic producer + a joint
configuration-period alignment are deferred. The `FrameBodyName`→`AnchorFrame` widening
(`ParentGeneratedConicAnchor`) is what lets a moon-to-moon child ride a Jool-centric generated arc once
the producer exists.

---

## 11. Edge cases & gameplay situations

This section enumerates the situations a real KSP playthrough produces and how the model handles each.
The model documents the render *mechanism* (§3–§9); this section pins it to the *situations* so the
coverage is demonstrable. Legend in §11.6: **covered** / **partial** / **gap→addressed-here** /
**out-of-scope-ok**.

### 11.1 Vessel topology & lifecycle (couple / decouple / retire)

The render model sees a mission as N member chains sequenced by the span clock; topology events are
*where members begin and end*. The cross-member geometric seam is owned only for descent in v1 (§9.1);
the others are sequenced by the span clock and the existing presence lifecycle.

- **Debris / breakup pieces (`IsDebris = true`) are excluded from the render pipeline entirely.** The
  `GhostMapPresence` `IsDebris` early-returns keep booster /
  breakup ghosts out of map/TS presence; the `PhaseFactory`/`PlaybackResolver` is **never invoked** for
  them. This is a preserved invariant — the new pipeline must keep skipping `IsDebris`, not synthesize a
  chain.
- **Controlled-decoupled child** (a lander/probe off a decoupler: `IsDebris = false`,
  `ParentAnchorRecordingId != null`) **does** enter the pipeline and is a first-class parent-anchored
  member — see the `AnchorFrame.ParentAnchoredChild` routing in §5.2 (`bodyFixedFrames` primary,
  `frames` secondary, ≥2-sample minimum, out-of-range → **retire**, never clamp).
- **Dock / board merge** (two live vessels → one at `dockUT`): the absorbed-side member chain **retires**
  at `dockUT` and the merged-child chain begins (a make-before-break *member* swap). v1 renders this via
  the span-clock member sequencing + the presence lifecycle; the unified *docked-stretch* presence
  across two trees is deferred (§17 cross-tree dock).
- **The first instant of a piece:** a recording starts at its branch point and its first sample follows a
  physics tick or more later. A traced first phase at most 0.5 s ahead owns that gap
  (`ChainSampler.TrySampleTracedLeadIn`): there is no prior intent to hold, and a hidden one would leave the
  ghost to the stock line of its end orbit for those frames (todo MAP-LINE-FLASH-AT-A-DOCK).
- **Undock / EVA split** (one vessel → N at `splitUT`): the parent chain ends, each child begins a
  faithful member chain at `splitUT`. EVA is the same seam (a kerbal becomes its own vessel, rendered as
  a faithful `TracedPath`/`SuppressedMarker` member). Claw grab/release is the generic couple/decouple
  seam, not docking-port-specific.
- **Terminal / destructive retire (mid-window):** a member whose recorded trajectory ends in
  crash/impact/explosion **mid-window** resolves to `Coverage = OutsideWindow → Hidden`, **not**
  `InInteriorGap` hold. The retire trigger is recorded end-of-data / `TerminalKindClassifier`, not
  `WindowEndUT`. This closes the documented "sub-surface ghost not retiring" bug class. (See §12 for the
  preserved `IsTerminalStateEligibleForMapPresence` gate that keeps Destroyed/Recovered out of presence.)
  (Cutover 2026-07-04: shipped and live at the pixels since the 5a/5b deletes; pinned by
  `DescentEndToEndSpineInGameTest` and `DescentReStitchInGameTest`.)

### 11.2 Navigation, session & scene

- **Active-vessel switch** (Fly from TS/KSC via `StockActionIntentMarker`, Map Switch-To, in-bubble
  `[`/`]`): the ghost matching the newly-active live vessel's **launch identity** drops, guid-gated via
  `VesselLaunchIdentity` (`persistentId` is craft-baked, not launch-unique), and the ghost for the vessel
  switched away from re-appears. `BuildChainSignature` / the chain cache invalidate on active-vessel
  change. The `RemoveAllGhostVesselsBeforeStockFly` teardown-before-Fly is preserved (§12).
- **Re-Fly / Rewind-to-Separation / supersede:** the render layer is deliberately **`[ERS-exempt]`
  physical-visibility** — it walks `RecordingStore.CommittedRecordings` raw; supersede/ERS/ELS
  *effectiveness* is enforced **upstream** by the `GhostMapPresence` ProtoVessel lifecycle (a superseded
  recording loses its ProtoVessel, so the per-ghost driver never runs). `BuildChainSignature` (incl.
  `OrbitSegments.Count`/`Points.Count`) invalidates on a re-fly split; a mid-merge `MergeJournal` crash
  must leave no orphan ghost ProtoVessel.
- **Clock readiness (cold-load / quickload):** the `PlaybackResolver` **defers render when
  `liveUT <= 0`** (cold `OnLoad` / pre-time-init — the Planetarium UT=0 trap) rather than sampling the
  span clock at UT=0, mirroring `LedgerOrchestrator.IsCurrentUtReadyForCutoff`; otherwise a degenerate TS
  ghost would place on the first cold-load frames (TS presence is stock-automatic the moment a
  ProtoVessel exists). A **quickload mid-gap** cold-starts the Director cleanly with no stale prior intent
  (resolve `InSegment` if covered, else hide).
- **Scene transitions** (FLIGHT↔MAP toggle, FLIGHT→TS→FLIGHT, →KSC, →EDITOR, →MAIN-MENU): a cold-start
  mid-segment must **not** one-frame-blank (model the proto re-seed settle); **flight-map↔TS render
  parity** is a v1 requirement (carried forward from the superseded doc). The proto-vessel
  re-seed-latency vs make-before-break atomicity question is carried to §17.
- **Camera focus / watch-mode / set-as-target on a ghost** across a treatment swap: the ghost keeps the
  same map vessel for its whole life (Appendix A, "What the player sees"), so focus and target survive
  the swap.

### 11.3 Composition & playback

- **Overlap (N simultaneous copies of one looping mission):** map and TS have one ghost ProtoVessel per
  live copy (`GhostMapPresence.overlapInstanceVessels`, keyed by committed index and launch cycle), so N
  icons match the N flight meshes. Each copy has its own clock: the driver samples it at its own cycle's
  recorded instant (`TryResolveOverlapCopySampleUT`: live UT minus the copy's registered loop shift, or
  the schedule that created it), and the sweep re-seeds its applied orbit when it flies into the next
  recorded segment (`RefreshOverlapCopyOrbit`). The span clock
  (`GhostPlaybackLogic.ResolveTrackingStationSampleUT`) has ONE head per recording: it drives the
  recording's one map vessel and the one shared polyline, never a copy. A copy whose clock does not
  resolve is drawn hidden, not at the head. The drawn-leg set is per recording, so it hides a copy's own
  icon and line only while that copy is itself on a traced leg. Such a copy has a plain marker instead, in
  both scenes: on the shared line while the line is drawn at the copy's instant, else at the copy's own
  recorded place, the position its flight ghost has (`DecideOverlapCopyMarkerPlace`). A copy with no map
  vessel (a climb has no orbit) is marked the same way, except where it is hidden on purpose
  (`MayMarkOverlapCopyOffLine`). A copy is drawn on the recorded segments,
  never on a re-aim window's (that window is the primary cycle's; self-overlapping units are not re-aimed,
  and the boundary-overlap secondary is the next launch, an older launch of a falling member an
  earlier one: `GhostMapPresence.OlderLaunches.cs` keeps one copy for each launch still on its predicted
  tail after the next has left, on a unit whose cycles are not uniform. It is sampled at that launch's own
  fall clock, on that launch's own orbits (`ResolveCopyWindowSegments`), and turned with the body by that
  launch's own offset, `GhostPlaybackLogic.AskTheLaunchDrawn`). `PhaseChain.InstanceKey` stays unused.
- **v1 cross-member story (concrete):** a looped multi-member mission renders as **N independent
  `PhaseChain`s sequenced by the span clock**; the **only** cross-member geometric seam built in v1 is
  descent re-stitch (§9.1). Launch-rotation, switch-continuation, and SOI-straddle ride the existing
  span-clock launch-hold / `FlexibleSoi`; `MissionComposite` is deferred (§17).
- **BG-on-rails member:** a background on-rails recording emits **no env-classified `TrackSection`s**
  (orbit-bridge-only), so the faithful `PhaseFactory` path has no `SegmentPhase`/`SplitEnvironmentClass`
  to read and **must fall through to an all-orbital chain** (Loiter/Transfer + `FlexibleSoi` at body
  changes) with **no Descent/Surface phase**, even for an atmosphere-grazing eccentric orbit. The factory
  must tolerate absent `SegmentPhase` data without asserting.
- **Debris-in-loop boundary:** ordinary **body-anchored** debris rides along via the kept span-clock
  debris seam; **transfer-leg / generated-conic** debris (needing `ParentGeneratedConicAnchor`) is
  **fail-closed in v1** (the "transfer-phase debris cannot be produced in v1" conclusion) — it does not
  render on its parent's generated arc.
- **Synthetic `RouteBackingMission` (logistics):** consumed transparently — the phase layer takes a
  neutral `LoopUnitSet`. A `PhaseChain`'s `WindowStartUt`/`WindowEndUt` may fall **mid-recording**
  (route end-trim-to-dock via `ExcludedIntervalKeys`/`ComputeTrimmedMemberWindows`); the assembler must
  clip phases to the trimmed window.
- **Warp through a `HoldPhase` / compressed loiter / descent re-anchor:** a single high-warp frame can
  advance `liveUt` across an entire `HoldPhase` (newly named, §6) or compressed loiter; `HoldPhase.CoversUt`
  and the span clock must resolve to the correct post-hold assembled-UT and never freeze the ghost for
  multiple frames.

### 11.4 Environment & rendering

- **No-conic ghosts:** below-atmosphere descent, off-arc/window-clamp, no-bounds loiter or ending: the
  stock icon, moved to the recorded position (`Placed`, Appendix A). The plain marker (`SuppressedMarker`)
  shows only in a frame that has no placement. Never a blank icon.
- **Single-recording interplanetary:** `ReaimedTrajectory.Points` is empty by design, dropping the
  ascent for a single-recording re-aim — a **deferred known gap** (the `AscentPhase` class exists to host
  the eventual re-time fix; producer fail-opens, §4).
- **Zoom-cull:** the OWNED `TracedPath` must absorb the stock map-line zoom behavior (the Vectrosity
  2D/3D swap) rather than re-implement it — folded into the treatment.
- **Suborbital hop:** Ascent→ballistic→Descent within one body — `TracedPath` for the atmospheric
  portions, `StockConic` only for an above-atmosphere ExoBallistic arc; `FlexibleSoi` never engages.
  Prelaunch/landed/splashed/rover states are `SurfacePhase` + a `Placed` stock icon (terrain-aware
  altitude is a flight-adapter concern, out of v1).
- **`BodyAnchor` resolution failure** (a renamed/removed modded body absent from `FlightGlobals.Bodies`)
  must **fail-closed** (`SuppressedMarker` or hide), never NRE. Discovery level does **not** block
  `CelestialBody` resolution — all stock bodies exist regardless of whether the player has visited them,
  so a never-visited stock body renders normally; only a missing body name fails.
- **Warp / reseed:** the `InInteriorGap` HOLD, the `GhostOrbitDominantBodyPatch` SOI-block, and the CoMD
  re-snap stay (they prevent KSP reseeding a re-aimed heliocentric ghost to a degenerate hyperbola).
  Preserved verbatim. The KSP-API render gates (§12) are the `StockConic` boundary conditions.

### 11.5 Gameplay-situations coverage matrix

Demonstrates completeness; "where" names the owning phase/treatment/seam/lifecycle.

| Situation | Handling | Where |
|---|---|---|
| Staging/decoupler debris (`IsDebris`) | out-of-scope-ok | excluded upstream (`IsDebris` gate, §11.1) |
| Controlled-decoupled child (lander off a stage) | covered | `ParentAnchoredChild` anchor (§5.2), bodyFixedFrames-primary, out-of-range retire |
| Docking (two → one at dockUT) | covered | absorbed-side chain retires; span-clock member swap (§11.1); cross-tree composition deferred (§17) |
| Undocking / EVA split (one → N) | covered | parent chain ends, child chains begin (§11.1) |
| EVA kerbal | covered | faithful `TracedPath`/`SuppressedMarker` member |
| Asteroid/comet claw grab+release | covered | generic couple/decouple seam (§11.1) |
| Structural breakup (`onPartJointBreak`) | covered | debris excluded; controlled survivor is an ordinary member |
| Reentry burn-up / explosion / destruction mid-recording | gap→addressed | mid-window terminal retire → Hidden (§11.1) |
| Vessel recovery (KSC / flight Recover) | covered | terminal-eligibility gate + live-vs-ghost dedup (§12) |
| Cross-tree dock (foreign-tree vessel) | partial | anchor via `LiveVesselAnchor`; cross-tree composition deferred (§17) |
| Fly from TS / KSC marker / Map Switch-To | covered | `StockActionIntent` teardown-before-Fly (§11.2, §12) |
| In-bubble vessel switch (`[`/`]`) | covered | guid-gated dedup, chain-cache invalidation (§11.2) |
| Re-Fly / Rewind supersede mid-session | covered | ERS-exempt render; effectiveness via ProtoVessel lifecycle (§11.2, §12) |
| Rewinding a looped mission | covered | `LoopUnitSet` rebuild from post-split indices; cache invalidation |
| Quicksave/quickload mid-record/loop/gap | gap→addressed | Director cold-starts with no prior intent (§11.2) |
| Cold load, Planetarium UT=0 | gap→addressed | defer-render guard `liveUt <= 0` (§11.2) |
| Load a different save / new game | out-of-scope-ok | ProtoVessel teardown + schema-compat reject (stated) |
| Scene transition mid-segment / mid-seam | gap→addressed | no one-frame blank; flight-map↔TS parity (§11.2) |
| Camera focus / target a ghost across swap | covered | one map vessel for the ghost's whole life (section 11.2) |
| Warp through HoldPhase / loiter / descent re-anchor | gap→addressed | `HoldPhase.CoversUt` warp-step-safe (§11.3) |
| Warp-reseed-lag at SOI / orbit-raise gaps | covered | `InInteriorGap` hold + SOI-block + CoMD re-snap (§11.4) |
| Warp across a re-aim synodic window boundary | covered | `\|w{window}` chain-signature token, with the window's plan digest (a loop started again counts windows from 0) |
| Loop a single recording | covered | span clock |
| Loop a whole multi-member mission | covered | N independent `PhaseChain`s on the span clock (§11.3) |
| Looping mission while player flies live nearby | covered | disjoint tree indices |
| Overlap (N copies) | covered | one map vessel per live copy, each at its own cycle's clock; one shared polyline at the recording's head; a copy off its orbit has a marker, on that line or at its own recorded place (§11.3) |
| Loiter compression / arrival hold / loiter trim | covered | span-clock transforms |
| Chain continuation across vessel switches | partial | `SwitchContinuation` seam — deferred to MissionComposite (§6.1, §17) |
| Mixed faithful + re-aimed members | covered | provenance per-phase by the producer (§7) |
| Re-aim with a large synodic target move | covered | arrival hold/trim composes with the deorbit head (§9.1) |
| Synthetic RouteBackingMission, trimmed window | covered | mid-recording window clip (§11.3) |
| Debris shed on a re-aimed/generated transfer leg | out-of-scope-ok | `ParentGeneratedConicAnchor` fail-closed in v1 (§11.3) |
| BG-on-rails recorded vessel | covered | all-orbital chain, no Descent/Surface phase (§11.3) |
| Atmospheric descent to landing/splashdown | covered | `DescentPhase` + cross-member stitcher (§9.1) |
| Prelaunch / landed / splashed / rover | covered | `SurfacePhase` + `Placed` icon (section 11.4) |
| Suborbital hop | covered | Ascent→ballistic→Descent, no `FlexibleSoi` (§11.4) |
| Aerobraking (many periapsis grazes) | covered | alternating conic/traced (efficiency note only) |
| Escape / hyperbolic / Sun-escape | covered | `StockConic` + `FlexibleSoi` at SOI |
| Single-level SOI transition (Kerbin→Mun, →Sun) | covered | `SoiCrossing` `FlexibleSoi` G0 (§10) |
| Moon-rich / nested-SOI Jool tour | covered (faithful) | synthetic moon-to-moon re-aim fail-closed (§10) |
| Multiple ghosts at different bodies | covered | independent per-body `PhaseChain`s |
| Ghost at a never-visited body | covered | renders normally; only a missing body name fails (§11.4) |
| Career-economy: ghost must not corrupt the ledger | covered | `ghostMapVesselPids` guard timing invariant (§12) |
| TS automatic ghost presence | covered | `DiscoveryLevels.Owned` + forced `VesselType` (§12) |
| Map filters / `MapView.fetch==null` cold-start | covered | KSP-API render gates (§12) |

---

## 12. What does NOT change (must-not-regress)

**Core render spine:** the Director decision spine (the 3-case `Decide`); the `SeedAndDriveLive`
epoch-bake; the kept icon floor (now the `SuppressedMarker` tier); fail-to-faithful; the immutability
HARD RULE; the span clock + `LoopUnitSet` **positional-index** contract (flight/KSC/TS/map all re-derive
it); the `ReaimPlaybackResolver.Shared` single cache; the `GhostOrbitDominantBodyPatch` SOI-block + CoMD
re-snap; the observability triad (`MapRenderTrace`/`MapRenderProbe`/`GhostRenderReconciler`).

**Presence-lifecycle invariants (the cutover re-homes ProtoVessel lifecycle into the scene adapter — it
must NOT shift these):**

- The **terminal-eligibility gate** (`IsTerminalStateEligibleForMapPresence` then; since map icons
  step 9 `IsTerminalStateEligibleForGhostProtoPresence`, which admits crash, landed and splashed
  endings, see "Ground endings and split flights") and the live-persisted-vessel-vs-ghost dedup in
  `ResolveMapPresenceGhostSource` (incl. the `loopMemberInWindow` carve-out) — preserved as scene-adapter
  concerns, distinct from `LiveVesselAnchor`. (Drop them and ghosts for Destroyed/Recovered recordings
  start rendering.)
- The **`ghostMapVesselPids` guard register/de-register TIMING is invariant** — a ghost ProtoVessel must
  never momentarily look real to recovery/CommNet/contracts/ledger. This is the one way the overhaul
  could trip the documented career-corruption class (science 124.8→1.0 + funds clawback); career-economy
  isolation otherwise stays out of the render layer.
- The render layer is deliberately **`[ERS-exempt]` physical-visibility**: supersede / ERS / ELS
  *effectiveness* is owned by the `GhostMapPresence` ProtoVessel lifecycle (a superseded recording loses
  its ProtoVessel), **not** the phase factory. The factory/`PlaybackResolver` keeps skipping `IsDebris`.
- The **`StockActionIntent` teardown-before-Fly** (`RemoveAllGhostVesselsBeforeStockFly` + the TS-Fly
  drift capture) and the prior doc's **"Fly / re-fly unchanged"** carve-out are preserved.

**KSP-API render gates (the MANAGED-`StockConic` boundary conditions the `seedByPid` re-assert must
preserve):** `MapView.fetch == null` cold-start no-op; `DiscoveryLevels.Owned` + the forced `VesselType`
for the ghost ProtoVessel; the `Orbit.nextPatch`-past-`FINAL` / non-`activePatch` garbage hazard; and
`ScaledSpace.LocalToScaledSpace` (map/TS-required, flight-forbidden). The TS cold-start path is still an
open in-game probe (dossier).

**Composition layer (untouched by the render overhaul):** mission grouping / visibility / renaming
(`GroupHierarchyStore`, `MissionGroupLink`, `MissionStore` selection) and the persisted
`Mission.ExcludedIntervalKeys` selection keys.

---

## 13. Backward compatibility

**No migration**: this redesign changes no persisted shape (save-format policy `docs/dev/design-save-format-policy.md`). Two hard invariants:

- **The persisted substrate is untouched.** `Recording`, `TrackSection`, `OrbitSegment`,
  `TrajectoryPoint` keep their current struct shapes and `RecordingStore.CurrentRecordingSchemaGeneration`.
  The phase layer is a runtime in-memory read-view; nothing it produces is serialized. This preserves
  the value-copy contract that `RecordingOptimizer.SplitAtUT` (tail-clones straddling `OrbitSegment`s)
  and the Re-Fly `RecordingTreeSplitter` (struct write-backs + rollback ledger) depend on.
- **`Synthesized` provenance never persists.** The two write epochs stay distinct:
  finalize-time-predicted (written once, then immutable) vs playback-time-synthesized (never written).

---

## 14. Diagnostic logging & MapRenderTrace integration (a v1 priority)

**Full logging coverage through the existing tracer is non-negotiable** — the KSP.log is the primary
debugging tool; if it didn't get logged, it didn't happen. Every new abstraction **integrates with the
existing `MapRenderTrace` / `MapRenderProbe` observability** (off by default behind the `mapRenderTracing`
setting), NOT ad-hoc `ParsekLog` calls. This section replaces the design body of the separate tracer doc
(`design-map-ts-render-tracer.md`; its Appendix A stays valid). The tracer + probe stay read-only - they never
mutate render/orbit/line/icon/marker state.

The tracer's tiered model is the contract every new component emits through:

- **Tier-A structural events** (`EmitStructural` → `Info`, opens a detailed window): phase-chain assembled
  (phase count + kinds + seams + provenance); member-seam events (dock-merge / undock-split / EVA /
  terminal-retire); active-vessel-switch dedup; scene-transition cold-start; clock-defer (UT≤0).
- **Tier-B change-based truth** (`EmitOnChange` → `Verbose`, per-pid signature dict, **warp-stable keys**):
  per-frame phase identity (`PhaseKind` + `Provenance` + `Treatment` + `AnchorFrame`); the active seam;
  `SuppressedMarker` on/off; the StockConic seed re-assert; `HoldPhase` enter/exit.
- **Tier-C anomalies** (`EmitAnomaly` → `Warn`, pure Unity-free predicates): the existing
  `icon-jump` / `line-blink` / `decision-vs-truth` / `polyline-orbit-overlap`, **plus** the new
  `rigid-seam-tangent-discontinuity` (G1 descent seam), `parity-drift` (the oracle below),
  `retire-not-held` (a terminal member that held instead of hiding), `anchor-resolve-fail`
  (BodyAnchor / parent-anchor resolution failed → fail-closed), `clock-not-ready` (sampled at UT≤0).
  `line-blink` carries FIVE exemptions, each a POSITIVE fact about a real transition and never a
  widened window: `bodyChanged` (SOI / segment seam), `offWindowCovered` (the dark window was
  polyline-painted end to end), `windowTransitionExempt` (the toggle pair left the recording's
  rendered body-frame window and came back onto a clock it COVERS —
  LINE-BLINK-JUMP-STRADDLE-DETECTOR-GAP, closed 2026-08-14), `tracedPathHandoffExempt` (the
  dark half was the Director's designed StockConic -> TracedPath handoff and the lit half a proven
  inside-window ON; `MapRenderTrace.ResolveTracedPathHandoffExempt`, contract in
  `design-map-ts-render-tracer.md`), and `tracedPathReturnExempt` (one frame passed a whole traced
  leg while the map was closed; `ResolveTracedPathReturnExempt`). The third reads a three-state
  `RenderWindowCoverage` stamped by `GhostOrbitLinePatch` at exactly four sites, each one a branch
  whose condition IS the measurement (`Outside` at `past-body-frame-end` / `before-body-frame-start`
  and at `parking-conic-loiter-hold`; `Inside` at `director-stockconic-visible` and
  `visible-body-frame`), and it requires BOTH halves of the pair to be proven — one half is never
  enough in either direction, because `parking-conic-loiter-hold` can hold the line lit OUTSIDE the
  window. Deriving coverage generically from whatever bounds a site logs would swallow
  `stale-segment-awaiting-reseed`, whose "outside bounds" is the applied-segment bounds lagging INSIDE
  the window; and `Inside` must be positive rather than "not `Outside`", or `terminal-visible` (lit
  past the recorded window, stamping nothing) would read as covered. Source-gated by enum-value
  spelling and count, plus a single-writer pin on `RecordLineIntent`, in
  `LineBlinkWindowExitExemptionTests`; the cannot-mask argument is in
  `design-map-ts-render-tracer.md` §Tier-C.
- **New trace surfaces:** extend `RenderSurface` so every owned draw (proto orbit line, forward arc,
  polyline, marker) and every new phase/seam/lifecycle event appears in the appear/disappear EVENT
  logging. **Every per-frame / per-ghost line uses warp-stable rate-limit keys** — never key on a value
  that advances every frame (the #1063/#1064 lesson). Per-collection iteration uses the batch-counter +
  single-summary convention.

**New parity oracle (required — replaces the now-circular reconciler):** `GhostRenderReconciler` today
measures "intent vs the OLD rendered truth," which goes **circular** once the cutover completes (no old
truth). Replace it with a **recorded-vs-rendered geometry diff**: sample the rendered phase geometry and
compare against the recorded source (faithful) or the producer's intended arc (synthesized), within
tolerance — emitted as the `parity-drift` Tier-C anomaly **and** asserted in tests (§15). **Scope
honesty:** for `Synthesized` phases the oracle validates *draw-fidelity* (rendered == intended arc), NOT
*solve-correctness* (intended arc == physically-correct transfer) — the latter (e.g. the plane-tilt /
near-180° handedness bugs the dossier lists as open) stays the re-aim solver's own test surface.

---

## 15. Test plan (full coverage is a v1 priority)

**Every new method with logic gets a unit test; everything that needs live KSP gets an in-game test. A
migration step (§16) is not complete until both are green.** Per project convention: pure/decision logic
is `internal static` for direct testability; log-assertion tests (`ParsekLog.TestSinkForTesting`) verify
code paths executed and logged the expected data; classes touching shared static state use
`[Collection("Sequential")]` + the matching `ResetForTesting()`.

**Pure / headless (xUnit) — one suite per new pure component:**

- the `PhaseFactory`: env-class → faithful phases (`SegmentPhaseClassifier` path) AND `ReaimMissionPlan` →
  re-aimed phases; the heliocentric-park→planet variant; BG-on-rails → all-orbital chain (tolerates absent
  `SegmentPhase` without asserting); single-recording empty-`Points` handling.
- `SegmentProvenance` stamping (per-phase by the producer); the recorded-vs-synthetic decision rule (§7).
- each `TrajectoryPhase` subclass's `ResolveTreatment` / `CoversUt` / `Emit` — incl. `HoldPhase.CoversUt`
  warp-step-safety across a whole hold; mid-window terminal retire → `OutsideWindow`/Hidden.
- `PhaseSeam`: the G1 tangent-match math; `Rigid`/`FlexibleSoi`/`SwitchContinuation` classification; the
  `rigid-seam-tangent-discontinuity` predicate.
- `AnchorFrame` resolution: `BodyAnchor` (+ missing-body fail-closed, never NRE); `ParentAnchoredChild`
  dual-surface routing (≥2-sample, out-of-range → **retire-not-clamp**); `RecordedAnchorTrajectory`
  loop-vs-non-loop contract.
- the cross-member stitcher: the swept-deorbit-head / `captureShift` UT join + the G1 seam + the ordering
  vs arrival-hold / loiter-trim.
- the clock-readiness guard (UT≤0 → defer); the §14 parity-diff math; and **all new `MapRenderTrace` pure
  predicates / formatters**. Add `LogContractTests` for every new trace tag / level / format.

**In-game (`RuntimeTests.cs` / `ExtendedRuntimeTests`) — for everything runtime-only:**

- map+TS render parity (one orbit icon/line or one polyline+marker per ghost, matching flight);
  flight-map↔TS parity across a scene toggle.
- descent re-stitch renders the deorbit arc and lands with a continuous G1 seam (zero
  `rigid-seam-tangent-discontinuity`).
- A below-atmosphere / no-bounds ghost keeps its stock icon, or the plain marker in a frame with no
  placement (never a blank icon).
- fail-closed-to-faithful for Jool / station / transfer-leg debris.
- the **parity oracle** reports zero geometry drift on a faithful mission AND on a re-aimed loop.
- lifecycle: dock-merge retires the absorbed-side ghost at `dockUT`; undock/EVA split renders N child
  chains; `IsDebris` recordings render nothing; a controlled-decoupled child retires out-of-range.
- session/scene: cold-load with UT=0 defers (no degenerate TS ghost); active-vessel Fly/Switch-To dedups
  the live craft's ghost; the `ghostMapVesselPids` register/de-register timing keeps a ghost invisible to
  recovery (a career-safety assertion).
- a `mapRenderTracing`-on run emits the expected Tier-A/B/C lines (tracer-coverage test).

**Generators (`Tests/Generators/`):** synthetic recordings for each phase kind, a cross-member descent
mission, a dock/undock topology mission, a parent-anchored-child mission, and a looped re-aim mission;
plus an injected synthetic recording for end-to-end coverage (per the post-change checklist).

---

## 16. Migration outline (the detailed plan is the next deliverable)

High-level sequencing only — the full phased migration plan is the next document.

> (Cutover 2026-07-04: this outline is EXECUTED. The detailed plan it promised was written and
> carried out as `docs/dev/done/plans/map-ts-render-overhaul-migration.md`; see its per-phase
> IMPLEMENTED notes for the as-built record, including the step-4 re-scope (the Driver walk was
> retained as a fenced draw host; the cascade, ownership logic, and side-channel were deleted) and
> the step-7 parity oracle, which landed with the cutover instruments and read 58 -> 0 false
> positives across the tracing sign-off runs.)

1. **Introduce Layer 0/2 types alongside the current pipeline** (no behavior change): `TrajectoryPhase`
   hierarchy, `SegmentProvenance`, `AnchorFrame`, `PhaseSeam` — built and unit-tested, not yet wired.
2. **Phase factory** producing `TrajectoryPhase[]` from the existing `ChainAssembler` inputs; assert
   byte-parity of the **geometry fields only** (`Treatment`, `StartUt`, `EndUt`, `FrameBodyName`,
   conic-element payload) against the current assembler before cutting over. The net-new
   `PhaseKind`/`Provenance` are deliberately NOT in the parity set — the legacy `SegmentKind` is
   cosmetic so parity on it proves nothing, and richer kinds can't byte-match by construction; they are
   validated separately by the §15 phase-factory tests + the §14 oracle.
3. **Re-home the side-channels into `scene.Apply(intent)`** surface by surface (TracedPath, then
   markers), each behind the parity oracle; keep StockConic's `seedByPid` as the MANAGED re-assert.
   Preserve the flight-view `currentUt == 0` secondary-head sentinel (the
   inert-secondary-marker convention) as an explicit `ISceneAdapter` scene-input contract — or replace it
   with an `IsSecondaryHeadActive` flag — when re-homing presence.
4. **Delete** the autonomous polyline Driver ownership logic + the 430-line cascade once parity holds.
5. **Build the cross-member stitcher + `DescentPhase` G1 seam**; validate in-game.
6. **Define (not build)** `NestedSoiSubtree`, `SoiCrossing`, the station moving-target phase as
   fail-closed types.
7. **Swap the reconciler** to the recorded-vs-rendered parity oracle.

Each step is independently shippable and reversible; nothing deletes a working surface until the parity
oracle is green on it.

---

## 17. Deferred (defined here, built later)

- The whole-patched-conic-chain cross-SOI synthesis (the ~62° kink fix) — needs a validatable test
  mission first.
- The full `MissionComposite` Layer-3 (absorbs the minimal stitcher; owns launch-rotation, the
  `SwitchContinuation` member boundary, and all cross-member seams).
- **Cross-tree dock COMPOSITION** — a post-dock shared journey spanning two `TreeId`s renders as **two
  independent member chains** in v1 (no unified docked-stretch presence). Distinct from the
  `LiveVesselAnchor` dock-*anchor* fix (§5.2); the tree-spanning `MissionComposite` selection is the later
  fix (`Mission` is rigidly single-tree today). The v1 two-chains behavior is expected, not a bug.
- **Open question carried from the superseded doc:** proto-vessel re-seed-latency vs make-before-break
  swap atomicity (the one-frame settle on a treatment swap / scene cold-start).
- The recursive nested-SOI synthetic producer + joint configuration-period alignment (Jool-5).
- The synthetic moving-target station-rendezvous producer.
- **Flight-mesh fold-in as a third `ISceneAdapter`** — explicitly out of model. The three flight
  positioners (`GhostPlaybackEngine.ghostStates`, `overlapGhosts`, `ParsekFlight.PositionChainGhosts`)
  and the `.pann` anchor corrections (live only in a Re-Fly) are outside this model; the shared
  contract is limited to the already-verified seams (span clock, `IPlaybackTrajectory`,
  `ReaimPlaybackResolver.Shared`).
- Substrate retype (god-object split, typed `TrackSegment` subtypes, killing the dual orbital
  representation) — separate effort, carries the Re-Fly value-copy/rollback cost.
```

---

## Appendix A: pinned implementation contracts (moved from `.claude/CLAUDE.md`, 2026-09-01)

The shipped Director / polyline / marker ownership rules. Moved out of the agent instruction
file so it stays short; this doc is the authority for anyone touching
`Display/GhostTrajectoryPolylineRenderer.cs`, `GhostMapPresence.cs`, `GhostOrbitLinePatch`,
or `TracedPathTreatment`.

### `Display/GhostTrajectoryPolylineRenderer.cs`

- Map-view non-orbital ghost trajectory polyline: data structs + cache + DDOL Driver
  MonoBehaviour (this file; the pure builder and the leg draw / anchoring helpers are in its
  `GhostTrajectoryPolylineRenderer.<Area>.cs` partial files) walking `RecordingStore.CommittedRecordings` for atmospheric /
  non-orbital phases (`[ERS-exempt]`, always on).
- Current contract after the Director cutover: the Director pipeline renders unconditionally
  (no setting; grep gates `grep-audit-map-render-director-drive.ps1` /
  `grep-audit-map-render-phase-spine-drive.ps1` / `grep-audit-active-leg-recordings.ps1`
  enforce that the removed flags stay removed).
- A Director-owned TracedPath leg draws via `TracedPathTreatment.TryDrawOwnedLeg`. The Driver
  walk is RETAINED as the fenced single draw host - the only renderer for proto-less pid-0
  recordings, StockConic Driver-direct bridge legs, the boundary-overlap secondary, and the
  forward legs / arcs / bridges (its I1 deorbit clock consumed exclusively through
  `CrossMemberSeamStitcher.TryResolveTransferDeorbitTailHead`; file gate
  `PolylineDriverWalkDeleteGateTests`).
- Ownership: `drewNonOrbitalLegRecordings` is the SOLE ownership source, published ONLY on an
  ACTUAL draw (either the owned or the Driver-direct path - the draw, not the TracedPath /
  StockConic classification, decides whether the proto line must hide);
  `IsRenderingNonOrbitalLeg` resolves membership via the pure `ResolveNonOrbitalLegOwnership`.
  One publish site, one clear lifecycle: the set is dropped at the top of every `LateUpdate`
  and in `Clear()`.
  Per-leg head-UT gate + contiguous-span merge; `[DefaultExecutionOrder(-50)]` so the publish
  precedes the orbit-patch read.
- The forward pass's window is the head's map line group (section "The map line follows the
  Mission Profile section" below; contract `docs/dev/design-map-lines-by-section.md`): it asks
  `MapLineGroups` once per run, decides the window, the head-leg clip, the stay ellipse
  (`DecideStayEllipse`, `DecideStockLineShowsAtHead`) and the run answer the arc Prefix reads
  (`DecideGhostArcDraw`), all source-gated by `MapGroupDrawGateTests`. Forward arcs and the stay
  ellipse are forward draws and never publish ownership.
- Seam bridges (`GhostTrajectoryPolylineRenderer.SeamBridges.cs`, todo
  MAP-SEAM-BRIDGE-SMOOTH-CURVES): `DecideSeamBridges` only finds the adjacent conic and arms; the
  draw measures the seam on the leg's DRAWN end (`MeasureDrawnSeam`; an anchored future leg is drawn
  at its own UT, so a live-rotation reading would see the planet's spin) and draws one cubic
  Hermite curve (`TryBuildSeamBridgeCurve`) tangent to the leg's last drawn direction and to the
  conic at a join `ComputeBridgeJoinLength` along it (3 x the gap plus the conic's travel over the
  seam time gap, in [0.01, 1] x the radius), trimming the cached arc to that join
  (`TrimArcUnderBridge`). Bands: above 45 deg skip, at most 0.1 deg (gap over radius) skip as
  meeting, overshoot skip, else draw. Contract: `design-map-lines-by-section.md` 3.6.
- Published heads (map icons plan step 5, todo MAP-ICON-POLYLINE-HEAD-PUBLISH;
  `GhostTrajectoryPolylineRenderer.HeadPublish.cs`, pure math `Display/PolylineHeadMath.cs`):
  `PublishPolylineHeads(drawFrame)` runs once per decide pass, after `ApplyHeadLegClips()` and
  before the draw handoff (`pendingDrawsFrame`), so it reads the clip the draw will use. Per
  recording id it stores ONE entry: the first enqueued primary head-gated leg that is clipped at
  the head (`IsPublishedHeadDraw`: not forward, `clipHead`; a deorbit tail, the boundary-overlap
  secondary and the forward legs never publish), or a `NoLeg` entry for a leg-less recording.
  The point is the draw's own: the drawn bracket pair around the head inside the window
  `ResolveLegDrawWindow` leaves, each sample transformed as `TryDrawLeg` transforms it (the live
  body-fixed capture, or, when the conic anchor's inputs accept the leg, its inertial re-capture
  rotated by the same slerp with the shared fraction rule `PolylineHeadMath.AnchorSlerpFraction`),
  then the chord. The anchor (draw and head alike) brackets and takes its seam conics from ONE
  list, the enqueued leg's `anchorSegments`: the turned list of a re-aim window with a turned
  arrival, in orbit or landing, for a leg on the target body (`GhostMapPresence.ResolveLandingTurnedMapOrbitSegments` +
  `SelectLegAnchorSegments`, so the leg meets the turned conics the map draws, todo
  MAP-REAIM-LANDING-LEG-UNTURNED), null otherwise, which reads `rec.OrbitSegments` as before. A
  leg between turned conics is first turned about the body's pole by the window's angle
  (`AnchorPoleTurnDegrees`, todo REAIM-MAP-LEG-TURN-LEFTOVERS): read as motion along a tilted
  orbit, that angle would slide the leg off its path.
  It is body-relative in doubles (`Body.position + BodyRelative` is world), so
  no ScaledSpace offset or floating origin enters it. The dictionary is cleared at the top of
  every `LateUpdate` (before any early return), on a level load and on a game-state load, and
  `TryGetPublishedHead(id, frame)` hands out only an entry from that same frame
  (`StaleFrame` otherwise). The publish reads only: it writes no ownership
  (`drewNonOrbitalLegRecordings` stays the sole source, written on an actual draw) and adds no
  `RecordLineIntent` stamp site (`PolylineDriverWalkDeleteGateTests`). Steady state allocates
  nothing per leg (the anchor's seam conics reuse two `Orbit` instances through `SetOrbit`); one
  rate-limited `Polyline heads published:` summary per interval. The placement resolver carries
  the seam as `PlacementSource.PolylineHead` / `TryResolvePolylineHead`, which takes the read
  from its caller (a resolver call into the renderer would pull the resolver into the
  architecture knot); the markers do not read it yet (step 6). Known edge: the draw's anchor residual guard reads float scaled lengths and
  the publish reads doubles, so a leg exactly on the 50 km / 5% threshold can disagree for a
  frame; the in-game cell `PolylineHeadPublish_MatchesTheDrawnHead` checks the published head
  against the drawn line's head within 1 m.
- The icon floor + `ghostsWithSuppressedIcon` + `IsIconSuppressed` are a KEPT PERMANENT
  fallback - the ONLY marker signal for below-atmosphere descent, off-arc / window-clamp, and
  no-bounds (loiter / terminal / atmospheric) ghosts; do not delete them.
- The S0 polyline-coverage instrument (`unaccounted-drawn-recording` /
  `AssertDrawnRecordingsAccounted`) stays as the cheap coverage proof. Tier-C
  `rigid-seam-tangent-discontinuity` raises at the owned descent draw (tracing-gated,
  once-per-onset).

### `GhostMapPresence.cs` marker-draw authority

- ProtoVessel lifecycle for ghost map presence: creates / destroys lightweight vessels for
  the tracking station, orbit lines, and targeting; manages the `ghostMapVesselPids` HashSet
  for O(1) guard checks.
- The guard set and the ProtoVessel build are owned by the `GhostMapVessels` service
  (`Ghost/GhostMapVessels.cs`): `ghostMapVesselPids` is its `Pids` set, and
  `TryLoadGhostProtoVessel` builds, pre-registers, loads and hardens the ghost ProtoVessel, while
  `GhostMapPresence` names it and keeps the "Created ghost vessel" line and the `GhostCreated` trace.
- A ghost map vessel never announces a situation: it is an Owned real `Vessel`, and stock's
  private `Vessel.updateSituation` (the only `onVesselSituationChange` fire site) would hand
  its changes to the stock orbit / suborbit / flight / reach-space / landing nodes and, through
  `VesselSituation.onOrbit`, the `EnterOrbit` contract goal. `Patches/GhostMapSituationPatch.cs`
  skips the stock body for a ghost pid and `Ghost/GhostMapSituationPolicy.cs` writes the
  orbit-only situation (FLYING inside an atmosphere, else SUB_ORBITAL / ORBITING / ESCAPING;
  never LANDED, SPLASHED or PRELAUNCH) to `situation` and `lastSituation` together; the builder
  seeds both right after `pv.Load` (which leaves `lastSituation` at its default). Todo
  GHOST-MAP-VESSEL-SITUATION-EVENTS.
- A ghost map vessel is never loaded (todo GHOST-MAP-VESSEL-NEVER-LOADED): stock's only
  automatic load is `Vessel.Update`'s `Distance < vesselRanges.GetSituationRanges(situation).load`
  test against the vessel's OWN ranges (a deep copy made in `Vessel.Awake`), so the builder
  zeroes the load range of all seven situations right after `pv.Load`
  (`Ghost/GhostMapLoadPolicy.cs`) and the test is never true. `GhostVesselNeverLoadPatch`
  (a `Vessel.Load` Prefix) refuses a ghost for a caller that ignores the ranges, logging once
  per ghost; `GhostVesselLoadedInertPatch` hardens only after a real load (Harmony runs a
  postfix even when a prefix skipped the original). The marker therefore never builds its
  part, never enters stock's loaded-vessel lists (`FlightGlobals.VesselsLoaded`, the vessel
  cycle) and never fires `onVesselLoaded`. The camera drone keeps its own load path.
- Both marker call sites (`ParsekFlightMapMarkers.DrawMapMarkers` flight-map,
  `ParsekTrackingStation.ClassifyAtmosphericMarkerSkip` TS) route the "draw our non-proto
  marker?" decision through `ShouldDrawNonProtoMarkerForGhost(pid)` (pure core
  `ResolveMarkerDrawDecision`): `IsTracedPathOwnedThisFrame || IsPolylineOwningGhostPhase ||
  IsIconSuppressed`.
- The decision is a SUPERSET of the line-hide, so no marker gap; the line Postfix sets
  `drawIcons=NONE` whenever the TracedPath owns, so no double marker.
- The marker rides the line via `GhostTrajectoryPolylineRenderer.TryAnchorMarkerToPolyline`
  when a leg drew, else the trajectory head. Line, icon and marker of a loop's or route's member all
  read `GhostPlaybackLogic.DrawnRecording`, never the committed recording: it holds the launch's aimed
  path, its coast from a real station (`StationLeaveCoast`), its way over to a new path after a push (`PathCrossOver`) and its stretches beside one (`BesideStationPaths`), so a surface that skips it
  leaves the others. The `IsIconSuppressed` / `ghostsWithSuppressedIcon`
  disjunct is the KEPT PERMANENT no-conic / suppressed-icon fallback (see the polyline entry).
- A flight map vessel the no-segment arm keeps past its recorded segments is parked on its
  end orbit (`ParkRetainedGhostOnTerminalOrbit`: the end spawn's orbit applied, every segment
  bound dropped, so the line takes the `terminal-visible` branch with the vessel icon) in two
  cases: through a continuation gap until the later recording takes over
  (`ShouldRetainMapPresenceForContinuationHold`), and past the recording's end while its own
  terminal real spawn waits, a warp-deferred or blocked spawn
  (`DecidePendingEndSpawnMapPark`, decided before the terminal fallback). Kept with its bounds,
  such a vessel hid its line (`past-body-frame-end`) and icon (`past-window`) for the whole
  wait (todo FAR-WATCH-PENDING-END-SPAWN-NO-MAP-LINE).

### `GhostMapPresence.ForceImmediateIconDrive`: a placement is on the live clock (2026-12-24)

- A placement of an orbit segment on a map vessel, new or kept from the last launch, ends in
  one drive before the frame is drawn (five call sites; a chain repoint, an overlap copy and a plain
  refresh go through `ApplyOrbitToVessel` alone). For a loop-shifted ghost it seeds the segment just applied the
  way the Director does (`SeedOrbitOnLiveClock`: the shift in the epoch, driven at the live clock).
  It is not written to `seedByPid`: a ghost the Director hides or traces that frame must not read as
  Director-driven.
- An orbit says which clock it is on by its own epoch: `ghostOrbitLiveClockEpoch` holds the epoch it
  was given with the shift in it, and the entry counts only while the orbit still carries that value
  (`IsOrbitOnLiveClock`). The icon drive without a fresh seed, the arc clip and the probe's fallback
  clock read it. A refresh (`ApplyOrbitToVessel`) with a fresh Director seed leaves the orbit to the seed's
  drive; without one it puts its own orbit on the live clock (`PutUnseededOrbitOnLiveClock`, 2026-12-29): the
  refresh timer can run out in the frame of a placement, which drops the seed.
- Whoever puts a shifted epoch on a ghost's orbit marks it (`MarkOrbitOnLiveClock`); without the mark
  the next unseeded drive takes the shift off twice (todo GHOST-ICON-WRONG-CLOCK-WHEN-PLACED-AGAIN).

### `Patches/GhostOrbitLinePatch.cs`: the icon is placed before it is shown (2026-11-24)

- Two clocks: `GhostOrbitIconDrivePatch` runs once per FixedUpdate (stock
  `VesselPrecalculate.MainPhysics` -> `OrbitDriver.UpdateOrbit`; the `Update` path skips packed
  vessels), the line Postfix once per render frame. Render frames with no FixedUpdate are ordinary
  (above the physics rate) and, in a paused game, every frame.
- While the polyline owns the leg the drive propagates the raw recorded epoch at the live clock (it
  deferred to stock until step 6, which does the same propagation in `DriveAtLiveClock`): the hidden
  icon of a loop-shifted ghost is far from its orbit. A fresh
  StockConic seed (`IsDirectorDriveActive`) says which conic the Director wants, never that the
  icon has been placed on it.
- `EnsurePlacedForReveal` is the gate, before `drawIcons`, in `director-stockconic-visible` and
  `visible-body-frame` (with applied bounds). Membership in `ghostsWithSuppressedIcon` is the record
  of "not placed since it was hidden": the drive adds the pid when it clamps or defers a tracked
  ghost, and only its own visible placement removes it. Those two branches therefore never remove
  the pid themselves. Still a member -> the Postfix runs the drive on this frame.
- A drive that refuses (degenerate orbit, no driver) leaves the pid in the set: `drawIcons=NONE` and
  the marker decision draws. Holding instead of driving would be wrong as the rule: the FLIGHT marker
  has no position on a conic stretch without points, and a pause would hold the icon until it ends.
- `parking-conic-loiter-hold` drives but does not read the result (in the Tracking Station the drive
  has no loop units and clamps). `terminal-visible` has no reveal: without bounds stock places the
  ghost hidden or shown.
- Stock draws the map node (`DrawNodes`) before the Postfix in the same `LateUpdate`, so `drawIcons`
  set on frame N shows from N + 1.

### What the player sees: map icons and list rows (owner rulings 2026-11-29, row click 2026-12-30)

The rules the map icon steps (2 to 12) build, as the owner ruled them on the 2026-11-29 cards, with
the row click as he ruled it on 2026-12-30:

- Every visible ghost keeps one Tracking Station list row, `Ghost: <name>`
  (`GhostMapPresence.GhostVesselNamePrefix`), for its whole life (step 8). A click on the row
  selects and focuses the ghost, each time it is clicked, and opens no popup (owner, 2026-12-30: "when
  i click a ghost entry in the TS list, it should not show the Ghost Warp to Spawn status
  mini-window"; it replaces the 2026-11-29 ruling that the row opens it). A left click on the ghost's
  map icon or Parsek marker opens the popup (`GhostTrackingRequestVesselPatch`,
  `GhostTrackingVesselIconClickPatch`, `GhostTrackingRowReclickPatch`); Fly, Recover and Delete
  stay blocked for a ghost. The far-watch camera drone is never listed (it carries
  `DiscoveryLevels.None`, `design-far-watch.md` 6.2). A loop copy outside its window and a group
  member that is not the icon carrier leave the list and the filter counts (step 10).
- A crash, landing or splashdown flight gets the stock icon too, like any other ghost (step 9).
  This replaces the owner ruling of 2026-11-07 for those endings (before step 9 the terminal gate
  refused them a map vessel, so they had no stock icon).
- The stock vessel-type filters hide a replay whole, as they hide a real ship: icon, list row, orbit
  line, and everything Parsek draws for it (flight path, orbits ahead, bridges, plain marker; todo
  MAP-FILTER-LEAVES-REPLAY-LINES). As in stock, the flight target is let through whatever its type,
  and in the Tracking Station nothing is. What Parsek draws asks `GhostMapFilter.Hides`, right before
  it draws: who owns a line and where the icon sits are decided as if no filter were on. The type is
  the one the player chose, else the recorded one (`GhostMapPresence.ResolveShownType`), for the
  ship's whole flight and after a crash too.
- Ghosts count in the map and Tracking Station filter button numbers; the far-watch camera does not.
  The row of a selected ghost stays lit when the list is built again.
- Ghost icons follow the stock zoom fade like real vessels (a `Placed` icon fades against the
  planet's radius, or, when only the faded line put it there, against its own orbit,
  `GhostIconPlacedFadePatch`).
- Set As Target works on a ghost in the air or on the ground like on a real ship (it keeps a map
  vessel off its orbit since step 8); the closest-approach marks are hidden while the ghost is off
  a drawn conic (`GhostTargetApproachMarksPatch`).
- In flight the target marker of a ghost whose hull is drawn sits in the middle of that hull, on a
  part (owner request 2026-12-31, todo TARGET-MARKER-BESIDE-THE-HULL). `GhostHullMarker` moves only
  the map vessel's transform, which stock's marker, its distance, the navball and the autopilot
  read; `CoMD` and the orbit driver stay on the orbit, so the map icon and the line do not move. A
  writer of a ghost map vessel's position goes through `GhostHullMarker.PlaceTransform`.
- A ghost's orbit shows its icon and its line, and no Ap, Pe, AN or DN markers (owner ruling
  2026-12-17, todo GHOST-ORBIT-NODE-MARKERS).
- While another mod flies the map camera with the game's orbit lines off (Seamless), every line and
  icon of a replay is off too, and comes back when the game's own do (`MapPictureHold`, todo
  SEAMLESS-REPLAY-LINES-STAY-ON; phases in `mod-compatibility-notes.md`, "Seamless").

### One placement record per ghost per frame (map icons step 6, 2026-12-07)

- `Controllers/GhostIconPlacementPass.cs` (`[DefaultExecutionOrder(-45)]`, a DDOL `KSPAddon`,
  FLIGHT and TRACKSTATION) runs in `LateUpdate` after the polyline decide pass (-50) and before
  stock's `OrbitRendererBase.LateUpdate` (0). For every `ghostMapVesselPids` member it runs the line
  branch classifier (`GhostOrbitLinePatch.ClassifyForPass`, the same branches and side effects the
  Postfix ran), finds a pose when the branch is not a conic with its icon shown, and records one
  `GhostIconPlacement` (`Ghost/GhostIconPlacement.cs`): `Conic`, `Placed`, `Fallback` or `Hidden`.
- The mode rule is pure (`GhostIconPlacement.ResolveMode`): a conic branch with its icon shown is
  `Conic`; the `terminal-visible` branch is `Conic` only when no recorded pose is at the head (a
  recorded pose there makes it `Placed`, before the recording starts `Hidden`); every other branch
  is `Placed` on a recorded or tail pose the writer accepted, `Hidden` before the recording, else
  `Fallback`. The pose comes from the published polyline head while Parsek's line owns the phase,
  else `GhostMapPlacementResolver.TryResolve` at the loop-mapped sample UT, else (flight) the ghost
  mesh.
- The pass writes the mode to the renderer before stock reads it: a frame that is not `Conic` sets
  `drawMode = OFF` (the saved mode comes back on the next `Conic` frame) and the line off, never
  `lineOpacity`; `Placed` shows `drawIcons = OBJ` and leaves the suppressed-icon set; `Fallback` and
  `Hidden` show no stock icon. The line Postfix then enforces `line.active == (mode == Conic)` and
  the same icons, from the pass's decision for this frame (or its own classification when the pass
  has not seen the pid this frame).
- `Controllers/GhostIconPlacedWriter.cs` places a `Placed` ghost: `UpdateFromStateVectors` at the
  pose with the velocity between the last pose and this one, nudged 0.5 m/s east when slower than
  that or radial (so the reseed never divides by zero). On a frame the clock did not move on (no
  physics tick, a paused game) the last velocity is kept; it is dropped when the clock went back,
  the body or the recording changed, or the recorded clock jumped under the live one (a loop that
  starts again, a cut wait), `ClassifyVelocityStep`. The reseed is rolled back to the last good elements when any reseeded element
  is non-finite; the conic it replaced is held aside. At the start of the next pass frame, BEFORE
  the line is classified, the held conic goes back on the vessel (`RestoreHeldConic`; an orbit
  someone else wrote since the reseed is kept and becomes the held conic), so the classifier and
  any reveal drive read the conic, never the carrier orbit; a `Placed` frame then reseeds again.
  The drive Prefix re-applies the pose
  on every physics tick of a `Placed` ghost (`TryReapplyPlaced`, a record of this frame or the one
  before), except while the pass itself is classifying that pid.
- A ghost that was not `Conic` last frame is put in the suppressed-icon set before it is
  classified. A conic branch that reveals through the drive (`EnsurePlacedForReveal`) drives it then;
  a branch that shows the icon wherever the drive put it (`terminal-visible`, and the visible body
  frame without applied bounds) flags `RevealPending`, and on a `Conic` frame the pass drives it to
  the live clock (`DriveRevealForPass`, with the Placed re-apply gated off for that pid), so the
  first conic frame never shows the icon at the last placed pose. A `Placed` frame never pays for
  that drive. The Postfix's own classification (no pass record) does not run it.
- Overlap instance pids (`IsOverlapInstanceVesselPid`) find no pose: they replay their own cycle,
  not the primary's, so they keep the classifier's decision (`Conic`, or `Fallback` off it) until
  overlap groups get one icon carrier (step 10). An exception inside one ghost's placement forgets
  its record and releases the held conic, so the Postfix falls back to the branch decision for
  that frame (`place-error`, Warn rate limited); the other ghosts are placed. The pass logs a mode change only (`IsLoggedChange`: mode,
  pose kind, branch) and its summary through a composed rate-limited line, so a steady frame builds
  no log string.
- The drive Prefix never returns `true` for a ghost: the traced-suppress, degenerate-orbit and
  no-bounds paths propagate at the live clock themselves (`DriveAtLiveClock`) and a non-finite
  result keeps the driver's last pose, so stock never removes a ghost's orbit driver for a NaN
  orbit.
- The plain marker (`ShouldDrawNonProtoMarkerForGhost`) draws exactly on a `Fallback` frame when the
  pid has a record for this frame (`GhostIconPlacement.ShouldDrawPlainMarker`), and keeps the legacy
  decision without one (a flight ghost with no map vessel). A vessel with no committed recording
  behind its pid (a flight chain ghost) finds no pose, so off its conic it is `Fallback`. One record per frame is
  one icon per ghost per frame.
- `Patches/GhostIconStockMarksPatch.cs`: `GhostTargetApproachMarksPatch` (Prefix / Finalizer on the
  private `OrbitTargeter.UpdateNodesAndVectors`) hides the closest-approach marks of a targeted
  ghost whose fresh record is not `Conic` (they would sit on a conic nobody draws);
  `GhostIconPlacedFadePatch` (Postfix on `OrbitRendererBase.SplineOpacityUpdate`) re-runs stock's
  zoom fade for a `Placed` ghost against the planet's radius instead of the hidden conic's
  semi-major axis, so the icon fades with the planet rather than with an orbit it is not on. A
  ghost held off its conic only because the line had faded out (`HeldFadedOut`, step 7) fades by
  that conic, the one the writer keeps aside (`ResolveFadeLength`): the opacity is what brings it
  back, and by the radius it stayed at 0 for good wherever the camera stood more than 25 planet
  radii but less than 25 semi-major axes away.
- The situation (`GhostMapSituationPolicy.ResolveForVessel`) reads the record's altitude for the
  inside-atmosphere test when the record has a pose (`GhostIconPlacement.ResolveInsideAtmosphere`),
  else the orbit's own altitude. While a ghost's line is held off its conic (`HeldFadedOut`,
  `HeldUnderground`) it reads the shape of the conic put aside, which the record carries
  (`GhostIconPlacement.PathBody`): the vessel's own orbit is then the carrier of the pose or the
  conic, by who wrote it last. It no longer reads `staticPressurekPa`, which stock does not
  refresh for an unloaded ghost.
- The map render tracer reads the record too (`design-map-ts-render-tracer.md` Appendix A,
  `MapRenderProbe.cs`): `polyline-orbit-overlap` does not raise on a `Placed` icon, and a `Placed`
  icon's position is checked against the record's pose (`PLACED-OFF-POSE` on `icon-off-orbit`),
  never against its carrier orbit, and the `body-orbit` truth line keys a `Placed` frame on its
  body alone, since the carrier's elements change every frame. Its `icon-teleport` check across
  `Placed` frames (map icons step 6b) bounds a step by the pose history and the escape speed, never
  by the carrier's speed (which holds the step itself), and reads the record's `SampleUT` (the
  recorded-clock instant of the pose, NaN without one) to skip a loop wrap; the orbit lens
  summaries count a `Placed` frame as `skip.placed-icon`.
- The diagnostics carry the record's mode as a token (`GhostIconPlacement.ModeToken`: `conic`,
  `placed`, `fallback`, `hidden`, `none` without a record): the map geometry dump's
  `ghosts[].icon.mode` and the render composition manifest's `DWELL.iconMode`, which stands the
  RC-OWN blank-icon WARN down for a `placed` dwell (`design-autotest-render-composition.md`).

### The stock line of a conic under the ground (map icons step 7, 2026-12-08)

- The line rule (`GhostIconPlacement.ResolveLineRule`, todo MAP-ICON-STOCK-LINE-UNDERGROUND): the
  stock line of a ghost map vessel shows only when its conic's low point is above the surface
  (`IsLowPointAboveSurface`: `sma * (1 - ecc) > radius`; a hyperbola's low point is its periapsis
  too; non-finite reads underground) or the arc clip draws the recorded window this frame. The
  placement pass asks the clip only for an underground low point, through
  `GhostOrbitArcPatch.PredictClipThisFrame`, which runs the arc Prefix's own plan
  (`PlanArcClip`: visible bounds, not parabolic, plan `Sample`) and anomaly resolve
  (`OrbitArcSampler.TryResolveArcAnomalies`), and requires the draw mode stock will read
  (`REDRAW_AND_RECALCULATE`). Stock's `DrawOrbit` runs `UpdateSpline` only with a line opacity above
  0 too (`StockLineOpacity`, a field ref to the protected `lineOpacity`). The rule reads the opacity
  the line will have at that draw (`TryPredictAtDraw`, stock's own step for this frame): the value
  before the step belongs to the last frame's orbit, and a ghost leaving a moon would carry that
  orbit's 0 onto the planet's and lose its line and conic for one frame. A conic whose clip would
  run but for that fade is `HeldFadedOut`, held like `HeldUnderground` (a map looking at another
  planet fades every orbit there). The seam-crossing measure still reads such a ghost on its conic
  (`MapRenderProbe.IsOnConic`), as it does a faded orbit above the ground.
- The record carries the rule (`LineRule`: `NotAsked`, `AboveSurface`, `Clipped`,
  `HeldUnderground`, `HeldFadedOut`, and `Carrier` from step 8). A conic branch with a held rule is not a conic for the mode rule
  (`IsConicAfterLineRule`), so the frame takes the pose rule of any frame off the conic
  (`ResolveMode`): `Placed` on a recorded or tail pose (the stock icon at that pose), `Hidden`
  before the recording or outside a loop window, else `Fallback` (no stock icon; the plain
  marker draws where the placement resolver can place it). The stock icon never rides a conic
  whose line is held, so the one record still decides line, stock icon and marker together, and
  the pass hides the line by `drawMode = OFF` (never `lineOpacity`) as for any frame off the
  conic. Past the end of a ghost seeded on its terminal orbit there is no recorded pose and no
  recorded arc, so such a held frame shows no line and no stock icon; step 6 drew that whole
  conic through the planet.
- Backstop: the arc Prefix stamps the frame of every successful clip (`lastClipFrames`, cleared on
  a scene change); the line Postfix holds an active line whose live conic is underground and was
  not clipped on this frame (`ShouldHoldLineAtDraw`) and Warns `Stock line held at draw:` (30 s
  rate limit per pid) when the line would have been visible. It should never fire; S1.7 forbids
  it. No `RecordLineIntent` stamp site was added.
- The forward pass's current arc (`ShouldForwardDrawCurrentArc`) is drawn exactly when the stock
  line is not shown this frame. The run-arc selection at -50 runs before the record exists, so it
  keeps the head's arc (`IsHeadOnArc`, half-open) tagged with the ghost pid (`currentArcPid`), and
  the draw at `onPreCull` reads this frame's record (`IsStockLineShownByPlacement`: no record or
  `Conic` means shown) and skips the arc when stock shows the line. A ghost with no map vessel
  (pid 0) keeps the terminal-eligibility key. The stay test's `NoMapVesselEver` read is unchanged.
  The decide pass neither counts that tagged arc in the `Render run:` line's `runArcs+=` nor logs
  its `Forward arc clipped:` (`DecidePendingCurrentArcPid`, `IsRunArcDecidedAtSelection`): the draw
  pass logs the clip, only on a frame it draws the arc, and the arc is never in that frame's
  `runArcs+=` (the run line prints before the draw). Its painted publish stays at decide time: the
  probe reads the painted set in LateUpdate, before the draw pass, and its coverage counts only
  frames whose stock line is off, which are the frames the draw pass draws the arc.
  Counted at selection, a transfer coast whose line stock draws read as a run arc on every frame
  (todo MAP-TRANSFER-COAST-FORWARD-ARC-AFTER-ICONS-STEP7, lane FRM-3).

### Whole-life ghost map vessels (map icons step 8, 2026-12-08)

- The `Placed` source (`TrackingStationGhostSource.Placed`, todo MAP-ICON-WHOLE-LIFE-GHOST-VESSELS):
  when every conic source of `ResolveMapPresenceGhostSource` declines, a caller that opts in
  (`allowPlacedSource`: the flight pending create, the flight ghost-created handler, the flight
  Placed mode pass and both Tracking Station lifecycle resolves) gets `Placed` instead of `None`
  when the ghost is inside its life and the decline reason is not a presence refusal
  (`DecidePlacedPresence`, `Ghost/GhostMapPresence.PlacedSource.cs`). Every other caller (overlap
  instances, high warp, the startup create, the pure predicates) resolves byte-identically.
- The one life rule (`IsInsideGhostLife`): from `PlaybackTrajectoryBoundsResolver.ResolveGhostActivationStartUT`
  on, inside the points or on the orbit tail (`GhostPlaybackLogic.IsInsidePointsOrTail`), the plain
  marker's own time gate. Presence refusals that hold inside the life
  (`IsPresenceRefusalReason`): before activation, chain continued, terminal spawn superseded, body-fixed
  primary unavailable (debris), and the two active Re-Fly holds. The gates before the conic phases
  (debris, playback toggle, suppressed, materialized, live anchor double, the terminal gate,
  the transfer member descent continuation) still return `None`; since step 9 the terminal gate
  refuses only an ending that leaves no flight to show (next section).
- The create (`CreateGhostVesselFromPlacedPoint`) builds the map vessel on a carrier orbit seeded
  from the recorded point at the head (the last point on the orbit tail), through the same
  suppression gates and world resolution as the state-vector create, with the Placed writer's
  0.5 m/s east nudge for a still or radial velocity (`GhostIconPlacement.ComputeCarrierSeedVelocity`,
  shared with `GhostIconPlacedWriter`), so a ghost on the pad gets a finite orbit. Its pid joins
  `placedCarrierGhostPids`. The line rule of a carrier pid is `Carrier` (`ResolveLineRule`'s fourth
  input; `IsConicAfterLineRule` false), so a conic branch over a carrier is never `Conic`: the
  frame takes its pose (`Placed`, else `Fallback`). The line Postfix keeps a carrier pid's line and
  icon off when the pass has no record for it this frame (`ResolveRendererState`'s `carrierOrbit`).
- Mode switches instead of removals (audit A F7, `Ghost/GhostMapPresence.PlacedModes.cs`): the
  removals R1 (flight no covering segment: `gap-between-orbit-segments`, `left-orbit-segments`), R2
  (flight `below-state-vector-threshold`) and R4 to R7 (Tracking Station `tracking-station-expired`,
  `tracking-station-state-vector-expired`, `below-state-vector-threshold`,
  `gap-between-orbit-segments`; `IsWithinLifeChurnRemovalReason`) re-resolve with `Placed` allowed
  and, on `Placed`, keep the vessel (`MarkGhostVesselPlaced`: pid into the carrier set, stale conic
  bounds dropped, one Info `Map ghost mode switch: ... conic -> placed` line). Flight keeps Placed
  vessels in `flightPlacedMapVessels`; the always-run `RunFlightMapPlacedModePass` re-resolves each
  every frame and applies the conic (Segment, TerminalOrbit, EndpointTail through
  `UpdateGhostOrbitForRecording`, with the re-aim covering segment) or the state-vector orbit in
  place (`ClearGhostVesselPlaced`, `placed -> conic`), or removes it when the life ended (re-queued
  only for an active Re-Fly hold). The Tracking Station keeps them in
  `trackingStationPlacedTrajectories`; `RefreshTrackingStationGhost` routes a Placed index to
  `RefreshTrackingStationPlacedGhost`, which hands a terminal-orbit head to the create loop of the
  same tick (`placed-to-terminal-orbit`), since that scene drives a terminal-orbit vessel with no
  stored bounds (since step 9 it switches in place, next section). On `TerminalOrbit` or
  `EndpointTail` past the end, outside a loop, the two Tracking Station `expired` reasons keep the
  vessel as well and put it on the end orbit (`ShouldStayOnEndOrbitInPlace`, Info `Map ghost stays
  on its end orbit`): the camera and the selected row belong to the vessel, and a new one on the
  same orbit has neither. Only where the create loop would draw it. `continuation-taken-over` and
  the loop window teardown still remove; the flight chain re-point is a mode switch since step 9.
- A flight ghost on its recorded samples (`flightStateVectorOrbitTrajectories`) goes over to its
  conic where a coast stored as an orbit begins (`TryFindCoastSegmentForStateVectorGhost`: an
  OrbitalCheckpoint section with a segment over the head): a state-vector update is refused there,
  so it had no icon until the next samples (todo MAP-ICON-MISSING-ON-A-COAST-AFTER-SAMPLES).
- The vessel, its pid, name and type never change across a switch, so nothing keyed on them needs
  a refresh; the target, focus and the Tracking Station row survive a gap or a threshold crossing.
  The name / type refresh of PR 3072 (`RefreshGhostProtoNamesAndTypes`) runs at the step 9 chain
  re-point, the first switch that changes the recording behind a vessel.
- A Placed ghost has a ghost pid, so it joins the Director's population (`ShadowRenderDriver.RunFrame`
  walks `GhostMapSceneBase.GhostPids`, which is `ghostMapVesselPids`): an ascent or an orbit-transfer
  burn that used to be a pid-0, proto-less recording drawn by the Driver walk now has its
  non-orbital leg drawn through the owned TracedPath path (`TracedPathTreatment.TryDrawOwnedLeg`).
  The legs drawn must be the same; the readings owed are AIR-1 and V22M with `line-blink` 0.
- The stores (`placedCarrierGhostPids`, `flightPlacedMapVessels`, `trackingStationPlacedTrajectories`)
  are cleared with each ghost map vessel, by `RemoveAllGhostVessels`, `ResetForTesting` and
  `ResetBetweenTestRuns`, and the two index-keyed ones shift with the committed list
  (`ShiftIndexKeyedPresence`).

### Ground endings and split flights (map icons step 9, 2026-12-08)

- The presence gate (todo MAP-ICON-GROUND-ENDINGS) is `IsTerminalStateEligibleForGhostProtoPresence`
  over the recording's OWN ending (`ResolveGhostProtoPresenceTerminal`; a linked old tip reads as a
  chain middle, null): open, Orbiting, Docked, SubOrbital, Landed, Splashed and Destroyed pass;
  Recovered, Boarded, Disassembled and an ending this build does not know are refused. Its five
  readers: `TryDecideMapPresenceTerminalGate` (the resolver), the flight ghost-created gate
  (`HandleFlightGhostCreatedMapPresence`), the Tracking Station marker veto (`protoIconPossible`),
  the polyline's stay read (`read.NoMapVesselEver`) and the forward arc's pid-0 branch
  (`ShouldForwardDrawCurrentArc`). The chain-terminal borrow
  (`ResolveMapPresenceEligibilityTerminal`) and `IsTerminalStateEligibleForMapPresence` are gone; the
  chain SEGMENT borrow (`ResolveMapPresenceChainSegments`) stays. The terminal-orbit fallback and the
  chain-tip vessel (`ShouldCreateGhostMapVesselForChainTip`) keep
  `IsTerminalStateEligibleForTerminalOrbitMapPresence`: a ground ending has no orbit to carry them.
- A Landed or Splashed ending's life includes its surface hold, last sample to its end
  (`IsInsideSurfaceHold`, the placement resolver's own window). A ghost whose real vessel is still
  to spawn past its end (warp-deferred or held) keeps its map vessel: an Orbiting ending on its end
  conic (`ShouldRetainMapConicForTerminalRealSpawn`), a Landed or Splashed one Placed at its final
  pose (`ShouldHoldPlacedForTerminalRealSpawn` -> `TryHoldPlacedForTerminalRealSpawn`, pid in
  `placedFinalPoseHoldPids`, released when the life resumes or the vessel goes). The placement pass
  turns a `PastEnd` frame into the final recorded pose (end UT, then last sample;
  `ShouldPlaceAtFinalPose`, `ResolveFinalPoseUTs`) for a held ghost only. A terminal-branch ghost
  whose line is held underground past its end keeps Fallback (the plain marker where the resolver
  places it), because its last recorded point is stale once the clock passes the end.
- One map vessel per chain. Flight: when a later chain member is to get a map vessel and the earlier
  member owns a live one, the vessel moves to the new member in place
  (`TryRepointChainMapVessel`, pure `DecideChainRepoint`): the old index keys are dropped, the vessel
  is tracked under the new index and chain owner, the new member's source is applied as a mode
  switch (Placed, conic or state vector), `RefreshGhostProtoNamesAndTypes("chain-repoint")` runs
  once, and one Info `Chain map vessel re-pointed:` line is written. A loop replay, or a source a
  create would refuse, keeps the remove and create (`RemoveAndCreate`). A new member with no source
  at its start waits in `flightPendingMapVessels`; when the earlier member's ghost is destroyed, the
  waiting one's create is tried first, while the vessel is still there to move
  (`HandMapVesselToPendingChainSuccessor`). Tracking Station: the live
  resolves (lifecycle create, startup create, Placed refresh) pass `oneOwnerPerChain`, so a chain
  member past its own end whose later member took the vessel over
  (`TryDecideSuccessorTookOverPastEnd`) resolves `None` with `chain-continued` instead of borrowing
  the later member's coast; the direct wrapper keeps the old answer for the pure cells. The
  Tracking Station re-points too: the refresh holds the removal of a branch-0 chain member past
  its own end while a later member of its chain has no vessel
  (`ShouldDeferTrackingStationChainRemoval`, `TakeDeferredTrackingStationChainRemovals`; never for
  a loop replay or `placed-to-terminal-orbit`), the create loop of the same tick hands that vessel
  to the later member in place when its source is one a create accepts
  (`TryRepointTrackingStationChainGhost`, the same `DecideChainRepoint` and mode switch, Info
  `Chain map vessel re-pointed (tracking station):`), and a held removal no member took over is
  applied after the loop with its own reason. The same Vessel keeps its pid, row selection, map
  focus and target. The split-vs-unsplit parity table (`ChainSplitParityTests`)
  pins equal icon count and position for a crash, a landing, an orbit and a transfer.
- One map vessel per ship, past the end (todos TS-GHOSTS-OF-DOCKED-AND-EVA-LEGS,
  TS-GHOST-OF-TERMINATED-VESSEL). The player-level rule: a finished flight keeps a ghost on the map
  only while its ship would still be sitting where the flight left it. The ghost goes when a later
  recording flies the ship on (the next piece of its chain, the merged ship after a dock or a
  boarding, the same ship after an undock, an EVA or a later Fly / Switch-To), at the moment that
  recording starts, and from the moment the player terminated or recovered the ship. A ship parked
  in orbit and flown again later keeps its ghost in between, and a rewind to before a Terminate
  shows it again. The one decision is `TryDecideVesselGonePastEnd`, read by the terminal fallback
  gate, the `oneOwnerPerChain` block and the Tracking Station refresh removal: the same-launch
  lookup, then `TryResolveStructuralSuccessor` (`chain-continued` / `branch-continued`), then the
  earliest removal row (`EffectiveState.EarliestVesselRemovalRowUTLive`, `vessel-removed`). A loop
  replay is exempt.
- The Tracking Station `Placed -> terminal orbit` hand-off switches in place
  (`TryApplyTerminalOrbitInPlace`: the seed orbit applied to the same vessel, its conic bounds
  cleared), falling back to `placed-to-terminal-orbit` when no seed resolves.
- The per-recording end spawn (`ParsekFlightSpawnHost.SpawnVesselOrChainTip`, non-chain branch)
  captures the ghost map vessel's target and map focus before the spawn
  (`CaptureFlightSpawnHandoffState`, FlightGlobals read in a `NoInlining` core) and, when a fresh pid
  spawned (`ShouldRestoreFlightSpawnHandoff`), restores them on the spawned vessel
  (`RestoreFlightSpawnHandoffState`, reason `end-spawn`).

### Loop groups: one icon per replayed vessel (map icons step 10, 2026-12-08)

- One icon per replayed vessel (todo MAP-ICON-LOOP-GROUPS). The placement pass
  (`GhostIconPlacementPass.DecideCarriers`, before any placement of the frame) describes every
  recording-index ghost through `GhostMapPresence.TryDescribeIconCarrierMember` (in window or not,
  over `ResolveTrackingStationSampleUT`, and its group key) and hands the set to the pure
  `GhostIconCarrier.Decide`. A group is a loop replay's chain (`chain:<id>`) or, for a loop unit
  with a descent trigger, the unit's descent members (`descent:<owner>`; `ResolveGroupKey`, a
  `GroupKey` value spelled that way only in the log lines, so the per-frame decision builds no
  string; `Decide` works in a tally dictionary the pass owns and clears, and the pass skips it when
  no member is grouped or out of its window); a non-looped ghost and an ungrouped loop member are their own group. The carrier is the in-window
  descent carrier (`ResolveIconCarrierDescentIndex`, the flight engine's own
  `ResolveFlightDescentIconCarrier`) when it is in the group, else the highest in-window index.
  Every other member gets a visibility: `LoopHidden` out of its window, `CarrierHidden` in its
  window but not the carrier. A list-hidden member is placed `Hidden` (`BuildHiddenRecord`, branch
  `loop-hidden` / `carrier-hidden`), and its visibility rides on the `GhostIconPlacement` record
  (`IsListHidden(pid)`). Overlap cycles are not grouped: each cycle is its own copy.
- A loop member outside its window keeps its map vessel. Flight passes 2 and 3 and the placed-mode
  pass call `KeepMapGhostHiddenOutOfLoopWindow` (VerboseRateLimited `Loop member map vessel kept
  hidden:`, its rate key cached per index and its text built only when written, so the per-tick
  call allocates nothing) where they used to tear the vessel down and requeue it every cycle; the Tracking Station
  refresh does the same for a `mission-loop-out-of-window` reason (`IsLoopOutOfWindowReason`). The
  vessel keeps its pid, so a target or a row selection is not lost by a cycle. A member out of its
  window at scene load is still not created until its window opens.
- In flight the engine destroys a loop unit member's ghost mesh at its window exit (and rebuilds it
  at a cycle change), and its `OnGhostDestroyed` used to remove the map vessel before any pass saw it
  out of window (GS-13 `2026-12-08_1323`, V23M `_1328`). The destroy now carries why
  (`GhostLifecycleEvent.LoopHide`: `OutOfWindow` from `HideUnitMemberOutsideWindow`, `CycleRebuild`
  from the cycle change, `None` from every other destroy), and
  `HandleFlightGhostDestroyedMapPresence` keeps the vessel when pure
  `ShouldKeepMapVesselOnGhostDestroyed` holds: an `OutOfWindow` hide the map clock also reads as out of
  window (so the placement pass shows it Hidden; an in-window engine hide such as a descent hand-off
  still removes it), or a `CycleRebuild`, while the recording plays and no Re-Fly session suppresses
  it (Verbose `Loop member map vessel kept at ghost destroy:` / `not kept at ghost destroy:`). The
  index joins `flightLoopKeptMapVessels`; the next window's ghost create re-shows the same vessel and
  forces the reseed (`TryReshowLoopKeptMapVessel`, Verbose `re-shown at ghost create:`); the always-run
  sweep (`RunFlightLoopKeptMapVesselSweep`, pure `DecideLoopKeptMapVesselRelease`) removes it once the
  keep stops holding: `loop-ended` (no unit member any more), `playback-disabled`, `session-suppressed
  subtree` (Info `Kept loop member map vessel released:`). Empty set, no work. A Recordings-tab loop
  needs none of this: the engine keeps its ghost through the pause and reuses it at the next cycle.
- One map vessel per looped chain. Step 9's chain re-point (`DecideChainRepoint`) kept the remove and
  re-create for a loop replay, because then every member's vessel was rebuilt at each window anyway;
  with the keep it re-points a loop replay too, on the new member's loop epoch shift (only the
  loop-aware pending create resolves it, so the ghost-created handler still defers a loop member).
  Inputs from `ResolveChainRepointLoopInputs`: whether either side replays on a loop clock
  (`IsLoopReplayIndex`), whether the owner is in its loop window (the placement pass's clock), and
  whether the new member is later in the chain. An owner kept out of its window, or an earlier owner
  still in it, hands the vessel over; an owner still in its window keeps it from an earlier member
  (`Wait`: the new member stays pending, VerboseRateLimited `Chain map vessel re-point waits:`), so
  the icon stays on the highest in-window piece, the carrier rule. The cut keeps one pid, the cycle's
  last piece keeps it Hidden through the pause, and the next cycle's first piece takes it back
  (`Chain map vessel re-pointed: ... loop=True ownerInWindow= loopShift=`). The Tracking Station does
  the same in its create loop: `TryRepointTrackingStationChainGhost` takes, for a loop replay with no
  deferred removal, the vessel another chain member keeps (`FindTrackingStationLoopChainOwner`, a member
  out of its window first), now seeded on the loop epoch shift. The nav target and the map focus
  survive the cuts; in the pause the group shows no copy, so the hand-off rule below still clears them.
- A list-hidden ghost leaves the stock lists. `Patches/GhostListHiddenPatch.cs`: a Prefix on
  `SpaceTracking.ConstructUIList` removes it from `trackedVessels` (the field only that method reads),
  and a Postfix on `MapViewFiltering.CountVessels` takes it out of its filter bucket
  (`ResolveFilterBucket` mirrors stock's switch, `SubtractHidden` floors at 0). When the list-hidden
  set changes, the pass rebuilds the Tracking Station list and calls `MapViewFiltering.RefreshCounts`
  (`RefreshStockLists`). The map focus cycle needs no change: `PlanetariumCamera.targets` never
  holds a ghost map vessel.
- Hand-off. A pid entering list-hidden is checked for the nav target and the map camera focus
  (`HandOffFocusFromListHiddenGhost`, pure `DecideHiddenHandoff`): with a carrier in the group the
  target and focus move to the carrier (`icon-carrier-handoff`), otherwise the target is cleared and
  the camera retargets as for a dying ghost. The Tracking Station selected row is not moved.
- Log lines: `Icon carrier: group= carrier=pid previous= descentCarrier=` (Verbose, on a change),
  `Icon carrier: group= has no member in window`, `List-hidden ghosts changed: scene= entered=
  left= now=`, `Hidden ghost handoff:` (Info), `Tracking Station list built: vessels= rows=
  ghostsHidden=`, `Map filter counts: N list-hidden ghost(s) taken out`, and the pass summary's
  `loopHidden= carrierHidden= contestedGroups=`. Gates: `GhostIconCarrierTests`,
  `FlightMapPassPhaseTests`, `LoopMapVesselKeepTests`, `TrackingStationChainRepointTests`, the
  in-game `TrackingStationLoopGhostRow_LeavesTheListOutsideItsWindow` (H23), and the GS-13 / V23M
  re-point, carrier (`previous=-` only) and kept-hidden requirements, SLM-2's kept pause.

### No ghost line for a ghost the player cannot see (todo MAP-FORWARD-LINE-OF-LIVE-VESSEL, 2026-12-21)

- The Driver walk draws nothing for a committed recording whose ghost the flight engine would not
  show now: one shared decision, `GhostPlaybackLogic.ResolveMapLineGhostHideReasonForRecording`
  (pure core `ResolveMapLineGhostHideReason`), composing the engine's predicates in its order:
  the historical gate (`PlaybackScopeTracker.IsHistoricalNeverReplayed`, read never noted; the
  active Re-Fly tree is exempt), the external-vessel suppression (`ShouldSkipExternalVesselGhost`)
  and the predicted tail beside its live vessel (`ShouldHidePredictedTailGhostForScene`). A loop or
  loop-unit member is never hidden by it. It is resolved once per recording per frame
  (`BeginMapLineHideFrame` / `ResolveMapLineHide`) and fed into
  `DecidePolylineWalkInclusion(ghostVisible, ...)`, so a hidden recording draws no traced leg, no
  owned TracedPath leg, no forward run and no leg-less run entry, in FLIGHT and the Tracking
  Station; the forward pass also refuses a chain run whose member holding the head is hidden
  (`FindRunMemberHoldingHead`; at a seam where two members hold the head, the shown one decides).
  Frame line token `ghostHidden=` (appended last, so regexes over the older tokens still match).
  The answers of the walk's first frame in a scene print as one line
  (`Polyline ghost lines at scene entry: ... hidden=N historical=a external=b predictedTail=c
  hiddenRecs=...`, at most 12 ids); a later change prints a per-recording
  `Polyline ghost line hidden|shown:` line.
- The walk's suppression set in FLIGHT is exactly what the flight engine skips by list
  membership (`GhostMapPresence.ComputeFlightMapSuppressedRecordingIds`: superseded and
  rewind-retired recordings, and the active Re-Fly session's suppressed recordings except the
  origin's companion debris the engine still renders), refreshed on a committed-list change and
  every 0.25 s. It never holds the Tracking Station's hide of a parent whose continuation started: in
  flight the parent's ghost replays past its children (a kerbal left on the surface by an EVA).
  The Tracking Station keeps reading its own cache (`SelectPolylineSuppressedIds`).
- The walk and the Tracking Station's non-proto marker read the answer through one call,
  `GhostMapPresence.ResolveMapLineGhostHideReasonNow` (the active Re-Fly marker and the live vessel
  lookup), so line and marker agree (`ParsekTrackingStation.ClassifyAtmosphericMarkerSkip(..., ghostHide)`, reason `GhostNotVisible`,
  summary token `ghostNotVisible=`), after the proto gate, so a ghost the player cannot see draws
  neither line nor marker, and a ghost map vessel keeps `ShouldDrawNonProtoMarkerForGhost` as its
  decision (still a superset of its line hide).

### A docked looped ship disappears on the map too (looped station dock review E3, 2026-12-12)

- Owner ruling Q4 of the looped station dock: the ghost docks with the live station and
  disappears. `ResolveTrackingStationSampleUT` reports `renderHidden` for a member the station
  approach rule hides (`GhostPlaybackLogic.IsUnitMemberHiddenByStationApproach`: a member after the
  dock, or a timing-only carrier docked early, while the live station exists), the same predicate
  the flight engine hides its 3D ghost by. It is asked right after the fall extension and before
  the descent branch, so every surface above follows it as an out-of-window member: no ghost map
  vessel created, an existing one kept hidden (`LoopHidden`), no marker, no polyline. The Space
  Center asks the same predicate in `ParsekKSC.UpdateUnitMemberKsc`. The live station is read
  through `GhostPlaybackLogic.SceneStationApproachLiveQuery` (`SceneStationLiveQuery`, the
  positioner's identity rule, one reading per station per frame UT). Inert on a unit with no
  station approach plan. The carrier's map icon is not skewed onto the 3D ghost's approach
  (todo LOOPED-DOCK-LIVE-STATION, review follow-up E3). Gates: `StationApproachPlanTests`
  (SceneHide partial).

### Stock per-frame work a ghost map vessel skips (todo MAP-ICON-FRAME-COST, 2026-12-11)

`Patches/GhostMapStockCostPatches.cs` (PR #3149), ghost map vessels only (the camera drone and
every real vessel run stock unchanged), each skip behind one pure decision (`GhostMapStockCost`):

- Physics precalculation (`GhostPrecalcFastPathPatch`): an unloaded, packed, airborne ghost with a
  ready UPDATE-mode orbit driver runs stock's packed-branch writes in stock order, less `CheckKill`
  (already skipped for ghosts), the recorder Postfix (a no-op for a ghost pid) and
  `Vessel.UpdatePosVel` while nothing reads it: every tick while the ghost is a target, once at the
  moment it becomes one (`GhostTargetPosVelRefreshPatch`), else once every `PosVelRefreshFrames`
  (50) physics ticks staggered by pid. Any other shape (loaded, unpacked, landed, no or unready
  driver) runs stock.
- Orbit nodes (`GhostOrbitNodeSkipPatch`): `DrawNodes` always updates the vessel icon node and
  leaves out an AN / DN / Ap / Pe `NodeUpdate` only when stock would answer hidden and the node
  already is hidden, inactive, not hovered and not pinned. Every ghost renderer shows the vessel
  icon alone (`GhostMapPresence.GhostConicDrawIcons` = `OBJ`, what stock gives a vessel nobody
  selected; owner request 2026-12-17, todo GHOST-ORBIT-NODE-MARKERS), so a ghost's Ap / Pe and
  AN / DN nodes are always hidden and always skipped; `GhostConicDrawIconsTests` reds on a
  production write of `ALL` or `OBJ_PE_AP`.
- One rate-limited `GhostStockSkip` summary line of cumulative counts; measured by the FrameProbe's
  stock timers (`design-autotest-command-seam.md`).

### The playback tick box is a whole-presence gate (GUI-P1, 2026-09-14)

A recording whose per-recording playback tick box (Recordings tab, column 0) is UNTICKED has
no presence on ANY render surface. Before this, `GhostMapPresence*.cs`, `ParsekTrackingStation.cs`
and the map renderers never read `Recording.PlaybackEnabled`, so only the flight-scene ghost
honoured it and the map icon, the orbit line, the Tracking Station row and the trajectory
polyline all survived an unticked box. The operator ruling of 2026-09-14 made the checkbox mean
what its tooltip said.

- The shared pure predicate is `GhostMapPresence.IsMapPresenceHiddenByPlaybackToggle(IPlaybackTrajectory)`
  and the single reason string is `GhostMapPresence.TrackingStationGhostSkipPlaybackDisabled`
  (`"playback-disabled"`), deliberately distinct from `"suppressed"` so a log reader can tell a
  player's choice from a derived visibility state.
- FOUR arms, one per draw authority, each at that authority's own pure classifier:
  `ResolveMapPresenceGhostSource` declines with the reason (no ProtoVessel means no icon, no
  stock orbit line and no Tracking Station row - Parsek builds no rows, so a row exists iff the
  proto does); `GetTrackingStationGhostRemovalReason` returns it so an ALREADY-materialized proto
  retires on the next lifecycle tick; `ParsekTrackingStation.ClassifyAtmosphericMarkerSkip` gains
  `AtmosphericMarkerSkipReason.PlaybackDisabled`, which is the one TS surface that outlives the
  retired proto; and `GhostTrajectoryPolylineRenderer.ClassifyPolylineStaticSkip` gains
  `PolylineStaticSkipReason.PlaybackDisabled`, because the polyline is a SEPARATE draw authority
  and retiring the proto does not retire the line. The flight-map ghostless fallback marker
  (`ParsekFlightMapMarkers.DrawMapMarkers`) carries the gate explicitly although it is covered transitively
  (it only draws where the polyline OWNS the phase, and the gated Driver walk publishes no
  ownership for a hidden recording).
- `ResolveMarkerDrawDecision` / `ShouldDrawNonProtoMarkerForGhost` are UNCHANGED, and must stay
  so: they take only a `uint ghostPid`, the decision must remain a SUPERSET of the line-hide, and
  a recording-keyed suppression belongs at an EARLIER gate rather than as a fourth disjunct
  flipped false.
- Do NOT fold the predicate into the `suppressedIds` set `FindTrackingStationSuppressedRecordingIds`
  builds, however cheap that looks: the same set gates the Tracking Station SPAWN HANDOFF, so
  folding it in would silently suppress the recording's CAREER effect. That effect is deliberately
  out of scope - the Space Center terminal-vessel spawn still fires for a hidden recording (Bug
  #433, `ParsekKSC`'s visibility-only reject) and `GhostPlaybackLogic.ShouldFireHiddenPastEndCompletion`
  still completes it. Hiding a ghost is a view decision; rewriting a career is not.
- The single writer is `RecordingStore.SetRecordingPlaybackEnabled`, which all five UI
  affordances (row toggle, select-all header, the two group headers, the chain block) route
  through, and which raises `RecordingStore.RecordingPlaybackEnabledChanged`. Per-frame producers
  need no subscription - they read the flag every pass, which is what makes the restore immediate
  and leaves no cached hidden state to clear. `ParsekTrackingStation` DOES subscribe, only to
  force its 0.25 s proto-lifecycle tick to run NOW, the same treatment a committed-list mutation
  gets. The writer deliberately does not bump `StateVersion`: that version keys committed-LIST
  index caches and a visibility flip invalidates none of them.
- OBSERVABILITY, and one instrument had to change for the claim to be readable at all. Each
  gate logs once per (surface, recording) CHANGE through
  `GhostMapPresence.LogMapPresencePlaybackSuppressedOnChange` (`VerboseOnChange`, never
  per-frame), and the per-frame aggregates carry a bucket:
  `ParsekTrackingStation.AtmosphericMarkerSummary.PlaybackDisabled` and
  `ParsekFlightMapMarkers.MapMarkerSummary.PlaybackDisabled`. Both buckets are part of their `HasSignal`, and
  that is the point rather than a detail: those summaries are suppressed entirely when the pass
  has NO signal, so with EVERY recording hidden there was nothing else to count and a `drawn=0`
  reading was UNREACHABLE by construction - measured on harness run `2026-09-14_2133`, which red
  on exactly that while the product was already correct. The bucket restores the signal and makes
  the line say WHY it drew nothing.
- Live proof: `harness/scenarios/GUI-9-playback-toggle-map-scope.toml`. Unit tests cannot see map
  or TS presence; that lane gates the hide half on `drawn=0 ... playbackDisabled=<n>` over a
  243-recording corpus and the sequence on the op's own `changed=` / `total=` echoes. Two
  cadence traps it paid for: the aggregate is rate-limited at 2.0 s, so a map-view window
  shorter than that emits nothing at all (the lane now holds the hidden view open past the
  interval), and a RecordingId carries no prefix - 32 bare hex characters, unlike a
  RewindPoint's `rp_`.

### The map line follows the Mission Profile section (owner rulings 2026-12-01 and 2026-12-03)

As built in steps 3 to 7 of `docs/dev/design-map-lines-by-section.md` (2026-12-04 / 05, PRs
#3021, #3025, #3031, #3038), which holds the contract, its logging and its lanes; this is the
summary. It replaced the 2026-12-01 window rule (draw from the icon to the next new orbit, todos
MAP-PASSED-SEGMENTS-DRAWN and MAP-FUTURE-ORBITS-DRAWN), whose "nothing passed, nothing of the next
orbit" holds between groups.

- The unit is a GROUP: the Mission Profile section the ghost's head is in (`MapLineGroups`, built
  per recording line from the shared section lookup and cached by its inputs), cut further only at
  a change of body and, inside an orbit section, where a maneuver changes the orbit. The edges are
  the Profile's: a departure opens its group at its first burn's start, an arrival closes its group
  at its last burn's end. One group draws at a time, nothing of the next one.
- Only the part ahead of the head draws: the forward run's window is `[head, group stop]`, traced
  legs are drawn from the head on (the head leg clipped through the run's stored answer), forward
  arcs from the head on (sample UTs kept from sampling), and seam bridges inside the group only.
  A seam bridge is one smooth curve from the leg's drawn end to a point on the conic, tangent to
  both, its length scaled by the gap, measured where the leg is drawn (todo
  MAP-SEAM-BRIDGE-SMOOTH-CURVES; contract `design-map-lines-by-section.md` 3.6).
- The line does not end where the recording was cut: the run holding the head takes the line's next
  recordings across branch points (an EVA out and back in, a staging, an undock) up to the group's
  stop (`MapLinePieces`, contract 2.6), and a coast flown under physics between two pieces of one
  orbit is drawn on that orbit, the kerbal outside included (`DecideLegInSpace`, contract 3.8). Not
  for a group on the ground or in the air, nor for a run with no group (todo MAP-LINE-ENDS-AT-EVA).
- A stay (an orbit the ghost stays in, bound and clear) is a full ellipse: stock's line when it
  shows at the head (the arc Prefix draws it whole while the live orbit is the stay's conic), else
  the forward pass's own ellipse from the stay's stored elements (`DecideStayEllipse`, with
  `DecideStockLineShowsAtHead` reading the line Postfix's own predicates). A stay with only a
  measured orbit keeps its traced line (todo MAP-STAY-ELLIPSE-FROM-MEASURED-ORBIT).
- The arc Prefix (`GhostOrbitArcPatch`) reads the forward run's stored answer for the frame and
  decides once (`MapLineGroups.DecideGhostArcDraw`): the full stay, a grouped open conic from the
  head to the group's stop, or today's clip with no answer.
- A recording with no traced legs enters the same window decision after the walk (the leg-less
  entry), so its stock line gets the run's answer too.
- Fallbacks keep the 2026-12-01 window and today's clip, decided per frame and logged (`Map group
  fallback:`, `Arc group fallback:`): a loop unit or looped playback (re-aimed arrivals with
  them), an overlap copy, a loop-shifted or epoch-shifted ghost, an EVA recording, a recording on
  no line or before its line, and an arc frame with no stored answer (`MapGroupFallback` holds the
  reasons).
- Not moved: map-vessel and Tracking Station eligibility, marker authority, the debris rule, the
  below-surface rule for a conic, and every must-not-regress item of section 12.

Lanes: `FRM-2-map-draws-no-passed-segments`, `FRM-3-map-lines-by-section`, FW-23, RF-7M and
V1-map-dwell-mun-orbit pin the groups, the full stay and the head clip; `FRM-5-map-line-across-eva`
(Tracking Station) and `FRM-6-flight-map-line-across-eva` (flight map) the line across an EVA;
`FRM-7-map-docked-pair-leaves` the docked stay that ends at the burn of the joined ships.

### The supply route overview line - RETIRED 2026-11-12

Owner ruling 2026-11-12 (todo ROUTE-LINE-DETACHED-SEGMENTS): a supply route's ship renders
exactly like a looped mission's ghost, through this file's renderer (the head-gated leg that
holds the icon, then the forward pass), and nothing draws a route segment detached from its
vessel icon. `Display/RouteTrajectoryLineRenderer.cs` and `RouteMemberRunExpansion.cs` (the
static overview of every recorded non-orbital leg of a route, drawn in its own map-camera
onPreCull slot) are deleted, together with the plumbing that existed only to arbitrate that
line against the ghost's own draw: the owned-leg span publish (`drewNonOrbitalLegSpans`), the
painted-mesh membership (`paintedLegSpans`), the two span predicates, the M-A7 co-draw probe
and the `showRouteLines` setting. `drewNonOrbitalLegRecordings` is unchanged and stays the
sole ownership source; `GhostMapPresence.NotePaintedRecordingLine` and its
`paintedRecordingIdsThisFrame` (the tracing-gated enqueue-intent set the line-blink coverage
guard reads) are a different thing and stay.

### Predicted continuation tails on the map (2026-09-08)

A recording that leaves the scene mid-flight gets a PREDICTED continuation tail
appended by `IncompleteBallisticSceneExitFinalizer`: one or more
`OrbitSegment`s with `isPredicted = true`, carrying ZERO trajectory points, that
run from the last recorded sample to the extrapolated terminal (typically a coast
clipped at atmosphere entry, then a ballistic descent to impact). Session
`2026-09-08_2317_refly-a-manual` measured that tail drawn by NOTHING on the map.
This section states which surface owns it.

**Who owns which piece.**

- The RECORDED span is unchanged: the polyline owns every recorded sample not
  claimed by an above-surface `OrbitSegment`, and the proto orbit line owns the
  above-surface conics. FIX #27 stands - a NON-predicted conic whose
  periapsis is below the body radius (the hyperbola below excepted) stays out of the orbital cover so its
  recorded descent samples draw as a leg.
- A PREDICTED tail conic whose own `[startUT, endUT]` span never reaches the body
  radius (the clipped coast) is ORBIT-OWNED: it enters the orbital cover, it is a
  forward-arc candidate, and it is a seam-bridge target, even though its periapsis
  is subsurface. It has no recorded samples to fall back on, so the FIX #27 leg
  compensation cannot apply to it; excluding it draws nothing at all.
- A RECORDED hyperbola whose periapsis is under the ground but whose own span stays above it
  (`IsEdgeConicAboveSurface`, 2026-12-23, todo MAP-APPROACH-AIMED-UNDERGROUND-HIDDEN) is
  ORBIT-OWNED too: an approach from the edge of the sphere of influence, or a steep escape to it, has
  no sample of its own body on the edge's side, so leaving it to a leg leaves a hole the Director
  fills with the orbit before it. The stock line then shows only the recorded window
  (`lineRule=clipped`). A recorded ellipse keeps the FIX #27 rule. A coast to or from a moon that one
  launch of a loop AIMED (`OrbitSegment.isAimedCoast`, set by `MoonBend.TryWriteSegment`, 2026-12-24) is
  ORBIT-OWNED on the same terms when it is an ellipse: the recorded samples follow another shape and stop at
  the edge or the burn, so without its orbit the Director held the ship on the moon it had left.
- A PREDICTED tail conic whose span DOES reach the body radius (the ballistic
  descent) is POLYLINE-owned and is drawn as a traced LEG, sampled from the conic
  itself through the same `ConicGapSampler` seam the interior gap fill uses. Its
  points are synthesized at render time; the recording's own lists are never
  touched.
- The gate is geometric, not flag-only: `isPredicted` selects WHICH population may
  be re-admitted to orbit ownership, and the span-above-surface test decides the
  piece. A predicted tail on a body whose gravitational parameter the provider
  cannot resolve fails CLOSED to the leg path, so it still draws.

**The recorded/predicted boundary.** The finalizer's anchor reseed moves a tail
segment's `startUT` BACKWARDS onto the last recorded sample. Measured on the session's
sidecar: the coast's original start was UT 1078.453 and the reseed moved it 0.400 s
back to UT 1078.0528, which is EXACTLY the last recorded sample's UT - not a fraction
of a second before it. There is therefore no overlap span, only a shared endpoint.

`IsInsideAnyOrbitalInterval` is inclusive at both ends, so once the coast is
orbit-owned that shared last sample is claimed by the arc and dropped from the
recorded leg. The recorded leg consequently ends at the PREVIOUS sample - one sample
interval (~3 s on this flight) before the arc starts. That hole is real, and it is
below `GapFillMinSeconds = 15`, so nothing bridges it; at the 540 km altitude where it
falls it is invisible, which is why it is stated here rather than fixed. The predicted
descent leg starts at the coast's end UT, so no chord is drawn across the coast. When
the coast is NOT orbit-owned (unknown gravitational parameter), the tail fill covers
coast and descent as one continuous leg instead; that is a degradation in shape, never
a hole. Both boundary shapes - the shared-endpoint one measured here, and a coast whose
`startUT` falls strictly BEFORE the last recorded sample - are pinned as fixture rows in
`GhostTrajectoryPolylineBuildTests`.

`TrajectoryMath.TryGetOrbitWindowForMapDisplay` deliberately MERGES a recorded
conic with an element-equivalent predicted continuation (its expansion runs through
`ExpandEquivalentOrbitWindow`, which does not compare `isPredicted`), because a
reseeded tail IS the same conic continuing and one arc is the correct picture.
The two neighbouring helpers keep the guard for different reasons and must not be
"made consistent" with it: `CoalesceSameOrbitFragments` REWRITES the recording, and
`TryExpandStoredSingleSegmentWindow` must identify one AUTHORED fragment from a
stored window. Pinned by `PredictedTailMapPresenceTests`.

**The coast and the descent stay two segments in every consumer** (todo
FAR-WATCH-PREDICTED-COAST-MAP-LINE, measured on FW-23 `2026-11-30_1802`). Player
rule: on the map, a ghost's predicted coast shows as an orbit line from its last
recorded point to atmosphere entry, and its fall from there to the ground as a
traced line, whether or not the ghost has a map vessel. The finalizer's coast and
descent are ONE conic split at atmosphere entry, so they are element-equivalent and
both `isPredicted`. The forward pass, the Director's `ChainAssembler` and the re-aim
assembler read the segment list through `CoalesceSameOrbitFragments`, which merged
that pair into one conic whose span reaches the ground: excluded from orbit
ownership, so the forward pass selected no arc, and a Destroyed ghost (no map
vessel, so no stock line either) showed its icon over a coast with no line under it
for the whole flight, while the polyline builder, which reads the raw list, gave the
same coast to the orbit line. `TrajectoryMath.CanCoalesceOrbitFragments` therefore
merges only two RECORDED fragments: the finalizer writes each predicted segment at an
event, never at a recording-mode transition, so it has no fragmentation to undo, and
its atmosphere-entry split is the boundary the ownership rule reads. Pinned by
`GhostTrajectoryPolylineBuildTests.PredictedTail_*` cells that go through the coalesce
(the earlier cells read `rec.OrbitSegments` directly, which is how the gap hid).

**A CHAIN resolves map presence from its EFFECTIVE TIP, never from the HEAD alone.**
An ordinary optimizer environment split cuts one flight into HEAD + TIP, and the
appended tail lands on the TIP. Map-presence source resolution reads the
recording it is handed, so a HEAD with zero segments answered `hasOrbitSegments=False`
at every tick, both segment-seeded ghost sources failed, and the pod was re-sourced
`orbitSource=state-vector-fallback` - an instantaneous ellipse it never flew.
The segment lookup inside `GhostMapPresence.ResolveMapPresenceGhostSource` and the
endpoint seed in `RecordingEndpointResolver.TryGetEndpointAlignedOrbitSeed`
therefore resolve their segment list through `EffectiveState.EffectiveTipRecordingId`
(`ResolveMapPresenceChainSegments`), which walks HEAD -> chain -> TIP -> supersede
-> fork. Three constraints on that routing, each load-bearing:

- It is SEGMENT-LOOKUP ONLY. `considerStateVector` and every skip-reason branch
  keep reading the recording's OWN `HasOrbitSegments`, so a HEAD inside its own
  recorded span still resolves through the state-vector path exactly as before.
  Widening those too would silently retire the HEAD's own map ghost.
- It is ADDITIVE. A recording that already has segments never consults the tip, so
  every non-chain recording is byte-identical.
- `state-vector-fallback` stays the fallback of last resort, unchanged. It is now
  reached only when neither the recording nor its effective tip offers a segment
  covering the UT.
- The ENDING no longer travels with the orbit (map icons step 9). Until then a
  recording that borrowed its tip's segments was map-eligible only if the tip's
  terminal was (`ResolveMapPresenceEligibilityTerminal`), so the climb HEAD of a
  split crash flight was refused like the unsplit flight. Since step 9 the unsplit
  crash flight keeps a map vessel, so the HEAD keeps its own ending and the one
  vessel per chain comes from the chain owner rule ("Ground endings and split
  flights"). The Tracking Station marker veto (`ShouldVetoMarkerForActiveOrbitSegment`)
  still does not fire for a recording the presence gate refuses.

The routing is mirrored on both consumers of the same resolution: the flight-map
path and the Tracking Station path share `ResolveMapPresenceGhostSource`, and the
KSC path shares `RecordingEndpointResolver`, so there is one seam and no
per-scene copy. One Verbose line per (recording, tip) change names head, tip and
the segment count found.

**Residual, stated rather than papered over.** Routing the segment lookup through
the effective tip does not by itself restore map presence at a UT that NEITHER
member's segments cover - in the measured session the HEAD's ghost sat at UT 191.1,
between the HEAD's end and the TIP's first conic at UT 216.7, and still resolves to
the state-vector path there. Whether a chain should hand map presence to its TIP's
own ghost at that point is a chain-visibility question, filed as
PREDICTED-TAIL-CHAIN-HEAD-HOLDS-MAP-PRESENCE and fixed 2026-11-07
(`docs/dev/done/todo-and-known-bugs-v11.md`). Since map icons step 9 a crash chain shows its map
vessel on every member ("Ground endings and split flights").

**Defect sites this section closes** (line numbers as measured on main c3d844ebe):

- `Display/GhostTrajectoryPolylineRenderer.cs:3269-3277`
  (`IsOrbitSegmentBelowSurface`) consulted by `ComputeOrbitalCoverIntervals`
  (`:3301`), `SelectForwardArcSegmentIndices` (`:3384`) and
  `AnyAboveSurfaceConicStartsAtOrAfter` (`:2339`); the compensating
  `FillFramelessGapsFromConics` (`:2933-2937`) is interior-only, so a tail after
  the last recorded point is neither arc nor leg.
- `GhostMapPresence.ResolveMapPresenceGhostSource` and
  `RecordingEndpointResolver.TryGetLastMatchingSegment` (`:318`) both read the
  handed recording's own `OrbitSegments`, which on a chain HEAD is empty.

**Ownership is unchanged by all of this.** `drewNonOrbitalLegRecordings` is still
published only on an ACTUAL draw, the forward pass is still purely additive and
publishes nothing, and the icon floor / `ghostsWithSuppressedIcon` /
`IsIconSuppressed` fallback is untouched. No new `MapRenderTrace` stamp site is
added.

**The icon and the line past the last recorded point (2026-11-21; before map icons step 9).** Until
2026-12-08 a flight whose ending the terminal gate then refused (Destroyed, Landed, Splashed) had
no map ProtoVessel, so two things stock would otherwise do for it did not happen
during its tail:

- The icon. The flight-map marker (`ParsekFlightMapMarkers.TryComputeGhostWorldPosition`)
  and the Tracking Station marker (`ParsekTrackingStation.ClassifyAtmosphericMarkerSkip`
  time gate + `TryResolveRecordingWorldPosition`) read the flat points only and
  clamped to the last sample, so the icon froze there for the whole tail (or the TS
  marker vanished with `OutsideTimeRange`). Past the last flat point both now resolve
  through `GhostPlaybackLogic.TryFindTailSegment` (the segment the flight mesh rides,
  `GhostPlaybackEngine.TryFindOrbitTailPlaybackSegment`, so icon and mesh agree) and
  `GhostPlaybackLogic.TryGetTailWorldPosition` (allocation-free `BallisticExtrapolator.TryPropagate`
  lifted once to world axes). The TS time gate is `GhostPlaybackLogic.IsInsidePointsOrTail`:
  inside the points, or on a tail up to the recording's end. The tail is inertial, so
  the loop body-fixed shift does not apply to it. The KSC ghost follows the same tail
  (`ParsekKSC.TryResolveKscTailPose`, branch `orbit-tail`, eased off the last point
  with the flight ghost's continuity blend).
- The line. The forward pass leaves the arc the head sits on to stock's
  `OrbitRenderer`; with no ProtoVessel nothing drew it. `ShouldForwardDrawCurrentArc`
  (no map pid AND a terminal the gate refuses) makes `SelectForwardArcSegmentIndices`
  include the current arc for that member. A member that has or may get a ProtoVessel
  keeps the old exclusion, so nothing double-draws. Ownership is still unchanged: the
  forward pass publishes no ownership.

**A predicted tail that starts past the bridge cap: the slide (owner ruling L5, 2026-11-21).**
When the first segment after the last recorded point is predicted and starts more than
`GhostPlaybackEngine.PredictedOrbitTailBridgeMaxGapSeconds` (30 s) after it, the gap is not
bridged (the predicted orbit may be a later, post-burn one and is never run backwards into the
gap). `GhostPlaybackEngine.TryFindPredictedOrbitTailSlide` names the gap, and every surface that
rides the tail slides the ghost from the last recorded point to the predicted path's start
across it: the flight mesh (`ParsekFlightGhostPositioner.PositionGhostOnPredictedTailSlide`,
reached through `PositionFromOrbit`; `ShouldUseOrbitTailPlayback` includes the slide), the
flight world-position resolver, the flight-map marker, the Tracking Station marker (the TS time
gate `IsInsidePointsOrTail` includes the slide) and the KSC ghost (branch `orbit-tail-slide`).
The shared math is `GhostPlaybackLogic.TryComputeTailSlideWorldPosition`: along the great circle
between the two body-relative directions, with monotone cubics on the angle and on the radius
seeded from the endpoint velocities (both ends matched, no overshoot, the radius never below the
lower end, the long way round when both ends move that way). The predicted conic is evaluated
only at its own start. The slide writes no velocity to the interpolation result, so no FX runs
on a stale velocity; the attitude eases from the last recorded one to the tail's. A last point
in a Relative section, on another body, or a recorded next segment keeps the hold. The flight
slide re-applies its pose body-fixed (a `SinglePoint` ghost-pos entry), not through the Orbit
entry that would rebuild the tail start.

**One placement resolver for both plain icons (2026-12-05, map icons plan step 3).** The
flight-map marker and the Tracking Station marker (with its focus target, selection and the
ghost CommNet node's sample branch) no longer resolve the icon separately: both construct a
`GhostMapPlacementResolver` (`Controllers/`, pure `Plan` + `[NoInlining]` shell `TryResolve`)
and call nothing else. The rules, in order: nothing outside the recording's span, the tail
included; the orbit tail, then the slide below; a moment of at most 0.5 s left out beside a recorded
orbit is on that orbit (`OrbitAcrossShortHole`), or, for a launch on orbits of its own, on its own
one there or else on the samples (`GhostMapPresence.NoOrbitOfItsOwn`), turned like the samples after
it past a wait of the launch at the end of that orbit (`OrbitAcrossShortHole.OnTheMap`); an
`OrbitalCheckpoint` stretch is refused (a
conic phase, the stock icon's), except a short one between two other sections, at most
`ShortCheckpointBridgeMaxSeconds` (2 s) from the end of the one before to the start of the one
after, which the flat samples place across (`IsShortCheckpointBridge`, todo
MAP-ICON-STALE-FLIGHT-MESH-POSE: a 0.66 s on-rails moment dropped the icon to its conic for two
frames; the rule lives in `Trajectory/ShortCheckpointBridge.cs`, and the Director chain
(`ChainAssembler`, no StockConic segment for such a checkpoint's conic) and the polyline cover
(`ComputeOrbitalCoverIntervals` with the recording's sections, so the leg spans it) read the same
rule, so the stock line never shows for it, todo MAP-LINE-SHORT-CHECKPOINT-STOCKCONIC-FLASH); a
Relative stretch only through `bodyFixedFrames` that cover the
UT (`ParsekFlight.BodyFixedPrimaryCoversPlaybackUT`), never clamped; otherwise the flat points
joined between the two samples around the UT as the flight ghost is (the straight line, or the curve of
`CoastArc`; `ResolveSampledPosition`, 2026-12-29), never past the first or last sample, with a
Relative endpoint read through `FlatPointFrameDispatch` or refused; a recording that ended
Landed or Splashed holds its last sample up to its end (`TryGetSurfaceHoldUT`; the Tracking
Station marker's time gate reads the same span through `IsInsidePlacementSpan`), any other ending
with no tail shows nothing there. A refusal inside the recording still rides the drawn polyline
where it owns the phase (`ShouldRidePolylineOnRefusal`: the polyline draws a frameless orbit
checkpoint stretch through its conic gap fill), in both scenes. The flight scene adds the 3D
model's pose ahead of these through a probe (`TryResolveMeshPose`: a positioned visible model,
unless the polyline owns the phase, and only on the frame the engine wrote its position,
`GhostPlaybackState.positionedFrame` stamped by the flight positioner after each write and
compared with the current frame by `IsMeshPoseFresh`; the engine positions in
`ParsekFlight.Update`, the placement pass reads in `LateUpdate` and the plain marker in `OnGUI`
of the same frame. A stale model, which in the rotating world frame is millions of metres off
far from the planet, is refused and the recorded pose kept; todo
MAP-ICON-STALE-FLIGHT-MESH-POSE). In a loop or route whose launch is aimed again (a transfer, a moon's
course change, a cut transfer) the recorded samples lie on the path of the recorded flight, so where
the launch in the air has an orbit at that time the marker is on it instead (source `AimedOrbit`,
pure `OnAimedOrbit`; the caller finds the orbit with `GhostMapPresence.AimedOrbitAt`, the list the map
line draws, for an overlapping copy on that copy's own launch). It never replaces a refused checkpoint
(the stock icon is on the same orbit) nor the way to a predicted tail that starts later. The orbit after the
last sample stays an `OrbitTail` and is read from the launch's own orbit too, as the flight ghost and the line
read it: the placed icon stands there until the line of the climb has gone, a quarter of a second at any warp
(todo MAP-ICON-ON-THE-RECORDED-TAIL). `MarkerMatrixTests` holds the marker and the placed icon to the flight
ghost over every situation row (todo MAP-MARKER-OFF-THE-AIMED-COAST). The Tracking Station used to answer the lower bracket
sample (a stepping icon) and to fall back to the nearest section; the flight marker used to clamp
inside a docking stretch's body-fixed frames. The marker ride (`TryAnchorMarkerToPolyline`) is
unchanged; the polyline decide pass's published head joins as a source ahead of the samples in
step 5. The bullets above name the two old resolvers as they were on 2026-11-21.

**What a gap in the chain draws (2026-12-25, todo MAP-KEEPS-THE-OLD-ORBIT-AFTER-A-JUMP).** A gap keeps the
intent of the frame before it, so a seam between two parts never blinks. But a gap can last for hours: a coast whose
orbit dips under the ground is in no segment of the chain (FIX #27) and, with no samples, in no traced run. The chain
lists those coasts (`GhostRenderChain.LeftOutCoasts`, on the sample as `LeftOutCoast`) and
`GhostRenderDirector.Decide` drives such a coast on its own orbit, however the clock came there: by a jump, by fast warp,
from the orbit before it or after a scene load. So it has a seed from its first frame, the map vessel is not left on the
orbit of the frame before, and the forward pass draws the way to the ground. The one exception is a held traced leg, the
burn flown into that coast: it stays, as its path is drawn on over the coast to the next flown leg. With nothing flown
after the coast (`BeforeGap` is empty) the burn does not stay, and the coast is on its own orbit (2026-12-29). In every other gap a held conic must run up
to the gap (`GapStartUT`, within one sample, `ProximityRateSelector.MidInterval`); one the ship has left is dropped with its
seed (`ShadowRenderDriver.DropConicLeftBehind`). With nothing to hold, or another flown leg than the one the gap begins
after, a gap that begins after a flown leg is decided as that leg (`GhostSample.BeforeGap`), as it would had a frame
fallen on it: fast warp can step from the orbit before a burn to the moment between the burn's last sample and the next
orbit (todo MAP-LINE-OUT-ONE-FRAME-AT-A-SHORT-BURN). An orbit before the gap is not drawn that way (over a long gap the
ship has left it), nor is a leg nothing follows. The polyline Driver then keeps that leg drawn, and owned, although its
last sample lies behind the head (`GhostTrajectoryPolylineRenderer.FindGapLeg`): the run ahead stops where the next orbit
starts (`ResolveDrawStopUT`), so nothing else is painted in the gap. It reads where the Director's path of the same frame
ends (`ShadowRenderDriver.TracedPathEndUTThisFrame`), so the leg goes the moment the orbit takes over. It is not
kept on a coast the chain leaves out (`GhostSample.LeftOutCoast`), and its end is never the place of the icon: past it the
polyline publishes no head (`GhostTrajectoryPolylineRenderer.IsHeadOnLeg`), so the icon stands where the recording has the
ship (todo MAP-ICON-STANDS-AT-THE-END-OF-A-BURN). `MarkerMatrixTests` puts every gap of every situation row after every
orbit of its flight.

**A looped predicted crash turns with the planet (owner ruling R4b, 2026-11-21).** A loop cycle
evaluates an orbit tail at its loop UT, so the inertial tail sits where it was in space while
the planet has turned under it by the replay offset. A predicted path that ends on the ground
(`GhostPlaybackLogic.IsGroundEndingPredictedTail`: Destroyed, Landed or Splashed, the final
orbit segment predicted on the same body) is turned with the planet by
`ResolveTailPlanetTurnSeconds` (playback UT minus now, plus the replay's phasing derotation of
its points), read each frame from the body's surface frame (`TryResolveTailPlanetTurn`: the
equator probe under `ShiftLongitudeDegrees`, never cached across frames). Position, continuity
anchor, attitude and surface velocity turn together, and a turned pose re-applies body-fixed.
Flight mesh (loop states only, `state.loopCycleIndex >= 0`) and the KSC ghost. On the map and in
the Tracking Station (read 2026-12-10, todo LOOP-FALL-KSC-TS-SINGLE-COPY): the polyline draws a
ground-reaching predicted conic as body-fixed points sampled at their own instants, so a looped
fall below the atmosphere and the icon placed on its head are already turned. Every display
`Orbit` the map builds from such a segment (the map vessel's reseed `ApplyOrbitToVessel` and
creation orbit, the Director drive before `StockConicTreatment.SeedAndDriveLive`, the polyline's
forward arcs, bridge samples and conic anchor seams, the probe references) seeds from
`GhostPlaybackLogic.TurnMapTailSegment`: a copy whose node longitude is shifted like a body-fixed
longitude (`ShiftLongitudeDegrees(LAN, drawnUT - liveUT)`), which is the same rigid turn about the
spin axis, and the placement resolver's orbit-tail and slide placements (plain markers, icon
fallback) take the same turn (`ResolveMapTailPlanetTurnSeconds`, 2026-12-10, options A and B).
The map's turn carries the map's own body-fixed shift (`MapBodyFixedShiftSeconds`), which since
2026-12-22 is the flight positioner's: the replay offset on an orbit-only body, else the phasing
knob's shift (`LoopTurnBack.KnobShiftSeconds`, the only part a fall's own body takes), never both.
A Relative section takes its anchor's turn; an anchor that is a station the loop is timed to takes
the ship's own, named by live pid or by the station's recording in the same tree
(`FillLoopTurnBackDrawnWith`, todo LOOP-MAP-MARKER-OFF-BESIDE-A-STATION). Past an arrival timed for a
moon it takes the ship's own turn whatever the anchor, as the later pieces of that launch read it over
the ground (`WithLaunchTurn`, `OrbitArrivalTurn.ReadRelativeOverTheGround`).
So the conics, the markers, the polyline fill and the flight mesh agree. A surface that takes the
knob by parameter (the markers' samples) must not add the struct's. Stored segments,
seeds and every identity comparison stay raw. Orbiting tails are unchanged.
A leg flown past a moon between two turned legs takes the same turn, and the fall body's shift,
when that moon stands over the planet's ground (`ResolveTailTurnBody`, Ike over Duna;
2026-12-22, todo ABANDONED-STAGE-ASTEROID-AND-MULTI-SOI-LOOP): the turned legs meet the moon where
it is now. Any other leg around another body stays unturned.

**The coast lead (a direct hop's extra laps, todo ROUTES-FINISH-1-0-6 C3).** During such a run the
loop clock waits at one recorded instant of a coast while the ship flies whole laps of its orbit.
Which segment, section or window applies is asked at the held loop time; only the place on the orbit
is read at loop time plus the lead. On the map the lead goes into the epoch shift
(`GhostMapPresence.ResolveMapLoopEpochShift`, `live - (effUT + lead)`), for a vessel on a recorded
segment or endpoint tail only: one value through the whole hold, one hold longer after it, so the
icon glides at the live rate with no re-seed. The stored bounds take the whole hold in
(`WidenCoastHoldBounds`), the same two live instants before, in and after it; a window of a lap or
more draws the stock full ellipse. Every segment refresh goes through `DriveGhostOrbitForLoopSample`
(source gate `CoastLeadDrawingTests`). The plain markers, the icon placement pass and the Space
Center take the lead with the loop turn-back (`ResolveSampleLoopTurnBack`, `LoopTurnBack.OrbitUT`).
A station approach's carrier is drawn ahead of or behind the loop clock (its skew), inside the hold
too, where every instant reads the same recorded UT. So its lead is the corrected instant's: the
sample is exactly the held UT and the lead carries the skew. The caller names the clock it sampled
(`CoastLeadClock`): `Map` (default, the skew in 0.25 s steps, `ResolveStationApproachMapUT`), `Flight`
(the flight ghost's own instant) or `Plain` (the Space Center, no skew). The epoch shift then moves
only by those steps. A caller that moves a loop UT itself before it asks gets no lead.
The probe's recorded-segment parity check finds no segment at `live - shift` during a hold and stands
down there; its other checks run.
