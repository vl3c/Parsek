using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The uninstall gap takeover's stock readiness and retry (todo
    /// GAP-TAKEOVER-FACILITIES-NEVER-CAPTURED, lane MCI-3): the facilities category read its
    /// levels only from the live buildings stock registers once the scene's facility objects
    /// start, so in the Space Center (whose load walks run before that) it deferred on every
    /// walk and the takeover stayed open. It now falls back to the level the save's facility
    /// node holds (stock's own <c>ProtoUpgradeable.GetLevel</c> fallback), and a takeover the
    /// cold load's walk leaves open gets a bounded retry. Also the tech category's target set
    /// at ResumeUT counts every effective research row, walked or not (the takeover runs at
    /// the walk's top, so on a cold load no row is marked affordable yet).
    /// </summary>
    [Collection("Sequential")]
    public class UninstallGapTakeoverReadinessTests : IDisposable
    {
        private const double LastSave = 351.64;
        private const double Resume = 951.64;
        private readonly List<string> logLines = new List<string>();

        public UninstallGapTakeoverReadinessTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            Ledger.ResetForTesting();
            LedgerOrchestrator.ResetUninstallGapSeamsForTesting();
        }

        public void Dispose()
        {
            LedgerOrchestrator.ResetUninstallGapSeamsForTesting();
            Ledger.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private static GapTakeoverRecord Gap() => new GapTakeoverRecord("gap_ready", Resume, LastSave);

        private static LedgerOrchestrator.GapFacilityProbe Saved(string id, string lvl)
            => new LedgerOrchestrator.GapFacilityProbe { Id = id, RefCount = 0, RefLevelIndex = -1, SavedLvl = lvl };

        private static LedgerOrchestrator.GapFacilityProbe Live(string id, int levelIndex)
            => new LedgerOrchestrator.GapFacilityProbe { Id = id, RefCount = 1, RefLevelIndex = levelIndex, SavedLvl = "0" };

        // ---------------------------------------------------------------- facility readiness

        // catches: the Space Center case of MCI-3 - no building registered yet, so every
        // walk deferred; the saved level is stock's own answer there.
        [Fact]
        public void FacilityLevels_NoBuildingRegistered_ReadTheSavedLevel()
        {
            var probes = new List<LedgerOrchestrator.GapFacilityProbe>
            {
                Saved("SpaceCenter/LaunchPad", "0"),
                Saved("SpaceCenter/TrackingStation", "0.5"),
                Saved("SpaceCenter/VehicleAssemblyBuilding", "1"),
            };
            Dictionary<string, int> levels = LedgerOrchestrator.ResolveGapFacilityLevels(
                probes, out int fromSave, out string deferral);
            Assert.NotNull(levels);
            Assert.Null(deferral);
            Assert.Equal(3, fromSave);
            Assert.Equal(1, levels["SpaceCenter/LaunchPad"]);
            Assert.Equal(2, levels["SpaceCenter/TrackingStation"]);
            Assert.Equal(3, levels["SpaceCenter/VehicleAssemblyBuilding"]);
        }

        // catches: a live building's level losing to a stale saved one.
        [Fact]
        public void FacilityLevels_LiveBuilding_WinsOverTheSavedLevel()
        {
            var probes = new List<LedgerOrchestrator.GapFacilityProbe>
            {
                Live("SpaceCenter/TrackingStation", 2),
                Saved("SpaceCenter/LaunchPad", "0.5"),
            };
            Dictionary<string, int> levels = LedgerOrchestrator.ResolveGapFacilityLevels(
                probes, out int fromSave, out string deferral);
            Assert.NotNull(levels);
            Assert.Equal(3, levels["SpaceCenter/TrackingStation"]);
            Assert.Equal(2, levels["SpaceCenter/LaunchPad"]);
            Assert.Equal(1, fromSave);
        }

        // catches: a takeover filed before stock's facility scenario loaded (nothing to
        // compare against would read as every facility at level 1).
        [Fact]
        public void FacilityLevels_NoFacility_Defers()
        {
            Assert.Null(LedgerOrchestrator.ResolveGapFacilityLevels(
                new List<LedgerOrchestrator.GapFacilityProbe>(), out _, out string deferral));
            Assert.Contains("no facility", deferral);
            Assert.Null(LedgerOrchestrator.ResolveGapFacilityLevels(null, out _, out deferral));
            Assert.NotNull(deferral);
        }

        // catches: a facility with no readable level silently dropped (its gap upgrade lost).
        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData("high")]
        [InlineData("NaN")]
        public void FacilityLevels_OneUnreadable_DefersNamingIt(string lvl)
        {
            var probes = new List<LedgerOrchestrator.GapFacilityProbe>
            {
                Saved("SpaceCenter/LaunchPad", "0"),
                Saved("SpaceCenter/TrackingStation", lvl),
            };
            Assert.Null(LedgerOrchestrator.ResolveGapFacilityLevels(probes, out _, out string deferral));
            Assert.Contains("SpaceCenter/TrackingStation", deferral);
        }

        [Fact]
        public void FacilityLevels_NullBuildingReference_Defers()
        {
            var probes = new List<LedgerOrchestrator.GapFacilityProbe>
            {
                new LedgerOrchestrator.GapFacilityProbe { Id = "SpaceCenter/Runway", RefCount = 1, RefLevelIndex = -1, SavedLvl = "0" },
            };
            Assert.Null(LedgerOrchestrator.ResolveGapFacilityLevels(probes, out _, out string deferral));
            Assert.Contains("SpaceCenter/Runway", deferral);
        }

        // ---------------------------------------------------------------- retry decision

        [Fact]
        public void DecideRetry_NoOpenTakeover_IsDone()
        {
            Assert.Equal(UninstallGapTakeover.RetryDecision.Done,
                UninstallGapTakeover.DecideRetry(null, 0, UninstallGapTakeover.RetryMaxAttempts));
            GapTakeoverRecord done = Gap();
            done.CloseRemaining();
            Assert.Equal(UninstallGapTakeover.RetryDecision.Done,
                UninstallGapTakeover.DecideRetry(done, 3, UninstallGapTakeover.RetryMaxAttempts));
        }

        // catches: ten pointless walks and a misleading Warn on a ledger held unreadable.
        [Fact]
        public void DecideRetry_LedgerHeldUnreadable_IsDone()
        {
            Assert.Equal(UninstallGapTakeover.RetryDecision.Done,
                UninstallGapTakeover.DecideRetry(Gap(), 0, UninstallGapTakeover.RetryMaxAttempts,
                    ledgerHeldUnreadable: true));
        }

        // catches: an open category with no stock hook left open for the scene (no retry),
        // and an unbounded retry.
        [Fact]
        public void DecideRetry_OpenTakeover_RetriesUpToTheBoundThenGivesUp()
        {
            GapTakeoverRecord open = Gap();
            for (int i = 0; i < UninstallGapTakeover.RetryMaxAttempts; i++)
                Assert.Equal(UninstallGapTakeover.RetryDecision.Retry,
                    UninstallGapTakeover.DecideRetry(open, i, UninstallGapTakeover.RetryMaxAttempts));
            Assert.Equal(UninstallGapTakeover.RetryDecision.GiveUp,
                UninstallGapTakeover.DecideRetry(open, UninstallGapTakeover.RetryMaxAttempts,
                    UninstallGapTakeover.RetryMaxAttempts));
            Assert.True(UninstallGapTakeover.RetryMaxAttempts > 0);
        }

        // ---------------------------------------------------------------- the runner

        private static GapTakeoverRecord GapOpenOnlyFor(string category)
        {
            GapTakeoverRecord gap = Gap();
            foreach (string c in GapTakeoverRecord.AllCategories)
                if (c != category)
                    gap.MarkCaptured(c, 0);
            return gap;
        }

        // catches: the MCI-3 defect end to end through the runner - a deferred facilities
        // category is captured by the next run once its levels read, and the takeover
        // completes.
        [Fact]
        public void Runner_DeferredFacilities_CapturedByTheRetry_TakeoverCompletes()
        {
            Ledger.AddGapTakeover(GapOpenOnlyFor(GapTakeoverRecord.Facilities));
            Dictionary<string, int> live = null;
            LedgerOrchestrator.GapFacilityLevelsForTesting = () => live;

            Assert.Equal(0, LedgerOrchestrator.EnsureUninstallGapTakeover(false));
            Assert.NotNull(Ledger.OpenGapTakeover);
            Assert.Equal(UninstallGapTakeover.RetryDecision.Retry,
                UninstallGapTakeover.DecideRetry(Ledger.OpenGapTakeover, 0, UninstallGapTakeover.RetryMaxAttempts));
            Assert.Contains(logLines, l => l.Contains("[UninstallGap]") && l.Contains("deferring facilities"));

            live = new Dictionary<string, int>(StringComparer.Ordinal)
            {
                { "SpaceCenter/LaunchPad", 1 },
                { "SpaceCenter/TrackingStation", 2 },
            };
            Assert.Equal(1, LedgerOrchestrator.EnsureUninstallGapTakeover(false));
            Assert.Null(Ledger.OpenGapTakeover);
            Assert.Equal(UninstallGapTakeover.RetryDecision.Done,
                UninstallGapTakeover.DecideRetry(Ledger.OpenGapTakeover, 1, UninstallGapTakeover.RetryMaxAttempts));
            Assert.Contains(logLines, l => l.Contains("[UninstallGap]")
                && l.Contains("took over facilities for gap_ready at ut=951.64")
                && l.Contains("ids=[SpaceCenter/TrackingStation->2]"));
            Assert.Contains(logLines, l => l.Contains("[UninstallGap]")
                && l.Contains("takeover complete id=gap_ready") && l.Contains("resumeUT=951.64"));
            GameAction row = Ledger.Actions.Single(a => a.Type == GameActionType.FacilityUpgrade);
            Assert.Equal("SpaceCenter/TrackingStation", row.FacilityId);
            Assert.Equal(2, row.ToLevel);
            Assert.Equal(Resume, row.UT);
            Assert.Equal("gap_ready", row.TakeoverId);
        }

        // ---------------------------------------------------------------- tech target

        // catches: MCI-3's filed=2 - the donor's basicRocketry row (before the last Parsek
        // save) not yet walked, so the patch's target set lacked it and the takeover filed it
        // as gap progress.
        [Fact]
        public void Tech_AnUnwalkedResearchRowBeforeTheGap_IsTheLedgers_NotTakenOver()
        {
            var effective = new List<GameAction>
            {
                new GameAction { Type = GameActionType.ScienceSpending, NodeId = "basicRocketry", UT = 349.04, Cost = 5f },
            };
            Assert.False(effective[0].Affordable);
            List<GameAction> rows = UninstallGapTakeover.SelectTech(Gap(),
                new[] { "start", "basicRocketry", "engineering101" }, new[] { "start" }, effective,
                out UninstallGapTakeover.SelectStats stats, effective);
            Assert.Equal(new[] { "engineering101" }, rows.Select(r => r.NodeId).ToArray());
            Assert.Equal(1, stats.Filed);
            Assert.Equal(0, stats.Duplicates);
        }

        // The mirror: an effective row dated after the reinstall is not the ledger's at
        // ResumeUT, so the gap's node is still taken over (owner ruling 9 keeps it now).
        [Fact]
        public void Tech_AResearchRowAfterTheReinstall_DoesNotJoinTheTarget()
        {
            var effective = new List<GameAction>
            {
                new GameAction { Type = GameActionType.ScienceSpending, NodeId = "engineering101", UT = Resume + 100, Cost = 5f, RecordingId = "rec" },
            };
            List<GameAction> rows = UninstallGapTakeover.SelectTech(Gap(),
                new[] { "start", "engineering101" }, new[] { "start" }, effective,
                out UninstallGapTakeover.SelectStats stats, effective);
            Assert.Equal(new[] { "engineering101" }, rows.Select(r => r.NodeId).ToArray());
        }
    }
}
