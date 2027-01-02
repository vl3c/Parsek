using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Parsek
{
    // The ships of loops and routes that are on their way by a timing that is none of their mission's any more, over a save
    // and a load: what StationLaunchCommitment knows for the session.
    internal static partial class MissionLoopUnitBuilder
    {
        internal const string SavedRunsNode = "LOOP_RUNS";
        private const string SavedRunNode = "RUN";

        // A save is taken up at its own time: loaded with the clock further back than this it is another timeline's. What no scene
        // has taken up is handed on from save to save (a loop that was switched off is never built), so each part has its own date.
        private const double SavedClockSlackSeconds = 60.0;
        private const string SavedAtKey = "savedUT";
        // The docks its ship flew, or flies, to where the station was and not to the real one: one that is past is not told by the station's orbit.
        private const string DocksAsRecordedKey = "docksAsRecorded";

        private enum RunKind { Loop, OfRoute, Way }

        private delegate bool BuildBySavedReadings(StationReadings by, double buildUT, double fromUT, double roomSeconds, out GhostPlaybackLogic.LoopUnit built);

        private struct SavedRun
        {
            public RunKind Kind;
            public ulong Flight;
            public double LaunchesFromUT, WayFromUT, ShipFromUT, LaunchUT, UntilUT;
            /// <summary>What its ship flies by; none where no ship was in the air.</summary>
            public GhostPlaybackLogic.LoopUnit? Ship;
            public StationReadings By;
            public Dictionary<string, StationLaunchCommitment.Entry> Kept;
        }

        // By mission id, until the first build of that mission takes them up.
        private static readonly Dictionary<string, List<ConfigNode>> savedRuns = new Dictionary<string, List<ConfigNode>>(StringComparer.Ordinal);

        // The kept launches, likewise.
        private static readonly List<ConfigNode> savedLaunches = new List<ConfigNode>();

        internal static void ForgetSavedRuns()
        {
            savedRuns.Clear();
            savedLaunches.Clear();
            savedCrossOvers.Clear();
            savedTours.Clear();
        }

        /// <summary>Writes the runs that are finished by an earlier timing at <paramref name="nowUT"/>: when its launches begin
        /// again, and what the stations answered as the ship in the air was timed. Nothing for a mission whose stations never
        /// moved. A mission that no scene has built since the load keeps what was loaded.</summary>
        internal static int SaveRuns(ConfigNode parsekNode, double nowUT)
        {
            parsekNode.RemoveNodes(SavedRunsNode);
            var all = new ConfigNode(SavedRunsNode);
            int waiting = 0;
            foreach (List<ConfigNode> ofMission in savedRuns.Values)
                foreach (ConfigNode node in ofMission)
                {
                    // One of a further ship the flight no longer has is never taken up.
                    if (ShipRowId.ShipOf(node.GetValue("mission")) > 0 && double.TryParse(node.GetValue("untilUT"), NumberStyles.Float, CultureInfo.InvariantCulture, out double untilUT) && untilUT <= nowUT)
                        continue;
                    all.AddNode(node.CreateCopy());
                    waiting++;
                }
            int kept = 0;
            foreach ((string missionId, bool ofRoute, StationLaunchCommitment.LoopRun run) in StationLaunchCommitment.Runs())
            {
                bool onItsWay = run.LeftBy != null;
                RunKind kind = ofRoute ? RunKind.OfRoute : onItsWay ? RunKind.Way : RunKind.Loop;
                bool inTheAir = run.Finishing != null && (nowUT < run.Finishing.UntilUT || kind == RunKind.OfRoute);
                if (savedRuns.ContainsKey(missionId) || !(inTheAir || (kind == RunKind.Loop && run.LaunchesFromUT > 0.0)))
                    continue;
                StationReadings by = onItsWay ? run.LeftBy.By : run.FinishingBy;
                ConfigNode node = WriteRun(missionId, kind, run, nowUT, inTheAir ? by : null, onItsWay ? run.LeftBy.Kept : run.FinishingKept);
                if (node == null)
                    continue;
                NoteSavedAt(node, nowUT);
                all.AddNode(node);
                kept++;
            }
            int runs = all.CountNodes;
            foreach (ConfigNode waits in savedLaunches)
                all.AddNode(waits.CreateCopy());
            foreach (ConfigNode node in StationLaunchCommitment.SaveAll(all, savedLaunches, nowUT))
                NoteSavedAt(node, nowUT);
            int chains = all.CountNodes - runs;
            int left = StationsLeft.SaveInto(all, nowUT);
            int tours = SaveTours(all, nowUT);
            SaveCrossOvers(all, nowUT);
            int goingOver = all.CountNodes - runs - chains - left - tours;
            int windows = StationLaunchCommitment.SaveWindowsOfFlights(all, nowUT);
            StationLaunchCommitment.SaveDockedShips(all, nowUT);
            if (all.CountNodes > 0)
                parsekNode.AddNode(all);
            if (all.CountNodes > 0)
                ParsekLog.Info("Mission", $"loop runs saved: finished={kept} waitingForABuild={waiting} chains={chains} left={left} tours={tours} goingOver={goingOver} countedOn={windows} dockedFlights={all.CountNodes - runs - chains - left - tours - goingOver - windows} ut={nowUT.ToString("F1", CultureInfo.InvariantCulture)}");
            return kept + waiting;
        }

        private static ConfigNode WriteRun(string missionId, RunKind kind, StationLaunchCommitment.LoopRun run, double nowUT, StationReadings by, Dictionary<string, StationLaunchCommitment.Entry> launches)
        {
            var ic = CultureInfo.InvariantCulture;
            var node = new ConfigNode(SavedRunNode);
            node.AddValue("mission", missionId);
            node.AddValue("kind", kind.ToString());
            node.AddValue("flight", FlightHash(run.Flight).ToString("x16", ic));
            if (kind == RunKind.Way)
                node.AddValue("wayFromUT", run.WayFromUT.ToString("R", ic));
            else
                node.AddValue("launchesFromUT", run.LaunchesFromUT.ToString("R", ic));
            if (run.Finishing == null || (kind != RunKind.OfRoute && !(nowUT < run.Finishing.UntilUT)))
                return node;
            if (by == null || !TryGetKeptRun(run.Finishing.Unit, Math.Min(nowUT, run.Finishing.UntilUT - SameClockSeconds), kind == RunKind.Way ? run.WayFromUT : double.NaN, out double launchUT, out _))
                return null;
            node.AddValue("launchUT", launchUT.ToString("R", ic));
            node.AddValue("untilUT", run.Finishing.UntilUT.ToString("R", ic));
            // A further ship is built from a window on (TryBuildShip).
            node.AddValue("shipFromUT", (ShipRowId.ShipOf(missionId) > 0 ? WindowStartUT(run.Finishing.Unit)
                : kind == RunKind.Way ? 0.0 : run.FinishingFromUT).ToString("R", ic));
            var asRecorded = new List<string>();
            for (LoopStationApproachPlan dock = run.Finishing.Unit.StationApproach; dock != null; dock = dock.Next)
                if (dock.AsRecorded)
                    asRecorded.Add(dock.DockUT.ToString("R", ic));
            if (asRecorded.Count > 0)
                node.AddValue(DocksAsRecordedKey, string.Join(",", asRecorded));
            by.SaveInto(node);
            StationLaunchCommitment.SaveDockedShipsOf(node, run.Finishing.Unit);
            if (launches != null)
                StationLaunchCommitment.Save(node, launches, nowUT);
            return node;
        }

        // The run a ship is kept for, also once the ship is there: it is kept until the other timing's run of that launch is over
        // too, which may be days later. By then its own timing may have launched again. wayFromUT lies in the run, at its launch or
        // where the ship left its last stop; it is 0 on the first way of a route that flies one ship near home (KeepsShipOnItsWay).
        private static bool TryGetKeptRun(in GhostPlaybackLogic.LoopUnit unit, double atUT, double wayFromUT, out double launchUT, out double endUT)
        {
            bool known = wayFromUT > 0.0;
            if (TryGetRunUnderWay(unit, atUT, out launchUT, out endUT) && !(known && launchUT > wayFromUT + SameClockSeconds))
                return true;
            double leftUT = known ? wayFromUT : GhostPlaybackLogic.LastLoopLaunchUT(unit, atUT);
            if (double.IsNaN(leftUT))
                leftUT = GhostPlaybackLogic.NextLoopLaunchUT(unit, atUT); // kept for its first launch, which is still to come (HasYetToLeave)
            return TryGetRunUnderWay(unit, leftUT + SameClockSeconds, out launchUT, out endUT);
        }

        internal static void LoadRuns(ConfigNode parsekNode)
        {
            ForgetSavedRuns();
            ConfigNode all = parsekNode?.GetNode(SavedRunsNode);
            StationLaunchCommitment.LoadDockedShips(all);
            StationLaunchCommitment.LoadWindowsOfFlights(all);
            int tours = LoadTours(all);
            if (all == null)
                return;
            LoadCrossOvers(all);
            foreach (ConfigNode node in StationLaunchCommitment.NodesOf(all))
                savedLaunches.Add(node.CreateCopy());
            int left = StationsLeft.LoadFrom(all);
            ConfigNode[] nodes = all.GetNodes(SavedRunNode);
            foreach (ConfigNode node in nodes)
            {
                string missionId = node.GetValue("mission");
                if (string.IsNullOrEmpty(missionId))
                    continue;
                if (!savedRuns.TryGetValue(missionId, out List<ConfigNode> ofMission))
                    savedRuns[missionId] = ofMission = new List<ConfigNode>();
                ofMission.Add(node.CreateCopy());
            }
            ParsekLog.Info("Mission", $"loop runs loaded: runs={nodes.Length} missions={savedRuns.Count} chains={savedLaunches.Count} left={left} tours={tours} goingOver={savedCrossOvers.Count}");
        }

        private static void NoteSavedAt(ConfigNode node, double nowUT) => node.AddValue(SavedAtKey, nowUT.ToString("R", CultureInfo.InvariantCulture));

        private static bool IsAtTheSavedTime(ConfigNode node, double nowUT)
            => double.TryParse(node.GetValue(SavedAtKey), NumberStyles.Float, CultureInfo.InvariantCulture, out double savedUT)
                && nowUT >= savedUT - SavedClockSlackSeconds;

        // The recorded flight and its settings, without the rows it stands in: a load may list the recordings anew.
        private static ulong FlightHash(string flight)
        {
            ulong hash = 14695981039346656037UL;
            foreach (string part in (flight ?? "").Split('|'))
            {
                int row = part.IndexOf(':');
                for (int i = row + 1; i < part.Length; i++)
                    hash = (hash ^ part[i]) * 1099511628211UL;
                hash = (hash ^ '|') * 1099511628211UL;
            }
            return hash;
        }

        /// <summary>The saved runs of <paramref name="mission"/>, once: each ship is timed again as it was, by what its stations
        /// answered then, and taken up where it launches when it did. Its launches may take a search, which after a load is far from
        /// done: a loop then goes on by them (<paramref name="waitsAs"/>), and is built again once they are known.</summary>
        private static List<SavedRun> TakeUpSavedRuns(Mission mission, StationReadings now, BuildBySavedReadings build, out GhostPlaybackLogic.LoopUnit? waitsAs)
        {
            waitsAs = null;
            // One whose launches are known stays in the signature.
            if (mission.AwaitsSavedRun.Launches?.IsWorkingOutAfter(mission.AwaitsSavedRun.UntilUT) == true)
                mission.AwaitsSavedRun = default;
            if (savedRuns.Count + savedLaunches.Count == 0 || string.IsNullOrEmpty(mission.Id) || now == null)
                return null;
            double nowUT = mission.RouteLadderBuildUT > 0.0 ? mission.RouteLadderBuildUT : now.NowUT;
            if (!(nowUT > 0.0))
                return null;
            if (!StationLaunchCommitment.TakeUp(mission.Id, savedLaunches, node => IsAtTheSavedTime(node, nowUT)) && !SuppressLogging)
                ParsekLog.Info("Mission", $"MissionLoopUnit: mission='{mission.Name}' saved launches not taken up: the clock is further back");
            if (!savedRuns.TryGetValue(mission.Id, out List<ConfigNode> nodes))
                return null;
            savedRuns.Remove(mission.Id);
            var ic = CultureInfo.InvariantCulture;
            var runs = new List<SavedRun>();
            foreach (ConfigNode node in nodes)
            {
                double Read(string key) => double.TryParse(node.GetValue(key), NumberStyles.Float, ic, out double value) ? value : double.NaN;
                var run = new SavedRun
                {
                    LaunchesFromUT = Read("launchesFromUT"), WayFromUT = Read("wayFromUT"), ShipFromUT = Read("shipFromUT"), LaunchUT = Read("launchUT"), UntilUT = Read("untilUT"),
                };
                bool isRead = Enum.TryParse(node.GetValue("kind"), out run.Kind) & ulong.TryParse(node.GetValue("flight"), NumberStyles.HexNumber, ic, out run.Flight);
                string refusal = !isRead ? "it cannot be read"
                    : !IsAtTheSavedTime(node, nowUT) ? "the clock is further back"
                    : run.UntilUT > 0.0 && (nowUT < run.UntilUT || run.Kind == RunKind.OfRoute) ? TimeAgain(mission, ref run, node, now, nowUT, build)
                    : run.Kind != RunKind.Loop ? "its ship has ended its run" : null;
                if (refusal == null && mission.AwaitsSavedRun.Launches?.IsWorkingOutAfter(mission.AwaitsSavedRun.UntilUT) == true)
                {
                    savedRuns[mission.Id] = nodes;
                    waitsAs = run.Ship;
                    if (!SuppressLogging)
                        ParsekLog.InfoRateLimited("Mission", "saved-run-waits|" + mission.Id,
                            $"MissionLoopUnit: mission='{mission.Name}' saved run ({run.Kind}) waits: its launches are being worked out", 60.0);
                    return null;
                }
                if (refusal == null)
                    runs.Add(run);
                if (!SuppressLogging)
                    ParsekLog.Info("Mission",
                        $"MissionLoopUnit: mission='{mission.Name}' saved run ({run.Kind}) " + (refusal == null ? "taken up" : "not taken up: " + refusal) +
                        (run.UntilUT > 0.0 ? $", its ship launched at {run.LaunchUT.ToString("F1", ic)} flies until {run.UntilUT.ToString("F1", ic)}" : "") +
                        (run.LaunchesFromUT > 0.0 ? $", new launches from {run.LaunchesFromUT.ToString("F1", ic)}" : ""));
            }
            return runs;
        }

        private static string TimeAgain(Mission mission, ref SavedRun run, ConfigNode node, StationReadings now, double nowUT, BuildBySavedReadings build)
        {
            run.By = now.AskedAgain(node);
            if (run.By == null)
                return "its stations cannot be read";
            Dictionary<string, StationLaunchCommitment.Entry> kept = StationLaunchCommitment.EntriesOf(mission.Id);
            StationLaunchCommitment.SetEntries(mission.Id, StationLaunchCommitment.Load(node));
            bool built;
            GhostPlaybackLogic.LoopUnit ship = default;
            StationReadings by = run.By;
            double fromUT = run.ShipFromUT;
            // Of a run that is over the saved launches tell no more than when it was: it is timed without them, and they wait for the next build.
            bool isOver = nowUT >= run.UntilUT;
            Dictionary<ulong, FlownTour> flown = isOver ? new Dictionary<ulong, FlownTour>(toursFlown) : null;
            savedToursAskedAtUT = isOver ? double.NegativeInfinity : nowUT;
            try
            {
                built = StationLaunchCommitment.BuildWithDockedShipsOf(node, mission.Id, room => build(by, by.AskedUT, fromUT, room, out ship));
            }
            finally
            {
                savedToursAskedAtUT = double.NaN;
                if (isOver)
                {
                    toursFlown.Clear();
                    foreach (KeyValuePair<ulong, FlownTour> one in flown)
                        toursFlown[one.Key] = one.Value;
                }
            }
            run.Kept = StationLaunchCommitment.EntriesOf(mission.Id);
            StationLaunchCommitment.SetEntries(mission.Id, kept);
            if (!built)
                return "it cannot be timed again";
            double atUT = Math.Min(nowUT, run.UntilUT - SameClockSeconds);
            ship = ship.At(atUT);
            if (!mission.IsRouteOwned && ship.RelaunchSchedule?.KnowsWhatFollows(atUT) == false)
            {
                mission.AwaitsSavedRun = (ship.RelaunchSchedule, atUT);
                run.Ship = ship;
                return null;
            }
            if (!TryGetKeptRun(ship, atUT, run.Kind == RunKind.Way ? run.LaunchUT : double.NaN, out double launchUT, out double untilUT) || Math.Abs(launchUT - run.LaunchUT) > SameClockSeconds)
                return "timed again it launches at " + launchUT.ToString("F1", CultureInfo.InvariantCulture);
            if (run.Kind != RunKind.Way && untilUT > atUT)
                run.UntilUT = untilUT;
            string[] asRecorded = (node.GetValue(DocksAsRecordedKey) ?? "").Split(',');
            LoopStationApproachPlan docks = LoopStationApproachPlan.Marked(ship.StationApproach,
                dock => dock.AsRecorded || Array.IndexOf(asRecorded, dock.DockUT.ToString("R", CultureInfo.InvariantCulture)) >= 0);
            run.Ship = ReferenceEquals(docks, ship.StationApproach) ? ship : WithDocksMarked(ship, docks, mission);
            return null;
        }

        // As if the session had gone on: the next questions (FinishesItsRun, FinishesItsLostRun, KeepsShipOnItsWay) find them.
        private static void KeepSavedRuns(
            Mission mission, in GhostPlaybackLogic.LoopUnit unit, IReadOnlyList<Recording> committed, StationReadings by, List<SavedRun> saved)
        {
            if (saved == null)
                return;
            foreach (SavedRun run in saved)
            {
                string flight = run.Kind == RunKind.Way ? RowsKey(mission, unit, committed) : FlightKey(mission, unit, committed);
                if (FlightHash(flight) != run.Flight)
                {
                    if (!SuppressLogging)
                        ParsekLog.Info("Mission", $"MissionLoopUnit: mission='{mission.Name}' saved run ({run.Kind}) dropped: it is of another flight or other settings");
                    continue;
                }
                var kept = new StationLaunchCommitment.LoopRun
                {
                    Flight = flight, Unit = unit, OwnClock = unit, By = by, Stations = ReadStations(unit, by),
                    StationsAsRecorded = StationsAsFlown.ReadAsRecorded(mission.Id),
                };
                if (run.Kind == RunKind.Way)
                {
                    kept.WayFromUT = run.WayFromUT;
                    kept.LeftBy = new StationLaunchCommitment.LoopRun
                    {
                        Flight = flight, Unit = run.Ship.Value, OwnClock = run.Ship.Value, By = run.By, Kept = run.Kept, Stations = run.By.ByPid(),
                    };
                    kept.Finishing = new GhostPlaybackLogic.EarlierLoopRun(run.Ship.Value, run.UntilUT, run.UntilUT);
                    StationLaunchCommitment.KeepRun(mission.Id, kept);
                    continue;
                }
                kept.LaunchesFromUT = run.LaunchesFromUT;
                if (run.Ship.HasValue)
                {
                    kept.Finishing = new GhostPlaybackLogic.EarlierLoopRun(run.Ship.Value, run.UntilUT, Math.Max(run.UntilUT, run.LaunchesFromUT));
                    kept.FinishingBy = run.By;
                    kept.FinishingKept = run.Kept;
                    kept.FinishingFromUT = run.ShipFromUT;
                    kept.FinishingStations = run.By.ByPid();
                }
                if (run.Kind == RunKind.OfRoute)
                    StationLaunchCommitment.KeepRouteRun(mission.Id, kept);
                else
                    StationLaunchCommitment.KeepRun(mission.Id, kept);
            }
        }
    }
}
