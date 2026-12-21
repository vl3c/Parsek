using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// PREDICTED-DROP-LOST-AT-COMMIT-SELF-SUPERSEDE (save 46, Jool 2 fly-by): a committed probe row
    /// ending in a predicted tail is flown on through a switch continuation. The takeover drops the
    /// tail on the live copy only; the commit keeps the committed version-4 row whole and took only
    /// the child link, so the row kept its predicted tail past the continuation's start (all seven
    /// parent rows of the save). The commit now makes the link's predicted-part drop (design 5.4)
    /// on the kept row too, through the real <see cref="TreeCommitService.CommitTree"/>.
    /// </summary>
    public partial class SplitRuleV4JudgmentTests
    {
        private const double SwpTailEnd = 50000;

        /// <summary>A switch-link row (<see cref="SwRow"/>, UT 0 to 1000) whose ending is a predicted
        /// orbit to <see cref="SwpTailEnd"/>, the shape the finalizer leaves on a probe Parsek stopped
        /// watching.</summary>
        private static Recording SwpRowWithPredictedTail(string id, TerminalState terminal = TerminalState.Orbiting)
        {
            Recording r = SwRow(id, SwTransportPid, SwTransportGuid, 0, 1000);
            r.TerminalStateValue = terminal;
            r.OrbitSegments.Add(new OrbitSegment
            {
                startUT = 1000, endUT = SwpTailEnd, bodyName = "Kerbin", semiMajorAxis = 680000, eccentricity = 0.006,
                meanAnomalyAtEpoch = 1.0, epoch = 1000, isPredicted = true,
            });
            r.ExplicitEndUT = SwpTailEnd;
            r.TerminalPredicted = true;
            return r;
        }

        /// <summary><see cref="SwFlyOnAndCommit"/> with the takeover the real restore makes first
        /// (<c>TryTakeCommittedTreeForSpawnedVesselRestore</c>): the live copy's predicted ending is
        /// dropped at the switch UT, then the switch continuation is flown and committed.</summary>
        private static void SwpTakeOverFlyOnAndCommit(string treeId, string parentId, string segmentId, string bpId,
            double switchUT, double seconds)
        {
            RecordingTree live = LiveCopy(Stored(treeId));
            Recording parent = Stored(treeId).Recordings[parentId];
            foreach (Recording r in live.Recordings.Values)
            {
                Recording c = Stored(treeId).Recordings[r.RecordingId];
                r.VesselSnapshot = c.VesselSnapshot;
                r.GhostVisualSnapshot = c.GhostVisualSnapshot;
            }
            PredictedEndingTakeover.DropPredictedEndingForTakeover(live.Recordings[parentId], switchUT, "switch-link cell");
            var created = SwitchSegmentBuilder.CreateSwitchContinuationSegment(live, parentId, parent.VesselPersistentId,
                parent.VesselName, switchUT, SwitchSegmentEntryReason.TrackingStationFly, Guid.NewGuid(), Guid.NewGuid(),
                segmentId, bpId, ut => new TrajectoryPoint { ut = ut, altitude = 80000, bodyName = "Kerbin" },
                parent.VesselPersistentId);
            Assert.True(created.Created, created.FailureReason);
            Recording seg = live.Recordings[segmentId];
            FlyOn(seg, Build("x", switchUT, Lko(seconds)));
            seg.RecordedVesselGuid = parent.RecordedVesselGuid;
            seg.VesselSnapshot = parent.VesselSnapshot;
            seg.GhostVisualSnapshot = parent.GhostVisualSnapshot;
            Orbiting(seg, 680000, 0.006);
            seg.MergeState = MergeState.Immutable;
            Assert.True(TreeCommitService.CommitTree(live));
        }

        private static void AssertEndsAtItsLastFlownSample(Recording row, double lastFlown)
        {
            Assert.Equal(lastFlown, row.EndUT, 3);
            Assert.DoesNotContain(row.OrbitSegments, s => s.isPredicted && s.endUT > lastFlown + 1e-6);
            Assert.Equal(lastFlown, row.ExplicitEndUT, 3);
        }

        // The defect: the committed row keeps the predicted tail its live copy dropped, so it runs
        // 48,500 s past the continuation that flies its ship on.
        // catches: the commit keeping the committed row whole without the link's predicted drop
        // (fails on the code before the fix: EndUT 50000), or the drop touching the terminal fields
        // that 5.4 keeps as commit evidence.
        // Review of PR 3385: the row keeps its terminal fields (commit evidence), so a taken-over
        // predicted crash or touchdown must not play as an ending at the take-over point. It is a
        // linked old tip (LinkedOldTip, the predicate the chain append's old tip answers to), so the
        // past-end path plays no explosion.
        // catches: a Destroyed row exploding mid-air at its last flown sample, a predicted Landed
        // playing its touchdown there (both fail with the switch-link half of LinkedOldTip removed).
        [Theory]
        [InlineData(TerminalState.Orbiting)]
        [InlineData(TerminalState.Destroyed)]
        [InlineData(TerminalState.Landed)]
        public void SwitchLinkPredicted_TakenOverRow_EndsWhereItsContinuationTakesOver(TerminalState terminal)
        {
            CommitThroughTheRealPath(SwTree("tsp", "ship", SwpRowWithPredictedTail("ship", terminal)));
            CommittedListOptimizer.RunOptimizationPass();
            Recording ship = Stored("tsp").Recordings["ship"];
            Assert.Equal(SwpTailEnd, ship.EndUT, 3);

            SwpTakeOverFlyOnAndCommit("tsp", "ship", "ship-on", SwBp, 1500, 500);

            RecordingTree t = Stored("tsp");
            Assert.Same(ship, t.Recordings["ship"]);
            Assert.Equal(SwBp, ship.ChildBranchPointId);
            AssertEndsAtItsLastFlownSample(ship, 1000);
            Assert.True(ship.EndUT <= t.Recordings["ship-on"].StartUT);
            Assert.Equal(terminal, ship.TerminalStateValue);
            Assert.True(ship.TerminalPredicted);
            Assert.Contains(logLines, l => l.Contains("[RecordingStore]") && l.Contains("kept rec=ship drops its predicted part")
                && l.Contains("'ship-on'"));

            Assert.True(LinkedOldTip.Is(ship, t.Recordings.Values));
            Assert.True(RecordingChainQueries.IsLinkedOldTip(ship));
            Assert.False(GhostPlaybackEngine.ShouldPlayEndingEffectsAtPastEnd(
                new TrajectoryPlaybackFlags { endIsLinkedOldTip = RecordingChainQueries.IsLinkedOldTip(ship) }));
            Assert.False(RecordingChainQueries.IsLinkedOldTip(t.Recordings["ship-on"]));
        }

        // A row that already holds its link is organized (design 14.1): the next commit leaves it as
        // it is, a predicted tail a build before the fix kept included. It still plays no ending.
        // catches: a later commit trimming an organized committed row (review of PR 3385).
        [Fact]
        public void SwitchLinkPredicted_LinkedRowStillHoldingItsTail_IsLeftAsItIs()
        {
            CommitThroughTheRealPath(SwTree("tsp", "ship", SwRow("ship", SwTransportPid, SwTransportGuid, 0, 1000)));
            CommittedListOptimizer.RunOptimizationPass();
            SwFlyOnAndCommit("tsp", "ship", "ship-on", SwBp, 1500, 500, TerminalState.Orbiting);
            Recording ship = Stored("tsp").Recordings["ship"];
            Assert.Equal(SwBp, ship.ChildBranchPointId);
            // The shape save 46 holds: the linked row still ends in its predicted tail.
            ship.OrbitSegments.Add(new OrbitSegment
            {
                startUT = 1000, endUT = SwpTailEnd, bodyName = "Kerbin", semiMajorAxis = 680000, eccentricity = 0.006,
                meanAnomalyAtEpoch = 1.0, epoch = 1000, isPredicted = true,
            });
            ship.ExplicitEndUT = SwpTailEnd;
            ship.TerminalPredicted = true;
            ship.FilesDirty = false;
            logLines.Clear();

            SwFlyOnAndCommit("tsp", "ship-on", "ship-on2", "bp-switch2", 3000, 500, TerminalState.Orbiting);

            Recording after = Stored("tsp").Recordings["ship"];
            Assert.Equal(SwpTailEnd, after.EndUT, 3);
            Assert.Contains(after.OrbitSegments, s => s.isPredicted && s.endUT == SwpTailEnd);
            Assert.Equal(SwBp, after.ChildBranchPointId);
            Assert.DoesNotContain(logLines, l => l.Contains("rec=ship ") && l.Contains("predicted part"));
            Assert.True(LinkedOldTip.Is(after, Stored("tsp").Recordings.Values));
        }

        // A link to another ship (a staging, a kerbal) is no takeover: the row's own predicted ending
        // is its ship's ending and stays.
        // catches: the drop keyed on any link instead of a child that flies the ship on.
        [Theory]
        [InlineData(BranchPointType.JointBreak)]
        [InlineData(BranchPointType.Undock)]
        [InlineData(BranchPointType.EVA)]
        public void SwitchLinkPredicted_LinkToAnotherShip_KeepsThePredictedEnding(BranchPointType type)
        {
            CommitThroughTheRealPath(SwTree("tsw", "ship", SwpRowWithPredictedTail("ship")));
            CommittedListOptimizer.RunOptimizationPass();
            RecordingTree live = LiveCopy(Stored("tsw"));
            Recording child = SwRow("child", SwProbePid, SwProbeGuid, 1500, 300);
            child.ParentBranchPointId = "bp-x";
            live.AddOrReplaceRecording(child);
            live.BranchPoints.Add(new BranchPoint
            {
                Id = "bp-x", UT = 1500, Type = type,
                ParentRecordingIds = new List<string> { "ship" }, ChildRecordingIds = new List<string> { "child" },
            });
            live.Recordings["ship"].ChildBranchPointId = "bp-x";

            Assert.True(TreeCommitService.CommitTree(live));

            Recording ship = Stored("tsw").Recordings["ship"];
            Assert.Equal("bp-x", ship.ChildBranchPointId);
            Assert.Equal(SwpTailEnd, ship.EndUT, 3);
            Assert.Contains(ship.OrbitSegments, s => s.isPredicted && s.endUT == SwpTailEnd);
            Assert.Contains(logLines, l => l.Contains("kept rec=ship keeps its predicted part")
                && l.Contains("reason=no-child-flies-the-ship-on"));
        }

        // ------------------------------------------------------------------ the pure decision

        private static RecordingTree SwpPureTree(Recording parent, Recording child, BranchPointType type, double bpUT)
        {
            var t = new RecordingTree { Id = "tpure", TreeName = "tpure", RootRecordingId = parent.RecordingId };
            t.AddOrReplaceRecording(parent);
            t.AddOrReplaceRecording(child);
            parent.ChildBranchPointId = "bp-p";
            child.ParentBranchPointId = "bp-p";
            t.BranchPoints.Add(new BranchPoint
            {
                Id = "bp-p", UT = bpUT, Type = type,
                ParentRecordingIds = new List<string> { parent.RecordingId },
                ChildRecordingIds = new List<string> { child.RecordingId },
            });
            return t;
        }

        // catches: the drop cut anywhere but the row's last flown instant, or applied to a row whose
        // continuation starts after its end (the replay reached the ending; the live take-over after
        // the end keeps such a tail as recorded history).
        [Theory]
        [InlineData(BranchPointType.VesselSwitchContinuation, SwTransportPid, 1500.0, true, null)]
        [InlineData(BranchPointType.Dock, SwTransportPid, 1500.0, true, null)]
        [InlineData(BranchPointType.Dock, SwProbePid, 1500.0, false, "no-child-flies-the-ship-on")]
        [InlineData(BranchPointType.VesselSwitchContinuation, SwProbePid, 1500.0, true, null)]
        [InlineData(BranchPointType.VesselSwitchContinuation, SwTransportPid, SwpTailEnd, false, "continuation-starts-at-or-after-the-end")]
        [InlineData(BranchPointType.VesselSwitchContinuation, SwTransportPid, SwpTailEnd + 100, false, "continuation-starts-at-or-after-the-end")]
        public void DropPredictedPartPastContinuation_Decides(BranchPointType type, uint childPid, double bpUT,
            bool dropped, string keepReason)
        {
            Recording parent = SwpRowWithPredictedTail("par");
            Recording child = SwRow("kid", childPid, SwProbeGuid, bpUT, 300);
            RecordingTree t = SwpPureTree(parent, child, type, bpUT);

            string result = TreeCommitService.DropPredictedPartPastContinuation(t, t.BranchPoints[0], parent);

            Assert.Equal(dropped, result != null);
            if (dropped)
                AssertEndsAtItsLastFlownSample(parent, 1000);
            else
            {
                Assert.Equal(SwpTailEnd, parent.EndUT, 3);
                Assert.Contains(logLines, l => l.Contains("kept rec=par keeps its predicted part") && l.Contains("reason=" + keepReason));
            }
        }

        // catches: a log line or a write on the common row that has no predicted part.
        [Fact]
        public void DropPredictedPartPastContinuation_NoPredictedPart_DoesNothingQuietly()
        {
            Recording parent = SwRow("par", SwTransportPid, SwTransportGuid, 0, 1000);
            RecordingTree t = SwpPureTree(parent, SwRow("kid", SwTransportPid, SwTransportGuid, 1500, 300),
                BranchPointType.VesselSwitchContinuation, 1500);
            parent.FilesDirty = false;
            logLines.Clear();

            Assert.Null(TreeCommitService.DropPredictedPartPastContinuation(t, t.BranchPoints[0], parent));

            Assert.False(parent.FilesDirty);
            Assert.Equal(1000, parent.EndUT, 3);
            Assert.DoesNotContain(logLines, l => l.Contains("predicted part"));
        }
    }
}
