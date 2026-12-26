using System;
using System.Collections.Generic;
using static Parsek.BallisticExtrapolator;

namespace Parsek
{
    /// <summary>
    /// The orbit a recording really ends on, read from what was flown. The stored terminal orbit (and
    /// the stored endpoint body) of a piece that was committed with a predicted ending and flown on
    /// later still name the end of that prediction, which the link dropped
    /// (<see cref="SplitRuleV4.DropPredictedPartAtLink"/> keeps the terminal fields as commit
    /// evidence): an orbit the vessel would only have reached long after the piece ends, often round
    /// another body. Everything that places a vessel at or after the end of such a piece reads this
    /// instead: the coast and the watch camera, the map icon and the CommNet node
    /// (todo CHAIN-PAUSE-COAST-ON-A-DROPPED-PREDICTION). Pure over the recording, nothing is stored.
    /// </summary>
    internal static class RecordedEndOrbit
    {
        /// <summary>A capture this long after the end still is the end (the last sample came a frame earlier).</summary>
        internal const double CaptureToleranceSeconds = 1.0;

        /// <summary>A same-body terminal orbit may be dated this long after the end: a capture at the commit
        /// comes after the last sample of a slow sampler.</summary>
        internal const double SameBodyCaptureToleranceSeconds = 60.0;

        /// <summary>A segment that ends this close to the recording's end is the one it ends in.</summary>
        internal const double SegmentReachesEndSeconds = 0.05;

        /// <summary>How far a stored orbit may pass from the last recorded frames, and how much its speed
        /// may differ, to be taken for the same orbit. A stored orbit is exact, one built from two frames is
        /// not, so the stored one is preferred within this.</summary>
        internal const double SameOrbitMaxMeters = 1000.0;
        internal const double SameOrbitMaxMetersPerSecond = 2.0;

        /// <summary>How much faster or slower a stored orbit may be than the last recorded frame. A difference in
        /// speed grows with the time that passes, about three metres a second for each metre a second: the push of a
        /// probe let go changed a stage's speed by 0.12 m/s and put it 36 km off after a pause of three days
        /// (todo STAGE-COASTS-ON-ITS-ORBIT-FROM-BEFORE-THE-PROBE-LEFT). The recorded speed is good to 0.001 m/s over
        /// every fixture and that mission; its direction, found from two frames, is not, and does not add up.</summary>
        internal const double SameOrbitMaxSpeedDifference = 0.005;

        /// <summary>The same as a share of the speed: a recorded velocity is kept in single precision.</summary>
        internal const double SameOrbitMaxSpeedShare = 5e-7;

        internal const string SourceSegment = "recorded-end-segment";
        internal const string SourceLastSegment = "recorded-last-segment";
        internal const string SourceFrames = "recorded-end-frames";
        internal const string SourceTerminal = "terminal-orbit-after-end";
        internal const string DeclineNoOrbit = "no-recorded-end-orbit";

        /// <summary>
        /// The stored terminal orbit is dated after the recording's own end, so it is not the orbit the
        /// recording ends on: by more than <see cref="CaptureToleranceSeconds"/> round another body than
        /// the last recorded one, or by more than <see cref="SameBodyCaptureToleranceSeconds"/> round the
        /// same body. False when nothing recorded names a body: there is no better answer then. Never for a
        /// re-aimed flight, whose end is on another clock than the recorded orbit's date.
        /// </summary>
        internal static bool StoredOrbitIsPastEnd(IPlaybackTrajectory traj)
        {
            if (traj == null || traj is Reaim.ReaimedTrajectory || string.IsNullOrEmpty(traj.TerminalOrbitBody))
                return false;
            double late = traj.TerminalOrbitEpoch - traj.EndUT;
            if (double.IsNaN(late) || double.IsInfinity(late) || !(late > CaptureToleranceSeconds))
                return false;
            string body = LastRecordedBody(traj);
            return body != null && (late > SameBodyCaptureToleranceSeconds
                || !string.Equals(body, traj.TerminalOrbitBody, StringComparison.Ordinal));
        }

        /// <summary>The body of whatever was recorded last, a point or an orbit segment; null when neither names one.</summary>
        internal static string LastRecordedBody(IPlaybackTrajectory traj)
        {
            if (traj == null)
                return null;
            bool hasSegment = RecordingEndpointResolver.TryGetLastEndingOrbitSegment(traj.OrbitSegments, out OrbitSegment last);
            bool hasPoint = traj.Points != null && traj.Points.Count > 0;
            TrajectoryPoint point = hasPoint ? traj.Points[traj.Points.Count - 1] : default(TrajectoryPoint);
            string body = hasSegment && (!hasPoint || last.endUT >= point.ut) ? last.bodyName : point.bodyName;
            return string.IsNullOrEmpty(body) ? null : body;
        }

        /// <summary>
        /// The orbit at the recording's end: the orbit segment it ends in; else its last segment, or the
        /// terminal orbit, when the last recorded frames still fly it; else the conic of those frames
        /// (<see cref="CoastBridgePlayback.TryBuildEndConic"/>). Without usable frames the last segment
        /// counts when nothing after it changed the orbit, then a terminal orbit round the same body
        /// that no later burn made old.
        /// <paramref name="encodeEndAttitude"/> is false only for a segment that reaches the end: it
        /// carries the attitude the ghost ended with.
        /// </summary>
        internal static bool TryBuild(IPlaybackTrajectory traj, out OrbitSegment segment, out bool encodeEndAttitude,
            out string source, Func<string, UnrecordedCoastBridge.BridgeBody?> bodies = null)
        {
            segment = default(OrbitSegment);
            encodeEndAttitude = false;
            source = DeclineNoOrbit;
            string body = LastRecordedBody(traj);
            if (body == null)
                return false;

            bool hasLast = RecordingEndpointResolver.TryGetLastEndingOrbitSegment(traj.OrbitSegments, out OrbitSegment last)
                && string.Equals(last.bodyName, body, StringComparison.Ordinal)
                && TrajectoryMath.HasUsableOrbitSegmentElements(last);
            if (hasLast && last.endUT >= traj.EndUT - SegmentReachesEndSeconds)
            {
                segment = last;
                source = SourceSegment;
                return true;
            }

            encodeEndAttitude = true;
            OrbitSegment terminal = TerminalSegment(traj);
            bool hasTerminal = string.Equals(terminal.bodyName, body, StringComparison.Ordinal)
                && TrajectoryMath.HasUsableOrbitSegmentElements(terminal);
            bodies = bodies ?? CoastBridgePlayback.LiveBodies;
            if (UnrecordedCoastBridge.TryBuildEndConic(traj.TrackSections, traj.EndUT, bodies,
                    out OrbitSegment frames, out string framesReason)
                && string.Equals(frames.bodyName, body, StringComparison.Ordinal))
            {
                double mu = bodies(body)?.Rotation.GravParameter ?? 0.0;
                bool lastFits = hasLast && IsSameOrbitAt(last, frames, mu, traj.EndUT);
                bool terminalFits = !lastFits && hasTerminal && IsSameOrbitAt(terminal, frames, mu, traj.EndUT);
                segment = lastFits ? last : terminalFits ? terminal : frames;
                source = lastFits ? SourceLastSegment : terminalFits ? SourceTerminal : SourceFrames;
                return true;
            }
            if (hasLast && !OrbitChangesAfter(traj.TrackSections, last.endUT))
            {
                segment = last;
                source = SourceLastSegment;
                return true;
            }
            if (hasTerminal && !OrbitChangesAfter(traj.TrackSections, terminal.epoch))
            {
                segment = terminal;
                source = SourceTerminal;
                return true;
            }
            segment = default(OrbitSegment);
            encodeEndAttitude = false;
            source = DeclineNoOrbit + " end-frames=" + (framesReason ?? "other-body");
            return false;
        }

        private static OrbitSegment TerminalSegment(IPlaybackTrajectory traj)
        {
            return new OrbitSegment
            {
                startUT = traj.EndUT,
                endUT = traj.EndUT,
                inclination = traj.TerminalOrbitInclination,
                eccentricity = traj.TerminalOrbitEccentricity,
                semiMajorAxis = traj.TerminalOrbitSemiMajorAxis,
                longitudeOfAscendingNode = traj.TerminalOrbitLAN,
                argumentOfPeriapsis = traj.TerminalOrbitArgumentOfPeriapsis,
                meanAnomalyAtEpoch = traj.TerminalOrbitMeanAnomalyAtEpoch,
                epoch = traj.TerminalOrbitEpoch,
                bodyName = traj.TerminalOrbitBody,
            };
        }

        /// <summary>Do two orbits round one body put a vessel at the same place with the same speed at <paramref name="ut"/>?
        /// <paramref name="b"/> is the one read from recorded frames.</summary>
        internal static bool IsSameOrbitAt(OrbitSegment a, OrbitSegment b, double gravParameter, double ut)
            => IsSameOrbitAt(a, b, gravParameter, ut, SameOrbitMaxMeters, SameOrbitMaxMetersPerSecond);

        internal static bool IsSameOrbitAt(OrbitSegment a, OrbitSegment b, double gravParameter, double ut,
            double maxMeters, double maxMetersPerSecond)
        {
            if (!TwoBodyOrbit.TryCreateFromSegmentStoredFrame(a, gravParameter, out TwoBodyOrbit first)
                || !TwoBodyOrbit.TryCreateFromSegmentStoredFrame(b, gravParameter, out TwoBodyOrbit second))
                return false;
            first.GetStateAtUT(ut, out Vector3d posA, out Vector3d velA);
            second.GetStateAtUT(ut, out Vector3d posB, out Vector3d velB);
            double speed = velB.magnitude;
            return (posA - posB).magnitude <= maxMeters
                && (velA - velB).magnitude <= maxMetersPerSecond
                && Math.Abs(velA.magnitude - speed) <= Math.Max(SameOrbitMaxSpeedDifference, speed * SameOrbitMaxSpeedShare);
        }

        // Approach hides thrust, but a coast through that band is the common case, so it does not count.
        private static bool OrbitChangesAfter(List<TrackSection> sections, double ut)
        {
            for (int i = 0; sections != null && i < sections.Count; i++)
                if (sections[i].endUT > ut + 1e-6
                    && sections[i].environment != SegmentEnvironment.ExoBallistic
                    && sections[i].environment != SegmentEnvironment.Approach)
                    return true;
            return false;
        }
    }
}
