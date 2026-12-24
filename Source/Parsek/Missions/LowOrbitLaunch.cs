using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    // The launches of a flight from the ground by a low, round orbit to a station round the same planet
    // (owner ruling 2026-12-24, "Yes, at any point"; docs/dev/route-and-loop-rules.md section 2). The ship
    // leaves that orbit later than recorded, by less than a lap (LowOrbitWait), and what it flies from there on
    // is turned about the planet's axis by one angle for the whole launch:
    //   - to a round, level station at any place of its orbit, so a launch can leave at any time;
    //   - to a stretched or tilted one at the recorded place of its orbit, once a lap of it, not turned at all.
    // A landing after it waits once more, until its place is back under the ship (LandingAfterLaps), and is
    // flown turned with the ground again.
    //
    // The angle is read off the launch itself, its time and its wait, never off the station: a ship on its way
    // flies on as it left when the station is read anew. Pure.
    internal sealed class LowOrbitLaunch : LowOrbitMeeting
    {
        /// <summary>The arrivals tried for a station that can be met anywhere on its orbit are this far
        /// apart: how much later than it could a launch leaves at the most.</summary>
        internal const double AnywhereStepSeconds = 30.0;

        // Points of the station's orbit, and starts within one day, that are looked at.
        private const int PlaceSamples = 36;
        private const int DelaySamples = 24;
        private const int MaxStepsPerDelay = 4096;
        // Which launches bring a landing place back changes from day to day.
        private const int LandingDelayDays = 200;

        private readonly StationOverhead passes;
        private readonly double toleranceSeconds;
        private readonly double lateLimitSeconds;
        private readonly double daySeconds;

        /// <summary>The launch <paramref name="offsetSeconds"/> behind the clock: how long after the recorded one
        /// it left, and its wait.</summary>
        internal delegate bool LaunchQuery(double offsetSeconds, out double leavesAfterSeconds, out double waitSeconds);

        /// <summary>Set by the schedule that flies these launches: the path is turned by another angle on
        /// each.</summary>
        internal LaunchQuery LaunchBehind { private get; set; }

        /// <summary>True when the station can be met at any place of its orbit.</summary>
        internal bool Anywhere { get; }

        /// <summary>What a landing after the station does with the ground; empty without one.</summary>
        internal LandingAfterLaps Landing { get; }

        /// <summary>The turn of a ship that stays in orbit when the others land.</summary>
        internal LoopPathTurn PathTurnInOrbit { get; }

        internal override double MoveSlackSeconds => 1.0;

        private LowOrbitLaunch(
            LowOrbitWait lowOrbit, StationOverhead passes, double toleranceSeconds, double lateLimitSeconds, double daySeconds,
            LowOrbitCompanions companions, LandingAfterLaps landing)
            : base(lowOrbit, daySeconds, companions)
        {
            this.passes = passes;
            this.toleranceSeconds = toleranceSeconds;
            this.lateLimitSeconds = lateLimitSeconds;
            this.daySeconds = daySeconds;
            Landing = landing ?? new LandingAfterLaps();
            Anywhere = IsMetAnywhere();
            PeriodSeconds = Anywhere ? AnywhereStepSeconds : passes.PeriodSeconds;
            BiasSeconds = Anywhere ? 0.0 : passes.BiasSeconds;
            PathTurnInOrbit = new LoopPathTurn(
                new Dictionary<string, double>(StringComparer.Ordinal) { { lowOrbit.BodyName, 1.0 } }, OverTheGround)
                .From(lowOrbit.LeaveUT);
            PathTurn = Landing.Wait == null ? PathTurnInOrbit : PathTurnInOrbit.Until(Landing.TurnsFromUT);
        }

        /// <summary>
        /// The launches that wait in <paramref name="lowOrbit"/> for the live station, or null with
        /// <paramref name="reason"/>. <paramref name="biasSeconds"/> is how far ahead of the recording the
        /// station is, <paramref name="toleranceSeconds"/> and <paramref name="lateLimitSeconds"/> how early and
        /// late it may pass, and <paramref name="leadSeconds"/> the stretch before the meeting the ship has to
        /// move across to it, all as for a flight straight up (<see cref="StationOverhead"/>). Pure.
        /// </summary>
        internal static LowOrbitLaunch TryBuild(
            LowOrbitWait lowOrbit, in StationMeetingPoint meeting, in StationLiveOrbit live,
            in TrajectoryMath.BoundaryFrame.BodyRotation planet, double biasSeconds, double toleranceSeconds,
            double lateLimitSeconds, double leadSeconds, out string reason,
            LowOrbitCompanions companions = null, LandingAfterLaps landing = null)
        {
            if (!planet.Rotates || !(Math.Abs(planet.RotationPeriod) > 0.0))
            {
                reason = "the body does not turn";
                return null;
            }
            // A path that keeps its place in space: the station comes by once a lap.
            TrajectoryMath.BoundaryFrame.BodyRotation still = planet;
            still.RotationPeriod = double.MaxValue;
            StationOverhead passes = StationOverhead.TryBuild(
                meeting, live, still, biasSeconds, toleranceSeconds, leadSeconds, out reason, lateLimitSeconds);
            return passes == null ? null
                : new LowOrbitLaunch(lowOrbit, passes, toleranceSeconds, lateLimitSeconds, planet.RotationPeriod, companions, landing);
        }

        private bool IsMetAnywhere()
        {
            for (int i = 0; i < PlaceSamples; i++)
            {
                double offset = i * passes.PeriodSeconds / PlaceSamples;
                if (double.IsNaN(passes.LeftoverOrNaN(offset, passes.TurnToStation(offset))))
                    return false;
            }
            return true;
        }

        protected override bool TryReadArrival(long step, out double arrives, out double leftover)
        {
            arrives = step * PeriodSeconds - BiasSeconds;
            leftover = LeftoverOrNaN(arrives);
            return leftover <= toleranceSeconds && -leftover <= lateLimitSeconds;
        }

        protected override double TurnForArrival(double arrivesAfterSeconds)
            => Anywhere ? passes.TurnToStation(arrivesAfterSeconds) : 0.0;

        // Read back from the wait, so that a kept launch does not ask the station.
        protected override double TurnInTheWait(double leavesAfterSeconds, double seconds) => LowOrbit.TurnAfter(seconds);

        internal override double LeftoverOf(double leavesAfterSeconds, double waitSeconds)
            => passes.LeftoverOrNaN(leavesAfterSeconds + waitSeconds, TurnRadians(leavesAfterSeconds, waitSeconds));

        internal override bool TryReadLaunch(long step, out Launch launch)
        {
            if (!base.TryReadLaunch(step, out launch))
                return false;
            launch.LandingSeconds = LandingSeconds(launch.Wait?.Seconds ?? 0.0);
            return !double.IsNaN(launch.LandingSeconds);
        }

        // How far the path of such a launch is turned from its wait to its landing.
        private double TurnRadians(double leavesAfterSeconds, double waitSeconds)
            => groundRate * leavesAfterSeconds + LowOrbit.TurnAfter(waitSeconds);

        /// <summary>The same as the seconds the planet takes to turn that far. Pure.</summary>
        internal double TurnedSeconds(double leavesAfterSeconds, double waitSeconds)
            => TurnRadians(leavesAfterSeconds, waitSeconds) / groundRate;

        // The path's turn over the ground's, for whatever is drawn this far behind the clock after the wait.
        private double OverTheGround(double offsetSeconds)
            => Math.Abs(offsetSeconds) >= 1.0 && LaunchBehind != null
                && LaunchBehind(offsetSeconds, out double leavesAfter, out double wait)
                    ? TurnedSeconds(leavesAfter, wait) / offsetSeconds : 1.0;

        /// <summary>The wait before the landing of a launch that waited <paramref name="waitSeconds"/>: 0 without a
        /// landing, not a number when none brings its place back. The path took so much of the planet's turning
        /// too much or too little. Pure.</summary>
        internal double LandingSeconds(double waitSeconds)
            => Landing.Wait == null || !(waitSeconds > 0.0) ? 0.0
                : Landing.Wait.TryRead(waitSeconds - LowOrbit.TurnAfter(waitSeconds) / groundRate, out double seconds, out _)
                    ? seconds : double.NaN;

        public override bool TryReadPass(double offsetSeconds, out double leftoverSeconds, out double missMeters)
        {
            leftoverSeconds = LeftoverOrNaN(offsetSeconds);
            missMeters = double.NaN;
            return !double.IsNaN(leftoverSeconds);
        }

        public override double LeftoverOrNaN(double offsetSeconds)
            => passes.LeftoverOrNaN(offsetSeconds, TurnForArrival(offsetSeconds));

        /// <summary>How long after it could leave a ship is at the station, on the average over the starts of
        /// one day, less the flight as recorded; with a landing after it, how long until the ship is down, over the starts of many days.
        /// Pure.</summary>
        internal double MeanDelaySeconds()
        {
            int samples = Landing.Wait == null ? DelaySamples : 8 * DelaySamples;
            double sum = 0.0, days = Math.Abs(daySeconds) * (Landing.Wait == null ? 1 : LandingDelayDays);
            for (int i = 0; i < samples; i++)
            {
                double from = i * days / samples;
                long k = PhaseGrid.Ceil(from, -BiasSeconds, PeriodSeconds), last = k + MaxStepsPerDelay;
                Launch launch;
                while (!TryReadLaunch(k, out launch) || !(launch.LeavesAfterSeconds >= from))
                    if (++k > last)
                        return double.PositiveInfinity;
                sum += launch.ArrivesAfterSeconds - from + launch.LandingSeconds;
            }
            return sum / samples;
        }

        public override string ToString()
        {
            var ic = CultureInfo.InvariantCulture;
            return "arrivals every=" + PeriodSeconds.ToString("F2", ic) + "s bias=" + BiasSeconds.ToString("F2", ic)
                + "s " + (Anywhere ? "anywhere on its orbit" : "at the recorded place") + " low orbit=[" + LowOrbit + ", "
                + Companions + "] landing=[" + (Landing.Wait?.ToString() ?? "none") + "]";
        }
    }
}
