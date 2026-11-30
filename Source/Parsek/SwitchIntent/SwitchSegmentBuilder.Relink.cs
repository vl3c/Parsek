using System;
using System.Collections.Generic;
using System.Globalization;

namespace Parsek
{
    /// <summary>
    /// SwitchSegmentBuilder.Relink: cold-load heal for switch segments a Fly / Switch-To started standalone inside a tree
    /// that already held the vessel's flight (todo SWITCH-SEGMENT-CHAIN-PIECES-AMBIGUOUS):
    /// the parent resolver read every optimizer chain piece of the vessel as its own end and
    /// refused to pick one, so the segment was committed with no parent branch point. The
    /// player sees a second row for the same vessel, a "Launch" where they took control
    /// again and an "End" where they left it. The heal attaches such a segment to the
    /// vessel's real end with the same <see cref="BranchPointType.VesselSwitchContinuation"/>
    /// branch point the live path writes, so a healed tree has exactly the shape a fixed
    /// build records. Topology only: no trajectory, sidecar or ledger data is touched.
    /// <para>A segment qualifies only when every check holds: it carries a switch session
    /// stamp, has no parent branch point, is not the tree root, is the head of its own chain,
    /// is not debris; the resolver (with the segment and everything after it excluded) finds
    /// exactly one end of the same vessel; that end has no outgoing branch point, ends no
    /// later than the segment starts, and does not conclusively belong to another launch
    /// (launch guid). Anything else is left exactly as it is.</para>
    /// </summary>
    internal static partial class SwitchSegmentBuilder
    {
        internal const string RelinkTag = "SwitchSegmentRelink";

        // A switch segment starts at the switch UT; its parent's last sample is at or a
        // little before it. A parent ending after the segment starts is not its past.
        internal const double RelinkParentEndToleranceSeconds = 1.0;

        internal struct RelinkTally
        {
            public int Trees;
            public int Candidates;
            public int Relinked;
            public int SkippedNoUniqueParent;
            public int SkippedParentAfterStart;
            public int SkippedParentHasBranch;
            public int SkippedOtherLaunch;
        }

        /// <summary>Heals every qualifying segment of every tree. Returns the tally; logs one
        /// Info line per relink and one Verbose summary.</summary>
        internal static RelinkTally RelinkOrphanSegments(IList<RecordingTree> trees, string context)
        {
            var tally = new RelinkTally();
            if (trees == null) return tally;
            for (int t = 0; t < trees.Count; t++)
            {
                RecordingTree tree = trees[t];
                if (tree?.Recordings == null || tree.Recordings.Count < 2) continue;
                tally.Trees++;
                var orphans = new List<Recording>();
                foreach (Recording rec in tree.Recordings.Values)
                    if (IsOrphanSwitchSegment(tree, rec))
                        orphans.Add(rec);
                orphans.Sort((a, b) => a.StartUT.CompareTo(b.StartUT));
                for (int i = 0; i < orphans.Count; i++)
                {
                    tally.Candidates++;
                    // Earlier orphans are placed first, so a second Fly of the same vessel
                    // attaches to the first one; the later ones are not yet part of the
                    // vessel's past and would read as extra ends.
                    HashSet<string> excluded = CollectRelinkForwardClosure(tree, orphans[i]);
                    for (int j = i + 1; j < orphans.Count; j++)
                        excluded.UnionWith(CollectRelinkForwardClosure(tree, orphans[j]));
                    TryRelink(tree, orphans[i], excluded, context, ref tally);
                }
            }
            if (tally.Candidates > 0)
                ParsekLog.Verbose(RelinkTag, string.Format(CultureInfo.InvariantCulture,
                    "summary context={0} trees={1} candidates={2} relinked={3} noUniqueParent={4} " +
                    "parentAfterStart={5} parentHasBranch={6} otherLaunch={7}",
                    context ?? "<none>", tally.Trees, tally.Candidates, tally.Relinked,
                    tally.SkippedNoUniqueParent, tally.SkippedParentAfterStart,
                    tally.SkippedParentHasBranch, tally.SkippedOtherLaunch));
            return tally;
        }

        internal static bool IsOrphanSwitchSegment(RecordingTree tree, Recording rec)
        {
            if (tree == null || rec == null || string.IsNullOrEmpty(rec.RecordingId)) return false;
            if (rec.IsDebris) return false;
            if (string.IsNullOrEmpty(rec.SwitchSegmentSessionId)) return false;
            if (!string.IsNullOrEmpty(rec.ParentBranchPointId)) return false;
            if (string.Equals(rec.RecordingId, tree.RootRecordingId, StringComparison.Ordinal)) return false;
            // A later chain piece of a split segment carries the stamp too; only the head
            // can be the one the switch started.
            if (RecordingChainQueries.PreviousChainIndexBefore(rec, tree.Recordings)
                != RecordingChainQueries.NoPreviousChainIndex)
                return false;
            return true;
        }

        private static void TryRelink(RecordingTree tree, Recording orphan, HashSet<string> excluded,
            string context, ref RelinkTally tally)
        {
            SwitchContinuationParentResolution res = ResolveSwitchContinuationParent(
                tree, orphan.VesselPersistentId, null, excluded);
            if (res.Status != SwitchContinuationParentStatus.UniqueTerminalLeafFound
                || !tree.Recordings.TryGetValue(res.TerminalLeafRecordingId ?? "", out Recording parent)
                || parent == null)
            {
                tally.SkippedNoUniqueParent++;
                LogRelinkSkip(tree, orphan, "no-unique-parent", res.AmbiguityReason
                    ?? ("candidates=" + res.CandidateRecordingIds.Count.ToString(CultureInfo.InvariantCulture)));
                return;
            }
            if (!string.IsNullOrEmpty(parent.ChildBranchPointId))
            {
                tally.SkippedParentHasBranch++;
                LogRelinkSkip(tree, orphan, "parent-has-branch", "parent=" + parent.RecordingId);
                return;
            }
            if (parent.EndUT > orphan.StartUT + RelinkParentEndToleranceSeconds)
            {
                tally.SkippedParentAfterStart++;
                LogRelinkSkip(tree, orphan, "parent-ends-after-start", string.Format(CultureInfo.InvariantCulture,
                    "parent={0} parentEnd={1:F2} start={2:F2}", parent.RecordingId, parent.EndUT, orphan.StartUT));
                return;
            }
            if (!string.IsNullOrEmpty(parent.RecordedVesselGuid)
                && !string.IsNullOrEmpty(orphan.RecordedVesselGuid)
                && !string.Equals(parent.RecordedVesselGuid, orphan.RecordedVesselGuid, StringComparison.OrdinalIgnoreCase))
            {
                tally.SkippedOtherLaunch++;
                LogRelinkSkip(tree, orphan, "other-launch", "parent=" + parent.RecordingId);
                return;
            }

            var bp = new BranchPoint
            {
                Id = Guid.NewGuid().ToString("N"),
                UT = orphan.StartUT,
                Type = BranchPointType.VesselSwitchContinuation,
                ParentRecordingIds = new List<string> { parent.RecordingId },
                ChildRecordingIds = new List<string> { orphan.RecordingId },
            };
            if (tree.BranchPoints == null)
                tree.BranchPoints = new List<BranchPoint>();
            tree.BranchPoints.Add(bp);
            parent.ChildBranchPointId = bp.Id;
            orphan.ParentBranchPointId = bp.Id;
            tally.Relinked++;
            ParsekLog.Info(RelinkTag, string.Format(CultureInfo.InvariantCulture,
                "relinked context={0} treeId={1} segment={2} parent={3} bp={4} ut={5:F2} vessel='{6}'",
                context ?? "<none>", tree.Id ?? "<null>", orphan.RecordingId, parent.RecordingId,
                bp.Id, orphan.StartUT, orphan.VesselName ?? ""));
        }

        // The segment, its later chain pieces and every recording reached through their
        // outgoing branch points: none of them can be the segment's own past.
        internal static HashSet<string> CollectRelinkForwardClosure(RecordingTree tree, Recording start)
        {
            var closure = new HashSet<string>(StringComparer.Ordinal);
            var stack = new Stack<Recording>();
            stack.Push(start);
            while (stack.Count > 0)
            {
                Recording rec = stack.Pop();
                if (rec == null || string.IsNullOrEmpty(rec.RecordingId) || !closure.Add(rec.RecordingId))
                    continue;
                if (!string.IsNullOrEmpty(rec.ChainId))
                    foreach (Recording other in tree.Recordings.Values)
                        if (other != null
                            && string.Equals(other.ChainId, rec.ChainId, StringComparison.Ordinal)
                            && other.ChainBranch == rec.ChainBranch
                            && other.ChainIndex > rec.ChainIndex)
                            stack.Push(other);
                if (string.IsNullOrEmpty(rec.ChildBranchPointId) || tree.BranchPoints == null)
                    continue;
                foreach (BranchPoint bp in tree.BranchPoints)
                {
                    if (bp == null || !string.Equals(bp.Id, rec.ChildBranchPointId, StringComparison.Ordinal)
                        || bp.ChildRecordingIds == null)
                        continue;
                    foreach (string childId in bp.ChildRecordingIds)
                        if (childId != null && tree.Recordings.TryGetValue(childId, out Recording child))
                            stack.Push(child);
                }
            }
            return closure;
        }

        private static void LogRelinkSkip(RecordingTree tree, Recording orphan, string reason, string detail)
        {
            ParsekLog.Verbose(RelinkTag, string.Format(CultureInfo.InvariantCulture,
                "skipped reason={0} treeId={1} segment={2} {3}",
                reason, tree.Id ?? "<null>", orphan.RecordingId, detail ?? ""));
        }
    }
}
