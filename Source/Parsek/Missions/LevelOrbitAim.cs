using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Parsek.Reaim;

namespace Parsek
{
    /// <summary>
    /// The aim at a moon a landing passes on its way in (<see cref="MoonArrivalAim"/>), on a flight that then leaves out laps of
    /// its parking orbit as the ground sees them (<see cref="LevelOrbitLaps"/>): everything flown round the planet after the cut
    /// is turned further by one angle, the same in every window. A window that is not turned is flown as recorded, so there the
    /// ship jumps along its orbit at the cut. Pure.
    /// </summary>
    internal sealed class LevelOrbitAim : IMoonAim
    {
        private const int WindowsKept = 64;

        private readonly IMoonAim moon;
        private readonly string planet;
        private readonly double fromUT, furtherDeg;
        private readonly Dictionary<IMoonWindowAim, Window> windows = new Dictionary<IMoonWindowAim, Window>();

        /// <param name="moon">The aim before the cut.</param>
        /// <param name="planet">The planet the ship lands on.</param>
        /// <param name="fromUT">The recorded end of the cut.</param>
        /// <param name="furtherDeg">How much further what follows is turned about the planet's axis.</param>
        internal LevelOrbitAim(IMoonAim moon, string planet, double fromUT, double furtherDeg)
        {
            this.moon = moon;
            this.planet = planet;
            this.fromUT = fromUT;
            this.furtherDeg = furtherDeg;
        }

        public IMoonWindowAim InWindow(double arrivalShiftSeconds)
        {
            IMoonWindowAim inner = moon.InWindow(arrivalShiftSeconds);
            if (windows.TryGetValue(inner, out Window known))
                return known;
            if (windows.Count >= WindowsKept)
                windows.Clear();
            return windows[inner] = new Window(this, inner);
        }

        public IEnumerable<double> TellsApart => moon.TellsApart.Concat(new[] { fromUT, furtherDeg });

        public override string ToString() => moon + " and laps left out over the ground";

        private sealed class Window : IMoonWindowAim
        {
            private readonly LevelOrbitAim owner;
            private readonly IMoonWindowAim inner;
            // By recording: what the aim before the cut made of it, and that with the part after the cut turned.
            private readonly Dictionary<string, KeyValuePair<IPlaybackTrajectory, IPlaybackTrajectory>> turned =
                new Dictionary<string, KeyValuePair<IPlaybackTrajectory, IPlaybackTrajectory>>(StringComparer.Ordinal);

            internal Window(LevelOrbitAim owner, IMoonWindowAim inner)
            {
                this.owner = owner;
                this.inner = inner;
            }

            public IReadOnlyList<double> OnlyTurns => inner.OnlyTurns;
            public bool Meets(double pathDeg) => inner.Meets(pathDeg);
            public bool Reaches(double pathDeg) => inner.Reaches(pathDeg);
            public double SharpestEdgeStep(double pathDeg) => inner.SharpestEdgeStep(pathDeg);
            public TurnedBodies BodiesAt(string planet, double pathDeg) => inner.BodiesAt(planet, pathDeg);
            public bool MissesTheStation(double pathDeg) => inner.MissesTheStation(pathDeg);

            public double WayOnExtraDegrees(double pathDeg, out double fromUT)
            {
                fromUT = owner.fromUT;
                return pathDeg == 0.0 ? 0.0 : owner.furtherDeg;
            }

            public string Describe(double pathDeg) => inner.Describe(pathDeg)
                + " landsWithinALap from=" + owner.fromUT.ToString("F1", CultureInfo.InvariantCulture)
                + " further=" + owner.furtherDeg.ToString("F3", CultureInfo.InvariantCulture);

            public List<OrbitSegment> PutInto(List<OrbitSegment> orbits, string recordingId, double pathDeg)
            {
                List<OrbitSegment> aimed = inner.PutInto(orbits, recordingId, pathDeg);
                return aimed == null || pathDeg == 0.0 ? aimed
                    : OrbitArrivalTurn.TurnPieceSurface(
                        Split(aimed, owner.fromUT), null, null, owner.planet, owner.furtherDeg, 0.0, fromUT: owner.fromUT).Segments;
            }

            public IPlaybackTrajectory TrajectoryOf(IPlaybackTrajectory recorded, double pathDeg)
            {
                IPlaybackTrajectory aimed = inner.TrajectoryOf(recorded, pathDeg);
                if (recorded?.RecordingId == null || pathDeg == 0.0 || !(recorded.EndUT > owner.fromUT))
                    return aimed;
                if (turned.TryGetValue(recorded.RecordingId, out KeyValuePair<IPlaybackTrajectory, IPlaybackTrajectory> known)
                    && ReferenceEquals(known.Key, aimed))
                    return known.Value;
                IPlaybackTrajectory result = AfterTheCut(aimed);
                turned[recorded.RecordingId] = new KeyValuePair<IPlaybackTrajectory, IPlaybackTrajectory>(aimed, result);
                return result;
            }

            // The playback turns a fall to the ground with the ground itself.
            private IPlaybackTrajectory AfterTheCut(IPlaybackTrajectory flown)
            {
                List<TrackSection> sections = flown.TrackSections?.ConvertAll(s =>
                    s.checkpoints != null && s.checkpoints.Exists(c => Spans(c, owner.fromUT)) ? s.WithLaunchOrbits(Split(s.checkpoints, owner.fromUT)) : s);
                string fallsOn = OrbitArrivalTurn.GroundTailBody(flown.TerminalStateValue, flown.OrbitSegments);
                OrbitArrivalTurn.TurnedPieceSurface surface = OrbitArrivalTurn.TurnPieceSurface(
                    Split(flown.OrbitSegments, owner.fromUT), sections, null, owner.planet, owner.furtherDeg, 0.0, fallsOn, fromUT: owner.fromUT);
                surface.Sections = surface.Sections ?? flown.TrackSections;
                surface.Points = flown.Points;
                if (fallsOn == null && string.Equals(flown.TerminalOrbitBody, owner.planet, StringComparison.Ordinal))
                    surface.TerminalTurn = TrajectoryMath.AxisTurn.About(new Vector3d(0.0, 0.0, 1.0), owner.furtherDeg);
                return new ReaimedPieceTrajectory(flown, surface, 0.0, default(TurnedBodies));
            }
        }

        private static bool Spans(in OrbitSegment orbit, double ut) => orbit.startUT < ut && orbit.endUT > ut;

        // The same orbits with none that goes on over that instant.
        private static List<OrbitSegment> Split(IReadOnlyList<OrbitSegment> orbits, double ut)
        {
            var result = new List<OrbitSegment>();
            for (int i = 0; orbits != null && i < orbits.Count; i++)
            {
                OrbitSegment first = orbits[i], second = orbits[i];
                if (Spans(first, ut))
                {
                    first.endUT = ut;
                    second.startUT = ut;
                    result.Add(first);
                }
                result.Add(second);
            }
            return result;
        }
    }
}
