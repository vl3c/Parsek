using System;
using System.Collections.Generic;
using System.IO;
using Xunit;
using F = Parsek.Tests.PredictedTouchdownStockFateTests;

namespace Parsek.Tests
{
    /// <summary>
    /// Todo ABANDONED-STAGE-REFLY-RECOVERY-TOUCHDOWN, the touchdown twin of
    /// <see cref="CrashPassDeferredRecoveryTests"/>: a committed predicted chute touchdown the
    /// player recovers before its touchdown UT while a Re-Fly runs is left alone by the live
    /// handler; the session's Merge writes the VesselRecovered row, and the stock-fate
    /// (touchdown) pass now converts the touchdown from that row through the same clone and
    /// same-id replace, so the crew hold closes at the recovery instead of running to the
    /// predicted touchdown. Cells: skipped, merged, converted (crew free, money unchanged,
    /// idempotent across passes and a save / load); no row left alone; a discarded session
    /// left alone; a row at or after the touchdown left alone; nothing while the session runs;
    /// a predicted final orbit is never offered; the host wiring.
    /// </summary>
    [Collection("Sequential")]
    public class TouchdownPassDeferredRecoveryTests : IDisposable
    {
        private const string Jeb = F.Jeb;
        private const string BoosterName = "Crewed Booster";
        private const double RecoveryUT = 1040.0;
        private const double PassUT = 1060.0;
        private const float Payout = 3000f;
        private readonly List<string> logLines = new List<string>();
        private readonly bool priorSuppressCrewEvents;

        public TouchdownPassDeferredRecoveryTests()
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

        private static KerbalsModule Kerbals => LedgerOrchestrator.Kerbals;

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
                InvokedUT = 900.0,
                PreSessionBranchPointIds = new List<string>(),
            };
        }

        // The player recovers the booster while the Re-Fly runs: stock books its payout (the
        // #444 funds row, the harder shape the crash cells use too), the live handler refuses
        // the VesselRecovered row and notes the recovery on the marker instead.
        private static void RecoverDuringReFly(ParsekScenario scenario, double ut)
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
                ut, RecoveredVesselIdentity.FromRawName(BoosterName, F.BoosterGuid, F.BoosterPid), quick: false);
            Assert.Equal(0, LedgerOrchestrator.OnRealVesselRecovered(ut, F.BoosterPid, F.BoosterGuid, BoosterName));
            Assert.True(scenario.ActiveReFlySessionMarker.NoteSkippedRecovery(F.BoosterGuid, ut, BoosterName, F.BoosterPid));
        }

        private static List<GameAction> Rows(GameActionType type, string recordingId)
        {
            var rows = new List<GameAction>();
            foreach (var a in Ledger.Actions)
                if (a.Type == type && a.RecordingId == recordingId)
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

        // One touchdown pass as the host runs it: stock holds no vessel with the launch guid,
        // the recovery / termination rows decide (the host's own removed-by-player predicate).
        private static PredictedTouchdownPassResult TouchdownPass(Func<Recording, bool> ownedElsewhere = null)
        {
            EffectiveState.ResetCachesForTesting();
            return PredictedTouchdownStockFate.EvaluatePass(
                EffectiveState.ComputeERS(), ownedElsewhere,
                rec => EffectiveState.IsRecoveredByLedgerRowLive(rec) || EffectiveState.IsTerminatedByLedgerRowLive(rec),
                r => default(PredictedCrashLiveFacts), PassUT,
                sceneSettled: true, realtimeNow: 1.0, firstObserved: new Dictionary<string, double>());
        }

        private static int ApplyDeferred(PredictedTouchdownPassResult pass, out List<string> notConverted)
        {
            return ParsekScenario.ApplyDeferredRecoveryOfCommittedPredictions(
                pass.RemovedByPlayer, EffectiveState.EarliestVesselRecoveredRowUTLive, null,
                "test-touchdown", out notConverted);
        }

        private static void AssertStillPredictedTouchdown(Recording committed)
        {
            Recording now = RecordingStore.FindRecordingById(F.BoosterId);
            Assert.Same(committed, now);
            Assert.True(PredictedTouchdownStockFate.IsPredictedTouchdown(now));
            Assert.True(PredictedTouchdownStockFate.HasPredictedDescentSection(now));
        }

        // ================================================================== skipped, merged, converted

        // catches: the touchdown recovered during a merged Re-Fly keeping its predicted ending
        // (Jeb held until the predicted touchdown, the replay spawning a craft the player
        // already recovered), or the conversion paying the recovery a second time.
        [Fact]
        public void TouchdownRecoveredDuringReFly_Merged_ConvertedByTheTouchdownPass()
        {
            Recording booster = F.PredictedTouchdownBooster();
            double touchdownUT = booster.EndUT;
            Assert.True(touchdownUT > PassUT);
            F.CommitTreeWith(F.Core(), booster);
            double clock = 1050.0;
            KerbalsModule.LiveClockUTProviderForTesting = () => clock;

            ParsekScenario scenario = InstallScenario(OtherFlightReFly());
            RecoverDuringReFly(scenario, RecoveryUT);
            Assert.Empty(Rows(GameActionType.VesselRecovered, F.BoosterId));
            double earnedBefore = FundsEarned();
            double spentBefore = FundsSpent();

            // the merge records the skipped recovery, then clears the marker
            Assert.Equal(1, SupersedeCommit.CommitSkippedRecoveriesOnMerge(scenario.ActiveReFlySessionMarker, "test-merge"));
            Assert.Single(Rows(GameActionType.VesselRecovered, F.BoosterId));
            scenario.ActiveReFlySessionMarker = null;

            // before the pass: the touchdown stands and Jeb is held past the recovery
            LedgerOrchestrator.RecalculateAndPatch();
            Assert.True(Kerbals.IsReservedNow(Jeb));

            PredictedTouchdownPassResult pass = TouchdownPass();
            Assert.Equal(1, pass.Count(PredictedTouchdownOutcome.RemovedByPlayer));
            Assert.Single(pass.RemovedByPlayer);
            Assert.Empty(pass.StockDeleted);
            Assert.Equal(1, ApplyDeferred(pass, out List<string> notConverted));
            Assert.Empty(notConverted);

            Recording after = RecordingStore.FindRecordingById(F.BoosterId);
            Assert.NotSame(booster, after);
            Assert.Equal(TerminalState.Recovered, after.TerminalStateValue);
            Assert.False(after.TerminalPredicted);
            Assert.False(PredictedTouchdownStockFate.HasPredictedDescentSection(after));
            Assert.Equal(RecoveryUT, after.EndUT, 6);
            Assert.Equal(KerbalEndState.Recovered, after.CrewEndStates[Jeb]);
            List<GameAction> crew = Rows(GameActionType.KerbalAssignment, F.BoosterId);
            Assert.Single(crew);
            Assert.Equal(KerbalEndState.Recovered, crew[0].KerbalEndStateField);
            Assert.False(GhostPlaybackLogic.ShouldSpawnAtRecordingEnd(after, false).needsSpawn);

            // the crew hold closes at the recovery, not at the predicted touchdown
            LedgerOrchestrator.RecalculateAndPatch();
            Assert.False(Kerbals.IsReservedNow(Jeb));

            // money: stock's payout is the one row, nothing earned or spent changes
            Assert.Equal(earnedBefore, FundsEarned(), 3);
            Assert.Equal(spentBefore, FundsSpent(), 3);

            Assert.Contains(logLines, l => l.Contains("[" + PredictedEndingRecovery.LogTag + "]")
                && l.Contains("Deferred recovery applied") && l.Contains(F.BoosterId)
                && l.Contains("kind=touchdown") && l.Contains("recoveryUT=1040.000"));
            Assert.Contains(logLines, l => l.Contains("Predicted touchdown recovered by the player")
                && l.Contains(F.BoosterId));

            // idempotent: later passes and a reload find no predicted touchdown to convert
            int rowCount = Ledger.Actions.Count;
            for (int i = 0; i < 3; i++)
            {
                PredictedTouchdownPassResult again = TouchdownPass();
                Assert.Empty(again.RemovedByPlayer);
                Assert.Equal(0, ApplyDeferred(again, out List<string> none));
                Assert.Empty(none);
            }
            Assert.Equal(0, ParsekScenario.ApplyDeferredRecoveryOfCommittedPredictions(
                new List<Recording> { after }, EffectiveState.EarliestVesselRecoveredRowUTLive, null, "test", out _));
            Assert.Equal(rowCount, Ledger.Actions.Count);
            Assert.Equal(earnedBefore, FundsEarned(), 3);

            var node = new ConfigNode("RECORDING");
            RecordingTreeRecordCodec.SaveRecordingInto(node, after);
            var loaded = new Recording();
            RecordingTreeRecordCodec.LoadRecordingFrom(node, loaded);
            Assert.Equal(TerminalState.Recovered, loaded.TerminalStateValue);
            Assert.False(loaded.TerminalPredicted);
            Assert.False(PredictedTouchdownStockFate.IsPredictedTouchdown(loaded));
        }

        // ================================================================== no row, discard

        // catches: a touchdown gone with no recovery evidence converted anyway.
        [Fact]
        public void NoRecoveryRow_TouchdownUntouched()
        {
            Recording booster = F.PredictedTouchdownBooster();
            F.CommitTreeWith(F.Core(), booster);
            InstallScenario(null);

            PredictedTouchdownPassResult pass = TouchdownPass();
            Assert.Empty(pass.RemovedByPlayer);
            Assert.Equal(0, pass.Count(PredictedTouchdownOutcome.RemovedByPlayer));
            AssertStillPredictedTouchdown(booster);

            // a termination row is the player deleting it, not a recovery
            Ledger.AddAction(new GameAction
            {
                UT = RecoveryUT, Type = GameActionType.VesselTerminated, RecordingId = F.BoosterId, Sequence = 91,
            });
            pass = TouchdownPass();
            Assert.Single(pass.RemovedByPlayer);
            Assert.Equal(0, ApplyDeferred(pass, out List<string> notConverted));
            Assert.Empty(notConverted);
            AssertStillPredictedTouchdown(booster);
            Assert.Contains(logLines, l => l.Contains("Deferred recovery pass") && l.Contains("noVesselRecoveredRow=1"));
        }

        // catches: a recovery made during a Re-Fly the player then DISCARDS converting the
        // touchdown (the recovery belongs to the session, design section 2.12 Rule 3).
        [Fact]
        public void RecoverySkippedDuringReFly_ThenDiscarded_TouchdownUntouched()
        {
            Recording booster = F.PredictedTouchdownBooster();
            F.CommitTreeWith(F.Core(), booster);
            ParsekScenario scenario = InstallScenario(OtherFlightReFly());
            RecoverDuringReFly(scenario, RecoveryUT);
            // every discard path clears the marker without committing its notes
            scenario.ActiveReFlySessionMarker = null;
            Assert.Empty(Rows(GameActionType.VesselRecovered, F.BoosterId));

            PredictedTouchdownPassResult pass = TouchdownPass();
            // the defensive payout row tagged to the booster reads as removed-by-player ...
            Assert.Single(pass.RemovedByPlayer);
            // ... but only a VesselRecovered row is the recovery
            Assert.Equal(0, ApplyDeferred(pass, out List<string> notConverted));
            Assert.Empty(notConverted);
            AssertStillPredictedTouchdown(booster);
            Assert.Contains(logLines, l => l.Contains("Deferred recovery pass") && l.Contains("noVesselRecoveredRow=1"));
        }

        // ================================================================== after the touchdown

        // catches: a recovery at or after the predicted touchdown (an ordinary landed recovery,
        // the replay reached the touchdown) dropping the touchdown.
        [Fact]
        public void RecoveryRowAtOrAfterTheTouchdown_TouchdownUntouched()
        {
            Recording booster = F.PredictedTouchdownBooster();
            double touchdownUT = booster.EndUT;
            F.CommitTreeWith(F.Core(), booster);
            InstallScenario(null);
            Ledger.AddAction(new GameAction
            {
                UT = touchdownUT + 30.0, Type = GameActionType.VesselRecovered, RecordingId = F.BoosterId, Sequence = 92,
            });

            PredictedTouchdownPassResult pass = TouchdownPass();
            Assert.Single(pass.RemovedByPlayer);
            Assert.Equal(0, ApplyDeferred(pass, out List<string> notConverted));
            Assert.Equal(new List<string> { F.BoosterId }, notConverted);
            AssertStillPredictedTouchdown(booster);
            Assert.Contains(logLines, l => l.Contains("Deferred recovery left as committed") && l.Contains(F.BoosterId));
            Assert.Contains(logLines, l => l.Contains("Deferred recovery pass") && l.Contains("afterPredictedEnd=1"));
            Assert.DoesNotContain(logLines, l => l.Contains("Predicted ending recovery not applied"));
        }

        // ================================================================== Re-Fly still live

        // catches: the touchdown pass converting while a Re-Fly session runs.
        [Fact]
        public void ReFlyStillLive_NothingConverted()
        {
            Recording booster = F.PredictedTouchdownBooster();
            F.CommitTreeWith(F.Core(), booster);
            ParsekScenario scenario = InstallScenario(OtherFlightReFly());
            RecoverDuringReFly(scenario, RecoveryUT);
            // even with a vessel-recovered row in place (another path wrote it)
            Ledger.AddAction(new GameAction
            {
                UT = RecoveryUT, Type = GameActionType.VesselRecovered, RecordingId = F.BoosterId, Sequence = 93,
            });

            // the host's owner predicate reads the live marker: the pass never offers it
            PredictedTouchdownPassResult pass = TouchdownPass(r => scenario.ActiveReFlySessionMarker != null);
            Assert.Empty(pass.RemovedByPlayer);
            Assert.Equal(1, pass.Count(PredictedTouchdownOutcome.OwnedElsewhere));

            // the deferred apply checks the live marker itself, even when offered directly
            Assert.Equal(0, ParsekScenario.ApplyDeferredRecoveryOfCommittedPredictions(
                new List<Recording> { booster }, EffectiveState.EarliestVesselRecoveredRowUTLive, null, "test",
                out List<string> notConverted));
            Assert.Empty(notConverted);
            AssertStillPredictedTouchdown(booster);
            Assert.Contains(logLines, l => l.Contains("Deferred recovery of committed predicted endings skipped")
                && l.Contains("a Re-Fly session is active"));
        }

        // ================================================================== final orbit, wiring

        // A predicted final orbit is never converted by a recovery (DecideRecovery), so the
        // pass never offers one even when a recovery row is tagged to it.
        [Fact]
        public void PredictedFinalOrbit_WithRecoveryRow_IsNeverOffered()
        {
            Recording rec = F.Core();
            rec.RecordingId = "rec-final-orbit";
            rec.RecordedVesselGuid = "aaaabbbbccccddddeeeeffff00001111";
            rec.StampTerminalState(TerminalState.Orbiting, "test", predicted: true);
            Assert.True(PredictedTouchdownStockFate.IsPredictedFinalOrbit(rec));
            F.CommitTreeWith(F.Core(), rec);
            InstallScenario(null);
            Ledger.AddAction(new GameAction
            {
                UT = 950.0, Type = GameActionType.VesselRecovered, RecordingId = rec.RecordingId, Sequence = 94,
            });

            PredictedTouchdownPassResult pass = TouchdownPass();
            Assert.Equal(1, pass.Count(PredictedTouchdownOutcome.RemovedByPlayer));
            Assert.Empty(pass.RemovedByPlayer);
        }

        // The host hands the touchdown pass's removed-by-player list to the deferred apply,
        // after the pass and before the stock-deletion apply, and skips what stayed. Read
        // comment-blind.
        [Fact]
        public void TouchdownPass_HandsRemovedByPlayerToTheDeferredRecovery()
        {
            string root = Path.GetFullPath(Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", ".."));
            string host = SourceScanText.StripCSharpComments(File.ReadAllText(Path.Combine(
                root, "Source", "Parsek", "Controllers", "PredictedCrashReconcilerHost.cs")));
            int method = host.IndexOf("private PredictedTouchdownPassResult RunTouchdownPass(", StringComparison.Ordinal);
            Assert.True(method >= 0);
            int evaluate = host.IndexOf("PredictedTouchdownStockFate.EvaluatePass(", method, StringComparison.Ordinal);
            int deferred = host.IndexOf("ApplyDeferredRecoveryOfCommittedPredictions(", method, StringComparison.Ordinal);
            int deleted = host.IndexOf("pass.StockDeleted", method, StringComparison.Ordinal);
            Assert.True(evaluate > method && deferred > evaluate && deleted > deferred);
            string call = host.Substring(deferred, 300);
            Assert.Contains("pass.RemovedByPlayer", call);
            Assert.Contains("EffectiveState.EarliestVesselRecoveredRowUTLive", call);
            Assert.Contains("touchdownFailedIds.Add(notConverted[i])", host.Substring(deferred, 600));
        }
    }
}
