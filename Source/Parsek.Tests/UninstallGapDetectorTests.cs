using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The uninstall gap detector (design-uninstall-gap-takeover.md section 1): the savedAtUT
    /// stamp, the pure Cold-load decision, arming the takeover record, the record's ledger
    /// persistence, and the R3 commit routing of a tree that was recording before the gap.
    /// </summary>
    [Collection("Sequential")]
    public class UninstallGapDetectorTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();
        private readonly string tempDir;

        public UninstallGapDetectorTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            LedgerOrchestrator.ResetForTesting();
            tempDir = Path.Combine(Path.GetTempPath(),
                "parsek_gap_detector_test_" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(tempDir);
        }

        public void Dispose()
        {
            LedgerOrchestrator.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            if (Directory.Exists(tempDir))
            {
                try { Directory.Delete(tempDir, true); }
                catch { }
            }
        }

        private static UninstallGapDetector.Decision Decide(string stamp, double saveUT,
            LoadKind kind = LoadKind.Cold, bool inert = false, bool fresh = false, bool held = false)
        {
            return UninstallGapDetector.Decide(kind, inert, fresh, held, stamp, saveUT);
        }

        /// <summary>Arms as the Cold load does: builds the record and adds it to the ledger.</summary>
        private static GapTakeoverRecord Arm(UninstallGapDetector.Decision d, Game.Modes? mode)
        {
            GapTakeoverRecord r = UninstallGapDetector.Arm(d, mode);
            if (r != null)
                Ledger.AddGapTakeover(r);
            return r;
        }

        // ---------------------------------------------------------------- Decide

        [Fact]
        public void EqualClock_IsNoGap()
        {
            var d = Decide("1000", 1000.0);
            Assert.False(d.IsGap);
            Assert.Equal(UninstallGapDetector.ReasonNotAfterStamp, d.Reason);
        }

        [Fact]
        public void ClockWithinTolerance_IsNoGap()
        {
            var d = Decide("1000", 1000.5);
            Assert.False(d.IsGap);
            Assert.Equal(UninstallGapDetector.ReasonNotAfterStamp, d.Reason);
        }

        [Fact]
        public void ClockAnHourPastStamp_IsGap()
        {
            var d = Decide("1000", 4600.0);
            Assert.True(d.IsGap);
            Assert.Equal(UninstallGapDetector.ReasonGap, d.Reason);
            Assert.Equal(3600.0, d.GapSeconds, 6);
            Assert.Equal(1000.0, d.StampUT);
        }

        [Fact]
        public void ClockBehindStamp_IsNoGap()
        {
            var d = Decide("5000", 1000.0);
            Assert.False(d.IsGap);
            Assert.Equal(UninstallGapDetector.ReasonNotAfterStamp, d.Reason);
        }

        [Theory]
        [InlineData(null, "no-stamp")]
        [InlineData("", "no-stamp")]
        [InlineData("garbage", "stamp-unparseable")]
        [InlineData("NaN", "stamp-unparseable")]
        public void MissingOrUnreadableStamp_IsNoGap(string stamp, string reason)
        {
            var d = Decide(stamp, 4600.0);
            Assert.False(d.IsGap);
            Assert.Equal(reason, d.Reason);
        }

        [Theory]
        [InlineData(0.0)]
        [InlineData(double.NaN)]
        [InlineData(-5.0)]
        public void ClockNotReady_IsNoGap(double saveUT)
        {
            var d = Decide("1000", saveUT);
            Assert.False(d.IsGap);
            Assert.Equal(UninstallGapDetector.ReasonSaveUTNotReady, d.Reason);
        }

        [Fact]
        public void NonColdLoad_IsNoGap()
        {
            foreach (LoadKind kind in new[] { LoadKind.PlainRewind, LoadKind.ReFlyStart, LoadKind.DiscardReFly,
                LoadKind.StockRevert, LoadKind.QuickloadFlight, LoadKind.InSessionOther })
            {
                var d = Decide("1000", 4600.0, kind: kind);
                Assert.False(d.IsGap, kind.ToString());
                Assert.Equal(UninstallGapDetector.ReasonNotCold, d.Reason);
            }
        }

        [Fact]
        public void InertGame_FreshStart_HeldLedger_AreNoGap()
        {
            Assert.Equal(UninstallGapDetector.ReasonInert, Decide("1000", 4600.0, inert: true).Reason);
            Assert.Equal(UninstallGapDetector.ReasonFreshStart, Decide("1000", 4600.0, fresh: true).Reason);
            Assert.Equal(UninstallGapDetector.ReasonLedgerHeld, Decide("1000", 4600.0, held: true).Reason);
        }

        [Fact]
        public void FormatDecision_NamesClocksAndId()
        {
            string gap = UninstallGapDetector.FormatDecision(Decide("1000", 4600.0), "gap_x");
            Assert.Equal("Gap detected: saveUT=4600 lastParsekSaveUT=1000 gap=3600.0s id=gap_x", gap);
            string none = UninstallGapDetector.FormatDecision(Decide(null, 4600.0), null);
            Assert.StartsWith("No gap: reason=no-stamp saveUT=4600", none);
        }

        // ---------------------------------------------------------------- The stamp

        [Fact]
        public void Write_IsRoundTripInvariantUnderAnotherCulture()
        {
            CultureInfo prior = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = new CultureInfo("de-DE");
                var node = new ConfigNode("SCENARIO");
                SavedAtUTStamp.Write(node, 1234.5678901234);
                Assert.Equal((1234.5678901234).ToString("R", CultureInfo.InvariantCulture),
                    node.GetValue(SavedAtUTStamp.Key));
                var d = Decide(node.GetValue(SavedAtUTStamp.Key), 1234.5678901234);
                Assert.Equal(UninstallGapDetector.ReasonNotAfterStamp, d.Reason);
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = prior;
            }
        }

        [Fact]
        public void Write_IgnoresNonFiniteClock()
        {
            var node = new ConfigNode("SCENARIO");
            SavedAtUTStamp.Write(node, double.NaN);
            Assert.False(node.HasValue(SavedAtUTStamp.Key));
        }

        [Fact]
        public void Restamp_MovesAnExistingStampOnly()
        {
            var stamped = new ConfigNode("SCENARIO");
            stamped.AddValue(SavedAtUTStamp.Key, "900");
            Assert.True(SavedAtUTStamp.Restamp(stamped, 400.0, "test"));
            Assert.Equal("400", stamped.GetValue(SavedAtUTStamp.Key));
            Assert.Contains(logLines, l => l.Contains("[UninstallGap]") && l.Contains("savedAtUT restamped 900 -> 400 (test)"));

            var bare = new ConfigNode("SCENARIO");
            Assert.False(SavedAtUTStamp.Restamp(bare, 400.0, "test"));
            Assert.False(bare.HasValue(SavedAtUTStamp.Key));
        }

        [Fact]
        public void FindParsekScenarioNode_PicksTheParsekScenario()
        {
            var game = new ConfigNode("GAME");
            var other = game.AddNode("SCENARIO");
            other.AddValue("name", "ResearchAndDevelopment");
            var parsek = game.AddNode("SCENARIO");
            parsek.AddValue("name", "ParsekScenario");
            Assert.Same(parsek, SavedAtUTStamp.FindParsekScenarioNode(game));
            Assert.Null(SavedAtUTStamp.FindParsekScenarioNode(new ConfigNode("GAME")));
        }

        [Fact]
        public void DiscardSplice_KeepsTheLandedFilesOwnStamp()
        {
            var target = new ConfigNode("SCENARIO");
            target.AddValue("name", "ParsekScenario");
            target.AddValue(SavedAtUTStamp.Key, "100");
            var live = new ConfigNode("SCENARIO");
            live.AddValue("name", "ParsekScenario");
            live.AddValue(SavedAtUTStamp.Key, "900");
            Assert.Null(RevertInterceptor.SpliceLiveParsekScenarioNode(target, live));
            Assert.Equal("100", target.GetValue(SavedAtUTStamp.Key));

            var unstamped = new ConfigNode("SCENARIO");
            unstamped.AddValue("name", "ParsekScenario");
            Assert.Null(RevertInterceptor.SpliceLiveParsekScenarioNode(unstamped, live));
            Assert.Equal("900", unstamped.GetValue(SavedAtUTStamp.Key));
        }

        // ---------------------------------------------------------------- Arm

        [Fact]
        public void Arm_NoGap_ArmsNothing()
        {
            Assert.Null(Arm(Decide("1000", 1000.0), Game.Modes.CAREER));
            Assert.Empty(Ledger.GapTakeovers);
        }

        [Fact]
        public void Arm_Career_OpensEveryCategory()
        {
            GapTakeoverRecord r = Arm(Decide("1000", 4600.0), Game.Modes.CAREER);
            Assert.NotNull(r);
            Assert.Same(r, Ledger.OpenGapTakeover);
            Assert.Equal(4600.0, r.ResumeUT);
            Assert.Equal(1000.0, r.LastParsekSaveUT);
            foreach (string c in GapTakeoverRecord.AllCategories)
                Assert.False(r.IsCategoryCaptured(c), c);
            Assert.Contains(logLines, l => l.Contains("[UninstallGap]") && l.Contains("Takeover " + r.Id + " armed"));
        }

        [Fact]
        public void Arm_ScienceSandbox_ClosesTheCategoriesTheModeLacks()
        {
            GapTakeoverRecord r = Arm(Decide("1000", 4600.0), Game.Modes.SCIENCE_SANDBOX);
            Assert.False(r.IsCategoryCaptured(GapTakeoverRecord.Tech));
            Assert.False(r.IsCategoryCaptured(GapTakeoverRecord.Subjects));
            Assert.False(r.IsCategoryCaptured(GapTakeoverRecord.SciencePool));
            Assert.True(r.IsCategoryCaptured(GapTakeoverRecord.Contracts));
            Assert.True(r.IsCategoryCaptured(GapTakeoverRecord.FundsPool));
            Assert.True(r.IsCategoryCaptured(GapTakeoverRecord.Kerbals));
        }

        [Fact]
        public void Arm_SecondGap_ClosesTheEarlierOpenTakeover()
        {
            GapTakeoverRecord first = Arm(Decide("1000", 4600.0), Game.Modes.CAREER);
            GapTakeoverRecord second = Arm(Decide("5000", 9000.0), Game.Modes.CAREER);
            Assert.True(first.Captured);
            Assert.Same(second, Ledger.OpenGapTakeover);
            Assert.Equal(9000.0, UninstallGapTakeover.LatestResumeUT(Ledger.GapTakeovers));
        }

        [Fact]
        public void LatestResumeUT_IsNaNWithoutAGap()
        {
            Assert.True(double.IsNaN(UninstallGapTakeover.LatestResumeUT(Ledger.GapTakeovers)));
        }

        // ---------------------------------------------------------------- Persistence

        [Fact]
        public void Record_RoundTripsThroughTheLedgerFile()
        {
            GapTakeoverRecord r = Arm(Decide("1000", 4600.0), Game.Modes.CAREER);
            r.MarkCaptured(GapTakeoverRecord.Tech, 3);
            r.MarkCaptured(GapTakeoverRecord.FundsPool, 1);
            string path = Path.Combine(tempDir, "ledger.pgld");
            Assert.True(Ledger.SaveToFile(path));
            Assert.Contains(GapTakeoverRecord.NodeName, File.ReadAllText(path));

            LedgerOrchestrator.ResetForTesting();
            Assert.Empty(Ledger.GapTakeovers);
            Assert.True(Ledger.LoadFromFile(path));

            Assert.Single(Ledger.GapTakeovers);
            GapTakeoverRecord back = Ledger.GapTakeovers[0];
            Assert.Equal(r.Id, back.Id);
            Assert.Equal(4600.0, back.ResumeUT);
            Assert.Equal(1000.0, back.LastParsekSaveUT);
            Assert.True(back.IsCategoryCaptured(GapTakeoverRecord.Tech));
            Assert.Equal(3, back.CategoryCount(GapTakeoverRecord.Tech));
            Assert.True(back.IsCategoryCaptured(GapTakeoverRecord.FundsPool));
            Assert.False(back.IsCategoryCaptured(GapTakeoverRecord.Contracts));
            Assert.Same(back, Ledger.OpenGapTakeover);
        }

        [Fact]
        public void Record_SavedCompleteStaysComplete_MalformedIsDropped()
        {
            var root = new ConfigNode("LEDGER");
            var done = new GapTakeoverRecord("gap_done", 50.0, 10.0);
            done.CloseRemaining();
            done.SerializeInto(root);
            ConfigNode bad = root.AddNode(GapTakeoverRecord.NodeName);
            bad.AddValue(GapTakeoverRecord.IdKey, "gap_bad");
            bad.AddValue(GapTakeoverRecord.ResumeUTKey, "not-a-number");

            List<GapTakeoverRecord> back = GapTakeoverRecord.LoadFrom(root, out int malformed);
            Assert.Equal(1, malformed);
            Assert.Single(back);
            Assert.True(back[0].Captured);
            Assert.Null(UninstallGapTakeover.FindOpen(back));
        }

        [Fact]
        public void IsInsideGap_IsAfterTheLastSaveUpToTheReinstall()
        {
            var r = new GapTakeoverRecord("gap_a", 100.0, 40.0);
            Assert.False(r.IsInsideGap(40.0));
            Assert.True(r.IsInsideGap(40.5));
            Assert.True(r.IsInsideGap(100.0));
            Assert.False(r.IsInsideGap(100.5));
        }

        // ---------------------------------------------------------------- Patch gate and pools

        [Fact]
        public void PatchGate_IsSilentWithoutATakeover_SkipsWhilePending()
        {
            Assert.False(UninstallGapTakeover.SkipPatchWhilePending(Ledger.OpenGapTakeover, GapTakeoverRecord.Tech, "PatchTechTree"));
            Assert.DoesNotContain(logLines, l => l.Contains("[UninstallGap]") && l.Contains("PatchTechTree"));

            GapTakeoverRecord r = Arm(Decide("1000", 4600.0), Game.Modes.CAREER);
            Assert.True(UninstallGapTakeover.IsCategoryPending(Ledger.OpenGapTakeover, GapTakeoverRecord.Tech));
            Assert.True(UninstallGapTakeover.SkipPatchWhilePending(Ledger.OpenGapTakeover, GapTakeoverRecord.Tech, "PatchTechTree"));
            Assert.Contains(logLines, l => l.Contains("[UninstallGap]")
                && l.Contains("PatchTechTree: skipped while takeover " + r.Id + " has not captured tech"));

            r.MarkCaptured(GapTakeoverRecord.Tech, 0);
            Assert.False(UninstallGapTakeover.SkipPatchWhilePending(Ledger.OpenGapTakeover, GapTakeoverRecord.Tech, "PatchTechTree"));
        }

        [Fact]
        public void PoolCategory_MapsEachPool()
        {
            Assert.Equal(GapTakeoverRecord.FundsPool, UninstallGapTakeover.PoolCategory(StockPool.Funds));
            Assert.Equal(GapTakeoverRecord.SciencePool, UninstallGapTakeover.PoolCategory(StockPool.Science));
            Assert.Equal(GapTakeoverRecord.ReputationPool, UninstallGapTakeover.PoolCategory(StockPool.Reputation));
        }

        // ---------------------------------------------------------------- Contract deadlines

        private static List<GameAction> AcceptWithGapDeadline()
        {
            return new List<GameAction>
            {
                new GameAction { Type = GameActionType.ContractAccept, ContractId = "c1", UT = 100,
                    DeadlineUT = 500, FundsPenalty = 8000f },
                new GameAction { Type = GameActionType.FundsEarning, UT = 4600, FundsAwarded = 10f },
            };
        }

        [Fact]
        public void PrePass_HoldsAGapDeadlineFailWhileContractsArePending()
        {
            Ledger.AddGapTakeover(new GapTakeoverRecord("gap_c", 4600.0, 300.0));
            List<GameAction> actions = AcceptWithGapDeadline();
            new ContractsModule().PrePass(actions);
            Assert.DoesNotContain(actions, a => a.Type == GameActionType.ContractFail);
            Assert.Contains(logLines, l => l.Contains("[UninstallGap]") && l.Contains("held 1 synthetic ContractFail"));
        }

        [Fact]
        public void PrePass_FailsTheDeadlineOnceContractsAreTakenOver()
        {
            var gap = new GapTakeoverRecord("gap_c", 4600.0, 300.0);
            Ledger.AddGapTakeover(gap);
            gap.MarkCaptured(GapTakeoverRecord.Contracts, 0);
            List<GameAction> actions = AcceptWithGapDeadline();
            new ContractsModule().PrePass(actions);
            Assert.Contains(actions, a => a.Type == GameActionType.ContractFail && a.ContractId == "c1");
        }

        [Fact]
        public void PrePass_ATakeoverOutcomeRowPastTheDeadline_EndsTheContractWithNoSyntheticFail()
        {
            var gap = new GapTakeoverRecord("gap_c", 4600.0, 300.0);
            Ledger.AddGapTakeover(gap);
            gap.CloseRemaining();
            List<GameAction> actions = AcceptWithGapDeadline();
            actions.Add(new GameAction { Type = GameActionType.ContractComplete, ContractId = "c1", UT = 4600,
                TakeoverId = gap.Id });
            new ContractsModule().PrePass(actions);
            Assert.DoesNotContain(actions, a => a.Type == GameActionType.ContractFail);
        }

        // ---------------------------------------------------------------- R3

        [Fact]
        public void R3_AGapCommitsTheRestoredTreeGhostOnly()
        {
            Assert.True(ParsekScenario.ShouldCommitRestoredActiveTreeForUninstallGap(true, true));
            Assert.False(ParsekScenario.ShouldCommitRestoredActiveTreeForUninstallGap(false, true));
            Assert.False(ParsekScenario.ShouldCommitRestoredActiveTreeForUninstallGap(true, false));

            foreach (GameScenes scene in new[] { GameScenes.FLIGHT, GameScenes.SPACECENTER, GameScenes.MAINMENU })
            {
                var route = ParsekScenario.ClassifyAutoCommitFidelity(
                    isAutoMerge: true, pendingState: PendingTreeState.Finalized, reFlyActive: false,
                    loadedScene: scene, out string reason, uninstallGap: true);
                Assert.Equal(ParsekScenario.AutoCommitFidelity.GhostOnly, route);
                Assert.Equal("uninstall-gap", reason);
            }
        }
    }
}
