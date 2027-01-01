using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek.Logistics
{
    /// <summary>The kind of one row of the Trim window (plan-route-loop-start-choice.md 2.1).</summary>
    internal enum RouteTrimSectionKind
    {
        /// <summary>A leg from the tree root to the first cargo stop (the Default start).</summary>
        LaunchLeg = 0,

        /// <summary>Docked at a cargo stop a leg leaves from: waiting time, never ticked
        /// and never tickable (R15).</summary>
        DockedStop = 1,

        /// <summary>A leg from one cargo stop's undock to the next stop's dock.</summary>
        Flight = 2,

        /// <summary>
        /// The mining stretch of a Harvest start: from T, the first harvest window that
        /// made delivered cargo, to the departure toward the next stop. Cut out of the
        /// moving row that holds T; never an end.
        /// </summary>
        Mining = 3,

        /// <summary>From the last dock on: never part of a route.</summary>
        Tail = 4
    }

    /// <summary>
    /// One row of the Trim window. Rows always describe the DEFAULT run of the tree, so
    /// every trim can be undone; <see cref="Ticked"/> says whether the row is inside the
    /// route's current trim.
    /// </summary>
    internal sealed class RouteTrimSection
    {
        public RouteTrimSectionKind Kind;
        public double StartUT;
        public double DurationSeconds;

        /// <summary>DockedStop: its own cargo window. LaunchLeg / Flight: the window it
        /// arrives at. Tail: the last window. Null on a Mining row.</summary>
        public string WindowId;

        /// <summary>Flight / Tail: the cargo window it departs from; null otherwise.</summary>
        public string FromWindowId;

        /// <summary>The 1-based number of <see cref="WindowId"/> among the Default run's
        /// cargo windows in dock order (the seam's <c>stop:&lt;n&gt;</c>); 0 when none.</summary>
        public int CargoWindowNumber;

        /// <summary>DockedStop: how the stop connects (docking port or claw). LaunchLeg /
        /// Flight: how the stop it arrives at connects.</summary>
        public RouteConnectionKind ConnectionKind;

        /// <summary>Flight / Tail: the stop it departs from. DockedStop: null.</summary>
        public RouteEndpoint? FromEndpoint;

        /// <summary>LaunchLeg / Flight: the stop it arrives at. DockedStop: its stop.</summary>
        public RouteEndpoint? ToEndpoint;

        /// <summary>LaunchLeg: the Default origin (KSC, depot, harvest) for its label.</summary>
        public RouteCreationFormatters.RouteOriginIdentity Origin;

        /// <summary>Mining: the body mined on; null otherwise.</summary>
        public string BodyName;

        /// <summary>LaunchLeg / Flight: what the Default run loads and delivers at the stop
        /// the leg arrives at. DockedStop: what it loads there (the start depot fallback).
        /// Mining: what the mining makes per run (in <see cref="Load"/>).</summary>
        public Dictionary<string, double> Load;
        public List<InventoryPayloadItem> InventoryLoad;
        public Dictionary<string, double> Delivery;
        public List<InventoryPayloadItem> InventoryDelivery;

        /// <summary>The DockedStop of a mid-tree Default origin, and the Flight leaving it.</summary>
        public bool IsDefaultOrigin;

        /// <summary>A route may start with this row (LaunchLeg, the Flight leaving the
        /// Default origin, a Flight whose departure stop can start a route).</summary>
        public bool CanStartHere;

        /// <summary>The trim token why a Flight row cannot start a route; null otherwise.</summary>
        public string StartRefusal;

        /// <summary>A Default-start route may end at the stop this row arrives at.</summary>
        public bool CanEndHere;

        /// <summary>The token why it cannot; null otherwise.</summary>
        public string EndRefusal;

        /// <summary>Never part of a route: the Tail, and the docked time at a mid-tree
        /// Default origin. Every DockedStop is never ticked either (R15).</summary>
        public bool AlwaysExcluded;

        /// <summary>Inside the route's current trim (everything but the Tail for an
        /// untrimmed route or a candidate).</summary>
        public bool Ticked;
    }

    /// <summary>The rows of one tree plus what built them.</summary>
    internal sealed class RouteTrimSectionSet
    {
        public List<RouteTrimSection> Rows = new List<RouteTrimSection>();

        /// <summary>The Default run's cargo windows in dock order: the mid-tree origin
        /// window first when the Default origin is one, then every stop's window.</summary>
        public List<string> CargoWindowIds = new List<string>();

        /// <summary>The Default analysis of the flight; refused when only a part of it can be
        /// a route (the rows then come from <see cref="RouteAnalysisEngine.DescribeRecordedRun"/>).</summary>
        public RouteAnalysisResult DefaultAnalysis;

        /// <summary>Why no rows were built (<see cref="RouteTrimRefusals"/> token); null on success.</summary>
        public string Refusal;
    }

    /// <summary>The result of <see cref="RouteTrimService.SelectionToChoice"/>.</summary>
    internal struct RouteTrimSelection
    {
        public RouteTrimChoice Choice;
        public string Refusal;
        public string Sentence;
        public bool Ok => Refusal == null && Choice != null;
    }

    /// <summary>
    /// Trimming a supply route's loop (plan-route-loop-start-choice.md 2.1, R9, R10, R15): the
    /// Trim window's rows, the tick rules, the mapping from ticked rows to a
    /// <see cref="RouteTrimChoice"/>, the preview and the apply. Pure except for the store
    /// write in <see cref="Apply"/>.
    /// </summary>
    internal static partial class RouteTrimService
    {
        private const string Tag = "Route";
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        // ---------------------------------------------------------------------
        // Sections
        // ---------------------------------------------------------------------

        /// <summary>
        /// The rows for a stored route: its source tree's Default run, ticked as the route
        /// is trimmed now. No rows (<see cref="RouteTrimRefusals.SourceMissing"/>) when the
        /// tree is gone.
        /// </summary>
        internal static RouteTrimSectionSet BuildSections(Route route)
        {
            RecordingTree tree = SourceTreeOf(route);
            if (tree == null)
            {
                ParsekLog.Info(Tag, $"Trim sections: route={RouteIds.Short(route?.Id)} refused reason={RouteTrimRefusals.SourceMissing}");
                return new RouteTrimSectionSet { Refusal = RouteTrimRefusals.SourceMissing };
            }
            RouteTrimChoice current = CurrentChoice(route);
            return BuildSections(tree, RouteAnalysisEngine.AnalyzeTree(tree, RouteAnalysisLogMode.Quiet,
                storedWhole: current == null), current);
        }

        /// <summary>
        /// The committed flight <paramref name="route"/> was made from, read along the line its stops
        /// are on (<see cref="RouteAnalysisEngine.AlongLineOf"/>); null when it is gone. Everything that
        /// trims a stored route reads the flight from here.
        /// </summary>
        internal static RecordingTree SourceTreeOf(Route route)
        {
            RecordingTree tree = route != null ? RouteTreeGuard.FindCommittedTree(route.BackingMissionTreeId) : null;
            return tree != null ? RouteAnalysisEngine.AlongLineOf(tree, route.RecordedDockUT) : null;
        }

        /// <summary>The trim <paramref name="route"/> carries now; null when untrimmed.</summary>
        internal static RouteTrimChoice CurrentChoice(Route route)
        {
            if (route == null)
                return null;
            var choice = new RouteTrimChoice
            {
                Start = new RouteStartChoice
                {
                    Kind = route.StartKind,
                    WindowId = route.StartKind == RouteStartKind.Stop ? route.StartWindowId : null
                },
                EndWindowId = string.IsNullOrEmpty(route.EndWindowId) ? null : route.EndWindowId
            };
            return RouteTrimChoice.IsDefaultChoice(choice) ? null : choice;
        }

        /// <summary>
        /// The rows for <paramref name="tree"/> from its Default analysis (R15: one leg per
        /// flight that ends at a cargo stop, carrying that stop's cargo; a docked row only
        /// where a leg leaves the stop again; the Tail from the last dock on), ticked for
        /// <paramref name="currentTrim"/> (null = untrimmed: every row but the excluded
        /// ones). Runs one Quiet analysis per Flight row (can it start a route) and one per
        /// arriving row (can a Default-start route end there); built when the window opens
        /// or the seam asks, never per frame (plan L8).
        /// </summary>
        internal static RouteTrimSectionSet BuildSections(
            RecordingTree tree, RouteAnalysisResult defaultAnalysis, RouteTrimChoice currentTrim)
        {
            var set = new RouteTrimSectionSet { DefaultAnalysis = defaultAnalysis };
            if (tree == null)
            {
                set.Refusal = RouteTrimRefusals.SourceMissing;
                return set;
            }
            RouteAnalysisResult run = RecordedRunOf(tree, defaultAnalysis);
            if (run == null)
            {
                set.Refusal = RouteTrimRefusals.NotEligible;
                ParsekLog.Info(Tag, $"Trim sections: tree={RouteIds.Short(tree.Id)} refused " +
                    $"reason={set.Refusal} status={(defaultAnalysis != null ? defaultAnalysis.Status.ToString() : "<null>")}");
                return set;
            }

            List<CargoWindow> windows = CollectCargoWindows(run);
            for (int i = 0; i < windows.Count; i++)
                set.CargoWindowIds.Add(windows[i].Window.WindowId);
            Dictionary<string, string> stopIdOfWindow = StopIdOfWindow(windows);
            if (windows.Count == 0)
            {
                set.Refusal = RouteTrimRefusals.NotEligible;
                return set;
            }

            bool midTree = run.IsMidTreeDockedOrigin;
            if (!midTree)
                set.Rows.Add(LaunchLegRow(tree, run, windows[0], 1));
            // The last window gets no docked row: no leg leaves it, the Tail starts at its dock.
            for (int i = 0; i + 1 < windows.Count; i++)
            {
                set.Rows.Add(DockedRow(windows[i], i + 1, isDefaultOrigin: midTree && i == 0));
                set.Rows.Add(FlightRow(windows[i], windows[i + 1], i + 2, departsDefaultOrigin: midTree && i == 0));
            }
            set.Rows.Add(TailRow(tree, windows[windows.Count - 1]));

            int startable = FillStartAndEnd(set, tree);
            if (InsertMiningRow(set, tree))
                startable++;
            TickForChoice(set, ToStopIds(currentTrim, stopIdOfWindow));

            int ticked = 0, docked = 0;
            for (int i = 0; i < set.Rows.Count; i++)
            {
                if (set.Rows[i].Ticked) ticked++;
                if (set.Rows[i].Kind == RouteTrimSectionKind.DockedStop) docked++;
            }
            ParsekLog.Info(Tag, $"Trim sections: tree={RouteIds.Short(tree.Id)} rows={set.Rows.Count.ToString(IC)} " +
                $"cargoWindows={windows.Count.ToString(IC)} midTreeOrigin={midTree} startable={startable.ToString(IC)} " +
                $"ticked={ticked.ToString(IC)} docked={docked.ToString(IC)} " +
                RouteTrimChoice.Describe(currentTrim) + " whole=" + defaultAnalysis.Status);
            return set;
        }

        /// <summary>What the rows of <paramref name="tree"/> describe: its Default analysis, or,
        /// when that is refused, the flight as recorded. Null when neither has a stop.</summary>
        private static RouteAnalysisResult RecordedRunOf(RecordingTree tree, RouteAnalysisResult defaultAnalysis)
        {
            if (defaultAnalysis == null || defaultAnalysis.IsEligible)
                return defaultAnalysis;
            return RouteAnalysisEngine.DescribeRecordedRun(tree, defaultAnalysis);
        }

        /// <summary>The cargo window ids of <paramref name="tree"/>'s rows in dock order (the
        /// seam's <c>stop:&lt;n&gt;</c> numbering); empty when the flight has no stop.</summary>
        internal static List<string> CargoWindowIds(RecordingTree tree, RouteAnalysisResult defaultAnalysis)
        {
            var ids = new List<string>();
            RouteAnalysisResult run = RecordedRunOf(tree, defaultAnalysis);
            if (run == null)
                return ids;
            List<CargoWindow> windows = CollectCargoWindows(run);
            for (int i = 0; i < windows.Count; i++)
                ids.Add(windows[i].Window.WindowId);
            return ids;
        }

        /// <summary>
        /// One stop of the Default run (or its mid-tree origin): since todo A7 a visit of
        /// one or more docks at one vessel. <see cref="Window"/> is the FIRST dock (the
        /// stop's id, endpoint and arrival), <see cref="LastWindow"/> the last (its undock is
        /// where the next leg leaves); both are the one window of a single dock.
        /// </summary>
        internal struct CargoWindow
        {
            public RouteConnectionWindow Window;
            public RouteConnectionWindow LastWindow;
            public Recording Source;
            public Recording LastSource;
            public List<RouteConnectionWindow> Members;
            public RouteAnalysisStop Stop; // null for a mid-tree Default origin window
        }

        private static List<CargoWindow> CollectCargoWindows(RouteAnalysisResult analysis)
        {
            var windows = new List<CargoWindow>();
            if (analysis.IsMidTreeDockedOrigin && analysis.OriginConnectionWindow != null)
            {
                List<RouteConnectionWindow> members = analysis.OriginVisitWindows != null
                    && analysis.OriginVisitWindows.Count > 0
                    ? analysis.OriginVisitWindows
                    : new List<RouteConnectionWindow> { analysis.OriginConnectionWindow };
                windows.Add(new CargoWindow
                {
                    Window = members[0],
                    LastWindow = analysis.OriginConnectionWindow,
                    Source = analysis.OriginSourceRecording,
                    LastSource = analysis.OriginSourceRecording,
                    Members = members
                });
            }
            List<RouteAnalysisStop> stops = RouteBuilder.ResolveAnalysisStops(analysis);
            for (int i = 0; i < stops.Count; i++)
            {
                if (stops[i]?.ConnectionWindow == null)
                    continue;
                List<RouteConnectionWindow> members = stops[i].MemberWindows != null && stops[i].MemberWindows.Count > 0
                    ? stops[i].MemberWindows
                    : new List<RouteConnectionWindow> { stops[i].ConnectionWindow };
                Recording lastSource = stops[i].MemberSources != null && stops[i].MemberSources.Count == members.Count
                    ? stops[i].MemberSources[members.Count - 1]
                    : stops[i].SourceRecording;
                windows.Add(new CargoWindow
                {
                    Window = stops[i].ConnectionWindow,
                    LastWindow = members[members.Count - 1],
                    Source = stops[i].SourceRecording,
                    LastSource = lastSource ?? stops[i].SourceRecording,
                    Members = members,
                    Stop = stops[i]
                });
            }
            windows.Sort((a, b) => a.Window.DockUT.CompareTo(b.Window.DockUT));
            return windows;
        }

        // Every dock's window id -> the id of the stop it belongs to (its first dock).
        private static Dictionary<string, string> StopIdOfWindow(List<CargoWindow> windows)
        {
            var map = new Dictionary<string, string>(StringComparer.Ordinal);
            for (int i = 0; i < windows.Count; i++)
            {
                string stopId = windows[i].Window.WindowId;
                if (string.IsNullOrEmpty(stopId) || windows[i].Members == null)
                    continue;
                for (int m = 0; m < windows[i].Members.Count; m++)
                {
                    string id = windows[i].Members[m]?.WindowId;
                    if (!string.IsNullOrEmpty(id))
                        map[id] = stopId;
                }
            }
            return map;
        }

        /// <summary>
        /// <paramref name="trim"/> with every window id it names replaced by the id of the
        /// stop holding it (todo A7: a stored trim may name a later dock of a stop the rows
        /// show by its first dock). The same choice when nothing changes. Pure.
        /// </summary>
        private static RouteTrimChoice ToStopIds(RouteTrimChoice trim, Dictionary<string, string> stopIdOfWindow)
        {
            if (trim == null || stopIdOfWindow == null || stopIdOfWindow.Count == 0)
                return trim;
            string start = trim.Start?.WindowId;
            string end = trim.EndWindowId;
            string mappedStart = start != null && stopIdOfWindow.TryGetValue(start, out string s1) ? s1 : start;
            string mappedEnd = end != null && stopIdOfWindow.TryGetValue(end, out string s2) ? s2 : end;
            if (string.Equals(mappedStart, start, StringComparison.Ordinal)
                && string.Equals(mappedEnd, end, StringComparison.Ordinal))
                return trim;
            ParsekLog.Verbose(Tag, $"Trim sections: current trim names a later dock of a stop; ticking " +
                $"start={mappedStart ?? "<none>"} end={mappedEnd ?? "<none>"} " +
                $"(stored start={start ?? "<none>"} end={end ?? "<none>"})");
            return new RouteTrimChoice
            {
                Start = trim.Start == null ? null : new RouteStartChoice { Kind = trim.Start.Kind, WindowId = mappedStart },
                EndWindowId = mappedEnd
            };
        }

        private static RouteTrimSection LaunchLegRow(
            RecordingTree tree, RouteAnalysisResult analysis, CargoWindow first, int arrivalNumber)
        {
            double startUT = RootStartUT(tree, analysis);
            var row = new RouteTrimSection
            {
                Kind = RouteTrimSectionKind.LaunchLeg,
                StartUT = startUT,
                DurationSeconds = first.Window.DockUT - startUT,
                WindowId = first.Window.WindowId,
                CargoWindowNumber = arrivalNumber,
                ToEndpoint = first.Window.EndpointAtDock,
                Origin = RouteCreationFormatters.ResolveOriginIdentity(analysis, tree),
                CanStartHere = true
            };
            CopyArrivalCargo(row, first);
            return row;
        }

        /// <summary>A leg carries the cargo of the stop it arrives at (R15): what the Default
        /// run loads and delivers there, and how it connects.</summary>
        private static void CopyArrivalCargo(RouteTrimSection row, CargoWindow arrival)
        {
            row.ConnectionKind = arrival.Window.TransferKind;
            if (arrival.Stop == null)
                return;
            row.Load = arrival.Stop.ResourceLoadManifest;
            row.InventoryLoad = arrival.Stop.InventoryLoadManifest;
            row.Delivery = arrival.Stop.ResourceDeliveryManifest;
            row.InventoryDelivery = arrival.Stop.InventoryDeliveryManifest;
        }

        private static RouteTrimSection DockedRow(CargoWindow w, int number, bool isDefaultOrigin)
        {
            // A stop of several docks (todo A7) is docked from its first dock to its last undock.
            var row = new RouteTrimSection
            {
                Kind = RouteTrimSectionKind.DockedStop,
                StartUT = w.Window.DockUT,
                DurationSeconds = (w.LastWindow ?? w.Window).UndockUT - w.Window.DockUT,
                WindowId = w.Window.WindowId,
                CargoWindowNumber = number,
                ConnectionKind = w.Window.TransferKind,
                ToEndpoint = w.Window.EndpointAtDock,
                IsDefaultOrigin = isDefaultOrigin,
                AlwaysExcluded = isDefaultOrigin
            };
            if (w.Stop != null)
            {
                row.Load = w.Stop.ResourceLoadManifest;
                row.InventoryLoad = w.Stop.InventoryLoadManifest;
                row.Delivery = w.Stop.ResourceDeliveryManifest;
                row.InventoryDelivery = w.Stop.InventoryDeliveryManifest;
            }
            else
            {
                // The mid-tree Default origin loads here (net over its docks); its own
                // delivery side is dropped.
                RouteAnalysisEngine.BuildVisitNetLoad(
                    w.Members ?? new List<RouteConnectionWindow> { w.Window }, w.Source?.RecordingId,
                    out Dictionary<string, double> load, out List<InventoryPayloadItem> inventory);
                row.Load = load;
                row.InventoryLoad = inventory;
            }
            return row;
        }

        private static RouteTrimSection FlightRow(
            CargoWindow from, CargoWindow to, int arrivalNumber, bool departsDefaultOrigin)
        {
            var row = new RouteTrimSection
            {
                Kind = RouteTrimSectionKind.Flight,
                StartUT = (from.LastWindow ?? from.Window).UndockUT,
                DurationSeconds = to.Window.DockUT - (from.LastWindow ?? from.Window).UndockUT,
                WindowId = to.Window.WindowId,
                FromWindowId = from.Window.WindowId,
                CargoWindowNumber = arrivalNumber,
                FromEndpoint = from.Window.EndpointAtDock,
                ToEndpoint = to.Window.EndpointAtDock,
                IsDefaultOrigin = departsDefaultOrigin
            };
            CopyArrivalCargo(row, to);
            return row;
        }

        private static RouteTrimSection TailRow(RecordingTree tree, CargoWindow last)
        {
            // From the last dock: the time docked there is never part of a route either.
            double startUT = last.Window.DockUT;
            RouteConnectionWindow lastDock = last.LastWindow ?? last.Window;
            double endUT = CarrierEndUT(tree, last.LastSource ?? last.Source, lastDock.UndockUT);
            return new RouteTrimSection
            {
                Kind = RouteTrimSectionKind.Tail,
                StartUT = startUT,
                DurationSeconds = Math.Max(0.0, endUT - startUT),
                WindowId = last.Window.WindowId,
                FromWindowId = last.Window.WindowId,
                FromEndpoint = last.Window.EndpointAtDock,
                ConnectionKind = last.Window.TransferKind,
                AlwaysExcluded = true
            };
        }

        /// <summary>The latest end of the carrier line after <paramref name="fromUT"/>: the
        /// recordings sharing the last window's chain that start at or after its undock.</summary>
        private static double CarrierEndUT(RecordingTree tree, Recording carrier, double fromUT)
        {
            double endUT = fromUT;
            string chainId = carrier?.ChainId;
            if (string.IsNullOrEmpty(chainId) || tree?.Recordings == null)
                return endUT;
            foreach (Recording rec in tree.Recordings.Values)
            {
                if (rec == null || !string.Equals(rec.ChainId, chainId, StringComparison.Ordinal))
                    continue;
                if (rec.StartUT + 1e-6 < fromUT)
                    continue;
                if (rec.EndUT > endUT)
                    endUT = rec.EndUT;
            }
            return endUT;
        }

        private static double RootStartUT(RecordingTree tree, RouteAnalysisResult analysis)
        {
            if (tree?.Recordings != null && !string.IsNullOrEmpty(tree.RootRecordingId)
                && tree.Recordings.TryGetValue(tree.RootRecordingId, out Recording root) && root != null)
            {
                return root.StartUT;
            }
            return analysis.SourceRecording != null ? analysis.SourceRecording.StartUT : 0.0;
        }

        /// <summary>
        /// Fills <see cref="RouteTrimSection.CanStartHere"/> on each Flight row (a Quiet Stop
        /// analysis at its departure stop) and <see cref="RouteTrimSection.CanEndHere"/> on
        /// each row arriving at a stop (a Quiet Default-start analysis ending there). Each
        /// eligible probe is also built dry (<see cref="ProbeRefusal"/>), so a row offers
        /// only what the builder accepts. Returns how many rows can start a route.
        /// </summary>
        private static int FillStartAndEnd(RouteTrimSectionSet set, RecordingTree tree)
        {
            string lastWindowId = set.CargoWindowIds[set.CargoWindowIds.Count - 1];
            int startable = 0;
            for (int i = 0; i < set.Rows.Count; i++)
            {
                RouteTrimSection row = set.Rows[i];
                if (row.Kind == RouteTrimSectionKind.Flight)
                {
                    if (row.IsDefaultOrigin)
                    {
                        row.CanStartHere = true;
                    }
                    else
                    {
                        RouteTrimChoice startChoice = StopChoice(row.FromWindowId, null);
                        RouteAnalysisResult probe = RouteAnalysisEngine.AnalyzeTree(tree, RouteAnalysisLogMode.Quiet,
                            startChoice);
                        row.StartRefusal = ProbeRefusal(tree, probe, startChoice);
                        if (AsksEarlierEnd(set, row.StartRefusal)
                            && TryProbeEarlierEnd(set, tree, startChoice.Start, out _, out _))
                            row.StartRefusal = null;
                        row.CanStartHere = row.StartRefusal == null;
                    }
                }
                if (row.CanStartHere)
                    startable++;
                if (row.Kind == RouteTrimSectionKind.LaunchLeg || row.Kind == RouteTrimSectionKind.Flight)
                {
                    bool atLast = string.Equals(row.WindowId, lastWindowId, StringComparison.Ordinal);
                    RouteTrimChoice endChoice = atLast
                        ? null
                        : new RouteTrimChoice
                        {
                            Start = new RouteStartChoice { Kind = RouteStartKind.Default },
                            EndWindowId = row.WindowId
                        };
                    RouteAnalysisResult probe = atLast
                        ? set.DefaultAnalysis
                        : RouteAnalysisEngine.AnalyzeTree(tree, RouteAnalysisLogMode.Quiet, endChoice);
                    row.EndRefusal = ProbeRefusal(tree, probe, endChoice);
                    row.CanEndHere = row.EndRefusal == null;
                }
            }
            return startable;
        }

        /// <summary>
        /// Cuts the Mining row (plan 2.4) out of the moving row that holds T when a Quiet
        /// Harvest analysis of <paramref name="tree"/> is eligible: the part before T keeps
        /// its kind and start (it arrives at no stop, so it is never an end), the Mining row
        /// runs from T to the departure toward the next stop (the end of the last harvest
        /// window opened before that stop's dock), and a Flight row from there to the stop
        /// keeps the arrival (it cannot start a route: the mining before it is the start).
        /// True when the row was added.
        /// </summary>
        private static bool InsertMiningRow(RouteTrimSectionSet set, RecordingTree tree)
        {
            var harvestChoice = new RouteTrimChoice { Start = new RouteStartChoice { Kind = RouteStartKind.Harvest } };
            RouteAnalysisResult probe = RouteAnalysisEngine.AnalyzeTree(tree, RouteAnalysisLogMode.Quiet,
                harvestChoice);
            string refusal = ProbeRefusal(tree, probe, harvestChoice);
            if (AsksEarlierEnd(set, refusal)
                && TryProbeEarlierEnd(set, tree, harvestChoice.Start, out RouteAnalysisResult earlier, out _))
            {
                probe = earlier;
                refusal = null;
            }
            if (refusal == null && !(probe.HarvestStartUT > 0.0))
                refusal = RouteTrimRefusals.NotEligible;
            if (refusal != null)
            {
                ParsekLog.Verbose(Tag, $"Trim sections: tree={RouteIds.Short(tree.Id)} no mining row " +
                    $"reason={refusal}");
                return false;
            }
            double t = probe.HarvestStartUT;
            for (int i = 0; i < set.Rows.Count; i++)
            {
                RouteTrimSection row = set.Rows[i];
                if (row.Kind != RouteTrimSectionKind.LaunchLeg && row.Kind != RouteTrimSectionKind.Flight)
                    continue;
                double arrivalUT = row.StartUT + row.DurationSeconds;
                if (!(t >= row.StartUT && t < arrivalUT))
                    continue;

                double departureUT = Math.Max(MiningDepartureUT(tree, t, arrivalUT),
                    Math.Min(probe.FirstHarvestWindow?.EndUT ?? t, arrivalUT));
                RouteTrimSection mining = new RouteTrimSection
                {
                    Kind = RouteTrimSectionKind.Mining,
                    StartUT = t,
                    DurationSeconds = departureUT - t,
                    BodyName = probe.FirstHarvestWindow?.BodyName,
                    Load = probe.PlausibleHarvestedManifest != null && probe.PlausibleHarvestedManifest.Count > 0
                        ? new Dictionary<string, double>(probe.PlausibleHarvestedManifest)
                        : null,
                    CanStartHere = true,
                    EndRefusal = RouteTrimRefusals.EndsAtMining
                };
                RouteTrimSection departure = new RouteTrimSection
                {
                    Kind = RouteTrimSectionKind.Flight,
                    StartUT = departureUT,
                    DurationSeconds = arrivalUT - departureUT,
                    WindowId = row.WindowId,
                    CargoWindowNumber = row.CargoWindowNumber,
                    ToEndpoint = row.ToEndpoint,
                    ConnectionKind = row.ConnectionKind,
                    Load = row.Load,
                    InventoryLoad = row.InventoryLoad,
                    Delivery = row.Delivery,
                    InventoryDelivery = row.InventoryDelivery,
                    StartRefusal = RouteTrimRefusals.DepartsMining,
                    CanEndHere = row.CanEndHere,
                    EndRefusal = row.EndRefusal
                };
                // The part before T arrives nowhere and carries no stop's cargo.
                row.DurationSeconds = t - row.StartUT;
                row.WindowId = null;
                row.CargoWindowNumber = 0;
                row.ToEndpoint = null;
                row.ConnectionKind = RouteConnectionKind.None;
                row.Load = null;
                row.InventoryLoad = null;
                row.Delivery = null;
                row.InventoryDelivery = null;
                row.CanEndHere = false;
                row.EndRefusal = RouteTrimRefusals.EndsAtMining;
                set.Rows.Insert(i + 1, mining);
                set.Rows.Insert(i + 2, departure);
                ParsekLog.Info(Tag, $"Trim sections: tree={RouteIds.Short(tree.Id)} mining row " +
                    $"startUT={t.ToString("R", IC)} departureUT={departureUT.ToString("R", IC)} " +
                    $"body={mining.BodyName ?? "<none>"} cutRow={i.ToString(IC)} kind={row.Kind}");
                return true;
            }
            ParsekLog.Info(Tag, $"Trim sections: tree={RouteIds.Short(tree.Id)} no mining row " +
                $"reason=start-outside-moving-rows startUT={t.ToString("R", IC)}");
            return false;
        }

        // Where the transport leaves the mining site: the latest end of a harvest window
        // that opened in [startUT, arrivalUT), at most the arrival.
        private static double MiningDepartureUT(RecordingTree tree, double startUT, double arrivalUT)
        {
            double departure = startUT;
            if (tree?.Recordings != null)
            {
                foreach (Recording rec in tree.Recordings.Values)
                {
                    if (rec?.RouteHarvestWindows == null)
                        continue;
                    for (int w = 0; w < rec.RouteHarvestWindows.Count; w++)
                    {
                        RouteHarvestWindow hw = rec.RouteHarvestWindows[w];
                        if (hw == null || hw.IsOpen || hw.StartUT < startUT || hw.StartUT >= arrivalUT)
                            continue;
                        if (hw.EndUT > departure)
                            departure = hw.EndUT;
                    }
                }
            }
            return Math.Min(departure, arrivalUT);
        }

        // Whether a refused start probe (it ends at the flight's last stop) says nothing about an
        // earlier end: the last stop only loads, or the whole flight is refused, where the
        // reason can lie at any stop after that end.
        private static bool AsksEarlierEnd(RouteTrimSectionSet set, string refusal)
        {
            return refusal == RouteAnalysisEngine.TrimRefusal.EndStopDeliversNothing
                || (refusal != null && !set.DefaultAnalysis.IsEligible && !RouteAnalysisEngine.TrimRefusal.IsAboutStart(refusal));
        }

        /// <summary>
        /// A start whose probe ends at the flight's last stop is refused
        /// <c>end-stop-delivers-nothing</c> when that stop only loads, though a route
        /// from the same start ending at an earlier stop may build
        /// (<see cref="AsksEarlierEnd"/>). Tries the ends from
        /// the latest stop before the last back to the first stop after the start, and
        /// returns the first that analyses eligible and builds (its probe and end). Only
        /// the rows read it (a Flight row's start hint, the Mining row's place): the
        /// selection names its own end and the preview decides. False when none does.
        /// </summary>
        private static bool TryProbeEarlierEnd(RouteTrimSectionSet set, RecordingTree tree,
            RouteStartChoice start, out RouteAnalysisResult probe, out string endWindowId)
        {
            probe = null;
            endWindowId = null;
            List<string> ids = set.CargoWindowIds;
            int first = 0;
            if (start?.Kind == RouteStartKind.Stop)
            {
                int startIndex = ids.IndexOf(start.WindowId);
                if (startIndex < 0)
                    return false;
                first = startIndex + 1;
            }
            int tried = 0;
            for (int k = ids.Count - 2; k >= first; k--)
            {
                var choice = new RouteTrimChoice { Start = start, EndWindowId = ids[k] };
                RouteAnalysisResult candidate = RouteAnalysisEngine.AnalyzeTree(tree, RouteAnalysisLogMode.Quiet, choice);
                tried++;
                if (ProbeRefusal(tree, candidate, choice) != null)
                    continue;
                probe = candidate;
                endWindowId = ids[k];
                ParsekLog.Verbose(Tag, $"Trim sections: tree={RouteIds.Short(tree?.Id)} start offered with an earlier end " +
                    $"start={start?.Kind.ToString() ?? "Default"} startWindow={start?.WindowId ?? "<none>"} " +
                    $"end={endWindowId} (the open end refused) " +
                    $"tried={tried.ToString(IC)}");
                return true;
            }
            ParsekLog.Verbose(Tag, $"Trim sections: tree={RouteIds.Short(tree?.Id)} no earlier end builds " +
                $"start={start?.Kind.ToString() ?? "Default"} startWindow={start?.WindowId ?? "<none>"} " +
                $"tried={tried.ToString(IC)}");
            return false;
        }

        /// <summary>
        /// Null when <paramref name="choice"/> (null = the untrimmed route) both analyses
        /// eligible and builds: <paramref name="probe"/> is built dry into a scratch route
        /// that is never stored, so a start or end the builder would refuse (a span the
        /// excluded intervals cannot match, the <c>origin-span-mismatch</c> family) is
        /// refused on the row too, and so is a trimmed one whose loop unit cannot be built
        /// (<see cref="LoopUnitRefusal"/>). Otherwise the analysis token or the
        /// builder's reason.
        /// </summary>
        internal static string ProbeRefusal(RecordingTree tree, RouteAnalysisResult probe, RouteTrimChoice choice)
        {
            if (probe == null || !probe.IsEligible)
                return RefusalOf(probe);
            RouteTrimChoice trim = RouteTrimChoice.IsDefaultChoice(choice) ? null : choice;
            RouteBuilder.RouteBuildOutcome built = BuildScratch(
                probe, tree, trim, 1, RouteAnalysisLogMode.Quiet, Game.Modes.SANDBOX);
            string reason;
            if (built.Route != null)
            {
                reason = trim == null ? null : LoopUnitRefusal(tree, built.Route, trim);
                if (reason == null)
                    return null;
            }
            else
            {
                reason = string.IsNullOrEmpty(built.RejectReason) ? RouteTrimRefusals.NotEligible : built.RejectReason;
            }
            ParsekLog.Verbose(Tag, $"Trim sections: tree={RouteIds.Short(tree?.Id)} probe eligible but build refused " +
                $"start={trim?.Start?.Kind.ToString() ?? "Default"} startWindow={trim?.Start?.WindowId ?? "<none>"} " +
                $"end={trim?.EndWindowId ?? "<none>"} reason={reason}");
            return reason;
        }

        /// <summary>The analysis refusal of <paramref name="probe"/>: its trim token, else its status.</summary>
        internal static string RefusalOf(RouteAnalysisResult probe)
        {
            if (probe == null)
                return RouteTrimRefusals.NotEligible;
            if (!string.IsNullOrEmpty(probe.TrimRefusalReason))
                return probe.TrimRefusalReason;
            return probe.Status.ToString();
        }

        internal static RouteTrimChoice StopChoice(string startWindowId, string endWindowId)
        {
            return new RouteTrimChoice
            {
                Start = new RouteStartChoice { Kind = RouteStartKind.Stop, WindowId = startWindowId },
                EndWindowId = endWindowId
            };
        }

        /// <summary>Ticks the rows inside <paramref name="trim"/> (null = untrimmed).</summary>
        private static void TickForChoice(RouteTrimSectionSet set, RouteTrimChoice trim)
        {
            List<RouteTrimSection> rows = set.Rows;
            int startRow = FindStartRow(rows, trim);
            int endRow = FindEndRow(rows, trim?.EndWindowId);
            if (startRow < 0 || endRow < 0 || endRow < startRow)
            {
                ParsekLog.Info(Tag, $"Trim sections: current trim not found in the rows " +
                    $"({RouteTrimChoice.Describe(trim)} startRow={startRow.ToString(IC)} endRow={endRow.ToString(IC)}); " +
                    "nothing ticked");
                return;
            }
            // Legs and the Mining row only: a docked row is never ticked (R15).
            for (int i = startRow; i <= endRow; i++)
                rows[i].Ticked = IsChoosable(rows[i]);
        }

        /// <summary>A leg or the Mining row: a row with a box (R15). Never a docked row, the
        /// Tail or an always-excluded row.</summary>
        internal static bool IsChoosable(RouteTrimSection row)
        {
            return row != null
                && row.Kind != RouteTrimSectionKind.DockedStop
                && row.Kind != RouteTrimSectionKind.Tail
                && !row.AlwaysExcluded;
        }

        private static int FindStartRow(List<RouteTrimSection> rows, RouteTrimChoice trim)
        {
            RouteStartKind kind = RouteTrimChoice.StartKindOf(trim);
            for (int i = 0; i < rows.Count; i++)
            {
                RouteTrimSection row = rows[i];
                switch (kind)
                {
                    case RouteStartKind.Default:
                        if (row.Kind == RouteTrimSectionKind.LaunchLeg
                            || (row.Kind == RouteTrimSectionKind.Flight && row.IsDefaultOrigin))
                            return i;
                        break;
                    case RouteStartKind.Stop:
                        if (row.Kind == RouteTrimSectionKind.Flight
                            && string.Equals(row.FromWindowId, trim.Start.WindowId, StringComparison.Ordinal))
                            return i;
                        break;
                    case RouteStartKind.Harvest:
                        if (row.Kind == RouteTrimSectionKind.Mining)
                            return i;
                        break;
                }
            }
            return -1;
        }

        /// <summary>The last moving row inside the trim: the one arriving at the end window,
        /// or, with no end window, the one arriving at the last stop.</summary>
        private static int FindEndRow(List<RouteTrimSection> rows, string endWindowId)
        {
            int found = -1;
            for (int i = 0; i < rows.Count; i++)
            {
                RouteTrimSection row = rows[i];
                if (row.Kind != RouteTrimSectionKind.LaunchLeg && row.Kind != RouteTrimSectionKind.Flight)
                    continue;
                if (string.IsNullOrEmpty(endWindowId)
                    || string.Equals(row.WindowId, endWindowId, StringComparison.Ordinal))
                    found = i;
            }
            return found;
        }

        // ---------------------------------------------------------------------
        // Tick rules and selection
        // ---------------------------------------------------------------------

        /// <summary>
        /// True when row <paramref name="index"/>'s checkbox can be clicked (R15): every leg
        /// and the Mining row, always; never a docked row, the Tail or an always-excluded
        /// row (those rows have no box). <paramref name="ticked"/> is not read any more.
        /// </summary>
        internal static bool IsTickable(List<RouteTrimSection> sections, bool[] ticked, int index)
        {
            if (sections == null || index < 0 || index >= sections.Count)
                return false;
            return IsChoosable(sections[index]);
        }

        /// <summary>
        /// The ticks after a click on row <paramref name="changedIndex"/> (R15; -1 = no
        /// click, just normalize): the docked rows, the Tail and always-excluded rows are
        /// never ticked, every other tick stays as given. Returns a new array. Pure.
        /// </summary>
        internal static bool[] NormalizeTicks(List<RouteTrimSection> sections, bool[] ticked, int changedIndex)
        {
            int n = sections != null ? sections.Count : 0;
            var result = new bool[n];
            for (int i = 0; i < n; i++)
                result[i] = ticked != null && i < ticked.Length && ticked[i] && IsChoosable(sections[i]);
            return result;
        }

        /// <summary>
        /// Maps ticked rows to a <see cref="RouteTrimChoice"/>, or a refusal token with its
        /// sentence (R9, R15). Only the rows with a box count: the ticked ones must be an
        /// unbroken run among them (a docked row between two ticked legs is no gap, a
        /// ticked docked row or Tail is refused). The first ticked row names the start: the
        /// launch leg (or the Flight leaving a mid-tree Default origin) is Default, another
        /// Flight is a Stop start at the stop it departs from (whatever its row hint says:
        /// <see cref="Preview"/> judges it with the real end), Mining is Harvest. The end
        /// is the stop the last ticked leg arrives at, null when that is the last stop. Pure.
        /// </summary>
        internal static RouteTrimSelection SelectionToChoice(List<RouteTrimSection> sections, bool[] ticked)
        {
            int n = sections != null ? sections.Count : 0;
            int first = -1, last = -1;
            for (int i = 0; i < n; i++)
            {
                if (ticked == null || i >= ticked.Length || !ticked[i])
                    continue;
                if (!IsChoosable(sections[i]))
                    return Refuse(RouteTrimRefusals.TailTicked);
                if (first < 0) first = i;
                last = i;
            }
            if (first < 0)
                return Refuse(RouteTrimRefusals.NothingTicked);
            for (int i = first; i <= last; i++)
            {
                if (IsChoosable(sections[i]) && !ticked[i])
                    return Refuse(RouteTrimRefusals.Gap);
            }

            RouteTrimSection head = sections[first];
            RouteStartChoice start;
            switch (head.Kind)
            {
                case RouteTrimSectionKind.Mining:
                    start = new RouteStartChoice { Kind = RouteStartKind.Harvest };
                    break;
                case RouteTrimSectionKind.Flight when !head.IsDefaultOrigin:
                    // The row's CanStartHere is a hint from probes that end elsewhere; the
                    // start goes through with this selection's end and the preview decides.
                    // Only a Flight departing no stop (the one after the Mining row) is refused.
                    if (string.IsNullOrEmpty(head.FromWindowId))
                        return Refuse(head.StartRefusal ?? RouteTrimRefusals.NotEligible);
                    start = new RouteStartChoice { Kind = RouteStartKind.Stop, WindowId = head.FromWindowId };
                    break;
                default:
                    start = new RouteStartChoice { Kind = RouteStartKind.Default };
                    break;
            }

            RouteTrimSection tail = sections[last];
            if (tail.Kind == RouteTrimSectionKind.Mining)
                return Refuse(RouteTrimRefusals.EndsAtMining);
            if (string.IsNullOrEmpty(tail.WindowId))
                return Refuse(RouteTrimRefusals.EndsWithoutStop);

            string lastStopWindowId = LastStopWindowId(sections);
            string endWindowId = string.Equals(tail.WindowId, lastStopWindowId, StringComparison.Ordinal)
                ? null
                : tail.WindowId;
            return new RouteTrimSelection
            {
                Choice = new RouteTrimChoice { Start = start, EndWindowId = endWindowId }
            };
        }

        /// <summary>
        /// The time docked INSIDE the route's real span: the docked rows that lie wholly
        /// inside [<see cref="RouteTrimPreview.SpanStartUT"/>, <see cref="RouteTrimPreview.SpanEndUT"/>]
        /// of an eligible <paramref name="preview"/>. The span, not the ticks, bounds it,
        /// because the provenance clamp can end a run before the last ticked leg
        /// (<see cref="RouteAnalysisResult.EndWindowDerived"/>). A stop start's own depot
        /// ends at the span's start and starts before it, so it is outside, as are the
        /// docks after the end. <paramref name="dockedRows"/> gets their indices. 0 for a
        /// null or refused preview. When the preview knows what the loop does with the docked
        /// time (<see cref="RouteTrimPreview.KeptStays"/>), only the stays it plays as recorded
        /// count. Pure.
        /// </summary>
        internal static double DockedSecondsInsideSpan(List<RouteTrimSection> sections,
            RouteTrimPreview preview, List<int> dockedRows)
        {
            if (sections == null || preview == null || !preview.Eligible)
                return 0.0;
            const double eps = 1e-6;
            double total = 0.0;
            for (int i = 0; i < sections.Count; i++)
            {
                RouteTrimSection row = sections[i];
                if (row == null || row.Kind != RouteTrimSectionKind.DockedStop)
                    continue;
                double duration = Math.Max(0.0, row.DurationSeconds);
                if (row.StartUT < preview.SpanStartUT - eps
                    || row.StartUT + duration > preview.SpanEndUT + eps)
                    continue;
                if (preview.KeptStays != null)
                {
                    duration = KeptSecondsIn(row, preview);
                    if (!(duration > 0.0))
                        continue;
                }
                total += duration;
                dockedRows?.Add(i);
            }
            return total;
        }

        /// <summary>The docked seconds of a "Docked at" row that the previewed route's loop plays
        /// as recorded (a row can hold several docks at one vessel); 0 when there is none or it is
        /// not known. Pure.</summary>
        internal static double KeptSecondsIn(RouteTrimSection row, RouteTrimPreview preview)
        {
            double total = 0.0;
            for (int i = 0; preview?.KeptStays != null && i < preview.KeptStays.Count; i++)
                if (IsInRow(row, preview.KeptStays[i].DockUT))
                    total += preview.KeptStays[i].StaySeconds;
            return total;
        }

        /// <summary>The docked seconds of a "Docked at" row that the previewed route's loop leaves
        /// out; 0 when there is none or it is not known. Pure.</summary>
        internal static double LeftOutSecondsIn(RouteTrimSection row, RouteTrimPreview preview)
        {
            double total = 0.0;
            for (int i = 0; preview?.LeftOut != null && i < preview.LeftOut.Count; i++)
                if (IsInRow(row, preview.LeftOut[i].StartUT))
                    total += preview.LeftOut[i].LengthSeconds;
            return total;
        }

        private static bool IsInRow(RouteTrimSection row, double ut)
        {
            const double eps = 1e-6;
            return row != null && ut >= row.StartUT - eps && ut <= row.StartUT + Math.Max(0.0, row.DurationSeconds) + eps;
        }

        // The last cargo window: the Tail's (it starts at the last dock), else the last
        // window a leg arrives at.
        private static string LastStopWindowId(List<RouteTrimSection> sections)
        {
            for (int i = sections.Count - 1; i >= 0; i--)
            {
                RouteTrimSection row = sections[i];
                if (row.Kind == RouteTrimSectionKind.Tail
                    || ((row.Kind == RouteTrimSectionKind.LaunchLeg || row.Kind == RouteTrimSectionKind.Flight)
                        && !string.IsNullOrEmpty(row.WindowId)))
                    return row.WindowId;
            }
            return null;
        }

        private static RouteTrimSelection Refuse(string token)
        {
            return new RouteTrimSelection { Refusal = token, Sentence = RouteTrimRefusals.Sentence(token) };
        }

        /// <summary>The ticks <see cref="BuildSections(RecordingTree, RouteAnalysisResult, RouteTrimChoice)"/> made.</summary>
        internal static bool[] TicksOf(List<RouteTrimSection> sections)
        {
            int n = sections != null ? sections.Count : 0;
            var ticks = new bool[n];
            for (int i = 0; i < n; i++)
                ticks[i] = sections[i].Ticked;
            return ticks;
        }
    }
}
