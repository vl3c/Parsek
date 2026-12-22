using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// REPUTATION-UNCUT-WALK-WRITES-FUTURE. The cold load from the main menu (the boot load)
    /// runs <see cref="LedgerOrchestrator.OnKspLoad"/> before stock sets the Planetarium, so the
    /// load clock reads 0. Its walk used to run with no cutoff and patch the committed future
    /// into stock: the running reputation (which the reputation patch writes as it is, unlike
    /// the funds and science projected minimum), world-firsts and subject science, until the
    /// deferred seed walk about a second later took it out (owner's C1 log, 15:51:43:
    /// reputation 109.88 -> 114.88 -> 109.88). The walk now cuts at the loaded save's own clock.
    /// </summary>
    [Collection("Sequential")]
    public class BootLoadSavedClockWalkTests : IDisposable
    {
        private const string Tag = "[LedgerOrchestrator]";
        private const string PatchLine = "RecalculateAndPatch: drawdown-guard authoritativeReduction=";
        private readonly List<string> logLines = new List<string>();
        private readonly bool priorStoreSuppress;

        public BootLoadSavedClockWalkTests()
        {
            priorStoreSuppress = RecordingStore.SuppressLogging;
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            RecordingStore.SuppressLogging = true;
            ResetAll();
        }

        public void Dispose()
        {
            ResetAll();
            KspStatePatcher.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            RecordingStore.SuppressLogging = priorStoreSuppress;
        }

        private static void ResetAll()
        {
            RecordingStore.ResetForTesting();
            GameStateStore.ResetForTesting();
            GameStateRecorder.ResetForTesting();
            Ledger.ResetForTesting();
            LedgerHeldWindow.ResetForTesting();
            MilestoneStore.ResetForTesting();
            EffectiveState.ResetCachesForTesting();
            ParsekScenario.ResetInstanceForTesting();
            ParsekScenario.SetOnLoadInProgressForTesting(false);
            SessionSuppressionState.ResetForTesting();
            LedgerOrchestrator.ResetForTesting();
            KerbalLoadRepairDiagnostics.Reset();
            CurrencyScenarioReadiness.ResetForTesting();
            StockShadowTakeBack.ResetForTesting();
            KspStatePatcher.SuppressUnityCallsForTesting = true;
        }

        private int PatchCount => logLines.Count(l => l.Contains(Tag) && l.Contains(PatchLine));

        /// <summary>A career with a world-first (3 rep) reached at UT 100 and a committed
        /// world-first (5 rep, 1000 funds) of a later flight at UT 800.</summary>
        private static GameAction SeedCareerWithCommittedFuture()
        {
            Ledger.AddAction(new GameAction
            {
                UT = 0.0,
                Type = GameActionType.FundsInitial,
                InitialFunds = 10000f,
            });
            Ledger.AddAction(new GameAction
            {
                UT = 100.0,
                Type = GameActionType.MilestoneAchievement,
                MilestoneId = "FirstLaunch",
                MilestoneFundsAwarded = 500f,
                MilestoneRepAwarded = 3f,
            });
            var future = new GameAction
            {
                UT = 800.0,
                Type = GameActionType.MilestoneAchievement,
                MilestoneId = "Sun/Orbit",
                MilestoneFundsAwarded = 1000f,
                MilestoneRepAwarded = 5f,
            };
            Ledger.AddAction(future);
            return future;
        }

        private static float WalkAtClockReputation(double clockUT)
        {
            LedgerOrchestrator.RecalculateAndPatchForCurrentTimelineUT(clockUT, "test-reference");
            return LedgerOrchestrator.Reputation.GetRunningRep();
        }

        // MUTATION NOTE: dropping the saved-clock branch in OnKspLoad (the plain
        // RecalculateAndPatch() for a load clock that is not ready) reds this: the patched
        // reputation and funds carry the UT 800 world-first, and no saved-clock line is written.
        [Fact]
        public void BootLoad_WithCommittedFutureMilestoneRep_PatchesReputationAtTheSavedClock()
        {
            GameAction future = SeedCareerWithCommittedFuture();
            ParsekScenario.SetOnLoadInProgressForTesting(true);

            LedgerOrchestrator.OnKspLoad(new HashSet<string>(), maxUT: 0.0,
                useCurrentUtCutoffForFutureActions: true, loadDroppedRecordingIds: null,
                loadedSaveUT: 500.0);

            ParsekScenario.SetOnLoadInProgressForTesting(false);
            float bootRep = LedgerOrchestrator.Reputation.GetRunningRep();
            double bootFunds = LedgerOrchestrator.Funds.GetRunningBalance();

            Assert.True(bootRep > 2.5f && bootRep < 3.5f, "boot reputation " + bootRep);
            Assert.Equal(10500.0, bootFunds, 1);
            Assert.Contains(logLines, l => l.Contains(Tag)
                && l.Contains("Current-UT ledger recalculation: reason=" + LedgerOrchestrator.KspLoadSavedClockReason)
                && l.Contains("cutoffUT=500"));
            Assert.Contains(logLines, l => l.Contains(Tag)
                && l.Contains("RecalculateAndPatch: actionsTotal=") && l.EndsWith("cutoffUT=500"));
            // The boot walk patched once, at the save's clock, and the committed future stays.
            Assert.Equal(1, PatchCount);
            Assert.Contains(future, Ledger.Actions);

            // The same value the deferred seed walk at the clock produces.
            Assert.Equal((double)WalkAtClockReputation(500.0), (double)bootRep, 4);

            // The clock reaching the committed row credits it.
            LedgerOrchestrator.RecalculateAndPatchForCurrentTimelineIfFutureActions(900.0, "test-later");
            Assert.True(LedgerOrchestrator.Reputation.GetRunningRep() > bootRep + 4.5f);
        }

        // A new career's boot load (save clock 0): nothing to cut at, the full walk stays.
        [Fact]
        public void BootLoad_SaveClockNotReady_KeepsTheFullWalk()
        {
            SeedCareerWithCommittedFuture();

            LedgerOrchestrator.OnKspLoad(new HashSet<string>(), maxUT: 0.0,
                useCurrentUtCutoffForFutureActions: true, loadDroppedRecordingIds: null,
                loadedSaveUT: 0.0);

            Assert.Contains(logLines, l => l.Contains(Tag)
                && l.Contains("RecalculateAndPatch: actionsTotal=") && l.EndsWith("cutoffUT=null"));
            Assert.DoesNotContain(logLines, l => l.Contains("reason=" + LedgerOrchestrator.KspLoadSavedClockReason));
        }

        // A scene outside FLIGHT / SPACECENTER / TRACKSTATION / EDITOR keeps the full walk.
        [Fact]
        public void BootLoad_SceneWithoutTheCutoff_KeepsTheFullWalk()
        {
            SeedCareerWithCommittedFuture();

            LedgerOrchestrator.OnKspLoad(new HashSet<string>(), maxUT: 0.0,
                useCurrentUtCutoffForFutureActions: false, loadDroppedRecordingIds: null,
                loadedSaveUT: 500.0);

            Assert.Contains(logLines, l => l.Contains(Tag)
                && l.Contains("RecalculateAndPatch: actionsTotal=") && l.EndsWith("cutoffUT=null"));
            Assert.DoesNotContain(logLines, l => l.Contains("saved-clock walk decision"));
        }

        // A ready load clock is unchanged: the ksp-load cutoff at that clock, the save clock unread.
        [Fact]
        public void ReadyLoadClock_KeepsTheKspLoadCutoff()
        {
            SeedCareerWithCommittedFuture();

            LedgerOrchestrator.OnKspLoad(new HashSet<string>(), maxUT: 400.0,
                useCurrentUtCutoffForFutureActions: true, loadDroppedRecordingIds: null,
                loadedSaveUT: 500.0);

            Assert.Contains(logLines, l => l.Contains(Tag)
                && l.Contains("Current-UT ledger recalculation: reason=ksp-load cutoffUT=400"));
            Assert.DoesNotContain(logLines, l => l.Contains("saved-clock walk decision"));
        }
    }
}
