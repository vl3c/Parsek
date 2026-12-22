using System;
using System.Collections.Generic;
using System.IO;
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
        [InlineData(30.0, true)]  // into its flight: still before any docking with it
        [InlineData(70.0, false)] // after its end at UT 60: the world may hold the joined ship
        public void PlainRewind_ClearsTheMarkOnlyWhenItLandsBeforeTheDocking(double landingUT, bool cleared)
        {
            Recording lander = RunUndoneDocking("PlainRewind", markInSave: true,
                arm: () => RewindContext.SetAdjustedUT(landingUT), out _);
            Assert.Equal(cleared ? null : DockedId, lander.TerminalSpawnSupersededByRecordingId);
        }

        [Theory]
        [InlineData(5.0, 15.0, false, true)]
        [InlineData(60.0, 70.0, false, true)]        // at the end; the save knows no docking
        [InlineData(55.0, 65.0, true, false)]        // docked between the landing and the save
        [InlineData(45.0, 55.0, true, true)]         // a mark an older save left behind
        [InlineData(61.0, 71.0, false, false)]
        [InlineData(double.NaN, double.NaN, false, false)]
        public void RewindLandsBeforeDocking_Cells(
            double landingUT, double saveClockUT, bool saveCarriesMark, bool expected)
        {
            Recording lander = TreeOf("undone-dock-tree", LanderId, 4242).Recordings[LanderId];
            Assert.Equal(expected, RewindSpawnScope.RewindLandsBeforeDocking(
                lander, landingUT, saveClockUT, saveCarriesMark));
        }

        [Fact]
        public void RewindLandsBeforeDocking_APredictedTailIsNotTheEnd()
        {
            // Recorded to UT 60, predicted on to 500: the player may have flown over the tail and
            // docked at 200.
            Recording lander = TreeOf("undone-dock-tree", LanderId, 4242).Recordings[LanderId];
            lander.ExplicitEndUT = 500.0;
            lander.TerminalPredicted = true;
            lander.OrbitSegments.Add(new OrbitSegment { startUT = 60.0, endUT = 500.0, isPredicted = true, bodyName = "Kerbin" });
            Assert.True(RewindSpawnScope.RewindLandsBeforeDocking(lander, 30.0, 40.0, false));
            Assert.False(RewindSpawnScope.RewindLandsBeforeDocking(lander, 300.0, 310.0, false));
        }

        [Fact]
        public void ReFlyStart_KeepsTheMarkOfADockingWhoseMissionTheLoadDetached()
        {
            // The docking mission is committed and its tree is the rewind point's active one, saved
            // before the docking: the active-tree restore detaches the committed copy until the
            // bundle restore puts it back.
            RecordingTree docking = TreeOf("dock-tree", "dock-root", 9999);
            string saveRoot = Path.Combine(Path.GetTempPath(), "parsek-undone-dock-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(saveRoot);
            RecordingPaths.SaveRootOverrideForTesting = saveRoot;
            try
            {
                ConfigNode active = null;
                Recording lander = RunUndoneDocking("ReFlyStart", markInSave: false,
                    arm: () =>
                    {
                        WriteSidecars(docking.Recordings["dock-root"]);
                        active = ActiveNodeOf(docking);
                        docking.AddOrReplaceRecording(TreeOf("dock-tree", DockedId, 9999).Recordings[DockedId]);
                        Commit(docking);
                    },
                    out List<string> rows, extraSaveNode: () => active);

                Assert.DoesNotContain(rows, r => r.StartsWith("threw "));
                Assert.Contains(logLines, l => l.Contains("TryRestoreActiveTreeNode: removed committed tree")
                    && l.Contains("id=dock-tree"));
                Assert.Equal(DockedId, lander.TerminalSpawnSupersededByRecordingId);
            }
            finally
            {
                RecordingPaths.SaveRootOverrideForTesting = null;
                try { Directory.Delete(saveRoot, true); } catch { }
            }
        }

        [Fact]
        public void ReFlyStart_OfTheMarkedShipsOwnMission_ClearsTheSessionsCopyToo()
        {
            // The session's tree is a copy that replaces the committed one at the merge.
            string saveRoot = Path.Combine(Path.GetTempPath(), "parsek-undone-dock-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(saveRoot);
            RecordingPaths.SaveRootOverrideForTesting = saveRoot;
            try
            {
                Recording sessionCopy = null;
                Recording lander = RunUndoneDocking("ReFlyStart", markInSave: false,
                    arm: () => WriteSidecars(RecordingStore.CommittedRecordings.First(r => r.RecordingId == LanderId)),
                    out _, landerTreeActiveInSave: true,
                    afterLoad: () => PendingTreeSlot.PendingTree?.Recordings.TryGetValue(LanderId, out sessionCopy));

                Assert.Null(lander.TerminalSpawnSupersededByRecordingId);
                Assert.NotNull(sessionCopy);
                Assert.NotSame(lander, sessionCopy);
                Assert.Null(sessionCopy.TerminalSpawnSupersededByRecordingId);
            }
            finally
            {
                RecordingPaths.SaveRootOverrideForTesting = null;
                try { Directory.Delete(saveRoot, true); } catch { }
            }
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
            string kind, bool markInSave, Action arm, out List<string> rows,
            Func<ConfigNode> extraSaveNode = null, bool landerTreeActiveInSave = false, Action afterLoad = null)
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
                if (landerTreeActiveInSave)
                    saved.GetNode("RECORDING_TREE").AddValue("isActive", "True");
                if (extraSaveNode != null)
                    saved.AddNode(extraSaveNode());
                if (kind == "ReFlyStart")
                    ArmReFlyInvoke();
            };
            shape.SaveNode = () => saved;
            shape.AfterLoad = () =>
            {
                Assert.Contains(lander, RecordingStore.CommittedRecordings);
                afterLoad?.Invoke();
            };
            try
            {
                rows = RunScenario(shape);
            }
            finally
            {
                RewindInvoker.FlightReadyProbeOverrideForTesting = null;
                RewindInvoker.DeferUntilFlightReadyOverrideForTesting = null;
            }
            return lander;
        }

        /// <summary>What <c>RewindInvoker.StartInvoke</c> parks before its load; the post-load stops
        /// at the wait for the flight, after the bundle restore.</summary>
        private static void ArmReFlyInvoke()
        {
            RewindInvokeContext.SessionId = "sess-undone-dock";
            RewindInvokeContext.Selected = new ChildSlot { SlotIndex = 0, OriginChildRecordingId = "probe" };
            RewindInvokeContext.RewindPoint = new RewindPoint
            {
                RewindPointId = "rp-undone-dock", UT = 100.0,
                ChildSlots = new List<ChildSlot> { RewindInvokeContext.Selected }
            };
            RewindInvokeContext.CapturedBundle = ReconciliationBundle.Capture();
            RewindInvokeContext.HasCapturedBundle = true;
            RewindInvoker.FlightReadyProbeOverrideForTesting = () => false;
            RewindInvoker.DeferUntilFlightReadyOverrideForTesting = (action, path) => { };
        }

        private static ConfigNode ActiveNodeOf(RecordingTree tree)
        {
            var node = new ConfigNode("RECORDING_TREE");
            tree.Save(node);
            node.AddValue("isActive", "True");
            return node;
        }

        private static void WriteSidecars(Recording rec)
        {
            Recording onDisk = Recording.DeepClone(rec);
            onDisk.SidecarEpoch = rec.SidecarEpoch - 1;
            Assert.True(RecordingSidecarStore.SaveRecordingFilesToPathsForTesting(
                onDisk,
                RecordingPaths.ResolveSaveScopedPath(RecordingPaths.BuildTrajectoryRelativePath(rec.RecordingId)),
                RecordingPaths.ResolveSaveScopedPath(RecordingPaths.BuildVesselSnapshotRelativePath(rec.RecordingId)),
                RecordingPaths.ResolveSaveScopedPath(RecordingPaths.BuildGhostSnapshotRelativePath(rec.RecordingId)),
                incrementEpoch: true));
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
