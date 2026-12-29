using System;
using System.Collections.Generic;
using System.Globalization;
using TwoBodyOrbit = Parsek.BallisticExtrapolator.TwoBodyOrbit;

namespace Parsek
{
    /// <summary>
    /// Playback-only conics over the holes of a recording: a span between two consecutive
    /// track sections that no section, orbital checkpoint or recorded orbit segment covers
    /// (todo REWATCH-COAST-THROUGH-BODY). Without one every playback surface falls back to the
    /// flat points across the hole and draws the straight Cartesian chord between its two ends,
    /// which for a hole longer than a fraction of an orbit passes through the body.
    ///
    /// <para>
    /// The conic is built from recorded data alone, in the STORED element frame of
    /// <see cref="TrajectoryMath.BoundaryFrame"/> (z = the polar axis, inertial longitude =
    /// body-fixed longitude + <c>rotationAngle(ut)</c>): the last two frames of the section
    /// before the hole are lifted to that frame and their velocity frame and yaw resolved by
    /// <see cref="OrbitReseed.TryComputeHistoricalTailPairInputs"/>; the state at the last
    /// frame seeds <see cref="TwoBodyOrbit.TryCreate"/>, written out by
    /// <see cref="BallisticExtrapolator.CreateSegmentStoredFrame"/> (no Zup angle, the
    /// mirror of <see cref="TwoBodyOrbit.TryCreateFromSegmentStoredFrame"/>), so the result
    /// is time-stable and may be cached. The conic is then checked against the first frames
    /// of the section after the hole, lifted the same way: a hole the vessel did not coast
    /// through (a burn, a dock, a load that moved it) leaves a residual and is declined.
    /// </para>
    ///
    /// <para>
    /// A bridge is NEVER stored: a segment in <c>Recording.OrbitSegments</c> or a section
    /// would be written to the sidecar (the sidecar writer promotes every top-level orbit
    /// segment into an OrbitalCheckpoint section). Readers ask the playback helper for the
    /// recorded list plus the bridges. Pure: no Unity or KSP call; bodies come through
    /// <see cref="BridgeBody"/>.
    /// </para>
    /// </summary>
    internal static class UnrecordedCoastBridge
    {
        internal const string LogTag = "CoastBridge";

        /// <summary>
        /// Shortest gap that is a hole: the coarsest recorder sample step, the same floor the
        /// analyzer's uncovered-span rule uses (<c>Inv2NoDoubleCover.UncoveredSpanToleranceSeconds</c>,
        /// pinned equal by a test). A gap at or below it is one sparse sample, and a chord over
        /// 8 s of a low orbit sags by a few tens of metres, far below anything visible.
        /// </summary>
        internal const double MinHoleSeconds = 8.0;

        /// <summary>
        /// Position residual floor at the far side of the hole. A coast propagated from a
        /// resolved recorded state lands within metres of the next frame (the Mun 9 hole,
        /// 3299 s: tens of metres); a burn or a load that moved the vessel misses by
        /// kilometres to megametres. 5 km keeps a margin of two orders above the coast
        /// residual and stays well below a visible jump at map scale.
        /// </summary>
        internal const double PositionResidualFloorMeters = 5000.0;

        /// <summary>Position residual as a fraction of the radius (2%), when above the floor.</summary>
        internal const double PositionResidualFraction = 0.02;

        /// <summary>
        /// Velocity residual at the far side. A coast's residual is a few cm/s; the smallest
        /// burn that matters for the drawn path changes the velocity by metres per second.
        /// </summary>
        internal const double VelocityResidualMetersPerSecond = 5.0;

        internal const string DeclineGapTooShort = "gap-too-short";
        internal const string DeclineNotAbsolute = "side-not-absolute";
        internal const string DeclineNotExo = "side-not-in-space";
        internal const string DeclineSingleFrame = "single-frame";
        internal const string DeclineNoNextFrame = "no-next-frame";
        internal const string DeclineBodyChange = "body-change";
        internal const string DeclineBodyUnavailable = "body-unavailable";
        internal const string DeclineOrbitSegmentInHole = "orbit-segment-in-hole";
        internal const string DeclineRelativeSectionInHole = "relative-section-in-hole";
        internal const string DeclineCheckpointInHole = "checkpoint-in-hole";
        internal const string DeclineSectionInHole = "section-in-hole";
        internal const string DeclineConicInvalid = "conic-invalid";
        internal const string DeclineNotElliptic = "not-elliptic";
        internal const string DeclinePeriapsisBelowSurface = "periapsis-below-surface";
        internal const string DeclineResidualTooLarge = "residual-too-large";
        internal const string DeclineNextPairUnresolved = "next-pair-unresolved";
        internal const string DeclineFramesEndEarly = "frames-end-before-the-recording";

        /// <summary>The body constants a bridge needs.</summary>
        internal struct BridgeBody
        {
            public TrajectoryMath.BoundaryFrame.BodyRotation Rotation;
            /// <summary>Stock <c>inverseRotThresholdAltitude</c>: the velocity-frame resolver's tie prior.</summary>
            public double InverseRotThresholdAltitude;
            /// <summary>Infinite for the sun; 0 when not known. Read for what a rival left in orbit alone.</summary>
            public double SphereOfInfluence;
            /// <summary>How high the air reaches, 0 for none. Read for a rival's ship in a pause of its recording alone.</summary>
            public double AtmosphereTop;
        }

        /// <summary>One hole's outcome.</summary>
        internal struct HoleResult
        {
            public int SectionIndex;      // the section before the hole
            public double StartUT;
            public double EndUT;
            public string BodyName;
            public bool Built;
            public string DeclineReason;
            public OrbitSegment Segment;
            public double PeriapsisAltitudeMeters;
            public double ApoapsisAltitudeMeters;
            public double ResidualMeters;
            public double ResidualMetersPerSecond;
        }

        /// <summary>
        /// Every hole of <paramref name="sections"/> (consecutive pairs whose gap is above
        /// <see cref="MinHoleSeconds"/>) with its outcome, in section order. Gaps at or below
        /// the floor are not holes and are not listed. <paramref name="covered"/> answers whether a
        /// section or a segment reaches into an open interval, for a caller that sorted them; without
        /// it every hole walks both lists.
        /// </summary>
        internal static List<HoleResult> Scan(
            List<TrackSection> sections,
            List<OrbitSegment> recordedSegments,
            Func<string, BridgeBody?> bodies,
            Func<double, double, bool> covered = null)
        {
            var results = new List<HoleResult>();
            if (sections == null || sections.Count < 2)
                return results;
            for (int i = 0; i + 1 < sections.Count; i++)
            {
                if (!IsHoleCandidate(sections, i))
                    continue;
                results.Add(EvaluateHole(sections, i, recordedSegments, bodies, covered));
            }
            return results;
        }

        /// <summary>True when the gap after section <paramref name="i"/> is above the hole floor.</summary>
        internal static bool IsHoleCandidate(List<TrackSection> sections, int i)
        {
            if (sections == null || i < 0 || i + 1 >= sections.Count)
                return false;
            double gap = sections[i + 1].startUT - sections[i].endUT;
            return IsFinite(gap) && gap > MinHoleSeconds;
        }

        /// <summary>
        /// The outcome for the gap between section <paramref name="i"/> and the next one,
        /// with a decline reason token when no bridge is built.
        /// </summary>
        internal static HoleResult EvaluateHole(
            List<TrackSection> sections,
            int i,
            List<OrbitSegment> recordedSegments,
            Func<string, BridgeBody?> bodies,
            Func<double, double, bool> covered = null)
        {
            var result = new HoleResult
            {
                SectionIndex = i,
                StartUT = double.NaN,
                EndUT = double.NaN,
                PeriapsisAltitudeMeters = double.NaN,
                ApoapsisAltitudeMeters = double.NaN,
                ResidualMeters = double.NaN,
                ResidualMetersPerSecond = double.NaN
            };
            if (sections == null || i < 0 || i + 1 >= sections.Count)
                return Decline(result, DeclineGapTooShort);

            TrackSection before = sections[i];
            TrackSection after = sections[i + 1];
            result.StartUT = before.endUT;
            result.EndUT = after.startUT;

            if (!IsHoleCandidate(sections, i))
                return Decline(result, DeclineGapTooShort);
            if (before.referenceFrame != ReferenceFrame.Absolute || after.referenceFrame != ReferenceFrame.Absolute)
                return Decline(result, DeclineNotAbsolute);
            if (!IsSpaceEnvironment(before.environment) || !IsSpaceEnvironment(after.environment))
                return Decline(result, DeclineNotExo);
            if (before.frames == null || before.frames.Count < 2)
                return Decline(result, DeclineSingleFrame);
            if (after.frames == null || after.frames.Count < 1)
                return Decline(result, DeclineNoNextFrame);

            TrajectoryPoint previous = before.frames[before.frames.Count - 2];
            TrajectoryPoint tail = before.frames[before.frames.Count - 1];
            TrajectoryPoint next = after.frames[0];
            result.BodyName = tail.bodyName;
            if (string.IsNullOrEmpty(tail.bodyName)
                || !string.Equals(previous.bodyName, tail.bodyName, StringComparison.Ordinal)
                || !string.Equals(next.bodyName, tail.bodyName, StringComparison.Ordinal))
                return Decline(result, DeclineBodyChange);

            string inHole = covered == null
                ? FindCoverInHole(sections, i, recordedSegments, result.StartUT, result.EndUT)
                : covered(result.StartUT, result.EndUT) ? DeclineSectionInHole : null;
            if (inHole != null)
                return Decline(result, inHole);

            BridgeBody? maybeBody = bodies != null ? bodies(tail.bodyName) : null;
            if (!maybeBody.HasValue || !TrajectoryMath.BoundaryFrame.IsUsable(maybeBody.Value.Rotation))
                return Decline(result, DeclineBodyUnavailable);
            BridgeBody body = maybeBody.Value;
            TrajectoryMath.BoundaryFrame.BodyRotation rot = body.Rotation;
            Func<double, double, double, Vector3d> surface = (lat, lon, alt) => SurfaceYup(lat, lon, alt, rot.Radius);

            if (!TryLiftPair(previous, tail, rot, body.InverseRotThresholdAltitude, surface,
                    out Vector3d tailPos, out Vector3d tailVel, out string pairReason))
                return Decline(result, pairReason);

            if (!TwoBodyOrbit.TryCreate(tailPos, tailVel, rot.GravParameter, tail.ut, out TwoBodyOrbit orbit))
                return Decline(result, DeclineConicInvalid);
            if (!orbit.IsElliptic)
                return Decline(result, DeclineNotElliptic);

            OrbitSegment segment = BallisticExtrapolator.CreateSegmentStoredFrame(
                orbit, tail.bodyName, result.StartUT, result.EndUT);
            if (!TrajectoryMath.HasUsableOrbitSegmentElements(segment)
                || !TwoBodyOrbit.TryCreateFromSegmentStoredFrame(segment, rot.GravParameter, out TwoBodyOrbit stored))
                return Decline(result, DeclineConicInvalid);

            result.PeriapsisAltitudeMeters = stored.PeriapsisRadius - rot.Radius;
            result.ApoapsisAltitudeMeters = stored.ApoapsisRadius - rot.Radius;
            if (!IsFinite(result.PeriapsisAltitudeMeters) || !IsFinite(result.ApoapsisAltitudeMeters))
                return Decline(result, DeclineConicInvalid);
            if (stored.PeriapsisRadius <= rot.Radius)
                return Decline(result, DeclinePeriapsisBelowSurface);

            // The far side: the pair at the start of the next section when it has two frames
            // (position and velocity checked at its second frame), else the one frame (position).
            TrajectoryPoint checkPoint;
            Vector3d checkPos;
            Vector3d checkVel = Vector3d.zero;
            bool checkVelocity = false;
            if (after.frames.Count >= 2)
            {
                TrajectoryPoint nextTail = after.frames[1];
                if (!string.Equals(nextTail.bodyName, tail.bodyName, StringComparison.Ordinal))
                    return Decline(result, DeclineBodyChange);
                if (!TryLiftPair(next, nextTail, rot, body.InverseRotThresholdAltitude, surface,
                        out checkPos, out checkVel, out string nextReason))
                    return Decline(result, DeclineNextPairUnresolved);
                checkPoint = nextTail;
                checkVelocity = true;
            }
            else
            {
                if (!TryLiftPosition(next, rot, surface, out checkPos))
                    return Decline(result, DeclineNoNextFrame);
                checkPoint = next;
            }

            stored.GetStateAtUT(checkPoint.ut, out Vector3d propagatedPos, out Vector3d propagatedVel);
            if (!IsFinite(propagatedPos) || !IsFinite(propagatedVel))
                return Decline(result, DeclineConicInvalid);
            result.ResidualMeters = (propagatedPos - checkPos).magnitude;
            result.ResidualMetersPerSecond = checkVelocity ? (propagatedVel - checkVel).magnitude : double.NaN;

            double radius = checkPos.magnitude;
            double positionTolerance = Math.Max(PositionResidualFloorMeters, PositionResidualFraction * radius);
            if (!IsFinite(result.ResidualMeters) || result.ResidualMeters > positionTolerance)
                return Decline(result, DeclineResidualTooLarge);
            if (checkVelocity
                && (!IsFinite(result.ResidualMetersPerSecond)
                    || result.ResidualMetersPerSecond > VelocityResidualMetersPerSecond))
                return Decline(result, DeclineResidualTooLarge);

            result.Built = true;
            result.Segment = segment;
            return result;
        }

        /// <summary>
        /// The stored-frame state (position, velocity; z = polar axis) at <paramref name="tail"/>
        /// from it and the sample before it, through
        /// <see cref="OrbitReseed.TryComputeHistoricalTailPairInputs"/>.
        /// </summary>
        internal static bool TryLiftPair(
            TrajectoryPoint previous,
            TrajectoryPoint tail,
            TrajectoryMath.BoundaryFrame.BodyRotation rot,
            double inverseRotThresholdAltitude,
            Func<double, double, double, Vector3d> surface,
            out Vector3d position,
            out Vector3d velocity,
            out string failureReason)
        {
            bool lifted = TryLiftPair(previous, tail, rot, inverseRotThresholdAltitude, surface,
                out OrbitReseed.HistoricalTailPairSeedInputs inputs, out failureReason);
            position = inputs.Inputs.PositionForUpdate;
            velocity = inputs.Inputs.VelocityForUpdate;
            return lifted;
        }

        /// <summary>
        /// The same lift with everything the resolver measured (the velocity frame, its yaw and
        /// residual), filled in on a refused pair too as far as it got.
        /// </summary>
        internal static bool TryLiftPair(
            TrajectoryPoint previous,
            TrajectoryPoint tail,
            TrajectoryMath.BoundaryFrame.BodyRotation rot,
            double inverseRotThresholdAltitude,
            Func<double, double, double, Vector3d> surface,
            out OrbitReseed.HistoricalTailPairSeedInputs inputs,
            out string failureReason)
        {
            inputs = default(OrbitReseed.HistoricalTailPairSeedInputs);
            failureReason = null;
            double period;
            double initialRotation;
            if (!TryLiftConstants(rot, out period, out initialRotation))
            {
                failureReason = DeclineBodyUnavailable;
                return false;
            }
            if (!OrbitReseed.TryComputeHistoricalTailPairInputs(
                    previous, tail, tail.ut, period, initialRotation,
                    rot.Rotates, inverseRotThresholdAltitude, surface,
                    out inputs))
            {
                failureReason = string.IsNullOrEmpty(inputs.FailureReason) ? DeclineConicInvalid : inputs.FailureReason;
                return false;
            }
            if (IsFinite(inputs.Inputs.PositionForUpdate) && IsFinite(inputs.Inputs.VelocityForUpdate))
                return true;
            failureReason = DeclineConicInvalid;
            return false;
        }

        /// <summary>The stored-frame position (z = polar axis) of one sample at its own UT.</summary>
        internal static bool TryLiftPosition(
            TrajectoryPoint point,
            TrajectoryMath.BoundaryFrame.BodyRotation rot,
            Func<double, double, double, Vector3d> surface,
            out Vector3d position)
        {
            position = Vector3d.zero;
            if (!TryLiftConstants(rot, out double period, out double initialRotation))
                return false;
            if (!OrbitReseed.TryLiftToHistoricalSurfacePosition(
                    point.latitude, point.longitude, point.altitude, point.ut,
                    period, initialRotation, surface,
                    out Vector3d yup, out _, out _))
                return false;
            position = yup.xzy;
            return IsFinite(position);
        }

        // OrbitReseed's lift reads rotationAngle as initialRotation + 360 ut / period. A body that
        // does not rotate has a fixed angle: an infinite period with that angle as the constant
        // term gives the same answer without a second lift path.
        private static bool TryLiftConstants(
            TrajectoryMath.BoundaryFrame.BodyRotation rot, out double period, out double initialRotation)
        {
            if (rot.Rotates)
            {
                period = rot.RotationPeriod;
                initialRotation = rot.InitialRotationDeg;
            }
            else
            {
                period = double.MaxValue;
                initialRotation = rot.FixedRotationAngleDeg;
            }
            return IsFinite(period) && Math.Abs(period) > double.Epsilon && IsFinite(initialRotation);
        }

        /// <summary>
        /// Stock <c>CelestialBody.GetRelSurfacePosition</c> on a sphere: body-relative Y-up
        /// axes, longitude in the XZ plane. Its <c>.xzy</c> is
        /// <see cref="TrajectoryMath.BoundaryFrame.BodyFixedCartesian"/>.
        /// </summary>
        internal static Vector3d SurfaceYup(double latDeg, double lonDeg, double altM, double radius)
        {
            double r = radius + altM;
            double lat = latDeg * (Math.PI / 180.0);
            double lon = lonDeg * (Math.PI / 180.0);
            return new Vector3d(r * Math.Cos(lat) * Math.Cos(lon), r * Math.Sin(lat), r * Math.Cos(lat) * Math.Sin(lon));
        }

        /// <summary>
        /// The conic a recording's vessel is on at its last recorded frames, for an end that
        /// stores no orbit (a short physics-only piece: neither an orbit segment nor a terminal
        /// orbit). Same lift and stored element frame as a bridge, with no far side to check.
        /// The last section must be in space and reach <paramref name="endUT"/>; a Relative
        /// section is read through its body-fixed shadow. Whether the conic clears the body is
        /// the caller's question.
        /// </summary>
        internal static bool TryBuildEndConic(
            List<TrackSection> sections, double endUT, Func<string, BridgeBody?> bodies,
            out OrbitSegment segment, out string reason)
        {
            segment = default(OrbitSegment);
            reason = null;
            if (sections == null || sections.Count == 0)
            {
                reason = DeclineSingleFrame;
                return false;
            }
            TrackSection last = sections[sections.Count - 1];
            if (!IsSpaceEnvironment(last.environment))
            {
                reason = DeclineNotExo;
                return false;
            }
            List<TrajectoryPoint> frames = last.referenceFrame == ReferenceFrame.Absolute ? last.frames
                : last.referenceFrame == ReferenceFrame.Relative ? last.bodyFixedFrames
                : null;
            if (frames == null || frames.Count < 2)
            {
                reason = DeclineSingleFrame;
                return false;
            }
            TrajectoryPoint previous = frames[frames.Count - 2];
            TrajectoryPoint tail = frames[frames.Count - 1];
            if (!(Math.Abs(endUT - tail.ut) <= MinHoleSeconds))
            {
                reason = DeclineFramesEndEarly;
                return false;
            }
            if (string.IsNullOrEmpty(tail.bodyName)
                || !string.Equals(previous.bodyName, tail.bodyName, StringComparison.Ordinal))
            {
                reason = DeclineBodyChange;
                return false;
            }
            BridgeBody? maybeBody = bodies != null ? bodies(tail.bodyName) : null;
            if (!maybeBody.HasValue || !TrajectoryMath.BoundaryFrame.IsUsable(maybeBody.Value.Rotation))
            {
                reason = DeclineBodyUnavailable;
                return false;
            }
            TrajectoryMath.BoundaryFrame.BodyRotation rot = maybeBody.Value.Rotation;
            if (!TryLiftPair(previous, tail, rot, maybeBody.Value.InverseRotThresholdAltitude,
                    (lat, lon, alt) => SurfaceYup(lat, lon, alt, rot.Radius),
                    out Vector3d pos, out Vector3d vel, out reason))
            {
                reason = reason ?? DeclineConicInvalid;
                return false;
            }
            if (!TwoBodyOrbit.TryCreate(pos, vel, rot.GravParameter, tail.ut, out TwoBodyOrbit orbit))
            {
                reason = DeclineConicInvalid;
                return false;
            }
            segment = BallisticExtrapolator.CreateSegmentStoredFrame(orbit, tail.bodyName, endUT, endUT);
            if (!TrajectoryMath.HasUsableOrbitSegmentElements(segment))
            {
                segment = default(OrbitSegment);
                reason = DeclineConicInvalid;
                return false;
            }
            return true;
        }

        internal static bool IsSpaceEnvironment(SegmentEnvironment environment)
        {
            return environment == SegmentEnvironment.ExoBallistic
                || environment == SegmentEnvironment.ExoPropulsive;
        }

        // Anything recorded inside the hole owns it: a section other than the two sides, or a
        // recorded orbit segment, overlapping the open interval (startUT, endUT).
        private static string FindCoverInHole(
            List<TrackSection> sections, int i, List<OrbitSegment> recordedSegments, double startUT, double endUT)
        {
            for (int k = 0; k < sections.Count; k++)
            {
                if (k == i || k == i + 1)
                    continue;
                TrackSection s = sections[k];
                if (!(s.startUT < endUT && s.endUT > startUT))
                    continue;
                if (s.referenceFrame == ReferenceFrame.Relative)
                    return DeclineRelativeSectionInHole;
                if (s.referenceFrame == ReferenceFrame.OrbitalCheckpoint)
                    return DeclineCheckpointInHole;
                return DeclineSectionInHole;
            }
            if (recordedSegments != null)
            {
                for (int k = 0; k < recordedSegments.Count; k++)
                {
                    OrbitSegment seg = recordedSegments[k];
                    if (seg.startUT < endUT && seg.endUT > startUT)
                        return DeclineOrbitSegmentInHole;
                }
            }
            return null;
        }

        private static HoleResult Decline(HoleResult result, string reason)
        {
            result.Built = false;
            result.DeclineReason = reason;
            return result;
        }

        /// <summary>
        /// Pure: the playback list, the recorded segments plus the bridges sorted by start UT.
        /// Returns <paramref name="recorded"/> itself (same reference) when there is no bridge.
        /// </summary>
        internal static List<OrbitSegment> MergeForPlayback(List<OrbitSegment> recorded, List<OrbitSegment> bridges)
        {
            if (bridges == null || bridges.Count == 0)
                return recorded;
            int recordedCount = recorded != null ? recorded.Count : 0;
            var merged = new List<OrbitSegment>(recordedCount + bridges.Count);
            if (recorded != null)
                merged.AddRange(recorded);
            merged.AddRange(bridges);
            // Stable by start UT: recorded entries keep their relative order.
            var keyed = new List<KeyValuePair<int, OrbitSegment>>(merged.Count);
            for (int k = 0; k < merged.Count; k++)
                keyed.Add(new KeyValuePair<int, OrbitSegment>(k, merged[k]));
            keyed.Sort((a, b) =>
            {
                int c = a.Value.startUT.CompareTo(b.Value.startUT);
                return c != 0 ? c : a.Key.CompareTo(b.Key);
            });
            for (int k = 0; k < keyed.Count; k++)
                merged[k] = keyed[k].Value;
            return merged;
        }

        /// <summary>
        /// Pure: the cache key over what a bridge reads. Holes sit between sections, so the
        /// last section contributes only its start, frame and kind (frames appended to a live
        /// recording's open section do not move a hole); every earlier section contributes its
        /// span, kind and frame count; the recorded segment list its identity span set.
        /// </summary>
        internal static long ComputeKey(List<TrackSection> sections, List<OrbitSegment> recordedSegments)
        {
            unchecked
            {
                long hash = 1469598103934665603L;
                int count = sections != null ? sections.Count : 0;
                hash = (hash ^ count) * 1099511628211L;
                for (int k = 0; k < count; k++)
                {
                    TrackSection s = sections[k];
                    hash = (hash ^ BitConverter.DoubleToInt64Bits(s.startUT)) * 1099511628211L;
                    hash = (hash ^ (long)s.referenceFrame) * 1099511628211L;
                    hash = (hash ^ (long)s.environment) * 1099511628211L;
                    if (k < count - 1)
                    {
                        hash = (hash ^ BitConverter.DoubleToInt64Bits(s.endUT)) * 1099511628211L;
                        hash = (hash ^ (s.frames != null ? s.frames.Count : -1)) * 1099511628211L;
                    }
                    else
                    {
                        hash = (hash ^ (s.frames != null && s.frames.Count > 0
                            ? BitConverter.DoubleToInt64Bits(s.frames[0].ut) : -1L)) * 1099511628211L;
                    }
                }
                int segCount = recordedSegments != null ? recordedSegments.Count : 0;
                hash = (hash ^ (0x5EL << 32 | (uint)segCount)) * 1099511628211L;
                for (int k = 0; k < segCount; k++)
                {
                    hash = (hash ^ BitConverter.DoubleToInt64Bits(recordedSegments[k].startUT)) * 1099511628211L;
                    hash = (hash ^ BitConverter.DoubleToInt64Bits(recordedSegments[k].endUT)) * 1099511628211L;
                }
                return hash;
            }
        }

        /// <summary>The Info line of a built bridge.</summary>
        internal static string FormatBuiltLine(string recordingId, HoleResult r)
        {
            return string.Format(CultureInfo.InvariantCulture,
                "Bridge built rec={0} body={1} gap=[{2:F2},{3:F2}] gapS={4:F1} periapsisAltM={5:F0} apoapsisAltM={6:F0} residualM={7:F0} residualMps={8:F2}",
                recordingId ?? "(null)", r.BodyName ?? "(null)", r.StartUT, r.EndUT, r.EndUT - r.StartUT,
                r.PeriapsisAltitudeMeters, r.ApoapsisAltitudeMeters, r.ResidualMeters, r.ResidualMetersPerSecond);
        }

        /// <summary>The Info line of a declined hole.</summary>
        internal static string FormatDeclinedLine(string recordingId, HoleResult r)
        {
            return string.Format(CultureInfo.InvariantCulture,
                "Bridge declined rec={0} gap=[{1:F2},{2:F2}] reason={3}",
                recordingId ?? "(null)", r.StartUT, r.EndUT, r.DeclineReason ?? "(none)");
        }

        /// <summary>The flight placement line (rate-limited by the caller).</summary>
        internal static string FormatFlightGhostLine(string recordingId, double ut, double altitudeMeters)
        {
            return string.Format(CultureInfo.InvariantCulture,
                "Flight ghost on bridge rec={0} ut={1:F1} altM={2:F0}",
                recordingId ?? "(null)", ut, altitudeMeters);
        }

        /// <summary>The map use line (rate-limited by the caller).</summary>
        internal static string FormatMapUseLine(string recordingId, string site)
        {
            return string.Format(CultureInfo.InvariantCulture,
                "Map uses bridge rec={0} site={1}", recordingId ?? "(null)", site ?? "(none)");
        }

        private static bool IsFinite(double v) => !(double.IsNaN(v) || double.IsInfinity(v));

        private static bool IsFinite(Vector3d v) => IsFinite(v.x) && IsFinite(v.y) && IsFinite(v.z);
    }

    /// <summary>
    /// The per-recording bridge cache (never persisted; held in a non-serialized field of the
    /// recording). <see cref="Key"/> is <see cref="UnrecordedCoastBridge.ComputeKey"/> over the
    /// content it was built from; <see cref="LoggedHoles"/> carries across rebuilds so a hole's
    /// outcome is logged once, not once per rebuild.
    /// </summary>
    internal sealed class UnrecordedCoastBridgeCache
    {
        internal long Key;
        internal List<TrackSection> SectionsRef;
        internal List<OrbitSegment> RecordedRef;
        internal List<OrbitSegment> Bridges;
        internal List<OrbitSegment> Playback;
        /// <summary>False when a body did not resolve: the next read scans again.</summary>
        internal bool Complete;
        internal HashSet<string> LoggedHoles = new HashSet<string>(StringComparer.Ordinal);
    }
}
