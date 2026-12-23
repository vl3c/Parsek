using System;
using System.Collections.Generic;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The Timeline row's W button watches the row vessel's flight as one line: the
    /// optimizer cuts a flight into pieces (ascent, injection, transfer, ...), the launch
    /// row names only the first, and once the ghost has moved on to a later piece the row
    /// must still watch it (todo TIMELINE-WATCH-OPTIMIZER-PIECES).
    /// </summary>
    [Collection("Sequential")]
    public class TimelineWatchLineTests : IDisposable
    {
        private const string FarRefusal = "Watching from here would leave the ship in danger";

        public TimelineWatchLineTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
        }

        // Committed list: #0 another flight, #1 ascent, #2 the debris of the staging,
        // #3 injection, #4 transfer. The P1 line is [#1, #3, #4].
        private static readonly int[] P1Line = { 1, 3, 4 };

        private static TimelineWindowUI.TimelineWatchLinePick Pick(
            int[] line, int watchedIdx, ICollection<int> live, ICollection<int> otherBody = null,
            ICollection<int> outOfRange = null)
        {
            return TimelineWindowUI.PickTimelineWatchTarget(
                line, watchedIdx,
                i => live.Contains(i),
                i => otherBody == null || !otherBody.Contains(i),
                (int i, out string refusal) =>
                {
                    bool far = outOfRange != null && outOfRange.Contains(i);
                    refusal = far ? FarRefusal : null;
                    return !far;
                });
        }

        [Fact]
        public void OwnGhostLive_PicksTheRowsOwnPiece()
        {
            var pick = Pick(P1Line, -1, new[] { 1 });

            Assert.Equal(1, pick.TargetIndex);
            Assert.Equal(1, pick.DisplayIndex);
            Assert.Equal(1, pick.TargetPiece);
            Assert.Equal(3, pick.LineCount);
            Assert.False(pick.IsWatchingLine);

            var d = TimelineWindowUI.BuildWatchButtonDescriptor(pick.IsWatchingLine, pick.DisplayHasGhost,
                pick.DisplaySameBody, pick.DisplayInRange, false, true, pick.FarRefusal);
            Assert.True(d.Enabled);
            Assert.Equal("W", d.Label);
            Assert.Equal(TimelineWindowUI.TimelineWatchButtonAction.Enter, d.Action);
        }

        [Fact]
        public void OwnGhostGone_LaterPieceLive_PicksTheLaterPiece()
        {
            // Vlad 2026-11-30: the launch row "P1" greyed (no ghost) while the transfer piece
            // was playing and the Missions window's Watch entered it.
            var pick = Pick(P1Line, -1, new[] { 4 });

            Assert.Equal(4, pick.TargetIndex);
            Assert.Equal(3, pick.TargetPiece);
            var d = TimelineWindowUI.BuildWatchButtonDescriptor(pick.IsWatchingLine, pick.DisplayHasGhost,
                pick.DisplaySameBody, pick.DisplayInRange, false, true, pick.FarRefusal);
            Assert.True(d.Enabled);
            Assert.True(d.CanWatch);

            int entered = -1;
            TimelineWindowUI.ApplyWatchButtonAction(d.Action, pick.TargetIndex, () => { }, i => entered = i);
            Assert.Equal(4, entered);
        }

        [Fact]
        public void LaterPieceOutOfRange_StaysGreyedWithTheFarRefusal()
        {
            var pick = Pick(P1Line, -1, new[] { 3 }, outOfRange: new[] { 3 });

            Assert.Equal(-1, pick.TargetIndex);
            Assert.Equal(3, pick.DisplayIndex);
            Assert.True(pick.DisplayHasGhost);
            Assert.True(pick.DisplaySameBody);
            Assert.False(pick.DisplayInRange);
            Assert.Equal(FarRefusal, pick.FarRefusal);

            var d = TimelineWindowUI.BuildWatchButtonDescriptor(pick.IsWatchingLine, pick.DisplayHasGhost,
                pick.DisplaySameBody, pick.DisplayInRange, false, true, pick.FarRefusal);
            Assert.False(d.Enabled);
            Assert.Equal(FarRefusal, d.Tooltip);
            Assert.Equal("disabled (out of range)", RecordingsTableUI.GetWatchButtonReason(
                d.CanWatch, pick.DisplayHasGhost, pick.DisplaySameBody, pick.DisplayInRange, false));
        }

        [Fact]
        public void LaterPieceOnAnotherBody_ShowsTheBodyReason()
        {
            var pick = Pick(P1Line, -1, new[] { 4 }, otherBody: new[] { 4 });

            Assert.Equal(-1, pick.TargetIndex);
            Assert.Equal(4, pick.DisplayIndex);
            Assert.True(pick.DisplayHasGhost);
            Assert.False(pick.DisplaySameBody);
            var d = TimelineWindowUI.BuildWatchButtonDescriptor(pick.IsWatchingLine, pick.DisplayHasGhost,
                pick.DisplaySameBody, pick.DisplayInRange, false, true, pick.FarRefusal);
            Assert.False(d.Enabled);
            Assert.Equal("Ghost is on a different body", d.Tooltip);
        }

        [Fact]
        public void NoPieceLive_StaysGreyedOnTheRowsOwnPiece()
        {
            var pick = Pick(P1Line, -1, new int[0]);

            Assert.Equal(-1, pick.TargetIndex);
            Assert.Equal(1, pick.DisplayIndex);
            Assert.False(pick.DisplayHasGhost);
            var d = TimelineWindowUI.BuildWatchButtonDescriptor(pick.IsWatchingLine, pick.DisplayHasGhost,
                pick.DisplaySameBody, pick.DisplayInRange, false, true, pick.FarRefusal);
            Assert.False(d.Enabled);
            Assert.StartsWith("This recording has no ghost", d.Tooltip);
        }

        [Fact]
        public void WatchingALaterPiece_ShowsWStarAndThePressExits()
        {
            var pick = Pick(P1Line, 4, new[] { 4 });

            Assert.True(pick.IsWatchingLine);
            var d = TimelineWindowUI.BuildWatchButtonDescriptor(pick.IsWatchingLine, pick.DisplayHasGhost,
                pick.DisplaySameBody, pick.DisplayInRange, false, true, pick.FarRefusal);
            Assert.Equal("W*", d.Label);
            Assert.True(d.Enabled);
            Assert.Equal(TimelineWindowUI.TimelineWatchButtonAction.Exit, d.Action);

            bool exited = false;
            int entered = -1;
            TimelineWindowUI.ApplyWatchButtonAction(d.Action, pick.TargetIndex, () => exited = true, i => entered = i);
            Assert.True(exited);
            Assert.Equal(-1, entered);

            // Watching another vessel (the debris, #2) is not watching this line.
            Assert.False(Pick(P1Line, 2, new[] { 2, 4 }).IsWatchingLine);
        }

        // ---- the line: the vessel's own pieces only ----

        private static Recording Rec(string id, string chainId, int chainIndex, uint pid, double startUt,
            bool debris = false, string parentBp = null, string childBp = null)
        {
            return new Recording
            {
                RecordingId = id,
                TreeId = "tree-p1",
                VesselName = debris ? "P1 Debris" : "P1",
                VesselPersistentId = pid,
                ChainId = chainId,
                ChainIndex = chainIndex,
                IsDebris = debris,
                ParentBranchPointId = parentBp,
                ChildBranchPointId = childBp,
                ExplicitStartUT = startUt,
            };
        }

        // Vlad's P1 tree shape (save "Parsek C1", tree 9c617e8a): the ascent piece carries the
        // staging branch point to the debris; the vessel continues on its chain pieces.
        private static RecordingTree BuildP1Tree(out List<Recording> committed)
        {
            var tree = new RecordingTree { Id = "tree-p1", TreeName = "P1", RootRecordingId = "ascent" };
            var ascent = Rec("ascent", "chain-p1", 0, 4242562066, 100, childBp: "bp-stage");
            var debris = Rec("debris", "chain-debris", 0, 534015329, 150, debris: true, parentBp: "bp-stage");
            var injection = Rec("injection", "chain-p1", 1, 4242562066, 200);
            var transfer = Rec("transfer", "chain-p1", 2, 4242562066, 300);
            var debrisSpace = Rec("debris-space", "chain-debris", 1, 534015329, 250, debris: true);
            foreach (var r in new[] { ascent, debris, injection, transfer, debrisSpace })
                tree.Recordings[r.RecordingId] = r;
            tree.BranchPoints.Add(new BranchPoint
            {
                Id = "bp-stage",
                Type = BranchPointType.JointBreak,
                UT = 150,
                ParentRecordingIds = new List<string> { "ascent" },
                ChildRecordingIds = new List<string> { "debris" },
            });
            var other = Rec("other-flight", null, -1, 99, 50);
            other.TreeId = "tree-other";
            // Committed order as the optimizer inserts pieces after their source.
            committed = new List<Recording> { other, ascent, debris, injection, transfer, debrisSpace };
            return tree;
        }

        [Fact]
        public void Line_IsTheVesselsOwnChainPieces_NeverAnotherVesselOfTheTree()
        {
            var tree = BuildP1Tree(out var committed);

            List<string> ids = TimelineWindowUI.CollectWatchLineRecordingIds(tree.Recordings["ascent"], tree);
            Assert.Equal(new[] { "ascent", "injection", "transfer" }, SortedTail(ids));
            Assert.DoesNotContain("debris", ids);
            Assert.DoesNotContain("debris-space", ids);

            List<int> line = TimelineWindowUI.BuildWatchLineIndices(tree.Recordings["ascent"], 1,
                TimelineWindowUI.BuildRecordingIndexLookup(committed), committed, tree);
            Assert.Equal(new[] { 1, 3, 4 }, line.ToArray());

            // Only the debris has a ghost: the P1 row never picks it.
            var pick = Pick(line.ToArray(), -1, new[] { 2, 5 });
            Assert.Equal(-1, pick.TargetIndex);
            Assert.False(pick.DisplayHasGhost);

            // A mid-flight row reads the same line, its own piece first.
            List<int> fromTransfer = TimelineWindowUI.BuildWatchLineIndices(tree.Recordings["transfer"], 4,
                TimelineWindowUI.BuildRecordingIndexLookup(committed), committed, tree);
            Assert.Equal(new[] { 4, 1, 3 }, fromTransfer.ToArray());
        }

        private static string[] SortedTail(List<string> ids)
        {
            // Own id first, the walked pieces after it in walk order: compare as a set after the head.
            var tail = ids.GetRange(1, ids.Count - 1);
            tail.Sort(StringComparer.Ordinal);
            var result = new List<string> { ids[0] };
            result.AddRange(tail);
            return result.ToArray();
        }

        [Fact]
        public void OrderWatchLine_OwnFirstThenByStartUt_DropsRepeatsAndMissing()
        {
            var startUt = new Dictionary<int, double> { { 7, 300 }, { 2, 100 }, { 5, 200 }, { 9, 200 } };
            List<int> line = TimelineWindowUI.OrderWatchLine(5, new[] { 7, -1, 2, 5, 9, 7 }, i => startUt[i]);
            Assert.Equal(new[] { 5, 2, 9, 7 }, line.ToArray());

            Assert.Equal(new[] { 2, 7 }, TimelineWindowUI.OrderWatchLine(-1, new[] { 7, 2 }, i => startUt[i]).ToArray());
        }

        [Fact]
        public void TargetTransitionCache_ReportsANewOrMovedTarget()
        {
            var cache = new Dictionary<string, int>();
            Assert.True(TimelineWindowUI.UpdateWatchTargetTransitionCache(cache, "ascent", 1));
            Assert.False(TimelineWindowUI.UpdateWatchTargetTransitionCache(cache, "ascent", 1));
            Assert.True(TimelineWindowUI.UpdateWatchTargetTransitionCache(cache, "ascent", 4));
            Assert.False(TimelineWindowUI.UpdateWatchTargetTransitionCache(cache, null, 4));

            cache["gone"] = 3;
            TimelineWindowUI.PruneStaleWatchTargets(cache, new Dictionary<string, int> { { "ascent", 1 } });
            Assert.True(cache.ContainsKey("ascent"));
            Assert.False(cache.ContainsKey("gone"));
        }

        [Fact]
        public void TransitionLine_NamesThePieceItResolvedTo()
        {
            var tree = BuildP1Tree(out var committed);
            committed[4].SegmentRole = "transfer";
            var pick = Pick(P1Line, -1, new[] { 4 });

            string text = TimelineWindowUI.DescribeWatchLinePick(pick, P1Line, committed);
            Assert.Equal("watchLine=[#1,#3,#4] resolved=#4 id=transfer piece=3/3 role=transfer watchingLine=False", text);

            string none = TimelineWindowUI.DescribeWatchLinePick(Pick(P1Line, -1, new int[0]), P1Line, committed);
            Assert.Equal("watchLine=[#1,#3,#4] resolved=<none> watchingLine=False", none);
        }
    }
}
