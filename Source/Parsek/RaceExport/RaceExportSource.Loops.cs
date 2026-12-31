using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Text;

namespace Parsek
{
    internal sealed partial class RaceExportSource
    {
        /// <summary>So long the launches of loops are read at one look, which comes once a second. One launch at least.</summary>
        internal const double LaunchesMsPerLook = 5.0;

        private readonly PlainLoopReader loopReader = new PlainLoopReader();
        // What the rows were made of, the rows and their text.
        private IReadOnlyList<PlainLoop> loopsOf;
        private List<StandingLoop> loops;
        private string loopsText;
        private double loopsUT = double.NegativeInfinity;
        private int timesWentBack;
        // So many looks more before the next launch of a loop whose launches are slow.
        private int looksToWait;
        // The rows of the loops told launch by launch, by their list.
        private readonly Dictionary<LaunchList, ListedRow> listedRows = new Dictionary<LaunchList, ListedRow>();

        private struct ListedRow
        {
            internal int Version;
            internal StandingLoop Row;
        }

        /// <summary>How the game draws a looped ship on past its recording, given by the entry layer: this module may not name it.</summary>
        internal Func<Recording, double, Recording, Recording> DrawnOn { set => loopReader.DrawnOn = value; }

        /// <summary>The player is in a flight. An arc between planets takes up to a tenth of a second to work out, so nobody waits
        /// for one there: it is read in the next scene without a flight, and until then the loop's row stays.</summary>
        internal bool InFlight { private get; set; }

        /// <param name="shared">The loops of the newest standing: they say when more launches are wanted.</param>
        public string LoopsToken(IReadOnlyList<StandingLoop> shared)
        {
            double nowUT;
            if (Plain(out nowUT) == null)
                return null;
            Dictionary<string, LoopDepartures> home = AtHome(nowUT);
            Dictionary<LaunchList, StandingLoop> open = OpenRows(shared, home, nowUT);
            ReadLaunches(nowUT, home, open);
            // With the clock's steps back: they end rows, and the plan can be the same after one.
            var token = new StringBuilder(timesWentBack.ToString(CultureInfo.InvariantCulture)).Append(' ').Append(loopsText);
            foreach (LaunchList list in loopReader.Lists.OrderBy(l => l.TreeId, StringComparer.Ordinal).ThenBy(l => l.Ship))
            {
                StandingLoop row, plan = list.IsRead ? Left(home, RowOf(list), nowUT) : null;
                open.TryGetValue(list, out row);
                // As the next standing will have it, so a share that has just said it is no news.
                StandingLoop next = row != null && plan != null ? LoopRows.GoOn(row, plan, nowUT) ?? plan : plan ?? row;
                if (next != null)
                    token.Append(TextOf(next));
            }
            return token.ToString();
        }

        // By its last launch, which is another one whenever there are more, and by what it shows.
        private static string TextOf(StandingLoop row)
        {
            StandingLoop last = LoopLaunches.CopyWithout(row, l => l != row.Launches[row.Launches.Count - 1]);
            last.FromUT = 0.0;
            last.UntilUT = null;
            return StandingCodec.LoopsText(new List<StandingLoop> { last }) + row.Launches.Count.ToString(CultureInfo.InvariantCulture) + "\n";
        }

        private Dictionary<LaunchList, StandingLoop> OpenRows(IReadOnlyList<StandingLoop> shared, Dictionary<string, LoopDepartures> home, double nowUT)
        {
            var open = new Dictionary<LaunchList, StandingLoop>();
            foreach (LaunchList list in loopReader.Lists)
            {
                StandingLoop row = shared?.FirstOrDefault(r => r.IsListed && r.TreeId == list.TreeId && r.Number == list.Ship && !r.UntilUT.HasValue);
                row = Left(home, row, nowUT);
                if (row != null)
                    open[list] = row;
            }
            return open;
        }

        private void ReadLaunches(double nowUT, Dictionary<string, LoopDepartures> home, Dictionary<LaunchList, StandingLoop> open)
        {
            // Of the reading alone: to compare a long tour with what is told of it can take as long, and none would be read again.
            var watch = new Stopwatch();
            looksToWait = Math.Max(0, looksToWait - 1);
            foreach (LaunchList list in loopReader.Lists)
            {
                if (InFlight && list.IsBetweenPlanets)
                    continue;
                AskForMore(list, open, home, nowUT);
                bool wasRead = list.IsRead;
                watch.Start();
                while (!list.IsRead && watch.Elapsed.TotalMilliseconds < LaunchesMsPerLook && !(list.GoesOn && list.LastTookLong && looksToWait > 0))
                {
                    if (!list.ReadOne(nowUT))
                        break;
                    if (list.LastTookLong)
                    {
                        looksToWait = LaunchList.LooksForALongOne;
                        break;
                    }
                }
                watch.Stop();
                // The last one read may be the first that is not as it was shared: all of them are read before anything is said.
                if (list.IsRead && !wasRead)
                    AskForMore(list, open, home, nowUT);
                if (list.IsRead)
                    loopReader.SayRead(list);
            }
        }

        private void AskForMore(LaunchList list, Dictionary<LaunchList, StandingLoop> open, Dictionary<string, LoopDepartures> home, double nowUT)
        {
            StandingLoop row;
            open.TryGetValue(list, out row);
            int ahead = row != null ? LoopLaunches.Ahead(row, nowUT) : list.Ahead(nowUT);
            LoopDepartures route;
            bool isTold = row != null && IsSoFar(row, list, home, nowUT);
            list.FewAreEnough = home.TryGetValue(list.TreeId, out route) && !route.SendsOn || isTold && ahead > LoopLaunches.FewAhead;
            // Told first, and one ship after the other: nothing is said of a loop while one of its ships is being read. With none
            // ahead there is nothing to wait for: those of a route may all have stayed home.
            if (list.IsCutShort && list.Ahead(nowUT) > 0 && (InFlight || !isTold
                || !loopReader.Lists.Where(l => l.TreeId == list.TreeId).All(l => l.IsRead && IsTold(l, open, home, nowUT))))
                return;
            if (ahead <= LoopLaunches.FewAhead || (list.IsBetweenPlanets && !list.FewAreEnough && list.Ahead(nowUT) <= LoopLaunches.FewAhead))
                list.FillUp(nowUT, isTold);
        }

        /// <summary>Also when there is nothing to say of it.</summary>
        private bool IsTold(LaunchList list, Dictionary<LaunchList, StandingLoop> open, Dictionary<string, LoopDepartures> home, double nowUT)
        {
            StandingLoop row;
            return open.TryGetValue(list, out row) ? IsSoFar(row, list, home, nowUT) : Left(home, RowOf(list), nowUT) == null;
        }

        /// <summary>What is read of the list so far is in the row, so that it stays as it is.</summary>
        private bool IsSoFar(StandingLoop row, LaunchList list, Dictionary<string, LoopDepartures> home, double nowUT)
        {
            if (list.Launches.Count == 0)
                return !list.IsRead;
            StandingLoop plan = Left(home, RowOf(list), nowUT);
            return plan != null && ReferenceEquals(LoopRows.GoOn(row, plan, nowUT), row);
        }

        /// <summary>
        /// The loops of the scene that runs that another game can draw, as rows with no dates of their beginning and
        /// end: <see cref="LoopRows"/> gives them those. Null in a scene that plans none.
        /// </summary>
        internal PublicLoops Loops()
        {
            double nowUT;
            if (Plain(out nowUT) == null)
                return null;
            var planned = new List<StandingLoop>(loops);
            var notRead = new List<string>();
            var nothingLeft = new List<string>();
            Dictionary<string, LoopDepartures> home = AtHome(nowUT);
            foreach (LaunchList list in loopReader.Lists)
            {
                if (!list.IsRead)
                    notRead.Add(list.TreeId);
                else if (RowOf(list) != null)
                {
                    StandingLoop row = Left(home, RowOf(list), nowUT);
                    if (row != null)
                        planned.Add(row);
                    else
                        nothingLeft.Add(StandingLoop.KeyOf(list.TreeId, list.Ship));
                }
            }
            return new PublicLoops(nowUT, planned, notRead, nothingLeft, home);
        }

        private IReadOnlyList<PlainLoop> Plain(out double nowUT)
        {
            IReadOnlyList<PlainLoop> plain = loopReader.Read(out nowUT);
            if (plain == null)
                return null;
            if (nowUT < loopsUT - 1.0)
                timesWentBack++;
            loopsUT = nowUT;
            if (!ReferenceEquals(plain, loopsOf))
            {
                loops = new List<StandingLoop>();
                foreach (PlainLoop loop in plain)
                {
                    var row = new StandingLoop { TreeId = loop.TreeId, FirstUT = loop.FirstUT, EverySeconds = loop.EverySeconds, StartUT = loop.StartUT };
                    foreach (PlainLoopShip ship in loop.Ships)
                        row.Ships.Add(new StandingLoopShip { RecordingId = ship.RecordingId, StartUT = ship.StartUT, EndUT = ship.EndUT, DrawnUntilUT = ship.DrawnUntilUT });
                    loops.Add(row);
                }
                loopsText = StandingCodec.LoopsText(loops);
                loopsOf = plain;
                listedRows.Clear();
            }
            return plain;
        }

        /// <summary>The launches read so far as a row; null for none.</summary>
        private StandingLoop RowOf(LaunchList list)
        {
            if (list.Launches.Count == 0)
                return null;
            ListedRow made;
            if (!listedRows.TryGetValue(list, out made) || made.Version != list.Version)
                listedRows[list] = made = new ListedRow { Version = list.Version, Row = RowOf(list.TreeId, list.Launches, list.Ship, LeftByAFlight, list.HiddenParts()) };
            return made.Row;
        }

        internal static StandingLoop RowOf(string treeId, IEnumerable<DrawnLaunch> launches, int number = 0, LeftBy leftBy = null,
            IEnumerable<KeyValuePair<string, HashSet<uint>>> hiddenParts = null)
        {
            var row = new StandingLoop { TreeId = treeId, Number = number };
            foreach (DrawnLaunch drawn in launches)
            {
                // All ships of a launch are turned alike, in every loop there is so far: what is beside it is written with the part.
                var launch = new StandingLoopLaunch { UT = drawn.LaunchUT, TurnDegrees = drawn.Ships[0].Stretches[0].TurnDegrees };
                var way = new StandingLoopWay();
                foreach (KeyValuePair<string, TrajectoryMath.AxisTurn?> tilt in drawn.Tilts)
                    AddTilt(launch, tilt.Key, tilt.Value);
                foreach (LaunchShip ship in drawn.Ships)
                {
                    var of = new StandingLoopWayShip { RecordingId = ship.RecordingId };
                    var told = new List<LaunchSide>();
                    foreach (LaunchStretch stretch in ship.Stretches)
                    {
                        // A docked ship is turned with its station.
                        double turn = stretch.AtStation != null && stretch.Stands ? 0.0 : Math.IEEERemainder(stretch.TurnDegrees - launch.TurnDegrees, 360.0);
                        of.Parts.Add(new StandingLoopPart
                        {
                            AfterSeconds = Math.Max(0.0, stretch.GameUT - drawn.LaunchUT), RecordedUT = stretch.RecordedUT, Seconds = stretch.Seconds,
                            // A rounding of the turn is none.
                            TurnDegrees = Math.Abs(turn) < 1e-9 ? 0.0 : turn,
                            Stands = stretch.Stands, InSpace = stretch.InSpace, Orbit = stretch.Orbit.HasValue && (!stretch.Stands || stretch.InSpace) ? OrbitOf(launch, stretch.Orbit.Value) : -1,
                            Beside = BesideOf(of, launch, told, stretch.AtStation, leftBy ?? ((pid, guid) => null)),
                            Tilt = drawn.TiltNumberOf(stretch),
                        });
                    }
                    way.Ships.Add(of);
                    if (ship.Hurries.Count > 0)
                        launch.Hurries.Add(ship.RecordingId, ship.Hurries);
                    if (ship.BeginsAside.HasValue)
                        launch.Asides.Add(ship.RecordingId, ship.BeginsAside.Value);
                }
                way.Ships.Sort((a, b) => string.CompareOrdinal(a.RecordingId, b.RecordingId));
                LoopLaunches.Add(row, way, launch);
            }
            // The recordings of one stay have the same station.
            foreach (IGrouping<HashSet<uint>, KeyValuePair<string, HashSet<uint>>> stay in (hiddenParts ?? new KeyValuePair<string, HashSet<uint>>[0]).GroupBy(h => h.Value, HashSet<uint>.CreateSetComparer()))
                LoopLaunches.AddHides(row, stay.Select(h => h.Key), stay.Key);
            return row;
        }

        // No turn, at a body that has one at another time, is one by 0 degrees.
        private static void AddTilt(StandingLoopLaunch launch, string body, TrajectoryMath.AxisTurn? tilt)
        {
            double latitude = 90.0, longitude = 0.0, degrees = 0.0;
            tilt?.ToAxisPlace(out latitude, out longitude, out degrees);
            launch.Tilts.Add(new StandingLoopTilt { BodyName = body, AxisLatitude = latitude, AxisLongitude = longitude, Degrees = degrees });
        }

        private static int OrbitOf(StandingLoopLaunch launch, OrbitSegment orbit)
        {
            int at = launch.Orbits.FindIndex(o => o.bodyName == orbit.bodyName && o.semiMajorAxis == orbit.semiMajorAxis && o.eccentricity == orbit.eccentricity
                && o.inclination == orbit.inclination && o.longitudeOfAscendingNode == orbit.longitudeOfAscendingNode
                && o.argumentOfPeriapsis == orbit.argumentOfPeriapsis && o.meanAnomalyAtEpoch == orbit.meanAnomalyAtEpoch && o.epoch == orbit.epoch);
            if (at < 0)
            {
                at = launch.Orbits.Count;
                launch.Orbits.Add(orbit);
            }
            return at;
        }
    }
}
