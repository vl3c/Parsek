using System.Collections.Generic;
using TwoBodyOrbit = Parsek.BallisticExtrapolator.TwoBodyOrbit;

namespace Parsek.Reaim
{
    /// <summary>
    /// The orbit a ship docked with its first station (<see cref="ClimbToStation"/>) waits on when the whole stay was
    /// recorded in samples: a sample stands over one spot of the ground, and the wait lasts up to several laps. It is the
    /// station's own orbit, at the recorded times. Handed out with the turned pieces of a launch only; the recording is
    /// not touched. Pure.
    /// </summary>
    internal static class ClimbStayOrbit
    {
        // The pair's recording begins at the dock, or within a second of it.
        private const double DockSlackSeconds = 1.0;

        /// <summary>The orbit of the stay from the live elements of the station, which passes the recorded place
        /// <paramref name="lateSeconds"/> after the recording.</summary>
        internal static OrbitSegment Of(OrbitSegment station, double lateSeconds, double startUT, double endUT)
        {
            station.epoch -= lateSeconds;
            station.startUT = startUT;
            station.endUT = endUT;
            station.isPredicted = false;
            station.orbitalFrameRotation = default(UnityEngine.Quaternion);
            return station;
        }

        /// <summary>The recordings of the docked pair during the orbit: a stay is cut in two where a kerbal goes outside.
        /// Told by the vessel, so a ship near by or on the ground keeps its own samples.</summary>
        internal static HashSet<string> RecordingsOf(
            IReadOnlyList<Recording> committed, IReadOnlyList<int> members, double dockUT, in OrbitSegment stay)
        {
            var found = new HashSet<string>(System.StringComparer.Ordinal);
            Recording pair = null;
            foreach (int m in members)
                if (m >= 0 && m < committed.Count && committed[m] is Recording rec && !rec.IsDebris
                    && System.Math.Abs(rec.StartUT - dockUT) <= DockSlackSeconds)
                    pair = pair ?? rec;
            foreach (int m in members)
                if (pair != null && m >= 0 && m < committed.Count && committed[m] is Recording rec && !rec.IsDebris
                    && rec.VesselPersistentId == pair.VesselPersistentId && rec.StartUT < stay.endUT && rec.EndUT > stay.startUT)
                    found.Add(rec.RecordingId);
            return found;
        }

        /// <summary>Puts the orbit in the place of the samples of one of those recordings. False, and nothing changed, for
        /// one that has another surface than samples there.</summary>
        internal static bool Put(
            in OrbitSegment stay, in TrajectoryMath.BoundaryFrame.BodyRotation planet, IPlaybackTrajectory piece,
            ref IReadOnlyList<OrbitSegment> segments, ref List<TrackSection> sections, ref List<TrajectoryPoint> points)
        {
            double from = System.Math.Max(stay.startUT, piece.StartUT), until = System.Math.Min(stay.endUT, piece.EndUT);
            if (sections == null || !(until > from))
                return false;
            var kept = new List<TrackSection>();
            TrajectoryPoint? at = null;
            foreach (TrackSection s in sections)
            {
                if (!(s.endUT > from && s.startUT < until))
                {
                    kept.Add(s);
                    continue;
                }
                List<TrajectoryPoint> samples = s.referenceFrame == ReferenceFrame.Absolute ? s.frames : s.bodyFixedFrames;
                if (s.referenceFrame == ReferenceFrame.OrbitalCheckpoint || samples == null || samples.Count == 0
                    || samples[0].bodyName != stay.bodyName)
                    return false;
                if (!at.HasValue)
                    at = samples[(samples.FindIndex(p => p.ut >= from) + samples.Count) % samples.Count];
                if (s.startUT < from)
                    kept.Add(Part(s, s.startUT, from));
                if (s.endUT > until)
                    kept.Add(Part(s, until, s.endUT));
            }
            if (!at.HasValue)
                return false;

            OrbitSegment orbit = stay;
            orbit.startUT = from;
            orbit.endUT = until;
            orbit.orbitalFrameRotation = AttitudeOf(at.Value, stay, planet);
            kept.Add(new TrackSection
            {
                environment = SegmentEnvironment.ExoBallistic,
                referenceFrame = ReferenceFrame.OrbitalCheckpoint,
                source = TrackSectionSource.Checkpoint,
                startUT = orbit.startUT,
                endUT = orbit.endUT,
                frames = new List<TrajectoryPoint>(),
                checkpoints = new List<OrbitSegment> { orbit },
                minAltitude = float.NaN,
                maxAltitude = float.NaN,
            });
            kept.SortCounted((a, b) => a.startUT.CompareTo(b.startUT));
            sections = kept;
            var orbits = new List<OrbitSegment>();
            if (segments != null)
                orbits.AddRange(segments);
            orbits.Add(orbit);
            orbits.SortCounted((a, b) => a.startUT.CompareTo(b.startUT));
            segments = orbits;
            points = points?.FindAll(p => p.ut <= orbit.startUT || p.ut >= orbit.endUT);
            return true;
        }

        // The section between two instants, with the sample past each end that it is drawn to.
        private static TrackSection Part(TrackSection s, double fromUT, double toUT)
        {
            s.startUT = fromUT;
            s.endUT = toUT;
            s.frames = Within(s.frames, fromUT, toUT);
            s.bodyFixedFrames = Within(s.bodyFixedFrames, fromUT, toUT);
            return s;
        }

        private static List<TrajectoryPoint> Within(List<TrajectoryPoint> samples, double fromUT, double toUT)
        {
            if (samples == null)
                return null;
            int first = System.Math.Max(0, samples.FindLastIndex(p => p.ut <= fromUT));
            int last = samples.FindIndex(p => p.ut >= toUT);
            if (last < 0)
                last = samples.Count - 1;
            return samples.GetRange(first, System.Math.Max(0, last - first + 1));
        }

        // The attitude of a sample, kept against the orbit as the ship goes round. Read in the planet's own axes at that
        // instant (longitude 0 on x, the pole on y), which the stored rotation is in.
        private static UnityEngine.Quaternion AttitudeOf(
            in TrajectoryPoint sample, in OrbitSegment stay, in TrajectoryMath.BoundaryFrame.BodyRotation planet)
        {
            if (!TwoBodyOrbit.TryCreateFromSegmentStoredFrame(stay, planet.GravParameter, out TwoBodyOrbit path))
                return default(UnityEngine.Quaternion);
            path.GetStateAtUT(sample.ut, out Vector3d position, out Vector3d velocity);
            var toGround = TrajectoryMath.AxisTurn.About(
                new Vector3d(0.0, 0.0, 1.0), -TrajectoryMath.BoundaryFrame.RotationAngleDegAt(planet, sample.ut));
            return TrajectoryMath.ComputeOrbitalFrameRotation(
                sample.rotation, TrajectoryMath.SwizzleZupBodyRelativeToWorld(toGround.Rotate(velocity)),
                TrajectoryMath.SwizzleZupBodyRelativeToWorld(toGround.Rotate(position)));
        }
    }
}
