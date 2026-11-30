using System;
using System.Collections.Generic;
using Xunit;
using F = Parsek.Tests.PredictedTouchdownStockFateTests;

namespace Parsek.Tests
{
    /// <summary>
    /// Todo ABANDONED-STAGE-CRASH-PASS-SKIPPED-RECOVERY (owner ruling Q13b, applied late): the
    /// live recovery handler leaves committed predicted crashes alone while a Re-Fly session
    /// runs, and nothing replayed that skipped conversion after the session ended, so the
    /// committed predicted crash (crew dead, death penalty booked) stayed although the player
    /// recovered the stage. The predicted-crash pass now converts a predicted Destroyed that is
    /// gone from the world with a recovery row tagged to it, through the same clone and same-id
    /// replace, at the recovery row's UT. Cells: the skipped-then-converted path with the money
    /// unchanged, idempotence across passes and a save / load, no conversion while the session
    /// runs, another launch of the same craft (same baked pid and name) left alone, a
    /// termination-only row left alone, and a row from before the recorded flight refused.
    /// </summary>
    [Collection("Sequential")]
    public class CrashPassDeferredRecoveryTests : IDisposable
    {
        private const string Jeb = F.Jeb;
        private const string StageId = "rec-stage-late";
        private const string OtherId = "rec-stage-other-launch";
        private const uint StagePid = 6161u;
        private const string StageName = "Late Stage";
        private const string StageGuid = "11112222333344445555666677778888";
        private const string OtherGuid = "99990000aaaabbbbccccddddeeeeffff";
        private const double RecoveryUT = 1500.0;
        private const double PassUT = 2000.0;
        private const float Payout = 4000f;
        private readonly List<string> logLines = new List<string>();
        private readonly bool priorSuppressCrewEvents;

        public CrashPassDeferredRecoveryTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.ResetRateLimitsForTesting();
            priorSuppressCrewEvents = GameStateRecorder.SuppressCrewEvents;
            GameStateRecorder.SuppressCrewEvents = false;
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();
            Ledger.ResetForTesting();
            EffectiveState.ResetCachesForTesting();
            EffectiveState.ResetRecoveredIndexForTesting();
            KspStatePatcher.SuppressUnityCallsForTesting = true;
            GameStateStore.SuppressLogging = true;
            GameStateStore.ResetForTesting();
            LedgerOrchestrator.ResetForTesting();
            RewindContext.ResetForTesting();
            GhostMapPresence.ResetForTesting();
            ParsekScenario.ResetInstanceForTesting();
            ParsekScenario.SetOnLoadInProgressForTesting(false);
            SessionSuppressionState.ResetForTesting();
            CrewReservationManager.ResetReplacementsForTesting();
            KerbalsModule.CrewRespawnPolicyProviderForTesting = null;
            KerbalsModule.EnsureTerminalStampObserverInstalled();
            RecordingFinalizationCacheProducer.ResetForTesting();
            IncompleteBallisticSceneExitFinalizer.ResetForTesting();
            PredictedTouchdownStockFate.ResetForTesting();
        }

        public void Dispose()
        {
            GameStateRecorder.SuppressCrewEvents = priorSuppressCrewEvents;
            PredictedTouchdownStockFate.ResetForTesting();
            RecordingFinalizationCacheProducer.ResetForTesting();
            IncompleteBallisticSceneExitFinalizer.ResetForTesting();
            LedgerOrchestrator.ResetForTesting();
            KspStatePatcher.ResetForTesting();
            RecordingStore.ResetForTesting();
            RecordingStore.SuppressLogging = false;
            Ledger.ResetForTesting();
            EffectiveState.ResetCachesForTesting();
            EffectiveState.ResetRecoveredIndexForTesting();
            GameStateStore.ResetForTesting();
            RewindContext.ResetForTesting();
            GhostMapPresence.ResetForTesting();
            ParsekScenario.ResetInstanceForTesting();
            ParsekScenario.SetOnLoadInProgressForTesting(false);
            SessionSuppressionState.ResetForTesting();
            CrewReservationManager.ResetReplacementsForTesting();
            KerbalsModule.CrewRespawnPolicyProviderForTesting = null;
            KerbalsModule.LiveClockUTProviderForTesting = null;
            KerbalsModule.LoadedSaveUTProviderForTesting = null;
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        // ------------------------------------------------------------------ fixtures

        // A crewed stage Parsek stopped watching at UT 960, predicted to crash at UT 1300
        // (Q6c: Jeb dies with it).
        private static Recording PredictedCrashStage(string id, string guid)
        {
            var rec = new Recording
            {
                RecordingId = id, TreeId = F.TreeId, VesselName = StageName,
                VesselPersistentId = StagePid, RecordedVesselGuid = guid,
                VesselSnapshot = F.CrewSnapshot(Jeb),
                GhostVisualSnapshot = F.CrewSnapshot(Jeb),
                ExplicitStartUT = 900.0,
            };
            rec.Points.Add(new TrajectoryPoint { ut = 900.0, bodyName = "Kerbin", altitude = 20000 });
            rec.Points.Add(new TrajectoryPoint { ut = 960.0, bodyName = "Kerbin", altitude = 35000 });
            rec.OrbitSegments.Add(new OrbitSegment
            {
                startUT = 960.0, endUT = 1300.0, bodyName = "Kerbin",
                semiMajorAxis = 500000, eccentricity = 0.3, isPredicted = true,
            });
            rec.StampTerminalState(TerminalState.Destroyed, "test", predicted: true);
            rec.VesselDestroyed = true;
            rec.ExplicitEndUT = 1300.0;
            return rec;
        }

        private static void AddVesselLossEvent(string recordingId, double ut)
        {
            var evt = new GameStateEvent
            {
                ut = ut,
                eventType = GameStateEventType.ReputationChanged,
                key = KerbalDeathRepPenalty.VesselLossEventKey,
                valueBefore = 0.0,
                valueAfter = -10.0,
                recordingId = recordingId,
            };
            GameStateStore.AddEvent(ref evt);
        }

        private static ParsekScenario InstallScenario(ReFlySessionMarker marker)
        {
            var scenario = new ParsekScenario
            {
                RecordingSupersedes = new List<RecordingSupersedeRelation>(),
                LedgerTombstones = new List<LedgerTombstone>(),
                RewindPoints = new List<RewindPoint>(),
                ActiveReFlySessionMarker = marker,
            };
            ParsekScenario.SetInstanceForTesting(scenario);
            scenario.BumpSupersedeStateVersion();
            EffectiveState.ResetCachesForTesting();
            SessionSuppressionState.ResetForTesting();
            return scenario;
        }

        // A Re-Fly of some other flight, still running.
        private static ReFlySessionMarker OtherFlightReFly()
        {
            return new ReFlySessionMarker
            {
                SessionId = "sess_other",
                TreeId = "tree_other",
                OriginChildRecordingId = "rec_other_origin",
                SupersedeTargetId = "rec_other_origin",
                ActiveReFlyRecordingId = "rec_other_provisional",
                InvokedUT = 1000.0,
                PreSessionBranchPointIds = new List<string>(),
            };
        }

        // What stock and Parsek's live handlers leave in the ledger when the player recovers the
        // stage: stock's FundsChanged(VesselRecovery), the #444 funds row, the VesselRecovered
        // row (refused while a Re-Fly runs). Returns the VesselRecovered rows written.
        private static int RecoverLive(string guid, double ut)
        {
            var evt = new GameStateEvent
            {
                ut = ut,
                eventType = GameStateEventType.FundsChanged,
                key = LedgerOrchestrator.VesselRecoveryReasonKey,
                valueBefore = 40000.0,
                valueAfter = 40000.0 + Payout,
            };
            GameStateStore.AddEvent(ref evt);
            LedgerOrchestrator.OnVesselRecoveryFunds(
                ut, RecoveredVesselIdentity.FromRawName(StageName, guid, StagePid), quick: false);
            return LedgerOrchestrator.OnRealVesselRecovered(ut, StagePid, guid, StageName);
        }

        private static List<GameAction> Rows(GameActionType type, string recordingId)
        {
            var rows = new List<GameAction>();
            foreach (var a in Ledger.Actions)
                if (a.Type == type && a.RecordingId == recordingId)
                    rows.Add(a);
            return rows;
        }

        private static List<GameAction> RecoveryFundsRows()
        {
            var rows = new List<GameAction>();
            foreach (var a in Ledger.Actions)
                if (a.Type == GameActionType.FundsEarning && a.FundsSource == FundsEarningSource.Recovery)
                    rows.Add(a);
            return rows;
        }

        private static double FundsEarned()
        {
            double sum = 0.0;
            foreach (var a in Ledger.Actions)
                if (a.Type == GameActionType.FundsEarning)
                    sum += a.FundsAwarded;
            return sum;
        }

        private static double FundsSpent()
        {
            double sum = 0.0;
            foreach (var a in Ledger.Actions)
                if (a.Type == GameActionType.FundsSpending)
                    sum += a.FundsSpent;
            return sum;
        }

        // One crash pass as the host runs it once the session ended: nothing owns the tree,
        // stock holds no vessel with the launch guid, the recovery / termination rows decide.
        private static PredictedCrashReconcilePassResult CrashPass(Func<Recording, bool> ownedElsewhere = null)
        {
            EffectiveState.ResetCachesForTesting();
            return PredictedCrashReconciler.EvaluatePass(
                EffectiveState.ComputeERS(), ownedElsewhere, r => default(PredictedCrashLiveFacts), PassUT,
                sceneSettled: true, realtimeNow: 1.0, firstObserved: new Dictionary<string, double>(),
                skipIds: null, isRemovedByPlayer: EffectiveState.HasRecoveryOrTerminationRowLive);
        }

        private static int ApplyDeferred(PredictedCrashReconcilePassResult pass, out List<string> notConverted)
        {
            return ParsekScenario.ApplyDeferredRecoveryOfCommittedPredictions(
                pass.RemovedByPlayer, EffectiveState.EarliestRecoveryRowUTLive, null, "test", out notConverted);
        }

        // ================================================================== skipped, then converted

        // catches: the recovery skipped during a Re-Fly never converting (Jeb stays dead, the
        // death penalty stays booked), or the conversion paying the recovery a second time.
        [Fact]
        public void RecoverySkippedDuringReFly_ConvertedByTheNextCrashPass_MoneyUnchanged()
        {
            AddVesselLossEvent(StageId, 1300.0);
            Recording stage = PredictedCrashStage(StageId, StageGuid);
            F.CommitTreeWith(F.Core(), stage);
            Assert.Equal(KerbalEndState.Dead, Rows(GameActionType.KerbalAssignment, StageId)[0].KerbalEndStateField);
            Assert.Single(Rows(GameActionType.ReputationPenalty, StageId));

            // The player recovers the stage while a Re-Fly of another flight runs: the live
            // handler leaves the committed prediction alone, the VesselRecovered row is refused,
            // stock's payout is booked against the stage's recording.
            ParsekScenario scenario = InstallScenario(OtherFlightReFly());
            Assert.Equal(0, RecoverLive(StageGuid, RecoveryUT));
            Assert.Empty(Rows(GameActionType.VesselRecovered, StageId));
            List<GameAction> funds = RecoveryFundsRows();
            Assert.Single(funds);
            Assert.Equal(StageId, funds[0].RecordingId);
            Assert.Equal(Payout, funds[0].FundsAwarded);
            double earnedBefore = FundsEarned();
            double spentBefore = FundsSpent();

            // While the session runs the pass never offers it, and the deferred apply refuses.
            PredictedCrashReconcilePassResult during = CrashPass(r => scenario.ActiveReFlySessionMarker != null);
            Assert.Empty(during.RemovedByPlayer);
            Assert.Equal(1, during.Count(PredictedCrashReconcileOutcome.OwnedElsewhere));
            Assert.Equal(0, ParsekScenario.ApplyDeferredRecoveryOfCommittedPredictions(
                new List<Recording> { stage }, EffectiveState.EarliestRecoveryRowUTLive, null, "test",
                out List<string> refusedDuring));
            Assert.Empty(refusedDuring);
            Assert.Same(stage, RecordingStore.FindRecordingById(StageId));
            Assert.Contains(logLines, l => l.Contains("[" + PredictedEndingRecovery.LogTag + "]")
                && l.Contains("Deferred recovery of committed predicted crashes skipped")
                && l.Contains("a Re-Fly session is active"));

            // The session ends; the next crash pass converts.
            scenario.ActiveReFlySessionMarker = null;
            PredictedCrashReconcilePassResult pass = CrashPass();
            Assert.Single(pass.RemovedByPlayer);
            Assert.Empty(pass.Gone);
            Assert.Equal(1, ApplyDeferred(pass, out List<string> notConverted));
            Assert.Empty(notConverted);

            Recording after = RecordingStore.FindRecordingById(StageId);
            Assert.NotSame(stage, after);
            Assert.Equal(TerminalState.Recovered, after.TerminalStateValue);
            Assert.False(after.TerminalPredicted);
            Assert.False(after.VesselDestroyed);
            Assert.Equal(RecoveryUT, after.EndUT, 6);
            Assert.Equal(KerbalEndState.Recovered, after.CrewEndStates[Jeb]);
            List<GameAction> crew = Rows(GameActionType.KerbalAssignment, StageId);
            Assert.Single(crew);
            Assert.Equal(KerbalEndState.Recovered, crew[0].KerbalEndStateField);
            Assert.Empty(Rows(GameActionType.ReputationPenalty, StageId));
            Assert.False(GhostPlaybackLogic.ShouldSpawnAtRecordingEnd(after, false).needsSpawn);

            // money: the payout stock made is booked once, nothing earned or spent changes
            funds = RecoveryFundsRows();
            Assert.Single(funds);
            Assert.Equal(StageId, funds[0].RecordingId);
            Assert.Equal(Payout, funds[0].FundsAwarded);
            Assert.Equal(earnedBefore, FundsEarned(), 3);
            Assert.Equal(spentBefore, FundsSpent(), 3);

            Assert.Contains(logLines, l => l.Contains("[" + PredictedEndingRecovery.LogTag + "]")
                && l.Contains("Deferred recovery applied") && l.Contains(StageId)
                && l.Contains("recoveryUT=1500.000"));
            Assert.Contains(logLines, l => l.Contains("Predicted crash recovered by the player")
                && l.Contains(StageId));
        }

        // ================================================================== idempotent

        // catches: a second pass (or the pass after a reload) converting again and filing the
        // recovery's rows a second time.
        [Fact]
        public void Conversion_IsIdempotent_AcrossPassesAndASaveLoad()
        {
            Recording stage = PredictedCrashStage(StageId, StageGuid);
            F.CommitTreeWith(F.Core(), stage);
            InstallScenario(null);
            RecoverLive(StageGuid, RecoveryUT);
            Assert.Equal(1, ApplyDeferred(CrashPass(), out _));
            double earned = FundsEarned();
            int rowCount = Ledger.Actions.Count;

            for (int i = 0; i < 3; i++)
            {
                PredictedCrashReconcilePassResult again = CrashPass();
                Assert.Equal(0, again.Candidates);
                Assert.Empty(again.RemovedByPlayer);
                Assert.Equal(0, ApplyDeferred(again, out List<string> notConverted));
                Assert.Empty(notConverted);
            }
            // even handed the converted recording directly, nothing happens
            Recording after = RecordingStore.FindRecordingById(StageId);
            Assert.Equal(0, ParsekScenario.ApplyDeferredRecoveryOfCommittedPredictions(
                new List<Recording> { after }, EffectiveState.EarliestRecoveryRowUTLive, null, "test", out _));
            Assert.Equal(rowCount, Ledger.Actions.Count);
            Assert.Equal(earned, FundsEarned(), 3);
            Assert.Single(RecoveryFundsRows());

            // the converted ending survives a save / load and is no predicted crash there
            var node = new ConfigNode("RECORDING");
            RecordingTreeRecordCodec.SaveRecordingInto(node, after);
            var loaded = new Recording();
            RecordingTreeRecordCodec.LoadRecordingFrom(node, loaded);
            Assert.Equal(TerminalState.Recovered, loaded.TerminalStateValue);
            Assert.False(loaded.TerminalPredicted);
            Assert.False(PredictedCrashReconciler.BuildCandidate(
                loaded, null, EffectiveState.HasRecoveryOrTerminationRowLive).IsPredictedCrash);
        }

        // ================================================================== Re-Fly still live

        // catches: the crash pass converting a recording while a Re-Fly session runs (its Merge
        // / Discard decide the timeline).
        [Fact]
        public void ReFlyStillLive_NothingConverted()
        {
            Recording stage = PredictedCrashStage(StageId, StageGuid);
            F.CommitTreeWith(F.Core(), stage);
            ParsekScenario scenario = InstallScenario(OtherFlightReFly());
            RecoverLive(StageGuid, RecoveryUT);
            Assert.True(EffectiveState.HasRecoveryOrTerminationRowLive(stage));

            // the deferred apply checks the live marker itself, even when a pass offers it
            var offered = new List<Recording> { stage };
            Assert.Equal(0, ParsekScenario.ApplyDeferredRecoveryOfCommittedPredictions(
                offered, EffectiveState.EarliestRecoveryRowUTLive, null, "test", out List<string> notConverted));
            Assert.Empty(notConverted);
            Assert.Same(stage, RecordingStore.FindRecordingById(StageId));
            Assert.Equal(TerminalState.Destroyed, stage.TerminalStateValue);
            Assert.True(stage.TerminalPredicted);
            Assert.NotNull(scenario.ActiveReFlySessionMarker);
        }

        // ================================================================== another launch

        // catches: a recovery of another launch of the same craft (same baked pid, same name)
        // converting this launch's predicted crash.
        [Fact]
        public void RecoveryOfAnotherLaunch_DoesNotConvertThisLaunch()
        {
            Recording mine = PredictedCrashStage(StageId, StageGuid);
            Recording other = PredictedCrashStage(OtherId, OtherGuid);
            F.CommitTreeWith(F.Core(), mine, other);
            InstallScenario(null);

            // the player recovers the OTHER launch: the payout row names the other launch only
            RecoverLive(OtherGuid, RecoveryUT);
            List<GameAction> funds = RecoveryFundsRows();
            Assert.Single(funds);
            Assert.Equal(OtherId, funds[0].RecordingId);
            Assert.False(EffectiveState.HasRecoveryOrTerminationRowLive(mine));
            Assert.True(double.IsNaN(EffectiveState.EarliestRecoveryRowUTLive(mine)));

            PredictedCrashReconcilePassResult pass = CrashPass();
            Assert.Single(pass.RemovedByPlayer);
            Assert.Equal(OtherId, pass.RemovedByPlayer[0].RecordingId);
            Assert.Single(pass.Gone);
            Assert.Equal(StageId, pass.Gone[0].RecordingId);

            Assert.Equal(1, ApplyDeferred(pass, out _));
            Assert.Equal(TerminalState.Recovered, RecordingStore.FindRecordingById(OtherId).TerminalStateValue);
            Recording mineAfter = RecordingStore.FindRecordingById(StageId);
            Assert.Equal(TerminalState.Destroyed, mineAfter.TerminalStateValue);
            Assert.True(mineAfter.TerminalPredicted);

            // offered directly with no row of its own, this launch stays as committed
            Assert.Equal(0, ParsekScenario.ApplyDeferredRecoveryOfCommittedPredictions(
                new List<Recording> { mineAfter }, EffectiveState.EarliestRecoveryRowUTLive, null, "test", out _));
            Assert.Equal(TerminalState.Destroyed, RecordingStore.FindRecordingById(StageId).TerminalStateValue);
        }

        // ================================================================== guards

        // A termination row is the player deleting the vessel, not a recovery: left as committed.
        [Fact]
        public void TerminationOnly_LeftAsCommitted()
        {
            Recording stage = PredictedCrashStage(StageId, StageGuid);
            F.CommitTreeWith(F.Core(), stage);
            InstallScenario(null);
            Ledger.AddAction(new GameAction
            {
                UT = RecoveryUT, Type = GameActionType.VesselTerminated, RecordingId = StageId, Sequence = 91,
            });

            PredictedCrashReconcilePassResult pass = CrashPass();
            Assert.Single(pass.RemovedByPlayer);
            Assert.Equal(0, ApplyDeferred(pass, out List<string> notConverted));
            Assert.Empty(notConverted);
            Assert.Same(stage, RecordingStore.FindRecordingById(StageId));
            Assert.Contains(logLines, l => l.Contains("Deferred recovery pass") && l.Contains("terminatedOnly=1"));
        }

        // A recovery row dated before the recorded flight's last sample is not this flight's
        // recovery (DecideRecovery's BeforeRecordedFlight row): left as committed, reported.
        [Fact]
        public void RecoveryRowBeforeTheRecordedFlight_NotConverted()
        {
            Recording stage = PredictedCrashStage(StageId, StageGuid);
            F.CommitTreeWith(F.Core(), stage);
            InstallScenario(null);
            Ledger.AddAction(new GameAction
            {
                UT = 920.0, Type = GameActionType.VesselRecovered, RecordingId = StageId, Sequence = 92,
            });

            PredictedCrashReconcilePassResult pass = CrashPass();
            Assert.Single(pass.RemovedByPlayer);
            Assert.Equal(0, ApplyDeferred(pass, out List<string> notConverted));
            Assert.Equal(new List<string> { StageId }, notConverted);
            Assert.Same(stage, RecordingStore.FindRecordingById(StageId));
            Assert.Contains(logLines, l => l.Contains("reason=BeforeRecordedFlight"));
        }

        [Fact]
        public void EarliestRecoveryRowUT_ReadsRecoveryRowsOnly()
        {
            var ledger = new List<GameAction>
            {
                new GameAction { UT = 1700.0, Type = GameActionType.VesselRecovered, RecordingId = StageId },
                new GameAction { UT = 1200.0, Type = GameActionType.VesselTerminated, RecordingId = StageId },
                new GameAction
                {
                    UT = 1500.0, Type = GameActionType.FundsEarning, FundsSource = FundsEarningSource.Recovery,
                    RecordingId = StageId,
                },
                new GameAction
                {
                    UT = 1100.0, Type = GameActionType.FundsEarning, FundsSource = FundsEarningSource.Other,
                    RecordingId = StageId,
                },
                new GameAction { UT = 1000.0, Type = GameActionType.VesselRecovered, RecordingId = OtherId },
            };
            Assert.True(RecoveredRecordingEvidence.TryGetEarliestRecoveryRowUT(StageId, ledger, out double ut));
            Assert.Equal(1500.0, ut);
            Assert.False(RecoveredRecordingEvidence.TryGetEarliestRecoveryRowUT("rec-none", ledger, out ut));
            Assert.True(double.IsNaN(ut));
            Assert.False(RecoveredRecordingEvidence.TryGetEarliestRecoveryRowUT(StageId, null, out _));
        }
    }
}
