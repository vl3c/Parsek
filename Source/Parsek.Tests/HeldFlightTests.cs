using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The held flight (todo LOAD-UNREADABLE-FILE-DROPS-RECORDING, design-load-restores-the-save.md
    /// 4.4): the pure decisions, the node the holder keeps, and the career rows, which are filed
    /// once at the hold and not again at the return. The load and save path as a whole is
    /// <c>ParsekScenarioOnLoadStepOrderTests.HeldFlight_*</c>.
    /// </summary>
    [Collection("Sequential")]
    public class HeldFlightTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();
        private readonly string saveRoot;
        private readonly GameScenes originalScene;
        private readonly bool priorStoreSuppress;

        public HeldFlightTests()
        {
            originalScene = HighLogic.LoadedScene;
            priorStoreSuppress = RecordingStore.SuppressLogging;
            ParsekLog.ResetTestOverrides();
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ResetAll();
            KspStatePatcher.SuppressUnityCallsForTesting = true;
            RecordingStore.SuppressLogging = false;
            SidecarLockRetry.HeldByAnotherProgramForTesting = p => false;
            HighLogic.LoadedScene = GameScenes.SPACECENTER;
            saveRoot = Path.Combine(Path.GetTempPath(), "parsek-held-rows-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(saveRoot);
            RecordingPaths.SaveRootOverrideForTesting = saveRoot;
        }

        public void Dispose()
        {
            HighLogic.LoadedScene = originalScene;
            RecordingPaths.SaveRootOverrideForTesting = null;
            try { Directory.Delete(saveRoot, true); } catch { }
            ResetAll();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            RecordingStore.SuppressLogging = priorStoreSuppress;
        }

        private static void ResetAll()
        {
            RecordingStore.ResetForTesting();
            GameStateStore.ResetForTesting();
            MilestoneStore.ResetForTesting();
            GameStateRecorder.ResetForTesting();
            Ledger.ResetForTesting();
            LedgerOrchestrator.ResetForTesting();
            EffectiveState.ResetCachesForTesting();
            KspStatePatcher.ResetForTesting();
            ParsekScenario.ResetInstanceForTesting();
            ParsekScenario.ClearPendingQuickloadResumeContext();
            ParsekScenario.ClearRestoredQuicksaveTreeFactsForTesting();
            ParsekScenario.ClearFreshRecordingAfterDiscardForTesting();
            ParsekScenario.pendingActiveTreeResumeRewindSave = null;
            RewindContext.ResetForTesting();
            RevertDetector.ResetForTesting();
            SidecarLockRetry.ResetForTesting();
            VesselSpawner.ResetMaterializedSourceVesselExistsOverrideForTesting();
        }

        private static GameAction[] ContractRows() =>
            Ledger.Actions.Where(a => a.Type == GameActionType.ContractComplete).ToArray();

        // The contract the flight completed is KSP's already. At the hold it becomes one career
        // row of no flight, so the load's walk keeps the pay; the flight's own commit at the
        // return finds that row and pays nothing again, also after the row went through the save.
        [Fact]
        public void CareerRows_FiledOnceAtTheHold_NotAgainAtTheReturn()
        {
            PendingTreeSlot.StashPendingTree(UnwritableFlightMemberTests.Flight(), PendingTreeState.Limbo);
            ConfigNode saved = UnwritableFlightMemberTests.Save();
            string path = UnwritableFlightMemberTests.TrajectoryPath("rec_rocket");
            byte[] good = File.ReadAllBytes(path);
            RecordingStore.ResetForTesting();
            RecordingPaths.SaveRootOverrideForTesting = saveRoot;
            Recording rocket = UnwritableFlightMemberTests.Flight().Recordings["rec_rocket"];
            var done = new GameStateEvent
            {
                ut = (rocket.StartUT + rocket.EndUT) / 2.0, eventType = GameStateEventType.ContractCompleted,
                key = "guid-held", detail = "title=Orbit;fundsReward=1000;repReward=2;sciReward=3",
                recordingId = "rec_rocket",
            };
            GameStateStore.AddEvent(ref done);
            Assert.True(done.captureSequence > 0);

            File.WriteAllBytes(path, new byte[] { 1, 2, 3 });
            Assert.False(ParsekScenario.TryRestoreActiveTreeNode(saved, EarlyLoadKind.Cold, loadedSceneIsFlight: true));
            InertRecordingTrees.Entry entry = Assert.Single(InertRecordingTrees.Entries);
            Assert.Equal("active", entry.HeldFlightKind);
            GameAction filed = Assert.Single(ContractRows());
            Assert.True(string.IsNullOrEmpty(filed.RecordingId));
            Assert.Equal(1000f, filed.FundsReward);
            Assert.Equal(done.captureSequence, filed.CaptureSequence);

            // The save carries the row and the node; the next load is a new one.
            ConfigNode node = entry.Node;
            var rowParent = new ConfigNode("ROOT");
            filed.SerializeInto(rowParent);
            Ledger.ResetForTesting();
            Ledger.AddAction(GameAction.DeserializeFrom(rowParent.nodes[0]));
            InertRecordingTrees.BeginLoad();
            InertRecordingTrees.SetAside(node, InertRecordingTrees.HeldFlightReasonPrefix + "earlier-load");
            File.WriteAllBytes(path, good);
            VesselSpawner.SetMaterializedSourceVesselExistsOverrideForTesting(pid => false);

            var scenario = new ParsekScenario();
            ParsekScenario.SetInstanceForTesting(scenario);
            scenario.ReturnHeldFlights(new ConfigNode("SCENARIO"), rocket.EndUT + 100.0, 0.0, uninstallGapArmed: false);

            Assert.Equal(0, InertRecordingTrees.Count);
            Assert.Equal(3, Assert.Single(RecordingStore.CommittedTrees).Recordings.Count);
            Assert.Equal(filed.CaptureSequence, Assert.Single(ContractRows()).CaptureSequence);
            Assert.Contains(logLines, l => l.Contains("[HeldFlight]") && l.Contains("Flight returned as its own mission"));
        }

        // Some row keys name the recording, so a row filed for no flight has another key than the
        // returning flight's row of the same capture.
        [Theory]
        [InlineData(GameActionType.ScienceLabEarning)]
        [InlineData(GameActionType.StrategyScienceDebit)]
        [InlineData(GameActionType.ContractComplete)]
        public void ARowOfNoFlight_IsTheSameCaptureAsTheReturningFlightsRow(GameActionType type)
        {
            GameAction Row(string rec, long capture, float amount) => new GameAction
            {
                Type = type, UT = 20.0, RecordingId = rec, ContractId = "c", ScienceAwarded = amount, Cost = amount,
                CaptureSequence = capture, HasEventCaptureIdentity = true,
            };
            Ledger.AddAction(Row(null, 5, 12f));

            Assert.Empty(LedgerOrchestrator.DeduplicateAgainstLedger(new List<GameAction> { Row("rec_rocket", 5, 12f) }));
            Assert.Single(LedgerOrchestrator.DeduplicateAgainstLedger(new List<GameAction> { Row("rec_rocket", 6, 12f) }));

            // Two flights' own rows of one capture number stay apart where the key names the flight.
            if (type == GameActionType.ContractComplete) return;
            Ledger.ResetForTesting();
            Ledger.AddAction(Row("rec_other", 5, 12f));
            Assert.Single(LedgerOrchestrator.DeduplicateAgainstLedger(new List<GameAction> { Row("rec_rocket", 5, 12f) }));
        }

        [Fact]
        public void IsRootUnreadable_Table()
        {
            RecordingTree tree = UnwritableFlightMemberTests.Flight();
            Recording root = tree.Recordings["rec_rocket"];
            bool With(string reason)
            {
                root.SidecarLoadFailed = true;
                root.SidecarLoadFailureReason = reason;
                return ParsekScenario.IsRootUnreadable(tree, out _);
            }
            Assert.False(ParsekScenario.IsRootUnreadable(tree, out _));
            Assert.True(With("magic-mismatch"));
            Assert.True(With("exception:IOException"));
            Assert.False(With("generation-mismatch"));
            root.MergeState = MergeState.NotCommitted;
            Assert.False(With("magic-mismatch"));
            root.MergeState = MergeState.Immutable;
            root.Points.Clear();
            Assert.False(With("trajectory-missing"));
            // Another member that cannot be read is not the root: the per-recording keep has it.
            root.SidecarLoadFailed = false;
            tree.Recordings["rec_fairing"].SidecarLoadFailed = true;
            tree.Recordings["rec_fairing"].SidecarLoadFailureReason = "magic-mismatch";
            Assert.False(ParsekScenario.IsRootUnreadable(tree, out _));
            Assert.False(ParsekScenario.IsRootUnreadable(null, out _));
        }

        [Fact]
        public void DecideHeldFlightWait_EachConditionAloneHolds()
        {
            string Wait(int which, double clock = 100.0) => ParsekScenario.DecideHeldFlightWait(
                which == 1, which == 2, which == 3, which == 4, which == 5, which == 6, clock, which != 7);
            Assert.Null(Wait(0));
            for (int i = 1; i <= 7; i++)
                Assert.False(string.IsNullOrEmpty(Wait(i)));
            Assert.NotNull(Wait(0, 0.0));
            Assert.NotNull(Wait(0, double.NaN));
        }

        [Theory]
        [InlineData(true, true, 100.0, (int)HeldShipEnd.LaterMissionHasIt)]
        [InlineData(true, false, 5.0, (int)HeldShipEnd.LaterMissionHasIt)]
        [InlineData(false, true, 100.0, (int)HeldShipEnd.AdoptWorldShip)]
        [InlineData(false, true, 5.0, (int)HeldShipEnd.AdoptWorldShip)]
        [InlineData(false, false, 5.0, (int)HeldShipEnd.SpawnAtEnd)]
        [InlineData(false, false, 40.0, (int)HeldShipEnd.Gone)]
        [InlineData(false, false, 100.0, (int)HeldShipEnd.Gone)]
        public void DecideHeldShipEnd_Table(bool later, bool inWorld, double clockUT, int expected)
        {
            Assert.Equal((HeldShipEnd)expected, ParsekScenario.DecideHeldShipEnd(later, inWorld, clockUT, 40.0));
        }

        // The holder: marker swapped, everything else verbatim; a release forgets the ids of that
        // entry only, and a put-back restores them.
        [Fact]
        public void Holder_HoldReleasePutBack()
        {
            ConfigNode Tree(string id, string rec)
            {
                var node = new ConfigNode("RECORDING_TREE");
                node.AddValue("id", id);
                node.AddValue("treeName", id);
                node.AddValue("isActive", "True");
                node.AddValue("unknownKey", "kept");
                node.AddNode("RECORDING").AddValue("recordingId", rec);
                return node;
            }
            ConfigNode source = Tree("t1", "r1");
            InertRecordingTrees.Entry one = InertRecordingTrees.HoldFlight(source, "active", "magic-mismatch");
            InertRecordingTrees.HoldFlight(Tree("t2", "r2"), "pending", "magic-mismatch");
            Assert.Equal("True", source.GetValue("isActive"));
            Assert.Null(one.Node.GetValue("isActive"));
            Assert.Equal("active", one.Node.GetValue(InertRecordingTrees.HeldFlightKey));
            Assert.Equal("kept", one.Node.GetValue("unknownKey"));
            Assert.True(one.HeldThisLoad);
            Assert.Equal("held-flight-magic-mismatch", one.Reason);
            Assert.Null(InertRecordingTrees.TakeLoadNotice());
            Assert.False(InertRecordingTrees.HoldsUnreadableCommittedTree("t1"));

            Assert.True(InertRecordingTrees.Release(one));
            Assert.False(InertRecordingTrees.ContainsTreeId("t1"));
            Assert.False(InertRecordingTrees.ContainsRecordingId("r1"));
            Assert.True(InertRecordingTrees.ContainsRecordingId("r2"));
            InertRecordingTrees.PutBack(one);
            Assert.True(InertRecordingTrees.ContainsRecordingId("r1"));
            Assert.Equal(2, InertRecordingTrees.Count);
        }
    }
}
