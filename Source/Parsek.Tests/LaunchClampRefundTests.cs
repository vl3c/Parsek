using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// LAUNCH-CLAMP-REFUND-UNLEDGERED: stock cleans the launch clamps up a minute into the
    /// flight and pays 200 for each inside <c>ProtoVessel.Clean</c>. No recording owns a clamp,
    /// so no commit books it: each refund is its own untagged row at once, at stock's amount,
    /// and the flight's commit check does not count it. A vessel the flight records keeps the
    /// flight's tag and gets no row here.
    /// </summary>
    [Collection("Sequential")]
    public class LaunchClampRefundTests : IDisposable
    {
        private const double UT = 286928823.6;
        private const string LiveRec = "rec-live";
        private const string Route = "proto-vessel-clean";
        private readonly List<string> logLines = new List<string>();

        public LaunchClampRefundTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            GameStateRecorder.ResetForTesting();
            RecordingStore.SuppressLogging = true;
            KspStatePatcher.SuppressUnityCallsForTesting = true;
            GameStateStore.SuppressLogging = true;
            GameStateStore.ResetForTesting();
            LedgerOrchestrator.ResetForTesting();
            PostWalkActionReconciler.SetResourceTrackingAvailabilityForTesting(
                fundsTracked: true, scienceTracked: null, reputationTracked: null);
            RecordingStore.ResetForTesting();
            RecoveryDispatchScope.ResetForTesting();
            ParsekScenario.ResetInstanceForTesting();
            GameStateRecorder.TagResolverForTesting = () => LiveRec;
            GameStateRecorder.HasLiveRecorderProviderForTesting = () => true;
            GameStateRecorder.HasActiveUncommittedTreeProviderForTesting = () => true;
        }

        public void Dispose()
        {
            LedgerTimelineSignal.OnTimelineDataChanged = null;
            DeferredLiveRecalc.ResetForTesting();
            RecoveryDispatchScope.ResetForTesting();
            GameStateRecorder.ResetForTesting();
            RecordingStore.ResetForTesting();
            LedgerOrchestrator.ResetForTesting();
            KspStatePatcher.ResetForTesting();
            RecordingStore.SuppressLogging = false;
            GameStateStore.ResetForTesting();
            ParsekScenario.ResetInstanceForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private static RecoveredVesselIdentity Clamp(uint pid)
        {
            return RecoveredVesselIdentity.FromRawName(
                "Station Lab Debris", new Guid((int)pid, 0, 0, new byte[8]).ToString("N"), pid);
        }

        // The stock order inside one ProtoVessel.Clean: Parsek's onVesselRecovered handler, then
        // stock's payment, whose FundsChanged reaches the recorder's Emit.
        private static GameStateEvent CleanOneClamp(uint pid, double before, bool outsideTheFlight)
        {
            RecoveryDispatchScope.Open(Clamp(pid), pid, Route, outsideTheFlight);
            if (ParsekScenario.ShouldBookRecoveryFundsInFlight(pid, RecoveryDispatchScope.CurrentIsOutsideTheFlight))
                LedgerOrchestrator.OnVesselRecoveryFunds(
                    UT, Clamp(pid), quick: true, vesselType: VesselType.Debris,
                    payoutContext: null, dispatchPersistentId: pid,
                    outsideTheFlight: RecoveryDispatchScope.CurrentIsOutsideTheFlight);
            var evt = new GameStateEvent
            {
                ut = UT,
                eventType = GameStateEventType.FundsChanged,
                key = LedgerOrchestrator.VesselRecoveryReasonKey,
                valueBefore = before,
                valueAfter = before + 200.0
            };
            GameStateRecorder.Emit(ref evt, "FundsChanged");
            LedgerOrchestrator.OnRecoveryFundsEventRecorded(
                evt, RecoveryDispatchScope.CurrentIsOutsideTheFlight);
            RecoveryDispatchScope.Close(Route);
            return evt;
        }

        private static List<GameAction> RecoveryRows()
        {
            return Ledger.Actions.Where(a =>
                a.Type == GameActionType.FundsEarning && a.FundsSource == FundsEarningSource.Recovery).ToList();
        }

        [Theory]
        [InlineData(true, false, false, false, true)]
        [InlineData(true, true, false, false, false)]
        [InlineData(true, false, true, false, false)]
        [InlineData(false, false, false, false, false)]
        [InlineData(true, false, false, true, false)]
        public void OutsideTheFlight_OnlyInFlight_WithNoRecordingOfIt_AndNoReFly(
            bool flight, bool live, bool pending, bool reFly, bool expected)
        {
            Assert.Equal(expected, RecoveryDispatchScope.DecideOutsideTheFlight(flight, live, pending, reFly));
        }

        private static ReFlySessionMarker StartReFly()
        {
            var marker = new ReFlySessionMarker
            {
                SessionId = "sess-clamps",
                TreeId = "tree-clamps",
                ActiveReFlyRecordingId = LiveRec,
                OriginChildRecordingId = "rec-origin",
                RewindPointId = "rp-clamps",
            };
            ParsekScenario.SetInstanceForTesting(new ParsekScenario
            {
                RewindPoints = new List<RewindPoint>(),
                RecordingSupersedes = new List<RecordingSupersedeRelation>(),
                LedgerTombstones = new List<LedgerTombstone>(),
                ActiveReFlySessionMarker = marker,
            });
            // A row the attempt did earn, so the test sees that the cancel removes rows at all.
            Ledger.AddAction(new GameAction
            {
                UT = UT - 10.0,
                Type = GameActionType.FundsEarning,
                RecordingId = LiveRec,
                FundsAwarded = 77f,
                FundsSource = FundsEarningSource.ContractComplete,
            });
            return marker;
        }

        // Stock pays the clamps of every attempt, because each one loads the rewind point again.
        // MUTATION NOTE: dropping the Re-Fly test from DecideOutsideTheFlight leaves one untagged
        // refund for each cancelled attempt.
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void ACancelledReFly_LeavesNoRefundOfItsClamps(bool retry)
        {
            ReFlyAwardTagging.InFlightProviderForTesting = () => true;
            for (int attempt = 0; attempt < 2; attempt++)
            {
                ReFlySessionMarker marker = StartReFly();
                bool outside = ParsekScenario.IsRecoveryOutsideTheFlight(Clamp(100), 100);
                Assert.False(outside);
                GameStateEvent evt = CleanOneClamp(100, 5000.0 + attempt, outside);
                Assert.Equal(LiveRec, evt.recordingId);

                if (retry)
                    MergeDialog.RepairSessionBeforeRetry(ParsekScenario.Instance, marker, "test-retry");
                else
                    MergeDialog.PruneActiveReFlyAttemptOwnedTopology(marker, "test-discard");

                Assert.Empty(RecoveryRows());
                Assert.DoesNotContain(Ledger.Actions, a => a.RecordingId == LiveRec);
            }
            Assert.Contains(logLines, l => l.Contains("[RecoveryScope]") && l.Contains("stays with the Re-Fly attempt"));
        }

        [Fact]
        public void WithNoReFly_TheLiveDecisionBooksTheClampAtOnce()
        {
            ReFlyAwardTagging.InFlightProviderForTesting = () => true;
            bool outside = ParsekScenario.IsRecoveryOutsideTheFlight(Clamp(100), 100);
            Assert.True(outside);
            CleanOneClamp(100, 5000.0, outside);
            Assert.True(string.IsNullOrEmpty(Assert.Single(RecoveryRows()).RecordingId));
        }

        // Dropped debris of the same name whose recording ends recovered at the clamps' moment.
        private static List<GameAction> CommitRecoveredNamesake()
        {
            var rec = new Recording
            {
                RecordingId = "rec-namesake",
                VesselName = "Station Lab Debris",
                TerminalStateValue = TerminalState.Recovered,
            };
            rec.Points.Add(new TrajectoryPoint { ut = UT - 60.0, funds = 5000.0 });
            rec.Points.Add(new TrajectoryPoint { ut = UT, funds = 5200.0 });
            RecordingStore.AddCommittedInternal(rec);
            return LedgerOrchestrator.CreateVesselCostActions(rec.RecordingId, UT - 60.0, UT)
                .Where(a => a.FundsSource == FundsEarningSource.Recovery && a.Type == GameActionType.FundsEarning)
                .ToList();
        }

        // MUTATION NOTE: dropping the skip books the clamp's 200 a second time; dropping the
        // booked branch lets the points' fallback book it.
        [Fact]
        public void ACommitOfARecoveredNamesake_DoesNotTakeAClampsBookedRefund()
        {
            CleanOneClamp(100, 5000.0, outsideTheFlight: true);
            Assert.Empty(CommitRecoveredNamesake());
            Assert.Contains(logLines, l => l.Contains("already has its own row"));
        }

        // MUTATION NOTE: pairing before stock has paid the clamp books the namesake's 650 to it.
        [Fact]
        public void ACommitOfARecoveredNamesake_StillTakesItsOwnPayout_BesideABookedClamp()
        {
            var own = new GameStateEvent
            {
                ut = UT,
                eventType = GameStateEventType.FundsChanged,
                key = LedgerOrchestrator.VesselRecoveryReasonKey,
                valueBefore = 4000.0,
                valueAfter = 4650.0
            };
            GameStateRecorder.Emit(ref own, "FundsChanged");
            CleanOneClamp(100, 5000.0, outsideTheFlight: true);
            Assert.Equal(200f, Assert.Single(RecoveryRows()).FundsAwarded);
            Assert.Equal(650f, Assert.Single(CommitRecoveredNamesake()).FundsAwarded);
        }

        [Theory]
        [InlineData(7u, true, true)]
        [InlineData(0u, true, false)]
        [InlineData(7u, false, false)]
        public void BookedInFlight_OnlyInsideStocksOwnDispatch(uint dispatchPid, bool outside, bool expected)
        {
            Assert.Equal(expected, ParsekScenario.ShouldBookRecoveryFundsInFlight(dispatchPid, outside));
        }

        // MUTATION NOTE: walking at once (no deferral) reds the walk count; letting the scope tag
        // the event to the live flight reds the empty tag and the commit check below.
        [Fact]
        public void FourClamps_AreFourUntaggedRowsAtStocksAmount_OneWalk_AndTheCommitCheckIsQuiet()
        {
            var deferred = new List<Action>();
            int walks = 0;
            LedgerOrchestrator.DeferOneFrameForTesting = a => deferred.Add(a);
            DeferredLiveRecalc.FrameForTesting = () => 7;
            LedgerTimelineSignal.OnTimelineDataChanged = () => walks++;

            for (uint i = 0; i < 4; i++)
            {
                GameStateEvent evt = CleanOneClamp(100 + i, 448231.0 + 200.0 * i, outsideTheFlight: true);
                Assert.Equal("", evt.recordingId);
            }

            var rows = RecoveryRows();
            Assert.Equal(4, rows.Count);
            Assert.All(rows, r => Assert.True(string.IsNullOrEmpty(r.RecordingId)));
            Assert.All(rows, r => Assert.Equal(200f, r.FundsAwarded));
            Assert.Equal(0, LedgerOrchestrator.PendingRecoveryFundsCountForTesting);
            Assert.False(GameStateRecorder.InClockCauseScope);
            Assert.Contains(logLines, l => l.Contains("[RecoveryScope]") && l.Contains("outsideTheFlight=True"));

            Assert.Equal(0, walks);
            Assert.Equal(4, deferred.Count);
            foreach (Action a in deferred) a();
            Assert.Equal(1, walks);

            LedgerOrchestrator.ReconcileEarningsWindow(
                GameStateStore.Events, new List<GameAction>(), UT - 60.0, UT + 600.0, LiveRec);
            Assert.DoesNotContain(logLines, l => l.Contains("missing earning channel"));
        }

        [Fact]
        public void AVesselTheFlightRecords_KeepsTheFlightsTag_AndGetsNoRowHere()
        {
            GameStateEvent evt = CleanOneClamp(100, 5000.0, outsideTheFlight: false);
            Assert.Equal(LiveRec, evt.recordingId);
            Assert.Empty(RecoveryRows());

            // Its payout is still the flight's to book, so the commit check still sees it.
            LedgerOrchestrator.ReconcileEarningsWindow(
                GameStateStore.Events, new List<GameAction>(), UT - 60.0, UT + 600.0, LiveRec);
            Assert.Contains(logLines, l => l.Contains("missing earning channel"));
        }

        [Fact]
        public void ACommittedFlightOfTheSameName_NeverTakesTheClampsRow()
        {
            var older = new Recording { RecordingId = "rec-older", VesselName = "Station Lab Debris" };
            older.Points.Add(new TrajectoryPoint { ut = UT - 9000.0 });
            older.Points.Add(new TrajectoryPoint { ut = UT - 8000.0 });
            RecordingStore.AddCommittedInternal(older);

            // The name alone would pick it; no launch identity does.
            Assert.Equal("rec-older", LedgerOrchestrator.PickRecoveryRecordingId(Clamp(100), UT));
            Assert.Null(LedgerOrchestrator.PickIdentifiedRecoveryRecordingId(Clamp(100), UT));

            CleanOneClamp(100, 5000.0, outsideTheFlight: true);
            Assert.True(string.IsNullOrEmpty(Assert.Single(RecoveryRows()).RecordingId));

            // The vessel's own committed recording does take it.
            older.RecordedVesselGuid = Clamp(100).LaunchGuid;
            Assert.Equal("rec-older", LedgerOrchestrator.PickIdentifiedRecoveryRecordingId(Clamp(100), UT));
        }

        [Fact]
        public void AFlightsTree_RecordsTheVessel_ByLaunchIdentityNotByName()
        {
            var tree = new RecordingTree { Id = "tree-live", TreeName = "Station Lab" };
            var rec = new Recording
            {
                RecordingId = "rec-debris",
                VesselName = "Station Lab Debris",
                RecordedVesselGuid = Clamp(100).LaunchGuid
            };
            tree.Recordings[rec.RecordingId] = rec;
            Assert.True(ParsekScenario.TreeRecordsVessel(tree, Clamp(100), 100));
            Assert.False(ParsekScenario.TreeRecordsVessel(tree, Clamp(101), 101));
            Assert.False(ParsekScenario.TreeRecordsVessel(null, Clamp(100), 100));
        }

        [Fact]
        public void ACleanUpThatPaysNothing_LeavesNoRow_AndClosesTheScope()
        {
            RecoveryDispatchScope.Open(Clamp(100), 100, Route, outsideTheFlight: true);
            LedgerOrchestrator.OnVesselRecoveryFunds(
                UT, Clamp(100), quick: true, vesselType: VesselType.Debris,
                payoutContext: null, dispatchPersistentId: 100);
            RecoveryDispatchScope.Close(Route);
            Assert.Empty(RecoveryRows());
            Assert.Equal(0, LedgerOrchestrator.PendingRecoveryFundsCountForTesting);
            Assert.False(GameStateRecorder.InClockCauseScope);
        }
    }
}
