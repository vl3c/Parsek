using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// What a flight's trajectory holds that is nobody else's business (design 4.3), taken out of a
    /// decoded copy. Every recorded point carries the player's funds, science and reputation, and some
    /// events carry text that can name a kerbal. The recording itself is never changed: the copy is
    /// read from its file and written to another.
    /// </summary>
    internal static class PublicTrajectoryProjection
    {
        internal const string ReasonUnreadable = "trajectory-unreadable";
        internal const string ReasonBadNumber = "trajectory-bad-number";
        internal const string ReasonEmpty = "trajectory-empty";

        /// <summary>
        /// Before the encode, never after: the file's writer leaves out the flat points that its reader
        /// can rebuild from the sections, so all three lists must say the same.
        /// </summary>
        internal static void TakeOutPrivate(RecordingTrajectoryPayload flight)
        {
            TakeOutMoney(flight.Points);
            foreach (TrackSection section in flight.TrackSections)
            {
                TakeOutMoney(section.frames);
                TakeOutMoney(section.bodyFixedFrames);
            }
            for (int i = 0; i < flight.SegmentEvents.Count; i++)
            {
                SegmentEvent e = flight.SegmentEvents[i];
                if (e.details == null || IsReplayed(e.type))
                    continue;
                e.details = null;
                flight.SegmentEvents[i] = e;
            }
        }

        private static void TakeOutMoney(List<TrajectoryPoint> points)
        {
            for (int i = 0; points != null && i < points.Count; i++)
            {
                TrajectoryPoint p = points[i];
                p.funds = 0;
                p.science = 0;
                p.reputation = 0;
                points[i] = p;
            }
        }

        /// <summary>
        /// The events whose text a replay reads: poses, places and part names. The text of every other
        /// kind is a note for the log, of crew transfers with the kerbal's name, and a kind this list
        /// does not know keeps its text at home. The event itself always stays.
        /// </summary>
        private static bool IsReplayed(SegmentEventType type)
        {
            return type == SegmentEventType.TimeJump || type == SegmentEventType.FlagPickedUp
                || type == SegmentEventType.CrossBodyTeleport || type == SegmentEventType.HeldPartPose
                || type == SegmentEventType.HeldPartReleased;
        }

        /// <summary>
        /// Why a rival's Parsek would not take this flight, or null. One position that is no number
        /// moves the whole scene there, so such a file is refused by the reader and not written here.
        /// </summary>
        internal static string ReasonNotShared(RecordingTrajectoryPayload flight)
        {
            long samples = Count(flight.Points), spans = Count(flight.OrbitSegments) + (long)Count(flight.TrackSections);
            bool bad = Bad(flight.Points) || Bad(flight.OrbitSegments);
            foreach (TrackSection s in flight.TrackSections)
            {
                samples += Count(s.frames) + Count(s.bodyFixedFrames);
                spans += Count(s.checkpoints);
                // NaN is an altitude range nobody set.
                bad = bad || Bad(s.startUT) || Bad(s.endUT) || Bad(s.sampleRateHz) || Bad(s.boundaryDiscontinuityMeters)
                    || double.IsInfinity(s.minAltitude) || double.IsInfinity(s.maxAltitude)
                    || Bad(s.frames) || Bad(s.bodyFixedFrames) || Bad(s.checkpoints);
            }
            foreach (PartEvent e in flight.PartEvents)
                bad = bad || Bad(e.ut) || Bad(e.value);
            return bad ? ReasonBadNumber
                : RacePayloadLimits.IsTooLarge(spans, samples) ? PublicPayloadJob.ReasonTooLarge
                : samples + spans == 0 ? ReasonEmpty : null;
        }

        private static int Count<T>(List<T> list)
        {
            return list == null ? 0 : list.Count;
        }

        private static bool Bad(double value)
        {
            return RacePayloadLimits.IsBad(value);
        }

        private static bool Bad(List<TrajectoryPoint> points)
        {
            for (int i = 0; i < Count(points); i++)
            {
                TrajectoryPoint p = points[i];
                if (Bad(p.ut) || Bad(p.latitude) || Bad(p.longitude) || Bad(p.altitude)
                    || Bad(p.rotation.x) || Bad(p.rotation.y) || Bad(p.rotation.z) || Bad(p.rotation.w)
                    || Bad(p.velocity.x) || Bad(p.velocity.y) || Bad(p.velocity.z)
                    // NaN where no clearance was measured.
                    || !double.IsNaN(p.recordedGroundClearance) && Bad(p.recordedGroundClearance))
                    return true;
            }
            return false;
        }

        private static bool Bad(List<OrbitSegment> segments)
        {
            for (int i = 0; i < Count(segments); i++)
            {
                OrbitSegment s = segments[i];
                if (Bad(s.startUT) || Bad(s.endUT) || Bad(s.inclination) || Bad(s.eccentricity)
                    || Bad(s.semiMajorAxis) || Bad(s.longitudeOfAscendingNode) || Bad(s.argumentOfPeriapsis)
                    || Bad(s.meanAnomalyAtEpoch) || Bad(s.epoch)
                    || Bad(s.orbitalFrameRotation.x) || Bad(s.orbitalFrameRotation.y)
                    || Bad(s.orbitalFrameRotation.z) || Bad(s.orbitalFrameRotation.w)
                    || Bad(s.angularVelocity.x) || Bad(s.angularVelocity.y) || Bad(s.angularVelocity.z))
                    return true;
            }
            return false;
        }
    }
}
