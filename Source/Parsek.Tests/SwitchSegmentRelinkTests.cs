using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The cold-load heal that attaches a switch segment an older build left standalone
    /// (todo SWITCH-SEGMENT-CHAIN-PIECES-AMBIGUOUS) to the vessel's own flight.
    /// </summary>
    [Collection("Sequential")]
    public class SwitchSegmentRelinkTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public SwitchSegmentRelinkTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private static Recording Rec(string id, uint pid, double start, double end,
            string chainId = null, int chainIndex = -1, string guid = "g-p1")
        {
            return new Recording
            {
                RecordingId = id,
                VesselName = "P1",
                VesselPersistentId = pid,
                RecordedVesselGuid = guid,
                ExplicitStartUT = start,
                ExplicitEndUT = end,
                ChainId = chainId,
                ChainIndex = chainIndex,
            };
        }

        // The P1 #2 shape: ascent (with a debris decouple), injection and transfer chain
        // pieces, then a 20 s Tracking Station Fly segment committed standalone.
        private static RecordingTree P1Tree(out Recording transfer, out Recording segment)
        {
            var tree = new RecordingTree { Id = "tree-p1", TreeName = "P1", RootRecordingId = "ascent" };
            var ascent = Rec("ascent", 42u, 0, 100, "c", 0);
            var injection = Rec("injection", 42u, 100, 230, "c", 1);
            transfer = Rec("transfer", 42u, 230, 34800, "c", 2);
            transfer.TerminalStateValue = TerminalState.Orbiting;
            var debris = Rec("debris", 99u, 80, 400, guid: "g-debris");
            debris.IsDebris = true;
            segment = Rec("segment", 42u, 35700, 35720);
            segment.SwitchSegmentSessionId = "session-1";
            segment.TerminalStateValue = TerminalState.Orbiting;
            var decouple = new BranchPoint
            {
                Id = "bp-decouple",
                Type = BranchPointType.JointBreak,
                UT = 80,
                ParentRecordingIds = new List<string> { "ascent" },
                ChildRecordingIds = new List<string> { "debris" },
            };
            ascent.ChildBranchPointId = decouple.Id;
            debris.ParentBranchPointId = decouple.Id;
            foreach (var r in new[] { ascent, injection, transfer, debris, segment })
                tree.Recordings[r.RecordingId] = r;
            tree.BranchPoints.Add(decouple);
            return tree;
        }

        // catches: the heal leaving an existing save's standalone segment unlinked, or
        // linking it to a chain piece other than the vessel's last one.
        [Fact]
        public void Relink_StandaloneSegmentAfterChainPieces_AttachesToLastPiece()
        {
            RecordingTree tree = P1Tree(out Recording transfer, out Recording segment);

            var tally = SwitchSegmentBuilder.RelinkOrphanSegments(new List<RecordingTree> { tree }, "test");

            Assert.Equal(1, tally.Relinked);
            BranchPoint bp = tree.BranchPoints.Single(b => b.Type == BranchPointType.VesselSwitchContinuation);
            Assert.Equal(new[] { "transfer" }, bp.ParentRecordingIds.ToArray());
            Assert.Equal(new[] { "segment" }, bp.ChildRecordingIds.ToArray());
            Assert.Equal(segment.StartUT, bp.UT);
            Assert.Equal(bp.Id, transfer.ChildBranchPointId);
            Assert.Equal(bp.Id, segment.ParentBranchPointId);
            Assert.Contains(logLines, l => l.Contains("[SwitchSegmentRelink]") && l.Contains("relinked")
                && l.Contains("segment=segment") && l.Contains("parent=transfer"));

            // The Mission Log then reads one flight: one Launch, one End (the segment's).
            MissionStructure structure = MissionStructureBuilder.Build(tree);
            List<StructureStep> steps = MissionStructureListBuilder.Build(tree, structure);
            Assert.Single(steps.Where(s => s.Kind == StructureStepKind.Launch));
            StructureStep end = steps.Single(s => s.Kind == StructureStepKind.Terminal);
            Assert.Equal("segment", end.RecordingId);
        }

        // catches: a save where the player used Fly twice on the vessel under the old build
        // staying split (each orphan's end reading as an extra end of the other's parent).
        [Fact]
        public void Relink_TwoOrphansOfOneVessel_ChainInStartOrder()
        {
            RecordingTree tree = P1Tree(out Recording transfer, out Recording first);
            var second = Rec("segment-2", 42u, 40000, 40030);
            second.SwitchSegmentSessionId = "session-2";
            tree.Recordings[second.RecordingId] = second;

            var tally = SwitchSegmentBuilder.RelinkOrphanSegments(new List<RecordingTree> { tree }, "test");

            Assert.Equal(2, tally.Relinked);
            BranchPoint bp1 = tree.BranchPoints.Single(b => b.Id == first.ParentBranchPointId);
            BranchPoint bp2 = tree.BranchPoints.Single(b => b.Id == second.ParentBranchPointId);
            Assert.Equal("transfer", bp1.ParentRecordingIds.Single());
            Assert.Equal("segment", bp2.ParentRecordingIds.Single());
        }

        // catches: a second load adding a second branch point (the heal must be idempotent).
        [Fact]
        public void Relink_SecondPass_ChangesNothing()
        {
            RecordingTree tree = P1Tree(out _, out _);
            var trees = new List<RecordingTree> { tree };
            SwitchSegmentBuilder.RelinkOrphanSegments(trees, "test");
            int bps = tree.BranchPoints.Count;

            var tally = SwitchSegmentBuilder.RelinkOrphanSegments(trees, "test");

            Assert.Equal(0, tally.Candidates);
            Assert.Equal(bps, tree.BranchPoints.Count);
        }

        // catches: the heal gluing a segment onto a different launch of the same craft
        // (persistentId is craft-baked; the launch guid is the identity).
        [Fact]
        public void Relink_ParentOfAnotherLaunch_IsLeftAlone()
        {
            RecordingTree tree = P1Tree(out _, out Recording segment);
            segment.RecordedVesselGuid = "g-other-launch";

            var tally = SwitchSegmentBuilder.RelinkOrphanSegments(new List<RecordingTree> { tree }, "test");

            Assert.Equal(0, tally.Relinked);
            Assert.Equal(1, tally.SkippedOtherLaunch);
            Assert.Null(segment.ParentBranchPointId);
        }

        // catches: the heal linking a segment to a flight that ends after the segment began
        // (not its past).
        [Fact]
        public void Relink_ParentEndingAfterSegmentStart_IsLeftAlone()
        {
            RecordingTree tree = P1Tree(out Recording transfer, out Recording segment);
            transfer.ExplicitEndUT = segment.StartUT + 60;

            var tally = SwitchSegmentBuilder.RelinkOrphanSegments(new List<RecordingTree> { tree }, "test");

            Assert.Equal(0, tally.Relinked);
            Assert.Equal(1, tally.SkippedParentAfterStart);
            Assert.Null(transfer.ChildBranchPointId);
        }

        // catches: the heal picking one of two genuinely separate ends.
        [Fact]
        public void Relink_TwoSeparateEnds_IsLeftAlone()
        {
            RecordingTree tree = P1Tree(out _, out Recording segment);
            var stray = Rec("stray", 42u, 500, 600);
            tree.Recordings[stray.RecordingId] = stray;

            var tally = SwitchSegmentBuilder.RelinkOrphanSegments(new List<RecordingTree> { tree }, "test");

            Assert.Equal(0, tally.Relinked);
            Assert.Equal(1, tally.SkippedNoUniqueParent);
            Assert.Null(segment.ParentBranchPointId);
        }

        // catches: the heal touching recordings that are not standalone switch segments:
        // the tree root, a recording with no switch stamp, a later chain piece of a split
        // segment, debris.
        [Fact]
        public void IsOrphanSwitchSegment_OnlyStandaloneStampedChainHeads()
        {
            RecordingTree tree = P1Tree(out _, out Recording segment);
            Assert.True(SwitchSegmentBuilder.IsOrphanSwitchSegment(tree, segment));
            Assert.False(SwitchSegmentBuilder.IsOrphanSwitchSegment(tree, tree.Recordings["ascent"]));
            Assert.False(SwitchSegmentBuilder.IsOrphanSwitchSegment(tree, tree.Recordings["injection"]));

            var root = Rec("root-seg", 42u, 0, 10);
            root.SwitchSegmentSessionId = "s";
            var rootTree = new RecordingTree { Id = "t2", RootRecordingId = "root-seg" };
            rootTree.Recordings[root.RecordingId] = root;
            Assert.False(SwitchSegmentBuilder.IsOrphanSwitchSegment(rootTree, root));

            var head = Rec("seg-head", 42u, 100, 200, "sc", 0);
            head.SwitchSegmentSessionId = "s";
            var tail = Rec("seg-tail", 42u, 200, 300, "sc", 1);
            tail.SwitchSegmentSessionId = "s";
            tree.Recordings[head.RecordingId] = head;
            tree.Recordings[tail.RecordingId] = tail;
            Assert.True(SwitchSegmentBuilder.IsOrphanSwitchSegment(tree, head));
            Assert.False(SwitchSegmentBuilder.IsOrphanSwitchSegment(tree, tail));

            segment.IsDebris = true;
            Assert.False(SwitchSegmentBuilder.IsOrphanSwitchSegment(tree, segment));
        }
    }
}
