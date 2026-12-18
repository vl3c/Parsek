using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek.Logistics
{
    /// <summary>
    /// Repeated docks at one vessel (todo ROUTES-FINISH-1-0-6 item A7,
    /// <c>docs/dev/plans/plan-route-repeated-docking.md</c> 5.2): the analysis side of
    /// <see cref="RouteVisits"/>. Grouping reads only the recorded windows and the
    /// transport's harvest windows; nothing here writes to a recording or a window.
    /// </summary>
    internal static partial class RouteAnalysisEngine
    {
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

        /// <summary>The frozen stock radius of <paramref name="bodyName"/> in metres; NaN for a
        /// body the table does not know. The place check of <see cref="RouteVisits"/>.</summary>
        internal static double VisitBodyRadiusMeters(string bodyName)
        {
            if (string.IsNullOrEmpty(bodyName))
                return double.NaN;
            SplitRuleV4.Body body = SplitRuleV4.BodyOf(bodyName);
            return body.Known ? body.Radius : double.NaN;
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
    }
}
