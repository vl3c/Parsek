using System;
using System.Collections.Generic;
using System.IO;
using Xunit;
using F = Parsek.Tests.PredictedTouchdownStockFateTests;

namespace Parsek.Tests
{
    /// <summary>
    /// Todo ABANDONED-STAGE-CRASH-PASS-SKIPPED-RECOVERY (owner ruling Q13b, applied late): the
    /// live recovery handler leaves committed predicted crashes alone while a Re-Fly session
    /// runs, and nothing replayed that skipped conversion after the session ended, so the
    /// committed predicted crash (crew dead, death penalty booked) stayed although the player
    /// recovered the stage. The handler now notes the recovery on the session marker; only a
    /// MERGE writes it as a VesselRecovered row, and the predicted-crash pass converts a
    /// predicted Destroyed gone from the world from that row (never from a payout or crew
    /// row tagged to the stage), through the same clone and same-id replace. Cells: skipped, merged,
    /// then converted with the money unchanged; skipped then DISCARDED, never converted;
    /// idempotence across passes, merges and a save / load; no conversion while the session
    /// runs; another launch of the same craft (same baked pid and name) left alone; a
    /// termination-only row left alone; a row from before the recorded flight refused; the
    /// marker's persistence; the merge / discard wiring.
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
        // stage OUTSIDE FLIGHT: stock's FundsChanged(VesselRecovery), the #444 funds row, the
        // VesselRecovered row (refused while a Re-Fly runs). Called during a Re-Fly it also
        // writes the funds row, which production does not (an in-session recovery is in FLIGHT,
        // where no immediate payout is paired); the cells use that as the harder shape.
        // Returns the VesselRecovered rows written.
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
                pass.RemovedByPlayer, EffectiveState.EarliestVesselRecoveredRowUTLive, null, "test", out notConverted);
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
            Assert.True(scenario.ActiveReFlySessionMarker.NoteSkippedRecovery(StageGuid, RecoveryUT, StageName, StagePid));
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
                new List<Recording> { stage }, EffectiveState.EarliestVesselRecoveredRowUTLive, null, "test",
                out List<string> refusedDuring));
            Assert.Empty(refusedDuring);
            Assert.Same(stage, RecordingStore.FindRecordingById(StageId));
            Assert.Contains(logLines, l => l.Contains("[" + PredictedEndingRecovery.LogTag + "]")
                && l.Contains("Deferred recovery of committed predicted endings skipped")
                && l.Contains("a Re-Fly session is active"));

            // A payout row tagged to the stage is never read as the recovery.
            Assert.True(double.IsNaN(EffectiveState.EarliestVesselRecoveredRowUTLive(stage)));

            // The session merges: its skipped recovery becomes a VesselRecovered row on the
            // stage's recording, then the marker clears; the next crash pass converts.
            Assert.Equal(1, SupersedeCommit.CommitSkippedRecoveriesOnMerge(scenario.ActiveReFlySessionMarker, "test-merge"));
            Assert.Single(Rows(GameActionType.VesselRecovered, StageId));
            Assert.Equal(RecoveryUT, Rows(GameActionType.VesselRecovered, StageId)[0].UT);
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

        // ================================================================== discarded session

        // Review repro: a recovery made during a Re-Fly that the player then DISCARDS. The
        // Discard reloads a world where the stage still flies and stock later deletes it as
        // predicted. RecoverLive writes the #444 payout row straight to the stage (in FLIGHT
        // production pairs no immediate payout, ShouldPatchRecoveryFundsOutsideFlight, and a
        // Discard removes the attempt's rows, design 2.12 Rule 3), so this is the defensive
        // shape: even with such a row present, nothing converts. catches: the crash pass
        // reading any recovery-flavoured row as the recovery and reviving a crew stock killed.
        [Fact]
        public void RecoverySkippedDuringReFly_ThenDiscarded_IsNeverConverted()
        {
            AddVesselLossEvent(StageId, 1300.0);
            Recording stage = PredictedCrashStage(StageId, StageGuid);
            F.CommitTreeWith(F.Core(), stage);
            ParsekScenario scenario = InstallScenario(OtherFlightReFly());
            RecoverLive(StageGuid, RecoveryUT);
            scenario.ActiveReFlySessionMarker.NoteSkippedRecovery(StageGuid, RecoveryUT, StageName, StagePid);
            Assert.Equal(0, Ledger.RemoveActionsForRecordings(new HashSet<string> { "rec_other_provisional" }, "discard"));
            scenario.ActiveReFlySessionMarker = null;
            Assert.Single(RecoveryFundsRows());

            PredictedCrashReconcilePassResult pass = CrashPass();
            Assert.Single(pass.RemovedByPlayer);
            Assert.Equal(0, ApplyDeferred(pass, out List<string> notConverted));
            Assert.Empty(notConverted);
            Recording after = RecordingStore.FindRecordingById(StageId);
            Assert.Same(stage, after);
            Assert.Equal(TerminalState.Destroyed, after.TerminalStateValue);
            Assert.True(after.TerminalPredicted);
            Assert.Equal(KerbalEndState.Dead, Rows(GameActionType.KerbalAssignment, StageId)[0].KerbalEndStateField);
            Assert.Single(Rows(GameActionType.ReputationPenalty, StageId));
            Assert.Empty(Rows(GameActionType.VesselRecovered, StageId));
            Assert.Contains(logLines, l => l.Contains("Deferred recovery pass") && l.Contains("noVesselRecoveredRow=1"));
        }

        // ================================================================== the marker

        // The skipped recovery rides the marker across a save / load (a reload between the
        // recovery and the Merge), one entry per launch, the earliest recovery kept; a marker
        // with none writes no node.
        [Fact]
        public void SkippedRecoveries_RoundTripOnTheMarker_OnePerLaunch()
        {
            ReFlySessionMarker marker = OtherFlightReFly();
            var bare = new ConfigNode("PARENT");
            marker.SaveInto(bare);
            Assert.Empty(bare.GetNode(ReFlySessionMarker.NodeName).GetNodes(ReFlySkippedRecovery.NodeName));

            Assert.True(marker.NoteSkippedRecovery(StageGuid.ToUpperInvariant(), 1600.0, StageName, StagePid));
            Assert.False(marker.NoteSkippedRecovery(StageGuid, RecoveryUT, StageName, StagePid));
            Assert.False(marker.NoteSkippedRecovery(StageGuid, 1700.0, StageName, StagePid));
            Assert.True(marker.NoteSkippedRecovery(OtherGuid, 1800.0, "Other", 0u));
            Assert.False(marker.NoteSkippedRecovery(null, 1800.0, "None", 0u));
            Assert.False(marker.NoteSkippedRecovery(OtherGuid, double.NaN, "Other", 0u));
            Assert.Equal(2, marker.SkippedRecoveries.Count);

            var parent = new ConfigNode("PARENT");
            marker.SaveInto(parent);
            ReFlySessionMarker loaded = ReFlySessionMarker.LoadFrom(parent.GetNode(ReFlySessionMarker.NodeName));
            Assert.Equal(2, loaded.SkippedRecoveries.Count);
            Assert.Equal(StageGuid, loaded.SkippedRecoveries[0].LaunchGuid);
            Assert.Equal(RecoveryUT, loaded.SkippedRecoveries[0].RecoveryUT);
            Assert.Equal(StageName, loaded.SkippedRecoveries[0].VesselName);
            Assert.Equal(StagePid, loaded.SkippedRecoveries[0].VesselPersistentId);
            Assert.Equal(OtherGuid, loaded.SkippedRecoveries[1].LaunchGuid);
            Assert.Equal(0u, loaded.SkippedRecoveries[1].VesselPersistentId);
        }

        // The wiring: the live handler notes a skipped recovery on the marker; every path that
        // ends a session as merged writes the notes before clearing the marker; no discard path
        // (nor the invoker's own marker rollback) writes them. Read comment-blind.
        [Fact]
        public void MergePathsCommitTheSkippedRecoveries_DiscardPathsNever()
        {
            string root = Path.GetFullPath(Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", ".."));
            // Comments blanked first (same length), so a commented-out call reads as absent.
            string Read(params string[] rel) => SourceScanText.StripCSharpComments(
                File.ReadAllText(Path.Combine(root, Path.Combine(rel))));

            string lifecycle = Read("Source", "Parsek", "Controllers", "ParsekScenario.VesselLifecycle.cs");
            int handler = lifecycle.IndexOf("private void ReconcileRecoveredCommittedPredictions(", StringComparison.Ordinal);
            Assert.True(handler >= 0);
            int note = lifecycle.IndexOf("ActiveReFlySessionMarker.NoteSkippedRecovery(", handler, StringComparison.Ordinal);
            int apply = lifecycle.IndexOf("ApplyRecoveryOfCommittedPredictions(", handler, StringComparison.Ordinal);
            Assert.True(note > handler && note < apply, "the Re-Fly branch notes the recovery before the conversion");

            AssertEachClearFollowsACommit(Read("Source", "Parsek", "Rewind", "SupersedeCommit.cs"), 2);
            AssertEachClearFollowsACommit(Read("Source", "Parsek", "Rewind", "MergeJournalOrchestrator.cs"), 3);

            string[][] discardFiles =
            {
                new[] { "Source", "Parsek", "Rewind", "MergeDialog.ReFlyDiscard.cs" },
                new[] { "Source", "Parsek", "Rewind", "RewindInvoker.MarkerWrite.cs" },
                new[] { "Source", "Parsek", "Rewind", "RevertInterceptor.cs" },
                new[] { "Source", "Parsek", "Rewind", "LoadTimeSweep.cs" },
                new[] { "Source", "Parsek", "Recording", "TreeDiscardPurge.cs" },
                new[] { "Source", "Parsek", "Controllers", "ParsekScenario.InSessionHandoff.cs" },
                new[] { "Source", "Parsek", "Controllers", "ParsekScenario.RewindLoad.cs" },
                new[] { "Source", "Parsek", "Controllers", "ParsekScenario.RewindStaging.cs" },
            };
            foreach (string[] f in discardFiles)
                Assert.DoesNotContain("CommitSkippedRecoveriesOnMerge", Read(f));
        }

        // Every CommitSkippedRecoveriesOnMerge call is followed (within a few lines) by a marker
        // clear, and the file holds exactly <expected> of them.
        private static void AssertEachClearFollowsACommit(string text, int expected)
        {
            int count = 0;
            int at = 0;
            while ((at = text.IndexOf("CommitSkippedRecoveriesOnMerge(", at, StringComparison.Ordinal)) >= 0)
            {
                if (text.Substring(Math.Max(0, at - 11), 11).EndsWith("static int ", StringComparison.Ordinal))
                {
                    at++;
                    continue; // the declaration (SupersedeCommit.cs)
                }
                count++;
                int clear = text.IndexOf("ClearActiveReFlySessionMarker(", at, StringComparison.Ordinal);
                Assert.True(clear > at && clear - at < 400, "a merge clear follows the commit");
                at = clear;
            }
            Assert.Equal(expected, count);
        }

        // ================================================================== idempotent

        // catches: a second pass (or the pass after a reload) converting again and filing the
        // recovery's rows a second time.
        [Fact]
        public void Conversion_IsIdempotent_AcrossPassesAndASaveLoad()
        {
            Recording stage = PredictedCrashStage(StageId, StageGuid);
            F.CommitTreeWith(F.Core(), stage);
            ParsekScenario scenario = InstallScenario(OtherFlightReFly());
            RecoverLive(StageGuid, RecoveryUT);
            ReFlySessionMarker marker = scenario.ActiveReFlySessionMarker;
            marker.NoteSkippedRecovery(StageGuid, RecoveryUT, StageName, StagePid);
            Assert.Equal(1, SupersedeCommit.CommitSkippedRecoveriesOnMerge(marker, "test-merge"));
            // a merge finisher re-running the step writes nothing new
            Assert.Equal(0, SupersedeCommit.CommitSkippedRecoveriesOnMerge(marker, "test-finisher"));
            scenario.ActiveReFlySessionMarker = null;
            Assert.Equal(1, ApplyDeferred(CrashPass(), out _));
            Assert.Equal(0, SupersedeCommit.CommitSkippedRecoveriesOnMerge(marker, "test-late"));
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
                new List<Recording> { after }, EffectiveState.EarliestVesselRecoveredRowUTLive, null, "test", out _));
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
            // even with a vessel-recovered row in place (another path wrote it)
            Ledger.AddAction(new GameAction
            {
                UT = RecoveryUT, Type = GameActionType.VesselRecovered, RecordingId = StageId, Sequence = 93,
            });
            EffectiveState.ResetCachesForTesting();

            // the deferred apply checks the live marker itself, even when a pass offers it
            var offered = new List<Recording> { stage };
            Assert.Equal(0, ParsekScenario.ApplyDeferredRecoveryOfCommittedPredictions(
                offered, EffectiveState.EarliestVesselRecoveredRowUTLive, null, "test", out List<string> notConverted));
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
            ParsekScenario scenario = InstallScenario(OtherFlightReFly());

            // the player recovers the OTHER launch during a Re-Fly that then merges: the payout
            // row and the merge's vessel-recovered row name the other launch only
            RecoverLive(OtherGuid, RecoveryUT);
            scenario.ActiveReFlySessionMarker.NoteSkippedRecovery(OtherGuid, RecoveryUT, StageName, StagePid);
            Assert.Equal(1, SupersedeCommit.CommitSkippedRecoveriesOnMerge(scenario.ActiveReFlySessionMarker, "test-merge"));
            scenario.ActiveReFlySessionMarker = null;
            List<GameAction> funds = RecoveryFundsRows();
            Assert.Single(funds);
            Assert.Equal(OtherId, funds[0].RecordingId);
            Assert.Single(Rows(GameActionType.VesselRecovered, OtherId));
            Assert.Empty(Rows(GameActionType.VesselRecovered, StageId));
            EffectiveState.ResetCachesForTesting();
            Assert.False(EffectiveState.HasRecoveryOrTerminationRowLive(mine));
            Assert.True(double.IsNaN(EffectiveState.EarliestVesselRecoveredRowUTLive(mine)));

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
                new List<Recording> { mineAfter }, EffectiveState.EarliestVesselRecoveredRowUTLive, null, "test", out _));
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
            Assert.Contains(logLines, l => l.Contains("Deferred recovery pass") && l.Contains("noVesselRecoveredRow=1"));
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
        public void EarliestVesselRecoveredRowUT_ReadsVesselRecoveredRowsOnly()
        {
            var ledger = new List<GameAction>
            {
                new GameAction { UT = 1700.0, Type = GameActionType.VesselRecovered, RecordingId = StageId },
                new GameAction { UT = 1600.0, Type = GameActionType.VesselRecovered, RecordingId = StageId },
                new GameAction { UT = 1400.0, Type = GameActionType.KerbalRecovered, RecordingId = StageId, KerbalName = Jeb },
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
            // the payout (1500) and crew-close (1400) rows a Discarded session can leave behind
            // never count: only the vessel-recovered rows do
            Assert.True(RecoveredRecordingEvidence.TryGetEarliestVesselRecoveredRowUT(StageId, ledger, out double ut));
            Assert.Equal(1600.0, ut);
            Assert.False(RecoveredRecordingEvidence.TryGetEarliestVesselRecoveredRowUT("rec-none", ledger, out ut));
            Assert.True(double.IsNaN(ut));
            Assert.False(RecoveredRecordingEvidence.TryGetEarliestVesselRecoveredRowUT(StageId, null, out _));
        }
    }
}
