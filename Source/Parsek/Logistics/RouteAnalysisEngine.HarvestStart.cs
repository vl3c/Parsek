using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek.Logistics
{
    /// <summary>
    /// The mining-site start (plan-route-loop-start-choice.md 2.4, Step C): a
    /// route whose loop starts at the first harvest window that put into the
    /// transport's tanks a resource the route delivers. Reads only the
    /// harvest windows (<see cref="RouteHarvestWindow"/>) of the transport's
    /// own line (<see cref="RouteHarvestAnalysis.CollectCarrierLineIds"/>), the
    /// connection windows and, for the optional D5 bridges, the run manifests
    /// of uncut chain pieces; it never needs a run manifest, so it works on an
    /// optimizer-cut tree whose pieces carry none, also across a dock or a boarding
    /// with another vessel of the same tree
    /// (<see cref="RouteHarvestAnalysis.ResolveTransportParent"/>).
    /// </summary>
    internal static partial class RouteAnalysisEngine
    {
        /// <summary>A harvest window paired with the recording it lives on.</summary>
        private struct HarvestOnRecording
        {
            public Recording Source;
            public RouteHarvestWindow Window;
        }

        /// <summary>The contributing-window closure of a mining-site start.</summary>
        internal sealed class HarvestStartClosure
        {
            /// <summary>The loop start T: the earliest contributing window's StartUT; NaN when none contributes.</summary>
            public double StartUT = double.NaN;
            /// <summary>The window at T (its open-time location is the origin display endpoint).</summary>
            public RouteHarvestWindow FirstWindow;
            /// <summary>Contributing windows, ordered by StartUT.</summary>
            public List<RouteHarvestWindow> Contributing = new List<RouteHarvestWindow>();
            /// <summary>The resource names the closure ended with (delivered names plus every converter input on the way).</summary>
            public HashSet<string> Needed = new HashSet<string>(StringComparer.Ordinal);
            /// <summary>Windows skipped because stock's free-inputs cheat was on.</summary>
            public int FreeInputsCheatSkipped;
            /// <summary>Windows skipped because they opened while docked inside a cargo window, kept or dropped.</summary>
            public int OpenedWhileDockedSkipped;
        }

        /// <summary>
        /// Computes the contributing-window closure (plan 2.4) over
        /// <paramref name="windows"/>: a window contributes when its plausible
        /// harvest gains a needed resource; each contributing window's consumed
        /// inputs become needed in turn, until nothing changes. ElectricCharge and
        /// IntakeAir are never needed (<see cref="ResourceTransferability.IsAlwaysIgnored"/>),
        /// so a fuel cell or a drill's power draw never pulls a window in. A
        /// window under the free-inputs cheat, an open or malformed one, one that
        /// opened at or after <paramref name="lastDockUT"/>, and one that opened
        /// while docked inside any of <paramref name="cargoWindows"/> are never
        /// candidates. The caller passes every cargo window of the flight, not
        /// only the stops still kept: a stop that drops out because T moved past
        /// it is still a dock, and what the tanks gained while docked there is a
        /// transfer, never mining, so T can only move later. It adds the docks
        /// whose undock was never recorded (<see cref="OpenDockStays"/>). Pure.
        /// </summary>
        internal static HarvestStartClosure ComputeHarvestStartClosure(
            IList<RouteHarvestWindow> windows,
            IEnumerable<string> deliveredNames,
            IList<RouteConnectionWindow> cargoWindows,
            double lastDockUT)
        {
            var closure = new HarvestStartClosure();
            if (deliveredNames != null)
            {
                foreach (string name in deliveredNames)
                {
                    if (!string.IsNullOrEmpty(name) && !ResourceTransferability.IsAlwaysIgnored(name))
                        closure.Needed.Add(name);
                }
            }

            var candidates = new List<RouteHarvestWindow>();
            if (windows != null)
            {
                for (int i = 0; i < windows.Count; i++)
                {
                    RouteHarvestWindow w = windows[i];
                    if (w == null || w.IsOpen || double.IsNaN(w.StartUT) || double.IsInfinity(w.StartUT)
                        || double.IsInfinity(w.EndUT) || w.EndUT < w.StartUT)
                        continue;
                    if (!(w.StartUT < lastDockUT))
                        continue;
                    if (w.FreeInputsCheat)
                    {
                        closure.FreeInputsCheatSkipped++;
                        continue;
                    }
                    if (OpensInsideConnectionWindow(w, cargoWindows))
                    {
                        closure.OpenedWhileDockedSkipped++;
                        continue;
                    }
                    candidates.Add(w);
                }
            }

            var contributing = new HashSet<RouteHarvestWindow>();
            bool changed = true;
            while (changed)
            {
                changed = false;
                for (int i = 0; i < candidates.Count; i++)
                {
                    RouteHarvestWindow w = candidates[i];
                    if (contributing.Contains(w) || !GainsNeededResource(w, closure.Needed))
                        continue;
                    contributing.Add(w);
                    changed = true;
                    AddConsumedInputs(w, closure.Needed);
                }
            }

            for (int i = 0; i < candidates.Count; i++)
            {
                if (contributing.Contains(candidates[i]))
                    closure.Contributing.Add(candidates[i]);
            }
            closure.Contributing.Sort((a, b) => a.StartUT.CompareTo(b.StartUT));
            if (closure.Contributing.Count > 0)
            {
                closure.FirstWindow = closure.Contributing[0];
                closure.StartUT = closure.FirstWindow.StartUT;
            }
            return closure;
        }

        private static bool OpensInsideConnectionWindow(
            RouteHarvestWindow w, IList<RouteConnectionWindow> connectionWindows)
        {
            if (connectionWindows == null)
                return false;
            for (int i = 0; i < connectionWindows.Count; i++)
            {
                RouteConnectionWindow c = connectionWindows[i];
                if (c != null && w.StartUT >= c.DockUT && w.StartUT < c.UndockUT)
                    return true;
            }
            return false;
        }

        /// <summary>
        /// The docked stays of the transport's line whose window has no undock (a stay
        /// another event split, see <see cref="CheckUnclosedWindows"/>), as windows closed at
        /// the undock the tree holds: the first one after which the transport's vessel is no
        /// longer docked to the other one (<see cref="ReadStayAfterUndock"/>), so a rover that
        /// leaves the ship or the depot neither ends the stay early nor stretches it. An undock
        /// whose parts were not recorded cannot be judged, so the stay then ends at the last
        /// such undock before the next completed dock; no undock on the line reads as docked to
        /// the end. Left out: a dock whose two vessels never parted
        /// (<see cref="CameFromOpenDock"/>: the payload is part of the ship) and a grabbed rock
        /// with no tanks, which is what the drill mines.
        /// </summary>
        private static List<RouteConnectionWindow> OpenDockStays(
            RecordingTree tree, HashSet<string> carrierLine, List<WindowOnRecording> ordered)
        {
            var stays = new List<RouteConnectionWindow>();
            var undocks = new List<BranchPoint>();
            for (int i = 0; tree.BranchPoints != null && i < tree.BranchPoints.Count; i++)
            {
                BranchPoint bp = tree.BranchPoints[i];
                if (IsUndock(bp)
                    && bp.ParentRecordingIds != null && carrierLine.Overlaps(bp.ParentRecordingIds))
                    undocks.Add(bp);
            }
            undocks.Sort((a, b) => a.UT.CompareTo(b.UT));
            foreach (string id in carrierLine)
            {
                if (!tree.Recordings.TryGetValue(id, out Recording rec) || rec?.RouteConnectionWindows == null)
                    continue;
                foreach (RouteConnectionWindow open in RouteWindowPairs.WindowsOf(tree.Recordings, rec, carrierLine))
                {
                    if (open == null || double.IsNaN(open.DockUT)
                        || RouteSplitStay.IsClosedOnPath(tree, carrierLine, rec, open))
                        continue;
                    RouteConnectionWindow later = ordered.Find(
                        w => w.Window.DockUT > open.DockUT && CameFromOpenDock(open, w.Window)).Window;
                    if (later == null
                        || (open.TransferKind == RouteConnectionKind.Grapple
                            && !RouteHarvestAnalysis.HasResourceStorage(open.DockEndpointResources)))
                        continue;
                    double end = double.PositiveInfinity;
                    double nextDockUT = double.PositiveInfinity;
                    StayAfterUndock state = StayAfterUndock.StillDocked;
                    for (int u = 0; u < undocks.Count && undocks[u].UT <= nextDockUT
                        && state != StayAfterUndock.Parted; u++)
                    {
                        double ut = undocks[u].UT;
                        if (!(ut > open.DockUT))
                            continue;
                        state = ReadStayAfterUndock(open, later.TransportPartPersistentIds,
                            PartsOfLineAfter(tree, carrierLine, undocks[u]));
                        if (state == StayAfterUndock.StillDocked)
                        {
                            end = nextDockUT = double.PositiveInfinity;
                            continue;
                        }
                        if (double.IsPositiveInfinity(end))
                        {
                            for (int w = ordered.Count - 1; w >= 0 && ordered[w].Window.DockUT >= ut; w--)
                                nextDockUT = ordered[w].Window.DockUT;
                        }
                        end = ut;
                    }
                    stays.Add(new RouteConnectionWindow { WindowId = open.WindowId, DockUT = open.DockUT, UndockUT = end });
                }
            }
            return stays;
        }

        /// <summary>
        /// True for a docking-port undock in either stored form: an Undock branch point (the
        /// flown ship), or a joint break with the split cause UNDOCK (a ship in the background,
        /// <c>BackgroundRecorder.HandleBackgroundVesselSplit</c>, or a port built attached). Pure.
        /// </summary>
        internal static bool IsUndock(BranchPoint bp)
            => bp != null && (bp.Type == BranchPointType.Undock
                || (bp.Type == BranchPointType.JointBreak
                    && string.Equals(bp.SplitCause, "UNDOCK", StringComparison.Ordinal)));

        /// <summary>What an undock on the transport's line did to an open dock (<see cref="ReadStayAfterUndock"/>).</summary>
        internal enum StayAfterUndock
        {
            Unknown = 0,
            StillDocked = 1,
            Parted = 2,
        }

        /// <summary>
        /// Whether the two vessels of the open dock <paramref name="open"/> are apart after an
        /// undock, read from <paramref name="lineParts"/>, the part ids of the transport's
        /// vessel after it. Parts of one of the two only: they parted (the other side is on the
        /// vessel that left). Parts of both: something else left the stack, unless the later
        /// dock's transport (<paramref name="laterCarrier"/>) still holds every one of those
        /// parts, which is a ship that left with a piece of the other vessel. A missing part
        /// list, or one that names neither vessel, reads unknown. Pure.
        /// </summary>
        internal static StayAfterUndock ReadStayAfterUndock(
            RouteConnectionWindow open, List<uint> laterCarrier, List<uint> lineParts)
        {
            List<uint> ship = open?.TransportPartPersistentIds;
            List<uint> far = open?.EndpointPartPersistentIds;
            if (ship == null || ship.Count == 0 || far == null || far.Count == 0
                || lineParts == null || lineParts.Count == 0)
                return StayAfterUndock.Unknown;
            var parts = new HashSet<uint>(lineParts);
            bool holdsShip = parts.Overlaps(ship);
            bool holdsFar = parts.Overlaps(far);
            if (!holdsShip && !holdsFar)
                return StayAfterUndock.Unknown;
            return holdsShip && holdsFar && (laterCarrier == null || !parts.IsSubsetOf(laterCarrier))
                ? StayAfterUndock.StillDocked
                : StayAfterUndock.Parted;
        }

        // The parts of the transport's vessel right after an undock: the start scope of the
        // child on its line, else that child's start snapshot (a background child carries no run
        // manifest). Null when no child is on the line.
        private static List<uint> PartsOfLineAfter(RecordingTree tree, HashSet<string> carrierLine, BranchPoint undock)
        {
            for (int i = 0; undock.ChildRecordingIds != null && i < undock.ChildRecordingIds.Count; i++)
            {
                string id = undock.ChildRecordingIds[i];
                if (id == null || !carrierLine.Contains(id)
                    || !tree.Recordings.TryGetValue(id, out Recording child) || child == null)
                    continue;
                List<uint> scope = child.RouteRunManifest?.TransportPartPersistentIds;
                return scope != null && scope.Count > 0
                    ? scope
                    : VesselSnapshotOps.CollectPartPersistentIds(child.GhostVisualSnapshot);
            }
            return null;
        }

        private static bool GainsNeededResource(RouteHarvestWindow w, HashSet<string> needed)
        {
            foreach (KeyValuePair<string, double> kvp in RouteHarvestCapture.ComputeWindowPlausibleHarvest(w))
            {
                if (kvp.Value > RouteHarvestAnalysis.GainEpsilon && needed.Contains(kvp.Key))
                    return true;
            }
            return false;
        }

        // A converter's inputs: every resource the window ended with less of.
        private static void AddConsumedInputs(RouteHarvestWindow w, HashSet<string> needed)
        {
            if (w.StartTransportResources == null)
                return;
            foreach (KeyValuePair<string, ResourceAmount> kvp in w.StartTransportResources)
            {
                if (ResourceTransferability.IsAlwaysIgnored(kvp.Key))
                    continue;
                double end = 0.0;
                if (w.EndTransportResources != null
                    && w.EndTransportResources.TryGetValue(kvp.Key, out ResourceAmount endRa))
                    end = endRa.amount;
                if (end - kvp.Value.amount < -RouteHarvestAnalysis.GainEpsilon)
                    needed.Add(kvp.Key);
            }
        }

        /// <summary>
        /// Harvest start (plan 2.4): the loop starts at T, the first contributing
        /// harvest window's open. Connection windows that docked before T do not
        /// happen in the loop; the route is a harvest-origin route whose cargo is
        /// what was mined at or after T plus what later stops loaded, through the
        /// provenance clamp (plan 2.3) with that harvest as the origin pool.
        /// </summary>
        private static RouteAnalysisResult AnalyzeHarvestStart(
            List<WindowOnRecording> ordered,
            RecordingTree tree,
            HashSet<string> sourcePathIds,
            RouteTrimChoice trim,
            RouteAnalysisLogMode logMode)
        {
            if (tree == null)
                return RefuseTrim(RouteAnalysisStatus.MidRecordingStartTrimUnsupported,
                    TrimRefusal.NoTree, tree, trim, default, logMode);

            RouteAnalysisResult reject = BuildWindowManifests(ordered, logMode, out List<PerWindowManifests> built);
            if (reject != null)
                return StampTrim(reject, trim);
            reject = DropEmptyGrappleWindows(ref built, logMode, out _, out _);
            if (reject != null)
                return StampTrim(reject, trim);

            HashSet<string> carrierLine = CarrierLineOf(tree, built, logMode);
            List<HarvestOnRecording> harvests = CollectHarvestWindows(tree, carrierLine);
            List<RouteConnectionWindow> cargoWindows = ConnectionWindowsOf(built);
            AddLostMining(harvests, tree, carrierLine, cargoWindows, logMode);
            List<RouteConnectionWindow> openStays = OpenDockStays(tree, carrierLine, ordered);
            cargoWindows.AddRange(openStays);
            List<RouteConnectionWindow> startStays = StartDockedStays(
                tree, carrierLine,
                built.Count > 0 ? built[built.Count - 1].Window?.TransportPartPersistentIds : null);
            cargoWindows.AddRange(startStays);
            // Stops are visits (todo A7); mining between two docks at one vessel already
            // splits them, so a start at T never falls inside a visit.
            List<PerWindowManifests> visitList = MergeVisits(
                built, GroupVisits(built, CollectVisitMining(tree, ordered), logMode), logMode);
            var harvestWindows = new List<RouteHarvestWindow>(harvests.Count);
            for (int i = 0; i < harvests.Count; i++)
                harvestWindows.Add(harvests[i].Window);

            // T can only move later as earlier windows drop out (the docked filter
            // reads every cargo window, so a dropped stop never re-admits a window
            // opened while docked there), so the loop ends.
            HarvestStartClosure closure = null;
            List<PerWindowManifests> kept = visitList;
            for (int round = 0; round < 8; round++)
            {
                if (kept.Count == 0)
                    break;
                closure = ComputeHarvestStartClosure(harvestWindows, DeliveredNames(kept),
                    cargoWindows, kept[kept.Count - 1].Window.DockUT);
                if (closure.Contributing.Count == 0)
                    break;
                List<PerWindowManifests> after = WindowsDockingAtOrAfter(kept, closure.StartUT);
                if (after.Count == kept.Count)
                    break;
                kept = after;
            }

            if (closure == null || closure.Contributing.Count == 0)
                return RefuseTrim(RouteAnalysisStatus.NoDeliveryManifest,
                    TrimRefusal.NoContributingHarvest, tree, trim, default, logMode);
            if (kept.Count == 0)
                return RefuseTrim(RouteAnalysisStatus.NoDeliveryManifest,
                    TrimRefusal.NoLaterWindow, tree, trim, default, logMode);

            reject = CheckEndpointProof(VisitMembersOf(kept), logMode);
            if (reject != null)
                return StampTrim(reject, trim);
            List<PerWindowManifests> keptVisits = kept;
            kept = DropEmptyVisits(keptVisits, 0, logMode);
            reject = CheckWindowDirections(keptVisits, midTreeDockedOrigin: false, logMode);
            if (reject != null)
                return StampTrim(reject, trim);

            double startUT = closure.StartUT;
            reject = CheckUnclosedWindows(tree, sourcePathIds, ordered, startUT, logMode);
            if (reject != null)
                return StampTrim(reject, trim);
            List<Dictionary<string, double>> rawBefore = HarvestBeforeEachStop(
                tree, harvests, carrierLine, kept, cargoWindows, startUT, plausible: false, out int bridges,
                out List<Dictionary<string, double>> rawConverted);
            List<Dictionary<string, double>> plausibleBefore = HarvestBeforeEachStop(
                tree, harvests, carrierLine, kept, cargoWindows, startUT, plausible: true, out _,
                out List<Dictionary<string, double>> plausibleConverted);

            RouteProvenanceClampResult rawClamp = RouteProvenanceClamp.Apply(
                null, null, ClampStops(kept, rawBefore, rawConverted));
            RouteProvenanceClampResult clamp = RouteProvenanceClamp.Apply(
                null, null, ClampStops(kept, plausibleBefore, plausibleConverted));

            // A mining-site start has no depot to charge (owner ruling 2026-12-19,
            // "Charge the converted input"): a converter that used cargo neither mined
            // after the start nor loaded at a stop would make route cargo from nothing
            // every run. Judged on the witnessed figures, as the untrimmed harvest
            // origin is, so a drill's catch-up burst does not refuse the route.
            if (rawClamp.UncoveredConverted.Count > 0)
            {
                LogTrimVerdict(logMode, tree, trim, null,
                    $"refused harvestStart converted input not mined " +
                    $"window={closure.FirstWindow.WindowId ?? "<none>"} " +
                    $"uncoveredConverted=[{FormatAmounts(rawClamp.UncoveredConverted)}]");
                return RefuseTrim(RouteAnalysisStatus.NoDeliveryManifest,
                    TrimRefusal.ConvertedInputNotMined, tree, trim, default, logMode);
            }

            var stops = new List<RouteAnalysisStop>(kept.Count);
            int droppedStops = 0;
            bool anyDelivery = false;
            for (int i = 0; i < kept.Count; i++)
            {
                PerWindowManifests b = kept[i];
                Dictionary<string, double> delivery = clamp.Deliveries[i];
                List<InventoryPayloadItem> inventory = clamp.InventoryDeliveries[i];
                bool hasDelivery = delivery != null || inventory != null;
                bool hasLoad = (b.LoadResources != null && b.LoadResources.Count > 0)
                    || (b.LoadInventory != null && b.LoadInventory.Count > 0);
                if (!hasDelivery && !hasLoad)
                {
                    droppedStops++;
                    continue;
                }
                anyDelivery |= hasDelivery;
                stops.Add(new RouteAnalysisStop
                {
                    ConnectionWindow = b.Window,
                    ResourceDeliveryManifest = delivery,
                    InventoryDeliveryManifest = inventory,
                    ResourceLoadManifest = hasLoad && b.LoadResources != null && b.LoadResources.Count > 0
                        ? b.LoadResources
                        : null,
                    InventoryLoadManifest = hasLoad && b.LoadInventory != null && b.LoadInventory.Count > 0
                        ? b.LoadInventory
                        : null,
                    EndpointAtDock = b.Window.EndpointAtDock.Value,
                    DockUT = b.Window.DockUT,
                    SourceRecording = b.Source,
                    MemberWindows = VisitWindows(b),
                    MemberSources = VisitSources(b)
                });
            }

            if (!anyDelivery)
                return RefuseTrim(RouteAnalysisStatus.NoDeliveryManifest,
                    TrimRefusal.NoDeliveryAfterClamp, tree, trim, default, logMode);
            string endRefusal = CheckLoopEnd(stops, ordered, trim, out string derivedEnd);
            if (endRefusal != null)
                return RefuseTrim(RouteAnalysisStatus.NoDeliveryManifest, endRefusal, tree, trim,
                    ordered[ordered.Count - 1], logMode);

            Dictionary<string, double> harvested = SumPools(rawBefore);
            Dictionary<string, double> plausibleHarvest = SumPools(plausibleBefore);
            List<HarvestCapEntry> caps = ComputeDeliveryCaps(rawClamp, clamp, closure.Contributing);

            RouteAnalysisStop anchor = stops[0];
            LogTrimVerdict(logMode, tree, trim, null,
                $"eligible harvestStart window={closure.FirstWindow.WindowId ?? "<none>"} " +
                $"spanStartUT={startUT.ToString("R", CultureInfo.InvariantCulture)} " +
                $"body={closure.FirstWindow.BodyName ?? "<none>"} " +
                $"contributing={closure.Contributing.Count.ToString(CultureInfo.InvariantCulture)} " +
                $"needed=[{FormatNames(closure.Needed)}] " +
                $"cheatSkipped={closure.FreeInputsCheatSkipped.ToString(CultureInfo.InvariantCulture)} " +
                $"dockedSkipped={closure.OpenedWhileDockedSkipped.ToString(CultureInfo.InvariantCulture)} " +
                $"openStays={openStays.Count.ToString(CultureInfo.InvariantCulture)} " +
                $"bridges={bridges.ToString(CultureInfo.InvariantCulture)} " +
                $"carrierLine={carrierLine.Count.ToString(CultureInfo.InvariantCulture)} " +
                $"windowsBeforeStart={(visitList.Count - keptVisits.Count).ToString(CultureInfo.InvariantCulture)} " +
                $"stops={stops.Count.ToString(CultureInfo.InvariantCulture)} " +
                $"droppedStops={droppedStops.ToString(CultureInfo.InvariantCulture)} " +
                $"clampReduced={clamp.ReducedEntries.ToString(CultureInfo.InvariantCulture)} " +
                $"clampDropped={clamp.DroppedEntries.ToString(CultureInfo.InvariantCulture)} " +
                $"harvest=[{FormatAmounts(plausibleHarvest)}] " +
                $"caps={caps.Count.ToString(CultureInfo.InvariantCulture)} " +
                $"startStays={startStays.Count.ToString(CultureInfo.InvariantCulture)}");

            return new RouteAnalysisResult
            {
                Status = RouteAnalysisStatus.Eligible,
                SourceRecording = anchor.SourceRecording,
                ConnectionWindow = anchor.ConnectionWindow,
                ResourceDeliveryManifest = anchor.ResourceDeliveryManifest,
                InventoryDeliveryManifest = anchor.InventoryDeliveryManifest,
                ResourceLoadManifest = anchor.ResourceLoadManifest,
                InventoryLoadManifest = anchor.InventoryLoadManifest,
                Stops = stops,
                IsHarvestOrigin = true,
                FirstHarvestWindow = closure.FirstWindow,
                HarvestedManifest = harvested,
                PlausibleHarvestedManifest = plausibleHarvest,
                ConvertedInputManifest = SumPools(plausibleConverted),
                HarvestCaps = caps,
                HarvestStartUT = startUT,
                StartKind = RouteStartKind.Harvest,
                StartWindowId = null,
                EndWindowId = derivedEnd ?? (string.IsNullOrEmpty(trim.EndWindowId) ? null : trim.EndWindowId),
                EndWindowDerived = derivedEnd != null
            };
        }

        /// <summary>
        /// The transport's own line for a trimmed route's harvest term: walked
        /// back from the last cargo window's recording with that window's
        /// transport part scope (<see cref="RouteHarvestAnalysis.CollectCarrierLineIds"/>),
        /// the same walk the untrimmed harvest check takes. A separated stage, a
        /// depot's own leg and another miner are not on it, so their mining never
        /// fills the transport's pool (plan R2: only what the transport itself
        /// mined or refined after the start counts). Logged once per analysis.
        /// </summary>
        private static HashSet<string> CarrierLineOf(
            RecordingTree tree, List<PerWindowManifests> built, RouteAnalysisLogMode logMode)
        {
            if (built == null || built.Count == 0)
                return new HashSet<string>(StringComparer.Ordinal);
            PerWindowManifests last = built[built.Count - 1];
            HashSet<string> line = RouteHarvestAnalysis.CollectCarrierLineIds(
                tree, last.Source, RouteHarvestAnalysis.ToScopeSet(last.Window?.TransportPartPersistentIds),
                out string stopReason);
            var ids = new List<string>(line);
            ids.Sort(StringComparer.Ordinal);
            string message =
                $"RouteAnalysis trim carrier line tree={tree?.Id ?? "<none>"} " +
                $"from={last.Source?.RecordingId ?? "<none>"} window={last.Window?.WindowId ?? "<none>"} " +
                $"legs={line.Count.ToString(CultureInfo.InvariantCulture)} [{string.Join(",", ids)}] " +
                $"stop={stopReason ?? "first-leg"}";
            if (logMode == RouteAnalysisLogMode.Diagnostic)
                ParsekLog.Verbose("Route", message);
            else
                ParsekLog.VerboseRateLimited("Route", "trim-carrier-line|" + (tree?.Id ?? "<none>"), message);
            return line;
        }

        private static List<HarvestOnRecording> CollectHarvestWindows(
            RecordingTree tree, HashSet<string> carrierLine)
        {
            var result = new List<HarvestOnRecording>();
            if (tree?.Recordings == null || carrierLine == null)
                return result;
            var ids = new List<string>(carrierLine);
            ids.Sort(StringComparer.Ordinal);
            for (int i = 0; i < ids.Count; i++)
            {
                if (!tree.Recordings.TryGetValue(ids[i], out Recording rec) || rec?.RouteHarvestWindows == null)
                    continue;
                for (int w = 0; w < rec.RouteHarvestWindows.Count; w++)
                {
                    if (rec.RouteHarvestWindows[w] != null)
                        result.Add(new HarvestOnRecording { Source = rec, Window = rec.RouteHarvestWindows[w] });
                }
            }
            return result;
        }

        // The mining of a flight that lost its record, read back from the flight itself
        // (LostMiningRecord). Only a mining start reads it.
        private static void AddLostMining(List<HarvestOnRecording> harvests, RecordingTree tree,
            HashSet<string> carrierLine, List<RouteConnectionWindow> cargoWindows, RouteAnalysisLogMode logMode)
        {
            List<LostMiningRecord.Rebuilt> rebuilt = LostMiningRecord.Rebuild(tree, carrierLine, cargoWindows);
            for (int i = 0; i < rebuilt.Count; i++)
            {
                harvests.Add(new HarvestOnRecording { Source = rebuilt[i].Source, Window = rebuilt[i].Window });
                RouteHarvestWindow w = rebuilt[i].Window;
                string message = $"RouteAnalysis mining record lost, rebuilt from the flight: tree={tree.Id ?? "<none>"} " +
                    $"rec={rebuilt[i].Source.RecordingId} window={w.WindowId} " +
                    $"startUT={w.StartUT.ToString("R", CultureInfo.InvariantCulture)} " +
                    $"endUT={w.EndUT.ToString("R", CultureInfo.InvariantCulture)} body={w.BodyName ?? "<none>"} " +
                    $"made=[{FormatAmounts(RouteHarvestCapture.ComputeWindowHarvestedManifest(w))}]";
                if (logMode == RouteAnalysisLogMode.Diagnostic)
                    ParsekLog.Info("Route", message);
                else
                    ParsekLog.VerboseRateLimited("Route", "lost-mining|" + w.WindowId, message);
            }
        }

        /// <summary>
        /// When the transport that made <paramref name="lastDock"/> first mined, for a flight
        /// that lost its mining record (<see cref="LostMiningRecord"/>); positive infinity when
        /// the flight does not show it. Pure.
        /// </summary>
        internal static double FirstLostMiningUT(RecordingTree tree, Recording lastSource,
            RouteConnectionWindow lastDock, IEnumerable<RouteConnectionWindow> cargoWindows)
        {
            if (tree == null || lastSource == null)
                return double.PositiveInfinity;
            HashSet<string> line = RouteHarvestAnalysis.CollectCarrierLineIds(tree, lastSource,
                RouteHarvestAnalysis.ToScopeSet(lastDock?.TransportPartPersistentIds), out _);
            double first = double.PositiveInfinity;
            List<LostMiningRecord.Rebuilt> rebuilt = LostMiningRecord.Rebuild(tree, line, cargoWindows);
            for (int i = 0; i < rebuilt.Count; i++)
                first = Math.Min(first, rebuilt[i].Window.StartUT);
            return first;
        }

        private static HashSet<string> DeliveredNames(List<PerWindowManifests> windows)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < windows.Count; i++)
            {
                if (windows[i].Resources == null)
                    continue;
                foreach (string name in windows[i].Resources.Keys)
                    names.Add(name);
            }
            return names;
        }

        private static List<RouteConnectionWindow> ConnectionWindowsOf(List<PerWindowManifests> windows)
        {
            var list = new List<RouteConnectionWindow>(windows.Count);
            for (int i = 0; i < windows.Count; i++)
                list.Add(windows[i].Window);
            return list;
        }

        private static List<PerWindowManifests> WindowsDockingAtOrAfter(List<PerWindowManifests> windows, double ut)
        {
            var list = new List<PerWindowManifests>(windows.Count);
            for (int i = 0; i < windows.Count; i++)
            {
                if (windows[i].Window.DockUT >= ut)
                    list.Add(windows[i]);
            }
            return list;
        }

        /// <summary>
        /// Per kept stop, the harvest gained since the previous stop: every
        /// window of the carrier line (<paramref name="harvests"/>; not under the
        /// cheat, not opened while docked inside any of <paramref name="cargoWindows"/>,
        /// kept or dropped) whose StartUT is at or after <paramref name="startUT"/>,
        /// in (previous dock, this dock], plus the D5 bridged boundary gains on
        /// <paramref name="carrierLine"/> whose boundary lies there and the gains between two
        /// windows of one recording (<see cref="AddResumedGains"/>), neither while docked.
        /// <para>In <paramref name="convertedBefore"/>
        /// the input the same windows and bridges turned into route cargo
        /// (<see cref="RouteHarvestCapture.ComputeWindowConvertedInputs"/>, scaled by the
        /// plausible share when <paramref name="plausible"/>), per stop, null where none.</para>
        /// </summary>
        private static List<Dictionary<string, double>> HarvestBeforeEachStop(
            RecordingTree tree,
            List<HarvestOnRecording> harvests,
            HashSet<string> carrierLine,
            List<PerWindowManifests> kept,
            List<RouteConnectionWindow> cargoWindows,
            double startUT,
            bool plausible,
            out int bridgeCount,
            out List<Dictionary<string, double>> convertedBefore)
        {
            var pools = new List<Dictionary<string, double>>(kept.Count);
            convertedBefore = new List<Dictionary<string, double>>(kept.Count);
            for (int i = 0; i < kept.Count; i++)
            {
                pools.Add(new Dictionary<string, double>(StringComparer.Ordinal));
                convertedBefore.Add(new Dictionary<string, double>(StringComparer.Ordinal));
            }

            for (int h = 0; h < harvests.Count; h++)
            {
                RouteHarvestWindow w = harvests[h].Window;
                if (w.IsOpen || double.IsNaN(w.StartUT) || w.StartUT < startUT || w.FreeInputsCheat
                    || OpensInsideConnectionWindow(w, cargoWindows))
                    continue;
                int stop = StopIndexFor(kept, w.StartUT);
                if (stop < 0)
                    continue;
                Dictionary<string, double> gain = plausible
                    ? RouteHarvestCapture.ComputeWindowPlausibleHarvest(w)
                    : RouteHarvestCapture.ComputeWindowHarvestedManifest(w);
                AddAll(pools[stop], gain);
                AddAll(convertedBefore[stop], RouteHarvestCapture.ComputeWindowConvertedInputs(w, plausible));
            }

            bridgeCount = 0;
            List<RouteHarvestAnalysis.BridgedHarvestGain> bridges =
                RouteHarvestAnalysis.CollectBridgedHarvestGains(tree, carrierLine, startUT);
            AddResumedGains(bridges, harvests, startUT);
            for (int i = 0; i < bridges.Count; i++)
            {
                if (TouchesConnectionWindow(bridges[i], cargoWindows))
                    continue;
                int stop = StopIndexFor(kept, bridges[i].BoundaryUT);
                if (stop < 0)
                    continue;
                bridgeCount++;
                AddAll(pools[stop], plausible ? bridges[i].Plausible : bridges[i].Witnessed);
                AddAll(convertedBefore[stop], plausible ? bridges[i].PlausibleConverted : bridges[i].Converted);
            }

            for (int i = 0; i < pools.Count; i++)
            {
                if (pools[i].Count == 0)
                    pools[i] = null;
                if (convertedBefore[i].Count == 0)
                    convertedBefore[i] = null;
            }
            return pools;
        }

        // What the converters made inside one recording between two of its windows, while the
        // player flew another ship near by or went back to a save (CollectResumedWindowGains).
        private static void AddResumedGains(
            List<RouteHarvestAnalysis.BridgedHarvestGain> gains, List<HarvestOnRecording> harvests, double startUT)
        {
            var byRecording = new Dictionary<Recording, List<RouteHarvestWindow>>();
            for (int h = 0; h < harvests.Count; h++)
            {
                if (!byRecording.TryGetValue(harvests[h].Source, out List<RouteHarvestWindow> own))
                    byRecording[harvests[h].Source] = own = new List<RouteHarvestWindow>();
                own.Add(harvests[h].Window);
            }
            foreach (List<RouteHarvestWindow> own in byRecording.Values)
                gains.AddRange(RouteHarvestAnalysis.CollectResumedWindowGains(own, startUT, double.PositiveInfinity));
        }

        // A gain while docked came through the port for all the recordings show, like the gain of
        // a window opened while docked (OpensInsideConnectionWindow): the stop's load counts it.
        private static bool TouchesConnectionWindow(
            RouteHarvestAnalysis.BridgedHarvestGain gain, IList<RouteConnectionWindow> connectionWindows)
        {
            for (int i = 0; connectionWindows != null && i < connectionWindows.Count; i++)
            {
                RouteConnectionWindow c = connectionWindows[i];
                if (c != null && gain.BoundaryUT >= c.DockUT && gain.GapStartUT < c.UndockUT)
                    return true;
            }
            return false;
        }

        // The first kept stop whose dock is at or after ut; -1 past the last dock.
        private static int StopIndexFor(List<PerWindowManifests> kept, double ut)
        {
            for (int i = 0; i < kept.Count; i++)
            {
                if (ut <= kept[i].Window.DockUT)
                    return i;
            }
            return -1;
        }

        private static List<RouteProvenanceClampStop> ClampStops(
            List<PerWindowManifests> kept,
            List<Dictionary<string, double>> harvestBefore,
            List<Dictionary<string, double>> convertedBefore)
        {
            var stops = new List<RouteProvenanceClampStop>(kept.Count);
            for (int i = 0; i < kept.Count; i++)
            {
                stops.Add(new RouteProvenanceClampStop
                {
                    Delivery = kept[i].Resources,
                    InventoryDelivery = kept[i].Inventory,
                    Load = kept[i].LoadResources,
                    InventoryLoad = kept[i].LoadInventory,
                    HarvestBefore = harvestBefore[i],
                    ConvertedBefore = convertedBefore != null ? convertedBefore[i] : null
                });
            }
            return stops;
        }

        /// <summary>
        /// The plausibility caps of a harvest start: per resource, the delivery
        /// the witnessed harvest would have allowed against the one the plausible
        /// harvest allows, reported when the gap exceeds the contributing windows'
        /// edge slack.
        /// </summary>
        private static List<HarvestCapEntry> ComputeDeliveryCaps(
            RouteProvenanceClampResult raw,
            RouteProvenanceClampResult plausible,
            List<RouteHarvestWindow> contributing)
        {
            Dictionary<string, double> rawTotals = SumPools(raw.Deliveries);
            Dictionary<string, double> keptTotals = SumPools(plausible.Deliveries);
            var slack = new Dictionary<string, double>(StringComparer.Ordinal);
            for (int i = 0; i < contributing.Count; i++)
                AddAll(slack, RouteHarvestCapture.ComputeWindowEdgeSlack(contributing[i]));

            var caps = new List<HarvestCapEntry>();
            if (rawTotals == null)
                return caps;
            var names = new List<string>(rawTotals.Keys);
            names.Sort(StringComparer.Ordinal);
            for (int i = 0; i < names.Count; i++)
            {
                double before = rawTotals[names[i]];
                double after = 0.0;
                keptTotals?.TryGetValue(names[i], out after);
                slack.TryGetValue(names[i], out double edge);
                if (before - after > RouteHarvestAnalysis.GainEpsilon + edge)
                    caps.Add(new HarvestCapEntry { Resource = names[i], Recorded = before, Cap = after });
            }
            return caps;
        }

        private static Dictionary<string, double> SumPools(List<Dictionary<string, double>> pools)
        {
            var total = new Dictionary<string, double>(StringComparer.Ordinal);
            if (pools != null)
            {
                for (int i = 0; i < pools.Count; i++)
                    AddAll(total, pools[i]);
            }
            return total;
        }

        private static void AddAll(Dictionary<string, double> into, Dictionary<string, double> from)
        {
            if (from == null)
                return;
            foreach (KeyValuePair<string, double> kvp in from)
            {
                into.TryGetValue(kvp.Key, out double have);
                into[kvp.Key] = have + kvp.Value;
            }
        }

        private static string FormatNames(HashSet<string> names)
        {
            var list = new List<string>(names);
            list.Sort(StringComparer.Ordinal);
            return string.Join(",", list);
        }
    }
}
