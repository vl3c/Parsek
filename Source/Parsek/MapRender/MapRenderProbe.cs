using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// End-of-frame truth probe for the map / tracking-station render path,
    /// folded in from the <c>GhostRenderStateProbe</c> prototype and gated on the
    /// <c>mapRenderTracing</c> setting (via <see cref="MapRenderTrace.IsEnabled"/>).
    /// Off by default; when disabled every <see cref="LateUpdate"/> is a
    /// null-check plus a bool check and returns with no reflection, sampling, or
    /// allocation.
    ///
    /// <para>Reads the ACTUALLY RENDERED state per tracked ghost
    /// (<see cref="OrbitRendererBase"/> enabled / drawMode / drawIcons, the
    /// <c>VectorLine.active</c> truth read through the public
    /// <see cref="OrbitRendererBase.OrbitLine"/> property,
    /// <see cref="OrbitDriver"/> orbit body / sma / ecc,
    /// and <see cref="Vessel.GetWorldPos3D"/>) and emits:
    /// <list type="bullet">
    /// <item>Tier-A <c>FirstPosition</c>: the probe-derived MVP variant, emitted
    /// once on the first end-of-frame truth read for a pid (world position + orbit
    /// body/sma/ecc, no decision hook, no recordingId).</item>
    /// <item>Tier-B change-based truth: one <c>MapRenderTrace</c> line per field
    /// only when that field changes for a pid (so a 1-frame toggle out and back is
    /// two lines, steady state is one line then quiet).</item>
    /// <item>Tier-C anomalies: <c>icon-jump</c> (world-position delta exceeds the
    /// orbit-derived expected motion, floored by the prototype's fixed threshold)
    /// and <c>line-blink</c> (<c>line.active</c> toggled within N frames). Decided
    /// by the pure predicates <see cref="MapRenderTrace.IsIconJump"/> /
    /// <see cref="MapRenderTrace.IsLineBlink"/>.</item>
    /// </list></para>
    ///
    /// <para>Read-only: never mutates renderer / orbit / line state. Placed at
    /// <see cref="DefaultExecutionOrderAttribute"/> 10000 so the LateUpdate runs
    /// AFTER <c>OrbitRendererBase.LateUpdate</c> (order 0, where
    /// <c>GhostOrbitLinePatch.Postfix</c> runs) and after the polyline Driver
    /// (order -50). Iterates <see cref="GhostMapPresence.ghostMapVesselPids"/>
    /// directly and resolves each pid via <see cref="FlightGlobals.FindVessel"/>,
    /// so the enabled-path cost is O(ghosts). Per-pid state is cleared on scene
    /// transition so a stale previous world position does not fire a spurious
    /// jump on a tracking-station &lt;-&gt; flight switch.</para>
    /// </summary>
    [DefaultExecutionOrder(10000)]
    [KSPAddon(KSPAddon.Startup.Instantly, true /* once */)]
    internal sealed partial class MapRenderProbe : MonoBehaviour
    {
        private static readonly CultureInfo ic = CultureInfo.InvariantCulture;
        private static MapRenderProbe instance;

        // Soft rate-limit on the jump anomaly so a runaway hyperbola fling cannot
        // flood the log; we still get a discrete event per distinct teleport
        // every ~0.5 s real time at worst.
        private const double JumpAnomalyMinIntervalSeconds = 0.5;

        // Soft rate-limit on the icon-off-orbit anomaly. Unlike a jump (a discrete
        // event), an off-orbit icon is a PERSISTENT condition - it would fire every
        // frame - so this throttles to one line per pid per second while the icon
        // sits off its line, enough to read the angle without flooding.
        private const double OffOrbitAnomalyMinIntervalSeconds = 1.0;

        // Soft rate-limit on the Phase-0 recorded-vs-rendered parity-drift anomaly. Like the off-orbit
        // anomaly it is a PERSISTENT condition (a faithful member drawing the wrong geometry diverges every
        // frame), so throttle to one line per pid per second; the detailed window EmitAnomaly opens still
        // refreshes every divergent frame.
        private const double ParityDriftAnomalyMinIntervalSeconds = 1.0;

        // Number of UTs the rendered orbit (and the matching recorded reference orbit) is sampled at across
        // its visible span for the FAITHFUL parity diff. Mirrored from
        // RenderGeometrySampler.DefaultOrbitSampleCount so the probe + the pure helper agree.
        private const int ParityOrbitSampleCount =
            Parsek.MapRender.RenderGeometrySampler.DefaultOrbitSampleCount;

        // Soft rate-limit on the in-window per-frame full snapshot (phase=Snapshot). A persistent
        // anomaly keeps the detailed window open continuously, so an un-throttled snapshot floods
        // the log per-frame for the whole stretch. Sample at ~2 Hz per pid - enough to capture the
        // motion through a window while collapsing a sustained anomaly from per-frame to ~2/s; the
        // on-change truth lines still record every transition exactly.
        private const double SnapshotMinIntervalSeconds = 0.5;

        // Per-pid truth state, all cleared on scene change so a stale entry never
        // fires a spurious anomaly across a TS <-> flight transition. The probe
        // tracks last-value strings locally (rather than leaning on ParsekLog's
        // VerboseOnChange dict) so the scene-change clear is a single Clear() and
        // the just-reset suppression is exact.
        private readonly Dictionary<uint, Vector3d> prevWorldPos = new Dictionary<uint, Vector3d>();
        // Review N18: the last rendered-orbit epoch that PASSED the synth-parity baked-epoch gate, per
        // pid. Lets the epoch-gate skip classifier name the reseed transient (orbit still baked to the
        // PRIOR seed's epoch) instead of logging it UNEXPLAINED. Cleared with the rest of the per-pid
        // state on scene switch.
        private readonly Dictionary<uint, double> lastBakedSynthEpochByPid = new Dictionary<uint, double>();
        // Body-relative (orbit-frame) position per pid = GetWorldPos3D - referenceBody.position.
        // This is the icon-jump DECISION quantity. prevWorldPos above is retained only to log
        // the raw-world delta as context (so a re-test shows the frame contamination magnitude).
        // Measuring the jump in the orbit's own reference-body frame cancels the floating-origin
        // and reference-body world motion that otherwise dominates a distant ghost's raw world
        // delta at high warp (KSP builds an on-rails vessel's world position as
        // referenceBody.position + orbitRelative, so the body-relative delta IS the orbital arc).
        private readonly Dictionary<uint, Vector3d> prevBodyRelPos = new Dictionary<uint, Vector3d>();
        // The world-frame regime each prevBodyRelPos was sampled in (RotatingFrameCompensation): in
        // KSP's rotating frame (pad / low altitude) the world axes turn with the main body, so the next
        // step carries the previous vector forward by the frame's turn before differencing. Kept and
        // dropped with prevBodyRelPos.
        private readonly Dictionary<uint, RotatingFrameSample> prevBodyRelFrame =
            new Dictionary<uint, RotatingFrameSample>();
        // This pass's world-frame regime, read once per LateUpdate.
        private RotatingFrameSample frameThisPass;
        // Reference-body name backing the body-relative position per pid, so an SOI crossing
        // (e.g. Kerbin -> Sun) is detected and the cross-frame body-relative delta suppressed.
        private readonly Dictionary<uint, string> lastIconJumpBody = new Dictionary<uint, string>();
        // The loop shift each prevBodyRelPos was drawn at: it tells which launch of a loop the icon stood for.
        private readonly Dictionary<uint, double> prevLoopShift = new Dictionary<uint, double>();

        // Per-pid pose history of the icon-teleport check across Placed frames (map icons step 6b):
        // whether the last sample was Placed, the pose it showed (the record pose on a Placed frame,
        // the icon on a conic one), the recorded clock of a Placed pose, and the history speed the
        // next step is bounded by (MapRenderTrace.NextPlacedMotionHistorySpeed). A value struct:
        // one write per ghost per frame, no allocation. Cleared on scene change and on a body gap.
        private struct PlacedMotionState
        {
            public bool Placed;
            public Vector3d Pose;
            public double SampleUT;
            public double HistorySpeed;
            public RotatingFrameSample Frame;
        }
        private readonly Dictionary<uint, PlacedMotionState> placedMotion =
            new Dictionary<uint, PlacedMotionState>();
        private readonly Dictionary<uint, string> lastLineActive = new Dictionary<uint, string>();
        private readonly Dictionary<uint, string> lastRendererEnabled = new Dictionary<uint, string>();
        private readonly Dictionary<uint, string> lastDrawIcons = new Dictionary<uint, string>();
        private readonly Dictionary<uint, string> lastBodyOrbit = new Dictionary<uint, string>();
        // Last-sampled proto-icon suppression truth per pid (ghostsWithSuppressedIcon membership), so the
        // suppressed<->restored flip emits ONE on-change EVENT (surface=ProtoIcon) carrying recId + the
        // before->after. The probe already iterates every ghost each frame and reads IsIconSuppressed as an
        // anomaly guard, so this is a single extra dict read; no new observer. Cleared on scene switch.
        private readonly Dictionary<uint, string> lastIconSuppressed = new Dictionary<uint, string>();
        // Frame of the last line.active toggle per pid (for the blink predicate).
        private readonly Dictionary<uint, int> lastLineToggleFrame = new Dictionary<uint, int>();
        // Reference-body name at the last line.active toggle per pid, so the blink predicate can tell a
        // legitimate cross-segment / SOI-seam toggle pair (line off on one orbit, on on the next body's
        // orbit) from a true same-geometry flicker. Without this, a Kerbin-escape -> Sun-heliocentric
        // handoff under high warp compresses two correct toggles below the frame window and reads as a blink.
        private readonly Dictionary<uint, string> lastLineToggleBody = new Dictionary<uint, string>();
        // The VERDICT stamped at each pid's LAST line.active toggle: was it the dark half of a window
        // transition (WindowExitOff), the lit half (InsideWindowOn), or neither (Other, the fail-closed
        // bucket)? The blink exemption requires BOTH halves of a toggle pair to be proven, and the
        // detector only ever sees one of them on the current frame - so the other must have been
        // stamped when it happened. Both edge directions occur in the archive: the V8 eve straddles
        // raise on the DARK edge (this frame is the WindowExitOff, the prior toggle must have been the
        // InsideWindowOn), while all three V10 dres raises are RE-ACTIVATION edges (lineActive=True
        // prevActive=False sinceFrames=1, this frame is the InsideWindowOn and the prior toggle was the
        // before-body-frame-start one frame earlier).
        //
        // Stamped at EVERY toggle, so a stale verdict can never outlive its pair, and absence means the
        // pid's first toggle rather than "unknown". ACCEPTED COST of stamping at every toggle: a
        // DEGENERATE read landing mid-pair is itself a toggle (the truth value is a string, so any
        // inequality counts) and overwrites the verdict with Other, which makes the following edge
        // RAISE. That is over-raising on an unknown read - the same fail-closed policy the
        // offWindowCovered accounting applies to degenerate frames, never under-raising.
        // See MapRenderTrace.ResolveWindowTransitionExempt.
        private readonly Dictionary<uint, MapRenderTrace.LineToggleVerdict> lastLineToggleVerdict =
            new Dictionary<uint, MapRenderTrace.LineToggleVerdict>();
        // The clock at the last toggle, for a line that went dark for a TracedPath leg; NaN for any other toggle.
        // Stamped at every toggle like the verdict. See MapRenderTrace.ResolveTracedPathReturnExempt.
        private readonly Dictionary<uint, double> lastTracedPathDarkUT = new Dictionary<uint, double>();
        // The last frame the map was open on.
        private int lastMapOpenFrame = -1;
        // Pids whose CURRENT proto-orbit-line DARK WINDOW has had at least one frame that NOTHING
        // covered - the line read inactive and the trajectory polyline painted no line at all for that
        // recording. Membership is the blink predicate's dark-vs-not discriminator: a window that never
        // appears here had a line painted end to end (either the by-design ownership handoff - the
        // proto line MUST hide while the polyline owns - or the inter-leg stretch where the run legs and
        // arcs carry the trajectory while the current orbit is a meaningless per-frame reseed), while a
        // window that does appear is a real gap where the map went dark for this ghost. Accumulated per
        // frame through the pure MapRenderTrace.NextOffWindowUncovered, read on the off->on edge,
        // cleared there and on scene change. See V1-REPLAY-LINE-BLINK.
        private readonly HashSet<uint> lineOffWindowUncovered = new HashSet<uint>();
        // Reusable scratch for the departed-pid sweep below (cannot mutate a dictionary while
        // enumerating it). Allocated once; only ever non-empty on a frame where a ghost went away.
        private readonly List<uint> pidPruneScratch = new List<uint>();
        // Universal time at the previous sample per pid. The icon-jump expected-motion model uses the ACTUAL
        // per-frame UT advance (currentUT - prevSampleUT) instead of Time.unscaledDeltaTime *
        // TimeWarp.CurrentRate, which under-counts the real on-rails warp step by ~20x at high warp and
        // produced false icon-teleports on short-period / eccentric orbits. Cleared on scene change.
        private readonly Dictionary<uint, double> prevSampleUT = new Dictionary<uint, double>();
        // Unity frame of the previous sample per pid, so the conic step that crosses a time jump is
        // measured over the jump's clock span (MapRenderTrace.ResolveIconStepDeltaUT). Cleared with
        // prevSampleUT.
        private readonly Dictionary<uint, int> prevSampleFrame = new Dictionary<uint, int>();
        // Pids whose proto icon was SUPPRESSED on the PREVIOUS sample. While suppressed the proto is parked
        // at a clamped endpoint UT and HIDDEN; the first visible frame after suppression lifts re-propagates
        // it to its live phase. Read by the position check (off-orbit), which is skipped on that one lift
        // frame; the motion checks read hiddenLastSample below. Cleared on scene change.
        private readonly HashSet<uint> suppressedLastSample = new HashSet<uint>();

        // Per-pid: the icon was not drawn at the previous sample, by the suppression flag or by
        // drawIcons=NONE (MapRenderTrace.IsIconHidden). The motion checks judge a step only between two
        // drawn samples. Cleared on scene change.
        private readonly HashSet<uint> hiddenLastSample = new HashSet<uint>();
        // Soft rate-limit timestamps for the per-pid jump anomaly.
        private readonly Dictionary<uint, double> lastJumpEmitRealtime = new Dictionary<uint, double>();
        // Soft rate-limit timestamps for the per-pid in-window per-frame snapshot.
        private readonly Dictionary<uint, double> lastSnapshotEmitRealtime = new Dictionary<uint, double>();
        // Soft rate-limit timestamps for the per-pid icon-off-orbit anomaly.
        private readonly Dictionary<uint, double> lastOffOrbitEmitRealtime = new Dictionary<uint, double>();
        // Soft rate-limit timestamps for the per-pid Phase-0 recorded-vs-rendered parity-drift anomaly (a
        // PERSISTENT condition, like icon-off-orbit, so it must not fire every frame).
        private readonly Dictionary<uint, double> lastParityDriftEmitRealtime = new Dictionary<uint, double>();

        // Per-PASS faithful-parity accounting (stack-review S2): reset at the top of every LateUpdate
        // pass, accumulated by TrySampleAndEmitFaithfulOrbitParity, emitted as ONE rate-limited summary
        // after the per-pid loop (house batch-counting convention). Makes a silent oracle stand-down
        // (every ghost skipping) distinguishable from a clean measurement in a sign-off log.
        private readonly Dictionary<string, int> faithfulParitySkipCounts =
            new Dictionary<string, int>(System.StringComparer.Ordinal);
        private int faithfulParitySampledCount;
        private int faithfulParityOverCount;

        // Per-PASS seam-endpoint (ENCOUNTER-GEOMETRY) accounting - the SAME shape as the faithful-parity
        // counters directly above, reset in the same place, emitted as a sibling summary right after
        // theirs. Added because the instrument shipped without it and immediately demonstrated why it
        // was needed: across five re-flights the seam raise fired zero times and no log surface could
        // distinguish "the geometry is sound" from "the lens never evaluated a seam". The answer had to
        // be derived offline from covering-segment lines plus the fixtures' .prec chains, and it was the
        // second one - the clock sat in each recording's LAST OrbitSegment every frame, so the capture
        // bailed on no-cross-body-successor before measuring anything. See the accounting block in
        // Parsek.MapRender.SeamEndpointOracle, which owns the pure guard + formatter.
        private readonly Dictionary<string, int> seamEndpointSkipCounts =
            new Dictionary<string, int>(System.StringComparer.Ordinal);
        private int seamEndpointEvaluatedCount;
        private int seamEndpointOutsideSoiCount;
        private int seamEndpointNotOfferedCount;
        // A1 cutover-instrument: soft rate-limit timestamps for the per-pid SYNTHESIZED-mode (rendered conic
        // vs the Director's intended re-aimed seed) parity-drift anomaly. SEPARATE from the faithful dict so
        // a faithful drift and a synthesized drift on the same pid do not suppress each other. PERSISTENT
        // condition (a re-aim draw bug diverges every frame), so throttled like the faithful one.
        private readonly Dictionary<uint, double> lastSynthParityDriftEmitRealtime =
            new Dictionary<uint, double>();
        // A1 cutover-instrument: soft rate-limit timestamps for the per-RECORDING polyline-leg parity-drift
        // anomaly (rendered VectorLine points vs the recorded leg surface track). Keyed by RecordingId (legs
        // are per-recording, NOT per-pid - they are not in ghostMapVesselPids). PERSISTENT (a mis-anchored
        // leg diverges every frame it draws), so throttled to one line per recording per second.
        private const double PolylineParityDriftAnomalyMinIntervalSeconds = 1.0;
        private readonly Dictionary<string, double> lastPolylineParityDriftEmitRealtime =
            new Dictionary<string, double>(System.StringComparer.Ordinal);
        // Soft rate-limit timestamps for the per-pid polyline-orbit-overlap anomaly (a PERSISTENT
        // condition through a whole burn, so it must not fire every frame).
        private readonly Dictionary<uint, double> lastPolylineOverlapEmitRealtime = new Dictionary<uint, double>();
        // Phase 8e S0: soft rate-limit timestamps for the per-RECORDING unaccounted-drawn-recording
        // anomaly (Instrument 1). Keyed by RecordingId, not pid, because the drawn set is RecordingId-
        // keyed and a drawn recording may be proto-LESS (pid 0). A PERSISTENT condition (would fire every
        // frame), so throttled to one line per recording per second; cleared on scene change.
        private const double UnaccountedAnomalyMinIntervalSeconds = 1.0;
        private readonly Dictionary<string, double> lastUnaccountedEmitRealtime =
            new Dictionary<string, double>(System.StringComparer.Ordinal);
        // Pids that have already had their Tier-A FirstPosition event emitted on
        // the first end-of-frame truth read for that pid. Cleared on scene change
        // alongside the other per-pid state, so re-entering a scene re-emits a
        // fresh FirstPosition for the rebuilt ghost (matching the prevWorldPos
        // reset semantics).
        private readonly HashSet<uint> firstPositionEmittedPids = new HashSet<uint>();

        void Awake()
        {
            if (instance != null) { Destroy(gameObject); return; }
            instance = this;
            DontDestroyOnLoad(gameObject);
            GameEvents.onGameSceneSwitchRequested.Add(OnGameSceneSwitchRequested);
        }

        void OnDestroy()
        {
            if (instance == this)
            {
                instance = null;
                GameEvents.onGameSceneSwitchRequested.Remove(OnGameSceneSwitchRequested);
            }
        }

        // Clear per-pid truth state on scene transition so a stale prevWorldPos
        // carried across a TS <-> flight switch does not fire a spurious
        // icon-jump on re-entry (design-review fix (a)). The first sample after
        // this clear is the per-pid just-reset frame.
        private void OnGameSceneSwitchRequested(
            GameEvents.FromToAction<GameScenes, GameScenes> action)
        {
            ClearAllPerPidState();
            // Also flush MapRenderTrace's pid-keyed stores (detailed windows + line/render intents) so they
            // do not grow unbounded across the AppDomain lifetime; mirrors this probe's own per-pid reset.
            MapRenderTrace.Reset();
            // Drop the reconciler's per-pid intent-reconcile rate-limit timestamps too. NOTE (Phase 8): the
            // intent-vs-old-truth comparator (CheckIntentAgainstOldTruth) was UNWIRED from this probe, so in
            // production these dicts are never populated and this Clear is a harmless no-op; it is kept
            // defensive (and the method stays referenced by GhostRenderReconcilerTests, which DO populate it).
            Parsek.MapRender.GhostRenderReconciler.ClearRateLimitState();
            // Phase 8e S0: drop any S0 coverage state straddling the scene switch (per-frame-cleared by its
            // producer, so this is belt-and-suspenders against a switch landing mid-frame). Diagnostic-only.
            GhostMapPresence.ClearFrameCoverageSets();
            ParsekLog.Verbose(MapRenderTrace.Tag,
                string.Format(ic,
                    "probe per-pid state cleared on scene switch from={0} to={1}",
                    action.from, action.to));
        }

        private void ClearAllPerPidState()
        {
            prevWorldPos.Clear();
            prevBodyRelPos.Clear();
            prevBodyRelFrame.Clear();
            lastIconJumpBody.Clear();
            prevLoopShift.Clear();
            placedMotion.Clear();
            lastLineActive.Clear();
            lastRendererEnabled.Clear();
            lastDrawIcons.Clear();
            lastBodyOrbit.Clear();
            lastIconSuppressed.Clear();
            lastLineToggleFrame.Clear();
            lastLineToggleBody.Clear();
            lastLineToggleVerdict.Clear();
            lastTracedPathDarkUT.Clear();
            lineOffWindowUncovered.Clear();
            prevSampleUT.Clear();
            prevSampleFrame.Clear();
            suppressedLastSample.Clear();
            hiddenLastSample.Clear();
            lastJumpEmitRealtime.Clear();
            lastSnapshotEmitRealtime.Clear();
            lastOffOrbitEmitRealtime.Clear();
            lastParityDriftEmitRealtime.Clear();
            lastSynthParityDriftEmitRealtime.Clear();
            lastPolylineParityDriftEmitRealtime.Clear();
            lastPolylineOverlapEmitRealtime.Clear();
            firstPositionEmittedPids.Clear();
            lastUnaccountedEmitRealtime.Clear();
            lastBakedSynthEpochByPid.Clear();
            seenSeedByPid.Clear();
            ClearSeamCrossingState();
        }

        void LateUpdate()
        {
            // Off by default: never do per-frame per-ghost reflection in normal
            // play. When disabled this is a single bool check and returns.
            if (!MapRenderTrace.IsEnabled)
                return;

            // Only sample in map-capable scenes.
            GameScenes scene = HighLogic.LoadedScene;
            if (scene != GameScenes.FLIGHT && scene != GameScenes.TRACKSTATION)
                return;

            // NOTE: no early return on an empty ghost-pid set. The per-RECORDING captures below (the
            // drawn-recording accounting, the descent snapshot, and the polyline leg parity lens) cover
            // PROTO-LESS recordings - a save whose only recording is atmospheric has polyline legs but
            // zero entries in ghostMapVesselPids, and the old early return silently blinded exactly the
            // lens meant to watch it (stack-review S3). The per-pid loop over an empty set is a no-op.
            var pids = GhostMapPresence.ghostMapVesselPids;
            int ghostCount = pids != null ? pids.Count : 0;

            int frame = Time.frameCount;
            // Before the ghosts are read, so that this frame counts too.
            if (MapView.MapIsEnabled)
                lastMapOpenFrame = frame;
            double currentUT = CurrentUT();
            // Routed through the MapRenderTrace seam so the floating-origin
            // suppression frame honours FloatingOriginFrameOverrideForTesting.
            int foShiftFrame = MapRenderTrace.LastFloatingOriginShiftFrame();
            double realtime = UnityRealtimeSinceStartup();
            frameThisPass = RotatingFrameReader.Read();

            // Iterate the ghost-pid set directly and resolve each pid to its
            // Vessel via the PersistentVesselIds dict lookup, so the enabled-path
            // cost is O(ghosts), not O(all vessels) (design-review fix (b)).
            int sampled = 0, resolveMisses = 0;
            faithfulParitySampledCount = 0;
            faithfulParityOverCount = 0;
            faithfulParitySkipCounts.Clear();
            // Seam-endpoint pass accounting resets in lockstep with the parity one (same pass, same
            // per-ghost loop below feeds both), so each summary describes exactly this LateUpdate.
            seamEndpointEvaluatedCount = 0;
            seamEndpointOutsideSoiCount = 0;
            seamEndpointSkipCounts.Clear();
            seamEndpointNotOfferedCount = 0;
            BeginSeamCrossingFrame(pids);
            if (pids != null)
            {
                foreach (uint pid in pids)
                {
                    Vessel v;
                    if (!FlightGlobals.FindVessel(pid, out v) || v == null)
                    {
                        resolveMisses++;
                        CountSeamEndpointNotOffered(Parsek.MapRender.SeamEndpointOracle.SkipVesselUnresolved);
                        continue;
                    }
                    Sample(v, pid, frame, currentUT, foShiftFrame, realtime);
                    ObserveSeamCrossing(v, pid, frame, currentUT);
                    sampled++;
                }
            }

            // Drop the whole per-pid LINE history for any pid that is no longer a tracked ghost, so a
            // destroyed-and-recreated ghost starts from a clean slate instead of inheriting the dead
            // incarnation's last line state. Ghost pids are craft-baked and reused (see the persistentId
            // note in CLAUDE.md), so a teardown/respawn inside the 8-frame blink window is routine at
            // high warp rather than exotic. Without this the stale prevActive manufactures a phantom
            // toggle on the first frame back, and - since the dark-window verdict GATES a raise, where
            // the older dicts only fed one - the stale verdict then resolves it wrongly in EITHER
            // direction: a stale "covered" swallows the new incarnation's real blink, a stale poison
            // reds its first clean window. Cheap and tracing-gated: on almost every frame nothing has
            // departed and the scratch list stays empty.
            if (lastLineActive.Count > 0)
            {
                pidPruneScratch.Clear();
                foreach (var kv in lastLineActive)
                    if (pids == null || !pids.Contains(kv.Key))
                        pidPruneScratch.Add(kv.Key);
                for (int i = 0; i < pidPruneScratch.Count; i++)
                {
                    uint gone = pidPruneScratch[i];
                    lastLineActive.Remove(gone);
                    lastLineToggleFrame.Remove(gone);
                    lastLineToggleBody.Remove(gone);
                    lastLineToggleVerdict.Remove(gone);
                    lastTracedPathDarkUT.Remove(gone);
                    lineOffWindowUncovered.Remove(gone);
                    placedMotion.Remove(gone);
                }
            }

            ParsekLog.VerboseRateLimited(MapRenderTrace.Tag, "probe-frame-summary",
                string.Format(ic,
                    "probe frame summary frame={0} ghosts={1} sampled={2} resolveMisses={3}",
                    frame, ghostCount, sampled, resolveMisses),
                5.0);

            // Faithful-parity pass accounting (stack-review S2): one rate-limited summary per the house
            // batch-counting convention, so a sign-off log distinguishes "the oracle measured N ghosts and
            // read clean" from "the oracle skipped everything" (the loop-ghost lookup blindness survived
            // three sign-off runs because every skip was silent). Emitted only when the pass touched the
            // lens at all.
            // The key is class-split (sampled vs skip-only) like the seam-endpoint one below: a pass
            // whose every ghost skipped (all Placed, say) must not shadow the next sampling pass.
            if (faithfulParitySampledCount > 0 || faithfulParitySkipCounts.Count > 0)
            {
                ParsekLog.VerboseRateLimited(MapRenderTrace.Tag,
                    MapRenderTrace.ResolveFaithfulParitySummaryRateKey(faithfulParitySampledCount),
                    MapRenderTrace.FormatFaithfulParitySummary(
                        faithfulParitySampledCount, faithfulParityOverCount, faithfulParitySkipCounts),
                    5.0);
            }

            // Seam-endpoint (ENCOUNTER-GEOMETRY) pass accounting: the sibling of the parity summary
            // above, and for the same reason one step further along. The parity summary exists so a
            // silent oracle is distinguishable from a clean one; the seam lens shipped WITHOUT one and
            // promptly proved the point - five re-flights, zero raises, and the only way to learn that
            // every frame had bailed on `no-cross-body-successor` (drive clock parked in the recording's
            // last OrbitSegment) was to reconstruct it offline from the .prec chains. With this line a
            // reader sees, per pass, how many destination-approach checks actually ran and why the rest
            // did not. The guard is NOT optional - see SeamEndpointOracle.ShouldEmitPassSummary: an emit
            // on a ghostless frame would prime the shared 5 s rate-limit key at scene entry and swallow
            // every real reading on a lane that quits a few seconds later (the probe-frame-summary
            // failure mode). Both counters are only ever touched from inside the per-ghost capture, so
            // passing the guard means at least one ghost was on the map on this frame.
            if (Parsek.MapRender.SeamEndpointOracle.ShouldEmitPassSummary(
                    seamEndpointEvaluatedCount, seamEndpointSkipCounts.Count))
            {
                // The key is CLASS-SPLIT (measured vs skip-only), not one shared key: a pass that
                // reached the lens and measured nothing must not shadow the first pass that actually
                // measured. See SeamEndpointOracle.ResolvePassSummaryRateKey for the V12A measurement
                // that forced this.
                ParsekLog.VerboseRateLimited(MapRenderTrace.Tag,
                    Parsek.MapRender.SeamEndpointOracle.ResolvePassSummaryRateKey(
                        seamEndpointEvaluatedCount, SumSkips(seamEndpointSkipCounts),
                        seamEndpointNotOfferedCount),
                    Parsek.MapRender.SeamEndpointOracle.FormatPassSummary(
                        seamEndpointEvaluatedCount, seamEndpointOutsideSoiCount, seamEndpointSkipCounts),
                    5.0);
            }

            // --- Phase 8e S0 Instrument 1: accounted-vs-drawn coverage assertion ---
            // Once per frame (NOT inside the per-pid loop above - a drawn recording may be PROTO-LESS,
            // i.e. pid-0, and therefore absent from ghostMapVesselPids). For EVERY recording the
            // autonomous polyline walk drew this frame, confirm it is ACCOUNTED: its RecordingId maps to
            // a proto-bearing pid (the Director's enumerated set, bridged into the RecordingId domain) OR
            // it is in the proto-less coverage set the walk populated. A drawn recording in NEITHER is a
            // deletion-blocker - the legacy ownership cannot be deleted until this is silent. The whole
            // LateUpdate is already IsEnabled-gated; the per-recId soft rate-limit below keeps a
            // persistent unaccounted recording from flooding the log (the condition holds every frame).
            AssertDrawnRecordingsAccounted(currentUT, realtime);

            // --- Descent render-window per-frame FULL map-object snapshot ---
            // When the polyline Driver (exec-order -50, earlier this frame) published a descent render window
            // (Loiter = the loiter orbit, Descent = the descent-to-landing), dump EVERY rendered map object this
            // frame: all active scene orbit lines (the full FlightGlobals.Vessels walk, not just tracked ghosts)
            // and every live Parsek polyline leg / forward arc (which are NOT in ghostMapVesselPids, so the
            // per-pid loop above never sees them). Deliberately UN-rate-limited per-frame inside the window so a
            // stray / extra trajectory line that renders for only a few frames is caught; the window itself
            // bounds the volume to the loiter + descent phases. No-op every other frame.
            if (MapRenderTrace.TryGetDescentRenderWindow(
                    frame, out string descentPhase, out string descentRecId))
                EmitMapSceneSnapshot(frame, currentUT, descentPhase, descentRecId);

            // --- A1 cutover-instrument / design §14: SYNTHESIZED-mode POLYLINE leg parity ---
            // Once per frame (NOT inside the per-pid loop above: the TracedPath polyline legs are per-
            // RECORDING and are NOT in ghostMapVesselPids, so the loop never sees them). For every leg the
            // polyline renderer actually drew this frame, diff the RENDERED VectorLine geometry (its live
            // points3, scaled->world body-relative) against the RECORDED leg surface track (its own
            // lats/lons/alts, body-relative) via the pure RenderParityOracle. A leg rotated onto a wrong
            // conic seam, mis-anchored, or otherwise drawn off its recorded path shows drift here - the
            // TracedPath-polyline regression class the faithful orbit oracle (orbit-only) cannot see. The
            // whole LateUpdate is IsEnabled-gated; the per-recording rate-limit below keeps a persistent
            // mis-drawn leg from flooding the log.
            CapturePolylineLegParity(frame, currentUT, realtime);
        }

        // Per-frame full snapshot of every RENDERED map object, gated to the descent render window by the
        // caller. Two parts: (1) all scene orbit lines whose VectorLine is active (catches an extra orbit
        // ellipse on any vessel, ghost or not); (2) all live Parsek polyline legs / arcs (the "rendered but not
        // logged" trajectory lines). One Verbose line each, phase=SceneSnapshot, so a log grep on
        // "phase=SceneSnapshot" isolates the whole per-frame map state.
        private void EmitMapSceneSnapshot(int frame, double currentUT, string phase, string recId)
        {
            string headerPid = string.IsNullOrEmpty(recId) ? "(none)" : recId;
            MapRenderTrace.EmitRaw(false, "SceneSnapshot", MapRenderTrace.RenderSurface.Unknown,
                headerPid, currentUT, currentUT,
                string.Format(ic,
                    "descentWindow phase={0} frame={1} -- per-frame full map-object dump (loiter/descent)",
                    phase, frame));

            // (1) Every scene orbit line that is actually drawn (active). Full FlightGlobals.Vessels walk so a
            // non-ghost / unexpected orbit ellipse shows up too.
            int activeOrbitLines = 0, vesselsScanned = 0;
            var vessels = FlightGlobals.Vessels;
            if (vessels != null)
            {
                for (int vi = 0; vi < vessels.Count; vi++)
                {
                    Vessel v = vessels[vi];
                    if (v == null) continue;
                    vesselsScanned++;
                    OrbitRendererBase rb = v.orbitRenderer;
                    string lineActive = ReadLineActive(rb);
                    if (lineActive != "True") continue; // only RENDERED orbit lines
                    activeOrbitLines++;

                    OrbitDriver dr = v.orbitDriver;
                    string bodyName = "(none)";
                    double sma = double.NaN, ecc = double.NaN;
                    if (dr != null && dr.orbit != null)
                    {
                        CelestialBody b = dr.orbit.referenceBody;
                        if (b != null) bodyName = b.bodyName;
                        sma = dr.orbit.semiMajorAxis;
                        ecc = dr.orbit.eccentricity;
                    }
                    bool isGhost = GhostMapPresence.ghostMapVesselPids != null
                        && GhostMapPresence.ghostMapVesselPids.Contains(v.persistentId);
                    MapRenderTrace.EmitRaw(false, "SceneSnapshot",
                        MapRenderTrace.RenderSurface.ProtoOrbitLine, v.persistentId.ToString(ic),
                        currentUT, currentUT,
                        string.Format(ic,
                            "orbit-line vessel=\"{0}\" pid={1} isGhost={2} lineActive=True renderer.enabled={3} "
                            + "drawMode={4} drawIcons={5} body={6} sma={7} ecc={8}",
                            v.GetName(), v.persistentId, isGhost, rb != null && rb.enabled,
                            rb != null ? rb.drawMode.ToString() : "(no-renderer)",
                            rb != null ? rb.drawIcons.ToString() : "(no-renderer)", bodyName,
                            MapRenderTrace.FormatDouble(sma, "F0"), MapRenderTrace.FormatDouble(ecc, "F4")));
                }
            }

            // (2) Every live Parsek polyline leg / forward arc this frame.
            int polylineLines = 0;
            Parsek.Display.GhostTrajectoryPolylineRenderer.EmitRenderedPolylineSnapshot(
                frame,
                line =>
                {
                    polylineLines++;
                    MapRenderTrace.EmitRaw(false, "SceneSnapshot",
                        MapRenderTrace.RenderSurface.Polyline, headerPid, currentUT, currentUT, line);
                });

            MapRenderTrace.EmitRaw(false, "SceneSnapshot", MapRenderTrace.RenderSurface.Unknown,
                headerPid, currentUT, currentUT,
                string.Format(ic,
                    "scene-snapshot end: vesselsScanned={0} activeOrbitLines={1} polylineLines={2}",
                    vesselsScanned, activeOrbitLines, polylineLines));
        }

        private void AssertDrawnRecordingsAccounted(double currentUT, double realtime)
        {
            GhostMapPresence.AssertDrawnRecordingsAccounted(
                (recId, protoBearingCount, protoLessCoverageCount, drawnCount) =>
                {
                    if (!PassesUnaccountedRateLimit(recId, realtime))
                        return;
                    // Tier-C anomaly. Keyed (surface=Polyline) by the unaccounted RecordingId (carried in
                    // the prefix pid= slot, the marker-surface convention). A CLEAN run (zero of these) is
                    // the deletion-readiness signal: the Director's accounted set is a superset of the
                    // autonomous walk's drawn set.
                    MapRenderTrace.EmitAnomaly(
                        MapRenderTrace.RenderSurface.Polyline, recId, currentUT, currentUT,
                        "unaccounted-drawn-recording",
                        string.Format(ic,
                            "recId={0} drawnByAutonomousWalk=true protoBearing=false inProtoLessCoverage=false "
                            + "| protoBearingRecs={1} protoLessCoverageRecs={2} drawnRecs={3}",
                            recId, protoBearingCount, protoLessCoverageCount, drawnCount),
                        recId);
                });
        }

        private bool PassesUnaccountedRateLimit(string recId, double realtime)
        {
            if (string.IsNullOrEmpty(recId))
                return false;
            double last;
            if (lastUnaccountedEmitRealtime.TryGetValue(recId, out last)
                && realtime - last < UnaccountedAnomalyMinIntervalSeconds)
                return false;
            lastUnaccountedEmitRealtime[recId] = realtime;
            return true;
        }

        private void Sample(
            Vessel v, uint pid, int frame, double currentUT, int foShiftFrame, double realtime)
        {
            // --- Renderer-level fields (cheap; no reflection) ---
            OrbitRendererBase rendererBase = v.orbitRenderer;
            OrbitDriver driver = v.orbitDriver;

            bool rendererEnabledBool = rendererBase != null && rendererBase.enabled;
            string rendererEnabled = rendererEnabledBool.ToString();
            string drawMode = rendererBase != null ? rendererBase.drawMode.ToString() : "(no-renderer)";
            string drawIcons = rendererBase != null ? rendererBase.drawIcons.ToString() : "(no-renderer)";

            string bodyName = "(none)";
            double sma = double.NaN, ecc = double.NaN;
            CelestialBody body = null;
            if (driver != null && driver.orbit != null)
            {
                body = driver.orbit.referenceBody;
                if (body != null) bodyName = body.bodyName;
                sma = driver.orbit.semiMajorAxis;
                ecc = driver.orbit.eccentricity;
            }

            string lineActive = ReadLineActive(rendererBase);

            string pidKey = pid.ToString(ic);
            // Resolve the recordingId for this ghost once per sample (the reverse map covers chain ghosts)
            // so every truth / anomaly / suppression / first-position line carries recId= and one grep
            // reconstructs a recording's whole render history. Null -> recId=<none> (e.g. a transient
            // pre-registration frame).
            string recId = GhostMapPresence.FindRecordingIdByVesselPid(pid);

            // --- Tier-B: proto-icon suppression flip (suppressed<->restored) ---
            // ghostsWithSuppressedIcon membership decides whether the proto icon is the visible indicator or
            // the non-proto marker is; its flip is the "did the icon hand off to / from the trajectory
            // marker" event. Emitted on-change (surface=ProtoIcon) carrying recId, BEFORE the field truth
            // below so the flip reads first in the log.
            EmitTruthOnChange(lastIconSuppressed, pid,
                MapRenderTrace.Bool(GhostMapPresence.IsIconSuppressed(pid)),
                MapRenderTrace.RenderSurface.ProtoIcon, pidKey, currentUT,
                "icon-suppressed",
                string.Format(ic,
                    "iconSuppressed={0} drawIcons={1} lineActive={2} body={3}",
                    MapRenderTrace.Bool(GhostMapPresence.IsIconSuppressed(pid)),
                    drawIcons, lineActive, bodyName),
                recId);

            // --- Tier-B change-based truth (one line per field on change) ---
            // First sample for this pid (including the first after a scene-change
            // clear, or the first resolvable-body frame after a body=null gap):
            // no trustworthy previous body-relative position, so the jump check
            // is suppressed via justReset.
            bool justReset = !prevBodyRelPos.ContainsKey(pid);

            // Capture the previously-sampled line.active BEFORE EmitTruthOnChange
            // overwrites lastLineActive, so the blink predicate below sees the
            // prior frame's value.
            string prevLineActive;
            bool hadPrevLine = lastLineActive.TryGetValue(pid, out prevLineActive);

            EmitTruthOnChange(lastLineActive, pid, lineActive,
                MapRenderTrace.RenderSurface.ProtoOrbitLine, pidKey, currentUT,
                "line.active",
                string.Format(ic,
                    "lineActive={0} renderer.enabled={1} drawMode={2} drawIcons={3} body={4} sma={5} ecc={6}",
                    lineActive, rendererEnabled, drawMode, drawIcons, bodyName,
                    MapRenderTrace.FormatDouble(sma, "F0"), MapRenderTrace.FormatDouble(ecc, "F4")),
                recId);

            EmitTruthOnChange(lastRendererEnabled, pid, rendererEnabled,
                MapRenderTrace.RenderSurface.ProtoOrbitLine, pidKey, currentUT,
                "renderer.enabled",
                string.Format(ic,
                    "renderer.enabled={0} lineActive={1} drawMode={2} body={3}",
                    rendererEnabled, lineActive, drawMode, bodyName),
                recId);

            EmitTruthOnChange(lastDrawIcons, pid, drawIcons,
                MapRenderTrace.RenderSurface.ProtoIcon, pidKey, currentUT,
                "drawIcons",
                string.Format(ic,
                    "drawIcons={0} lineActive={1} renderer.enabled={2} body={3}",
                    drawIcons, lineActive, rendererEnabled, bodyName),
                recId);

            // This frame's placement record (map icons step 6), read once for every check below. A
            // Placed ghost's orbit is a carrier the Placed writer reseeds from the pose every frame, so
            // its sma / ecc move on every frame: the body-orbit truth keys a Placed frame on its body
            // alone, or it would log one rebind line per frame for as long as the ghost is Placed.
            bool hasPlacement = GhostIconPlacement.TryGetThisFrame(pid, frame, out GhostIconPlacement placement);
            bool placedThisFrame = hasPlacement && placement.Mode == GhostIconMode.Placed;
            string bodyOrbitKey = MapRenderTrace.BuildBodyOrbitTruthKey(bodyName, sma, ecc, placedThisFrame);
            // Capture the orbit the icon was on LAST frame BEFORE EmitTruthOnChange overwrites it, so a
            // teleport line below can name BOTH orbits it jumped between (e.g. loiter -> synthesized
            // burn arc). "(first)" on the very first sample for this pid.
            string fromOrbit = lastBodyOrbit.TryGetValue(pid, out string priorOrbit) ? priorOrbit : "(first)";
            // body-orbit on-change IS the proto "moves/rebinds" event: a body / sma / ecc change is the
            // visible re-anchor of the line + icon onto a new orbit. Carry recId + the loop epoch shift so a
            // looped re-aim rebind reads in one line (the decision-side SegmentApplied with source/segment
            // index stays a documented second cut).
            double loopShift = GhostMapPresence.GetGhostOrbitEpochShift(pid);
            EmitTruthOnChange(lastBodyOrbit, pid, bodyOrbitKey,
                MapRenderTrace.RenderSurface.ProtoOrbitLine, pidKey, currentUT,
                "body-orbit",
                string.Format(ic,
                    "body={0} sma={1} ecc={2} loopShift={3} from=[{4}] lineActive={5} renderer.enabled={6} "
                    + "placedCarrier={7}",
                    bodyName, MapRenderTrace.FormatDouble(sma, "F0"),
                    MapRenderTrace.FormatDouble(ecc, "F4"), MapRenderTrace.FormatDouble(loopShift, "F1"),
                    fromOrbit, lineActive, rendererEnabled, placedThisFrame),
                recId);

            // --- Tier-C decision-vs-truth reconciliation (proto orbit-line / icon) ---
            // If GhostOrbitLinePatch recorded an authoritative line/icon decision on THIS frame,
            // compare it against the actual end-of-frame read. A same-frame mismatch means KSP or
            // another patch toggled line.active / drawIcons AFTER our Postfix decided it (the blink /
            // post-decision-mutation case). Stale intent (a frame on which the Postfix did not run,
            // e.g. KSP skipped the renderer's LateUpdate) is dropped by the freshness check, not
            // flagged. The line.active half stays dormant while the read is "(field-missing)"; the
            // drawIcons half is live now.
            // Hoisted (was inline in the if): the line-blink guard below needs the SAME fresh intent,
            // because the intent is where the authoritative decision states WHY the line is dark.
            bool hasFreshLineIntent = MapRenderTrace.TryGetFreshLineIntent(pidKey, frame, out var lineIntent);
            if (hasFreshLineIntent)
            {
                string mismatch = MapRenderTrace.ReconcileLineState(lineIntent, lineActive, drawIcons);
                if (!string.IsNullOrEmpty(mismatch))
                    MapRenderTrace.EmitAnomaly(
                        MapRenderTrace.RenderSurface.ProtoOrbitLine, pidKey, currentUT, currentUT,
                        "decision-vs-truth",
                        string.Format(ic, "{0} intentReason={1} sinceFrames={2}",
                            mismatch, lineIntent.Reason, frame - lineIntent.Frame),
                        recId);
            }

            // --- Tier-C polyline-orbit-overlap anomaly ---
            // The proto orbit line + icon must not draw while the trajectory polyline owns this
            // recording's non-orbital leg (the double-draw seam). A higher-level invariant check
            // independent of the patch's intent. The drawIcons facet is live now; the line facet
            // lights up with the OrbitLine-reflection fix.
            // A Placed icon (map icons step 6) is the stock icon at the pose the placement pass put on
            // Parsek's line: the intended state while the polyline owns the phase, so the record of THIS
            // frame rides into the reconcile. The line facet and any other icon still raise.
            bool polylineOwns = GhostMapPresence.IsPolylineOwningGhostPhase(pid);
            string overlap = MapRenderTrace.ReconcilePolylineOverlap(
                polylineOwns, lineActive, drawIcons,
                hasPlacement ? placement.Mode : (GhostIconMode?)null);
            if (!string.IsNullOrEmpty(overlap) && PassesPolylineOverlapRateLimit(pid, realtime))
                // Name the orbit the icon is wrongly shown on (sma/ecc): during a polyline-owned burn the
                // icon must NOT ride a per-frame synthesized orbit. Rate-limited per pid (the condition is
                // persistent through the burn, so without this it would fire every frame).
                MapRenderTrace.EmitAnomaly(
                    MapRenderTrace.RenderSurface.Polyline, pidKey, currentUT, currentUT,
                    "polyline-orbit-overlap",
                    string.Format(ic, "{0} icon-on-orbit sma={1} ecc={2} body={3} drawIcons={4} lineActive={5}",
                        overlap, MapRenderTrace.FormatDouble(sma, "F0"),
                        MapRenderTrace.FormatDouble(ecc, "F4"), bodyName, drawIcons, lineActive),
                    recId);

            // --- Tier-C new-pipeline reconcile: UNWIRED (migration plan §10, Phase 8) ---
            // The end-of-frame GhostRenderReconciler.CheckIntentAgainstOldTruth call (intent-vs-OLD-truth)
            // was removed here. Through Phases 0-7 it compared the new spine's GhostRenderIntent against the
            // OLD scattered coordination's rendered truth, to surface the swap/ownership divergence the
            // rewrite existed to find. With the spine now driving (Phases 3-7) the OLD truth this probe reads
            // (lineActive / drawIcons / polylineOwns) IS produced by that same spine, so the comparison
            // became CIRCULAR (intent vs the intent's own consequence) and self-confirming - it can no longer
            // detect a real divergence. The §0/§14 recorded-vs-rendered RenderParityOracle (TrySampleAndEmit-
            // FaithfulOrbitParity above) is the DISTINCT axis that has coexisted since Phase 0 and is now the
            // SOLE acceptance oracle. This is an UNWIRING, not a rename/promote of the old comparator; the
            // GhostRenderReconciler type + its pure predicates stay (exercised by GhostRenderReconcilerTests)
            // but have no LIVE production call site (a scripts/grep-audit-render-reconciler-unwired.ps1 gate
            // enforces zero CheckIntentAgainstOldTruth call sites under Source/Parsek/). The shadow
            // PRODUCER side (ShadowRenderDriver -> GhostRenderReconciler.NoteIntent) was removed at the
            // Phase-5b deletes (the store had no production reader once this comparator retired); the
            // reconciler type + pure predicates stay for their unit tests. This whole probe is
            // MapRenderTrace.IsEnabled-gated (tracing OFF by default), so removing the call is
            // OBSERVABILITY-ONLY: flag-OFF / tracing-OFF normal play is byte-identical (the probe never ran).

            // --- Proto-line DARK-WINDOW coverage accounting (feeds the line-blink guard below) ---
            // While the proto orbit line reads inactive, record whether the trajectory polyline
            // ACTUALLY PAINTED a line for this recording on that frame. Both signals are published by
            // the Driver at exec-order -50 EARLIER THIS FRAME, so they are same-frame coherent with the
            // line.active read - the ordering the ownership contract is built on.
            //
            // COVERAGE IS polylinePainted, NOT polylineOwns, and the difference is the whole finding of
            // run 2026-08-01_1551. Ownership (drewNonOrbitalLegRecordings) answers "is the HEAD inside a
            // drawn CURRENT leg" - exactly the right question for hiding the proto conic, and unchanged -
            // but it goes FALSE in the gaps BETWEEN legs (ride=fallback-head-outside-legs) while the run
            // legs + forward arcs keep the ghost's trajectory on screen. Judging darkness by ownership
            // therefore raised on a window whose bracketing onPreCull draws both read
            // totalLegsDrawn=4 runLegs=4/4 arcsDrawn=2: nothing had gone dark. polylinePainted asks the
            // question the guard actually needs - "did the map have ANY line for this ghost" - and is
            // still strictly ACTUAL-DRAW, never the Director's TracedPath classification.
            //
            // A window painted on every frame is by design (either the polyline owns the leg, or it is
            // mid-run between legs while the conic is meaningless); a window with even one unpainted
            // frame is a real gap where the map went dark for this ghost. Only "False" opens a window: a
            // degenerate read ("(line-null)" / "(no-renderer)") is deliberately NOT treated as covered
            // darkness, so it keeps raising.
            // A DEGENERATE read ("(line-null)" / "(no-renderer)" / "(read-err:...)") means we do not know
            // what the line was doing, which is NOT evidence that a dark window ended. So the window is
            // keyed on LIT: anything that is not definitively "True" extends the current window, and a
            // degenerate frame can never count as covered no matter what the polyline painted. Reading
            // it as "the line came back on" (the first cut's !lineIsOff) let a transient renderer read
            // both judge and then clear a window that had a genuinely unpainted frame in it.
            bool polylinePainted = GhostMapPresence.IsPolylinePaintingGhostTrajectory(pid);
            bool lineIsLit = lineActive == "True";
            bool lineIsOff = !lineIsLit;
            bool lineWasOff = hadPrevLine && prevLineActive != "True";
            bool coveredThisFrame = polylinePainted && lineActive == "False";
            if (MapRenderTrace.NextOffWindowUncovered(
                    lineIsOff, lineWasOff, coveredThisFrame, lineOffWindowUncovered.Contains(pid)))
                lineOffWindowUncovered.Add(pid);
            else
                lineOffWindowUncovered.Remove(pid);

            // --- WINDOW-TRANSITION verdict for THIS frame (feeds the line-blink guard below) ---
            // Which half of a window transition, if either, is this frame's toggle? Computed EVERY
            // frame (not only on a toggle) so the stamp below is always the verdict FOR the toggle it
            // is stamped at. Fail-closed on every conjunct - a degenerate truth read, a frame where our
            // Postfix never decided, a decision that disagrees with the truth, or a coverage the
            // decision site never measured all yield Other, which never exempts. See
            // MapRenderTrace.ClassifyLineToggle.
            MapRenderTrace.LineToggleVerdict currentToggleVerdict = MapRenderTrace.ClassifyLineToggle(
                lineDefinitivelyOff: lineActive == "False",
                lineDefinitivelyLit: lineActive == "True",
                hasFreshIntent: hasFreshLineIntent,
                intentLineActive: lineIntent.LineActive,
                intentWindowCoverage: lineIntent.WindowCoverage);

            // --- Tier-C line-blink anomaly (line.active toggled within N frames) ---
            // A toggle is line.active != the previous sample's value. The blink
            // predicate fires only when the PREVIOUS toggle was within the window,
            // i.e. the line just flickered out and back.
            if (hadPrevLine && prevLineActive != lineActive)
            {
                int lastToggle;
                bool hasLastToggle = lastLineToggleFrame.TryGetValue(pid, out lastToggle);
                // The body at the PREVIOUS toggle: a toggle pair that straddles a reference-body /
                // segment change (line off on one orbit, on on the next body's orbit) is two legitimate
                // transitions at an SOI seam, not a same-geometry flicker. lastLineToggleBody holds the
                // prior toggle's body; differs from the current body => cross-seam => not a blink.
                bool toggleCrossedBody = lastLineToggleBody.TryGetValue(pid, out string priorToggleBody)
                    && priorToggleBody != bodyName;
                // This is the RE-ACTIVATION edge iff the previous sample was not lit and this one is;
                // only then is there a finished dark window behind us to judge. On the opposite edge
                // (lit -> dark) this is false BY CONSTRUCTION, not because anything was unpainted - see
                // the emit comment below, which is the only place a reader can be misled about that.
                bool offWindowCovered =
                    lineWasOff && lineIsLit && !lineOffWindowUncovered.Contains(pid);
                // BOTH halves of THIS toggle pair proven: the dark half left the recording's rendered
                // window and the lit half sits on a clock it covers. That is a legitimate window
                // transition, not a flicker: LINE-BLINK-JUMP-STRADDLE-DETECTOR-GAP. Judging from ONE
                // half is how a real blink gets swallowed in either direction - see
                // ResolveWindowTransitionExempt for the parking-conic-loiter-hold sequences that
                // defeat a one-sided rule. Both filed shapes route through here from opposite edges;
                // see the lastLineToggleVerdict field comment.
                MapRenderTrace.LineToggleVerdict priorToggleVerdict;
                if (!lastLineToggleVerdict.TryGetValue(pid, out priorToggleVerdict))
                    priorToggleVerdict = MapRenderTrace.LineToggleVerdict.Other;
                bool windowTransitionExempt = MapRenderTrace.ResolveWindowTransitionExempt(
                    lineIsLit: lineIsLit,
                    currentToggle: currentToggleVerdict,
                    // Presence in lastLineToggleFrame, not in lastLineToggleVerdict: the two are stamped
                    // together at every toggle, so a pid present in the former has an authoritative
                    // verdict in the latter.
                    hasPriorToggle: hasLastToggle,
                    priorToggle: priorToggleVerdict);
                // THE DESIGNED HANDOFF (V15M-LINEBLINK-IS-TRACEDPATH-HANDOFF-CADENCE): this frame's OFF
                // is the Director's StockConic -> TracedPath descent handoff, whose branch condition
                // (IsTracedPathOwnedThisFrame) IS the measurement the intent carries here. The lit half
                // must still be a proven InsideWindowOn, and - the anti-masking conjunct - whenever the
                // ownership/paint PUBLISH SURFACE actually ran this frame, the polyline must also have
                // covered this ghost: a TracedPath that claims the leg and then never draws it is a
                // genuinely dark handoff that must keep raising.
                //
                // TWO SEPARATE READS, deliberately. `publishSurfaceRan` is the Driver walk reaching its
                // epilogue; `mapWasOpen` is the map state itself. They are NOT interchangeable, and the
                // selector-alone lane keys on the SECOND. A map-CLOSED flight lane leaves
                // polylinePainted / polylineOwns false for a reason that has nothing to do with
                // darkness - the publish sits past MapView.MapIsEnabled inside the Driver's -50
                // LateUpdate - and there no line is on screen for anyone to see blink. But a walk can
                // ALSO miss its epilogue with the map wide OPEN: the TS / FLIGHT controller-not-yet-awake
                // defers, an exception escaping the walk body, no Driver yet. Resting the alone-lane on
                // the ABSENCE of a publish would exempt those, i.e. exactly the dark map this detector
                // exists for, so the closed map is measured POSITIVELY here instead of inferred.
                bool publishSurfaceRan =
                    Parsek.Display.GhostTrajectoryPolylineRenderer.DidOwnershipPublishRunOnFrame(frame);
                bool mapWasOpen = MapView.MapIsEnabled;
                bool tracedPathHandoffExempt = MapRenderTrace.ResolveTracedPathHandoffExempt(
                    lineDefinitivelyOff: lineActive == "False",
                    hasFreshIntent: hasFreshLineIntent,
                    intentLineActive: lineIntent.LineActive,
                    intentHandoff: lineIntent.Handoff,
                    hasPriorToggle: hasLastToggle,
                    priorToggle: priorToggleVerdict,
                    publishSurfaceRan: publishSurfaceRan,
                    // Painted OR owned: ownership is the narrower "is the HEAD inside a drawn CURRENT
                    // leg" and is a subset of paint on the tracing-on path, so the disjunction is the
                    // honest "did the map have ANY line for this ghost" - the same question the
                    // offWindowCovered accounting asks, asked here on the dark edge.
                    polylineCovered: polylinePainted || polylineOwns,
                    mapWasOpen: mapWasOpen);
                // The lit edge of the same handoff, for a leg the clock passed between two frames.
                bool tracedPathReturnExempt = hasLastToggle
                    && lastTracedPathDarkUT.TryGetValue(pid, out double darkUT)
                    && MapRenderTrace.ResolveTracedPathReturnExempt(
                        currentToggleVerdict, darkUT, lineIntent.LitFromUT,
                        mapClosedSinceDark: lastMapOpenFrame < lastToggle);
                if (MapRenderTrace.IsLineBlink(
                        toggled: true,
                        hasLastToggleFrame: hasLastToggle,
                        lastToggleFrame: lastToggle,
                        currentFrame: frame,
                        bodyChanged: toggleCrossedBody,
                        offWindowCovered: offWindowCovered,
                        windowTransitionExempt: windowTransitionExempt,
                        tracedPathHandoffExempt: tracedPathHandoffExempt,
                        tracedPathReturnExempt: tracedPathReturnExempt))
                {
                    // The three coverage fields ride the line so a collected log states WHICH shape
                    // raised. READ THEM WITH lineActive/prevActive: on the RE-ACTIVATION edge
                    // (lineActive=True prevActive=False) offWindowCovered=False is the load-bearing
                    // fact - the line went dark and the polyline painted nothing over it. On the
                    // OPPOSITE edge (lineActive=False) offWindowCovered is false by construction and
                    // says nothing; that direction is deliberately ungated (a conic flashing on for a
                    // couple of frames between two legs is its own visible artefact, and there is no
                    // future window to judge it against). polylinePainted is the coverage input this
                    // frame; polylineOwns is carried alongside precisely because the two DISAGREE in
                    // the inter-leg gaps.
                    // windowTransitionExempt rides the line for the same reason the coverage fields
                    // do: it is FALSE on every raise by construction (a true value suppresses), so its
                    // value here states "this pair was NOT a proven window transition" - the fact that
                    // separates a real flicker from the filed jump-straddle shape. toggleVerdict names
                    // WHICH half (if either) this frame was, and priorToggleVerdict the other half, so a
                    // reader can see exactly which of the two proofs was missing. intentReason names the
                    // authoritative decision behind this frame's state, so a reader never has to join to
                    // the adjacent LineVisibilityChange line to learn WHY the line is where it is.
                    // recId is passed (the sibling suppressed-line below always did): without it the
                    // envelope's recId field renders "<none>" on every raise, which is what forced the
                    // pid+frame join across all 13 archived raises.
                    // READ intentReason AS "THIS FRAME'S DECISION", NOT "the OFF half's". On the dark
                    // edge (lineActive=False) they are the same line. On the RE-ACTIVATION edge -
                    // three of the four archived raises - this frame is the ON, so intentReason names
                    // the ON decision and the OFF half's reason is one frame back, off this line.
                    MapRenderTrace.EmitAnomaly(
                        MapRenderTrace.RenderSurface.ProtoOrbitLine, pidKey, currentUT, currentUT,
                        "line-blink",
                        string.Format(ic,
                            "lineActive={0} prevActive={1} lastToggleFrame={2} sinceFrames={3} body={4} "
                            + "offWindowCovered={5} polylinePainted={6} polylineOwns={7} "
                            + "windowTransitionExempt={8} bodyChanged={9} toggleVerdict={10} "
                            + "priorToggleVerdict={11} intentReason={12} "
                            + "tracedPathHandoffExempt={13} intentHandoff={14} publishSurfaceRan={15} "
                            + "mapWasOpen={16} tracedPathReturnExempt={17}",
                            lineActive, prevLineActive, lastToggle, frame - lastToggle, bodyName,
                            offWindowCovered, polylinePainted, polylineOwns,
                            windowTransitionExempt, toggleCrossedBody,
                            currentToggleVerdict, priorToggleVerdict,
                            hasFreshLineIntent ? lineIntent.Reason : "(no-fresh-intent)",
                            // Like windowTransitionExempt, tracedPathHandoffExempt is FALSE on every
                            // raise by construction; intentHandoff + publishSurfaceRan + mapWasOpen are
                            // what say WHY, so a reader can separate "not a designed handoff at all"
                            // from "a handoff whose map-open coverage proof was missing" from "a
                            // handoff whose walk never reached its epilogue while the map was OPEN" -
                            // three different findings - without joining to another line.
                            tracedPathHandoffExempt,
                            hasFreshLineIntent
                                ? lineIntent.Handoff.ToString()
                                : "(no-fresh-intent)",
                            publishSurfaceRan, mapWasOpen, tracedPathReturnExempt),
                        recId);
                }
                else if ((offWindowCovered || windowTransitionExempt || tracedPathHandoffExempt || tracedPathReturnExempt)
                         && hasLastToggle
                         && frame - lastToggle >= 0 && frame - lastToggle <= MapRenderTrace.LineBlinkFrameWindow)
                {
                    // THE GUARD FIRED: a raise the pre-guard detector would have made was suppressed
                    // because the window was painted end to end. Logged because a silent guard on a
                    // GATED token is undebuggable - without this line a collected log cannot tell "no
                    // toggle happened" from "a toggle happened and the guard ate it", which is exactly
                    // the position the 2026-08-01 investigation started from. Also gives the harness a
                    // countable NON-gating signal, so a future run can show the guard is not
                    // over-firing. VerboseOnChange-free: this is rare (once per painted window) and the
                    // frame numbers make each occurrence distinct.
                    // WHICH guard fired is now stated per-flag instead of being hardcoded True: this
                    // branch covers the painted-dark-window guard, the window-exit guard AND the
                    // TracedPath-handoff guard, and a reader auditing "is the exemption over-firing?"
                    // needs to know which one ate the raise. bodyChanged rides along too even though it
                    // is not in this branch's condition: IsLineBlink checks it FIRST, so a pair that a
                    // body change would also have exempted would otherwise read as a coverage
                    // suppression and overstate these guards' reach. intentReason is THIS FRAME'S
                    // decision - on the re-activation edge that is the ON, not the OFF half (see the
                    // raise branch above).
                    MapRenderTrace.EmitOnChange(
                        "line-blink-suppressed",
                        MapRenderTrace.RenderSurface.ProtoOrbitLine, pidKey, currentUT, currentUT,
                        string.Format(ic,
                            "lineActive={0} prevActive={1} lastToggleFrame={2} sinceFrames={3} body={4} "
                            + "offWindowCovered={5} polylinePainted={6} polylineOwns={7} "
                            + "windowTransitionExempt={8} bodyChanged={9} toggleVerdict={10} "
                            + "priorToggleVerdict={11} intentReason={12} "
                            + "tracedPathHandoffExempt={13} intentHandoff={14} publishSurfaceRan={15} "
                            + "mapWasOpen={16} tracedPathReturnExempt={17}",
                            lineActive, prevLineActive, lastToggle, frame - lastToggle, bodyName,
                            offWindowCovered, polylinePainted, polylineOwns,
                            windowTransitionExempt, toggleCrossedBody,
                            currentToggleVerdict, priorToggleVerdict,
                            hasFreshLineIntent ? lineIntent.Reason : "(no-fresh-intent)",
                            tracedPathHandoffExempt,
                            hasFreshLineIntent
                                ? lineIntent.Handoff.ToString()
                                : "(no-fresh-intent)",
                            publishSurfaceRan, mapWasOpen, tracedPathReturnExempt),
                        recId);
                }
                lastLineToggleFrame[pid] = frame;
                lastLineToggleBody[pid] = bodyName;
                // Stamp THIS toggle's verdict so the NEXT toggle - which is the other half of the
                // pair, from whichever edge it is caught - can read it. Written unconditionally
                // (including Other) so a stale verdict can never outlive its pair.
                lastLineToggleVerdict[pid] = currentToggleVerdict;
                lastTracedPathDarkUT[pid] = MapRenderTrace.TracedPathDarkUT(
                    lineActive == "False", hasFreshLineIntent, lineIntent, currentUT);
            }

            // --- Tier-A FirstPosition (probe-derived MVP variant) ---
            // The first end-of-frame truth read for a pid: emit the ghost's first
            // world position on its orbit/trajectory plus orbit body/sma/ecc. No
            // decision hook and no recordingId (those are second-cut). Fires once
            // per pid per scene (the set is cleared on scene change), keyed by the
            // map world's native persistentId.
            Vector3d worldPos = v.GetWorldPos3D();
            if (!firstPositionEmittedPids.Contains(pid))
            {
                MapRenderTrace.EmitStructural(
                    "FirstPosition",
                    MapRenderTrace.RenderSurface.ProtoOrbitLine,
                    pidKey,
                    currentUT,
                    currentUT,
                    MapRenderTrace.InitialWindowSeconds,
                    MapRenderTrace.BuildFirstPositionDetails(
                        worldPos, bodyName, sma, ecc, "first-truth-read"),
                    recId);
                firstPositionEmittedPids.Add(pid);
            }

            // --- Tier-C icon-jump anomaly (per-frame, orbit-relative threshold) ---
            // Measure the jump in the orbit's OWN reference-body frame
            // (bodyRelPos = worldPos - body.position), NOT the raw GetWorldPos3D
            // world-frame delta. KSP builds an on-rails vessel's world position
            // as referenceBody.position + orbitRelative, so the body-relative
            // delta is the actual orbital arc that ComputeExpectedMotionMeters
            // predicts. The raw world-frame delta of a ghost far from the
            // floating origin is dominated by the reference-body's own world
            // motion under warp (both worldPos and body.position are read at the
            // SAME live UT, so the loop shift is NOT a factor - it only sets
            // where on its orbit the ghost is), which scales with geometry and is
            // unrelated to the ghost's orbital speed - that frame contamination
            // is exactly what produced false-positive icon-jumps on smooth
            // heliocentric coasts at high warp.
            if (body != null)
            {
                Vector3d bodyRelPos = worldPos - body.position;

                // M-A7 render-composition TRUTH capture (H18): push the latest body-relative truth
                // position to the manifest recorder, which keeps ONE struct per pid (no allocation) and
                // stamps it onto dwell open/close endpoints. Instant no-op when the manifest env gate
                // is unarmed. The probe itself runs only when tracing is on, so a manifest-only lane
                // simply carries no positions and the verifier treats position clauses as
                // defined-unevaluable.
                Parsek.MapRender.RenderCompositionRecorder.NoteProbeTruth(
                    pid, recId, currentUT, bodyName, bodyRelPos);

                // Reference-body change (e.g. SOI crossing Kerbin -> Sun): the
                // previous body-relative position was measured in the OLD body's
                // frame, so its delta against this frame is a frame mismatch.
                string lastJumpBody;
                bool bodyChanged = lastIconJumpBody.TryGetValue(pid, out lastJumpBody)
                    && lastJumpBody != bodyName;

                // Suppression-lift edge: while suppressed the proto is parked at a clamped endpoint UT and
                // HIDDEN, so the first VISIBLE frame after suppression lifts re-propagates it to its live
                // phase - a position delta (teleport) and an icon-vs-orbit angle (off-orbit) the user never
                // saw. The off-orbit check skips that single lift frame by this flag, the teleport check by
                // iconRevealed below (both mirror justReset / bodyChanged). That
                // reasoning holds only for a lift the drive placed THIS frame: one it did not place is
                // compared with the Director's seed below instead of being skipped.
                bool iconSuppressedNow = GhostMapPresence.IsIconSuppressed(pid);
                bool suppressionLifted = suppressedLastSample.Contains(pid) && !iconSuppressedNow;
                // The suppression flag is not the whole of "hidden": a loop member outside its run's
                // window reads drawIcons=NONE with the flag cleared one frame after it is hidden, and
                // its orbit then runs on at the unshifted live clock, far from where the next pass shows
                // it. A step is motion on screen only when the icon was drawn at both of its ends, so
                // the motion checks and the off-orbit raise below read the drawn state; which position check
                // runs (and so what the parity and seam lenses sample) keeps the flag.
                bool iconHiddenNow = MapRenderTrace.IsIconHidden(iconSuppressedNow, drawIcons);
                bool iconRevealed = hiddenLastSample.Contains(pid) && !iconHiddenNow;
                // A Placed lift sits at its record pose (the PlacedPose check below), never on a seed.
                if (iconRevealed
                    && !placedThisFrame
                    && !GhostMapPresence.TryGetFreshIconDrivePropagateUT(
                        pid, frame, 0, out _))
                {
                    CheckUndrivenLift(
                        pid, pidKey, recId, frame, currentUT, realtime, worldPos, driver, body,
                        justReset, lineActive, drawIcons);
                }

                // A step that involves a Placed frame (map icons step 6b) is judged against the
                // pose history (CheckPlacedIconMotion), never against the Placed carrier's speed;
                // two conic frames keep the orbit check below. The conic's maximum speed is read
                // once per conic frame: the conic check's bound and a later Placed step's history.
                bool hadMotion = placedMotion.TryGetValue(pid, out PlacedMotionState motion);
                bool previousPlaced = hadMotion && motion.Placed;
                MapRenderTrace.IconMotionStep motionStep =
                    MapRenderTrace.ClassifyIconMotionStep(previousPlaced, placedThisFrame);
                double conicMaxSpeed = placedThisFrame ? double.NaN : ComputeConicMaxSpeed(driver, body);
                Vector3d iconPoseNow = placedThisFrame && placement.HasPose
                    ? placement.BodyRelative
                    : bodyRelPos;
                if (motionStep != MapRenderTrace.IconMotionStep.ConicToConic)
                    motion.HistorySpeed = CheckPlacedIconMotion(
                        motionStep, motion, hadMotion,
                        placement, pid, pidKey, recId, frame, currentUT, realtime, foShiftFrame,
                        iconPoseNow, conicMaxSpeed, body, bodyChanged, iconHiddenNow, iconRevealed,
                        lineActive, drawIcons);
                else
                    motion.HistorySpeed = conicMaxSpeed;
                motion.Placed = placedThisFrame;
                motion.Pose = iconPoseNow;
                motion.SampleUT = placedThisFrame ? placement.SampleUT : double.NaN;
                motion.Frame = frameThisPass;
                placedMotion[pid] = motion;

                Vector3d prevBodyRel;
                if (motionStep == MapRenderTrace.IconMotionStep.ConicToConic
                    && prevBodyRelPos.TryGetValue(pid, out prevBodyRel))
                {
                    // KSP's rotating world frame turns every body-relative vector about the main
                    // body's axis between samples; an orbit icon is fixed in inertial space, so carry
                    // the previous sample forward by that turn (RotatingFrameCompensation). A step
                    // that crosses a regime or main-body change is not measured (frameRegimeChanged).
                    RotatingFrameSample prevRelFrame;
                    if (!prevBodyRelFrame.TryGetValue(pid, out prevRelFrame))
                        prevRelFrame = default(RotatingFrameSample);
                    RotatingFrameCompensation.PairKind framePair =
                        RotatingFrameCompensation.ClassifyPair(prevRelFrame, frameThisPass);
                    double frameTurnDeg = RotatingFrameCompensation.FrameTurnDegrees(prevRelFrame, frameThisPass);
                    double dPos = framePair == RotatingFrameCompensation.PairKind.NotRotating
                        ? (bodyRelPos - prevBodyRel).magnitude
                        : RotatingFrameCompensation.InertialStepMeters(prevBodyRel, bodyRelPos, frameTurnDeg);
                    bool frameRegimeChanged =
                        framePair == RotatingFrameCompensation.PairKind.RegimeChanged;
                    if (frameRegimeChanged)
                        ParsekLog.VerboseRateLimited(MapRenderTrace.Tag, "icon-teleport-frame-regime",
                            string.Format(ic,
                                "icon-teleport step not judged across a world-frame regime change: pid={0} frame={1} "
                                + "rotating={2}->{3} mainBody={4}->{5}",
                                pid, frame, prevRelFrame.Rotating, frameThisPass.Rotating,
                                prevRelFrame.MainBodyName ?? "(none)", frameThisPass.MainBodyName ?? "(none)"),
                            1.0);
                    // Real per-frame UT advance for the expected-motion model: the actual on-rails warp
                    // step, NOT Time.unscaledDeltaTime * CurrentRate (which under-counts it ~20x at high
                    // warp and false-fired on short-period / eccentric orbits). prevSampleUT always has an
                    // entry here (the first sample is guarded by justReset), so the lookup hits; 0.0 only
                    // on the impossible miss, which yields expected=0 -> floor (matching the old degenerate).
                    // A step whose previous sample was taken after a time jump set the clock but
                    // before a fixed update moved the icons there spans the whole jump: measure it
                    // over the jump's clock span (MapRenderTrace.ResolveIconStepDeltaUT).
                    double prevUT;
                    bool hasPrevUT = prevSampleUT.TryGetValue(pid, out prevUT);
                    int prevFrame;
                    if (!prevSampleFrame.TryGetValue(pid, out prevFrame))
                        prevFrame = int.MinValue;
                    int timeJumpFrame = MapRenderTrace.LastTimeJumpFrame();
                    MapRenderTrace.LastTimeJumpClocks(out double timeJumpPreUT, out double timeJumpPostUT);
                    double deltaUT = MapRenderTrace.ResolveIconStepDeltaUT(
                        currentUT, hasPrevUT, prevUT, prevFrame, timeJumpFrame,
                        timeJumpPreUT, timeJumpPostUT, out bool stepSpansTimeJump);
                    if (stepSpansTimeJump)
                    {
                        ParsekLog.VerboseRateLimited(MapRenderTrace.Tag, "icon-teleport-timejump-span",
                            string.Format(ic,
                                "icon-teleport step measured across a time jump: frame={0} jumpFrame={1} prevSampleFrame={2} "
                                + "pid={3} prevSampleUT={4} jumpClock={5}->{6} deltaUT={7} (the previous sample still showed the pre-jump clock's positions)",
                                frame, timeJumpFrame, prevFrame, pid,
                                MapRenderTrace.FormatDouble(prevUT, "F3"),
                                MapRenderTrace.FormatDouble(timeJumpPreUT, "F3"),
                                MapRenderTrace.FormatDouble(timeJumpPostUT, "F3"),
                                MapRenderTrace.FormatDouble(deltaUT, "F3")),
                            1.0);
                    }
                    double expectedMotion = ComputeExpectedMotionMeters(conicMaxSpeed, deltaUT);
                    if (MapRenderTrace.IsIconJump(
                            dPos: dPos,
                            expectedMotionMeters: expectedMotion,
                            currentFrame: frame,
                            floatingOriginShiftFrame: foShiftFrame,
                            justReset: justReset,
                            bodyChanged: bodyChanged,
                            suppressionLifted: iconRevealed)
                        && !frameRegimeChanged && !MapRenderTrace.IsJumpStepInTurningFrame(framePair, frame, timeJumpFrame, stepSpansTimeJump)
                        // The recording's own vessel goes to its newest launch: the ship it drew has a vessel of its own now.
                        && !WasHandedToANewerLaunch(pid, dPos)
                        // Skip a HIDDEN icon: its proto position may still jump (stock propagates a
                        // phantom orbit) but it is not DRAWN, so it is not a visible teleport - only flag
                        // teleports the user can actually see (matches the icon-off-orbit guard).
                        && !iconHiddenNow
                        && PassesJumpRateLimit(pid, realtime))
                    {
                        // dPosWorld is the raw world-frame delta, logged only as
                        // context so a re-test shows how much the reference-body
                        // frame motion was inflating the old metric.
                        Vector3d prevWorld;
                        double dPosWorld = prevWorldPos.TryGetValue(pid, out prevWorld)
                            ? (worldPos - prevWorld).magnitude
                            : double.NaN;
                        // Emphasize the teleport: lead with the jump magnitude as a MULTIPLE of the
                        // expected orbital motion (the headline red flag), and name BOTH orbits it jumped
                        // between (fromOrbit -> toOrbit) so a reseed onto a synthesized burn arc reads in
                        // one line. ratio = dPos / expected (NaN-safe; "inf" when expected is ~0).
                        double jumpRatio = expectedMotion > 1.0 ? dPos / expectedMotion : double.NaN;
                        string ratioStr = double.IsNaN(jumpRatio)
                            ? (dPos > 1.0 ? "inf" : "0")
                            : jumpRatio.ToString("F0", ic);
                        MapRenderTrace.EmitAnomaly(
                            MapRenderTrace.RenderSurface.ProtoIcon, pidKey, currentUT, currentUT,
                            "icon-teleport",
                            string.Format(ic,
                                "TELEPORT dPos={0}m = {1}x expected({2}m) | fromOrbit=[{3}] toOrbit=[sma={4} ecc={5}] body={6} | lineActive={7} drawIcons={8} dPosWorld={9}m warpRate={10} dt={11} bodyRelPos={12}{13}",
                                MapRenderTrace.FormatDouble(dPos, "F0"),
                                ratioStr,
                                MapRenderTrace.FormatDouble(expectedMotion, "F0"),
                                fromOrbit,
                                MapRenderTrace.FormatDouble(sma, "F0"),
                                MapRenderTrace.FormatDouble(ecc, "F4"),
                                bodyName, lineActive, drawIcons,
                                MapRenderTrace.FormatDouble(dPosWorld, "F0"),
                                UnityWarpRate().ToString("F0", ic),
                                UnityUnscaledDeltaTime().ToString("F4", ic),
                                MapRenderTrace.FormatVector3d(bodyRelPos),
                                RotatingFrameCompensation.FormatFrameTurnSuffix(framePair, frameTurnDeg)),
                            recId);
                    }
                }
                // --- Tier-C icon-off-orbit anomaly (is the icon ON its own orbit line?) ---
                // The orbit LINE and the vessel ICON both derive from OrbitDriver.orbit, so a
                // correctly placed icon sits on the line. For a loop-shifted ghost,
                // GhostOrbitIconDrivePatch positions the icon at effUT = liveUT - loopShift; compare
                // the icon's body-relative position against the orbit's OWN predicted body-relative
                // position at that same effUT. ~0 deg => icon on its line; a large angle => the icon
                // is off its own orbit (the looped / re-aimed rotation bug), which icon-jump (no
                // per-frame delta on a static offset) and line-blink (line stays active) cannot see.
                // Reads are non-mutating and run at exec-order 10000 (after the renderer). Rate-
                // limited per pid because the offset is persistent (it would fire every frame).
                Orbit offOrbit = driver != null ? driver.orbit : null;
                // A Placed icon (map icons step 6) sits at its placement record's pose and its orbit is a
                // carrier seeded from that pose at the live clock (never drawn: the line is off), so the
                // orbit-reference checks below have no reference for it - no drive record, and a looped
                // ghost's carrier at currentUT - loopShift is nowhere near the pose. It is judged against
                // the record's pose instead, suppression-lift frame included.
                bool nothingDrawn = MapRenderTrace.IsNothingDrawn(
                    hasPlacement && placement.Mode == GhostIconMode.Hidden, lineActive, drawIcons);
                MapRenderTrace.IconPositionCheck positionCheck = MapRenderTrace.ResolveIconPositionCheck(
                    placedThisFrame, offOrbit != null, iconSuppressedNow, suppressionLifted, nothingDrawn);
                if (nothingDrawn)
                    CountLensSkip(faithfulParitySkipCounts, MapRenderTrace.LensSkipNothingDrawn);
                if (positionCheck == MapRenderTrace.IconPositionCheck.PlacedPose)
                {
                    CheckPlacedIconPose(
                        placement, pid, pidKey, recId, frame, currentUT, realtime, worldPos, foShiftFrame,
                        lineActive, drawIcons);
                    // The orbit lenses below have nothing to measure on a Placed frame (its orbit is
                    // the writer's carrier, never drawn): count it under a named skip in both pass
                    // summaries, so a lane whose ghost is Placed for a phase reads why it sampled less.
                    CountLensSkip(faithfulParitySkipCounts, MapRenderTrace.LensSkipPlacedIcon);
                    CountLensSkip(seamEndpointSkipCounts, MapRenderTrace.LensSkipPlacedIcon);
                }
                // Skip when the icon is SUPPRESSED / clamped: in those states
                // (GhostOrbitIconDrivePatch past-window / before-window / off-arc)
                // the OrbitDriver is parked at a clamped endpoint UT, NOT at effUT,
                // so comparing against the orbit's effUT position would be a
                // guaranteed false positive - and the icon is correctly OFF the
                // visible arc by design there. ghostsWithSuppressedIcon is set/cleared
                // this frame by the drive Prefix + the line Postfix, both before this
                // order-10000 probe, so IsIconSuppressed is current. Only the actively
                // driven (on-arc, line-shown) icon is checked - the genuine bug case.
                // suppressionLifted additionally skips the FIRST visible frame after the
                // icon un-suppresses: the drive record and the (often just-rebound) orbit can
                // belong to different sides of the handoff there. A lift frame the drive did not
                // place is measured against the Director's seed above (CheckUndrivenLift).
                if (positionCheck == MapRenderTrace.IconPositionCheck.None)
                    CountSeamEndpointNotOffered(Parsek.MapRender.SeamEndpointOracle.ResolveNotOfferedReason(
                        offOrbit != null, iconSuppressedNow || nothingDrawn));
                if (positionCheck == MapRenderTrace.IconPositionCheck.OrbitReference)
                {
                    // Compare against the UT the icon-drive ACTUALLY propagated the icon to this frame
                    // (recorded by GhostOrbitIconDrivePatch at the SetPosition site), not a clock this
                    // probe re-derives. The drive (OrbitDriver LateUpdate, exec-order 0) and this probe
                    // (exec-order 10000) used to evaluate IsDirectorDriveActive independently; the
                    // shadow's StockConic seed can flip to "fresh" between them within one frame, so the
                    // drive placed the icon at the legacy shifted phase while the probe assumed the
                    // director unshifted phase, producing a spurious icon-off-orbit angle on the frame
                    // after a ghost is created / reseeded. Reading the drive's recorded propagateUT makes
                    // the reference conic match where the icon physically is, by construction, while still
                    // flagging a REAL off-orbit (icon NOT at its driven phase). A stale / absent record (a
                    // frame the icon-drive did not run, e.g. stock re-took the drive at a stale-segment
                    // transition) falls back to the clock the orbit is on: live (shift 0) with the loop
                    // shift in its epoch, effUT = currentUT - shift with the recorded epoch.
                    bool hasDrivenUT = GhostMapPresence.TryGetFreshIconDrivePropagateUT(
                        pid, Time.frameCount,
                        Parsek.MapRender.ShadowRenderDriver.SeedFreshnessFrames, out double drivenUT);
                    double offEffUT = MapRenderTrace.ResolveIconReferenceUT(
                        hasDrivenUT, drivenUT, currentUT,
                        Parsek.MapRender.ShadowRenderDriver.IsDirectorDriveActive(pid, Time.frameCount)
                            || GhostMapPresence.IsOrbitOnLiveClock(pid, offOrbit.epoch),
                        GhostMapPresence.GetGhostOrbitEpochShift(pid));
                    double offShift = currentUT - offEffUT;
                    Vector3d orbitRelEff = OrbitRelativePositionYup(offOrbit, offEffUT);
                    // Degenerate / unresolved orbit: a zero predicted position makes
                    // Vector3d.Angle return 90 deg (acos of a zero dot) - a phantom
                    // rotation. Real ghost orbits have a nonzero radius, so a near-zero
                    // magnitude means "not resolved yet"; feed NaN so the predicate
                    // (NaN-guarded) skips it rather than reporting a spurious 90 deg.
                    double angleIconVsOrbitEff = orbitRelEff.sqrMagnitude > 1.0
                        ? UnityAngleDeg(bodyRelPos, orbitRelEff)
                        : double.NaN;
                    // A time jump's settle frames mix pre- and post-jump body frames (the clock moves
                    // mid-frame, body rotation and Zup on the next Planetarium tick), so an angle
                    // there measures the jump, not the icon (MapRenderTrace.TimeJumpSettleFrameWindow).
                    bool offOrbitAngle = MapRenderTrace.IsIconOffOrbit(
                        angleIconVsOrbitEff, MapRenderTrace.IconOffOrbitMinAngleDeg);
                    bool timeJumpSettling = offOrbitAngle
                        && MapRenderTrace.IsSettlingAfterLastTimeJump(frame, currentUT);
                    if (timeJumpSettling)
                    {
                        ParsekLog.VerboseRateLimited("MapRenderTrace", "icon-off-orbit-timejump-settle",
                            string.Format(ic,
                                "icon-off-orbit check skipped on time-jump settle frame={0} jumpFrame={1} pid={2} angle={3}",
                                frame, MapRenderTrace.LastTimeJumpFrame(), pid,
                                MapRenderTrace.FormatDouble(angleIconVsOrbitEff, "F2")),
                            1.0);
                    }
                    // An icon nobody draws (drawIcons=NONE with the flag cleared) is on no orbit line to be
                    // off of: a hidden loop member's vessel runs on at the live clock by design.
                    if (offOrbitAngle && !timeJumpSettling && !iconHiddenNow
                        && PassesOffOrbitRateLimit(pid, realtime))
                    {
                        Vector3d orbitRelLive = OrbitRelativePositionYup(offOrbit, currentUT);
                        MapRenderTrace.EmitAnomaly(
                            MapRenderTrace.RenderSurface.ProtoIcon, pidKey, currentUT, offEffUT,
                            "icon-off-orbit",
                            string.Format(ic,
                                "angleIconVsOrbitEff={0} angleEffVsLive={1} loopShift={2} effUT={3} | "
                                + "lonIcon={4} lonOrbitEff={5} lonOrbitLive={6} | iconR={7} orbitEffR={8} | "
                                + "lineActive={9} inc={10} LAN={11} argPe={12} sma={13} ecc={14} body={15}",
                                MapRenderTrace.FormatDouble(angleIconVsOrbitEff, "F2"),
                                MapRenderTrace.FormatDouble(UnityAngleDeg(orbitRelEff, orbitRelLive), "F2"),
                                MapRenderTrace.FormatDouble(offShift, "F1"),
                                MapRenderTrace.FormatDouble(offEffUT, "F1"),
                                MapRenderTrace.FormatDouble(LongitudeDeg(bodyRelPos), "F2"),
                                MapRenderTrace.FormatDouble(LongitudeDeg(orbitRelEff), "F2"),
                                MapRenderTrace.FormatDouble(LongitudeDeg(orbitRelLive), "F2"),
                                MapRenderTrace.FormatDouble(bodyRelPos.magnitude, "F0"),
                                MapRenderTrace.FormatDouble(orbitRelEff.magnitude, "F0"),
                                lineActive,
                                MapRenderTrace.FormatDouble(offOrbit.inclination, "F3"),
                                MapRenderTrace.FormatDouble(offOrbit.LAN, "F3"),
                                MapRenderTrace.FormatDouble(offOrbit.argumentOfPeriapsis, "F3"),
                                MapRenderTrace.FormatDouble(offOrbit.semiMajorAxis, "F0"),
                                MapRenderTrace.FormatDouble(offOrbit.eccentricity, "F4"),
                                bodyName),
                            recId);
                    }

                    // --- Phase 0 / design §14: recorded-vs-rendered FAITHFUL parity-drift ---
                    // The DISTINCT new acceptance axis (RenderParityOracle), beside the icon-off-orbit
                    // angle above. Where icon-off-orbit asks "is the ICON on its own DRIVEN orbit?", this
                    // asks "did the orbit geometry the pipeline actually RENDERED (the live OrbitDriver.orbit
                    // that drives both the icon AND the orbit line) match the RECORDED source geometry it was
                    // supposed to draw?" - a faithful (non-re-aimed) member must draw what it recorded.
                    //
                    // FAITHFUL ONLY this slice: the reference is the RECORDED OrbitSegment covering the
                    // ghost's RECORDED clock (currentUT - loopShift; rec.OrbitSegments live on the recorded
                    // timeline, and under the unconditional 8e S4 director drive the icon-drive clock is
                    // currentUT, which for a loop ghost lies loopShift beyond the recorded span - the old
                    // drive-clock lookup silently skipped every loop ghost, the stack-review BLOCKER).
                    // Re-aimed / synthesized members (whose intended arc is NOT the recorded segment) still
                    // skip cleanly (no covering segment / body mismatch), preserving the division of labor
                    // with the synthesized lens. PHASE-MATCH: the reference is built with its epoch baked
                    // + loopShift and sampled at the LIVE clock (currentUT); the RENDERED orbit is sampled
                    // at the clock its OWN epoch convention implies (currentUT when director-baked,
                    // currentUT - loopShift when raw; an unexplained epoch skips as a transition frame) -
                    // see ComputeFaithfulOrbitParity for the full clock contract. Body-relative frame (the
                    // same bodyRelPos frame the off-orbit check uses) so the diff is body-world-motion-free.
                    // loopShift is the SAME value the live orbit was baked with (GetGhostOrbitEpochShift).
                    double parityLoopShift = GhostMapPresence.GetGhostOrbitEpochShift(pid);
                    bool seedNotDrivenYet = Parsek.MapRender.ShadowRenderDriver.TryGetFreshStockConicSeed(
                            pid, frame, out OrbitSegment seedNow, out string _)
                        && IsSeedNotDrivenYet(seenSeedByPid, pid, seedNow, ElementsOf(offOrbit, bodyName), Time.fixedTime);
                    if (seedNotDrivenYet)
                        CountLensSkip(faithfulParitySkipCounts, "seed-not-driven-yet");
                    else
                        TrySampleAndEmitFaithfulOrbitParity(
                            offOrbit, body, bodyRelPos, offEffUT, offShift, parityLoopShift, currentUT,
                            pid, pidKey, recId, lineActive, bodyName, realtime);

                    // --- A1 cutover-instrument / design §14: SYNTHESIZED-mode conic parity ---
                    // Where the FAITHFUL path above asks "did the rendered orbit match the RECORDED segment?"
                    // (and SKIPS re-aimed / synthesized members because no recorded segment covers their
                    // drive clock), this asks the COMPLEMENTARY question for exactly those members: "did the
                    // rendered StockConic match the PRODUCER'S INTENDED arc - the re-aimed OrbitSegment the
                    // spine actually fed the drive this frame?" The intended arc is the Director's fresh
                    // StockConic seed (ShadowRenderDriver.TryGetFreshStockConicSeed = intent.Payload.Conic).
                    // A re-aim DRAW regression (rendered conic != the seed it was driven from) shows drift;
                    // a faithful StockConic member reads ~0 (rendered IS the seed) and never emits. Validates
                    // DRAW-fidelity (rendered == intended), NOT solve-correctness (the re-aim solver owns
                    // whether the intended arc is physically right). Same body-relative Y-up frame.
                    //
                    // PHASE-MATCH: the intended reference is built with the loop-shift epoch bake
                    // (BuildPhaseMatchedReferenceOrbit) and sampled at the LIVE clock (currentUT), and the
                    // RENDERED conic is sampled at the icon-drive clock passed as effUT. The synth lens runs ONLY
                    // under the director epoch-bake path - it requires ShadowRenderDriver.TryGetFreshStockConicSeed,
                    // which (in normal play, body always resolves) implies IsDirectorDriveActive, the branch where
                    // StockConicTreatment.SeedAndDriveLive bakes epoch += loopShift and propagates the conic at
                    // the LIVE clock. So the rendered orbit's correct icon clock here is currentUT, NOT offEffUT:
                    // offEffUT (the icon-drive's recorded propagateUT) can be up to SeedFreshnessFrames stale at a
                    // RESEED boundary (~56s at warp), which made the rendered + reference arcs cover non-
                    // overlapping spans and read a ~50km FALSE drift even though the orbit elements were IDENTICAL
                    // (the live synth 50km FP). currentUT is always fresh and is where the epoch-baked icon
                    // actually sits, so a faithful draw reads ~0. (The effUT PARAMETER is retained because the
                    // in-game synth fixture drives a RAW-epoch ghost directly - bypassing the production
                    // epoch-bake gate - so it passes its own icon clock currentUT - loopShift to phase-match;
                    // production, only ever epoch-baked here, passes currentUT.) parityLoopShift is the value the
                    // reference epoch is baked with (GetGhostOrbitEpochShift(pid), computed above).
                    if (!seedNotDrivenYet)
                        TrySampleAndEmitSynthesizedConicParity(
                            offOrbit, body, bodyRelPos, currentUT, currentUT, parityLoopShift, pid, pidKey, recId,
                            lineActive, bodyName, realtime);

                    // --- ENCOUNTER GEOMETRY: does the rendered arc actually REACH the next SOI? ---
                    // The two parity lenses above each measure ONE segment against its OWN reference, so
                    // neither can see the gap BETWEEN segments - and the faithful one deliberately stands
                    // down on re-aimed members (reaimed-or-foreign-seed), which is the population the
                    // 2026-06-15 looped-re-aim defect lives in. This third lens asks the question none of
                    // them ask: at the member's next RECORDED cross-body seam, is the conic the pipeline
                    // is rendering RIGHT NOW inside the destination body's sphere of influence when it
                    // gets there, or does it dead-end outside it? Deliberately NOT re-aim-gated - a
                    // re-aimed arc that misses the encounter is exactly the finding. Read-only.
                    TrySampleAndEmitSeamEndpoint(
                        offOrbit, body, parityLoopShift, currentUT, pid, pidKey, recId, lineActive);
                }

                // Record this frame's body-relative position + body so the next
                // frame's jump check is live (next sample has justReset == false).
                prevBodyRelPos[pid] = bodyRelPos;
                prevBodyRelFrame[pid] = frameThisPass;
                lastIconJumpBody[pid] = bodyName;
                prevLoopShift[pid] = GhostMapPresence.GetGhostOrbitEpochShift(pid);
            }
            else
            {
                // No reference body this frame: cannot form a body-relative
                // position. Drop any stale prev so the next resolvable-body frame
                // is treated as just-reset rather than compared across the gap.
                prevBodyRelPos.Remove(pid);
                prevBodyRelFrame.Remove(pid);
                lastIconJumpBody.Remove(pid);
                prevLoopShift.Remove(pid);
                placedMotion.Remove(pid);
                CountSeamEndpointNotOffered(Parsek.MapRender.SeamEndpointOracle.SkipNoReferenceBody);
            }
            // Retain the raw world position for the dPosWorld context log above.
            prevWorldPos[pid] = worldPos;

            // Record this frame's icon-suppression truth + UT for the NEXT sample's suppression-lift guard
            // and real-deltaUT expected-motion model. Runs unconditionally (even on a body == null gap) so
            // the suppression edge and UT cadence stay tracked across every frame.
            if (GhostMapPresence.IsIconSuppressed(pid))
                suppressedLastSample.Add(pid);
            else
                suppressedLastSample.Remove(pid);
            if (MapRenderTrace.IsIconHidden(GhostMapPresence.IsIconSuppressed(pid), drawIcons))
                hiddenLastSample.Add(pid);
            else
                hiddenLastSample.Remove(pid);
            prevSampleUT[pid] = currentUT;
            prevSampleFrame[pid] = frame;

            // --- In-window full per-frame snapshot (Tier-B detail) ---
            // While a detailed window is open for this pid (opened by a structural
            // event - GhostCreated / FirstPosition - or an anomaly), dump the full
            // current truth so the window captures continuous motion, not just the
            // on-change transitions. No-op outside a window.
            //
            // Wall-clock rate-limit (SnapshotMinIntervalSeconds): a PERSISTENT anomaly
            // (gap-vs-retire / icon-off-orbit / polyline-orbit-overlap) refreshes the
            // detailed window every divergent frame, so an un-throttled per-frame snapshot
            // floods the log for the whole anomalous stretch (a real looped-mission capture
            // had ~1900 of these, 80% of the trace volume, from two sustained-anomaly
            // ghosts). Sampling the snapshot at ~2 Hz per pid still captures the motion
            // through the window while collapsing a sustained anomaly from per-frame to ~2/s.
            // The on-change truth lines (line.active / drawIcons / body-orbit) still record
            // every transition exactly, so no TRANSITION detail is lost. What IS coarsened to
            // ~2 Hz is the only per-frame-exclusive content of the snapshot - the continuous
            // worldPos / drawMode trace - but neither is a transition carrier: a discrete icon
            // jump stays on the unthrottled icon-teleport anomaly line, and drawMode changes
            // rarely. The rate-limit also gates the string build, so a throttled frame pays
            // nothing. Warp-stable (wall-clock key, the #1063 rule).
            if (MapRenderTrace.IsDetailedWindowOpen(pidKey, currentUT)
                && PassesSnapshotRateLimit(pid, realtime))
            {
                MapRenderTrace.EmitWindowSnapshot(
                    MapRenderTrace.RenderSurface.ProtoOrbitLine, pidKey, currentUT, currentUT,
                    string.Format(ic,
                        "lineActive={0} renderer.enabled={1} drawMode={2} drawIcons={3} body={4} sma={5} ecc={6} worldPos={7}",
                        lineActive, rendererEnabled, drawMode, drawIcons, bodyName,
                        MapRenderTrace.FormatDouble(sma, "F0"), MapRenderTrace.FormatDouble(ecc, "F4"),
                        MapRenderTrace.FormatVector3d(worldPos)),
                    recId);
            }
        }

        private void EmitTruthOnChange(
            Dictionary<uint, string> store,
            uint pid,
            string currentValue,
            MapRenderTrace.RenderSurface surface,
            string pidKey,
            double currentUT,
            string fieldPhase,
            string details,
            string recId = null)
        {
            string last;
            bool had = store.TryGetValue(pid, out last);
            bool changed = !had || last != currentValue;
            if (changed)
            {
                // This probe-local dict (cleared on scene switch) is the SINGLE
                // on-change gate; EmitOnChange routes straight to Verbose and does
                // not re-gate, so the first post-scene-switch transition is not
                // swallowed by stale state.
                MapRenderTrace.EmitOnChange(
                    fieldPhase, surface, pidKey, currentUT, currentUT, details, recId);
                store[pid] = currentValue;
            }
        }

        // Orbit-derived UPPER BOUND on the proto's per-frame motion = the orbit's maximum
        // (periapsis) speed * the ACTUAL per-frame UT advance (deltaUT, passed by the caller as
        // currentUT - prevSampleUT). The earlier estimate used the INSTANTANEOUS orbital speed *
        // Time.unscaledDeltaTime * TimeWarp.CurrentRate, which (a) under-counted the real on-rails warp
        // UT step by ~20x at high warp and (b) used the instantaneous speed, which under-counts an
        // eccentric orbit's faster periapsis arc - together producing false icon-teleports on
        // short-period / eccentric orbits. The per-frame chord (the measured dPos) can never exceed
        // maxSpeed * deltaUT, so the jump predicate (this * the fixed multiplier, floored) never
        // false-fires on real orbital motion at any warp, while a genuine reseed / teleport off the
        // orbit still exceeds it. Returns 0 for a degenerate / unresolved orbit or a non-positive
        // deltaUT, so the jump predicate falls back to the fixed floor (matching the old behavior).
        private static void CountLensSkip(Dictionary<string, int> counts, string reason)
        {
            counts.TryGetValue(reason, out int c);
            counts[reason] = c + 1;
        }

        private static double ComputeConicMaxSpeed(OrbitDriver driver, CelestialBody body)
        {
            if (driver == null || driver.orbit == null || body == null)
                return 0.0;
            double maxSpeed = MapRenderTrace.ComputeMaxOrbitalSpeedMeters(
                driver.orbit.semiMajorAxis, driver.orbit.eccentricity, body.gravParameter,
                driver.orbit.orbitalSpeed);
            if (double.IsNaN(maxSpeed) || double.IsInfinity(maxSpeed))
                return 0.0;
            return maxSpeed;
        }

        private static double ComputeExpectedMotionMeters(double maxSpeed, double deltaUT)
        {
            if (double.IsNaN(deltaUT) || double.IsInfinity(deltaUT) || deltaUT <= 0.0)
                return 0.0;
            if (double.IsNaN(maxSpeed) || double.IsInfinity(maxSpeed) || maxSpeed <= 0.0)
                return 0.0;
            return maxSpeed * deltaUT;
        }

        /// <summary>
        /// The <c>icon-teleport</c> check of a step that involves a <c>Placed</c> frame (map icons
        /// step 6b): the previous frame's pose (the record pose of a Placed frame, the icon of a
        /// conic one) against this frame's, judged by the pure
        /// <see cref="MapRenderTrace.JudgePlacedIconStep"/> from the pose history's speed, never
        /// from the Placed carrier (whose speed is this very step's finite difference). Raises the
        /// gated <c>icon-teleport</c> reason with a <c>PLACED-TELEPORT</c> lead and returns the
        /// history speed the next step reads.
        /// </summary>
        private double CheckPlacedIconMotion(
            MapRenderTrace.IconMotionStep step, PlacedMotionState previous, bool hasPrevious,
            GhostIconPlacement placement, uint pid, string pidKey, string recId, int frame,
            double currentUT, double realtime, int foShiftFrame, Vector3d poseNow, double conicMaxSpeed,
            CelestialBody body, bool bodyChanged, bool iconSuppressedNow, bool suppressionLifted,
            string lineActive, string drawIcons)
        {
            bool justReset = !hasPrevious;
            // A Placed pose may be inertial (an orbit tail) or fixed to the main body's surface (a
            // landed recorded point, which KSP's rotating world frame holds still), so the step is the
            // smaller of the raw and the frame-carried difference; a step across a regime or main-body
            // change is treated like a reset (RotatingFrameCompensation).
            RotatingFrameCompensation.PairKind framePair = justReset
                ? RotatingFrameCompensation.PairKind.NotRotating
                : RotatingFrameCompensation.ClassifyPair(previous.Frame, frameThisPass);
            double frameTurnDeg = justReset
                ? 0.0
                : RotatingFrameCompensation.FrameTurnDegrees(previous.Frame, frameThisPass);
            double dPos = justReset ? double.NaN
                : framePair == RotatingFrameCompensation.PairKind.NotRotating
                    ? (poseNow - previous.Pose).magnitude
                    : RotatingFrameCompensation.EitherFrameStepMeters(previous.Pose, poseNow, frameTurnDeg);
            if (framePair == RotatingFrameCompensation.PairKind.RegimeChanged)
            {
                justReset = true;
                dPos = double.NaN;
                ParsekLog.VerboseRateLimited(MapRenderTrace.Tag, "icon-teleport-frame-regime",
                    string.Format(ic,
                        "icon-teleport step not judged across a world-frame regime change: pid={0} frame={1} "
                        + "rotating={2}->{3} mainBody={4}->{5} (placed step, treated as a reset)",
                        pid, frame, previous.Frame.Rotating, frameThisPass.Rotating,
                        previous.Frame.MainBodyName ?? "(none)", frameThisPass.MainBodyName ?? "(none)"),
                    1.0);
            }
            double deltaUT = prevSampleUT.TryGetValue(pid, out double prevUT) ? currentUT - prevUT : 0.0;
            double escape = justReset
                ? 0.0
                : MapRenderTrace.ComputeEscapeSpeedMeters(body.gravParameter, previous.Pose.magnitude);
            double sampleUTNow = step == MapRenderTrace.IconMotionStep.PlacedToConic
                ? double.NaN
                : placement.SampleUT;
            MapRenderTrace.PlacedMotionVerdict verdict = MapRenderTrace.JudgePlacedIconStep(
                step, dPos, deltaUT, previous.HistorySpeed, escape, conicMaxSpeed,
                previous.SampleUT, sampleUTNow, frame, foShiftFrame, justReset, iconSuppressedNow,
                suppressionLifted, bodyChanged,
                MapRenderTrace.IsSettlingAfterLastTimeJump(frame, currentUT));
            if (verdict.Jump && PassesJumpRateLimit(pid, realtime))
            {
                MapRenderTrace.EmitAnomaly(
                    MapRenderTrace.RenderSurface.ProtoIcon, pidKey, currentUT, currentUT,
                    "icon-teleport",
                    string.Format(ic,
                        "PLACED-TELEPORT step={0} dPos={1}m threshold={2}m expected={3}m speedRef={4}m/s "
                        + "dt={5} | branch={6} pose={7} recordUT={8} sampleUT={9} prevSampleUT={10} "
                        + "body={11} lineActive={12} drawIcons={13} poseR={14}{15}",
                        step,
                        MapRenderTrace.FormatDouble(dPos, "F0"),
                        MapRenderTrace.FormatDouble(verdict.ThresholdMeters, "F0"),
                        MapRenderTrace.FormatDouble(verdict.ExpectedMeters, "F0"),
                        MapRenderTrace.FormatDouble(verdict.SpeedReference, "F1"),
                        MapRenderTrace.FormatDouble(deltaUT, "F3"),
                        placement.Branch ?? "-", placement.PoseKind,
                        MapRenderTrace.FormatDouble(placement.UT, "F1"),
                        MapRenderTrace.FormatDouble(sampleUTNow, "F1"),
                        MapRenderTrace.FormatDouble(previous.SampleUT, "F1"),
                        body.bodyName, lineActive, drawIcons,
                        MapRenderTrace.FormatDouble(poseNow.magnitude, "F0"),
                        RotatingFrameCompensation.FormatFrameTurnSuffix(framePair, frameTurnDeg)),
                    recId);
            }
            return MapRenderTrace.NextPlacedMotionHistorySpeed(
                step, verdict, dPos, deltaUT, previous.HistorySpeed, conicMaxSpeed);
        }

        /// <summary>
        /// A <c>Placed</c> icon against its placement record of this frame: the icon's world position
        /// must be the record body's position plus the record's body-relative pose (the Placed writer
        /// put it there at LateUpdate -45 and the drive Prefix re-applies it on every tick), within
        /// <see cref="MapRenderTrace.PlacedIconPoseToleranceMeters"/>. A raise means something moved the
        /// map vessel after the placement pass; it rides the gated <c>icon-off-orbit</c> reason with a
        /// <c>PLACED-OFF-POSE</c> lead.
        /// </summary>
        private void CheckPlacedIconPose(
            GhostIconPlacement placement, uint pid, string pidKey, string recId, int frame,
            double currentUT, double realtime, Vector3d worldPos, int foShiftFrame,
            string lineActive, string drawIcons)
        {
            bool hasPose = placement.HasPose && !ReferenceEquals(placement.Body, null);
            double misplaced = double.NaN;
            if (hasPose)
                misplaced = (worldPos - (placement.Body.position + placement.BodyRelative)).magnitude;
            double tolerance = MapRenderTrace.PlacedIconPoseToleranceMeters(worldPos.magnitude);
            // The jump's mixed frames last until its first fixed update.
            bool timeJumpSettling = MapRenderTrace.IsSettlingAfterLastTimeJump(frame, currentUT);
            if (!MapRenderTrace.IsPlacedIconOffPose(
                    hasPose, misplaced, tolerance, frame, foShiftFrame, timeJumpSettling)
                || !PassesOffOrbitRateLimit(pid, realtime))
                return;
            MapRenderTrace.EmitAnomaly(
                MapRenderTrace.RenderSurface.ProtoIcon, pidKey, currentUT, placement.UT,
                "icon-off-orbit",
                string.Format(ic,
                    "PLACED-OFF-POSE misplaced={0}m tol={1}m body={2} poseR={3} recordUT={4} branch={5} "
                    + "pose={6} frame={7} lineActive={8} drawIcons={9}",
                    MapRenderTrace.FormatDouble(misplaced, "F0"),
                    MapRenderTrace.FormatDouble(tolerance, "F0"),
                    placement.Body.bodyName,
                    MapRenderTrace.FormatDouble(placement.BodyRelative.magnitude, "F0"),
                    MapRenderTrace.FormatDouble(placement.UT, "F1"),
                    placement.Branch ?? "-", placement.PoseKind, frame, lineActive, drawIcons),
                recId);
        }

        /// <summary>
        /// The lift frame of an icon the drive did not place: measures the icon against the conic the
        /// Director's fresh seed puts it on (epoch baked with the loop shift, sampled at the live clock,
        /// the placement <c>StockConicTreatment.SeedAndDriveLive</c> makes) and raises
        /// <c>icon-teleport</c> when it sits elsewhere. The driver's own orbit is no reference here:
        /// stock propagated it at the raw epoch, so the icon sits on it exactly.
        /// </summary>
        private void CheckUndrivenLift(
            uint pid, string pidKey, string recId, int frame, double currentUT, double realtime,
            Vector3d worldPos, OrbitDriver driver, CelestialBody body, bool justReset,
            string lineActive, string drawIcons)
        {
            if (!Parsek.MapRender.ShadowRenderDriver.TryGetFreshStockConicSeed(
                    pid, frame, out OrbitSegment seed, out string seedBodyName))
                return;
            CelestialBody seedBody = ResolveBodyByName(seedBodyName);
            if (seedBody == null)
                return;
            double shift = GhostMapPresence.GetGhostOrbitEpochShift(pid);
            // The drive seeds a looped ground-ending predicted tail turned with the planet (R4b), so
            // the reference is the same turned copy.
            seed = GhostMapPresence.TurnDisplayedSegmentForGhost(
                pid, seed, shift, seedBody, "probe-undriven-lift");
            Orbit reference = BuildPhaseMatchedReferenceOrbit(seed, seedBody, shift);
            if (reference == null)
                return;
            Vector3d expectedPos = seedBody.position + OrbitRelativePositionYup(reference, currentUT);
            double misplaced = (worldPos - expectedPos).magnitude;
            double deltaUT = prevSampleUT.TryGetValue(pid, out double prevUT) ? currentUT - prevUT : 0.0;
            double expectedMotion = ComputeExpectedMotionMeters(ComputeConicMaxSpeed(driver, body), deltaUT);
            if (!MapRenderTrace.IsUndrivenLiftMisplaced(
                    suppressionLifted: true,
                    drivenThisFrame: false,
                    hasReference: true,
                    justReset: justReset,
                    misplacedMeters: misplaced,
                    expectedMotionMeters: expectedMotion)
                || !PassesJumpRateLimit(pid, realtime))
                return;
            MapRenderTrace.EmitAnomaly(
                MapRenderTrace.RenderSurface.ProtoIcon, pidKey, currentUT, currentUT,
                "icon-teleport",
                string.Format(ic,
                    "LIFT-UNDRIVEN misplaced={0}m expected={1}m loopShift={2} body={3} sma={4} ecc={5} "
                    + "frame={6} lineActive={7} drawIcons={8}",
                    MapRenderTrace.FormatDouble(misplaced, "F0"),
                    MapRenderTrace.FormatDouble(expectedMotion, "F0"),
                    MapRenderTrace.FormatDouble(shift, "F1"),
                    seedBodyName,
                    MapRenderTrace.FormatDouble(seed.semiMajorAxis, "F0"),
                    MapRenderTrace.FormatDouble(seed.eccentricity, "F4"),
                    frame, lineActive, drawIcons),
                recId);
        }

        private bool PassesJumpRateLimit(uint pid, double realtime)
        {
            double last;
            if (lastJumpEmitRealtime.TryGetValue(pid, out last)
                && realtime - last < JumpAnomalyMinIntervalSeconds)
                return false;
            lastJumpEmitRealtime[pid] = realtime;
            return true;
        }

        private bool PassesSnapshotRateLimit(uint pid, double realtime)
        {
            double last;
            if (lastSnapshotEmitRealtime.TryGetValue(pid, out last)
                && realtime - last < SnapshotMinIntervalSeconds)
                return false;
            lastSnapshotEmitRealtime[pid] = realtime;
            return true;
        }

        private bool PassesOffOrbitRateLimit(uint pid, double realtime)
        {
            double last;
            if (lastOffOrbitEmitRealtime.TryGetValue(pid, out last)
                && realtime - last < OffOrbitAnomalyMinIntervalSeconds)
                return false;
            lastOffOrbitEmitRealtime[pid] = realtime;
            return true;
        }

        private bool PassesPolylineOverlapRateLimit(uint pid, double realtime)
        {
            double last;
            if (lastPolylineOverlapEmitRealtime.TryGetValue(pid, out last)
                && realtime - last < OffOrbitAnomalyMinIntervalSeconds)
                return false;
            lastPolylineOverlapEmitRealtime[pid] = realtime;
            return true;
        }

        private bool PassesParityDriftRateLimit(uint pid, double realtime)
        {
            double last;
            if (lastParityDriftEmitRealtime.TryGetValue(pid, out last)
                && realtime - last < ParityDriftAnomalyMinIntervalSeconds)
                return false;
            lastParityDriftEmitRealtime[pid] = realtime;
            return true;
        }

        private bool PassesSynthParityDriftRateLimit(uint pid, double realtime)
        {
            double last;
            if (lastSynthParityDriftEmitRealtime.TryGetValue(pid, out last)
                && realtime - last < ParityDriftAnomalyMinIntervalSeconds)
                return false;
            lastSynthParityDriftEmitRealtime[pid] = realtime;
            return true;
        }

        private bool PassesPolylineParityDriftRateLimit(string recId, double realtime)
        {
            if (string.IsNullOrEmpty(recId))
                return false;
            double last;
            if (lastPolylineParityDriftEmitRealtime.TryGetValue(recId, out last)
                && realtime - last < PolylineParityDriftAnomalyMinIntervalSeconds)
                return false;
            lastPolylineParityDriftEmitRealtime[recId] = realtime;
            return true;
        }

        /// <summary>
        /// Outcome of one FAITHFUL recorded-vs-rendered orbit parity sample: the oracle's
        /// <see cref="Parsek.MapRender.RenderParityOracle.ParityResult"/> plus the contextual values the
        /// emit line carries. <see cref="Sampled"/> is false (and <see cref="SkipReason"/> set) when the
        /// sampler cleanly bailed before a diff (wrong body / no covering recorded segment / degenerate
        /// elements / re-aimed member): the caller MUST treat a non-sampled outcome as "no anomaly", never
        /// as a pass or a drift. internal so the in-game baseline test exercises the REAL orchestration
        /// (the buggy loop-shift bake path included) instead of an inlined copy.
        /// </summary>
        internal readonly struct FaithfulParitySample
        {
            internal bool Sampled { get; }
            internal string SkipReason { get; }
            internal Parsek.MapRender.RenderParityOracle.ParityResult Result { get; }
            internal double Scale { get; }
            internal double RecordedSegmentSma { get; }
            internal double RecordedSegmentEcc { get; }
            internal string RecordedSegmentBody { get; }

            internal FaithfulParitySample(
                bool sampled, string skipReason,
                Parsek.MapRender.RenderParityOracle.ParityResult result, double scale,
                double recordedSegmentSma, double recordedSegmentEcc, string recordedSegmentBody)
            {
                Sampled = sampled;
                SkipReason = skipReason;
                Result = result;
                Scale = scale;
                RecordedSegmentSma = recordedSegmentSma;
                RecordedSegmentEcc = recordedSegmentEcc;
                RecordedSegmentBody = recordedSegmentBody;
            }

            internal static FaithfulParitySample Skip(string reason)
            {
                return new FaithfulParitySample(
                    false, reason,
                    default(Parsek.MapRender.RenderParityOracle.ParityResult),
                    0.0, 0.0, 0.0, null);
            }
        }

        // --- Phase 0 / design §14: recorded-vs-rendered FAITHFUL parity sampler (Unity capture) ---
        //
        // Samples the RENDERED orbit geometry (the live OrbitDriver.orbit that drives both the icon and the
        // orbit line) and the FAITHFUL RECORDED reference (the recorded OrbitSegment covering the ghost's
        // drive clock), both in the SAME Y-up body-relative metres frame (OrbitRelativePositionYup, the same
        // frame the icon's bodyRelPos = GetWorldPos3D - body.position lives in), hands them to the pure
        // RenderParityOracle, and emits a parity-drift anomaly on OverTolerance. FAITHFUL ONLY: a re-aimed /
        // synthesized member (no covering recorded segment at offEffUT, or a recorded segment on a different
        // body than the rendered orbit) is skipped cleanly with no anomaly. Additive observability: no draw
        // change. Gated by the caller's IsEnabled check (the whole probe LateUpdate is IsEnabled-gated).
        //
        // Returns the FaithfulParitySample (the oracle result + context) so the in-game baseline test can
        // assert on the REAL orchestration (not an inlined copy). The probe ignores the return value; only
        // the rate-limited emit-on-OverTolerance below has a production side effect.
        private Parsek.MapRender.RenderParityOracle.ParityResult TrySampleAndEmitFaithfulOrbitParity(
            Orbit renderedOrbit, CelestialBody renderedBody, Vector3d iconBodyRel,
            double offEffUT, double offShift, double loopShift, double currentUT,
            uint pid, string pidKey, string recId, string lineActive, string bodyName, double realtime)
        {
            // The Director's fresh StockConic seed (when present) feeds the RE-AIM gate: a re-aimed
            // window's seed differs from the covering recorded segment, so the faithful lens stands down
            // for it (the synthesized lens owns rendered-vs-intended). No fresh seed -> null -> ungated
            // (a TracedPath/hidden member never reaches a measurable covering conic anyway).
            OrbitSegment? intendedSeed = null;
            if (Parsek.MapRender.ShadowRenderDriver.TryGetFreshStockConicSeed(
                    pid, Time.frameCount, out OrbitSegment freshSeed, out string _))
                intendedSeed = freshSeed;

            FaithfulParitySample sample = ComputeFaithfulOrbitParity(
                renderedOrbit, renderedBody, loopShift, currentUT, recId, intendedSeed,
                GhostMapPresence.FindRecordingIndexByVesselPid(pid),
                GhostMapPresence.TryGetOverlapCycleForPid(pid, out int _, out long copyCycle)
                    ? copyCycle : GhostPlaybackLogic.PrimaryCopyCycle);

            // Batch skip/sample accounting (house convention: count in the loop, one summary after it -
            // see the LateUpdate summary emit). Without this, "zero parity lines" in a sign-off log was
            // indistinguishable from "the oracle never measured anything", which is exactly how the
            // loop-ghost lookup blindness survived three sign-off runs.
            if (!sample.Sampled)
            {
                string reason = sample.SkipReason ?? "unknown";
                faithfulParitySkipCounts.TryGetValue(reason, out int c);
                faithfulParitySkipCounts[reason] = c + 1;
                return sample.Result;
            }
            faithfulParitySampledCount++;
            Parsek.MapRender.RenderParityOracle.ParityResult result = sample.Result;
            if (!result.HasMeasurement || !result.OverTolerance)
                return result;
            faithfulParityOverCount++;
            if (!PassesParityDriftRateLimit(pid, realtime))
                return result;

            MapRenderTrace.EmitAnomaly(
                MapRenderTrace.RenderSurface.ProtoOrbitLine, pidKey, currentUT, offEffUT,
                MapRenderTrace.AnomalyParityDrift,
                string.Format(ic,
                    "mode=faithful maxDev={0}m tol={1}m scale={2}m refCount={3} rendCount={4} "
                    + "countMismatch={5} offShift={6} loopShift={7} effUT={8} | recSeg=[sma={9} ecc={10} body={11}] "
                    + "rendOrbit=[sma={12} ecc={13} body={14}] iconR={15} lineActive={16}",
                    MapRenderTrace.FormatDouble(result.MaxDeviationMeters, "F0"),
                    MapRenderTrace.FormatDouble(result.ToleranceMeters, "F0"),
                    MapRenderTrace.FormatDouble(sample.Scale, "F0"),
                    result.ReferenceCount, result.RenderedCount, result.CountMismatch,
                    MapRenderTrace.FormatDouble(offShift, "F1"),
                    MapRenderTrace.FormatDouble(loopShift, "F1"),
                    MapRenderTrace.FormatDouble(offEffUT, "F1"),
                    MapRenderTrace.FormatDouble(sample.RecordedSegmentSma, "F0"),
                    MapRenderTrace.FormatDouble(sample.RecordedSegmentEcc, "F4"),
                    sample.RecordedSegmentBody ?? "(null)",
                    MapRenderTrace.FormatDouble(renderedOrbit.semiMajorAxis, "F0"),
                    MapRenderTrace.FormatDouble(renderedOrbit.eccentricity, "F4"),
                    bodyName,
                    MapRenderTrace.FormatDouble(iconBodyRel.magnitude, "F0"),
                    lineActive),
                recId);
            return result;
        }

        private bool WasHandedToANewerLaunch(uint pid, double dPos)
        {
            bool has = prevLoopShift.TryGetValue(pid, out double before);
            double now = GhostMapPresence.GetGhostOrbitEpochShift(pid);
            int index = GhostMapPresence.FindRecordingIndexByVesselPid(pid);
            if (!MapRenderTrace.IsHandedToANewerLaunch(
                    has, before, now, has && GhostMapPresence.AnOlderLaunchReplaysAtShift(index, before)))
                return false;
            ParsekLog.VerboseRateLimited(MapRenderTrace.Tag, "icon-teleport-newer-launch|" + pid.ToString(ic),
                string.Format(ic,
                    "icon-teleport step not judged, the icon went to a newer launch: pid={0} rec=#{1} dPos={2}m loopShift={3}->{4}",
                    pid, index, MapRenderTrace.FormatDouble(dPos, "F0"),
                    MapRenderTrace.FormatDouble(before, "F1"), MapRenderTrace.FormatDouble(now, "F1")), 1.0);
            return true;
        }

        // The pure-orchestration CORE of the faithful parity sample: resolve the recorded reference, build
        // the PHASE-MATCHED reference orbit, sample both, and run the oracle diff. No emit, no rate-limit,
        // no per-pid state - so the in-game baseline test drives the EXACT production geometry path (the
        // recorded-segment lookup, the loop-shift epoch bake, the OrbitRelativePositionYup sampling, the
        // scale-derived tolerance, the oracle diff) end-to-end, including the loop-shifted bake that the
        // BLOCKER fix corrects. internal for that test.
        internal static FaithfulParitySample ComputeFaithfulOrbitParity(
            Orbit renderedOrbit, CelestialBody renderedBody,
            double loopShift, double currentUT, string recId,
            OrbitSegment? intendedSeed = null, int recordingIndex = -1,
            long copyCycle = GhostPlaybackLogic.PrimaryCopyCycle)
        {
            if (renderedOrbit == null || renderedBody == null)
                return FaithfulParitySample.Skip("no-rendered-orbit");
            if (string.IsNullOrEmpty(recId))
                return FaithfulParitySample.Skip("no-recId");

            // Resolve the FAITHFUL recorded reference: the recorded OrbitSegment covering the ghost's
            // RECORDED clock, on the SAME body as the rendered orbit. THE LOOKUP CLOCK IS THE RECORDED
            // CLOCK (currentUT - loopShift), NOT the icon-drive clock: rec.OrbitSegments live on the
            // recorded timeline, and under the (unconditional since 8e S4) director epoch-bake drive the
            // icon-drive clock equals currentUT, which for any loop ghost past its first iteration lies
            // loopShift BEYOND the recorded span - looking the segment up there silently skipped every
            // loop-shifted ghost in production ("no-covering-segment"), leaving the top regression class
            // unguarded while the sign-off read "zero drift" (the stack-review BLOCKER). The recorded
            // clock is path-independent: on the legacy raw-epoch path it equals the icon-drive effUT, on
            // the director path it lands inside the recorded span. A re-aim / synthesized member, a window
            // with no covering segment, or a different-body segment -> skip (no false anomaly): the
            // deliberate division of labor with the synthesized lens is unchanged.
            if (!Parsek.GhostMapPresence.TryGetCommittedRecordingById(
                    recId, out int _, out Recording rec)
                || rec == null || rec.OrbitSegments == null || rec.OrbitSegments.Count == 0)
                return FaithfulParitySample.Skip("no-recording-or-segments");

            double lookupUT = ResolveFaithfulLookupUT(currentUT, loopShift);
            // Looked up among the legs the map draws, so a leg stored in pieces compares equal to its seed.
            OrbitSegment? coveringMaybe = TrajectoryMath.FindOrbitSegment(DrawnLegs(rec), lookupUT);
            if (!coveringMaybe.HasValue)
                return FaithfulParitySample.Skip("no-covering-segment"); // re-aim / trim gap -> skip
            OrbitSegment covering = coveringMaybe.Value;
            if (!TrajectoryMath.HasUsableOrbitSegmentElements(covering))
                return FaithfulParitySample.Skip("degenerate-elements");
            // Faithful-only frame guard: the rendered and recorded body-relative inertial positions are
            // comparable ONLY about the SAME body. A different recorded body is a re-aim / SOI-leg case -> skip.
            if (!string.Equals(covering.bodyName, renderedBody.bodyName, System.StringComparison.Ordinal))
                return FaithfulParitySample.Skip("body-mismatch");
            CelestialBody recordedBody = ResolveBodyByName(covering.bodyName);
            if (recordedBody == null)
                return FaithfulParitySample.Skip("recorded-body-unresolved");

            // RE-AIM GATE (the flag-ON playtest false-positive, 2026-07-04): pre-B1, re-aimed members were
            // excluded from this lens by ACCIDENT (the drive-clock lookup fell outside the recorded span);
            // the recorded-clock lookup removed that accident, so a looped re-aim owner's heliocentric leg
            // started faithful-diffing its RE-AIMED rendered conic against the RECORDED transfer - an
            // 18-32 Gm "drift" on a CORRECT render (the re-aim differs from the recording BY DESIGN).
            // The explicit gate: when the caller supplies the Director's fresh seed and it is NOT the
            // covering recorded segment (the producer re-aimed this window), skip - rendered-vs-INTENDED
            // is the synthesized lens's job. A faithful member's seed IS the recorded segment (fed
            // verbatim), so it compares equal and a WRONG DRAW on a faithful member still fires. A
            // transient seed-vs-covering mismatch at a segment boundary skips one frame and re-measures.
            if (intendedSeed.HasValue && !AreSameConicElements(intendedSeed.Value, covering))
                return FaithfulParitySample.Skip("reaimed-or-foreign-seed");
            // In the frame a marker is placed the Director has no seed yet, and a window that turns its launch
            // orbits has put the marker on the turned one: that is what it is measured against then.
            if (!intendedSeed.HasValue && GhostMapPresence.TryGetOwnLegOfTheLaunch(
                    recordingIndex, rec, currentUT, lookupUT, out OrbitSegment? own, copyCycle))
            {
                if (!own.HasValue || !TrajectoryMath.HasUsableOrbitSegmentElements(own.Value)
                    || !string.Equals(own.Value.bodyName, covering.bodyName, System.StringComparison.Ordinal))
                    return FaithfulParitySample.Skip("reaimed-or-foreign-seed");
                covering = own.Value;
            }

            // RENDERED sampling clock: derived from the live orbit's OWN epoch convention (the same
            // state-inspection discipline as the synthesized lens's epoch gate, warp-immune - never a
            // drive-truth frame stamp, which can be up to SeedFreshnessFrames stale at a reseed boundary
            // and read orbitalSpeed x lag as false drift at warp):
            //   - epoch == covering.epoch + loopShift (director bake)  -> sample at currentUT
            //   - epoch == covering.epoch (legacy raw)                 -> sample at currentUT - loopShift
            //   - neither (creation / rebind / segment-transition)     -> skip, measured next frame
            // Either way the rendered arc lands on the SAME recorded phase as the reference below, so a
            // faithful loop ghost reads ~0 in BOTH conventions while a wrong-elements / off-orbit draw
            // still drifts.
            double renderedClockUT;
            if (IsSynthEpochConventionBaked(
                    renderedOrbit.epoch, covering.epoch, loopShift, out bool isRawConvention))
                renderedClockUT = currentUT;
            else if (isRawConvention)
                renderedClockUT = lookupUT;
            else
                return FaithfulParitySample.Skip("epoch-transition");

            // Build the rendered Orbit's own visible-span half-window from its period (a full conic) or a
            // fixed window (degenerate / hyperbolic). The RECORDED reference is sampled at the LIVE clock
            // (currentUT) on the +loopShift-baked reference orbit (BuildPhaseMatchedReferenceOrbit), so it
            // traces the recorded mean-anomaly arc the ghost SHOULD draw; the RENDERED orbit is sampled at
            // renderedClockUT (its own epoch-convention clock, above). Keeping the reference phase
            // controlled solely by loopShift keeps the phase-match load-bearing: a wrong loopShift still
            // drifts.
            double halfSpan = ResolveOrbitSampleHalfSpanSeconds(renderedOrbit);
            double[] referenceUTs = Parsek.MapRender.RenderGeometrySampler.BuildSampleUTs(
                currentUT, halfSpan, ParityOrbitSampleCount);
            double[] renderedUTs = Parsek.MapRender.RenderGeometrySampler.BuildSampleUTs(
                renderedClockUT, halfSpan, ParityOrbitSampleCount);
            if (referenceUTs.Length == 0 || renderedUTs.Length == 0)
                return FaithfulParitySample.Skip("no-sample-uts");

            // Rendered samples in the Y-up body-relative frame at the rendered orbit's own clock. NOTE:
            // no icon vertex is appended to the rendered set - the oracle's deviation is one-sided (max
            // over REFERENCE points of the nearest distance to the RENDERED polyline), so an extra
            // rendered vertex can only LOWER distances: it cannot catch an off-arc icon and can only mask
            // real drift. Icon-off-its-own-line detection lives solely in the icon-off-orbit angle check.
            var renderedPts = new Vector3d[renderedUTs.Length];
            for (int i = 0; i < renderedUTs.Length; i++)
                renderedPts[i] = OrbitRelativePositionYup(renderedOrbit, renderedUTs[i]);

            // The recorded reference orbit, built ONCE from the covering segment's Kepler elements with its
            // epoch PHASE-MATCHED to the live rendered orbit (epoch = seg.epoch + loopShift; loopShift == 0 ->
            // BuildOrbitFromSegment verbatim). Wrapped in a try/catch: an unexpected getRelativePositionAtUT
            // throw on degenerate reconstructed elements skips this parity sample (no measurement) rather
            // than aborting the rest of the tracing-on probe pass. (BuildSampleUTs includes the exact centre
            // sample, so no separate currentUT anchor point is appended - it was a duplicate.)
            // The seed-vs-covering gate above compares the RAW segments; the reference the rendered
            // conic is measured against is the copy the map draws: turned with the planet for a looped
            // ground-ending predicted tail (R4b), the covering segment itself otherwise.
            OrbitSegment drawnCovering = CoveringAsDrawn(rec, recordingIndex, covering, lookupUT, loopShift, recordedBody, copyCycle);
            Orbit recordedOrbit = BuildPhaseMatchedReferenceOrbit(drawnCovering, recordedBody, loopShift);
            if (recordedOrbit == null)
                return FaithfulParitySample.Skip("reference-orbit-build-failed");
            var referencePts = new Vector3d[referenceUTs.Length];
            try
            {
                for (int i = 0; i < referenceUTs.Length; i++)
                    referencePts[i] = OrbitRelativePositionYup(recordedOrbit, referenceUTs[i]);
            }
            catch (System.Exception)
            {
                return FaithfulParitySample.Skip("reference-sample-threw");
            }

            double[] referenceFlat = Parsek.MapRender.RenderGeometrySampler.Flatten(
                referencePts, referencePts.Length);
            double[] renderedFlat = Parsek.MapRender.RenderGeometrySampler.Flatten(
                renderedPts, renderedPts.Length);

            // Per-scenario tolerance derived from the recorded reference's OWN scale (its bounding-box
            // diagonal) - NOT a blanket metre constant (a LKO arc and a heliocentric transfer want wildly
            // different absolute tolerances). 0.1% of the arc extent separates a faithful draw from a
            // looped-rotation / off-orbit / wrong-element draw with margin.
            double scale = Parsek.MapRender.RenderParityOracle.EstimateScaleFromPoints(referenceFlat);
            double tol = Parsek.MapRender.RenderParityOracle.ToleranceForScale(scale);
            Parsek.MapRender.RenderParityOracle.ParityResult result =
                Parsek.MapRender.RenderParityOracle.ComputeDrift(
                    Parsek.MapRender.RenderParityOracle.ParityMode.Faithful,
                    referenceFlat, renderedFlat, tol);

            return new FaithfulParitySample(
                true, null, result, scale,
                covering.semiMajorAxis, covering.eccentricity, covering.bodyName);
        }

        /// <summary>The recorded leg <paramref name="covering"/> as the map draws it at the ghost's recorded clock:
        /// turned like the piece of it the launch flies there. A launch aimed again on the way flies only the rest of
        /// the leg as recorded, and that rest turns with where the ship goes.</summary>
        internal static OrbitSegment CoveringAsDrawn(
            Recording rec, int recordingIndex, OrbitSegment covering, double lookupUT, double loopShift, CelestialBody body,
            long copyCycle = GhostPlaybackLogic.PrimaryCopyCycle)
        {
            covering = GhostMapPresence.PieceOfLegFlownAt(recordingIndex, rec, covering, lookupUT, copyCycle);
            return GhostPlaybackLogic.TurnMapTailSegment(
                rec, covering, loopShift, body, "probe-faithful",
                GhostMapPresence.ResolveMapConicTurnBack(recordingIndex, covering, loopShift));
        }

        // The seed of each pid, the physics time it was first seen at, and the orbit drawn before that and last.
        private readonly Dictionary<uint, SeenSeed> seenSeedByPid = new Dictionary<uint, SeenSeed>();

        internal struct SeenSeed
        {
            internal OrbitSegment Seed;
            internal float SinceFixedTime;
            internal OrbitSegment DrawnBefore;
            internal OrbitSegment DrawnLast;
        }

        /// <summary>
        /// True while the orbit of <paramref name="pid"/> cannot carry <paramref name="seed"/> yet: the Director hands
        /// out another conic after the drive has run, and the drive puts the orbit on it at the next physics step.
        /// Until then the last leg is drawn, which ends where this one begins. The epoch gate names that frame only when the
        /// two legs differ in epoch; an aimed coast keeps the recorded one. An orbit that is not the one drawn before, on
        /// the clock it was drawn on (<paramref name="drawn"/>, its epoch included), was placed wrong and is measured.
        /// Pure over <paramref name="seen"/>.
        /// </summary>
        internal static bool IsSeedNotDrivenYet(
            Dictionary<uint, SeenSeed> seen, uint pid, in OrbitSegment seed, in OrbitSegment drawn, float fixedTime)
        {
            if (!seen.TryGetValue(pid, out SeenSeed last))
                last = new SeenSeed { Seed = seed, SinceFixedTime = float.NaN };
            else if (!TrajectoryMath.AreOrbitSegmentsEquivalentForMapDisplay(last.Seed, seed))
            {
                last.Seed = seed;
                last.SinceFixedTime = fixedTime;
                last.DrawnBefore = last.DrawnLast;
            }
            last.DrawnLast = drawn;
            seen[pid] = last;
            return last.SinceFixedTime == fixedTime && AreSameConicElements(last.DrawnBefore, drawn);
        }

        private static OrbitSegment ElementsOf(Orbit orbit, string bodyName) => new OrbitSegment
        {
            inclination = orbit.inclination, eccentricity = orbit.eccentricity, semiMajorAxis = orbit.semiMajorAxis,
            longitudeOfAscendingNode = orbit.LAN, argumentOfPeriapsis = orbit.argumentOfPeriapsis,
            meanAnomalyAtEpoch = orbit.meanAnomalyAtEpoch, epoch = orbit.epoch, bodyName = bodyName,
        };

        // --- A1 cutover-instrument / design §14: SYNTHESIZED-mode conic parity (Unity capture) ---
        //
        // Samples the RENDERED orbit geometry (the live OrbitDriver.orbit) and the PRODUCER'S INTENDED arc
        // (the Director's fresh StockConic seed = intent.Payload.Conic, the re-aimed OrbitSegment the spine
        // fed the drive THIS frame), both in the SAME Y-up body-relative metres frame, hands them to the
        // pure RenderParityOracle in ParityMode.Synthesized, and emits a parity-drift anomaly on
        // OverTolerance. Validates DRAW-fidelity (rendered == intended), NOT solve-correctness. The intended
        // reference is built PHASE-MATCHED to the live rendered orbit (its epoch baked with the SAME loop
        // shift StockConicTreatment.SeedAndDriveLive drove the rendered conic with) and BOTH orbits are
        // sampled at the SAME live-clock UTs, so a LOOPED re-aim member lands on the same arc as its rendered
        // orbit and reads ~0 when the draw is faithful to the seed (the false-drift BLOCKER fix - the raw-
        // epoch reference traced a different mean-anomaly half-arc and false-fired on every looped member).
        // When there is no fresh seed (a TracedPath / faithful-fallback / hidden member) it skips cleanly. A
        // faithful StockConic member's rendered orbit IS the seed (loop or not), so the diff reads ~0 and
        // never emits - the synthesized lens only LIGHTS UP on a re-aim DRAW regression (rendered conic
        // diverging from the re-aimed seed it was driven from), which the faithful lens (orbit-vs-recorded-
        // segment) skips for exactly those re-aimed members. Additive observability: no draw change. Gated by
        // the caller's IsEnabled check.
        private void TrySampleAndEmitSynthesizedConicParity(
            Orbit renderedOrbit, CelestialBody renderedBody, Vector3d iconBodyRel,
            double currentUT, double effUT, double loopShift, uint pid, string pidKey, string recId,
            string lineActive, string bodyName, double realtime)
        {
            int frame = Time.frameCount;
            // The intended arc: the Director's fresh StockConic seed for this pid. No fresh seed (TracedPath /
            // faithful-fallback / hidden / no shadow run) -> nothing to diff against, skip (no anomaly).
            if (!Parsek.MapRender.ShadowRenderDriver.TryGetFreshStockConicSeed(
                    pid, frame, out OrbitSegment intendedSeg, out string seedBody))
                return;

            // CREATION / REBIND TRANSIENT GATE: only measure when the live orbit ACTUALLY carries the
            // director epoch-bake convention (epoch == seg.epoch + loopShift) the currentUT sampling below
            // assumes. A fresh seed does NOT guarantee the orbit was driven from it yet: in an
            // ApplyOrbitToVessel rebind window the orbit still carries the RAW
            // seg.epoch until the next icon-drive FixedUpdate bakes it, so sampling it at currentUT against
            // the +loopShift-baked reference reads a phase offset of n*loopShift - a huge FALSE drift on
            // identical elements (the live 777km/2709km creation-frame emits; a loop member's shift can be
            // years). Direct STATE inspection (the orbit's own epoch) is warp-immune, unlike a drive-truth
            // frame-freshness window. Raw-epoch frames skip quietly (known 1-frame transient, measured next
            // frame once baked); an epoch matching NEITHER convention is logged distinctly (unexplained -
            // worth eyes, but not a geometry measurement). Production-only: the in-game synth fixtures call
            // the core directly and pass their own icon clock, so they bypass this gate by design.
            if (!IsSynthEpochConventionBaked(
                    renderedOrbit.epoch, intendedSeg.epoch, loopShift, out bool isRawConvention))
            {
                // Review N18: classify the skip (pure helper) and SPLIT the rate-limit key by class -
                // the two known transients aggregate per class, but an UNEXPLAINED epoch keys per pid so
                // one ghost's steady mystery cannot swallow another ghost's first occurrence. The
                // prior-seed case (orbit still baked to the PREVIOUS seed's epoch on a reseed frame) is
                // labeled distinctly instead of UNEXPLAINED so sign-off logs read clean.
                double lastBaked = lastBakedSynthEpochByPid.TryGetValue(pid, out double lb)
                    ? lb : double.NaN;
                SynthEpochSkipClass skipClass =
                    ClassifySynthEpochSkip(isRawConvention, renderedOrbit.epoch, lastBaked);
                string rateKey =
                    skipClass == SynthEpochSkipClass.Unexplained
                        ? "synth-parity-epoch-gate-unexplained-"
                            + pid.ToString(System.Globalization.CultureInfo.InvariantCulture)
                        : (skipClass == SynthEpochSkipClass.RawTransient
                            ? "synth-parity-epoch-gate-raw"
                            : "synth-parity-epoch-gate-prior-seed");
                ParsekLog.VerboseRateLimited("MapRender", rateKey,
                    string.Format(ic,
                        "Synth parity skipped: rendered orbit epoch={0:F3} is not the baked convention "
                        + "(seg.epoch={1:F3} + loopShift={2:F1}) - {3} pid={4} recId={5} frame={6}",
                        renderedOrbit.epoch, intendedSeg.epoch, loopShift,
                        DescribeSynthEpochSkip(skipClass),
                        pid, recId ?? "<none>", frame),
                    5.0);
                return;
            }
            // Remember the last epoch that PASSED the baked gate for this pid: it is the prior-seed
            // reference the classifier above uses to name a reseed transient.
            lastBakedSynthEpochByPid[pid] = renderedOrbit.epoch;

            // The intended arc is the seed as the drive drew it: turned with the planet for a looped
            // ground-ending predicted tail (R4b, the same copy the Director drive seeds with).
            CelestialBody intendedBody = ResolveBodyByName(seedBody);
            if (intendedBody != null)
                intendedSeg = GhostMapPresence.TurnDisplayedSegmentForGhost(
                    pid, intendedSeg, loopShift, intendedBody, "probe-synthesized");
            SynthesizedConicParitySample sample = ComputeSynthesizedConicParity(
                renderedOrbit, renderedBody, intendedSeg, seedBody, loopShift, currentUT, effUT);
            if (!sample.Sampled)
                return;
            Parsek.MapRender.RenderParityOracle.ParityResult result = sample.Result;
            if (!result.HasMeasurement || !result.OverTolerance)
                return;
            if (!PassesSynthParityDriftRateLimit(pid, realtime))
                return;

            MapRenderTrace.EmitAnomaly(
                MapRenderTrace.RenderSurface.ProtoOrbitLine, pidKey, currentUT, currentUT,
                MapRenderTrace.AnomalyParityDrift,
                string.Format(ic,
                    "mode=synthesized maxDev={0}m tol={1}m scale={2}m refCount={3} rendCount={4} "
                    + "countMismatch={5} | intendedSeg=[sma={6} ecc={7} body={8}] "
                    + "rendOrbit=[sma={9} ecc={10} body={11}] iconR={12} lineActive={13}",
                    MapRenderTrace.FormatDouble(result.MaxDeviationMeters, "F0"),
                    MapRenderTrace.FormatDouble(result.ToleranceMeters, "F0"),
                    MapRenderTrace.FormatDouble(sample.Scale, "F0"),
                    result.ReferenceCount, result.RenderedCount, result.CountMismatch,
                    MapRenderTrace.FormatDouble(intendedSeg.semiMajorAxis, "F0"),
                    MapRenderTrace.FormatDouble(intendedSeg.eccentricity, "F4"),
                    intendedSeg.bodyName ?? "(null)",
                    MapRenderTrace.FormatDouble(renderedOrbit.semiMajorAxis, "F0"),
                    MapRenderTrace.FormatDouble(renderedOrbit.eccentricity, "F4"),
                    bodyName,
                    MapRenderTrace.FormatDouble(iconBodyRel.magnitude, "F0"),
                    lineActive),
                recId);
        }

        /// <summary>
        /// Outcome of one SYNTHESIZED-mode rendered-conic-vs-intended-arc parity sample. <see cref="Sampled"/>
        /// is false (with <see cref="SkipReason"/>) when the sampler cleanly bailed before a diff (no rendered
        /// orbit / different intended body / degenerate intended elements / reference build or sample fault):
        /// the caller MUST treat a non-sampled outcome as "no anomaly". internal so an in-game baseline test
        /// can exercise the REAL orchestration.
        /// </summary>
        internal readonly struct SynthesizedConicParitySample
        {
            internal bool Sampled { get; }
            internal string SkipReason { get; }
            internal Parsek.MapRender.RenderParityOracle.ParityResult Result { get; }
            internal double Scale { get; }

            internal SynthesizedConicParitySample(
                bool sampled, string skipReason,
                Parsek.MapRender.RenderParityOracle.ParityResult result, double scale)
            {
                Sampled = sampled;
                SkipReason = skipReason;
                Result = result;
                Scale = scale;
            }

            internal static SynthesizedConicParitySample Skip(string reason)
            {
                return new SynthesizedConicParitySample(
                    false, reason,
                    default(Parsek.MapRender.RenderParityOracle.ParityResult), 0.0);
            }
        }

        // The pure-orchestration CORE of the synthesized conic parity sample: build the intended re-aimed
        // reference orbit from the Director's seed segment PHASE-MATCHED to the live rendered orbit (the SAME
        // BuildPhaseMatchedReferenceOrbit loop-shift epoch bake the faithful path uses, NOT the raw-epoch
        // BuildOrbitFromSegment - that was the false-drift BLOCKER on LOOPED members), sample BOTH the
        // rendered orbit and the intended reference at the SAME live-clock UTs in the SAME Y-up body-relative
        // frame, and run the oracle diff in ParityMode.Synthesized. No emit, no rate-limit, no per-pid state.
        // internal for an in-game baseline test.
        internal static SynthesizedConicParitySample ComputeSynthesizedConicParity(
            Orbit renderedOrbit, CelestialBody renderedBody,
            OrbitSegment intendedSeg, string seedBody, double loopShift, double currentUT, double effUT)
        {
            if (renderedOrbit == null || renderedBody == null)
                return SynthesizedConicParitySample.Skip("no-rendered-orbit");
            // The seed's frame body must match the rendered orbit's body: the body-relative inertial
            // positions are comparable ONLY about the same body. A mismatch is a stale-seed / SOI-leg race
            // (the icon is on the next body's orbit while the seed still names the prior body) -> skip.
            string intendedBodyName = !string.IsNullOrEmpty(seedBody) ? seedBody : intendedSeg.bodyName;
            if (!string.Equals(intendedBodyName, renderedBody.bodyName, System.StringComparison.Ordinal))
                return SynthesizedConicParitySample.Skip("body-mismatch");
            if (!TrajectoryMath.HasUsableOrbitSegmentElements(intendedSeg))
                return SynthesizedConicParitySample.Skip("degenerate-elements");

            // The intended reference orbit, built from the seed's Kepler elements PHASE-MATCHED to the live
            // rendered orbit via the SAME BuildPhaseMatchedReferenceOrbit helper the faithful path uses. The
            // producer DRIVES the rendered conic at epoch = seg.epoch + loopShift (StockConicTreatment
            // .SeedAndDriveLive, GhostOrbitLinePatch.cs:410 with shift = GetGhostOrbitEpochShift(pid)) and
            // propagates it at the LIVE clock, so the reference MUST use the SAME loop-shift epoch bake and be
            // sampled at the SAME live-clock UTs - otherwise a LOOPED member samples a different mean-anomaly
            // half-arc and reads a FALSE drift on a CORRECT draw (the BLOCKER this fix corrects). When the
            // draw is faithful to the seed, both orbits land on the same phase at the same UT and read ~0.
            // A non-loop member's loopShift is ~0, so this is BuildOrbitFromSegment verbatim.
            Orbit intendedOrbit = BuildPhaseMatchedReferenceOrbit(intendedSeg, renderedBody, loopShift);
            if (intendedOrbit == null)
                return SynthesizedConicParitySample.Skip("intended-orbit-build-failed");

            double halfSpan = ResolveOrbitSampleHalfSpanSeconds(renderedOrbit);
            // Sample the INTENDED reference at the LIVE clock (currentUT) with its epoch baked + loopShift, and
            // the RENDERED orbit at the icon-drive clock the CALLER passes as effUT (the clock the rendered orbit
            // actually sits on). In PRODUCTION the synth lens runs only under the director epoch-bake path (it
            // requires TryGetFreshStockConicSeed, which implies IsDirectorDriveActive: the conic is propagated at
            // the live clock), so the caller passes effUT == currentUT and both arcs cover the same span - a
            // faithful draw reads ~0. A caller holding an orbit on the RAW recorded epoch passes
            // effUT == currentUT - loopShift, which lands it on the same recorded phase as the
            // +loopShift-baked reference. A wrong loopShift moves only the reference, so the phase-match stays
            // load-bearing in both cases.
            double[] referenceUTs = Parsek.MapRender.RenderGeometrySampler.BuildSampleUTs(
                currentUT, halfSpan, ParityOrbitSampleCount);
            double[] renderedUTs = Parsek.MapRender.RenderGeometrySampler.BuildSampleUTs(
                effUT, halfSpan, ParityOrbitSampleCount);
            if (referenceUTs.Length == 0 || renderedUTs.Length == 0)
                return SynthesizedConicParitySample.Skip("no-sample-uts");

            // NOTE: no icon vertex is appended to the rendered set - the oracle's deviation is one-sided
            // (max over REFERENCE points of nearest distance to the RENDERED polyline), so an extra
            // rendered vertex can only LOWER distances: it could never catch an icon parked off the
            // intended arc and could only mask real drift, while permanently printing countMismatch=True.
            // Icon-off-its-own-line detection lives solely in the icon-off-orbit angle check.
            var renderedPts = new Vector3d[renderedUTs.Length];
            var referencePts = new Vector3d[referenceUTs.Length];
            try
            {
                for (int i = 0; i < referenceUTs.Length; i++)
                    referencePts[i] = OrbitRelativePositionYup(intendedOrbit, referenceUTs[i]);
                for (int i = 0; i < renderedUTs.Length; i++)
                    renderedPts[i] = OrbitRelativePositionYup(renderedOrbit, renderedUTs[i]);
            }
            catch (System.Exception)
            {
                return SynthesizedConicParitySample.Skip("sample-threw");
            }

            double[] referenceFlat = Parsek.MapRender.RenderGeometrySampler.Flatten(
                referencePts, referencePts.Length);
            double[] renderedFlat = Parsek.MapRender.RenderGeometrySampler.Flatten(
                renderedPts, renderedPts.Length);

            double scale = Parsek.MapRender.RenderParityOracle.EstimateScaleFromPoints(referenceFlat);
            double tol = Parsek.MapRender.RenderParityOracle.ToleranceForScale(scale);
            Parsek.MapRender.RenderParityOracle.ParityResult result =
                Parsek.MapRender.RenderParityOracle.ComputeDrift(
                    Parsek.MapRender.RenderParityOracle.ParityMode.Synthesized,
                    referenceFlat, renderedFlat, tol);

            return new SynthesizedConicParitySample(true, null, result, scale);
        }

        // --- ENCOUNTER-GEOMETRY instrument: the seam-endpoint sample (Unity capture) ---
        //
        // The 2026-06-15 looped-re-aim defect (todo-and-known-bugs.md) is that the rendered TRANSFER ARC
        // dead-ends ~1 SOI radius short of the destination while the ICON reaches the SOI, and every
        // existing surface is blind to it: RenderParityOracle measures each segment against its OWN
        // reference (so it cannot see the gap BETWEEN two segments) and explicitly skips re-aimed
        // members; loop-seam-teleport measures the ghost TRANSFORM rather than the drawn line; the
        // re-aim probes measure the SOLVE. This lens measures the RENDERED CONIC at the recorded
        // handoff instant against the destination body's SOI sphere at that same instant.
        //
        // Read-only observability. No draw change, no state mutation, no gameplay effect.

        /// <summary>
        /// Outcome of one seam-endpoint sample: the pure oracle's result plus the context the emit line
        /// carries. <see cref="Sampled"/> is false (and <see cref="SkipReason"/> set) when the capture
        /// cleanly bailed before a measurement; the caller MUST treat a non-sampled outcome as "no
        /// anomaly", never as a pass. internal so an in-game cell CAN drive the REAL capture path -
        /// stated as an affordance, not as a fact: no such cell exists yet, unlike the eight that drive
        /// the sibling parity captures. The gap is filed in the M-06 entry of todo-and-known-bugs.md;
        /// the three pure DECISIONS the capture makes are covered headlessly in the meantime
        /// (SeamEndpointOracleTests), which leaves only the propagation pair unverified.
        /// </summary>
        internal readonly struct SeamEndpointSample
        {
            internal bool Sampled { get; }
            internal string SkipReason { get; }
            internal Parsek.MapRender.SeamEndpointOracle.SeamEndpointResult Result { get; }
            /// <summary>Body the rendered conic (and the covering recorded segment) is framed about.</summary>
            internal string FromBody { get; }
            /// <summary>Body of the next recorded segment - the destination whose SOI is measured.</summary>
            internal string ToBody { get; }
            /// <summary>The seam UT on the RECORDED timeline (the next segment's startUT).</summary>
            internal double RecordedSeamUT { get; }
            /// <summary>The same instant on the RENDERED conic's own clock (see <see cref="ClockConvention"/>).</summary>
            internal double SeamUT { get; }
            /// <summary>Which clock convention the rendered conic was read on: baked / raw / assumed-live.</summary>
            internal string ClockConvention { get; }
            /// <summary>Whether the Director's fresh seed matched the covering recorded segment.</summary>
            internal string SeedKind { get; }
            /// <summary>Why the oracle used the ratio tolerance it did (a
            /// <c>SeamEndpointOracle.ToleranceSource*</c> constant); null on a skip.</summary>
            internal string ToleranceSource { get; }
            /// <summary>The destination's phase residual at the loop shift (seconds); NaN when not computed.</summary>
            internal double PhaseResidualSeconds { get; }
            /// <summary>The LIVE instant the ghost's loop clock reaches the seam, where the destination
            /// is read (see <see cref="ResolveDestinationSeamUT"/>). Equals <see cref="SeamUT"/> unless
            /// a loop hold lies between the probe frame and the seam.</summary>
            internal double DestinationSeamUT { get; }

            internal SeamEndpointSample(
                bool sampled, string skipReason,
                Parsek.MapRender.SeamEndpointOracle.SeamEndpointResult result,
                string fromBody, string toBody, double recordedSeamUT, double seamUT,
                string clockConvention, string seedKind,
                string toleranceSource = null, double phaseResidualSeconds = double.NaN,
                double destinationSeamUT = double.NaN)
            {
                DestinationSeamUT = double.IsNaN(destinationSeamUT) ? seamUT : destinationSeamUT;
                Sampled = sampled;
                SkipReason = skipReason;
                Result = result;
                FromBody = fromBody;
                ToBody = toBody;
                RecordedSeamUT = recordedSeamUT;
                SeamUT = seamUT;
                ClockConvention = clockConvention;
                SeedKind = seedKind;
                ToleranceSource = toleranceSource;
                PhaseResidualSeconds = phaseResidualSeconds;
            }

            internal static SeamEndpointSample Skip(string reason)
            {
                return new SeamEndpointSample(
                    false, reason,
                    default(Parsek.MapRender.SeamEndpointOracle.SeamEndpointResult),
                    null, null, double.NaN, double.NaN, null, null);
            }
        }

        /// <summary>
        /// The Unity capture behind the encounter-geometry lens: resolve the recorded segment covering
        /// the ghost's RECORDED clock, walk forward to the next segment on a DIFFERENT body (the SOI
        /// handoff), propagate BOTH the rendered conic and that destination body to the seam instant,
        /// and hand the distance + the body's SOI radius to the pure
        /// <see cref="Parsek.MapRender.SeamEndpointOracle"/>.
        ///
        /// <para><b>FRAME CORRECTNESS.</b> Both positions come from <c>getTruePositionAtUT</c>, which
        /// recursively propagates the REFERENCE BODY to the queried UT
        /// (<c>getRelativePositionAtUT(UT).xzy + referenceBody.getTruePositionAtUT(UT)</c>) - the same
        /// contract <see cref="TrajectoryMath.EvaluateOrbitSegmentTruePositionAtUT"/> documents and the
        /// S1.8 seam cells rely on. The stock <c>getPositionAtUT</c> shortcut anchors at each body's
        /// CURRENT position, so mixing it in would disagree by the body's own displacement since the
        /// seam instant - millions of km, drowning the signal entirely. There is exactly ONE frame
        /// convention here; do not hand-roll a second.</para>
        ///
        /// <para><b>CLOCK.</b> The recorded seam UT lives on the recorded timeline; the rendered conic
        /// lives on whichever clock its epoch convention implies. Production is unconditionally on the
        /// director epoch-bake path (epoch = seg.epoch + loopShift, propagated at the LIVE clock), so
        /// the seam instant maps to <c>recordedSeamUT + loopShift</c>. The legacy raw-epoch path reads
        /// the recorded clock directly. The epoch both are told by is the recorded leg's, and for a re-aimed
        /// unit the seed's own, as its arc starts at its own departure. A conic matching NEITHER convention
        /// is one the director still drives at the live clock, so it falls back to the baked mapping rather
        /// than skipping. That fallback is load-bearing: gating
        /// on the epoch convention here (as the faithful parity lens does) would blind this instrument
        /// to precisely the members the defect lives in. The resolved convention is reported on the
        /// line so a reader never has to guess which mapping was used. A re-aimed arc on the raw epoch (the
        /// first frame of a new map orbit) has its end read on the recorded clock and the destination on the
        /// live one, the only clock it was aimed on.</para>
        ///
        /// <para><b>RE-TIMED ARRIVALS ARE NOT MEASURABLE HERE.</b> The clock mapping above moves the
        /// RECORDED seam instant onto the rendered clock; it does not move the seam INSTANT itself. A
        /// re-aimed member whose producer re-timed its arrival (the F2 parking-departure path searches
        /// tofs around the geometric Hohmann time and trims the render span to
        /// <c>[RecordedDepartureUT, RecordedDepartureUT + usedTof]</c>, so the arc reaches the
        /// destination EARLIER than the recorded arrival) is therefore sampled at an instant its arc
        /// never claimed to be at the destination, and the oracle's premise - "a faithful arc sits ON
        /// the sphere at the seam instant" - is simply false for it. That is a guaranteed WRONG
        /// measurement, not an uncalibrated one, so it is refused rather than reported:
        /// <see cref="IsRecordedSeamInstantUsable"/> compares the driven seed's OWN end against the
        /// recorded seam and skips <c>reaimed-seam-instant-unknown</c> when they disagree. The skip is
        /// deliberately NARROW - it needs a re-aimed seed AND a materially different seed end, so a
        /// re-aimed member the producer did NOT re-time (the direct path, where candidate step 0 is the
        /// recorded tof) still measures. "Unknown" rather than "re-timed" because the seed's end is not
        /// itself a usable substitute: the seed is whichever arc the Director drives THIS frame, and on
        /// a two-burn departure that can be the re-phased heliocentric PARK, whose end is the departure
        /// burn rather than the arrival. A window with a path of its own says how much earlier or later it
        /// arrives (<see cref="GhostPlaybackLogic.ArrivesLaterSecondsAt"/>), so it is measured.</para>
        ///
        /// <para>Skips cleanly (no anomaly) on: no rendered orbit / recId, no recording or segments, no
        /// covering segment, a covering segment on a different body than the rendered conic, a
        /// same-body-only remainder (no cross-body successor - the ordinary in-SOI case), a recorded
        /// leg the ship leaves by a burn before the seam (<see cref="OrbitChangesBefore"/>), a non-finite
        /// or backwards seam UT, an unresolvable destination body, a re-timed re-aimed arrival (above),
        /// and any propagation throw. A sample that reaches the oracle with no usable ratio - a
        /// non-finite endpoint DISTANCE (degenerate rendered elements can make
        /// <c>getTruePositionAtUT</c> return NaN without throwing, the same hazard
        /// <see cref="TrajectoryMath.EvaluateOrbitSegmentTruePositionAtUT"/> guards) or a missing /
        /// non-positive / non-finite SOI RADIUS (the Sun as a destination, whose sphere is not a finite
        /// encounter target) - returns <c>HasMeasurement = false</c> there and is bucketed
        /// <c>no-usable-ratio</c> by the caller rather than counted as evaluated.</para>
        ///
        /// <para>internal + no emit / no rate-limit / no per-pid state so the geometry path is directly
        /// drivable by a test. The three list/clock DECISIONS it makes are additionally factored into
        /// pure helpers (<see cref="FindCoveringOrbitSegmentIndex"/>,
        /// <see cref="FindCrossBodySuccessorIndex"/>, <see cref="ResolveSeamUTOnRenderedClock"/>,
        /// <see cref="IsRecordedSeamInstantUsable"/>) so they are covered headlessly by xUnit; what
        /// remains Unity-only here is the pair of <c>getTruePositionAtUT</c> propagations and the body
        /// lookup, which need a live <c>Orbit</c> / <c>CelestialBody</c>.</para>
        /// </summary>
        internal static SeamEndpointSample ComputeSeamEndpointGeometry(
            Orbit renderedOrbit, CelestialBody renderedBody,
            double loopShift, double currentUT, string recId,
            OrbitSegment? intendedSeed = null,
            GhostPlaybackLogic.LoopUnit? loopUnit = null,
            bool seedMayBeReaimed = true, Recording nextRecording = null)
        {
            if (renderedOrbit == null || renderedBody == null)
                return SeamEndpointSample.Skip("no-rendered-orbit");
            if (string.IsNullOrEmpty(recId))
                return SeamEndpointSample.Skip("no-recId");

            if (!Parsek.GhostMapPresence.TryGetCommittedRecordingById(
                    recId, out int _, out Recording rec)
                || rec == null || rec.OrbitSegments == null || rec.OrbitSegments.Count == 0)
                return SeamEndpointSample.Skip("no-recording-or-segments");

            // Recorded-timeline lookup clock, the same one the faithful lens resolves (rec.OrbitSegments
            // live on the recorded clock; a loop ghost's live clock lies loopShift beyond that span).
            double shift = (double.IsNaN(loopShift) || double.IsInfinity(loopShift)) ? 0.0 : loopShift;
            double lookupUT = ResolveSeamLookupUT(loopUnit, currentUT, loopShift);

            List<OrbitSegment> legs = DrawnLegs(rec);
            int coveringIndex = FindCoveringOrbitSegmentIndex(legs, lookupUT);
            if (coveringIndex < 0)
                return SeamEndpointSample.Skip("no-covering-segment");
            OrbitSegment covering = legs[coveringIndex];
            if (string.IsNullOrEmpty(covering.bodyName))
                return SeamEndpointSample.Skip("no-covering-body");
            // Frame guard: the rendered conic must be framed about the same body as the recorded leg,
            // otherwise "the leg leading into the next seam" is not the thing being rendered.
            if (!string.Equals(covering.bodyName, renderedBody.bodyName, System.StringComparison.Ordinal))
                return SeamEndpointSample.Skip("body-mismatch");

            int nextIndex = FindCrossBodySuccessorIndex(legs, coveringIndex, covering.bodyName);
            OrbitSegment next;
            if (nextIndex >= 0)
            {
                next = legs[nextIndex];
            }
            else
            {
                // The vessel may cross in its next recording.
                string noSeam = ResolveNextRecordingSeam(
                    rec, covering.bodyName, nextRecording, out next);
                if (noSeam != null)
                    return SeamEndpointSample.Skip(noSeam);
            }

            double recordedSeamUT = next.startUT;
            if (double.IsNaN(recordedSeamUT) || double.IsInfinity(recordedSeamUT))
                return SeamEndpointSample.Skip("seam-ut-not-finite");
            if (recordedSeamUT < lookupUT)
                return SeamEndpointSample.Skip("seam-behind-clock");

            CelestialBody toBody = ResolveBodyByName(next.bodyName);
            if (toBody == null)
                return SeamEndpointSample.Skip("to-body-unresolved");
            // Leaving for the body this one orbits is not an arrival: the ghost is inside that sphere
            // all along, so the distance says nothing about the change. The crossing census measures
            // it (MapRenderProbe.SeamCrossing.cs). The Sun keeps the oracle's no-usable-ratio.
            if (IsFiniteSphere(toBody) && IsAncestorBody(toBody, renderedBody))
                return SeamEndpointSample.Skip("exit-seam");

            string notRead = ResolveSeamInstants(
                renderedOrbit.epoch, legs, coveringIndex, nextIndex, recordedSeamUT, shift, currentUT,
                intendedSeed, loopUnit, seedMayBeReaimed,
                out double seamUT, out double destinationSeamUT, out string clockConvention, out string seedKind);
            if (notRead != null)
                return SeamEndpointSample.Skip(notRead);

            double endpointDist;
            try
            {
                // The arc's end relative to its frame body, placed where that body is when the ghost
                // gets there (the same getTruePositionAtUT decomposition, split across the two
                // instants). Unchanged call when the two instants agree.
                Vector3d renderedAtSeam = destinationSeamUT == seamUT
                    ? renderedOrbit.getTruePositionAtUT(seamUT)
                    : renderedOrbit.getRelativePositionAtUT(seamUT).xzy
                        + renderedBody.getTruePositionAtUT(destinationSeamUT);
                Vector3d bodyAtSeam = toBody.getTruePositionAtUT(destinationSeamUT);
                endpointDist = (renderedAtSeam - bodyAtSeam).magnitude;
            }
            catch (System.Exception)
            {
                return SeamEndpointSample.Skip("propagation-threw");
            }

            // A loop replay of the recorded leg on the shifted (baked) clock is judged against the
            // destination's bounded PhaseLock residual, not the re-aim-calibrated default; the shift
            // handed over is the one the clock mapping actually applied
            // (SeamEndpointOracle.ResolveRatioTolerance).
            Parsek.MapRender.SeamEndpointOracle.RatioToleranceDecision tolerance =
                ResolveSeamRatioTolerance(
                    seedKind, clockConvention,
                    destinationSeamUT - recordedSeamUT, next.bodyName, Parsek.FlightGlobalsBodyInfo.Instance);

            Parsek.MapRender.SeamEndpointOracle.SeamEndpointResult result =
                Parsek.MapRender.SeamEndpointOracle.Evaluate(
                    endpointDist, toBody.sphereOfInfluence, tolerance.Tolerance);

            return new SeamEndpointSample(
                true, null, result, covering.bodyName, next.bodyName,
                recordedSeamUT, seamUT, clockConvention, seedKind,
                tolerance.Source, tolerance.PhaseResidualSeconds, destinationSeamUT);
        }

        /// <summary>
        /// Pure: when the leg at <paramref name="coveringIndex"/> of <paramref name="legs"/> reaches the seam, on
        /// the drawn conic's own clock (<paramref name="seamUT"/>) and on the live one
        /// (<paramref name="destinationSeamUT"/>). Returns null, or why this frame says nothing about the seam. internal
        /// for xUnit.
        /// </summary>
        internal static string ResolveSeamInstants(
            double renderedEpoch, List<OrbitSegment> legs, int coveringIndex, int nextIndex,
            double recordedSeamUT, double shift, double currentUT, OrbitSegment? intendedSeed,
            GhostPlaybackLogic.LoopUnit? loopUnit, bool seedMayBeReaimed,
            out double seamUT, out double destinationSeamUT, out string clockConvention, out string seedKind)
        {
            // Map the recorded seam instant onto the clock the RENDERED conic is read on. See the
            // CLOCK paragraph above: the neither-convention case deliberately falls through to the live
            // mapping instead of skipping. A re-aimed arc has its own epoch, not the recorded leg's.
            destinationSeamUT = double.NaN;
            OrbitSegment covering = legs[coveringIndex];
            double storedEpoch = seedMayBeReaimed && intendedSeed.HasValue ? intendedSeed.Value.epoch : covering.epoch;
            seamUT = ResolveSeamUTOnRenderedClock(
                renderedEpoch, storedEpoch, shift, recordedSeamUT, out clockConvention);
            // A re-aimed leg that is solved to arrive later is flown on, on the same clock, for that long; one
            // that is there earlier ends that much before the recorded instant.
            double arrivesLater = loopUnit.HasValue
                ? GhostPlaybackLogic.ArrivesLaterSecondsAt(loopUnit.Value, currentUT, recordedSeamUT) : 0.0;
            seamUT += arrivesLater;

            seedKind = ResolveSeamSeedKind(
                intendedSeed, covering, legs, seedMayBeReaimed);
            // The orbit still shows another recorded leg, not the one at the ghost's clock.
            if (seedKind == null)
                return "seed-not-at-clock";
            // The recorded ship burned before the seam, so this leg never led there. A re-aimed arc
            // stands for the whole trip and is measured.
            if ((seedKind == SeamSeedKindFaithful || seedKind == SeamSeedKindAdjusted)
                && OrbitChangesBefore(legs, coveringIndex, nextIndex))
                return SkipOrbitChangesBeforeSeam;

            // RE-TIMED ARRIVAL GUARD (see the doc's RE-TIMED ARRIVALS paragraph). The clock mapping
            // above relocates the recorded seam instant; it cannot discover that the producer moved
            // the arrival. Refuse the sample instead of reporting a measurement taken at an instant
            // the rendered arc never claimed the destination at.
            if (intendedSeed.HasValue
                && !IsRecordedSeamInstantUsable(
                    seedKind, intendedSeed.Value.endUT, recordedSeamUT + System.Math.Min(0.0, arrivesLater)))
                return "reaimed-seam-instant-unknown";

            // WHEN THE GHOST GETS THERE. seamUT is the seam on the rendered conic's OWN clock (its
            // epoch baked with THIS frame's loop shift), so the conic read there is the arc's end. The
            // destination must be read at the live instant the ghost's loop clock actually reaches the
            // seam, which is seamUT only while the clock runs 1:1 from here to the seam. A hold in
            // between (the launch hold's SOI-exit repay) stops the clock while live time runs, so the
            // conic is re-baked later with a larger shift and the ghost arrives later by what is left
            // of the hold; reading the destination at seamUT would place it that much earlier along its
            // orbit, enough to push an arc that ends well inside the SOI over the tolerance. A recorded leg
            // on the raw clock is read where it was recorded, where no hold exists. A re-aimed arc never led
            // to where the destination was then: on the raw clock (a new map orbit, one frame before the
            // icon drive moves it) its end is read there and the destination on the live clock.
            bool onRawClock = string.Equals(clockConvention, SeamClockRaw, System.StringComparison.Ordinal);
            destinationSeamUT = seamUT;
            if (onRawClock && seedKind == SeamSeedKindReaimed)
                destinationSeamUT += shift;
            else if (onRawClock)
                return null;
            if (loopUnit.HasValue)
                destinationSeamUT = ResolveDestinationSeamUT(
                    loopUnit.Value, currentUT, shift, recordedSeamUT, destinationSeamUT);
            return null;
        }

        /// <summary>
        /// Pure: the recorded instant the seam lens looks the ghost's leg up at. The map's shift leaves out the
        /// lead of a ship that flies on to its target while the loop clock stands
        /// (<see cref="GhostPlaybackLogic.TryGetHoldFlownOnTo"/>), so the instant read from the shift runs on past
        /// the end of the leg for that whole stand: there it is the one the clock stands at. Every other ghost, a
        /// stage left behind on the same clock included (its shift has no lead), keeps
        /// <see cref="ResolveFaithfulLookupUT"/>. internal for xUnit.
        /// </summary>
        internal static double ResolveSeamLookupUT(
            in GhostPlaybackLogic.LoopUnit? loopUnit, double currentUT, double loopShift)
        {
            double headUT = ResolveFaithfulLookupUT(currentUT, loopShift);
            if (!loopUnit.HasValue)
                return headUT;
            GhostPlaybackLogic.LoopUnit unit = loopUnit.Value;
            if (!GhostPlaybackLogic.TryGetHoldFlownOnTo(
                    unit, currentUT, unit.AimedArrivalUT, out LoopInsert hold)
                || !GhostPlaybackLogic.TryComputeUnitLoopUT(unit, currentUT, out double loopUT, out _)
                || !(System.Math.Abs(loopUT - hold.AtUT) <= 1e-3))
                return headUT;
            double leadSeconds = GhostPlaybackLogic.ComputeUnitCoastLeadSeconds(unit, currentUT, loopUT);
            return System.Math.Abs(loopUT + leadSeconds - headUT) <= 1.0 ? loopUT : headUT;
        }

        /// <summary>
        /// Pure: the live instant at which the ghost reaches the recorded seam, read from its loop
        /// unit's span clock (<see cref="GhostPlaybackLogic.TryResolveLiveUTAtLoopUT"/>), so a hold
        /// between <paramref name="currentUT"/> and the seam is counted. Falls back to
        /// <paramref name="seamUT"/> (the 1:1 mapping, <c>recordedSeamUT + loopShift</c>) when the
        /// unit's clock does not reproduce the ghost's drawn <paramref name="loopShift"/> at this
        /// frame within 1 s (an overlap instance, a non-member, a transition frame) or cannot reach
        /// the seam this cycle. internal for xUnit.
        /// </summary>
        internal static double ResolveDestinationSeamUT(
            in GhostPlaybackLogic.LoopUnit unit, double currentUT, double loopShift,
            double recordedSeamUT, double seamUT)
        {
            if (!GhostPlaybackLogic.TryComputeUnitLoopUT(unit, currentUT, out double loopNow, out _)
                || System.Math.Abs((currentUT - loopNow) - loopShift) > 1.0)
                return seamUT;
            if (!GhostPlaybackLogic.TryResolveLiveUTAtLoopUT(unit, currentUT, recordedSeamUT, out double live))
                return seamUT;
            return live < seamUT ? seamUT : live;
        }

        /// <summary>
        /// The tolerance of one seam sample by where its arc comes from and the clock it is read on: a
        /// recorded leg cut or turned for display (<see cref="SeamSeedKindAdjusted"/>) flies the
        /// recorded trajectory at the loop's shift as the leg itself does, so both get the PhaseLock
        /// allowance, on the shifted clock only.
        /// </summary>
        internal static Parsek.MapRender.SeamEndpointOracle.RatioToleranceDecision ResolveSeamRatioTolerance(
            string seedKind, string clockConvention, double loopShiftSeconds,
            string destinationBodyName, Parsek.IBodyInfo bodyInfo)
        {
            return ResolveSeamRatioTolerance(
                string.Equals(seedKind, SeamSeedKindFaithful, System.StringComparison.Ordinal)
                    || string.Equals(seedKind, SeamSeedKindAdjusted, System.StringComparison.Ordinal),
                string.Equals(clockConvention, SeamClockBaked, System.StringComparison.Ordinal),
                loopShiftSeconds, destinationBodyName, bodyInfo);
        }

        /// <summary>
        /// The faithful-seed tolerance's body reads: the destination's orbit period, mean orbital speed
        /// and SOI from <paramref name="bodyInfo"/>, and the PhaseLock band from
        /// <see cref="Parsek.MissionPeriodicity.ToleranceSecondsFor"/> (the same band the relaunch
        /// schedule is held inside), handed to the primitive-only
        /// <see cref="Parsek.MapRender.SeamEndpointOracle.ResolveRatioTolerance"/>. Headless when
        /// <paramref name="bodyInfo"/> is a fake; production passes <c>FlightGlobalsBodyInfo</c>.
        /// </summary>
        internal static Parsek.MapRender.SeamEndpointOracle.RatioToleranceDecision ResolveSeamRatioTolerance(
            bool faithfulSeed, bool shiftedClock, double loopShiftSeconds,
            string destinationBodyName, Parsek.IBodyInfo bodyInfo)
        {
            double period = double.NaN, speed = double.NaN, soi = double.NaN, bound = double.NaN;
            if (faithfulSeed && shiftedClock && bodyInfo != null && !string.IsNullOrEmpty(destinationBodyName))
            {
                period = bodyInfo.OrbitPeriod(destinationBodyName);
                speed = bodyInfo.OrbitalVelocity(destinationBodyName);
                soi = bodyInfo.SoiRadius(destinationBodyName);
                if (!double.IsNaN(period) && !double.IsInfinity(period) && period > 0.0)
                    bound = Parsek.MissionPeriodicity.ToleranceSecondsFor(new Parsek.PhaseConstraint
                    {
                        Kind = Parsek.ConstraintKind.Orbital,
                        BodyName = destinationBodyName,
                        PeriodSeconds = period,
                    }, bodyInfo);
            }
            return Parsek.MapRender.SeamEndpointOracle.ResolveRatioTolerance(
                faithfulSeed, shiftedClock, loopShiftSeconds, period, speed, soi, bound);
        }

        /// <summary>The rendered conic's epoch is the recorded one moved by the loop shift (the
        /// production director bake), so the seam instant is <c>recordedSeamUT + loopShift</c>.</summary>
        internal const string SeamClockBaked = "baked";

        /// <summary>The rendered conic is read on the recorded clock (the legacy path), so the seam
        /// instant is <c>recordedSeamUT</c> itself.</summary>
        internal const string SeamClockRaw = "raw";

        /// <summary>No Director seed was fresh at this probe frame, so the arc's provenance is unknown.</summary>
        internal const string SeamSeedKindNone = "no-seed";
        /// <summary>The Director's fresh seed IS the covering recorded segment (fed through verbatim).</summary>
        internal const string SeamSeedKindFaithful = "faithful-seed";
        /// <summary>The Director's fresh seed differs from the covering recorded segment - a re-aimed arc.</summary>
        internal const string SeamSeedKindReaimed = "reaimed-seed";

        /// <summary>The fresh seed is not the covering recorded segment and the ghost's unit is not
        /// re-aimed: the recorded leg turned or cut for display.</summary>
        internal const string SeamSeedKindAdjusted = "adjusted-seed";

        /// <summary>
        /// Pure: where the driven arc comes from. Only a re-aimed unit's seed can be a re-aimed arc
        /// (<paramref name="mayBeReaimed"/>); on any other ghost a seed that differs from the covering
        /// segment is another recorded leg (null: the orbit is a frame or two behind the clock) or the
        /// covering leg adjusted for display.
        /// </summary>
        internal static string ResolveSeamSeedKind(
            OrbitSegment? seed, OrbitSegment covering, IReadOnlyList<OrbitSegment> segments,
            bool mayBeReaimed)
        {
            if (!seed.HasValue)
                return SeamSeedKindNone;
            if (AreSameConicElements(seed.Value, covering))
                return SeamSeedKindFaithful;
            if (mayBeReaimed)
                return SeamSeedKindReaimed;
            for (int i = 0; segments != null && i < segments.Count; i++)
                if (AreSameConicElements(seed.Value, segments[i]))
                    return null;
            return SeamSeedKindAdjusted;
        }

        /// <summary>
        /// Pure: the body change at the start of the vessel's next recording, for a recording that
        /// ends around <paramref name="fromBody"/>. Null and the first orbit of
        /// <paramref name="successor"/> when it is around another body and starts within
        /// <see cref="Parsek.MapRender.SeamCrossingTracker.MaxReadPastLegSeconds"/> of the end of this
        /// recording's last orbit; else the skip reason. A next recording still around the same body
        /// is asked about its own changes when its own ghost replays it; one with no orbit (a docked
        /// stack, a stay on the ground) is around the body of its first point.
        /// </summary>
        internal static string ResolveNextRecordingSeam(
            Recording rec, string fromBody, Recording successor, out OrbitSegment next)
        {
            next = default(OrbitSegment);
            if (successor == null)
                return "no-cross-body-successor";
            if (successor.OrbitSegments == null || successor.OrbitSegments.Count == 0)
                return successor.Points != null && successor.Points.Count > 0 && !string.IsNullOrEmpty(fromBody)
                    && string.Equals(successor.Points[0].bodyName, fromBody, System.StringComparison.Ordinal)
                    ? "next-recording-same-body"
                    : "next-recording-no-orbit";
            next = successor.OrbitSegments[0];
            if (string.IsNullOrEmpty(next.bodyName)
                || string.Equals(next.bodyName, fromBody, System.StringComparison.Ordinal))
                return "next-recording-same-body";
            double gap = next.startUT - rec.OrbitSegments[rec.OrbitSegments.Count - 1].endUT;
            return System.Math.Abs(gap) <= Parsek.MapRender.SeamCrossingTracker.MaxReadPastLegSeconds
                ? null
                : "next-recording-gap";
        }

        private static bool IsFiniteSphere(CelestialBody body) =>
            !double.IsNaN(body.sphereOfInfluence) && !double.IsInfinity(body.sphereOfInfluence)
            && body.sphereOfInfluence > 0.0;

        private static bool IsAncestorBody(CelestialBody candidate, CelestialBody body)
        {
            for (int i = 0; body != null && i < 8; i++)
            {
                CelestialBody parent = body.orbitDriver != null && body.orbit != null
                    ? body.orbit.referenceBody
                    : null;
                if (parent == null || ReferenceEquals(parent, body))
                    return false;
                if (ReferenceEquals(parent, candidate))
                    return true;
                body = parent;
            }
            return false;
        }

        /// <summary>
        /// How far the driven seed's own end may sit from the recorded seam and still be the SAME
        /// handoff. On the DIRECT re-aim path the two are the same double by construction (the render
        /// span falls back to the recorded arrival, which is the arrival segment's own startUT), so
        /// this only has to absorb bookkeeping noise; a real re-timing is the difference between the
        /// recorded tof and a Hohmann-centred one - days, not seconds.
        /// </summary>
        internal const double SeamRetimeToleranceSeconds = 1.0;

        /// <summary>
        /// Pure: index of the recorded segment covering <paramref name="lookupUT"/>, or -1.
        /// Byte-for-byte the predicate <see cref="TrajectoryMath.FindOrbitSegment"/> uses (half-open
        /// <c>[startUT, endUT)</c> except for the last segment, which is closed) - the INDEX is what
        /// differs, not the rule, and the index is what the cross-body successor walk needs. Diverging
        /// here would put two conventions in one file and resolve the SEAM INSTANT ITSELF to the
        /// segment BEFORE the handoff while every other lookup in the codebase resolves it to the one
        /// after. internal + pure for xUnit.
        /// </summary>
        internal static int FindCoveringOrbitSegmentIndex(
            IReadOnlyList<OrbitSegment> segments, double lookupUT)
        {
            if (segments == null || segments.Count == 0)
                return -1;
            for (int i = 0; i < segments.Count; i++)
            {
                OrbitSegment s = segments[i];
                bool inRange = (i == segments.Count - 1)
                    ? (lookupUT >= s.startUT && lookupUT <= s.endUT)
                    : (lookupUT >= s.startUT && lookupUT < s.endUT);
                if (inRange)
                    return i;
            }
            return -1;
        }

        /// <summary>
        /// Pure: index of the first segment after <paramref name="fromIndex"/> framed about a body
        /// OTHER than <paramref name="fromBody"/> - the SOI handoff - or -1 when the remainder is
        /// same-body only (the ordinary in-SOI case). Same-body splits in between (an in-SOI segment
        /// cut) are walked through: the seam is the BODY change, not any segment boundary. Segments
        /// with no body name are skipped rather than treated as a change. internal + pure for xUnit.
        /// </summary>
        internal static int FindCrossBodySuccessorIndex(
            IReadOnlyList<OrbitSegment> segments, int fromIndex, string fromBody)
        {
            if (segments == null || string.IsNullOrEmpty(fromBody))
                return -1;
            for (int i = fromIndex + 1; i < segments.Count; i++)
            {
                string b = segments[i].bodyName;
                if (string.IsNullOrEmpty(b))
                    continue;
                if (!string.Equals(b, fromBody, System.StringComparison.Ordinal))
                    return i;
            }
            return -1;
        }

        /// <summary>Skip reason: the ghost is on an orbit it leaves by a burn before the seam.</summary>
        internal const string SkipOrbitChangesBeforeSeam = "orbit-changes-before-seam";

        /// <summary>
        /// The recorded legs as the map draws them: pieces of one coast joined on the orbit
        /// flown longest (<see cref="TrajectoryMath.CoalesceSameOrbitFragments"/>, what <c>ChainAssembler</c>
        /// feeds the drive). Compared piece by piece, a ghost on a later piece reads as drawn on
        /// another leg. Read-only, like the list it wraps.
        /// </summary>
        internal static List<OrbitSegment> DrawnLegs(Recording rec) =>
            TrajectoryMath.CoalesceSameOrbitFragments(rec.OrbitSegments);

        /// <summary>
        /// Pure: does a leg after <paramref name="fromIndex"/> and before <paramref name="seamIndex"/>
        /// (negative: to the end of the list, the seam being in the next recording) follow another
        /// orbit? Unnamed legs are skipped, as in <see cref="FindCrossBodySuccessorIndex"/>.
        /// </summary>
        internal static bool OrbitChangesBefore(
            IReadOnlyList<OrbitSegment> legs, int fromIndex, int seamIndex)
        {
            int end = seamIndex < 0 ? legs.Count : seamIndex;
            for (int i = fromIndex + 1; i < end; i++)
                if (!string.IsNullOrEmpty(legs[i].bodyName)
                    && !TrajectoryMath.AreOrbitSegmentsEquivalentForMapDisplay(legs[fromIndex], legs[i]))
                    return true;
            return false;
        }

        /// <summary>
        /// Pure: map the RECORDED seam instant onto the clock the rendered conic is read on, and report
        /// WHICH of the three conventions was resolved. Production is unconditionally on the director
        /// epoch-bake path (<c>baked</c>: epoch = seg.epoch + loopShift, propagated at the live clock),
        /// the legacy path reads the recorded clock directly (<c>raw</c>), and a conic matching NEITHER
        /// is the re-aimed case, which the director still drives at the live clock and so takes the
        /// baked mapping under the honest label <c>assumed-live</c> rather than being skipped - gating
        /// on the epoch convention here would blind the instrument to precisely the members the defect
        /// lives in. internal + pure for xUnit.
        /// </summary>
        internal static double ResolveSeamUTOnRenderedClock(
            double renderedEpoch, double coveringEpoch, double shift, double recordedSeamUT,
            out string clockConvention)
        {
            if (IsSynthEpochConventionBaked(
                    renderedEpoch, coveringEpoch, shift, out bool isRawConvention))
            {
                clockConvention = SeamClockBaked;
                return recordedSeamUT + shift;
            }
            if (isRawConvention)
            {
                clockConvention = SeamClockRaw;
                return recordedSeamUT;
            }
            clockConvention = "assumed-live";
            return recordedSeamUT + shift;
        }

        /// <summary>
        /// Pure: may the RECORDED seam instant stand in for the instant the RENDERED arc reaches the
        /// handoff? True for a faithful or unknown-provenance seed (the recorded chain IS what is being
        /// drawn there). False - and the sample must be refused, not reported - when the seed is
        /// RE-AIMED and its own arc ends somewhere other than the recorded seam, which is exactly the
        /// producer's re-timed-arrival signature: the F2 parking-departure path searches tofs around
        /// the geometric Hohmann time and trims the render span to the new, EARLIER arrival, so the
        /// recorded seam instant is days away from anything the drawn arc asserts.
        ///
        /// <para>Non-finite inputs keep the sample (there is nothing to disagree with), so this can
        /// only ever narrow the measured set on a re-aimed member with a finite, materially different
        /// seed end. A re-aimed member the producer did NOT re-time - the direct path, where candidate
        /// step 0 is the recorded tof and the render span falls back to the recorded arrival - compares
        /// equal and still measures.</para>
        ///
        /// <para>The seed's end is NOT used as a substitute instant, deliberately: the seed is whichever
        /// arc the Director drives THIS frame, and on a two-burn departure that can be the re-phased
        /// heliocentric PARK, whose end is the departure burn rather than the arrival. Knowing the
        /// recorded instant is wrong is not the same as knowing the right one. internal + pure for
        /// xUnit.</para>
        /// </summary>
        internal static bool IsRecordedSeamInstantUsable(
            string seedKind, double seedEndUT, double recordedSeamUT)
        {
            if (!string.Equals(seedKind, SeamSeedKindReaimed, System.StringComparison.Ordinal))
                return true;
            if (double.IsNaN(seedEndUT) || double.IsInfinity(seedEndUT)
                || double.IsNaN(recordedSeamUT) || double.IsInfinity(recordedSeamUT))
                return true;
            return System.Math.Abs(seedEndUT - recordedSeamUT) <= SeamRetimeToleranceSeconds;
        }

        /// <summary>
        /// Fold one non-measuring seam-endpoint outcome into this pass's skip tally. A null / empty
        /// reason is bucketed as <c>unknown</c> rather than dropped, so the counts always add up to the
        /// number of ghost-frames the lens was offered.
        /// </summary>
        private void CountSeamEndpointSkip(string reason)
        {
            string key = string.IsNullOrEmpty(reason)
                ? Parsek.MapRender.SeamEndpointOracle.PassSummaryUnknownSkipReason
                : reason;
            seamEndpointSkipCounts.TryGetValue(key, out int c);
            seamEndpointSkipCounts[key] = c + 1;
        }

        /// <summary>
        /// Gather the encounter-geometry inputs and raise the Tier-C <c>seam-endpoint-outside-soi</c>
        /// anomaly ONCE PER ONSET (per pid + seam signature, via
        /// <see cref="MapRenderTrace.ShouldEmitCutoverAnomalyOnChange"/>) when the rendered arc fails to
        /// reach the destination's SOI. A steadily-true condition therefore emits ONE line per member
        /// per seam per launch of its loop, not one per frame. Read-only.
        /// </summary>
        private void TrySampleAndEmitSeamEndpoint(
            Orbit renderedOrbit, CelestialBody renderedBody, double loopShift,
            double currentUT, uint pid, string pidKey, string recId, string lineActive)
        {
            OrbitSegment? intendedSeed = null;
            if (Parsek.MapRender.ShadowRenderDriver.TryGetFreshStockConicSeed(
                    pid, Time.frameCount, out OrbitSegment freshSeed, out string _))
                intendedSeed = freshSeed;

            GhostPlaybackLogic.LoopUnit? seedUnit = null;
            if (Parsek.MapRender.ShadowRenderDriver.TryGetFreshStockConicSeedLoopUnit(
                    pid, Time.frameCount, out GhostPlaybackLogic.LoopUnit freshUnit))
                seedUnit = freshUnit;

            string cycle = ResolveSeamCycle(pid, currentUT, seedUnit);
            bool reaimed = seedUnit.HasValue && DrawsOwnOrbits(seedUnit.Value, recId, currentUT);
            SeamEndpointSample sample = renderedOrbit != null
                && WaitsForSeedOrbit(pid, renderedOrbit.epoch, intendedSeed, loopShift)
                ? SeamEndpointSample.Skip("orbit-behind-seed")
                : ComputeSeamEndpointGeometry(
                    renderedOrbit, renderedBody, loopShift, currentUT, recId, intendedSeed, seedUnit,
                    seedMayBeReaimed: reaimed,
                    nextRecording: NextRecordingOf(recId));

            // M-A7 render-composition SEAM-ENDPOINT capture: recorded BEFORE the skip / no-measurement
            // returns below, so the manifest carries the SKIPS too (a skip is the defined-unevaluable
            // RC-SEAM needs to see; silently dropping it would read as a pass). Instant no-op when the
            // manifest env gate is unarmed.
            Parsek.MapRender.RenderCompositionRecorder.NoteSeamEndpoint(pid, recId, currentUT, in sample);

            // Pass accounting (house batch-counting convention: count in the loop, one summary after
            // it - see the LateUpdate emit). EXACTLY ONE bucket is incremented per ghost-frame offered
            // to the lens: either a skip reason or `evaluated`, never both and never neither, so
            // evaluated + sum(skips) is the number of ghost-frames the lens was handed this pass.
            if (!sample.Sampled)
            {
                CountSeamEndpointSkip(sample.SkipReason);
                return;
            }

            Parsek.MapRender.SeamEndpointOracle.SeamEndpointResult result = sample.Result;
            // A sample that reached the oracle but got NO usable ratio back did not perform a
            // destination-approach check, so it is a SKIP, not an `evaluated`. Counting it as evaluated
            // would re-open a smaller copy of the exact hole this accounting closes: `evaluated=3` while
            // nothing was actually measured. The one bucket the CAPTURE cannot name (the oracle owns the
            // decision), hence its own reason rather than one of ComputeSeamEndpointGeometry's.
            //
            // THE BUCKET COVERS BOTH REACHABLE CAUSES, and the name says ratio rather than SOI for that
            // reason. (1) A non-finite / non-positive SOI RADIUS - the Sun as a destination, the case
            // this instrument meets in the field. (2) A non-finite endpoint DISTANCE: the capture
            // catches a THROW from getTruePositionAtUT but the call can also return NaN components on
            // degenerate elements without throwing (the hazard TrajectoryMath's own post-catch NaN check
            // documents), and Vector3d.magnitude of those is NaN. An earlier name and comment here said
            // SOI only, which would have read a broken rendered conic as "the destination had no finite
            // sphere" in a census whose whole job is attributing WHY the lens did not measure. (A third,
            // defensive arm - a non-finite ratio from a finite distance over a finite-positive radius -
            // needs overflow and is not reachable in practice.)
            if (!result.HasMeasurement)
            {
                CountSeamEndpointSkip("no-usable-ratio");
                return;
            }
            seamEndpointEvaluatedCount++;
            if (!result.OutsideSoi)
            {
                // A reading the default tolerance would have raised, absorbed by the faithful seed's
                // PhaseLock allowance: logged so a lane can see the allowance at work.
                if (result.Ratio > Parsek.MapRender.SeamEndpointOracle.DefaultRatioTolerance)
                    ParsekLog.VerboseRateLimited(MapRenderTrace.Tag,
                        "seam-endpoint-phase-lock-allowance:" + pidKey,
                        string.Format(ic,
                            "seam-endpoint phase-lock allowance: pid={0} fromBody={1} toBody={2} ratio={3} "
                            + "tol={4} tolSource={5} phaseResidual={6}s loopShift={7}",
                            pidKey, sample.FromBody ?? "(null)", sample.ToBody ?? "(null)",
                            MapRenderTrace.FormatDouble(result.Ratio, "F4"),
                            MapRenderTrace.FormatDouble(result.RatioTolerance, "F4"),
                            sample.ToleranceSource ?? "(null)",
                            MapRenderTrace.FormatDouble(sample.PhaseResidualSeconds, "F1"),
                            MapRenderTrace.FormatDouble(loopShift, "F1")),
                        5.0);
                return;
            }
            // Counted BEFORE the once-per-onset emit filter (mirrors the parity lens counting
            // overTolerance before its rate limit), so the summary reports what was MEASURED this pass
            // rather than what happened to be logged.
            seamEndpointOutsideSoiCount++;

            // Once per onset and per launch: key on the member, signature on the seam being measured
            // (bodies + the recorded seam instant) and the ghost's launch, so re-measuring one seam
            // every frame, or through a hold, emits one line while the next loop emits its own.
            string eventKey = pidKey + ":" + MapRenderTrace.AnomalySeamEndpointOutsideSoi;
            string signature = FormatSeamSignature(
                sample.FromBody, sample.ToBody, sample.RecordedSeamUT, cycle);
            if (!MapRenderTrace.ShouldEmitCutoverAnomalyOnChange(eventKey, signature))
                return;

            MapRenderTrace.EmitAnomaly(
                MapRenderTrace.RenderSurface.ProtoOrbitLine, pidKey, currentUT, sample.SeamUT,
                MapRenderTrace.AnomalySeamEndpointOutsideSoi,
                string.Format(ic,
                    "fromBody={0} toBody={1} seamUT={2} endpointDist={3}m soi={4}m ratio={5} "
                    + "tol={6} recordedSeamUT={7} clock={8} seed={9} loopShift={10} "
                    + "rendOrbit=[sma={11} ecc={12} body={13}] lineActive={14} "
                    + "tolSource={15} phaseResidual={16}s destSeamUT={17} cycle={18}",
                    sample.FromBody ?? "(null)", sample.ToBody ?? "(null)",
                    MapRenderTrace.FormatDouble(sample.SeamUT, "F1"),
                    MapRenderTrace.FormatDouble(result.EndpointDistanceMeters, "F0"),
                    MapRenderTrace.FormatDouble(result.SoiRadiusMeters, "F0"),
                    MapRenderTrace.FormatDouble(result.Ratio, "F4"),
                    MapRenderTrace.FormatDouble(result.RatioTolerance, "F4"),
                    MapRenderTrace.FormatDouble(sample.RecordedSeamUT, "F1"),
                    sample.ClockConvention ?? "(null)", sample.SeedKind ?? "(null)",
                    MapRenderTrace.FormatDouble(loopShift, "F1"),
                    MapRenderTrace.FormatDouble(renderedOrbit.semiMajorAxis, "F0"),
                    MapRenderTrace.FormatDouble(renderedOrbit.eccentricity, "F4"),
                    renderedBody != null ? renderedBody.bodyName : "(null)",
                    lineActive,
                    sample.ToleranceSource ?? "(null)",
                    MapRenderTrace.FormatDouble(sample.PhaseResidualSeconds, "F1"),
                    MapRenderTrace.FormatDouble(sample.DestinationSeamUT, "F1"),
                    cycle),
                recId);
        }

        // --- A1 cutover-instrument / design §14: SYNTHESIZED-mode POLYLINE leg parity (Unity capture) ---
        //
        // Once per frame: for every NON-ANCHORED body-fixed TracedPath polyline leg the renderer drew this
        // frame, the renderer hands back the rendered VectorLine geometry and the recorded leg surface track
        // BOTH in body-relative world metres (CaptureRenderedVsRecordedLegGeometry isolates all the Unity
        // reads AND skips conic-anchored legs), and this method runs the pure RenderParityOracle diff + emits
        // a parity-drift anomaly on OverTolerance. CONIC-ANCHORED vacuum-maneuver legs are NOT covered (the
        // draw intentionally rotates them ~96 deg off the raw recorded surface track, so a rendered-vs-raw-
        // recorded diff would false-fire on a CORRECT anchor; the anchor's per-point Slerp is not cheaply
        // recoverable to build the reference in - a stated limitation). The lens therefore validates the
        // descent / atmospheric / surface re-stitch the audit cares about, where rendered == recorded. Per-
        // RECORDING rate-limited (legs are per-recording, not per-pid). The geometry math (the oracle) is pure
        // / unit-tested; only the Unity sampling (points3 / ScaledSpace / GetWorldSurfacePosition) lives in
        // the renderer accessor, in-game-only.
        private void CapturePolylineLegParity(int frame, double currentUT, double realtime)
        {
            Parsek.Display.GhostTrajectoryPolylineRenderer.CaptureRenderedVsRecordedLegGeometry(
                frame,
                (recId, legIndex, legCount, legBody, renderedFlat, recordedFlat, noiseFloorMeters) =>
                {
                    // Reference = the DRAW-FRAME snapshot of the recorded leg track; rendered = what the
                    // VectorLine actually drew (both from the same draw - see the capture's frame-coherence
                    // contract). noiseFloorMeters is the drawn vertices' float-quantization metrology floor:
                    // the tolerance is clamped up to it so sub-float-noise deviations never fire while a
                    // real mis-draw above the floor still does.
                    Parsek.MapRender.RenderParityOracle.ParityResult result =
                        Parsek.MapRender.RenderParityOracle.ComputeDriftScaleDerived(
                            Parsek.MapRender.RenderParityOracle.ParityMode.Synthesized,
                            recordedFlat, renderedFlat,
                            minToleranceMeters: noiseFloorMeters);
                    if (!result.HasMeasurement || !result.OverTolerance)
                        return;
                    if (!PassesPolylineParityDriftRateLimit(recId, realtime))
                        return;

                    double scale = Parsek.MapRender.RenderParityOracle.EstimateScaleFromPoints(recordedFlat);
                    // recId carried in the marker-surface pid= slot (the same convention the unaccounted-
                    // drawn-recording anomaly uses for proto-less, recording-keyed events).
                    MapRenderTrace.EmitAnomaly(
                        MapRenderTrace.RenderSurface.Polyline, recId, currentUT, currentUT,
                        MapRenderTrace.AnomalyParityDrift,
                        string.Format(ic,
                            "mode=polyline maxDev={0}m tol={1}m scale={2}m noiseFloor={3}m refCount={4} "
                            + "rendCount={5} countMismatch={6} leg={7}/{8} body={9} recId={10}",
                            MapRenderTrace.FormatDouble(result.MaxDeviationMeters, "F0"),
                            MapRenderTrace.FormatDouble(result.ToleranceMeters, "F0"),
                            MapRenderTrace.FormatDouble(scale, "F0"),
                            MapRenderTrace.FormatDouble(noiseFloorMeters, "F0"),
                            result.ReferenceCount, result.RenderedCount, result.CountMismatch,
                            legIndex, legCount, legBody, recId),
                        recId);
                });
        }

        // Half-window (seconds) the parity samples span on either side of the drive clock. A full closed
        // conic samples a quarter-period each side (half the orbit total - enough of the arc to distinguish
        // two same-shaped orbits at different elements / phase while keeping the few getPositionAtUT calls
        // cheap); a degenerate / non-finite period (hyperbolic / open) falls back to a fixed 1-hour window.
        private static double ResolveOrbitSampleHalfSpanSeconds(Orbit orbit)
        {
            const double FallbackHalfSpanSeconds = 3600.0;
            if (orbit == null)
                return FallbackHalfSpanSeconds;
            double period = orbit.period;
            if (double.IsNaN(period) || double.IsInfinity(period) || period <= 0.0)
                return FallbackHalfSpanSeconds;
            return period * 0.25;
        }

        // Build a KSP Orbit from a recorded OrbitSegment's Kepler elements (the SAME construction
        // TrajectoryMath.EvaluateOrbitSegmentTruePositionAtUT / GhostMapPresence.TryResolveOrbitWorldPosition use). Unity
        // construction isolated here so the pure RenderGeometrySampler stays Unity-ECall-free. Returns null
        // on any throw (degenerate elements). internal so the in-game capture-harness fixture builds the
        // reference orbit through the EXACT production construction.
        internal static Orbit BuildOrbitFromSegment(OrbitSegment seg, CelestialBody body)
        {
            try
            {
                return new Orbit(
                    seg.inclination, seg.eccentricity, seg.semiMajorAxis,
                    seg.longitudeOfAscendingNode, seg.argumentOfPeriapsis,
                    seg.meanAnomalyAtEpoch, seg.epoch, body);
            }
            catch (System.Exception)
            {
                return null;
            }
        }

        // Build the FAITHFUL reference orbit with its epoch baked + loopShift: identical Kepler elements to
        // BuildOrbitFromSegment but epoch = seg.epoch + loopShift, so evaluating it at the LIVE clock
        // (currentUT) yields the recorded mean anomaly M = MAE + n*(currentUT - seg.epoch - loopShift) - the
        // recorded phase a loop-shifted ghost SHOULD be drawing. The shift moves PHASE only
        // (LAN/inc/argPe/sma/ecc untouched), so the orbit SHAPE is unchanged. The CALLER cancels the loop phase
        // by sampling this reference at currentUT and the live RENDERED orbit at its own drive clock offEffUT
        // (== currentUT - loopShift on the dominant legacy raw-epoch path), so both land on the same recorded
        // phase for a faithful draw. When loopShift == 0 (a non-loop faithful ghost) this is BuildOrbitFromSegment
        // verbatim. A non-finite loopShift falls back to 0 (raw epoch) rather than poisoning the epoch with NaN.
        // internal so the in-game baseline test builds the reference through the EXACT production path.
        /// <summary>
        /// Pure: do two OrbitSegments carry the SAME conic (shape + orientation + phase basis)? The
        /// faithful lens's RE-AIM gate: when the Director's fresh seed for a pid does NOT match the
        /// covering RECORDED segment, the producer re-aimed this window (the seed is aimed at the
        /// target's CURRENT position), so the rendered conic differs from the recorded segment BY DESIGN
        /// and the faithful lens must stand down - rendered-vs-INTENDED is the synthesized lens's job.
        /// A faithful member's seed IS the recorded segment (the chain feeds it verbatim), so it compares
        /// equal and the lens still measures - a wrong DRAW on a faithful member still fires. Tolerances
        /// are tight (the faithful seed is a verbatim copy, not a recompute): sma relative 1e-6, ecc 1e-6,
        /// angles 1e-4 deg, epoch/MAE 1e-3. internal + pure for xUnit.
        /// </summary>
        internal static bool AreSameConicElements(OrbitSegment a, OrbitSegment b)
        {
            double smaScale = System.Math.Max(1.0, System.Math.Abs(a.semiMajorAxis));
            return System.Math.Abs(a.semiMajorAxis - b.semiMajorAxis) <= smaScale * 1e-6
                && System.Math.Abs(a.eccentricity - b.eccentricity) <= 1e-6
                && System.Math.Abs(a.inclination - b.inclination) <= 1e-4
                && System.Math.Abs(a.longitudeOfAscendingNode - b.longitudeOfAscendingNode) <= 1e-4
                && System.Math.Abs(a.argumentOfPeriapsis - b.argumentOfPeriapsis) <= 1e-4
                && System.Math.Abs(a.meanAnomalyAtEpoch - b.meanAnomalyAtEpoch) <= 1e-3
                && System.Math.Abs(a.epoch - b.epoch) <= 1e-3
                && string.Equals(a.bodyName, b.bodyName, System.StringComparison.Ordinal);
        }

        /// <summary>
        /// Pure: the FAITHFUL lens's covering-segment lookup clock - the RECORDED timeline UT
        /// (<c>currentUT - loopShift</c>, NaN/Inf shift treated as 0). rec.OrbitSegments live on the
        /// recorded clock, so the lookup must too: under the unconditional director epoch-bake drive the
        /// icon-drive clock equals currentUT, which for any loop ghost past its first iteration lies
        /// loopShift beyond the recorded span - looking up there silently skipped every loop ghost (the
        /// stack-review BLOCKER). Path-independent: equals the legacy icon-drive effUT on the raw-epoch
        /// path and lands inside the recorded span on the director path. internal + pure for xUnit.
        /// </summary>
        internal static double ResolveFaithfulLookupUT(double currentUT, double loopShift)
        {
            double shift = (double.IsNaN(loopShift) || double.IsInfinity(loopShift)) ? 0.0 : loopShift;
            return currentUT - shift;
        }

        /// <summary>
        /// Pure: does <paramref name="renderedEpoch"/> (the live OrbitDriver.orbit's epoch) carry the
        /// director EPOCH-BAKE convention (<c>seg.epoch + loopShift</c>) that the production synthesized
        /// parity sampling assumes? StockConicTreatment.SeedAndDriveLive copies the seed's epoch + shift
        /// verbatim, so a driven orbit matches EXACTLY; a generous 0.5s slack absorbs double round-trips.
        /// When false, <paramref name="isRawConvention"/> distinguishes the KNOWN transient (the orbit
        /// still carries the RAW <c>seg.epoch</c> from ApplyOrbitToVessel - a creation / rebind frame the
        /// icon-drive has not baked yet) from an UNEXPLAINED epoch state. A non-finite
        /// <paramref name="loopShift"/> is treated as 0 (mirrors BuildPhaseMatchedReferenceOrbit's NaN
        /// fallback, so gate and reference always agree on the baked epoch). Note when loopShift == 0 the
        /// raw and baked conventions coincide: the gate passes and reports non-raw (measurable either way).
        /// internal + pure for direct xUnit coverage.
        /// </summary>
        /// <summary>
        /// Review N18: the three classes of a synth-parity epoch-gate SKIP. The two transients are
        /// expected one-frame states (measured again once the icon-drive bakes); only Unexplained is
        /// worth eyes in a sign-off log.
        /// </summary>
        internal enum SynthEpochSkipClass : byte
        {
            /// <summary>Orbit still carries the RAW seg.epoch (creation / rebind frame, not yet baked).</summary>
            RawTransient = 0,
            /// <summary>Orbit still baked to the PREVIOUS seed's epoch (a reseed frame).</summary>
            PriorSeedTransient = 1,
            /// <summary>Matches neither convention nor the prior baked epoch.</summary>
            Unexplained = 2,
        }

        /// <summary>
        /// Pure (review N18): classify an epoch-gate skip. <paramref name="isRawConvention"/> comes from
        /// <see cref="IsSynthEpochConventionBaked"/>; <paramref name="lastBakedEpoch"/> is the last epoch
        /// that PASSED the gate for this pid (NaN when none seen yet). Same 0.5s slack as the gate.
        /// </summary>
        internal static SynthEpochSkipClass ClassifySynthEpochSkip(
            bool isRawConvention, double renderedEpoch, double lastBakedEpoch)
        {
            const double EpochSlackSeconds = 0.5;
            if (isRawConvention)
                return SynthEpochSkipClass.RawTransient;
            if (!double.IsNaN(lastBakedEpoch) && !double.IsInfinity(lastBakedEpoch)
                && !double.IsNaN(renderedEpoch)
                && System.Math.Abs(renderedEpoch - lastBakedEpoch) <= EpochSlackSeconds)
                return SynthEpochSkipClass.PriorSeedTransient;
            return SynthEpochSkipClass.Unexplained;
        }

        /// <summary>Grep-stable log label for an epoch-gate skip class. Pure.</summary>
        internal static string DescribeSynthEpochSkip(SynthEpochSkipClass skipClass)
        {
            switch (skipClass)
            {
                case SynthEpochSkipClass.RawTransient:
                    return "RAW epoch (creation/rebind transient, measured next baked frame)";
                case SynthEpochSkipClass.PriorSeedTransient:
                    return "PRIOR-SEED baked epoch (reseed transient, re-measured once the new seed bakes)";
                default:
                    return "UNEXPLAINED epoch convention";
            }
        }

        internal static bool IsSynthEpochConventionBaked(
            double renderedEpoch, double segEpoch, double loopShift, out bool isRawConvention)
        {
            return Parsek.MapRender.SeamEndpointOracle.IsEpochOnLiveClock(
                renderedEpoch, segEpoch, loopShift, out isRawConvention);
        }

        internal static Orbit BuildPhaseMatchedReferenceOrbit(
            OrbitSegment seg, CelestialBody body, double loopShift)
        {
            double shift = (double.IsNaN(loopShift) || double.IsInfinity(loopShift)) ? 0.0 : loopShift;
            try
            {
                return new Orbit(
                    seg.inclination, seg.eccentricity, seg.semiMajorAxis,
                    seg.longitudeOfAscendingNode, seg.argumentOfPeriapsis,
                    seg.meanAnomalyAtEpoch, seg.epoch + shift, body);
            }
            catch (System.Exception)
            {
                return null;
            }
        }

        internal static CelestialBody ResolveBodyByName(string bodyName)
        {
            if (string.IsNullOrEmpty(bodyName))
                return null;
            var bodies = FlightGlobals.Bodies;
            if (bodies == null)
                return null;
            for (int i = 0; i < bodies.Count; i++)
            {
                CelestialBody b = bodies[i];
                if (b != null && string.Equals(b.bodyName, bodyName, System.StringComparison.Ordinal))
                    return b;
            }
            return null;
        }

        // Body-relative orbit position in Y-up WORLD axes (the same frame the icon's
        // bodyRelPos = GetWorldPos3D - body.position lives in). orbit.getRelativePositionAtUT
        // returns Z-up KSP-internal axes; Swizzle() converts to Y-up world. Isolated here so
        // the pure MapRenderTrace.IsIconOffOrbit predicate stays Unity-ECall-free. internal so
        // the in-game parity capture-harness fixture exercises the REAL capture function (the
        // "green but blind" guard: it proves the Unity sampler itself is correct, separate from
        // the oracle's pure diff-math unit tests).
        internal static Vector3d OrbitRelativePositionYup(Orbit orbit, double ut)
        {
            Vector3d p = orbit.getRelativePositionAtUT(ut);
            p.Swizzle();
            return p;
        }

        private static double UnityAngleDeg(Vector3d a, Vector3d b)
        {
            return Vector3d.Angle(a, b);
        }

        // Inertial longitude proxy (degrees) of a Y-up world body-relative vector:
        // atan2(z, x). Logged so the icon-vs-orbit gap reads as a longitude delta
        // (directly comparable to the documented 96.8 deg measurement), not only a 3D angle.
        private static double LongitudeDeg(Vector3d bodyRelYup)
        {
            return System.Math.Atan2(bodyRelYup.z, bodyRelYup.x) * (180.0 / System.Math.PI);
        }

        // Read the orbit line's visibility truth through the PUBLIC
        // OrbitRendererBase.OrbitLine property (the Vectrosity VectorLine the
        // renderer actually draws) and read VectorLine.active directly - the same
        // access GhostOrbitLinePatch uses to toggle the ghost orbit line. The
        // retired GhostRenderStateProbe prototype reflected a NonPublic instance
        // field named "line", but the field is named "orbitLine" and is exposed
        // via the OrbitLine property, so the GetField("line", ...) reflection
        // always returned null ("(field-missing)") and the line.active truth
        // never had real data. No reflection here: VectorLine.active is a
        // compile-time member. internal static so the in-game test can drive it
        // against a live ghost's renderer. The null / error fallbacks are kept.
        internal static string ReadLineActive(OrbitRendererBase rendererBase)
        {
            if (rendererBase == null) return "(no-renderer)";
            try
            {
                var line = rendererBase.OrbitLine;
                if (line == null) return "(line-null)";
                return line.active.ToString();
            }
            catch (System.Exception ex)
            {
                return "(read-err:" + ex.GetType().Name + ")";
            }
        }

        // --- Unity-ECall isolation: every Unity-native read lives in its own
        // tiny method so the JIT verifier never walks an ECall on an
        // unreachable branch when the pure predicates are unit-tested. ---

        private static double CurrentUT()
        {
            return Planetarium.GetUniversalTime();
        }

        private static double UnityUnscaledDeltaTime()
        {
            return Time.unscaledDeltaTime;
        }

        private static double UnityWarpRate()
        {
            return TimeWarp.CurrentRate;
        }

        private static double UnityRealtimeSinceStartup()
        {
            return Time.realtimeSinceStartup;
        }
    }
}
