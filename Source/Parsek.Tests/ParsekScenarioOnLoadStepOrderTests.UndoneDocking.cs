using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// todo DOCK-MARK-SURVIVES-UNDONE-DOCK: a docking marks the committed ship it absorbs in
    /// memory at once. A load that lands before the docking keeps the committed rows from memory,
    /// so it drops the mark too, or no replay ever puts the ship back at the end of its flight.
    /// </summary>
    public partial class ParsekScenarioOnLoadStepOrderTests
    {
        private const string LanderId = "undone-dock-lander";
        private const string LanderGuid = "0123456789abcdef0123456789abcdef";
        private const string DockedId = "docked-stack-of-the-undone-flight";

        [Theory]
        [InlineData("StockRevert")]
        [InlineData("QuickloadFlight")]
        [InlineData("ReFlyStart")]
        public void LoadBeforeTheDocking_PutsTheShipBackIntoPlay(string kind)
        {
            Recording lander = RunUndoneDocking(kind, markInSave: false, arm: null, out List<string> rows);

            Assert.DoesNotContain(rows, r => r.StartsWith("threw "));
            Assert.Null(lander.TerminalSpawnSupersededByRecordingId);
            Assert.Equal("spawn", Decide(lander));
        }

        [Fact]
        public void LoadThatHoldsTheDocking_KeepsTheMark()
        {
            // The loaded save was written after the docking (and the docking flight was discarded
            // in place): its world holds the joined ship, so a spawn would be a duplicate.
            Recording lander = RunUndoneDocking("StockRevert", markInSave: true, arm: null, out _);
            Assert.Equal(DockedId, lander.TerminalSpawnSupersededByRecordingId);
        }

        [Fact]
        public void CommittedDocking_KeepsTheMark()
        {
            Recording lander = RunUndoneDocking("StockRevert", markInSave: false,
                arm: () => Commit(TreeOf("dock-tree", DockedId, 9999)), out _);
            Assert.Equal(DockedId, lander.TerminalSpawnSupersededByRecordingId);
        }

        [Fact]
        public void InSessionSceneChange_KeepsTheMark()
        {
            // Leaving to the Space Center undoes nothing, even with a save from before the docking.
            Recording lander = RunUndoneDocking("InSessionOther", markInSave: false, arm: null, out _);
            Assert.Equal(DockedId, lander.TerminalSpawnSupersededByRecordingId);
        }

        [Fact]
        public void DiscardReFly_ReadsTheRewindPointsSave()
        {
            // An autosave during the attempt can have written the mark into the persistent save
            // this load reads; the world is the rewind point's.
            Recording lander = RunUndoneDocking("DiscardReFly", markInSave: true,
                arm: () => ParsekScenario.ParkRestoredWorldSaveInventory(
                    SaveOf(TreeOf("undone-dock-tree", LanderId, 4242)),
                    RewindSpawnScope.RestoredWorldContextDiscardReFly, null),
                out _);
            Assert.Null(lander.TerminalSpawnSupersededByRecordingId);
        }

        // The clock decides on a plain rewind; it also heals a mark an older save already holds.
        [Theory]
        [InlineData(5.0, true)]   // before the ship's launch at UT 10: flown again from its start
        [InlineData(30.0, false)] // into its flight
        public void PlainRewind_ClearsTheMarkOnlyWhenItLandsBeforeTheShipsFlight(double landingUT, bool cleared)
        {
            Recording lander = RunUndoneDocking("PlainRewind", markInSave: true,
                arm: () => RewindContext.SetAdjustedUT(landingUT), out _);
            Assert.Equal(cleared ? null : DockedId, lander.TerminalSpawnSupersededByRecordingId);
        }

        [Fact]
        public void PlainRewind_KeepsAMarkTheStashedFlightStillOwns()
        {
            // The docking flight waits in the pending slot: a merge commits it.
            Recording lander = TreeOf("undone-dock-tree", LanderId, 4242).Recordings[LanderId];
            lander.TerminalSpawnSupersededByRecordingId = DockedId;
            PendingTreeSlot.StashPendingTree(TreeOf("flight-tree", DockedId, 9999));

            Assert.Equal(0, ParsekScenario.ClearDockMarksUndoneByRewind(new List<Recording> { lander }, 5.0));
            Assert.Equal(DockedId, lander.TerminalSpawnSupersededByRecordingId);
        }

        [Theory]
        [InlineData(null, false, true, "None")]
        [InlineData("x", true, true, "TargetExists")]
        [InlineData("x", false, false, "WorldHoldsTheDocking")]
        [InlineData("x", false, true, "Clear")]
        public void ClassifyDanglingSupersedeMark_Cells(string by, bool exists, bool predates, string expected)
        {
            Assert.Equal(expected,
                TreeCommitService.ClassifyDanglingSupersedeMark(by, exists, predates).ToString());
        }

        /// <summary>
        /// Mission 1 left the lander in orbit and is committed; mission 2 docked to it, so its row
        /// is marked and the docking flight's tree is stashed; then the load of
        /// <paramref name="kind"/> runs. Returns the lander's row after it.
        /// </summary>
        private Recording RunUndoneDocking(
            string kind, bool markInSave, Action arm, out List<string> rows)
        {
            Recording lander = null;
            ConfigNode saved = null;
            Scenario shape = Scenarios().First(s => s.Kind == kind);
            Action armKind = shape.Arm;
            shape.Arm = () =>
            {
                RecordingTree tree = TreeOf("undone-dock-tree", LanderId, 4242);
                lander = tree.Recordings[LanderId];
                Commit(tree);
                Assert.Equal("spawn", Decide(lander));
                if (!markInSave)
                    saved = SaveOf(tree);
                Assert.Equal(1, TreeCommitService.MarkTerminalSpawnSupersededByDockMerge(
                    4242, LanderGuid, 9999, DockedId));
                if (markInSave)
                    saved = SaveOf(tree);
                if (kind == "StockRevert")
                    PendingTreeSlot.StashPendingTree(TreeOf("flight-tree", DockedId, 9999));
                armKind?.Invoke();
                arm?.Invoke();
            };
            shape.SaveNode = () => saved;
            shape.AfterLoad = () => Assert.Contains(lander, RecordingStore.CommittedRecordings);
            rows = RunScenario(shape);
            return lander;
        }

        private static void Commit(RecordingTree tree)
        {
            RecordingStore.AddCommittedTreeForTesting(tree);
            foreach (Recording rec in tree.Recordings.Values)
                if (!RecordingStore.CommittedRecordings.Contains(rec))
                    RecordingStore.AddCommittedInternal(rec);
        }

        private static ConfigNode SaveOf(RecordingTree tree)
        {
            var node = new ConfigNode("SCENARIO");
            tree.Save(node.AddNode("RECORDING_TREE"));
            return node;
        }

        private static RecordingTree TreeOf(string treeId, string recordingId, uint pid)
        {
            var snap = new ConfigNode("VESSEL");
            snap.AddValue("sit", "ORBITING");
            var rec = new Recording
            {
                RecordingId = recordingId, TreeId = treeId, VesselName = recordingId,
                VesselPersistentId = pid, RecordedVesselGuid = pid == 4242 ? LanderGuid : null,
                ExplicitStartUT = 10.0, ExplicitEndUT = 60.0,
                TerminalStateValue = TerminalState.Orbiting, VesselSnapshot = snap
            };
            rec.Points.Add(new TrajectoryPoint { ut = 10.0, altitude = 100000.0, bodyName = "Kerbin" });
            rec.Points.Add(new TrajectoryPoint { ut = 60.0, altitude = 100000.0, bodyName = "Kerbin" });
            var tree = new RecordingTree { Id = treeId, TreeName = treeId, RootRecordingId = recordingId };
            tree.Recordings[recordingId] = rec;
            return tree;
        }

        private static string Decide(Recording rec)
        {
            var d = GhostPlaybackLogic.ShouldSpawnAtRecordingEnd(rec, false);
            return d.needsSpawn ? "spawn" : d.reason;
        }
    }
}
