using System;
using System.Collections.Generic;
using UnityEngine;
using Vectrosity;

namespace Parsek.Display
{
    // Seam bridges between a run leg and its conic: bridge conic samples, the drawn-seam gate, the gap-scaled join and the tangent-continuous curve build, and the run-leg hide decisions.
    internal static partial class GhostTrajectoryPolylineRenderer
    {
        // SEAM BRIDGE lines (playtest 6, generalized playtest 7): fillers connecting each drawn
        // body-fixed leg to its adjacent inertial conics. Keyed per (legRecordingId|legIndex|side) so
        // a leg can carry a start-side AND an end-side bridge simultaneously (the Duna descent legs).
        // One fixed-size (BridgeMergeSampleCount+1) VectorLine per key, refilled point-wise per frame
        // while bridging; hidden by the bridge deactivation sweep when not drawn. Destroyed with the
        // forward arcs in Clear() / ReleaseForRecording so no Vectrosity GameObject leaks.
        private sealed class BridgeLineEntry
        {
            public VectorLine line;
            public int lastDrawnFrame;
            // Map-line mode (0=unbuilt, 1=3D Draw3D, 2=2D Draw) the line was last built for. Bug 1:
            // Vectrosity's in-place VectorObject3D<->VectorObject2D swap leaves the 2D canvas Graphic
            // non-rendering, so the line is rebuilt when this differs from the live mode (stock MakeLine-
            // on-flip). See RebuildMapLineIfModeChanged.
            public int lineMode;
            // What the line was last drawn for, stamped with lastDrawnFrame (read only by the
            // map-geometry dump's VisitCachedBridgeLines): the leg it joins, the side, and the
            // body its scaled-space points are centred on.
            public string legRecordingId;
            public int legIndex;
            public bool atLegStart;
            public string bodyName;
        }

        // On-demand bridge conic samples (playtest 7): 61 inertial body-relative points along a
        // conic's lead-in or tail, for bridge sides whose conic is NOT a cached forward arc (the
        // CURRENT element - e.g. the final orbit the icon rides while the landing leg lies ahead).
        // Sampled per (recording|segment|side) via Orbit.getPositionAtUT and RESAMPLED IN PLACE when
        // the co-rotating world frame turns under the capture (playtest-9, see
        // ForwardArcSet.captureInverseRotAngle); capped and cleared with the forward caches.
        private sealed class BridgeConicSamples
        {
            public Vector3d[] pts;
            public double captureInverseRotAngle;
        }

        /// <summary>
        /// PURE on-demand bridge sample span (playtest-8 star fix): a third of the segment's duration
        /// OR of one orbital period, whichever is SHORTER (>= 1 s). Without the period clamp, a
        /// multi-revolution segment (the ~660-rev parking-ellipse loiter) yields 61 samples tens of
        /// thousands of seconds apart - arbitrary orbit phases that drew as a star polygon around
        /// Kerbin. A non-finite period (hyperbolic / unknown mu) falls back to duration/3.
        /// xUnit-testable.
        /// </summary>
        internal static double ComputeBridgeSampleSpanSeconds(
            double segStartUT, double segEndUT, double periodSeconds)
        {
            double duration = segEndUT - segStartUT;
            if (duration <= 0.0) return 0.0;
            double baseSpan = duration;
            if (!double.IsNaN(periodSeconds) && !double.IsInfinity(periodSeconds)
                && periodSeconds > 0.0 && periodSeconds < baseSpan)
                baseSpan = periodSeconds;
            return System.Math.Max(baseSpan / 3.0, 1.0);
        }

        /// <summary>
        /// PURE: how often the on-demand sample span is halved so its samples lie close enough together
        /// for a join <paramref name="joinLength"/> along the conic (todo MAP-BRIDGE-OVER-A-LONG-COAST).
        /// The span of <see cref="ComputeBridgeSampleSpanSeconds"/> follows the coast, so on a coast of
        /// days one step is hundreds of kilometres and no sample is near the seam. The answer is the
        /// shortest halved span that still covers twice the time the conic needs for the length at
        /// <paramref name="conicSpeed"/> (its speed at the seam; the margin is for a conic that slows
        /// down). Halvings, not the exact span, because the samples are cached under it and the wanted
        /// length changes a little every frame. 0 for an unknown input: the span then stays. A span only
        /// gets shorter here, so the one-lap clamp of a multi-lap conic holds. xUnit-testable.
        /// </summary>
        internal static int ResolveBridgeSpanHalvings(
            double baseSpanSeconds, double joinLength, double conicSpeed)
        {
            if (!(baseSpanSeconds > 0.0) || double.IsInfinity(baseSpanSeconds)
                || !(joinLength > 0.0) || double.IsInfinity(joinLength)
                || !(conicSpeed > 0.0) || double.IsInfinity(conicSpeed))
                return 0;
            double needed = 2.0 * joinLength / conicSpeed;
            int halvings = 0;
            double span = baseSpanSeconds;
            while (halvings < BridgeSpanMaxHalvings && span * 0.5 >= needed)
            {
                span *= 0.5;
                halvings++;
            }
            return halvings;
        }

        /// <summary>
        /// PURE: the sample span after <paramref name="halvings"/> (see
        /// <see cref="ResolveBridgeSpanHalvings"/>).
        /// </summary>
        internal static double HalvedBridgeSpanSeconds(double baseSpanSeconds, int halvings)
            => halvings > 0 ? baseSpanSeconds / System.Math.Pow(2.0, halvings) : baseSpanSeconds;

        /// <summary>
        /// PURE: the UT of on-demand sample <paramref name="index"/> of a conic's lead-in
        /// (<paramref name="tail"/> false: the first sample is the conic's start) or tail (true: the
        /// last sample is its end). xUnit-testable.
        /// </summary>
        internal static double BridgeSampleUT(
            double segStartUT, double segEndUT, double spanSeconds, bool tail, int index)
            => (tail ? segEndUT - spanSeconds : segStartUT) + spanSeconds * index / BridgeMergeSampleCount;

        /// <summary>
        /// PURE: a conic's speed at distance <paramref name="radius"/> from the body centre (vis-viva;
        /// a hyperbola has a negative semi-major axis). Read from the elements because two samples of a
        /// long coast are too far apart to give it. NaN when unknown. xUnit-testable.
        /// </summary>
        internal static double ConicSpeedAtRadius(double mu, double semiMajorAxis, double radius)
        {
            if (!(mu > 0.0) || !(radius > 0.0) || double.IsNaN(semiMajorAxis) || semiMajorAxis == 0.0)
                return double.NaN;
            double v2 = mu * (2.0 / radius - 1.0 / semiMajorAxis);
            return v2 > 0.0 && !double.IsInfinity(v2) ? System.Math.Sqrt(v2) : double.NaN;
        }

        /// <summary>The key of one bridge conic's samples: read per bridge per frame, so a struct
        /// and no text. Holds everything <see cref="FillBridgeConicSamples"/> reads, so two launches of a
        /// loop never share samples: turned on an orbit in the plane of the equator, they differ in the
        /// argument of periapsis alone (<see cref="TrajectoryMath.AxisTurn.Turn"/>). Rounded, so a segment
        /// recomputed each frame keeps its entry: only the node of a turned copy comes from the live
        /// clock, and it moves in its last bits.</summary>
        internal readonly struct BridgeConicKey : System.IEquatable<BridgeConicKey>
        {
            private readonly string recordingId, bodyName;
            private readonly double startUT, endUT, semiMajorAxis, eccentricity, node;
            private readonly double inclination, periapsis, meanAnomaly, epoch;
            private readonly bool tail;
            private readonly int halvings;

            internal BridgeConicKey(string recordingId, in OrbitSegment seg, bool tail, int halvings = 0)
            {
                this.recordingId = recordingId;
                this.tail = tail;
                this.halvings = halvings;
                startUT = System.Math.Round(seg.startUT, 1);
                endUT = System.Math.Round(seg.endUT, 1);
                semiMajorAxis = System.Math.Round(seg.semiMajorAxis);
                eccentricity = System.Math.Round(seg.eccentricity, 6);
                node = System.Math.Round(seg.longitudeOfAscendingNode, 2);
                bodyName = seg.bodyName;
                inclination = System.Math.Round(seg.inclination, 2);
                periapsis = System.Math.Round(seg.argumentOfPeriapsis, 2);
                meanAnomaly = System.Math.Round(seg.meanAnomalyAtEpoch, 6);
                epoch = System.Math.Round(seg.epoch, 1);
            }

            public bool Equals(BridgeConicKey o) =>
                tail == o.tail && halvings == o.halvings && startUT.Equals(o.startUT) && endUT.Equals(o.endUT)
                && semiMajorAxis.Equals(o.semiMajorAxis) && eccentricity.Equals(o.eccentricity)
                && node.Equals(o.node) && inclination.Equals(o.inclination) && periapsis.Equals(o.periapsis)
                && meanAnomaly.Equals(o.meanAnomaly) && epoch.Equals(o.epoch)
                && string.Equals(recordingId, o.recordingId, System.StringComparison.Ordinal)
                && string.Equals(bodyName, o.bodyName, System.StringComparison.Ordinal);

            public override bool Equals(object obj) => obj is BridgeConicKey o && Equals(o);

            public override int GetHashCode() =>
                ((recordingId != null ? recordingId.GetHashCode() : 0) * 397) ^ (startUT.GetHashCode() * 31)
                ^ endUT.GetHashCode() ^ semiMajorAxis.GetHashCode() ^ (periapsis.GetHashCode() * 17)
                ^ (tail ? 1 : 0) ^ (halvings << 1);
        }

        /// <summary>
        /// Returns 61 inertial body-relative samples along <paramref name="seg"/>'s lead-in
        /// (<paramref name="tail"/>=false: [startUT, startUT+span]) or tail (true:
        /// [endUT-span, endUT]), span per <see cref="ComputeBridgeSampleSpanSeconds"/> (duration- AND
        /// period-clamped) and halved <paramref name="halvings"/> times
        /// (<see cref="ResolveBridgeSpanHalvings"/>), cached per (recording|segment|side|halvings). Null on a degenerate segment / orbit
        /// construction fault (the caller skips the bridge).
        /// </summary>
        private static Vector3d[] GetBridgeConicSamples(
            string recordingId, OrbitSegment seg, CelestialBody body, bool tail, int halvings = 0)
        {
            if (body == null || seg.endUT <= seg.startUT) return null;
            // Key includes the conic's ELEMENTS (review MINOR-3): a re-aim synodic-window rollover can
            // swap a segment's Kepler elements while keeping its UT span, and a UT-only key would then
            // serve stale wrong-aimed samples (the forward-arc cache keys on the re-aim window for the
            // same reason; the elements tell the windows apart without plumbing the window index).
            // The node longitude keys an R4b-turned copy of a looped ground-ending predicted tail
            // (GhostPlaybackLogic.TurnMapTailSegment), so a turned and an unturned sample set of one
            // conic never share an entry.
            var key = new BridgeConicKey(recordingId, seg, tail, halvings);
            double liveRotAngle = Planetarium.InverseRotAngle;
            if (bridgeConicSampleCache.TryGetValue(key, out var cached))
            {
                // Rotating-frame staleness (playtest 9): when the co-rotating world frame turned
                // since capture, refill the SAME array (orbit evaluation is frame-correct per call).
                if (!HasFrameRotationDrift(cached.captureInverseRotAngle, liveRotAngle))
                    return cached.pts;
                if (FillBridgeConicSamples(seg, body, tail, halvings, cached.pts))
                {
                    cached.captureInverseRotAngle = liveRotAngle;
                    return cached.pts;
                }
                return cached.pts; // resample fault: keep the stale frame rather than dropping the bridge
            }

            var pts = new Vector3d[BridgeMergeSampleCount + 1];
            if (!FillBridgeConicSamples(seg, body, tail, halvings, pts))
                return null;

            if (bridgeConicSampleCache.Count >= BridgeConicSampleCacheCap)
                bridgeConicSampleCache.Clear();
            bridgeConicSampleCache[key] = new BridgeConicSamples
            {
                pts = pts,
                captureInverseRotAngle = liveRotAngle,
            };
            return pts;
        }

        /// <summary>
        /// Samples <paramref name="seg"/>'s lead-in/tail span into <paramref name="pts"/> (in place;
        /// the rotating-frame resample reuses the cached array). False on a degenerate segment /
        /// orbit fault / non-finite sample - the array is then left untouched past the failure point,
        /// so callers must not publish a half-filled FRESH array (the in-place resample tolerates it:
        /// a stale-but-coherent frame beats a torn one only when the prior content was coherent,
        /// which a cache hit guarantees).
        /// </summary>
        private static bool FillBridgeConicSamples(
            OrbitSegment seg, CelestialBody body, bool tail, int halvings, Vector3d[] pts)
        {
            double span = HalvedBridgeSpanSeconds(BridgeBaseSpanSeconds(seg, body), halvings);
            if (span <= 0.0) return false;
            try
            {
                var orbit = new Orbit(
                    seg.inclination, seg.eccentricity, seg.semiMajorAxis,
                    seg.longitudeOfAscendingNode, seg.argumentOfPeriapsis,
                    seg.meanAnomalyAtEpoch, seg.epoch, body);
                Vector3d bodyPos = body.position;
                for (int i = 0; i <= BridgeMergeSampleCount; i++)
                {
                    double ut = BridgeSampleUT(seg.startUT, seg.endUT, span, tail, i);
                    Vector3d world = orbit.getPositionAtUT(ut);
                    if (!IsFiniteVec(world)) return false;
                    pts[i] = world - bodyPos;
                }
            }
            catch (Exception)
            {
                return false;
            }
            return true;
        }

        /// <summary>The unhalved on-demand sample span of <paramref name="seg"/>.</summary>
        private static double BridgeBaseSpanSeconds(in OrbitSegment seg, CelestialBody body)
            => ComputeBridgeSampleSpanSeconds(seg.startUT, seg.endUT,
                ForwardRenderWindow.ComputePeriod(seg.semiMajorAxis, body.gravParameter));

        /// <summary>
        /// PURE: angle (radians) between two body-relative rays, used by the seam-bridge gate.
        /// Returns PositiveInfinity for a degenerate (near-zero) input so the gate always rejects it.
        /// xUnit-testable (System.Math only, no Unity ECalls).
        /// </summary>
        internal static double SeamBridgeAngleRad(Vector3d a, Vector3d b)
        {
            double am = a.magnitude, bm = b.magnitude;
            if (am < 1e-9 || bm < 1e-9) return double.PositiveInfinity;
            Vector3d an = a / am, bn = b / bm;
            double cross = Vector3d.Cross(an, bn).magnitude;
            double dot = Vector3d.Dot(an, bn);
            return System.Math.Atan2(cross, dot);
        }

        /// <summary>
        /// PURE: the seam gap |b - a| as a fraction of the local radius max(|a|, |b|) - the
        /// radians-equivalent size of the gap, which (unlike the ray angle) also sees a purely
        /// radial offset. PositiveInfinity for a degenerate or non-finite input. xUnit-testable.
        /// </summary>
        internal static double SeamBridgeGapRatio(Vector3d a, Vector3d b)
        {
            double r = System.Math.Max(a.magnitude, b.magnitude);
            double gap = (b - a).magnitude;
            if (!(r > 1e-9) || double.IsNaN(gap) || double.IsInfinity(gap) || double.IsInfinity(r))
                return double.PositiveInfinity;
            return gap / r;
        }

        /// <summary>How the seam-bridge gate treats a seam.</summary>
        internal enum SeamBridgeKind { SkipAngleTooLarge, SkipMeetsConic, Curve }

        /// <summary>
        /// PURE three-band seam-bridge classifier over the DRAWN seam: (a) a non-finite angle or one
        /// above <see cref="BridgeMaxAngleRadians"/> (45 deg) -&gt; SkipAngleTooLarge (discontinuous
        /// data: an honest gap); (b) a gap ratio (<see cref="SeamBridgeGapRatio"/>) at or below
        /// <see cref="BridgeMeetFloorRadians"/> (0.1 deg) -&gt; SkipMeetsConic (the leg already meets
        /// the conic); (c) otherwise -&gt; Curve, the gap-scaled tangent-continuous bridge.
        /// xUnit-testable.
        /// </summary>
        internal static SeamBridgeKind ClassifySeamBridge(double angleRad, double gapRatio)
        {
            if (double.IsNaN(angleRad) || double.IsInfinity(angleRad) || angleRad > BridgeMaxAngleRadians)
                return SeamBridgeKind.SkipAngleTooLarge;
            if (double.IsNaN(gapRatio) || double.IsInfinity(gapRatio))
                return SeamBridgeKind.SkipAngleTooLarge;
            if (gapRatio <= BridgeMeetFloorRadians)
                return SeamBridgeKind.SkipMeetsConic;
            return SeamBridgeKind.Curve;
        }

        /// <summary>The draw-side reading of one seam (see <see cref="MeasureDrawnSeam"/>).</summary>
        internal struct SeamBridgeMeasure
        {
            public double AngleRad;
            public double GapRatio;
            public SeamBridgeKind Kind;
            public bool GapAhead;
        }

        /// <summary>
        /// PURE seam measurement over the geometry AS DRAWN: <paramref name="drawnLegEndRel"/> is the
        /// leg's drawn endpoint (its scratch point, already conic-anchored when the anchor accepted
        /// the leg, body-fixed at the live rotation otherwise), <paramref name="conicNearRel"/> the
        /// conic sample at the seam and <paramref name="conicOnward"/> the conic's direction there
        /// pointing AWAY from the seam (along the conic for an end-side bridge, back along it for a
        /// start-side one). All body-relative in one frame. GapAhead is the signed-gap rule
        /// (<see cref="IsSeamGapAhead"/>): false when the leg end has already passed the conic seam
        /// (the two lines overlap, a bridge would double back). xUnit-testable.
        /// </summary>
        internal static SeamBridgeMeasure MeasureDrawnSeam(
            Vector3d drawnLegEndRel, Vector3d conicNearRel, Vector3d conicOnward)
        {
            double angle = SeamBridgeAngleRad(drawnLegEndRel, conicNearRel);
            double ratio = SeamBridgeGapRatio(drawnLegEndRel, conicNearRel);
            return new SeamBridgeMeasure
            {
                AngleRad = angle,
                GapRatio = ratio,
                Kind = ClassifySeamBridge(angle, ratio),
                GapAhead = IsSeamGapAhead(drawnLegEndRel, conicNearRel, conicOnward),
            };
        }

        /// <summary>
        /// PURE dynamic bridge length: the arc length along the conic the bridge blends over,
        /// <see cref="BridgeJoinGapFactor"/> times the seam gap plus the conic's travel over the seam
        /// time gap (<paramref name="conicSpeed"/> times <paramref name="seamTimeGapSeconds"/>; skipped
        /// when either is unknown), clamped to [<see cref="BridgeJoinMinRadiusFraction"/>,
        /// <see cref="BridgeJoinMaxRadiusFraction"/>] times <paramref name="localRadius"/>. Monotonic
        /// in the gap and the time gap. All lengths in one unit (the caller's scaled space). Zero for a
        /// degenerate input (no bridge). xUnit-testable.
        /// </summary>
        internal static double ComputeBridgeJoinLength(
            double gapLength, double localRadius, double seamTimeGapSeconds, double conicSpeed)
        {
            if (!(gapLength > 0.0) || double.IsInfinity(gapLength)
                || !(localRadius > 0.0) || double.IsInfinity(localRadius))
                return 0.0;
            double raw = BridgeJoinGapFactor * gapLength;
            if (conicSpeed > 0.0 && !double.IsInfinity(conicSpeed)
                && seamTimeGapSeconds > 0.0 && !double.IsInfinity(seamTimeGapSeconds))
                raw += conicSpeed * seamTimeGapSeconds;
            double min = BridgeJoinMinRadiusFraction * localRadius;
            double max = BridgeJoinMaxRadiusFraction * localRadius;
            if (raw < min) return min;
            if (raw > max) return max;
            return raw;
        }

        /// <summary>
        /// PURE join-point pick: walks <paramref name="slice"/> from the seam (index 0) outward,
        /// summing segment lengths, and returns the first index whose distance along the conic
        /// reaches <paramref name="joinLength"/>, clamped to [1, <paramref name="maxIndex"/>] (the
        /// slice may be shorter than the wanted length: the bridge then joins at its last sample).
        /// 0 for a degenerate input (null, too short, non-finite length). xUnit-testable.
        /// </summary>
        internal static int ResolveBridgeJoinIndex(Vector3d[] slice, int maxIndex, double joinLength)
        {
            if (slice == null || maxIndex < 1 || slice.Length <= maxIndex) return 0;
            if (double.IsNaN(joinLength) || double.IsInfinity(joinLength)) return 0;
            double along = 0.0;
            for (int i = 1; i <= maxIndex; i++)
            {
                along += (slice[i] - slice[i - 1]).magnitude;
                if (along >= joinLength) return i;
            }
            return maxIndex;
        }

        /// <summary>
        /// PURE: the distance along the conic from the seam to the slice's sample
        /// <paramref name="index"/>, summed as <see cref="ResolveBridgeJoinIndex"/> does. NaN for a
        /// degenerate input. xUnit-testable.
        /// </summary>
        internal static double BridgeLengthToIndex(Vector3d[] slice, int index)
        {
            if (slice == null || index < 1 || index >= slice.Length) return double.NaN;
            double along = 0.0;
            for (int i = 1; i <= index; i++)
                along += (slice[i] - slice[i - 1]).magnitude;
            return along;
        }

        /// <summary>The line of a drawn bridge. Harness lanes read it (MAPBR-1, V49M).</summary>
        internal static string FormatSeamBridgeDrawn(
            string recordingId, int legIndex, string side, string source, double angleDeg, string bodyName,
            int join, double gapKm, double joinLengthKm, double seamTimeGapSeconds, double tangentKm,
            double curveDeviationKm, bool anchored, double seamTurnDeg, double joinAtKm, int halvings)
            => string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "Seam bridge drawn: rec={0} leg={1} side={2} src={3} angleDeg={4:F2} body={5} " +
                "shape=hermite join={6} gapKm={7:F1} joinLenKm={8:F1} joinAtKm={14:F1} halvings={15} seamDt={9:F1}s " +
                "tangentKm={10:F1} curveDevKm={11:F1} anchored={12} seamTurnDeg={13:F2}",
                recordingId, legIndex, side, source, angleDeg, bodyName ?? "?", join, gapKm, joinLengthKm,
                seamTimeGapSeconds, tangentKm, curveDeviationKm, anchored, seamTurnDeg, joinAtKm, halvings);

        /// <summary>The line of a bridge left out because no sample is near the wanted join length.</summary>
        internal static string FormatSeamBridgeNoNearJoin(
            string recordingId, int legIndex, string side, double joinAtKm, double joinLengthKm,
            int halvings, bool sampled)
            => string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "Seam bridge skipped (no join near the wanted length): rec={0} leg={1} side={2} " +
                "joinAtKm={3:F1} joinLenKm={4:F1} halvings={5} sampled={6}",
                recordingId, legIndex, side, joinAtKm, joinLengthKm, halvings, sampled);

        /// <summary>
        /// PURE: does the join at <paramref name="joinAt"/> along the conic keep to the wanted
        /// <paramref name="joinLength"/>? At most <see cref="BridgeJoinMaxOvershootFactor"/> times it: a
        /// bridge past that is a chord through empty space beside the orbit, drawn as a second line.
        /// Nearer than wanted is fine (the conic may be shorter). False for a non-finite input.
        /// xUnit-testable.
        /// </summary>
        internal static bool IsBridgeJoinWithinLength(double joinAt, double joinLength)
            => joinAt > 0.0 && joinLength > 0.0 && joinAt <= BridgeJoinMaxOvershootFactor * joinLength;

        /// <summary>
        /// PURE: trims a forward arc of <paramref name="len"/> samples to a join that lies BETWEEN two
        /// of its samples, <paramref name="samplesBeforeJoin"/> whole samples away from the seam
        /// (0 = before the arc's second sample). The arc's drawn end becomes the last sample on the
        /// seam's side of the join, and the answer true tells the caller to draw that vertex AT the
        /// join, so the arc meets the bridge with no hole and no second line. False when a head clip
        /// already starts the arc past the join (the clip stays, no vertex moves). xUnit-testable.
        /// </summary>
        internal static bool TrimArcToJoinPoint(bool atLegStart, int len, int samplesBeforeJoin,
            ref int drawStart, ref int drawEnd)
        {
            int k = Math.Min(Math.Max(samplesBeforeJoin, 0), BridgeMergeSampleCount);
            if (atLegStart)
            {
                int end = len - 1 - k;
                drawEnd = Math.Max(end, drawStart + 1);
                return drawEnd == end;
            }
            if (drawStart > k) return false;
            drawStart = k;
            return true;
        }

        /// <summary>
        /// PURE drawn direction of the conic at slice index <paramref name="index"/>, pointing away
        /// from the seam: the central difference of its neighbours (one-sided at the slice's last
        /// index). This is the direction the drawn conic polyline itself turns through there, so a
        /// curve entering along it continues the drawn line. xUnit-testable.
        /// </summary>
        internal static Vector3d ResolveSliceOnwardTangent(Vector3d[] slice, int maxIndex, int index)
        {
            if (slice == null || maxIndex < 1 || slice.Length <= maxIndex) return Vector3d.zero;
            int lo = System.Math.Max(index - 1, 0);
            int hi = System.Math.Min(index + 1, maxIndex);
            if (hi <= lo) return Vector3d.zero;
            return slice[hi] - slice[lo];
        }

        /// <summary>
        /// PURE smooth seam bridge: fills <paramref name="outPoints"/>[0..segments] with a cubic
        /// Hermite curve from <paramref name="start"/> (the leg's drawn end) to <paramref name="end"/>
        /// (the join point on the conic), leaving the start along <paramref name="startDir"/> (the
        /// leg's own direction, pointing out of the leg) and arriving along <paramref name="endDir"/>
        /// (the conic's onward direction at the join). Both tangents are scaled to the chord length
        /// (<paramref name="tangentScale"/>), the standard choice that keeps a near-circular blend
        /// close to a circular arc. A radial blend then sets each point's distance from the body
        /// centre to the cubic Hermite of the endpoint radii and their radial rates, which leaves the
        /// endpoints and both end tangents EXACTLY unchanged (the correction's derivative cancels at
        /// both ends) while keeping the curve from cutting inside the conic or bulging past it; a
        /// radius is never below <paramref name="floorRadius"/> (the body surface, lowered to the
        /// lower endpoint radius so the endpoints stay exact). Body-relative points, any one unit.
        /// False (no bridge) for a null or short buffer, non-finite or degenerate inputs, or a
        /// tangent pointing back across the chord (the curve would loop). xUnit-testable.
        /// </summary>
        internal static bool TryBuildSeamBridgeCurve(
            Vector3d start, Vector3d startDir, Vector3d end, Vector3d endDir,
            double floorRadius, int segments, Vector3d[] outPoints, out double tangentScale)
        {
            tangentScale = 0.0;
            if (outPoints == null || segments < 1 || outPoints.Length < segments + 1) return false;
            if (!IsFiniteVec(start) || !IsFiniteVec(end) || !IsFiniteVec(startDir) || !IsFiniteVec(endDir))
                return false;
            double r0 = start.magnitude, r1 = end.magnitude;
            if (r0 < 1e-9 || r1 < 1e-9) return false;
            Vector3d chord = end - start;
            double chordLen = chord.magnitude;
            double d0m = startDir.magnitude, d1m = endDir.magnitude;
            if (chordLen < 1e-9 || d0m < 1e-12 || d1m < 1e-12) return false;
            Vector3d d0 = startDir / d0m, d1 = endDir / d1m;
            Vector3d chordDir = chord / chordLen;
            if (Vector3d.Dot(d0, chordDir) <= 0.0 || Vector3d.Dot(d1, chordDir) <= 0.0) return false;

            tangentScale = chordLen;
            Vector3d m0 = d0 * chordLen, m1 = d1 * chordLen;
            Vector3d u0 = start / r0, u1 = end / r1;
            double dr0 = Vector3d.Dot(m0, u0), dr1 = Vector3d.Dot(m1, u1);
            double floor = double.IsNaN(floorRadius) || double.IsInfinity(floorRadius) || floorRadius < 0.0
                ? 0.0
                : System.Math.Min(floorRadius, System.Math.Min(r0, r1));

            outPoints[0] = start;
            outPoints[segments] = end;
            for (int i = 1; i < segments; i++)
            {
                double t = (double)i / segments;
                double t2 = t * t, t3 = t2 * t;
                double h00 = 2.0 * t3 - 3.0 * t2 + 1.0;
                double h10 = t3 - 2.0 * t2 + t;
                double h01 = -2.0 * t3 + 3.0 * t2;
                double h11 = t3 - t2;
                Vector3d p = start * h00 + m0 * h10 + end * h01 + m1 * h11;
                double pm = p.magnitude;
                if (!(pm > 1e-12)) return false;
                double radius = r0 * h00 + dr0 * h10 + r1 * h01 + dr1 * h11;
                if (radius < floor) radius = floor;
                outPoints[i] = p * (radius / pm);
            }
            return true;
        }

        /// <summary>
        /// PURE bridge-target selector: among the cached forward arcs of one recording, the index of
        /// the arc that CONTINUES the body-fixed head leg - same body, starting at/just after the
        /// leg's endUT (1 s shared-boundary tolerance) and within
        /// <paramref name="maxSeamGapSeconds"/> - choosing the earliest-starting candidate. -1 when
        /// none. xUnit-testable (operates on the cached arc metadata only).
        /// </summary>
        /// <summary>
        /// PURE diagnostic: max perpendicular deviation of the interior points from the straight chord
        /// (points[0] -> points[count-1]), in the points' own units. Quantifies a bridge's CURVATURE
        /// in the draw log (playtest-11 "the bridge looks straight" report): a genuinely straight
        /// bridge reads ~0, a healthy conic-tail bridge reads a substantial fraction of its length.
        /// xUnit-testable.
        /// </summary>
        internal static double MaxChordDeviation(Vector3d[] points, int count)
        {
            if (points == null || count < 3 || points.Length < count) return 0.0;
            Vector3d a = points[0];
            Vector3d ab = points[count - 1] - a;
            double abLen = ab.magnitude;
            if (abLen < 1e-9) return 0.0;
            Vector3d dir = ab / abLen;
            double max = 0.0;
            for (int i = 1; i < count - 1; i++)
            {
                Vector3d ap = points[i] - a;
                Vector3d perp = ap - dir * Vector3d.Dot(ap, dir);
                double d = perp.magnitude;
                if (d > max) max = d;
            }
            return max;
        }

        /// <summary>
        /// PURE adjacency rule (playtest-7 generalized bridges): is this conic the inertial NEIGHBOUR of
        /// a body-fixed leg at the given seam? <paramref name="atLegStart"/>=true tests the PREV side
        /// (the conic ENDS at/just before the leg's startUT, 1 s shared-boundary tolerance forward);
        /// false tests the NEXT side (the conic STARTS at/just after the leg's endUT). Same-body only;
        /// the seam UT gap is bounded by <paramref name="maxSeamGapSeconds"/>. The single load-bearing
        /// predicate behind the Driver's adjacent-conic search, so the tested rule IS the production
        /// rule. xUnit-testable.
        /// </summary>
        internal static bool IsBridgeAdjacentConic(
            string segBodyName, double segStartUT, double segEndUT,
            string legBodyName, double legSeamUT, bool atLegStart, double maxSeamGapSeconds)
        {
            if (string.IsNullOrEmpty(legBodyName)) return false;
            if (!string.Equals(segBodyName, legBodyName, StringComparison.Ordinal)) return false;
            return atLegStart
                ? segEndUT >= legSeamUT - maxSeamGapSeconds && segEndUT <= legSeamUT + 1.0
                : segStartUT >= legSeamUT - 1.0 && segStartUT <= legSeamUT + maxSeamGapSeconds;
        }

        /// <summary>
        /// One bridge-eligible leg's UT span + body, for the pure intervening-leg predicate. A flat
        /// projection of <c>BridgeLegCandidate</c> so the rule is xUnit-testable without the private
        /// Driver scratch type.
        /// </summary>
        internal struct BridgeLegSpan
        {
            public double startUT;
            public double endUT;
            public string bodyName;
        }

        /// <summary>
        /// PURE intervening-ascent-leg rule (launch-escape-seam render fix): once an adjacent conic has
        /// been chosen for a candidate leg's seam, is there ANOTHER body-fixed leg in the same chain run
        /// (same body) that CONTINUES from this leg's seam BEFORE the conic - i.e. the conic is NOT this
        /// leg's immediate next/prev segment? A launch records across two consecutive body-fixed legs
        /// (pad ascent -> continuation ascent) feeding one escape conic; the pad-ascent leg's end is
        /// adjacent to the conic only in UT, but the CONTINUATION leg sits between them, so the pad
        /// leg's bridge would shortcut over it. Only the leg IMMEDIATELY adjacent to the conic may bridge.
        ///
        /// <para>END side (<paramref name="atLegStart"/>=false): the conic STARTS at <paramref name="conicSeamUT"/>
        /// (its startUT); skip this bridge when another body-fixed leg STARTS at/after this leg's
        /// <paramref name="legSeamUT"/> (the leg-end, shared-boundary slack) and STRICTLY before the conic
        /// start. A launch's continuation leg starts exactly at the pad leg's end and ends before the
        /// conic, so its start lands in <c>[legEnd - tol, conicStart - tol)</c> - it intervenes. START side
        /// (true): the conic ENDS at <paramref name="conicSeamUT"/> (its endUT); skip when another body-fixed
        /// leg ENDS at/before this leg's start (shared slack) and strictly after the conic end - i.e. its end
        /// lands in <c>(conicEnd + tol, thisLegStart + tol]</c>.</para>
        ///
        /// <para>The candidate itself (<paramref name="selfIndex"/>) is excluded; only same-body legs
        /// count (a different body's leg cannot be a continuation across an SOI seam here). The boundary
        /// tolerance <paramref name="seamTolSeconds"/> mirrors the 1 s shared-seam slack so a leg whose
        /// start coincides with this leg's end (a true continuation handoff) still counts as intervening.
        /// xUnit-testable (no Unity ECalls).</para>
        /// </summary>
        internal static bool HasInterveningContinuationLeg(
            BridgeLegSpan[] legs, int selfIndex, string candBodyName,
            double legSeamUT, double conicSeamUT, bool atLegStart, double seamTolSeconds,
            out int interveningIndex, out double interveningSeamUT)
        {
            interveningIndex = -1;
            interveningSeamUT = double.NaN;
            if (legs == null || string.IsNullOrEmpty(candBodyName)) return false;
            for (int i = 0; i < legs.Length; i++)
            {
                if (i == selfIndex) continue;
                var other = legs[i];
                if (!string.Equals(other.bodyName, candBodyName, StringComparison.Ordinal)) continue;
                // The other leg's seam that attaches it to the chain at the conic-facing end: its START on
                // the end side (it continues forward from this leg's end toward the conic), its END on the
                // start side (it feeds backward from this leg's start toward the conic behind it).
                double otherSeam = atLegStart ? other.endUT : other.startUT;
                bool intervenes = atLegStart
                    // start side: another leg ENDS at/before this leg's start (shared slack) yet strictly
                    // after the conic that ends behind it - it sits between the conic and this leg.
                    ? otherSeam <= legSeamUT + seamTolSeconds && otherSeam > conicSeamUT + seamTolSeconds
                    // end side: another leg STARTS at/after this leg's end (shared slack) yet strictly
                    // before the conic that starts ahead of it - it sits between this leg and the conic.
                    : otherSeam >= legSeamUT - seamTolSeconds && otherSeam < conicSeamUT - seamTolSeconds;
                if (intervenes)
                {
                    interveningIndex = i;
                    interveningSeamUT = otherSeam;
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// PURE signed-gap rule (playtest-7, maintainer rule): a bridge fills a REAL trajectory gap -
        /// the previous element's drawn end sits BEHIND the next element's drawn start along the
        /// direction of travel. When the previous end has rotated PAST the next start (overshoot, the
        /// two lines already overlap), drawing a bridge would double back - skip it. The displacement
        /// from the previous end to the next start projected on the travel direction decides:
        /// positive = real gap (bridge), non-positive = overshoot/contact (no bridge). All three
        /// vectors are body-relative in the same frame; scale-invariant. xUnit-testable.
        /// </summary>
        internal static bool IsSeamGapAhead(
            Vector3d prevEndRel, Vector3d nextStartRel, Vector3d travelDir)
            => Vector3d.Dot(nextStartRel - prevEndRel, travelDir) > 0.0;

        /// <summary>
        /// PURE (todo MAP-SEAM-BRIDGE-HEAD-ON-LATER-PIECE): which chain-run member supplies the head
        /// leg's seam bridge candidate? <paramref name="memberHoldsHead"/>[i] is true when one of
        /// member i's legs holds the head. The run's driver (<paramref name="driverMember"/>) wins
        /// when it holds the head; else the first other member that does; -1 when none does (the
        /// icon rides a conic, so there is no head leg). xUnit-testable.
        /// </summary>
        internal static int ResolveHeadLegMember(int driverMember, IList<bool> memberHoldsHead)
        {
            if (memberHoldsHead == null) return -1;
            if (driverMember >= 0 && driverMember < memberHoldsHead.Count && memberHoldsHead[driverMember])
                return driverMember;
            for (int i = 0; i < memberHoldsHead.Count; i++)
                if (i != driverMember && memberHoldsHead[i]) return i;
            return -1;
        }

        /// <summary>
        /// PURE: is this conic outside the drawn part of the run, so no seam bridge may reach into it?
        /// The run draws from the icon forward and stops at the next orbit (owner ruling 2026-12-01):
        /// a conic the ghost has passed (its end at or behind the head) and a future orbit starting at
        /// or after the draw stop are not drawn, and a bridge into either would hang loose. The conic
        /// the ghost is on stays bridgeable. xUnit-testable.
        /// </summary>
        internal static bool IsBridgeConicOutsideDrawWindow(
            double segStartUT, double segEndUT, double headUT, double drawStopUT)
        {
            if (!double.IsNaN(headUT) && segEndUT <= headUT) return true;
            return !double.IsNaN(drawStopUT) && segStartUT >= drawStopUT;
        }

        /// <summary>
        /// PURE: is the leg's end sample on this side drawn (design-map-lines-by-section.md 3.6,
        /// step 6)? A seam bridge starts at the leg's first or last sample, so a leg the group
        /// clips (a closing burn drawn from its first burn start, a head leg drawn from the head
        /// or as its bracket pair, a leg cut at the stop) has no drawn end on a clipped side, and
        /// a bridge there would float. Read through <see cref="ResolveLegDrawWindow"/>, the range
        /// the leg draw itself narrows to. A leg with no clip draws whole.
        /// </summary>
        internal static bool IsBridgeLegSideDrawn(double[] recordedUTs, int pointCount, bool hasClip,
            double clipFromUT, double clipToUT, bool atLegStart)
        {
            if (!hasClip) return true;
            ResolveLegDrawWindow(recordedUTs, pointCount, clipFromUT, clipToUT, out int first, out int last);
            return atLegStart ? first == 0 : last == pointCount - 1;
        }
    }
}
