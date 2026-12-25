using System;

namespace Parsek
{
    // When two stations line up as they did on the recorded flight, for a ship that leaves the first
    // one a whole number of its laps later. Stepping lap by lap finds it too, but two stations on
    // nearly equal orbits line up once in years: that is ten thousands of steps in every unit build,
    // and no number of steps shows that they never do. Pure arithmetic.
    internal static class StationLineUp
    {
        /// <summary>No step within reach.</summary>
        internal const long Never = -1;

        // The largest step count that still multiplies out exactly enough (k * lap, in seconds).
        private const double MostSteps = 1e9;

        // Kept clear of the tolerance's edge, so that the caller's own sum never lands outside it.
        private const double EdgeSeconds = 1e-6;

        // Two errors this close are equal (ClosestStep).
        private const double ClosestSeconds = 1e-3;

        // Two laps this close are one.
        private const double SameLapShare = 1e-15;

        private const int MostLevels = 64;

        /// <summary>
        /// The smallest k at or after <paramref name="fromStep"/> with
        /// <c>|k * lapSeconds + offsetSeconds|</c>, wrapped by <paramref name="periodSeconds"/>, inside
        /// <paramref name="toleranceSeconds"/>; <see cref="Never"/> for none within reach or an
        /// unusable value.
        /// </summary>
        internal static long FirstStep(
            long fromStep, double lapSeconds, double periodSeconds, double offsetSeconds, double toleranceSeconds)
        {
            if (!Usable(lapSeconds, periodSeconds, toleranceSeconds) || !IsFinite(offsetSeconds)
                || Math.Abs((double)fromStep) > MostSteps)
                return Never;
            double half = toleranceSeconds - EdgeSeconds;
            if (2.0 * half >= periodSeconds)
                return fromStep;
            double steps = StepsInto(
                Mod(lapSeconds, periodSeconds), periodSeconds,
                Mod(fromStep * lapSeconds + offsetSeconds + half, periodSeconds), 2.0 * half, 0);
            return steps >= 0.0 && steps <= MostSteps ? fromStep + (long)steps : Never;
        }

        /// <summary>
        /// The step of <paramref name="fromStep"/> to <paramref name="toStep"/> with the smallest
        /// <c>|k * lapSeconds + offsetSeconds|</c>, wrapped by <paramref name="periodSeconds"/>; the
        /// earliest one where several are equal. No other step is closer by more than a
        /// millisecond: over years of laps the sums themselves are not much finer. <see cref="Never"/>
        /// for no step or an unusable value.
        /// </summary>
        internal static long ClosestStep(
            long fromStep, long toStep, double lapSeconds, double periodSeconds, double offsetSeconds)
        {
            if (toStep < fromStep || !Usable(lapSeconds, periodSeconds, ClosestSeconds) || !IsFinite(offsetSeconds)
                || Math.Abs((double)fromStep) > MostSteps)
                return Never;
            double ErrorAt(long k) => Math.Abs(PhaseGrid.SignedWrap(k * lapSeconds + offsetSeconds, periodSeconds));
            long best = fromStep;
            double none = 0.0, error = ErrorAt(best);
            bool TryCloser(double within)
            {
                long k = FirstStep(fromStep, lapSeconds, periodSeconds, offsetSeconds, within);
                // Near an exact ratio of the laps the sums round, and the step found may be no closer.
                if (k == Never || k > toStep || !(ErrorAt(k) < error))
                    return false;
                best = k;
                error = ErrorAt(k);
                return true;
            }
            // "Is any closer at all" is mostly answered at once: stations drifting apart are closest now.
            // Halving in between ends it where each answer is only a little better than the last.
            while (TryCloser(error - ClosestSeconds))
            {
                double middle = 0.5 * (none + error);
                if (!TryCloser(middle))
                    none = middle;
            }
            return best;
        }

        /// <summary>
        /// The longest the ship can have to wait for the next line-up, whenever it asks: seconds,
        /// infinite when they line up once at most. It reads the two laps and the tolerance and not
        /// where the stations are, so a run of launches is timed one way or the other as a whole.
        /// </summary>
        internal static double LongestWaitSeconds(double lapSeconds, double periodSeconds, double toleranceSeconds)
        {
            if (!Usable(lapSeconds, periodSeconds, toleranceSeconds))
                return double.PositiveInfinity;
            double width = 2.0 * (toleranceSeconds - EdgeSeconds);
            if (width >= periodSeconds)
                return lapSeconds;
            // Three gaps: from a line-up the next one is one of two returns away, that of the early
            // edge or that of the late edge of the tolerance, or both together.
            double lap = Mod(lapSeconds, periodSeconds);
            if (Math.Min(lap, periodSeconds - lap) <= periodSeconds * SameLapShare)
                return double.PositiveInfinity; // They stand as they stand: always lined up, or never.
            double early = StepsInto(lap, periodSeconds, lap, width, 0);
            double late = StepsInto(lap, periodSeconds, Mod(width + lap, periodSeconds), width, 0);
            return early >= 0.0 && late >= 0.0 && early + late <= MostSteps
                ? (early + late + 2.0) * lapSeconds : double.PositiveInfinity;
        }

        // The smallest j >= 0 with (at + j * step) mod period in [0, width]; -1 for none. Going round,
        // the ship enters the circle's first `step` seconds once per turn, and from turn to turn that
        // entry moves by a fixed step of its own: the same question on a smaller circle.
        private static double StepsInto(double step, double period, double at, double width, int level)
        {
            if (at <= width)
                return 0.0;
            if (level > MostLevels || !(step > period * SameLapShare))
                return -1.0;
            if (2.0 * step > period)
                return StepsInto(period - step, period, Mod(width - at, period), width, level + 1);
            double turns = 1.0;
            double entry = at + Math.Ceiling((period - at) / step) * step - period;
            if (entry > width)
            {
                double more = StepsInto(Mod(-period, step), step, Mod(entry, step), width, level + 1);
                if (more < 0.0)
                    return -1.0;
                turns += more;
                entry = Mod(entry - more * Mod(period, step), step);
            }
            return Math.Round((turns * period + entry - at) / step);
        }

        private static double Mod(double value, double period)
        {
            double m = value % period;
            if (m < 0.0)
                m += period;
            return m >= period ? 0.0 : m;
        }

        private static bool Usable(double lap, double period, double tolerance)
            => IsFinite(lap) && lap > 0.0 && IsFinite(period) && period > 0.0
                && IsFinite(tolerance) && tolerance > EdgeSeconds;

        private static bool IsFinite(double v) => !double.IsNaN(v) && !double.IsInfinity(v);
    }
}
