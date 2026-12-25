using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    // The launches of a flight from a station down to the ground of the body it goes round and up again to the
    // same station (docs/dev/route-and-loop-rules.md, section 3). It leaves when the station passes over the
    // recorded ground as it did; the station and the turned path then keep step for the whole flight, so the ship
    // comes down on its place and finds the station at every later dock, with nothing to wait for. Pure.
    internal sealed class SameStationLaunch : LowOrbitMeeting
    {
        private static readonly PathChange[] NoChanges = new PathChange[0];

        private readonly StationOverhead start;
        private readonly StationOverhead back;
        private readonly string bodyName;

        /// <summary><paramref name="start"/>: the station's passes over the place it is left at,
        /// <paramref name="back"/>: over the place of the dock with it after the ground.</summary>
        internal SameStationLaunch(StationOverhead start, StationOverhead back, string bodyName)
            : base(null, null)
        {
            this.start = start;
            this.back = back;
            this.bodyName = bodyName;
            PeriodSeconds = start.PeriodSeconds;
            BiasSeconds = start.BiasSeconds;
            PathTurn = LoopPathTurn.WithGround;
        }

        internal override bool TryReadLaunch(long step, out Launch launch)
        {
            launch = null;
            if (!start.TryReadExactPass(step, out double leaves) || !back.IsInTime(back.LeftoverOrNaN(leaves)))
                return false;
            launch = Make(leaves);
            return true;
        }

        private Launch Make(double leaves)
            => new Launch(leaves, leaves, null, LeftoverOrNaN(leaves), NoChanges,
                new LoopPathLaunch(leaves, double.PositiveInfinity, NoChanges, ut => bodyName));

        internal override Launch Restore(
            double leavesAfterSeconds, LadderCircling circling, IReadOnlyList<LadderWait> later, out string problem)
        {
            problem = circling != null ? circling + ": " + StationLadder.WaitPlaceGone
                : later?.Count > 0 ? later[0] + ": " + StationLadder.WaitPlaceGone : null;
            return problem == null ? Make(leavesAfterSeconds) : null;
        }

        internal override double TurnedSecondsAtStation(Launch launch) => launch.ArrivesAfterSeconds;

        internal override string Name => "back to its station";

        public override bool TryReadPass(double offsetSeconds, out double leftoverSeconds, out double missMeters)
            => back.TryReadPass(offsetSeconds, out leftoverSeconds, out missMeters);

        public override double LeftoverOrNaN(double offsetSeconds) => back.LeftoverOrNaN(offsetSeconds);

        public override string ToString()
            => "leaves its station every=" + PeriodSeconds.ToString("F2", CultureInfo.InvariantCulture) + "s and comes back to it, " + back;
    }
}
