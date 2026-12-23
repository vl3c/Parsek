using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Discarding a switch segment that changed nothing keeps a separation another ship of the same
    /// flight had while the segment was open (GAP3-2 of PROJECT-REVIEW-2026-12-22): the discard
    /// removes only the branch points new since the switch that name a recording it removes. A
    /// branch point joining the segment and another ship (that ship docking to the segment's vessel)
    /// names a removed recording and goes; the other ship's link to it is repaired.
    /// </summary>
    [Collection("Sequential")]
    public class SwitchDiscardKeepsOtherShipSplitTests : IDisposable
    {
        private const string TreeId = "osb";
        private readonly List<string> logLines = new List<string>();
        private readonly string saveRoot;
        private readonly GameScenes originalScene;

        public SwitchDiscardKeepsOtherShipSplitTests()
        {
            originalScene = HighLogic.LoadedScene;
            ResetAll();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            saveRoot = Path.Combine(Path.GetTempPath(), "parsek-osb-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(saveRoot);
            RecordingPaths.SaveRootOverrideForTesting = saveRoot;
            HighLogic.LoadedScene = GameScenes.SPACECENTER;
        }

        public void Dispose()
        {
            HighLogic.LoadedScene = originalScene;
            RecordingPaths.SaveRootOverrideForTesting = null;
            try { Directory.Delete(saveRoot, true); } catch { }
            ResetAll();
        }

        private static void ResetAll()
        {
            ParsekScenario.SetInstanceForTesting(null);
            LedgerOrchestrator.ResetForTesting();
            RecordingStore.ResetForTesting();
            MilestoneStore.ResetForTesting();
            GameStateStore.ResetForTesting();
            RewindContext.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            RecordingStore.SuppressLogging = true;
            GameStateStore.SuppressLogging = true;
            RecordingSidecarStore.SkipSidecarCurrencyCheckForTesting = true;
        }

        private static Recording Rec(string id, string parentBp = null, string childBp = null,
            string session = null, uint pid = 0)
        {
            var rec = new Recording
            {
                RecordingId = id, TreeId = TreeId, VesselName = id, VesselPersistentId = pid,
                ExplicitStartUT = 100.0, ExplicitEndUT = 200.0,
                ParentBranchPointId = parentBp, ChildBranchPointId = childBp,
                SwitchSegmentSessionId = session,
                RecordingFormatVersion = RecordingStore.CurrentRecordingFormatVersion,
                RecordingSchemaGeneration = RecordingStore.CurrentRecordingSchemaGeneration,
            };
            rec.Points.Add(new TrajectoryPoint
            { ut = 100.0, bodyName = "Kerbin", altitude = 90000.0, rotation = UnityEngine.Quaternion.identity });
            rec.Points.Add(new TrajectoryPoint
            { ut = 200.0, bodyName = "Kerbin", altitude = 90000.0, rotation = UnityEngine.Quaternion.identity });
            return rec;
        }

        private static BranchPoint Bp(string id, BranchPointType type, double ut, string[] parents, params string[] children)
            => new BranchPoint
            {
                Id = id, UT = ut, Type = type,
                ParentRecordingIds = parents.ToList(),
                ChildRecordingIds = children.ToList(),
            };

        /// <summary>
        /// Ship T (switched to, segment segT) and ship M of one flight. While the segment is open M
        /// breaks up into pieceM1 and pieceM2 (a branch point with rewind point rpM).
        /// </summary>
        private static RecordingTree FlightWithOtherShipSplit(Guid sessionId, out ParsekScenario scenario)
        {
            scenario = new ParsekScenario
            {
                RewindPoints = new List<RewindPoint>(),
                RecordingSupersedes = new List<RecordingSupersedeRelation>(),
                LedgerTombstones = new List<LedgerTombstone>(),
            };
            ParsekScenario.SetInstanceForTesting(scenario);

            var tree = new RecordingTree
            {
                Id = TreeId, TreeName = TreeId, BranchPoints = new List<BranchPoint>(),
                RootRecordingId = "shipT", ActiveRecordingId = "segT",
            };
            foreach (var rec in new[]
            {
                Rec("shipT", childBp: "bpSwitch", pid: 10u),
                Rec("segT", parentBp: "bpSwitch", session: sessionId.ToString("D"), pid: 10u),
                Rec("shipM", childBp: "bpSplitM", pid: 20u),
                Rec("pieceM1", parentBp: "bpSplitM", pid: 21u),
                Rec("pieceM2", parentBp: "bpSplitM", pid: 22u),
            })
                tree.AddOrReplaceRecording(rec);
            tree.BranchPoints.Add(Bp("bpSwitch", BranchPointType.VesselSwitchContinuation, 150.0,
                new[] { "shipT" }, "segT"));
            var split = Bp("bpSplitM", BranchPointType.Breakup, 160.0, new[] { "shipM" }, "pieceM1", "pieceM2");
            split.RewindPointId = "rpM";
            tree.BranchPoints.Add(split);

            scenario.RewindPoints.Add(new RewindPoint
            {
                RewindPointId = "rpM",
                BranchPointId = "bpSplitM",
                UT = 160.0,
                SessionProvisional = true,
                CreatingSessionId = null,
                ChildSlots = new List<ChildSlot>
                {
                    new ChildSlot { SlotIndex = 0, OriginChildRecordingId = "pieceM1", Controllable = true },
                    new ChildSlot { SlotIndex = 1, OriginChildRecordingId = "pieceM2", Controllable = true },
                },
            });

            scenario.ArmSwitchSegmentSession(new SwitchSegmentSession
            {
                SessionId = sessionId, IntentId = Guid.NewGuid(),
                EntryReason = SwitchSegmentEntryReason.MapSwitchTo,
                TreeId = tree.Id, ParentRecordingId = "shipT", ActiveSegmentRecordingId = "segT",
                SwitchUT = 150.0, PreSessionBranchPointIds = new List<string>(),
            });
            return tree;
        }

        private static void Discard()
        {
            SwitchSegmentAttempts.TryDiscardActiveSwitchSegmentAttempt(
                LedgerOrchestrator.PreserveIrreversibleLiveGameplayOnDiscard,
                LedgerOrchestrator.PreserveIrreversibleRestoreAttemptTailsOnDiscard,
                VesselNameStore.ForgetLegsOfScopedDiscard,
                out string _);
        }

        private static void AssertOtherShipSplitIntact(RecordingTree tree)
        {
            BranchPoint split = tree.BranchPoints.SingleOrDefault(b => b.Id == "bpSplitM");
            Assert.NotNull(split);
            Assert.Equal("rpM", split.RewindPointId);
            Assert.Equal(new[] { "shipM" }, split.ParentRecordingIds);
            Assert.Equal(new[] { "pieceM1", "pieceM2" }, split.ChildRecordingIds);
            Assert.Equal("bpSplitM", tree.Recordings["shipM"].ChildBranchPointId);
            Assert.Equal("bpSplitM", tree.Recordings["pieceM1"].ParentBranchPointId);
            Assert.Equal("bpSplitM", tree.Recordings["pieceM2"].ParentBranchPointId);
        }

        // catches: the scoped discard removing every branch point new since the switch, so another
        // ship's separation, its links and its rewind point went with the discarded segment.
        [Fact]
        public void OtherShipsSeparationDuringTheSegment_SurvivesTheDiscard()
        {
            RecordingTree tree = FlightWithOtherShipSplit(Guid.NewGuid(), out _);
            PendingTreeSlot.StashPendingTree(tree);

            Discard();

            // The segment and its own branch point are gone.
            Assert.False(tree.Recordings.ContainsKey("segT"));
            Assert.DoesNotContain(tree.BranchPoints, b => b.Id == "bpSwitch");
            Assert.Null(tree.Recordings["shipT"].ChildBranchPointId);
            // Ship M's separation stays, linked both ways.
            AssertOtherShipSplitIntact(tree);
            Assert.Contains(logLines, l => l.Contains("[SwitchSegment]")
                && l.Contains("kept 1 branch point(s) made since the switch") && l.Contains("ids=[bpSplitM]"));
        }

        // The whole player path: discard, save the flight, load it through the same code the game
        // uses (the tree and the rewind points), then commit it with the real commit.
        [Fact]
        public void OtherShipsSeparation_SurvivesDiscardSaveLoadAndCommit_AndItsRewindPointIsPromoted()
        {
            RecordingTree tree = FlightWithOtherShipSplit(Guid.NewGuid(), out ParsekScenario scenario);
            PendingTreeSlot.StashPendingTree(tree);

            Discard();
            Assert.Null(scenario.ActiveSwitchSegmentSession);

            // Save: the flight's tree and the scenario's rewind staging state.
            var saved = new ConfigNode("PARSEK");
            ParsekScenario.SaveTreeRecordings(saved);
            InvokeScenarioNodeMethod(scenario, "SaveRewindStagingState", saved);
            Assert.Contains(saved.GetNodes("RECORDING_TREE"), ParsekScenario.IsPendingTreeNode);

            // Load into a fresh store and scenario.
            RecordingStore.ResetForTesting();
            RecordingSidecarStore.SkipSidecarCurrencyCheckForTesting = true;
            var loadedScenario = new ParsekScenario();
            ParsekScenario.SetInstanceForTesting(loadedScenario);
            InvokeScenarioNodeMethod(loadedScenario, "LoadRewindStagingState", saved);
            Assert.True(ParsekScenario.TryRestorePendingTreeNode(saved));
            RecordingTree loaded = PendingTreeSlot.PendingTree;
            Assert.NotNull(loaded);
            Assert.NotSame(tree, loaded);
            AssertOtherShipSplitIntact(loaded);
            Assert.False(loaded.Recordings.ContainsKey("segT"));

            RewindPoint rp = loadedScenario.RewindPoints.Single(r => r.RewindPointId == "rpM");
            Assert.True(rp.SessionProvisional);

            Assert.True(TreeCommitService.CommitPendingTree());

            RecordingTree committed = RecordingStore.FindCommittedTreeById(TreeId);
            Assert.NotNull(committed);
            AssertOtherShipSplitIntact(committed);
            Assert.False(rp.SessionProvisional);
            Assert.Null(rp.CreatingSessionId);
            Assert.Contains(logLines, l => l.Contains("[Rewind]") && l.Contains("promoted normal staging rp=rpM"));
        }

        // The opposite case: ship M docks to T while T's segment is open. The dock names the removed
        // segment and the merged child, so it goes; M keeps its Docked ending (it did dock), its
        // link to the removed dock is cleared and it is marked to be written again; no branch point
        // left names a recording that is gone.
        [Fact]
        public void OtherShipDockedToTheSegment_TheDockGoes_AndTheOtherShipsLinkIsRepaired()
        {
            var sessionId = Guid.NewGuid();
            RecordingTree tree = FlightWithOtherShipSplit(sessionId, out _);
            // Replace M's breakup with a dock into the segment.
            tree.BranchPoints.RemoveAll(b => b.Id == "bpSplitM");
            tree.Recordings.Remove("pieceM1");
            tree.Recordings.Remove("pieceM2");
            Recording shipM = tree.Recordings["shipM"];
            shipM.ChildBranchPointId = "bpDock";
            shipM.TerminalStateValue = TerminalState.Docked;
            shipM.FilesDirty = false;
            tree.Recordings["segT"].ChildBranchPointId = "bpDock";
            tree.AddOrReplaceRecording(Rec("dockedTM", parentBp: "bpDock", pid: 10u));
            tree.BranchPoints.Add(Bp("bpDock", BranchPointType.Dock, 170.0,
                new[] { "segT", "shipM" }, "dockedTM"));
            PendingTreeSlot.StashPendingTree(tree);

            Discard();

            Assert.False(tree.Recordings.ContainsKey("segT"));
            Assert.False(tree.Recordings.ContainsKey("dockedTM"));
            Assert.DoesNotContain(tree.BranchPoints, b => b.Id == "bpDock");
            Assert.Null(shipM.ChildBranchPointId);
            Assert.True(shipM.FilesDirty);
            Assert.Equal(TerminalState.Docked, shipM.TerminalStateValue);
            foreach (var bp in tree.BranchPoints)
            {
                foreach (string id in bp.ParentRecordingIds.Concat(bp.ChildRecordingIds))
                    Assert.True(tree.Recordings.ContainsKey(id), $"bp {bp.Id} names missing {id}");
            }
            foreach (var rec in tree.Recordings.Values)
            {
                if (rec.ChildBranchPointId != null)
                    Assert.Contains(tree.BranchPoints, b => b.Id == rec.ChildBranchPointId);
                if (rec.ParentBranchPointId != null)
                    Assert.Contains(tree.BranchPoints, b => b.Id == rec.ParentBranchPointId);
            }
        }

        // The dock case where M had broken up earlier, before the switch: M's link goes back to that
        // earlier breakup it kept flying past.
        [Fact]
        public void OtherShipDockedToTheSegment_AfterAnEarlierBreakup_GetsTheEarlierBranchBack()
        {
            var sessionId = Guid.NewGuid();
            RecordingTree tree = FlightWithOtherShipSplit(sessionId, out ParsekScenario scenario);
            // M's breakup is from before the switch (in the baseline); then M docks to the segment.
            scenario.ActiveSwitchSegmentSession.PreSessionBranchPointIds.Add("bpSplitM");
            Recording shipM = tree.Recordings["shipM"];
            shipM.ChildBranchPointId = "bpDock";
            tree.Recordings["segT"].ChildBranchPointId = "bpDock";
            tree.AddOrReplaceRecording(Rec("dockedTM", parentBp: "bpDock", pid: 10u));
            tree.BranchPoints.Add(Bp("bpDock", BranchPointType.Dock, 170.0,
                new[] { "segT", "shipM" }, "dockedTM"));
            PendingTreeSlot.StashPendingTree(tree);

            Discard();

            Assert.DoesNotContain(tree.BranchPoints, b => b.Id == "bpDock");
            Assert.Equal("bpSplitM", shipM.ChildBranchPointId);
            Assert.Contains(tree.BranchPoints, b => b.Id == "bpSplitM" && b.RewindPointId == "rpM");
        }

        // Degenerate: the segment recording already left the tree, so the subtree walk owns nothing.
        // The switch branch point still names it and must go with its parent's link; the other
        // ship's separation stays.
        [Fact]
        public void SegmentRecordingAlreadyGone_ItsSwitchBranchPointStillGoes_TheOtherShipsSplitStays()
        {
            RecordingTree tree = FlightWithOtherShipSplit(Guid.NewGuid(), out _);
            tree.Recordings.Remove("segT");
            PendingTreeSlot.StashPendingTree(tree);

            Discard();

            Assert.DoesNotContain(tree.BranchPoints, b => b.Id == "bpSwitch");
            Assert.Null(tree.Recordings["shipT"].ChildBranchPointId);
            AssertOtherShipSplitIntact(tree);
        }

        [Fact]
        public void Narrow_KeepsOnlyTheSessionBranchPointsNamingARemovedRecording()
        {
            var authored = new HashSet<string>(StringComparer.Ordinal) { "bpSwitch", "bpSplitM", "bpDock" };
            var naming = new HashSet<string>(StringComparer.Ordinal) { "bpSwitch", "bpDock", "bpOld" };

            HashSet<string> narrowed = SwitchSegmentAttempts.NarrowSessionBranchPointsToDiscardedRecordings(
                authored, naming, "t", "s");

            Assert.Equal(new[] { "bpDock", "bpSwitch" }, narrowed.OrderBy(x => x, StringComparer.Ordinal));
            Assert.Contains(logLines, l => l.Contains("[SwitchSegment]") && l.Contains("ids=[bpSplitM]"));
            Assert.Empty(SwitchSegmentAttempts.NarrowSessionBranchPointsToDiscardedRecordings(null, naming, "t", "s"));
            Assert.Empty(SwitchSegmentAttempts.NarrowSessionBranchPointsToDiscardedRecordings(authored, null, "t", "s"));
        }

        private static void InvokeScenarioNodeMethod(ParsekScenario scenario, string name, ConfigNode node)
        {
            MethodInfo method = typeof(ParsekScenario).GetMethod(
                name, BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.NotNull(method);
            method.Invoke(scenario, new object[] { node });
        }
    }
}
