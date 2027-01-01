using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek.Logistics
{
    /// <summary>
    /// Which line of a flight its supply route is read from: the one place the analysis, the visit
    /// fold, the route build and the trim offer take the source path from.
    /// </summary>
    internal static partial class RouteAnalysisEngine
    {
        /// <summary>
        /// The recordings of the line of <paramref name="tree"/> a route is read from, back to the
        /// launch. That is the line of the piece flown last
        /// (<see cref="RecordingTree.ActiveRecordingId"/>) when it holds a dock that was undocked
        /// again. When it holds none (a dropped booster was re-flown, a stage left behind was flown
        /// on, or no piece is active because the player switched ships before the commit) it is the
        /// line with the latest such dock that still counts: a line that runs through a recording a
        /// Re-Fly replaced or a rewind retired is never read. With no such line, or when it cannot be
        /// followed back to the launch (ships cannot be told apart then): the active piece's own
        /// line, or every recording that still counts when no piece is active. Null for
        /// an empty tree. Reads the loaded scenario's supersede and retirement rows.
        /// </summary>
        internal static HashSet<string> CollectSourcePathRecordingIds(RecordingTree tree)
        {
            tree = tree?.WithoutUndockedHalves();
            if (tree?.Recordings == null || tree.Recordings.Count == 0)
                return null;

            HashSet<string> active = string.IsNullOrEmpty(tree.ActiveRecordingId)
                ? null : CollectPathBack(tree, tree.ActiveRecordingId);
            if (active != null && HoldsClosedWindow(tree, active))
                return active;

            var recordings = new List<Recording>(tree.Recordings.Values);
            ICollection<string> gone = EffectiveState.ComputeLiveTimelineInactiveRecordingIds(recordings).Keys;
            HashSet<string> line = CollectLatestDockLine(tree, gone);
            if (line != null)
                return line;
            if (active != null)
                return active;

            var all = new HashSet<string>();
            foreach (string id in tree.Recordings.Keys)
            {
                // What a replaced recording led to is gone with it: the docked recording itself has
                // no supersede row when the other ship's line is its second parent.
                if (!string.IsNullOrEmpty(id) && (gone.Count == 0 || !CollectPathBack(tree, id).Overlaps(gone)))
                    all.Add(id);
            }
            return all.Count > 0 ? all : null;
        }

        private static bool HoldsClosedWindow(RecordingTree tree, HashSet<string> path)
        {
            foreach (string id in path)
            {
                if (!tree.Recordings.TryGetValue(id, out Recording rec) || rec?.RouteConnectionWindows == null)
                    continue;
                foreach (RouteConnectionWindow window in rec.RouteConnectionWindows)
                {
                    if (RouteSplitStay.IsClosedOnPath(tree, path, rec, window))
                        return true;
                }
            }
            return false;
        }

        // The path back from the undock of the latest closed window whose whole line still counts;
        // null when there is none, or when that line does not reach the launch.
        private static HashSet<string> CollectLatestDockLine(RecordingTree tree, ICollection<string> gone)
        {
            var closed = new List<WindowOnRecording>();
            foreach (Recording rec in tree.Recordings.Values)
            {
                if (rec?.RouteConnectionWindows == null)
                    continue;
                foreach (RouteConnectionWindow window in rec.RouteConnectionWindows)
                {
                    if (window != null && window.IsComplete)
                        closed.Add(new WindowOnRecording { Source = rec, Window = window });
                }
            }
            closed.Sort((a, b) =>
            {
                int byUndock = b.Window.UndockUT.CompareTo(a.Window.UndockUT);
                return byUndock != 0 ? byUndock
                    : string.CompareOrdinal(a.Source.RecordingId, b.Source.RecordingId);
            });

            int replaced = 0;
            foreach (WindowOnRecording dock in closed)
            {
                Recording leaf = RouteSplitStay.FindUndockedLeg(tree, dock.Source, dock.Window);
                if (string.IsNullOrEmpty(leaf?.RecordingId))
                    continue;
                HashSet<string> path = CollectPathBack(tree, leaf.RecordingId);
                if (path.Overlaps(gone))
                {
                    replaced++;
                    continue;
                }
                if (!path.Contains(tree.RootRecordingId ?? ""))
                    return null;
                bool noActive = string.IsNullOrEmpty(tree.ActiveRecordingId);
                int leftOut = closed.FindAll(d => !path.Contains(d.Source.RecordingId)).Count;
                if (ParsekLog.IsVerboseEnabled && (leftOut > 0 || !noActive))
                    ParsekLog.VerboseRateLimited(RouteOrchestrator.Tag, "source-path-latest-dock-" + (tree.Id ?? "<none>"),
                        $"Route source path: the active piece's line has no undocked dock, read from the latest one " +
                        $"tree={tree.Id ?? "<none>"} active={tree.ActiveRecordingId ?? "<none>"} " +
                        $"window={dock.Window.WindowId ?? "<none>"} " +
                        $"undockUT={dock.Window.UndockUT.ToString("R", CultureInfo.InvariantCulture)} " +
                        $"leaf={leaf.RecordingId} recordings={path.Count.ToString(CultureInfo.InvariantCulture)} " +
                        $"docksNotOnIt={leftOut.ToString(CultureInfo.InvariantCulture)} " +
                        $"laterDocksReplaced={replaced.ToString(CultureInfo.InvariantCulture)}");
                return path;
            }
            return null;
        }

        private static HashSet<string> CollectPathBack(RecordingTree tree, string leafId)
        {
            var branchPointsById = new Dictionary<string, BranchPoint>();
            if (tree.BranchPoints != null)
            {
                for (int i = 0; i < tree.BranchPoints.Count; i++)
                {
                    BranchPoint bp = tree.BranchPoints[i];
                    if (bp != null && !string.IsNullOrEmpty(bp.Id))
                        branchPointsById[bp.Id] = bp;
                }
            }

            var path = new HashSet<string>();
            var pending = new Stack<string>();
            pending.Push(leafId);

            while (pending.Count > 0)
            {
                string recId = pending.Pop();
                if (string.IsNullOrEmpty(recId) || !path.Add(recId))
                    continue;

                if (!tree.Recordings.TryGetValue(recId, out Recording rec))
                    continue;

                if (string.IsNullOrEmpty(rec.ParentBranchPointId))
                {
                    // A later segment of a recording split names no branch point: the way
                    // back is the previous segment of its chain.
                    Recording predecessor = RouteHarvestAnalysis.FindChainPredecessor(tree, rec);
                    if (predecessor != null)
                        pending.Push(predecessor.RecordingId);
                    continue;
                }

                if (!branchPointsById.TryGetValue(rec.ParentBranchPointId, out BranchPoint bp) ||
                    bp.ParentRecordingIds == null)
                {
                    continue;
                }

                for (int i = 0; i < bp.ParentRecordingIds.Count; i++)
                    pending.Push(bp.ParentRecordingIds[i]);
            }

            return path;
        }
    }
}
