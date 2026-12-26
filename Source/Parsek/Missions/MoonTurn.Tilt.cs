using System;
using System.Collections.Generic;
using System.Linq;
using AxisTurn = Parsek.TrajectoryMath.AxisTurn;
using BodyRotation = Parsek.TrajectoryMath.BoundaryFrame.BodyRotation;

namespace Parsek
{
    // A station round a moon on a tilted orbit: that orbit does not turn with the path. Turned about the moon's pole
    // alone, what was flown there leads past the station on most of its laps. So it is turned into the station's orbit
    // instead, about that orbit's own axis (rules file section 6; the general rule is G5, owner 2026-12-24 11:15): the way
    // in, the dock and the way out keep their shape, and the coasts to and from the moon end where that part now begins.
    // What is left is a small corner at the edge of the moon's space, at most about twice the tilt.
    //
    // Not for a flight that touches the moon's ground: the ground turns about the pole.
    internal sealed partial class MoonTurn
    {
        // How the part at a moon is turned besides the turn about the pole, by the moon's name; null for a flight without such a station.
        private Dictionary<string, Func<double, double, AxisTurn?>> tilts;
        private Dictionary<string, BodyRotation> tiltedBodies;
        private readonly Dictionary<MoonLaunch, Dictionary<string, ITiltedTurn>> tiltsOf = new Dictionary<MoonLaunch, Dictionary<string, ITiltedTurn>>();

        private void Tilts(in BodyRotation moon, Func<double, double, AxisTurn?> tilt)
        {
            if (tilt == null)
                return;
            tilts = tilts ?? new Dictionary<string, Func<double, double, AxisTurn?>>(StringComparer.Ordinal);
            tiltedBodies = tiltedBodies ?? new Dictionary<string, BodyRotation>(StringComparer.Ordinal);
            tilts[moon.BodyName] = tilt;
            tiltedBodies[moon.BodyName] = moon;
        }

        /// <summary>When the station the flight comes home to stands where the path, turned as far as the moon has gone round,
        /// crosses its orbit; null for a flight that ends another way. Its orbit does not turn with that path either: where it
        /// is tilted, everything flown round the planet is turned into it (<see cref="HomeTiltAt"/>).</summary>
        internal StationOverhead HomeStation { get; private set; }

        // How what is flown round the planet is turned besides, on a launch that is at that station so much later than recorded.
        private AxisTurn? HomeTiltAt(double offsetSeconds)
            => HomeStation?.TurnsIntoOrbit == true ? HomeStation.TiltAt(offsetSeconds, MoonRadians(offsetSeconds)) : null;

        // The same at the station's pass nearest to that time.
        private AxisTurn? HomeTiltNear(double offsetSeconds)
            => HomeStation?.TurnsIntoOrbit == true && HomeStation.TryReadExactPass(
                (long)Math.Round((offsetSeconds + HomeStation.BiasSeconds) / HomeStation.PeriodSeconds), out double pass) ? HomeTiltAt(pass) : null;

        private AxisTurn? TiltAt(string moonName, double offsetSeconds, double partTurn)
            => tilts != null && tilts.TryGetValue(moonName, out Func<double, double, AxisTurn?> tilt) ? tilt(offsetSeconds, partTurn) : null;

        /// <summary>How <paramref name="launch"/> turns what was flown round each moon into the orbit of the station there,
        /// about the path before its turn about the pole; null when nothing is. The same object for the same launch. Pure.</summary>
        internal IReadOnlyDictionary<string, ITiltedTurn> TiltsOf(in MoonLaunch launch)
        {
            bool intoHomeOrbit = HomeStation?.TurnsIntoOrbit == true;
            if ((tilts == null && !intoHomeOrbit) || !Finite(launch.OffsetSeconds))
                return null;
            if (tiltsOf.TryGetValue(launch, out Dictionary<string, ITiltedTurn> found))
                return found;
            if (tiltsOf.Count >= AimsKept)
                tiltsOf.Clear();
            double pathTurn = TurnRadians(launch.OffsetSeconds) % TwoPi;
            if (intoHomeOrbit && HomeTiltAt(launch.OffsetSeconds + launch.Home.ExtraSeconds) is AxisTurn home)
                found = new Dictionary<string, ITiltedTurn>(StringComparer.Ordinal)
                {
                    [planetBody.BodyName] = LaunchSideTurn.OfPiece(home, double.NegativeInfinity, double.PositiveInfinity, planetBody.BodyName, GroundAngleOf),
                };
            foreach (string moonName in tilts?.Keys ?? Enumerable.Empty<string>())
            {
                double there = launch.OffsetSeconds + (tour?.EndsAt == moonName ? launch.Home.ExtraSeconds : 0.0);
                AxisTurn? tilt = TiltAt(moonName, there, tour?.Find(moonName)?.SideTurn(there, pathTurn) ?? pathTurn);
                if (!tilt.HasValue)
                    continue;
                found = found ?? new Dictionary<string, ITiltedTurn>(StringComparer.Ordinal);
                found[moonName] = LaunchSideTurn.OfPiece(tilt.Value, double.NegativeInfinity, double.PositiveInfinity, moonName, GroundAngleOf);
            }
            return tiltsOf[launch] = found;
        }

        private double GroundAngleOf(string bodyName, double ut)
            => (tiltedBodies != null && tiltedBodies.TryGetValue(bodyName, out BodyRotation body))
                || string.Equals((body = planetBody).BodyName, bodyName, StringComparison.Ordinal)
                ? TrajectoryMath.BoundaryFrame.RotationAngleDegAt(body, ut) % 360.0 : double.NaN;

        // ------------------------------------------------------------------ what is drawn

        private List<OrbitSegment> Tilted(List<OrbitSegment> orbits, IReadOnlyDictionary<string, ITiltedTurn> by)
        {
            List<OrbitSegment> result = null;
            for (int i = 0; orbits != null && i < orbits.Count; i++)
                if (orbits[i].bodyName != null && by.TryGetValue(orbits[i].bodyName, out ITiltedTurn tilt))
                    (result = result ?? new List<OrbitSegment>(orbits))[i] = tilt.Whole.Turn(orbits[i]);
            return result ?? orbits;
        }

        // Samples over the ground: where the turn takes them at their own time, attitude and all. Not those that are
        // metres beside another ship, which go where that one is.
        private List<TrajectoryPoint> Tilted(
            List<TrajectoryPoint> samples, List<TrackSection> flatIn, IReadOnlyDictionary<string, ITiltedTurn> by)
        {
            List<TrajectoryPoint> result = null;
            for (int i = 0; samples != null && i < samples.Count; i++)
            {
                TrajectoryPoint p = samples[i];
                if (p.bodyName == null || !by.TryGetValue(p.bodyName, out ITiltedTurn tilt)
                    || (flatIn != null && FlatPointFrameDispatch.Classify(flatIn, p, out _) != FlatPointFrame.BodyFixed)
                    || !tilt.TiltOf(p.bodyName, p.ut, out AxisTurn overGround))
                    continue;
                overGround.TurnPlace(ref p.latitude, ref p.longitude);
                p.rotation = TrajectoryMath.PureMultiply(overGround.BodyLocalRotation(), p.rotation);
                (result = result ?? new TiltedSamples(samples))[i] = p;
            }
            return result ?? samples;
        }

        private List<TrackSection> Tilted(List<TrackSection> sections, IReadOnlyDictionary<string, ITiltedTurn> by)
        {
            List<TrackSection> result = null;
            for (int i = 0; sections != null && i < sections.Count; i++)
            {
                TrackSection was = sections[i], s = was;
                List<OrbitSegment> orbits = Tilted(was.checkpoints, by);
                if (!ReferenceEquals(orbits, was.checkpoints))
                    s = s.WithLaunchOrbits(orbits);
                // Beside another ship its frames are metres from that one.
                if (s.referenceFrame != ReferenceFrame.Relative)
                    s.frames = Tilted(s.frames, null, by);
                s.bodyFixedFrames = Tilted(s.bodyFixedFrames, null, by);
                if (!ReferenceEquals(orbits, was.checkpoints) || !ReferenceEquals(s.frames, was.frames)
                    || !ReferenceEquals(s.bodyFixedFrames, was.bodyFixedFrames))
                    (result = result ?? new List<TrackSection>(sections))[i] = s;
            }
            return result ?? sections;
        }
    }
}
