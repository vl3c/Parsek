using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.Reaim;

namespace Parsek
{
    /// <summary>
    /// The two moons a flight round the Sun ends at when the last one goes round another (Tal, round Wal): one
    /// <see cref="MoonArrivalAim"/> for each, on one turn of the whole path. The clock can suit one of them
    /// exactly, and that is the inner one, whose space is small and whose round is short: the ships arrive when it
    /// stands over the turned path, in the round of it that has the outer moon nearest to its own place there.
    /// The outer moon then stands up to half a round of the inner one off, and the ships are aimed at it on their
    /// coast through the planet's space.
    /// <para>So the clock of a turn hangs on when the window arrives, which one moon's does not.</para>
    /// </summary>
    internal sealed class MoonOfAMoonArrivalAim : IMoonAim
    {
        // A wait this much under 0 is rounding.
        private const double RoundingSeconds = 1e-4;

        private const int WindowsKept = 64;

        private readonly MoonArrivalAim outer, inner;
        private readonly Dictionary<double, Window> windows = new Dictionary<double, Window>();

        internal MoonOfAMoonArrivalAim(MoonArrivalAim outer, MoonArrivalAim inner)
        {
            this.outer = outer;
            this.inner = inner;
            outer.MetLaterBy = inner.MetLaterBy = MetLaterBySeconds;
        }

        /// <summary>How much later than recorded the ships of a window meet both moons on a path turned by
        /// <paramref name="pathDeg"/>: within one round of the outer moon after they could at the earliest
        /// (<paramref name="arrivalShiftSeconds"/>), which is as long as the clock may wait. Pure.</summary>
        internal double MetLaterBySeconds(double arrivalShiftSeconds, double pathDeg)
        {
            double lap = outer.LapSeconds, step = inner.LapSeconds, earliest = arrivalShiftSeconds - RoundingSeconds;
            double inPlace = FirstFrom(earliest, outer.ClockDegrees(pathDeg) / 360.0 * lap, lap);
            double first = FirstFrom(earliest, inner.ClockDegrees(pathDeg) / 360.0 * step, step);
            double last = first + Math.Max(0.0, Math.Ceiling((earliest + lap - first) / step) - 1.0) * step;
            double nearest = Math.Max(first, Math.Min(last, first + Math.Round((inPlace - first) / step) * step));
            // The outer moon was in its place a round before too, and will be a round after.
            double best = OffPlace(first) < OffPlace(nearest) ? first : nearest;
            return OffPlace(last) < OffPlace(best) ? last : best;

            double OffPlace(double later) => Math.Abs(Math.IEEERemainder(later - inPlace, lap));
        }

        // The first of the times a whole number of periods from the given one that is not before the earliest.
        private static double FirstFrom(double earliest, double time, double period)
            => time + Math.Ceiling((earliest - time) / period) * period;

        /// <summary>The same as the clock counts it: the share of the outer moon's round that has gone by, in
        /// degrees. Pure.</summary>
        internal double ClockDegrees(double arrivalShiftSeconds, double pathDeg)
            => Math.IEEERemainder(MetLaterBySeconds(arrivalShiftSeconds, pathDeg), outer.LapSeconds) / outer.LapSeconds * 360.0;

        /// <summary>The turn that has the outer moon over the path when the clock has let it go on by so many
        /// degrees. Pure.</summary>
        internal double PathDegrees(double clockDeg) => outer.PathDegrees(clockDeg);

        public IMoonWindowAim InWindow(double arrivalShiftSeconds)
        {
            if (windows.TryGetValue(arrivalShiftSeconds, out Window known))
                return known;
            if (windows.Count >= WindowsKept)
                windows.Clear();
            return windows[arrivalShiftSeconds] = new Window(
                outer.MoonName, outer.InWindow(arrivalShiftSeconds), inner.InWindow(arrivalShiftSeconds));
        }

        public IEnumerable<double> TellsApart => outer.TellsApart.Concat(inner.TellsApart);

        public override string ToString() => outer + ", " + inner;

        /// <summary>The coasts at both moons in one window.</summary>
        private sealed class Window : IMoonWindowAim
        {
            private readonly string outerMoon;
            private readonly IMoonWindowAim outer, inner;

            internal Window(string outerMoon, IMoonWindowAim outer, IMoonWindowAim inner)
            {
                this.outerMoon = outerMoon;
                this.outer = outer;
                this.inner = inner;
            }

            public IReadOnlyList<double> OnlyTurns => null;

            public bool Meets(double pathDeg) => outer.Meets(pathDeg) && inner.Meets(pathDeg);

            public bool Reaches(double pathDeg) => outer.Reaches(pathDeg) && inner.Reaches(pathDeg);

            public double SharpestEdgeStep(double pathDeg)
                => Math.Max(outer.SharpestEdgeStep(pathDeg), inner.SharpestEdgeStep(pathDeg));

            public double OverTheLimit(double pathDeg)
                => Math.Max(outer.OverTheLimit(pathDeg), inner.OverTheLimit(pathDeg));

            // What was flown round the outer moon turns with the path.
            public TurnedBodies BodiesAt(string planet, double pathDeg)
            {
                TurnedBodies turned = inner.BodiesAt(planet, pathDeg);
                turned.OuterMoon = outerMoon;
                return turned;
            }

            // Nothing waits on the way: the path turns by one angle up to the moon.
            public double WayOnExtraDegrees(double pathDeg, out double fromUT)
            {
                fromUT = double.NaN;
                return 0.0;
            }

            public List<OrbitSegment> PutInto(List<OrbitSegment> turned, string recordingId, double pathDeg)
                => inner.PutInto(outer.PutInto(turned, recordingId, pathDeg), recordingId, pathDeg);

            public IPlaybackTrajectory TrajectoryOf(IPlaybackTrajectory recorded, double pathDeg)
                => inner.TrajectoryOf(outer.TrajectoryOf(recorded, pathDeg), pathDeg);

            public bool MissesTheStation(double pathDeg) => false;

            public string Describe(double pathDeg) => outer.Describe(pathDeg) + ", " + inner.Describe(pathDeg);
        }
    }
}
