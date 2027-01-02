using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Parsek
{
    // A flight between planets that is longer than the time between two transfer windows leaves at every
    // window, several ships at once (owner ruling 2026-12-24, docs/dev/done/plans/plan-ships-at-every-window.md).
    // The unit built for the recorded flight leaves at every k-th window; the ships in between are the same
    // build on rows of their own, each counted from its own first window. A tour there and back finds its launches by a
    // search, one of each window: its ships take them in turn.
    internal static partial class MissionLoopUnitBuilder
    {
        /// <summary>One flight that gets further ships, and what their builds need.</summary>
        private sealed class ShipPlan
        {
            public Mission Mission;
            public GhostPlaybackLogic.LoopUnit Recorded;
            public GhostPlaybackLogic.LoopUnit Clock; // Recorded before its stations made it finish a run
            public int Ships;         // the recorded flight's own among them
            public int Stride;        // windows between two launches of the flight
            public int Windows;       // windows between two launches of one ship
            public Parsek.Reaim.TourLaunches Tour; // the launches of all ships of a tour; null on every other flight
            public List<int> Rows;    // the committed rows every further ship gets
            public List<RecordingTree> Trees;
            public bool IsOf106;      // the ships as 1.0.6 sent them, read for the runs they have under way
            public double LeaveFromUT = double.NaN; // from when the ships leave after the rules of 1.0.7 began
            public GhostPlaybackLogic.LoopUnit? OnlyFinishes; // a loop's flight as 1.0.6 had it: the further ships end their runs of it and leave no more
            public GhostPlaybackLogic.LoopUnit? RouteBefore; // a route's flight as 1.0.6 had it, whose launches it counts on from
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

        /// <summary>The ships of <paramref name="unit"/>, the build of the recorded flight, 1 when it has no
        /// further ones. Pure.</summary>
        internal static int PlannedShips(in GhostPlaybackLogic.LoopUnit unit, out int windows, out int stride) =>
            ShipsFor(windows = WindowsPerLaunch(unit), out stride);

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
            var unitsByOwner = new Dictionary<int, GhostPlaybackLogic.LoopUnit>();
            GhostPlaybackLogic.ShipUnits ships = AddShips(
                new List<KeyValuePair<Mission, GhostPlaybackLogic.LoopUnit>>
                    { new KeyValuePair<Mission, GhostPlaybackLogic.LoopUnit>(mission, unit) },
                trees, committed, autoLoopIntervalSeconds, bodyInfo, transitedBodyRotationMode, forceFaithful, supersedes,
                unitsByOwner, new Dictionary<int, int>());
            // The recorded flight's own ship too, where all of them were handed over together.
            if (unitsByOwner.TryGetValue(unit.OwnerIndex, out GhostPlaybackLogic.LoopUnit handedOver))
                unit = handedOver;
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
                && Math.Abs(unit.CadenceSeconds / PlannedShips(unit, out _, out _) - mission.EarlierCadenceSeconds)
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
                GhostPlaybackLogic.LoopUnit? routeBefore = built[i].Key.IsRouteOwned ? built[i].Value.EarlierRun?.LoopOf106 : null;
                int ships = PlannedShips(routeBefore ?? built[i].Value, out int windows, out int stride);
                Parsek.Reaim.TourLaunches tour = built[i].Value.RelaunchSchedule?.FlightOfSeveralShips;
                if (tour != null)
                {
                    ships = windows = tour.Ships;
                    stride = 1;
                }
                // One ship at a time today, where 1.0.6 sent one in every window: those under way fly on.
                GhostPlaybackLogic.LoopUnit clock = TripTiming.KnowsItsStations(built[i].Key) ? built[i].Value
                    : StationLaunchCommitment.OwnClockOf(built[i].Key.Id, built[i].Value);
                GhostPlaybackLogic.LoopUnit? finishes = ships <= 1 && routeBefore == null ? clock.EarlierRun?.LoopOf106 : null;
                if (finishes.HasValue)
                    ships = PlannedShips(finishes.Value, out windows, out stride);
                if (ships > 1)
                    plans.Add(new ShipPlan
                    {
                        Mission = built[i].Key, Recorded = built[i].Value, Ships = ships, Stride = stride, Windows = windows, Tour = tour,
                        RouteBefore = routeBefore, OnlyFinishes = finishes,
                        Clock = clock,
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
                if (plan.RouteBefore.HasValue)
                {
                    GhostPlaybackLogic.FlightShips all106 = ShipsOfRouteHandedOver(plan, Fly, out GhostPlaybackLogic.LoopUnit own);
                    // Its own unit is what the scenes draw and the route counts by, also where it has no further ship.
                    unitsByOwner[own.OwnerIndex] = own;
                    if (all106 != null)
                        Keep(all106);
                    continue;

                    string Fly(ShipPlan of, int ship, long? atWindow, GhostPlaybackLogic.EarlierLoopRun finishes, out GhostPlaybackLogic.LoopUnit flying, out long number)
                    {
                        try
                        {
                            return TryBuildShip(of, ship, ship, finishes, trees, all, indexById, autoLoopIntervalSeconds, bodyInfo, transitedBodyRotationMode,
                                forceFaithful, supersedes, out flying, out number, atWindow: atWindow);
                        }
                        catch (Exception ex)
                        {
                            flying = default;
                            number = 0;
                            return ex.GetType().Name + " " + ex.Message;
                        }
                    }
                }
                if (plan.OnlyFinishes.HasValue)
                {
                    foreach (GhostPlaybackLogic.LoopUnit ship in ShipsThatOnlyFinish(
                        plan, trees, all, indexById, autoLoopIntervalSeconds, bodyInfo, transitedBodyRotationMode, forceFaithful, supersedes))
                        Put(ship);
                    continue;
                }
                var units = new List<GhostPlaybackLogic.LoopUnit> { plan.Recorded };
                GhostPlaybackLogic.EarlierLoopRun[] runs = RunsOf106(
                    plan, trees, all, indexById, autoLoopIntervalSeconds, bodyInfo, transitedBodyRotationMode, forceFaithful, supersedes);
                var firstLaunch = new List<long> { 0 };
                string refused = null;
                for (int ship = 1; ship < plan.Ships && refused == null; ship++)
                {
                    GhostPlaybackLogic.LoopUnit unit = default;
                    long first = 0;
                    try
                    {
                        refused = TryBuildShip(
                            plan, ship, ship, runs?[ship], trees, all, indexById, autoLoopIntervalSeconds, bodyInfo, transitedBodyRotationMode,
                            forceFaithful, supersedes, out unit, out first);
                    }
                    catch (Exception ex)
                    {
                        // The recorded flights' own units are built by now: they go on without this one's further ships.
                        refused = ex.GetType().Name + " " + ex.Message;
                    }
                    if (refused == null)
                    {
                        unit = WithItsShipOf106(
                            plan, ship, unit, trees, all, indexById, autoLoopIntervalSeconds, bodyInfo, transitedBodyRotationMode, forceFaithful, supersedes);
                        units.Add(unit.WithVesselsAsRecordedOf(plan.Recorded));
                        firstLaunch.Add(first);
                    }
                }
                LogShips(plan, units, refused);
                // Fewer ships would leave at windows of uneven distance and count wrong: all or none.
                if (refused != null)
                    continue;
                if (plan.Mission.IsRouteOwned && plan.Stride == 1)
                    StationLaunchCommitment.KeepFurtherShips(plan.Mission.Id, plan.Mission.RouteShipsFromUT, firstLaunch.Skip(1).ToArray());
                Keep(new GhostPlaybackLogic.FlightShips(units.ToArray(), firstLaunch.ToArray()));
            }
            return new GhostPlaybackLogic.ShipUnits(shipRows, flights);

            void Keep(GhostPlaybackLogic.FlightShips flight)
            {
                for (int ship = 1; ship < flight.Count; ship++)
                    Put(flight[ship]);
                flights[flight[0].OwnerIndex] = flight;
            }

            void Put(in GhostPlaybackLogic.LoopUnit ship)
            {
                unitsByOwner[ship.OwnerIndex] = ship;
                foreach (int member in ship.MemberIndices)
                    ownerByIndex[member] = ship.OwnerIndex;
            }
        }

        /// <summary>The rows the units of a set count by: the committed ones, then those of the further ships.</summary>
        private static IReadOnlyList<Recording> RowsOf(IReadOnlyList<Recording> committed, GhostPlaybackLogic.ShipUnits ships)
        {
            if (ships == null || ships.Rows.Count == 0)
                return committed;
            var all = new List<Recording>(committed);
            for (int i = 0; i < ships.Rows.Count; i++)
                all.Add(ships.Rows[i]);
            return all;
        }

        // The rows a further ship needs: the unit's members and what rides on them, by committed index.
        private static void CollectShipRows(
            ShipPlan plan, IReadOnlyList<RecordingTree> trees, IReadOnlyList<Recording> committed,
            IReadOnlyList<RecordingSupersedeRelation> supersedes)
        {
            var members = new HashSet<int>(plan.Recorded.MemberIndices);
            // Where the ships of today's flight part, the recorded flight's unit has not all of the recordings.
            if (plan.OnlyFinishes.HasValue)
                members.UnionWith(plan.OnlyFinishes.Value.MemberIndices);
            RecordingTree tree = FindTree(trees, MissionFlight.FlownTreeId(plan.Mission, trees));
            var riders = new HashSet<Recording>(CollectLoopRiders(
                committed, members.ToArray(),
                MissionCountingFlight.Of(tree, MissionStructureBuilder.Build(tree), supersedes).TimedTree));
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

        /// <summary>
        /// The runs the further ships of a loop had under way when the rules of 1.0.7 began, each to be finished first by the
        /// ship it stands at in the array; null for a flight that finishes no run of 1.0.6. Also says from when the ships
        /// leave after that (<see cref="ShipPlan.LeaveFromUT"/>): a window that one of them has flown is not flown again.
        /// The loop as 1.0.6 had it is worked out from saved data alone, so every load finds the same runs.
        /// </summary>
        private static GhostPlaybackLogic.EarlierLoopRun[] RunsOf106(
            ShipPlan plan, IReadOnlyList<RecordingTree> trees, IReadOnlyList<Recording> rows, Dictionary<string, int> indexById,
            double autoLoopIntervalSeconds, IBodyInfo bodyInfo, TransitedBodyRotationMode transitedBodyRotationMode, bool forceFaithful,
            IReadOnlyList<RecordingSupersedeRelation> supersedes)
        {
            GhostPlaybackLogic.LoopUnit? loop = plan.Clock.EarlierRun?.LoopOf106;
            if (loop == null || (plan.Tour != null && WindowsPerLaunch(loop.Value) <= 1))
                return null;
            ShipPlan before = PlanOf106(plan, loop.Value);
            double fromUT = plan.Mission.LoopRules107FromUT;
            double lastUT = LastLaunchOfTheRecordedFlight(plan.Clock.EarlierRun, fromUT);
            string Fly(int ship, int row, out GhostPlaybackLogic.LoopUnit flying)
                => TryBuildShip(before, ship, row, null, trees, rows, indexById, autoLoopIntervalSeconds, bodyInfo,
                    transitedBodyRotationMode, forceFaithful, supersedes, out flying, out _);
            var underWay = new List<(int Ship, int Row, double UntilUT, GhostPlaybackLogic.LoopUnit Unit)>();
            for (int ship = 1; ship < before.Ships; ship++)
            {
                int row = Math.Min(ship, plan.Ships - 1);
                if (Fly(ship, row, out GhostPlaybackLogic.LoopUnit flying) != null)
                    continue;
                bool flies = TryGetRunUnderWay(flying, fromUT, out double launchUT, out double untilUT);
                if (launchUT <= fromUT)
                    lastUT = double.IsNaN(lastUT) ? launchUT : Math.Max(lastUT, launchUT);
                if (flies)
                    underWay.Add((ship, row, untilUT, flying));
            }
            if (plan.Tour != null)
                return FinishedByATour(plan, underWay.ConvertAll(run => (run.Ship, run.UntilUT)), Fly);
            double window = plan.Clock.ReaimSchedule.Value.SynodicPeriodSeconds;
            plan.LeaveFromUT = LaunchesFrom(fromUT, lastUT, 0.5 * window);

            // Each run goes to the ship whose own window comes soonest after it: given out in any other order, a ship still
            // finishes a run at its window, and nothing leaves at that one.
            underWay.Sort((a, b) => a.UntilUT.CompareTo(b.UntilUT));
            double fromWindow = (plan.LeaveFromUT - plan.Clock.PhaseAnchorUT) / window;
            int[] ships = ShipsByNextWindow(plan.Ships, plan.Stride, plan.Windows, fromWindow);
            // The window whose even step is just over comes first where its ship can still fly it.
            int[] withTheOpenOne = ShipsByNextWindow(plan.Ships, plan.Stride, plan.Windows, fromWindow - Reaim.WindowPaths.MaxShiftWindows);
            bool FliesTheOpenOne(int ship)
            {
                try
                {
                    return TryBuildShip(plan, ship, ship, null, trees, rows, indexById, autoLoopIntervalSeconds, bodyInfo,
                            transitedBodyRotationMode, forceFaithful, supersedes, out GhostPlaybackLogic.LoopUnit open, out _, asks: true) == null
                        && WindowStartUT(open) < plan.LeaveFromUT;
                }
                catch (Exception ex)
                {
                    // Its own build throws too then, and is caught there: the recorded flight goes on without further ships.
                    ParsekLog.WarnRateLimited("Reaim", "open-window|" + plan.Mission.Id,
                        $"MissionLoopUnit: mission='{plan.Mission.Name}' ship {ship} could not be asked for the open window: {ex.GetType().Name} {ex.Message}", 60.0);
                    return false;
                }
            }
            if (ships.Length > 1 && withTheOpenOne[0] != ships[0] && FliesTheOpenOne(withTheOpenOne[0]))
                ships = withTheOpenOne;
            int dropped = Math.Max(0, underWay.Count - ships.Length), finishing = 0;
            var runs = new GhostPlaybackLogic.EarlierLoopRun[plan.Ships];
            for (int i = dropped; i < underWay.Count; i++)
            {
                (int ship, int row, double untilUT, GhostPlaybackLogic.LoopUnit flying) = underWay[i];
                int to = ships[ships.Length - underWay.Count + i];
                if (to != row && Fly(ship, to, out flying) != null)
                {
                    dropped++;
                    continue;
                }
                runs[to] = new GhostPlaybackLogic.EarlierLoopRun(flying, untilUT, untilUT);
                finishing++;
            }
            if (!SuppressLogging)
                ParsekLog.InfoRateLimited("Reaim", "ships-of-106|" + plan.Mission.Id + "|" + finishing + "|" + dropped,
                    $"MissionLoopUnit: mission='{plan.Mission.Name}' further ships finish their runs: shipsBefore={before.Ships} " +
                    $"finishing={finishing} withoutAShip={dropped} from={fromUT.ToString("F1", CultureInfo.InvariantCulture)} " +
                    $"newLaunchesFrom={plan.LeaveFromUT.ToString("F1", CultureInfo.InvariantCulture)}", 60.0);
            return runs;
        }

        /// <summary>
        /// The further ships of a loop that has one ship at a time by today's timing and had several by that of 1.0.6
        /// (<see cref="ShipPlan.OnlyFinishes"/>): each that was under way when the rules of 1.0.7 began ends its run as it left, and
        /// leaves no more. The recorded flight's own unit flies every launch after that, so none of these counts as a ship of it.
        /// </summary>
        private static List<GhostPlaybackLogic.LoopUnit> ShipsThatOnlyFinish(
            ShipPlan plan, IReadOnlyList<RecordingTree> trees, IReadOnlyList<Recording> rows, Dictionary<string, int> indexById,
            double autoLoopIntervalSeconds, IBodyInfo bodyInfo, TransitedBodyRotationMode transitedBodyRotationMode, bool forceFaithful,
            IReadOnlyList<RecordingSupersedeRelation> supersedes)
        {
            ShipPlan before = PlanOf106(plan, plan.OnlyFinishes.Value);
            var finishing = new List<GhostPlaybackLogic.LoopUnit>();
            string refused = null;
            for (int ship = 1; ship < before.Ships; ship++)
            {
                string why;
                GhostPlaybackLogic.LoopUnit flying = default;
                try
                {
                    why = TryBuildShip(before, ship, ship, null, trees, rows, indexById, autoLoopIntervalSeconds, bodyInfo,
                        transitedBodyRotationMode, forceFaithful, supersedes, out flying, out _);
                }
                catch (Exception ex)
                {
                    // The recorded flight's own unit is built by now: it goes on without this ship.
                    why = ex.GetType().Name + " " + ex.Message;
                }
                if (why != null)
                    refused = "ship " + ship.ToString(CultureInfo.InvariantCulture) + ": " + why;
                else if (TryGetRunUnderWay(flying, plan.Mission.LoopRules107FromUT, out _, out double untilUT))
                    finishing.Add(flying.WithVesselsAsRecordedOf(plan.Recorded).UntilItsRunIsOver(untilUT));
            }
            if (!SuppressLogging)
                ParsekLog.InfoRateLimited("Reaim", "ships-only-finish|" + plan.Mission.Id + "|" + finishing.Count + "|" + refused,
                    $"MissionLoopUnit: mission='{plan.Mission.Name}' has one ship at a time now, further ships finish their runs: " +
                    $"shipsBefore={before.Ships} finishing={finishing.Count} refused={refused ?? "none"} " +
                    $"from={plan.Mission.LoopRules107FromUT.ToString("F1", CultureInfo.InvariantCulture)}", 60.0);
            return finishing;
        }

        // Two windows are not evenly apart, so a run may be over a little after the even step.
        private const double TourLeavesLaterShare = 0.1;

        private delegate string FlyShipOnRow(int ship, int row, out GhostPlaybackLogic.LoopUnit flying);

        // A flight there and back that 1.0.6 aimed at the other planet alone, its own lander there being read as a station. The
        // ships of the tour leave one after the other, a window apart, once the recorded flight's run is over. So the run that
        // is over last goes to the ship that leaves last, and none to a ship that has to leave before it is over.
        private static GhostPlaybackLogic.EarlierLoopRun[] FinishedByATour(
            ShipPlan plan, List<(int Ship, double UntilUT)> underWay, FlyShipOnRow Fly)
        {
            underWay.Sort((a, b) => b.UntilUT.CompareTo(a.UntilUT));
            var runs = new GhostPlaybackLogic.EarlierLoopRun[plan.Ships];
            int finishing = 0, to = plan.Ships - 1;
            foreach ((int ship, double untilUT) in underWay)
            {
                double leavesUT = plan.Recorded.PhaseAnchorUT + (to + TourLeavesLaterShare) * plan.Tour.WindowSeconds;
                if (to < 1 || untilUT > leavesUT || Fly(ship, to, out GhostPlaybackLogic.LoopUnit flying) != null)
                    continue;
                runs[to--] = new GhostPlaybackLogic.EarlierLoopRun(flying, untilUT, untilUT);
                finishing++;
            }
            if (!SuppressLogging)
                ParsekLog.InfoRateLimited("Reaim", "ships-of-106|" + plan.Mission.Id + "|" + finishing,
                    $"MissionLoopUnit: mission='{plan.Mission.Name}' further ships finish their runs before a tour: " +
                    $"finishing={finishing} withoutAShip={underWay.Count - finishing}", 60.0);
            return runs;
        }

        private static ShipPlan PlanOf106(ShipPlan plan, in GhostPlaybackLogic.LoopUnit loop)
        {
            var before = new ShipPlan { Mission = plan.Mission, Recorded = loop, Clock = loop, Rows = plan.Rows, Trees = plan.Trees, IsOf106 = true };
            before.Ships = PlannedShips(loop, out before.Windows, out before.Stride);
            return before;
        }

        /// <summary>A further ship of a flight that launches as before the rules of 1.0.7 but is aimed by other speed limits
        /// (<see cref="KeepsTheLaunches"/>): the one that was up then is drawn as it left, as the recorded flight's is.</summary>
        private static GhostPlaybackLogic.LoopUnit WithItsShipOf106(
            ShipPlan plan, int ship, in GhostPlaybackLogic.LoopUnit unit, IReadOnlyList<RecordingTree> trees, IReadOnlyList<Recording> rows,
            Dictionary<string, int> indexById, double autoLoopIntervalSeconds, IBodyInfo bodyInfo,
            TransitedBodyRotationMode transitedBodyRotationMode, bool forceFaithful, IReadOnlyList<RecordingSupersedeRelation> supersedes)
        {
            GhostPlaybackLogic.LoopUnit? loop = plan.Clock.ShipOnItsWay?.LoopOf106;
            if (plan.Tour != null || loop == null)
                return unit;
            double fromUT = plan.Mission.LoopRules107FromUT;
            ShipPlan before = PlanOf106(plan, loop.Value);
            GhostPlaybackLogic.LoopUnit flying = default;
            string refused = ship >= before.Ships ? "no such ship before"
                : TryBuildShip(before, ship, ship, null, trees, rows, indexById, autoLoopIntervalSeconds, bodyInfo,
                    transitedBodyRotationMode, forceFaithful, supersedes, out flying, out _)
                ?? (SameLaunchesFrom(flying, unit, fromUT) ? null : "other launches");
            if (refused == null)
                return WithShipThatIsUp(unit, flying, null, fromUT);
            if (!SuppressLogging)
                ParsekLog.InfoRateLimited("Reaim", "ship-of-106|" + plan.Mission.Id + "|" + ship + "|" + refused,
                    $"MissionLoopUnit: mission='{plan.Mission.Name}' further ship {ship} is not drawn as it left: {refused}", 60.0);
            return unit;
        }

        /// <summary>The further ships of a flight in the order their own next windows come, from
        /// <paramref name="fromWindow"/> windows after the first one of the recorded flight on. Pure.</summary>
        internal static int[] ShipsByNextWindow(int ships, int stride, int windows, double fromWindow)
        {
            var order = new int[Math.Max(0, ships - 1)];
            var next = new double[order.Length];
            for (int i = 0; i < order.Length; i++)
            {
                order[i] = i + 1;
                double own = (double)(i + 1) * stride;
                next[i] = own + Math.Ceiling((fromWindow - own) / windows) * windows;
            }
            Array.Sort(next, order);
            return order;
        }

        // One further ship, on the rows of ship `row`, after the run it finishes first; the reason it cannot fly, null when it can.
        // `asks`: only to see which window it leaves at, so nothing is kept of it. `atWindow`: it leaves at that one, counted
        // from the first of plan.Clock, whenever that is. Row 0 is the recorded flight's own.
        private static string TryBuildShip(
            ShipPlan plan, int ship, int row, GhostPlaybackLogic.EarlierLoopRun finishes, IReadOnlyList<RecordingTree> trees, IReadOnlyList<Recording> rows,
            Dictionary<string, int> indexById, double autoLoopIntervalSeconds, IBodyInfo bodyInfo,
            TransitedBodyRotationMode transitedBodyRotationMode, bool forceFaithful,
            IReadOnlyList<RecordingSupersedeRelation> supersedes,
            out GhostPlaybackLogic.LoopUnit unit, out long firstLaunch, bool asks = false, long? atWindow = null)
        {
            unit = default;
            firstLaunch = 0;
            if (plan.Tour != null)
            {
                firstLaunch = ship;
                return TryBuildTourShip(plan, ship, finishes, trees, rows, indexById, autoLoopIntervalSeconds, bodyInfo, transitedBodyRotationMode,
                    forceFaithful, supersedes, out unit);
            }
            GhostPlaybackLogic.LoopUnit recorded = plan.Clock;
            double window = recorded.ReaimSchedule.Value.SynodicPeriodSeconds;
            bool later = FirstWindowOf(plan, ship, window, finishes, atWindow, out long first, out firstLaunch, out double leaveFromUT, out bool countsOn);

            Mission mission = row == 0 ? plan.Mission : plan.Mission.ForShip(row, trees);
            IReadOnlyList<RecordingTree> shipTrees = row == 0 ? trees : TreesOfShip(plan, row, trees, rows, indexById);
            IReadOnlyList<RecordingSupersedeRelation> shipSupersedes = row == 0 ? supersedes : SupersedesOfShip(supersedes, row);
            Dictionary<string, int> counting = CountingRows(indexById, rows, shipSupersedes);

            // Half a window before the one wanted, then once more by as many windows as it came out off:
            // the build keeps a day or a moon orbit of room before its first launch.
            string TryBuildFrom(
                double notBeforeUT, double noLaunchBeforeUT, GhostPlaybackLogic.EarlierLoopRun finishing,
                ref long firstWindow, ref long number, out GhostPlaybackLogic.LoopUnit built, double? roomThen = null)
            {
                built = default;
                UnitTiming From(double ut)
                {
                    UnitTiming timing = UnitTiming.From(ut, finishing).AsTrial()
                        .WithRoomToWaitDocked(roomThen ?? (recorded.ReaimPlan?.MoonAim as MoonsArrivalAim)?.RoomAskedForSeconds ?? 0.0);
                    return plan.IsOf106 ? timing.AsOf106() : timing;
                }
                for (int attempt = 0; attempt < 4; attempt++)
                {
                    bool ok;
                    int[] members;
                    if (countsOn)
                        mission.KeptWindows = mission.KeptWindows.AtWindow(WindowStartUT(recorded) + firstWindow * window);
                    using (ParsekLog.SuppressScope())
                        ok = TryBuildMissionUnit(
                            mission, shipTrees, rows, counting, autoLoopIntervalSeconds, bodyInfo, transitedBodyRotationMode,
                            forceFaithful, null, null, shipSupersedes, From(notBeforeUT),
                            out built, out members);
                    if (!ok)
                        return "no unit";
                    if (!built.IsReaim || !built.ReaimSchedule.HasValue
                        // Built as it was before its stations moved, the flight may have had another number of ships.
                        || roomThen == null && Math.Abs(built.CadenceSeconds - recorded.CadenceSeconds) > SameClockSeconds)
                        return "another cadence " + built.CadenceSeconds.ToString("F0", CultureInfo.InvariantCulture);
                    if (members.Length != recorded.MemberIndices.Length)
                        return "other members " + members.Length.ToString(CultureInfo.InvariantCulture);
                    double off = Math.Round((WindowStartUT(built) - WindowStartUT(recorded)) / window) - firstWindow;
                    if (off != 0.0)
                    {
                        notBeforeUT -= off * window;
                        continue;
                    }
                    // A window's own path may leave some days before its even step, and so before the ships may.
                    if (!(built.Launches.LaunchUT(0) < noLaunchBeforeUT))
                        return null;
                    firstWindow += plan.Windows;
                    number += plan.Ships;
                    notBeforeUT += plan.Windows * window;
                }
                return "not at its window";
            }

            // As a saved run of this ship was built, by what its stations answered then (MissionLoopUnitBuilder.SavedRuns).
            bool BuildAsSaved(StationReadings by, double buildUT, double fromUT, double roomSeconds, out GhostPlaybackLogic.LoopUnit built)
            {
                IBodyInfo now = bodyInfo;
                Reaim.KeptWindows windows = mission.KeptWindows;
                try
                {
                    bodyInfo = by;
                    mission.KeptWindows = by.Windows;
                    long at = (long)Math.Round((fromUT - WindowStartUT(recorded)) / window), number = 0;
                    return TryBuildFrom(recorded.PhaseAnchorUT + (at - 0.5) * window, double.NegativeInfinity, null, ref at, ref number, out built, roomSeconds) == null;
                }
                finally
                {
                    bodyInfo = now;
                    mission.KeptWindows = windows;
                }
            }

            bool finishesRuns = !asks && !plan.IsOf106 && !TripTiming.KnowsItsStations(plan.Mission);
            bool ofRoute = KeepsRunsOfRoute(plan, asks);
            List<SavedRun> saved = null;
            if (finishesRuns || ofRoute)
            {
                bodyInfo = StationReadings.Noting(bodyInfo, mission.KeptWindows);
                // Its launches take no search, so it never waits for them.
                saved = TakeUpSavedRuns(mission, bodyInfo as StationReadings, BuildAsSaved, out _);
            }

            // Its window before that may still be open: the window's own path may leave after the even step. Where that launch is over
            // too, this comes out at the next one like the build below. 1.0.6 left that window out, so a launch in it from before the
            // rules of 1.0.7 was never seen: a loop that ran by then would show a ship in the middle of it.
            string refused = "not asked";
            if (!plan.IsOf106 && !LaunchSettings.For(plan.Mission).ShipsFollowTheFirst && (later || recorded.EarlierRun != null)
                && leaveFromUT - (recorded.PhaseAnchorUT + (first - plan.Windows) * window) <= Reaim.WindowPaths.MaxShiftWindows * window)
            {
                long open = first - plan.Windows, openLaunch = firstLaunch - plan.Ships;
                refused = TryBuildFrom(
                    recorded.PhaseAnchorUT + (open - 0.5) * window, leaveFromUT, finishes, ref open, ref openLaunch, out unit);
                if (refused == null && open == first - plan.Windows && unit.Launches.LaunchUT(0) < plan.Mission.LoopRules107FromUT)
                    refused = "left before the rules of 1.0.7";
                if (refused == null)
                {
                    first = open;
                    firstLaunch = openLaunch;
                }
            }
            if (refused != null)
                refused = TryBuildFrom(
                    recorded.PhaseAnchorUT + (first - 0.5) * window, leaveFromUT, finishes, ref first, ref firstLaunch, out unit);
            if (asks || plan.IsOf106)
                return refused;
            if (!finishesRuns)
            {
                if (refused == null)
                    unit = KeepsShipOfRoute(mission, plan.Mission, ofRoute, unit, rows, bodyInfo, saved, BuildAsSaved);
                return refused;
            }
            if (refused != null)
            {
                StationLaunchCommitment.ForgetRun(mission.Id);
                return refused;
            }
            KeepSavedRuns(mission, unit, rows, bodyInfo as StationReadings, saved);
            // With more ships than before a new one would start in the middle of a flight that another one is ending: it leaves after it.
            if (IsEndedByAnotherShip(plan, row, unit, BuildClock(mission, bodyInfo), out double endedLaunchUT))
            {
                long past = TurnsPast(endedLaunchUT, CountedFromUT(unit), plan.Windows * window);
                first += past * plan.Windows;
                firstLaunch += past * plan.Ships;
                refused = TryBuildFrom(recorded.PhaseAnchorUT + (first - 0.5) * window, leaveFromUT, null, ref first, ref firstLaunch, out unit);
                if (refused != null)
                    return refused;
            }
            // Under way when its stations changed its launches, it finishes that run first, as the recorded flight does.
            if (!FinishesItsRun(mission, unit, rows, bodyInfo as IStationGeometrySource, out UnitTiming timing))
            {
                StationLaunchCommitment.KeepDockedShips(mission.Id, unit, BuildClock(mission, bodyInfo));
                return null;
            }
            GhostPlaybackLogic.EarlierLoopRun run = timing.EarlierRun;
            double fromUT = timing.FloorLaunches(0.0);
            long skipped = (long)Math.Round((fromUT + 0.5 * window - WindowStartUT(unit)) / (plan.Windows * window));
            first += skipped * plan.Windows;
            firstLaunch += skipped * plan.Ships;
            // Loaded after that run was over, only its new launches are known.
            refused = TryBuildFrom(fromUT, run?.UntilUT ?? leaveFromUT, run, ref first, ref firstLaunch, out unit);
            if (refused == null)
            {
                StationLaunchCommitment.KeepDrawnUnit(mission.Id, unit);
                StationLaunchCommitment.KeepDockedShips(mission.Id, unit, BuildClock(mission, bodyInfo));
            }
            return refused;
        }

        // Which window, from the recorded flight's own first one, a further ship leaves at first, which launch of the flight that is and
        // not before when it may. `countsOn`: the flight's windows are counted as before (StationLaunchCommitment.WindowsOf). True where
        // it lets launches go before that one.
        private static bool FirstWindowOf(
            ShipPlan plan, int ship, double window, GhostPlaybackLogic.EarlierLoopRun finishes, long? atWindow,
            out long first, out long firstLaunch, out double leaveFromUT, out bool countsOn)
        {
            GhostPlaybackLogic.LoopUnit recorded = plan.Clock;
            // Launches are numbered from the first one the recorded flight's unit has left.
            long gone = (long)Math.Round((plan.Recorded.PhaseAnchorUT - recorded.PhaseAnchorUT) / (plan.Windows * window));
            // Windows from the recorded flight's own first one, always the ship's own place between its launches.
            // While that flight still finishes a run on an earlier clock the ship may leave before it.
            first = (long)ship * plan.Stride;
            leaveFromUT = double.IsNaN(plan.LeaveFromUT) ? ShipsLeaveFrom(plan.Mission, recorded, window) : plan.LeaveFromUT;
            if (finishes != null)
                leaveFromUT = Math.Max(leaveFromUT, finishes.UntilUT);
            double late = (leaveFromUT - (recorded.PhaseAnchorUT + first * window))
                / (plan.Windows * window);
            long turns = double.IsNaN(late) ? 0 : (long)Math.Ceiling(late);
            if (turns < 0
                && (recorded.EarlierRun == null || LaunchSettings.For(plan.Mission).ShipsFollowTheFirst))
                turns = 0;
            first += turns * plan.Windows;
            firstLaunch = ship + (turns - gone) * plan.Ships;
            countsOn = !plan.IsOf106 && plan.Mission.KeptWindows.Count > 0 && WaitsForAMoon(recorded);
            if (atWindow.HasValue)
            {
                first = atWindow.Value;
                leaveFromUT = double.NegativeInfinity;
            }
            else if (countsOn && plan.Stride == 1 && finishes == null && plan.Mission.IsRouteOwned
                && StationLaunchCommitment.TryGetFirstWindowOf(plan.Mission.Id, plan.Mission.RouteShipsFromUT, ship, plan.Ships, out long flown))
            {
                first = firstLaunch = flown;
                leaveFromUT = double.NegativeInfinity;
            }
            return turns > 0;
        }

        /// <summary>How many of its own launches a ship lets go, the first at <paramref name="firstLaunchUT"/> and one every
        /// <paramref name="turnSeconds"/> after it, to leave after the one near <paramref name="launchUT"/>.</summary>
        internal static long TurnsPast(double launchUT, double firstLaunchUT, double turnSeconds)
            => 1 + (long)Math.Round((launchUT - firstLaunchUT) / turnSeconds);

        // Whether a ship on another row ends the run that `unit` would be on at `nowUT`, launched at `launchUT`.
        private static bool IsEndedByAnotherShip(ShipPlan plan, int row, in GhostPlaybackLogic.LoopUnit unit, double nowUT, out double launchUT)
        {
            launchUT = double.NaN;
            bool asked = false;
            for (int other = 0; other < row; other++)
            {
                GhostPlaybackLogic.EarlierLoopRun run = StationLaunchCommitment.FinishingOf(other == 0 ? plan.Mission.Id : ShipRowId.Of(plan.Mission.Id, other));
                if (run == null || !(nowUT < run.UntilUT))
                    continue;
                // Asked only now: the end of a run is where the next launch takes over, and working that one out can
                // take a quarter of a second for each ship (todo LOOPED-FLIGHTS-LONG-FRAMES).
                if (!asked && !TryGetRunUnderWay(unit, nowUT, out launchUT, out _))
                    return false;
                if (!asked)
                    launchUT = WindowOfRunUT(unit, nowUT, launchUT);
                asked = true;
                if (TryGetRunUnderWay(run.Unit, nowUT, out double otherUT, out _)
                    && Math.Abs(WindowOfRunUT(run.Unit, nowUT, otherUT) - launchUT) < 0.5 * plan.Clock.ReaimSchedule.Value.SynodicPeriodSeconds)
                    return true;
            }
            return false;
        }

        // What the windows of a ship are counted by: its first launch, or, where it may leave more than a window before the one
        // it waits docked for, its first departure.
        private static double WindowStartUT(in GhostPlaybackLogic.LoopUnit unit)
            => WaitsForAMoon(unit) ? unit.ReaimSchedule.Value.FirstDepartureUT : unit.PhaseAnchorUT;

        // The same for a ship that is under way already (WindowOfRunUT).
        private static double CountedFromUT(in GhostPlaybackLogic.LoopUnit unit) => WaitsForAMoon(unit) ? WindowStartUT(unit) : unit.Launches.LaunchUT(0);

        private static Dictionary<string, int> CountingRows(
            Dictionary<string, int> indexById, IReadOnlyList<Recording> rows, IReadOnlyList<RecordingSupersedeRelation> supersedes)
        {
            var counting = new Dictionary<string, int>(indexById);
            foreach (string id in EffectiveState.ComputeSupersededRecordingIdsByRelation(rows, supersedes))
                counting.Remove(id);
            return counting;
        }

        // One further ship of a tour: the launches are found for all of them together, so none is before the recorded flight's
        // first, which is after a run that one finishes on an earlier clock.
        private static string TryBuildTourShip(
            ShipPlan plan, int ship, GhostPlaybackLogic.EarlierLoopRun finishes, IReadOnlyList<RecordingTree> trees, IReadOnlyList<Recording> rows,
            Dictionary<string, int> indexById, double autoLoopIntervalSeconds, IBodyInfo bodyInfo,
            TransitedBodyRotationMode transitedBodyRotationMode, bool forceFaithful,
            IReadOnlyList<RecordingSupersedeRelation> supersedes, out GhostPlaybackLogic.LoopUnit unit)
        {
            Mission mission = plan.Mission.ForShip(ship, trees);
            mission.FurtherShipOf = (plan.Tour, ship);
            IReadOnlyList<RecordingSupersedeRelation> shipSupersedes = SupersedesOfShip(supersedes, ship);
            bool ok;
            int[] members;
            using (ParsekLog.SuppressScope())
                ok = TryBuildMissionUnit(
                    mission, TreesOfShip(plan, ship, trees, rows, indexById), rows, CountingRows(indexById, rows, shipSupersedes),
                    autoLoopIntervalSeconds, bodyInfo, transitedBodyRotationMode, forceFaithful, null, null, shipSupersedes,
                    UnitTiming.From(plan.Recorded.PhaseAnchorUT, finishes).AsTrial(), out unit, out members);
            return !ok ? "no unit"
                : unit.RelaunchSchedule?.FlightOfSeveralShips != plan.Tour ? "timed another way"
                : members.Length != plan.Recorded.MemberIndices.Length ? "other members " + members.Length.ToString(CultureInfo.InvariantCulture)
                : null;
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
            return LaunchesFrom(fromUT, LastLaunchOfTheRecordedFlight(earlier, fromUT), 0.5 * window);
        }

        // The last launch the recorded flight makes on its earlier clock: one announced at fromUT that is flown still, or the one before.
        private static double LastLaunchOfTheRecordedFlight(GhostPlaybackLogic.EarlierLoopRun earlier, double fromUT)
        {
            double lastUT = GhostPlaybackLogic.NextLoopLaunchUT(earlier.Unit, fromUT);
            if (!(lastUT < earlier.UntilUT))
                TryGetRunUnderWay(earlier.Unit, fromUT, out lastUT, out _);
            return lastUT;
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
            double window = plan.Tour?.WindowSeconds ?? plan.Recorded.ReaimSchedule.Value.SynodicPeriodSeconds;
            string line = $"MissionLoopUnit: mission='{plan.Mission.Name}' longer than its windows: every " +
                $"{plan.Windows.ToString(ic)} windows ({window.ToString("F0", ic)}s each)";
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
