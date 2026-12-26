using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek.Logistics
{
    /// <summary>
    /// Repeated docks at one vessel (todo ROUTES-FINISH-1-0-6 item A7,
    /// <c>docs/dev/done/plans/plan-route-repeated-docking.md</c> 5.2): the analysis side of
    /// <see cref="RouteVisits"/>. Grouping reads only the recorded windows and the
    /// transport's harvest windows; nothing here writes to a recording or a window.
    /// </summary>
    internal static partial class RouteAnalysisEngine
    {
        /// <summary>
        /// A dock flown from the station's half records the station as the transport and the
        /// ship as the endpoint. Each such window of <paramref name="ordered"/> is replaced by
        /// a copy with the sides as the ship would have recorded them
        /// (<see cref="RouteVisits.SwapSides"/>), before anything reads a carrier, a cargo or an
        /// endpoint from it, so it folds into its station's stop like any other re-dock there
        /// (owner ruling 2026-12-20 "Same station stop"). Same list when there is none.
        /// </summary>
        private static List<WindowOnRecording> ReadFromTheShipsSide(
            List<WindowOnRecording> ordered, Recording originRec, RouteAnalysisLogMode logMode)
        {
            var windows = new List<RouteConnectionWindow>(ordered.Count);
            for (int i = 0; i < ordered.Count; i++)
                windows.Add(ordered[i].Window);
            int[] stationWindow = RouteVisits.FindFlipped(windows, ShipEvidenceOf(originRec));
            if (stationWindow == null)
                return ordered;
            var read = new List<WindowOnRecording>(ordered);
            for (int i = 0; i < read.Count; i++)
            {
                if (stationWindow[i] < 0)
                    continue;
                RouteConnectionWindow station = windows[stationWindow[i]];
                read[i] = new WindowOnRecording
                {
                    Source = ordered[i].Source,
                    Window = RouteVisits.SwapSides(windows[i], station)
                };
                Diag(logMode,
                    $"Route visits: dock flown from the station's half, sides swapped " +
                    $"window={windows[i].WindowId ?? "<none>"} stationWindow={station.WindowId ?? "<none>"} " +
                    $"stationPid={station.TransferTargetVesselPid.ToString(CultureInfo.InvariantCulture)}");
            }
            return read;
        }

        /// <summary>
        /// The ids of the complete windows of <paramref name="tree"/> that were flown from the
        /// station's half, as the analysis reads them (<see cref="ReadFromTheShipsSide"/>);
        /// null when there is none. For the readers of the recorded windows. Pure.
        /// </summary>
        internal static HashSet<string> CollectFlippedWindowIds(RecordingTree tree)
        {
            HashSet<string> path = CollectSourcePathRecordingIds(tree);
            if (path == null)
                return null;
            var windows = new List<RouteConnectionWindow>();
            foreach (string id in path)
            {
                if (!tree.Recordings.TryGetValue(id, out Recording rec) || rec?.RouteConnectionWindows == null)
                    continue;
                foreach (RouteConnectionWindow w in rec.RouteConnectionWindows)
                    if (w != null && w.IsComplete && !double.IsNaN(w.DockUT))
                        windows.Add(w);
            }
            if (windows.Count < 2)
                return null;
            windows.Sort((a, b) => a.DockUT.CompareTo(b.DockUT));
            Recording root = null;
            if (!string.IsNullOrEmpty(tree.RootRecordingId))
                tree.Recordings.TryGetValue(tree.RootRecordingId, out root);
            int[] stationWindow = RouteVisits.FindFlipped(windows, ShipEvidenceOf(root));
            if (stationWindow == null)
                return null;
            var ids = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < windows.Count; i++)
                if (stationWindow[i] >= 0 && !string.IsNullOrEmpty(windows[i].WindowId))
                    ids.Add(windows[i].WindowId);
            return ids;
        }

        private static RouteVisits.ShipEvidence ShipEvidenceOf(Recording originRec)
        {
            if (originRec == null)
                return default(RouteVisits.ShipEvidence);
            RouteOriginProof proof = originRec.RouteOriginProof;
            if (proof != null)
                return new RouteVisits.ShipEvidence
                {
                    RootPartUId = proof.StartDockedTransportRootPartUId,
                    DepotRootPartUId = proof.StartDockedOriginRootPartUId
                };
            // A recording that holds a dock is the merged vessel: its pid and parts are both halves'.
            if (originRec.RouteConnectionWindows != null && originRec.RouteConnectionWindows.Count > 0)
                return default(RouteVisits.ShipEvidence);
            return new RouteVisits.ShipEvidence
            {
                Pid = originRec.VesselPersistentId,
                Parts = originRec.RouteRunManifest?.TransportPartPersistentIds
            };
        }

        /// <summary>
        /// The harvest windows that end a visit when they fall between two docks (plan 5.1
        /// clause 5): on a tree, those of the transport's own line walked back from the
        /// flight's last cargo window (the line the harvest check reads); on a single
        /// recording, that recording's own. Empty when there is no window.
        /// </summary>
        private static List<RouteVisits.MinedSpan> CollectVisitMining(
            RecordingTree tree, List<WindowOnRecording> ordered)
        {
            if (ordered == null || ordered.Count < 2)
                return new List<RouteVisits.MinedSpan>();
            WindowOnRecording last = ordered[ordered.Count - 1];
            if (tree == null)
                return VisitMinedSpans(last.Source?.RouteHarvestWindows);
            var mining = new List<RouteHarvestWindow>();
            HashSet<string> line = RouteHarvestAnalysis.CollectCarrierLineIds(
                tree, last.Source, RouteHarvestAnalysis.ToScopeSet(last.Window?.TransportPartPersistentIds),
                out _);
            List<HarvestOnRecording> harvests = CollectHarvestWindows(tree, line);
            for (int i = 0; i < harvests.Count; i++)
                mining.Add(harvests[i].Window);
            return VisitMinedSpans(mining);
        }

        /// <summary>
        /// The mining stretches of <paramref name="harvests"/> that end a visit (plan 5.1
        /// clause 5): a window that put a routable resource (above
        /// <see cref="RouteHarvestAnalysis.GainEpsilon"/>, not always-ignored) into the
        /// transport's tanks, and every window that never closed (what it made is unknown).
        /// Pure.
        /// </summary>
        internal static List<RouteVisits.MinedSpan> VisitMinedSpans(IList<RouteHarvestWindow> harvests)
        {
            var spans = new List<RouteVisits.MinedSpan>();
            if (harvests == null)
                return spans;
            for (int i = 0; i < harvests.Count; i++)
            {
                RouteHarvestWindow w = harvests[i];
                if (w == null || double.IsNaN(w.StartUT))
                    continue;
                if (w.IsOpen || MinedRoutable(w))
                    spans.Add(new RouteVisits.MinedSpan { StartUT = w.StartUT, EndUT = w.IsOpen ? double.NaN : w.EndUT });
            }
            return spans;
        }

        private static bool MinedRoutable(RouteHarvestWindow w)
        {
            foreach (KeyValuePair<string, double> kvp in RouteHarvestCapture.ComputeWindowHarvestedManifest(w))
            {
                if (kvp.Value > RouteHarvestAnalysis.GainEpsilon
                    && !ResourceTransferability.IsAlwaysIgnored(kvp.Key))
                    return true;
            }
            return false;
        }

        /// <summary>The frozen stock radius of <paramref name="bodyName"/> in metres; for a body the table does
        /// not know (a planet pack's) the live one, NaN when there is none. The place check of
        /// <see cref="RouteVisits"/>.</summary>
        internal static double VisitBodyRadiusMeters(string bodyName)
        {
            if (string.IsNullOrEmpty(bodyName))
                return double.NaN;
            SplitRuleV4.Body body = SplitRuleV4.BodyOf(bodyName);
            if (body.Known)
                return body.Radius;
            RecordingOptimizer.BodyFacts live = RecordingOptimizer.ResolveBodyFacts(bodyName);
            return live.Known ? live.Radius : double.NaN;
        }

        /// <summary>
        /// Groups the stop-bearing windows into visits and logs the outcome: one summary
        /// line per analysis and one line per pair a fallback clause (or mining) kept apart,
        /// in Diagnostic mode only (the ~1 Hz candidate sweep is Quiet). A list of fewer
        /// than two windows is one visit per window and logs nothing.
        /// </summary>
        private static List<RouteVisit> GroupVisits(
            List<PerWindowManifests> built,
            List<RouteVisits.MinedSpan> mining,
            RouteAnalysisLogMode logMode)
        {
            var windows = new List<RouteConnectionWindow>(built.Count);
            for (int i = 0; i < built.Count; i++)
                windows.Add(built[i].Window);
            if (windows.Count < 2)
                return RouteVisits.Group(windows, null);

            var notFolded = new List<RouteVisits.NotFolded>();
            List<RouteVisit> visits = RouteVisits.Group(windows, mining, notFolded, VisitBodyRadiusMeters);
            if (logMode == RouteAnalysisLogMode.Diagnostic)
            {
                for (int i = 0; i < notFolded.Count; i++)
                {
                    if (notFolded[i].Reason == RouteVisits.ReasonOtherVessel)
                        continue;
                    RouteConnectionWindow w = windows[notFolded[i].LaterIndex];
                    ParsekLog.Info("Route",
                        $"Route visits: not folded window={w.WindowId ?? "<none>"} " +
                        $"after={windows[notFolded[i].LaterIndex - 1].WindowId ?? "<none>"} " +
                        $"reason={notFolded[i].Reason} " +
                        $"dockUT={w.DockUT.ToString("R", CultureInfo.InvariantCulture)}");
                }
                ParsekLog.Info("Route", RouteVisits.FormatSummary(windows.Count, visits) +
                    $" mining={mining?.Count.ToString(CultureInfo.InvariantCulture) ?? "0"}");
            }
            return visits;
        }

        /// <summary>
        /// One entry per visit, in dock order: a single-window visit is its window's entry
        /// unchanged (so a run with no repeated dock is byte-identical); a visit of several
        /// docks is its first window and source with the NET manifests of all its docks
        /// (plan 5.1: <c>sum(delivery) - sum(load)</c> per resource and per stored-part kind)
        /// and its members kept in <see cref="PerWindowManifests.Members"/>.
        /// </summary>
        private static List<PerWindowManifests> MergeVisits(
            List<PerWindowManifests> built,
            List<RouteVisit> visits,
            RouteAnalysisLogMode logMode = RouteAnalysisLogMode.Quiet)
        {
            var merged = new List<PerWindowManifests>(visits.Count);
            for (int v = 0; v < visits.Count; v++)
            {
                RouteVisit visit = visits[v];
                if (visit.Count == 1)
                {
                    merged.Add(built[visit.First]);
                    continue;
                }
                var members = new List<PerWindowManifests>(visit.Count);
                var deliveries = new List<Dictionary<string, double>>(visit.Count);
                var loads = new List<Dictionary<string, double>>(visit.Count);
                var inventoryDeliveries = new List<List<InventoryPayloadItem>>(visit.Count);
                var inventoryLoads = new List<List<InventoryPayloadItem>>(visit.Count);
                for (int m = 0; m < visit.Count; m++)
                {
                    PerWindowManifests w = built[visit.Members[m]];
                    members.Add(w);
                    deliveries.Add(w.Resources);
                    loads.Add(w.LoadResources);
                    inventoryDeliveries.Add(w.Inventory);
                    inventoryLoads.Add(w.LoadInventory);
                }
                RouteVisits.NetResources(deliveries, loads,
                    out Dictionary<string, double> netDelivery, out Dictionary<string, double> netLoad);
                RouteVisits.NetInventory(inventoryDeliveries, inventoryLoads,
                    out List<InventoryPayloadItem> netInventoryDelivery, out List<InventoryPayloadItem> netInventoryLoad);
                PerWindowManifests first = members[0];
                var entry = new PerWindowManifests
                {
                    Source = first.Source,
                    Window = first.Window,
                    Resources = netDelivery,
                    Inventory = netInventoryDelivery,
                    LoadResources = netLoad,
                    LoadInventory = netInventoryLoad,
                    Members = members
                };
                merged.Add(entry);
                Diag(logMode,
                    $"Route visits: one stop for windows={FormatVisitWindowIds(entry)} " +
                    $"firstDockUT={first.Window.DockUT.ToString("R", CultureInfo.InvariantCulture)} " +
                    $"lastUndockUT={VisitLastWindow(entry).UndockUT.ToString("R", CultureInfo.InvariantCulture)} " +
                    $"netDelivery=[{FormatAmounts(netDelivery)}] netLoad=[{FormatAmounts(netLoad)}] " +
                    $"netParts={(netInventoryDelivery?.Count ?? 0).ToString(CultureInfo.InvariantCulture)}/" +
                    $"{(netInventoryLoad?.Count ?? 0).ToString(CultureInfo.InvariantCulture)}");
            }
            return merged;
        }

        /// <summary>
        /// Owner decision 3 (2026-12-17): a visit that moved nothing in total, past the
        /// origin, is not a stop when another visit past the origin moved something; it is
        /// marked <see cref="PerWindowManifests.NonStop"/> in <paramref name="allVisits"/>
        /// (its windows still pass the stored-part gate) and left out of the returned list.
        /// When no visit past the origin moved anything nothing is dropped, so the run keeps
        /// refusing with "no delivery" at the first empty one.
        /// </summary>
        private static List<PerWindowManifests> DropEmptyVisits(
            List<PerWindowManifests> allVisits,
            int stopStartIndex,
            RouteAnalysisLogMode logMode)
        {
            bool anyCargoStop = false;
            for (int i = stopStartIndex; i < allVisits.Count && !anyCargoStop; i++)
                anyCargoStop = HasAnyCargo(allVisits[i]);
            if (!anyCargoStop)
                return allVisits;

            List<PerWindowManifests> kept = null;
            int dropped = 0;
            for (int i = 0; i < allVisits.Count; i++)
            {
                PerWindowManifests v = allVisits[i];
                if (i >= stopStartIndex && !HasAnyCargo(v))
                {
                    v.NonStop = true;
                    allVisits[i] = v;
                    if (kept == null)
                        kept = allVisits.GetRange(0, i);
                    dropped++;
                    Diag(logMode,
                        $"Route visits: empty visit is not a stop window={v.Window.WindowId ?? "<none>"} " +
                        $"docks={(v.Members?.Count ?? 1).ToString(CultureInfo.InvariantCulture)} " +
                        $"dockUT={v.Window.DockUT.ToString("R", CultureInfo.InvariantCulture)}");
                    continue;
                }
                kept?.Add(v);
            }
            return kept ?? allVisits;
        }

        /// <summary>
        /// Plan 5.1: a run whose every stop is at the vessel it started docked to goes
        /// nowhere and is refused (the default-path mirror of the trim path's
        /// <see cref="TrimRefusal.EveryStopIsOrigin"/>). The origin is the mid-tree origin
        /// visit's endpoint, or the start-docked depot by its root part id (only when both
        /// root ids are known). Null when a stop lies elsewhere.
        /// </summary>
        private static RouteAnalysisResult CheckStopsLeaveOrigin(
            List<PerWindowManifests> visits,
            int stopStartIndex,
            bool midTreeDockedOrigin,
            Recording originRec,
            RouteAnalysisLogMode logMode)
        {
            if (visits.Count <= stopStartIndex)
                return null;
            string originKind;
            if (midTreeDockedOrigin)
            {
                RouteConnectionWindow originWindow = VisitLastWindow(visits[0]);
                if (!originWindow.EndpointAtDock.HasValue)
                    return null;
                RouteEndpoint origin = originWindow.EndpointAtDock.Value;
                for (int i = stopStartIndex; i < visits.Count; i++)
                {
                    if (!visits[i].Window.EndpointAtDock.HasValue
                        || !IsSameEndpointVessel(visits[i].Window.EndpointAtDock.Value, origin))
                        return null;
                }
                originKind = "mid-tree";
            }
            else
            {
                uint originRoot = HasDockedOriginProof(originRec)
                    ? originRec.RouteOriginProof.StartDockedOriginRootPartUId
                    : 0u;
                if (originRoot == 0u)
                    return null;
                for (int i = stopStartIndex; i < visits.Count; i++)
                {
                    RouteConnectionWindow w = visits[i].Window;
                    uint root = w.EndpointRootPartUId != 0u
                        ? w.EndpointRootPartUId
                        : (w.EndpointAtDock.HasValue ? w.EndpointAtDock.Value.RootPartUId : 0u);
                    if (root == 0u || root != originRoot)
                        return null;
                }
                originKind = "start-docked";
            }

            PerWindowManifests anchor = visits[stopStartIndex];
            Diag(logMode,
                $"RouteAnalysis rejected: every stop is at the origin vessel origin={originKind} " +
                $"stops={(visits.Count - stopStartIndex).ToString(CultureInfo.InvariantCulture)} " +
                $"source={anchor.Source?.RecordingId ?? "<none>"} window={anchor.Window.WindowId ?? "<none>"}");
            return new RouteAnalysisResult
            {
                Status = RouteAnalysisStatus.NoDeliveryManifest,
                SourceRecording = anchor.Source,
                ConnectionWindow = anchor.Window
            };
        }

        /// <summary>
        /// The ordered-list indices of the first and last dock of the visit holding
        /// <paramref name="index"/> (todo A7), grouped exactly as the untrimmed analysis
        /// groups: over the windows left after the empty claw grabs are dropped, with the
        /// transport's mining. A trim names a stop by one window id; this widens it to the
        /// whole stop. Falls back to <paramref name="index"/> itself when the manifests do
        /// not build (the analysis then refuses on its own).
        /// </summary>
        private static void ResolveVisitSpan(
            List<WindowOnRecording> ordered, RecordingTree tree, int index,
            out int firstIndex, out int lastIndex)
        {
            firstIndex = index;
            lastIndex = index;
            if (ordered == null || index < 0 || index >= ordered.Count || ordered.Count < 2)
                return;
            if (BuildWindowManifests(ordered, RouteAnalysisLogMode.Quiet, out List<PerWindowManifests> built) != null)
                return;
            if (DropEmptyGrappleWindows(ref built, RouteAnalysisLogMode.Quiet, out _, out _) != null)
                return;
            var windows = new List<RouteConnectionWindow>(built.Count);
            for (int i = 0; i < built.Count; i++)
                windows.Add(built[i].Window);
            List<RouteVisit> visits = RouteVisits.Group(
                windows, CollectVisitMining(tree, ordered), null, VisitBodyRadiusMeters);
            RouteConnectionWindow target = ordered[index].Window;
            for (int v = 0; v < visits.Count; v++)
            {
                bool holds = false;
                for (int m = 0; m < visits[v].Count && !holds; m++)
                    holds = ReferenceEquals(windows[visits[v].Members[m]], target);
                if (!holds)
                    continue;
                int first = IndexOfWindowObject(ordered, windows[visits[v].First]);
                int last = IndexOfWindowObject(ordered, windows[visits[v].Last]);
                if (first >= 0 && last >= first)
                {
                    firstIndex = first;
                    lastIndex = last;
                }
                return;
            }
        }

        private static int IndexOfWindowObject(List<WindowOnRecording> ordered, RouteConnectionWindow window)
        {
            for (int i = 0; i < ordered.Count; i++)
            {
                if (ReferenceEquals(ordered[i].Window, window))
                    return i;
            }
            return -1;
        }

        /// <summary>Every dock of <paramref name="visits"/>, in order (the physical windows
        /// the endpoint-proof gate reads).</summary>
        private static List<PerWindowManifests> VisitMembersOf(List<PerWindowManifests> visits)
        {
            var members = new List<PerWindowManifests>(visits.Count);
            for (int i = 0; i < visits.Count; i++)
            {
                if (visits[i].Members != null)
                    members.AddRange(visits[i].Members);
                else
                    members.Add(visits[i]);
            }
            return members;
        }

        /// <summary>
        /// The load side of a visit's net cargo (todo A7) from its member windows, for a
        /// reader that holds the windows but not the analysis' manifests (the Trim window's
        /// origin row). One window: that window's own load manifests, as before. Each output
        /// is null when it holds nothing. Pure over the windows; logs nothing.
        /// </summary>
        internal static void BuildVisitNetLoad(
            IList<RouteConnectionWindow> members,
            string recordingId,
            out Dictionary<string, double> load,
            out List<InventoryPayloadItem> inventoryLoad)
        {
            load = null;
            inventoryLoad = null;
            if (members == null || members.Count == 0)
                return;
            if (members.Count == 1)
            {
                load = BuildResourceLoadManifest(members[0], recordingId, RouteAnalysisLogMode.Quiet);
                inventoryLoad = BuildInventoryLoadManifest(members[0]);
            }
            else
            {
                var deliveries = new List<Dictionary<string, double>>(members.Count);
                var loads = new List<Dictionary<string, double>>(members.Count);
                var inventoryDeliveries = new List<List<InventoryPayloadItem>>(members.Count);
                var inventoryLoads = new List<List<InventoryPayloadItem>>(members.Count);
                for (int i = 0; i < members.Count; i++)
                {
                    deliveries.Add(BuildResourceDeliveryManifest(members[i], recordingId, RouteAnalysisLogMode.Quiet));
                    loads.Add(BuildResourceLoadManifest(members[i], recordingId, RouteAnalysisLogMode.Quiet));
                    inventoryDeliveries.Add(BuildInventoryDeliveryManifest(members[i]));
                    inventoryLoads.Add(BuildInventoryLoadManifest(members[i]));
                }
                RouteVisits.NetResources(deliveries, loads, out _, out load);
                RouteVisits.NetInventory(inventoryDeliveries, inventoryLoads, out _, out inventoryLoad);
            }
            if (load != null && load.Count == 0)
                load = null;
            if (inventoryLoad != null && inventoryLoad.Count == 0)
                inventoryLoad = null;
        }

        /// <summary>The visit's last dock (its undock starts a loop that begins there).</summary>
        private static RouteConnectionWindow VisitLastWindow(PerWindowManifests visit)
        {
            return visit.Members != null ? visit.Members[visit.Members.Count - 1].Window : visit.Window;
        }

        private static Recording VisitLastSource(PerWindowManifests visit)
        {
            return visit.Members != null ? visit.Members[visit.Members.Count - 1].Source : visit.Source;
        }

        private static List<RouteConnectionWindow> VisitWindows(PerWindowManifests visit)
        {
            if (visit.Members == null)
                return new List<RouteConnectionWindow> { visit.Window };
            var windows = new List<RouteConnectionWindow>(visit.Members.Count);
            for (int i = 0; i < visit.Members.Count; i++)
                windows.Add(visit.Members[i].Window);
            return windows;
        }

        private static List<Recording> VisitSources(PerWindowManifests visit)
        {
            if (visit.Members == null)
                return new List<Recording> { visit.Source };
            var sources = new List<Recording>(visit.Members.Count);
            for (int i = 0; i < visit.Members.Count; i++)
                sources.Add(visit.Members[i].Source);
            return sources;
        }

        private static string FormatVisitWindowIds(PerWindowManifests visit)
        {
            List<RouteConnectionWindow> windows = VisitWindows(visit);
            var ids = new List<string>(windows.Count);
            for (int i = 0; i < windows.Count; i++)
                ids.Add(windows[i].WindowId ?? "<none>");
            return string.Join(",", ids);
        }
    }
}
