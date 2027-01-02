using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    // A supply route with several ships under way when the rules of 1.0.7 begin for it (Mission.LoopRules107FromUT; owner
    // ruling 2026-12-23: a run under way is finished as it was started, the next launch follows the new rules). Whoever counts
    // its launches counts on: one row of numbers, one ship at each window, whose timing changes from one number to the next
    // (GhostPlaybackLogic.FlightShips). A loop counts none, so its ships may change places (RunsOf106).
    internal static partial class MissionLoopUnitBuilder
    {
        private delegate string ShipBuild(
            ShipPlan of, int ship, long? atWindow, GhostPlaybackLogic.EarlierLoopRun finishes, out GhostPlaybackLogic.LoopUnit flying, out long number);

        /// <summary>
        /// The recorded flight's own unit of such a route, with the flight as 1.0.6 had it
        /// (<see cref="GhostPlaybackLogic.EarlierLoopRun.LoopOf106"/>), off which <see cref="AddShips"/> hands all its ships over.
        /// Where the new rules change nothing it is the plain unit. False for every other mission, and for a route with one ship.
        /// </summary>
        private static bool TryBuildRouteOfSeveralShips(
            Mission mission, UnitBuild Build, out GhostPlaybackLogic.LoopUnit unit, out int[] memberArray)
        {
            unit = default;
            memberArray = null;
            double fromUT = mission.LoopRules107FromUT;
            if (!LaunchSettings.For(mission).ShipsFollowTheFirst || double.IsNaN(mission.RouteShipsFromUT) || !(fromUT > mission.LoopAnchorUT))
                return false;
            if (!Build(default, out unit, out memberArray) || !RanBefore(mission, unit, fromUT) || unit.RelaunchSchedule?.HandsOverItself == true)
                return false;
            GhostPlaybackLogic.LoopUnit before;
            using (ParsekLog.SuppressScope())
                if (!Build(default(UnitTiming).AsOf106().AsTrial(), out before, out _))
                    return false;
            int ships = PlannedShips(before, out int windows, out int stride);
            if (ships <= 1)
                return false;
            bool asMany = PlannedShips(unit, out int windowsNow, out int strideNow) == ships && windowsNow == windows && strideNow == stride;
            // Other speed limits aim the ships another way, also where they leave at the same times.
            if (asMany && unit.Limits.AreStock && !TurnsItsLandingSince107(unit) && SameLaunchesFrom(before, unit, fromUT))
                return true;
            double untilUT = double.PositiveInfinity;
            // With another number of ships the launches could not be counted on: it flies as it did until it is started again.
            if (asMany && !TryGetRunUnderWay(before, fromUT, out _, out untilUT))
                untilUT = fromUT;
            return Build(
                UnitTiming.From(0.0, new GhostPlaybackLogic.EarlierLoopRun(before, untilUT, untilUT).OfLoopOf106(before)), out unit, out memberArray);
        }

        /// <summary>
        /// All ships of the route of <paramref name="plan"/>: each ends the run it left on by the rules of 1.0.6, and every launch
        /// after those is one of today's, at the window its number always had. A window whose ship has left by either timing when
        /// the rules change, or would have by today's, is flown as it was announced: none is lost, and no ship is found in
        /// the middle of a flight it never began. <paramref name="own"/>: the recorded flight's own ship. Where today's ships
        /// can not be built the route flies on as it did; null where it has no further ship either way.
        /// </summary>
        private static GhostPlaybackLogic.FlightShips ShipsOfRouteHandedOver(ShipPlan plan, ShipBuild Fly, out GhostPlaybackLogic.LoopUnit own)
        {
            GhostPlaybackLogic.LoopUnit first106 = plan.RouteBefore.Value;
            var before = new ShipPlan
            {
                Mission = plan.Mission, Recorded = first106, Clock = first106, Rows = plan.Rows, Trees = plan.Trees, IsOf106 = true,
                Ships = plan.Ships, Stride = plan.Stride, Windows = plan.Windows,
            };
            own = first106;
            var units = new GhostPlaybackLogic.LoopUnit[plan.Ships];
            var numbers = new long[plan.Ships];
            units[0] = first106;
            string refused = null;
            for (int ship = 1; ship < plan.Ships && refused == null; ship++)
                refused = Fly(before, ship, null, null, out units[ship], out numbers[ship]);
            if (refused != null)
            {
                LogRouteShips(plan, double.NaN, -1, "no further ships: " + refused);
                return null;
            }
            var flightBefore = new GhostPlaybackLogic.FlightShips(units, numbers);
            if (double.IsPositiveInfinity(plan.Recorded.EarlierRun.UntilUT))
            {
                LogRouteShips(plan, double.NaN, -1, "another number of ships");
                return flightBefore;
            }

            double fromUT = plan.Mission.LoopRules107FromUT, windowSeconds = plan.Clock.ReaimSchedule.Value.SynodicPeriodSeconds;
            long windowsLater = (long)Math.Round((WindowStartUT(plan.Clock) - WindowStartUT(first106)) / windowSeconds);
            string FlyToday(long number, GhostPlaybackLogic.EarlierLoopRun finishes, out GhostPlaybackLogic.LoopUnit flying)
            {
                // Its ship's place among the windows of one round, not `number * Stride`: the last ship may leave a shorter step.
                long window = number / plan.Ships * plan.Windows + number % plan.Ships * plan.Stride;
                return Fly(plan, (int)(number % plan.Ships), window - windowsLater, finishes, out flying, out _);
            }

            if (!first106.OfFlight(flightBefore).Launches.TryGetActive(fromUT, out long last))
                last = -1L;
            refused = FlyToday(last + 1L, null, out GhostPlaybackLogic.LoopUnit next);
            if (refused == null && next.Launches.LaunchUT(0) <= fromUT + SameClockSeconds)
                last++;

            var today = new GhostPlaybackLogic.LoopUnit[plan.Ships];
            var numbersToday = new long[plan.Ships];
            for (int i = 1; i <= plan.Ships && refused == null; i++)
            {
                long number = last + i;
                int ship = (int)(number % plan.Ships);
                GhostPlaybackLogic.EarlierLoopRun finishes = null;
                long cycle = (number - plan.Ships - numbers[ship]) / plan.Ships;
                if (cycle >= 0L && TryGetRunUnderWay(units[ship], units[ship].Launches.LaunchUT(cycle) + SameClockSeconds, out _, out double untilUT)
                    && untilUT > fromUT)
                    finishes = new GhostPlaybackLogic.EarlierLoopRun(units[ship], untilUT, untilUT);
                refused = FlyToday(number, finishes, out today[ship]);
                numbersToday[ship] = number;
            }
            LogRouteShips(plan, fromUT, last, refused);
            if (refused != null)
                return flightBefore;
            own = today[0];
            return new GhostPlaybackLogic.FlightShips(today, numbersToday, flightBefore, last);
        }

        /// <summary>
        /// One ship of a supply route that has several under way, as it left where a pushed station changed its launch so that the
        /// ship would be somewhere else at once (<see cref="IsLostIn"/>). Its launch keeps its number and its window, so the
        /// others count on and its cargo is handed over once, when the ship as it left docks (<c>RouteLoopClock.DockCycleIndexAt</c>).
        /// Until both runs of that launch are over nothing of <paramref name="unit"/>'s is drawn. What it left by is saved with it (<see cref="SaveRuns"/>).
        /// </summary>
        private static GhostPlaybackLogic.LoopUnit KeepsShipOfSeveral(
            Mission mission, in GhostPlaybackLogic.LoopUnit unit, IReadOnlyList<Recording> rows, double nowUT, IStationGeometrySource source)
        {
            if (!(nowUT > 0.0) || (unit.EarlierRun != null && nowUT < unit.EarlierRun.UntilUT))
                return unit;
            string flight = RowsKey(mission, unit, rows);
            StationLaunchCommitment.LoopRun last = StationLaunchCommitment.RunOf(mission.Id, flight)?.OnRowsOf(unit.OwnerIndex);
            var now = new StationLaunchCommitment.LoopRun
            {
                Flight = flight, Unit = unit, OwnClock = unit, Stations = ReadStations(unit, source), By = source as StationReadings,
            };
            bool kept = last?.LeftBy != null && nowUT < last.Finishing?.UntilUT;
            StationLaunchCommitment.LoopRun left = kept ? last.LeftBy : last;
            double launchUT = double.NaN, untilUT = double.NaN, recordedUT = double.NaN;
            bool flies = left != null && TryGetRunUnderWay(left.Unit, nowUT, out launchUT, out untilUT, out recordedUT);
            if (kept && flies && IsBetweenPlanets(left.Unit, recordedUT) && !SameArrivalStation(left.Unit, unit))
                // On its way to a station that has moved it is aimed anew.
                kept = false;
            bool waits = false;
            if (kept)
                (launchUT, untilUT) = (last.WayFromUT, last.Finishing.UntilUT);
            else if (left != null && !flies && HasYetToLeave(left.Unit, unit, nowUT, out launchUT, out untilUT, out double otherUntilUT))
            {
                kept = waits = true;
                untilUT = Math.Max(untilUT, otherUntilUT);
            }
            else if (left != null && !flies)
            {
                // Its run is over, and the other timing would have it on its way again.
                launchUT = GhostPlaybackLogic.LastLoopLaunchUT(left.Unit, nowUT);
                untilUT = nowUT;
                kept = TryGetRunUnderWay(unit, nowUT, out double againUT, out _) && Math.Abs(againUT - launchUT) < SameWindowSeconds(unit, left.Unit);
            }
            else if (left != null)
                kept = IsLostIn(left.Unit, launchUT, untilUT, recordedUT, unit, nowUT)
                    || (OnlyItsStartMoved(left.Unit, unit, recordedUT) && !SameStartStation(left.Unit, unit));
            if (kept)
            {
                if (left != last.LeftBy)
                    untilUT = Math.Max(untilUT, EndOfLaunchNear(unit, flies ? WindowOfRunUT(left.Unit, nowUT, launchUT) : launchUT, SameWindowSeconds(unit, left.Unit)));
                else
                    now.LeftBySaid = last.LeftBySaid;
                if (!now.LeftBySaid && !SuppressLogging)
                {
                    now.LeftBySaid = true;
                    ParsekLog.Info("Mission",
                        $"MissionLoopUnit: mission='{mission.Name}' a station moved while ship {ShipRowId.ShipOf(mission.Id).ToString(CultureInfo.InvariantCulture)} of its route {(waits ? "has yet to leave" : "is on its way")}: " +
                        $"the ship {(waits ? "that leaves" : "launched")} at {launchUT.ToString("F1", CultureInfo.InvariantCulture)} flies {(waits ? "as it was announced" : "on as it left")}, until {untilUT.ToString("F1", CultureInfo.InvariantCulture)}");
                }
                left.LeftBy = null;
                now.LeftBy = left;
                now.WayFromUT = launchUT;
                now.Finishing = MarkStations(new GhostPlaybackLogic.EarlierLoopRun(left.Unit, untilUT, untilUT), mission, source, left.Stations, nowUT);
            }
            StationLaunchCommitment.KeepRun(mission.Id, now);
            return kept ? unit.WithShipOnItsWay(now.Finishing) : unit;
        }

        /// <summary>
        /// The ships under way of a supply route that a pushed station gives more ships than it had. Each launch keeps its number,
        /// the window it leaves at, but another one of the ships flies it, on rows of its own (<see cref="GhostPlaybackLogic.FlightShips"/>).
        /// So what each of them left by is handed to that ship as a loaded save would hand it on (<see cref="TakeUpSavedRuns"/>),
        /// and it flies on as it left (<see cref="KeepsShipOfSeveral"/>).
        /// </summary>
        private static void MoveShipsToTheirRows(
            Mission mission, in GhostPlaybackLogic.LoopUnit unit, IReadOnlyList<Recording> committed, StationReadings now, BuildBySavedReadings build)
        {
            double nowUT = mission.RouteLadderBuildUT;
            int ships = PlannedShips(unit, out int windows, out int stride);
            if (ships <= 1 || stride != 1 || double.IsNaN(mission.RouteShipsFromUT) || !(nowUT > 0.0) || unit.EarlierRun != null || now == null
                || !WaitsForAMoon(unit))
                return;
            double window = unit.ReaimSchedule.Value.SynodicPeriodSeconds, firstUT = WindowStartUT(unit);
            var moved = new Dictionary<int, ConfigNode>();
            var toLeave = new HashSet<int>();
            announced.Clear();
            int had = 0;
            for (int row = 0; row < Math.Max(ships, had); row++)
            {
                StationLaunchCommitment.LoopRun last = StationLaunchCommitment.LastRunOf(ShipRowId.Of(mission.Id, row));
                if (last == null)
                    continue;
                int before = PlannedShips(last.Unit, out int windowsBefore, out _);
                if (row == 0 && (before <= 1 || before == ships))
                    return;
                if (before == ships)
                    continue;
                had = Math.Max(had, before);
                bool kept = last.LeftBy != null && nowUT < last.Finishing?.UntilUT;
                StationLaunchCommitment.LoopRun left = kept ? last.LeftBy : last;
                // Where none is on its way the next one that leaves is asked for: the other clock may have sent it by now (HasYetToLeave).
                bool waits = !kept && !TryGetRunUnderWay(left.Unit, nowUT, out _, out _);
                double atUT = kept ? Math.Min(nowUT, last.Finishing.UntilUT - SameClockSeconds)
                    : waits ? GhostPlaybackLogic.NextLoopLaunchUT(left.Unit, nowUT) + SameClockSeconds : nowUT;
                if (!TryGetKeptRun(left.Unit, atUT, kept ? last.WayFromUT : double.NaN, out double launchUT, out double untilUT) || !(nowUT < untilUT)
                    || !left.Unit.Launches.TryGetActive(launchUT + SameClockSeconds, out long cycle))
                    continue;
                long number = (long)Math.Round((WindowStartUT(left.Unit) + cycle * left.Unit.CadenceSeconds - firstUT) / window);
                int to = (int)(((number % ships) + ships) % ships);
                ConfigNode node = WriteRun(
                    ShipRowId.Of(mission.Id, to), RunKind.Way, new StationLaunchCommitment.LoopRun
                    {
                        Flight = OnRowsOfShip(left.Flight, to), LeftBy = left, WayFromUT = launchUT,
                        Finishing = new GhostPlaybackLogic.EarlierLoopRun(left.Unit, kept ? last.Finishing.UntilUT : untilUT, untilUT),
                    }, nowUT, left.By, left.Kept);
                // A ship that is on its way goes before one that has yet to leave.
                if (node == null || (moved.ContainsKey(to) && (waits || !toLeave.Contains(to))))
                    continue;
                toLeave.Remove(to);
                // The recorded flight's own ship is built from its first window on, any other from the one it is saved with.
                StationLaunchCommitment.SaveWindows(node, new Reaim.KeptWindows { Count = windowsBefore, FirstDepartureUT = firstUT + number * window });
                NoteSavedAt(node, nowUT);
                if (!waits)
                    moved[to] = node;
                else if (to > 0)
                    announced[ShipRowId.Of(mission.Id, to)] = node;
                else if (HasYetToLeave(left.Unit, unit, nowUT, out _, out _, out double otherUntilUT))
                {
                    moved[to] = Until(node, otherUntilUT);
                    toLeave.Add(to);
                }
            }
            for (int row = 0; row < Math.Max(ships, had); row++)
                StationLaunchCommitment.ForgetWayOf(ShipRowId.Of(mission.Id, row));
            foreach (KeyValuePair<int, ConfigNode> of in moved)
                savedRuns[ShipRowId.Of(mission.Id, of.Key)] = new List<ConfigNode> { of.Value };
            if (!SuppressLogging)
                ParsekLog.Info("Mission",
                    $"MissionLoopUnit: mission='{mission.Name}' has {ships.ToString(CultureInfo.InvariantCulture)} ships since a station moved, " +
                    $"{had.ToString(CultureInfo.InvariantCulture)} before: {(moved.Count - toLeave.Count).ToString(CultureInfo.InvariantCulture)} under way go on with their launches");
            // The further ships take theirs up as they are built (TryBuildShip).
            KeepSavedRuns(mission, unit, committed, now, TakeUpSavedRuns(mission, now, build, out _));
        }

        // The launches that were still to come as a push gave a route more ships, by the ship that is to fly each, until that one is built.
        private static readonly Dictionary<string, ConfigNode> announced = new Dictionary<string, ConfigNode>(StringComparer.Ordinal);

        private static ConfigNode Until(ConfigNode node, double untilUT)
        {
            if (!(double.Parse(node.GetValue("untilUT"), CultureInfo.InvariantCulture) >= untilUT))
                node.SetValue("untilUT", untilUT.ToString("R", CultureInfo.InvariantCulture));
            return node;
        }

        // What a further ship's rows are called by, and the recorded flight's own are not.
        private static string OnRowsOfShip(string flight, int ship)
        {
            string[] parts = flight.Split('|');
            for (int i = 0; i < parts.Length; i++)
            {
                string[] row = parts[i].Split(':');
                if (row.Length == 4)
                    parts[i] = row[0] + ":" + ShipRowId.Of(ShipRowId.Recorded(row[1]), ship) + ":" + row[2] + ":" + row[3];
            }
            return string.Join("|", parts);
        }

        private static bool KeepsRunsOfRoute(ShipPlan plan, bool asks) => !asks && !plan.IsOf106 && plan.Mission.IsRouteOwned;

        // A further ship whose runs no clock of the flight finishes: of a route it is kept as it left, or taken up from the save.
        private static GhostPlaybackLogic.LoopUnit KeepsShipOfRoute(
            Mission mission, Mission flight, bool ofRoute, GhostPlaybackLogic.LoopUnit unit, IReadOnlyList<Recording> rows, IBodyInfo bodyInfo, List<SavedRun> saved,
            BuildBySavedReadings build)
        {
            if (ofRoute)
            {
                if (announced.TryGetValue(mission.Id, out ConfigNode node) && announced.Remove(mission.Id) && (saved == null || saved.Count == 0)
                    && TryGetRunUnderWay(unit, BuildClock(flight, bodyInfo), out double leftUT, out double untilUT)
                    && BuildClock(flight, bodyInfo) - leftUT > SameShipSeconds)
                {
                    savedRuns[mission.Id] = new List<ConfigNode> { Until(node, untilUT) };
                    saved = TakeUpSavedRuns(mission, bodyInfo as StationReadings, build, out _);
                }
                KeepSavedRuns(mission, unit, rows, bodyInfo as StationReadings, saved);
                unit = KeepsShipOfSeveral(mission, unit, rows, BuildClock(flight, bodyInfo), bodyInfo as IStationGeometrySource);
            }
            StationLaunchCommitment.KeepDockedShips(mission.Id, unit, BuildClock(mission, bodyInfo));
            return unit;
        }

        // When the run of the launch of `unit` within nearSeconds of launchUT is over; NegativeInfinity where it has none.
        private static double EndOfLaunchNear(in GhostPlaybackLogic.LoopUnit unit, double launchUT, double nearSeconds)
        {
            long cycle = Math.Max(0L, (long)Math.Round((launchUT - unit.PhaseAnchorUT) / unit.CadenceSeconds));
            double leavesUT = unit.Launches.LaunchUT(cycle);
            return Math.Abs(leavesUT - launchUT) < nearSeconds && TryGetRunUnderWay(unit, leavesUT + SameClockSeconds, out _, out double endsUT)
                ? endsUT : double.NegativeInfinity;
        }

        private static void LogRouteShips(ShipPlan plan, double fromUT, long last, string keepsBecause)
        {
            if (SuppressLogging)
                return;
            var ic = CultureInfo.InvariantCulture;
            string line = $"MissionLoopUnit: mission='{plan.Mission.Name}' route ships={plan.Ships.ToString(ic)} ";
            if (keepsBecause != null)
                ParsekLog.InfoRateLimited("Reaim", "route-ships-kept|" + plan.Mission.Id + "|" + keepsBecause,
                    line + "keep the rules of 1.0.6 until the route is started again: " + keepsBecause, 60.0);
            else
                ParsekLog.InfoRateLimited("Reaim", "route-ships-handed-over|" + plan.Mission.Id + "|" + last.ToString(ic),
                    line + $"hand over from={fromUT.ToString("F1", ic)} lastLaunchBefore={last.ToString(ic)}: each ends its run as it left", 60.0);
        }
    }
}
