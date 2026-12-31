using System;

namespace Parsek
{
    /// <summary>Time one launch adds at one recorded instant of its path, or leaves out there (negative).</summary>
    internal struct PathChange
    {
        public double AtUT;
        public double Seconds;
        /// <summary>A lap of the orbit it is waited out on, where that is the orbit as recorded; 0 for none.</summary>
        public double LapSeconds;
    }

    /// <summary>
    /// How one launch brings together the parts of a path that turn differently
    /// (<see cref="LoopPathTurn.Between"/>): how much later than recorded it is at every instant, and
    /// so by how much each part is turned. A part is turned once, by what fits the launch, however long the
    /// ship then waits on it. Immutable.
    /// </summary>
    internal sealed class LoopPathLaunch
    {
        private readonly double leavesAfterSeconds;
        private readonly double[] arrivesUTs;
        private readonly PathChange[] changes;
        private readonly Func<double, string> bodyAt;
        private readonly double[] standsAtUTs;
        private readonly PathChange[] turnedFurther;

        /// <summary>A launch <paramref name="leavesAfterSeconds"/> later than the recorded one.
        /// <paramref name="arrivesUT"/> is a recorded instant past its way out and before its way home, and
        /// <paramref name="comesBackUT"/> the same of a second visit; not a number for none. So is
        /// <paramref name="onTheGroundUT"/>, on a visit whose part on the ground is turned by itself, and
        /// <paramref name="fromTheFirstStationUT"/>, on the way from one station of the planet to the next.
        /// <paramref name="turnedFurther"/>: parts of the path, by a recorded instant on each, that stand this many seconds of the
        /// body's turning further round than their turn says now; null for none.
        /// <paramref name="bodyAt"/> says which body it is at when. While it waits at <paramref name="standsAtUT"/> it
        /// stands on the ground.</summary>
        internal LoopPathLaunch(
            double leavesAfterSeconds, double arrivesUT, PathChange[] changes, Func<double, string> bodyAt,
            double standsAtUT = double.NaN, double comesBackUT = double.NaN, double onTheGroundUT = double.NaN,
            double fromTheFirstStationUT = double.NaN, PathChange[] turnedFurther = null)
            : this(leavesAfterSeconds, Array.FindAll(new[] { fromTheFirstStationUT, arrivesUT, onTheGroundUT, comesBackUT }, ut => !double.IsNaN(ut)),
                changes, bodyAt)
        {
            this.turnedFurther = turnedFurther;
            standsAtUTs = new[] { standsAtUT };
        }

        /// <summary>The same for a path of any number of parts, with a recorded instant on each of them. While it waits at one of
        /// <paramref name="standsAtUTs"/> it stands on the ground; null for none.</summary>
        internal LoopPathLaunch(
            double leavesAfterSeconds, double[] arrivesUTs, PathChange[] changes, Func<double, string> bodyAt, double[] standsAtUTs = null)
        {
            this.standsAtUTs = standsAtUTs ?? new double[0];
            this.leavesAfterSeconds = leavesAfterSeconds;
            this.arrivesUTs = arrivesUTs;
            this.changes = changes;
            this.bodyAt = bodyAt;
        }

        /// <summary>How much longer than recorded the launch takes to what was recorded at
        /// <paramref name="ut"/>; a wait counts from its end on. Pure.</summary>
        internal double LateAt(double ut)
        {
            double late = 0.0;
            for (int i = 0; i < changes.Length; i++)
                if (LoopPathTurn.IsPast(ut, changes[i].AtUT))
                    late += changes[i].Seconds;
            return late;
        }

        /// <summary>
        /// The seconds of the body's turning that what is drawn at <paramref name="ut"/>,
        /// <paramref name="offsetSeconds"/> behind the live clock, is late by on its own part of the path:
        /// what the launch waited after the instant that part was turned for. <paramref name="turn"/> is the
        /// recording's own (a ship left behind where the others wait keeps the first part's). Pure.
        /// </summary>
        internal double KnobSeconds(LoopPathTurn turn, double ut, double offsetSeconds)
        {
            foreach (double standsUT in standsAtUTs)
                if (LoopPathTurn.IsAt(ut, standsUT))
                    return 0.0;
            double turnedFor = leavesAfterSeconds + (turn.Changes ? LateOnPart(turn, turn.IndexAt(ut)) : 0.0);
            LoopPathTurn at = turn.At(ut);
            string body = bodyAt(ut);
            return at.SecondsAt(body, offsetSeconds) - at.SecondsAt(body, turnedFor) - FurtherOnPart(turn, ut);
        }

        private double FurtherOnPart(LoopPathTurn turn, double ut)
        {
            for (int i = 0; i < (turnedFurther?.Length ?? 0); i++)
                if (turn.Changes && turn.IndexAt(turnedFurther[i].AtUT) == turn.IndexAt(ut))
                    return turnedFurther[i].Seconds;
            return 0.0;
        }

        // How much longer than recorded it took to what that part of the path was turned for: a visit, else its first
        // part and its last.
        private double LateOnPart(LoopPathTurn turn, int part)
        {
            foreach (double visitUT in arrivesUTs)
                if (turn.IndexAt(visitUT) == part)
                    return LateAt(visitUT);
            return part == 0 ? 0.0 : LateAt(double.PositiveInfinity);
        }
    }
}
