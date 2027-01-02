// [ERS-exempt] Non-orbital map polyline renderer reads
// RecordingStore.CommittedRecordings raw to draw physical-visibility map
// geometry for atmospheric-only recordings (no ledger / ERS routing
// applies; same physical-visibility scope as DrawAtmosphericMarkers).
// See scripts/ers-els-audit-allowlist.txt for the matching allowlist
// entry. Design plan: docs/dev/plans/map-trajectory-polyline.md v6.
using System;
using System.Collections.Generic;
using UnityEngine;
using Vectrosity;

namespace Parsek.Display
{
    /// <summary>
    /// Per-recording non-orbital map polyline renderer (design plan
    /// docs/dev/plans/map-trajectory-polyline.md v6).
    ///
    /// Bridges the gap between successive ghost orbit-line arcs by drawing a
    /// polyline through the recorded trajectory points for atmospheric /
    /// propulsive / surface phases that have no Keplerian arc.
    ///
    /// The pure builder caches the recorded body-fixed (lat, lon, alt)
    /// triples per leg point and does NO geometry conversion (so it stays
    /// deterministic + xUnit-testable without a live CelestialBody). The
    /// Driver's per-frame hot path converts each triple to a world position
    /// via the live <c>CelestialBody.GetWorldSurfacePosition(lat, lon, alt)</c>
    /// call -- exactly the conversion <c>ParsekTrackingStation</c>'s
    /// atmospheric-marker resolver uses at line 1199 -- then runs it through
    /// <c>ScaledSpace.LocalToScaledSpace</c>. Reusing
    /// <see cref="LegPolyline.scratchScaledSpace"/> + each leg's own
    /// <c>VectorLine.points3</c> keeps the hot path zero-alloc. The 200-point
    /// per-leg cap (§1.3) keeps the per-frame GetWorldSurfacePosition cost
    /// well within budget.
    ///
    /// Data structures + pure builder + cache lifecycle helpers, the
    /// Vectrosity Driver MonoBehaviour, and the per-frame walk over
    /// CommittedRecordings are all in this file. Each leg owns its own
    /// VectorLine (drawn full-range); a single shared line per recording
    /// does NOT work because <c>VectorLine.Draw3D()</c> zeroes every vertex
    /// outside the current <c>drawStart</c>/<c>drawEnd</c> window on each
    /// call, so only the last leg drawn would survive.
    /// </summary>
    internal static partial class GhostTrajectoryPolylineRenderer
    {
        private const string Tag = "GhostMap";

        /// <summary>The values of one <c>Render run:</c> line, passed by value so a frame the
        /// rate limit suppresses builds no string.</summary>
        internal struct RenderRunLogState
        {
            public string RecordingId;
            public uint GhostPid;
            public int CurrentIndex;
            public double RunStartUT;
            public double StopUT;
            public ForwardRenderWindow.ForwardStopReason Reason;
            public int RunLegs;
            public int RunArcs;
            public double DrawFrom;
            public int Members;
            public int Segs;
            public double HeadUT;
            public int Bridges;
            public int BridgeLegs;
            public double DrawStop;
            /// <summary>The map group answer, read by the line only (map lines by section, step 3).</summary>
            public MapGroupAnswer Group;
            public string Piece;
        }

        /// <summary>How often one recording's <c>Render run:</c> line prints, in seconds.</summary>
        internal const double RenderRunLogIntervalSeconds = 2.0;

        private static readonly Func<RenderRunLogState, string> RenderRunFormatter = FormatRenderRunLine;

        /// <summary>The <c>Render run:</c> line (the map group tokens at its end, 7.1). Pure.</summary>
        internal static string FormatRenderRunLine(RenderRunLogState s)
            => string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "Render run: rec={0} pid={1} curIdx={2} runStart={3:F1} stopUT={4:F1} reason={5} " +
                "runLegs+={6} runArcs+={7} drawFrom={8:F1} members={9} segs={10} headUT={11:F1} " +
                "bridges+={12} bridgeLegs={13} drawStop={14:F1}{15}",
                s.RecordingId, s.GhostPid, s.CurrentIndex, s.RunStartUT, s.StopUT,
                s.Reason, s.RunLegs, s.RunArcs, s.DrawFrom,
                s.Members, s.Segs, s.HeadUT,
                s.Bridges, s.BridgeLegs, s.DrawStop,
                MapGroupLookup.FormatRenderRunTokens(s.Group, s.Piece));

        /// <summary>The values of one <c>Leg clipped:</c> line (design-map-lines-by-section.md 3.2,
        /// 7.1), passed by value so a frame the rate limit suppresses builds no string.</summary>
        internal struct LegClipLogState
        {
            public string RecordingId;
            public int LegIndex;
            public bool Forward;
            public double From;
            public double To;
            public int DrawStart;
            public int DrawEnd;
            public int PointCount;
            public bool InSpace;
        }

        private static readonly Func<LegClipLogState, string> LegClipFormatter = FormatLegClipLine;

        /// <summary>The <c>Leg clipped:</c> line: a drawn leg whose drawn sample range is
        /// narrower than the leg (<c>kind=head</c> the head's leg, <c>kind=run</c> a leg ahead);
        /// <c>inSpace=1</c> when its samples are drawn where they were in space (3.8). Pure.</summary>
        internal static string FormatLegClipLine(LegClipLogState s)
            => string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "Leg clipped: rec={0} leg={1} kind={2} from={3:F1} to={4:F1} drawStart={5} drawEnd={6} m={7}{8}",
                s.RecordingId, s.LegIndex, s.Forward ? "run" : "head", s.From, s.To,
                s.DrawStart, s.DrawEnd, s.PointCount, s.InSpace ? " inSpace=1" : string.Empty);

        /// <summary>The values of one <c>Forward arc clipped:</c> line (3.4, 7.1).</summary>
        internal struct ForwardArcClipLogState
        {
            public string RecordingId;
            public string Key;
            public int ArcIndex;
            public double From;
            public int DrawStart;
            public int PointCount;
        }

        private static readonly Func<ForwardArcClipLogState, string> ForwardArcClipFormatter = FormatForwardArcClipLine;

        /// <summary>The <c>Forward arc clipped:</c> line: a forward arc drawn from the head, from
        /// the sample at <c>from=</c> (its UT) on. Pure.</summary>
        internal static string FormatForwardArcClipLine(ForwardArcClipLogState s)
            => string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "Forward arc clipped: rec={0} key={1} arc={2} from={3:F1} drawStart={4} m={5}",
                s.RecordingId, s.Key, s.ArcIndex, s.From, s.DrawStart, s.PointCount);

        /// <summary>The values of one <c>Stay ellipse drawn:</c> / <c>Stay ellipse refused:</c>
        /// line (3.5, 7.1).</summary>
        internal struct StayEllipseLogState
        {
            public string RecordingId;
            public int GroupIndex;
            public int PieceIndex;
            public string Reason;
            /// <summary>The drawn elements are a measured orbit's (<c>tier=measured</c>).</summary>
            public bool Measured;
            /// <summary>A refused measured orbit's reason (<c>measured=</c>), or null.</summary>
            public string MeasuredRefusal;
        }

        private static readonly Func<StayEllipseLogState, string> StayEllipseDrawnFormatter = FormatStayEllipseDrawnLine;
        private static readonly Func<StayEllipseLogState, string> StayEllipseRefusedFormatter = FormatStayEllipseRefusedLine;

        /// <summary>The <c>Stay ellipse drawn:</c> line: <c>tier=stored</c> for stored elements,
        /// <c>tier=measured</c> for the group's measured start orbit lowered to the stored frame.
        /// Pure.</summary>
        internal static string FormatStayEllipseDrawnLine(StayEllipseLogState s)
            => string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "Stay ellipse drawn: rec={0} group={1} piece={2} tier={3} reason={4}",
                s.RecordingId, s.GroupIndex, s.PieceIndex, s.Measured ? "measured" : "stored", s.Reason);

        /// <summary>The <c>Stay ellipse refused:</c> line: the head is on a stay piece with no
        /// elements to draw (<c>measured-only</c> with the lowering's <c>measured=</c> reason,
        /// <c>no-elements</c>), so its traced line stands for it. Pure.</summary>
        internal static string FormatStayEllipseRefusedLine(StayEllipseLogState s)
            => s.MeasuredRefusal == null
                ? string.Format(System.Globalization.CultureInfo.InvariantCulture,
                    "Stay ellipse refused: rec={0} group={1} reason={2}",
                    s.RecordingId, s.GroupIndex, s.Reason)
                : string.Format(System.Globalization.CultureInfo.InvariantCulture,
                    "Stay ellipse refused: rec={0} group={1} reason={2} measured={3}",
                    s.RecordingId, s.GroupIndex, s.Reason, s.MeasuredRefusal);

        /// <summary>
        /// The live body's initial rotation in degrees (stock <c>CelestialBody.initialRotation</c>,
        /// the constant part of <c>rotationAngle</c>), which the measured stay ellipse adds back to
        /// its node (3.5); NaN for an unknown body, a body that does not rotate (the measured tier
        /// refuses those already) or no live body registry (headless).
        /// </summary>
        internal static double ReadBodyInitialRotationDeg(string bodyName)
        {
            if (string.IsNullOrEmpty(bodyName)) return double.NaN;
            try
            {
                return ReadBodyInitialRotationDegCore(bodyName);
            }
            catch (Exception)
            {
                return double.NaN;
            }
        }

        // Keeps the FlightGlobals read (and its static initializer, which fails headless) out of
        // every method a test calls.
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
        private static double ReadBodyInitialRotationDegCore(string bodyName)
        {
            if (FlightGlobals.Bodies == null) return double.NaN;
            CelestialBody body = FlightGlobals.GetBodyByName(bodyName);
            if (object.ReferenceEquals(body, null) || !body.rotates) return double.NaN;
            return body.initialRotation;
        }

        private static readonly Func<StayEllipseLogState, string> LeglessFallbackFormatter = FormatLeglessFallbackLine;

        /// <summary>The <c>Forward pass skipped (no legs, no group):</c> line: a recording with
        /// no traced legs whose head has no group keeps today's line (7.4 row 7). Pure.</summary>
        internal static string FormatLeglessFallbackLine(StayEllipseLogState s)
            => string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "Forward pass skipped (no legs, no group): rec={0} src={1}",
                s.RecordingId, s.Reason);

        /// <summary>Logs a <c>Render run:</c> line under <paramref name="compositeKey"/>
        /// (<see cref="ParsekLog.ComposeKey"/> of the tag and <c>fwd-window.&lt;id&gt;</c>), rate
        /// limited per recording; <paramref name="format"/> (null: the line's own) runs only on
        /// a frame that prints.</summary>
        internal static void LogRenderRun(string compositeKey, RenderRunLogState state,
            Func<RenderRunLogState, string> format = null)
            => ParsekLog.VerboseRateLimitedComposed(Tag, compositeKey, state, format ?? RenderRunFormatter,
                RenderRunLogIntervalSeconds);

        /// <summary>
        /// Soft per-leg point cap. Legs longer than this are downsampled at
        /// cache-build time keeping the first + last sample and uniform-
        /// striding the remaining (cap - 2) interior samples (§1.3).
        /// </summary>
        internal const int MaxPolylinePointsPerLeg = 200;

        /// <summary>
        /// Per-forward-arc sample count (Step 3 C). 180 matches the stock
        /// <c>OrbitRendererBase.OrbitPoints</c> length the current-arc patch passes to
        /// <see cref="OrbitArcSampler.SampleSegmentArc"/> (sampleResolution 2.0), so a forward arc reads at
        /// the identical resolution as the stock current arc.
        /// </summary>
        internal const int ForwardArcSampleCount = 180;

        /// <summary>
        /// Per-body surface geometry needed to decide whether an OrbitSegment is
        /// degenerate (its drawn conic plunges below the SURFACE so the orbit line
        /// cannot usably trace it). Injected into the pure builder via
        /// <see cref="BodySurfaceProvider"/> so the builder never calls
        /// FlightGlobals (the Driver populates it from the live bodies). Only the
        /// body radius is needed (CHANGE 2: the exclusion boundary is the surface,
        /// not the atmosphere top).
        /// </summary>
        internal struct BodySurfaceInfo
        {
            /// <summary>Body radius (metres).</summary>
            public double radius;

            /// <summary>
            /// Body gravitational parameter (GM, m^3/s^2). Zero / NaN = unknown, which is
            /// what an older test provider that only fills <see cref="radius"/> leaves here.
            /// Only the PREDICTED-tail re-admission
            /// (<see cref="IsPredictedTailOrbitOwnedConic"/>) reads it, and it fails closed
            /// on an unknown value, so a provider that does not fill it keeps the pre-2026-09-08
            /// behaviour exactly.
            /// </summary>
            public double gravParameter;
        }

        /// <summary>
        /// Seam (FIX #27): resolves per-body surface geometry (radius) by body
        /// name. Returns false when the body is unknown, in which case the orbital
        /// cover keeps EVERY segment (byte-identical to the pre-fix behaviour, so
        /// a recording with no degenerate/below-surface segments is unaffected).
        /// The Driver supplies a FlightGlobals-backed lookup; the xUnit builder
        /// tests pass null (no exclusion) or a synthetic provider.
        /// </summary>
        internal delegate bool BodySurfaceProvider(string bodyName, out BodySurfaceInfo info);

        // RecordingId -> per-recording leg set. Atmospheric-only recordings
        // have pid=0 so PID is NOT a usable key; RecordingId (string) is.
        // Matches the pattern MapMarkerRenderer.stickyMarkers uses.
        private static readonly Dictionary<string, LegPolylineSet> polylineCache =
            new Dictionary<string, LegPolylineSet>(StringComparer.Ordinal);

        /// <summary>
        /// Phase 8b.2 / 8e S3a.1 (actual-draw ownership): recordings whose non-orbital polyline leg
        /// actually DREW this frame - on EITHER the OWNED <c>TracedPathTreatment.TryDrawOwnedLeg</c> path
        /// (Director decided Visible+TracedPath) OR the Driver-direct path (the Director classified the
        /// span StockConic, e.g. the re-aim "bridge" legs that lie on the conic). The DRAW is the
        /// authoritative ownership signal; the Director's StockConic/TracedPath classification is
        /// irrelevant to whether the proto line/icon must be hidden, so this set is DECOUPLED from
        /// <c>IsTracedPathOwnedThisFrame</c> (8e S3a.1). Populated only on an ACTUAL draw (preserving
        /// 8b.1's "proto hidden iff a leg drew" robustness), so it can never report ownership for a frame
        /// where nothing drew (the degenerate-leg / head-in-gap / traj.Points-vs-TrackSections divergence
        /// gap - see <see cref="ResolveNonOrbitalLegOwnership"/>). 8e S3b: this is now the SOLE ownership
        /// source - the legacy gate-off fallback set was DELETED after the S3a gate + an in-game re-fly
        /// proved this drew-set byte-identical + a superset, so <see cref="ResolveNonOrbitalLegOwnership"/>
        /// returns drew-set membership GATE-INDEPENDENTLY. Published on the per-recording
        /// <c>if (anyDrawn)</c> block and cleared at the top of every <c>LateUpdate</c>.
        /// </summary>
        private static readonly HashSet<string> drewNonOrbitalLegRecordings =
            new HashSet<string>(StringComparer.Ordinal);

        // --- Render-EVENT diff (map-render-event-logging): appear / disappear of a recording's drawn
        // polyline. The Driver already computes drewNonOrbitalLegRecordings (the current-element ownership
        // set) per frame and an actual-draw forward set per onPreCull; diffing each against the prior frame
        // emits ONE PolylineLegChange appear/disappear EVENT per recording (the count-keyed polyline.drawset
        // VerboseOnChange misses a same-count swap and is on the Driver tag, not the unified MapRenderTrace).
        // OBSERVABILITY ONLY - read-only diffs of sets the draw code already populated; no draw change.
        // Maintained / diffed ONLY while mapRenderTracing is on; cleared on cross-save flush so a stale set
        // never fires spurious events. Static to match drewNonOrbitalLegRecordings (the Driver is a DDOL
        // singleton); the recordingId keys are stable across a scene switch, so a missed clear can only miss
        // an event, never invent one.
        private static readonly HashSet<string> previousDrewNonOrbitalLegRecordings =
            new HashSet<string>(StringComparer.Ordinal);
        // FORWARD-arc/leg actual-draw set this onPreCull + last onPreCull (the "extra line AHEAD of the
        // ghost"), diffed under surface=PolylineForwardArc. currentDrewForwardArcRecordings is cleared at the
        // top of OnMapCameraPreCull and populated where a forward leg / forward arc actually paints.
        private static readonly HashSet<string> currentDrewForwardArcRecordings =
            new HashSet<string>(StringComparer.Ordinal);
        private static readonly HashSet<string> previousDrewForwardArcRecordings =
            new HashSet<string>(StringComparer.Ordinal);
        // Reusable scratch for the set diffs (allocated once; populated only when tracing is enabled).
        private static readonly List<string> diffAppearedScratch = new List<string>();
        private static readonly List<string> diffDisappearedScratch = new List<string>();
        // Per-(surface, recordingId, event) wall-clock floor for the PolylineLegChange appear/disappear EVENT.
        // The draw-set CAN oscillate drawn<->not-drawn every frame at high warp (the documented warp-reseed-lag
        // line-blink), which would otherwise re-emit an appear+disappear pair to Info every frame - per-frame
        // spam, and worst of all on exactly the bug a maintainer enables the tracer to debug. The floor
        // collapses a sustained oscillation to onset + a ~1/s heartbeat per event; a stable appear/disappear
        // still emits immediately (its key's floor is long expired). Keyed by wall-clock (warp-stable, the
        // #1063 rule); cleared on cross-save flush + capped for warp safety. Only touched when tracing is on.
        private const double LegChangeEmitMinIntervalSeconds = 1.0;
        private static readonly Dictionary<string, double> legChangeLastEmitRealtime =
            new Dictionary<string, double>(StringComparer.Ordinal);

        // RecordingId -> per-recording FORWARD-ARC line set (Step 3 C, forward-trajectory-render plan).
        // Holds the sampled Vectrosity VectorLines for the orbit (StockConic) segments AHEAD of the icon up
        // to forwardStopUT, plus the cache key (currentElementIndex|bodyName|reaimWindowIndex) so a window
        // rollover / element advance re-samples. SEPARATE from polylineCache so the forward additive pass is
        // fully decoupled from the current-element leg draw + its ownership publish (the SAFEST ownership
        // approach in the plan's Step 3 CRITICAL bullet: forward draws NEVER touch
        // drewNonOrbitalLegRecordings). One VectorLine per forward segment.
        private static readonly Dictionary<string, ForwardArcSet> forwardArcCache =
            new Dictionary<string, ForwardArcSet>(StringComparer.Ordinal);

        // BOUNDARY-OVERLAP forward-arc namespace (launch->escape seam render, review H1): forwardArcCache is
        // keyed by recording id, but during the borrow window of a zero-slack re-aim launch loop the Driver
        // runs the forward pass TWICE for the SAME recording in one frame - the PRIMARY at the through-line
        // head (e.g. the Duna approach) then the SECONDARY at the early-launch head (the Kerbin ascent +
        // escape). The two heads select DISJOINT arc sets, so a single recording-id key made the second pass
        // overwrite the first's cached arcs (destroying its VectorLines), and the first pass's already-enqueued
        // PendingForwardArcDraw indices then read the wrong array (out-of-range -> the primary's forward conic
        // vanished). The secondary's arcs live under recordingId + this suffix so BOTH coexist within one
        // frame. The suffix uses a control char no real recording id contains. The primary path is unchanged
        // (key == recordingId), so every non-launch-hold member / aligned loop is byte-identical.
        private const string ForwardSecondaryCacheSuffix = "bsec";

        // The stay ellipse's namespace in forwardArcCache (design-map-lines-by-section.md 3.5):
        // one set per recording, beside its run arcs, so a change of either never resamples the
        // other. A control char no real recording id contains, as for the secondary.
        private const string StayEllipseCacheSuffix = "\u0001stay";

        // Reusable scratch buffer for OrbitArcSampler.SampleSegmentArc output (body-LOCAL points). The
        // sampler fills it transiently and RefreshForwardArcs copies the body-relative offsets out into each
        // arc's own array before the next sample, so a single shared buffer is safe (the map render loop is
        // single-threaded; RefreshForwardArcs runs sequentially per recording). Avoids a per-cache-miss
        // 180-element allocation on the multi-ghost map walk.
        private static readonly Vector3d[] forwardArcSampleScratch = new Vector3d[ForwardArcSampleCount];

        private static readonly Dictionary<string, BridgeLineEntry> bridgeLineByRecording =
            new Dictionary<string, BridgeLineEntry>(StringComparer.Ordinal);

        private static readonly Dictionary<BridgeConicKey, BridgeConicSamples> bridgeConicSampleCache =
            new Dictionary<BridgeConicKey, BridgeConicSamples>();

        /// <summary>Cap for <see cref="bridgeConicSampleCache"/>; on overflow the whole cache is
        /// dropped (entries are cheap to resample). An entry is 61 points, 1.5 KB. A bridge into the
        /// orbit stock draws takes two after a coast of days (its own samples and the ones close to the
        /// seam), and each launch of a loop has its own.</summary>
        private const int BridgeConicSampleCacheCap = 64;

        private static readonly Dictionary<string, LastGoodOnLine> lastGoodOnLine =
            new Dictionary<string, LastGoodOnLine>(StringComparer.Ordinal);

        /// <summary>
        /// Max frames a held last-good on-line position stays valid after the last successful ride. At
        /// 8 frames a transient pan dropout (typically a single frame, occasionally a short run) is
        /// covered, while a sustained stall (line genuinely stopped drawing) expires the hold and the
        /// marker falls through to the body-fixed head.
        /// </summary>
        internal const int LastGoodMaxFrameAge = 8;

        /// <summary>
        /// Max head-UT delta (seconds) between the live head and the cached head for the held position
        /// to remain valid. Bounds the spatial error of holding a stale on-line point: a head that has
        /// advanced more than a few seconds of recorded time is no longer near the cached point, so the
        /// hold expires rather than glue the marker to a now-distant spot.
        /// </summary>
        internal const double LastGoodMaxHeadUtDeltaSeconds = 5.0;

        /// <summary>
        /// Test-only seam: stamps the last-good on-line cache the ride path populates so
        /// <see cref="TryHoldLastGood"/> can be exercised from xUnit (the ride itself needs Unity to
        /// compute the world position). Cleared by <see cref="Clear"/>.
        /// </summary>
        internal static void SetLastGoodOnLineForTesting(
            string recordingId, Vector3 worldPos, double headUT, int frame, int legIndex)
        {
            if (string.IsNullOrEmpty(recordingId)) return;
            lastGoodOnLine[recordingId] = new LastGoodOnLine
            {
                worldPos = worldPos,
                headUT = headUT,
                frame = frame,
                legIndex = legIndex
            };
        }

        /// <summary>
        /// Test-only query of <see cref="TryHoldLastGood"/> (which is private because the live ride path
        /// is the only caller). Lets the xUnit suite assert the frame-age + head-UT bounds.
        /// </summary>
        internal static bool TryHoldLastGoodForTesting(
            string recordingId, double headUT, int frame, out Vector3 worldPos, out int legIndex)
            => TryHoldLastGood(recordingId, headUT, frame, out worldPos, out legIndex);

        /// <summary>
        /// PURE ownership dispatch (8b.2 / 8e S3b / 8e S4): is the polyline the authoritative owner of this
        /// recording's non-orbital phase? Returns the actual-draw drew-set membership
        /// (<paramref name="inDrewSet"/>). 8e S3b DELETED the legacy ownership set and the gate-on-union /
        /// gate-off-only branches: the S3a gate + an in-game re-fly proved
        /// <see cref="drewNonOrbitalLegRecordings"/> byte-identical + a superset of the legacy set, so it is
        /// the SOLE ownership source. 8e S4 dropped the director-drive gate entirely (the
        /// <c>directorDriveGateOn</c> param is gone), so this is now an identity over the membership bit.
        /// The drew set is actual-draw-only, so this is true iff SOME leg actually drew -> proto hidden iff
        /// polyline drew. Unit-testable without Unity (the membership bit is passed in).
        /// </summary>
        internal static bool ResolveNonOrbitalLegOwnership(bool inDrewSet)
            => inDrewSet;

        /// <summary>
        /// True when the trajectory polyline is currently drawing a non-orbital
        /// leg for <paramref name="recordingId"/>. Read by <c>GhostMapPresence</c> to
        /// suppress the overlapping proto-vessel orbit line for that phase.
        /// 8b.2 / 8e S3b: the SOLE source is the actual-draw-published
        /// <see cref="drewNonOrbitalLegRecordings"/> (the legacy ownership set was deleted in S3b);
        /// <see cref="ResolveNonOrbitalLegOwnership"/> returns its membership gate-independently.
        /// </summary>
        internal static bool IsRenderingNonOrbitalLeg(string recordingId)
        {
            if (recordingId == null) return false;
            return ResolveNonOrbitalLegOwnership(
                drewNonOrbitalLegRecordings.Contains(recordingId));
        }

        /// <summary>
        /// Did the Driver's ownership/paint PUBLISH SURFACE actually run on <paramref name="frame"/>?
        /// I.e. did the decide walk reach its epilogue - past the TRACKSTATION/FLIGHT scene gate, past
        /// <c>MapView.MapIsEnabled</c>, and past the controller-not-yet-awake defers - so that
        /// <see cref="drewNonOrbitalLegRecordings"/> and
        /// <c>RenderCompositionRecorder.NoteOwnershipPublish</c> both reflect THIS frame?
        ///
        /// <para>NOT a new per-frame signal: it reads the EXISTING <c>pendingDrawsFrame</c> stamp, which
        /// the walk writes in its epilogue, after every early return, precisely so
        /// <c>OnMapCameraPreCull</c> can ask "did this LateUpdate run to completion?" - the identical
        /// question, one slot later in the same frame.</para>
        ///
        /// <para>ORDERING, stated exactly because it is easy to get backwards: the stamp is written
        /// BEFORE <c>RenderCompositionRecorder.NoteOwnershipPublish</c> (~50 lines above it), with no
        /// early return in between. That does not weaken the reuse, because THE PROBE'S ACTUAL INPUT -
        /// <see cref="drewNonOrbitalLegRecordings"/> - is populated DURING the per-recording walk, i.e.
        /// before the stamp. The recorder publish below it is the M-A7
        /// manifest's own diff, which the probe never reads. A true stamp therefore means the walk got
        /// past the gates and populated the sets this frame, which is exactly the question asked.</para>
        ///
        /// <para>Its consumer is the map-render probe's <c>line-blink</c> TracedPath-handoff exemption
        /// (<c>MapRenderTrace.ResolveTracedPathHandoffExempt</c>), which needs to distinguish "the
        /// polyline covered nothing" from "nobody asked it to": in a map-CLOSED flight lane the coverage
        /// bits are false because this surface never ran, not because the map went dark. FALSE when no
        /// Driver exists - truthfully, since a Driver that does not exist published nothing; that case
        /// is unreachable from the probe in practice, the Driver being an <c>Instantly</c>/<c>once</c>
        /// DDOL singleton created long before any ghost map vessel does.</para>
        ///
        /// <para>A FALSE here is an ABSENCE, never a proof that nothing was on screen: the walk also
        /// misses its epilogue on the controller-not-yet-awake defers and on any exception escaping the
        /// walk body, both reachable with the map OPEN. The consumer therefore measures map-closedness
        /// separately and positively rather than inferring it from this bit.</para>
        /// </summary>
        internal static bool DidOwnershipPublishRunOnFrame(int frame)
        {
            Driver d = Driver.Instance;
            return d != null && d.PendingDrawsFrame == frame;
        }

        /// <summary>
        /// Did this frame's forward pass queue the arc the head of this map vessel sits on, so the
        /// draw pass paints it when the vessel's stock line is off? Read by the placement pass
        /// (order -45, after the walk at -50) before it holds a stock line. False inside a stay
        /// orbit, whose ellipse the forward pass leaves to the stock line.
        /// </summary>
        internal static bool IsCurrentArcQueuedOnFrame(uint pid, int frame)
        {
            Driver d = Driver.Instance;
            return d != null && pid != 0u && d.PendingDrawsFrame == frame && d.HasPendingCurrentArc(pid);
        }

        /// <summary>Test seam: drive the appear/disappear <c>PolylineLegChange</c> EVENT diff directly (the
        /// production caller is the Driver's per-frame onPreCull / walk, which needs a live render frame). Used
        /// by the Phase-8 tracer-coverage matrix in-game test to prove the Polyline / PolylineForwardArc
        /// appear/disappear wiring lights up end-to-end. Clears the per-(surface, recordingId, event)
        /// wall-clock floor first so a repeated in-game run is not suppressed by a stale onset timestamp.
        /// No-op emit when tracing is off (the underlying structural emit early-returns).</summary>
        internal static void EmitPolylineDrawSetChangesForTesting(
            MapRenderTrace.RenderSurface surface,
            HashSet<string> previous, HashSet<string> current, double currentUT)
        {
            legChangeLastEmitRealtime.Clear();
            EmitPolylineDrawSetChanges(surface, previous, current, currentUT);
        }

        /// <summary>
        /// Test-only seam (8b.2 / 8e S3b): stamps the per-frame actual-draw ownership publish set the
        /// Driver's <c>LateUpdate</c> populates (Unity-coupled, not reachable from xUnit), so the gate-read
        /// + dispatch in <see cref="IsRenderingNonOrbitalLeg"/> can be exercised end-to-end. Mirrors the
        /// real publish: <paramref name="inDrewSet"/> models the actual-draw publish (any leg drew, owned
        /// or Driver-direct). 8e S3b deleted the legacy set, so the second parameter is gone. Cleared by
        /// <see cref="Clear"/>.
        /// </summary>
        internal static void SetOwnershipPublishForTesting(
            string recordingId, bool inDrewSet)
        {
            if (string.IsNullOrEmpty(recordingId)) return;
            if (inDrewSet) drewNonOrbitalLegRecordings.Add(recordingId);
            else drewNonOrbitalLegRecordings.Remove(recordingId);
        }

        /// <summary>
        /// Test-only seam: injects a single 2-point polyline leg into the cache so the marker-ride fallback
        /// gate (<see cref="ResolveUndrawnLegFallback"/> inside
        /// <see cref="TryAnchorMarkerToPolyline(string,double,out Vector3,out MapRenderTrace.MarkerRideReason,out int)"/>)
        /// can be exercised end-to-end from an in-game test (the ride itself needs Unity's
        /// <c>Time.frameCount</c> / <c>ScaledSpace</c>, so this cannot run in xUnit). The leg spans
        /// <paramref name="startUT"/>..<paramref name="endUT"/> with the given conic-anchor state and
        /// last-drawn frame; pass <paramref name="lastDrawnFrame"/> != the current frame to model the
        /// "leg not drawn this frame" branch. Cleared by <see cref="Clear"/>.
        /// </summary>
        internal static void SetLegForTesting(
            string recordingId, double startUT, double endUT, bool wasAnchored, int lastDrawnFrame)
        {
            if (string.IsNullOrEmpty(recordingId)) return;
            var leg = new LegPolyline
            {
                lats = new double[] { 0.0, 0.0 },
                lons = new double[] { 0.0, 0.0 },
                alts = new double[] { 0.0, 0.0 },
                recordedUTs = new double[] { startUT, endUT },
                scratchScaledSpace = new Vector3[] { Vector3.zero, Vector3.one },
                bodyName = null,
                startUT = startUT,
                endUT = endUT,
                vectorLine = null,
                lastDrawnFrame = lastDrawnFrame,
                wasAnchored = wasAnchored,
                lineMode = 0,
            };
            polylineCache[recordingId] = new LegPolylineSet { legs = new[] { leg }, contentHash = 0 };
        }

        /// <summary>
        /// Test-only accessor: returns the live cache dictionary so the
        /// xUnit suite can assert on cache contents after a refresh.
        /// </summary>
        internal static IReadOnlyDictionary<string, LegPolylineSet> CacheForTesting => polylineCache;

        /// <summary>
        /// Test-only accessor: returns the number of cached entries.
        /// </summary>
        internal static int CacheCountForTesting => polylineCache.Count;

        /// <summary>
        /// Test-only counter of actual polyline (re)builds that reach the build
        /// log site. Lets a cache-invalidation test assert a rebuild happened
        /// without depending on the now rate-limited build log line.
        /// </summary>
        internal static int BuildInvocationCountForTesting;

        /// <summary>
        /// One body-coherent contiguous polyline leg covering a non-orbital
        /// phase of the recording. Built ONCE at cache-build time from
        /// either a TrackSection's per-frame sample list (Absolute /
        /// Relative-bodyFixed) or a body-grouped run of the flat
        /// Recording.Points fallback (§1.3).
        /// </summary>
        internal struct LegPolyline
        {
            /// <summary>
            /// M recorded body-fixed latitudes (degrees). Paired index-wise
            /// with <see cref="lons"/> / <see cref="alts"/>. Each (lat, lon, alt)
            /// triple is converted to a scaled-space position each frame via
            /// <c>CelestialBody.GetWorldSurfacePosition</c> (the same call
            /// ParsekTrackingStation.cs:1199 uses for the atmospheric marker, so the
            /// polyline lands exactly where a marker would), built relative to the
            /// scaled body centre so it stays strobe-free under time warp - see the
            /// "warp-strobe fix" geometry comment in the draw loop for the full rationale.
            /// </summary>
            public double[] lats;

            /// <summary>M recorded body-fixed longitudes (degrees).</summary>
            public double[] lons;

            /// <summary>M recorded body-fixed altitudes (metres above body radius).</summary>
            public double[] alts;

            /// <summary>
            /// M recorded UTs (paired index-wise with lats/lons/alts). Used by the conic-anchor
            /// (<see cref="TryAnchorLegToConicSeam"/>) to interpolate the seam-calibrated rotation across
            /// the leg by recorded-time fraction (the body's rotation accrued over the leg's own span is
            /// sub-2 deg but real). Null on legs built before this field existed -> the anchor falls back
            /// to index-fraction interpolation.
            /// </summary>
            public double[] recordedUTs;

            /// <summary>
            /// M-element scratch buffer for per-frame ScaledSpace output
            /// (zero-alloc hot path; the Driver copies into this leg's own
            /// VectorLine.points3 each frame).
            /// </summary>
            public Vector3[] scratchScaledSpace;

            /// <summary>Per-sample: for a sample from a Relative section's body-fixed shadow, that
            /// section's anchor recording id ("" for a live loop anchor), which the loop turn-back
            /// follows; null for the leg's own samples. Null when the leg has none
            /// (<see cref="StampRelativeShadowMasks"/>).</summary>
            public string[] relativeShadowAnchor;

            /// <summary>Name of the CelestialBody the leg's lat/lon/alt
            /// were sampled against (for live body.position lookup).</summary>
            public string bodyName;

            /// <summary>Leg's first sample's recorded UT.</summary>
            public double startUT;

            /// <summary>Leg's last sample's recorded UT.</summary>
            public double endUT;

            /// <summary>
            /// This leg's own <c>LineType.Continuous</c> Vectrosity
            /// VectorLine. One VectorLine PER leg (NOT one shared line per
            /// recording): a shared line drawn once per leg via
            /// <c>drawStart</c>/<c>drawEnd</c> range slicing does NOT work,
            /// because <c>VectorLine.Draw3D()</c> zeroes every vertex OUTSIDE
            /// the current [drawStart, drawEnd] window on each call, so only
            /// the last leg drawn would survive. Each leg's line holds exactly
            /// this leg's points and is drawn full-range. Null until the first
            /// Driver tick inflates it.
            /// </summary>
            public VectorLine vectorLine;

            /// <summary>
            /// <c>Time.frameCount</c> of the last frame the Driver drew this
            /// leg. The per-frame deactivation sweep compares this against the
            /// current frame and sets <c>vectorLine.active = false</c> for any
            /// leg NOT drawn this frame, so a stale Vectrosity mesh does not
            /// linger on screen when the leg stops drawing (loop-hidden,
            /// suppressed, body missing, or the recording removed from
            /// <c>CommittedRecordings</c>): <c>Draw3D()</c> is one-shot and
            /// never hides a line on its own.
            /// </summary>
            public int lastDrawnFrame;

            /// <summary>
            /// Whether the LAST draw of this leg rotated its <see cref="scratchScaledSpace"/> onto the
            /// bracketing conic seam (<see cref="TryAnchorLegToConicSeam"/> returned true). Stamped every
            /// draw in <c>TryDrawLeg</c> and persisted via the same struct write-back as
            /// <see cref="lastDrawnFrame"/>. The marker-ride fallback reads it: a conic-anchored leg's drawn
            /// line sits ~96 deg off the body-fixed head under the loop shift, so when the leg is not drawn
            /// this frame the marker must HOLD its last on-line position to stay on the line; a NON-anchored
            /// body-fixed leg (descent / atmospheric / surface) draws the raw body-fixed points, so the
            /// caller's fresh body-fixed head is already on the line and current and is preferred over a
            /// stale hold. See <see cref="ResolveUndrawnLegFallback"/>.
            /// </summary>
            public bool wasAnchored;

            /// <summary>
            /// The degrees of the body's spin the LAST draw of this leg turned it by to meet its
            /// seam (<see cref="ForwardLegSeamSpinSeconds"/>; 0 for every leg but a forward leg
            /// after an orbit). Stamped every draw in <c>TryDrawLeg</c>; the seam bridge logs it.
            /// </summary>
            public float drawnSeamTurnDeg;

            /// <summary>
            /// Map-line mode (0=unbuilt, 1=3D Draw3D, 2=2D Draw) <see cref="vectorLine"/> was last built
            /// for. Bug 1: Vectrosity's in-place VectorObject3D&lt;-&gt;VectorObject2D swap leaves the 2D
            /// canvas Graphic non-rendering, so the line is rebuilt when this differs from the live mode
            /// (stock MakeLine-on-flip). See <c>RebuildMapLineIfModeChanged</c>.
            /// </summary>
            public int lineMode;

            /// <summary>
            /// TRACING-ONLY (null in normal play): the parity-lens REFERENCE snapshot taken IN THE DRAW's
            /// own frame - the flat <c>[x,y,z]*M</c> body-relative world offsets (<c>world - body.position</c>)
            /// the draw itself computed the vertices from. The capture
            /// (<see cref="CaptureRenderedVsRecordedLegGeometry"/>) diffs the drawn <c>points3</c> floats
            /// against THIS, never a re-evaluation at capture time: the draw runs in a different part of the
            /// frame than the probe, and re-computing <c>GetWorldSurfacePosition</c>/<c>body.position</c> at
            /// capture time skews the reference by a frame of body translation + rotation (x warp - the
            /// observed ~280m@1x floor and 16-24km warp spikes, pure artifact). Allocated / refilled per draw
            /// only while <c>MapRenderTrace.IsEnabled</c>.
            /// </summary>
            public double[] parityRecordedRel;

            /// <summary>
            /// TRACING-ONLY: the exact <c>scaledXform.position</c> float the draw added into every vertex
            /// this leg's <see cref="parityRecordedRel"/> snapshot was taken with. The capture inverts
            /// <c>points3</c> against THIS value (not a live re-read): ScaledSpace moves the body's scaled
            /// transform between the draw and the probe, and even at rest the two reads quantize differently
            /// - subtracting the identical float cancels the centre exactly.
            /// </summary>
            public Vector3 parityDrawCentreScaled;

            /// <summary>
            /// <c>Time.frameCount</c> of the draw that filled <see cref="parityRecordedRel"/> /
            /// <see cref="parityDrawCentreScaled"/>. The capture requires it to EQUAL
            /// <see cref="lastDrawnFrame"/> (the same draw that wrote <c>points3</c>), so a leg drawn via
            /// the no-scaled-body absolute fallback (which never stamps) is skipped. NOTE: an early-out
            /// BETWEEN the geometry build and the draw stamp is NOT covered by staleness alone - the fill
            /// mutates the aliased snapshot array in place and the stale stamps can be pairwise equal - so
            /// the anchor-reject early-out in <c>TryDrawLeg</c> EXPLICITLY resets this to 0 ("never
            /// filled") on its exit path; the next successful draw refills and restamps.
            /// </summary>
            public int parityDrawFrame;

            /// <summary>Number of points in this leg (M).</summary>
            public int PointCount => lats != null ? lats.Length : 0;
        }

        /// <summary>
        /// One recording's complete polyline data: an array of body-coherent
        /// legs (each owning its own Vectrosity VectorLine) plus the cache
        /// invariant hash. Stored by RecordingId in <see cref="polylineCache"/>.
        /// </summary>
        internal struct LegPolylineSet
        {
            public LegPolyline[] legs;

            /// <summary>
            /// Cheap content hash derived from rec.Points.Count,
            /// rec.OrbitSegments.Count, rec.TrackSections.Count, rec.EndUT,
            /// XORed with every Points[i].ut and every
            /// TrackSection.startUT / endUT. A supersede-time re-cut that
            /// preserves the counts still flips the XOR-of-UTs (§1.4).
            /// </summary>
            public long contentHash;
        }

        /// <summary>
        /// One forward orbit (StockConic) segment AHEAD of the icon, sampled into its own Vectrosity
        /// VectorLine (Step 3 C). The arc geometry is BODY-LOCAL Kepler sampling converted to absolute
        /// scaled space via <c>ScaledSpace.LocalToScaledSpace</c> (the ARC pipeline,
        /// GhostOrbitLinePatch.cs:1091, NOT the leg's surface-relative path) - so the forward arc<->leg seam
        /// stays continuous with the current stock arc. One VectorLine PER segment (the same shared-line
        /// drawStart/drawEnd constraint as legs: Draw3D zeroes every vertex outside the window). The arc is
        /// re-sampled only on a cache-key change (element/body/window); the per-frame draw just reactivates
        /// + Draw3D's the cached line (the scaled-space points are absolute and frame-stable for an inertial
        /// conic, so no per-frame recompute is needed - unlike body-fixed legs).
        /// </summary>
        internal struct ForwardArc
        {
            /// <summary>Reference body the conic was sampled against (live body.position + scaledBody lookup).</summary>
            public string bodyName;

            /// <summary>Sampled segment's recorded [startUT, endUT] (diagnostic / draw-order).</summary>
            public double startUT;
            public double endUT;

            /// <summary>
            /// BODY-RELATIVE Kepler sample offsets (metres) = <c>worldSample - body.position</c> captured at
            /// sample time. Frame-STABLE for an inertial conic (the offset is purely the orbit's shape about
            /// its body centre, independent of the body's world motion), so they are sampled ONCE on a cache-
            /// key change and re-projected to scaled space every frame in <see cref="Driver.DrawForwardArc"/>
            /// via <c>scaledBody.position + offset * invScale</c> - the SAME strobe-free geometry the leg draw
            /// uses (see the "warp-strobe fix" comment in <see cref="TryDrawLeg"/>). Baking absolute scaled-
            /// space points once would STROBE under warp (ScaledSpace.totalOffset oscillates every render
            /// frame and a non-registered VectorLine inherits it - the leg's failed approach (a)).
            /// </summary>
            public Vector3d[] bodyRelOffsets;

            /// <summary>This arc's own continuous VectorLine; points3 re-projected to scaled space per frame.</summary>
            public VectorLine vectorLine;

            /// <summary>Per-frame scratch for the scaled-space projection (zero-alloc hot path).</summary>
            public Vector3[] scratchScaledSpace;

            /// <summary><c>Time.frameCount</c> of the last frame this arc drew (deactivation sweep).</summary>
            public int lastDrawnFrame;

            /// <summary>
            /// Map-line mode (0=unbuilt, 1=3D Draw3D, 2=2D Draw) <see cref="vectorLine"/> was last built
            /// for. Bug 1: Vectrosity's in-place VectorObject3D&lt;-&gt;VectorObject2D swap leaves the 2D
            /// canvas Graphic non-rendering, so the line is rebuilt when this differs from the live mode
            /// (stock MakeLine-on-flip). See <c>RebuildMapLineIfModeChanged</c>.
            /// </summary>
            public int lineMode;

            /// <summary>
            /// The OrbitSegment this arc was sampled from (playtest-9 rotating-frame fix): kept so the
            /// offsets can be RESAMPLED IN PLACE when KSP's co-rotating world frame turns under them
            /// (see <see cref="ForwardArcSet.captureInverseRotAngle"/>) without rebuilding the
            /// VectorLines.
            /// </summary>
            public OrbitSegment sourceSegment;

            /// <summary>
            /// The UT of every sample, taken once when the arc is sampled
            /// (<see cref="FillArcSampleUTs"/>; design-map-lines-by-section.md 3.4), so a draw from
            /// the head is a binary search (<see cref="DecideForwardArcDrawStart"/>). Null when
            /// they could not be computed, or for a full revolution (drawn whole).
            /// </summary>
            public double[] sampleUTs;

            /// <summary>A full revolution of the elements (the stay ellipse with no stock line,
            /// 3.5), resampled as one; not the open arc over <see cref="startUT"/> to
            /// <see cref="endUT"/>.</summary>
            public bool fullRevolution;
        }

        /// <summary>
        /// One recording's complete FORWARD-ARC line set: the sampled forward conic arcs (each owning its
        /// own VectorLine) plus the cache key that produced them. Re-sampled only when
        /// <see cref="cacheKey"/> changes (<see cref="BuildForwardArcKey"/>:
        /// currentElementIndex|bodyName|reaimWindowIndex). Stored by RecordingId in
        /// <see cref="forwardArcCache"/>.
        /// </summary>
        internal struct ForwardArcSet
        {
            public ForwardArc[] arcs;

            /// <summary>The (selectedSegmentIndices|reaimWindowIndex) key (see
            /// <see cref="BuildForwardArcKey"/>) the arcs were sampled for.</summary>
            public string cacheKey;

            /// <summary>
            /// <c>Planetarium.InverseRotAngle</c> at sample time (playtest-9 rotating-frame fix). At
            /// LOW altitude KSP's world frame CO-ROTATES with the main body; a "frame-stable" inertial
            /// offset captured once then effectively rotates WITH the planet (the true inertial orbit
            /// counter-rotates in that frame), freezing the arc/bridge geometry against the body-fixed
            /// legs until the next cache rebuild - the playtest-9 "bridges only update at transitions"
            /// symptom. When the live angle drifts from this capture, the offsets are resampled IN
            /// PLACE (orbit evaluation is frame-correct); in inertial-frame eras the angle does not
            /// move, so the cache holds exactly as before.
            /// </summary>
            public double captureInverseRotAngle;

            /// <summary>A stay ellipse's set (3.5): its key, compared as a value instead of
            /// <see cref="cacheKey"/>, so a steady frame builds no key string.</summary>
            public bool hasStayKey;
            public StayEllipseKey stayKey;
        }

        /// <summary>
        /// PURE drift predicate for the rotating-frame resample (playtest-9): the world frame has
        /// rotated since capture when the two <c>Planetarium.InverseRotAngle</c> readings differ
        /// beyond a tiny epsilon (degrees). xUnit-testable.
        /// </summary>
        internal static bool HasFrameRotationDrift(double captureAngleDeg, double currentAngleDeg)
            => System.Math.Abs(captureAngleDeg - currentAngleDeg) > 1e-7;

        /// <summary>
        /// PURE (3.4): the drawn range of a forward arc of <paramref name="len"/> samples a seam
        /// bridge replaces the end of. The bridge joins the arc <paramref name="joinIndex"/> samples
        /// in from the seam (clamped to [1, <see cref="BridgeMergeSampleCount"/>]). A bridge at the
        /// leg's start replaces the arc's last <paramref name="joinIndex"/> samples, never ending at
        /// or before the drawn start (a head clip keeps its later start); one at the leg's end
        /// replaces its first ones, keeping a head clip's later start.
        /// </summary>
        internal static void TrimArcUnderBridge(bool atLegStart, int len, int joinIndex,
            ref int drawStart, ref int drawEnd)
        {
            int join = Math.Min(Math.Max(joinIndex, 1), BridgeMergeSampleCount);
            if (atLegStart)
                drawEnd = Math.Max(len - 1 - join, drawStart + 1);
            else
                drawStart = Math.Max(drawStart, join);
        }

        /// <summary>PURE (3.5): a stay set already holds the ellipse of <paramref name="key"/>.</summary>
        internal static bool StayEllipseUpToDate(bool have, ForwardArcSet existing, StayEllipseKey key)
            => have && existing.hasStayKey && existing.stayKey.SameAs(key) && existing.arcs != null;

        /// <summary>Test-only: puts a forward arc set in the cache under <paramref name="dictKey"/>.</summary>
        internal static void InjectForwardArcSetForTesting(string dictKey, ForwardArcSet set)
            => forwardArcCache[dictKey] = set;

        /// <summary>Test-only: is a forward arc set cached under <paramref name="dictKey"/>?</summary>
        internal static bool HasForwardArcSetForTesting(string dictKey) => forwardArcCache.ContainsKey(dictKey);

        /// <summary>
        /// Refreshes the cache for one recording. Recomputes the cheap
        /// content hash; rebuilds the legs only when the hash changed. When
        /// the hash flips, every leg's previous VectorLine (if any) is
        /// destroyed via <see cref="VectorLine.Destroy(ref VectorLine)"/>
        /// before the rebuild so no Vectrosity GameObjects leak.
        ///
        /// The per-leg VectorLines themselves are constructed lazily on the
        /// next Driver LateUpdate: building them here would create Vectrosity
        /// GameObjects from xUnit (no Unity GameObject backing), which the
        /// unit-test surface forbids. Each leg's <c>vectorLine</c> field is
        /// null after a refresh; the Driver inflates it on first use.
        /// </summary>
        internal static void RefreshForRecording(
            Recording rec, BodySurfaceProvider surface = null, ConicGapSampler gapSampler = null)
        {
            if (rec == null) return;
            string id = rec.RecordingId;
            if (string.IsNullOrEmpty(id)) return;

            // A coast bridge that appears after the first build (its body resolved later)
            // changes the legs, so its count joins the hash.
            List<OrbitSegment> coastBridges = CoastBridgePlayback.Bridges(rec);
            long hash = ComputeContentHash(rec)
                ^ ((long)(coastBridges != null ? coastBridges.Count : 0) << 48);
            if (polylineCache.TryGetValue(id, out var existing)
                && existing.contentHash == hash)
            {
                return; // cache hit
            }

            // Stale Vectrosity objects on a rebuild: destroy every leg's line
            // before overwriting so the GameObjects do not leak.
            if (polylineCache.TryGetValue(id, out var stale))
                DestroyLegLines(stale.legs);

            var legs = BuildLegsForRecording(rec, surface, gapSampler);
            var legArray = legs.ToArray();

            polylineCache[id] = new LegPolylineSet
            {
                legs = legArray,
                contentHash = hash
            };

            ParsekLog.Verbose(Tag,
                string.Format(System.Globalization.CultureInfo.InvariantCulture,
                    "Polyline cache refresh: rec={0} legs={1} hash={2:X}",
                    id, legArray.Length, hash));

            // Full leg STRUCTURE (once per content change, not per frame): every leg's index, recorded
            // [start,end] span, length, body, point count, and altitude range - so the complete polyline
            // layout is always in the log and a long non-orbital leg (e.g. the ~100s escape burn the icon
            // dwells on) is identifiable by span + high altitude (orbital-vacuum) without a screenshot.
            if (legArray.Length > 0)
            {
                var sb = new System.Text.StringBuilder();
                for (int i = 0; i < legArray.Length; i++)
                {
                    var lg = legArray[i];
                    int mi = lg.PointCount;
                    sb.AppendFormat(System.Globalization.CultureInfo.InvariantCulture,
                        "{0}:[{1:F1}-{2:F1} {3:F0}s {4} pts={5} alt={6:F0}..{7:F0}] ",
                        i, lg.startUT, lg.endUT, lg.endUT - lg.startUT, lg.bodyName ?? "?", mi,
                        mi > 0 ? lg.alts[0] : 0.0, mi > 0 ? lg.alts[mi - 1] : 0.0);
                }
                ParsekLog.Verbose(Tag,
                    string.Format(System.Globalization.CultureInfo.InvariantCulture,
                        "Polyline legs: rec={0} count={1} | {2}", id, legArray.Length, sb.ToString().TrimEnd()));
            }
        }

        /// <summary>
        /// Releases the cache entry for a single recording (chain handoff,
        /// supersede, delete). Destroys every leg's Vectrosity VectorLine via
        /// <see cref="VectorLine.Destroy(ref VectorLine)"/> before dropping
        /// the dict entry so the Vectrosity GameObjects do not leak.
        /// </summary>
        internal static void ReleaseForRecording(string recordingId)
        {
            if (string.IsNullOrEmpty(recordingId)) return;
            if (polylineCache.TryGetValue(recordingId, out var set))
                DestroyLegLines(set.legs);
            // Forward-arc lines for this recording (Step 3 C): destroyed + dropped on the SAME lifecycle as
            // the legs so a reused RecordingId never inherits a stale wrong-aimed forward arc. The
            // boundary-overlap secondary (review H1) keeps its arcs under a namespaced key, released here too.
            if (forwardArcCache.TryGetValue(recordingId, out var fwd))
                DestroyForwardArcLines(fwd.arcs);
            forwardArcCache.Remove(recordingId);
            string fwdSecKey = ForwardArcDictKey(recordingId, true);
            if (forwardArcCache.TryGetValue(fwdSecKey, out var fwdSec))
                DestroyForwardArcLines(fwdSec.arcs);
            forwardArcCache.Remove(fwdSecKey);
            // The stay ellipse (3.5) lives under its own namespaced key, on the same lifecycle.
            string stayKey = StayEllipseDictKey(recordingId);
            if (forwardArcCache.TryGetValue(stayKey, out var staySet))
                DestroyForwardArcLines(staySet.arcs);
            forwardArcCache.Remove(stayKey);
            // Seam-bridge lines (playtest 6/7): same lifecycle as the forward arcs they connect to.
            // Keys are (recordingId|legIndex|side); collect the recording's keys first (cannot mutate
            // while enumerating). The conic-sample cache entries for this recording drop too (cheap to
            // resample; key prefix is the recording id).
            List<string> staleBridgeKeys = null;
            string bridgeKeyPrefix = recordingId + "|";
            foreach (var kvp in bridgeLineByRecording)
            {
                if (!kvp.Key.StartsWith(bridgeKeyPrefix, StringComparison.Ordinal)) continue;
                (staleBridgeKeys ?? (staleBridgeKeys = new List<string>())).Add(kvp.Key);
            }
            if (staleBridgeKeys != null)
            {
                for (int i = 0; i < staleBridgeKeys.Count; i++)
                {
                    var entry = bridgeLineByRecording[staleBridgeKeys[i]];
                    if (entry.line != null)
                    {
                        var bl = entry.line;
                        VectorLine.Destroy(ref bl);
                    }
                    bridgeLineByRecording.Remove(staleBridgeKeys[i]);
                }
            }
            bridgeConicSampleCache.Clear();
            // Drop the marker hold for this recording so a reused RecordingId (supersede / delete +
            // re-add) never inherits a stale held on-line point.
            lastGoodOnLine.Remove(recordingId);
            if (polylineCache.Remove(recordingId))
            {
                ParsekLog.Verbose(Tag,
                    "Polyline cache release: rec=" + recordingId);
            }
        }

        /// <summary>
        /// Drops the entire cache. Iterates the cached entries to call
        /// <see cref="VectorLine.Destroy(ref VectorLine)"/> on every leg's
        /// VectorLine BEFORE dropping the dict, otherwise the Vectrosity
        /// GameObjects leak. Called from the Driver's <c>onGameStateLoad</c>
        /// handler for the cross-save invariant flush (§1.4 / §6). A stale line
        /// for a recording removed from <c>CommittedRecordings</c> is hidden by
        /// the per-frame deactivation sweep rather than dropped here.
        /// </summary>
        internal static void Clear()
        {
            // Test-only rebuild counter shares the cross-save / test-reset lifecycle of the caches below.
            BuildInvocationCountForTesting = 0;
            OneSidedLogKeys.Clear();
            // Drop the per-frame ownership publish set first (before the empty-cache early-return), so a
            // cross-save flush / test reset never leaves a stale ownership behind. It is re-cleared
            // every LateUpdate, so this is belt-and-suspenders in normal play and the reset hook in tests.
            drewNonOrbitalLegRecordings.Clear();
            // Render-EVENT diff baselines: drop the previous-frame drawn sets on the same cross-save / test
            // reset lifecycle so a new save's first walk does not diff against a prior save's recordings (the
            // recordingIds collide across saves). Re-baselined on the next walk.
            previousDrewNonOrbitalLegRecordings.Clear();
            currentDrewForwardArcRecordings.Clear();
            previousDrewForwardArcRecordings.Clear();
            legChangeLastEmitRealtime.Clear();
            // Drop the marker hold cache on the same cross-save / test-reset lifecycle as the ownership
            // sets so a stale held on-line point never survives a save load or a scene switch.
            lastGoodOnLine.Clear();
            // Forward-arc cache (Step 3 C): destroy every arc's VectorLine + drop the dict on the same
            // cross-save / test-reset lifecycle as the leg cache.
            int fwdDropped = forwardArcCache.Count;
            foreach (var kvp in forwardArcCache)
                DestroyForwardArcLines(kvp.Value.arcs);
            forwardArcCache.Clear();
            // Seam-bridge lines + conic sample cache (playtest 6/7): same cross-save / test-reset
            // lifecycle.
            foreach (var kvp in bridgeLineByRecording)
            {
                var bl = kvp.Value.line;
                if (bl != null)
                    VectorLine.Destroy(ref bl);
            }
            bridgeLineByRecording.Clear();
            bridgeConicSampleCache.Clear();
            if (polylineCache.Count == 0)
            {
                if (fwdDropped > 0)
                    ParsekLog.Verbose(Tag,
                        "Forward-arc cache clear: dropped=" + fwdDropped);
                return;
            }
            int dropped = polylineCache.Count;
            foreach (var kvp in polylineCache)
                DestroyLegLines(kvp.Value.legs);
            polylineCache.Clear();
            ParsekLog.Verbose(Tag,
                string.Format(System.Globalization.CultureInfo.InvariantCulture,
                    "Polyline cache clear: dropped={0} fwdArcDropped={1}", dropped, fwdDropped));
        }

        /// <summary>
        /// Destroys every leg's Vectrosity VectorLine in the given array via
        /// <see cref="VectorLine.Destroy(ref VectorLine)"/> so no Vectrosity
        /// GameObjects leak. Null-safe on the array and on per-leg null lines.
        /// </summary>
        private static void DestroyLegLines(LegPolyline[] legs)
        {
            if (legs == null) return;
            for (int i = 0; i < legs.Length; i++)
            {
                var line = legs[i].vectorLine;
                if (line != null)
                    VectorLine.Destroy(ref line);
            }
        }

        /// <summary>
        /// Destroys every forward arc's Vectrosity VectorLine via
        /// <see cref="VectorLine.Destroy(ref VectorLine)"/> so no Vectrosity GameObjects leak. Null-safe on
        /// the array and on per-arc null lines (Step 3 C).
        /// </summary>
        private static void DestroyForwardArcLines(ForwardArc[] arcs)
        {
            if (arcs == null) return;
            for (int i = 0; i < arcs.Length; i++)
            {
                var line = arcs[i].vectorLine;
                if (line != null)
                    VectorLine.Destroy(ref line);
            }
        }

        /// <summary>
        /// PURE diagnostic helper: the OrbitSegment indices that bracket a non-orbital leg in recorded-UT
        /// space - the same-body conic that ENDS at/just before the leg start (the loiter the burn leaves)
        /// and the same-body conic that STARTS at/just after the leg end (the escape the burn enters).
        /// <paramref name="beforeIdx"/> / <paramref name="afterIdx"/> are -1 when none. The 1 s tolerance
        /// absorbs the boundary sample shared between a conic and the adjacent burn leg. xUnit-testable
        /// (no Unity).
        /// </summary>
        /// <summary>Absolute floor for the conic-anchor seam-residual reject (km); covers small-radius bodies.</summary>
        internal const float AnchorMaxResidualKm = PolylineHeadMath.AnchorMaxResidualKm;

        /// <summary>Relative (fraction of leg radius) ceiling for the conic-anchor seam-residual reject.</summary>
        internal const float AnchorMaxRelResidual = PolylineHeadMath.AnchorMaxRelResidual;

        // ------------------------------------------------------------------
        // SEAM BRIDGE (playtest 6, smooth curves 2026-12-06): a drawn leg and the adjacent
        // same-body conic can meet with a gap (the body-fixed leg drawn at the LIVE planet
        // rotation against the inertial conic, a residual-rejected anchor, a sampling seam). The
        // bridge closes it with a cubic Hermite curve from the leg's drawn end to a JOIN point ON
        // the conic, tangent-continuous at both ends: it leaves the leg along the leg's own last
        // drawn direction and enters the conic along the conic's drawn direction at the join. The
        // join sits a gap-scaled arc length along the conic (ComputeBridgeJoinLength), so a small
        // gap blends over a short stretch and a large one over a longer one. While the bridge
        // draws, a cached forward arc's draw range starts at the join sample (TrimArcUnderBridge), or
        // at the join itself where that lies between two samples (TrimArcToJoinPoint), so the conic's
        // lead-in is REPLACED, never double-drawn. A conic drawn by stock cannot be trimmed: the
        // bridge must then lie on it, so the join never sits much past the wanted length
        // (IsBridgeJoinWithinLength).
        // ------------------------------------------------------------------

        /// <summary>
        /// The most conic samples a bridge may blend over (the join index is in [1, this]), and the
        /// bridge line's point count minus one (every bridge draws this + 1 points, a fixed buffer
        /// per line, so no per-frame allocation). One third of the 180-sample forward arc.
        /// </summary>
        internal const int BridgeMergeSampleCount = 60;

        /// <summary>
        /// Max seam angle (radians, 45 deg) the bridge will span, measured between the leg's DRAWN
        /// end and the conic's near endpoint. A larger angle after a correct measurement means
        /// genuinely discontinuous data; an honest gap reads better than a long fabricated curve.
        /// </summary>
        internal const double BridgeMaxAngleRadians = 0.7853981633974483;

        /// <summary>
        /// Max recorded-time gap (seconds) between the head leg's endUT and the bridge target arc's
        /// startUT. The seam boundary sample is typically shared (gap of a few seconds at most); a
        /// far-later arc is not the continuation of this leg.
        /// </summary>
        internal const double BridgeMaxSeamGapSeconds = 120.0;

        /// <summary>
        /// Shared-seam-boundary slack (seconds) for the intervening-continuation-leg rule
        /// (<see cref="HasInterveningContinuationLeg"/>): a continuation leg whose seam coincides with the
        /// candidate leg's seam (a true handoff, gap of a second or less) still counts as intervening.
        /// Mirrors the 1 s shared-boundary tolerance <see cref="IsBridgeAdjacentConic"/> uses.
        /// </summary>
        internal const double BridgeSeamSharedBoundaryToleranceSeconds = 1.0;

        /// <summary>
        /// Meet floor (radians-equivalent, 0.1 deg): when the gap between the leg's drawn end and the
        /// conic's near endpoint, divided by the local radius, is at or below this, the leg already
        /// meets the conic (an anchored leg, a closed rotation gap) and no bridge draws. 0.1 deg is
        /// about 1.2 km at 700 km from Kerbin's centre, under a pixel at any map zoom that shows the
        /// planet. The ratio also catches a purely radial gap, which an angle alone reads as zero.
        /// </summary>
        internal const double BridgeMeetFloorRadians = 0.0017453292519943296; // 0.1 deg

        /// <summary>
        /// Join length factor: the bridge blends over this many times the seam gap (plus the conic's
        /// travel over the seam time gap) along the conic, so the curve turns gently instead of
        /// hooking. Bounded by <see cref="BridgeJoinMinRadiusFraction"/> and
        /// <see cref="BridgeJoinMaxRadiusFraction"/>.
        /// </summary>
        internal const double BridgeJoinGapFactor = 3.0;

        /// <summary>Shortest join length, as a fraction of the local radius (0.01 R, about 0.6 deg of arc).</summary>
        internal const double BridgeJoinMinRadiusFraction = 0.01;

        /// <summary>Longest join length, as a fraction of the local radius (1 R, about 57 deg of arc).</summary>
        internal const double BridgeJoinMaxRadiusFraction = 1.0;

        /// <summary>
        /// The farthest a join may sit past the wanted join length, as a factor of it. Samples that
        /// cannot meet it are taken again over a shorter stretch of the conic
        /// (<see cref="ResolveBridgeSpanHalvings"/>); where that fails too, no bridge draws.
        /// </summary>
        internal const double BridgeJoinMaxOvershootFactor = 1.25;

        /// <summary>Most halvings of the on-demand sample span (a stop for the loop only: 40 take
        /// a thousand years below a second).</summary>
        internal const int BridgeSpanMaxHalvings = 40;

        /// <summary>
        /// Pure leg-construction (§1.3). Collects every non-orbital sample from
        /// the recording's TrackSections (dispatched per referenceFrame) plus the
        /// flat Recording.Points outside any section, drops samples inside an
        /// OrbitSegment interval (the orbit-arc covers them), then MERGES the
        /// remaining samples into one leg per contiguous non-orbital span.
        ///
        /// The merge is the important part: the recorder fragments a single burn
        /// into many short env-class sections (e.g. circularization or the
        /// trans-Munar relight each split into 5-7 sub-second ExoBallistic<->
        /// ExoPropulsive sections). One-leg-per-section plus the head-UT draw gate
        /// would then show only a short stub under the playback head. Merging
        /// contiguous samples (splitting only on a body change or an OrbitSegment
        /// coast falling between two samples) makes the whole burn render as one
        /// continuous line from the end of the previous orbit arc to the start of
        /// the next.
        ///
        /// Per-section source policy:
        /// - Absolute: walk section.frames (body-fixed lat/lon/alt).
        /// - Relative with non-null bodyFixedFrames: walk section.bodyFixedFrames.
        /// - Relative WITHOUT bodyFixedFrames: SKIP; reading
        ///   section.frames[i].latitude/longitude/altitude as lat/lon/alt would
        ///   place the leg deep inside the planet (the CLAUDE.md RELATIVE-frame
        ///   footgun: those fields are metre offsets along the anchor's local
        ///   x/y/z, NOT lat/lon/alt).
        /// </summary>
        /// <summary>
        /// Min recorded-time gap (seconds) between two consecutive same-body leg samples for the
        /// conic gap-fill to engage (playtest-12 straight-chord fix). Shorter gaps render fine as
        /// linear chords.
        /// </summary>
        internal const double GapFillMinSeconds = 15.0;

        /// <summary>Max synthetic interior points inserted per frameless gap.</summary>
        internal const int GapFillMaxPointsPerGap = 30;

        /// <summary>Minimum span (seconds) of a predicted TAIL conic worth sampling into a leg.</summary>
        internal const double PredictedTailFillMinSeconds = 1.0;

        /// <summary>Max synthetic points sampled per predicted TAIL conic (endpoints included).</summary>
        internal const int PredictedTailFillMaxPointsPerSegment = 48;

        /// <summary>
        /// Reason a recording is excluded from the STATIC polyline pass.
        /// </summary>
        internal enum PolylineStaticSkipReason
        {
            None,
            NullRecording,
            Debris,
            NoTrajectoryPoints,
            SuppressedByChainFilter,
            // GUI-P1: the player's per-recording playback tick box is OFF, so this
            // recording draws nothing anywhere - the polyline included. The polyline is a
            // separate draw authority from the ProtoVessel, so retiring the proto does not
            // retire the line: it needs its own arm of the same gate.
            PlaybackDisabled,
        }

        /// <summary>
        /// Pure STATIC visibility filter for the full-path polyline (§0.1).
        ///
        /// The polyline is a static bridge drawn for the WHOLE recording
        /// regardless of where the playback head currently is, so it must
        /// NOT inherit <c>ParsekTrackingStation.ClassifyAtmosphericMarkerSkip</c>'s
        /// per-head-UT gates (<c>OrbitSegmentActive</c> / <c>NativeIconActive</c>):
        /// those blink the whole polyline out whenever the head enters an
        /// orbital phase or while an un-suppressed ghost ProtoVessel exists,
        /// which defeats the bridge. We replicate only the recording-level
        /// static subset of that helper:
        /// debris exclusion, no-committed-trajectory, and suppression. The
        /// missing-body filter and the loop-unit <c>renderHidden</c> filter
        /// are applied separately by the Driver (renderHidden via
        /// <c>ResolveTrackingStationSampleUT</c>; missing body per leg).
        /// </summary>
        internal static PolylineStaticSkipReason ClassifyPolylineStaticSkip(
            Recording rec, HashSet<string> suppressedIds)
        {
            if (rec == null) return PolylineStaticSkipReason.NullRecording;
            if (GhostMapPresence.IsMapPresenceHiddenByPlaybackToggle(rec))
                return PolylineStaticSkipReason.PlaybackDisabled;
            if (rec.IsDebris) return PolylineStaticSkipReason.Debris;
            if (rec.Points == null || rec.Points.Count == 0)
                return PolylineStaticSkipReason.NoTrajectoryPoints;
            if (suppressedIds != null && suppressedIds.Contains(ShipRowId.Recorded(rec.RecordingId)))
                return PolylineStaticSkipReason.SuppressedByChainFilter;
            return PolylineStaticSkipReason.None;
        }

        /// <summary>
        /// Pure per-recording WALK-INCLUSION decision for the Driver's renderHidden gate
        /// (launch-&gt;escape seam render fix). After the static skip + renderHidden resolve, the Driver
        /// must decide whether to walk this recording at all and, if so, which heads contribute legs.
        ///
        /// The renderHidden flag is the PRIMARY head's "loopUT is outside this member's window" verdict
        /// (the continuing through-line instance N is at a downstream orbital phase). The OLD gate skipped
        /// the whole recording whenever the primary was hidden, which dropped a launch recording whose
        /// boundary-overlap SECONDARY (the early-launching instance N+1's in-SOI ascent) was live in its
        /// own window - so the secondary's forward ascent polyline + escape conic never drew.
        ///
        /// Decision table (skip / drawPrimaryLegs / drawSecondaryLegs):
        /// - primaryRenders &amp;&amp; !hasSecondary  -&gt; walk, primary only (the common case, byte-identical)
        /// - primaryRenders &amp;&amp;  hasSecondary  -&gt; walk, primary + secondary. REACHED in the single-recording
        ///   validated case (review H1): the launch member's window is the whole recording, so during the
        ///   borrow window the primary (instance N near the destination) is still in-window AND the
        ///   secondary (N+1 ascent) is live, so BOTH forward passes run for the SAME recording in one frame
        ///   - which is why the forward-arc cache is namespaced per primary/secondary (ForwardArcDictKey).
        /// - !primaryRenders &amp;&amp;  hasSecondary -&gt; walk, secondary ONLY (the fix: launch ascent renders while
        ///   the primary is at the destination)
        /// - !primaryRenders &amp;&amp; !hasSecondary -&gt; SKIP (the old renderHidden skip, unchanged)
        ///
        /// Inert for every non-launch-hold member / aligned loop: hasSecondary is always false there, so the
        /// outcome collapses to (walk iff primaryRenders), exactly the old gate.
        ///
        /// The recording's ghost visibility comes first (todo MAP-FORWARD-LINE-OF-LIVE-VESSEL): a
        /// recording whose ghost the player could not see now (<paramref name="ghostVisible"/> false:
        /// the shared <see cref="GhostPlaybackLogic.ResolveMapLineGhostHideReasonForRecording"/> answer
        /// is not None) is skipped whole, primary and secondary heads alike, so none of its legs,
        /// forward runs or leg-less run entry draw. With the ghost visible it is the table above.
        /// Pure; unit-tested.
        /// </summary>
        internal static void DecidePolylineWalkInclusion(
            bool ghostVisible, bool primaryRenders, bool hasSecondary,
            out bool skip, out bool drawPrimaryLegs, out bool drawSecondaryLegs)
        {
            skip = !ghostVisible || (!primaryRenders && !hasSecondary);
            drawPrimaryLegs = !skip && primaryRenders;
            drawSecondaryLegs = !skip && hasSecondary;
        }

        /// <summary>
        /// The suppression set the polyline walk reads (finding 3 of todo
        /// MAP-FORWARD-LINE-OF-LIVE-VESSEL): the Tracking Station's own lifecycle set there, and in
        /// FLIGHT the set the flight scene computes for itself, never the Tracking Station's cache,
        /// which only the Tracking Station refreshes. Pure.
        /// </summary>
        internal static HashSet<string> SelectPolylineSuppressedIds(
            GameScenes scene, HashSet<string> trackingStationCached, HashSet<string> flightFresh)
        {
            if (scene == GameScenes.FLIGHT)
                return flightFresh;
            return trackingStationCached;
        }

        /// <summary>
        /// Whether the flight scene's own suppression set is recomputed this frame: when it was
        /// never computed, when the committed list changed, or when the Tracking Station's
        /// lifecycle cadence elapsed (a child that started, a supersede row appended). Pure.
        /// </summary>
        internal static bool ShouldRefreshFlightPolylineSuppressedIds(
            int lastStateVersion, int stateVersion, float now, float nextRefreshTime)
        {
            if (lastStateVersion != stateVersion) return true;
            return now >= nextRefreshTime;
        }

        /// <summary>
        /// The suppression set the walk reads in FLIGHT: the flight engine's own list-membership
        /// skips (<see cref="GhostMapPresence.ComputeFlightMapSuppressedRecordingIds(IReadOnlyList{Recording})"/>),
        /// never the Tracking Station's hide of a parent whose child started (an EVA kerbal left
        /// on the surface would otherwise erase the ship's replaying line from the EVA on).
        /// </summary>
        internal static HashSet<string> ComputeFlightPolylineSuppressedIds(IReadOnlyList<Recording> committed)
            => GhostMapPresence.ComputeFlightMapSuppressedRecordingIds(committed);

        /// <summary>The flight scene's suppression set refresh cadence, the Tracking Station's.</summary>
        internal const float FlightSuppressedRefreshIntervalSec = 0.25f;

        /// <summary>
        /// The committed run member whose recorded span holds <paramref name="headUT"/> (the ghost
        /// now), or -1 when none does (before the run, between members, past its end). Members are
        /// StartUT-ordered, so the first match is the earliest. At a seam two members hold the
        /// head (one ends where the next starts): a member <paramref name="isShown"/> accepts wins
        /// over an earlier one it refuses, so a hidden member ending at the seam never hides the
        /// shown one starting there. A null <paramref name="isShown"/> takes the first. Pure.
        /// </summary>
        internal static int FindRunMemberHoldingHead(
            List<(int index, Recording rec)> members, double headUT,
            Func<int, Recording, bool> isShown = null)
        {
            if (members == null || double.IsNaN(headUT)) return -1;
            int first = -1;
            for (int i = 0; i < members.Count; i++)
            {
                Recording m = members[i].rec;
                if (m == null) continue;
                if (headUT >= m.StartUT && headUT <= m.EndUT)
                {
                    if (isShown == null || isShown(members[i].index, m))
                        return i;
                    if (first < 0)
                        first = i;
                }
            }
            return first;
        }

        /// <summary>
        /// The one line the polyline walk prints per scene for the ghost-visibility answers it read
        /// on its first frame there (todo MAP-FORWARD-LINE-OF-LIVE-VESSEL): counts by reason and
        /// the hidden recording ids, at most <paramref name="maxIds"/> of them. A later change of a
        /// recording's answer prints its own line. Pure.
        /// </summary>
        internal static string FormatMapLineSceneEntrySummary(
            string scene, double ut, int shown, int historical, int external, int predictedTail,
            IReadOnlyList<string> hiddenIds, int maxIds = 12)
        {
            var sb = new System.Text.StringBuilder();
            int hidden = historical + external + predictedTail;
            sb.AppendFormat(System.Globalization.CultureInfo.InvariantCulture,
                "Polyline ghost lines at scene entry: scene={0} ut={1:F1} shown={2} hidden={3} " +
                "historical={4} external={5} predictedTail={6} hiddenRecs=",
                scene, ut, shown, hidden, historical, external, predictedTail);
            int n = hiddenIds != null ? hiddenIds.Count : 0;
            if (n == 0)
                sb.Append("none");
            for (int i = 0; i < n && i < maxIds; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append(hiddenIds[i]);
            }
            if (n > maxIds)
                sb.Append(",+").Append((n - maxIds).ToString(System.Globalization.CultureInfo.InvariantCulture)).Append(" more");
            return sb.ToString();
        }

        /// <summary>
        /// The fallback facts of map vessel <paramref name="pid"/> this frame (design 2.8): an
        /// overlap instance vessel, a loop-shifted pid and its epoch shift. The one live read the
        /// arc Prefix and the forward pass's stay test both decide from. Read only.
        /// </summary>
        internal static MapLineGroups.ArcPidFacts ReadArcPidFacts(uint pid)
            => new MapLineGroups.ArcPidFacts
            {
                OverlapInstance = GhostMapPresence.IsOverlapInstanceVesselPid(pid),
                LoopShifted = GhostMapPresence.ghostOrbitLoopShiftedPids.Contains(pid),
                EpochShift = GhostMapPresence.GetGhostOrbitEpochShift(pid),
            };

        /// <summary>
        /// Whether the per-recording <c>Polyline head:</c> sample (rate-limited) prints this frame:
        /// only while a leg draws. An undrawn head is a standing state the <c>Polyline active-leg
        /// CHANGED:</c> line reports on change, so sampling it every 2 s for every multi-leg ghost in
        /// map view only repeated the same state.
        /// </summary>
        internal static bool ShouldLogPolylineHeadSample(bool anyDrawn) => anyDrawn;

        /// <summary>
        /// Scene-wide MonoBehaviour that performs the per-frame walk over
        /// <c>RecordingStore.CommittedRecordings</c>, refreshes the cache
        /// (hash-gated), and draws each leg's own VectorLine full-range.
        ///
        /// Single instance for the AppDomain lifetime; lives across scene
        /// transitions via <see cref="MonoBehaviour"/>+
        /// <c>DontDestroyOnLoad</c>, matching the
        /// <c>TestRunnerShortcut.cs:51-59</c> repo precedent. KSC scene is
        /// out of scope for v1 (§1.1); the LateUpdate scene gate skips any
        /// scene other than TRACKSTATION / FLIGHT.
        /// </summary>
        // Run this Driver's LateUpdate BEFORE stock components (OrbitRendererBase is
        // at default execution order 0). The Driver publishes drewNonOrbitalLegRecordings in
        // its LateUpdate and GhostOrbitLinePatch (on OrbitRendererBase.LateUpdate)
        // reads it; without a forced order the orbit patch ran first and read the
        // PREVIOUS frame's set, so at a burn's first frame it still showed the prior
        // orbit arc while the polyline drew the burn (the "RENDER OVERLAP" handoff
        // artifact). Running the Driver first makes the publish current when the
        // patch reads it. Safe w.r.t. loop units: cachedLoopUnits is computed in the
        // scene controllers' Update(), which always precedes every LateUpdate
        // regardless of execution order, so the Driver still reads current units.
        [DefaultExecutionOrder(-50)]
        [KSPAddon(KSPAddon.Startup.Instantly, true /* once */)]
        internal sealed partial class Driver : MonoBehaviour
        {
            private const string DriverTag = "GhostMap";
            private static Driver instance;

            internal static Driver Instance => instance;

            // Per-scene controller cache (MINOR-1): FindObjectOfType is an
            // expensive scene scan, so cache the resolved controller and
            // re-resolve only when it is null or when the scene changed.
            private GameScenes cachedControllerScene = (GameScenes)(-1);
            private ParsekTrackingStation cachedTsController;
            private ParsekFlight cachedFlightController;

            // Per-frame name->CelestialBody cache (MINOR-2): FlightGlobals.Bodies
            // is a linear scan; build a name->body map once and rebuild only
            // when the scene changes (bodies are stable within a scene).
            private readonly Dictionary<string, CelestialBody> bodyByName =
                new Dictionary<string, CelestialBody>(StringComparer.Ordinal);
            private GameScenes bodyMapScene = (GameScenes)(-1);

            // SEAM-RENDER OBSERVABILITY 3 (docs/dev/design-reaim-launch-hold-seam.md): logging-only latch
            // tracking the last secondary-cycle for which the boundary-overlap second-head ascent leg was
            // first drawn, per recording. Used SOLELY to emit the per-cycle "first-draw" line once (when the
            // additive secondary leg first enqueues this cycle). Does NOT gate or alter any draw - the leg is
            // enqueued by the existing per-leg logic; this only decides whether to LOG the first-draw line.
            private readonly Dictionary<string, long> boundarySecondaryFirstDrawCycle =
                new Dictionary<string, long>(StringComparer.Ordinal);

            // ----------------------------------------------------------------
            // Pan-stability draw split (FIX 1)
            //
            // The polyline mesh is baked by Vectrosity's Draw3D() against
            // PlanetariumCamera.Camera's CURRENT matrix. At [DefaultExecutionOrder(-50)]
            // the decide pass runs BEFORE the map camera commits its pan for the
            // frame, so a Draw3D() here lags the camera by one frame during an
            // active pan (the line wobbles, settling when the pan stops). To fix
            // that WITHOUT disturbing the ownership-publish-at--50 contract that
            // GhostOrbitLinePatch (order 0) depends on, the per-frame decide
            // (ownership publish + head-UT gate + body resolve) stays at -50 and
            // ONLY the point-recompute + Draw3D + deactivation sweep move to a
            // Camera.onPreCull pass filtered to the map camera (the proven repo
            // slot - ParsekFlight.OnCameraPreCull - with a hard "after every
            // LateUpdate" guarantee, so it sees the committed pan).
            //
            // The decide pass enqueues a PendingLegDraw per will-draw leg; the
            // onPreCull pass dequeues them and runs the real TryDrawLeg /
            // TryDrawOwnedLeg + the deactivation sweep. Both read only frame-stable
            // cached state (polylineCache, body transforms, ScaledSpace scale),
            // none camera-dependent, so they are safe in the later slot.
            // ----------------------------------------------------------------
            private struct PendingLegDraw
            {
                public string recordingId;   // polylineCache key
                public int legIndex;         // index into set.legs
                public CelestialBody body;   // resolved in the decide pass
                public Recording rec;        // for the conic anchor
                public bool ownedByTreatment;
                public uint ghostPid;        // for TryDrawOwnedLeg
                // The map's vessel type filter hides the ship this line belongs to
                // (TagFilteredLines): decided like any other, never drawn.
                public bool filteredOut;
                // Step 3 B' (forward additive pass): a leg enqueued as part of the FORWARD chain ahead of
                // the icon. The forward legs draw identically (same TryDrawLeg) but are EXCLUDED from the
                // anyDrawn / ownership accounting, so they NEVER flip drewNonOrbitalLegRecordings (the
                // CRITICAL Step 3 ownership prerequisite: forward draws must not suppress the current arc).
                public bool forward;
                // Playtest-7 past/future split: PAST run legs must anchor (a past body-fixed leg would
                // rotate-sweep into the inertial line behind the icon - the playtest-5 rule); FUTURE run
                // legs draw regardless (anchored when possible, body-fixed otherwise - the Duna landing
                // descent), connected to the inertial run by the seam bridges.
                public bool requireConicAnchor;
                // A forward leg after an orbit (todo MAP-FORWARD-ONESIDED-LEG-ROTATED): the seconds
                // of the body's spin it is turned forward by, so it meets the conic's end
                // (ForwardLegSeamSpinSeconds). 0 for every other leg.
                public double seamSpinSeconds;
                // A coast on one orbit, or a stretch that leads into an orbit, with no conic of its
                // own recording on both sides (design-map-lines-by-section.md 3.8,
                // DecideLegInSpace): every sample is drawn where it was in space, at the body's
                // rotation of its own UT against the head's (inSpaceHeadUT), so the stretch lies on
                // the orbit around it or ends on the one after it.
                public bool inSpace;
                public double inSpaceHeadUT;
                // The ship's own leg in a loop (IsDrawnAsFlown): placed from clipHeadUT by its own samples, not
                // fitted between the orbits on both sides of it.
                public bool asFlown;
                // Phase 5b: evaluate the orbit<->landing G1 tangent seam after this leg draws (the
                // stitched descent member's seam-entry leg, owned draw, tracing on - the pure gate
                // CrossMemberSeamStitcher.ShouldEvaluateTangentSeamAtDraw). The tangents exist only at
                // the DRAW site (a RenderSegment carries no points), so the Tier-C
                // rigid-seam-tangent-discontinuity raise is wired here.
                public bool evalTangentSeam;
                // Partial leg draw (design-map-lines-by-section.md 3.2): the UT range of the leg to
                // draw (NaN = the leg's own end). A forward leg carries its clip from the enqueue; a
                // head-gated leg asks for one (clipHead, at clipHeadUT) and ApplyHeadLegClips fills it
                // after the walk from the run answer the forward pass stored. No clip = the whole leg.
                public bool hasClip;
                public double clipFromUT;
                public double clipToUT;
                public bool clipHead;
                public double clipHeadUT;
                // Loop turn-back (todo LOOP-BODY-FIXED-PHASE-MISMATCH): seconds of the leg body's
                // spin the body-fixed points are turned back by, so an off-rails stretch near an
                // orbit-only body draws with its orbit in a looped replay, and any body-fixed leg of
                // a retimed coast (the phasing knob) where the flight ghost flies it. 0 for every
                // other leg.
                public BodyFixedTurn turnBackSeconds;
                // The same placement's turn-back inputs: a Relative-shadow sample of the leg turns
                // iff its section's anchor is drawn turned (LoopTurnBack.AnchoredBodyFixedShiftFor).
                public LoopTurnBack turnBack;
                // The segment list the conic anchor and the head publish bracket the leg with: a
                // arrival-turned re-aim window's turned list for a leg on its target body (todo
                // MAP-REAIM-LANDING-LEG-UNTURNED, SelectLegAnchorSegments), a departure-turned one's for
                // a leg on its launch planet, null (the recording's own
                // segments) for every other leg.
                public List<OrbitSegment> anchorSegments;
            }
            private readonly List<PendingLegDraw> pendingDraws = new List<PendingLegDraw>();
            private int pendingDrawsFrame = -1;

            // The loop turn-back's orbit-only bodies per replayed set (todo
            // LOOP-BODY-FIXED-PHASE-MISMATCH), rebuilt when the committed list or the loop units
            // change; BeginFrame at the top of every walk.
            private readonly LoopTurnBackBodiesCache loopTurnBackCache =
                new LoopTurnBackBodiesCache();

            /// <summary>
            /// The turn on <paramref name="bodyName"/> a leg drawn for the replay head at
            /// <paramref name="headUT"/> is turned back by: the replay offset (live minus head) for an
            /// orbit-only body of a looped recording's replayed set, the phasing knob's shift for any
            /// other body of a loop whose coast was retimed, 0 otherwise (a non-loop head is the live
            /// UT, so the offset is 0 and the leg draws byte-identically). Logs the turn-back once per
            /// recording and body, rate-limited.
            /// </summary>
            private BodyFixedTurn ResolveLegTurnBackSeconds(
                int recordingIndex, string recordingId, string bodyName, CelestialBody body,
                double currentUT, double headUT, IReadOnlyList<Recording> committed,
                GhostPlaybackLogic.LoopUnitSet loopUnits, double legUT)
            {
                LoopTurnBack turnBack = ResolveLegLoopTurnBack(
                    recordingIndex, currentUT, headUT, committed, loopUnits, legUT);
                BodyFixedTurn turn = GhostPlaybackLogic.MapBodyFixedShiftSeconds(turnBack, bodyName);
                if (!turn.IsNone)
                    GhostPlaybackLogic.LogLoopTurnBackApplied(turnBack.Bodies, "polyline", recordingId,
                        bodyName, turn.Seconds,
                        GhostPlaybackLogic.LoopTurnBackDegrees(
                            turn.Seconds, TrajectoryMath.FrameTransform.ResolveRotationPeriod(body)));
                return turn;
            }

            // A leg lies on one side of a wait in orbit; its middle says which.
            private static double FlownAt(in LegPolyline leg) => 0.5 * (leg.startUT + leg.endUT);

            /// <summary>The loop turn-back of the replay head at <paramref name="headUT"/>
            /// (default for a non-loop head), for the leg's Relative-shadow samples.
            /// <paramref name="legUT"/>: when the leg was flown, NaN for the head itself.</summary>
            private LoopTurnBack ResolveLegLoopTurnBack(
                int recordingIndex, double currentUT, double headUT, IReadOnlyList<Recording> committed,
                GhostPlaybackLogic.LoopUnitSet loopUnits, double legUT = double.NaN)
            {
                return GhostPlaybackLogic.ResolveSampleLoopTurnBack(
                    recordingIndex, currentUT, headUT, committed, loopUnits, loopTurnBackCache).For(legUT);
            }

            /// <summary>READ-ONLY view of the walk-completed stamp for
            /// <see cref="DidOwnershipPublishRunOnFrame"/> (the enclosing type cannot reach a nested
            /// type's private field). Same question <c>OnMapCameraPreCull</c> asks one slot later:
            /// did THIS frame's LateUpdate reach its epilogue, where the ownership publish lives?
            /// No setter - the stamp stays single-writer inside the walk.</summary>
            internal int PendingDrawsFrame => pendingDrawsFrame;

            /// <summary>READ-ONLY: is the arc the head of this map vessel sits on queued for this
            /// frame's draw pass (<see cref="PendingForwardArcDraw.currentArcPid"/>)?</summary>
            internal bool HasPendingCurrentArc(uint pid)
            {
                for (int i = 0; i < pendingForwardArcs.Count; i++)
                    if (pendingForwardArcs[i].currentArcPid == pid) return true;
                return false;
            }

            // Step 3 C (forward additive pass): forward-ARC draws decided this frame, drawn in the same
            // post-pan onPreCull slot as the legs. Each entry is a (recordingId, arcIndex) into
            // forwardArcCache; the arc geometry is already sampled (cache-key-gated) so the draw pass just
            // reactivates + Draw3D's the cached line. Forward arcs never touch drewNonOrbitalLegRecordings.
            private struct PendingForwardArcDraw
            {
                public string recordingId;
                public int arcIndex;
                // SEAM BRIDGE (playtest 6): when this arc is a bridge's NEXT-side target, its draw
                // range starts at the bridge's join sample (TrimArcUnderBridge) so the bridge
                // REPLACES the arc's lead-in (never a double line). 0 = draw from the first sample.
                public int drawStartIndex;
                // SEAM BRIDGE (playtest 7): when this arc is a bridge's PREV-side source, its draw
                // range ends at (len-1 - join sample) so the bridge REPLACES the arc's tail.
                // -1 = draw to the last sample.
                public int drawEndIndex;
                // A bridge that joins between two of this arc's samples: the arc's first
                // (joinsAtStart) or last (joinsAtEnd) drawn vertex is drawn at the join, in metres
                // from the body (TrimArcToJoinPoint).
                public bool joinsAtStart;
                public Vector3d startJoin;
                public bool joinsAtEnd;
                public Vector3d endJoin;
                // The head's own arc of a member with a map vessel (map icons plan step 7): drawn
                // only on a frame whose placement record says the vessel's stock line is not shown
                // (ShouldForwardDrawCurrentArc, read in the draw pass, after the placement pass has
                // decided this frame). 0 = an arc drawn unconditionally.
                public uint currentArcPid;
                // For a currentArcPid arc only: the member's recording id and the arc set's cache
                // key, so the draw pass logs the arc's clip when it draws it (the decide pass does
                // not for it: IsRunArcDecidedAtSelection).
                public string memberRecordingId;
                public string arcCacheKey;
                // The map's vessel type filter hides the ship this line belongs to
                // (TagFilteredLines): decided like any other, never drawn.
                public bool filteredOut;
            }
            private readonly List<PendingForwardArcDraw> pendingForwardArcs =
                new List<PendingForwardArcDraw>();

            // SEAM BRIDGE pending draws (playtest 6, generalized playtest 7): decided in the -50 pass
            // alongside the run legs/arcs, drawn in the post-pan onPreCull slot AFTER the legs (whose
            // fresh scratchScaledSpace supplies each bridge's leg-side endpoint) and the arcs. One
            // entry per (drawn body-fixed leg, side) that passed the adjacency + angle + signed-gap
            // gates - the Duna descent legs carry a start-side AND an end-side bridge simultaneously.
            private struct PendingBridgeDraw
            {
                public string legRecordingId;
                public int legIndex;
                public bool atLegStart;      // true: prev-conic-end -> leg start; false: leg end -> next-conic-start
                public string arcRecordingId; // cached forward-arc source (null when on-demand sampled)
                public int arcIndex;          // cached forward-arc index (-1 when on-demand sampled)
                public string sampleKeyRecordingId; // on-demand source: owning recording id
                public OrbitSegment sampleSegment;  // on-demand source: the conic to sample
                // Index into pendingForwardArcs whose draw range gets clipped at the join sample,
                // applied ONLY when this bridge actually DRAWS (review MINOR-2: a decide-time clip
                // with a failed bridge draw left a one-frame hole in the arc). -1 = no clip.
                public int clipArcPendingIndex;
                // Recorded seconds between the leg's seam UT and the conic's seam UT (>= 0): the
                // conic's travel over it lengthens the bridge (ComputeBridgeJoinLength).
                public double seamTimeGapSeconds;
                // The map's vessel type filter hides the ship this line belongs to
                // (TagFilteredLines): decided like any other, never drawn.
                public bool filteredOut;
            }
            private readonly List<PendingBridgeDraw> pendingBridges = new List<PendingBridgeDraw>();
            private int pendingBridgeFrame = -1;

            // Drawn body-fixed legs of the chain being decided (bridge candidates): filled per chain
            // pass, consumed by DecideSeamBridges within the same call.
            private struct BridgeLegCandidate
            {
                public string recordingId;
                public Recording rec;
                public int legIndex;
                public double startUT;
                public double endUT;
                public string bodyName;
                // The leg's group clip this frame (design 3.6): a bridge only leaves a drawn end.
                public bool hasClip;
                public double clipFromUT;
                public double clipToUT;
            }
            private readonly List<BridgeLegCandidate> bridgeLegScratch = new List<BridgeLegCandidate>();
            // Per chain-run member: does one of its legs hold the head (AddHeadLegBridgeCandidate)?
            private readonly List<bool> headLegHoldsScratch = new List<bool>();

            // Flat UT-span projection of bridgeLegScratch (body + start/end UT) for the pure
            // intervening-continuation-leg predicate, rebuilt once per DecideSeamBridges call. Reusable
            // per-Driver buffer (single-threaded LateUpdate decide pass).
            private readonly List<BridgeLegSpan> bridgeLegSpanScratch = new List<BridgeLegSpan>();

            // Reusable scratches for the bridge geometry (fixed size: merge count + 1): the arc-side
            // sample slice (lead-in forward / tail reversed, index growing away from the seam) and
            // the curve's output points.
            private readonly Vector3d[] bridgeArcSliceScratch = new Vector3d[BridgeMergeSampleCount + 1];
            private readonly Vector3d[] bridgePointScratch = new Vector3d[BridgeMergeSampleCount + 1];

            // Per-Driver reusable scratch buffer for the forward-arc index selection (forward-render review
            // finding): SelectForwardArcSegmentIndices runs once per leg-bearing recording per frame on the
            // multi-ghost path, so the fill-into-buffer overload clears + refills this single list instead of
            // allocating a fresh List<int> each call. Single-threaded per Driver instance (LateUpdate decide
            // pass), so one shared scratch is safe; consumed immediately within DecideForwardWindowForRecording.
            private readonly List<int> forwardArcIndexScratch = new List<int>();

            // Live conic gap-fill sampler (playtest-12 straight-chord fix): cached delegate instance so
            // the per-frame RefreshForRecording calls never allocate a fresh delegate. Bound in Awake.
            private ConicGapSampler liveGapSampler;

            // Chain-aware run scratch (playtest-4 chain-boundary fix): one render run spans every
            // member of a recording CHAIN, but the per-recording walk only reaches the VISIBLE member
            // (looped-chain siblings are renderHidden), so the run pass resolves the sibling members'
            // effective segments + leg caches itself. Per-Driver reusable buffers, consumed
            // synchronously within DecideForwardWindowForRecording (single-threaded LateUpdate decide
            // pass, one chain at a time), so shared scratch is safe.
            private readonly List<(int index, Recording rec)> chainRunMemberScratch =
                new List<(int index, Recording rec)>();
            // MAP-FORWARD-LINE-OF-LIVE-VESSEL: this frame's per-index answer of the shared
            // "does this recording play a ghost the player could see" decision
            // (GhostPlaybackLogic.ResolveMapLineGhostHideReasonForRecording), resolved lazily once per
            // index per frame (the walk and the run's member-at-head test both read it), plus the
            // last reason logged per recording so the hide is logged on change only.
            private MapLineGhostHideReason[] mapLineHideByIndex = new MapLineGhostHideReason[0];
            private bool[] mapLineHideResolved = new bool[0];
            private IReadOnlyList<Recording> mapLineHideCommitted;
            private GhostPlaybackLogic.LoopUnitSet mapLineHideLoopUnits;
            private double mapLineHideUT;
            private readonly Dictionary<string, MapLineGhostHideReason> mapLineHideLogged =
                new Dictionary<string, MapLineGhostHideReason>(StringComparer.Ordinal);
            // The first walk frame of a scene collects its answers into one summary line instead of
            // a line per recording (FormatMapLineSceneEntrySummary).
            private bool mapLineHideSceneEntryPending = true;
            private Func<int, Recording, bool> isMapLineShown;
            private int mapLineHideEntryShown, mapLineHideEntryHistorical, mapLineHideEntryExternal,
                mapLineHideEntryPredictedTail;
            private readonly List<string> mapLineHideEntryHiddenIds = new List<string>();
            // The flight scene's own suppression set (finding 3 of MAP-FORWARD-LINE-OF-LIVE-VESSEL):
            // the Tracking Station's cached set is refreshed only by the Tracking Station, so in
            // FLIGHT it was whatever the last visit there left. Recomputed here on the Tracking
            // Station's own cadence and on every committed-list change.
            private HashSet<string> flightSuppressedIds = new HashSet<string>(StringComparer.Ordinal);
            private int flightSuppressedStateVersion = int.MinValue;
            private float flightSuppressedNextRefreshTime = float.NegativeInfinity;
            // The map group lookup of this frame's scene controller (design-map-lines-by-section.md
            // 2.2): the head's group decides the forward window (3.1), so it is read every frame,
            // whatever the log level. Null only before a controller is awake.
            private MapGroupLookup frameMapGroupLookup;
            // The chain run's members in the order the lookup asks them (the member holding the
            // head first, 2.6); refilled per run, consumed synchronously.
            private readonly List<MapGroupCandidate> mapGroupCandidateScratch = new List<MapGroupCandidate>();
            // This frame's run answer per chain run member (design 3.2): the forward pass stores the
            // ForwardRunWindow that decided the run's window, and the head-gated legs of every member
            // read their clip from it after the walk, so the window and both leg callers share the
            // one group resolve of the run. The arc Prefix reads the same answer, for the same
            // frame only (GetRunArcAnswer, design 3.3 step 6), with the map vessel whose stock line
            // the stay test counted as drawn whole (StockLinePid, 0: none) and the shape of the conic
            // it read (StaySma / StayEcc), so the Prefix follows the same decision on that conic only.
            // Cleared at the top of every LateUpdate.
            internal struct RunLegClipEntry
            {
                public ForwardRunWindow Window;
                public double HeadUT;
                public int Frame;
                public uint StockLinePid;
                public double StaySma;
                public double StayEcc;
            }
            private readonly Dictionary<string, RunLegClipEntry> runLegClips =
                new Dictionary<string, RunLegClipEntry>(StringComparer.Ordinal);
            // The line-run line's (LogLineRun) composed rate-limit key per recording id.
            private readonly Dictionary<string, string> lineRunLogKeys =
                new Dictionary<string, string>(StringComparer.Ordinal);
            // The not-started line's (LogRunNotStarted) composed rate-limit key per recording id.
            private readonly Dictionary<string, string> notStartedLogKeys =
                new Dictionary<string, string>(StringComparer.Ordinal);
            // Every chain's data start, taken at most once per walk, by the first recording that asks.
            private readonly Dictionary<string, ChainDataStart> chainDataStarts =
                new Dictionary<string, ChainDataStart>(StringComparer.Ordinal);
            private bool chainDataStartsTaken;
            // The Leg clipped: line's composed rate-limit key per recording id (the Render run:
            // pattern above), so a steady clip allocates nothing.
            private readonly Dictionary<string, string> legClipLogKeys =
                new Dictionary<string, string>(StringComparer.Ordinal);
            // The Render run: line's composed rate-limit key per recording id, built once; cleared
            // whole when it reaches the cap, so a long session's ids cannot grow it without bound.
            private readonly Dictionary<string, string> renderRunLogKeys =
                new Dictionary<string, string>(StringComparer.Ordinal);
            private const int RenderRunLogKeyCap = 4096;
            private readonly List<List<OrbitSegment>> chainRunMemberSegsScratch =
                new List<List<OrbitSegment>>();
            private readonly List<long> chainRunMemberReaimScratch = new List<long>();
            private readonly List<ulong> chainRunMemberReaimDigestScratch = new List<ulong>();
            // Per-member loop turn-back at the run's head, parallel to chainRunMemberSegsScratch:
            // the R4b map conic turn of a looped ground-ending predicted tail reads its offset.
            private readonly List<LoopTurnBack> chainRunMemberTurnBackScratch = new List<LoopTurnBack>();
            // The cycle of the copy the forward pass is drawing for: the slot's own, or the
            // early-launching next copy's, whose window's orbits differ from the primary's.
            private long runCopyCycle = GhostPlaybackLogic.PrimaryCopyCycle;
            private readonly List<OrbitSegment> chainRunConcatScratch = new List<OrbitSegment>();
            // Every recorded segment of the run's members (plus their coast bridges), for the
            // forward seam turn (ResolveForwardLegSeamUT): recorded time, uncoalesced.
            private readonly List<OrbitSegment> chainRunSeamSegsScratch = new List<OrbitSegment>();

            // Chains whose run was already decided this frame: the run is computed ONCE per chain per
            // frame, by the first non-hidden member the walk reaches (for a looped chain that is
            // exactly the active member). Later visible members of the same chain skip, which also
            // prevents double-enqueueing the same run legs/arcs for historical non-loop chains where
            // every member passes the renderHidden gate. Cleared at the top of every LateUpdate.
            private readonly HashSet<string> chainRunProcessedThisFrame =
                new HashSet<string>(StringComparer.Ordinal);

            // Recordings the walk skipped for having no traced legs this frame (7.4 row 7): each
            // enters the forward pass once, after the walk, so a chain member with legs (walked
            // in any order) decides its chain's run first. Cleared at the top of every LateUpdate.
            private struct LeglessRunCandidate
            {
                public int Index;
                public Recording Rec;
                public double HeadUT;
            }
            private readonly List<LeglessRunCandidate> leglessRunScratch = new List<LeglessRunCandidate>();

            // Composed keys per recording id, built once (a steady frame builds no string): the
            // stay ellipse's forwardArcCache key and the three step 7 log lines' rate keys.
            private readonly Dictionary<string, string> stayEllipseDictKeys =
                new Dictionary<string, string>(StringComparer.Ordinal);
            private readonly Dictionary<string, string> forwardArcClipLogKeys =
                new Dictionary<string, string>(StringComparer.Ordinal);
            private readonly Dictionary<string, string> stayEllipseLogKeys =
                new Dictionary<string, string>(StringComparer.Ordinal);
            private readonly Dictionary<string, string> leglessFallbackLogKeys =
                new Dictionary<string, string>(StringComparer.Ordinal);

            // De-dupe: onPreCull can fire more than once per frame (multiple
            // cameras), but the map camera filter + this frame guard keep the
            // draw pass to exactly one run per frame.
            private int precullDrawnFrame = -1;
            // The target layer the decide pass resolved; carried so the onPreCull
            // draw pass uses the identical value without re-deriving it.
            private int pendingTargetLayer = 31;
            // Diagnostic: legs the most recent onPreCull deactivation sweep hid.
            // Read back by the next LateUpdate summary (the sweep no longer runs
            // in LateUpdate).
            private int lastSweepDeactivatedCount;

            void Awake()
            {
                if (instance != null)
                {
                    Destroy(gameObject);
                    return;
                }
                instance = this;
                DontDestroyOnLoad(gameObject);
                // Cached delegate so per-frame RefreshForRecording calls never allocate (playtest 12).
                liveGapSampler = SampleConicBodyFixedAtUT;
                GameEvents.onGameStateLoad.Add(OnGameStateLoad);
                GameEvents.onLevelWasLoaded.Add(HandleLevelWasLoaded);
                // Pan-stability (FIX 1): the actual point recompute + Draw3D run in this hook AFTER the
                // map camera commits its pan, so the mesh no longer lags the camera by one frame. The
                // decide pass (ownership publish + head-UT gate) stays at -50 in LateUpdate.
                Camera.onPreCull += OnMapCameraPreCull;
                ParsekLog.Verbose(DriverTag,
                    "GhostTrajectoryPolylineRenderer.Driver awake (DDOL singleton)");
            }

            void OnDestroy()
            {
                if (instance == this)
                {
                    instance = null;
                    GameEvents.onGameStateLoad.Remove(OnGameStateLoad);
                    GameEvents.onLevelWasLoaded.Remove(HandleLevelWasLoaded);
                    Camera.onPreCull -= OnMapCameraPreCull;
                    ParsekLog.Verbose(DriverTag,
                        "GhostTrajectoryPolylineRenderer.Driver destroyed");
                }
            }

            /// <summary>
            /// Drops the cached per-scene controller + body-name map on every
            /// scene load so the next LateUpdate re-resolves them once for the
            /// new scene (MINOR-1 / MINOR-2). The DDOL Driver outlives scene
            /// transitions, so a stale controller from the previous scene must
            /// not be reused.
            ///
            /// Named HandleLevelWasLoaded (not OnLevelWasLoaded) to avoid colliding
            /// with Unity's deprecated magic message of that name: Unity scans
            /// MonoBehaviours for a method called OnLevelWasLoaded and, finding our
            /// GameScenes-typed handler instead of the magic int signature, logs a
            /// spurious "[ERR] Script error: OnLevelWasLoaded" on every scene load.
            /// The real subscription is the KSP GameEvent GameEvents.onLevelWasLoaded.
            /// </summary>
            private void HandleLevelWasLoaded(GameScenes scene)
            {
                cachedControllerScene = (GameScenes)(-1);
                cachedTsController = null;
                cachedFlightController = null;
                bodyMapScene = (GameScenes)(-1);
                bodyByName.Clear();
                // The ghost-visibility answers are logged once per recording per scene, and the
                // flight suppression set is recomputed on the next FLIGHT frame.
                mapLineHideLogged.Clear();
                GhostMapFilter.ForgetLines();
                mapLineHideSceneEntryPending = true;
                flightSuppressedStateVersion = int.MinValue;

                // Flush the marker hold cache on every scene switch: a held on-line WORLD position from
                // the previous scene must never glue a marker in the new scene. The per-frame deactivation
                // sweep does not touch this cache (it is consumed in OnGUI, after the sweep), so flush it
                // here on the same lifecycle as the controller / body-map drops. The pending-draw handoff
                // is reset too so a half-decided frame from the prior scene cannot draw into the new one.
                lastGoodOnLine.Clear();
                pendingDraws.Clear();
                pendingForwardArcs.Clear();
                pendingDrawsFrame = -1;
                precullDrawnFrame = -1;
                pendingBridges.Clear();
                pendingBridgeFrame = -1;
                ClearPublishedHeads();
            }

            /// <summary>
            /// Cross-save guard (§1.4 / §6 MAJOR-3). <c>ParsekScenario.OnLoad</c>
            /// rebuilds the committed store; a same-RecordingId
            /// in the next-loaded save would otherwise hit the stale cache.
            /// The XOR-of-UTs content hash is byte-stable across a load
            /// round-trip, so a content-hash gate alone cannot flush. Drop
            /// every cached entry + destroy the underlying Vectrosity
            /// GameObjects here so the next per-frame walk rebuilds from
            /// scratch.
            /// </summary>
            private void OnGameStateLoad(ConfigNode node)
            {
                ParsekLog.Verbose(DriverTag,
                    "Polyline driver: onGameStateLoad -> Clear() (cross-save flush)");
                Clear();
                // Drop any half-decided draw handoff so the onPreCull pass cannot draw a freed leg into
                // the next-loaded save before the next LateUpdate re-decides.
                pendingDraws.Clear();
                pendingForwardArcs.Clear();
                pendingDrawsFrame = -1;
                precullDrawnFrame = -1;
                pendingBridges.Clear();
                pendingBridgeFrame = -1;
                ClearPublishedHeads();
            }

            void LateUpdate()
            {
                // Publish-set for GhostMapPresence orbit suppression: clear FIRST,
                // before any early return, so it reflects only recordings whose
                // non-orbital leg actually draws this frame (empty when the
                // polyline is off / not in map view / wrong scene). 8b.2 / 8e S3b:
                // the actual-draw set repopulates only on an actual draw this frame,
                // so a stale ownership can never leak a hidden proto into the next phase.
                drewNonOrbitalLegRecordings.Clear();
                NoteMapLinesBack();

                // Phase 8e S0 (PURELY ADDITIVE diagnostics): clear this frame's coverage-closure sets on
                // the SAME pre-early-return lifecycle as the ownership sets, so they reflect only the
                // recordings this frame's walk draws (empty when the polyline is off / not in map view /
                // wrong scene). Only touched in tracing mode (the populate site below is IsEnabled-gated),
                // but the clear is unconditional + cheap so a tracing toggle mid-session never leaves a
                // stale drawn/coverage entry behind for the probe to misread.
                GhostMapPresence.ClearFrameCoverageSets();

                // Pan-stability (FIX 1): drop last frame's pending-draw handoff before any early return,
                // so a frame that bails (wrong scene / not in map view / no controller) leaves nothing for
                // the onPreCull pass to draw. The pending list is repopulated below only for legs that
                // WILL draw this frame; the onPreCull pass keys on pendingDrawsFrame == Time.frameCount.
                pendingDraws.Clear();
                pendingForwardArcs.Clear();
                pendingDrawsFrame = -1;
                pendingBridges.Clear();
                pendingBridgeFrame = -1;
                // Chain-run dedupe set is per-frame: each chain's run is decided once per LateUpdate.
                chainRunProcessedThisFrame.Clear();
                BeginFilterTags();
                runLegClips.Clear();
                leglessRunScratch.Clear();
                // The published heads (map icons plan step 5) live one frame: dropped here, before
                // any early return, so a frame that bails publishes nothing.
                ClearPublishedHeads();

                // Scene gate: v1 ships TRACKSTATION + FLIGHT only (§1.1).
                var scene = HighLogic.LoadedScene;
                if (scene != GameScenes.TRACKSTATION && scene != GameScenes.FLIGHT)
                    return;

                // S9 game-mode gate: no ghost polylines in a mission / scenario game.
                if (ParsekGameModeGate.IsInertForCurrentGame) return;

                if (!MapView.MapIsEnabled) return;

                // Pull the per-frame filter inputs ONCE, outside the loop. The Tracking Station's
                // set is its own lifecycle tick's; FLIGHT computes its own (MAP-FORWARD-LINE-OF-LIVE-VESSEL
                // finding 3: the cached set is written only by the Tracking Station).
                var suppressed = SelectPolylineSuppressedIds(
                    scene,
                    GhostMapPresence.CachedTrackingStationSuppressedIds,
                    scene == GameScenes.FLIGHT ? RefreshFlightSuppressedIds() : null);
                // Layer 31 ALWAYS, matching stock map orbit lines. KSP's
                // OrbitRendererBase keeps layerMask=31 (never reassigned) and
                // puts every orbit VectorLine on it (decompiled
                // OrbitRendererBase: `protected int layerMask = 31;` +
                // `l.rectTransform.gameObject.layer = layerMask;`), regardless of
                // MapView.Draw3DLines. The earlier `Draw3DLines ? 24 : 31` put the
                // polyline on layer 24 (the map-NODE/icon layer, used by
                // MapNode.Create(..., 24, ...)) whenever 3D lines were on: the
                // flight map camera happens to render layer 24, but the Tracking
                // Station map camera does not, so the polyline drew (drawn=1 in the
                // log) yet was invisible in the TS. Since the polyline always uses
                // Draw3D(), it belongs on the same 3D orbit-line layer stock uses in
                // both scenes.
                const int targetLayer = 31;
                double currentUT = Planetarium.GetUniversalTime();
                int drawFrame = Time.frameCount;

                // Resolve cachedLoopUnits per-scene. The underlying field
                // is a private per-scene instance member on two
                // different MonoBehaviours; the DDOL singleton Driver has
                // no direct handle, so it looks up the matching scene
                // controller and reads through the internal
                // CurrentCachedLoopUnits accessor. The controller is cached
                // and only re-resolved when null or on a scene change
                // (MINOR-1). Transitional frames before the controller's
                // Awake DEFER the draw rather than substituting
                // LoopUnitSet.Empty (Empty would defeat the renderHidden
                // filter).
                GhostPlaybackLogic.LoopUnitSet loopUnits;
                if (scene == GameScenes.TRACKSTATION)
                {
                    var tsCtl = ResolveTrackingStationController(scene);
                    if (tsCtl == null)
                    {
                        ParsekLog.VerboseRateLimited(DriverTag,
                            "polyline-defer-ts-controller",
                            "Deferring polyline draw: ParsekTrackingStation not yet awake.",
                            5.0);
                        return;
                    }
                    loopUnits = tsCtl.CurrentCachedLoopUnits;
                    frameMapGroupLookup = tsCtl.CurrentMapGroupLookup;
                }
                else // FLIGHT
                {
                    var flCtl = ResolveFlightController(scene);
                    if (flCtl == null)
                    {
                        ParsekLog.VerboseRateLimited(DriverTag,
                            "polyline-defer-flight-controller",
                            "Deferring polyline draw: ParsekFlight not yet awake.",
                            5.0);
                        return;
                    }
                    loopUnits = flCtl.CurrentCachedLoopUnits;
                    frameMapGroupLookup = flCtl.CurrentMapGroupLookup;
                }

                // FIX #27: per-body surface provider for the cover exclusion.
                // Built once per frame from the per-scene body map (so the pure
                // builder never calls FlightGlobals). The map is rebuilt lazily
                // per scene inside ResolveBodyByName; ensure it is populated here
                // so RefreshForRecording can resolve below-surface segments.
                EnsureBodyMap(scene);
                BodySurfaceProvider surface = ResolveBodySurface;

                // [ERS-exempt] Driver walks the raw committed list and the rows of
                // further ships after it (PlaybackRows) directly: atmospheric-only recordings are absent from
                // the ghost-bearing / pending-create iterators that
                // GhostMapPresence and ParsekPlaybackPolicy use, so the
                // polyline must reach the raw committed list.
                //
                // ---- Phase 5b FENCE (migration plan section 7, 5b): the walk is RETAINED ----
                // The plan's original "delete the autonomous Driver ownership walk" was re-scoped at 5b
                // after mapping the populations end-to-end: this walk is the SINGLE draw host, and it is
                // the only renderer for populations the spine does NOT enumerate:
                //  (1) proto-less pid-0 recordings (debris, and the crash / landed / splashed endings
                //      the terminal gate still keeps without a map vessel; a ghost inside its life
                //      otherwise has a Placed map vessel and a pid; scene.GhostPids never reports
                //      the pid-0 ones, so no intent is ever stamped),
                //  (2) Driver-direct "bridge" legs the Director classifies StockConic (the re-aim bridge
                //      legs on the conic - the 8b.2 actual-draw decoupling),
                //  (3) the boundary-overlap SECONDARY head legs (deliberately non-owned),
                //  (4) the additive FORWARD legs / forward arcs / seam bridges (predicted-path surfaces),
                // AND the dispatch host for the OWNED TracedPathTreatment.TryDrawOwnedLeg draw itself,
                // AND the sole feeder of drewNonOrbitalLegRecordings (the 8e S3b SOLE ownership source -
                // KEPT). What 5b DID delete here: the walk's direct deorbit-clock reads (now consumed via
                // the CrossMemberSeamStitcher absorb APIs; source-gated) - and it WIRED the Tier-C
                // rigid-seam-tangent evaluation at the owned descent draw. Re-examine this fence whenever
                // the spine learns a population above.
                var committed = PlaybackRows.All;
                int frameDrawn = 0;
                int frameSkippedSuppressed = 0;
                int frameSkippedHidden = 0;
                int frameSkippedStatic = 0;
                int frameSkippedNoLegs = 0;
                int frameSkippedNoBody = 0;
                int frameLegsHeadUtGated = 0;
                // Forward additive pass (Step 3) batch counters: legs + arcs enqueued ahead of the icon
                // this frame, and recordings whose forward pass was skipped because the Director held the
                // ghost in a gap (re-aim trim / interior FlexibleSoi gap).
                int frameForwardLegs = 0;
                int frameForwardArcs = 0;
                int frameForwardSkippedGapHold = 0;
                // MAP-FORWARD-LINE-OF-LIVE-VESSEL: recordings whose ghost the player cannot see now
                // (historical, its vessel live on the predicted tail, external-vessel suppressed).
                int frameSkippedGhostHidden = 0;
                int frameSkippedNotStarted = 0;
                chainDataStartsTaken = false;
                BeginMapLineHideFrame(committed, loopUnits, currentUT);
                loopTurnBackCache.BeginFrame();
                for (int recordingIndex = 0; recordingIndex < committed.Count; recordingIndex++)
                {
                    var rec = DrawnThisFrame(recordingIndex, committed[recordingIndex]);
                    if (rec == null) continue;
                    if (suppressed != null && suppressed.Contains(ShipRowId.Recorded(rec.RecordingId)))
                    {
                        frameSkippedSuppressed++;
                        continue;
                    }

                    // RECORDING-level static filter: debris / no-trajectory /
                    // suppression. This is intentionally NOT the
                    // ClassifyAtmosphericMarkerSkip per-head-UT recording gate
                    // (OrbitSegmentActive / NativeIconActive), which would blink
                    // the WHOLE recording's polyline out the moment a ghost
                    // ProtoVessel or orbit line exists. Instead the polyline is
                    // gated per-LEG on the head UT (in the leg loop below), so
                    // it follows the ghost through each non-orbital phase and
                    // hands off cleanly to the orbit arc during orbital phases.
                    var staticSkip = ClassifyPolylineStaticSkip(rec, suppressed);
                    if (staticSkip != PolylineStaticSkipReason.None)
                    {
                        frameSkippedStatic++;
                        // GUI-P1: one line per recording when the playback tick box starts
                        // hiding its line, not once per frame (the frame aggregate stays in
                        // frameSkippedStatic).
                        if (staticSkip == PolylineStaticSkipReason.PlaybackDisabled)
                            GhostMapPresence.LogMapPresencePlaybackSuppressedOnChange(
                                "polyline", rec.RecordingId, rec.VesselName);
                        continue;
                    }

                    // renderHidden gate (loop-unit visibility): hide the
                    // polyline for a loop unit the marker pass is hiding too.
                    // The returned headUT is the ghost's CURRENT playback
                    // position in this recording's own timeline (loopUT for a
                    // loop member, liveUT otherwise); the per-leg gate below
                    // uses it so the line follows the ghost instead of painting
                    // the whole recorded path at once.
                    // Dual-clock head (docs/dev/plan-launch-boundary-overlap.md 4.1): the PRIMARY head UT (the
                    // continuing instance N, byte-identical to before) PLUS the optional boundary-overlap SECONDARY
                    // head UT (the early-launching instance N+1's in-SOI ascent during the borrow window of a
                    // zero-slack re-aim launch loop). hasSecondaryHead is false for every non-launch-hold member and
                    // every already-aligned loop, so the second-head pass below is dead for them (byte-identical).
                    double headUT = GhostPlaybackLogic.ResolveTrackingStationSampleFrame(
                        recordingIndex,
                        rec.StartUT,
                        rec.EndUT,
                        currentUT,
                        loopUnits,
                        out bool renderHidden,
                        out bool hasSecondaryHead,
                        out double secondaryHeadUT,
                        out long secondaryHeadCycle);

                    // OBSERVABILITY (mapRenderTracing): publish the descent render WINDOW (Loiter = the loiter
                    // orbit, Descent = the descent-to-landing) for this frame so the end-of-frame MapRenderProbe
                    // dumps EVERY rendered map object (orbit lines + polyline legs) during exactly those two
                    // windows - catching extra / stale trajectory lines the per-pid change-based probe misses.
                    // Computed before the renderHidden skip so it fires off whichever member renders this phase
                    // (the transfer member during Loiter, the descent member during Descent). No-op when tracing
                    // is off or this is not a descent-trigger unit member.
                    if (MapRenderTrace.IsEnabled
                        && GhostPlaybackLogic.TryGetDescentUnitRenderPhase(
                            loopUnits, recordingIndex, currentUT, rec.StartUT, rec.EndUT,
                            out Parsek.Reaim.DescentTrigger.DescentHeadPhase descentRenderPhase)
                        && (descentRenderPhase == Parsek.Reaim.DescentTrigger.DescentHeadPhase.Loiter
                            || descentRenderPhase == Parsek.Reaim.DescentTrigger.DescentHeadPhase.Descent))
                    {
                        MapRenderTrace.NoteDescentRenderWindow(
                            Time.frameCount, descentRenderPhase.ToString(), rec.RecordingId);
                    }
                    // PRIMARY-HIDDEN-BUT-SECONDARY-LIVE (launch->escape seam render fix): the primary head can be
                    // hidden (its loopUT is OUTSIDE this member's window - the continuing through-line instance N is
                    // months downstream near the destination, an orbital phase with no in-window non-orbital leg)
                    // while a boundary-overlap SECONDARY is live in this member's own window (the early-launching
                    // instance N+1's in-SOI ascent during the borrow window of a zero-slack re-aim launch loop). The
                    // OLD gate skipped the WHOLE recording on renderHidden, which dropped the launch recording before
                    // the second-head pass below could ever run - the secondary's forward ascent polyline + forward
                    // escape conic never drew. The secondary is NOT keyed on the primary's window: it has its own
                    // in-window leg (its proto-vessel icon + escape conic already render via the SEPARATE
                    // RunOverlapPerInstanceSweep map-presence walk, which has no renderHidden gate). So skip the whole
                    // recording ONLY when the primary is hidden AND there is no live secondary either. When the
                    // primary is hidden but the secondary is live, fall through with primaryRenders=false: the primary
                    // leg loop + primary forward pass are gated off (the primary genuinely has nothing in-window) and
                    // only the secondary second-head + secondary forward pass run. Inert for every non-launch-hold
                    // member / aligned loop (hasSecondaryHead is always false there, so this is the old skip exactly).
                    //
                    // MAP-FORWARD-LINE-OF-LIVE-VESSEL: a recording that plays no ghost the player could
                    // see now draws no line at all - none of its traced legs, its Director-owned
                    // TracedPath leg, its forward run or its leg-less run entry - in FLIGHT and the
                    // Tracking Station alike. The answer is the shared decision the flight engine's
                    // predicates compose (historical never replayed, external-vessel suppressed, the
                    // predicted tail beside its live vessel); a loop is never hidden by it.
                    MapLineGhostHideReason ghostHide = ResolveMapLineHide(recordingIndex, rec);
                    bool ghostVisible = ghostHide == MapLineGhostHideReason.None;
                    DecidePolylineWalkInclusion(
                        ghostVisible: ghostVisible,
                        primaryRenders: !renderHidden, hasSecondary: hasSecondaryHead,
                        out bool skipRecording, out bool primaryRenders, out _);
                    if (skipRecording)
                    {
                        if (!ghostVisible)
                            frameSkippedGhostHidden++;
                        else
                            frameSkippedHidden++;
                        continue;
                    }

                    // A run the head has not reached draws nothing: every leg and the forward pass
                    // below end at the same test. Once its legs are built, neither its content hash
                    // nor its run is worked out again until it starts (todo
                    // PER-FRAME-COSTS-2026-12-22). A loop's member keeps the whole path: its legs
                    // may gate on another head.
                    if (!hasSecondaryHead && polylineCache.ContainsKey(rec.RecordingId)
                        && (loopUnits == null || !loopUnits.IsMember(recordingIndex)))
                    {
                        if (!chainDataStartsTaken)
                        {
                            CollectChainDataStarts(committed, chainDataStarts);
                            chainDataStartsTaken = true;
                        }
                        if (IsRunNotStarted(rec, headUT, chainDataStarts, out ChainDataStart notStarted))
                        {
                            frameSkippedNotStarted++;
                            LogRunNotStarted(rec.RecordingId,
                                GhostMapPresence.GetGhostVesselPidForRecording(recordingIndex), headUT, notStarted);
                            continue;
                        }
                    }

                    RefreshForRecording(rec, surface, liveGapSampler);
                    if (!polylineCache.TryGetValue(rec.RecordingId, out var set)
                        || set.legs == null || set.legs.Length == 0)
                    {
                        frameSkippedNoLegs++;
                        // Its line still gets the run's answer, from the forward pass after the
                        // walk (7.4 row 7); the boundary-overlap secondary keeps today's line.
                        if (primaryRenders)
                            leglessRunScratch.Add(new LeglessRunCandidate
                            {
                                Index = recordingIndex, Rec = rec, HeadUT = headUT,
                            });
                        continue;
                    }

                    // Phase 8b.1: resolve this recording's live ghost map pid ONCE (committed-list
                    // index -> ghost vessel pid; 0 when the recording has no proto-vessel ghost, e.g. an
                    // atmospheric-only recording). The TracedPath treatment ownership decision below is
                    // pid-keyed, the SAME freshness contract the icon-drive / orbit-line patches read to
                    // suppress the stock proto. Resolving here, outside the leg loop, keeps the per-leg
                    // routing cheap. pid 0 (no ghost) is never stamped by the shadow, so those recordings
                    // always take the Driver-direct path.
                    //
                    // Phase 5b: the owned-draw routing reads the single intent-sourced selector
                    // (IsTracedPathOwnedThisFrame == the spine's GhostRenderIntent stamp; the legacy
                    // side-channel was deleted with the cutover flag). A stamped ghost's leg draws via the
                    // OWNED TracedPathTreatment path and the Driver-direct draw stands down for it; the
                    // proto/marker consumers read the SAME selector, so no double-draw, no gap.
                    uint ghostPid = GhostMapPresence.GetGhostVesselPidForRecording(recordingIndex);
                    bool directorOwnsTracedPath =
                        Parsek.MapRender.ShadowRenderDriver.IsTracedPathOwnedThisFrame(ghostPid, drawFrame);

                    bool anyDrawn = false;
                    // Disjoint-leg guard (plan 4.2): the leg index the PRIMARY head landed on this frame (-1 when
                    // none). The boundary-overlap second-head pass below skips this leg so the SAME leg is never
                    // enqueued twice in one frame (it would be a no-op redraw anyway, but the guard keeps the
                    // secondary's head strictly the disjoint in-SOI leg the primary - far downstream - is not on).
                    int primaryDrawnLegIndex = -1;
                    // PRIMARY leg loop runs only when the primary head is in-window (primaryRenders). When the
                    // primary is hidden but a boundary-overlap secondary is live, this is skipped (the primary has
                    // no in-window non-orbital leg - it is the downstream through-line at an orbital phase) and only
                    // the secondary second-head + secondary forward pass below run. primaryRenders is always true for
                    // every non-launch-hold member / aligned loop (renderHidden false there), so this is unchanged.
                    if (primaryRenders)
                    {
                    // I1 (re-aim descent "renders disconnected from the loiter"): for the DESTINATION transfer
                    // member (TransferMemberIndex) of a descent-trigger unit, the deorbit/approach legs that lead
                    // DOWN TO the seam live INSIDE this member (not in the descent set) and would otherwise gate
                    // off entirely - the loiter loopUT sits ~|captureShift| below their recorded UTs, so
                    // ShouldDrawLegAtHeadUT(..., headUT) is false every frame, and during the descent this member
                    // is HIDDEN by the handoff. Resolve a re-anchored deorbit head ONCE (Loiter-phase only); the
                    // per-leg gate below substitutes it for the deorbit-tail legs so they sweep down to the seam
                    // and join the descent member's first head at the trigger. Gated on the EXACT transfer member
                    // (not "every non-descent member"): the owner and every ride-along in a different/unshifted
                    // frame (e.g. a launch-body-orbit probe) have no shifted deorbit tail and must not draw one.
                    // Byte-identical-off for them, for non-re-aim units (hasDeorbitHead false), and for every phase
                    // other than Loiter on the transfer member.
                    //
                    // Phase 5b: the walk consumes this clock EXCLUSIVELY through the Phase-6
                    // CrossMemberSeamStitcher absorb APIs (TryResolveTransferDeorbitTailHead below +
                    // ResolveDeorbitTailLegHead in the leg gate) - the stitcher owns the deorbit clock;
                    // the walk's direct DescentTrigger / span-clock deorbit reads were deleted (a source
                    // gate forbids them in this file). RETAINED (not deleted) because the spine renders
                    // the promoted DescentPhase only from the trigger onward; the LOITER-phase deorbit-
                    // tail sweep on the transfer member has no spine equivalent and would regress on
                    // every looped landing mission if this block died.
                    bool hasDeorbitHead = false;
                    double deorbitHead = double.NaN;
                    double deorbitSeamUT = double.NaN;
                    double deorbitConicEndUT = double.NaN;
                    if (loopUnits != null
                        && loopUnits.TryGetUnitForMember(recordingIndex, out GhostPlaybackLogic.LoopUnit dtUnit)
                        && dtUnit.HasDescentTrigger
                        && recordingIndex == dtUnit.TransferMemberIndex)
                    {
                        hasDeorbitHead = Parsek.MapRender.CrossMemberSeamStitcher.TryResolveTransferDeorbitTailHead(
                            dtUnit, recordingIndex, currentUT, rec.StartUT, rec.EndUT,
                            out deorbitHead, out deorbitConicEndUT, out deorbitSeamUT);
                    }

                    // A re-aim member's recorded legs inside its re-aimed transfer conic are geometry of
                    // the transfer the re-aim replaced (todo LOOP-SUN-LEG-DRAWN-OFF-PATH): skip them, so
                    // the icon stays on the drawn conic instead of jumping to the recorded burn. False
                    // (no test at all) for every member outside a re-aimed window.
                    bool hasReaimLegFilter = TryResolveReaimedLegFilter(
                        recordingIndex, rec, currentUT, loopUnits, out ReaimedLegFilter reaimLegs);
                    // An arrival-turned window's target-body legs anchor on its turned conics (todo
                    // MAP-REAIM-LANDING-LEG-UNTURNED); null for every other member and window.
                    List<OrbitSegment> landingTurnAnchorSegs = GhostMapPresence.ResolveLandingTurnedMapOrbitSegments(
                        recordingIndex, rec.RecordingId, rec.OrbitSegments, currentUT, loopUnits,
                        out TurnedBodies landingTurnBodies);
                    // The same for the launch planet's legs of a window whose departure turned.
                    List<OrbitSegment> launchTurnAnchorSegs = GhostMapPresence.ResolveLaunchTurnedMapOrbitSegments(
                        recordingIndex, rec.RecordingId, rec.OrbitSegments, currentUT, loopUnits,
                        out TurnedBodies launchTurnBody);

                    // A ship that circles stands at an instant of its recorded burn but is off it: the
                    // circling orbit is its line, so the leg that holds the head is not drawn. The same for
                    // one that waits docked on the station's orbit through a stay recorded in samples.
                    bool circles = GhostPlaybackLogic.FliesOffItsSamples(
                        recordingIndex, rec, currentUT, headUT, loopUnits);

                    // In the gap after a burn the leg just flown stays drawn until the next orbit starts.
                    int gapLeg = hasDeorbitHead ? -1 : FindGapLeg(set.legs, headUT,
                        Parsek.MapRender.ShadowRenderDriver.TracedPathEndUTThisFrame(ghostPid, drawFrame));

                    for (int li = 0; li < set.legs.Length && !circles; li++)
                    {
                        var leg = set.legs[li];

                        // Head-UT gate: draw a leg only while the ghost's
                        // current playback position (headUT) is within the leg's
                        // recorded [startUT, endUT] span. Outside it (an orbital
                        // phase, or another leg's window) the leg is skipped and
                        // the deactivation sweep below hides it, so the line
                        // tracks the moving ghost and a multi-leg recording shows
                        // only the single leg it is currently flying instead of
                        // every leg at once.
                        //
                        // I1: a deorbit-tail leg (the contiguous post-shifted-conic destination tail, UT window
                        // conicEnd < legEnd <= seam+eps) on the transfer member gates on the re-anchored
                        // deorbitHead instead of the loop head; every other leg keeps headUT (byte-identical).
                        // Phase 5b: routed through the stitcher's per-leg absorb (it owns the clock).
                        bool deorbitTailLeg = hasDeorbitHead
                            && !double.IsNaN(deorbitConicEndUT) && !double.IsNaN(deorbitSeamUT)
                            && leg.endUT > deorbitConicEndUT;
                        double legHeadUT = Parsek.MapRender.CrossMemberSeamStitcher.ResolveDeorbitTailLegHead(
                            leg.endUT, deorbitSeamUT, 1.0, headUT, deorbitHead, deorbitTailLeg);
                        if (li != gapLeg && !ShouldDrawLegAtHeadUT(leg.startUT, leg.endUT, legHeadUT))
                        {
                            frameLegsHeadUtGated++;
                            continue;
                        }
                        if (hasReaimLegFilter
                            && reaimLegs.Supersedes(rec.OrbitSegments, leg.bodyName, leg.startUT, leg.endUT))
                        {
                            LogLegSupersededByReaimedConic(
                                "head", rec.RecordingId, li, leg.startUT, leg.endUT, leg.bodyName);
                            continue;
                        }

                        CelestialBody body = ResolveBodyByName(scene, leg.bodyName);
                        if (body == null)
                        {
                            ParsekLog.VerboseRateLimited(DriverTag,
                                "polyline-body-missing-" + leg.bodyName,
                                "Polyline body missing for leg, skipping: " + leg.bodyName,
                                5.0);
                            frameSkippedNoBody++;
                            continue;
                        }

                        // Phase 8b routing decision: when the Director owns this ghost's CURRENT
                        // leg as a TracedPath (directorOwnsTracedPath, the pid-keyed
                        // IsTracedPathOwnedThisFrame), the OWNED TracedPathTreatment path is the structural
                        // owner of the leg; otherwise the Driver-direct path draws (the fenced 5b
                        // populations: no fresh TracedPath intent, pid-0 proto-less, StockConic bridges).
                        bool ownedByTreatment = ShouldDrawLegOwnedByTreatment(directorOwnsTracedPath);

                        // Pan-stability split (FIX 1): this decide pass runs at -50, BEFORE the map camera
                        // commits its pan, so it does NOT call Draw3D here (that would lag the camera by a
                        // frame). Instead it (a) decides will-draw via the pure WillLegDraw predicate - the
                        // exact mirror of TryDrawLeg's non-degenerate early returns (body resolved + m>=2;
                        // the body-null skip already continued above), (b) publishes ownership NOW on the
                        // will-draw decision so the order-0 GhostOrbitLinePatch still sees "polyline owns
                        // this phase" this frame, and (c) enqueues a PendingLegDraw the onPreCull pass
                        // dequeues to run the actual point recompute + Draw3D AFTER the pan commits. The
                        // VectorLine inflate + the set.legs[li]=leg write-back move with the draw into the
                        // onPreCull pass (the struct is already in the array by reference; the decide pass
                        // does not mutate it). Will-draw == actual-draw for every real leg, so there is no
                        // decision-without-draw gap (see WillLegDraw + the single-biggest-risk note).
                        bool willDraw = WillLegDraw(leg.PointCount, body != null);
                        if (!willDraw)
                            continue;

                        LoopTurnBack legTurnBack = ResolveLegLoopTurnBack(
                            recordingIndex, currentUT, headUT, committed, loopUnits, FlownAt(leg));
                        pendingDraws.Add(new PendingLegDraw
                        {
                            recordingId = rec.RecordingId,
                            legIndex = li,
                            body = body,
                            rec = rec,
                            ownedByTreatment = ownedByTreatment,
                            ghostPid = ghostPid,
                            // The head's leg is clipped from the run's answer after the walk (3.2);
                            // a deorbit-tail leg gates on its own re-anchored head, so it draws whole.
                            clipHead = !deorbitTailLeg,
                            clipHeadUT = headUT,
                            turnBackSeconds = ResolveLegTurnBackSeconds(
                                recordingIndex, rec.RecordingId, leg.bodyName, body,
                                currentUT, headUT, committed, loopUnits, FlownAt(leg)),
                            turnBack = legTurnBack,
                            // A deorbit-tail leg gates on another head than the one it is turned for.
                            asFlown = IsDrawnAsFlown(!deorbitTailLeg, legTurnBack),
                            anchorSegments = SelectLegAnchorSegments(
                                landingTurnAnchorSegs, landingTurnBodies, launchTurnAnchorSegs, launchTurnBody, leg.bodyName),
                            // Phase 5b tangent-seam wiring: evaluate the orbit<->landing G1 seam after
                            // the draw for the stitched descent member's seam-entry leg (owned draw,
                            // tracing on). Pure gate; false for every other population.
                            evalTangentSeam =
                                Parsek.MapRender.CrossMemberSeamStitcher.ShouldEvaluateTangentSeamAtDraw(
                                    MapRenderTrace.IsEnabled, ownedByTreatment,
                                    IsDescentTriggerMember(recordingIndex, loopUnits), li == 0)
                        });
                        anyDrawn = true;
                        primaryDrawnLegIndex = li;
                    }
                    }

                    TagFilteredLines(ghostPid, rec);

                    // BOUNDARY-OVERLAP second head (docs/dev/plan-launch-boundary-overlap.md 4.1/4.2): the
                    // early-launching instance N+1's in-SOI ascent leg, drawn ADDITIVELY beside the primary leg
                    // during the borrow window. The primary head (instance N, far downstream / near the destination)
                    // and the secondary head (instance N+1, in-SOI ascent) select DISJOINT legs because they are
                    // months apart in recorded-span phase, so the two heads draw two different legs at two different
                    // places. The secondary's leg carries the SECONDARY ghost pid for symmetry with the primary's
                    // owned-leg path, but the leg is NON-owned (ownedByTreatment=false below), so the pid is INERT
                    // here - only TryDrawOwnedLeg consumes PendingLegDraw.ghostPid; TryDrawLeg ignores it. The
                    // secondary's own proto orbit line is hidden by the map-presence path (its overlap-instance
                    // ProtoVessel), NOT by this leg's pid. The leg is EXCLUDED from anyDrawn /
                    // drewNonOrbitalLegRecordings (the primary owns the ownership publish). Same-leg defensive
                    // guard: if both heads land in the same
                    // leg (impossible for an interplanetary transfer - the heliocentric tof is months), draw only the
                    // primary's leg. Inert (hasSecondaryHead false) for every non-launch-hold member / aligned loop.
                    // Resolved once for BOTH the secondary second-head leg pass and the secondary forward pass
                    // below (0 when no overlap-instance ghost exists this frame, which only happens before the
                    // map-presence sweep creates it - the leg still draws, keyed pid 0, no proto to hide).
                    uint secondaryGhostPid = hasSecondaryHead
                        ? GhostMapPresence.GetNewestOverlapInstancePidForRecording(recordingIndex)
                        : 0u;
                    if (hasSecondaryHead)
                    {
                        // Its launch burns meet the orbits of its OWN window, turned or not, never the
                        // primary's: null for a window whose departure did not turn.
                        List<OrbitSegment> secLaunchTurnSegs = GhostMapPresence.ResolveLaunchTurnedMapOrbitSegments(
                            recordingIndex, rec.RecordingId, rec.OrbitSegments, currentUT, loopUnits,
                            out TurnedBodies secLaunchTurnBody, secondaryHeadCycle);
                        for (int li = 0; li < set.legs.Length; li++)
                        {
                            if (li == primaryDrawnLegIndex)
                                continue; // same-leg defensive guard: never enqueue the primary's leg twice
                            var secLeg = set.legs[li];
                            if (!ShouldDrawLegAtHeadUT(secLeg.startUT, secLeg.endUT, secondaryHeadUT))
                                continue;
                            CelestialBody secBody = ResolveBodyByName(scene, secLeg.bodyName);
                            if (secBody == null)
                            {
                                frameSkippedNoBody++;
                                continue;
                            }
                            if (!WillLegDraw(secLeg.PointCount, true))
                                continue;
                            // Additive, NON-ownership leg (mirrors the forward-additive mechanism): the
                            // boundary-overlap secondary leg is NOT owned-by-treatment (it is the raw in-SOI ascent
                            // leg the Driver draws directly) and does NOT publish ownership. It carries the secondary
                            // ghost pid for symmetry, but TryDrawLeg ignores ghostPid on this NON-owned path (only
                            // TryDrawOwnedLeg consumes it); the secondary's proto orbit line is hidden by the
                            // map-presence path, not by this field.
                            pendingDraws.Add(new PendingLegDraw
                            {
                                recordingId = rec.RecordingId,
                                legIndex = li,
                                body = secBody,
                                rec = rec,
                                ownedByTreatment = false,
                                ghostPid = secondaryGhostPid,
                                forward = false,
                                requireConicAnchor = false,
                                turnBackSeconds = ResolveLegTurnBackSeconds(
                                    recordingIndex, rec.RecordingId, secLeg.bodyName, secBody,
                                    currentUT, secondaryHeadUT, committed, loopUnits, FlownAt(secLeg)),
                                turnBack = ResolveLegLoopTurnBack(
                                    recordingIndex, currentUT, secondaryHeadUT, committed, loopUnits, FlownAt(secLeg)),
                                anchorSegments = SelectLegAnchorSegments(
                                    secLaunchTurnSegs, secLaunchTurnBody, secLeg.bodyName),
                            });
                            ParsekLog.VerboseRateLimited(DriverTag,
                                $"polyline-boundary-secondary.{rec.RecordingId}",
                                System.Globalization.CultureInfo.InvariantCulture,
                                $"Polyline boundary-overlap second head: rec={rec.RecordingId} secondaryHeadUT={secondaryHeadUT:F1} " +
                                $"secondaryCycle={secondaryHeadCycle} drewLeg={li} primaryLeg={primaryDrawnLegIndex} " +
                                $"secondaryPid={secondaryGhostPid}",
                                2.0);

                            // SEAM-RENDER OBSERVABILITY 3 (docs/dev/design-reaim-launch-hold-seam.md): the
                            // ascent LINE's first-draw this cycle. Shows whether the secondary's body-fixed
                            // ascent polyline appears AT the clock launch (observability 1's currentUT) even
                            // while the icon/conic map-presence (observability 2) lags behind a pre-Segment gap.
                            // Emitted once per (recording, secondaryCycle) via the logging-only latch (the leg
                            // was already enqueued above; this only decides whether to LOG the first draw).
                            if (!boundarySecondaryFirstDrawCycle.TryGetValue(rec.RecordingId, out long loggedCycle)
                                || loggedCycle != secondaryHeadCycle)
                            {
                                boundarySecondaryFirstDrawCycle[rec.RecordingId] = secondaryHeadCycle;
                                ParsekLog.VerboseRateLimited(DriverTag,
                                    "boundary-overlap-secondary-polyline-first-draw." + rec.RecordingId,
                                    string.Format(System.Globalization.CultureInfo.InvariantCulture,
                                        "boundary-overlap secondary polyline first-draw: currentUT={0:R} headUT={1:R} " +
                                        "secondaryLoopUT={2:R} rec={3} secondaryCycle={4} leg={5}",
                                        currentUT, secondaryHeadUT, secondaryHeadUT, rec.RecordingId, secondaryHeadCycle, li),
                                    2.0);
                            }
                        }
                    }

                    TagFilteredLines(secondaryGhostPid, rec);

                    // Diagnostic (multi-leg / re-aim recordings): the head's position vs the leg windows,
                    // so a non-orbital phase that should draw a polyline but does not (head in a gap
                    // between legs, head stuck/frozen, or head past the last leg) is visible. Logs which
                    // leg (if any) contains the head and the first/last leg spans. Rate-limited per rec.
                    if (set.legs.Length > 1)
                    {
                        int activeLeg = FindHeadLeg(set.legs, headUT,
                            Parsek.MapRender.ShadowRenderDriver.TracedPathEndUTThisFrame(ghostPid, drawFrame));

                        // LOGGING GAP FILL: the DRAWN leg's span, length, body, and its body-relative
                        // WORLD longitude (where the polyline actually renders). A long isolated segment
                        // (e.g. the escape-burn leg, ~100s span) the icon dwells on, drawn far from the
                        // inertial loiter/hyperbolic orbits, is the body-fixed-vs-inertial loop-shift
                        // rotation: compare lon0/lonN here to the probe's lonOrbit* for the same ghost.
                        // DescribeActiveLeg sits in a message hole: its two LegPointBodyRelLonDeg
                        // (=GetWorldSurfacePosition) calls run only when one of the two logs below
                        // actually emits (rate-limit elapsed / change), not every frame for a
                        // multi-leg recording.
                        // The periodic head sample runs only while a leg draws: an undrawn head is a
                        // standing state (most multi-leg ghosts in map view, every frame), and the
                        // active-leg CHANGED line below already reports when it starts and ends.
                        if (ShouldLogPolylineHeadSample(anyDrawn))
                        {
                            ParsekLog.VerboseRateLimited(DriverTag, $"polyline.head.{rec.RecordingId}",
                                System.Globalization.CultureInfo.InvariantCulture,
                                $"Polyline head: rec={rec.RecordingId} legs={set.legs.Length} headUT={headUT:F1} " +
                                $"activeLeg={activeLeg} drawn={anyDrawn} {DescribeActiveLeg(scene, set.legs, activeLeg)} " +
                                $"firstLeg=[{set.legs[0].startUT:F1},{set.legs[0].endUT:F1}] " +
                                $"lastLeg=[{set.legs[set.legs.Length - 1].startUT:F1},{set.legs[set.legs.Length - 1].endUT:F1}] " +
                                $"body0={set.legs[0].bodyName ?? "(null)"} bodyN={set.legs[set.legs.Length - 1].bodyName ?? "(null)"}",
                                2.0);
                        }

                        // CHANGE-based companion to the rate-limited head log: a discrete event whenever the
                        // active leg, its body, or the drawn state flips. The polyline's part of the SOI-exit
                        // blink (active leg jumps a Kerbin escape leg -> the Sun transfer leg, or drawn toggles
                        // on/off in a head-in-gap frame) shows as alternating MapTraj-style lines instead of
                        // being hidden in the 2s rate-limited samples.
                        string activeLegBody = activeLeg >= 0
                            ? (set.legs[activeLeg].bodyName ?? "(null)") : "none";
                        ParsekLog.VerboseOnChange(DriverTag, $"polyline-active.{rec.RecordingId}",
                            $"{activeLeg}|{activeLegBody}|{anyDrawn}",
                            System.Globalization.CultureInfo.InvariantCulture,
                            $"Polyline active-leg CHANGED: rec={rec.RecordingId} headUT={headUT:F1} " +
                            $"activeLeg={activeLeg} body={activeLegBody} drawn={anyDrawn} " +
                            $"legs={set.legs.Length} {DescribeActiveLeg(scene, set.legs, activeLeg)}");
                    }

                    // SINGLE-LEG draw-state companion (logging gap fill): the multi-leg head/active-leg
                    // diagnostics above only run for set.legs.Length > 1, so a SINGLE-leg recording (e.g. a
                    // descent member's lone deorbit->landing clip, recs acf1435a / c5d0148a) had NO
                    // per-recording line when its one leg toggled drawn<->head-UT-gated. That toggle is exactly
                    // the descent-revert symptom on the polyline surface (the descent leg stops drawing the
                    // instant the head leaves its window), so surface it on CHANGE keyed by recordingId: one
                    // discrete line whenever this recording's single-leg draw state flips, carrying the head UT
                    // and the leg span so the flip is greppable alongside the [ReaimDescent] phase line and the
                    // [GhostMap] ghost teardown for the same recording. Restricted to single-leg recordings so
                    // the multi-leg path keeps its richer active-leg CHANGED line as the sole signal.
                    if (set.legs.Length == 1)
                    {
                        var oneLeg = set.legs[0];
                        ParsekLog.VerboseOnChange(DriverTag, $"polyline-singleleg.{rec.RecordingId}",
                            anyDrawn ? "drawn" : "gated",
                            System.Globalization.CultureInfo.InvariantCulture,
                            $"Polyline single-leg draw CHANGED: rec={rec.RecordingId} drawn={anyDrawn} headUT={headUT:F1} " +
                            $"leg=[{oneLeg.startUT:F1},{oneLeg.endUT:F1}] span={oneLeg.endUT - oneLeg.startUT:F0}s " +
                            $"body={oneLeg.bodyName ?? "(null)"} pts={oneLeg.PointCount}");
                    }

                    if (anyDrawn)
                    {
                        frameDrawn++;
                        // 8e S3b (SOLE ownership publish): a leg actually drew this frame, so the polyline
                        // owns this non-orbital phase - regardless of whether the Director classified the
                        // span TracedPath (owned-by-treatment) or StockConic (Driver-direct "bridge" leg).
                        // The DRAW is the authoritative ownership signal (8b.2 actual-draw principle); the
                        // Director's StockConic/TracedPath classification is irrelevant to whether the proto
                        // line/icon must be hidden. Tell GhostMapPresence the polyline owns this recording's
                        // current phase so it hides the overlapping orbit line. This is the ONLY ownership
                        // set since S3b deleted the legacy publish; published gate-independently on the
                        // per-recording if (anyDrawn) condition, so gate-off reads correct membership.
                        drewNonOrbitalLegRecordings.Add(rec.RecordingId);

                        // Phase 8e S0 Instrument 1 (PURELY ADDITIVE): record this recording into the
                        // coverage-closure DRAWN set (will-draw == actual-draw here), and - when it has
                        // NO ProtoVessel ghost (ghostPid == 0, a pid-0 atmospheric/ascent recording the
                        // Director's ghostMapVesselPids enumeration cannot see) - into the proto-less
                        // COVERAGE set, the Director's genuine accounting of it via this non-proto walk.
                        // Gated on tracing so default play pays nothing; no render/draw effect.
                        if (MapRenderTrace.IsEnabled)
                        {
                            GhostMapPresence.NoteDrawnRecordingCoverage(rec.RecordingId, ghostPid);
                            // PAINTED set (V1-REPLAY-LINE-BLINK): a current-element leg drawing is also a
                            // paint. See the forward-pass note below for why the PAINTED set is broader
                            // than the OWNERSHIP set and what reads it.
                            GhostMapPresence.NotePaintedRecordingLine(rec.RecordingId);
                        }
                    }

                    // ---- FORWARD ADDITIVE PASS (Step 3, forward-trajectory-render plan) ----
                    // Draw the FUTURE portion of the trajectory ahead of the icon as one continuous chain,
                    // up to the forward stop (first full-loop closed orbit / first SOI change / end of
                    // data). This is PURELY ADDITIVE: it enqueues forward legs (B') + forward arcs (C) that
                    // do NOT touch drewNonOrbitalLegRecordings / anyDrawn, so the current element renders
                    // exactly as today and the ownership contract is unchanged (the CRITICAL Step 3
                    // prerequisite, safest option (a)). Gated on the SAME visibility the rest of the loop
                    // resolved (renderHidden already continued above) plus the Director's gap-hold.
                    //
                    // PAINTED-vs-OWNING (V1-REPLAY-LINE-BLINK): the forward passes below publish the
                    // per-recording PAINTED bit themselves, keyed on the MEMBER each leg / arc belongs to
                    // (see the enqueue sites in DecideForwardWindowForRecording). That bit is DELIBERATELY
                    // broader than drewNonOrbitalLegRecordings: ownership answers "is the HEAD inside a
                    // drawn CURRENT leg" - the right question for hiding the proto conic, and left exactly
                    // as it is - while the run legs + forward arcs this pass enqueues keep the ghost's
                    // trajectory on screen even when the head sits BETWEEN legs
                    // (ride=fallback-head-outside-legs). The map-render probe's line-blink guard needs the
                    // broader question, "did the map actually go dark for this ghost", and reading
                    // ownership for it raised on inter-leg gaps where 4 run legs + 2 arcs were painted the
                    // whole time (measured, run 2026-08-01_1551).
                    //
                    // PRIMARY forward pass runs only when the primary is in-window. When the primary is hidden
                    // (downstream through-line at an orbital phase) but a secondary is live, the primary has no
                    // forward trajectory to draw here - the secondary forward pass below carries the launch
                    // ascent + escape conic.
                    if (primaryRenders)
                    {
                        DecideForwardWindowForRecording(
                            scene, recordingIndex, rec, set, headUT, currentUT, loopUnits,
                            ghostPid, drawFrame, surface, committed, suppressed,
                            ref frameForwardLegs, ref frameForwardArcs, ref frameForwardSkippedGapHold);
                        TagFilteredRunLines(ghostPid, rec, headUT);
                    }

                    // ---- BOUNDARY-OVERLAP SECONDARY forward pass (launch->escape seam render fix) ----
                    // The early-launching instance N+1's FORWARD trajectory: the ascent polyline AHEAD of its
                    // icon + the escape conic ahead, drawn additively at secondaryHeadUT. Without this, only the
                    // single in-window ascent leg (the second-head pass above) drew - the takeoff/ascent
                    // polyline and the escape conic AHEAD of the icon never rendered after launch (the playtest
                    // bug). Keyed on the secondary ghost pid (so its forward legs/arcs publish under the
                    // secondary, and the bridges/run window resolve the secondary's phase). The chain-dedupe +
                    // gap-hold are bypassed for the secondary (see DecideForwardWindowForRecording). Inert when
                    // hasSecondaryHead is false (every non-launch-hold member / aligned loop).
                    if (hasSecondaryHead)
                    {
                        DecideForwardWindowForRecording(
                            scene, recordingIndex, rec, set, secondaryHeadUT, currentUT, loopUnits,
                            secondaryGhostPid, drawFrame, surface, committed, suppressed,
                            ref frameForwardLegs, ref frameForwardArcs, ref frameForwardSkippedGapHold,
                            copyCycle: secondaryHeadCycle, boundaryOverlapSecondary: true);
                        TagFilteredLines(secondaryGhostPid, rec);
                    }
                }

                // LEG-LESS RECORDINGS (7.4 row 7): an orbit-only recording the walk skipped enters the
                // same forward pass once, after every recording with legs, so its chain's run is
                // decided once per frame by whichever member reached it first (the chain dedupe) and
                // its stock line reads the run's answer (the head clip, the full stay).
                for (int li = 0; li < leglessRunScratch.Count; li++)
                {
                    LeglessRunCandidate c = leglessRunScratch[li];
                    DecideForwardWindowForRecording(
                        scene, c.Index, c.Rec, default(LegPolylineSet), c.HeadUT, currentUT, loopUnits,
                        GhostMapPresence.GetGhostVesselPidForRecording(c.Index), drawFrame, surface,
                        committed, suppressed,
                        ref frameForwardLegs, ref frameForwardArcs, ref frameForwardSkippedGapHold,
                        leglessEntry: true);
                    TagFilteredRunLines(GhostMapPresence.GetGhostVesselPidForRecording(c.Index), c.Rec, c.HeadUT);
                }

                // Pan-stability (FIX 1): hand the decided legs to the onPreCull draw pass. Stamp the
                // frame + target layer LAST, after the full decide walk, so the onPreCull pass only fires
                // when this LateUpdate ran to completion (early returns above leave pendingDrawsFrame=-1).
                // The actual point recompute + Draw3D + the deactivation sweep run in OnMapCameraPreCull
                // AFTER the map camera commits its pan. frameDeactivated below reports the PRIOR onPreCull
                // pass's sweep count (the sweep no longer runs in LateUpdate); it is a diagnostic only.
                FlushMapLineHideSceneEntrySummary();
                ApplyHeadLegClips();
                // The head of each primary leg, with the clip the draw will use, published before
                // stock reads the icon (map icons plan step 5).
                PublishPolylineHeads(drawFrame);
                pendingTargetLayer = targetLayer;
                pendingDrawsFrame = drawFrame;
                int frameDeactivated = lastSweepDeactivatedCount;

                ParsekLog.VerboseRateLimited(DriverTag, "polyline.frame.summary",
                    System.Globalization.CultureInfo.InvariantCulture,
                    $"Polyline frame: scene={scene} drawn={frameDrawn} warp={TimeWarp.CurrentRate:F0}x suppressed={frameSkippedSuppressed} hidden={frameSkippedHidden} " +
                    $"staticSkip={frameSkippedStatic} noLegs={frameSkippedNoLegs} noBody={frameSkippedNoBody} headUtGated={frameLegsHeadUtGated} " +
                    $"deactivated={frameDeactivated} cached={polylineCache.Count} fwdLegs={frameForwardLegs} fwdArcs={frameForwardArcs} " +
                    $"fwdGapHold={frameForwardSkippedGapHold} fwdCached={forwardArcCache.Count} ghostHidden={frameSkippedGhostHidden} notStarted={frameSkippedNotStarted}",
                    5.0);

                // DOUBLE-DRAW PIN (Bug 3): the 5 s rate-limited summary hides transient drawn>=2 frames
                // (the co-drawn landing seam). Emit on CHANGE of (drawn-count + the co-drawn recording set),
                // so a brief two-leg overlap is never rate-limited away. Names the recordings drawing this
                // frame + the warp rate (the user reports the second line only at 1x). The per-rec "Polyline
                // active-leg CHANGED" lines carry each leg's span, so this + those pin which two legs overlap.
                if (frameDrawn >= 1)
                {
                    // Key on the cheap drawn-COUNT (the Bug-3 signal is 1<->2); the rec list sits in a
                    // message hole, so the steady state (drawn unchanged) pays no per-frame List/Join.
                    ParsekLog.VerboseOnChange(DriverTag, "polyline.drawset", $"{frameDrawn}",
                        System.Globalization.CultureInfo.InvariantCulture,
                        $"Polyline draw-set CHANGED: scene={scene} drawn={frameDrawn} warp={TimeWarp.CurrentRate:F0}x " +
                        $"recs=[{JoinDrawnRecordings()}]");
                }

                // Render-EVENT diff (map-render-event-logging): emit one PolylineLegChange appear/disappear
                // per recording whose current-element leg started / stopped drawing this completed walk
                // (vs the previous walk). Runs UNCONDITIONALLY here (not under frameDrawn>=1) so the
                // all-disappeared transition is caught. Gated on IsEnabled so disabled play pays nothing.
                if (MapRenderTrace.IsEnabled)
                    EmitPolylineDrawSetChanges(
                        MapRenderTrace.RenderSurface.Polyline,
                        previousDrewNonOrbitalLegRecordings, drewNonOrbitalLegRecordings,
                        Planetarium.GetUniversalTime());

                // M-A7 render-composition OWNERSHIP capture (capture point 3, truth half): the
                // actual-draw publish set. The recorder keeps its OWN previous set and runs the same
                // pure DiffDrawnSets, so it never shares this tracing-gated diff's state. Instant
                // no-op when the manifest env gate is unarmed - the recorder reads the UT itself,
                // BEHIND that gate, so the unarmed path pays no Unity call for this line.
                Parsek.MapRender.RenderCompositionRecorder.NoteOwnershipPublish(
                    drewNonOrbitalLegRecordings);
            }

            /// <summary>
            /// Pan-stability draw pass (FIX 1). Runs from <c>Camera.onPreCull</c> filtered to the map
            /// camera, AFTER every LateUpdate (so the map camera has committed its pan for the frame) and
            /// AFTER the -50 decide pass enqueued this frame's will-draw legs. Dequeues each
            /// <see cref="PendingLegDraw"/> and runs the actual point recompute + conic-anchor +
            /// <c>Draw3D</c> via the SAME shared <see cref="TryDrawLeg"/> / <c>TryDrawOwnedLeg</c> the
            /// Driver used inline before; the only change is the SLOT, so the drawn bytes are identical.
            /// The deactivation sweep moves here too, so it observes <c>lastDrawnFrame == frame</c> for
            /// legs drawn this frame. <c>lastDrawnFrame</c> is stamped here, still BEFORE OnGUI, so the
            /// marker ride's "drawn this frame" guard keeps working. Reads only frame-stable cached state
            /// (none camera-dependent), so it is safe in this later slot.
            /// </summary>
            private void OnMapCameraPreCull(Camera cam)
            {
                // Map camera filter: PlanetariumCamera.Camera is the only camera whose committed matrix
                // Draw3D bakes against in map view. Other cameras (UI / scaled / shadow) must not trigger
                // the draw pass, and the per-frame guard de-dupes if onPreCull fires more than once.
                if (PlanetariumCamera.fetch == null || cam != PlanetariumCamera.Camera) return;
                int frame = Time.frameCount;
                if (MapPictureHold.LinesHidden)
                {
                    HoldMapLines(frame);
                    return;
                }
                if (pendingDrawsFrame != frame) return; // nothing decided this frame (early-returned LateUpdate)
                if (precullDrawnFrame == frame) return;  // already drew this frame
                precullDrawnFrame = frame;

                // Render-EVENT diff (map-render-event-logging): clear this frame's forward-render actual-draw
                // set before the draw loops populate it; diffed against the previous frame at the end of this
                // method to emit PolylineForwardArc appear/disappear EVENTs. Only touched when tracing is on.
                if (MapRenderTrace.IsEnabled)
                    currentDrewForwardArcRecordings.Clear();

                int drawn = 0;
                // Draw-side instrumentation (run model): account RUN legs (forward=true) separately and
                // capture the otherwise-silent lookup-skip paths, so a "past segment hidden" symptom is
                // diagnosable from the log. The decide side already logs the run window + runLegs+= ENQUEUE
                // count; this logs whether those enqueued run legs actually reach TryDrawLeg and DRAW.
                int runEnq = 0, runDrawn = 0, runSkipNoCache = 0, runSkipBadIndex = 0;
                for (int i = 0; i < pendingDraws.Count; i++)
                {
                    var p = pendingDraws[i];
                    if (p.filteredOut) continue;
                    bool fwd = p.forward;
                    if (fwd) runEnq++;
                    if (string.IsNullOrEmpty(p.recordingId)) { if (fwd) runSkipNoCache++; continue; }
                    if (!polylineCache.TryGetValue(p.recordingId, out var set) || set.legs == null)
                    {
                        if (fwd)
                        {
                            runSkipNoCache++;
                            ParsekLog.VerboseRateLimited(DriverTag, "run-leg-nocache." + p.recordingId,
                                "Run leg skip (no polyline cache / null legs): rec=" + p.recordingId
                                    + " leg=" + p.legIndex, 3.0);
                        }
                        continue;
                    }
                    if (p.legIndex < 0 || p.legIndex >= set.legs.Length)
                    {
                        if (fwd)
                        {
                            runSkipBadIndex++;
                            ParsekLog.VerboseRateLimited(DriverTag, "run-leg-badidx." + p.recordingId,
                                string.Format(System.Globalization.CultureInfo.InvariantCulture,
                                    "Run leg skip (index OOB): rec={0} leg={1} legCount={2}",
                                    p.recordingId, p.legIndex, set.legs.Length), 3.0);
                        }
                        continue;
                    }
                    var leg = set.legs[p.legIndex];
                    // PAST run legs require the conic anchor to SUCCEED (playtest-5/7 body-fixed hide):
                    // a trailing leg that cannot be rotated onto the inertial seam is skipped here
                    // rather than drawn body-fixed, where it would sweep with the planet. FUTURE run
                    // legs and the head-gated current leg draw regardless (anchored when possible,
                    // body-fixed otherwise), connected by the seam bridges.
                    double clipFrom = p.hasClip ? p.clipFromUT : double.NaN;
                    double clipTo = p.hasClip ? p.clipToUT : double.NaN;
                    double inSpaceUT = p.inSpace ? p.inSpaceHeadUT : double.NaN;
                    double flownUT = p.asFlown ? p.clipHeadUT : double.NaN;
                    bool legDrawn = p.ownedByTreatment
                        ? Parsek.MapRender.TracedPathTreatment.TryDrawOwnedLeg(
                            ref leg, p.rec, p.body, pendingTargetLayer, frame, p.recordingId, p.legIndex, p.ghostPid,
                            clipFromUT: clipFrom, clipToUT: clipTo, turnBackSeconds: p.turnBackSeconds, turnBack: p.turnBack,
                            anchorSegments: p.anchorSegments, inSpaceHeadUT: inSpaceUT, flownHeadUT: flownUT)
                        : TryDrawLeg(
                            ref leg, p.rec, p.body, pendingTargetLayer, frame, p.recordingId, p.legIndex,
                            requireConicAnchor: p.requireConicAnchor,
                            clipFromUT: clipFrom, clipToUT: clipTo, turnBackSeconds: p.turnBackSeconds, turnBack: p.turnBack,
                            seamSpinSeconds: p.seamSpinSeconds, anchorSegments: p.anchorSegments,
                            inSpaceHeadUT: inSpaceUT, flownHeadUT: flownUT);
                    if (legDrawn && p.hasClip) LogLegClipped(p, leg);
                    // Persist the lazily-inflated line + the lastDrawnFrame stamp back into the cached
                    // array (set.legs is the same array reference the dict holds).
                    set.legs[p.legIndex] = leg;
                    if (legDrawn) drawn++;
                    if (fwd)
                    {
                        if (legDrawn) runDrawn++;
                        // Render-EVENT diff: a forward (run) leg that actually painted means the forward
                        // trajectory chain is being drawn for this recording this frame.
                        if (legDrawn && MapRenderTrace.IsEnabled)
                            currentDrewForwardArcRecordings.Add(p.recordingId);
                        if (!legDrawn) ParsekLog.VerboseRateLimited(DriverTag, "run-leg-nodraw." + p.recordingId,
                            string.Format(System.Globalization.CultureInfo.InvariantCulture,
                                "Run leg NOT drawn (TryDrawLeg false): rec={0} leg={1} pts={2} body={3} bodyNull={4} " +
                                "startUT={5:F1} endUT={6:F1}",
                                p.recordingId, p.legIndex, leg.PointCount,
                                string.IsNullOrEmpty(leg.bodyName) ? "<none>" : leg.bodyName,
                                p.body == null, leg.startUT, leg.endUT), 3.0);
                    }

                    // GAP-2: first-class Polyline-surface trace at the ACTUAL draw site. The
                    // surface=Polyline slot was previously blind under MapRenderTrace (the Driver only
                    // emitted Verbose lines on its own tag), so a reader could not grep the polyline
                    // draw under the tracer - exactly the TS-invisible-polyline bug class (the layer-31
                    // fix above is "decided to draw but didn't paint where expected"). This lives in the
                    // SHARED Driver, so the one insertion covers FLIGHT and TRACKSTATION. Rate-limit /
                    // change KEY is (Polyline, p.recordingId) only - warp-stable per the #1063 rule;
                    // the per-leg index / UT / draw count / frame are warp-advancing and live in the
                    // message BODY, never the key (EmitMarker rate-limits per (surface, key) on
                    // wall-clock). Emitted only on an ACTUAL leg draw so a skipped leg is not traced.
                    if (legDrawn && MapRenderTrace.IsEnabled)
                        MapRenderTrace.EmitMarker(
                            MapRenderTrace.RenderSurface.Polyline, p.recordingId,
                            Planetarium.GetUniversalTime(),
                            string.Format(System.Globalization.CultureInfo.InvariantCulture,
                                "scene={0} leg={1} body={2} pts={3} owned={4} layer={5} startUT={6:F1} endUT={7:F1}",
                                HighLogic.LoadedScene, p.legIndex,
                                string.IsNullOrEmpty(leg.bodyName) ? "<none>" : leg.bodyName,
                                leg.PointCount, p.ownedByTreatment, pendingTargetLayer,
                                leg.startUT, leg.endUT),
                            recId: p.recordingId);

                    // Phase 5b: the deferred Tier-C rigid-seam-tangent raise, at the only place the live
                    // world tangents exist - the stitched descent's seam-entry leg just DREW, so its first
                    // two world points (the entering tangent) and the bracketing capture conic sampled at
                    // the seam (the leaving tangent) are both available. Tracing-gated by the decide-pass
                    // flag (ShouldEvaluateTangentSeamAtDraw), once-per-onset inside. A continuous seam
                    // emits nothing.
                    if (legDrawn && p.evalTangentSeam)
                        EvaluateDescentSeamTangents(p, leg);
                }
                pendingDraws.Clear();

                // SEAM BRIDGE draws (playtest 6/7, review MINOR-2 reorder): run AFTER the legs (each
                // leg's fresh scratchScaledSpace supplies its bridge endpoints) but BEFORE the arcs,
                // so a bridge that actually DRAWS can clip its target arc's lead-in/tail at the join
                // sample - and a failed bridge leaves the arc unclipped (no one-frame hole). Bridges
                // read only cached offsets, never the arcs' draw output, so the reorder is safe.
                int bridgeDrawn = 0;
                GameScenes fwdScene = HighLogic.LoadedScene;
                if (pendingBridgeFrame == frame)
                {
                    for (int b = 0; b < pendingBridges.Count; b++)
                    {
                        var bridge = pendingBridges[b];
                        if (bridge.filteredOut) continue;
                        if (!TryDrawSeamBridge(fwdScene, bridge, frame, out int joinIndex,
                                out bool joinBetweenSamples, out Vector3d joinPoint)) continue;
                        bridgeDrawn++;
                        if (bridge.clipArcPendingIndex >= 0
                            && bridge.clipArcPendingIndex < pendingForwardArcs.Count
                            && forwardArcCache.TryGetValue(bridge.arcRecordingId, out var clipSet)
                            && clipSet.arcs != null && bridge.arcIndex < clipSet.arcs.Length
                            && clipSet.arcs[bridge.arcIndex].bodyRelOffsets != null)
                        {
                            var pd = pendingForwardArcs[bridge.clipArcPendingIndex];
                            int len = clipSet.arcs[bridge.arcIndex].bodyRelOffsets.Length;
                            if (!joinBetweenSamples)
                            {
                                TrimArcUnderBridge(bridge.atLegStart, len, joinIndex, ref pd.drawStartIndex, ref pd.drawEndIndex);
                            }
                            else if (TrimArcToJoinPoint(bridge.atLegStart, len, joinIndex,
                                ref pd.drawStartIndex, ref pd.drawEndIndex))
                            {
                                if (bridge.atLegStart) { pd.joinsAtEnd = true; pd.endJoin = joinPoint; }
                                else { pd.joinsAtStart = true; pd.startJoin = joinPoint; }
                            }
                            pendingForwardArcs[bridge.clipArcPendingIndex] = pd;
                        }
                    }
                }

                // FORWARD ARCS (Step 3 C): draw the future orbit arcs decided this frame in the same
                // post-pan slot as the legs. The arc geometry is already sampled (cache-key-gated in the
                // decide pass), so this just reactivates + Draw3D's the cached line. Forward arcs are a
                // separate additive surface - they never touch drewNonOrbitalLegRecordings, so the current
                // arc + icon (stock OrbitRenderer) render exactly as today.
                int fwdArcsDrawn = 0;
                int stayEllipsesDrawn = 0;
                int currentArcsShown = 0;
                int currentArcsLeftToStock = 0;
                for (int i = 0; i < pendingForwardArcs.Count; i++)
                {
                    var fp = pendingForwardArcs[i];
                    if (fp.filteredOut || string.IsNullOrEmpty(fp.recordingId)) continue;
                    if (fp.currentArcPid != 0u)
                    {
                        // The head's own arc of a map vessel: the placement pass has decided this
                        // frame by now, so its record says whether the stock line shows.
                        bool hasPlacement = GhostIconPlacement.TryGetThisFrame(
                            fp.currentArcPid, frame, out GhostIconPlacement placement);
                        if (!ShouldForwardDrawCurrentArc(fp.currentArcPid, null,
                                GhostIconPlacement.IsStockLineShownByPlacement(
                                    hasPlacement, placement.Mode, placement.LineRule)))
                        {
                            currentArcsLeftToStock++;
                            continue;
                        }
                        currentArcsShown++;
                    }
                    if (!forwardArcCache.TryGetValue(fp.recordingId, out var fset) || fset.arcs == null)
                        continue;
                    if (fp.arcIndex < 0 || fp.arcIndex >= fset.arcs.Length) continue;
                    var arc = fset.arcs[fp.arcIndex];
                    if (fp.currentArcPid != 0u && fp.memberRecordingId != null && fp.drawStartIndex > 0)
                    {
                        // Drawn on a held line: the clip line the decide pass leaves to this pass
                        // for the head's own arc (its painted publish stays at decide time).
                        LogForwardArcClipped(fp.memberRecordingId, fp.arcCacheKey, fp.arcIndex, arc,
                            fp.drawStartIndex);
                    }
                    // A stay ellipse (3.5) is counted apart: count= stays the run arcs' reading.
                    if (DrawForwardArc(fwdScene, ref arc, pendingTargetLayer, frame, fp))
                    {
                        if (fset.hasStayKey) stayEllipsesDrawn++;
                        else fwdArcsDrawn++;
                    }
                    fset.arcs[fp.arcIndex] = arc; // persist the lastDrawnFrame stamp (same array ref)

                    if (arc.vectorLine != null && arc.lastDrawnFrame == frame && MapRenderTrace.IsEnabled)
                    {
                        // Render-EVENT diff: this forward arc actually painted for this recording this frame.
                        currentDrewForwardArcRecordings.Add(fp.recordingId);
                        // surface=PolylineForwardArc (was Polyline + a "FWD-ARC" string prefix): a distinct
                        // surface so a grep separates "the extra predicted line ahead of the ghost" from the
                        // current element.
                        MapRenderTrace.EmitMarker(
                            MapRenderTrace.RenderSurface.PolylineForwardArc, fp.recordingId,
                            Planetarium.GetUniversalTime(),
                            string.Format(System.Globalization.CultureInfo.InvariantCulture,
                                "scene={0} arc={1} body={2} startUT={3:F1} endUT={4:F1} layer={5}",
                                HighLogic.LoadedScene, fp.arcIndex,
                                string.IsNullOrEmpty(arc.bodyName) ? "<none>" : arc.bodyName,
                                arc.startUT, arc.endUT, pendingTargetLayer),
                            recId: fp.recordingId);
                    }
                }
                pendingForwardArcs.Clear();
                if (currentArcsShown > 0)
                    LogCurrentArcsOnHiddenLine(fwdScene, currentArcsShown, currentArcsLeftToStock);
                if (fwdArcsDrawn > 0 || stayEllipsesDrawn > 0)
                    ParsekLog.VerboseRateLimited(DriverTag, "fwd-arc-draw",
                        System.Globalization.CultureInfo.InvariantCulture,
                        $"Forward arcs drawn: scene={fwdScene} count={fwdArcsDrawn} legsDrawn={drawn} warp={TimeWarp.CurrentRate:F0}x stays={stayEllipsesDrawn}",
                        5.0);

                // Deactivation sweep MOVES here so it runs in the same slot as the draws: a leg drawn
                // this frame has lastDrawnFrame == frame and is NOT hidden, while any cached leg not
                // drawn this frame (recording-level skip, head-UT gate, body missing, removed recording)
                // is hidden. Draw3D() is one-shot, so a line stays visible until explicitly deactivated.
                lastSweepDeactivatedCount = RunDeactivationSweep(frame);
                // Forward-arc deactivation sweep (Step 3 C): same one-shot-Draw3D contract - hide any
                // forward arc not drawn this frame (window advanced past it, gap-hold, recording removed).
                int fwdArcsDeactivated = RunForwardArcDeactivationSweep(frame);
                // Bridge deactivation sweep: hide any bridge line not drawn this frame (icon left the
                // body-fixed head leg, gap closed at handoff, run cleared).
                RunBridgeDeactivationSweep(frame);

                // ALWAYS-ON onPreCull draw summary (run-model diagnosis). Unlike the arc-only "Forward arcs
                // drawn" line above (gated on fwdArcsDrawn>0), this fires every frame the map onPreCull
                // COMPLETES, so a phase where only RUN LEGS draw (no arcs) is no longer blind. A "past
                // segment hidden" symptom shows here as runEnq>0 with runDrawn<runEnq (enqueued run legs not
                // reaching / clearing TryDrawLeg), and its absence while the decide side logs "Render run"
                // means onPreCull early-returned (the draw never ran this frame).
                ParsekLog.VerboseRateLimited(DriverTag, "polyline-precull-draw",
                    System.Globalization.CultureInfo.InvariantCulture,
                    $"onPreCull draw: scene={HighLogic.LoadedScene} totalLegsDrawn={drawn} runLegs={runDrawn}/{runEnq} (noCache={runSkipNoCache} badIdx={runSkipBadIndex}) " +
                    $"arcsDrawn={fwdArcsDrawn} bridge={bridgeDrawn} legsDeact={lastSweepDeactivatedCount} arcsDeact={fwdArcsDeactivated} frame={frame} warp={TimeWarp.CurrentRate:F0}x",
                    2.0);

                // Render-EVENT diff (map-render-event-logging): emit PolylineForwardArc appear/disappear per
                // recording whose forward (predicted) trajectory chain started / stopped painting this frame
                // vs the previous onPreCull. Read-only diff of the actual-draw set populated above.
                if (MapRenderTrace.IsEnabled)
                    EmitPolylineDrawSetChanges(
                        MapRenderTrace.RenderSurface.PolylineForwardArc,
                        previousDrewForwardArcRecordings, currentDrewForwardArcRecordings,
                        Planetarium.GetUniversalTime());
            }

            // The UT step used to sample the leaving (capture-conic) tangent just before the seam.
            // internal (not private) so the M-A7 render-composition manifest can export it in the
            // CONSTANTS header block; the Python verifier's ratified table pins the value.
            internal const double TangentSeamConicSampleDtSeconds = 1.0;

            /// <summary>
            /// Phase 5b: the Tier-C <c>rigid-seam-tangent-discontinuity</c> production raise, wired at
            /// the descent DRAW site (the only place the live world tangents exist - a RenderSegment
            /// carries no points; see the Phase-6 deferral note in
            /// <see cref="Parsek.MapRender.CrossMemberSeamStitcher"/>). Called only for a drawn
            /// seam-entry leg of a stitched descent member (the decide-pass
            /// <c>ShouldEvaluateTangentSeamAtDraw</c> gate, tracing-gated). ENTERING tangent = the drawn
            /// descent leg's first two body-relative world points at the live rotation; LEAVING tangent =
            /// the same-body capture/parking conic ending at the seam, sampled just before its end. An
            /// unmeasurable side (no bracketing conic / degenerate geometry) reads CONTINUOUS - no false
            /// anomaly. Once-per-onset via <see cref="MapRenderTrace.ShouldEmitTangentSeamOnChange"/>
            /// (both states feed the signature gate, so a healed seam re-arms the next onset); a real
            /// kink emits the anomaly, a continuous seam emits nothing.
            /// </summary>
            private void EvaluateDescentSeamTangents(PendingLegDraw p, LegPolyline leg)
            {
                if (!MapRenderTrace.IsEnabled) return; // decide-pass flag is tracing-gated; cheap re-check
                if (leg.PointCount < 2 || p.body == null || p.rec == null) return;

                // ROTATION-ALIGNMENT ASSUMPTION: the entering tangent below is body-fixed recorded points
                // at the LIVE rotation; the leaving tangent is the recorded conic at the RECORDED seam
                // epoch (inertial). The two frames coincide because the descent trigger fires
                // rotation-aligned; a trigger with a nonzero site-rotation residual (loiter-cut cycles)
                // can measure a residual-sized angle. If this anomaly ever fires in a tracing run, check
                // siteRotResidual in the DESCENT RENDERED line before suspecting a real seam kink.

                // ENTERING tangent: the drawn descent leg's first two recorded points as body-relative
                // world positions at the LIVE rotation (double subtraction first - float would
                // catastrophically cancel at raw world magnitudes).
                Vector3d bodyPos = p.body.position;
                Vector3d w0 = p.body.GetWorldSurfacePosition(leg.lats[0], leg.lons[0], leg.alts[0]) - bodyPos;
                Vector3d w1 = p.body.GetWorldSurfacePosition(leg.lats[1], leg.lons[1], leg.alts[1]) - bodyPos;
                Vector3 entering = Parsek.MapRender.CrossMemberSeamStitcher.TangentFromPositions(
                    (Vector3)w0, (Vector3)w1);

                // LEAVING tangent: the capture/parking conic ENDING at the leg's start (the seam) - the
                // same-body OrbitSegment whose endUT is nearest leg.startUT within the bridge seam
                // tolerance, sampled as two conic positions just before the seam. No such conic (or a
                // degenerate/throwing one) leaves the tangent unmeasurable -> continuous (no false
                // anomaly).
                Vector3 leaving = Vector3.zero;
                var segs = p.rec.OrbitSegments;
                if (segs != null)
                {
                    double bestDist = double.PositiveInfinity;
                    int bestIdx = -1;
                    for (int i = 0; i < segs.Count; i++)
                    {
                        var s = segs[i];
                        if (s.endUT <= s.startUT) continue;
                        if (!string.Equals(s.bodyName, leg.bodyName, StringComparison.Ordinal)) continue;
                        double dist = System.Math.Abs(leg.startUT - s.endUT);
                        if (dist <= BridgeMaxSeamGapSeconds && dist < bestDist)
                        {
                            bestDist = dist;
                            bestIdx = i;
                        }
                    }
                    if (bestIdx >= 0)
                    {
                        var s = segs[bestIdx];
                        try
                        {
                            var orbit = new Orbit(
                                s.inclination, s.eccentricity, s.semiMajorAxis,
                                s.longitudeOfAscendingNode, s.argumentOfPeriapsis,
                                s.meanAnomalyAtEpoch, s.epoch, p.body);
                            Vector3d c0 = orbit.getPositionAtUT(s.endUT - TangentSeamConicSampleDtSeconds);
                            Vector3d c1 = orbit.getPositionAtUT(s.endUT);
                            if (IsFiniteVec(c0) && IsFiniteVec(c1))
                                leaving = Parsek.MapRender.CrossMemberSeamStitcher.TangentFromPositions(
                                    (Vector3)(c0 - bodyPos), (Vector3)(c1 - bodyPos));
                        }
                        catch (Exception)
                        {
                            leaving = Vector3.zero; // unmeasurable -> no anomaly
                        }
                    }
                }

                bool continuous = Parsek.MapRender.CrossMemberSeamStitcher.IsTangentSeamContinuous(
                    leaving, entering);
                double angleRad = Parsek.MapRender.CrossMemberSeamStitcher.TangentSeamAngleRadians(
                    leaving, entering);

                // M-A7 render-composition SEAM capture: record EVERY evaluation (not just the
                // once-per-onset discontinuous ones) - RC-QUAL's trend record needs the PASSING angles
                // too. Instant no-op when the manifest env gate is unarmed.
                Parsek.MapRender.RenderCompositionRecorder.NoteSeamTangent(
                    p.ghostPid, p.recordingId, p.legIndex, Planetarium.GetUniversalTime(),
                    continuous, angleRad,
                    Parsek.MapRender.CrossMemberSeamStitcher.TangentToleranceRadians);

                // Once-per-onset: feed the state through the signature gate in BOTH states (a healed seam
                // re-arms the next onset); only a CHANGED discontinuous state emits the anomaly.
                string pidKey = p.ghostPid.ToString(System.Globalization.CultureInfo.InvariantCulture);
                string signature = string.Format(System.Globalization.CultureInfo.InvariantCulture,
                    "{0}|leg{1}|{2}", p.recordingId, p.legIndex, continuous ? "cont" : "disc");
                bool changed = MapRenderTrace.ShouldEmitTangentSeamOnChange(pidKey, signature);
                if (changed && !continuous)
                {
                    Parsek.MapRender.CrossMemberSeamStitcher.EmitTangentDiscontinuity(
                        p.ghostPid, p.recordingId, Planetarium.GetUniversalTime(),
                        leaving, entering, angleRad);
                }

                ParsekLog.VerboseRateLimited(DriverTag, "descent-seam-tangent." + p.recordingId,
                    string.Format(System.Globalization.CultureInfo.InvariantCulture,
                        "Descent G1 seam tangents: rec={0} leg={1} continuous={2} angleRad={3:F4} " +
                        "leavingMeasured={4} enteringMeasured={5} pid={6}",
                        p.recordingId, p.legIndex, continuous, angleRad,
                        leaving != Vector3.zero, entering != Vector3.zero, p.ghostPid),
                    5.0);
            }

            /// <summary>
            /// Live <see cref="ConicGapSampler"/> (playtest-12 straight-chord fix): evaluates the
            /// below-surface descent conic at one UT through the frame-correct stock Orbit and
            /// converts to the RECORDED-basis body-fixed triple - latitude/altitude are rotation-free,
            /// the longitude is counter-rotated via <see cref="RecordedLongitudeAtUT"/> so the filled
            /// point sits on the same rotation basis as the recorded leg points around it (the
            /// azimuth-minus-rotation-at-sample-time identity makes the result time-invariant, so the
            /// cached leg never drifts between rebuilds).
            /// </summary>
            private bool SampleConicBodyFixedAtUT(
                OrbitSegment seg, double ut, out double lat, out double lon, out double alt)
            {
                lat = 0; lon = 0; alt = 0;
                CelestialBody body = ResolveBodyByName(HighLogic.LoadedScene, seg.bodyName);
                if (body == null) return false;
                try
                {
                    var orbit = new Orbit(
                        seg.inclination, seg.eccentricity, seg.semiMajorAxis,
                        seg.longitudeOfAscendingNode, seg.argumentOfPeriapsis,
                        seg.meanAnomalyAtEpoch, seg.epoch, body);
                    Vector3d world = orbit.getPositionAtUT(ut);
                    if (!IsFiniteVec(world)) return false;
                    body.GetLatLonAlt(world, out lat, out double lonNow, out alt);
                    lon = RecordedLongitudeAtUT(
                        lonNow, ut, Planetarium.GetUniversalTime(),
                        body.rotationPeriod);
                }
                catch (Exception)
                {
                    return false;
                }
                return true;
            }

            /// <summary>
            /// Resamples one cached forward arc's body-relative offsets IN PLACE from its source
            /// segment (playtest-9 rotating-frame fix): same VectorLine, same arrays - only the
            /// values refresh, evaluated through the live (frame-correct) Orbit. False on a body /
            /// orbit / sampler fault; the stale offsets are then kept (a coherent stale frame beats
            /// a torn one).
            /// </summary>
            private bool ResampleForwardArcOffsetsInPlace(GameScenes scene, ref ForwardArc arc)
            {
                if (arc.bodyRelOffsets == null) return false;
                CelestialBody body = ResolveBodyByName(scene, arc.bodyName);
                if (body == null) return false;
                var seg = arc.sourceSegment;
                Orbit orbit;
                try
                {
                    orbit = new Orbit(
                        seg.inclination, seg.eccentricity, seg.semiMajorAxis,
                        seg.longitudeOfAscendingNode, seg.argumentOfPeriapsis,
                        seg.meanAnomalyAtEpoch, seg.epoch, body);
                }
                catch (Exception)
                {
                    return false;
                }
                OrbitArcSampler.ArcSampleResult res = arc.fullRevolution
                    ? OrbitArcSampler.SampleFullRevolution(orbit, forwardArcSampleScratch)
                    : OrbitArcSampler.SampleSegmentArc(orbit, seg.startUT, seg.endUT, forwardArcSampleScratch);
                if (!res.Sampled || res.Count != arc.bodyRelOffsets.Length) return false;
                Vector3d bodyPos = body.position;
                for (int i = 0; i < res.Count; i++)
                    arc.bodyRelOffsets[i] = forwardArcSampleScratch[i] - bodyPos;
                return true;
            }

            /// <summary>
            /// Fills <see cref="bridgeArcSliceScratch"/> with the bridge's conic samples (body-local
            /// metres), index growing away from the seam: an end-side bridge takes the conic's
            /// LEAD-IN forward, a start-side one its TAIL reversed (slice[0] = the conic end). Hands
            /// back the conic as it is drawn. False when the cached arc or the on-demand samples are
            /// gone.
            /// </summary>
            private bool TryFillBridgeConicSlice(GameScenes scene, PendingBridgeDraw bridge,
                out OrbitSegment conic)
            {
                conic = bridge.sampleSegment;
                if (bridge.arcIndex >= 0)
                {
                    if (!forwardArcCache.TryGetValue(bridge.arcRecordingId, out var fset)
                        || fset.arcs == null
                        || bridge.arcIndex >= fset.arcs.Length)
                        return false;
                    var arc = fset.arcs[bridge.arcIndex];
                    var offs = arc.bodyRelOffsets;
                    if (offs == null || offs.Length <= BridgeMergeSampleCount) return false;
                    int last = offs.Length - 1;
                    for (int i = 0; i <= BridgeMergeSampleCount; i++)
                        bridgeArcSliceScratch[i] = bridge.atLegStart ? offs[last - i] : offs[i];
                    conic = arc.sourceSegment;
                    return true;
                }
                return TryFillBridgeSliceOnDemand(
                    bridge, conic, ResolveBodyByName(scene, conic.bodyName), halvings: 0);
            }

            /// <summary>Fills <see cref="bridgeArcSliceScratch"/> as
            /// <see cref="TryFillBridgeConicSlice"/> does, with on-demand samples of
            /// <paramref name="conic"/> over its span halved <paramref name="halvings"/> times.</summary>
            private bool TryFillBridgeSliceOnDemand(PendingBridgeDraw bridge, in OrbitSegment conic,
                CelestialBody body, int halvings)
            {
                var samples = GetBridgeConicSamples(
                    bridge.sampleKeyRecordingId, conic, body, bridge.atLegStart, halvings);
                if (samples == null || samples.Length <= BridgeMergeSampleCount) return false;
                for (int i = 0; i <= BridgeMergeSampleCount; i++)
                    bridgeArcSliceScratch[i] = bridge.atLegStart
                        ? samples[BridgeMergeSampleCount - i] : samples[i];
                return true;
            }

            /// <summary>Scales the slice from metres to the map's scaled space.</summary>
            private void ScaleBridgeSlice(double invScale)
            {
                for (int i = 0; i <= BridgeMergeSampleCount; i++)
                    bridgeArcSliceScratch[i] *= invScale;
            }

            /// <summary>
            /// SEAM BRIDGE draw, one (leg, side) pair (playtest 6, generalized playtest 7, smooth curve
            /// 2026-12-06): joins the leg's DRAWN endpoint to a point on the adjacent conic with a
            /// tangent-continuous cubic Hermite curve (<see cref="TryBuildSeamBridgeCurve"/>). The leg
            /// endpoint and its direction come from the leg's scratchScaledSpace (fresh - the leg drew
            /// earlier in this same onPreCull pass, conic-anchored or body-fixed exactly as it shows),
            /// so the seam is measured where it is drawn (<see cref="MeasureDrawnSeam"/>): this is
            /// where the angle, meet and overshoot gates run. The conic samples are the cached
            /// forward-arc offsets (lead-in for an end-side bridge, tail REVERSED for a start-side
            /// bridge) or the on-demand samples for a stock-drawn current element, re-projected with
            /// the same strobe-free scaled-centre geometry the arc draw uses. The join sits a
            /// gap-scaled length along the conic (<see cref="ComputeBridgeJoinLength"/>,
            /// <see cref="ResolveBridgeJoinIndex"/>), returned in <paramref name="joinIndex"/> for the
            /// arc trim. When the samples are too far apart to join near that length (a coast of days),
            /// the conic is sampled again close to the seam; the join then lies between two samples of a
            /// cached arc (<paramref name="joinBetweenSamples"/>, at <paramref name="joinPoint"/> in
            /// metres from the body), and the index counts that arc's whole samples before it. Returns false (the sweep hides any prior line) when the leg did not draw this
            /// frame, the caches are gone, the body is unresolvable, a gate refuses the drawn seam, or
            /// the curve is degenerate.
            /// </summary>
            private bool TryDrawSeamBridge(GameScenes scene, PendingBridgeDraw bridge, int frame, out int joinIndex,
                out bool joinBetweenSamples, out Vector3d joinPoint)
            {
                joinIndex = 0;
                joinBetweenSamples = false;
                joinPoint = Vector3d.zero;
                if (!polylineCache.TryGetValue(bridge.legRecordingId, out var legSet)
                    || legSet.legs == null
                    || bridge.legIndex < 0 || bridge.legIndex >= legSet.legs.Length)
                    return false;
                var leg = legSet.legs[bridge.legIndex];
                int m = leg.PointCount;
                // The leg must have ACTUALLY drawn this frame: its scratchScaledSpace is then fresh
                // for this frame's camera, and a bridge without its leg line would float alone. Two
                // drawn points give the leg's end direction.
                if (m < 2 || leg.scratchScaledSpace == null || leg.lastDrawnFrame != frame)
                    return false;

                if (!TryFillBridgeConicSlice(scene, bridge, out OrbitSegment conic))
                    return false;
                string bodyName = conic.bodyName;

                CelestialBody body = ResolveBodyByName(scene, bodyName);
                if (body == null) return false;
                var scaledBody = body.scaledBody;
                Transform scaledXform = scaledBody != null ? scaledBody.transform : null;
                Vector3 center = scaledXform != null
                    ? scaledXform.position
                    : (Vector3)ScaledSpace.LocalToScaledSpace(body.position);

                // Everything below in scaled space, body-relative: the slice converted in place, the
                // leg's drawn end and its outward direction read from the points it just drew.
                double invScale = ScaledSpace.InverseScaleFactor;
                ScaleBridgeSlice(invScale);
                int pi = bridge.atLegStart ? 0 : m - 1;
                int pn = bridge.atLegStart ? 1 : m - 2;
                Vector3d legEndRel = (Vector3d)(leg.scratchScaledSpace[pi] - center);
                Vector3d legOutward = (Vector3d)(leg.scratchScaledSpace[pi] - leg.scratchScaledSpace[pn]);

                string lineKey = string.Format(System.Globalization.CultureInfo.InvariantCulture,
                    "{0}|{1}|{2}", bridge.legRecordingId, bridge.legIndex,
                    bridge.atLegStart ? "s" : "e");
                string sideName = bridge.atLegStart ? "start" : "end";

                // Gates on the seam AS DRAWN (an anchored leg already sits on its conic, so it meets
                // it; a body-fixed leg is measured at the rotation it is drawn at).
                Vector3d seamRel = bridgeArcSliceScratch[0];
                SeamBridgeMeasure measure = MeasureDrawnSeam(
                    legEndRel, seamRel,
                    ResolveSliceOnwardTangent(bridgeArcSliceScratch, BridgeMergeSampleCount, 0));
                double angleDeg = measure.AngleRad * (180.0 / System.Math.PI);
                if (measure.Kind == SeamBridgeKind.SkipAngleTooLarge)
                {
                    ParsekLog.VerboseRateLimited(DriverTag, "bridge-angle." + lineKey,
                        string.Format(System.Globalization.CultureInfo.InvariantCulture,
                            "Seam bridge skipped (angle too large): rec={0} leg={1} side={2} " +
                            "angleDeg={3:F1} max={4:F1} measured=drawn anchored={5} seamTurnDeg={6:F2}",
                            bridge.legRecordingId, bridge.legIndex, sideName, angleDeg,
                            BridgeMaxAngleRadians * (180.0 / System.Math.PI), leg.wasAnchored,
                            leg.drawnSeamTurnDeg),
                        5.0);
                    return false;
                }
                if (measure.Kind == SeamBridgeKind.SkipMeetsConic)
                {
                    ParsekLog.VerboseRateLimited(DriverTag, "bridge-nearmeet." + lineKey,
                        string.Format(System.Globalization.CultureInfo.InvariantCulture,
                            "Seam bridge skipped (leg already meets conic): rec={0} leg={1} side={2} " +
                            "angleDeg={3:F3} gapRatio={4:F5} floor={5:F5} measured=drawn anchored={6} " +
                            "seamTurnDeg={7:F2}",
                            bridge.legRecordingId, bridge.legIndex, sideName, angleDeg,
                            measure.GapRatio, BridgeMeetFloorRadians, leg.wasAnchored, leg.drawnSeamTurnDeg),
                        5.0);
                    return false;
                }

                // Dynamic length: blend over a gap-scaled stretch of the conic.
                double gapLength = (seamRel - legEndRel).magnitude;
                double localRadius = seamRel.magnitude;
                double conicSpeed = ConicSpeedAtRadius(
                    body.gravParameter, conic.semiMajorAxis, localRadius / invScale) * invScale;
                double joinLength = ComputeBridgeJoinLength(
                    gapLength, localRadius, bridge.seamTimeGapSeconds, conicSpeed);
                int join = ResolveBridgeJoinIndex(bridgeArcSliceScratch, BridgeMergeSampleCount, joinLength);
                double joinAt = BridgeLengthToIndex(bridgeArcSliceScratch, join);

                // Samples too far apart to join near the wanted length (they follow the whole coast):
                // take them again close to the seam. The seam's own sample stays the same point.
                int arcSamplesBeforeJoin = join - 1;
                int halvings = 0;
                bool resampled = false;
                if (!IsBridgeJoinWithinLength(joinAt, joinLength))
                {
                    halvings = ResolveBridgeSpanHalvings(
                        BridgeBaseSpanSeconds(conic, body), joinLength, conicSpeed);
                    bool sampled = TryFillBridgeSliceOnDemand(bridge, conic, body, halvings);
                    if (sampled)
                    {
                        ScaleBridgeSlice(invScale);
                        join = ResolveBridgeJoinIndex(bridgeArcSliceScratch, BridgeMergeSampleCount, joinLength);
                        joinAt = BridgeLengthToIndex(bridgeArcSliceScratch, join);
                    }
                    if (!sampled || !IsBridgeJoinWithinLength(joinAt, joinLength))
                    {
                        double kmScale = ScaledSpace.ScaleFactor / 1000.0;
                        ParsekLog.VerboseRateLimited(DriverTag, "bridge-far." + lineKey,
                            FormatSeamBridgeNoNearJoin(bridge.legRecordingId, bridge.legIndex, sideName,
                                joinAt * kmScale, joinLength * kmScale, halvings, sampled),
                            5.0);
                        return false;
                    }
                    resampled = true;
                }

                // The signed-gap gate reads the conic's direction at the seam, so it runs on the
                // samples the bridge is drawn from.
                if (!IsSeamGapAhead(legEndRel, seamRel,
                        ResolveSliceOnwardTangent(bridgeArcSliceScratch, BridgeMergeSampleCount, 0)))
                {
                    ParsekLog.VerboseRateLimited(DriverTag, "bridge-overshoot." + lineKey,
                        string.Format(System.Globalization.CultureInfo.InvariantCulture,
                            "Seam bridge skipped (overshoot): rec={0} leg={1} side={2} angleDeg={3:F2} " +
                            "measured=drawn anchored={4} seamTurnDeg={5:F2} - previous end passed the next " +
                            "start, no real gap",
                            bridge.legRecordingId, bridge.legIndex, sideName, angleDeg, leg.wasAnchored,
                            leg.drawnSeamTurnDeg),
                        5.0);
                    return false;
                }

                Vector3d conicOnward = ResolveSliceOnwardTangent(
                    bridgeArcSliceScratch, BridgeMergeSampleCount, join);
                double tangentScale = 0.0;
                if (join < 1
                    || !TryBuildSeamBridgeCurve(
                        legEndRel, legOutward, bridgeArcSliceScratch[join], conicOnward,
                        body.Radius * invScale, BridgeMergeSampleCount, bridgePointScratch,
                        out tangentScale))
                {
                    ParsekLog.VerboseRateLimited(DriverTag, "bridge-curve." + lineKey,
                        string.Format(System.Globalization.CultureInfo.InvariantCulture,
                            "Seam bridge skipped (no smooth curve - degenerate or a tangent points back " +
                            "across the gap): rec={0} leg={1} side={2} angleDeg={3:F2} join={4}",
                            bridge.legRecordingId, bridge.legIndex, sideName, angleDeg, join),
                        5.0);
                    return false;
                }
                joinBetweenSamples = resampled;
                joinIndex = joinBetweenSamples ? arcSamplesBeforeJoin : join;
                joinPoint = bridgeArcSliceScratch[join] / invScale;

                if (!bridgeLineByRecording.TryGetValue(lineKey, out var entry))
                {
                    entry = new BridgeLineEntry
                    {
                        line = BuildLegVectorLine(lineKey, -1, BridgeMergeSampleCount + 1),
                    };
                    bridgeLineByRecording[lineKey] = entry;
                }
                // Bug 1: rebuild on a map-line mode flip (3D Draw3D <-> 2D Draw) - the in-place Vectrosity
                // swap leaves the 2D canvas line non-rendering. See RebuildLineForMode.
                int bridgeWantMode = MapLineUses3D() ? 1 : 2;
                if (entry.line != null && entry.lineMode != bridgeWantMode)
                    entry.line = RebuildLineForMode(entry.line, BridgeMergeSampleCount + 1);
                if (entry.line == null)
                    entry.line = BuildLegVectorLine(lineKey, -1, BridgeMergeSampleCount + 1);
                entry.lineMode = bridgeWantMode;
                var line = entry.line;
                if (line == null) return false;

                var pts = line.points3;
                if (pts == null || pts.Count < BridgeMergeSampleCount + 1) return false;
                for (int i = 0; i <= BridgeMergeSampleCount; i++)
                    pts[i] = center + (Vector3)bridgePointScratch[i];
                line.drawStart = 0;
                line.drawEnd = BridgeMergeSampleCount;

                // Layer 31 always; world-transform zeroing only in 3D mode (2D canvas children must keep
                // their canvas placement or they vanish on zoom-out - Bug 1). See PrepareMapLineTransform.
                PrepareMapLineTransform(line, pendingTargetLayer);
                if (!line.active) line.active = true;
                // Bug 1 fix: draw in the stock map-line mode (Draw3D / 2D Draw past the far-zoom
                // threshold) so the seam bridge never vanishes on zoom-out. See DrawMapLine.
                DrawMapLine(line);
                entry.lastDrawnFrame = frame;
                entry.legRecordingId = bridge.legRecordingId;
                entry.legIndex = bridge.legIndex;
                entry.atLegStart = bridge.atLegStart;
                entry.bodyName = bodyName;

                // Lazy: the curve diagnostics compute only when the rate limit actually emits. The
                // scratches are consumed synchronously within this call, so the capture is safe.
                double kmPerUnit = ScaledSpace.ScaleFactor / 1000.0;
                ParsekLog.VerboseRateLimited(DriverTag, "bridge-draw." + lineKey,
                    () => FormatSeamBridgeDrawn(
                        bridge.legRecordingId, bridge.legIndex, sideName,
                        bridge.arcIndex >= 0 ? "cached-arc" : "sampled-conic",
                        angleDeg, bodyName, join,
                        gapLength * kmPerUnit, joinLength * kmPerUnit, bridge.seamTimeGapSeconds,
                        tangentScale * kmPerUnit,
                        MaxChordDeviation(bridgePointScratch, BridgeMergeSampleCount + 1) * kmPerUnit,
                        leg.wasAnchored, leg.drawnSeamTurnDeg, joinAt * kmPerUnit, halvings),
                    2.0);
                return true;
            }

            /// <summary>
            /// Hides every cached leg line NOT drawn this frame (currently active but
            /// <c>lastDrawnFrame != frame</c>) via the pure <see cref="ShouldDeactivateLeg"/> contract.
            /// Returns the count hidden (diagnostic). Only flips currently-active lines, so the steady
            /// state where everything draws is a cheap scan.
            /// </summary>
            private int RunDeactivationSweep(int frame)
            {
                int deactivated = 0;
                foreach (var kvp in polylineCache)
                {
                    var legs = kvp.Value.legs;
                    if (legs == null) continue;
                    for (int i = 0; i < legs.Length; i++)
                    {
                        var line = legs[i].vectorLine;
                        if (line != null &&
                            ShouldDeactivateLeg(line.active, legs[i].lastDrawnFrame, frame))
                        {
                            line.active = false;
                            deactivated++;
                        }
                    }
                }
                return deactivated;
            }

            /// <summary>
            /// Forward-arc analogue of <see cref="RunDeactivationSweep"/> (Step 3 C): hides every cached
            /// forward-arc VectorLine NOT drawn this frame, via the SAME pure <see cref="ShouldDeactivateLeg"/>
            /// contract. A forward arc stops drawing when the window advances past it (icon moved into a new
            /// element), the ghost is gap-held, or the recording is removed; Draw3D is one-shot so the line
            /// must be explicitly deactivated or it lingers.
            /// </summary>
            private int RunForwardArcDeactivationSweep(int frame)
            {
                int deactivated = 0;
                foreach (var kvp in forwardArcCache)
                {
                    var arcs = kvp.Value.arcs;
                    if (arcs == null) continue;
                    for (int i = 0; i < arcs.Length; i++)
                    {
                        var line = arcs[i].vectorLine;
                        if (line != null &&
                            ShouldDeactivateLeg(line.active, arcs[i].lastDrawnFrame, frame))
                        {
                            line.active = false;
                            deactivated++;
                        }
                    }
                }
                return deactivated;
            }

            /// <summary>
            /// Returns the cached <see cref="ParsekTrackingStation"/> for the
            /// current scene, re-resolving via <c>FindObjectOfType</c> only
            /// when null or after a scene change (MINOR-1).
            /// </summary>
            private ParsekTrackingStation ResolveTrackingStationController(GameScenes scene)
            {
                if (cachedControllerScene != scene || cachedTsController == null)
                {
                    cachedTsController = FindObjectOfType<ParsekTrackingStation>();
                    cachedControllerScene = scene;
                }
                return cachedTsController;
            }

            /// <summary>
            /// Returns the cached <see cref="ParsekFlight"/> for the current
            /// scene, re-resolving via <c>FindObjectOfType</c> only when null
            /// or after a scene change (MINOR-1).
            /// </summary>
            private ParsekFlight ResolveFlightController(GameScenes scene)
            {
                if (cachedControllerScene != scene || cachedFlightController == null)
                {
                    cachedFlightController = FindObjectOfType<ParsekFlight>();
                    cachedControllerScene = scene;
                }
                return cachedFlightController;
            }

            /// <summary>
            /// The flight scene's own suppression set (todo MAP-FORWARD-LINE-OF-LIVE-VESSEL finding 3):
            /// exactly what the flight engine skips by list membership
            /// (<see cref="GhostMapPresence.ComputeFlightMapSuppressedRecordingIds(IReadOnlyList{Recording})"/>),
            /// never the Tracking Station's started-child parent hide. Refreshed on the Tracking
            /// Station's cadence and on every committed-list change.
            /// </summary>
            private HashSet<string> RefreshFlightSuppressedIds()
            {
                int stateVersion = RecordingStore.StateVersion;
                float now = Time.realtimeSinceStartup;
                if (!ShouldRefreshFlightPolylineSuppressedIds(
                        flightSuppressedStateVersion, stateVersion, now, flightSuppressedNextRefreshTime))
                    return flightSuppressedIds;
                flightSuppressedIds = ComputeFlightPolylineSuppressedIds(RecordingStore.CommittedRecordings);
                flightSuppressedStateVersion = stateVersion;
                flightSuppressedNextRefreshTime = now + FlightSuppressedRefreshIntervalSec;
                ParsekLog.VerboseOnChange(DriverTag, "polyline.flight-suppressed",
                    flightSuppressedIds.Count.ToString(System.Globalization.CultureInfo.InvariantCulture),
                    "Polyline flight suppression set refreshed: count=" + flightSuppressedIds.Count
                    + " stateVersion=" + stateVersion);
                return flightSuppressedIds;
            }

            /// <summary>
            /// Starts this frame's lazy ghost-visibility answers (todo MAP-FORWARD-LINE-OF-LIVE-VESSEL):
            /// one slot per committed index, resolved on first read by
            /// <see cref="ResolveMapLineHide"/>.
            /// </summary>
            private void BeginMapLineHideFrame(
                IReadOnlyList<Recording> committed, GhostPlaybackLogic.LoopUnitSet loopUnits, double currentUT)
            {
                int count = committed != null ? committed.Count : 0;
                if (mapLineHideByIndex.Length < count)
                {
                    mapLineHideByIndex = new MapLineGhostHideReason[count];
                    mapLineHideResolved = new bool[count];
                }
                else
                {
                    Array.Clear(mapLineHideResolved, 0, mapLineHideResolved.Length);
                }
                mapLineHideCommitted = committed;
                mapLineHideLoopUnits = loopUnits;
                mapLineHideUT = currentUT;
                drawnThisFrame.Clear();
            }

            // The members of a loop whose launch flies a path of its own this frame, by committed index: one
            // object for the walk and the forward pass, which compare recordings by reference.
            private readonly Dictionary<int, Recording> drawnThisFrame = new Dictionary<int, Recording>();

            private Recording DrawnThisFrame(int index, Recording rec)
            {
                if (rec == null || mapLineHideLoopUnits == null || !mapLineHideLoopUnits.IsMember(index))
                    return rec;
                if (!drawnThisFrame.TryGetValue(index, out Recording drawn))
                    drawnThisFrame[index] = drawn =
                        GhostPlaybackLogic.DrawnRecording(mapLineHideLoopUnits, index, rec, mapLineHideUT);
                return drawn;
            }

            private void DrawRunMembersAsFlown(int from)
            {
                for (int i = from; i < chainRunMemberScratch.Count; i++)
                    chainRunMemberScratch[i] = (chainRunMemberScratch[i].index,
                        DrawnThisFrame(chainRunMemberScratch[i].index, chainRunMemberScratch[i].rec));
            }

            /// <summary>
            /// Prints the scene-entry summary of the answers the first walk frame of this scene read,
            /// once per scene (after the walk and the forward pass, which resolve the answers).
            /// </summary>
            private void FlushMapLineHideSceneEntrySummary()
            {
                if (!mapLineHideSceneEntryPending) return;
                mapLineHideSceneEntryPending = false;
                ParsekLog.Verbose(DriverTag, FormatMapLineSceneEntrySummary(
                    HighLogic.LoadedScene.ToString(), mapLineHideUT, mapLineHideEntryShown,
                    mapLineHideEntryHistorical, mapLineHideEntryExternal, mapLineHideEntryPredictedTail,
                    mapLineHideEntryHiddenIds));
                mapLineHideEntryShown = mapLineHideEntryHistorical = mapLineHideEntryExternal =
                    mapLineHideEntryPredictedTail = 0;
                mapLineHideEntryHiddenIds.Clear();
            }

            /// <summary>
            /// This frame's answer of the shared ghost-visibility decision for committed index
            /// <paramref name="index"/>, resolved once per frame. A change of answer is logged once
            /// per recording.
            /// </summary>
            private MapLineGhostHideReason ResolveMapLineHide(int index, Recording rec)
            {
                if (rec == null || index < 0 || index >= mapLineHideResolved.Length
                    || mapLineHideCommitted == null || index >= mapLineHideCommitted.Count)
                    return MapLineGhostHideReason.None;
                if (mapLineHideResolved[index])
                    return mapLineHideByIndex[index];
                MapLineGhostHideReason reason =
                    GhostMapPresence.ResolveMapLineGhostHideReasonNow(
                        rec, index, mapLineHideCommitted, mapLineHideLoopUnits, mapLineHideUT);
                mapLineHideByIndex[index] = reason;
                mapLineHideResolved[index] = true;
                LogMapLineHideChange(rec, reason);
                return reason;
            }

            private void LogMapLineHideChange(Recording rec, MapLineGhostHideReason reason)
            {
                string id = rec.RecordingId;
                if (string.IsNullOrEmpty(id)) return;
                MapLineGhostHideReason last;
                bool known = mapLineHideLogged.TryGetValue(id, out last);
                if (mapLineHideSceneEntryPending && !known)
                {
                    mapLineHideLogged[id] = reason;
                    switch (reason)
                    {
                        case MapLineGhostHideReason.None: mapLineHideEntryShown++; break;
                        case MapLineGhostHideReason.HistoricalNotReplayed: mapLineHideEntryHistorical++; break;
                        case MapLineGhostHideReason.ExternalVesselSuppressed: mapLineHideEntryExternal++; break;
                        default: mapLineHideEntryPredictedTail++; break;
                    }
                    if (reason != MapLineGhostHideReason.None)
                        mapLineHideEntryHiddenIds.Add(id);
                    return;
                }
                if (known ? last == reason : reason == MapLineGhostHideReason.None)
                    return;
                mapLineHideLogged[id] = reason;
                ParsekLog.Verbose(DriverTag, string.Format(System.Globalization.CultureInfo.InvariantCulture,
                    "Polyline ghost line {0}: rec={1} vessel='{2}' reason={3} scene={4} ut={5:F1}",
                    reason == MapLineGhostHideReason.None ? "shown" : "hidden",
                    id, rec.VesselName, reason, HighLogic.LoadedScene, mapLineHideUT));
            }

            /// <summary>
            /// Resolves a CelestialBody by name via a per-scene cached
            /// name->body map (MINOR-2), avoiding the linear
            /// <c>FlightGlobals.Bodies</c> scan per leg per frame. The map is
            /// rebuilt once per scene (bodies are stable within a scene; the
            /// scene-change handler also clears it).
            /// </summary>
            private CelestialBody ResolveBodyByName(GameScenes scene, string name)
            {
                if (string.IsNullOrEmpty(name)) return null;
                EnsureBodyMap(scene);
                return bodyByName.TryGetValue(name, out var body) ? body : null;
            }

            /// <summary>The active leg's span, body and drawn end longitudes for the head log lines.
            /// Places two surface points, so call it only for a line that prints.</summary>
            private string DescribeActiveLeg(GameScenes scene, LegPolyline[] legs, int activeLeg)
            {
                if (activeLeg < 0) return "activeLeg=none";
                var al = legs[activeLeg];
                int mAl = al.PointCount;
                CelestialBody alBody = ResolveBodyByName(scene, al.bodyName);
                if (alBody != null && mAl >= 1)
                    return string.Format(System.Globalization.CultureInfo.InvariantCulture,
                        "DRAWN-leg{0}=[{1:F1},{2:F1}] span={3:F0}s body={4} pts={5} lon0={6:F1} lonN={7:F1} alt0={8:F0} altN={9:F0}",
                        activeLeg, al.startUT, al.endUT, al.endUT - al.startUT, al.bodyName ?? "(null)", mAl,
                        LegPointBodyRelLonDeg(alBody, al.lats[0], al.lons[0], al.alts[0]),
                        LegPointBodyRelLonDeg(alBody, al.lats[mAl - 1], al.lons[mAl - 1], al.alts[mAl - 1]),
                        al.alts[0], al.alts[mAl - 1]);
                return string.Format(System.Globalization.CultureInfo.InvariantCulture,
                    "DRAWN-leg{0}=[{1:F1},{2:F1}] span={3:F0}s body={4} pts={5} (no body/pts)",
                    activeLeg, al.startUT, al.endUT, al.endUT - al.startUT, al.bodyName ?? "(null)", mAl);
            }

            /// <summary>
            /// Rebuilds the per-scene name-&gt;CelestialBody map when it is empty
            /// or stale (scene changed). Bodies are stable within a scene; the
            /// scene-change handler clears the map.
            /// </summary>
            private void EnsureBodyMap(GameScenes scene)
            {
                if (bodyMapScene == scene && bodyByName.Count != 0) return;
                bodyByName.Clear();
                var bodies = FlightGlobals.Bodies;
                if (bodies != null)
                {
                    for (int i = 0; i < bodies.Count; i++)
                    {
                        var b = bodies[i];
                        if (b != null && !string.IsNullOrEmpty(b.name))
                            bodyByName[b.name] = b;
                    }
                }
                bodyMapScene = scene;
            }

            /// <summary>
            /// FIX #27 surface seam (a <see cref="BodySurfaceProvider"/>):
            /// resolves a body's radius from the per-scene body map for the pure
            /// cover-exclusion builder. Returns false for an unknown body so the
            /// builder keeps every segment (byte-identical to the pre-fix path).
            /// Only the radius is needed (CHANGE 2: the exclusion boundary is the
            /// surface, not the atmosphere top).
            /// </summary>
            private bool ResolveBodySurface(string bodyName, out BodySurfaceInfo info)
            {
                info = default(BodySurfaceInfo);
                if (string.IsNullOrEmpty(bodyName)) return false;
                if (!bodyByName.TryGetValue(bodyName, out var body) || body == null)
                    return false;
                info = new BodySurfaceInfo
                {
                    radius = body.Radius,
                    // PREDICTED-TAIL: the span-above-surface test needs GM to propagate the
                    // conic's mean anomaly to its own endpoints. Unset (a provider that fills
                    // only the radius) fails that test closed, keeping the pre-fix behaviour.
                    gravParameter = body.gravParameter
                };
                return true;
            }

            /// <summary>
            /// Per-body gravitational-parameter seam (Step 1): resolves a body's GM from the per-scene body
            /// map for <see cref="ForwardRenderWindow.ComputeForwardWindow"/>'s full-loop period test.
            /// Returns NaN for an unknown body so the period is non-finite and no segment is classified a
            /// full loop (the chain still stops on body-change / end-of-data, per the plan's null-mu note).
            /// </summary>
            private double ResolveBodyMu(string bodyName)
            {
                if (string.IsNullOrEmpty(bodyName)) return double.NaN;
                if (!bodyByName.TryGetValue(bodyName, out var body) || body == null)
                    return double.NaN;
                return body.gravParameter;
            }

            /// <summary>
            /// FORWARD ADDITIVE PASS (Step 3, forward-trajectory-render plan, Option 1). For one recording,
            /// computes the per-ghost forward render window from the re-aimed EFFECTIVE segments and enqueues
            /// the FUTURE legs (B') + FUTURE arcs (C) ahead of the icon, up to the forward stop (first
            /// full-loop closed orbit / first SOI change / end of data). PURELY ADDITIVE: nothing here
            /// touches <c>drewNonOrbitalLegRecordings</c> / <c>anyDrawn</c>, so the current element renders
            /// (and publishes ownership) exactly as today (the SAFEST Step 3 CRITICAL option (a)).
            ///
            /// CRITICAL sourcing: the forward geometry comes from
            /// <see cref="GhostMapPresence.ResolveEffectiveMapOrbitSegments(int,string,List{OrbitSegment},double,GhostPlaybackLogic.LoopUnitSet,out long)"/>
            /// (re-aim-resolved, == recorded by reference for faithful members), NOT raw
            /// <c>rec.OrbitSegments</c>, and the forward-arc cache keys on the re-aim window index so a
            /// synodic-window rollover re-samples.
            ///
            /// GAP-HOLD: when the Director is HOLDING / HIDING this ghost (re-aim trim gap or interior
            /// FlexibleSoi gap), it stamps no fresh seed / TracedPath, so
            /// <c>ShadowRenderDriver.IsDirectorTracking</c> is false for a ghost-bearing recording - draw NO
            /// forward range (matching the Director's own visibility, the plan's gap-hold edge case).
            /// </summary>
            private void DecideForwardWindowForRecording(
                GameScenes scene, int recordingIndex, Recording rec, LegPolylineSet set,
                double headUT, double currentUT, GhostPlaybackLogic.LoopUnitSet loopUnits,
                uint ghostPid, int drawFrame, BodySurfaceProvider surface,
                IReadOnlyList<Recording> committed, HashSet<string> suppressedIds,
                ref int frameForwardLegs, ref int frameForwardArcs, ref int frameForwardSkippedGapHold,
                bool boundaryOverlapSecondary = false, bool leglessEntry = false,
                long copyCycle = GhostPlaybackLogic.PrimaryCopyCycle)
            {
                if (rec == null || string.IsNullOrEmpty(rec.RecordingId)) return;
                runCopyCycle = copyCycle;

                // CHAIN DEDUPE (playtest-4 chain-boundary fix): the run below is computed over the WHOLE
                // chain, so it must run ONCE per chain per frame. The first non-hidden member the walk
                // reaches runs it - for a looped chain that is exactly the active member (siblings are
                // renderHidden). A later visible member of the same chain (historical non-loop chains,
                // where every member passes the renderHidden gate) skips, which also prevents
                // double-enqueueing the same run legs/arcs.
                //
                // BOUNDARY-OVERLAP SECONDARY (launch->escape seam render fix): the secondary forward pass runs
                // for the SAME chain as the primary but at the EARLY-LAUNCH instance's headUT (a different
                // recorded-span phase), so it must NOT share the primary's chain-dedupe slot - it is a distinct
                // logical run. Skip the primary dedupe set entirely for the secondary; it is called at most once
                // per recording per frame from the walk, so it cannot double-run on its own.
                if (!boundaryOverlapSecondary
                    && rec.IsChainRecording && !chainRunProcessedThisFrame.Add(rec.ChainId))
                    return;

                // GAP-HOLD gate: a ghost-bearing recording the Director is NOT tracking this frame is held
                // / hidden in an interior gap (re-aim trim / FlexibleSoi). Draw no forward range. A pid-0
                // recording (no proto ghost - debris, or an ending the terminal gate refuses) has no Director hide concept; its
                // visibility is already governed by the renderHidden / static-skip gates above, so it falls
                // through. Reusing the same freshness predicate the icon-drive / line patches read keeps the
                // forward pass consistent with the current-element decision.
                //
                // The BOUNDARY-OVERLAP SECONDARY bypasses the gap-hold gate: its visibility is governed by the
                // DecideUnitSecondaryRenderAt in-window decision at the call site, and its map ghost
                // may not exist yet while its forward ascent already draws.
                if (!boundaryOverlapSecondary
                    && ghostPid != 0
                    && !Parsek.MapRender.ShadowRenderDriver.IsDirectorTracking(ghostPid, drawFrame))
                {
                    frameForwardSkippedGapHold++;
                    ParsekLog.VerboseRateLimited(DriverTag, "fwd-gaphold." + rec.RecordingId,
                        string.Format(System.Globalization.CultureInfo.InvariantCulture,
                            "Forward pass skipped (Director gap-hold): rec={0} pid={1} headUT={2:F1}",
                            rec.RecordingId, ghostPid, headUT),
                        5.0);
                    return;
                }

                // CHAIN-AWARE RUN MEMBERSHIP (playtest-4 fix): a chain splits one logical flight across
                // multiple recordings at handoff seams, so the run window and the run legs/arcs must span
                // the chain - a launch segment with zero OrbitSegments inherits its window from the next
                // member's conics (ascent leg no longer draws alone), and after the handoff the previous
                // member's legs persist as run legs (the ascent leg no longer vanishes). Standalone
                // recordings collect as a single member, byte-identical to the pre-chain behaviour.
                CollectChainRunMembers(committed, rec, recordingIndex, chainRunMemberScratch, loopUnits);
                DrawRunMembersAsFlown(0);

                // MAP-FORWARD-LINE-OF-LIVE-VESSEL: the run is the line ahead of the ghost the member
                // holding the head plays now. When that member's ghost is one the player cannot see
                // (historical, or its vessel live), no run draws, even when the walk reached a later
                // member of the chain first that is itself visible. The boundary-overlap secondary is
                // a loop's second head, never hidden.
                if (!boundaryOverlapSecondary)
                {
                    if (isMapLineShown == null)
                        isMapLineShown = (idx, r) => ResolveMapLineHide(idx, r) == MapLineGhostHideReason.None;
                    int headMember = FindRunMemberHoldingHead(chainRunMemberScratch, headUT, isMapLineShown);
                    if (headMember >= 0)
                    {
                        var held = chainRunMemberScratch[headMember];
                        MapLineGhostHideReason headHide = ResolveMapLineHide(held.index, held.rec);
                        if (headHide != MapLineGhostHideReason.None)
                        {
                            ParsekLog.VerboseRateLimited(DriverTag, "fwd-ghosthidden." + rec.RecordingId,
                                string.Format(System.Globalization.CultureInfo.InvariantCulture,
                                    "Forward pass skipped (ghost at head not visible): rec={0} headMember={1} " +
                                    "reason={2} headUT={3:F1} members={4}",
                                    rec.RecordingId, held.rec.RecordingId, headHide, headUT,
                                    chainRunMemberScratch.Count),
                                5.0);
                            return;
                        }
                    }
                }

                List<OrbitSegment> windowSegs = CollectRunMemberSegments(
                    currentUT, headUT, loopUnits, committed, out double chainDataStartUT, out double chainDataEndUT);

                ForwardRenderWindow.ForwardWindow window =
                    ForwardRenderWindow.ComputeForwardWindow(
                        windowSegs, headUT, ResolveBodyMu, chainDataEndUT,
                        double.IsInfinity(chainDataStartUT) ? double.NaN : chainDataStartUT);
                // Head before the recording (chain) starts: no ghost exists yet, so none of its
                // path draws (todo MAP-FUTURE-RECORDING-PATH-DRAWN-EARLY). An early return in both
                // paths, before the group lookup (design-map-lines-by-section.md 3.1).
                if (window.Reason == ForwardRenderWindow.ForwardStopReason.BeforeDataStart)
                {
                    LogRunNotStarted(rec.RecordingId, ghostPid, headUT, new ChainDataStart
                    {
                        StartUT = chainDataStartUT, Members = chainRunMemberScratch.Count,
                    });
                    return;
                }

                // MAP LINES BY SECTION, step 4 (design-map-lines-by-section.md 3.1, 3.6): the head's
                // group decides the window. With one the run goes on past an icon on a full-loop
                // closed orbit or a run with no element at the head, and is drawn from the head to
                // the group's drawing stop; with none (a fallback, 2.8) it is today's window
                // exactly: ResolveDrawFromUT (the run is DRAWN from the icon forward, owner ruling
                // 2026-12-01) to ResolveDrawStopUT (it stops at the next orbit, option B). The group
                // reaches the draw only through DecideForwardRunWindow and the window it returns
                // (source-gated by MapGroupDrawGateTests).
                MapGroupAnswer mapGroup = ResolveMapGroupForDraw(
                    rec, headUT, drawFrame, loopUnits, committed, boundaryOverlapSecondary);
                // A recording with no traced legs (7.4 row 7) enters after the walk only to give its
                // line the run's answer: with no group it keeps today's line, so the pass stores and
                // draws nothing for it.
                if (leglessEntry && mapGroup.Group == null)
                {
                    LogLeglessFallback(rec.RecordingId, mapGroup);
                    return;
                }
                // The line goes on across branch points to the group's end (2.6). A run whose pieces
                // are still ahead, while another run's piece holds the head, draws nothing: that run
                // draws them (the 1 s before-data slack would draw them twice).
                if (!TakeLinePieces(rec, mapGroup, headUT, currentUT, committed, loopUnits,
                        ref windowSegs, ref window, ref chainDataEndUT))
                    return;
                // The stay test and the stay ellipse read the head member's map vessel once (3.3,
                // 3.5). The boundary-overlap secondary is a second head of the same recording and
                // draws no stay ellipse.
                bool stockLineFull = StockLineFullAtHead(mapGroup.Group, headUT, drawFrame,
                    leglessEntry ? int.MaxValue : recordingIndex, out StayStockRead stayRead);
                StayEllipsePlan stayPlan = boundaryOverlapSecondary
                    ? default(StayEllipsePlan)
                    : DecideStayEllipse(mapGroup.Group, windowSegs, headUT, stayRead, stayBodyFacts,
                        stayInitialRotation);
                if (stayPlan.Reason == StayEllipseMeasuredOnly || stayPlan.Reason == StayEllipseNoElements)
                    LogStayEllipseRefused(stayRead.MemberId ?? rec.RecordingId, mapGroup.Group, stayPlan);
                ForwardRunWindow runWindow = DecideForwardRunWindow(
                    window, mapGroup.Group, windowSegs, headUT, chainDataEndUT, surface,
                    stockLineFull || stayPlan.Draw);
                if (!runWindow.Draw)
                    return; // no group and the icon is ON a full-loop closed orbit / on no element: no run

                double winStart = runWindow.From;
                double winStop = runWindow.Stop;

                // C4 (re-aim descent "two lines next to each other during the loiter"): when the loiter head
                // sits in a gap, ComputeForwardWindow takes the OPEN-element branch and returns StopUT=Infinity
                // (the recorded trajectory continues forward), which the past-end chainDataEndUT clamp above does
                // NOT guard. So the STATIC forward run-leg pass below paints the descent-trigger TRANSFER member's
                // post-conic deorbit-tail legs (its recorded approach down to the seam) as a second line beside
                // the parking conic for the ENTIRE loiter. Cap winStop at the transfer member's SHIFTED conic end
                // PER chain-run member (so the clamp fires regardless of which member drives the run — mirroring
                // the chainDataEndUT per-member clamp), so the forward run never reaches those legs; the I1
                // head-gated primary pass is the only thing that sweeps the deorbit tail in near the trigger.
                // Byte-identical for non-descent members / non-re-aim chains (ClampChainDataEndForDescentTransfer
                // returns winStop unchanged), so an open-element non-descent run keeps StopUT=Infinity.
                for (int mi = 0; mi < chainRunMemberScratch.Count; mi++)
                    winStop = ClampChainDataEndForDescentTransfer(
                        winStop, chainRunMemberScratch[mi].index, loopUnits, currentUT);

                // The run's answer for its head-gated legs (design 3.2): every member's head leg is
                // clipped after the walk from this one value, never from a second resolve. The
                // boundary-overlap secondary is a second head of the same recording and keeps
                // today's whole head leg, so it stores nothing.
                // A piece taken from further along the line (2.6) has no head leg and gets no
                // answer: its own run, not started, gives none either.
                if (!boundaryOverlapSecondary)
                    for (int mi = 0; mi < chainRunMemberScratch.Count; mi++)
                        if (IsOwnRunMember(chainRunMemberScratch[mi].rec, rec))
                            runLegClips[chainRunMemberScratch[mi].rec.RecordingId] =
                            new RunLegClipEntry
                            {
                                Window = runWindow, HeadUT = headUT, Frame = drawFrame,
                                StockLinePid = stayRead.StockLinePid, StaySma = stayRead.StaySma,
                                StayEcc = stayRead.StayEcc,
                            };

                // SEAM BRIDGE candidates (playtest 7, generalized): every drawn body-fixed-or-future
                // leg of this chain is bridge-eligible on BOTH sides; DecideSeamBridges below finds the
                // adjacent conics and applies the angle + signed-gap gates. The HEAD leg (drawn by the
                // head-gated pass) is a candidate when it is body-fixed (an anchorable head leg is
                // rotated onto the conic seam by the draw-time anchor, so it already connects).
                //
                // DESCENT TRIGGER: a descent member reaching the forward pass as `rec` (it does during
                // its Descent window: primaryRenders is true there) is not in chainRunMemberScratch and
                // would otherwise add its body-fixed descent leg as a bridge candidate, and
                // DecideSeamBridges would bridge INTO/OUT OF it. A descent member must be fully out of
                // the run, so AddHeadLegBridgeCandidate adds nothing for it - its descent line comes
                // only from its own trigger-gated primary pass.
                bridgeLegScratch.Clear();
                // The head leg's member: the run's own recording when one of its legs holds the
                // head, else the chain member that does (todo MAP-SEAM-BRIDGE-HEAD-ON-LATER-PIECE: a
                // non-loop chain's run is driven by the first member the walk reaches, while the
                // ghost may already ride a later piece's burn).
                AddHeadLegBridgeCandidate(
                    recordingIndex, rec, set, currentUT, headUT, loopUnits, runWindow,
                    boundaryOverlapSecondary, surface, suppressedIds, drawFrame);

                // FORWARD SEAM TURN (todo MAP-FORWARD-ONESIDED-LEG-ROTATED): a body-fixed stretch
                // ahead of the head that starts where an orbit ends is drawn in the planet's
                // rotation at that seam, so it meets the end of the inertial conic before it
                // instead of sitting omega * (seam - head) around the body from it. The carry walks
                // the run's legs in time order (the head leg included, so a stretch the head is
                // already on turns by 0); a skipped member breaks the stretch.
                chainRunSeamSegsScratch.Clear();
                for (int mi = 0; mi < chainRunMemberScratch.Count; mi++)
                {
                    List<OrbitSegment> memberPlayback =
                        CoastBridgePlayback.PlaybackOrbitSegments(chainRunMemberScratch[mi].rec);
                    if (memberPlayback != null)
                        chainRunSeamSegsScratch.AddRange(memberPlayback);
                }
                ForwardSeamCarry seamCarry = default(ForwardSeamCarry);

                for (int mi = 0; mi < chainRunMemberScratch.Count; mi++)
                {
                    var member = chainRunMemberScratch[mi];

                    // DESCENT TRIGGER (defence in depth): CollectChainRunMembers already excludes descent
                    // members, but a chain=none descent member reaching this pass as `rec` is added by the
                    // non-chain direct-add path (it is not a chain recording, so the chain-member exclusion
                    // loop is never entered for it). Skip it here too so its run LEGS (B'), run ARCS (C), and
                    // its participation in seam-bridge construction (the FUTURE-leg bridge candidates added
                    // below) are ALL suppressed - the descent member is fully out of the forward run, and its
                    // descent line is drawn solely by its own trigger-gated primary pass at the re-anchored
                    // rotation-aligned head. A non-descent member is byte-identical (guard false).
                    if (IsDescentTriggerMember(member.index, loopUnits))
                    {
                        seamCarry = default(ForwardSeamCarry);
                        continue;
                    }

                    // ---- (B') RUN LEGS: any non-orbital leg of this member overlapping the run window,
                    // EXCLUDING the current head leg (drawn by the head-gated pass of the visible member).
                    // Enqueued forward=true so they never flip the ownership signal.
                    LegPolylineSet memberSet = default(LegPolylineSet);
                    bool haveLegs;
                    if (ReferenceEquals(member.rec, rec))
                    {
                        memberSet = set;
                        haveLegs = set.legs != null;
                    }
                    else
                    {
                        // Hidden / sibling member: the walk never vetted it this frame (looped-chain
                        // visibility keeps exactly one member visible), so mirror the walk's
                        // RECORDING-level static gates here (suppression / debris / no-points) and build
                        // its leg cache on demand (content-hash gated, so steady-state cost is a dict hit).
                        if (ClassifyPolylineStaticSkip(member.rec, suppressedIds)
                            != PolylineStaticSkipReason.None)
                        {
                            seamCarry = default(ForwardSeamCarry);
                            continue; // legs AND arcs of an excluded member stay out of the run
                        }
                        RefreshForRecording(member.rec, surface, liveGapSampler);
                        haveLegs = polylineCache.TryGetValue(member.rec.RecordingId, out memberSet)
                            && memberSet.legs != null;
                    }

                    if (haveLegs)
                    {
                        // The member's re-aimed transfer conic replaces its recorded heliocentric legs
                        // (todo LOOP-SUN-LEG-DRAWN-OFF-PATH).
                        List<OrbitSegment> memberLandingTurnSegs = null;
                        var memberLandingTurnBodies = default(TurnedBodies);
                        List<OrbitSegment> memberLaunchTurnSegs = null;
                        var memberLaunchTurnBody = default(TurnedBodies);
                        TryResolveReaimedLegFilter(member.index, member.rec, currentUT, loopUnits,
                            out ReaimedLegFilter memberReaimLegs, runCopyCycle);
                        if (loopUnits != null
                            && loopUnits.TryGetUnitForMember(member.index, out GhostPlaybackLogic.LoopUnit memberUnit)
                            && memberUnit.FliesAimedOrbits)
                        {
                            // An arrival-turned window's target-body legs anchor on its turned conics
                            // (todo MAP-REAIM-LANDING-LEG-UNTURNED).
                            memberLandingTurnSegs = GhostMapPresence.ResolveLandingTurnedMapOrbitSegments(
                                member.index, member.rec.RecordingId, member.rec.OrbitSegments, currentUT,
                                loopUnits, out memberLandingTurnBodies, runCopyCycle);
                            memberLaunchTurnSegs = GhostMapPresence.ResolveLaunchTurnedMapOrbitSegments(
                                member.index, member.rec.RecordingId, member.rec.OrbitSegments, currentUT,
                                loopUnits, out memberLaunchTurnBody, runCopyCycle);
                        }
                        for (int li = 0; li < memberSet.legs.Length; li++)
                        {
                            var leg = memberSet.legs[li];
                            double legSeamUT = ResolveForwardLegSeamUT(
                                member.rec.OrbitSegments, chainRunSeamSegsScratch, leg.bodyName,
                                leg.startUT, leg.endUT, ref seamCarry);
                            if (!ShouldDrawForwardLeg(leg.startUT, leg.endUT, winStart, winStop, headUT))
                                continue;
                            // The part of the leg the head's group draws (design 3.2): none for a
                            // same-orbit coast inside a stay drawn as an ellipse, up to the stop for
                            // a leg that straddles it, the whole leg with no group.
                            MapLegClip fwdClip = DecideRunLegClip(runWindow, false, leg.startUT, leg.endUT, headUT);
                            if (!fwdClip.Draw)
                                continue;
                            if (memberReaimLegs.Supersedes(
                                    member.rec.OrbitSegments, leg.bodyName, leg.startUT, leg.endUT))
                            {
                                LogLegSupersededByReaimedConic(
                                    "forward", member.rec.RecordingId, li, leg.startUT, leg.endUT, leg.bodyName);
                                continue;
                            }
                            // Every leg past the gate lies ahead of the icon (the draw window starts
                            // at the head): it draws anchored when possible, body-fixed otherwise,
                            // connected by the seam bridges; a body-fixed stretch after an orbit is
                            // turned to its seam (legSeamUT above), so its start meets the conic.
                            CelestialBody legBody = ResolveBodyByName(scene, leg.bodyName);
                            if (legBody == null) continue;
                            if (!WillLegDraw(leg.PointCount, true)) continue;
                            // A coast on one orbit cut out of its own recording's conics (an EVA, a
                            // short physics spell) lies on that orbit, and a stretch that leads into
                            // an orbit ends on it (3.8): no seam turn.
                            // Asked of the list the conic anchor brackets the leg with (ApplyHeadLegClips).
                            List<OrbitSegment> legAnchorSegs = SelectLegAnchorSegments(
                                memberLandingTurnSegs, memberLandingTurnBodies,
                                memberLaunchTurnSegs, memberLaunchTurnBody, leg.bodyName);
                            bool legInSpace = DecideLegInSpace(
                                runWindow, legAnchorSegs ?? member.rec.OrbitSegments, leg.bodyName, leg.startUT, leg.endUT);
                            // A way down that a wait brings back over its place is drawn as it is flown.
                            GhostPlaybackLogic.PieceClock legClock = GhostPlaybackLogic.ResolvePieceClock(
                                member.index, currentUT, headUT, leg.startUT, committed, loopUnits);
                            double legSeamSpin = legInSpace
                                ? 0.0 : legClock.Spin(ForwardLegSeamSpinSeconds(legSeamUT, headUT));
                            if (legSeamSpin != 0.0)
                                // Per frame per turned leg: the interpolated key and message are
                                // built only when the line emits.
                                ParsekLog.VerboseRateLimited(DriverTag, $"fwd-seam-turn.{member.rec.RecordingId}",
                                    System.Globalization.CultureInfo.InvariantCulture,
                                    $"Forward leg turned to its seam: rec={member.rec.RecordingId} leg={li} " +
                                    $"[{leg.startUT:F1},{leg.endUT:F1}] body={leg.bodyName} " +
                                    $"seamUT={legSeamUT:F1} headUT={headUT:F1} spinS={legSeamSpin:F1} waitS={legClock.ExtraSeconds:F1} " +
                                    $"turnDeg={SeamTurnDegrees(legSeamSpin, legBody.rotationPeriod):F2}",
                                    5.0);
                            pendingDraws.Add(new PendingLegDraw
                            {
                                recordingId = member.rec.RecordingId,
                                legIndex = li,
                                body = legBody,
                                rec = member.rec,
                                ownedByTreatment = false, // forward legs always Driver-direct (no proto to own)
                                ghostPid = ghostPid,
                                forward = true,
                                requireConicAnchor = false,
                                seamSpinSeconds = legSeamSpin,
                                inSpace = legInSpace,
                                inSpaceHeadUT = headUT - legClock.ExtraSeconds,
                                hasClip = true,
                                clipFromUT = fwdClip.From,
                                clipToUT = fwdClip.To,
                                turnBackSeconds = ResolveLegTurnBackSeconds(
                                    member.index, member.rec.RecordingId, leg.bodyName, legBody,
                                    legClock.LiveUT, legClock.DrawnUT, committed, loopUnits, FlownAt(leg)),
                                turnBack = ResolveLegLoopTurnBack(
                                    member.index, legClock.LiveUT, legClock.DrawnUT, committed, loopUnits, FlownAt(leg)),
                                anchorSegments = legAnchorSegs,
                            });
                            frameForwardLegs++;
                            // PAINTED publish (V1-REPLAY-LINE-BLINK), keyed on the MEMBER whose leg this
                            // is - not on the recording that happens to be driving the chain run. The run
                            // spans every chain member, so crediting the driver would both over-credit it
                            // with siblings' geometry and leave the siblings unmarked. See the set's doc
                            // comment in GhostMapPresence for what this signal does and does not promise.
                            if (MapRenderTrace.IsEnabled)
                                GhostMapPresence.NotePaintedRecordingLine(member.rec.RecordingId);

                            // Every drawn run leg is a FUTURE leg and bridge-eligible. Anchored future
                            // legs are harmless to include: the draw-time anchor puts them ON the conic
                            // seam, so their bridge degenerates into the arc's own (clipped) lead-in/tail.
                            {
                                bridgeLegScratch.Add(new BridgeLegCandidate
                                {
                                    recordingId = member.rec.RecordingId,
                                    rec = member.rec,
                                    legIndex = li,
                                    startUT = leg.startUT,
                                    endUT = leg.endUT,
                                    bodyName = leg.bodyName,
                                    hasClip = true,
                                    clipFromUT = fwdClip.From,
                                    clipToUT = fwdClip.To,
                                });
                            }
                        }
                    }

                    // ---- (C) RUN ARCS: this member's StockConic segments overlapping the run
                    // (above-surface, EXCLUDING the one the icon sits on - stock draws that). Per-member
                    // selection against the chain-wide window; each member keeps its OWN forwardArcCache
                    // entry keyed on its own selected set + re-aim window. Reuse the per-Driver scratch
                    // buffer (clear-and-fill); arcIndices is consumed synchronously below, before the
                    // next member's selection refills it.
                    List<OrbitSegment> memberCoalesced = chainRunMemberSegsScratch[mi];
                    if (memberCoalesced == null || memberCoalesced.Count == 0) continue;
                    List<int> arcIndices = forwardArcIndexScratch;
                    // The arc the head sits on is drawn here exactly when its stock line is not
                    // shown this frame. A member with no map ProtoVessel that can never get one (a
                    // recovery or boarding ending) has none: drawn whole. A member with a map vessel
                    // has one unless this frame's placement record is off the conic (step 7: a
                    // conic under the ground with no clip, or any other hidden line), which the
                    // placement pass decides after this pass: selected now, drawn or skipped in the
                    // draw pass (PendingForwardArcDraw.currentArcPid).
                    uint memberPid = GhostMapPresence.GetGhostVesselPidForRecording(member.index);
                    bool includeCurrentArc = ShouldForwardDrawCurrentArc(
                        memberPid,
                        GhostMapPresence.ResolveGhostProtoPresenceTerminal(member.rec));
                    uint currentArcPid = includeCurrentArc ? 0u : memberPid;
                    // Inside a stay drawn as an ellipse (stock's, or this pass's own below, 3.5) a
                    // conic of that stay is not selected (3.4).
                    SelectForwardArcSegmentIndices(
                        memberCoalesced, winStart, winStop, headUT, surface, arcIndices,
                        includeCurrentArc || currentArcPid != 0u,
                        runWindow.StayEllipse && stayPlan.HasStayOrbit, stayPlan.StayOrbit);
                    if (includeCurrentArc && arcIndices.Count > 0)
                        ParsekLog.VerboseRateLimited(DriverTag, "fwd-current-arc." + member.rec.RecordingId,
                            string.Format(System.Globalization.CultureInfo.InvariantCulture,
                                "Forward pass draws the current arc (no stock line: no map vessel, terminal={0}): " +
                                "rec={1} headUT={2:F1} arcs={3}",
                                member.rec.TerminalStateValue?.ToString() ?? "none",
                                member.rec.RecordingId, headUT, arcIndices.Count),
                            5.0);
                    if (arcIndices.Count > 0)
                    {
                        // Key on the ACTUAL selected segment set (+ re-aim window), NOT on
                        // currentElementIndex: with past arcs included, the same currentElementIndex maps
                        // to different selections as the icon crosses element boundaries within a run
                        // (the excluded current arc changes), so an index-only key would serve a stale
                        // cached arc set. The selected indices fully determine the sampled geometry for a
                        // given re-aim window.
                        string cacheKey = BuildForwardArcKey(
                            arcIndices, chainRunMemberReaimScratch[mi], chainRunMemberReaimDigestScratch[mi]);
                        // H1: the boundary-overlap secondary forward pass writes/reads under a namespaced key
                        // so it never overwrites the primary's same-recording arcs within one frame. The
                        // PendingForwardArcDraw stores the dictKey so the draw pass reads the right arc set.
                        string dictKey = ForwardArcDictKey(member.rec.RecordingId, boundaryOverlapSecondary);
                        RefreshForwardArcs(
                            scene, member.rec.RecordingId, memberCoalesced, arcIndices, cacheKey, dictKey,
                            member.rec, chainRunMemberTurnBackScratch[mi]);

                        if (forwardArcCache.TryGetValue(dictKey, out var fset)
                            && fset.arcs != null)
                        {
                            for (int a = 0; a < fset.arcs.Length; a++)
                            {
                                if (fset.arcs[a].vectorLine == null) continue;
                                // With a group the run is drawn from the head (3.4): the head's own
                                // arc starts at the sample at or before it, found by binary search on
                                // the UTs taken at sampling; an arc ahead draws whole.
                                int drawStart = DecideForwardArcDrawStart(
                                    mapGroup.Group != null, fset.arcs[a].sampleUTs, headUT);
                                uint pendingPid = DecidePendingCurrentArcPid(
                                    currentArcPid, fset.arcs[a].startUT, fset.arcs[a].endUT, headUT);
                                bool decidedNow = IsRunArcDecidedAtSelection(pendingPid);
                                pendingForwardArcs.Add(new PendingForwardArcDraw
                                {
                                    recordingId = dictKey,
                                    arcIndex = a,
                                    drawStartIndex = drawStart,
                                    drawEndIndex = -1,
                                    currentArcPid = pendingPid,
                                    memberRecordingId = decidedNow ? null : member.rec.RecordingId,
                                    arcCacheKey = decidedNow ? null : cacheKey,
                                });
                                // PAINTED publish, keyed on the MEMBER (dictKey is namespaced for the
                                // boundary-overlap secondary, so it is NOT a bare recording id). It
                                // stays here for the head's own arc too: the probe reads the painted
                                // set in LateUpdate, before the draw pass (onPreCull), and the set is
                                // cleared before the next decide pass, so a draw-pass publish is never
                                // read. The probe's coverage counts only frames whose stock line is
                                // off, which are exactly the frames the draw pass draws this arc.
                                if (MapRenderTrace.IsEnabled)
                                    GhostMapPresence.NotePaintedRecordingLine(member.rec.RecordingId);
                                // The head's own arc of a map vessel is the stock line's unless the
                                // draw pass finds that line held this frame: it is clip-logged there,
                                // only when drawn, and never counted in this frame's runArcs+=.
                                if (!decidedNow) continue;
                                if (drawStart > 0)
                                    LogForwardArcClipped(member.rec.RecordingId, cacheKey, a, fset.arcs[a], drawStart);
                                frameForwardArcs++;
                            }
                        }
                    }
                }

                // THE STAY ELLIPSE (3.5): the head's stay drawn whole when no stock line can show it,
                // sampled once per stay piece and drawn as a forward arc (never an ownership publish).
                if (stayPlan.Draw)
                    EnqueueStayEllipse(scene, stayRead.MemberId ?? rec.RecordingId, mapGroup.Group, stayPlan);

                // SEAM BRIDGES (playtest 7, generalized): for every bridge-eligible leg collected
                // above, find the adjacent conics on both sides and arm a bridge wherever a REAL gap
                // exists (angle in (min, max], previous end BEHIND the next start along the travel
                // direction - the maintainer's overshoot rule).
                int bridgesArmed = DecideSeamBridges(scene, surface, drawFrame, headUT, winStop);

                // The Render run: line and its group tokens (7.1). Nothing past this return draws or
                // decides a draw: the piece token is a log-only reading of the head's conic.
                if (!ParsekLog.IsVerboseEnabled) return;
                string mapGroupPiece = MapGroupPieceForLog(mapGroup, windowSegs, headUT);

                // The line is built only on a frame it prints (a struct state and a lambda that
                // captures nothing), so a rate-limited frame allocates nothing.
                LogRenderRun(RenderRunLogKey(rec.RecordingId), new RenderRunLogState
                {
                    RecordingId = rec.RecordingId, GhostPid = ghostPid, CurrentIndex = window.CurrentIndex,
                    RunStartUT = window.RunStartUT, StopUT = window.StopUT, Reason = window.Reason,
                    RunLegs = frameForwardLegs, RunArcs = frameForwardArcs, DrawFrom = winStart,
                    Members = chainRunMemberScratch.Count, Segs = windowSegs != null ? windowSegs.Count : 0,
                    HeadUT = headUT, Bridges = bridgesArmed, BridgeLegs = bridgeLegScratch.Count,
                    DrawStop = winStop, Group = mapGroup, Piece = mapGroupPiece,
                });
            }

            /// <summary>
            /// The run's window source over <see cref="chainRunMemberScratch"/>: fills the per-member
            /// scratch lists (index-aligned with the members) and returns the run-wide segment list
            /// with the run's recorded data span. Called again when the run is extended along its
            /// line (<see cref="TakeLinePieces"/>).
            /// </summary>
            private List<OrbitSegment> CollectRunMemberSegments(
                double currentUT, double headUT, GhostPlaybackLogic.LoopUnitSet loopUnits,
                IReadOnlyList<Recording> committed, out double chainDataStartUT, out double chainDataEndUT)
            {
                // Resolve per-member EFFECTIVE segments (CRITICAL sourcing: re-aim-resolved, == recorded
                // by reference for faithful members) + the per-member synodic window index for the arc
                // cache keys, and CONCATENATE into the chain-wide window source. Per-member coalesce
                // first (plan: gaps-between-same-body-segments must not split the forward chain).
                chainRunMemberSegsScratch.Clear();
                chainRunMemberReaimScratch.Clear();
                chainRunMemberReaimDigestScratch.Clear();
                chainRunMemberTurnBackScratch.Clear();
                chainRunConcatScratch.Clear();
                // The chain's recorded data end (max member EndUT): lets the window keep the run
                // alive while the icon rides a TRAILING leg past the last conic (review MAJOR-1)
                // without letting STATIC recordings (headUT = live now, far past the data) paint
                // their full paths.
                chainDataEndUT = double.NegativeInfinity;
                // The chain's recorded data START (min member StartUT): a head before it means the
                // recording / chain has not begun (no ghost yet), so the window refuses the run.
                chainDataStartUT = double.PositiveInfinity;
                for (int mi = 0; mi < chainRunMemberScratch.Count; mi++)
                {
                    var member = chainRunMemberScratch[mi];
                    if (member.rec.StartUT < chainDataStartUT)
                        chainDataStartUT = member.rec.StartUT;
                    List<OrbitSegment> memberEffective = GhostMapPresence.ResolveEffectiveMapOrbitSegments(
                        member.index, member.rec.RecordingId, member.rec.OrbitSegments, currentUT,
                        loopUnits, out long memberReaimWindow, runCopyCycle);
                    List<OrbitSegment> memberCoalesced =
                        TrajectoryMath.CoalesceSameOrbitFragments(memberEffective);
                    chainRunMemberSegsScratch.Add(memberCoalesced);
                    chainRunMemberReaimScratch.Add(memberReaimWindow);
                    chainRunMemberReaimDigestScratch.Add(GhostMapPresence.ResolveReaimWindowDigest(
                        member.index, member.rec.RecordingId, member.rec.OrbitSegments, loopUnits, memberReaimWindow,
                        currentUT, runCopyCycle));
                    // The orbits of a way down turn with the ground from one recorded instant on, and no
                    // other orbit of such a member turns: read there while the ship has yet to reach it.
                    LoopTurnBack memberTurnBack =
                        ResolveLegLoopTurnBack(member.index, currentUT, headUT, committed, loopUnits);
                    if (memberTurnBack.ConicsTurnFromUT > headUT && !memberTurnBack.TurnsWithGround)
                    {
                        GhostPlaybackLogic.PieceClock wayDown = GhostPlaybackLogic.ResolvePieceClock(
                            member.index, currentUT, headUT, memberTurnBack.ConicsTurnFromUT.Value, committed, loopUnits);
                        memberTurnBack = ResolveLegLoopTurnBack(
                            member.index, wayDown.LiveUT, wayDown.DrawnUT, committed, loopUnits);
                    }
                    chainRunMemberTurnBackScratch.Add(memberTurnBack);
                    if (memberCoalesced != null)
                        chainRunConcatScratch.AddRange(memberCoalesced);
                    // Re-aim descent trigger (Clamp B, applied PER-MEMBER): cap a NON-descent transfer/owner
                    // member's EndUT CONTRIBUTION at its SHIFTED parking-conic end (deorbit+captureShift) before
                    // maxing, so the chain data end is clamped regardless of which member DRIVES the run. The
                    // re-aim shifts that member's destination parking conics ~|captureShift| EARLIER (PR #1177);
                    // leaving the window at the UNSHIFTED rec.EndUT lets ComputeForwardWindow's past-end branch
                    // fire once the loiter/descent icon passes the shifted conic and paint the member's own
                    // unshifted recorded approach tail as a spurious "second path". The OLD clamp (below) keyed on
                    // recordingIndex only, so when a DESCENT member drove the chain pass (its Descent window) the
                    // transfer member was a run member but never the recordingIndex and was never clamped - the
                    // 2026-06-21 C4 stray heliocentric line beside the descent. Byte-identical for non-descent
                    // members / non-re-aim chains (ClampChainDataEndForDescentTransfer returns the value unchanged).
                    double memberEndUTClamped = ClampChainDataEndForDescentTransfer(
                        member.rec.EndUT, member.index, loopUnits, currentUT);
                    if (memberEndUTClamped > chainDataEndUT)
                        chainDataEndUT = memberEndUTClamped;
                }

                // Window source: members are StartUT-ordered and partition the recorded-UT axis, so the
                // concatenation is time-sorted. RE-coalesce the chain-wide list so a same-orbit coast
                // split ACROSS a member boundary (e.g. a full-loop parking orbit entered in one segment
                // and left in the next, where each fragment alone spans < one period) reads as ONE
                // segment for the full-loop stop test. Single member -> its own coalesced list,
                // byte-identical to the pre-chain behaviour.
                return chainRunMemberScratch.Count <= 1
                    ? (chainRunMemberSegsScratch.Count > 0 ? chainRunMemberSegsScratch[0] : null)
                    : TrajectoryMath.CoalesceSameOrbitFragments(chainRunConcatScratch);
            }

            /// <summary>
            /// THE LINE RUNS ACROSS BRANCH POINTS (design-map-lines-by-section.md 2.6): a vessel's
            /// line is cut into a new recording at every branch point (a kerbal out and back in, an
            /// undock, a staging), each on a chain of its own. The run whose recording holds the
            /// head takes the line's following pieces up to the group's end
            /// (<see cref="AddLinePiecesAhead"/>) and reads its window over them, so the
            /// line does not stop at the branch point. False when the run draws nothing: its pieces
            /// are not reached and another run draws them. No group, or a stretch on the ground (or
            /// flown over it), and nothing changes.
            /// </summary>
            private bool TakeLinePieces(
                Recording rec, MapGroupAnswer answer, double headUT, double currentUT,
                IReadOnlyList<Recording> committed, GhostPlaybackLogic.LoopUnitSet loopUnits,
                ref List<OrbitSegment> segs, ref ForwardRenderWindow.ForwardWindow window, ref double dataEndUT)
            {
                if (answer.Group == null || answer.Group.Rule == MapGroupRule.SurfaceOrAir) return true;
                IReadOnlyList<MapLinePiece> pieces = answer.Pieces;
                int headPiece = MapLinePieces.FindHeadPiece(pieces, headUT);
                int own = chainRunMemberScratch.Count;
                MapLineRunRole role = ResolveLineRunRole(pieces, headPiece, chainRunMemberScratch, headUT);
                if (role == MapLineRunRole.NotReached)
                {
                    LogLineRun(rec.RecordingId, answer, headPiece, headUT, own, -1);
                    return false;
                }
                if (role != MapLineRunRole.HoldsHead) return true;
                AddLinePiecesAhead(
                    pieces, headPiece, answer.Group.EndUT, committed, loopUnits, chainRunMemberScratch);
                DrawRunMembersAsFlown(own);
                int added = chainRunMemberScratch.Count - own;
                if (added == 0) return true;
                segs = CollectRunMemberSegments(
                    currentUT, headUT, loopUnits, committed, out double dataStartUT, out dataEndUT);
                window = ForwardRenderWindow.ComputeForwardWindow(
                    segs, headUT, ResolveBodyMu, dataEndUT, dataStartUT);
                LogLineRun(rec.RecordingId, answer, headPiece, headUT, own, added);
                return true;
            }

            /// <summary>
            /// The head-gated legs' clips (design-map-lines-by-section.md 3.2), after the walk: the
            /// head's leg of a run draws from the head to the group's stop (or as its bracket pair
            /// when an ellipse stands for the stay), read from the run answer the forward pass stored
            /// for the leg's recording this frame (<see cref="runLegClips"/>), at the same head. A
            /// leg with no stored answer (the run's gap-hold or before-data return, the boundary-
            /// overlap secondary, a deorbit-tail leg) draws whole, as today. Only the drawn range
            /// changes: the leg stays enqueued and published (C4).
            /// </summary>
            private void ApplyHeadLegClips()
            {
                for (int i = 0; i < pendingDraws.Count; i++)
                {
                    PendingLegDraw p = pendingDraws[i];
                    if (p.forward || !p.clipHead || p.recordingId == null) continue;
                    if (!polylineCache.TryGetValue(p.recordingId, out var set) || set.legs == null
                        || p.legIndex < 0 || p.legIndex >= set.legs.Length)
                        continue;
                    LegPolyline leg = set.legs[p.legIndex];
                    // The list the conic anchor brackets the leg with: a turned window's joins the pieces of
                    // one orbit, so a stretch inside it has nothing either side to be anchored to.
                    List<OrbitSegment> ownSegs = p.anchorSegments ?? p.rec?.OrbitSegments;
                    bool answered = runLegClips.TryGetValue(p.recordingId, out RunLegClipEntry entry)
                        && entry.HeadUT == p.clipHeadUT;
                    bool inSpace = answered
                        && DecideLegInSpace(entry.Window, ownSegs, leg.bodyName, leg.startUT, leg.endUT);
                    // A kerbal out in the middle of the ship's coast has no line group of its own (2.8):
                    // its leg follows the ship's answer, so both draw on the one orbit.
                    if (!inSpace && (!answered || entry.Window.Group == null) && p.rec != null
                        && !string.IsNullOrEmpty(p.rec.EvaCrewName)
                        && !string.IsNullOrEmpty(p.rec.ParentRecordingId)
                        && runLegClips.TryGetValue(p.rec.ParentRecordingId, out RunLegClipEntry ship)
                        && ship.HeadUT == p.clipHeadUT
                        && DecideLegInSpace(ship.Window, ownSegs, leg.bodyName, leg.startUT, leg.endUT))
                    {
                        entry = ship;
                        answered = inSpace = true;
                    }
                    if (!answered) continue;
                    MapLegClip clip = DecideRunLegClip(entry.Window, true, leg.startUT, leg.endUT, p.clipHeadUT);
                    p.hasClip = true;
                    p.clipFromUT = clip.From;
                    p.clipToUT = clip.To;
                    p.inSpace = inSpace;
                    p.inSpaceHeadUT = p.clipHeadUT;
                    pendingDraws[i] = p;
                }
            }

            /// <summary>The <c>Leg clipped:</c> line (design 7.1), on a drawn leg whose range is
            /// narrower than the whole leg. Built only on a frame it prints.</summary>
            private void LogLegClipped(PendingLegDraw p, LegPolyline leg)
            {
                int m = leg.PointCount;
                ResolveLegDrawWindow(leg.recordedUTs, m, p.clipFromUT, p.clipToUT, out int s, out int e);
                if (s == 0 && e == m - 1) return;
                if (!legClipLogKeys.TryGetValue(p.recordingId, out string key))
                {
                    if (legClipLogKeys.Count >= RenderRunLogKeyCap) legClipLogKeys.Clear();
                    key = ParsekLog.ComposeKey(DriverTag, "leg-clip." + p.recordingId);
                    legClipLogKeys[p.recordingId] = key;
                }
                ParsekLog.VerboseRateLimitedComposed(DriverTag, key, new LegClipLogState
                {
                    RecordingId = p.recordingId, LegIndex = p.legIndex, Forward = p.forward,
                    From = p.clipFromUT, To = p.clipToUT, DrawStart = s, DrawEnd = e, PointCount = m,
                    InSpace = p.inSpace,
                }, LegClipFormatter, RenderRunLogIntervalSeconds);
            }

            // A composed key per recording id, built on first use only.
            private static string CachedKey(Dictionary<string, string> cache, string prefix, string recordingId)
            {
                if (!cache.TryGetValue(recordingId, out string key))
                {
                    if (cache.Count >= RenderRunLogKeyCap) cache.Clear();
                    key = prefix == null
                        ? StayEllipseDictKey(recordingId)
                        : ParsekLog.ComposeKey(DriverTag, prefix + recordingId);
                    cache[recordingId] = key;
                }
                return key;
            }

            /// <summary>The <c>Forward arc clipped:</c> line (3.4, 7.1), on a forward arc drawn
            /// from the head. Built only on a frame it prints.</summary>
            private void LogForwardArcClipped(string recordingId, string cacheKey, int arcIndex,
                ForwardArc arc, int drawStart)
            {
                double from = arc.sampleUTs != null && drawStart < arc.sampleUTs.Length
                    ? arc.sampleUTs[drawStart] : double.NaN;
                ParsekLog.VerboseRateLimitedComposed(DriverTag,
                    CachedKey(forwardArcClipLogKeys, "fwd-arc-clip.", recordingId),
                    new ForwardArcClipLogState
                    {
                        RecordingId = recordingId, Key = cacheKey, ArcIndex = arcIndex, From = from,
                        DrawStart = drawStart,
                        PointCount = arc.bodyRelOffsets != null ? arc.bodyRelOffsets.Length : 0,
                    }, ForwardArcClipFormatter, RenderRunLogIntervalSeconds);
            }

            private struct CurrentArcLogState
            {
                public GameScenes Scene;
                public int Shown;
                public int LeftToStock;
            }

            private static readonly string CurrentArcOnHiddenLineKey =
                ParsekLog.ComposeKey(DriverTag, "fwd-current-arc-hidden-line");

            private static readonly Func<CurrentArcLogState, string> CurrentArcOnHiddenLineFormatter =
                st => string.Format(System.Globalization.CultureInfo.InvariantCulture,
                    "Forward pass drew the current arc (stock line not shown): scene={0} arcs={1} leftToStock={2}",
                    st.Scene, st.Shown, st.LeftToStock);

            /// <summary>The <c>Forward pass drew the current arc (stock line not shown)</c> line
            /// (map icons plan step 7): the draw pass drew the head's own arc of a map vessel whose
            /// placement record is off the conic this frame. Built only on a frame it prints.</summary>
            private static void LogCurrentArcsOnHiddenLine(GameScenes scene, int shown, int leftToStock)
                => ParsekLog.VerboseRateLimitedComposed(DriverTag, CurrentArcOnHiddenLineKey,
                    new CurrentArcLogState { Scene = scene, Shown = shown, LeftToStock = leftToStock },
                    CurrentArcOnHiddenLineFormatter, 5.0);

            private struct NotStartedLogState
            {
                public string RecordingId;
                public uint GhostPid;
                public double HeadUT;
                public ChainDataStart Run;
            }

            private static readonly Func<NotStartedLogState, string> NotStartedFormatter = st => string.Format(
                System.Globalization.CultureInfo.InvariantCulture,
                "Forward pass skipped (recording not started): rec={0} pid={1} headUT={2:F1} dataStart={3:F1} members={4}",
                st.RecordingId, st.GhostPid, st.HeadUT, st.Run.StartUT, st.Run.Members);

            /// <summary>The run draws nothing because the head has not reached its data. Asked every
            /// frame for every recording ahead of the clock, so built only when it prints.</summary>
            private void LogRunNotStarted(string recordingId, uint ghostPid, double headUT, ChainDataStart run)
                => ParsekLog.VerboseRateLimitedComposed(DriverTag,
                    CachedKey(notStartedLogKeys, "fwd-notstarted.", recordingId),
                    new NotStartedLogState
                    {
                        RecordingId = recordingId, GhostPid = ghostPid, HeadUT = headUT, Run = run,
                    }, NotStartedFormatter, 5.0);

            private struct LineRunLogState
            {
                public string RecordingId;
                public string HeadPieceId;
                public int PieceIndex;
                public int Pieces;
                public int OwnMembers;
                public int Added;
                public double HeadUT;
                public double GroupEndUT;
            }

            private static readonly Func<LineRunLogState, string> LineRunFormatter = st => string.Format(
                System.Globalization.CultureInfo.InvariantCulture, st.Added < 0
                    ? "Forward pass skipped (line piece not reached): rec={0} headPiece={1} ({2}/{3}) headUT={4:F1}"
                    : "Line runs past its branch points: rec={0} headPiece={1} ({2}/{3}) headUT={4:F1} "
                        + "ownMembers={5} added={6} groupEnd={7:F1}",
                st.RecordingId, st.HeadPieceId, st.PieceIndex + 1, st.Pieces, st.HeadUT, st.OwnMembers,
                st.Added, st.GroupEndUT);

            /// <summary>The run's place on its line (2.6): the pieces it took past its own, or
            /// (<paramref name="added"/> -1) that its pieces are not reached yet. Built only on a frame
            /// it prints.</summary>
            private void LogLineRun(string recordingId, MapGroupAnswer answer, int headPiece, double headUT,
                int ownMembers, int added)
                => ParsekLog.VerboseRateLimitedComposed(DriverTag,
                    CachedKey(lineRunLogKeys, "fwd-line.", recordingId),
                    new LineRunLogState
                    {
                        RecordingId = recordingId, HeadPieceId = answer.Pieces[headPiece].RecordingId, PieceIndex = headPiece,
                        Pieces = answer.Pieces.Count, HeadUT = headUT, OwnMembers = ownMembers, Added = added,
                        GroupEndUT = answer.Group.EndUT,
                    }, LineRunFormatter, RenderRunLogIntervalSeconds);

            private void LogLeglessFallback(string recordingId, MapGroupAnswer answer)
                => ParsekLog.VerboseRateLimitedComposed(DriverTag,
                    CachedKey(leglessFallbackLogKeys, "fwd-legless.", recordingId),
                    new StayEllipseLogState { RecordingId = recordingId, GroupIndex = -1, Reason = answer.Src },
                    LeglessFallbackFormatter, 5.0);

            /// <summary>The plan with its orbit as the map draws the member's other conics, turned for a
            /// loop whose whole path is (<see cref="GhostPlaybackLogic.TurnMapTailSegment"/>).</summary>
            private StayEllipsePlan TurnStayOrbit(GameScenes scene, string recordingId, StayEllipsePlan plan)
            {
                CelestialBody body = plan.HasStayOrbit ? ResolveBodyByName(scene, plan.StayOrbit.bodyName) : null;
                for (int mi = 0; body != null && mi < chainRunMemberTurnBackScratch.Count; mi++)
                {
                    Recording member = chainRunMemberScratch[mi].rec;
                    if (member?.RecordingId != recordingId)
                        continue;
                    LoopTurnBack turnBack = chainRunMemberTurnBackScratch[mi];
                    plan.StayOrbit = GhostPlaybackLogic.TurnMapTailSegment(
                        member, plan.StayOrbit, turnBack.ReplayOffsetSeconds, body, "stay-ellipse", turnBack);
                    break;
                }
                return plan;
            }

            /// <summary>
            /// Enqueues the head's stay ellipse (3.5) under the recording's stay key, sampling it
            /// only when its key (group, piece, elements hash) changed, and logs <c>Stay ellipse
            /// drawn:</c> (every 5 s per recording, built only on a frame it prints). Never an
            /// ownership publish: it is a forward arc.
            /// </summary>
            private void EnqueueStayEllipse(GameScenes scene, string recordingId, MapLineGroup group,
                StayEllipsePlan plan)
            {
                if (string.IsNullOrEmpty(recordingId) || group == null || !plan.HasStayOrbit) return;
                plan = TurnStayOrbit(scene, recordingId, plan);
                string dictKey = CachedKey(stayEllipseDictKeys, null, recordingId);
                var key = new StayEllipseKey
                {
                    GroupIndex = group.Index, PieceIndex = plan.PieceIndex,
                    ElementsHash = StayElementsHash(plan.StayOrbit),
                };
                RefreshStayEllipse(scene, recordingId, dictKey, key, plan.StayOrbit);
                if (!forwardArcCache.TryGetValue(dictKey, out var set) || set.arcs == null
                    || set.arcs.Length == 0 || set.arcs[0].vectorLine == null)
                    return;
                pendingForwardArcs.Add(new PendingForwardArcDraw
                {
                    recordingId = dictKey, arcIndex = 0, drawEndIndex = -1,
                });
                if (MapRenderTrace.IsEnabled)
                    GhostMapPresence.NotePaintedRecordingLine(recordingId);
                ParsekLog.VerboseRateLimitedComposed(DriverTag,
                    CachedKey(stayEllipseLogKeys, "stay-ellipse.", recordingId),
                    new StayEllipseLogState
                    {
                        RecordingId = recordingId, GroupIndex = group.Index, PieceIndex = plan.PieceIndex,
                        Reason = plan.Reason, Measured = plan.Measured,
                    }, StayEllipseDrawnFormatter, 5.0);
            }

            /// <summary>The <c>Stay ellipse refused:</c> line (3.5): the head is on a stay piece
            /// whose elements cannot be drawn, so its traced line stands for it.</summary>
            private void LogStayEllipseRefused(string recordingId, MapLineGroup group, StayEllipsePlan plan)
                => ParsekLog.VerboseRateLimitedComposed(DriverTag,
                    CachedKey(stayEllipseLogKeys, "stay-ellipse.", recordingId),
                    new StayEllipseLogState
                    {
                        RecordingId = recordingId, GroupIndex = group != null ? group.Index : -1,
                        PieceIndex = -1, Reason = plan.Reason, MeasuredRefusal = plan.MeasuredRefusal,
                    }, StayEllipseRefusedFormatter, 5.0);

            /// <summary>
            /// Samples one full revolution of the stay's elements into the recording's stay set
            /// when its key changed (3.5), destroying the prior line first; a steady key only
            /// resamples in place on a rotating-frame drift, as the run arcs do.
            /// </summary>
            private void RefreshStayEllipse(GameScenes scene, string recordingId, string dictKey,
                StayEllipseKey key, OrbitSegment e)
            {
                bool have = forwardArcCache.TryGetValue(dictKey, out var existing);
                if (StayEllipseUpToDate(have, existing, key))
                {
                    double liveRot = Planetarium.InverseRotAngle;
                    if (HasFrameRotationDrift(existing.captureInverseRotAngle, liveRot))
                    {
                        for (int k = 0; k < existing.arcs.Length; k++)
                            ResampleForwardArcOffsetsInPlace(scene, ref existing.arcs[k]);
                        existing.captureInverseRotAngle = liveRot;
                        forwardArcCache[dictKey] = existing;
                    }
                    return;
                }
                if (have) DestroyForwardArcLines(existing.arcs);

                var arcs = new List<ForwardArc>(1);
                string outcome = "sampled";
                CelestialBody body = ResolveBodyByName(scene, e.bodyName);
                if (body == null) outcome = "body-missing";
                else
                {
                    Orbit orbit = null;
                    try
                    {
                        orbit = new Orbit(
                            e.inclination, e.eccentricity, e.semiMajorAxis,
                            e.longitudeOfAscendingNode, e.argumentOfPeriapsis,
                            e.meanAnomalyAtEpoch, e.epoch, body);
                    }
                    catch (Exception)
                    {
                        outcome = "orbit-fault";
                    }
                    OrbitArcSampler.ArcSampleResult res = orbit != null
                        ? OrbitArcSampler.SampleFullRevolution(orbit, forwardArcSampleScratch)
                        : default(OrbitArcSampler.ArcSampleResult);
                    if (orbit != null && !res.Sampled) outcome = "not-sampled";
                    if (res.Sampled)
                    {
                        Vector3d bodyPos = body.position;
                        var rel = new Vector3d[res.Count];
                        for (int i = 0; i < res.Count; i++)
                            rel[i] = forwardArcSampleScratch[i] - bodyPos;
                        var arc = new ForwardArc
                        {
                            bodyName = e.bodyName,
                            startUT = e.startUT,
                            endUT = e.endUT,
                            bodyRelOffsets = rel,
                            scratchScaledSpace = new Vector3[res.Count],
                            vectorLine = BuildForwardArcVectorLine(dictKey, 0, res.Count),
                            lastDrawnFrame = -1,
                            lineMode = MapLineUses3D() ? 1 : 2,
                            sourceSegment = e,
                            fullRevolution = true,
                        };
                        if (arc.vectorLine != null) arcs.Add(arc);
                        else outcome = "no-line";
                    }
                }

                forwardArcCache[dictKey] = new ForwardArcSet
                {
                    arcs = arcs.ToArray(),
                    captureInverseRotAngle = Planetarium.InverseRotAngle,
                    hasStayKey = true,
                    stayKey = key,
                };
                ParsekLog.Verbose(DriverTag,
                    string.Format(System.Globalization.CultureInfo.InvariantCulture,
                        "Stay ellipse sampled: rec={0} key={1} body={2} sma={3:F0} ecc={4:F4} outcome={5}",
                        recordingId, key, e.bodyName ?? "<none>", e.semiMajorAxis, e.eccentricity, outcome));
            }

            private string RenderRunLogKey(string recordingId)
            {
                if (!renderRunLogKeys.TryGetValue(recordingId, out string key))
                {
                    if (renderRunLogKeys.Count >= RenderRunLogKeyCap) renderRunLogKeys.Clear();
                    key = ParsekLog.ComposeKey(DriverTag, "fwd-window." + recordingId);
                    renderRunLogKeys[recordingId] = key;
                }
                return key;
            }

            // The fallback answers of a run the lookup is not asked about.
            private const string MapGroupSrcNotReady = "fallback:" + MapGroupFallback.NotReady;
            private const string MapGroupSrcLoopUnit = "fallback:" + MapGroupFallback.LoopUnit;

            /// <summary>
            /// The head's map group for this run (design-map-lines-by-section.md 2.6, 2.8, 3.1):
            /// it decides the forward window (step 4) and fills the <c>Map group:</c> /
            /// <c>Map group fallback:</c> lines and the <c>Render run:</c> tokens (7.1). The chain
            /// run's members are asked in order, the member holding the head first (2.6); the
            /// per-frame fallback (2.8) reads <see cref="GhostTrajectoryPolylineRenderer.ResolveRunLoopFacts"/>
            /// every frame, so a loop toggled after the groups were built falls back the same
            /// frame (C7). The boundary-overlap secondary run is a re-aim loop unit's second head,
            /// so it answers <c>fallback:loop-unit</c> without asking (asking would flip the
            /// primary's change-logged state every frame). It runs for every forward run of every
            /// frame and allocates nothing on a ready tree.
            /// </summary>
            private MapGroupAnswer ResolveMapGroupForDraw(
                Recording rec, double headUT, int drawFrame, GhostPlaybackLogic.LoopUnitSet loopUnits,
                IReadOnlyList<Recording> committed, bool boundaryOverlapSecondary)
            {
                MapGroupLookup lookup = frameMapGroupLookup;
                if (lookup == null || boundaryOverlapSecondary)
                {
                    return new MapGroupAnswer
                    {
                        GroupIndex = -1,
                        Kind = MapGroupLookup.NoneKind,
                        Src = boundaryOverlapSecondary ? MapGroupSrcLoopUnit : MapGroupSrcNotReady,
                        Reason = boundaryOverlapSecondary ? MapGroupFallback.LoopUnit : MapGroupFallback.NotReady,
                    };
                }

                MapGroupFrameFacts facts = GhostTrajectoryPolylineRenderer.ResolveRunLoopFacts(
                    chainRunMemberScratch, loopUnits, committed);
                GhostTrajectoryPolylineRenderer.CollectMapGroupCandidates(
                    chainRunMemberScratch, headUT, mapGroupCandidateScratch);
                return lookup.Resolve(rec.RecordingId, mapGroupCandidateScratch, facts, headUT, drawFrame);
            }

            /// <summary>
            /// The run answer the forward pass stored for <paramref name="recordingId"/> in
            /// <paramref name="frame"/> (design-map-lines-by-section.md 3.3, step 6), through
            /// <see cref="ReadRunArcAnswer"/>. Read only by the arc Prefix, which so shares the
            /// run's one group resolve and its one stay decision. Not answered when no Driver
            /// exists or the forward pass stored nothing for the recording.
            /// </summary>
            internal static MapLineGroups.RunArcAnswer GetRunArcAnswer(string recordingId, int frame)
            {
                Driver d = instance;
                RunLegClipEntry entry = default(RunLegClipEntry);
                bool found = d != null && !string.IsNullOrEmpty(recordingId)
                    && d.runLegClips.TryGetValue(recordingId, out entry);
                return ReadRunArcAnswer(found, entry, frame);
            }

            /// <summary>
            /// PURE: the arc Prefix's view of a stored run answer: the head's group, the head it
            /// was decided at, the run's data end and the map vessel whose stock line the stay
            /// test counted as drawn whole. Not answered when nothing was stored or the answer is
            /// another frame's (the Prefix ran before the forward pass, as from
            /// <c>OrbitRendererBase.Start</c>).
            /// </summary>
            internal static MapLineGroups.RunArcAnswer ReadRunArcAnswer(bool found, RunLegClipEntry entry, int frame)
            {
                if (!found || entry.Frame != frame)
                    return new MapLineGroups.RunArcAnswer
                    {
                        HeadUT = double.NaN, RunDataEndUT = double.PositiveInfinity,
                        StaySma = double.NaN, StayEcc = double.NaN,
                    };
                return new MapLineGroups.RunArcAnswer
                {
                    Answered = true, Group = entry.Window.Group, HeadUT = entry.HeadUT,
                    RunDataEndUT = entry.Window.RunDataEndUT, StockLinePid = entry.StockLinePid,
                    StaySma = entry.StaySma, StayEcc = entry.StayEcc,
                };
            }

            /// <summary>
            /// Is the head's stock line drawn as its full ellipse this frame (3.3, step 6)? The
            /// one stay decision: the forward pass stores the answer (<see cref="StayStockRead.StockLinePid"/>,
            /// the map vessel whose line it is; 0 when false; with <see cref="StayStockRead.StaySma"/> /
            /// <see cref="StayStockRead.StayEcc"/>, the shape of the conic it read, NaN when false) and the
            /// arc Prefix follows it while the live orbit is that conic. <paramref name="read"/> also
            /// carries what the stay ellipse needs of the same read (3.5): the member's pid, whether a
            /// pid of 0 can ever get a map vessel, the fallback fact, whether the bounds hold the head
            /// and the live orbit's shape. Read
            /// for the chain run member whose span holds the head (half-open, the last member's
            /// end inclusive, the map display's rule), with that vessel's fallback facts
            /// (<see cref="ReadArcPidFacts"/>, the Prefix's own read) and its visible bounds, read
            /// only (check C2); the decision is <see cref="DecideStockLineFullAtHead"/>. Only an
            /// orbit group can make a stay drawn as an ellipse
            /// (<see cref="MapLineGroups.ResolveLegClip"/>), so any other answer is false without
            /// a read.
            /// </summary>
            private bool StockLineFullAtHead(MapLineGroup group, double headUT, int drawFrame,
                int walkedThroughIndex, out StayStockRead read)
            {
                read = new StayStockRead
                {
                    StaySma = double.NaN, StayEcc = double.NaN, LiveSma = double.NaN, LiveEcc = double.NaN,
                };
                if (group == null || !group.IsOrbitStay) return false;
                int memberIndex = -1;
                Recording member = null;
                int lastMember = chainRunMemberScratch.Count - 1;
                for (int mi = 0; mi <= lastMember; mi++)
                {
                    Recording m = chainRunMemberScratch[mi].rec;
                    if (m != null && headUT >= m.StartUT && (headUT < m.EndUT || (mi == lastMember && headUT <= m.EndUT)))
                    {
                        member = m;
                        memberIndex = chainRunMemberScratch[mi].index;
                        break;
                    }
                }
                if (member == null) return false;
                read.MemberId = member.RecordingId;
                uint pid = GhostMapPresence.GetGhostVesselPidForRecording(memberIndex);
                read.Pid = pid;
                if (pid == 0u)
                {
                    // No map vessel: the stay ellipse reads whether one can ever come (3.5), with
                    // the forward pass's own current-arc test.
                    read.NoMapVesselEver = ShouldForwardDrawCurrentArc(
                        pid, GhostMapPresence.ResolveGhostProtoPresenceTerminal(member));
                    return false;
                }
                MapLineGroups.ArcPidFacts facts = ReadArcPidFacts(pid);
                double boundsStart = double.NaN;
                double boundsEnd = double.NaN;
                read.FallbackFact = MapLineGroups.ArcFallbackReason(facts, true, headUT, headUT) != null;
                bool boundsFound = !read.FallbackFact
                    && GhostMapPresence.TryGetVisibleOrbitBoundsForGhostVessel(
                        pid, headUT, out boundsStart, out boundsEnd);
                GhostMapPresence.TryGetGhostMapOrbitShape(memberIndex, pid, out double liveSma, out double liveEcc);
                read.StockLineShows = !read.FallbackFact && DecideStockLineShowsAtHead(
                    ReadStockLineShowFacts(pid, member, memberIndex <= walkedThroughIndex, headUT, drawFrame,
                        boundsFound, boundsStart, boundsEnd, liveSma, liveEcc),
                    headUT);
                // A hidden line draws no stay: the stay test counts only a line that shows.
                if (!read.StockLineShows) return false;
                bool full = DecideStockLineFullAtHead(group, member.OrbitSegments, headUT, facts, boundsFound,
                    boundsStart, boundsEnd, stayBodyFacts, out double staySma, out double stayEcc,
                    out OrbitSegment stayConic);
                if (full)
                {
                    read.StockLinePid = pid;
                    read.StaySma = staySma;
                    read.StayEcc = stayEcc;
                    read.StayConic = stayConic;
                    // The live orbit the arc Prefix compares in this same frame (the map lifecycle
                    // sets ghost orbits only in Update, before this LateUpdate and the Prefix).
                    read.LiveSma = liveSma;
                    read.LiveEcc = liveEcc;
                }
                return full;
            }

            /// <summary>
            /// What the line Postfix reads of <paramref name="pid"/>'s stock line this frame
            /// (<see cref="StockLineShowFacts"/>), read for the head. Whether the member's
            /// recording draws its current leg is the walk's own publish when the walk has passed
            /// the member (<paramref name="memberWalked"/>: the Postfix's
            /// <c>IsPolylineOwningGhostPhase</c>), else read from its cached legs the way the walk
            /// gates its head leg. The body-frame facts are read only when the applied bounds and
            /// the Director's drive do not already show the line.
            /// </summary>
            private static StockLineShowFacts ReadStockLineShowFacts(uint pid, Recording member, bool memberWalked,
                double headUT, int drawFrame, bool boundsFound, double boundsStart, double boundsEnd,
                double liveSma, double liveEcc)
            {
                var f = new StockLineShowFacts
                {
                    TracedPathOwned = Parsek.MapRender.ShadowRenderDriver.IsTracedPathOwnedThisFrame(pid, drawFrame),
                    HeadLegDraws = memberWalked
                        ? GhostMapPresence.IsPolylineOwningGhostPhase(pid)
                        : CachedHeadLegDraws(member.RecordingId, headUT),
                    AppliedBoundsFound = boundsFound,
                    AppliedStartUT = boundsStart,
                    AppliedEndUT = boundsEnd,
                    DirectorDriveActive = Parsek.MapRender.ShadowRenderDriver.IsDirectorDriveActive(pid, drawFrame),
                    BelowAtmosphere = GhostMapPresence.IsGhostMapOrbitBelowAtmosphere(pid),
                };
                if (f.TracedPathOwned || f.HeadLegDraws || f.BelowAtmosphere
                    || (boundsFound && headUT >= boundsStart && headUT <= boundsEnd && f.DirectorDriveActive))
                    return f;
                f.BodyFrameBoundsFound = GhostMapPresence.TryGetBodyFrameOrbitBoundsForGhostVessel(
                    pid, headUT, out f.BodyFrameStartUT, out f.BodyFrameEndUT);
                f.ParkingHoldActive = GhostMapPresence.TryGetParkingConicLineHold(pid, headUT, out _);
                f.LiveOrbitFiniteElliptical = liveSma > 0 && liveEcc >= 0 && liveEcc < 1
                    && !double.IsInfinity(liveSma);
                f.DirectorTracking = Parsek.MapRender.ShadowRenderDriver.IsDirectorTracking(pid, drawFrame);
                return f;
            }

            // Does a recording the walk has not reached yet draw a leg at the head: one of its
            // cached legs holds the head and has the points to draw (the walk's own head gate).
            private static bool CachedHeadLegDraws(string recordingId, double headUT)
            {
                if (string.IsNullOrEmpty(recordingId)
                    || !polylineCache.TryGetValue(recordingId, out LegPolylineSet set) || set.legs == null)
                    return false;
                for (int i = 0; i < set.legs.Length; i++)
                    if (ShouldDrawLegAtHeadUT(set.legs[i].startUT, set.legs[i].endUT, headUT)
                        && WillLegDraw(set.legs[i].PointCount, true))
                        return true;
                return false;
            }

            // The body facts the stay test reads, one delegate for the Driver's life (no
            // per-frame allocation).
            private readonly Func<string, RecordingOptimizer.BodyFacts> stayBodyFacts =
                RecordingOptimizer.ResolveBodyFacts;

            // The body's initial rotation the measured stay ellipse adds back to its node (3.5),
            // one delegate for the Driver's life.
            private readonly Func<string, double> stayInitialRotation = ReadBodyInitialRotationDeg;

            /// <summary>
            /// The <c>piece=</c> token of the <c>Render run:</c> line (7.1), LOG ONLY: called after
            /// the run's verbose return, so it decides nothing and costs nothing with verbose off.
            /// </summary>
            private string MapGroupPieceForLog(MapGroupAnswer answer, List<OrbitSegment> windowSegs, double headUT)
            {
                MapGroupLookup lookup = frameMapGroupLookup;
                if (lookup == null || answer.Group == null) return MapGroupLookup.PieceNone;
                bool headOnConic = false;
                OrbitSegment headConic = default(OrbitSegment);
                if (windowSegs != null)
                {
                    for (int i = 0; i < windowSegs.Count; i++)
                    {
                        if (headUT >= windowSegs[i].startUT && headUT < windowSegs[i].endUT)
                        {
                            headOnConic = true;
                            headConic = windowSegs[i];
                            break;
                        }
                    }
                }
                return lookup.PieceOf(answer.Group, headOnConic, headConic);
            }

            /// <summary>
            /// SEAM BRIDGE head-leg candidate (playtest 7, todo MAP-SEAM-BRIDGE-HEAD-ON-LATER-PIECE):
            /// the body-fixed leg the icon rides is bridge-eligible on both sides (an anchorable head
            /// leg is rotated onto its conic seam by the draw-time anchor and is left out). The leg is
            /// read from the run's own recording when one of its legs holds the head; otherwise from
            /// the chain member whose leg does (<see cref="ResolveHeadLegMember"/>). A non-loop chain's
            /// run is driven by the first member the walk reaches, so once the ghost rides a later
            /// piece (a burn cut into its own row) the leg it is on belongs to another member: read
            /// only from the driver, that leg was never a candidate and the rotation gap between its
            /// drawn end and the next conic showed with no bridge. A looped chain's driver is its
            /// active member, which holds the head, so it reads as before. The boundary-overlap
            /// secondary keeps its own recording only (it stores no run answer for the members).
            /// A descent-trigger member is never a candidate: its line comes only from its own
            /// trigger-gated primary pass.
            /// </summary>
            private void AddHeadLegBridgeCandidate(
                int recordingIndex, Recording rec, LegPolylineSet set, double currentUT, double headUT,
                GhostPlaybackLogic.LoopUnitSet loopUnits, ForwardRunWindow runWindow,
                bool boundaryOverlapSecondary, BodySurfaceProvider surface, HashSet<string> suppressedIds,
                int drawFrame)
            {
                headLegHoldsScratch.Clear();
                if (IsDescentTriggerMember(recordingIndex, loopUnits)) return;
                if (GhostPlaybackLogic.FliesOffItsSamples(recordingIndex, rec, currentUT, headUT, loopUnits))
                    return; // its head leg is not drawn
                // A looped chain's driver is its active member; its siblings are renderHidden (their
                // legs do not draw), so only a non-loop chain hands the head leg to another member.
                bool otherMembersEligible = !boundaryOverlapSecondary
                    && (loopUnits == null || !loopUnits.IsMember(recordingIndex));
                int driverMember = -1;
                // The secondary's head is another flight than the one the Director decided on.
                double PathEnd(int index) => boundaryOverlapSecondary
                    ? double.NaN
                    : Parsek.MapRender.ShadowRenderDriver.TracedPathEndUTThisFrame(
                        GhostMapPresence.GetGhostVesselPidForRecording(index), drawFrame);
                for (int mi = 0; mi < chainRunMemberScratch.Count; mi++)
                {
                    var member = chainRunMemberScratch[mi];
                    bool isDriver = ReferenceEquals(member.rec, rec);
                    if (isDriver) driverMember = mi;
                    bool holds = false;
                    if (isDriver)
                        holds = FindHeadLeg(set.legs, headUT, PathEnd(member.index)) >= 0;
                    else if (otherMembersEligible
                        && ClassifyPolylineStaticSkip(member.rec, suppressedIds) == PolylineStaticSkipReason.None
                        && member.rec.StartUT <= headUT && member.rec.EndUT >= headUT)
                    {
                        RefreshForRecording(member.rec, surface, liveGapSampler);
                        holds = polylineCache.TryGetValue(member.rec.RecordingId, out var memberSet)
                            && FindHeadLeg(memberSet.legs, headUT, PathEnd(member.index)) >= 0;
                    }
                    headLegHoldsScratch.Add(holds);
                }

                int owner = ResolveHeadLegMember(driverMember, headLegHoldsScratch);
                int ownerIndex;
                Recording ownerRec;
                LegPolylineSet ownerSet;
                if (owner < 0 || owner == driverMember)
                {
                    // The driver's own legs (also the path when the driver is not a listed member).
                    ownerIndex = recordingIndex;
                    ownerRec = rec;
                    ownerSet = set;
                }
                else
                {
                    ownerIndex = chainRunMemberScratch[owner].index;
                    ownerRec = chainRunMemberScratch[owner].rec;
                    if (!polylineCache.TryGetValue(ownerRec.RecordingId, out ownerSet)) return;
                    ParsekLog.VerboseRateLimited(DriverTag, "bridge-headmember." + rec.RecordingId,
                        string.Format(System.Globalization.CultureInfo.InvariantCulture,
                            "Seam bridge head leg on chain member: run={0} member={1} headUT={2:F1}",
                            rec.RecordingId, ownerRec.RecordingId, headUT),
                        5.0);
                }

                if (ownerSet.legs == null || IsDescentTriggerMember(ownerIndex, loopUnits)) return;
                bool reaimLegFilter = TryResolveReaimedLegFilter(
                    ownerIndex, ownerRec, currentUT, loopUnits, out ReaimedLegFilter reaimLegs, runCopyCycle);
                int li = FindHeadLeg(ownerSet.legs, headUT, PathEnd(ownerIndex));
                if (li >= 0)
                {
                    var hl = ownerSet.legs[li];
                    if (reaimLegFilter
                        && reaimLegs.Supersedes(ownerRec.OrbitSegments, hl.bodyName, hl.startUT, hl.endUT))
                        return;
                    if (IsRunLegAnchorCandidate(ownerRec.OrbitSegments, hl.bodyName, hl.startUT, hl.endUT))
                        return;
                    if (!WillLegDraw(hl.PointCount, true)) return;
                    // The clip ApplyHeadLegClips gives this leg after the walk (none for the
                    // boundary-overlap secondary, which stores no run answer).
                    MapLegClip headBridgeClip = DecideRunLegClip(runWindow, true, hl.startUT, hl.endUT, headUT);
                    bridgeLegScratch.Add(new BridgeLegCandidate
                    {
                        recordingId = ownerRec.RecordingId,
                        rec = ownerRec,
                        legIndex = li,
                        startUT = hl.startUT,
                        endUT = hl.endUT,
                        bodyName = hl.bodyName,
                        hasClip = !boundaryOverlapSecondary,
                        clipFromUT = headBridgeClip.From,
                        clipToUT = headBridgeClip.To,
                    });
                }
            }

            /// <summary>
            /// SEAM BRIDGE decide pass (playtest 7): for each bridge-eligible leg in
            /// <see cref="bridgeLegScratch"/> (the body-fixed head leg + every FUTURE run leg of the
            /// chain), examines BOTH sides: the conic ENDING at the leg's startUT (prev side) and the
            /// conic STARTING at the leg's endUT (next side), found across all chain members via the
            /// tested <see cref="IsBridgeAdjacentConic"/> rule (below-surface conics excluded - they are
            /// not drawn). Geometry source per side: the matching cached forward arc's inertial samples
            /// when one exists (its pending draw is then CLIPPED at the join sample so bridge + arc
            /// never double-draw), else on-demand inertial samples from the conic itself
            /// (<see cref="GetBridgeConicSamples"/> - the CURRENT element the icon rides, drawn by
            /// stock, which cannot be clipped; the bridge converges into it). The geometric gates
            /// (angle, meet floor, overshoot) do NOT run here: this pass runs before the legs draw and
            /// cannot know where a leg will be drawn (the conic anchor may or may not accept it, and an
            /// anchored future leg is drawn at its own UT, not at the planet's current rotation), so
            /// <see cref="TryDrawSeamBridge"/> measures the seam on the leg's drawn points. Returns the
            /// number of bridges armed.
            /// </summary>
            private int DecideSeamBridges(
                GameScenes scene, BodySurfaceProvider surface, int drawFrame, double headUT,
                double drawStopUT)
            {
                int armed = 0;
                // Flat UT-span projection of the bridge candidates, index-aligned with bridgeLegScratch,
                // for the intervening-continuation-leg rule (launch-escape-seam fix). Built once.
                bridgeLegSpanScratch.Clear();
                for (int ci = 0; ci < bridgeLegScratch.Count; ci++)
                {
                    var c = bridgeLegScratch[ci];
                    bridgeLegSpanScratch.Add(new BridgeLegSpan
                    {
                        startUT = c.startUT,
                        endUT = c.endUT,
                        bodyName = c.bodyName,
                    });
                }
                BridgeLegSpan[] bridgeLegSpans = bridgeLegSpanScratch.ToArray();
                for (int ci = 0; ci < bridgeLegScratch.Count; ci++)
                {
                    var cand = bridgeLegScratch[ci];
                    if (!polylineCache.TryGetValue(cand.recordingId, out var candSet)
                        || candSet.legs == null
                        || cand.legIndex < 0 || cand.legIndex >= candSet.legs.Length)
                        continue;
                    var leg = candSet.legs[cand.legIndex];
                    if (leg.PointCount < 1) continue;
                    CelestialBody body = ResolveBodyByName(scene, cand.bodyName);
                    if (body == null) continue;

                    for (int side = 0; side < 2; side++)
                    {
                        bool atLegStart = side == 0;
                        double seamUT = atLegStart ? cand.startUT : cand.endUT;

                        // 0. The leg's end on this side must be drawn: a group clip (3.6, step 6)
                        // can leave it undrawn, and a bridge from it would float.
                        if (!IsBridgeLegSideDrawn(leg.recordedUTs, leg.PointCount, cand.hasClip,
                                cand.clipFromUT, cand.clipToUT, atLegStart))
                        {
                            ParsekLog.VerboseRateLimited(DriverTag,
                                "bridge-clipped." + cand.recordingId + "." + cand.legIndex
                                    + (atLegStart ? ".s" : ".e"),
                                string.Format(System.Globalization.CultureInfo.InvariantCulture,
                                    "Seam bridge skipped (leg end not drawn): rec={0} leg={1} side={2} " +
                                    "clipFrom={3:F1} clipTo={4:F1}",
                                    cand.recordingId, cand.legIndex, atLegStart ? "start" : "end",
                                    cand.clipFromUT, cand.clipToUT),
                                5.0);
                            continue;
                        }

                        // 1. Adjacent ABOVE-SURFACE conic across the chain members (closest seam wins).
                        OrbitSegment seg = default(OrbitSegment);
                        string segRecordingId = null;
                        int segMember = -1;
                        double bestSeamDist = double.PositiveInfinity;
                        for (int mi = 0; mi < chainRunMemberScratch.Count; mi++)
                        {
                            var segs = chainRunMemberSegsScratch[mi];
                            if (segs == null) continue;
                            for (int si = 0; si < segs.Count; si++)
                            {
                                var s = segs[si];
                                if (s.endUT <= s.startUT) continue;
                                if (IsSegmentExcludedFromOrbitOwnership(s, surface)) continue;
                                // Full-loop closed orbits are RUN BOUNDARIES (playtest-8 star fix):
                                // they are never drawn by the run, so bridging into one both violates
                                // the stop-before-the-repeating-ellipse rule and (pre-fix) sampled a
                                // multi-revolution segment at arbitrary phases - the star-polygon
                                // artifact around Kerbin. The seam there needs no bridge anyway: the
                                // anchored leg ends exactly ON the ellipse seam.
                                if (ForwardRenderWindow.IsFullLoopClosedOrbit(s, ResolveBodyMu(s.bodyName)))
                                    continue;
                                // A conic the ghost has already passed, or a future orbit past the
                                // draw stop, is not drawn, so a bridge into it would hang loose.
                                if (IsBridgeConicOutsideDrawWindow(s.startUT, s.endUT, headUT, drawStopUT))
                                    continue;
                                if (!IsBridgeAdjacentConic(
                                        s.bodyName, s.startUT, s.endUT, cand.bodyName, seamUT,
                                        atLegStart, BridgeMaxSeamGapSeconds))
                                    continue;
                                double dist = atLegStart
                                    ? System.Math.Abs(seamUT - s.endUT)
                                    : System.Math.Abs(s.startUT - seamUT);
                                if (dist < bestSeamDist)
                                {
                                    bestSeamDist = dist;
                                    seg = s;
                                    segRecordingId = chainRunMemberScratch[mi].rec.RecordingId;
                                    segMember = mi;
                                }
                            }
                        }
                        if (segRecordingId == null) continue;

                        // 1b. Intervening-ascent-leg skip (launch-escape-seam fix): a launch records
                        // across two consecutive body-fixed legs (pad ascent -> continuation ascent)
                        // feeding ONE escape conic. The pad-ascent leg's end is adjacent to that conic
                        // only in UT - the continuation leg sits between them - so a pad-leg->conic bridge
                        // would shortcut OVER the continuation leg (the confirmed ~26.7 deg bug). Only the
                        // body-fixed leg IMMEDIATELY adjacent to the conic (no intervening same-body leg
                        // between this leg's seam and the conic's seam) may bridge to it. The continuation
                        // leg draws its own leg->conic handoff, resolved by the seam gate
                        // (ClassifySeamBridge: a gap at or under BridgeMeetFloorRadians, 0.1 deg, needs none).
                        double conicSeamUT = atLegStart ? seg.endUT : seg.startUT;
                        if (HasInterveningContinuationLeg(
                                bridgeLegSpans, ci, cand.bodyName, seamUT, conicSeamUT, atLegStart,
                                BridgeSeamSharedBoundaryToleranceSeconds,
                                out int interveningLegIdx, out double interveningLegSeamUT))
                        {
                            string interveningRecId = interveningLegIdx >= 0
                                && interveningLegIdx < bridgeLegScratch.Count
                                ? bridgeLegScratch[interveningLegIdx].recordingId : "?";
                            ParsekLog.VerboseRateLimited(DriverTag,
                                "bridge-interveningleg." + cand.recordingId + "." + cand.legIndex
                                    + (atLegStart ? ".s" : ".e"),
                                string.Format(System.Globalization.CultureInfo.InvariantCulture,
                                    "Seam bridge skipped (intermediate ascent leg - continuation leg {0} " +
                                    "precedes the conic): rec={1} leg={2} side={3} angleDeg=n/a " +
                                    "interveningLegStartUT={4:F1} conicStartUT={5:F1}",
                                    interveningRecId, cand.recordingId, cand.legIndex,
                                    atLegStart ? "start" : "end",
                                    interveningLegSeamUT, conicSeamUT),
                                5.0);
                            continue;
                        }

                        // 2. Conic-side source: prefer the matching cached forward arc (clippable);
                        //    fall back to on-demand sampling (the stock-drawn current element).
                        string cachedArcRec = null;
                        int cachedArcIdx = -1;
                        if (forwardArcCache.TryGetValue(segRecordingId, out var fset) && fset.arcs != null)
                        {
                            for (int a = 0; a < fset.arcs.Length; a++)
                            {
                                var arc = fset.arcs[a];
                                if (arc.bodyRelOffsets == null
                                    || arc.bodyRelOffsets.Length <= BridgeMergeSampleCount) continue;
                                if (!string.Equals(arc.bodyName, seg.bodyName, StringComparison.Ordinal))
                                    continue;
                                if (System.Math.Abs(arc.startUT - seg.startUT) > 0.5
                                    || System.Math.Abs(arc.endUT - seg.endUT) > 0.5) continue;
                                cachedArcRec = segRecordingId;
                                cachedArcIdx = a;
                                break;
                            }
                        }

                        // 3. Arm. The angle, meet-floor and overshoot gates run at the draw, on the
                        // leg's DRAWN end (TryDrawSeamBridge): an anchored future leg is drawn at its
                        // own UT on its conic, so measuring it here at the planet's current rotation
                        // read the planet's spin as a seam gap. The cached arc's clip is RESOLVED here
                        // (the pending-list index) but APPLIED only when the bridge actually draws
                        // (review MINOR-2): bridges draw BEFORE arcs in the onPreCull pass, and a
                        // failed bridge leaves its arc unclipped so no one-frame hole opens at the join.
                        int clipIdx = -1;
                        if (cachedArcIdx >= 0)
                        {
                            for (int p = 0; p < pendingForwardArcs.Count; p++)
                            {
                                if (pendingForwardArcs[p].arcIndex == cachedArcIdx
                                    && string.Equals(pendingForwardArcs[p].recordingId, cachedArcRec,
                                        StringComparison.Ordinal))
                                {
                                    clipIdx = p;
                                    break;
                                }
                            }
                        }
                        // The head's own arc of a map vessel is drawn only on a frame its stock line
                        // is hidden (decided in the draw pass): the bridge keeps sampling the
                        // stock-drawn current element on demand, as before that arc was selected.
                        if (clipIdx >= 0 && pendingForwardArcs[clipIdx].currentArcPid != 0u)
                        {
                            cachedArcRec = null;
                            cachedArcIdx = -1;
                            clipIdx = -1;
                        }
                        // The on-demand conic samples are taken as the map draws the conic: turned
                        // with the planet for a looped ground-ending predicted tail (R4b).
                        OrbitSegment sampleSeg = seg;
                        CelestialBody sampleSegBody = ResolveBodyByName(scene, seg.bodyName);
                        if (sampleSegBody != null && segMember >= 0
                            && segMember < chainRunMemberTurnBackScratch.Count)
                        {
                            LoopTurnBack segTurnBack = chainRunMemberTurnBackScratch[segMember];
                            sampleSeg = GhostPlaybackLogic.TurnMapTailSegment(
                                chainRunMemberScratch[segMember].rec, seg,
                                segTurnBack.ReplayOffsetSeconds, sampleSegBody, "bridge-conic", segTurnBack);
                        }
                        pendingBridges.Add(new PendingBridgeDraw
                        {
                            legRecordingId = cand.recordingId,
                            legIndex = cand.legIndex,
                            atLegStart = atLegStart,
                            arcRecordingId = cachedArcRec,
                            arcIndex = cachedArcIdx,
                            sampleKeyRecordingId = segRecordingId,
                            sampleSegment = sampleSeg,
                            clipArcPendingIndex = clipIdx,
                            seamTimeGapSeconds = System.Math.Max(0.0, atLegStart
                                ? seamUT - conicSeamUT : conicSeamUT - seamUT),
                        });
                        pendingBridgeFrame = drawFrame;
                        armed++;
                    }
                }
                return armed;
            }

            /// <summary>
            /// Re-samples the forward-arc VectorLines for one recording ONLY when the cache key
            /// (<see cref="BuildForwardArcKey"/>: selectedSegmentIndices|reaimWindowIndex) changed.
            /// The recorded conic geometry is static, but an element advance / re-aim window rollover swaps
            /// the geometry without changing the segment count, so the key is the load-bearing discriminator.
            /// On a key change every prior arc line is destroyed before the rebuild so no Vectrosity object
            /// leaks. Each selected segment is sampled via the shared <see cref="OrbitArcSampler"/> (the
            /// single copy of the arc math) and converted to ABSOLUTE scaled space via
            /// <c>ScaledSpace.LocalToScaledSpace</c> (the ARC pipeline, GhostOrbitLinePatch.cs:1091 - NOT
            /// the leg's surface-relative path), so the forward arc<->leg seam stays continuous.
            /// </summary>
            private void RefreshForwardArcs(
                GameScenes scene, string recordingId, List<OrbitSegment> segments,
                List<int> arcIndices, string cacheKey, string dictKey,
                IPlaybackTrajectory traj = null, LoopTurnBack turnBack = default(LoopTurnBack))
            {
                if (string.IsNullOrEmpty(recordingId) || segments == null || arcIndices == null)
                    return;

                // R4b: a looped ground-ending predicted tail is sampled turned with the planet, so
                // the key carries the turn (every selected segment of one recording shares it).
                double replayOffset = turnBack.ReplayOffsetSeconds;
                for (int k = 0; k < arcIndices.Count; k++)
                {
                    int segIdx = arcIndices[k];
                    if (segIdx < 0 || segIdx >= segments.Count) continue;
                    double turnSeconds = GhostPlaybackLogic.ResolveMapTailPlanetTurnSeconds(
                        traj, segments[segIdx], replayOffset, turnBack);
                    if (turnSeconds == 0.0) continue;
                    CelestialBody turnBody = ResolveBodyByName(scene, segments[segIdx].bodyName);
                    if (turnBody == null) continue;
                    cacheKey = AppendForwardArcTurnToken(cacheKey,
                        GhostPlaybackLogic.LoopTurnBackDegrees(
                            turnSeconds, TrajectoryMath.FrameTransform.ResolveRotationPeriod(turnBody)));
                    break;
                }

                // dictKey is the forwardArcCache dictionary key (== recordingId for the primary pass; a
                // namespaced key for the boundary-overlap secondary, review H1). recordingId stays the
                // geometry/VectorLine-name/log identity. Defensive: treat a null dictKey as the recording id.
                if (string.IsNullOrEmpty(dictKey)) dictKey = recordingId;

                if (forwardArcCache.TryGetValue(dictKey, out var existing)
                    && string.Equals(existing.cacheKey, cacheKey, StringComparison.Ordinal))
                {
                    // Cache hit: same element / body / re-aim window. Rotating-frame staleness
                    // (playtest 9): at low altitude KSP's world frame CO-ROTATES with the main body,
                    // so offsets captured once freeze against the live frame (arcs/bridges only
                    // updated at cache rebuilds). When Planetarium.InverseRotAngle drifted from the
                    // capture, RESAMPLE the offsets IN PLACE (same segments, same VectorLines - only
                    // the values refresh); in inertial-frame eras the angle does not move and this is
                    // the same cheap early-return as before.
                    double liveRot = Planetarium.InverseRotAngle;
                    if (HasFrameRotationDrift(existing.captureInverseRotAngle, liveRot))
                    {
                        int resampled = 0, faults = 0;
                        for (int k = 0; k < existing.arcs.Length; k++)
                        {
                            if (ResampleForwardArcOffsetsInPlace(scene, ref existing.arcs[k])) resampled++;
                            else faults++;
                        }
                        existing.captureInverseRotAngle = liveRot;
                        forwardArcCache[dictKey] = existing;
                        ParsekLog.VerboseRateLimited(DriverTag, "fwd-arc-rot-resample." + recordingId,
                            string.Format(System.Globalization.CultureInfo.InvariantCulture,
                                "Forward-arc rotating-frame resample: rec={0} arcs={1} faults={2}",
                                recordingId, resampled, faults),
                            5.0);
                    }
                    return;
                }

                // Key changed: destroy the prior arc lines before rebuilding.
                if (forwardArcCache.TryGetValue(dictKey, out var stale))
                    DestroyForwardArcLines(stale.arcs);

                var arcs = new List<ForwardArc>(arcIndices.Count);
                int sampled = 0;
                int routedToStock = 0;
                int bodyMissing = 0;
                Vector3d[] buffer = forwardArcSampleScratch; // reused; fully consumed into each arc's rel[] below
                for (int k = 0; k < arcIndices.Count; k++)
                {
                    int segIdx = arcIndices[k];
                    if (segIdx < 0 || segIdx >= segments.Count) continue;
                    OrbitSegment seg = segments[segIdx];
                    CelestialBody body = ResolveBodyByName(scene, seg.bodyName);
                    if (body == null) { bodyMissing++; continue; }
                    // Sampled (and kept as the arc's source for the in-place resample) as the map
                    // draws it: turned with the planet for a looped ground-ending predicted tail.
                    seg = GhostPlaybackLogic.TurnMapTailSegment(
                        traj, seg, replayOffset, body, "forward-arc", turnBack);

                    Orbit orbit;
                    try
                    {
                        orbit = new Orbit(
                            seg.inclination, seg.eccentricity, seg.semiMajorAxis,
                            seg.longitudeOfAscendingNode, seg.argumentOfPeriapsis,
                            seg.meanAnomalyAtEpoch, seg.epoch, body);
                    }
                    catch (Exception)
                    {
                        routedToStock++;
                        continue;
                    }

                    // Forward arcs are STATIC geometry sampled from each segment's own recorded
                    // epoch/elements (frame-independent shape). The loop shift affects only the icon's
                    // drive UT, not the static forward geometry (plan: loop-shifted-ghost edge case), so the
                    // bounds are the segment's own recorded [startUT, endUT].
                    OrbitArcSampler.ArcSampleResult res =
                        OrbitArcSampler.SampleSegmentArc(orbit, seg.startUT, seg.endUT, buffer);
                    if (!res.Sampled)
                    {
                        routedToStock++; // degenerate / parabolic / out-of-validity -> no forward arc
                        continue;
                    }

                    // Capture the BODY-RELATIVE offsets (worldSample - body.position) ONCE. The sampler emits
                    // world positions; subtracting the live body centre leaves the inertial conic's shape
                    // about its body, which is frame-stable. Per-frame the draw re-projects these to scaled
                    // space (strobe-free), so they are NOT baked to absolute scaled space here.
                    Vector3d bodyPos = body.position;
                    int cnt = res.Count;
                    var rel = new Vector3d[cnt];
                    for (int i = 0; i < cnt; i++)
                        rel[i] = buffer[i] - bodyPos;

                    // The UT of every sample, once, here (3.4): a draw from the head is then a
                    // binary search, never a re-sample.
                    var sampleUTs = new double[cnt];
                    if (!FillArcSampleUTs(res.FromE, res.ToE, seg.eccentricity, orbit.meanMotion,
                            seg.startUT, sampleUTs, cnt))
                        sampleUTs = null;
                    // A conic stored over a revolution or more is flown around again: no head clip
                    // on its one lap of samples, it draws whole.
                    if (ArcSpansARevolution(seg.eccentricity, orbit.meanMotion, seg.startUT, seg.endUT))
                        sampleUTs = null;

                    var arc = new ForwardArc
                    {
                        bodyName = seg.bodyName,
                        startUT = seg.startUT,
                        endUT = seg.endUT,
                        sampleUTs = sampleUTs,
                        bodyRelOffsets = rel,
                        scratchScaledSpace = new Vector3[cnt],
                        // Name on dictKey so the secondary's VectorLines do not collide with the primary's
                        // (same recording id, two coexisting arc sets within one frame, review H1).
                        vectorLine = BuildForwardArcVectorLine(dictKey, sampled, cnt),
                        lastDrawnFrame = -1,
                        lineMode = MapLineUses3D() ? 1 : 2,
                        sourceSegment = seg,
                    };
                    if (arc.vectorLine == null) continue;
                    arcs.Add(arc);
                    sampled++;
                }

                forwardArcCache[dictKey] = new ForwardArcSet
                {
                    arcs = arcs.ToArray(),
                    cacheKey = cacheKey,
                    captureInverseRotAngle = Planetarium.InverseRotAngle,
                };

                ParsekLog.Verbose(DriverTag,
                    string.Format(System.Globalization.CultureInfo.InvariantCulture,
                        "Forward-arc sample: rec={0} key={1} selected={2} sampled={3} routedToStock={4} bodyMissing={5}",
                        recordingId, cacheKey, arcIndices.Count, sampled, routedToStock, bodyMissing));
            }

            /// <summary>
            /// Draws one cached forward arc this frame (Step 3 C): re-projects the cached body-relative
            /// Kepler offsets to scaled space via the SAME strobe-free geometry the leg draw uses
            /// (<c>scaledBody.position + offset * invScale</c> - see the "warp-strobe fix" comment in
            /// <see cref="TryDrawLeg"/>), reactivates the line if a prior sweep hid it, runs <c>Draw3D</c> in
            /// the post-pan slot, and stamps <c>lastDrawnFrame</c>. Re-projecting from the frame-stable
            /// body-relative offsets every frame is strobe-free at all warps and can never go stale (unlike a
            /// once-baked absolute scaled-space arc, which would strobe like the leg's failed approach (a)).
            /// Mutates <paramref name="arc"/> in place (the caller writes it back into the cached array).
            /// Returns true when the arc drew.
            /// </summary>
            private bool DrawForwardArc(
                GameScenes scene, ref ForwardArc arc, int targetLayer, int drawFrame,
                in PendingForwardArcDraw pending)
            {
                int drawStartIndex = pending.drawStartIndex, drawEndIndex = pending.drawEndIndex;
                var line = arc.vectorLine;
                if (line == null || arc.bodyRelOffsets == null || arc.scratchScaledSpace == null)
                    return false;
                CelestialBody body = ResolveBodyByName(scene, arc.bodyName);
                if (body == null) return false;

                int m = arc.bodyRelOffsets.Length;
                // Bug 1: rebuild the arc line on a map-line mode flip (3D Draw3D <-> 2D Draw at the
                // far-zoom threshold). The arc line is built during sampling (not lazily here), so the
                // rebuild must happen at the draw site. Vectrosity's in-place swap leaves the 2D canvas
                // line non-rendering, so it is recreated like stock. See RebuildLineForMode.
                int arcWantMode = MapLineUses3D() ? 1 : 2;
                if (arc.lineMode != arcWantMode)
                {
                    line = RebuildLineForMode(line, m);
                    arc.vectorLine = line;
                    arc.lineMode = arcWantMode;
                    if (line == null) return false;
                }
                var scaledBody = body.scaledBody;
                Transform scaledXform = scaledBody != null ? scaledBody.transform : null;
                if (scaledXform != null)
                {
                    // Strobe-free: scaled body centre + body-relative inertial offset scaled down. Both terms
                    // share the live frame, so ScaledSpace.totalOffset cancels (never touched).
                    Vector3 bodyCentreScaled = scaledXform.position;
                    double invScale = ScaledSpace.InverseScaleFactor;
                    for (int i = 0; i < m; i++)
                        arc.scratchScaledSpace[i] = bodyCentreScaled + (Vector3)(arc.bodyRelOffsets[i] * invScale);
                }
                else
                {
                    // No scaled body (should not happen in map view): fall back to the absolute conversion
                    // (worldSample = body.position + offset). Strobes under warp, but at least renders.
                    Vector3d bodyPos = body.position;
                    for (int i = 0; i < m; i++)
                        arc.scratchScaledSpace[i] =
                            (Vector3)ScaledSpace.LocalToScaledSpace(bodyPos + arc.bodyRelOffsets[i]);
                }

                // A bridge that joins between two samples: the arc's drawn end is moved to the join.
                // The scratch is refilled from the offsets every frame, so nothing stays moved.
                if (pending.joinsAtStart && drawStartIndex >= 0 && drawStartIndex < m)
                    arc.scratchScaledSpace[drawStartIndex] = ScaledArcPoint(body, scaledXform, pending.startJoin);
                if (pending.joinsAtEnd && drawEndIndex > 0 && drawEndIndex < m)
                    arc.scratchScaledSpace[drawEndIndex] = ScaledArcPoint(body, scaledXform, pending.endJoin);

                CopyLegIntoVectorLine(line, arc.scratchScaledSpace, 0);
                // SEAM BRIDGE clips (playtest 6/7): when this arc is a bridge's NEXT-side target, its
                // draw range starts at the bridge's join sample (the bridge curve covers the lead-in
                // instead); when it is a PREV-side source, the range ends at the join sample counted
                // from the tail (the bridge curve covers the tail). Either way bridge + arc never
                // double-draw. Defaults (0 / -1) draw the full arc.
                line.drawStart = drawStartIndex > 0 && drawStartIndex < m - 1 ? drawStartIndex : 0;
                line.drawEnd = drawEndIndex > line.drawStart && drawEndIndex < m ? drawEndIndex : m - 1;

                // Layer 31 always; world-transform zeroing only in 3D mode (2D canvas children must keep
                // their canvas placement or they vanish on zoom-out - Bug 1). See PrepareMapLineTransform.
                PrepareMapLineTransform(line, targetLayer);
                if (!line.active) line.active = true;
                // Bug 1 fix: draw in the stock map-line mode (Draw3D / 2D Draw past the far-zoom
                // threshold) so the forward arc never vanishes on zoom-out. See DrawMapLine.
                DrawMapLine(line);
                arc.lastDrawnFrame = drawFrame;
                return true;
            }

            /// <summary>One body-relative point of a forward arc in scaled space, by the same two
            /// conversions <see cref="DrawForwardArc"/> gives the arc's own samples.</summary>
            private static Vector3 ScaledArcPoint(CelestialBody body, Transform scaledXform, Vector3d bodyRel)
                => scaledXform != null
                    ? scaledXform.position + (Vector3)(bodyRel * ScaledSpace.InverseScaleFactor)
                    : (Vector3)ScaledSpace.LocalToScaledSpace(body.position + bodyRel);
        }
    }
}
