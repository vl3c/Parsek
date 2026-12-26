using System.Collections.Generic;
using System.Linq;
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

        /// <summary>The orbit of a ship docked with a station that is no longer there, which was a little off its turned place at the
        /// dock (<see cref="ClimbToStation.StayOrbitOf"/>): from the recorded place at <paramref name="dockUT"/> to where
        /// <paramref name="drawn"/> is at <paramref name="undockUT"/>. One through both places, or, where there is
        /// none near it (an odd number of half laps), the station's own a little higher or lower; the station's own when the time
        /// between is too short to make it up on the way. Pure.</summary>
        internal static OrbitSegment Between(in OrbitSegment recorded, in OrbitSegment drawn, double dockUT, double undockUT, double gravParameter)
        {
            if (!TwoBodyOrbit.TryCreateFromSegmentStoredFrame(recorded, gravParameter, out TwoBodyOrbit from)
                || !TwoBodyOrbit.TryCreateFromSegmentStoredFrame(drawn, gravParameter, out TwoBodyOrbit to))
                return drawn;
            from.GetStateAtUT(dockUT, out Vector3d place, out Vector3d velocity);
            Vector3d there = to.GetPositionAtUT(undockUT);
            OrbitSegment best = drawn;
            double step = (to.GetPositionAtUT(dockUT) - place).magnitude;
            OrbitSegment slower = AtAnotherHeight(drawn, place, to.GetPositionAtUT(dockUT), Vector3d.Cross(place, velocity), undockUT, undockUT - dockUT, gravParameter);
            if (TwoBodyOrbit.TryCreateFromSegmentStoredFrame(slower, gravParameter, out TwoBodyOrbit other))
                Take(slower, other);
            if (TryThroughBoth(place, velocity, there, undockUT - dockUT, undockUT, slower.semiMajorAxis, gravParameter, out TwoBodyOrbit both))
            {
                OrbitSegment through = BallisticExtrapolator.CreateSegmentStoredFrame(both, drawn.bodyName, drawn.startUT, drawn.endUT);
                through.orbitalFrameRotation = drawn.orbitalFrameRotation;
                Take(through, both);
            }
            return best;

            void Take(in OrbitSegment orbit, in TwoBodyOrbit path)
            {
                double off = System.Math.Max((path.GetPositionAtUT(dockUT) - place).magnitude, (path.GetPositionAtUT(undockUT) - there).magnitude);
                if (!(off < step))
                    return;
                step = off;
                best = orbit;
            }
        }

        private const int SettleSteps = 12;
        private const double SettledMeters = 1.0, SlopeStep = 1e-4;
        // More than this no longer looks docked in the station's orbit.
        private const double MostSpeedShare = 0.05;

        // The station's own orbit so much higher or lower that it is at the recorded place at the dock and at its own at the undock.
        private static OrbitSegment AtAnotherHeight(
            OrbitSegment station, in Vector3d place, in Vector3d isAt, in Vector3d axis, double undockUT, double seconds, double gravParameter)
        {
            double rate = System.Math.Sqrt(gravParameter / (station.semiMajorAxis * station.semiMajorAxis * station.semiMajorAxis));
            double ahead = System.Math.Atan2(Vector3d.Dot(axis.normalized, Vector3d.Cross(place, isAt)), Vector3d.Dot(place, isAt));
            double needed = rate + ahead / seconds;
            station.meanAnomalyAtEpoch += rate * (undockUT - station.epoch);
            station.epoch = undockUT;
            if (System.Math.Abs(needed / rate - 1.0) <= MostSpeedShare)
                station.semiMajorAxis = System.Math.Pow(gravParameter / (needed * needed), 1.0 / 3.0);
            return station;
        }

        // The orbit from one place to the other in the time between, on laps about as long as those of semiMajorAxis and close to
        // the flown direction: Newton's steps, slopes measured, on the rate it goes round at and on its climb at the dock, which
        // stay apart however many laps it goes, where the parts of a speed do not. False when it finds none so close.
        private static bool TryThroughBoth(
            in Vector3d place, in Vector3d velocity, in Vector3d there, double seconds, double undockUT, double semiMajorAxis, double gravParameter,
            out TwoBodyOrbit orbit)
        {
            Vector3d up = place.normalized, flown = Vector3d.Cross(place, velocity).normalized, axis = Vector3d.Cross(place, there).normalized;
            if (Vector3d.Dot(axis, flown) < 0.0)
                axis = -axis;
            if (!(Vector3d.Cross(axis, flown).magnitude <= MostSpeedShare))
                axis = flown;
            Vector3d along = Vector3d.Cross(axis, up), from = place, to = there;
            double flownClimb = System.Math.Asin(Vector3d.Dot(velocity.normalized, up)), climb = flownClimb;
            double rate = System.Math.Sqrt(gravParameter / (semiMajorAxis * semiMajorAxis * semiMajorAxis)), rateStep = SlopeStep / seconds;
            orbit = default(TwoBodyOrbit);
            for (int i = 0; i < SettleSteps; i++)
            {
                if (!TryMiss(climb, rate, out orbit, out double ahead, out double higher))
                    return false;
                if (System.Math.Abs(ahead) < SettledMeters && System.Math.Abs(higher) < SettledMeters)
                    return true;
                if (!TryMiss(climb + SlopeStep, rate, out _, out double aheadByClimb, out double higherByClimb)
                    || !TryMiss(climb, rate + rateStep, out _, out double aheadByRate, out double higherByRate))
                    return false;
                aheadByClimb -= ahead;
                higherByClimb -= higher;
                aheadByRate -= ahead;
                higherByRate -= higher;
                double both = aheadByClimb * higherByRate - aheadByRate * higherByClimb;
                climb -= SlopeStep * (ahead * higherByRate - aheadByRate * higher) / both;
                climb = System.Math.Max(flownClimb - MostSpeedShare, System.Math.Min(flownClimb + MostSpeedShare, climb));
                rate -= rateStep * (aheadByClimb * higher - ahead * higherByClimb) / both;
            }
            return false;

            // How far on, and how much higher, the station is than the ship at the undock, in metres.
            bool TryMiss(double climbing, double goingRound, out TwoBodyOrbit path, out double ahead, out double higher)
            {
                ahead = higher = double.NaN;
                double laps = System.Math.Pow(gravParameter / (goingRound * goingRound), 1.0 / 3.0);
                if (!TwoBodyOrbit.TryCreate(from, (along * System.Math.Cos(climbing) + up * System.Math.Sin(climbing))
                        * System.Math.Sqrt(gravParameter * (2.0 / from.magnitude - 1.0 / laps)), gravParameter, undockUT - seconds, out path)
                    || !path.IsElliptic)
                    return false;
                Vector3d at = path.GetPositionAtUT(undockUT);
                ahead = to.magnitude * System.Math.Atan2(Vector3d.Dot(axis, Vector3d.Cross(at, to)), Vector3d.Dot(at, to));
                higher = to.magnitude - at.magnitude;
                return true;
            }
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

        /// <summary>Puts the orbit in the place of the samples of one of those recordings, and
        /// <paramref name="overOrbits"/> of the orbits it has there. False, and nothing changed, for one that has another
        /// surface there.</summary>
        internal static bool Put(
            in OrbitSegment stay, in TrajectoryMath.BoundaryFrame.BodyRotation planet, IPlaybackTrajectory piece,
            ref IReadOnlyList<OrbitSegment> segments, ref List<TrackSection> sections, ref List<TrajectoryPoint> points,
            bool overOrbits = false)
        {
            double from = System.Math.Max(stay.startUT, piece.StartUT), until = System.Math.Min(stay.endUT, piece.EndUT);
            if (sections == null || !(until > from))
                return false;
            string body = stay.bodyName;
            var kept = new List<TrackSection>();
            TrajectoryPoint? at = null;
            foreach (TrackSection s in sections)
            {
                if (!(s.endUT > from && s.startUT < until))
                {
                    kept.Add(s);
                    continue;
                }
                if (overOrbits && s.referenceFrame == ReferenceFrame.OrbitalCheckpoint)
                {
                    if (s.checkpoints?.Exists(o => o.bodyName != body || o.startUT < from - DockSlackSeconds || o.endUT > until + DockSlackSeconds) == true)
                        return false;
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
                orbits.AddRange(overOrbits ? segments.Where(o => !(o.endUT > from && o.startUT < until)) : segments);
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
