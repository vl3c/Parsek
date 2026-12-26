using System;
using System.Collections.Generic;

namespace Parsek.Reaim
{
    // The clock side of a landing on a moon that turns by itself (Gilly): the moon and the landing place have to
    // be right together. The moon stands over the turned way in once the clock has let its lap go on by the turn,
    // and its ground has then gone round by some angle of its own. The landing place is under the ship where that
    // angle is the turn too, which happens again and again as the turn goes round. A station round the moon is such a
    // place as well: it comes round once in its own lap, and its orbit does not turn with the path.
    internal static partial class LandingTurnHold
    {
        /// <summary>How many times a moon has to turn while it goes round once for every launch to find such a
        /// turn: past two, the ground gains or loses a whole round on the path within one lap, whichever way
        /// each goes.</summary>
        internal const double LeastTurnsPerLap = 2.0;

        /// <summary>Whether every launch finds a turn that has both the moon and its ground in place.</summary>
        internal static bool GroundComesRound(double lapSeconds, double groundDaySeconds)
            => lapSeconds > 0.0 && !double.IsInfinity(lapSeconds) && groundDaySeconds != 0.0
                && Math.Abs(lapSeconds / groundDaySeconds) >= LeastTurnsPerLap;

        // The ground is looked at this many times while it, or the moon, goes round once.
        private const int LooksPerTurn = 16, LooksPerLap = 360;

        /// <summary>A place at the moon that has to be there with it, on a clock of its own. A default value is
        /// none.</summary>
        internal struct PlaceAtMoon
        {
            /// <summary>How often it comes round, seconds (negative when it turns backwards).</summary>
            public double PeriodSeconds;
            /// <summary>How much further round than recorded it is when no time has gone by.</summary>
            public double AheadSeconds;
            /// <summary>It is there when it has come round to its recorded direction, however the path is
            /// turned.</summary>
            public bool KeepsItsDirection;
            /// <summary>How far it goes round for a turn of the path, degrees; null where the two are one angle.</summary>
            public Func<double, double> DegreesOf;
        }

        internal partial struct Terms
        {
            /// <summary>The own day of the moon the flight lands on, seconds (negative when it turns backwards), when
            /// its ground does not keep step with its lap; else 0 and any turn has the ground in place.</summary>
            public double GroundDaySeconds;

            /// <summary>What <see cref="GroundDaySeconds"/> is the time of keeps its direction among the stars
            /// (<see cref="PlaceAtMoon.KeepsItsDirection"/>): a station, not ground.</summary>
            public bool GroundKeepsItsDirection;

            /// <summary><see cref="PlaceAtMoon.DegreesOf"/>.</summary>
            public Func<double, double> GroundDegreesOf;

            /// <summary><see cref="PlaceAtMoon.AheadSeconds"/>.</summary>
            public double GroundAheadSeconds;

            /// <summary>Only some turns have the landing place under the ship (<see cref="TurnsOntoItsGround"/>).</summary>
            internal bool GroundTurnsByItself => Usable && GroundDaySeconds != 0.0;

            /// <summary>The turns that have both the moon and the landing place under the ship in window
            /// <paramref name="window"/>, the shortest wait first. Pure.</summary>
            internal List<double> TurnsOntoItsGround(long window)
            {
                var turns = new List<double>();
                if (!GroundTurnsByItself)
                    return turns;
                double later = ArrivalShiftSeconds(window) + GroundAheadSeconds, unturned = HoldSeconds(window), lap = TargetDaySeconds;
                int looks = (int)Math.Ceiling(Math.Max(LooksPerLap, LooksPerTurn * Math.Abs(lap / GroundDaySeconds)));
                double from = 0.0, missFrom = MissAfter(this, 0.0);
                for (int i = 1; i <= looks; i++)
                {
                    double to = lap * i / looks, missTo = MissAfter(this, to);
                    // A step across the far side changes sign too, by a whole round.
                    if (missFrom == 0.0 || (missFrom < 0.0) != (missTo < 0.0) && Math.Abs(missTo - missFrom) < 180.0)
                        turns.Add(TurnAfter(this, Meet(this, from, to, missFrom < 0.0)));
                    from = to;
                    missFrom = missTo;
                }
                return turns;

                double TurnAfter(in Terms t, double wait)
                {
                    double clockDeg = 360.0 * (wait - unturned) / lap;
                    return t.PathDegreesOf == null ? Math.IEEERemainder(clockDeg, 360.0) : t.PathDegreesOf(clockDeg);
                }

                double MissAfter(in Terms t, double wait) => t.GroundMiss(later + wait, TurnAfter(t, wait));

                double Meet(in Terms t, double low, double high, bool rises)
                {
                    for (int i = 0; i < 60 && high - low > 1e-9; i++)
                    {
                        double middle = 0.5 * (low + high);
                        if (MissAfter(t, middle) < 0.0 == rises)
                            low = middle;
                        else
                            high = middle;
                    }
                    return 0.5 * (low + high);
                }
            }

            /// <summary>Whether a window without a new path still has to turn its way in: its clock leaves no room
            /// to wait, or waits for the moon alone.</summary>
            internal bool TurnsWithoutAPath => EveryWindowTurns || GroundTurnsByItself;

            /// <summary>The turn such a window takes: the one with no wait, or the first that has the ground of
            /// its moon in place.</summary>
            internal double TurnWithoutAPath(long window)
            {
                List<double> turns = GroundTurnsByItself ? TurnsOntoItsGround(window) : null;
                return turns?.Count > 0 ? turns[0] : GroundTurn(window);
            }

            // How far the ground has gone round past the turn of the path, degrees either side of 0.
            private double GroundMiss(double laterSeconds, double psiDeg)
                => Math.IEEERemainder(360.0 * (laterSeconds % GroundDaySeconds) / GroundDaySeconds
                    - (GroundKeepsItsDirection ? 0.0 : GroundDegreesOf?.Invoke(psiDeg) ?? psiDeg), 360.0);
        }
    }
}
