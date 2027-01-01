using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek.Logistics
{
    /// <summary>
    /// The mining start of a flight whose mining record was lost (todo
    /// MINER-ROUTE-HAS-NO-MINING-SECTION). The recorder of 1.0.0 to 1.0.6 dropped its
    /// <see cref="RouteHarvestWindow"/>s when the player left the ship while it was recorded
    /// (fixed for new flights by PR 4232), so such a flight holds the drill, the landing and the
    /// take-off but no window to start a route at. This rebuilds the window in memory from what
    /// the flight did record: when a drill ran (part events), what was aboard at the dock
    /// (connection window), what was aboard at the launch or at the last undock, and the burn
    /// time left in the tanks before and after the stay (<see cref="DeltaVSnapshot"/>).
    /// <para>It credits only what those readings show was added while the ship stood there, and
    /// nothing when they do not show it. The recordings, the route proof hash and the analysis of
    /// the untrimmed flight never see a rebuilt window. Pure.</para>
    /// </summary>
    internal static class LostMiningRecord
    {
        internal const string WindowIdPrefix = "rebuilt-";

        private const string LiquidFuel = "LiquidFuel";
        private const string Oxidizer = "Oxidizer";
        private const string Ore = "Ore";
        private const double OxidizerPerLiquidFuel = 11.0 / 9.0;
        private const double MixtureTolerance = 0.02;
        private const double TimeEpsilon = 1e-3;
        // A window opens at the same look at the converters as the event, within a poll or two.
        private const double PollSlackSeconds = 1.0;

        // The exhaust speeds of liquid fuel and oxidizer engines, m/s, with room on both sides,
        // and how far two readings of one ship's mass may lie apart (see FuelIsNotHidden).
        private const double LowExhaustSpeed = 2400.0;
        private const double HighExhaustSpeed = 4000.0;
        private const double MassTolerance = 0.005;
        private const double FuelTonsPerUnit = 0.005;
        private const double OreTonsPerUnit = 0.01;

        internal struct Rebuilt
        {
            public Recording Source;
            public RouteHarvestWindow Window;
        }

        /// <summary>A dock on the transport's line: its cargo window, or null when it has none.</summary>
        private struct DockEvent
        {
            public double UT;
            public RouteConnectionWindow Window;
        }

        /// <summary>One stay with a drill running: from the first drill start to the next burn.</summary>
        private struct Stay
        {
            public double StartUT;
            public double TakeoffUT;
            public double NextUT;
        }

        /// <summary>
        /// The rebuilt windows of <paramref name="line"/>, the recordings the transport itself
        /// flew, at most one before each dock of <paramref name="cargoWindows"/>. Empty when a
        /// recorded harvest window holds any of its drill starts: the record was then kept. A
        /// window of a fuel cell on the way up says nothing about the mining.
        /// </summary>
        internal static List<Rebuilt> Rebuild(
            RecordingTree tree, ICollection<string> line, IEnumerable<RouteConnectionWindow> cargoWindows)
        {
            var result = new List<Rebuilt>();
            List<Recording> flown = FlownBy(tree, line);
            if (flown.Count == 0 || cargoWindows == null)
                return result;
            ReadConverters(flown, out List<double> drillStarts, out List<double> refineryStarts, out List<double> stops);
            if (drillStarts.Count == 0 || AnyRecorded(flown, drillStarts))
                return result;
            List<DockEvent> docks = DocksOf(tree, line, cargoWindows);
            List<DeltaVSnapshot> readings = ReadingsOf(flown);
            List<double> undocks = UndocksOf(tree, line);
            for (int d = 0; d < docks.Count; d++)
            {
                if (docks[d].Window == null)
                    continue;
                RouteHarvestWindow window = BetweenDocks(
                    flown, docks, d, drillStarts, refineryStarts, stops, readings, undocks);
                if (window == null)
                    continue;
                Recording source = RecordingAt(flown, window.StartUT);
                if (source == null)
                    continue;
                Locate(source, window);
                window.WindowId = WindowIdPrefix + source.RecordingId + "-"
                    + window.StartUT.ToString("F0", CultureInfo.InvariantCulture);
                result.Add(new Rebuilt { Source = source, Window = window });
            }
            return result;
        }

        private static RouteHarvestWindow BetweenDocks(
            List<Recording> flown, List<DockEvent> docks, int index,
            List<double> drillStarts, List<double> refineryStarts, List<double> stops,
            List<DeltaVSnapshot> readings, List<double> undocks)
        {
            double dockUT = docks[index].UT;
            Dictionary<string, ResourceAmount> atDock = docks[index].Window.DockTransportResources;
            Dictionary<string, ResourceAmount> before;
            double freeFromUT;
            if (index == 0)
            {
                before = LoadAtLaunch(flown[0]);
                freeFromUT = double.NegativeInfinity;
            }
            else
            {
                RouteConnectionWindow last = docks[index - 1].Window;
                // A dock whose undock is not known may have filled the tanks.
                if (last == null || !(last.UndockUT <= dockUT))
                    return null;
                before = last.UndockTransportResources;
                freeFromUT = last.UndockUT;
            }
            if (atDock == null)
                return null;

            List<Stay> stays = StaysBetween(drillStarts, readings, freeFromUT, dockUT);
            if (stays.Count == 0)
                return null;

            double startUT = double.NaN, leftUT = double.NaN;
            var made = new Dictionary<string, double>(StringComparer.Ordinal);
            if (before != null)
            {
                foreach (KeyValuePair<string, ResourceAmount> kvp in atDock)
                {
                    before.TryGetValue(kvp.Key, out ResourceAmount had);
                    double gain = kvp.Value.amount - had.amount;
                    if (!(gain > RouteHarvestAnalysis.GainEpsilon) || ResourceTransferability.IsAlwaysIgnored(kvp.Key))
                        continue;
                    made[kvp.Key] = gain;
                    startUT = stays[0].StartUT;
                    leftUT = stays[stays.Count - 1].TakeoffUT;
                }
            }

            double fuel = FuelMade(stays, refineryStarts, readings, undocks, freeFromUT, dockUT, atDock, before,
                out double fuelStartUT, out double fuelLeftUT);
            if (fuel > RouteHarvestAnalysis.GainEpsilon)
            {
                made.TryGetValue(LiquidFuel, out double have);
                if (fuel > have)
                {
                    made[LiquidFuel] = fuel;
                    made[Oxidizer] = fuel * atDock[Oxidizer].amount / atDock[LiquidFuel].amount;
                }
                startUT = double.IsNaN(startUT) ? fuelStartUT : Math.Min(startUT, fuelStartUT);
                leftUT = double.IsNaN(leftUT) ? fuelLeftUT : Math.Max(leftUT, fuelLeftUT);
            }
            if (made.Count == 0)
                return null;

            var window = new RouteHarvestWindow
            {
                StartUT = startUT,
                EndUT = LastStopBefore(stops, startUT, leftUT),
                StartTransportResources = new Dictionary<string, ResourceAmount>(StringComparer.Ordinal),
                EndTransportResources = new Dictionary<string, ResourceAmount>(StringComparer.Ordinal)
            };
            foreach (KeyValuePair<string, double> kvp in made)
            {
                atDock.TryGetValue(kvp.Key, out ResourceAmount tank);
                window.StartTransportResources[kvp.Key] = new ResourceAmount { amount = 0.0, maxAmount = tank.maxAmount };
                window.EndTransportResources[kvp.Key] = new ResourceAmount { amount = kvp.Value, maxAmount = tank.maxAmount };
            }
            return window;
        }

        // ------------------------------------------------------------------ fuel

        /// <summary>
        /// The liquid fuel the refinery put into the tanks on the stays before one dock, in
        /// units; 0 when the readings do not show it. The seconds of burn left rise only when
        /// fuel is added, so a stay made the difference between the most the ship had after the
        /// take-off and the least it had before it. What the seconds are worth is read at the
        /// dock, where both the tanks and the burn time are recorded, so the fuel aboard there
        /// must be liquid fuel and oxidizer in the engines' own 9 to 11.
        /// </summary>
        private static double FuelMade(
            List<Stay> stays, List<double> refineryStarts, List<DeltaVSnapshot> readings,
            List<double> undocks, double freeFromUT, double dockUT, Dictionary<string, ResourceAmount> atDock,
            Dictionary<string, ResourceAmount> before, out double startUT, out double leftUT)
        {
            startUT = leftUT = double.NaN;
            if (!atDock.TryGetValue(LiquidFuel, out ResourceAmount lf)
                || !atDock.TryGetValue(Oxidizer, out ResourceAmount ox)
                || !(lf.amount > 0.0)
                || !(Math.Abs(ox.amount / lf.amount / OxidizerPerLiquidFuel - 1.0) <= MixtureTolerance))
                return 0.0;

            DeltaVSnapshot arrival = LastReading(readings, freeFromUT, dockUT + TimeEpsilon);
            if (!IsOneStage(arrival, out int stage, out double arrivalSeconds) || !(arrivalSeconds > 0.0))
                return 0.0;

            double tonsPerSecond = (lf.amount + ox.amount) * FuelTonsPerUnit / arrivalSeconds;
            atDock.TryGetValue(Ore, out ResourceAmount ore);
            ResourceAmount oreBefore = default(ResourceAmount);
            before?.TryGetValue(Ore, out oreBefore);
            double oreTons = (ore.amount - oreBefore.amount) * OreTonsPerUnit;

            double seconds = 0.0;
            for (int i = 0; i < stays.Count; i++)
            {
                Stay stay = stays[i];
                if (!refineryStarts.Exists(ut => ut > freeFromUT && ut < stay.TakeoffUT))
                    continue;
                // A reading from before an undock is of another ship.
                DeltaVSnapshot landed = LastReading(
                    readings, Math.Max(freeFromUT, LastUndock(undocks, stay.StartUT)), stay.StartUT);
                if (!IsOneStage(landed, out int landedStage, out double landedSeconds)
                    || landedStage != stage || !(landedSeconds > 0.0))
                    continue;

                double most = 0.0;
                DeltaVSnapshot near = null;
                double nearSeconds = 0.0;
                for (int r = 0; r < readings.Count; r++)
                {
                    DeltaVSnapshot after = readings[r];
                    if (after.UT <= stay.TakeoffUT || after.UT > stay.NextUT + TimeEpsilon
                        || !IsOneStage(after, out int afterStage, out double afterSeconds) || afterStage != stage)
                        continue;
                    most = Math.Max(most, afterSeconds);
                    if (afterSeconds >= landedSeconds && (near == null || afterSeconds < nearSeconds))
                    {
                        near = after;
                        nearSeconds = afterSeconds;
                    }
                }
                if (near == null || !FuelIsNotHidden(landed, near, tonsPerSecond, oreTons))
                    continue;

                // The reading at the ignition is the game's last figure from before it: none
                // left means the tanks were emptied since the landing, so all of it is new.
                double least = landedSeconds;
                DeltaVSnapshot ignition = ReadingAt(readings, stay.TakeoffUT);
                if (IsOneStage(ignition, out int ignitionStage, out double ignitionSeconds) && ignitionStage == stage)
                    least = Math.Min(least, ignitionSeconds);
                if (!(most > least))
                    continue;
                seconds += most - least;
                if (double.IsNaN(startUT))
                    startUT = stay.StartUT;
                leftUT = stay.TakeoffUT;
            }
            return lf.amount * seconds / arrivalSeconds;
        }

        /// <summary>
        /// Whether all the fuel aboard at the landing was in the landed reading. A tank the player
        /// locked is left out of the game's burn time but not out of its mass, so the ship would
        /// then read heavier, its counted fuel aside, than it does later
        /// (<paramref name="near"/>, without the <paramref name="oreTons"/> it took on since). The
        /// burn time and the delta-v give that mass for an exhaust speed, and the two readings
        /// must agree for one a liquid fuel engine can have.
        /// </summary>
        private static bool FuelIsNotHidden(
            DeltaVSnapshot landed, DeltaVSnapshot near, double tonsPerSecond, double oreTons)
        {
            double later = MassWithoutFuel(near, tonsPerSecond, LowExhaustSpeed);
            double low = MassWithoutFuel(landed, tonsPerSecond, LowExhaustSpeed) + oreTons - later;
            double high = MassWithoutFuel(landed, tonsPerSecond, HighExhaustSpeed) + oreTons
                - MassWithoutFuel(near, tonsPerSecond, HighExhaustSpeed);
            double slack = later * MassTolerance;
            return Math.Min(low, high) <= slack && Math.Max(low, high) >= -slack;
        }

        private static double MassWithoutFuel(DeltaVSnapshot reading, double tonsPerSecond, double exhaustSpeed)
            => tonsPerSecond * reading.Stages[0].BurnTimeSeconds
                / (Math.Exp(reading.TotalVacuum / exhaustSpeed) - 1.0);

        private static bool IsOneStage(DeltaVSnapshot reading, out int stage, out double seconds)
        {
            stage = -1;
            seconds = 0.0;
            if (reading == null || !reading.IsOk || reading.Stages.Count != 1)
                return false;
            stage = reading.Stages[0].Stage;
            seconds = reading.Stages[0].BurnTimeSeconds;
            return seconds >= 0.0 && !double.IsInfinity(seconds);
        }

        // ------------------------------------------------------------------ what was recorded

        private static List<Recording> FlownBy(RecordingTree tree, ICollection<string> line)
        {
            var flown = new List<Recording>();
            if (tree?.Recordings == null || line == null)
                return flown;
            foreach (string id in line)
            {
                if (id != null && tree.Recordings.TryGetValue(id, out Recording rec) && rec != null)
                    flown.Add(rec);
            }
            flown.Sort((a, b) => a.StartUT != b.StartUT
                ? a.StartUT.CompareTo(b.StartUT)
                : string.CompareOrdinal(a.RecordingId, b.RecordingId));
            return flown;
        }

        private static bool AnyRecorded(List<Recording> flown, List<double> drillStarts)
        {
            for (int r = 0; r < flown.Count; r++)
            {
                List<RouteHarvestWindow> windows = flown[r].RouteHarvestWindows;
                for (int i = 0; windows != null && i < windows.Count; i++)
                {
                    RouteHarvestWindow w = windows[i];
                    if (w != null && drillStarts.Exists(ut => w.StartUT <= ut + PollSlackSeconds
                            && (w.IsOpen || w.EndUT >= ut - PollSlackSeconds)))
                        return true;
                }
            }
            return false;
        }

        // What the ship had aboard when it was launched; null when it was not launched in this
        // flight, where a depot it stood docked to may have filled it.
        private static Dictionary<string, ResourceAmount> LoadAtLaunch(Recording first)
            => string.Equals(first.StartSituation, "Prelaunch", StringComparison.OrdinalIgnoreCase)
                || !string.IsNullOrEmpty(first.LaunchSiteName)
                ? first.StartResources
                : null;

        private static List<DockEvent> DocksOf(
            RecordingTree tree, ICollection<string> line, IEnumerable<RouteConnectionWindow> cargoWindows)
        {
            var docks = new List<DockEvent>();
            foreach (RouteConnectionWindow w in cargoWindows)
            {
                if (w != null && !double.IsNaN(w.DockUT))
                    docks.Add(new DockEvent { UT = w.DockUT, Window = w });
            }
            for (int i = 0; tree.BranchPoints != null && i < tree.BranchPoints.Count; i++)
            {
                BranchPoint bp = tree.BranchPoints[i];
                if (bp == null || bp.Type != BranchPointType.Dock || bp.ParentRecordingIds == null
                    || !bp.ParentRecordingIds.Exists(line.Contains)
                    || docks.Exists(d => Math.Abs(d.UT - bp.UT) < 1.0))
                    continue;
                docks.Add(new DockEvent { UT = bp.UT });
            }
            docks.Sort((a, b) => a.UT.CompareTo(b.UT));
            return docks;
        }

        private static List<double> UndocksOf(RecordingTree tree, ICollection<string> line)
        {
            var undocks = new List<double>();
            for (int i = 0; tree.BranchPoints != null && i < tree.BranchPoints.Count; i++)
            {
                BranchPoint bp = tree.BranchPoints[i];
                if (RouteAnalysisEngine.IsUndock(bp) && bp.ParentRecordingIds != null
                    && bp.ParentRecordingIds.Exists(line.Contains))
                    undocks.Add(bp.UT);
            }
            return undocks;
        }

        private static double LastUndock(List<double> undocks, double untilUT)
        {
            double last = double.NegativeInfinity;
            for (int i = 0; i < undocks.Count; i++)
            {
                if (undocks[i] <= untilUT && undocks[i] > last)
                    last = undocks[i];
            }
            return last;
        }

        private static void ReadConverters(
            List<Recording> flown, out List<double> drillStarts, out List<double> refineryStarts, out List<double> stops)
        {
            drillStarts = new List<double>();
            refineryStarts = new List<double>();
            stops = new List<double>();
            HashSet<uint> drills = null;
            for (int r = 0; r < flown.Count; r++)
            {
                List<PartEvent> events = flown[r].PartEvents;
                for (int i = 0; events != null && i < events.Count; i++)
                {
                    PartEventType type = events[i].eventType;
                    if (type == PartEventType.ConverterDeactivated)
                        stops.Add(events[i].ut);
                    if (type != PartEventType.ConverterActivated)
                        continue;
                    drills = drills ?? DrillsOf(flown);
                    (IsDrillName(events[i].partName) || drills.Contains(events[i].partPersistentId)
                        ? drillStarts
                        : refineryStarts).Add(events[i].ut);
                }
            }
            drillStarts.Sort();
        }

        // The parts that carry a drill. A snapshot names its modules by class, and a mod's drill
        // is named like stock's (ModuleResourceHarvester, ModuleAsteroidDrill), so the name tells
        // it also when the mod is not installed any more.
        private static HashSet<uint> DrillsOf(List<Recording> flown)
        {
            var drills = new HashSet<uint>();
            ConfigNode read = null;
            for (int r = 0; r < flown.Count; r++)
            {
                ConfigNode snapshot = flown[r].GhostVisualSnapshot;
                if (snapshot == null || ReferenceEquals(snapshot, read))
                    continue;
                read = snapshot;
                ConfigNode[] parts = snapshot.GetNodes("PART");
                for (int p = 0; p < parts.Length; p++)
                {
                    if (!VesselSnapshotOps.TryGetPartPersistentId(parts[p], out uint pid))
                        continue;
                    ConfigNode[] modules = parts[p].GetNodes("MODULE");
                    for (int m = 0; m < modules.Length; m++)
                    {
                        if (IsDrillName(modules[m].GetValue("name")))
                            drills.Add(pid);
                    }
                }
            }
            return drills;
        }

        internal static bool IsDrillName(string name)
            => name != null && (name.IndexOf("Harvester", StringComparison.OrdinalIgnoreCase) >= 0
                || name.IndexOf("Drill", StringComparison.OrdinalIgnoreCase) >= 0);

        private static List<DeltaVSnapshot> ReadingsOf(List<Recording> flown)
        {
            var readings = new List<DeltaVSnapshot>();
            for (int r = 0; r < flown.Count; r++)
            {
                List<DeltaVSnapshot> own = flown[r].DeltaVSnapshots;
                for (int i = 0; own != null && i < own.Count; i++)
                {
                    if (own[i] != null)
                        readings.Add(own[i]);
                }
            }
            readings.Sort((a, b) => a.UT.CompareTo(b.UT));
            return readings;
        }

        private static List<Stay> StaysBetween(
            List<double> drillStarts, List<DeltaVSnapshot> readings, double fromUT, double dockUT)
        {
            var stays = new List<Stay>();
            for (int i = 0; i < drillStarts.Count; i++)
            {
                double ut = drillStarts[i];
                if (ut < fromUT || ut >= dockUT
                    || (stays.Count > 0 && ut <= stays[stays.Count - 1].TakeoffUT))
                    continue;
                if (stays.Count > 0)
                {
                    Stay last = stays[stays.Count - 1];
                    last.NextUT = ut;
                    stays[stays.Count - 1] = last;
                }
                double takeoff = dockUT;
                for (int r = 0; r < readings.Count; r++)
                {
                    if (readings[r].Trigger == DeltaVTrigger.BurnStart && readings[r].UT > ut && readings[r].UT < dockUT)
                    {
                        takeoff = readings[r].UT;
                        break;
                    }
                }
                stays.Add(new Stay { StartUT = ut, TakeoffUT = takeoff, NextUT = dockUT });
            }
            return stays;
        }

        private static DeltaVSnapshot LastReading(List<DeltaVSnapshot> readings, double fromUT, double untilUT)
        {
            for (int i = readings.Count - 1; i >= 0; i--)
            {
                if (readings[i].UT <= untilUT)
                    return readings[i].UT > fromUT ? readings[i] : null;
            }
            return null;
        }

        private static DeltaVSnapshot ReadingAt(List<DeltaVSnapshot> readings, double ut)
            => readings.Find(r => r.UT == ut && r.Trigger == DeltaVTrigger.BurnStart);

        private static double LastStopBefore(List<double> stops, double startUT, double leftUT)
        {
            double last = double.NaN;
            for (int i = 0; i < stops.Count; i++)
            {
                if (stops[i] > startUT && stops[i] <= leftUT && !(stops[i] <= last))
                    last = stops[i];
            }
            return double.IsNaN(last) ? leftUT : last;
        }

        private static Recording RecordingAt(List<Recording> flown, double ut)
        {
            for (int i = flown.Count - 1; i >= 0; i--)
            {
                if (flown[i].StartUT <= ut && flown[i].EndUT >= ut)
                    return flown[i];
            }
            return null;
        }

        private static void Locate(Recording rec, RouteHarvestWindow window)
        {
            window.BodyName = rec.SegmentBodyName ?? rec.StartBodyName;
            double best = double.PositiveInfinity;
            for (int i = 0; rec.Points != null && i < rec.Points.Count; i++)
            {
                double away = Math.Abs(rec.Points[i].ut - window.StartUT);
                if (away >= best || FlatPointFrameDispatch.Classify(rec.TrackSections, rec.Points[i],
                        out TrajectoryPoint at) == FlatPointFrame.RelativeNoShadow)
                    continue;
                best = away;
                window.BodyName = at.bodyName ?? window.BodyName;
                window.Latitude = at.latitude;
                window.Longitude = at.longitude;
                window.Altitude = at.altitude;
            }
            for (int i = 0; rec.TrackSections != null && i < rec.TrackSections.Count; i++)
            {
                TrackSection s = rec.TrackSections[i];
                if (s.startUT <= window.StartUT && window.StartUT <= s.endUT
                    && (s.environment == SegmentEnvironment.SurfaceMobile
                        || s.environment == SegmentEnvironment.SurfaceStationary))
                    window.SituationAtOpen = (int)Vessel.Situations.LANDED;
            }
        }
    }
}
