using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    // A flight between planets that is longer than the time between two transfer windows leaves at every
    // window, several ships at once (owner ruling 2026-12-24, docs/dev/plans/plan-ships-at-every-window.md).
    // The unit built for the recorded flight leaves at every k-th window; the ships in between are the same
    // build on rows of their own, each counted from its own first window.
    internal static partial class MissionLoopUnitBuilder
    {
        /// <summary>One flight that gets further ships, and what their builds need.</summary>
        private sealed class ShipPlan
        {
            public Mission Mission;
            public GhostPlaybackLogic.LoopUnit Recorded;
            public int Ships;         // the recorded flight's own among them
            public int Stride;        // windows between two launches of the flight
            public int Windows;       // windows between two launches of one ship
            public List<int> Rows;    // the committed rows every further ship gets
            public List<RecordingTree> Trees;
        }

        /// <summary>
        /// The ships of a flight that launches every <paramref name="windows"/> windows, and how many windows
        /// lie between two launches of the flight: one, and more only where that would put more than
        /// <see cref="GhostPlayback.MaxOverlapMissionInstances"/> ships under way at once. Pure.
        /// </summary>
        internal static int ShipsFor(int windows, out int stride)
        {
            stride = 1;
            if (windows <= 1)
                return 1;
            int most = GhostPlayback.MaxOverlapMissionInstances;
            stride = (windows + most - 1) / most;
            return (windows + stride - 1) / stride;
        }

        /// <summary>
        /// The ships of <paramref name="unit"/>, the build of the recorded flight, 1 when it has no further ones. A
        /// route with several stops keeps a ship back while the one before it is between its first and its last
        /// dock (<see cref="Mission.RouteStopsApartSeconds"/>), so that whoever counts the docks sees one run's
        /// after the other's: with a quarter of a window to spare for docks that move a little, or as much as a
        /// wait for the station or the landing place can move them. Pure.
        /// </summary>
        internal static int PlannedShips(
            in GhostPlaybackLogic.LoopUnit unit, double stopsApartSeconds, out int windows, out int stride)
        {
            windows = WindowsPerLaunch(unit);
            int ships = ShipsFor(windows, out stride);
            if (ships <= 1 || !(stopsApartSeconds > 0.0))
                return ships;
            double window = unit.ReaimSchedule.Value.SynodicPeriodSeconds;
            double spare = 0.25 * window;
            if (unit.ArrivalAlignPeriodSeconds > spare)
                spare = unit.ArrivalAlignPeriodSeconds;
            if (unit.HasDescentTrigger && unit.DestinationBodyRotationPeriodSeconds > spare)
                spare = unit.DestinationBodyRotationPeriodSeconds;
            double apart = Math.Ceiling((stopsApartSeconds + spare) / window);
            stride = (int)Math.Min(Math.Max(apart, stride), windows);
            return windows / stride;
        }

        /// <summary>
        /// The windows between two launches of a unit that may have further ships: a flight aimed anew from
        /// one planet to another. 1 for every other unit. Pure.
        /// </summary>
        internal static int WindowsPerLaunch(in GhostPlaybackLogic.LoopUnit unit)
        {
            if (!unit.IsReaim || !unit.ReaimSchedule.HasValue || unit.DrawsEachLaunch || unit.Launches.IsListed)
                return 1;
            double window = unit.ReaimSchedule.Value.SynodicPeriodSeconds;
            if (!(window > 0.0) || !(unit.CadenceSeconds > 0.0))
                return 1;
            double windows = Math.Round(unit.CadenceSeconds / window);
            return windows >= 2.0 && windows <= 10000.0
                && Math.Abs(unit.CadenceSeconds - windows * window) <= SameClockSeconds
                ? (int)windows : 1;
        }

        /// <summary>
        /// <see cref="TryBuildLoopUnitForSelection"/> for a reader that counts the launches of the whole
        /// flight: where it has several ships under way the unit is that of all of them
        /// (<see cref="GhostPlaybackLogic.LoopUnit.OfFlight"/>), the same ships <see cref="Build"/> gives the
        /// scenes. Its members are the recorded flight's.
        /// </summary>
        internal static bool TryBuildFlightForSelection(
            Mission mission,
            IReadOnlyList<RecordingTree> trees,
            IReadOnlyList<Recording> committed,
            double autoLoopIntervalSeconds,
            IBodyInfo bodyInfo,
            TransitedBodyRotationMode transitedBodyRotationMode,
            bool forceFaithful,
            out GhostPlaybackLogic.LoopUnit unit,
            IReadOnlyList<RecordingSupersedeRelation> supersedes = null)
        {
            if (!TryBuildLoopUnitForSelection(
                    mission, trees, committed, autoLoopIntervalSeconds, bodyInfo, transitedBodyRotationMode,
                    forceFaithful, out unit, supersedes))
                return false;
            GhostPlaybackLogic.ShipUnits ships = AddShips(
                new List<KeyValuePair<Mission, GhostPlaybackLogic.LoopUnit>>
                    { new KeyValuePair<Mission, GhostPlaybackLogic.LoopUnit>(mission, unit) },
                trees, committed, autoLoopIntervalSeconds, bodyInfo, transitedBodyRotationMode, forceFaithful, supersedes,
                new Dictionary<int, GhostPlaybackLogic.LoopUnit>(), new Dictionary<int, int>());
            if (ships != null && ships.TryGet(unit.OwnerIndex, out GhostPlaybackLogic.FlightShips flight))
                unit = unit.OfFlight(flight);
            return true;
        }

        // The clock a route's cursors were saved on is this unit's: its own, or that of the whole flight where
        // the route counted the launches of all its ships.
        private static bool IsSavedClock(Mission mission, in GhostPlaybackLogic.LoopUnit unit)
        {
            if (!mission.HasEarlierClock)
                return false;
            if (IsClock(unit, mission.EarlierCadenceSeconds, mission.EarlierPhaseAnchorUT))
                return true;
            return !double.IsNaN(mission.RouteShipsFromUT)
                && Math.Abs(unit.CadenceSeconds / PlannedShips(unit, mission.RouteStopsApartSeconds, out _, out _) - mission.EarlierCadenceSeconds)
                    <= SameClockSeconds
                && Math.Abs(unit.PhaseAnchorUT - mission.EarlierPhaseAnchorUT) <= SameClockSeconds;
        }

        /// <summary>
        /// Builds the units of the further ships beside <paramref name="unitsByOwner"/>'s, on rows after the
        /// committed ones. Null when no flight has several ships: the set is then exactly today's.
        /// </summary>
        private static GhostPlaybackLogic.ShipUnits AddShips(
            List<KeyValuePair<Mission, GhostPlaybackLogic.LoopUnit>> built,
            IReadOnlyList<RecordingTree> trees,
            IReadOnlyList<Recording> committed,
            double autoLoopIntervalSeconds,
            IBodyInfo bodyInfo,
            TransitedBodyRotationMode transitedBodyRotationMode,
            bool forceFaithful,
            IReadOnlyList<RecordingSupersedeRelation> supersedes,
            Dictionary<int, GhostPlaybackLogic.LoopUnit> unitsByOwner,
            Dictionary<int, int> ownerByIndex)
        {
            var plans = new List<ShipPlan>();
            for (int i = 0; i < built.Count; i++)
            {
                // Whoever counts the launches says first from when the further ships count.
                if (LaunchSettings.For(built[i].Key).ShipsFollowTheFirst && double.IsNaN(built[i].Key.RouteShipsFromUT))
                    continue;
                int ships = PlannedShips(
                    built[i].Value, built[i].Key.RouteStopsApartSeconds, out int windows, out int stride);
                if (ships > 1)
                    plans.Add(new ShipPlan
                    {
                        Mission = built[i].Key, Recorded = built[i].Value, Ships = ships, Stride = stride, Windows = windows,
                    });
            }
            if (plans.Count == 0)
                return null;

            // One order for the same flights however the missions are listed, so a rebuild moves no row.
            plans.Sort((a, b) => string.CompareOrdinal(a.Mission.TreeId, b.Mission.TreeId));
            var rows = new List<Recording>();
            foreach (ShipPlan plan in plans)
            {
                CollectShipRows(plan, trees, committed, supersedes);
                for (int ship = 1; ship < plan.Ships; ship++)
                    foreach (int index in plan.Rows)
                        rows.Add(committed[index].CreateShipRow(ship));
            }
            var shipRows = new ShipRows(rows);
            shipRows.Refresh(committed, -1);
            var all = new List<Recording>(committed.Count + rows.Count);
            all.AddRange(committed);
            for (int i = 0; i < shipRows.Count; i++)
                all.Add(shipRows[i]);
            Dictionary<string, int> indexById = MissionMemberWindows.BuildIndexById(all);

            var flights = new Dictionary<int, GhostPlaybackLogic.FlightShips>();
            foreach (ShipPlan plan in plans)
            {
                var units = new List<GhostPlaybackLogic.LoopUnit> { plan.Recorded };
                var firstLaunch = new List<long> { 0 };
                string refused = null;
                for (int ship = 1; ship < plan.Ships && refused == null; ship++)
                {
                    GhostPlaybackLogic.LoopUnit unit = default;
                    long first = 0;
                    try
                    {
                        refused = TryBuildShip(
                            plan, ship, trees, all, indexById, autoLoopIntervalSeconds, bodyInfo, transitedBodyRotationMode,
                            forceFaithful, supersedes, out unit, out first);
                    }
                    catch (Exception ex)
                    {
                        // The recorded flights' own units are built by now: they go on without this one's further ships.
                        refused = ex.GetType().Name + " " + ex.Message;
                    }
                    if (refused == null)
                    {
                        units.Add(unit);
                        firstLaunch.Add(first);
                    }
                }
                LogShips(plan, units, refused);
                // Fewer ships would leave at windows of uneven distance and count wrong: all or none.
                if (refused != null)
                    continue;
                for (int ship = 1; ship < units.Count; ship++)
                {
                    unitsByOwner[units[ship].OwnerIndex] = units[ship];
                    foreach (int member in units[ship].MemberIndices)
                        ownerByIndex[member] = units[ship].OwnerIndex;
                }
                flights[plan.Recorded.OwnerIndex] =
                    new GhostPlaybackLogic.FlightShips(units.ToArray(), firstLaunch.ToArray());
            }
            return new GhostPlaybackLogic.ShipUnits(shipRows, flights);
        }

        // The rows a further ship needs: the unit's members and what rides on them, by committed index.
        private static void CollectShipRows(
            ShipPlan plan, IReadOnlyList<RecordingTree> trees, IReadOnlyList<Recording> committed,
            IReadOnlyList<RecordingSupersedeRelation> supersedes)
        {
            var members = new HashSet<int>(plan.Recorded.MemberIndices);
            RecordingTree tree = FindTree(trees, plan.Mission.TreeId);
            var riders = new HashSet<Recording>(CollectLoopRiders(
                committed, plan.Recorded.MemberIndices,
                MissionCountingFlight.Of(tree, MissionStructureBuilder.Build(tree), supersedes).Tree));
            plan.Rows = new List<int>();
            var treeIds = new HashSet<string>(StringComparer.Ordinal) { tree.Id };
            for (int i = 0; i < committed.Count; i++)
            {
                if (committed[i] == null || !(members.Contains(i) || riders.Contains(committed[i])))
                    continue;
                plan.Rows.Add(i);
                if (committed[i].TreeId != null)
                    treeIds.Add(committed[i].TreeId);
            }
            plan.Trees = new List<RecordingTree>();
            foreach (string id in treeIds)
            {
                RecordingTree of = FindTree(trees, id);
                if (of != null)
                    plan.Trees.Add(of);
            }
        }

        // One further ship; the reason it cannot fly, null when it can.
        private static string TryBuildShip(
            ShipPlan plan, int ship, IReadOnlyList<RecordingTree> trees, IReadOnlyList<Recording> rows,
            Dictionary<string, int> indexById, double autoLoopIntervalSeconds, IBodyInfo bodyInfo,
            TransitedBodyRotationMode transitedBodyRotationMode, bool forceFaithful,
            IReadOnlyList<RecordingSupersedeRelation> supersedes,
            out GhostPlaybackLogic.LoopUnit unit, out long firstLaunch)
        {
            unit = default;
            firstLaunch = 0;
            GhostPlaybackLogic.LoopUnit recorded = plan.Recorded;
            double window = recorded.ReaimSchedule.Value.SynodicPeriodSeconds;
            // Windows from the recorded flight's own first one, always the ship's own place between its launches.
            // While that flight still finishes a run on an earlier clock the ship may leave before it.
            long first = (long)ship * plan.Stride;
            double late = (ShipsLeaveFrom(plan.Mission, recorded, window) - (recorded.PhaseAnchorUT + first * window))
                / (plan.Windows * window);
            long turns = double.IsNaN(late) ? 0 : (long)Math.Ceiling(late);
            if (turns < 0
                && (recorded.EarlierRun == null || LaunchSettings.For(plan.Mission).ShipsFollowTheFirst))
                turns = 0;
            first += turns * plan.Windows;
            firstLaunch = ship + turns * plan.Ships;

            Mission mission = plan.Mission.ForShip(ship);
            List<RecordingTree> shipTrees = TreesOfShip(plan, ship, trees, rows, indexById);
            IReadOnlyList<RecordingSupersedeRelation> shipSupersedes = SupersedesOfShip(supersedes, ship);
            var counting = new Dictionary<string, int>(indexById);
            foreach (string id in EffectiveState.ComputeSupersededRecordingIdsByRelation(rows, shipSupersedes))
                counting.Remove(id);

            // Half a window before the one wanted, then once more by as many windows as it came out off:
            // the build keeps a day or a moon orbit of room before its first launch.
            double notBeforeUT = recorded.PhaseAnchorUT + (first - 0.5) * window;
            for (int attempt = 0; attempt < 2; attempt++)
            {
                bool ok;
                int[] members;
                using (ParsekLog.SuppressScope())
                    ok = TryBuildMissionUnit(
                        mission, shipTrees, rows, counting, autoLoopIntervalSeconds, bodyInfo, transitedBodyRotationMode,
                        forceFaithful, null, null, shipSupersedes, UnitTiming.From(notBeforeUT).AsTrial(), out unit, out members);
                if (!ok)
                    return "no unit";
                if (!unit.IsReaim || !unit.ReaimSchedule.HasValue
                    || Math.Abs(unit.CadenceSeconds - recorded.CadenceSeconds) > SameClockSeconds)
                    return "another cadence " + unit.CadenceSeconds.ToString("F0", CultureInfo.InvariantCulture);
                if (members.Length != recorded.MemberIndices.Length)
                    return "other members " + members.Length.ToString(CultureInfo.InvariantCulture);
                double off = Math.Round((unit.PhaseAnchorUT - recorded.PhaseAnchorUT) / window) - first;
                if (off == 0.0)
                    return null;
                notBeforeUT -= off * window;
            }
            return "not at its window";
        }

        /// <summary>
        /// The UT from which the further ships of a flight leave, NaN when it never ran on an earlier timing:
        /// then they simply follow the recorded flight's first launch. A loop that ran before today's timing
        /// began had one ship, so none is found in the middle of a flight it never started, and a window its
        /// earlier clock has flown or announced is not flown again.
        /// </summary>
        private static double ShipsLeaveFrom(Mission mission, in GhostPlaybackLogic.LoopUnit recorded, double window)
        {
            if (!double.IsNaN(mission.RouteShipsFromUT))
                return mission.RouteShipsFromUT;
            double fromUT = mission.LoopTrueWindowsFromUT;
            if (!RanBefore(mission, recorded, fromUT))
                return double.NaN;
            GhostPlaybackLogic.EarlierLoopRun earlier = recorded.EarlierRun;
            if (earlier == null)
                return fromUT;
            double lastUT = GhostPlaybackLogic.NextLoopLaunchUT(earlier.Unit, fromUT);
            if (!(lastUT < earlier.UntilUT))
                GhostPlaybackLogic.TryGetRunUnderWay(earlier.Unit, fromUT, out lastUT, out _);
            return LaunchesFrom(fromUT, lastUT, 0.5 * window);
        }

        private static List<RecordingTree> TreesOfShip(
            ShipPlan plan, int ship, IReadOnlyList<RecordingTree> trees, IReadOnlyList<Recording> rows,
            Dictionary<string, int> indexById)
        {
            Recording RowOf(Recording recorded)
                => indexById.TryGetValue(ShipRowId.Of(recorded.RecordingId, ship), out int row)
                    ? rows[row] : recorded.CreateShipRow(ship);
            var of = new List<RecordingTree>(trees.Count);
            for (int t = 0; t < trees.Count; t++)
                of.Add(plan.Trees.Contains(trees[t]) ? trees[t].ForShip(ship, RowOf) : trees[t]);
            return of;
        }

        private static List<RecordingSupersedeRelation> SupersedesOfShip(
            IReadOnlyList<RecordingSupersedeRelation> supersedes, int ship)
        {
            var of = new List<RecordingSupersedeRelation>();
            for (int i = 0; supersedes != null && i < supersedes.Count; i++)
            {
                of.Add(supersedes[i]);
                if (supersedes[i] != null)
                    of.Add(new RecordingSupersedeRelation
                    {
                        RelationId = ShipRowId.Of(supersedes[i].RelationId, ship),
                        OldRecordingId = ShipRowId.Of(supersedes[i].OldRecordingId, ship),
                        NewRecordingId = ShipRowId.Of(supersedes[i].NewRecordingId, ship),
                        UT = supersedes[i].UT,
                        CreatedRealTime = supersedes[i].CreatedRealTime,
                    });
            }
            return of;
        }

        private static void LogShips(ShipPlan plan, List<GhostPlaybackLogic.LoopUnit> units, string refused)
        {
            if (SuppressLogging)
                return;
            var ic = CultureInfo.InvariantCulture;
            string line = $"MissionLoopUnit: mission='{plan.Mission.Name}' longer than its windows: every " +
                $"{plan.Windows.ToString(ic)} windows ({plan.Recorded.ReaimSchedule.Value.SynodicPeriodSeconds.ToString("F0", ic)}s each)";
            if (refused != null)
            {
                ParsekLog.WarnRateLimited("Reaim", "ships-refused|" + plan.Mission.Id + "|" + refused,
                    line + $" keeps ONE ship: ship={units.Count.ToString(ic)} reason={refused}", 60.0);
                return;
            }
            var first = new List<string>(units.Count);
            foreach (GhostPlaybackLogic.LoopUnit unit in units)
                first.Add(unit.PhaseAnchorUT.ToString("F0", ic));
            ParsekLog.Info("Reaim", line + $" flies ships={units.Count.ToString(ic)} one each " +
                $"{plan.Stride.ToString(ic)} window(s) rowsPerShip={plan.Rows.Count.ToString(ic)} firstLaunches=[{string.Join(", ", first)}]");
        }
    }
}
