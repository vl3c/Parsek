using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek.Logistics
{
    /// <summary>
    /// The trimmed analysis (plan-route-loop-start-choice.md 2.2 and 2.3): a
    /// route whose loop starts somewhere other than its automatic origin. Only
    /// reached through <see cref="AnalyzeTree"/> with a non-Default
    /// <see cref="RouteTrimChoice"/>; every untrimmed analysis keeps its own path.
    /// </summary>
    internal static partial class RouteAnalysisEngine
    {
        /// <summary>Refusal tokens of a trimmed analysis (<see cref="RouteAnalysisResult.TrimRefusalReason"/>).</summary>
        internal static class TrimRefusal
        {
            internal const string NoContributingHarvest = "no-contributing-harvest";
            internal const string UnknownStartKind = "unknown-start-kind";
            internal const string NoTree = "no-tree";
            internal const string StartWindowNotFound = "start-window-not-found";
            internal const string StartWindowNotDockingPort = "start-window-not-docking-port";
            internal const string StartWindowMalformed = "start-window-malformed";
            internal const string NoLaterWindow = "no-later-window";
            internal const string StartOverlapsNextDock = "start-overlaps-next-dock";
            internal const string StartWindowNoLoad = "start-window-no-load";
            internal const string StartIsDefaultOrigin = "start-is-default-origin";
            internal const string NoDeliveryAfterClamp = "no-delivery-after-clamp";
            internal const string EveryStopIsOrigin = "every-stop-is-origin";
            internal const string EndWindowNotFound = "end-window-not-found";
            internal const string EndNotAfterStart = "end-not-after-start";
            internal const string EndStopDeliversNothing = "end-stop-delivers-nothing";
            internal const string ConvertedInputNotMined = "converted-input-not-mined";
            internal const string UntrackedGainInFlight = "untracked-gain-in-flight";

            /// <summary>True for a refusal that is about the start itself, whatever the end.</summary>
            internal static bool IsAboutStart(string refusal)
            {
                switch (refusal)
                {
                    case StartWindowNoLoad:
                    case StartWindowNotDockingPort:
                    case StartWindowMalformed:
                    case StartIsDefaultOrigin:
                    case StartOverlapsNextDock:
                        return true;
                    default:
                        return false;
                }
            }
        }

        private static RouteAnalysisResult AnalyzeTrimmed(
            List<WindowOnRecording> ordered,
            Recording originRec,
            RecordingTree tree,
            HashSet<string> sourcePathIds,
            RouteTrimChoice trim,
            RouteAnalysisLogMode logMode)
        {
            RouteStartKind kind = RouteTrimChoice.StartKindOf(trim);
            if (kind != RouteStartKind.Stop && kind != RouteStartKind.Default
                && kind != RouteStartKind.Harvest)
                return RefuseTrim(RouteAnalysisStatus.MidRecordingStartTrimUnsupported,
                    TrimRefusal.UnknownStartKind, tree, trim, default, logMode);

            string endWindowId = trim.EndWindowId;
            int droppedAfterEnd = 0;
            List<WindowOnRecording> flight = ordered;
            if (!string.IsNullOrEmpty(endWindowId))
            {
                int endIndex = IndexOfWindow(ordered, endWindowId);
                if (endIndex < 0)
                    return RefuseTrim(RouteAnalysisStatus.MidRecordingStartTrimUnsupported,
                        TrimRefusal.EndWindowNotFound, tree, trim, default, logMode);
                // The end is a stop, and a stop is a visit (todo A7): every dock of the
                // end window's visit stays in the loop.
                ResolveVisitSpan(ordered, tree, endIndex, out _, out int endLast);
                if (kind == RouteStartKind.Stop)
                {
                    int startIndex = IndexOfWindow(ordered, trim.Start.WindowId);
                    if (startIndex >= 0)
                    {
                        ResolveVisitSpan(ordered, tree, startIndex, out _, out int startLast);
                        if (endLast <= startLast)
                            return RefuseTrim(RouteAnalysisStatus.MidRecordingStartTrimUnsupported,
                                TrimRefusal.EndNotAfterStart, tree, trim, ordered[endIndex], logMode);
                    }
                }
                // The loop ends at the end window's stop: later windows do not
                // happen in it, exactly as if the flight had stopped there.
                droppedAfterEnd = ordered.Count - 1 - endLast;
                ordered = ordered.GetRange(0, endLast + 1);
            }

            RouteAnalysisResult result;
            if (kind == RouteStartKind.Stop)
                result = AnalyzeStopStart(ordered, originRec, tree, sourcePathIds, trim, logMode);
            else if (kind == RouteStartKind.Harvest)
                result = AnalyzeHarvestStart(ordered, tree, sourcePathIds, trim, logMode);
            else
                result = AnalyzeDefaultStartWithEnd(ordered, originRec, tree, sourcePathIds, trim,
                    droppedAfterEnd, flight, logMode);

            // The clamp dropped the flight's last stops: the loop ends at an
            // earlier stop, and the route names it. The analysis is re-run with
            // that end asked for, so the stored choice rebuilds this very route.
            if (result.IsEligible && result.EndWindowDerived && string.IsNullOrEmpty(endWindowId))
            {
                var settled = new RouteTrimChoice { Start = trim.Start, EndWindowId = result.EndWindowId };
                LogTrimVerdict(logMode, tree, trim, "end-derived",
                    $"loop end derived endWindow={result.EndWindowId} " +
                    "(the clamp left nothing to deliver or load at the stops after it)");
                RouteAnalysisResult rerun = AnalyzeTrimmed(ordered, originRec, tree, sourcePathIds, settled, logMode);
                if (rerun.IsEligible)
                    rerun.EndWindowDerived = true;
                return rerun;
            }
            return result;
        }

        // Default start with an end window: the untrimmed analysis over the
        // windows up to the end, which must end at a stop that delivers.
        private static RouteAnalysisResult AnalyzeDefaultStartWithEnd(
            List<WindowOnRecording> ordered,
            Recording originRec,
            RecordingTree tree,
            HashSet<string> sourcePathIds,
            RouteTrimChoice trim,
            int droppedAfterEnd,
            List<WindowOnRecording> flight,
            RouteAnalysisLogMode logMode)
        {
            RouteAnalysisResult result = AnalyzeWindows(ordered, originRec, tree, sourcePathIds, logMode);
            result.EndWindowId = trim.EndWindowId;
            if (result.IsEligible)
            {
                string endRefusal = CheckLoopEnd(result.Stops, ordered, trim, out _);
                if (endRefusal != null)
                    return RefuseTrim(RouteAnalysisStatus.NoDeliveryManifest, endRefusal, tree, trim,
                        ordered[ordered.Count - 1], logMode);
                if (result.HarvestedManifest == null && droppedAfterEnd > 0
                    && FlightGainRefuses(flight, ordered.Count, originRec, tree, sourcePathIds))
                    return RefuseTrim(RouteAnalysisStatus.UntrackedCargoGain,
                        TrimRefusal.UntrackedGainInFlight, tree, trim,
                        ordered[ordered.Count - 1], logMode);
            }
            LogTrimVerdict(logMode, tree, trim, result.IsEligible ? null : result.Status.ToString(),
                (result.IsEligible ? "eligible" : $"refused status={result.Status}") +
                $" windowsAfterEnd={droppedAfterEnd.ToString(CultureInfo.InvariantCulture)} " +
                $"stops={(result.Stops?.Count ?? 0).ToString(CultureInfo.InvariantCulture)}");
            return result;
        }

        /// <summary>
        /// True when the whole flight is refused and the gain check or flow closure of any dock
        /// after the early end (index <paramref name="firstDropped"/> on), read as if the flight
        /// had ended there, found cargo with no recorded source. Asked only for an early end
        /// whose own gain check could not run (no
        /// <see cref="RouteAnalysisResult.HarvestedManifest"/>), which would otherwise pass
        /// without anyone having looked: where on the flight the cargo came aboard is not known,
        /// so the early end is refused too. Every later dock is asked, because the last one's
        /// check may not run either. A flight that qualifies whole never gets here refused.
        /// </summary>
        private static bool FlightGainRefuses(
            List<WindowOnRecording> flight, int firstDropped, Recording originRec, RecordingTree tree,
            HashSet<string> sourcePathIds)
        {
            for (int count = flight.Count; count > firstDropped; count--)
            {
                List<WindowOnRecording> upTo = flight.GetRange(0, count);
                RouteAnalysisResult read = AnalyzeWindows(
                    upTo, originRec, tree, sourcePathIds, RouteAnalysisLogMode.Quiet);
                if (count == flight.Count && read.IsEligible)
                    return false;
                if (read.Status == RouteAnalysisStatus.FlowDoesNotClose || LastDockHasUntrackedGain(upTo, tree))
                    return true;
            }
            return false;
        }

        /// <summary>
        /// The gain check of the last dock of <paramref name="flight"/>, read directly: the
        /// analysis stops at any earlier refusal (an unidentified last dock).
        /// </summary>
        private static bool LastDockHasUntrackedGain(List<WindowOnRecording> flight, RecordingTree tree)
        {
            var loads = new List<PerWindowManifests>(flight.Count);
            for (int i = 0; i < flight.Count; i++)
                loads.Add(new PerWindowManifests
                {
                    Source = flight[i].Source,
                    Window = flight[i].Window,
                    LoadResources = BuildResourceLoadManifest(
                        flight[i].Window, flight[i].Source?.RecordingId, RouteAnalysisLogMode.Quiet)
                });
            WindowOnRecording last = flight[flight.Count - 1];
            return RouteHarvestAnalysis.CheckTransportGains(
                tree, last.Source, last.Window, RouteAnalysisLogMode.Quiet,
                anchorLeg => SumManifestList(loads, anchorLeg)).Outcome == HarvestGainOutcome.UntrackedGain;
        }

        /// <summary>
        /// The end rule of a trimmed loop: the stop the loop ends at must deliver
        /// (a resource or a stored part) after the clamp, so no trimmed route only
        /// debits its last depot every cycle. With an end window asked for, that
        /// window must be the last kept stop; with none, a last kept stop before
        /// the flight's last window (the clamp dropped the stops after it) is the
        /// derived end (<paramref name="derivedEndWindowId"/>). Returns the refusal
        /// token, or null. Pure.
        /// </summary>
        private static string CheckLoopEnd(
            List<RouteAnalysisStop> stops,
            List<WindowOnRecording> ordered,
            RouteTrimChoice trim,
            out string derivedEndWindowId)
        {
            derivedEndWindowId = null;
            RouteAnalysisStop last = stops != null && stops.Count > 0 ? stops[stops.Count - 1] : null;
            string lastId = last?.ConnectionWindow?.WindowId;
            if (last == null || !StopDelivers(last))
                return TrimRefusal.EndStopDeliversNothing;
            if (!string.IsNullOrEmpty(trim?.EndWindowId))
            {
                return StopHasWindow(last, trim.EndWindowId)
                    ? null
                    : TrimRefusal.EndStopDeliversNothing;
            }
            string flightLastId = ordered != null && ordered.Count > 0 ? ordered[ordered.Count - 1].Window?.WindowId : null;
            if (!StopHasWindow(last, flightLastId))
                derivedEndWindowId = lastId;
            return null;
        }

        /// <summary>True when <paramref name="windowId"/> is one of the stop's docks: its
        /// first window or, for a visit of several docks (todo A7), any member.</summary>
        internal static bool StopHasWindow(RouteAnalysisStop stop, string windowId)
        {
            if (stop == null || string.IsNullOrEmpty(windowId))
                return false;
            if (stop.MemberWindows != null)
            {
                for (int i = 0; i < stop.MemberWindows.Count; i++)
                {
                    if (string.Equals(stop.MemberWindows[i]?.WindowId, windowId, StringComparison.Ordinal))
                        return true;
                }
            }
            return string.Equals(stop.ConnectionWindow?.WindowId, windowId, StringComparison.Ordinal);
        }

        private static bool StopDelivers(RouteAnalysisStop stop)
        {
            return (stop.ResourceDeliveryManifest != null && stop.ResourceDeliveryManifest.Count > 0)
                || (stop.InventoryDeliveryManifest != null && stop.InventoryDeliveryManifest.Count > 0);
        }

        private static int IndexOfWindow(List<WindowOnRecording> ordered, string windowId)
        {
            if (string.IsNullOrEmpty(windowId))
                return -1;
            for (int i = 0; i < ordered.Count; i++)
            {
                if (string.Equals(ordered[i].Window.WindowId, windowId, StringComparison.Ordinal))
                    return i;
            }
            return -1;
        }

        /// <summary>
        /// Stop start (plan 2.2): the loop starts at the UNDOCK of the chosen
        /// docking-port window W, which becomes the route origin (the mid-tree
        /// docked-origin shape, P2b plumbing). Windows before W do not happen in
        /// the loop and W's own delivery side is dropped. The later windows'
        /// deliveries pass the provenance clamp (plan 2.3), which replaces the
        /// run-level gain and flow-closure gates: an untracked gain or a flow
        /// that does not close is simply not delivered. What the transport mined
        /// after the start undock joins each later stop's pool (plan 2.3's
        /// harvest term, the same windows and bridges a Harvest start reads: the
        /// transport's own line only, so the start depot's own refinery or a
        /// separated stage's never counts),
        /// so mined cargo is delivered without a debit. A stop left with neither
        /// a delivery nor a load is dropped.
        /// </summary>
        private static RouteAnalysisResult AnalyzeStopStart(
            List<WindowOnRecording> ordered,
            Recording originRec,
            RecordingTree tree,
            HashSet<string> sourcePathIds,
            RouteTrimChoice trim,
            RouteAnalysisLogMode logMode)
        {
            string startWindowId = trim.Start.WindowId;
            if (tree == null)
                return RefuseTrim(RouteAnalysisStatus.MidRecordingStartTrimUnsupported,
                    TrimRefusal.NoTree, tree, trim, default, logMode);

            int startIndex = IndexOfWindow(ordered, startWindowId);
            if (startIndex < 0)
                return RefuseTrim(RouteAnalysisStatus.MidRecordingStartTrimUnsupported,
                    TrimRefusal.StartWindowNotFound, tree, trim, default, logMode);

            WindowOnRecording start = ordered[startIndex];
            // Grapple windows are never a start (claw design 4.1): checked before
            // the empty-grapple filter could drop the window silently.
            if (start.Window.TransferKind != RouteConnectionKind.DockingPort)
                return RefuseTrim(RouteAnalysisStatus.MidRecordingStartTrimUnsupported,
                    TrimRefusal.StartWindowNotDockingPort, tree, trim, start, logMode);

            // The start is a stop, and a stop is a visit (todo A7): the loop starts at the
            // visit's LAST undock and the origin loads what all its docks loaded, net.
            ResolveVisitSpan(ordered, tree, startIndex, out int visitFirst, out _);
            var slice = ordered.GetRange(visitFirst, ordered.Count - visitFirst);
            RouteAnalysisResult reject = BuildWindowManifests(slice, logMode, out List<PerWindowManifests> built);
            if (reject != null)
                return StampTrim(reject, trim);
            reject = DropEmptyGrappleWindows(ref built, logMode, out _, out _);
            if (reject != null)
                return StampTrim(reject, trim);
            reject = CheckEndpointProof(built, logMode);
            if (reject != null)
                return StampTrim(reject, trim);

            List<PerWindowManifests> allVisits = MergeVisits(
                built, GroupVisits(built, CollectVisitMining(tree, slice), logMode), logMode);
            PerWindowManifests origin = allVisits[0];
            RouteConnectionWindow w = VisitLastWindow(origin);
            if (double.IsNaN(w.UndockUT) || double.IsInfinity(w.UndockUT) || w.UndockUT < w.DockUT)
                return RefuseTrim(RouteAnalysisStatus.MidRecordingStartTrimUnsupported,
                    TrimRefusal.StartWindowMalformed, tree, trim, start, logMode);
            if (allVisits.Count < 2)
                return RefuseTrim(RouteAnalysisStatus.NoDeliveryManifest,
                    TrimRefusal.NoLaterWindow, tree, trim, start, logMode);
            var orderedWindows = new List<RouteConnectionWindow>(allVisits.Count);
            orderedWindows.Add(w);
            for (int i = 1; i < allVisits.Count; i++)
                orderedWindows.Add(allVisits[i].Window);
            if (!IsSupportedMidTreeDockedOrigin(orderedWindows, hasTree: true))
                return RefuseTrim(RouteAnalysisStatus.MidRecordingStartTrimUnsupported,
                    TrimRefusal.StartOverlapsNextDock, tree, trim, start, logMode);

            bool originLoads = (origin.LoadResources != null && origin.LoadResources.Count > 0)
                || (origin.LoadInventory != null && origin.LoadInventory.Count > 0);
            if (!originLoads)
                return RefuseTrim(RouteAnalysisStatus.NoDeliveryManifest,
                    TrimRefusal.StartWindowNoLoad, tree, trim, start, logMode);

            if (IsDefaultMidTreeOrigin(ordered, visitFirst, originRec))
                return RefuseTrim(RouteAnalysisStatus.MidRecordingStartTrimUnsupported,
                    TrimRefusal.StartIsDefaultOrigin, tree, trim, start, logMode);

            reject = CheckUnclosedWindows(tree, sourcePathIds, ordered, w.DockUT, logMode);
            if (reject != null)
                return StampTrim(reject, trim);

            List<PerWindowManifests> visits = DropEmptyVisits(allVisits, 1, logMode);
            reject = CheckWindowDirections(allVisits, midTreeDockedOrigin: true, logMode);
            if (reject != null)
                return StampTrim(reject, trim);

            List<PerWindowManifests> later = visits.GetRange(1, visits.Count - 1);
            HashSet<string> carrierLine = CarrierLineOf(tree, built, logMode);
            List<Dictionary<string, double>> harvestBefore = HarvestBeforeEachStop(
                tree, CollectHarvestWindows(tree, carrierLine), carrierLine, later,
                DockedTimes(tree, carrierLine, built),
                w.UndockUT, plausible: true, out int harvestBridges,
                out List<Dictionary<string, double>> convertedBefore);
            List<RouteProvenanceClampStop> clampStops = ClampStops(later, harvestBefore, convertedBefore);
            RouteProvenanceClampResult clamp =
                RouteProvenanceClamp.Apply(origin.LoadResources, origin.LoadInventory, clampStops);
            // The converters' input is drawn from the start depot's load first; what
            // that load and the later loads and harvest did not cover is still the
            // start depot's to pay (owner ruling 2026-12-19, "Charge the converted
            // input"), unlike an uncovered delivery, which the clamp cuts.
            Dictionary<string, double> convertedCharged = ChargeUncoveredConvertedToOrigin(clamp);

            var stops = new List<RouteAnalysisStop>(clampStops.Count);
            int droppedStops = 0;
            bool anyDelivery = false;
            bool anyStopElsewhere = false;
            RouteEndpoint originEndpoint = w.EndpointAtDock.Value;
            for (int i = 0; i < later.Count; i++)
            {
                PerWindowManifests b = later[i];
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
                RouteEndpoint endpoint = b.Window.EndpointAtDock.Value;
                anyStopElsewhere |= !IsSameEndpointVessel(endpoint, originEndpoint);
                stops.Add(new RouteAnalysisStop
                {
                    ConnectionWindow = b.Window,
                    ResourceDeliveryManifest = delivery,
                    InventoryDeliveryManifest = inventory,
                    ResourceLoadManifest = b.LoadResources != null && b.LoadResources.Count > 0
                        ? b.LoadResources
                        : null,
                    InventoryLoadManifest = b.LoadInventory != null && b.LoadInventory.Count > 0
                        ? b.LoadInventory
                        : null,
                    EndpointAtDock = endpoint,
                    DockUT = b.Window.DockUT,
                    SourceRecording = b.Source,
                    MemberWindows = VisitWindows(b),
                    MemberSources = VisitSources(b)
                });
            }

            if (!anyDelivery)
                return RefuseTrim(RouteAnalysisStatus.NoDeliveryManifest,
                    TrimRefusal.NoDeliveryAfterClamp, tree, trim, start, logMode);
            if (!anyStopElsewhere)
                return RefuseTrim(RouteAnalysisStatus.NoDeliveryManifest,
                    TrimRefusal.EveryStopIsOrigin, tree, trim, start, logMode);
            string endRefusal = CheckLoopEnd(stops, ordered, trim, out string derivedEnd);
            if (endRefusal != null)
                return RefuseTrim(RouteAnalysisStatus.NoDeliveryManifest, endRefusal, tree, trim,
                    ordered[ordered.Count - 1], logMode);

            RouteAnalysisStop anchor = stops[0];
            LogTrimVerdict(logMode, tree, trim, null,
                $"eligible origin={VisitLastSource(origin)?.RecordingId ?? "<none>"} " +
                $"originWindow={w.WindowId ?? "<none>"} " +
                $"originDocks={(origin.Members?.Count ?? 1).ToString(CultureInfo.InvariantCulture)} " +
                $"spanStartUT={w.UndockUT.ToString("R", CultureInfo.InvariantCulture)} " +
                $"stops={stops.Count.ToString(CultureInfo.InvariantCulture)} " +
                $"droppedStops={droppedStops.ToString(CultureInfo.InvariantCulture)} " +
                $"clampReduced={clamp.ReducedEntries.ToString(CultureInfo.InvariantCulture)} " +
                $"clampDropped={clamp.DroppedEntries.ToString(CultureInfo.InvariantCulture)} " +
                $"harvest=[{FormatAmounts(SumPools(harvestBefore))}] " +
                $"harvestBridges={harvestBridges.ToString(CultureInfo.InvariantCulture)} " +
                $"converted=[{FormatAmounts(SumPools(convertedBefore))}] " +
                $"convertedUncovered=[{FormatAmounts(convertedCharged)}] " +
                $"originDraw=[{FormatAmounts(clamp.OriginDraw)}] " +
                $"originDrawParts={clamp.OriginInventoryDraw.Count.ToString(CultureInfo.InvariantCulture)}");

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
                IsMidTreeDockedOrigin = true,
                OriginConnectionWindow = w,
                OriginSourceRecording = VisitLastSource(origin),
                OriginVisitWindows = VisitWindows(origin),
                StartKind = RouteStartKind.Stop,
                StartWindowId = startWindowId,
                EndWindowId = derivedEnd ?? (string.IsNullOrEmpty(trim.EndWindowId) ? null : trim.EndWindowId),
                EndWindowDerived = derivedEnd != null,
                OriginDrawManifest = clamp.OriginDraw,
                OriginDrawInventory = clamp.OriginInventoryDraw,
                ConvertedInputManifest = SumPools(convertedBefore)
            };
        }

        /// <summary>
        /// True when the untrimmed analysis would already lift the window at
        /// <paramref name="startIndex"/> as the mid-tree docked origin (plan 2.2
        /// rule 4, no duplicate option): the tree root proves neither a KSC launch
        /// nor a start-docked origin, and every earlier window is an empty grapple
        /// window the untrimmed analysis drops as a structural grab.
        /// </summary>
        private static bool IsDefaultMidTreeOrigin(
            List<WindowOnRecording> ordered, int startIndex, Recording originRec)
        {
            if (!IsUndockedStartOrigin(originRec))
                return false;
            for (int i = 0; i < startIndex; i++)
            {
                RouteConnectionWindow window = ordered[i].Window;
                if (window.TransferKind != RouteConnectionKind.Grapple)
                    return false;
                var probe = new PerWindowManifests
                {
                    Resources = BuildResourceDeliveryManifest(window, ordered[i].Source?.RecordingId, RouteAnalysisLogMode.Quiet),
                    Inventory = BuildInventoryDeliveryManifest(window),
                    LoadResources = BuildResourceLoadManifest(window, ordered[i].Source?.RecordingId, RouteAnalysisLogMode.Quiet),
                    LoadInventory = BuildInventoryLoadManifest(window)
                };
                if (HasAnyCargo(probe))
                    return false;
            }
            return true;
        }

        /// <summary>
        /// True when two endpoints name the same vessel: by root part flightID
        /// when both carry one (launch-unique), else by persistent id when both
        /// carry one. Two depots of one craft file cannot share a pid while both
        /// are live, so the pid step only refuses, never admits, a real stop.
        /// </summary>
        internal static bool IsSameEndpointVessel(RouteEndpoint a, RouteEndpoint b)
        {
            if (a.RootPartUId != 0 && b.RootPartUId != 0)
                return a.RootPartUId == b.RootPartUId;
            return a.VesselPersistentId != 0 && a.VesselPersistentId == b.VesselPersistentId;
        }

        private static RouteAnalysisResult RefuseTrim(
            RouteAnalysisStatus status,
            string reason,
            RecordingTree tree,
            RouteTrimChoice trim,
            WindowOnRecording at,
            RouteAnalysisLogMode logMode)
        {
            LogTrimVerdict(logMode, tree, trim, reason,
                $"refused reason={reason} status={status} " +
                $"window={at.Window?.WindowId ?? "<none>"} source={at.Source?.RecordingId ?? "<none>"}");
            return StampTrim(new RouteAnalysisResult
            {
                Status = status,
                SourceRecording = at.Source,
                ConnectionWindow = at.Window,
                TrimRefusalReason = reason
            }, trim);
        }

        /// <summary>
        /// Stamps the asked-for start on a result a shared gate returned, so a
        /// trimmed refusal still names the start it was about.
        /// </summary>
        private static RouteAnalysisResult StampTrim(RouteAnalysisResult result, RouteTrimChoice trim)
        {
            result.StartKind = RouteTrimChoice.StartKindOf(trim);
            result.StartWindowId = trim?.Start?.WindowId;
            result.EndWindowId = string.IsNullOrEmpty(trim?.EndWindowId) ? null : trim.EndWindowId;
            return result;
        }

        /// <summary>
        /// One line per trim verdict. Diagnostic callers get it at Info; a Quiet
        /// caller (a preview re-run per checkbox change) gets it rate-limited,
        /// keyed on the tree, the choice and the reason so a changed verdict
        /// prints at once.
        /// </summary>
        private static void LogTrimVerdict(
            RouteAnalysisLogMode logMode,
            RecordingTree tree,
            RouteTrimChoice trim,
            string reason,
            string body)
        {
            string choice = RouteTrimChoice.Describe(trim);
            string treeId = tree?.Id ?? "<none>";
            string message = $"RouteAnalysis trim {body} tree={treeId} {choice}";
            if (logMode == RouteAnalysisLogMode.Diagnostic)
                ParsekLog.Info("Route", message);
            else
                ParsekLog.InfoRateLimited("Route",
                    $"trim-verdict|{treeId}|{choice}|{reason ?? "eligible"}", message, 60.0);
        }

        private static string FormatAmounts(Dictionary<string, double> amounts)
        {
            if (amounts == null || amounts.Count == 0)
                return string.Empty;
            var names = new List<string>(amounts.Keys);
            names.Sort(StringComparer.Ordinal);
            var parts = new List<string>(names.Count);
            for (int i = 0; i < names.Count; i++)
                parts.Add(names[i] + ":" + amounts[names[i]].ToString("R", CultureInfo.InvariantCulture));
            return string.Join(",", parts);
        }
    }
}
