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
            StockShadowTakeBack.ResetForTesting();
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
            StockShadowTakeBack.ResetForTesting();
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
        private static GameStateEvent CleanOneClamp(
            uint pid, double before, bool outsideTheFlight, uint partId = 0u, double ut = UT)
        {
            RecoveryDispatchScope.Open(Clamp(pid), pid, Route, outsideTheFlight, partId);
            if (ParsekScenario.ShouldBookRecoveryFundsInFlight(pid, RecoveryDispatchScope.CurrentIsOutsideTheFlight))
                LedgerOrchestrator.OnVesselRecoveryFunds(
                    ut, Clamp(pid), quick: true, vesselType: VesselType.Debris,
                    payoutContext: null, dispatchPersistentId: pid,
                    outsideTheFlight: RecoveryDispatchScope.CurrentIsOutsideTheFlight);
            var evt = new GameStateEvent
            {
                ut = ut,
                eventType = GameStateEventType.FundsChanged,
                key = LedgerOrchestrator.VesselRecoveryReasonKey,
                detail = GameStateRecorder.BuildVesselRecoveryFundsDetail(ut),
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

        // A stage typed Debris whose committed recording ends Recovered (a predicted ending
        // the recovery converted); the tree is committed again by a later Re-Fly or continuation.
        [Theory]
        [InlineData(0u)]
        [InlineData(9100u)]
        public void ReCommitOfARecoveredStage_DoesNotBookItsPayoutTwice(uint partId)
        {
            GameStateRecorder.TagResolverForTesting = () => "";
            GameStateRecorder.HasLiveRecorderProviderForTesting = () => false;
            GameStateRecorder.HasActiveUncommittedTreeProviderForTesting = () => false;
            var rec = new Recording { RecordingId = "rec-stage", VesselName = "Station Lab Debris",
                RecordedVesselGuid = Clamp(100).LaunchGuid, VesselPersistentId = 100, ExplicitEndUT = UT };
            rec.Points.Add(new TrajectoryPoint { ut = UT - 30.0, funds = 5000.0 });
            rec.Points.Add(new TrajectoryPoint { ut = UT - 10.0, funds = 5000.0 });
            rec.TerminalStateValue = TerminalState.Recovered;
            RecordingStore.AddCommittedInternal(rec);
            // Tracking Station recover: not the flight scene, booked at once by the live path.
            RecoveryDispatchScope.Open(Clamp(100), 100, "tracking-station-recover", false, partId);
            LedgerOrchestrator.OnVesselRecoveryFunds(UT, Clamp(100), false, VesselType.Debris, null, 100, false);
            var evt = new GameStateEvent { ut = UT, eventType = GameStateEventType.FundsChanged,
                key = LedgerOrchestrator.VesselRecoveryReasonKey,
                detail = GameStateRecorder.BuildVesselRecoveryFundsDetail(UT), valueBefore = 5000, valueAfter = 5200 };
            GameStateRecorder.Emit(ref evt, "FundsChanged");
            LedgerOrchestrator.OnRecoveryFundsEventRecorded(evt, false);
            RecoveryDispatchScope.Close("tracking-station-recover");
            Assert.Equal("rec-stage", Assert.Single(RecoveryRows()).RecordingId);
            Assert.Equal(200.0, CreditedRefunds(), 3);

            var tree = new RecordingTree { Id = "tree-stage", TreeName = "t", RootRecordingId = "rec-stage" };
            tree.Recordings["rec-stage"] = rec;
            LedgerOrchestrator.NotifyLedgerTreeCommitted(tree);
            Assert.Equal(200.0, CreditedRefunds(), 3);
            Assert.Single(RecoveryRows());
        }

        [Theory]
        [InlineData(VesselType.Debris, false, false, 42u)]
        [InlineData(VesselType.Debris, true, false, 0u)]
        [InlineData(VesselType.Debris, false, true, 0u)]
        [InlineData(VesselType.Ship, false, false, 0u)]
        public void OnlyDebrisNoRecordingCovers_IsCountedOnceByItsPart(
            VesselType type, bool live, bool pending, uint expected)
        {
            Assert.Equal(expected, RecoveryDispatchScope.UncoveredDebrisPartId(type, 42u, live, pending));
        }

        // What the walk credits of every refund row.
        private static double CreditedRefunds()
        {
            List<GameAction> sorted = RecoveryRows().OrderBy(a => a.UT).ToList();
            foreach (GameAction a in sorted) a.LiveOnlyAbsorbed = a.TakeBackFunds = 0f;
            LiveOnlyIncome.ApplyAbsorb(sorted, StockShadowTakeBack.BreakList,
                StockShadowTakeBack.EligibleFromCaptureSequence);
            return sorted.Sum(a => FundsModule.CreditedFundsEarning(a));
        }

        private static void LoadTheRewindPoint(LoadKind kind)
        {
            Assert.True(StockShadowTakeBack.NoteLoad(
                kind, UT - 30.0, CaptureSequence.CurrentHighWater()));
        }

        // The rewind point is loaded again after a Discard, with no Re-Fly running: the clamps
        // stand again and stock pays them again.
        // MUTATION NOTE: without the part id on the row this credits 1200 instead of 400.
        [Fact]
        public void EveryLoadToBeforeTheCleanUp_PaysTheClampsAgain_AndTheyCountOnce()
        {
            for (int world = 0; world < 3; world++)
            {
                if (world > 0)
                    LoadTheRewindPoint(LoadKind.DiscardReFly);
                CleanOneClamp(100, 5000.0 + world, outsideTheFlight: true, partId: 9100u, ut: UT + world);
                CleanOneClamp(101, 5200.0 + world, outsideTheFlight: true, partId: 9101u, ut: UT + world);
            }

            Assert.Equal(6, RecoveryRows().Count);
            Assert.Equal(400.0, CreditedRefunds(), 3);
            Assert.Contains(logLines, l => l.Contains("Counted once: reason=refund of debris 9100"));
        }

        // A second launch of the craft leaves other clamps: their refunds are money of their own.
        [Fact]
        public void TheClampsOfAnotherLaunch_AreNotTheSameDebris()
        {
            CleanOneClamp(100, 5000.0, outsideTheFlight: true, partId: 9100u);
            LoadTheRewindPoint(LoadKind.PlainRewind);
            CleanOneClamp(100, 5000.0, outsideTheFlight: true, partId: 9200u, ut: UT + 5.0);
            Assert.Equal(400.0, CreditedRefunds(), 3);
        }

        private static Recording CommitTheAttempt()
        {
            var rec = new Recording { RecordingId = LiveRec, VesselName = "Station Lab" };
            rec.Points.Add(new TrajectoryPoint { ut = UT - 30.0, funds = 5000.0 });
            rec.Points.Add(new TrajectoryPoint { ut = UT + 60.0, funds = 5400.0 });
            RecordingStore.AddCommittedInternal(rec);
            return rec;
        }

        // A merged Re-Fly keeps what stock paid during it. The refunds are untagged rows, so none
        // of them reads as the recovery of the re-flown ship.
        [Fact]
        public void AMergedReFly_BooksItsClampsRefunds_AndTheFirstFlightsCountOnce()
        {
            CleanOneClamp(100, 5000.0, outsideTheFlight: true, partId: 9100u);
            CleanOneClamp(101, 5200.0, outsideTheFlight: true, partId: 9101u);
            LoadTheRewindPoint(LoadKind.ReFlyStart);
            ReFlyAwardTagging.InFlightProviderForTesting = () => true;
            StartReFly();
            GameStateEvent evt = CleanOneClamp(100, 5001.0, outsideTheFlight: false, partId: 9100u);
            CleanOneClamp(101, 5201.0, outsideTheFlight: false, partId: 9101u);
            Assert.Equal(LiveRec, evt.recordingId);
            Assert.Equal(2, RecoveryRows().Count);

            Recording rec = CommitTheAttempt();
            List<GameAction> rows = LedgerOrchestrator.DeduplicateAgainstLedger(
                LedgerOrchestrator.CreateVesselCostActions(LiveRec, UT - 30.0, UT + 60.0));
            Assert.Equal(2, rows.Count);
            Assert.All(rows, r => Assert.True(string.IsNullOrEmpty(r.RecordingId)));
            Assert.All(rows, r => Assert.Equal(200f, r.FundsAwarded));
            Assert.Equal(new[] { 9100u, 9101u }, rows.Select(r => r.RecoveredPartId));
            Ledger.AddActions(rows, LedgerRowWriter.StockApplied);

            Assert.Equal(400.0, CreditedRefunds(), 3);
            rec.TerminalStateValue = TerminalState.Landed;
            Assert.False(RecoveredRecordingEvidence.IsRecoveredByLedgerRow(rec, Ledger.Actions));

            LedgerOrchestrator.ReconcileEarningsWindow(
                GameStateStore.Events, rows, UT - 30.0, UT + 60.0, LiveRec);
            Assert.DoesNotContain(logLines, l => l.Contains("missing earning channel"));

            // A second commit of the same recording books nothing again.
            Assert.Empty(LedgerOrchestrator.CreateVesselCostActions(LiveRec, UT - 30.0, UT + 60.0));
        }

        [Theory]
        [InlineData(0.0)]
        [InlineData(1.0)]
        public void RefundPaidAfterTheAttemptsLastSample_IsStillBooked(double late)
        {
            ReFlyAwardTagging.InFlightProviderForTesting = () => true;
            StartReFly();
            GameStateEvent evt = CleanOneClamp(100, 5000.0, outsideTheFlight: false, partId: 9100u, ut: UT + 60.0 + late);
            Assert.Equal(LiveRec, evt.recordingId);
            CommitTheAttempt();
            Assert.Equal(9100u, Assert.Single(LedgerOrchestrator.CreateVesselCostActions(LiveRec, UT - 30.0, UT + 60.0)).RecoveredPartId);
        }

        // The re-flown ship is recovered itself: its own payout is not mixed up with the clamps'.
        [Fact]
        public void AReFlownShipThatEndsRecovered_DoesNotTakeAClampsRefundForItsOwn()
        {
            ReFlyAwardTagging.InFlightProviderForTesting = () => true;
            StartReFly();
            CleanOneClamp(100, 5000.0, outsideTheFlight: false, partId: 9100u, ut: UT + 60.0);
            Recording rec = CommitTheAttempt();
            rec.TerminalStateValue = TerminalState.Recovered;
            GameAction row = Assert.Single(LedgerOrchestrator.CreateVesselCostActions(LiveRec, UT - 30.0, UT + 60.0));
            Assert.Equal(9100u, row.RecoveredPartId);
            Assert.True(string.IsNullOrEmpty(row.RecordingId));
        }

        [Fact]
        public void AnAttemptThatNeverBoundARecorder_StillBooksItsRefundsOnTheMerge()
        {
            ReFlyAwardTagging.InFlightProviderForTesting = () => true;
            StartReFly();
            CleanOneClamp(100, 5000.0, outsideTheFlight: false, partId: 9100u);
            LedgerOrchestrator.FileRetiredReFlyProvisionalRows(LiveRec, ReputationSeedOrigin.NotYetCaptured, "test");
            GameAction row = Assert.Single(RecoveryRows());
            Assert.Equal(200f, row.FundsAwarded);
            Assert.Equal(9100u, row.RecoveredPartId);
        }

        [Fact]
        public void ThePartId_IsSavedWithTheRow_AndAbsentFromEveryOther()
        {
            CleanOneClamp(100, 5000.0, outsideTheFlight: true, partId: 4000000000u);
            CleanOneClamp(101, 5200.0, outsideTheFlight: true);
            var root = new ConfigNode("LEDGER");
            foreach (GameAction a in RecoveryRows()) a.SerializeInto(root);
            ConfigNode[] nodes = root.GetNodes("GAME_ACTION");
            Assert.Equal("4000000000", nodes[0].GetValue(GameAction.RecoveredPartIdKey));
            Assert.Null(nodes[1].GetValue(GameAction.RecoveredPartIdKey));
            Assert.Equal(4000000000u, GameAction.DeserializeFrom(nodes[0]).RecoveredPartId);
            Assert.Equal(0u, GameAction.DeserializeFrom(nodes[1]).RecoveredPartId);
        }

        [Fact]
        public void TheEventsDetail_CarriesThePart_AndIsNeverReadAsAName()
        {
            string alone = RecoveryPayoutContextStore.WithUncoveredPart(null, 7u);
            Assert.Equal(7u, RecoveryPayoutContextStore.UncoveredPartOf(alone));
            Assert.False(RecoveryPayoutContextStore.ExtractIdentityFromFundsEventDetail(alone).HasName);
            string named = RecoveryPayoutContextStore.WithUncoveredPart("vessel=Station%20Lab;pid=3", 7u);
            Assert.Equal(7u, RecoveryPayoutContextStore.UncoveredPartOf(named));
            Assert.Equal("Station Lab", RecoveryPayoutContextStore.ExtractIdentityFromFundsEventDetail(named).DisplayName);
            Assert.Equal("Station Lab", RecoveryPayoutContextStore.WithUncoveredPart("Station Lab", 0u));
            Assert.Equal(0u, RecoveryPayoutContextStore.UncoveredPartOf("Station Lab"));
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
