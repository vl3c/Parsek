using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek.Display
{
    // The head publish (map icons plan step 5): the decide pass computes where on its drawn line
    // each ghost is, before stock reads the icon in OrbitRendererBase.LateUpdate. The draw itself
    // runs later, in Camera.onPreCull; this applies the draw's own transform to the two bracket
    // samples only, in doubles and body-relative (ScaledSpace moves scaled objects in its own
    // LateUpdate, so a scaled or world position taken here would not be the one drawn).
    internal static partial class GhostTrajectoryPolylineRenderer
    {
        /// <summary>The counts of one <c>Polyline heads published:</c> line, passed by value so a
        /// frame the rate limit suppresses builds no string.</summary>
        internal struct HeadPublishLogState
        {
            public int Frame;
            public int OnLeg;
            public int Anchored;
            public int NoLeg;
            public int NoSampleUTs;
        }

        private static readonly Func<HeadPublishLogState, string> HeadPublishFormatter = FormatHeadPublishLine;

        private static readonly string HeadPublishLogKey =
            ParsekLog.ComposeKey("GhostMap", "polyline.head.publish");

        /// <summary>The frame summary of the head publish. Pure.</summary>
        internal static string FormatHeadPublishLine(HeadPublishLogState s)
            => string.Format(CultureInfo.InvariantCulture,
                "Polyline heads published: frame={0} onLeg={1} anchored={2} noLeg={3} noSampleUTs={4}",
                s.Frame, s.OnLeg, s.Anchored, s.NoLeg, s.NoSampleUTs);

        /// <summary>
        /// Which enqueued leg draws publish a head: the primary head-gated leg (not a forward leg,
        /// and clipped at the head). A deorbit-tail leg (gated on the stitcher's re-anchored head,
        /// drawn whole) and the boundary-overlap secondary leg are never clipped at the head, so
        /// neither publishes. Pure.
        /// </summary>
        internal static bool IsPublishedHeadDraw(bool forward, bool headClipped) => !forward && headClipped;

        /// <summary>
        /// Is the ship still on the leg drawn for it? In the gap after a burn the leg just flown stays drawn
        /// (<see cref="FindGapLeg"/>) while the ship flies on, for hours before some orbits: its end is no place for the
        /// icon, which then stands where the recording has the ship. Pure.
        /// </summary>
        internal static bool IsHeadOnLeg(double headUT, double legEndUT) => headUT <= legEndUT;

        /// <summary>
        /// The head the decide pass published for <paramref name="recordingId"/> on
        /// <paramref name="frame"/>. Only an entry from that same frame is handed out
        /// (<see cref="PolylineHeadMath.ReadPublishedHead"/>): the body's spin, the world axes and
        /// the floating origin all move between frames. <see cref="PolylineHeadRead.NotPublished"/>
        /// when the Driver does not exist or published nothing for the recording.
        /// </summary>
        internal static PolylineHeadRead TryGetPublishedHead(
            string recordingId, int frame, out PolylineHeadPoint head)
        {
            head = default(PolylineHeadPoint);
            Driver driver = Driver.Instance;
            if (ReferenceEquals(driver, null) || string.IsNullOrEmpty(recordingId))
                return PolylineHeadRead.NotPublished;
            bool found = driver.TryGetPublishedHeadEntry(recordingId, out PolylineHeadPoint entry);
            return PolylineHeadMath.ReadPublishedHead(found, entry, frame, out head);
        }

        /// <summary>
        /// The head of one drawn leg on this frame: the drawn bracket pair around
        /// <paramref name="headUT"/> (inside the drawn range the clip leaves), each sample
        /// transformed as <see cref="TryDrawLeg"/> transforms it (the live body-fixed capture, or
        /// the conic anchor's inertial re-capture and slerped rotation when
        /// <see cref="TryAnchorLegToConicSeam"/> accepts the leg), then the chord between them.
        /// Body-relative, in doubles. <paramref name="conicBefore"/> / <paramref name="conicAfter"/>
        /// are the caller's reused orbits (the anchor's seam conics, re-set each call).
        /// </summary>
        internal static PolylineHeadPoint ComputeLegHead(
            Recording rec, LegPolyline leg, int legIndex, CelestialBody body, double headUT,
            double drawFromUT, double drawToUT, int frame, ref Orbit conicBefore, ref Orbit conicAfter,
            BodyFixedTurn turnBackSeconds = default(BodyFixedTurn), LoopTurnBack turnBack = default(LoopTurnBack),
            List<OrbitSegment> anchorSegments = null, double inSpaceHeadUT = double.NaN, double flownHeadUT = double.NaN)
        {
            var head = new PolylineHeadPoint
            {
                State = PolylineHeadState.NoSampleUTs,
                Frame = frame,
                HeadUT = headUT,
                LegIndex = legIndex,
                BracketIndex = -1,
                BodyName = leg.bodyName,
                Body = body,
            };
            int m = leg.PointCount;
            ResolveLegDrawWindow(leg.recordedUTs, m, drawFromUT, drawToUT, out int drawStart, out int drawEnd);
            if (!PolylineHeadMath.TryResolveDrawnHeadBracket(
                    leg.recordedUTs, m, headUT, drawStart, drawEnd, out int idx, out double frac, out _))
                return head;
            head.DrawStart = drawStart;
            head.DrawEnd = drawEnd;
            head.BracketIndex = idx;
            head.BracketFraction = frac;

            Vector3d bodyPos = body.position;
            if (TryComputeAnchoredHead(rec, leg, body, bodyPos, idx, frac,
                    ref conicBefore, ref conicAfter, out Vector3d anchored, turnBack, anchorSegments,
                    turnBackSeconds, flownHeadUT))
            {
                head.Anchored = true;
                head.BodyRelative = anchored;
            }
            else
            {
                head.BodyRelative = PolylineHeadMath.LerpHead(
                    LiveBodyRelative(body, bodyPos, leg, idx, turnBackSeconds, turnBack, inSpaceHeadUT),
                    LiveBodyRelative(body, bodyPos, leg, idx + 1, turnBackSeconds, turnBack, inSpaceHeadUT),
                    frac);
            }
            head.State = PolylineHeadState.OnLeg;
            return head;
        }

        /// <summary>
        /// The conic anchor's head, or false when the draw would leave the leg body-fixed: no
        /// conic on both sides (<see cref="FindBracketingOrbitSegments"/>), a seam conic that
        /// cannot be evaluated, or radii the anchor's guard rejects
        /// (<see cref="PolylineHeadMath.AnchorAcceptsRadii"/>). The decision reads the same inputs
        /// <see cref="TryAnchorLegToConicSeam"/> reads, so the two agree on every leg.
        /// </summary>
        private static bool TryComputeAnchoredHead(
            Recording rec, LegPolyline leg, CelestialBody body, Vector3d bodyPos, int idx, double frac,
            ref Orbit conicBefore, ref Orbit conicAfter, out Vector3d head,
            LoopTurnBack turnBack = default(LoopTurnBack),
            List<OrbitSegment> anchorSegments = null,
            BodyFixedTurn turnBackSeconds = default(BodyFixedTurn), double flownHeadUT = double.NaN)
        {
            head = Vector3d.zero;
            int m = leg.PointCount;
            if (rec == null || m < 2)
                return false;
            // The same list the draw's anchor brackets with (TryAnchorLegToConicSeam).
            List<OrbitSegment> segs = anchorSegments ?? rec.OrbitSegments;
            FindBracketingOrbitSegments(
                segs, leg.bodyName, leg.startUT, leg.endUT, out int beforeIdx, out int afterIdx);
            if (beforeIdx < 0 || afterIdx < 0)
                return false;
            LoopTurnBack flown = turnBack;
            bool afterAlone = turnBack.LeavesTheOrbitBefore(leg.startUT, segs[beforeIdx].startUT);
            turnBack = turnBack.ForSeamsOf(leg.startUT, segs[beforeIdx].startUT);
            OrbitSegment drawnBefore = AnchorSeamSegment(rec, segs, beforeIdx, body, turnBack, "head-publish");
            OrbitSegment drawnAfter = AnchorSeamSegment(rec, segs, afterIdx, body, turnBack, "head-publish");
            if (!TryConicBodyRelativeAtUT(drawnBefore, body, bodyPos, leg.startUT, ref conicBefore, out Vector3d seamStart)
                || !TryConicBodyRelativeAtUT(drawnAfter, body, bodyPos, leg.endUT, ref conicAfter, out Vector3d seamEnd))
                return false;

            double liveUT = Planetarium.GetUniversalTime();
            double rotationPeriod = body.rotationPeriod;
            double poleTurn = afterAlone
                ? LegPoleTurnDegrees(rec, anchorSegments, segs[afterIdx], drawnAfter)
                : LegPoleTurnDegrees(rec, anchorSegments, segs[beforeIdx], drawnBefore);
            Vector3d first = InertialBodyRelative(body, bodyPos, leg, 0, liveUT, rotationPeriod, turnBack, poleTurn);
            Vector3d last = InertialBodyRelative(body, bodyPos, leg, m - 1, liveUT, rotationPeriod, turnBack, poleTurn);
            if (!PolylineHeadMath.AnchorAcceptsRadii(first.magnitude, last.magnitude,
                    seamStart.magnitude, seamEnd.magnitude, ScaledSpace.InverseScaleFactor))
                return false;

            if (!double.IsNaN(flownHeadUT)) // the ship's own leg in a loop, as TryAnchorLegToConicSeam draws it
            {
                head = PolylineHeadMath.LerpHead(
                    LiveBodyRelative(body, bodyPos, leg, idx, turnBackSeconds, flown, flownHeadUT),
                    LiveBodyRelative(body, bodyPos, leg, idx + 1, turnBackSeconds, flown, flownHeadUT), frac);
                return IsFiniteVec(head);
            }

            HeadRotation rotEnd = PolylineHeadMath.FromToRotation(last, seamEnd);
            HeadRotation rotStart = afterAlone ? rotEnd : PolylineHeadMath.FromToRotation(first, seamStart);
            Vector3d a = idx == 0 ? first : InertialBodyRelative(body, bodyPos, leg, idx, liveUT, rotationPeriod, turnBack, poleTurn);
            Vector3d b = idx + 1 == m - 1
                ? last
                : InertialBodyRelative(body, bodyPos, leg, idx + 1, liveUT, rotationPeriod, turnBack, poleTurn);
            double fa = PolylineHeadMath.AnchorSlerpFraction(leg.recordedUTs, m, idx, leg.startUT, leg.endUT);
            double fb = PolylineHeadMath.AnchorSlerpFraction(leg.recordedUTs, m, idx + 1, leg.startUT, leg.endUT);
            head = PolylineHeadMath.AnchoredHead(a, fa, b, fb, rotStart, rotEnd, frac);
            return IsFiniteVec(head);
        }

        /// <summary>Sample <paramref name="i"/> as the draw's live capture places it, minus the
        /// body centre (the live spin, or the sample's own for a leg drawn in space, as
        /// <see cref="TryDrawLeg"/>).</summary>
        private static Vector3d LiveBodyRelative(
            CelestialBody body, Vector3d bodyPos, LegPolyline leg, int i, BodyFixedTurn turnBackSeconds,
            LoopTurnBack turnBack, double inSpaceHeadUT)
            => LegDrawPosition(leg, i, turnBackSeconds, turnBack,
                LegPointSpinSeconds(leg, i, 0.0, inSpaceHeadUT), body) - bodyPos;

        /// <summary>Sample <paramref name="i"/> on its own recorded rotation basis, minus the body
        /// centre: the conic anchor's inertial re-capture (<see cref="TryAnchorLegToConicSeam"/>).</summary>
        private static Vector3d InertialBodyRelative(
            CelestialBody body, Vector3d bodyPos, LegPolyline leg, int i, double liveUT, double rotationPeriod,
            LoopTurnBack turnBack, double poleTurnDegrees)
        {
            int m = leg.PointCount;
            double basisUT = ResolveAnchoredPointBasisUT(leg.recordedUTs, i, m, leg.startUT);
            LegAnchorPlace(leg, i, basisUT, turnBack, poleTurnDegrees, out double lat, out double lon);
            double lonAtBasis = BodyFixedLongitudeAtUT(lon, basisUT, liveUT, rotationPeriod);
            return body.GetWorldSurfacePosition(lat, lonAtBasis, leg.alts[i]) - bodyPos;
        }

        /// <summary>
        /// <see cref="TryConicWorldAtUT"/> minus the body centre, with a reused orbit: the same
        /// elements and the same <c>getPositionAtUT</c> (the eight-argument constructor is
        /// <c>SetOrbit</c>), so the publish allocates no orbit per frame.
        /// </summary>
        private static bool TryConicBodyRelativeAtUT(
            OrbitSegment seg, CelestialBody body, Vector3d bodyPos, double ut, ref Orbit orbit,
            out Vector3d rel)
        {
            rel = Vector3d.zero;
            try
            {
                if (orbit == null)
                    orbit = new Orbit();
                orbit.SetOrbit(seg.inclination, seg.eccentricity, seg.semiMajorAxis,
                    seg.longitudeOfAscendingNode, seg.argumentOfPeriapsis, seg.meanAnomalyAtEpoch,
                    seg.epoch, body);
                Vector3d world = orbit.getPositionAtUT(ut);
                if (!IsFiniteVec(world))
                    return false;
                rel = world - bodyPos;
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        internal sealed partial class Driver
        {
            // The heads this frame's decide pass published, by recording id. Cleared at the top of
            // every LateUpdate (before any early return) and on a scene or save change; refilled by
            // PublishPolylineHeads only. Entries carry their frame, and the reader refuses any other.
            private readonly Dictionary<string, PolylineHeadPoint> publishedHeads =
                new Dictionary<string, PolylineHeadPoint>(StringComparer.Ordinal);

            // The conic anchor's two seam orbits, reused by every anchored head.
            private Orbit headConicBefore;
            private Orbit headConicAfter;

            internal bool TryGetPublishedHeadEntry(string recordingId, out PolylineHeadPoint entry)
                => publishedHeads.TryGetValue(recordingId, out entry);

            private void ClearPublishedHeads() => publishedHeads.Clear();

            /// <summary>
            /// Publishes this frame's heads, after the head-leg clips are applied and before the
            /// draw handoff is stamped: per recording, the first primary head leg enqueued (the
            /// leg the marker ride reads, at the walk's head UT and with the clip the draw will
            /// use), and a <see cref="PolylineHeadState.NoLeg"/> entry per leg-less recording the
            /// forward pass took. A recording with neither has no entry.
            /// </summary>
            private void PublishPolylineHeads(int drawFrame)
            {
                var log = new HeadPublishLogState { Frame = drawFrame };
                for (int i = 0; i < pendingDraws.Count; i++)
                {
                    PendingLegDraw p = pendingDraws[i];
                    if (!IsPublishedHeadDraw(p.forward, p.clipHead) || p.recordingId == null || p.body == null
                        || publishedHeads.ContainsKey(p.recordingId))
                        continue;
                    if (!polylineCache.TryGetValue(p.recordingId, out LegPolylineSet set) || set.legs == null
                        || p.legIndex < 0 || p.legIndex >= set.legs.Length
                        || !IsHeadOnLeg(p.clipHeadUT, set.legs[p.legIndex].endUT))
                        continue;
                    PolylineHeadPoint head = ComputeLegHead(
                        p.rec, set.legs[p.legIndex], p.legIndex, p.body, p.clipHeadUT,
                        p.hasClip ? p.clipFromUT : double.NaN, p.hasClip ? p.clipToUT : double.NaN,
                        drawFrame, ref headConicBefore, ref headConicAfter,
                        p.turnBackSeconds, p.turnBack, p.anchorSegments,
                        p.inSpace ? p.inSpaceHeadUT : double.NaN, p.asFlown ? p.clipHeadUT : double.NaN);
                    publishedHeads[p.recordingId] = head;
                    if (head.State == PolylineHeadState.OnLeg)
                    {
                        log.OnLeg++;
                        if (head.Anchored) log.Anchored++;
                    }
                    else
                    {
                        log.NoSampleUTs++;
                    }
                }
                for (int i = 0; i < leglessRunScratch.Count; i++)
                {
                    LeglessRunCandidate c = leglessRunScratch[i];
                    string id = c.Rec != null ? c.Rec.RecordingId : null;
                    if (id == null || publishedHeads.ContainsKey(id))
                        continue;
                    publishedHeads[id] = new PolylineHeadPoint
                    {
                        State = PolylineHeadState.NoLeg,
                        Frame = drawFrame,
                        HeadUT = c.HeadUT,
                        LegIndex = -1,
                        BracketIndex = -1,
                    };
                    log.NoLeg++;
                }
                ParsekLog.VerboseRateLimitedComposed(DriverTag, HeadPublishLogKey, log, HeadPublishFormatter,
                    RenderRunLogIntervalSeconds);
            }
        }
    }
}
