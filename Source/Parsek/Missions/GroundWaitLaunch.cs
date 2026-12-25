using System;
using System.Globalization;

namespace Parsek
{
    // The launches of a flight from one station by the ground to another that no wait in the low orbit brings
    // there: it flew no round, level one on its way up, or the station it goes to is on a tilted or stretched
    // orbit (docs/dev/route-and-loop-rules.md, section 3). It leaves the first station when that passes over
    // the recorded ground, and stands on the ground until the other one passes as it did when the ship lifted
    // off. All of it is flown over the recorded ground (StationOverhead). Pure.
    internal sealed class GroundWaitLaunch : LowOrbitMeeting
    {
        private readonly StationOverhead start;
        private readonly StationOverhead passes;
        private readonly double holdUT;
        // The last pass found, for every leave from `soughtFrom` up to it.
        private double soughtFrom = double.NaN;
        private double foundAt = double.NaN;
        // Passes looked at in a row without a good one, so that the next launch does not ask them again.
        private long emptyFrom, emptyTo;

        // Passes of the station looked at for one launch; without a good one among them the launch is left out.
        private const int PassesPerLaunch = 4096;

        /// <summary>Waits at <paramref name="holdUT"/>, a recorded instant of the stay on the ground.</summary>
        internal GroundWaitLaunch(
            StationOverhead start, StationOverhead passes, double daySeconds, double holdUT, LowOrbitCompanions companions)
            : base(null, daySeconds, companions)
        {
            this.start = start;
            this.passes = passes;
            this.holdUT = holdUT;
            PeriodSeconds = start.PeriodSeconds;
            BiasSeconds = start.BiasSeconds;
            PathTurn = LoopPathTurn.StandingAt(holdUT);
        }

        internal override long StepOf(double leavesAfterSeconds, double waitSeconds) => base.StepOf(leavesAfterSeconds, 0.0);

        internal override bool TryReadLaunch(long step, out Launch launch)
        {
            launch = default;
            if (!start.TryReadExactPass(step, out double leaves) || !TryFindPass(leaves, out double arrives))
                return false;
            // Leaving on a later pass it is there as soon, so it waits docked.
            for (long k = step + 1; k * PeriodSeconds - BiasSeconds <= arrives + PeriodSeconds; k++)
                if (start.TryReadExactPass(k, out double later) && later <= arrives)
                    return false;
            launch.LeavesAfterSeconds = launch.ArrivesAfterSeconds = leaves;
            if (arrives - leaves > LoopTurnBack.MinSeconds)
            {
                TryWait(leaves, arrives - leaves, out launch.Wait);
                launch.ArrivesAfterSeconds = arrives;
            }
            launch.LeftoverSeconds = LeftoverOrNaN(launch.ArrivesAfterSeconds);
            return true;
        }

        // The first pass of the station it goes to, at or after `from`.
        private bool TryFindPass(double from, out double arrives)
        {
            if (from >= soughtFrom && from <= foundAt)
            {
                arrives = foundAt;
                return true;
            }
            long first = (long)Math.Floor((from + passes.BiasSeconds) / passes.PeriodSeconds);
            if (first < emptyFrom || first > emptyTo)
                emptyFrom = emptyTo = first;
            for (long k = emptyTo; k < first + PassesPerLaunch; k++)
            {
                if (!passes.TryReadExactPass(k, out arrives))
                {
                    if (k == emptyTo)
                        emptyTo++;
                    continue;
                }
                if (arrives < from)
                {
                    emptyFrom = emptyTo = k + 1;
                    continue;
                }
                soughtFrom = from;
                foundAt = arrives;
                return true;
            }
            arrives = double.NaN;
            return false;
        }

        internal override bool TryWait(double leavesAfterSeconds, double seconds, out LadderCircling wait)
        {
            wait = new LadderCircling(holdUT, 1, seconds, 0.0);
            return true;
        }

        protected override bool TryReadArrival(long step, out double arrivesAfterSeconds, out double leftoverSeconds)
        {
            bool read = TryReadLaunch(step, out Launch launch);
            arrivesAfterSeconds = launch.ArrivesAfterSeconds;
            leftoverSeconds = launch.LeftoverSeconds;
            return read;
        }

        protected override double TurnForArrival(double arrivesAfterSeconds) => groundRate * arrivesAfterSeconds;

        public override bool TryReadPass(double offsetSeconds, out double leftoverSeconds, out double missMeters)
            => passes.TryReadPass(offsetSeconds, out leftoverSeconds, out missMeters);

        public override double LeftoverOrNaN(double offsetSeconds) => passes.LeftoverOrNaN(offsetSeconds);

        public override string ToString()
        {
            var ic = CultureInfo.InvariantCulture;
            return "leaves its station every=" + PeriodSeconds.ToString("F2", ic) + "s waits on the ground at=" + holdUT.ToString("F2", ic)
                + " for " + passes;
        }
    }
}
