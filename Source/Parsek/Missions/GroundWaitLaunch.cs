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
        private readonly double daySeconds;
        private readonly double holdUT;

        /// <summary>Waits at <paramref name="holdUT"/>, a recorded instant of the stay on the ground.</summary>
        internal GroundWaitLaunch(StationOverhead start, StationOverhead passes, double daySeconds, double holdUT)
            : base(null, daySeconds, null)
        {
            this.start = start;
            this.passes = passes;
            this.daySeconds = Math.Abs(daySeconds);
            this.holdUT = holdUT;
            PeriodSeconds = start.PeriodSeconds;
            BiasSeconds = start.BiasSeconds;
            PathTurn = LoopPathTurn.StandingAt(holdUT);
        }

        internal override long StepOf(double leavesAfterSeconds, double waitSeconds) => base.StepOf(leavesAfterSeconds, 0.0);

        internal override bool TryReadLaunch(long step, out Launch launch)
        {
            launch = default;
            if (!start.TryReadExactPass(step, out double leaves))
                return false;
            // Leaving on the next pass it is there as soon, so it waits docked.
            double most = start.TryReadExactPass(step + 1, out double next) ? next - leaves : daySeconds;
            for (long k = (long)Math.Floor((leaves + passes.BiasSeconds) / passes.PeriodSeconds); ; k++)
            {
                if (k * passes.PeriodSeconds - passes.BiasSeconds - leaves >= most + passes.PeriodSeconds)
                    return false;
                if (!passes.TryReadExactPass(k, out double arrives) || arrives < leaves)
                    continue;
                if (arrives - leaves >= most)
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
