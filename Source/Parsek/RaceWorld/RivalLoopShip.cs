using System;
using System.Collections.Generic;

namespace Parsek
{
    /// <summary>One flight of a <see cref="RivalLoopShip"/>, in dates of the viewer's clock.</summary>
    internal struct RivalLaunch
    {
        /// <summary>False for none: it flies no more.</summary>
        public bool Exists;
        /// <summary>Which of the ship's rows, and which launch of that row, from 0.</summary>
        public int Row;
        public double Number;
        /// <summary>When the ship is first there, and when its loop takes it away.</summary>
        public double StartUT;
        public double EndUT;
        public RivalMove Move;

        internal bool IsSame(RivalLaunch other) => Exists == other.Exists && Row == other.Row && Number == other.Number;
    }

    /// <summary>
    /// One recording that a rival flies again and again, or did for some time (<see cref="StandingLoop"/>), and which
    /// of its flights a date asks for. The date is the viewer's own, so it answers the same for a rival who is
    /// behind in time or has stopped playing: a loop round one planet flies on. Pure; none of the player's own
    /// loop code is asked, because the row says all there is to know.
    /// </summary>
    internal sealed class RivalLoopShip
    {
        /// <summary>A launch at the very date of the flight itself is the flight itself.</summary>
        internal const double SameDateSeconds = 1.0;
        /// <summary>How much of a recording's end or beginning may be missing without the ship being cut there.</summary>
        internal const double WholeSeconds = 0.05;

        private struct Row
        {
            internal StandingLoop Loop;
            internal StandingLoopShip Shown;
        }

        // In order of date, no two at one date: one mission has one loop at a time.
        private readonly List<Row> rows = new List<Row>();

        internal RivalLoopShip(RivalFlight flown)
        {
            AsFlown = flown;
        }

        internal RivalFlight AsFlown { get; }

        /// <param name="drawnUntilUT">Up to when, in the recorded dates, it can be drawn where the recording left it.</param>
        internal void Add(StandingLoop loop, StandingLoopShip ship, double drawnUntilUT)
        {
            ship.DrawnUntilUT = drawnUntilUT;
            int at = rows.Count;
            while (at > 0 && rows[at - 1].Loop.FromUT > loop.FromUT)
                at--;
            rows.Insert(at, new Row { Loop = loop, Shown = ship });
        }

        /// <summary>The flight that is under way at a date, else the next one, else none.</summary>
        internal RivalLaunch At(double ut)
        {
            for (int i = 0; i < rows.Count; i++)
            {
                StandingLoop loop = rows[i].Loop;
                StandingLoopShip ship = rows[i].Shown;
                double until = loop.UntilUT ?? double.PositiveInfinity;
                double from = Math.Max(ut, loop.FromUT);
                if (from >= until)
                    continue;
                double first = loop.FirstUT + (ship.StartUT - loop.StartUT), stay = ship.DrawnUntilUT - ship.StartUT;
                double number = Math.Max(0.0, Math.Ceiling((from - first - stay) / loop.EverySeconds));
                if (Math.Abs(loop.FirstUT + number * loop.EverySeconds - loop.StartUT) < SameDateSeconds)
                    number++;
                double start = first + number * loop.EverySeconds;
                if (start < until)
                    return LaunchOf(i, number, start);
            }
            return new RivalLaunch { Row = -1, StartUT = double.PositiveInfinity, EndUT = double.PositiveInfinity };
        }

        private RivalLaunch LaunchOf(int row, double number, double start)
        {
            StandingLoop loop = rows[row].Loop;
            StandingLoopShip ship = rows[row].Shown;
            RivalFlightHeader flown = AsFlown.Header;
            double by = start - ship.StartUT;
            // What the loop leaves out, and the dates it began and ended at, cut the ship without an ending: no
            // explosion where the rival's game shows none.
            double shownFrom = ship.StartUT > flown.StartUT + WholeSeconds ? start : double.NegativeInfinity;
            double shownUntil = ship.EndUT < flown.EndUT - WholeSeconds ? ship.EndUT + by : double.PositiveInfinity;
            double end = Math.Min(ship.DrawnUntilUT + by, loop.UntilUT ?? double.PositiveInfinity);
            if (loop.FromUT > start)
                shownFrom = loop.FromUT;
            if (loop.UntilUT.HasValue && loop.UntilUT.Value < ship.DrawnUntilUT + by)
                shownUntil = Math.Min(shownUntil, loop.UntilUT.Value);
            return new RivalLaunch
            {
                Exists = true, Row = row, Number = number, StartUT = start, EndUT = end,
                Move = new RivalMove
                {
                    Seconds = by, ShownFromUT = shownFrom, ShownUntilUT = shownUntil,
                    DrawnUntilUT = ship.DrawnUntilUT > ship.EndUT ? ship.DrawnUntilUT + by : (double?)null,
                },
            };
        }
    }
}
