using System;
using System.Collections.Generic;
using System.Globalization;
using TwoBodyOrbit = Parsek.BallisticExtrapolator.TwoBodyOrbit;

namespace Parsek.Reaim
{
    /// <summary>
    /// How far a flight between a moon and its planet is turned about the planet's pole when it is flown later: as far as
    /// the moon has gone round where the ship crosses the edge of its space. Everything of such a flight that is drawn in
    /// space keeps its place against the moon then. Pure.
    /// </summary>
    internal sealed class MoonCarriedTurn
    {
        private readonly TwoBodyOrbit orbit;
        private readonly Vector3d recorded;
        private readonly double crossingUT, reachMeters;

        /// <summary>The moon's lap in the place of a ground's day, negative against the planet's own way round: how
        /// the path turns on the average.</summary>
        internal TrajectoryMath.BoundaryFrame.BodyRotation TurnsAs { get; }
        /// <summary>The moon itself.</summary>
        internal TrajectoryMath.BoundaryFrame.BodyRotation Moon { get; }
        internal TrajectoryMath.BoundaryFrame.BodyRotation Planet { get; }

        private MoonCarriedTurn(in TwoBodyOrbit orbit, in TrajectoryMath.BoundaryFrame.BodyRotation moon,
            in TrajectoryMath.BoundaryFrame.BodyRotation planet, in TrajectoryMath.BoundaryFrame.BodyRotation turnsAs, double crossingUT, double reachMeters)
        {
            this.orbit = orbit;
            this.crossingUT = crossingUT;
            this.reachMeters = reachMeters;
            Moon = moon;
            Planet = planet;
            TurnsAs = turnsAs;
            recorded = orbit.GetPositionAtUT(crossingUT);
        }

        /// <summary>The turn of a flight that crosses the edge of <paramref name="moon"/>'s space at
        /// <paramref name="crossingUT"/>; null when the moon's orbit cannot be read.</summary>
        internal static MoonCarriedTurn TryRead(
            in StationLiveOrbit moonOrbit, in TrajectoryMath.BoundaryFrame.BodyRotation moon,
            in TrajectoryMath.BoundaryFrame.BodyRotation planet, double crossingUT, double reachMeters)
        {
            if (!moonOrbit.Found || double.IsNaN(crossingUT) || !(reachMeters > 0.0) || !(moonOrbit.Elements.eccentricity < 1.0)
                || !TwoBodyOrbit.TryCreateFromSegmentStoredFrame(moonOrbit.Elements, planet.GravParameter, out TwoBodyOrbit orbit)
                || !(orbit.Period > 0.0))
                return null;
            TrajectoryMath.BoundaryFrame.BodyRotation turnsAs = moon;
            turnsAs.Rotates = true;
            turnsAs.RotationPeriod = Math.Abs(moonOrbit.Elements.inclination) > 90.0 ? -orbit.Period : orbit.Period;
            return new MoonCarriedTurn(orbit, moon, planet, turnsAs, crossingUT, reachMeters);
        }

        /// <summary>Where the moon stands at <paramref name="ut"/>, about its planet.</summary>
        internal void StateAt(double ut, out Vector3d position, out Vector3d velocity) => orbit.GetStateAtUT(ut, out position, out velocity);

        /// <summary>The turn of a flight so much later than the recorded one, whole turns aside.</summary>
        internal double Radians(double offsetSeconds)
        {
            Vector3d at = orbit.GetPositionAtUT(crossingUT + offsetSeconds);
            return Math.Atan2(recorded.x * at.y - recorded.y * at.x, recorded.x * at.x + recorded.y * at.y);
        }

        /// <summary>Everything the turn is worked out from, for a cache key.</summary>
        internal void AddKeyTo(List<double> key)
        {
            Vector3d after = orbit.GetPositionAtUT(crossingUT + 0.2 * orbit.Period);
            key.AddRange(new[] { crossingUT, reachMeters, orbit.Period, recorded.x, recorded.y, recorded.z, after.x, after.y, after.z });
        }

        internal double Degrees(double offsetSeconds) => Radians(offsetSeconds) * 180.0 / Math.PI;

        /// <summary>How far the moon then is from its place on the turned path, as a share of the reach of its gravity: the
        /// path steps by that much at the edge of its space. A moon on a stretched or tilted orbit is off it.</summary>
        internal double MissShare(double offsetSeconds)
            => (orbit.GetPositionAtUT(crossingUT + offsetSeconds)
                    - TrajectoryMath.AxisTurn.About(new Vector3d(0.0, 0.0, 1.0), Degrees(offsetSeconds)).Rotate(recorded)).magnitude
                / reachMeters;

        private const int PlacesOnTheLap = 72;

        /// <summary>Whether the moon leaves the turned path by more than the reach of its own gravity somewhere on its lap: one on
        /// a tilted or much stretched orbit (Minmus, Gilly, Pol, Bop) is then hardly ever in place.</summary>
        internal bool LosesTheMoon()
        {
            for (int i = 1; i < PlacesOnTheLap; i++)
                if (MissShare(i * orbit.Period / PlacesOnTheLap) > 1.0)
                    return true;
            return false;
        }
    }

    /// <summary>
    /// The launches of a flight from a station of a moon to one of its planet, or back, before it goes on to another planet
    /// (docs/dev/route-and-loop-rules.md section 9): turned with the moon (<see cref="MoonCarriedTurn"/>) it leaves the first
    /// station from its turned place, finds the second in time at the dock, and the moon in its place at the edge between.
    /// That comes round once in so many laps of the first. Pure.
    /// </summary>
    internal sealed class MoonCarriedLeg
    {
        /// <summary>The largest step at the edge of the moon's space, as a share of its reach: as good as unbroken
        /// (<see cref="MoonTurn.SeamlessShareOfReach"/>), with room for what the two stations add.</summary>
        internal const double MostMissShare = 0.8 * MoonTurn.SeamlessShareOfReach;

        // The passes of the first station read for the longest wait: over 15 years of six-hour days for a low one.
        private const int PassesRead = 60000;
        // Once in dozens of years a line-up is further off than any of those: it is waited for as long as twice that.
        private const double LongestSearched = 2.0;
        private const int PassesForTheMargin = 64;

        // Each answer is read over thousands of passes, and a route builds its flight again for every ship and at every change.
        private sealed class Answers
        {
            internal double LongestGap, MeanGap;
            internal readonly Dictionary<double, double> LastBefore = new Dictionary<double, double>();
        }

        private const int MostKnown = 16, MostLaunchesKnown = 256;
        private static readonly Dictionary<string, Answers> known = new Dictionary<string, Answers>();
        private readonly Answers answers;

        private readonly StationOverhead first, second;
        private readonly MoonCarriedTurn turn;
        private readonly double secondMarginSeconds;

        /// <summary>The longest time between two launches in <see cref="PassesRead"/> passes; infinite for fewer than two.</summary>
        internal double LongestGapSeconds { get; }
        /// <summary>The same on the average.</summary>
        internal double MeanGapSeconds { get; }

        /// <param name="first">The passes of the station the flight leaves over its turned place.</param>
        /// <param name="second">Those of the station it docks with.</param>
        /// <param name="secondToleranceSeconds">How early or late that one may be.</param>
        internal MoonCarriedLeg(StationOverhead first, StationOverhead second, double secondToleranceSeconds, MoonCarriedTurn turn)
        {
            this.first = first;
            this.second = second;
            this.turn = turn;
            // The exact passes lie off the even steps by what the orbits' stretch does: how far, at most.
            double off = 0.0;
            for (int k = 0; k < PassesForTheMargin; k++)
            {
                double at = second.ExactPass(k, out bool usable);
                if (usable)
                    off = Math.Max(off, Math.Abs(at - (k * second.PeriodSeconds - second.BiasSeconds)));
            }
            secondMarginSeconds = 1.5 * off + secondToleranceSeconds * Math.Abs(second.CatchUp) + 1.0;
            string key = Key();
            if (!known.TryGetValue(key, out answers))
            {
                if (known.Count >= MostKnown)
                    known.Clear();
                known[key] = answers = ReadGaps();
            }
            LongestGapSeconds = answers.LongestGap;
            MeanGapSeconds = answers.MeanGap;
        }

        private string Key()
        {
            var key = new List<double> { secondMarginSeconds };
            first.AddKeyTo(key);
            second.AddKeyTo(key);
            turn.AddKeyTo(key);
            return string.Join(" ", key.ConvertAll(v => v.ToString("R", CultureInfo.InvariantCulture)));
        }

        // The longest and the mean time between two launches.
        private Answers ReadGaps()
        {
            double begun = -first.BiasSeconds, end = PassesRead * first.PeriodSeconds - first.BiasSeconds, last = begun, longest = 0.0;
            int found = 0;
            for (int k = 0; k < PassesRead; k++)
            {
                double at = At(k);
                if (double.IsNaN(at))
                    continue;
                longest = Math.Max(longest, at - last);
                last = at;
                found++;
            }
            // The time after the last one counts too: far apart they may be further so past what was read.
            return found > 1 ? new Answers { LongestGap = Math.Max(longest, end - last), MeanGap = (end - begun) / found }
                : new Answers { LongestGap = double.PositiveInfinity, MeanGap = double.PositiveInfinity };
        }

        // The launch of the first station's pass k, or not a number when it does not find the second one and the moon in place.
        private double At(long k)
        {
            double even = k * first.PeriodSeconds - first.BiasSeconds;
            // Asked cheaply first: nearly every pass fails here.
            if (Math.Abs(Math.IEEERemainder(even + second.BiasSeconds, second.PeriodSeconds)) > secondMarginSeconds + FirstOffSeconds)
                return double.NaN;
            double at = first.ExactPass(k, out bool usable);
            return usable && second.IsInTime(second.LeftoverOrNaN(at)) && turn.MissShare(at) <= MostMissShare ? at : double.NaN;
        }

        // How far an exact pass of the first may lie off its even step.
        private double FirstOffSeconds => firstOff ?? (firstOff = ReadFirstOff()).Value;
        private double? firstOff;

        private double ReadFirstOff()
        {
            double off = 0.0;
            for (int k = 0; k < PassesForTheMargin; k++)
            {
                double at = first.ExactPass(k, out bool usable);
                if (usable)
                    off = Math.Max(off, Math.Abs(at - (k * first.PeriodSeconds - first.BiasSeconds)));
            }
            return 1.5 * off;
        }

        /// <summary>The last launch at or before <paramref name="offsetSeconds"/>; the last pass of the first station when none
        /// comes within <see cref="LongestSearched"/> times <see cref="LongestGapSeconds"/>.</summary>
        internal double LastBefore(double offsetSeconds)
        {
            if (answers.LastBefore.TryGetValue(offsetSeconds, out double last))
                return last;
            if (answers.LastBefore.Count >= MostLaunchesKnown)
                answers.LastBefore.Clear();
            return answers.LastBefore[offsetSeconds] = ReadLastBefore(offsetSeconds);
        }

        private double ReadLastBefore(double offsetSeconds)
        {
            double earliest = offsetSeconds - LongestSearched * LongestGapSeconds;
            long from = (long)Math.Floor((offsetSeconds + FirstOffSeconds + first.BiasSeconds) / first.PeriodSeconds) + 1;
            for (long k = from; k * first.PeriodSeconds - first.BiasSeconds >= earliest - first.PeriodSeconds; k--)
            {
                double at = At(k);
                if (at <= offsetSeconds && at >= earliest)
                    return at;
            }
            return first.LastPassBefore(offsetSeconds);
        }

        /// <summary>How well a launch lines up: how late the second station is at the dock and how far the moon is off its turned
        /// place, each with what is allowed. For the log: near a limit another build may take another launch.</summary>
        internal string DescribeLineUp(double offsetSeconds)
        {
            var ic = CultureInfo.InvariantCulture;
            return "second station late=" + second.LeftoverOrNaN(offsetSeconds).ToString("F3", ic) + "s of " + second.ToleranceSeconds.ToString("F3", ic)
                + "s, moon off=" + turn.MissShare(offsetSeconds).ToString("F5", ic) + " of " + MostMissShare.ToString("F5", ic);
        }

        public override string ToString()
        {
            var ic = CultureInfo.InvariantCulture;
            return "with " + turn.Moon.BodyName + ": from [" + first + "] to [" + second + "] every " + MeanGapSeconds.ToString("F0", ic)
                + "s, at most " + LongestGapSeconds.ToString("F0", ic) + "s";
        }
    }
}
