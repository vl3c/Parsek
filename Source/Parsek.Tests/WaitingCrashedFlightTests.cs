using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// A flight all of whose ships were destroyed waits in the pending slot, undecided, while the
    /// player stays in the scene (design 5.4 game rule 11). These pin what may not happen to it
    /// there: another flight's finish must not overwrite it, a save must not bring it back as a
    /// question once it is on the timeline, and what the player does with another ship saves it.
    /// </summary>
    [Collection("Sequential")]
    public class WaitingCrashedFlightTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();
        private readonly GameScenes originalScene;

        public WaitingCrashedFlightTests()
        {
            originalScene = HighLogic.LoadedScene;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            ResetAll();
            RecordingSidecarStore.SkipSidecarCurrencyCheckForTesting = true;
            HighLogic.LoadedScene = GameScenes.SPACECENTER;
            AutoMerge(true);
        }

        public void Dispose()
        {
            HighLogic.LoadedScene = originalScene;
            ResetAll();
            ParsekLog.ResetTestOverrides();
        }

        private static void ResetAll()
        {
            RecordingStore.ResetForTesting();
            RewindContext.ResetForTesting();
            ParsekScenario.ResetInstanceForTesting();
            LedgerOrchestrator.ResetForTesting();
            Ledger.ResetForTesting();
            GameStateStore.ResetForTesting();
            MilestoneStore.ResetForTesting();
            CommittedTreeRestoreAttempt.ResetForTesting();
            Parsek.Logistics.RouteEventLog.ResetForTesting();
            RevertDetector.ResetForTesting();
            ParsekSettings.CurrentOverrideForTesting = null;
            ParsekScenario.SetCachedAutoMergeForTesting(false);
            ParsekScenario.ScheduleActiveTreeRestoreOnFlightReady = ParsekScenario.ActiveTreeRestoreMode.None;
            ParsekFlight.restoringActiveTree = false;
        }

        private static void AutoMerge(bool on) =>
            ParsekSettings.CurrentOverrideForTesting = new ParsekSettings { autoMerge = on };

        private static RecordingTree Flight(
            string id, double startUT, double endUT, TerminalState? terminal = TerminalState.Destroyed, uint pid = 0)
        {
            var tree = new RecordingTree
            {
                Id = "tree-" + id,
                TreeName = "Flight " + id,
                RootRecordingId = "rec-" + id,
                ActiveRecordingId = "rec-" + id,
            };
            var rec = new Recording
            {
                RecordingId = "rec-" + id,
                TreeId = tree.Id,
                VesselName = "Ship " + id,
                VesselPersistentId = pid,
                TerminalStateValue = terminal,
                ExplicitStartUT = startUT,
                ExplicitEndUT = endUT,
            };
            rec.Points.Add(new TrajectoryPoint { ut = startUT, bodyName = "Kerbin", altitude = 100 });
            rec.Points.Add(new TrajectoryPoint { ut = endUT, bodyName = "Kerbin", altitude = 500 });
            tree.AddOrReplaceRecording(rec);
            return tree;
        }

        private static bool Committed(string id) =>
            RecordingStore.FindCommittedTreeById("tree-" + id) != null;

        private bool Logged(string tag, params string[] texts) =>
            logLines.Exists(l => l.Contains("[" + tag + "]") && texts.All(l.Contains));

        private static ConfigNode SaveNode()
        {
            var node = new ConfigNode("PARSEK_SCENARIO");
            ParsekScenario.SaveTreeRecordings(node);
            return node;
        }

        private static void AddTreeNode(ConfigNode node, RecordingTree tree, string marker)
        {
            ConfigNode treeNode = node.AddNode("RECORDING_TREE");
            tree.Save(treeNode);
            if (marker != null)
                treeNode.AddValue(marker, "True");
        }

        // ================= the flight is never overwritten =================

        // catches: flight A crashes, the player flies ship B and quits to the main menu; B's
        // finish took A's place in the slot and A was gone from the missions list.
        [Fact]
        public void LeavingWithAnotherShipsFlight_KeepsTheCrashedFlight()
        {
            TreeCommitService.StashPendingTree(Flight("a", 100, 150));
            var host = new FakeMergeFlowHost { activeTree = Flight("b", 160, 300, TerminalState.Landed) };
            var flow = new ParsekFlightMergeFlow(host);

            flow.FinalizeTreeOnSceneChangeForCallback(GameScenes.MAINMENU);

            Assert.True(Committed("a"));
            Assert.Equal("tree-b", PendingTreeSlot.PendingTree?.Id);
        }

        // catches: the second crash of one scene overwriting the first.
        [Fact]
        public void SecondCrash_KeepsTheFirstFlight()
        {
            TreeCommitService.StashPendingTree(Flight("a", 100, 150));

            TreeCommitService.StashPendingTree(Flight("b", 160, 300));

            Assert.True(Committed("a"));
            Assert.False(Committed("b"));
            Assert.Equal("tree-b", PendingTreeSlot.PendingTree?.Id);
        }

        // ================= the question does not come back =================

        // catches: a save with the crashed flight pending beside a live one, loaded at the Space
        // Center: the crashed flight stayed parked, was saved as pending for ever and asked its
        // Merge / Discard question at every flight entry.
        [Fact]
        public void ParkedFlight_IsCommittedOutsideFlight_AndNoLaterSaveBringsItBack()
        {
            var exitSave = new ConfigNode("PARSEK_SCENARIO");
            AddTreeNode(exitSave, Flight("a", 100, 150), "isPending");
            AddTreeNode(exitSave, Flight("b", 160, 300, TerminalState.Landed), "isActive");

            Assert.True(ParsekScenario.TryRestoreActiveTreeNode(exitSave));
            Assert.True(ParsekScenario.TryRestorePendingTreeNode(exitSave, activeTreeRestoredFromSave: true));
            ParsekScenario.AutoCommitPendingTreeOutsideFlight("scene-exit");

            Assert.True(Committed("b"));
            Assert.True(Committed("a"));
            Assert.False(PendingTreeSlot.HasSavedPendingTreeDuringActiveRestore);
            ConfigNode[] saved = SaveNode().GetNodes("RECORDING_TREE");
            Assert.DoesNotContain(saved, ParsekScenario.IsPendingTreeNode);
            Assert.Equal(2, saved.Length);
        }

        // catches: a save written while the loop ran keeps asking.
        [Fact]
        public void SavedPendingCopyOfACommittedFlight_IsNotRestored()
        {
            RecordingTree a = Flight("a", 100, 150);
            RecordingStore.AddCommittedTreeForTesting(a);
            foreach (Recording r in a.Recordings.Values)
                RecordingStore.AddCommittedInternal(r);
            var node = new ConfigNode("PARSEK_SCENARIO");
            AddTreeNode(node, Flight("a", 100, 150), "isPending");

            Assert.False(ParsekScenario.TryRestorePendingTreeNode(node));

            Assert.False(PendingTreeSlot.HasPendingTree);
        }

        // ================= the player goes on with another ship =================

        private (FakeMergeFlowHost host, ParsekFlightMergeFlow flow) Flow(bool revertOnOffer = false)
        {
            HighLogic.LoadedScene = GameScenes.FLIGHT;
            var host = new FakeMergeFlowHost { RevertOnOffer = revertOnOffer };
            return (host, new ParsekFlightMergeFlow(host));
        }

        // catches: the crashed flight staying in the slot when the player does something with the
        // ship stock handed over, which held that ship's own mission back for the whole scene.
        [Theory]
        [InlineData(true, false, "Flight saved to the timeline. Revert will no longer remove it.")]
        [InlineData(false, false, "Flight saved to the timeline.")]
        [InlineData(true, true, "Flight saved to the timeline.")]
        public void ChangeOnAnotherShip_SavesTheCrashedFlight_WithOneMessage(
            bool revertOnOffer, bool leavesFlightScene, string expected)
        {
            RecordingTree a = Flight("a", 100, 150);
            TreeCommitService.StashPendingTree(a);
            var (_, flow) = Flow(revertOnOffer);
            var shown = new List<string>();
            ParsekLog.ScreenMessageSinkForTesting = (m, d) => shown.Add(m);

            Assert.True(flow.TrySaveWaitingFlight("recording start", leavesFlightScene));

            Assert.False(PendingTreeSlot.HasPendingTree);
            Assert.Same(a, RecordingStore.FindCommittedTreeById("tree-a"));
            Assert.Equal(new[] { expected }, shown);
            Assert.Equal(TerminalState.Destroyed, a.Recordings["rec-a"].TerminalStateValue);
            Assert.True(Logged("Flight", "Waiting flight saved before the player goes on", "id=tree-a",
                "trigger=recording start"));
            Assert.True(Logged("LedgerOrchestrator", "NotifyLedgerTreeCommitted: tree='Flight a'"));
        }

        // The slot is free afterwards, and that is what the committed-tree restore of the other
        // ship asks for. The other flight of that ship is untouched.
        [Fact]
        public void SavingTheCrashedFlight_LeavesTheOtherShipsMissionAlone()
        {
            RecordingTree b = Flight("b", 10, 50, TerminalState.Landed, pid: 77);
            RecordingStore.AddCommittedTreeForTesting(b);
            foreach (Recording r in b.Recordings.Values)
                RecordingStore.AddCommittedInternal(r);
            TreeCommitService.StashPendingTree(Flight("a", 100, 150, pid: 88));
            var (_, flow) = Flow();

            Assert.True(flow.TrySaveWaitingFlight("recording start"));

            Assert.True(ParsekFlight.TryFindCommittedTreeForSpawnedVessel(
                RecordingStore.CommittedTrees, 77, out RecordingTree owner, out string recId));
            Assert.Same(b, owner);
            Assert.Equal("rec-b", recId);
            Assert.Single(b.Recordings);
        }

        // catches: what the other ship earned before its recording started going to the crashed
        // flight. Science the crashed flight took is its own; later science stays unclaimed.
        [Fact]
        public void SavingTheCrashedFlight_FilesOnlyItsOwnScience()
        {
            GameStateRecorder.PendingScienceSubjects.Clear();
            TreeCommitService.StashPendingTree(Flight("a", 100, 150));
            GameStateRecorder.PendingScienceSubjects.Add(new PendingScienceSubject
            { subjectId = "own", science = 1, subjectMaxValue = 5, captureUT = 140, recordingId = "rec-a" });
            GameStateRecorder.PendingScienceSubjects.Add(new PendingScienceSubject
            { subjectId = "later", science = 1, subjectMaxValue = 5, captureUT = 200, recordingId = "" });
            var (_, flow) = Flow();

            Assert.True(flow.TrySaveWaitingFlight("recording start"));

            Assert.Contains(Ledger.Actions, x => x.SubjectId == "own" && x.RecordingId == "rec-a");
            Assert.DoesNotContain(Ledger.Actions, x => x.SubjectId == "later");
            Assert.Equal("later", Assert.Single(GameStateRecorder.PendingScienceSubjects).subjectId);
            GameStateRecorder.PendingScienceSubjects.Clear();
        }

        // Mirror cases: each owner of the decision keeps the flight waiting.
        [Theory]
        [InlineData(true, PendingTreeState.Finalized, false, false, false, false, true, false, "Save")]
        [InlineData(false, PendingTreeState.Finalized, false, false, false, false, true, false, "NothingWaits")]
        [InlineData(true, PendingTreeState.Limbo, false, false, false, false, true, false, "NothingWaits")]
        [InlineData(true, PendingTreeState.LimboVesselSwitch, false, false, false, false, true, true, "NothingWaits")]
        [InlineData(true, PendingTreeState.Finalized, true, false, false, false, true, false, "FlightLive")]
        [InlineData(true, PendingTreeState.Finalized, false, true, false, false, true, false, "FlightLive")]
        [InlineData(true, PendingTreeState.Finalized, false, false, true, false, true, false, "ReFlyLive")]
        [InlineData(true, PendingTreeState.Finalized, false, false, true, false, true, true, "ReFlyLive")]
        [InlineData(true, PendingTreeState.Finalized, false, false, false, true, true, false, "QuestionOpen")]
        [InlineData(true, PendingTreeState.Finalized, false, false, false, false, false, false, "AutoMergeOff")]
        [InlineData(true, PendingTreeState.Finalized, false, false, false, true, false, true, "Save")]
        public void DecideWaitingFlightSave_Table(
            bool hasPending, PendingTreeState state, bool activeTree, bool restore, bool reFly,
            bool questionOpen, bool autoMerge, bool playerChoseMerge, string expected)
        {
            Assert.Equal(expected, ParsekFlightMergeFlow.DecideWaitingFlightSave(
                hasPending, state, activeTree, restore, reFly, questionOpen, autoMerge, playerChoseMerge).ToString());
        }

        [Theory]
        [InlineData("marker")]
        [InlineData("invoke")]
        [InlineData("journal")]
        [InlineData("automerge-off")]
        public void OwnedOrUnaskedFlight_KeepsWaiting_AndTheLogSaysWhy(string owner)
        {
            var scenario = new ParsekScenario();
            ParsekScenario.SetInstanceForTesting(scenario);
            string reason = "ReFlyLive";
            if (owner == "marker") scenario.ActiveReFlySessionMarker = new ReFlySessionMarker { TreeId = "tree-x" };
            else if (owner == "invoke") RewindInvokeContext.Pending = true;
            else if (owner == "journal") scenario.ActiveMergeJournal = new MergeJournal { JournalId = "j" };
            else { AutoMerge(false); reason = "AutoMergeOff"; }
            try
            {
                TreeCommitService.StashPendingTree(Flight("a", 100, 150));
                var (_, flow) = Flow();

                Assert.False(flow.TrySaveWaitingFlight("recording start"));

                Assert.Equal("tree-a", PendingTreeSlot.PendingTree?.Id);
                Assert.False(Committed("a"));
                Assert.True(Logged("Flight", "Waiting flight not saved", "reason=" + reason));
            }
            finally
            {
                RewindInvokeContext.Clear();
            }
        }

        // An idle look: nothing was saved, so a revert still removes the flight.
        [Fact]
        public void RevertWhileItWaits_RemovesTheCrashedFlight()
        {
            TreeCommitService.StashPendingTree(Flight("a", 100, 150));

            PendingTreeSlot.UnstashPendingTreeOnRevert();

            Assert.False(PendingTreeSlot.HasPendingTree);
            Assert.False(Committed("a"));
        }

        [Theory]
        [InlineData("Save", false, false, "Settled")]
        [InlineData("AutoMergeOff", false, false, "AskFirst")]
        [InlineData("Save", true, false, "None")]
        [InlineData("Save", false, true, "None")]
        [InlineData("AutoMergeOff", false, true, "None")]
        [InlineData("NothingWaits", false, false, "None")]
        [InlineData("FlightLive", false, false, "None")]
        [InlineData("ReFlyLive", false, false, "None")]
        [InlineData("QuestionOpen", false, false, "None")]
        public void DecideWaitingFlightSwitch_Table(
            string save, bool targetIsFlownShip, bool stockWillRefuse, string expected)
        {
            var read = (ParsekFlightMergeFlow.WaitingFlightSave)Enum.Parse(
                typeof(ParsekFlightMergeFlow.WaitingFlightSave), save);
            Assert.Equal(expected, Patches.MapFocusObjectOnSelectPatch.DecideWaitingFlightSwitch(
                read, targetIsFlownShip, stockWillRefuse).ToString());
        }

        // catches: the crashed flight is a switch segment whose session is still armed; `]` took the
        // segment's own case and saved it, though a cycle press is only a look.
        [Fact]
        public void ACyclePress_IsOnlyALook_AlsoWithASwitchSessionArmed()
        {
            HighLogic.LoadedScene = GameScenes.FLIGHT;
            ParsekFlight flight = BackgroundRecorderCharacterizationSupport.Alive<ParsekFlight>();
            Assert.False(Patches.MapFocusObjectOnSelectPatch.CycleOnlyLooks(flight));
            Assert.False(Patches.MapFocusObjectOnSelectPatch.CycleOnlyLooks(null));

            TreeCommitService.StashPendingTree(Flight("a", 100, 150));
            foreach (bool autoMerge in new[] { true, false })
            {
                AutoMerge(autoMerge);
                Assert.True(Patches.MapFocusObjectOnSelectPatch.CycleOnlyLooks(flight));
            }

            // It is asked before the cases that save, and only for a cycle press.
            string code = SourceScanText.ReadCode(SourcePath("../Patches/MapFocusObjectOnSelectPatch.cs"));
            int take = code.IndexOf("PreSwitchTake TryTakePreSwitch(", StringComparison.Ordinal);
            int look = code.IndexOf("else if (CycleOnlyLooks(ParsekFlight.Instance))", take, StringComparison.Ordinal);
            int cases = code.IndexOf("DecidePreSwitchDialogAction(", take, StringComparison.Ordinal);
            Assert.True(take >= 0 && look > take && cases > look);
        }

        // ================= the slot =================

        [Fact]
        public void SlotTakeover_LogsAndTellsThePlayer()
        {
            var shown = new List<string>();
            ParsekLog.ScreenMessageSinkForTesting = (m, d) => shown.Add(m);
            TreeCommitService.StashPendingTree(Flight("a", 100, 150));

            TreeCommitService.StashPendingTree(Flight("b", 160, 300), PendingTreeState.Limbo);

            Assert.True(Committed("a"));
            Assert.Equal(PendingTreeState.Limbo, PendingTreeSlot.PendingTreeStateValue);
            Assert.Equal(new[] { TreeCommitService.FlightSavedMessage }, shown);
            Assert.True(Logged("RecordingStore", "Pending slot taken over: the waiting flight is committed first",
                "id=tree-a", "id=tree-b"));
        }

        // catches: with auto-merge off A waits while B flies; a revert then saved A although it undoes
        // both, because B's finish takes the slot before the revert's load drops what is in it.
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void ARevertUndoesTheWaitingFlightToo(bool autoMerge)
        {
            AutoMerge(autoMerge);
            TreeCommitService.StashPendingTree(Flight("a", 100, 150));
            RevertDetector.SetPendingForTesting(RevertKind.Prelaunch);

            TreeCommitService.StashPendingTree(Flight("b", 160, 300));

            Assert.False(Committed("a"));
            Assert.Equal("tree-b", PendingTreeSlot.PendingTree?.Id);
            Assert.True(Logged("RecordingStore", "a revert (Prelaunch) undoes the waiting flight too", "id=tree-a"));
            PendingTreeSlot.UnstashPendingTreeOnRevert();
            Assert.Empty(RecordingStore.CommittedTrees);
        }

        // A Limbo tree is a flight too; the state of the waiting one does not matter.
        [Fact]
        public void SlotTakeover_KeepsAFlightThatWaitedForItsRestore()
        {
            TreeCommitService.StashPendingTree(Flight("a", 100, 150, terminal: null), PendingTreeState.Limbo);

            TreeCommitService.StashPendingTree(Flight("b", 160, 300));

            Assert.True(Committed("a"));
        }

        [Fact]
        public void SlotTakeover_NewerViewOfTheSameFlight_ReplacesIt()
        {
            TreeCommitService.StashPendingTree(Flight("a", 100, 150));
            RecordingTree newer = Flight("a", 100, 180);

            TreeCommitService.StashPendingTree(newer);

            Assert.Same(newer, PendingTreeSlot.PendingTree);
            Assert.False(Committed("a"));
        }

        [Fact]
        public void SlotTakeover_DuringAReFly_ParksInsteadOfCommitting()
        {
            ParsekScenario.SetInstanceForTesting(new ParsekScenario
            { ActiveReFlySessionMarker = new ReFlySessionMarker { TreeId = "tree-b" } });
            TreeCommitService.StashPendingTree(Flight("a", 100, 150));

            TreeCommitService.StashPendingTree(Flight("b", 160, 300));

            Assert.False(Committed("a"));
            Assert.Equal("tree-a", PendingTreeSlot.SavedPendingTreeDuringActiveRestore?.Id);
            Assert.Equal("tree-b", PendingTreeSlot.PendingTree?.Id);
            ConfigNode[] saved = SaveNode().GetNodes("RECORDING_TREE");
            Assert.Contains(saved, n => n.GetValue("id") == "tree-a" && ParsekScenario.IsPendingTreeNode(n));
        }

        // The mirror of the declined copy: a pending copy that flew on is no repeat.
        [Fact]
        public void SavedPendingCopyThatFlewOn_IsRestored()
        {
            RecordingTree a = Flight("a", 100, 150, TerminalState.Landed);
            RecordingStore.AddCommittedTreeForTesting(a);
            foreach (Recording r in a.Recordings.Values)
                RecordingStore.AddCommittedInternal(r);
            RecordingTree flownOn = Flight("a", 100, 150);
            flownOn.BranchPoints.Add(new BranchPoint { Id = "bp-new", UT = 120 });
            var node = new ConfigNode("PARSEK_SCENARIO");
            AddTreeNode(node, flownOn, "isPending");

            Assert.True(ParsekScenario.TryRestorePendingTreeNode(node));

            Assert.Equal("tree-a", PendingTreeSlot.PendingTree?.Id);
        }

        // ================= wiring =================

        // The change that saves the flight is recorded: the save and the restore run inside the
        // start itself, and a kerbal stepping out branches off the ship that was just taken back.
        [Fact]
        public void EveryStart_SavesTheWaitingFlightFirst()
        {
            string start = SourceScanText.ReadCode(SourcePath("ParsekFlight.RecorderSession.cs"));
            int at = start.IndexOf("public void StartRecording(", StringComparison.Ordinal);
            int save = start.IndexOf("SaveWaitingFlightAndContinueShip(", at, StringComparison.Ordinal);
            int bind = start.IndexOf("recorder = new FlightRecorder()", at, StringComparison.Ordinal);
            Assert.True(at >= 0 && save > at && bind > save);

            string split = SourceScanText.ReadCode(SourcePath("ParsekFlightSplitBrancher.cs"));
            int eva = split.IndexOf("void OnCrewOnEva(", StringComparison.Ordinal);
            int evaSave = split.IndexOf("SaveWaitingFlightAndContinueShip(", eva, StringComparison.Ordinal);
            int branch = split.IndexOf("StopRecordingForChainBoundary()", eva, StringComparison.Ordinal);
            Assert.True(eva >= 0 && evaSave > eva && branch > evaSave);
        }

        // The raw write drops whatever the slot holds, so only the guarded one may call it.
        [Fact]
        public void EveryStash_GoesThroughTheGuard()
        {
            string root = System.IO.Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "Parsek");
            var callers = new List<string>();
            foreach (string file in System.IO.Directory.GetFiles(root, "*.cs", System.IO.SearchOption.AllDirectories))
            {
                string name = System.IO.Path.GetFileName(file);
                string dir = System.IO.Path.GetFileName(System.IO.Path.GetDirectoryName(file));
                if (dir == "InGameTests" || !SourceTextCache.ReadAllText(file).Contains("PendingTreeSlot.StashPendingTree("))
                    continue;
                if (SourceScanText.ReadCode(file).Contains("PendingTreeSlot.StashPendingTree("))
                    callers.Add(name);
            }
            Assert.Equal(new[] { "TreeCommitService.WaitingFlight.cs" }, callers);
        }

        private static string SourcePath(string file) => System.IO.Path.Combine(
            AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "Parsek", "Controllers", file);
    }
}
