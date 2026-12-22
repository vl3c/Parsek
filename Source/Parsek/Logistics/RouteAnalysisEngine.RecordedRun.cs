using System.Collections.Generic;

namespace Parsek.Logistics
{
    // The stops of a flight as recorded, for a flight the untrimmed analysis refuses.
    internal static partial class RouteAnalysisEngine
    {
        /// <summary>
        /// The recorded run of a flight whose untrimmed analysis <paramref name="refused"/>:
        /// its stops in dock order with the cargo each one moved, and the mid-tree origin when
        /// it has one, with no gate applied. The result keeps the refused status and detail, so
        /// it can never build a route: the trim rows and the trim offer read from it which
        /// stops a trim can name. Null when the docks cannot be ordered or none moved cargo.
        /// Pure.
        /// </summary>
        internal static RouteAnalysisResult DescribeRecordedRun(RecordingTree tree, RouteAnalysisResult refused)
        {
            const RouteAnalysisLogMode quiet = RouteAnalysisLogMode.Quiet;
            if (refused == null || refused.IsEligible
                || TryCollectOrderedWindows(tree, quiet, out List<WindowOnRecording> ordered,
                    out Recording originRec, out _) != null)
                return null;

            // An empty grab by a claw is never a stop (DropEmptyGrappleWindows).
            var built = new List<PerWindowManifests>(ordered.Count);
            for (int i = 0; i < ordered.Count; i++)
            {
                PerWindowManifests w = BuildOneWindow(ordered[i], quiet);
                if (w.Window.TransferKind != RouteConnectionKind.Grapple || HasAnyCargo(w))
                    built.Add(w);
            }
            if (built.Count == 0)
                return null;

            List<PerWindowManifests> visits = MergeVisits(
                built, GroupVisits(built, CollectVisitMining(tree, ordered), quiet), quiet);
            bool midTree = ResolveMidTreeDockedOrigin(visits, originRec, tree, quiet);
            int firstStop = midTree ? 1 : 0;
            visits = DropEmptyVisits(visits, firstStop, quiet);
            List<RouteAnalysisStop> stops = BuildStops(visits, firstStop);
            if (stops.Count == 0)
                return null;
            return new RouteAnalysisResult
            {
                Status = refused.Status,
                RejectDetail = refused.RejectDetail,
                SourceRecording = stops[0].SourceRecording,
                ConnectionWindow = stops[0].ConnectionWindow,
                Stops = stops,
                IsMidTreeDockedOrigin = midTree,
                OriginConnectionWindow = midTree ? VisitLastWindow(visits[0]) : null,
                OriginSourceRecording = midTree ? VisitLastSource(visits[0]) : null,
                OriginVisitWindows = midTree ? VisitWindows(visits[0]) : null
            };
        }

        /// <summary>
        /// The span <see cref="RouteBuilder.BuildRoute"/> builds for <paramref name="analysis"/>: the last
        /// stop's dock minus the span start (the origin undock on a mid-tree or stop-start
        /// run, else the tree root's start, else the source's start). NaN when the analysis
        /// is not eligible or has no stop. A trim and a creation with a trim choice size the
        /// interval they hand the builder from it, so the builder keeps the cadence
        /// multiplier N they ask for.
        /// </summary>
        internal static double ResolveRunSpanSeconds(RouteAnalysisResult analysis, RecordingTree tree)
        {
            if (analysis == null || !analysis.IsEligible || analysis.SourceRecording == null)
                return double.NaN;
            RouteConnectionWindow last = analysis.Stops != null && analysis.Stops.Count > 0
                ? analysis.Stops[analysis.Stops.Count - 1].ConnectionWindow
                : analysis.ConnectionWindow;
            if (last == null)
                return double.NaN;
            double spanStartUT;
            if (analysis.StartKind == RouteStartKind.Harvest)
            {
                if (!(analysis.HarvestStartUT > 0.0))
                    return double.NaN;
                spanStartUT = analysis.HarvestStartUT;
            }
            else if (analysis.IsMidTreeDockedOrigin)
            {
                if (analysis.OriginConnectionWindow == null)
                    return double.NaN;
                spanStartUT = analysis.OriginConnectionWindow.UndockUT;
            }
            else if (tree?.Recordings != null
                && !string.IsNullOrEmpty(tree.RootRecordingId)
                && tree.Recordings.TryGetValue(tree.RootRecordingId, out Recording root)
                && root != null)
            {
                spanStartUT = root.StartUT;
            }
            else
            {
                spanStartUT = analysis.SourceRecording.StartUT;
            }
            return last.DockUT - spanStartUT;
        }
    }
}
