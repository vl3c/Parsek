using System;

namespace Parsek
{
    /// <summary>Time one launch adds at one recorded instant of its path, or leaves out there (negative).</summary>
    internal struct PathChange
    {
        public double AtUT;
        public double Seconds;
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
        private readonly double arrivesUT;
        private readonly PathChange[] changes;
        private readonly Func<double, string> bodyAt;

        /// <summary>A launch <paramref name="leavesAfterSeconds"/> later than the recorded one.
        /// <paramref name="arrivesUT"/> is a recorded instant past its way out and before its way home,
        /// <paramref name="bodyAt"/> says which body it is at when.</summary>
        internal LoopPathLaunch(
            double leavesAfterSeconds, double arrivesUT, PathChange[] changes, Func<double, string> bodyAt)
        {
            this.leavesAfterSeconds = leavesAfterSeconds;
            this.arrivesUT = arrivesUT;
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
            int part = turn.Changes ? turn.PartAt(ut) : -1;
            double turnedFor = leavesAfterSeconds
                + (part < 0 ? 0.0 : LateAt(part > 0 ? double.PositiveInfinity : arrivesUT));
            LoopPathTurn at = turn.At(ut);
            string body = bodyAt(ut);
            return at.SecondsAt(body, offsetSeconds) - at.SecondsAt(body, turnedFor);
        }
    }
}
