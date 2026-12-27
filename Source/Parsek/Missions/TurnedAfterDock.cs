using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>
    /// How a supply route between orbiting stations flies on from the first one it comes to: the path from each station on is
    /// turned by the angle that station has gone round since the recording, so the ship leaves as soon as the next one stands where
    /// the turned path ends (docs/dev/route-and-loop-rules.md, section 4; owner, 2026-12-27: "Turn the path at each dock"). The
    /// way to the first station is the ladder's and stays where it was recorded in space, circling included. A launch that
    /// gets to its last station sooner by whole laps or by circling flies those, and nothing of it is turned. Pure.
    /// </summary>
    internal sealed class TurnedAfterDock
    {
        // From the first way after the first dock on.
        private readonly TurnedStationsLaunch.Leg[] legs;
        private readonly int docks;
        private readonly string bodyName;

        internal LoopPathTurn PathTurn { get; }

        /// <summary>The dropped stages that come down to the ground, which a turned launch leaves out.</summary>
        internal LowOrbitCompanions Companions { get; }

        internal TurnedAfterDock(TurnedStationsLaunch.Leg[] legs, string bodyName, double daySeconds, LowOrbitCompanions companions)
        {
            this.legs = legs;
            this.bodyName = bodyName;
            Companions = companions ?? LowOrbitCompanions.None;
            docks = Array.FindAll(legs, l => l.To != null).Length;
            LoopPathTurn turn = null;
            double untilUT = double.NaN;
            for (int i = legs.Length - 1; i >= -1; i--)
            {
                if (i >= 0 && double.IsNaN(legs[i].WaitUT))
                    continue;
                LoopPathTurn own = TurnedStationsLaunch.PathTurnWith(i < 0 ? null : legs[i].From, bodyName, daySeconds);
                turn = turn == null ? own : own.Between(double.NaN, null, untilUT, turn);
                untilUT = i < 0 ? double.NaN : legs[i].WaitUT;
            }
            PathTurn = turn;
        }

        /// <summary>True for a recorded instant after the ship flies on from the first station.</summary>
        internal bool IsAfterItsFirstDock(double ut) => ut > legs[0].WaitUT;

        /// <summary>How long a ship that comes to the first station <paramref name="offsetSeconds"/> later than recorded stays docked
        /// there and at every later one past its recorded stay, or less than it (negative). Null when a station is not met, or
        /// the ship is not at the station it leaves.</summary>
        internal PathChange[] TryReadWaits(double offsetSeconds)
        {
            var waits = new List<PathChange>();
            double at = offsetSeconds;
            for (int i = 0; i < legs.Length; i++)
            {
                TurnedStationsLaunch.Leg leg = legs[i];
                double seconds = 0.0;
                if (leg.To != null)
                {
                    if (!TurnedStationsLaunch.TryReadWait(leg, at, leg.MostCutSeconds, out seconds))
                        return null;
                }
                else if (double.IsNaN(leg.WaitUT))
                {
                    if (!leg.From.IsWhereAPathBegins(at, legs[i - 1].From.Radians(at)))
                        return null;
                }
                else
                    seconds = TurnedStationsLaunch.WaitOf(leg.From.NextToLeaveAt(at - leg.MostCutSeconds) - at);
                at += seconds;
                if (seconds != 0.0)
                    waits.Add(new PathChange { AtUT = leg.WaitUT, Seconds = seconds, LapSeconds = leg.From.PeriodSeconds });
            }
            return waits.ToArray();
        }

        /// <summary>How late a ship is at its later dock number <paramref name="laterDock"/>, from 0 on, that comes to the first
        /// station <paramref name="offsetSeconds"/> later than recorded and waits <paramref name="waits"/>: not a number where it
        /// does not meet that station.</summary>
        internal double LeftoverAt(int laterDock, double offsetSeconds, PathChange[] waits)
            => laterDock < 0 || laterDock >= docks ? double.NaN
                : legs[laterDock].To.LeftoverOrNaN(offsetSeconds + SecondsBefore(waits, legs[laterDock].DockUT));

        /// <summary>The seconds of <paramref name="changes"/> before the recorded instant <paramref name="ut"/>: of what is left
        /// out there, the part that lies before it.</summary>
        internal static double SecondsBefore(PathChange[] changes, double ut)
        {
            double seconds = 0.0;
            for (int i = 0; i < (changes?.Length ?? 0); i++)
                if (ut >= changes[i].AtUT)
                    seconds += Math.Max(changes[i].Seconds, changes[i].AtUT - ut);
            return seconds;
        }

        /// <summary>
        /// How a launch that left <paramref name="leavesAfterSeconds"/> after the recorded one and makes <paramref name="changes"/>
        /// draws the parts of its path: each is turned by where its station is when the ship leaves it.
        /// </summary>
        internal LoopPathLaunch PathOf(double leavesAfterSeconds, PathChange[] changes)
        {
            var partUTs = new List<double>();
            foreach (TurnedStationsLaunch.Leg leg in legs)
                if (!double.IsNaN(leg.WaitUT))
                    partUTs.Add(leg.StayUntilUT);
            return new LoopPathLaunch(leavesAfterSeconds, partUTs.ToArray(), changes, ut => bodyName);
        }

        /// <summary>True when both turn the way of a ship that undocked at the recorded instant <paramref name="undockUT"/>, and on
        /// this launch at <paramref name="leftUT"/>, as far, within <paramref name="radians"/>. The way to the first station is not
        /// turned.</summary>
        internal static bool LeavesAlike(TurnedAfterDock a, TurnedAfterDock b, double undockUT, double leftUT, double radians)
        {
            StationTurn one = a.LeftAt(undockUT), other = b.LeftAt(undockUT);
            return one == null || other == null ? one == other
                : Math.Abs(Math.IEEERemainder(one.Radians(leftUT - undockUT) - other.Radians(leftUT - undockUT), 2.0 * Math.PI)) <= radians;
        }

        // The station a way turns with. One the ship could not wait at has the path go on with the turn it had.
        private StationTurn LeftAt(double undockUT)
        {
            StationTurn from = null;
            foreach (TurnedStationsLaunch.Leg leg in legs)
                if (leg.StayUntilUT <= undockUT && !double.IsNaN(leg.WaitUT))
                    from = leg.From;
            return from;
        }

        public override string ToString()
            => TurnedStationsLaunch.Words(legs) + (Companions == LowOrbitCompanions.None ? "" : " beside=" + Companions);
    }
}
