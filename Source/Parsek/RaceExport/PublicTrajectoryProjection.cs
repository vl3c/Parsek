using System;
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
        /// <summary>An orbit stock has no answer for (<see cref="StockOrbitLimits"/>).</summary>
        internal const string ReasonBadOrbit = "trajectory-bad-orbit";
        internal const string ReasonNoBody = "trajectory-no-body";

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
        /// The reader is <c>RivalFlightLoader.CheckTrajectory</c>.
        /// </summary>
        internal static string ReasonNotShared(RecordingTrajectoryPayload flight, Func<string, double> gravParameterOf)
        {
            long samples = Count(flight.Points), spans = Count(flight.OrbitSegments) + (long)Count(flight.TrackSections);
            bool bad = Bad(flight.Points) || Bad(flight.OrbitSegments), known = true;
            bool named = AllNamed(flight.Points) && AllNamed(flight.OrbitSegments);
            bool solved = AllSolved(flight.OrbitSegments, gravParameterOf);
            foreach (TrackSection s in flight.TrackSections)
            {
                samples += Count(s.frames) + Count(s.bodyFixedFrames);
                spans += Count(s.checkpoints);
                // NaN is an altitude range nobody set.
                bad = bad || Bad(s.startUT) || Bad(s.endUT) || Bad(s.sampleRateHz) || Bad(s.boundaryDiscontinuityMeters)
                    || double.IsInfinity(s.minAltitude) || double.IsInfinity(s.maxAltitude)
                    || Bad(s.frames) || Bad(s.bodyFixedFrames) || Bad(s.checkpoints);
                named = named && AllNamed(s.frames) && AllNamed(s.bodyFixedFrames) && AllNamed(s.checkpoints);
                solved = solved && AllSolved(s.checkpoints, gravParameterOf);
                known = known && s.referenceFrame >= ReferenceFrame.Absolute
                    && s.referenceFrame <= ReferenceFrame.OrbitalCheckpoint;
            }
            foreach (PartEvent e in flight.PartEvents)
                bad = bad || Bad(e.ut) || Bad(e.value);
            return bad ? ReasonBadNumber
                : !known ? ReasonUnreadable
                : !named ? ReasonNoBody
                : !solved ? ReasonBadOrbit
                : spans > RacePayloadLimits.MaxSpans ? RacePayloadLimits.ReasonTooLarge
                : samples + spans == 0 ? ReasonEmpty : null;
        }

        /// <summary>
        /// At least what the reader charges for loading the flight (<c>RivalWorkBudget</c>). An own flight
        /// that is dearer than a reader pays for would be taken by nobody.
        /// </summary>
        /// <param name="flatStored">The file holds the flat points itself. The reader looks for each in
        /// every relative section whose time holds it.</param>
        /// <param name="parentAnchored">The reader asks between every two edges of a section or a segment
        /// whether the piece is drawn there, which walks all of them.</param>
        internal static long LoadWork(RecordingTrajectoryPayload flight, bool flatStored, bool parentAnchored)
        {
            // A sample is checked once and can end one line of a hole; a span is checked and cut out.
            const int UnitsPerSample = 12, UnitsPerSpan = 6;
            // Holding a flat point against a section's time.
            const int SpanTestsPerUnit = 16;
            // One question walks the sections twice, the segments four times and the flat points twice.
            const int SectionWalks = 2, SegmentWalks = 4, PointWalks = 2;
            long points = Count(flight.Points), samples = points;
            long segments = Count(flight.OrbitSegments), sections = Count(flight.TrackSections), checkpoints = 0;
            double[] times = flatStored ? Times(flight.Points) : new double[0];
            Array.Sort(times);
            var edges = new HashSet<double>();
            AddEnds(edges, flight.Points);
            foreach (OrbitSegment segment in flight.OrbitSegments)
            {
                edges.Add(segment.startUT);
                edges.Add(segment.endUT);
            }
            bool noSamples = false;
            long placing = 0;
            foreach (TrackSection s in flight.TrackSections)
            {
                samples += Count(s.frames) + Count(s.bodyFixedFrames);
                checkpoints += Count(s.checkpoints);
                edges.Add(s.startUT);
                edges.Add(s.endUT);
                AddEnds(edges, s.frames);
                AddEnds(edges, s.bodyFixedFrames);
                if (s.referenceFrame != ReferenceFrame.Relative)
                    continue;
                placing += points / SpanTestsPerUnit + 1 + PointsInside(times, s)
                    * (SearchSteps(s.frames) + SearchSteps(s.bodyFixedFrames) + SamplesSharingATime(s.frames));
                noSamples = noSamples || Count(s.frames) == 0;
            }
            long work = UnitsPerSample * samples + UnitsPerSpan * (segments + sections + checkpoints);
            if (flatStored)
                work += placing;
            // The header's own start and end are two more edges.
            if (parentAnchored)
                work += (edges.Count + 2) * (SegmentWalks * segments + SectionWalks * sections + (noSamples ? PointWalks * points : 0));
            return work;
        }

        private static double[] Times(List<TrajectoryPoint> points)
        {
            var times = new double[Count(points)];
            for (int i = 0; i < times.Length; i++)
                times[i] = points[i].ut;
            return times;
        }

        private static void AddEnds(HashSet<double> edges, List<TrajectoryPoint> points)
        {
            if (Count(points) == 0)
                return;
            edges.Add(points[0].ut);
            edges.Add(points[points.Count - 1].ut);
        }

        // A section that ends before it starts counts as still open there.
        private static long PointsInside(double[] times, TrackSection section)
        {
            int from = FirstAt(times, section.startUT - 2.0 * FlatPointFrameDispatch.UtToleranceSeconds);
            int to = section.endUT >= section.startUT
                ? FirstAt(times, section.endUT + 2.0 * FlatPointFrameDispatch.UtToleranceSeconds) : times.Length;
            return to - from;
        }

        private static int FirstAt(double[] times, double ut)
        {
            int low = 0, high = times.Length;
            while (low < high)
            {
                int middle = (low + high) / 2;
                if (times[middle] < ut)
                    low = middle + 1;
                else
                    high = middle;
            }
            return low;
        }

        private static int SearchSteps(List<TrajectoryPoint> points)
        {
            int steps = 1;
            for (int count = Count(points); count > 0; count >>= 1)
                steps++;
            return steps;
        }

        private static int SamplesSharingATime(List<TrajectoryPoint> frames)
        {
            int most = 1, run = 1;
            for (int i = 1; i < Count(frames); i++)
            {
                double step = frames[i].ut - frames[i - 1].ut;
                // Out of order a search can start anywhere and walk to the end.
                if (step < 0)
                    return frames.Count;
                run = step <= 2.0 * FlatPointFrameDispatch.UtToleranceSeconds ? run + 1 : 1;
                most = Math.Max(most, run);
            }
            return most;
        }

        private static bool AllNamed(List<TrajectoryPoint> points)
        {
            return points == null || points.TrueForAll(p => !string.IsNullOrEmpty(p.bodyName));
        }

        private static bool AllNamed(List<OrbitSegment> segments)
        {
            return segments == null || segments.TrueForAll(s => !string.IsNullOrEmpty(s.bodyName));
        }

        private static bool AllSolved(List<OrbitSegment> segments, Func<string, double> gravParameterOf)
        {
            return segments == null || segments.TrueForAll(s => StockOrbitLimits.CanSolve(s, gravParameterOf(s.bodyName ?? "")));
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
