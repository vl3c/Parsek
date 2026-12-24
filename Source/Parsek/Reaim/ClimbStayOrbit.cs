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

        /// <summary>Whether a recording was docked when the orbit begins, as far as its times say.</summary>
        internal static bool Holds(in OrbitSegment stay, IPlaybackTrajectory piece)
            => !piece.IsDebris && piece.StartUT <= stay.startUT && piece.EndUT > stay.startUT;

        /// <summary>Puts the orbit in the place of the samples of a piece that was docked at the time. False, and nothing
        /// changed, for every other piece: debris, one that does not reach over the whole orbit, and one that has another
        /// surface than samples there.</summary>
        internal static bool Put(
            in OrbitSegment stay, in TrajectoryMath.BoundaryFrame.BodyRotation planet, IPlaybackTrajectory piece,
            ref IReadOnlyList<OrbitSegment> segments, ref List<TrackSection> sections, ref List<TrajectoryPoint> points)
        {
            if (sections == null || !Holds(stay, piece))
                return false;
            var kept = new List<TrackSection>();
            TrajectoryPoint? at = null;
            double from = stay.startUT;
            foreach (TrackSection s in sections)
            {
                if (!(s.endUT > stay.startUT && s.startUT < stay.endUT))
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
                if (s.startUT < stay.startUT)
                    kept.Add(Part(s, s.startUT, stay.startUT));
                if (s.endUT > stay.endUT)
                    kept.Add(Part(s, stay.endUT, s.endUT));
            }
            if (!at.HasValue)
                return false;

            OrbitSegment orbit = stay;
            orbit.endUT = System.Math.Min(stay.endUT, piece.EndUT);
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
            kept.Sort((a, b) => a.startUT.CompareTo(b.startUT));
            sections = kept;
            var orbits = new List<OrbitSegment>();
            if (segments != null)
                orbits.AddRange(segments);
            orbits.Add(orbit);
            orbits.Sort((a, b) => a.startUT.CompareTo(b.startUT));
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
