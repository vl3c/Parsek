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

        private readonly MoonArrivalAim outer, inner;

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

        /// <summary>What was flown round the outer moon turns with the path.</summary>
        internal double MoonExtraDegrees(double pathDeg) => inner.MoonExtraDegrees(pathDeg);

        double IMoonAim.MoonExtraDegrees(double arrivalShiftSeconds, double pathDeg) => MoonExtraDegrees(pathDeg);

        // Nothing waits on the way: the path turns by one angle up to the moon.
        double IMoonAim.WayOnExtraDegrees(double arrivalShiftSeconds, double pathDeg, out double fromUT)
        {
            fromUT = double.NaN;
            return 0.0;
        }

        public bool Meets(double arrivalShiftSeconds, double pathDeg)
            => outer.Meets(arrivalShiftSeconds, pathDeg) && inner.Meets(arrivalShiftSeconds, pathDeg);

        public bool Reaches(double arrivalShiftSeconds, double pathDeg)
            => outer.Reaches(arrivalShiftSeconds, pathDeg) && inner.Reaches(arrivalShiftSeconds, pathDeg);

        public List<OrbitSegment> PutInto(
            List<OrbitSegment> turned, string recordingId, double arrivalShiftSeconds, double pathDeg)
            => inner.PutInto(outer.PutInto(turned, recordingId, arrivalShiftSeconds, pathDeg),
                recordingId, arrivalShiftSeconds, pathDeg);

        public IPlaybackTrajectory TrajectoryOf(
            IPlaybackTrajectory recorded, double arrivalShiftSeconds, double pathDeg)
            => inner.TrajectoryOf(outer.TrajectoryOf(recorded, arrivalShiftSeconds, pathDeg), arrivalShiftSeconds, pathDeg);

        public IEnumerable<double> TellsApart => outer.TellsApart.Concat(inner.TellsApart);

        public string Describe(double arrivalShiftSeconds, double pathDeg)
            => outer.Describe(arrivalShiftSeconds, pathDeg) + ", " + inner.Describe(arrivalShiftSeconds, pathDeg);

        public override string ToString() => outer + ", " + inner;
    }
}
