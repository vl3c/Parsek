using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

namespace Parsek
{
    /// <summary>
    /// Gated render-path observability for ghost rendering in MAP VIEW and the
    /// TRACKING STATION, structurally a sibling of <see cref="GhostRenderTrace"/>
    /// (which instruments the flight-scene mesh placement). Off by default
    /// behind the <c>mapRenderTracing</c> setting; read-only instrumentation
    /// that never mutates renderer, orbit, line, icon, or marker state.
    ///
    /// <para>This Phase-1 skeleton carries the gate, the <see cref="RenderSurface"/>
    /// enum, the detailed-window registry, the line formatters (reproduced from
    /// <see cref="GhostRenderTrace"/> so the two tracers share one
    /// <c>key=value</c> schema), and the <see cref="EmitRaw"/> sink. The
    /// end-of-frame truth probe and the structural / decision hooks land in later
    /// phases. The MVP keys per-ghost state and detailed windows by
    /// <c>Vessel.persistentId</c> (passed as <c>pid.ToString()</c>); the coarser
    /// <c>recordingId</c> key is a later cut.</para>
    /// </summary>
    internal static class MapRenderTrace
    {
        // Single subsystem tag for the whole map / TS render surface, mirroring
        // the GhostRenderTrace tag model so one grep filter lights up every
        // surface around an event.
        internal const string Tag = "MapRenderTrace";

        // Window-length constants mirror GhostRenderTrace's window model.
        internal const double InitialWindowSeconds = 4.0;
        internal const double SegmentChangeWindowSeconds = 2.0;
        internal const double SectionChangeWindowSeconds = 2.0;
        internal const double AnomalyWindowSeconds = 5.0;
        internal const double DestroyWindowSeconds = 1.0;

        // ---- New Tier-C anomaly reason tokens (design §14) ----
        //
        // Canonical reason strings for the new render-overhaul anomaly classes, passed as the
        // `reason` argument to EmitAnomaly so a grep finds them by a single stable token. `parity-drift`
        // is now WIRED + LIVE: it is fired by the gated probe sampler
        // MapRenderProbe.TrySampleAndEmitFaithfulOrbitParity (the Unity geometry sampler driving
        // RenderParityOracle in Faithful mode) whenever a faithful ghost's rendered orbit diverges from
        // its recorded reference beyond tolerance. rigid-seam-tangent-discontinuity is WIRED + LIVE since
        // Phase 5b: the descent DRAW site (the polyline Driver's post-draw seam evaluation - the only
        // place the live world tangents exist, a RenderSegment carries no points) raises it via
        // CrossMemberSeamStitcher.EmitTangentDiscontinuity, once-per-onset via
        // ShouldEmitTangentSeamOnChange. The remaining THREE reserved tokens
        // (retire-not-held / anchor-resolve-fail / clock-not-ready) are raised from their guard sites in
        // ShadowRenderDriver / AnchorFrameResolver. NOTE the Phase-6 status: the descent re-stitch wires
        // the Tier-A DescentStitched STRUCTURAL event (CrossMemberSeamStitcher.TryStitchDescentSeam,
        // once-per-stitch-onset via ShouldEmitDescentStitchOnChange).
        //
        //  - parity-drift: the geometry the pipeline actually RENDERED diverged from the reference it
        //    was supposed to draw (recorded in Faithful mode / the producer's intended arc in
        //    Synthesized mode) beyond tolerance - the recorded-vs-rendered oracle's anomaly. This is a
        //    DISTINCT axis from GhostRenderReconciler's intent-vs-old-truth `decision-vs-old-truth` /
        //    `gap-vs-retire`; the two coexist through Phases 0-8.
        //  - rigid-seam-tangent-discontinuity: a Rigid seam's two sides (e.g. capture-orbit velocity
        //    direction at SOI/atmosphere entry vs the recorded descent's first-sample tangent) diverged
        //    beyond tolerance at the G1 descent re-stitch (Phase 6). WIRED + LIVE (Phase 5b): raised from
        //    the descent draw site, once-per-onset (see above).
        //  - retire-not-held: a terminal / out-of-range member HELD its last visible intent across an
        //    interior gap where it should have RETIRED (rendered nothing) - the inverse of the
        //    held-across-gap contract (design §6.4 / §10.7).
        //  - anchor-resolve-fail: a BodyAnchor or parent-anchor resolution failed (missing body /
        //    unresolvable parent trajectory) -> the phase fails closed to faithful rather than NRE.
        //  - clock-not-ready: the render path was sampled at UT<=0 (cold-load Planetarium UT=0); the
        //    sampler must defer rather than produce a degenerate ghost.
        //  - factory-parity (Phase 2): the SHADOW PhaseFactory's emitted GEOMETRY (Treatment / StartUt /
        //    EndUt / FrameBodyName / conic payload + chain-level WindowStartUt / WindowEndUt /
        //    IsFaithfulFallback) diverged from the live ChainAssembler's GhostRenderChain. PhaseKind /
        //    Provenance are NOT in this parity set (they are unit-tested). WIRED + LIVE: emitted by the
        //    gated shadow hook in ShadowRenderDriver via EmitFactoryParity (rate-limited per recording)
        //    whenever GeometryParityComparator.Compare reports a non-match. Shadow-only: it asserts, never
        //    drives a draw, so a fire is a build-bug signal, not a rendered regression.
        internal const string AnomalyParityDrift = "parity-drift";
        internal const string AnomalyRigidSeamTangentDiscontinuity = "rigid-seam-tangent-discontinuity";
        internal const string AnomalyRetireNotHeld = "retire-not-held";
        internal const string AnomalyAnchorResolveFail = "anchor-resolve-fail";
        internal const string AnomalyClockNotReady = "clock-not-ready";
        internal const string AnomalyFactoryParity = "factory-parity";
        //  - seam-endpoint-outside-soi: the ENCOUNTER-GEOMETRY instrument. At a recorded cross-body SOI
        //    handoff, the arc the pipeline is ACTUALLY rendering sits OUTSIDE the destination body's
        //    sphere of influence at the handoff instant - i.e. the drawn transfer dead-ends in open
        //    space instead of arriving. Every other lens is blind to it: RenderParityOracle measures
        //    each segment against its OWN reference (blind to the gap BETWEEN segments) and explicitly
        //    skips re-aimed members, loop-seam-teleport measures the ghost TRANSFORM rather than the
        //    line, and the re-aim solver's own probes measure the SOLVE. Decision core is the pure
        //    Parsek.MapRender.SeamEndpointOracle; raised once-per-onset from MapRenderProbe. REPORT-ONLY
        //    (hlib.ANOMALY_REASONS_RAISED_UNGATED). This line used to end "until it has flown"; the
        //    2026-08-09 seam-endpoint census retired that criterion - it HAS flown, healthy, on two
        //    lanes. Flight is no longer the blocker; hlib's entry names the two that are (the raise
        //    itself has never fired, and the benign faithful-interplanetary population is unmeasured).
        //    Read that entry, not this line, before any promotion decision.
        internal const string AnomalySeamEndpointOutsideSoi = "seam-endpoint-outside-soi";

        // ---- Phase 7 Tier-A structural EVENT: fail-closed-to-faithful (design §14 / migration plan §9) ----
        //
        // The phase name passed to EmitStructural when a producer is UNSUPPORTED and the classifier chose
        // exact recorded replay (FaithfulFallback) instead of a broken synthetic guess. WIRED + LIVE: the
        // Phase-7 FailClosedClassifier emits it once-per-event (not per frame) from its decision site
        // (FailClosedClassifier.EmitFailClosedToFaithful, gated through ShouldEmitFailClosedOnChange) when
        // it classifies a cross-SOI / nested-SOI (Jool) / moving-target-station member as fail-closed. The
        // detail line names the unsupported PRODUCER token (FailClosedReason) so a grep finds WHY a member
        // rendered recorded-verbatim. This is define-only/inert behavior in v1 (fail-closed is what the
        // classifiers already do — no synthetic producer exists for these three), so the event records the
        // decision; it never changes geometry. The cross-SOI kink renders the current FlexibleSoi G0 seam
        // unchanged.
        internal const string EventFailClosedToFaithful = "fail-closed-to-faithful";

        // ---- Tier-C anomaly tuning ----

        /// <summary>
        /// Fixed single-frame icon-position jump floor (metres). Carried over
        /// from the <c>GhostRenderStateProbe</c> prototype: a real on-orbit
        /// SOI-exit teleport was tens of millions of metres, so 1000 km/frame
        /// cleanly separates "real teleport" from normal motion. This is a FLOOR
        /// under the orbit-derived expected-motion model (expected =
        /// orbital speed * dt * warpRate) so degenerate / near-zero-velocity
        /// orbits never report a spurious jump while a slow real teleport on a
        /// fast orbit can still exceed the orbit-derived threshold. NOTE: the
        /// caller now measures the delta in the orbit's BODY-RELATIVE frame
        /// (see <see cref="IsIconJump"/>), so this floor compares against the
        /// orbit-relative displacement, not the raw world-frame delta.
        /// </summary>
        internal const double IconJumpFloorMeters = 1_000_000.0;

        /// <summary>
        /// Multiplier applied to the orbit-derived expected per-frame motion
        /// before it becomes a jump threshold (slack for interpolation /
        /// sampling jitter). Mirrors <see cref="GhostRenderTrace"/>'s
        /// <c>VelocityDeltaMultiplier</c>.
        /// </summary>
        internal const double ExpectedMotionMultiplier = 4.0;

        /// <summary>
        /// Minimum angle (degrees) between the proto icon's body-relative position
        /// and the orbit's OWN predicted body-relative position (at the icon's
        /// drive clock) before the <c>icon-off-orbit</c> anomaly fires. The orbit
        /// LINE and the vessel ICON both derive from <c>OrbitDriver.orbit</c>, so a
        /// correctly placed icon sits ON its line (angle ~0); a large angle means
        /// the icon is off its own orbit - the looped / re-aimed rotation bug that
        /// <see cref="IsIconJump"/> (no per-frame delta) and <see cref="IsLineBlink"/>
        /// (line stays active) are both blind to. 1 deg cleanly separates float /
        /// interpolation noise from the real defect (a body-rotation-over-loop-shift
        /// residual is tens of degrees).
        /// </summary>
        internal const double IconOffOrbitMinAngleDeg = 1.0;

        /// <summary>
        /// Floating-origin shift-frame suppression window (frames). On a
        /// stock <c>FloatingOrigin.setOffset</c> rebase every ghost shifts by
        /// the same magnitude on the same frame; the jump detector would read
        /// that as a teleport. Suppress for the shift frame itself plus this
        /// many frames of slack, matching
        /// <see cref="GhostRenderTrace.FloatingOriginSuppressionFrameWindow"/>.
        /// </summary>
        internal const int FloatingOriginSuppressionFrameWindow = 1;

        /// <summary>
        /// Time-jump settle window (frames) for the <c>icon-off-orbit</c> check. A jump sets the
        /// clock mid-frame, but body rotation and <c>Planetarium.Zup</c> only catch up on the next
        /// <c>Planetarium.FixedUpdate</c>, so icons placed before the jump, icons created after it,
        /// and the probe's own orbit read can sit in different body frames until then (an offset of
        /// the inverse-rotation body's spin over the jump). Skip the jump frame plus this many
        /// frames of slack; a real off-orbit icon persists and is reported on the frame after.
        /// </summary>
        internal const int TimeJumpSettleFrameWindow = 1;

        /// <summary>
        /// Window (frames) within which a <c>line.active</c> toggle out and
        /// back counts as a blink. A renderer that legitimately turns its line
        /// off and leaves it off for many frames is not a blink; a 1-frame
        /// flicker is. The probe samples once per visual frame, so consecutive
        /// frames differ by 1.
        /// </summary>
        internal const int LineBlinkFrameWindow = 8;

        internal struct GateDecision
        {
            public bool Emit;
            public bool Important;
            public string Reason;
        }

        /// <summary>
        /// The map / tracking-station rendering surface a trace line describes.
        /// Every emitted line carries <c>surface=</c> so a grep slices the log by
        /// surface without stitching state flags across patches.
        /// </summary>
        internal enum RenderSurface : byte
        {
            /// <summary>
            /// Default — caller did not specify; surface is unknown to the
            /// trace. Logged as "unknown".
            /// </summary>
            Unknown = 0,

            /// <summary>The scaled-space Vectrosity proto orbit line.</summary>
            ProtoOrbitLine = 1,

            /// <summary>The native KSP map icon driven by the OrbitDriver.</summary>
            ProtoIcon = 2,

            /// <summary>
            /// The non-orbital <c>GhostTrajectoryPolylineRenderer</c> leg (the CURRENT
            /// element drawn at/behind the playback head).
            /// </summary>
            Polyline = 3,

            /// <summary>
            /// The flight-scene <c>ParsekFlightMapMarkers.DrawMapMarkers</c> labeled marker.
            /// </summary>
            ImguiLabeledMarker = 4,

            /// <summary>
            /// The TS <c>ParsekTrackingStation.DrawAtmosphericMarkers</c> marker.
            /// </summary>
            AtmosphericMarker = 5,

            /// <summary>
            /// The FORWARD predicted polyline arc / leg (the future-trajectory chain drawn
            /// AHEAD of the icon by <c>DecideForwardWindowForRecording</c> /
            /// <c>DrawForwardArc</c>). A distinct surface from <see cref="Polyline"/> so a
            /// grep separates "the extra line ahead of the ghost" from the current element;
            /// previously both shared <c>Polyline</c> and were told apart only by a fragile
            /// <c>FWD-ARC</c> string prefix.
            /// </summary>
            PolylineForwardArc = 6,
        }

        private static string RenderSurfaceToken(RenderSurface surface)
        {
            switch (surface)
            {
                case RenderSurface.ProtoOrbitLine: return "ProtoOrbitLine";
                case RenderSurface.ProtoIcon: return "ProtoIcon";
                case RenderSurface.Polyline: return "Polyline";
                case RenderSurface.ImguiLabeledMarker: return "ImguiLabeledMarker";
                case RenderSurface.AtmosphericMarker: return "AtmosphericMarker";
                case RenderSurface.PolylineForwardArc: return "PolylineForwardArc";
                default: return "unknown";
            }
        }

        // ---- Marker-decision observability (per-ghost WHY a marker drew / was skipped) ----

        /// <summary>
        /// The terminal OUTCOME of one ghost's per-recording marker-decision pass in
        /// <c>ParsekFlightMapMarkers.DrawMapMarkers</c> / <c>ParsekTrackingStation.DrawAtmosphericMarkers</c>.
        /// Every branch in those loops maps to exactly one of these so a single per-pid trace
        /// line says, in one token, WHY this ghost's marker drew or did not this frame.
        /// </summary>
        internal enum MarkerOutcome : byte
        {
            /// <summary>Default / not yet decided.</summary>
            Unknown = 0,

            /// <summary>The Parsek non-proto labeled marker drew (proto icon hidden).</summary>
            DrawnNonProto = 1,

            /// <summary>
            /// The stock proto vessel icon is the visible indicator, so the non-proto
            /// marker was correctly skipped (no gap).
            /// </summary>
            DrawnProtoIcon = 2,

            /// <summary>Skipped: the recording is debris.</summary>
            SkippedDebris = 3,

            /// <summary>Skipped: a non-tip chain member (the tip draws the marker).</summary>
            SkippedChainNonTip = 4,

            /// <summary>
            /// Skipped: the ghost mesh is hidden and we are not in map view, so its
            /// stale transform would project to the wrong place (#245/#247).
            /// </summary>
            SkippedNotOnMap = 5,

            /// <summary>
            /// Skipped: the marker-draw decision (<c>ShouldDrawNonProtoMarkerForGhost</c>)
            /// returned false with no proto icon, or another classify-skip fired
            /// (no trajectory points / outside time range / chain filter / orbit segment).
            /// </summary>
            SkippedDecisionFalse = 6,

            /// <summary>Skipped: the world position could not be resolved this frame.</summary>
            SkippedPositionFail = 7,

            /// <summary>Skipped: a loop member is outside its render window this cycle.</summary>
            SkippedLoopHidden = 8,

            /// <summary>Skipped: the map's vessel type filter hides the ship (<c>GhostMapFilter</c>).</summary>
            SkippedMapFilter = 9,
        }

        internal static string MarkerOutcomeToken(MarkerOutcome outcome)
        {
            switch (outcome)
            {
                case MarkerOutcome.DrawnNonProto: return "drawn-non-proto";
                case MarkerOutcome.DrawnProtoIcon: return "drawn-proto-icon";
                case MarkerOutcome.SkippedDebris: return "skipped-debris";
                case MarkerOutcome.SkippedChainNonTip: return "skipped-chain-non-tip";
                case MarkerOutcome.SkippedNotOnMap: return "skipped-not-on-map";
                case MarkerOutcome.SkippedDecisionFalse: return "skipped-decision-false";
                case MarkerOutcome.SkippedPositionFail: return "skipped-position-fail";
                case MarkerOutcome.SkippedLoopHidden: return "skipped-loop-hidden";
                case MarkerOutcome.SkippedMapFilter: return "skipped-map-filter";
                default: return "unknown";
            }
        }

        /// <summary>
        /// Why the non-proto marker did (or did not) ride the trajectory polyline this frame.
        /// Surfaces the previously-opaque bool return of
        /// <c>GhostTrajectoryPolylineRenderer.TryAnchorMarkerToPolyline</c> without changing
        /// its ride logic - the caller maps the new <c>out</c> reason straight into the trace line.
        /// </summary>
        internal enum MarkerRideReason : byte
        {
            /// <summary>Default / the marker path did not attempt a ride this frame.</summary>
            NotAttempted = 0,

            /// <summary>Rode a drawn leg (the leg index + interpolation t are logged alongside).</summary>
            RodeLeg = 1,

            /// <summary>Fallback: the head's leg was not drawn THIS frame (stale scratch).</summary>
            FallbackLegNotDrawnThisFrame = 2,

            /// <summary>Fallback: the head UT falls outside every leg's [start,end].</summary>
            FallbackHeadOutsideLegs = 3,

            /// <summary>Fallback: the leg is missing its recorded-UT / scratch arrays.</summary>
            FallbackMissingRecordedUTs = 4,

            /// <summary>Fallback: no polyline cache entry for this recording id.</summary>
            FallbackNoCache = 5,

            /// <summary>
            /// Held the last-good on-line position across a transient ride dropout (the leg was not
            /// drawn this frame, e.g. during an active map-camera pan, or the head sits in an
            /// inter-leg gap inside the recording's overall span). Keeps the marker glued to the line
            /// instead of snapping to the body-fixed head; bounded by frame-age + head-UT delta.
            /// </summary>
            HeldLastGood = 6,

            /// <summary>
            /// Deliberately declined the ride for a NON-conic-anchored body-fixed leg that was not drawn
            /// this frame, so the caller keeps its FRESH body-fixed head (which is already on the line for
            /// such a leg) instead of a &lt;=5 s-stale hold. The descent-icon decouple: the marker no longer
            /// depends on the polyline leg being redrawn this frame. See
            /// <see cref="GhostTrajectoryPolylineRenderer.ResolveUndrawnLegFallback"/>.
            /// </summary>
            FallbackNonAnchoredUseHead = 7,
        }

        internal static string MarkerRideReasonToken(MarkerRideReason reason, int legIndex)
        {
            switch (reason)
            {
                case MarkerRideReason.RodeLeg: return "rode-leg" + legIndex.ToString(CultureInfo.InvariantCulture);
                case MarkerRideReason.FallbackLegNotDrawnThisFrame: return "fallback-leg-not-drawn-this-frame";
                case MarkerRideReason.FallbackHeadOutsideLegs: return "fallback-head-outside-legs";
                case MarkerRideReason.FallbackMissingRecordedUTs: return "fallback-missing-recordedUTs";
                case MarkerRideReason.FallbackNoCache: return "fallback-no-cache";
                case MarkerRideReason.HeldLastGood: return "held-last-good-leg" + legIndex.ToString(CultureInfo.InvariantCulture);
                case MarkerRideReason.FallbackNonAnchoredUseHead: return "fallback-non-anchored-use-head";
                default: return "not-attempted";
            }
        }

        /// <summary>
        /// Pure builder for the per-pid marker-decision SIGNATURE (the change-detection key) AND
        /// the human-readable detail tail (they are the same <c>key=value</c> string here, so one
        /// build serves both: identical signature =&gt; identical line =&gt; suppressed). Carries the
        /// four decision disjuncts from <c>ResolveMarkerDrawDecision</c>, the resolved
        /// <c>shouldDrawNonProto</c> bool, the terminal outcome, and (for a drawn non-proto marker)
        /// the polyline ride reason + the fallback position source actually used. Kept pure (no Unity
        /// reads) so the schema is unit-testable. <paramref name="legIndex"/> is only meaningful when
        /// <paramref name="rideReason"/> is <see cref="MarkerRideReason.RodeLeg"/>.
        ///
        /// <para>C-1: the optional <paramref name="tsSkipReason"/> carries the finer
        /// tracking-station <c>AtmosphericMarkerSkipReason</c> token that the shared
        /// <see cref="MarkerOutcome"/> folds away (several distinct TS reasons collapse to
        /// <see cref="MarkerOutcome.SkippedDecisionFalse"/> / <see cref="MarkerOutcome.SkippedPositionFail"/>).
        /// When non-null/non-empty it appends a trailing <c> tsSkip={token}</c> field; when
        /// null/empty the field is omitted entirely, so FLIGHT signatures (which pass nothing) stay
        /// byte-identical. The token is appended LAST so it never shifts the existing field order.</para>
        /// </summary>
        internal static string BuildMarkerDecisionSignature(
            int recordingIndex,
            string vesselName,
            bool directorTracedPathActive,
            bool polylineOwning,
            bool iconSuppressed,
            bool shouldDrawNonProto,
            MarkerOutcome outcome,
            MarkerRideReason rideReason,
            int legIndex,
            string posSource,
            string tsSkipReason = null)
        {
            string s = "rec=" + recordingIndex.ToString(CultureInfo.InvariantCulture)
                + " vessel=" + Token(vesselName)
                + " directorTracedPathActive=" + Bool(directorTracedPathActive)
                + " polylineOwning=" + Bool(polylineOwning)
                + " iconSuppressed=" + Bool(iconSuppressed)
                + " shouldDrawNonProto=" + Bool(shouldDrawNonProto)
                + " outcome=" + MarkerOutcomeToken(outcome);
            if (outcome == MarkerOutcome.DrawnNonProto)
                s += " ride=" + MarkerRideReasonToken(rideReason, legIndex)
                    + " posSource=" + Token(posSource);
            if (!string.IsNullOrEmpty(tsSkipReason))
                s += " tsSkip=" + tsSkipReason;
            return s;
        }

        // Per-pid (here pid = recordingId; the marker surfaces are recordingId-keyed, carried in the
        // prefix pid= slot to match EmitMarker) last-emitted signature. CALLER-OWNED change detection:
        // EmitMarkerDecisionOnChange emits only when the composed signature differs from the last one
        // for that key. Cleared in Reset() (driven by MapRenderProbe's scene-switch hook), mirroring
        // lineIntentByPid / detailedUntilByKey so a stale signature never suppresses the first
        // post-re-entry transition.
        private static readonly Dictionary<string, string> lastMarkerDecisionSignatureByPid =
            new Dictionary<string, string>(StringComparer.Ordinal);

        // Warp safeguard: the per-instance overlap decision key (recordingId#cycle) mints a FRESH key
        // every loop/overlap cycle, and at high time warp cycles advance without bound WITHIN a scene
        // (Reset() only fires on scene switch), so this dict would grow unbounded in tracing mode. Cap
        // it - clearing is correctness-neutral (each active ghost simply re-emits its current signature
        // on its next change). 4096 covers any realistic live-ghost/instance count many times over.
        private const int MaxTrackedMarkerDecisionKeys = 4096;

        /// <summary>Test-only: current size of the marker-decision change-detection dict (to assert the
        /// warp cap bounds it).</summary>
        internal static int MarkerDecisionSignatureCountForTesting => lastMarkerDecisionSignatureByPid.Count;

        /// <summary>
        /// Change-based per-pid marker-decision emit (Tier-B, routed to Verbose via
        /// <see cref="EmitOnChange"/>). Owns the per-pid last-signature dict so the call sites stay
        /// thin: pass the pre-built <paramref name="signature"/> (from
        /// <see cref="BuildMarkerDecisionSignature"/>) and this emits ONE line only when that ghost's
        /// signature changed since its last emit, capturing sub-second transitions without per-frame
        /// spam. No-op when disabled (gate short-circuits before any dict touch, so a closed tracer
        /// pays nothing beyond the caller's own <see cref="IsEnabled"/> guard).
        /// </summary>
        internal static void EmitMarkerDecisionOnChange(
            RenderSurface surface, string pidKey, double currentUT, string signature,
            double effUT = double.NaN)
        {
            if (!IsEnabled)
                return;
            if (string.IsNullOrEmpty(pidKey))
                return;

            string last;
            if (lastMarkerDecisionSignatureByPid.TryGetValue(pidKey, out last)
                && string.Equals(last, signature, StringComparison.Ordinal))
                return; // unchanged outcome for this ghost -> suppress

            // Warp safeguard (see MaxTrackedMarkerDecisionKeys): bound the dict before inserting a NEW
            // per-cycle key. This key's change was already decided above, so clearing here only drops
            // OTHER ghosts' cached signatures (harmless - they re-emit on their next change).
            if (!lastMarkerDecisionSignatureByPid.ContainsKey(pidKey)
                && lastMarkerDecisionSignatureByPid.Count >= MaxTrackedMarkerDecisionKeys)
                lastMarkerDecisionSignatureByPid.Clear();

            lastMarkerDecisionSignatureByPid[pidKey] = signature;
            // effUT slot: the REAL loop-shifted sample UT the classifier used (e.g. the ~2.5e9 Duna-region
            // UT for a looped re-aim member), threaded separately from the live currentUT so the line no
            // longer mislabels effUT==currentUT. Callers that do not pass effUT (the per-instance overlap
            // path, where the instance head IS the live sample) get the legacy effUT==currentUT behavior.
            double resolvedEffUT = double.IsNaN(effUT) ? currentUT : effUT;
            // pidKey IS the recordingId on the marker surfaces (the per-recording convention), so carry it
            // in the recId= slot too: a single grep on recId= then lights up the marker surfaces alongside
            // the proto / polyline lines (which carry pid + recId separately).
            EmitOnChange("MarkerDecision", surface, pidKey, currentUT, resolvedEffUT, signature, recId: pidKey);
        }

        // Per-pid (live ghost persistentId) last-emitted orbit-line/icon DECISION signature, mirroring
        // lastMarkerDecisionSignatureByPid. CALLER-OWNED change detection: EmitLineVisibilityOnChange emits
        // only when the composed signature differs from the last for that pid. The signature is the same
        // BuildGhostOrbitLineDecisionStateKey the legacy GhostOrbitLine VerboseOnChange already uses, so this
        // pairs the decision/reason side (recordingId + WHY the line/icon appeared/disappeared) with the
        // probe's truth side under one surface=ProtoOrbitLine grep. Cleared in Reset() (scene switch),
        // capped at MaxTrackedMarkerDecisionKeys for the same warp-safety reason.
        private static readonly Dictionary<string, string> lastLineVisibilitySignatureByPid =
            new Dictionary<string, string>(StringComparer.Ordinal);

        /// <summary>Test-only: current size of the line-visibility change-detection dict (warp-cap assert).</summary>
        internal static int LineVisibilitySignatureCountForTesting => lastLineVisibilitySignatureByPid.Count;

        /// <summary>
        /// Change-based per-pid orbit-line/icon VISIBILITY decision emit (Tier-B, routed to Verbose via
        /// <see cref="EmitOnChange"/>). Called from <c>GhostOrbitLinePatch.LogOrbitLineDecision</c> - the
        /// single point every line.active / drawIcons decision routes through - so a unified
        /// <c>phase=LineVisibilityChange surface=ProtoOrbitLine</c> EVENT carries the recordingId + the
        /// decision <paramref name="reason"/> (visible-body-frame / polyline-owns-phase / below-atmosphere /
        /// parking-conic-loiter-hold / director-traced-path-suppress / ...) that the probe's pid-only
        /// line.active / drawIcons truth lines cannot. Emits ONE line only when the pre-built
        /// <paramref name="signature"/> changed for this pid since its last emit. No-op when disabled.
        /// </summary>
        internal static void EmitLineVisibilityOnChange(
            string pidKey, string recId, double currentUT, string signature, string details)
        {
            if (!IsEnabled)
                return;
            if (string.IsNullOrEmpty(pidKey))
                return;

            string last;
            if (lastLineVisibilitySignatureByPid.TryGetValue(pidKey, out last)
                && string.Equals(last, signature, StringComparison.Ordinal))
                return; // unchanged decision for this ghost -> suppress

            if (!lastLineVisibilitySignatureByPid.ContainsKey(pidKey)
                && lastLineVisibilitySignatureByPid.Count >= MaxTrackedMarkerDecisionKeys)
                lastLineVisibilitySignatureByPid.Clear();

            lastLineVisibilitySignatureByPid[pidKey] = signature;
            EmitOnChange("LineVisibilityChange", RenderSurface.ProtoOrbitLine, pidKey,
                currentUT, currentUT, details, recId);
        }

        // ---- Cutover-hardening: Tier-C cutover-anomaly once-per-event dedup ----
        // The cold-load clock-not-ready guard, the retire-not-held inverse-hold check, and the
        // anchor-resolve-fail fail-closed check are all evaluated every frame at their decision site (the
        // MAP spine), but each Tier-C anomaly is a per-EVENT signal, not a per-frame one (EmitAnomaly
        // routes to Info + opens a detail window). This per-(pid+reason+detail-key) signature gate emits
        // ONE line per distinct (key, signature) per scene session - a CHANGED signature re-emits, and
        // Reset() clears on scene switch; signature dedup, NOT time-based rate limiting - matching the
        // ShouldEmit*OnChange pattern already used for the descent-stitch / fail-closed structural events.
        // Same warp-cap as the sibling signature dicts.
        private static readonly Dictionary<string, string> lastCutoverAnomalySignatureByKey =
            new Dictionary<string, string>(StringComparer.Ordinal);

        /// <summary>Test-only: current size of the cutover-anomaly change-detection dict (warp-cap assert).</summary>
        internal static int CutoverAnomalySignatureCountForTesting => lastCutoverAnomalySignatureByKey.Count;

        /// <summary>
        /// Once-per-event gate for a Tier-C cutover anomaly (clock-not-ready / retire-not-held /
        /// anchor-resolve-fail): returns true only when <paramref name="signature"/> changed for this
        /// <paramref name="eventKey"/> (typically <c>pid + ":" + reason</c>) since its last emit, so a
        /// steadily-true decision site emits ONE anomaly line rather than one per frame. No-op (false) when
        /// disabled. An empty key (a headless / no-resolvable-ghost path) is allowed through (the
        /// <see cref="IsEnabled"/> gate + the caller still bound the emit). Warp-capped + cleared in
        /// <see cref="Reset"/> (scene switch), like the sibling signature dicts.
        /// </summary>
        internal static bool ShouldEmitCutoverAnomalyOnChange(string eventKey, string signature)
        {
            if (!IsEnabled)
                return false;
            if (string.IsNullOrEmpty(eventKey))
                return true;

            if (lastCutoverAnomalySignatureByKey.TryGetValue(eventKey, out string last)
                && string.Equals(last, signature, StringComparison.Ordinal))
                return false; // unchanged anomaly onset for this key -> suppress

            if (!lastCutoverAnomalySignatureByKey.ContainsKey(eventKey)
                && lastCutoverAnomalySignatureByKey.Count >= MaxTrackedMarkerDecisionKeys)
                lastCutoverAnomalySignatureByKey.Clear();

            lastCutoverAnomalySignatureByKey[eventKey] = signature;
            return true;
        }

        // ---- Phase 6: descent-stitch structural-event once-per-event dedup ----
        // The CrossMemberSeamStitcher's TryStitchDescentSeam runs every frame the re-aim looped descent is
        // live + re-anchored, but the Tier-A DescentStitched structural event is a per-(re)stitch ONSET
        // signal, not a per-frame one (EmitStructural routes to Info unconditionally + opens a detail
        // window). This per-pid signature gate emits ONE line per distinct (pid, signature) per scene
        // session - a stitch-onset / descent-head-phase signature change re-emits, and Reset() clears on
        // scene switch; signature dedup, NOT time-based rate limiting. Same warp-cap as the marker /
        // line-visibility signature dicts.
        private static readonly Dictionary<string, string> lastDescentStitchSignatureByPid =
            new Dictionary<string, string>(StringComparer.Ordinal);

        /// <summary>Test-only: current size of the descent-stitch change-detection dict (warp-cap assert).</summary>
        internal static int DescentStitchSignatureCountForTesting => lastDescentStitchSignatureByPid.Count;

        /// <summary>
        /// Once-per-event gate for the Tier-A <c>DescentStitched</c> structural event (Phase 6): returns true
        /// only when <paramref name="signature"/> (committed index + descent head phase) changed for this
        /// <paramref name="pidKey"/> since its last emit, so a steady re-anchored descent emits ONE structural
        /// line rather than one per frame. No-op (false) when disabled. An empty pid (no resolvable ghost -
        /// e.g. a headless unit test) is allowed through (the <see cref="IsEnabled"/> gate + the caller still
        /// bound the emit). Warp-capped + cleared in <see cref="Reset"/> (scene switch), like the sibling
        /// signature dicts.
        /// </summary>
        internal static bool ShouldEmitDescentStitchOnChange(string pidKey, string signature)
        {
            if (!IsEnabled)
                return false;
            if (string.IsNullOrEmpty(pidKey))
                return true;

            if (lastDescentStitchSignatureByPid.TryGetValue(pidKey, out string last)
                && string.Equals(last, signature, StringComparison.Ordinal))
                return false; // unchanged stitch onset for this ghost -> suppress

            if (!lastDescentStitchSignatureByPid.ContainsKey(pidKey)
                && lastDescentStitchSignatureByPid.Count >= MaxTrackedMarkerDecisionKeys)
                lastDescentStitchSignatureByPid.Clear();

            lastDescentStitchSignatureByPid[pidKey] = signature;
            return true;
        }

        // ---- Phase 7: fail-closed-to-faithful structural-event once-per-event dedup ----
        // The Phase-7 FailClosedClassifier runs every frame a member's chain is (re)classified, but the
        // Tier-A fail-closed-to-faithful structural event is a per-(re)classification ONSET signal, not a
        // per-frame one (EmitStructural routes to Info unconditionally + opens a detail window). This
        // per-pid signature gate emits ONE line per distinct (pid, signature) per scene session - a
        // fail-closed onset / reason change re-emits, and Reset() clears on scene switch; signature
        // dedup, NOT time-based rate limiting. Same warp-cap as the marker / line-visibility /
        // descent-stitch signature dicts.
        private static readonly Dictionary<string, string> lastFailClosedSignatureByPid =
            new Dictionary<string, string>(StringComparer.Ordinal);

        /// <summary>Test-only: current size of the fail-closed change-detection dict (warp-cap assert).</summary>
        internal static int FailClosedSignatureCountForTesting => lastFailClosedSignatureByPid.Count;

        /// <summary>
        /// Once-per-event gate for the Tier-A <c>fail-closed-to-faithful</c> structural event (Phase 7):
        /// returns true only when <paramref name="signature"/> (recording id + the unsupported producer
        /// reason) changed for this <paramref name="pidKey"/> since its last emit, so a steady fail-closed
        /// member emits ONE structural line rather than one per frame. No-op (false) when disabled. An
        /// empty pid (no resolvable ghost — e.g. a headless unit test) is allowed through (the
        /// <see cref="IsEnabled"/> gate + the caller still bound the emit). Warp-capped + cleared in
        /// <see cref="Reset"/> (scene switch), like the sibling signature dicts.
        /// </summary>
        internal static bool ShouldEmitFailClosedOnChange(string pidKey, string signature)
        {
            if (!IsEnabled)
                return false;
            if (string.IsNullOrEmpty(pidKey))
                return true;

            if (lastFailClosedSignatureByPid.TryGetValue(pidKey, out string last)
                && string.Equals(last, signature, StringComparison.Ordinal))
                return false; // unchanged fail-closed onset for this ghost -> suppress

            if (!lastFailClosedSignatureByPid.ContainsKey(pidKey)
                && lastFailClosedSignatureByPid.Count >= MaxTrackedMarkerDecisionKeys)
                lastFailClosedSignatureByPid.Clear();

            lastFailClosedSignatureByPid[pidKey] = signature;
            return true;
        }

        // ---- Phase 5b: rigid-seam-tangent Tier-C anomaly once-per-onset dedup ----
        // The orbit<->landing G1 tangent seam is evaluated at the descent DRAW site every frame the
        // stitched descent's seam-entry leg draws (tracing-gated), but the Tier-C
        // rigid-seam-tangent-discontinuity anomaly is a per-ONSET signal, not a per-frame one
        // (EmitAnomaly routes to INFO unconditionally - EmitRaw(important:true) -> ParsekLog.Info, NOT
        // Warn - + opens a detail window; review N14 fixed this header's wrong Warn claim). This per-pid
        // signature gate emits ONE line per distinct (pid, signature) per scene session; the caller also
        // feeds the CONTINUOUS signature through so a seam that heals re-arms the next onset, and Reset()
        // clears on scene switch. Same warp-cap as the sibling signature dicts.
        private static readonly Dictionary<string, string> lastTangentSeamSignatureByPid =
            new Dictionary<string, string>(StringComparer.Ordinal);

        /// <summary>Test-only: current size of the tangent-seam change-detection dict (warp-cap assert).</summary>
        internal static int TangentSeamSignatureCountForTesting => lastTangentSeamSignatureByPid.Count;

        /// <summary>
        /// Once-per-onset gate for the Tier-C <c>rigid-seam-tangent-discontinuity</c> anomaly (Phase 5b
        /// draw-site wiring): returns true only when <paramref name="signature"/> (leg identity +
        /// continuous/discontinuous state) changed for this <paramref name="pidKey"/> since the last call,
        /// so a steadily-kinked seam emits ONE anomaly line rather than one per frame, and a seam that
        /// returns to continuous re-arms the next onset (the caller feeds the continuous signature through
        /// and ignores the result). No-op (false) when disabled. An empty pid (no resolvable ghost - e.g.
        /// a headless unit test) is allowed through (the <see cref="IsEnabled"/> gate + the caller still
        /// bound the emit). Warp-capped + cleared in <see cref="Reset"/> (scene switch), like the sibling
        /// signature dicts.
        /// </summary>
        internal static bool ShouldEmitTangentSeamOnChange(string pidKey, string signature)
        {
            if (!IsEnabled)
                return false;
            if (string.IsNullOrEmpty(pidKey))
                return true;

            if (lastTangentSeamSignatureByPid.TryGetValue(pidKey, out string last)
                && string.Equals(last, signature, StringComparison.Ordinal))
                return false; // unchanged seam state for this ghost -> suppress

            if (!lastTangentSeamSignatureByPid.ContainsKey(pidKey)
                && lastTangentSeamSignatureByPid.Count >= MaxTrackedMarkerDecisionKeys)
                lastTangentSeamSignatureByPid.Clear();

            lastTangentSeamSignatureByPid[pidKey] = signature;
            return true;
        }

        // ---- Phase 2: factory-parity Tier-C anomaly once-per-event dedup ----
        // The Phase-2 shadow byte-parity comparator (ShadowRenderDriver.AssertFactoryParity) runs on
        // every chain (re)build while tracing is on, but the factory-parity anomaly is a per-DIVERGENCE
        // signal, not a per-frame one (EmitAnomaly routes to Info unconditionally + opens a detail
        // window). This per-recording signature gate emits ONE line per distinct (recording, signature)
        // per scene session - a changed diverging-field signature re-emits, and Reset() clears on scene
        // switch; signature dedup, NOT time-based rate limiting. Same warp-cap as the sibling signature
        // dicts.
        private static readonly Dictionary<string, string> lastFactoryParitySignatureByRecording =
            new Dictionary<string, string>(StringComparer.Ordinal);

        /// <summary>Test-only: current size of the factory-parity change-detection dict (warp-cap assert).</summary>
        internal static int FactoryParitySignatureCountForTesting => lastFactoryParitySignatureByRecording.Count;

        /// <summary>
        /// Once-per-event gate for the Tier-C <c>factory-parity</c> anomaly (Phase 2): returns true only
        /// when <paramref name="signature"/> (the comparator's diverging-field details) changed for this
        /// <paramref name="recordingKey"/> since its last emit, so a steadily-diverging per-frame shadow
        /// loop emits ONE anomaly line per distinct divergence rather than one per frame. No-op (false)
        /// when disabled. An empty key is allowed through (the <see cref="IsEnabled"/> gate + the caller
        /// still bound the emit). Warp-capped + cleared in <see cref="Reset"/> (scene switch), like the
        /// sibling signature dicts.
        /// </summary>
        internal static bool ShouldEmitFactoryParityOnChange(string recordingKey, string signature)
        {
            if (!IsEnabled)
                return false;
            if (string.IsNullOrEmpty(recordingKey))
                return true;

            if (lastFactoryParitySignatureByRecording.TryGetValue(recordingKey, out string last)
                && string.Equals(last, signature, StringComparison.Ordinal))
                return false; // unchanged divergence for this recording -> suppress

            if (!lastFactoryParitySignatureByRecording.ContainsKey(recordingKey)
                && lastFactoryParitySignatureByRecording.Count >= MaxTrackedMarkerDecisionKeys)
                lastFactoryParitySignatureByRecording.Clear();

            lastFactoryParitySignatureByRecording[recordingKey] = signature;
            return true;
        }

        // MVP: detailed windows are keyed by pid.ToString(). recordingId keying
        // (and the shared registry with GhostRenderTrace) is a later cut.
        private static readonly Dictionary<string, double> detailedUntilByKey =
            new Dictionary<string, double>(StringComparer.Ordinal);

        internal static bool ForceEnabledForTesting;

        /// <summary>
        /// Test seam for the ambient Unity frame counter. Production reads
        /// <c>Time.frameCount</c>; xUnit cannot call into Unity natives so tests
        /// override this to a deterministic value. Reset to <c>null</c> in test
        /// teardown.
        /// </summary>
        internal static System.Func<int> FrameCounterOverrideForTesting;

        internal static bool IsEnabled =>
            ForceEnabledForTesting
            || (ParsekSettings.Current != null && ParsekSettings.Current.mapRenderTracing);

        internal static void Reset()
        {
            detailedUntilByKey.Clear();
            lineIntentByPid.Clear();
            renderIntentByPid.Clear();
            lastMarkerDecisionSignatureByPid.Clear();
            lastLineVisibilitySignatureByPid.Clear();
            lastDescentStitchSignatureByPid.Clear();
            lastFailClosedSignatureByPid.Clear();
            lastTangentSeamSignatureByPid.Clear();
            lastCutoverAnomalySignatureByKey.Clear();
            lastFactoryParitySignatureByRecording.Clear();
            descentRenderWindowFrame = -1;
            descentRenderWindowPhase = null;
            descentRenderWindowRecId = null;
        }

        // --- Descent render-window flag (per-frame) ----------------------------------------------------
        // Published by the polyline Driver (Unity context, exec-order -50) for the frame whenever a
        // descent-trigger unit is in the Loiter (loiter orbit) or Descent (descent-to-landing) phase, and read
        // by the end-of-frame MapRenderProbe (exec-order 10000, same frame) to gate its per-frame FULL map-object
        // snapshot to exactly those two windows. Frame-stamped so a stale flag from an earlier frame never
        // re-triggers the dump. Cleared in Reset() on scene switch.
        private static int descentRenderWindowFrame = -1;
        private static string descentRenderWindowPhase;
        private static string descentRenderWindowRecId;

        /// <summary>Record that a descent-trigger unit is in a render window (Loiter / Descent) on
        /// <paramref name="frame"/>. Last write per frame wins (the unit phase is identical across members).
        /// No-op effect on rendering — purely a tracing gate.</summary>
        internal static void NoteDescentRenderWindow(int frame, string phase, string recordingId)
        {
            descentRenderWindowFrame = frame;
            descentRenderWindowPhase = phase;
            descentRenderWindowRecId = recordingId;
        }

        /// <summary>True iff a descent render window was published for <paramref name="frame"/> (this frame),
        /// returning the phase + the recording id that published it.</summary>
        internal static bool TryGetDescentRenderWindow(int frame, out string phase, out string recordingId)
        {
            if (descentRenderWindowFrame == frame)
            {
                phase = descentRenderWindowPhase;
                recordingId = descentRenderWindowRecId;
                return true;
            }
            phase = null;
            recordingId = null;
            return false;
        }

        internal static int CurrentFrameCount()
        {
            var ovr = FrameCounterOverrideForTesting;
            if (ovr != null)
                return ovr();
            return UnityFrameCount();
        }

        // Isolated in its own method so xUnit JIT verification of
        // CurrentFrameCount does not have to walk into a Unity ECall site. Test
        // runs always go through the override above; this method is only ever
        // JIT-compiled when the override is null, which only happens inside the
        // live KSP runtime where the ECall is legal.
        [System.Runtime.CompilerServices.MethodImpl(
            System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static int UnityFrameCount()
        {
            return Time.frameCount;
        }

        /// <summary>
        /// Opens (or extends) a detailed-window for a tracked ghost so the
        /// surrounding frames emit full per-frame detail even after the
        /// structural reason that triggered them has passed. The MVP passes
        /// <c>pid.ToString()</c> as the key.
        /// </summary>
        internal static void OpenDetailedWindow(
            string key, double currentUT, double seconds, string reason)
        {
            if (!IsEnabled)
                return;
            if (string.IsNullOrEmpty(key))
                return;
            if (double.IsNaN(currentUT) || double.IsInfinity(currentUT))
                return;

            double until = currentUT + Math.Max(0.0, seconds);
            double existing;
            if (!detailedUntilByKey.TryGetValue(key, out existing)
                || until > existing)
            {
                detailedUntilByKey[key] = until;
            }
        }

        internal static bool IsDetailedWindowOpen(string key, double currentUT)
        {
            if (string.IsNullOrEmpty(key))
                return false;
            double until;
            return detailedUntilByKey.TryGetValue(key, out until)
                && currentUT <= until;
        }

        // ---- Tier-C anomaly predicates (pure; Unity-ECall-free) ----

        /// <summary>
        /// Production reads
        /// <see cref="ReFlySettleStabilityTracker.LastFloatingOriginShiftFrame"/>;
        /// xUnit overrides via <see cref="FloatingOriginFrameOverrideForTesting"/>
        /// so the suppression test can drive the floating-origin frame without
        /// going through the tracker's logging path. Mirrors the equivalent
        /// seam in <see cref="GhostRenderTrace"/>.
        /// </summary>
        internal static System.Func<int> FloatingOriginFrameOverrideForTesting;

        internal static int LastFloatingOriginShiftFrame()
        {
            var ovr = FloatingOriginFrameOverrideForTesting;
            if (ovr != null)
                return ovr();
            return ReFlySettleStabilityTracker.LastFloatingOriginShiftFrame;
        }

        /// <summary>
        /// The frame of the last time-jump clock set; production reads
        /// <see cref="TimeJumpManager.LastClockSetFrame"/>, xUnit overrides via
        /// <see cref="TimeJumpFrameOverrideForTesting"/>.
        /// </summary>
        internal static System.Func<int> TimeJumpFrameOverrideForTesting;

        internal static int LastTimeJumpFrame()
        {
            var ovr = TimeJumpFrameOverrideForTesting;
            if (ovr != null)
                return ovr();
            return TimeJumpManager.LastClockSetFrame;
        }

        /// <summary>
        /// The clock just before the last time jump set it, and the clock the jump left; production
        /// reads <see cref="TimeJumpManager.LastClockSetPreJumpUT"/> /
        /// <see cref="TimeJumpManager.LastClockSetUT"/>, xUnit overrides via
        /// <see cref="TimeJumpClocksOverrideForTesting"/> (pre, post).
        /// </summary>
        internal static System.Func<(double pre, double post)> TimeJumpClocksOverrideForTesting;

        internal static void LastTimeJumpClocks(out double preJumpUT, out double postJumpUT)
        {
            var ovr = TimeJumpClocksOverrideForTesting;
            if (ovr != null)
            {
                var clocks = ovr();
                preJumpUT = clocks.pre;
                postJumpUT = clocks.post;
                return;
            }
            preJumpUT = TimeJumpManager.LastClockSetPreJumpUT;
            postJumpUT = TimeJumpManager.LastClockSetUT;
        }

        /// <summary>
        /// Tolerance (seconds) for "the previous sample still read the clock the jump left": the
        /// probe reads back the very value the jump stored, so this only absorbs rounding.
        /// </summary>
        internal const double TimeJumpClockMatchToleranceSeconds = 1e-6;

        /// <summary>
        /// How many frames after the jump frame a previous sample may be taken and still count as
        /// showing the pre-jump clock's positions. Unity runs the first fixed update after the jump
        /// at the start of the first frame by which 0.02 s of game time has gathered, so at 1x a
        /// sample later than ceil(0.02 s * frame rate) frames has seen one (5 frames at 240 fps; 8
        /// covers up to 400 fps). The bound keeps a sample long after an old jump whose clock
        /// happens to equal that jump's target (a load to the same UT) from borrowing its span.
        /// </summary>
        internal const int TimeJumpStepSpanFrameWindow = 8;

        /// <summary>
        /// Pure: the game-clock span the conic <c>icon-teleport</c> step covers, which bounds the
        /// icon's expected motion. Normally the clock advance since the previous sample
        /// (<paramref name="currentUT"/> - <paramref name="prevSampleUT"/>; 0 with no previous
        /// sample). A time jump sets the clock mid-frame (in <c>Update</c>) while every on-rails
        /// position (each ghost's <c>CoMD</c>, every body) was computed by the fixed update before
        /// it, at the pre-jump clock, and stays there until the next fixed update. So a previous
        /// sample taken on or after the jump frame (<paramref name="prevSampleFrame"/> &gt;=
        /// <paramref name="lastTimeJumpFrame"/>) that still read the clock the jump left
        /// (<paramref name="lastTimeJumpPostUT"/>: no fixed update ran since) shows its icon at the
        /// pre-jump clock, and the step to the first sample after a fixed update carries the whole
        /// jump's motion. The span is then measured from <paramref name="lastTimeJumpPreUT"/>
        /// (<paramref name="spansTimeJump"/> true). The span never shrinks: a previous sample taken
        /// before the jump in its frame (a jump made after the probe ran) keeps its own clock, and
        /// so does one taken more than <see cref="TimeJumpStepSpanFrameWindow"/> frames after the
        /// jump frame (a fixed update has run by then).
        /// </summary>
        internal static double ResolveIconStepDeltaUT(
            double currentUT,
            bool hasPrevSample,
            double prevSampleUT,
            int prevSampleFrame,
            int lastTimeJumpFrame,
            double lastTimeJumpPreUT,
            double lastTimeJumpPostUT,
            out bool spansTimeJump)
        {
            spansTimeJump = false;
            if (!hasPrevSample)
                return 0.0;
            double delta = currentUT - prevSampleUT;
            if (lastTimeJumpFrame == int.MinValue || prevSampleFrame < lastTimeJumpFrame)
                return delta;
            if ((long)prevSampleFrame - lastTimeJumpFrame > TimeJumpStepSpanFrameWindow)
                return delta;
            if (double.IsNaN(lastTimeJumpPreUT) || double.IsInfinity(lastTimeJumpPreUT)
                || double.IsNaN(lastTimeJumpPostUT) || double.IsInfinity(lastTimeJumpPostUT))
                return delta;
            if (Math.Abs(prevSampleUT - lastTimeJumpPostUT) > TimeJumpClockMatchToleranceSeconds)
                return delta;
            double span = currentUT - lastTimeJumpPreUT;
            if (!(span > delta))
                return delta;
            spansTimeJump = true;
            return span;
        }

        /// <summary>
        /// Pure: is <paramref name="currentFrame"/> inside the settle window of the time jump that
        /// set the clock on <paramref name="lastTimeJumpFrame"/>
        /// (see <see cref="TimeJumpSettleFrameWindow"/>)? int.MinValue means no jump yet.
        /// </summary>
        internal static bool IsTimeJumpSettleFrame(int currentFrame, int lastTimeJumpFrame)
        {
            if (lastTimeJumpFrame == int.MinValue)
                return false;
            return currentFrame >= lastTimeJumpFrame
                && currentFrame - lastTimeJumpFrame <= TimeJumpSettleFrameWindow;
        }

        /// <summary>
        /// Pure: does a sample still sit in a time jump's mixed body frames? Its settle frames
        /// (<see cref="IsTimeJumpSettleFrame"/>), and every later frame, up to
        /// <see cref="TimeJumpStepSpanFrameWindow"/>, whose clock is still the one the jump left: no
        /// fixed update has run since, so <c>Planetarium.Zup</c> is still the pre-jump one. At 1x a frame
        /// shorter than 0.02 s can pass without a fixed update.
        /// </summary>
        internal static bool IsTimeJumpSettling(
            int currentFrame, double currentUT, int lastTimeJumpFrame, double lastTimeJumpPostUT)
        {
            if (IsTimeJumpSettleFrame(currentFrame, lastTimeJumpFrame))
                return true;
            return lastTimeJumpFrame != int.MinValue
                && currentFrame >= lastTimeJumpFrame
                && (long)currentFrame - lastTimeJumpFrame <= TimeJumpStepSpanFrameWindow
                && Math.Abs(currentUT - lastTimeJumpPostUT) <= TimeJumpClockMatchToleranceSeconds;
        }

        /// <summary><see cref="IsTimeJumpSettling"/> against the last recorded jump.</summary>
        internal static bool IsSettlingAfterLastTimeJump(int currentFrame, double currentUT)
        {
            LastTimeJumpClocks(out _, out double postJumpUT);
            return IsTimeJumpSettling(currentFrame, currentUT, LastTimeJumpFrame(), postJumpUT);
        }

        /// <summary>
        /// Pure: does a conic icon step carry a time jump's turn of a turning world frame on one side
        /// only? Stock (decompiled 1.12.5) turns the two at different moments:
        /// <c>Orbit.UpdateFromUT</c> places an icon with <c>Planetarium.ZupAtT(UT)</c>, turned for the
        /// new clock at once, while <c>Planetarium.InverseRotAngle</c>, which the pair's turn is read
        /// from, moves only in <c>CelestialBody.CBUpdate</c> on the next fixed update. So the step that
        /// ends on a settle frame can move with no turn read (lane V3S: 3.81 degrees, 229 s of Kerbin's
        /// spin, read as 0), and the first step after a fixed update reads the turn with no move. That
        /// step is the one that spans the jump (<paramref name="stepSpansTimeJump"/>, from
        /// <see cref="ResolveIconStepDeltaUT"/>) and ends after the settle frames when a frame passed
        /// without a fixed update (lane FFL-8: two frames after the jump). Neither is judged; an icon
        /// that stays wrong is reported by the off-orbit check.
        /// </summary>
        internal static bool IsJumpStepInTurningFrame(
            RotatingFrameCompensation.PairKind framePair, int currentFrame, int lastTimeJumpFrame,
            bool stepSpansTimeJump)
        {
            return framePair == RotatingFrameCompensation.PairKind.Rotating
                && (stepSpansTimeJump || IsTimeJumpSettleFrame(currentFrame, lastTimeJumpFrame));
        }

        /// <summary>
        /// Pure: is a ghost's stock map icon off the screen this frame? True when Parsek suppresses it
        /// or when its orbit renderer's <c>drawIcons</c> reads <c>NONE</c> (a loop member outside its
        /// run's window is hidden that way with the suppression flag already cleared; stock draws no node
        /// icon then, <c>OrbitRendererBase.CanDrawAnyIcons</c>). A renderer that
        /// could not be read counts as shown, so a check is never skipped for lack of a reading.
        /// </summary>
        internal static bool IsIconHidden(bool iconSuppressed, string drawIcons)
        {
            return iconSuppressed || string.Equals(drawIcons, "NONE", StringComparison.Ordinal);
        }

        /// <summary>
        /// Pure: true when a recording's own map icon went from one launch of its loop to a later one (its loop shift grew)
        /// while the launch it stood for has an icon of its own (<paramref name="previousLaunchStillDrawn"/>). Two ships
        /// are drawn where they are, and no icon moved. One that goes back to an earlier launch, or leaves its ship without
        /// an icon, is still judged by <see cref="IsIconJump"/>.
        /// </summary>
        internal static bool IsHandedToANewerLaunch(
            bool hasPreviousShift, double previousShift, double shiftNow, bool previousLaunchStillDrawn)
            => hasPreviousShift && shiftNow > previousShift + GhostMapPresence.OverlapShiftRefreshToleranceSeconds
                && previousLaunchStillDrawn;

        /// <summary>
        /// Pure <c>icon-jump</c> anomaly predicate (Tier C). Returns true when
        /// the observed per-frame <paramref name="dPos"/> exceeds the threshold
        /// AND the frame is not suppressed. The threshold is the larger of the
        /// fixed <see cref="IconJumpFloorMeters"/> floor and the orbit-derived
        /// expected motion (caller computes expected =
        /// orbital speed * unscaledDeltaTime * warpRate) scaled by
        /// <see cref="ExpectedMotionMultiplier"/>, so a degenerate near-zero
        /// orbit falls back to the floor while a slow teleport on a fast orbit
        /// can still trip the orbit-derived threshold.
        ///
        /// <para><paramref name="dPos"/> MUST be measured in the orbit's own
        /// reference-body frame (the caller passes the delta of
        /// <c>GetWorldPos3D - referenceBody.position</c>, i.e. the body-relative
        /// position), NOT the raw <c>GetWorldPos3D</c> world-frame delta. The
        /// expected-motion model is the orbital arc about the reference body, so
        /// the measured delta must be in that same frame. Comparing a raw
        /// world-frame delta against a body-centered orbital speed flags smooth
        /// fast coasts at high warp as false positives: the world-frame delta of
        /// a ghost far from the floating origin is dominated by the
        /// reference-body's own world motion under warp (read at the same live UT
        /// as the ghost, so a re-aimed ghost's loop shift is not a factor here),
        /// which scales with geometry and is unrelated to the ghost's orbital
        /// speed. The body-relative frame cancels all of that
        /// (KSP builds an on-rails vessel's world position as
        /// <c>referenceBody.position + orbitRelative</c>, so the body-relative
        /// delta IS the orbital arc).</para>
        ///
        /// <para>Suppressed on the first frame after a per-pid state reset
        /// (<paramref name="justReset"/>: there is no trustworthy previous
        /// position), on the frame the orbit's reference body changes
        /// (<paramref name="bodyChanged"/>: a body-relative delta across an SOI
        /// crossing compares two different frames and is meaningless), and on
        /// floating-origin shift frames
        /// (<paramref name="floatingOriginShiftFrame"/> within
        /// <see cref="FloatingOriginSuppressionFrameWindow"/> of
        /// <paramref name="currentFrame"/>), mirroring
        /// <see cref="GhostRenderTrace.IsLargeDeltaSignalSuppressed"/>. (The
        /// floating-origin suppression is largely redundant once the delta is
        /// body-relative, since the rebase cancels with the body's own shift, but
        /// it is kept as a cheap belt-and-braces guard.)</para>
        /// </summary>
        internal static bool IsIconJump(
            double dPos,
            double expectedMotionMeters,
            int currentFrame,
            int floatingOriginShiftFrame,
            bool justReset,
            bool bodyChanged,
            bool suppressionLifted = false)
        {
            // No trustworthy previous position right after a per-pid reset
            // (scene transition / ghost-pid rebuild). A stale prevBodyRelPos
            // would otherwise fire a spurious jump on re-entry.
            if (justReset)
                return false;

            // The icon was SUPPRESSED on the previous sample (off-arc / past- or
            // before-window / below-atmosphere / traced-path), so the proto was
            // parked at a clamped endpoint while HIDDEN. The first visible frame
            // after suppression lifts re-propagates the proto to its live phase,
            // a position delta the user never saw (the icon was invisible the
            // whole clamped interval). Mirrors justReset / bodyChanged: a
            // suppressed-to-visible edge is not a teleport, so the DELTA says
            // nothing on the lift frame. Where the icon then SITS does: a lift
            // the drive did not place is judged by IsUndrivenLiftMisplaced.
            // Defaults false so every existing call site is byte-identical.
            if (suppressionLifted)
                return false;

            // The orbit's reference body changed this frame (e.g. SOI crossing
            // Kerbin -> Sun). The previous body-relative position was measured in
            // the OLD body's frame, so its delta against this frame's NEW-body
            // position is a frame mismatch, not a teleport.
            if (bodyChanged)
                return false;

            if (double.IsNaN(dPos) || double.IsInfinity(dPos))
                return false;

            // Floating-origin rebase: every ghost shifts the same magnitude on
            // the same frame; the delta is the rebase, not a teleport.
            if (floatingOriginShiftFrame != int.MinValue
                && currentFrame >= floatingOriginShiftFrame
                && currentFrame - floatingOriginShiftFrame
                    <= FloatingOriginSuppressionFrameWindow)
                return false;

            double expected = double.IsNaN(expectedMotionMeters)
                    || double.IsInfinity(expectedMotionMeters)
                ? 0.0
                : Math.Max(0.0, expectedMotionMeters);
            double threshold = Math.Max(
                IconJumpFloorMeters,
                expected * ExpectedMotionMultiplier);
            return dPos > threshold;
        }

        /// <summary>
        /// Pure: is the proto icon shown in the wrong place on the frame its suppression lifts
        /// (<paramref name="suppressionLifted"/>)? The per-frame delta cannot say
        /// (<see cref="IsIconJump"/> skips the lift frame), so this compares where the icon SITS with
        /// where the Director's fresh StockConic seed puts it (<paramref name="misplacedMeters"/>, the
        /// distance between the two), under the same threshold as a jump.
        ///
        /// <para>A lift the icon-drive placed on this very frame (<paramref name="drivenThisFrame"/>) is
        /// the normal one and never raises. A lift with no seed to compare against
        /// (<paramref name="hasReference"/> false: stock places those ghosts, hidden or shown) never
        /// raises either.</para>
        /// </summary>
        internal static bool IsUndrivenLiftMisplaced(
            bool suppressionLifted,
            bool drivenThisFrame,
            bool hasReference,
            bool justReset,
            double misplacedMeters,
            double expectedMotionMeters)
        {
            if (!suppressionLifted || drivenThisFrame || !hasReference || justReset)
                return false;
            if (double.IsNaN(misplacedMeters) || double.IsInfinity(misplacedMeters))
                return false;
            double expected = double.IsNaN(expectedMotionMeters)
                    || double.IsInfinity(expectedMotionMeters)
                ? 0.0
                : Math.Max(0.0, expectedMotionMeters);
            return misplacedMeters > Math.Max(
                IconJumpFloorMeters, expected * ExpectedMotionMultiplier);
        }

        /// <summary>
        /// Pure <c>line-blink</c> anomaly predicate (Tier C). Returns true when
        /// <c>line.active</c> just toggled this frame (<paramref name="toggled"/>)
        /// AND the PREVIOUS toggle for the same ghost happened within
        /// <see cref="LineBlinkFrameWindow"/> frames (<paramref name="currentFrame"/>
        /// - <paramref name="lastToggleFrame"/> &lt;= window). A single steady
        /// transition is not a blink; a toggle out and back within the window is.
        /// The first observed toggle for a pid
        /// (<paramref name="hasLastToggleFrame"/> false) is recorded by the caller
        /// but not reported here. Detectable from the truth read alone, so it is
        /// in the MVP.
        ///
        /// <para><paramref name="bodyChanged"/> suppresses the blink when the two
        /// toggles straddle a reference-body / segment change (the caller compares
        /// the body at this toggle against the body at the previous toggle): a line
        /// that legitimately goes OFF on one orbital segment (e.g. past-body-frame-end
        /// on a Kerbin escape hyperbola) and back ON on the NEXT segment (the Sun
        /// heliocentric leg) across an SOI seam is two correct transitions, not a
        /// flicker out-and-back at fixed geometry; under high warp those two toggles
        /// can compress below the frame window and read as a blink. Mirrors the
        /// <see cref="IsIconJump"/> bodyChanged guard. Defaults false so every
        /// existing call site is byte-identical.</para>
        ///
        /// <para><paramref name="offWindowCovered"/> suppresses the blink when EVERY frame of the
        /// dark window that just ended had an ACTUAL trajectory-polyline line PAINTED for the same
        /// recording (the caller accumulates this through <see cref="NextOffWindowUncovered"/> from
        /// <c>GhostMapPresence.IsPolylinePaintingGhostTrajectory</c>). Two by-design shapes produce
        /// such a window, and neither is a flicker:</para>
        /// <para>(1) the OWNERSHIP HANDOFF - while the polyline owns a recording's non-orbital leg
        /// the proto orbit line MUST hide, or the two surfaces double-draw (the invariant the
        /// <c>polyline-orbit-overlap</c> oracle enforces from the other side). The user sees ONE
        /// continuous trajectory across the window: polyline in the middle, proto conic on both
        /// sides.</para>
        /// <para>(2) the INTER-LEG / gap-glide stretch - the head sits BETWEEN recorded legs while
        /// the run legs and forward arcs stay painted, and <c>GhostOrbitLinePatch</c>'s
        /// TracedPath branch holds the conic down because the current orbit is a per-frame
        /// state-vector reseed (measured across one such window: sma 816,626/e 0.9893 -&gt;
        /// 2,013,136/e 0.9993 -&gt; 2,014,153/e 0.9999 -&gt; 6,377,213/e 0.8939 in eight frames).
        /// Showing that conic is the burn-seam churn the branch exists to prevent, so the darkness
        /// is the correct render.</para>
        /// <para>Either way the toggle pair is two correct transitions, exactly like the
        /// <paramref name="bodyChanged"/> seam. Under a 100x-1000x rails ramp a whole recorded
        /// ascent / burn leg replays in a handful of frames, compressing those two transitions
        /// below <see cref="LineBlinkFrameWindow"/> where the pid-only truth read cannot tell them
        /// from a flicker (V1-REPLAY-LINE-BLINK).</para>
        ///
        /// <para>This guard SHARPENS the detector rather than weakening it, and the coverage input
        /// is PAINT, never the Director's classification. An UNPAINTED dark frame - the proto line
        /// hidden while the polyline committed nothing at all for the ghost - still raises, and that
        /// is the only shape in which the map actually goes dark. The paint signal is DECIDE-TIME,
        /// not strictly paint-time (see <c>GhostMapPresence.paintedRecordingIdsThisFrame</c> for
        /// exactly what it does and does not promise); it is no weaker than the ownership publish it
        /// sits beside, which is decide-time in the same walk. Reading OWNERSHIP
        /// (<c>drewNonOrbitalLegRecordings</c>, "is the HEAD inside a drawn CURRENT leg") for this
        /// was the first cut and it over-raised: run <c>2026-08-01_1551</c> raised on a window whose
        /// bracketing <c>onPreCull</c> draws both read <c>totalLegsDrawn=4 runLegs=4/4 arcsDrawn=2</c>,
        /// i.e. shape (2) with nothing dark. Ownership is still the right question for HIDING the
        /// conic and is unchanged; it is just the wrong question for "did the map go dark".
        /// Defaults false so every existing call site is byte-identical.</para>
        ///
        /// <para><paramref name="tracedPathHandoffExempt"/> suppresses the blink when the DARK half of
        /// the pair was the Director's designed StockConic -&gt; TracedPath descent handoff
        /// (V15M-LINEBLINK-IS-TRACEDPATH-HANDOFF-CADENCE). Distinct from
        /// <paramref name="offWindowCovered"/>, which needs a FINISHED dark window and therefore only
        /// exists on the re-activation edge: this handoff is caught on the DARK edge, and in the
        /// map-CLOSED flight lane where it was measured the polyline's ownership/paint surface never ran
        /// at all, so no coverage bit exists on either edge. See
        /// <see cref="ResolveTracedPathHandoffExempt"/> for the conjuncts, and note that the exemption
        /// is NOT a widened window: the OFF edge's own branch condition
        /// (<c>IsTracedPathOwnedThisFrame</c>) IS the measurement, the lit half must still be a proven
        /// <see cref="LineToggleVerdict.InsideWindowOn"/>, and the lane where the selector carries it
        /// alone rests on a POSITIVELY measured closed map, never on the mere absence of a publish.
        /// Defaults false so every existing call site is byte-identical.</para>
        /// </summary>
        internal static bool IsLineBlink(
            bool toggled,
            bool hasLastToggleFrame,
            int lastToggleFrame,
            int currentFrame,
            bool bodyChanged = false,
            bool offWindowCovered = false,
            bool windowTransitionExempt = false,
            bool tracedPathHandoffExempt = false,
            bool tracedPathReturnExempt = false)
        {
            if (!toggled)
                return false;
            if (!hasLastToggleFrame)
                return false;
            // A toggle pair that crosses a reference-body / segment boundary is two
            // legitimate transitions at a real geometry seam, not a flicker.
            if (bodyChanged)
                return false;
            // The dark window between the two toggles had an actual polyline line painted on every
            // frame: a by-design ownership handoff or inter-leg stretch, not a flicker. Nothing went
            // dark.
            if (offWindowCovered)
                return false;
            // BOTH halves of this toggle pair are proven: the dark half left the recording's
            // rendered body-frame window, and the lit half sits on a clock the recording covers.
            // That is one legitimate transition out and one back, not a flicker. See
            // ResolveWindowTransitionExempt - in particular why one half is never enough.
            if (windowTransitionExempt)
                return false;
            // The dark half was the Director's DESIGNED StockConic -> TracedPath descent handoff, and
            // the lit half was a proven inside-window ON. A permanent ownership handoff is one correct
            // transition, not a flicker out and back. See ResolveTracedPathHandoffExempt - in particular
            // why the map-OPEN case must also prove the polyline actually covered the ghost.
            if (tracedPathHandoffExempt)
                return false;
            // The other edge of that handoff: the clock passed the whole traced leg with the map closed, and
            // the line is back on the NEXT conic. See ResolveTracedPathReturnExempt.
            if (tracedPathReturnExempt)
                return false;
            int sinceLast = currentFrame - lastToggleFrame;
            return sinceLast >= 0 && sinceLast <= LineBlinkFrameWindow;
        }

        /// <summary>
        /// How a line decision measured the drive clock against the recording's RENDERED body-frame
        /// window. Stamped by <c>GhostOrbitLinePatch</c> only where the branch condition IS that
        /// measurement; <see cref="Unknown"/> is the FAIL-CLOSED default that every other decision
        /// keeps, and it never earns a line-blink exemption on either edge.
        /// </summary>
        internal enum RenderWindowCoverage
        {
            /// <summary>The decision site did not measure the clock against the rendered window.
            /// Covers every branch that hides or shows the line for some OTHER reason, and every
            /// frame on which our Postfix did not run at all.</summary>
            Unknown = 0,
            /// <summary>The site VERIFIED the clock sits inside covered, renderable bounds
            /// (<c>director-stockconic-visible</c>, <c>visible-body-frame</c>).</summary>
            Inside,
            /// <summary>The site MEASURED the clock outside the rendered window - <c>currentUT &gt;
            /// endUT</c> / <c>currentUT &lt; startUT</c> (<c>past-body-frame-end</c>,
            /// <c>before-body-frame-start</c>, and the <c>parking-conic-loiter-hold</c> that holds the
            /// line LIT out there).</summary>
            Outside,
        }

        /// <summary>What one <c>line.active</c> toggle was, for line-blink purposes. Only the two
        /// NAMED verdicts can participate in a window-transition exemption; <see cref="Other"/> is the
        /// fail-closed bucket and always raises.</summary>
        internal enum LineToggleVerdict
        {
            /// <summary>Anything not provably one of the two below: a decision made for another
            /// reason, a lit edge OUTSIDE the window (<c>parking-conic-loiter-hold</c>,
            /// <c>terminal-visible</c>), a frame with no fresh decision, a decision that disagrees
            /// with the truth read, or a degenerate line read.</summary>
            Other = 0,
            /// <summary>The line went DARK because the clock left the rendered window.</summary>
            WindowExitOff,
            /// <summary>The line came back LIT onto a clock the recording COVERS.</summary>
            InsideWindowOn,
        }

        /// <summary>
        /// PURE: classify ONE <c>line.active</c> toggle. This is the positive discriminator behind the
        /// line-blink window-transition exemption, and it is FAIL-CLOSED on every conjunct - anything
        /// unproven lands in <see cref="LineToggleVerdict.Other"/>, which never exempts.
        ///
        /// <para>(1) No fresh intent =&gt; <c>Other</c>. <c>GhostOrbitLinePatch</c>'s Postfix must have
        /// actually DECIDED this frame (<see cref="IntentFreshnessFrames"/> = same frame only). Frames
        /// where it does not run are real - the <c>line == null</c> early return, the
        /// <c>vessel == null</c> / non-ghost returns, and KSP simply skipping
        /// <c>OrbitRendererBase.LateUpdate</c> - so a line lit or darkened behind our back carries no
        /// measurement and earns nothing.</para>
        /// <para>(2) The truth read must be DEFINITIVE. A degenerate read ("(line-null)" /
        /// "(no-renderer)" / "(read-err:...)") means we do not know what the line did, which is never
        /// evidence of a legitimate transition - the same rule the <c>offWindowCovered</c> accounting
        /// applies.</para>
        /// <para>(3) The decision and the truth must AGREE on lit-vs-dark. A decision of ON against a
        /// truth of OFF is the <c>decision-vs-truth</c> anomaly's business and must not be laundered
        /// into an exemption here.</para>
        /// <para>(4) The coverage must be the MEASURED one for that direction:
        /// <see cref="RenderWindowCoverage.Outside"/> for a dark toggle,
        /// <see cref="RenderWindowCoverage.Inside"/> for a lit one. Both are stamped only where the
        /// branch condition IS the measurement. <c>Inside</c> is deliberately POSITIVE rather than
        /// "not Outside": <c>terminal-visible</c> is a LIT decision whose own comment says the proto is
        /// parked "past the recorded window" and which stamps nothing, so a not-Outside test would read
        /// it as covered. It is not, and it lands in <c>Other</c>.</para>
        /// </summary>
        internal static LineToggleVerdict ClassifyLineToggle(
            bool lineDefinitivelyOff,
            bool lineDefinitivelyLit,
            bool hasFreshIntent,
            bool intentLineActive,
            RenderWindowCoverage intentWindowCoverage)
        {
            if (!hasFreshIntent)
                return LineToggleVerdict.Other;
            if (lineDefinitivelyOff && !intentLineActive
                && intentWindowCoverage == RenderWindowCoverage.Outside)
                return LineToggleVerdict.WindowExitOff;
            if (lineDefinitivelyLit && intentLineActive
                && intentWindowCoverage == RenderWindowCoverage.Inside)
                return LineToggleVerdict.InsideWindowOn;
            return LineToggleVerdict.Other;
        }

        /// <summary>
        /// PURE: is this toggle pair a LEGITIMATE WINDOW TRANSITION rather than a flicker? Feeds
        /// <see cref="IsLineBlink"/>'s <c>windowTransitionExempt</c> guard.
        ///
        /// <para>A pair is exempt IFF <b>both halves are proven</b>: the dark half left the rendered
        /// window, AND the lit half sits on a clock the recording covers. The detector catches a pair
        /// from whichever edge came last, so the caller passes this frame's verdict plus the verdict it
        /// STAMPED at the previous toggle, and the rule reads the same in both directions:</para>
        /// <para>- LIT edge: this frame must be <c>InsideWindowOn</c> and the prior toggle
        /// <c>WindowExitOff</c>. Three of the four archived raises land here.</para>
        /// <para>- DARK edge: this frame must be <c>WindowExitOff</c> and the prior toggle
        /// <c>InsideWindowOn</c>. The two V8 straddles land here.</para>
        ///
        /// <para><b>BOTH HALVES, because judging from one is how a real blink gets swallowed - in
        /// EITHER direction.</b> The first cut asked only about the dark half, and
        /// <c>parking-conic-loiter-hold</c> defeats that: it is the one decision that holds the line
        /// LIT while the clock is outside the window, and it sits in the same
        /// <c>pastEnd || beforeStart</c> block as the window-exit OFF. Two sequences follow, one per
        /// edge, and both are REAL on-screen artefacts with nothing inside the window:</para>
        /// <para>- <c>past-body-frame-end</c> (dark) -&gt; <c>parking-conic-loiter-hold</c> (lit): a
        /// conic flashing ON in the dark region. The LIT edge declines because the hold stamps
        /// <c>Outside</c>, not <c>Inside</c>.</para>
        /// <para>- ... hold (lit) -&gt; hold disarms -&gt; <c>past-body-frame-end</c> (dark): the same
        /// flash going OUT one frame later. The DARK edge declines because the prior toggle was
        /// <c>Other</c>, not <c>InsideWindowOn</c>. Under a dark-half-only rule that pair was
        /// suppressed while its partner had already aged out of the frame window, so the whole flash
        /// raised NOTHING - gating exactly the direction <c>MapRenderProbe</c>'s emit comment calls
        /// "deliberately ungated".</para>
        ///
        /// <para>No prior toggle = no exemption. The caller stamps a verdict at EVERY toggle, so a
        /// missing entry means the pid's first toggle, which <see cref="IsLineBlink"/> already declines
        /// to report.</para>
        /// </summary>
        internal static bool ResolveWindowTransitionExempt(
            bool lineIsLit,
            LineToggleVerdict currentToggle,
            bool hasPriorToggle,
            LineToggleVerdict priorToggle)
        {
            if (!hasPriorToggle)
                return false;
            if (lineIsLit)
                return currentToggle == LineToggleVerdict.InsideWindowOn
                    && priorToggle == LineToggleVerdict.WindowExitOff;
            return currentToggle == LineToggleVerdict.WindowExitOff
                && priorToggle == LineToggleVerdict.InsideWindowOn;
        }

        /// <summary>
        /// What DESIGNED render handoff, if any, a line decision was. Like
        /// <see cref="RenderWindowCoverage"/> this is stamped ONLY where the branch condition IS the
        /// measurement, and <see cref="None"/> is the FAIL-CLOSED default every other decision keeps.
        /// Deliberately an ENUM rather than a bool for the same reason coverage is: an enum-valued stamp
        /// must be SPELLED at every call site, so counting the spellings is a source gate a stray
        /// trailing positional <c>true</c> cannot slip past
        /// (<c>LineBlinkWindowExitExemptionTests</c>).
        /// </summary>
        internal enum LineHandoffKind
        {
            /// <summary>Not a designed handoff, or the site did not measure one. Every decision except
            /// the single stamp site below, and every frame our Postfix did not run.</summary>
            None = 0,
            /// <summary>The Director's spine says a non-orbital (TracedPath) leg OWNS this pid this
            /// frame, so the proto conic must hand off to it. Stamped at EXACTLY one site: the
            /// <c>director-traced-path-suppress</c> branch in <c>GhostOrbitLinePatch</c>, whose branch
            /// condition IS <c>ShadowRenderDriver.IsTracedPathOwnedThisFrame</c>.</summary>
            TracedPathOwned,
        }

        /// <summary>PURE: the clock at which the line went dark for a TracedPath leg, to be stamped at that
        /// toggle; NaN for every other toggle. Proven the way <see cref="ResolveTracedPathHandoffExempt"/>
        /// proves it: definitively dark, a fresh decision that agrees, and the handoff stamp.</summary>
        internal static double TracedPathDarkUT(
            bool lineDefinitivelyOff, bool hasFreshIntent, in LineRenderIntent intent, double currentUT)
            => lineDefinitivelyOff && hasFreshIntent && !intent.LineActive
                && intent.Handoff == LineHandoffKind.TracedPathOwned ? currentUT : double.NaN;

        /// <summary>
        /// PURE: is this LIT toggle the return from a TracedPath leg that the clock has PASSED, rather than a
        /// flicker? The mirror of <see cref="ResolveTracedPathHandoffExempt"/> on the other edge: under high
        /// warp a leg shorter than one frame is entered and left on consecutive frames (measured: a leg of
        /// 26 s, 40 s a frame, todo LINE-BLINK-ON-A-LEG-SHORTER-THAN-A-FRAME).
        ///
        /// <para>Fail-closed on every conjunct: the line is lit on a clock its bounds cover
        /// (<see cref="LineToggleVerdict.InsideWindowOn"/>); it went dark for a TracedPath leg
        /// (<paramref name="darkUT"/>, NaN otherwise); the conic it is lit on BEGINS after that clock, so it is
        /// the next one - a line that goes out and comes back on ONE conic is a flicker and raises; and the
        /// map was closed on every frame in between. With the map open the question is whether the polyline
        /// painted the leg, which <c>offWindowCovered</c> answers.</para>
        /// </summary>
        internal static bool ResolveTracedPathReturnExempt(
            LineToggleVerdict currentToggle, double darkUT, double litFromUT, bool mapClosedSinceDark)
            => currentToggle == LineToggleVerdict.InsideWindowOn && litFromUT > darkUT && mapClosedSinceDark;

        /// <summary>
        /// PURE: was this DARK toggle the Director's DESIGNED StockConic -&gt; TracedPath descent
        /// handoff rather than a flicker? Feeds <see cref="IsLineBlink"/>'s
        /// <c>tracedPathHandoffExempt</c> guard. V15M-LINEBLINK-IS-TRACEDPATH-HANDOFF-CADENCE.
        ///
        /// <para>THE SHAPE (measured identically nine days and two codebases apart - recId
        /// <c>77f724bb</c>, <c>currentUT=16656457.000</c>, runs <c>2026-08-19_1810</c> and
        /// <c>2026-08-28_1703</c>): after a loop rollover the proto re-resolves onto the recording's
        /// ~170 s terminal Gilly orbital window and lights <c>director-stockconic-visible</c> (a proven
        /// <see cref="LineToggleVerdict.InsideWindowOn"/>). A few ~130 s warp frames later the drive
        /// clock crosses into the TracedPath descent leg, <c>IsTracedPathOwnedThisFrame</c> flips true,
        /// and the Postfix kills the line with <c>director-traced-path-suppress</c>. The proto never
        /// relights - it retires. A PERMANENT designed handoff; only the frame cadence (5 and 8 frames
        /// there, 10 - just outside <see cref="LineBlinkFrameWindow"/> - for the first incarnation of
        /// each run) decides whether the detector calls it a blink.</para>
        ///
        /// <para>WHY NO EXISTING EXEMPTION REACHES IT: <c>bodyChanged</c> is false (Gilly-&gt;Gilly);
        /// <c>windowTransitionExempt</c> needs an <see cref="RenderWindowCoverage.Outside"/> stamp the
        /// suppress site never writes (it is not one of the four measuring sites, and must not become
        /// one - it hides the line for a DIFFERENT reason than a clock leaving the window); and
        /// <c>offWindowCovered</c> is structurally false, because the polyline's ownership / paint
        /// publish sits past <c>MapView.MapIsEnabled</c> in the Driver's LateUpdate and V15M is a
        /// map-CLOSED flight lane, so no coverage bit exists at all.</para>
        ///
        /// <para>FAIL-CLOSED ON EVERY CONJUNCT, and the last one is the anti-masking rule:</para>
        /// <para>(1) This frame must be the DARK edge, DEFINITIVELY (a degenerate read is never
        /// evidence).</para>
        /// <para>(2) Our Postfix must have DECIDED this frame, and its decision must AGREE with the
        /// truth read (an ON decision against a dark truth is the <c>decision-vs-truth</c> anomaly's
        /// business and must not be laundered into an exemption).</para>
        /// <para>(3) The decision's handoff stamp must be
        /// <see cref="LineHandoffKind.TracedPathOwned"/> - the positive fact, written only where the
        /// branch condition is the measurement.</para>
        /// <para>(4) The LIT half must be a proven <see cref="LineToggleVerdict.InsideWindowOn"/>, the
        /// same both-halves discipline <see cref="ResolveWindowTransitionExempt"/> enforces. A handoff
        /// that follows an unproven lit edge (<c>parking-conic-loiter-hold</c>, <c>terminal-visible</c>,
        /// a line lit behind our back) still raises.</para>
        /// <para>(5) <b>THE CONJUNCTION.</b> When the ownership/paint PUBLISH SURFACE RAN this frame
        /// (<paramref name="publishSurfaceRan"/> - the polyline Driver's decide walk reached its
        /// epilogue), the polyline must ALSO actually have covered this ghost
        /// (<paramref name="polylineCovered"/> = painted or owned). Without that conjunct the selector
        /// alone would exempt a map-OPEN handoff in which TracedPath claims ownership and then never
        /// draws - a genuinely dark map, and exactly the defect this detector exists to catch.</para>
        /// <para>(6) <b>THE ALONE-LANE IS A POSITIVE FACT, NOT AN ABSENCE.</b> When the publish surface
        /// did NOT run, the selector may carry the exemption alone ONLY on a PROVEN-CLOSED map
        /// (<paramref name="mapWasOpen"/> false). <c>publishSurfaceRan == false</c> is a NEGATIVE fact
        /// and is strictly BROADER than "the map is closed": the Driver's walk also fails to reach its
        /// epilogue on the controller-not-yet-awake defers (TRACKSTATION / FLIGHT, both reachable with
        /// <c>MapView.MapIsEnabled</c> TRUE), on any exception escaping the walk body between the gates
        /// and the epilogue, and when no Driver exists at all. In every one of those the map can be OPEN
        /// with nothing drawn - a genuinely dark handoff - so resting the alone-lane on the absence
        /// would exempt exactly what this detector is for. The map-closed reading is what makes the
        /// alone-lane sound in the first place (<c>ownership-publish-surface-never-ran</c>: no line on
        /// screen for anyone to see blink), so it is measured POSITIVELY by the caller rather than
        /// inferred from the publish bit.</para>
        /// </summary>
        internal static bool ResolveTracedPathHandoffExempt(
            bool lineDefinitivelyOff,
            bool hasFreshIntent,
            bool intentLineActive,
            LineHandoffKind intentHandoff,
            bool hasPriorToggle,
            LineToggleVerdict priorToggle,
            bool publishSurfaceRan,
            bool polylineCovered,
            bool mapWasOpen)
        {
            // (1) DARK edge only, and definitively so.
            if (!lineDefinitivelyOff)
                return false;
            // (2) A fresh decision that AGREES with the truth read.
            if (!hasFreshIntent || intentLineActive)
                return false;
            // (3) The positive fact: the Director's spine owns this pid's leg this frame.
            if (intentHandoff != LineHandoffKind.TracedPathOwned)
                return false;
            // (4) The lit half must be proven inside the rendered window.
            if (!hasPriorToggle || priorToggle != LineToggleVerdict.InsideWindowOn)
                return false;
            // (5) The publish surface RAN: the polyline must actually have covered the ghost, or this is
            // a real dark handoff and must raise.
            if (publishSurfaceRan)
                return polylineCovered;
            // (6) The surface did NOT run. That is an ABSENCE, not a proof of "nothing on screen" - the
            // controller defers, an escaping exception and a missing Driver all land here with the map
            // possibly OPEN. Only a POSITIVELY measured closed map earns the selector-alone lane.
            return !mapWasOpen;
        }

        /// <summary>
        /// PURE per-frame accounting step for the proto-orbit-line DARK WINDOW that feeds
        /// <see cref="IsLineBlink"/>'s <c>offWindowCovered</c> guard. Given this frame's line
        /// state (<paramref name="lineIsOff"/>), the previous sample's
        /// (<paramref name="lineWasOff"/>), whether the trajectory polyline actually PAINTED any
        /// line for this recording this frame (<paramref name="polylinePainted"/>), and the
        /// window's verdict so far (<paramref name="wasUncovered"/>), returns the verdict after
        /// this frame: true once ANY frame of the current dark window had nothing painted.
        ///
        /// <para>Three rules. (1) While the line is LIT there is no window to account, so the
        /// prior verdict is passed through untouched for the re-activation edge to read. (2) A dark
        /// frame whose predecessor was LIT STARTS a fresh window - this rule alone is what stops the
        /// previous window's verdict leaking forward, so no separate clear is needed after the edge.
        /// (3) A dark frame with nothing painted poisons the window permanently: one unpainted frame
        /// is one dark frame, and no amount of later painting un-darkens it. Unity-free, so the whole
        /// dark-vs-not decision is unit-testable without a live KSP.</para>
        ///
        /// <para>The caller decides what counts as dark and as painted. It keys the window on LIT
        /// (anything not definitively lit extends it) and never passes
        /// <paramref name="polylinePainted"/> true on a DEGENERATE line read, so a transient
        /// renderer read can neither end a window nor be mistaken for coverage.</para>
        /// </summary>
        internal static bool NextOffWindowUncovered(
            bool lineIsOff, bool lineWasOff, bool polylinePainted, bool wasUncovered)
        {
            // Line lit: no window is accumulating. Hold the just-ended window's verdict for the
            // off->on edge to consume.
            if (!lineIsOff)
                return wasUncovered;
            // A dark frame following a lit one opens a NEW window; anything older is irrelevant.
            bool carried = lineWasOff && wasUncovered;
            return carried || !polylinePainted;
        }

        /// <summary>
        /// Pure <c>icon-off-orbit</c> anomaly predicate (Tier C). Returns true when
        /// the angle between the proto icon's body-relative position and the orbit's
        /// own predicted body-relative position (computed by the caller at the icon's
        /// drive clock <c>effUT = liveUT - loopShift</c>) exceeds
        /// <paramref name="minAngleDeg"/>. The icon and its orbit line share one
        /// <c>OrbitDriver.orbit</c>, so on a correctly placed ghost this angle is ~0;
        /// a large value is the icon sitting off its own drawn line (the looped /
        /// re-aimed rotation defect). A static offset produces no per-frame delta and
        /// keeps <c>line.active</c> true, so neither <see cref="IsIconJump"/> nor
        /// <see cref="IsLineBlink"/> can see it - this predicate is the dedicated
        /// signal. NaN / Infinity (degenerate orbit) returns false.
        /// </summary>
        internal static bool IsIconOffOrbit(double angleDeg, double minAngleDeg)
        {
            if (double.IsNaN(angleDeg) || double.IsInfinity(angleDeg))
                return false;
            return angleDeg > minAngleDeg;
        }

        /// <summary>
        /// Pure: an UPPER BOUND on a Keplerian orbit's speed = the periapsis speed
        /// <c>vp = sqrt(mu * (1 + e) / (a * (1 - e)))</c>. Holds for both elliptical
        /// (0 &lt;= e &lt; 1, a &gt; 0) and hyperbolic (e &gt; 1, a &lt; 0, so
        /// <c>a*(1-e)</c> is positive) orbits. The icon-jump caller multiplies this by
        /// the ACTUAL per-frame UT advance to get the maximum arc the proto could have
        /// traversed; the per-frame chord (the measured <c>dPos</c>) can never exceed
        /// <c>vp * deltaUT</c>, so a threshold built on it never false-fires on real
        /// orbital motion at any warp, while a genuine reseed / teleport (motion OFF the
        /// orbit) still exceeds it. This replaces the old
        /// <c>instantaneousSpeed * Time.unscaledDeltaTime * TimeWarp.CurrentRate</c>
        /// estimate, which under-counted the real on-rails warp UT step by ~20x at high
        /// warp and over-counted speed variation on eccentric orbits, producing false
        /// icon-teleports on short-period / eccentric orbits. Falls back to the
        /// instantaneous <paramref name="instantaneousSpeedMeters"/> when the periapsis
        /// form is degenerate (parabolic e==1, non-finite elements, or a*(1-e) &lt;= 0),
        /// so a degenerate orbit is no worse than the pre-fix instantaneous reading.
        /// </summary>
        internal static double ComputeMaxOrbitalSpeedMeters(
            double semiMajorAxis, double eccentricity, double gravParameter,
            double instantaneousSpeedMeters)
        {
            double denom = semiMajorAxis * (1.0 - eccentricity);
            if (!double.IsNaN(denom) && !double.IsInfinity(denom) && denom > 0.0
                && !double.IsNaN(eccentricity) && eccentricity >= 0.0
                && !double.IsNaN(gravParameter) && !double.IsInfinity(gravParameter)
                && gravParameter > 0.0)
            {
                double vpSquared = gravParameter * (1.0 + eccentricity) / denom;
                if (!double.IsNaN(vpSquared) && !double.IsInfinity(vpSquared) && vpSquared >= 0.0)
                    return Math.Sqrt(vpSquared);
            }
            // Degenerate orbit: fall back to the magnitude of the instantaneous speed
            // (the pre-fix estimate's speed term), still combined with the real deltaUT
            // by the caller.
            double s = Math.Abs(instantaneousSpeedMeters);
            return (double.IsNaN(s) || double.IsInfinity(s)) ? 0.0 : s;
        }

        /// <summary>
        /// Pure: resolve the UT at which the <c>icon-off-orbit</c> probe should evaluate the
        /// reference conic for a ghost. When the icon-drive recorded the exact UT it propagated the
        /// icon at this frame (<paramref name="hasDrivenUT"/> from
        /// <see cref="GhostMapPresence.TryGetFreshIconDrivePropagateUT"/>), use that drive truth so
        /// the reference conic matches where the icon was ACTUALLY placed - the drive and the probe
        /// can no longer disagree within a frame (the transient creation / reseed false-positive
        /// facet). Otherwise fall back to the legacy derivation: the director-drive bakes the loop
        /// shift into the orbit epoch and resolves the icon at the live clock (shift 0), while the
        /// legacy raw-epoch path drives at <c>effUT = liveUT - loopShift</c>.
        /// </summary>
        internal static double ResolveIconReferenceUT(
            bool hasDrivenUT, double drivenUT,
            double currentUT, bool directorDriveActive, double loopShift)
        {
            if (hasDrivenUT)
                return drivenUT;
            return currentUT - (directorDriveActive ? 0.0 : loopShift);
        }

        /// <summary>
        /// Pure gate predicate, shaped like
        /// <see cref="GhostRenderTrace.EvaluateGateForTesting"/>. Decides
        /// whether a frame emits and whether the line is important (routed to
        /// <see cref="ParsekLog.Info"/>). Reason strings:
        /// <c>force</c> / <c>important</c> / <c>initial-window</c> /
        /// <c>window</c> / <c>closed</c>.
        ///
        /// <para>Second-cut scaffolding: the MVP emit paths
        /// (<see cref="EmitStructural"/> / <see cref="EmitOnChange"/> /
        /// <see cref="EmitWindowSnapshot"/> / <see cref="EmitAnomaly"/>) do their
        /// own gating, so this predicate is currently exercised only by tests; it
        /// lands in production with the decision-layer / reconciliation second
        /// cut. Same for the <c>FormatVector3</c> / <c>Bool</c> formatters below.</para>
        /// </summary>
        internal static GateDecision EvaluateGate(
            double currentUT,
            double firstSeenUT,
            bool firstSeen,
            bool important,
            bool force,
            bool windowOpen)
        {
            if (force)
                return Decision(true, true, "force");
            if (important)
                return Decision(true, true, "important");
            if (firstSeen || currentUT - firstSeenUT <= InitialWindowSeconds)
                return Decision(true, false, "initial-window");
            if (windowOpen)
                return Decision(true, false, "window");
            return Decision(false, false, "closed");
        }

        /// <summary>
        /// Builds a single <c>phase= surface= ... key=value</c> trace line and
        /// routes important lines to <see cref="ParsekLog.Info"/> and the rest
        /// to <see cref="ParsekLog.Verbose"/> under the single subsystem tag
        /// <c>MapRenderTrace</c>.
        /// </summary>
        internal static void EmitRaw(
            bool important,
            string phase,
            RenderSurface surface,
            string pidKey,
            double currentUT,
            double effUT,
            string details,
            string recId = null)
        {
            if (!IsEnabled)
                return;

            string message = BuildPrefix(phase, surface, pidKey, currentUT, effUT, CurrentFrameCount(), recId)
                + (string.IsNullOrEmpty(details) ? string.Empty : " " + details);
            if (important)
                ParsekLog.Info(Tag, message);
            else
                ParsekLog.Verbose(Tag, message);
        }

        /// <summary>
        /// Tier-B change-based truth emit: one <c>phase= surface= ...</c> Verbose
        /// line for a field whose value just changed for <paramref name="pidKey"/>.
        ///
        /// <para>Change detection is owned by the CALLER (<see cref="MapRenderProbe"/>
        /// tracks each field's previous value per pid locally and only calls this
        /// when the field actually changed, and clears that per-pid state on scene
        /// switch). This deliberately routes straight to <see cref="EmitRaw"/>
        /// (Verbose) and does NOT re-gate through
        /// <see cref="ParsekLog.VerboseOnChange"/>: that second on-change layer
        /// keyed an identity dict that is not cleared on scene transition, so on a
        /// tracking-station &lt;-&gt; flight re-entry it suppressed the first
        /// post-switch transition (persistentId is craft-baked, so the pre- and
        /// post-switch values usually match). The probe's local dict, cleared on
        /// scene switch, is the single source of on-change truth. <see cref="EmitRaw"/>
        /// early-returns when disabled.</para>
        /// </summary>
        internal static void EmitOnChange(
            string phase,
            RenderSurface surface,
            string pidKey,
            double currentUT,
            double effUT,
            string details,
            string recId = null)
        {
            EmitRaw(false, phase, surface, pidKey, currentUT, effUT, details, recId);
        }

        /// <summary>
        /// In-window full per-frame snapshot (Tier-B detail). Emits one ungated
        /// (by on-change) Verbose <c>phase=Snapshot</c> line carrying the caller's
        /// full current truth, but ONLY while a detailed window is open for the
        /// pid (a window is opened by a structural event or an anomaly). Outside a
        /// window this is a no-op, so steady state is not spammed; inside a window
        /// the surrounding frames capture continuous motion, not just transitions
        /// (the design doc's "full per-frame snapshot line" promise). Gated by
        /// <see cref="IsEnabled"/>. Callers should still guard the
        /// <paramref name="details"/> string build with
        /// <see cref="IsDetailedWindowOpen"/> so a closed-window frame pays no
        /// formatting cost.
        /// </summary>
        internal static void EmitWindowSnapshot(
            RenderSurface surface,
            string pidKey,
            double currentUT,
            double effUT,
            string details,
            string recId = null)
        {
            if (!IsEnabled)
                return;
            if (!IsDetailedWindowOpen(pidKey, currentUT))
                return;
            EmitRaw(false, "Snapshot", surface, pidKey, currentUT, effUT, details, recId);
        }

        /// <summary>
        /// Tier-A structural-event emit (always emitted when enabled; routed to
        /// <see cref="ParsekLog.Info"/> as important). Opens a detailed window of
        /// <paramref name="windowSeconds"/> for the pid so the surrounding frames
        /// get full per-frame detail, then emits one
        /// <c>phase=&lt;phase&gt; surface= ... &lt;details&gt;</c> line. Early-returns
        /// when disabled so call sites pass only values already in scope and never
        /// pay a formatting cost in normal play (mirrors the
        /// <see cref="GhostRenderTrace"/> emitters). <paramref name="details"/> is
        /// pre-built by the caller (e.g. via <see cref="BuildLifecycleDetails"/>).
        /// </summary>
        internal static void EmitStructural(
            string phase,
            RenderSurface surface,
            string pidKey,
            double currentUT,
            double effUT,
            double windowSeconds,
            string details,
            string recId = null)
        {
            if (!IsEnabled)
                return;

            if (windowSeconds > 0.0)
                OpenDetailedWindow(pidKey, currentUT, windowSeconds, phase);

            EmitRaw(true, phase, surface, pidKey, currentUT, effUT, details, recId);
        }

        /// <summary>
        /// Pure builder for the <c>vessel= body= scene=</c>[+ world position] detail
        /// tail of a Tier-A lifecycle line (<c>GhostCreated</c> / <c>GhostDestroyed</c>).
        /// Kept pure (no Unity reads) so the structural-event detail schema is
        /// unit-testable. <paramref name="worldPos"/> is omitted when null (the
        /// destroy path may have no last-known world position).
        /// </summary>
        internal static string BuildLifecycleDetails(
            string vesselName,
            string bodyName,
            string scene,
            Vector3d? worldPos,
            string reason)
        {
            string s = "vessel=" + Token(vesselName)
                + " body=" + Token(bodyName)
                + " scene=" + Token(scene);
            if (worldPos.HasValue)
                s += " worldPos=" + FormatVector3d(worldPos.Value);
            if (!string.IsNullOrEmpty(reason))
                s += " reason=" + Token(reason);
            return s;
        }

        /// <summary>
        /// Pure builder for the <c>worldPos= body= sma= ecc=</c> detail tail of the
        /// Tier-A <c>FirstPosition</c> line (the probe-derived MVP variant: the
        /// ghost's first end-of-frame truth read for a pid). Kept pure so the
        /// schema is unit-testable.
        /// </summary>
        internal static string BuildFirstPositionDetails(
            Vector3d worldPos,
            string bodyName,
            double sma,
            double ecc,
            string reason)
        {
            string s = "worldPos=" + FormatVector3d(worldPos)
                + " body=" + Token(bodyName)
                + " sma=" + FormatDouble(sma, "F0")
                + " ecc=" + FormatDouble(ecc, "F4");
            if (!string.IsNullOrEmpty(reason))
                s += " reason=" + Token(reason);
            return s;
        }

        /// <summary>
        /// Tier-C anomaly emit: routes an important <c>phase=Anomaly</c> line
        /// (carrying <c>reason=</c> + caller details) to
        /// <see cref="ParsekLog.Info"/> via <see cref="EmitRaw"/> and opens an
        /// anomaly detailed window for the pid so the surrounding frames capture
        /// full detail. The caller (the probe) soft-rate-limits per pid+reason
        /// so a runaway hyperbola fling cannot flood the log. Gated by
        /// <see cref="IsEnabled"/>.
        /// </summary>
        internal static void EmitAnomaly(
            RenderSurface surface,
            string pidKey,
            double currentUT,
            double effUT,
            string reason,
            string details,
            string recId = null)
        {
            // M-A7 render-composition ANOMALY ECHO, deliberately ABOVE the tracing gate so the echo
            // survives a tracing-off manifest lane (most RAISE sites are themselves tracing-gated,
            // which is fine - the echo is best-effort and the manifest header records the tracing
            // state). Raises are rare and onset-gated, so the cost is negligible; the recorder's own
            // IsEnabled check makes it an instant no-op when the manifest env gate is unarmed.
            Parsek.MapRender.RenderCompositionRecorder.NoteAnomalyRaise(
                pidKey, reason, currentUT, effUT, recId);

            if (!IsEnabled)
                return;

            OpenDetailedWindow(pidKey, currentUT, AnomalyWindowSeconds, reason);

            string combined = "reason=" + Token(reason)
                + (string.IsNullOrEmpty(details) ? string.Empty : " " + details);
            EmitRaw(true, "Anomaly", surface, pidKey, currentUT, effUT, combined, recId);
        }

        // ---- Cutover-hardening Tier-C anomaly raises (clock-not-ready / retire-not-held /
        //      anchor-resolve-fail) ----
        //
        // Each is a thin, tracing-gated, once-per-event wrapper over EmitAnomaly so the call site at the
        // real decision point passes only values already in scope and never pays a formatting cost in
        // normal play (the IsEnabled guard short-circuits before any work). They reuse the existing
        // AnomalyClockNotReady / AnomalyRetireNotHeld / AnomalyAnchorResolveFail reason tokens, so one grep
        // (reason=clock-not-ready | retire-not-held | anchor-resolve-fail) lights up each lens.

        /// <summary>
        /// PURE <c>retire-not-held</c> predicate (Tier C): true when a member's resolved sample is
        /// OUTSIDE its window (it should RETIRE this frame) yet the prior intent was VISIBLE and the
        /// director HELD it (kept it visible) instead — the inverse of the held-across-gap contract
        /// (design §6.4 / §10.7). An interior-gap hold is legitimate (brief off-camera flexible-SOI seam),
        /// so this is scoped to the OutsideWindow case only: a terminal / past-end / pre-launch member that
        /// is still being shown. Pure (no Unity / no global state) so it is directly unit-testable.
        /// </summary>
        internal static bool IsRetireNotHeld(
            bool sampleOutsideWindow, bool priorVisible, bool resolvedVisible)
        {
            return sampleOutsideWindow && priorVisible && resolvedVisible;
        }

        /// <summary>
        /// Raise the Tier-C <c>clock-not-ready</c> anomaly: the MAP render spine was reached at a
        /// non-positive live UT (cold-load Planetarium UT=0 / pre-time-init — design §11.2), so the spine
        /// DEFERS (renders nothing) rather than sampling the span clock at UT&lt;=0 and placing a degenerate
        /// ghost. Gated by <see cref="IsEnabled"/> (free in normal play) and deduped once-per-event via
        /// <see cref="ShouldEmitCutoverAnomalyOnChange"/> (keyed on the whole-frame defer, not per ghost,
        /// so one cold-load defer burst emits one line). Surface = ProtoOrbitLine (the spine ultimately
        /// drives the proto icon/line). This is OBSERVABILITY for the flag-ON defer; it never changes the
        /// flag-OFF path.
        /// </summary>
        internal static void EmitClockNotReady(double liveUT, int ghostCount)
        {
            if (!IsEnabled)
                return;
            // Frame-scoped event key: the defer is whole-frame (not per ghost). Re-emit only when the
            // not-ready condition (re)appears, not every cold-load frame.
            const string eventKey = "spine:clock-not-ready";
            if (!ShouldEmitCutoverAnomalyOnChange(eventKey, AnomalyClockNotReady))
                return;
            string details = "liveUT=" + FormatDouble(liveUT, "F3")
                + " ghosts=" + ghostCount.ToString(CultureInfo.InvariantCulture)
                + " action=defer-render";
            EmitAnomaly(RenderSurface.ProtoOrbitLine, "<none>", liveUT, liveUT,
                AnomalyClockNotReady, details, recId: null);
        }

        /// <summary>
        /// Raise the Tier-C <c>retire-not-held</c> anomaly for <paramref name="pid"/>: a member whose
        /// sample resolved OUTSIDE its window (should retire) was nonetheless kept visible (held) this
        /// frame — the inverse-hold defect (design §6.4 / §10.7). Caller pre-checks
        /// <see cref="IsRetireNotHeld"/>. Gated by <see cref="IsEnabled"/> and deduped once-per-event
        /// (pid + reason) via <see cref="ShouldEmitCutoverAnomalyOnChange"/>. Surface = ProtoOrbitLine.
        /// </summary>
        internal static void EmitRetireNotHeld(
            uint pid, string recId, double currentUT, double effUT, string treatmentToken)
        {
            if (!IsEnabled)
                return;
            string pidKey = pid.ToString(CultureInfo.InvariantCulture);
            string eventKey = pidKey + ":" + AnomalyRetireNotHeld;
            // Signature includes the treatment so a held-then-different-held transition re-emits.
            if (!ShouldEmitCutoverAnomalyOnChange(eventKey, AnomalyRetireNotHeld + ":" + (treatmentToken ?? "?")))
                return;
            string details = "heldTreatment=" + Token(treatmentToken)
                + " action=should-retire";
            EmitAnomaly(RenderSurface.ProtoOrbitLine, pidKey, currentUT, effUT,
                AnomalyRetireNotHeld, details, recId);
        }

        /// <summary>
        /// Raise the Tier-C <c>anchor-resolve-fail</c> anomaly for <paramref name="pid"/>: a
        /// <c>BodyAnchor</c> / parent-anchor resolution failed (missing / unknown body, or an
        /// out-of-range parent-anchored surface) so the phase failed CLOSED (hide / suppress) rather than
        /// NRE (design §5.2 / §11.4). The pure decision is <see cref="MapRender.AnchorFrameResolver"/>;
        /// this is its observability raise. Gated by <see cref="IsEnabled"/> and deduped once-per-event
        /// (pid + reason + outcome) via <see cref="ShouldEmitCutoverAnomalyOnChange"/>. Surface =
        /// ProtoOrbitLine.
        /// </summary>
        internal static void EmitAnchorResolveFail(
            uint pid, string recId, double currentUT, string bodyName, string outcomeToken)
        {
            if (!IsEnabled)
                return;
            string pidKey = pid.ToString(CultureInfo.InvariantCulture);
            string eventKey = pidKey + ":" + AnomalyAnchorResolveFail;
            if (!ShouldEmitCutoverAnomalyOnChange(
                    eventKey, AnomalyAnchorResolveFail + ":" + (outcomeToken ?? "?") + ":" + (bodyName ?? "?")))
                return;
            string details = "body=" + Token(bodyName)
                + " outcome=" + Token(outcomeToken)
                + " action=fail-closed";
            EmitAnomaly(RenderSurface.ProtoOrbitLine, pidKey, currentUT, currentUT,
                AnomalyAnchorResolveFail, details, recId);
        }

        /// <summary>
        /// Phase 2 shadow-comparator anomaly emit: the gated <see cref="MapRender.PhaseFactory"/>'s
        /// emitted geometry diverged from the live <c>ChainAssembler</c>'s <c>GhostRenderChain</c>.
        /// This byte-parity mismatch is a FLAG-FLIP GATE signal, so the mismatch routes through
        /// <see cref="EmitAnomaly"/> (Info-level, phase=Anomaly) - NOT
        /// <see cref="ParsekLog.VerboseRateLimited"/>, which early-returns when the user's
        /// verboseLogging setting is off and silently swallowed the mismatch while tracing was on.
        /// Deduped once-per-event via <see cref="ShouldEmitFactoryParityOnChange"/> (keyed per
        /// recording id, signature = the diverging-field <paramref name="details"/> built by the
        /// caller from the comparator result), so a per-frame shadow loop on a steadily diverging
        /// member emits ONE line per distinct divergence, not one per frame. Gated by
        /// <see cref="IsEnabled"/>; no-op in normal play.
        /// </summary>
        internal static void EmitFactoryParity(
            string recordingId, double currentUT, string details)
        {
            if (!IsEnabled)
                return;
            string key = Token(recordingId);
            if (!ShouldEmitFactoryParityOnChange(key, details ?? string.Empty))
                return;
            EmitAnomaly(RenderSurface.ProtoOrbitLine, key, currentUT, currentUT,
                AnomalyFactoryParity, details, recordingId);
        }

        /// <summary>IMGUI marker-surface decision emit (<c>ImguiLabeledMarker</c> /
        /// <c>AtmosphericMarker</c>). These surfaces draw in OnGUI - AFTER the end-of-frame probe -
        /// so they are decision-only: there is no separate end-of-frame truth read to reconcile (the
        /// marker is blitted at exactly the world position the code computed, so the decision IS the
        /// draw). Keyed by the marker's identity (a recordingId on these surfaces, carried in the
        /// prefix <c>pid=</c> slot). Rate-limited per (surface, key) so a per-marker line does not
        /// flood. Gated by <see cref="IsEnabled"/>.</summary>
        internal static void EmitMarker(
            RenderSurface surface, string key, double currentUT, string details,
            double minIntervalSeconds = 2.0, string recId = null)
        {
            if (!IsEnabled)
                return;
            string message = BuildPrefix("MarkerDraw", surface, key, currentUT, currentUT, CurrentFrameCount(), recId)
                + (string.IsNullOrEmpty(details) ? string.Empty : " " + details);
            ParsekLog.VerboseRateLimited(
                Tag, "marker-" + RenderSurfaceToken(surface) + "-" + Token(key), message, minIntervalSeconds);
        }

        // ---- Decision-vs-truth reconciliation (second cut) ----
        //
        // GhostOrbitLinePatch is the authoritative per-render-frame decision for a ghost's orbit
        // line + drawIcons. It records the INTENDED state here (frame-stamped); the end-of-frame
        // MapRenderProbe (execution order 10000, same frame) reads the ACTUAL rendered state and
        // reconciles - but ONLY when the intent was stamped on the same frame (within
        // IntentFreshnessFrames). A same-frame mismatch means KSP or another patch toggled
        // line.active / drawIcons AFTER our Postfix decided it (the blink / post-decision-mutation
        // case the probe exists to catch). Stale intent (e.g. a frame on which KSP skipped
        // OrbitRendererBase.LateUpdate, so no decision ran) is dropped, never flagged - exactly the
        // "our decision log goes silent" gap the prototype could not distinguish.

        /// <summary>Max Unity-frame gap between a recorded decision intent and the probe's truth read
        /// for the two to be reconciled. 0 = same Unity frame only. The ONLY caller of
        /// <see cref="RecordLineIntent"/> is GhostOrbitLinePatch's per-render-frame LateUpdate Postfix,
        /// which runs in the SAME frame as the order-10000 probe LateUpdate (delta 0). Allowing &gt;0
        /// would reconcile a STALE intent against a LATER frame decided by a branch that does not
        /// re-record intent (historically the FIX-#26 grace-defer branches, deleted in Phase 5a; the
        /// transient missing-line early-return still returns without LogOrbitLineDecision), producing a
        /// spurious drawIcons-changed-after-decision for a change the patch itself made legitimately. If
        /// a per-physics-step decision site is ever wired into RecordLineIntent, revisit this.</summary>
        internal const int IntentFreshnessFrames = 0;

        /// <summary>A decision hook's intended orbit-line / drawIcons state for a ghost, stamped with
        /// the Unity frame it was decided on.</summary>
        internal struct LineRenderIntent
        {
            public int Frame;
            public bool LineActive;
            public string DrawIcons;
            public string Reason;

            /// <summary>How this decision site measured the drive clock against the recording's
            /// rendered body-frame window. Stamped only where the branch condition IS the measurement -
            /// <c>Outside</c> by <c>GhostOrbitLinePatch</c>'s past-body-frame-end /
            /// before-body-frame-start block and its parking-conic loiter HOLD, <c>Inside</c> by the two
            /// branches that verified covering bounds. <c>Unknown</c> everywhere else, including the
            /// sites that merely LOG bounds alongside another reason. Consumed by
            /// <see cref="ClassifyLineToggle"/>; see its remarks for why a generic bounds comparison
            /// would be the wrong signal and why <c>Inside</c> must be positive.</summary>
            public RenderWindowCoverage WindowCoverage;

            /// <summary>Which DESIGNED render handoff this decision was, if any. Stamped at exactly one
            /// site - <c>GhostOrbitLinePatch</c>'s <c>director-traced-path-suppress</c> branch, whose
            /// condition IS <c>IsTracedPathOwnedThisFrame</c>. <c>None</c> everywhere else. Consumed by
            /// <see cref="ResolveTracedPathHandoffExempt"/>; it rides the SAME single-writer channel as
            /// <see cref="WindowCoverage"/> (<see cref="RecordLineIntent"/>), so the source gates that
            /// pin that channel pin this one too.</summary>
            public LineHandoffKind Handoff;

            /// <summary>Where the bounds that cover the clock begin, for an <c>Inside</c> decision; NaN for
            /// every other. Consumed by <see cref="ResolveTracedPathReturnExempt"/>.</summary>
            public double LitFromUT;
        }

        private static readonly Dictionary<string, LineRenderIntent> lineIntentByPid =
            new Dictionary<string, LineRenderIntent>(StringComparer.Ordinal);

        /// <summary>Record the authoritative orbit-line decision for a pid this frame (called from
        /// GhostOrbitLinePatch). Keyed by pid; stamped with the current Unity frame. No-op when
        /// disabled.</summary>
        internal static void RecordLineIntent(
            uint pid, bool lineActive, string drawIcons, string reason,
            RenderWindowCoverage windowCoverage = RenderWindowCoverage.Unknown,
            LineHandoffKind handoff = LineHandoffKind.None,
            double coveredFromUT = double.NaN)
        {
            if (!IsEnabled)
                return;
            lineIntentByPid[pid.ToString(CultureInfo.InvariantCulture)] = new LineRenderIntent
            {
                Frame = CurrentFrameCount(),
                LineActive = lineActive,
                DrawIcons = drawIcons,
                Reason = reason,
                WindowCoverage = windowCoverage,
                Handoff = handoff,
                LitFromUT = windowCoverage == RenderWindowCoverage.Inside ? coveredFromUT : double.NaN
            };
        }

        /// <summary>True when a line decision intent for <paramref name="pidKey"/> was stamped within
        /// <see cref="IntentFreshnessFrames"/> of <paramref name="currentFrame"/> (so it is safe to
        /// reconcile against this frame's truth read). Stale intent is dropped.</summary>
        internal static bool TryGetFreshLineIntent(
            string pidKey, int currentFrame, out LineRenderIntent intent)
        {
            if (lineIntentByPid.TryGetValue(pidKey, out intent)
                && Math.Abs(currentFrame - intent.Frame) <= IntentFreshnessFrames)
                return true;
            intent = default(LineRenderIntent);
            return false;
        }

        // ---- New-pipeline render-intent store (Phase 6 reconciler) ----
        //
        // The NEW map/TS render pipeline (Parsek.MapRender) emits one first-class GhostRenderIntent
        // per ghost instance per frame, BEFORE the surfaces draw. In decision-only shadow (Phase 4)
        // the scene writes nothing to the stock surfaces; instead it records the intent's primitives
        // here (frame-stamped) and the end-of-frame MapRenderProbe reconciles the recorded intent
        // against the OLD path's rendered truth (Parsek.MapRender.GhostRenderReconciler). This store
        // holds only PRIMITIVES (no MapRender-namespace dependency in this file), mirroring
        // lineIntentByPid above; the Treatment is carried as a token string ("StockConic" /
        // "TracedPath" / "None"). Freshness reuses IntentFreshnessFrames (same-frame only).

        /// <summary>The new pipeline's intended render decision for a ghost this frame, stamped with
        /// the Unity frame it was decided on. Primitives only.</summary>
        internal struct RenderIntentRecord
        {
            public int Frame;
            public bool Visible;
            public string TreatmentToken;
            public double DriveUT;
        }

        private static readonly Dictionary<string, RenderIntentRecord> renderIntentByPid =
            new Dictionary<string, RenderIntentRecord>(StringComparer.Ordinal);

        /// <summary>Record the new pipeline's render intent for a pid this frame (called from the
        /// shadow scene wiring via GhostRenderReconciler.NoteIntent). Keyed by pid; stamped with the
        /// current Unity frame. No-op when disabled.</summary>
        internal static void RecordRenderIntent(uint pid, bool visible, string treatmentToken, double driveUT)
        {
            if (!IsEnabled)
                return;
            renderIntentByPid[pid.ToString(CultureInfo.InvariantCulture)] = new RenderIntentRecord
            {
                Frame = CurrentFrameCount(),
                Visible = visible,
                TreatmentToken = treatmentToken,
                DriveUT = driveUT
            };
        }

        /// <summary>True when a render intent for <paramref name="pidKey"/> was stamped within
        /// <see cref="IntentFreshnessFrames"/> of <paramref name="currentFrame"/> (safe to reconcile
        /// against this frame's old-path truth). Stale intent is dropped.</summary>
        internal static bool TryGetFreshRenderIntent(
            string pidKey, int currentFrame, out RenderIntentRecord intent)
        {
            if (renderIntentByPid.TryGetValue(pidKey, out intent)
                && Math.Abs(currentFrame - intent.Frame) <= IntentFreshnessFrames)
                return true;
            intent = default(RenderIntentRecord);
            return false;
        }

        /// <summary>Pure reconciliation: compare a decision hook's intended line/icon state against the
        /// probe's actual end-of-frame read. Returns a space-joined mismatch-token string, or empty
        /// when consistent. An "unknown" actual token (null/empty, or a "(...)" sentinel such as
        /// "(field-missing)" while the OrbitLine reflection is unfixed, or "(no-renderer)") is treated
        /// as NO SIGNAL and skipped, so each field's check no-ops until real truth is available.</summary>
        internal static string ReconcileLineState(
            LineRenderIntent intent, string actualLineActive, string actualDrawIcons)
        {
            string mismatch = null;
            bool? actualLine = ParseTriBool(actualLineActive);
            if (actualLine.HasValue && actualLine.Value != intent.LineActive)
                mismatch = AppendToken(mismatch,
                    "line-toggled-after-decision(intended=" + Bool(intent.LineActive)
                    + ",actual=" + Bool(actualLine.Value) + ")");
            if (!string.IsNullOrEmpty(intent.DrawIcons)
                && !IsUnknownToken(actualDrawIcons)
                && intent.DrawIcons != actualDrawIcons)
                mismatch = AppendToken(mismatch,
                    "drawIcons-changed-after-decision(intended=" + intent.DrawIcons
                    + ",actual=" + actualDrawIcons + ")");
            return mismatch ?? string.Empty;
        }

        /// <summary>Pure: a ghost's proto orbit line + icon must NOT draw while the trajectory polyline
        /// owns this recording's current non-orbital leg (they would overlap - the double-draw the
        /// polyline-owns branch in GhostOrbitLinePatch exists to prevent). Given whether the polyline
        /// owns the phase + the actual rendered line/icon tokens, returns a mismatch-reason string
        /// (empty => no overlap). This is a higher-level invariant check independent of what the patch
        /// intended, so it catches a proto draw leaking through during polyline ownership for any
        /// reason. Unknown tokens are skipped (the line facet stays dormant until real line.active
        /// truth exists; the drawIcons facet is live now).
        ///
        /// <para><paramref name="placementMode"/> is this frame's placement record for the ghost
        /// (<see cref="GhostIconPlacement"/>, null when the placement pass did not record it this
        /// frame). A <c>Placed</c> frame shows the stock icon (<c>OBJ</c>) at the pose the pass wrote
        /// on Parsek's line on purpose, so that icon is not an overlap. The stock LINE being active
        /// stays one in every mode, and so does any icon on a <c>Conic</c> / <c>Fallback</c> /
        /// <c>Hidden</c> frame or with no record, and any icon set other than <c>OBJ</c> on a
        /// <c>Placed</c> frame (the AP / PE nodes would sit on the carrier orbit).</para></summary>
        internal static string ReconcilePolylineOverlap(
            bool polylineOwns, string actualLineActive, string actualDrawIcons,
            GhostIconMode? placementMode)
        {
            if (!polylineOwns)
                return string.Empty;
            string mismatch = null;
            bool? line = ParseTriBool(actualLineActive);
            if (line.HasValue && line.Value)
                mismatch = AppendToken(mismatch, "orbit-line-active-while-polyline-owns");
            bool placedIcon = placementMode == GhostIconMode.Placed && actualDrawIcons == "OBJ";
            if (!IsUnknownToken(actualDrawIcons) && actualDrawIcons != "NONE" && !placedIcon)
                mismatch = AppendToken(mismatch,
                    "proto-icon-shown-while-polyline-owns(drawIcons=" + actualDrawIcons
                    + ",mode=" + (placementMode.HasValue ? placementMode.Value.ToString() : "none")
                    + ")");
            return mismatch ?? string.Empty;
        }

        /// <summary>Key of the body-orbit truth line on a Placed frame: the body alone.</summary>
        internal const string PlacedCarrierOrbitToken = "placed-carrier";

        /// <summary>
        /// Pure: the change key of the probe's <c>body-orbit</c> truth line. A conic frame keys on the
        /// body and the orbit's sma / ecc, so a rebind onto another orbit emits once. A <c>Placed</c>
        /// frame (map icons step 6) keys on the body and <see cref="PlacedCarrierOrbitToken"/>: its
        /// orbit is a carrier the Placed writer reseeds from the pose every frame, whose elements move
        /// every frame without any rebind, so the line emits when the ghost becomes Placed, changes
        /// body while Placed, or leaves Placed, never once per frame.
        /// </summary>
        internal static string BuildBodyOrbitTruthKey(string bodyName, double sma, double ecc, bool placedCarrier)
        {
            if (placedCarrier)
                return bodyName + "|" + PlacedCarrierOrbitToken;
            return bodyName + "|" + FormatDouble(sma, "F0") + "|" + FormatDouble(ecc, "F4");
        }

        /// <summary>Which check the probe runs on where a shown proto icon sits this frame.</summary>
        internal enum IconPositionCheck
        {
            /// <summary>No position check (no orbit, the icon is suppressed, or its suppression
            /// lifted this frame).</summary>
            None = 0,

            /// <summary>The icon against its own driven orbit (<c>icon-off-orbit</c>) and the orbit
            /// parity lenses: the stock conic places and draws it.</summary>
            OrbitReference = 1,

            /// <summary>The icon against this frame's placement record pose: a <c>Placed</c> icon
            /// sits where the placement pass put it, and its orbit is only a carrier (seeded from
            /// that pose at the live clock, never drawn), so no orbit is a reference for it.</summary>
            PlacedPose = 2,
        }

        /// <summary>
        /// Pure: the position check for a ghost's proto icon this frame. A <c>Placed</c> record of
        /// this frame always selects <see cref="IconPositionCheck.PlacedPose"/>, suppression lift
        /// included (the pose is known on the lift frame too); otherwise the orbit reference is
        /// checked only for a shown icon with an orbit that is not on its suppression-lift frame.
        /// <paramref name="nothingDrawn"/> (<see cref="IsNothingDrawn"/>) leaves no picture to check.
        /// </summary>
        internal static IconPositionCheck ResolveIconPositionCheck(
            bool placedThisFrame, bool hasOrbit, bool iconSuppressed, bool suppressionLifted,
            bool nothingDrawn = false)
        {
            if (placedThisFrame)
                return IconPositionCheck.PlacedPose;
            if (nothingDrawn)
                return IconPositionCheck.None;
            if (!hasOrbit || iconSuppressed || suppressionLifted)
                return IconPositionCheck.None;
            return IconPositionCheck.OrbitReference;
        }

        /// <summary>Floor of the Placed-pose tolerance, metres.</summary>
        internal const double PlacedIconPoseFloorMeters = 10.0;

        /// <summary>
        /// Relative part of the Placed-pose tolerance: 2^-21 of the icon's world distance from the
        /// floating origin, eight times the float grid step of a Unity transform there (the vessel's
        /// CoMD can be rebuilt from its transform), so a correct pose never reads as misplaced at
        /// heliocentric distances.
        /// </summary>
        internal const double PlacedIconPoseRelativeTolerance = 1.0 / 2097152.0;

        /// <summary>Pure: the Placed-pose tolerance for an icon at <paramref name="worldMagnitude"/>
        /// metres from the floating origin.</summary>
        internal static double PlacedIconPoseToleranceMeters(double worldMagnitude)
        {
            double rel = double.IsNaN(worldMagnitude) || double.IsInfinity(worldMagnitude)
                ? 0.0
                : Math.Abs(worldMagnitude) * PlacedIconPoseRelativeTolerance;
            return Math.Max(PlacedIconPoseFloorMeters, rel);
        }

        /// <summary>
        /// Pure: is a <c>Placed</c> icon away from the pose its placement record holds? The record
        /// pose is body-relative; <paramref name="misplacedMeters"/> is the distance between the
        /// icon's world position and the record body's position plus that pose, read on the same
        /// frame. Skipped without a pose, on a NaN distance, on a floating-origin rebase frame (the
        /// body and the vessel can be read on different sides of it) and on a time-jump settle
        /// frame.
        /// </summary>
        internal static bool IsPlacedIconOffPose(
            bool hasPose,
            double misplacedMeters,
            double toleranceMeters,
            int currentFrame,
            int floatingOriginShiftFrame,
            bool timeJumpSettling)
        {
            if (!hasPose || timeJumpSettling)
                return false;
            if (double.IsNaN(misplacedMeters) || double.IsInfinity(misplacedMeters))
                return false;
            if (floatingOriginShiftFrame != int.MinValue
                && currentFrame >= floatingOriginShiftFrame
                && currentFrame - floatingOriginShiftFrame <= FloatingOriginSuppressionFrameWindow)
                return false;
            return misplacedMeters > toleranceMeters;
        }

        // ---- icon-teleport across Placed frames (map icons step 6b) ----

        /// <summary>Which pair of modes one <c>icon-teleport</c> step joins.</summary>
        internal enum IconMotionStep
        {
            /// <summary>Two frames on the conic: the orbit's own maximum speed bounds the motion
            /// (<see cref="IsIconJump"/>, unchanged).</summary>
            ConicToConic = 0,

            /// <summary>Two <c>Placed</c> frames: the previous record pose against this one, bounded
            /// by the pose history's speed.</summary>
            PlacedToPlaced = 1,

            /// <summary>The conic icon of the previous frame against this frame's record pose.</summary>
            ConicToPlaced = 2,

            /// <summary>The previous frame's record pose against this frame's conic icon.</summary>
            PlacedToConic = 3,
        }

        /// <summary>Pure: the step two consecutive samples of one ghost form.</summary>
        internal static IconMotionStep ClassifyIconMotionStep(bool previousPlaced, bool placedNow)
        {
            if (previousPlaced)
                return placedNow ? IconMotionStep.PlacedToPlaced : IconMotionStep.PlacedToConic;
            return placedNow ? IconMotionStep.ConicToPlaced : IconMotionStep.ConicToConic;
        }

        /// <summary>Skip reason: the first sample of this ghost (no previous pose).</summary>
        internal const string PlacedMotionSkipJustReset = "just-reset";
        /// <summary>Skip reason: the icon was hidden on the previous sample (a lift).</summary>
        internal const string PlacedMotionSkipSuppressionLift = "suppression-lift";
        /// <summary>Skip reason: the icon is hidden this frame.</summary>
        internal const string PlacedMotionSkipSuppressed = "suppressed";
        /// <summary>Skip reason: the pose's body changed between the two samples.</summary>
        internal const string PlacedMotionSkipBodyChanged = "body-changed";
        /// <summary>Skip reason: the recorded clock the pose is for ran backward (a loop wrap).</summary>
        internal const string PlacedMotionSkipClockWrap = "clock-wrap";
        /// <summary>Skip reason: a floating-origin rebase frame.</summary>
        internal const string PlacedMotionSkipFloatingOrigin = "floating-origin";
        /// <summary>Skip reason: a time-jump settle frame.</summary>
        internal const string PlacedMotionSkipTimeJump = "time-jump";
        /// <summary>Skip reason: a non-finite distance.</summary>
        internal const string PlacedMotionSkipNonFinite = "non-finite";
        /// <summary>Skip reason: a Placed -> Placed step with no speed known for the previous pose
        /// (the run started on a lift or a reset). The step seeds the history.</summary>
        internal const string PlacedMotionSkipNoHistory = "no-history";

        /// <summary>
        /// The recorded-clock backward step, seconds, below which a Placed -> Placed step is still
        /// judged: two pose sources (the published polyline head and the recorded samples) can stamp
        /// the same instant a hair apart.
        /// </summary>
        internal const double PlacedMotionClockWrapSlackSeconds = 1.0;

        /// <summary>The answer for one step that involves a <c>Placed</c> frame.</summary>
        internal struct PlacedMotionVerdict
        {
            /// <summary>True when the step was measured against a bound.</summary>
            internal bool Judged;

            /// <summary>True when the measured step is over the bound (a teleport).</summary>
            internal bool Jump;

            /// <summary>Why the step was not judged (null when it was).</summary>
            internal string SkipReason;

            /// <summary>The speed the bound was built from, m/s.</summary>
            internal double SpeedReference;

            /// <summary>The expected motion over the step, metres (speed reference times the UT
            /// advance).</summary>
            internal double ExpectedMeters;

            /// <summary>The raise threshold, metres.</summary>
            internal double ThresholdMeters;
        }

        /// <summary>
        /// Pure: the escape speed at <paramref name="radiusMeters"/> from a body of
        /// <paramref name="gravParameter"/> (sqrt(2 mu / r)): an upper bound on the speed of any
        /// bound (non-hyperbolic) motion at that radius. 0 for a degenerate input.
        /// </summary>
        internal static double ComputeEscapeSpeedMeters(double gravParameter, double radiusMeters)
        {
            if (double.IsNaN(gravParameter) || double.IsInfinity(gravParameter) || gravParameter <= 0.0)
                return 0.0;
            if (double.IsNaN(radiusMeters) || double.IsInfinity(radiusMeters) || radiusMeters <= 0.0)
                return 0.0;
            double v = Math.Sqrt(2.0 * gravParameter / radiusMeters);
            return double.IsNaN(v) || double.IsInfinity(v) ? 0.0 : v;
        }

        /// <summary>
        /// Pure: is a step that involves a <c>Placed</c> frame a teleport? The <c>Placed</c> icon's
        /// orbit is a carrier the Placed writer reseeds from the pose every frame, with the pose's
        /// own finite-difference velocity, so its speed already contains this frame's step and can
        /// never bound it. The bound here comes from the pose history instead:
        /// <list type="bullet">
        /// <item>Placed -&gt; Placed: the previous record pose against this one, at the larger of the
        /// history speed (the fastest step of this Placed run, or the conic's maximum speed when the
        /// run began on a conic) and the escape speed at the previous pose's radius (no bound motion
        /// is faster). With no history speed at all the step is not judged
        /// (<see cref="PlacedMotionSkipNoHistory"/>): a hyperbolic pose can outrun the escape
        /// speed.</item>
        /// <item>Conic -&gt; Placed: where the conic put the icon on the previous frame against this
        /// record pose, at the larger of that conic's maximum speed and the escape speed.</item>
        /// <item>Placed -&gt; Conic: the previous record pose against this frame's conic icon, at the
        /// larger of the history speed, the escape speed and this conic's maximum speed.</item>
        /// </list>
        /// The threshold is the larger of <see cref="IconJumpFloorMeters"/> and
        /// <see cref="ExpectedMotionMultiplier"/> times the speed reference times
        /// <paramref name="deltaUT"/>, the conic check's own floor and slack, so a correct placement
        /// (which follows the recorded motion) never trips it. The skips mirror
        /// <see cref="IsIconJump"/>'s, plus a recorded clock that ran backward (a loop wrap; a
        /// non-finite clock on either side is not a wrap).
        /// </summary>
        internal static PlacedMotionVerdict JudgePlacedIconStep(
            IconMotionStep step,
            double dPos,
            double deltaUT,
            double historySpeed,
            double escapeSpeed,
            double conicSpeedNow,
            double previousSampleUT,
            double sampleUTNow,
            int currentFrame,
            int floatingOriginShiftFrame,
            bool justReset,
            bool iconSuppressedNow,
            bool suppressionLifted,
            bool bodyChanged,
            bool timeJumpSettling)
        {
            var verdict = new PlacedMotionVerdict
            {
                SkipReason = ResolvePlacedMotionSkip(
                    step, dPos, previousSampleUT, sampleUTNow, currentFrame, floatingOriginShiftFrame,
                    justReset, iconSuppressedNow, suppressionLifted, bodyChanged, timeJumpSettling),
            };
            if (verdict.SkipReason != null)
                return verdict;
            double history = NonNegativeOrNaN(historySpeed);
            if (step == IconMotionStep.PlacedToPlaced && double.IsNaN(history))
            {
                verdict.SkipReason = PlacedMotionSkipNoHistory;
                return verdict;
            }
            double speed = Math.Max(NonNegativeOrZero(escapeSpeed), NonNegativeOrZero(history));
            if (step == IconMotionStep.PlacedToConic)
                speed = Math.Max(speed, NonNegativeOrZero(conicSpeedNow));
            double dt = double.IsNaN(deltaUT) || double.IsInfinity(deltaUT) || deltaUT <= 0.0
                ? 0.0
                : deltaUT;
            verdict.Judged = true;
            verdict.SpeedReference = speed;
            verdict.ExpectedMeters = speed * dt;
            verdict.ThresholdMeters = Math.Max(
                IconJumpFloorMeters, verdict.ExpectedMeters * ExpectedMotionMultiplier);
            verdict.Jump = dPos > verdict.ThresholdMeters;
            return verdict;
        }

        // The skip reason of a Placed step, null when it is judged. Order: the reasons the conic
        // check also skips on, then the Placed-only clock wrap.
        private static string ResolvePlacedMotionSkip(
            IconMotionStep step,
            double dPos,
            double previousSampleUT,
            double sampleUTNow,
            int currentFrame,
            int floatingOriginShiftFrame,
            bool justReset,
            bool iconSuppressedNow,
            bool suppressionLifted,
            bool bodyChanged,
            bool timeJumpSettling)
        {
            if (justReset)
                return PlacedMotionSkipJustReset;
            if (iconSuppressedNow)
                return PlacedMotionSkipSuppressed;
            if (suppressionLifted)
                return PlacedMotionSkipSuppressionLift;
            if (bodyChanged)
                return PlacedMotionSkipBodyChanged;
            if (double.IsNaN(dPos) || double.IsInfinity(dPos))
                return PlacedMotionSkipNonFinite;
            if (floatingOriginShiftFrame != int.MinValue
                && currentFrame >= floatingOriginShiftFrame
                && currentFrame - floatingOriginShiftFrame <= FloatingOriginSuppressionFrameWindow)
                return PlacedMotionSkipFloatingOrigin;
            if (timeJumpSettling)
                return PlacedMotionSkipTimeJump;
            if (step == IconMotionStep.PlacedToPlaced
                && !double.IsNaN(previousSampleUT) && !double.IsInfinity(previousSampleUT)
                && !double.IsNaN(sampleUTNow) && !double.IsInfinity(sampleUTNow)
                && sampleUTNow < previousSampleUT - PlacedMotionClockWrapSlackSeconds)
                return PlacedMotionSkipClockWrap;
            return null;
        }

        /// <summary>
        /// Pure: the history speed (m/s) the next step of this ghost reads, after this step.
        /// A conic frame hands its own maximum orbital speed on (<paramref name="conicSpeedNow"/>),
        /// so a Conic -&gt; Placed step has a reference. A Placed frame: a judged Placed -&gt; Placed
        /// step that passed raises the history to its measured speed (the fastest step of the run,
        /// so a pose that holds for a frame and then catches up never reads as a jump); a raised
        /// step keeps the old history (a teleport is not motion); the no-history step seeds the
        /// history with its measured speed; a Conic -&gt; Placed step keeps the conic's speed (the
        /// handoff offset is not motion either); any other skip forgets the history (the delta
        /// meant nothing). A zero UT advance keeps the history.
        /// </summary>
        internal static double NextPlacedMotionHistorySpeed(
            IconMotionStep step,
            PlacedMotionVerdict verdict,
            double dPos,
            double deltaUT,
            double historySpeed,
            double conicSpeedNow)
        {
            if (step == IconMotionStep.ConicToConic || step == IconMotionStep.PlacedToConic)
                return NonNegativeOrNaN(conicSpeedNow);
            if (step == IconMotionStep.ConicToPlaced)
                return verdict.Judged ? NonNegativeOrNaN(historySpeed) : double.NaN;
            bool seeds = verdict.SkipReason == PlacedMotionSkipNoHistory;
            if (!verdict.Judged && !seeds)
                return double.NaN;
            if (verdict.Jump)
                return NonNegativeOrNaN(historySpeed);
            if (double.IsNaN(deltaUT) || double.IsInfinity(deltaUT) || deltaUT <= 0.0
                || double.IsNaN(dPos) || double.IsInfinity(dPos))
                return NonNegativeOrNaN(historySpeed);
            double measured = dPos / deltaUT;
            double previous = NonNegativeOrNaN(historySpeed);
            return double.IsNaN(previous) ? measured : Math.Max(previous, measured);
        }

        private static double NonNegativeOrNaN(double v)
        {
            return double.IsNaN(v) || double.IsInfinity(v) || v < 0.0 ? double.NaN : v;
        }

        private static double NonNegativeOrZero(double v)
        {
            return double.IsNaN(v) || double.IsInfinity(v) || v < 0.0 ? 0.0 : v;
        }

        // ---- the parity / seam lens skip for a Placed frame (map icons step 6b) ----

        /// <summary>
        /// The <c>skip.</c> reason the faithful-parity and seam-endpoint lens summaries count a
        /// <c>Placed</c> frame under: its orbit is a carrier reseeded from the pose (never drawn),
        /// so no orbit lens has anything to measure. Counted, so a lane whose ghost is Placed for
        /// most of a phase reads why its sample count is low.
        /// </summary>
        internal const string LensSkipPlacedIcon = "placed-icon";

        /// <summary>
        /// The <c>skip.</c> reason of a ghost nothing draws (<see cref="IsNothingDrawn"/>). A looped ship keeps
        /// its map vessel while its piece is not flying, on the orbit it was last drawn on; a launch that is
        /// aimed anew has another orbit for the piece, which the vessel is given when it is shown again.
        /// </summary>
        internal const string LensSkipNothingDrawn = "nothing-drawn";

        /// <summary>
        /// Pure: the placement record hides the ghost AND stock draws neither its line nor its icon, as read
        /// off the renderer: a hidden ghost whose line is on, or cannot be read, is still checked.
        /// </summary>
        internal static bool IsNothingDrawn(bool placementHides, string lineActive, string drawIcons)
        {
            return placementHides && string.Equals(lineActive, "False", StringComparison.Ordinal)
                && string.Equals(drawIcons, "NONE", StringComparison.Ordinal);
        }

        /// <summary>Rate-limit key of a faithful-parity pass that sampled at least one ghost.</summary>
        internal const string FaithfulParitySummaryRateKeyMeasured = "faithful-parity-summary";

        /// <summary>Rate-limit key of a faithful-parity pass that only skipped.</summary>
        internal const string FaithfulParitySummaryRateKeySkipOnly = "faithful-parity-summary-skip-only";

        /// <summary>
        /// Pure: the faithful-parity summary's rate-limit key, class-split like the seam-endpoint
        /// one (<c>SeamEndpointOracle.ResolvePassSummaryRateKey</c>): a pass that only skipped
        /// (every ghost Placed, say) must not shadow the next pass that sampled for 5 s, or a
        /// <c>sampled=[1-9]</c> pin would miss its reading.
        /// </summary>
        internal static string ResolveFaithfulParitySummaryRateKey(int sampled)
        {
            return sampled > 0 ? FaithfulParitySummaryRateKeyMeasured : FaithfulParitySummaryRateKeySkipOnly;
        }

        /// <summary>
        /// Pure: the faithful-parity pass summary,
        /// <c>faithful-parity summary sampled=N overTolerance=M skip.&lt;reason&gt;=K ...</c>,
        /// invariant culture, skip reasons in the caller's order.
        /// </summary>
        internal static string FormatFaithfulParitySummary(
            int sampled, int overTolerance, IEnumerable<KeyValuePair<string, int>> skipCounts)
        {
            var sb = new System.Text.StringBuilder();
            sb.Append("faithful-parity summary sampled=").Append(sampled.ToString(CultureInfo.InvariantCulture))
              .Append(" overTolerance=").Append(overTolerance.ToString(CultureInfo.InvariantCulture));
            if (skipCounts != null)
            {
                foreach (KeyValuePair<string, int> kv in skipCounts)
                    sb.Append(" skip.").Append(kv.Key).Append('=')
                      .Append(kv.Value.ToString(CultureInfo.InvariantCulture));
            }
            return sb.ToString();
        }

        // "True"/"False" (bool.ToString) parse to the bool; any other token (e.g. "(field-missing)")
        // is unknown -> null, so the line check is skipped until real line.active truth exists.
        private static bool? ParseTriBool(string s)
        {
            if (s == "True") return true;
            if (s == "False") return false;
            return null;
        }

        // Unknown / no-signal actual token: null/empty, or a parenthesized sentinel like
        // "(field-missing)" / "(no-renderer)" / "(line-null)".
        private static bool IsUnknownToken(string s)
        {
            return string.IsNullOrEmpty(s) || s[0] == '(';
        }

        private static string AppendToken(string acc, string token)
        {
            return string.IsNullOrEmpty(acc) ? token : acc + " " + token;
        }

        private static string BuildPrefix(
            string phase,
            RenderSurface surface,
            string pidKey,
            double currentUT,
            double effUT,
            int frame,
            string recId = null)
        {
            return "phase=" + Token(phase)
                + " surface=" + RenderSurfaceToken(surface)
                + " pid=" + Token(pidKey)
                + " recId=" + Token(recId)
                + " frame=" + frame.ToString(CultureInfo.InvariantCulture)
                + " currentUT=" + FormatDouble(currentUT, "F3")
                + " effUT=" + FormatDouble(effUT, "F3");
        }

        internal static string FormatTracePrefixForTesting(
            string phase,
            RenderSurface surface,
            string pidKey,
            double currentUT,
            double effUT,
            string recId = null)
        {
            return BuildPrefix(phase, surface, pidKey, currentUT, effUT, frame: 0, recId: recId);
        }

        private static GateDecision Decision(bool emit, bool important, string reason)
        {
            return new GateDecision
            {
                Emit = emit,
                Important = important,
                Reason = reason
            };
        }

        // ---- Self-contained formatters, reproducing GhostRenderTrace output
        // exactly so both tracers share one key=value schema. Kept private and
        // independent (the shared-formatter extraction is a deferred second cut;
        // this file must not touch GhostRenderTrace). ----

        internal static string FormatVector3d(Vector3d value)
        {
            return "("
                + FormatDouble(value.x, "F2") + ","
                + FormatDouble(value.y, "F2") + ","
                + FormatDouble(value.z, "F2") + ")";
        }

        internal static string FormatVector3(Vector3 value)
        {
            return "("
                + value.x.ToString("F2", CultureInfo.InvariantCulture) + ","
                + value.y.ToString("F2", CultureInfo.InvariantCulture) + ","
                + value.z.ToString("F2", CultureInfo.InvariantCulture) + ")";
        }

        internal static string FormatDouble(double value, string format)
        {
            if (double.IsNaN(value))
                return "NaN";
            if (double.IsPositiveInfinity(value))
                return "Infinity";
            if (double.IsNegativeInfinity(value))
                return "-Infinity";
            return value.ToString(format, CultureInfo.InvariantCulture);
        }

        internal static string Token(string value)
        {
            return string.IsNullOrEmpty(value) ? "<none>" : value.Replace(' ', '_');
        }

        internal static string Bool(bool value)
        {
            return value ? "true" : "false";
        }
    }
}
