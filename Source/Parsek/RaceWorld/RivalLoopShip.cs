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
    /// behind in time or has stopped playing: a loop round one planet flies on, one that lists its launches up to the
    /// last of them. Pure; none of the player's own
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
            /// <summary>Of a loop that lists its launches: this ship in each way, null where it does not fly, and when each
            /// launch is over, the ship's part of it or the whole.</summary>
            internal StandingLoopWayShip[] WayShips;
            internal double[] Over;
        }

        // In order of date, no two at one date: one mission has one loop at a time.
        private readonly List<Row> rows = new List<Row>();

        /// <param name="number">Which of the ships that fly the loop at the same time (<see cref="StandingLoop.Number"/>).</param>
        internal RivalLoopShip(RivalFlight flown, int number = 0)
        {
            AsFlown = flown;
            Number = number;
        }

        internal int Number { get; }

        internal RivalFlight AsFlown { get; }

        /// <param name="drawnUntilUT">Up to when, in the recorded dates, it can be drawn where the recording left it.</param>
        internal void Add(StandingLoop loop, StandingLoopShip ship, double drawnUntilUT)
        {
            ship.DrawnUntilUT = drawnUntilUT;
            Add(new Row { Loop = loop, Shown = ship });
        }

        /// <param name="loop">One that lists its launches.</param>
        internal void AddListed(StandingLoop loop)
        {
            string id = AsFlown.Header.RecordingId;
            var row = new Row { Loop = loop, WayShips = new StandingLoopWayShip[loop.LoopWays.Count], Over = new double[loop.Launches.Count] };
            for (int i = 0; i < row.WayShips.Length; i++)
            {
                row.WayShips[i] = loop.LoopWays[i].Ships.Find(s => s.RecordingId == id);
            }
            for (int i = 0; i < row.Over.Length; i++)
            {
                StandingLoopLaunch launch = loop.Launches[i];
                StandingLoopWayShip ship = row.WayShips[launch.Way];
                row.Over[i] = ship != null ? launch.WhenAt(ship, LastOf(ship).UntilSeconds) : loop.LoopWays[launch.Way].OverUT(launch);
            }
            Add(row);
        }

        private void Add(Row row)
        {
            int at = rows.Count;
            while (at > 0 && rows[at - 1].Loop.FromUT > row.Loop.FromUT)
                at--;
            rows.Insert(at, row);
        }

        private static StandingLoopPart LastOf(StandingLoopWayShip ship) => ship.Parts[ship.Parts.Count - 1];

        private static double StartOf(StandingLoopLaunch launch, StandingLoopWayShip ship) => launch.WhenAt(ship, ship.Parts[0].AfterSeconds);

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
                if (loop.IsListed)
                {
                    int next = NextListed(rows[i], from);
                    if (next >= 0 && StartOf(loop.Launches[next], rows[i].WayShips[loop.Launches[next].Way]) < until)
                        return ListedLaunch(i, next);
                    continue;
                }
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

        // The first launch with this ship in it that is not over at the date, -1 for none. No launch is over after a later one.
        private static int NextListed(Row row, double ut)
        {
            int low = 0, high = row.Over.Length;
            while (low < high)
            {
                int middle = (low + high) / 2;
                if (row.Over[middle] < ut)
                    low = middle + 1;
                else
                    high = middle;
            }
            for (; low < row.Over.Length; low++)
            {
                StandingLoopLaunch launch = row.Loop.Launches[low];
                StandingLoopWayShip ship = row.WayShips[launch.Way];
                if (ship != null && !(Math.Abs(StartOf(launch, ship) - ship.Parts[0].RecordedUT) < SameDateSeconds))
                    return low;
            }
            return -1;
        }

        private RivalLaunch ListedLaunch(int row, int number)
        {
            StandingLoop loop = rows[row].Loop;
            StandingLoopLaunch launch = loop.Launches[number];
            StandingLoopWayShip ship = rows[row].WayShips[launch.Way];
            StandingLoopPart first = ship.Parts[0], last = LastOf(ship);
            double start = StartOf(launch, ship), end = launch.WhenAt(ship, last.UntilSeconds);
            // As for the other kind: a ship that does not get to the end of its recording has none of its ending.
            bool ends = !last.Stands && last.RecordedUT + last.Seconds > AsFlown.Header.EndUT - WholeSeconds;
            double from = Math.Max(start, loop.FromUT), until = Math.Min(end, loop.UntilUT ?? double.PositiveInfinity);
            return new RivalLaunch
            {
                Exists = true, Row = row, Number = number, StartUT = start, EndUT = until,
                Move = new RivalMove
                {
                    ShownFromUT = from > start || first.RecordedUT > AsFlown.Header.StartUT + WholeSeconds ? from : double.NegativeInfinity,
                    ShownUntilUT = until < end || !ends ? until : double.PositiveInfinity, Told = launch, Flies = ship, Way = loop.LoopWays[launch.Way], Hides = loop.HiddenPartsOf(ship.RecordingId),
                },
            };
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
