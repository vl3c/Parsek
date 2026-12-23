using System;
using System.Collections.Generic;
using System.IO;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The install baseline's facility levels (todo INSTALL-BASELINE-FACILITY-LEVELS-EMPTY):
    /// the capture read a level only from the buildings stock registers with
    /// <c>ScenarioUpgradeableFacilities</c>, and those register once the scene's facility
    /// objects start, after the scenario modules loaded. The install baseline is captured in
    /// <c>ParsekScenario.OnLoad</c>, so it recorded no facility in any scene, the install
    /// levels were empty, and a building upgraded before the install went back to level 1
    /// when its rows left the walk. It now reads the saved <c>lvl</c> the way stock's
    /// <c>ProtoUpgradeable.GetLevel</c> does, and defers (then retries) when stock's facility
    /// scenario has not loaded yet.
    /// </summary>
    [Collection("Sequential")]
    public class InstallBaselineFacilityLevelsTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public InstallBaselineFacilityLevelsTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private static StockFacilityProbe Saved(string id, string lvl)
            => new StockFacilityProbe { Id = id, RefCount = 0, RefLevelIndex = -1, SavedLvl = lvl };

        private static StockFacilityProbe Live(string id, int levelIndex)
            => new StockFacilityProbe { Id = id, RefCount = 1, RefLevelIndex = levelIndex, SavedLvl = "0" };

        // The preparsek-midcareer fixture's facility node (lane MCI-1): four facilities at
        // stock's middle tier, the rest basic, no building registered (Space Center OnLoad).
        private static List<StockFacilityProbe> MidCareerSpaceCenterOnLoad()
        {
            return new List<StockFacilityProbe>
            {
                Saved("SpaceCenter/LaunchPad", "0.5"),
                Saved("SpaceCenter/Runway", "0"),
                Saved("SpaceCenter/VehicleAssemblyBuilding", "0"),
                Saved("SpaceCenter/SpaceplaneHangar", "0"),
                Saved("SpaceCenter/TrackingStation", "0.5"),
                Saved("SpaceCenter/AstronautComplex", "0.5"),
                Saved("SpaceCenter/MissionControl", "0.5"),
                Saved("SpaceCenter/ResearchAndDevelopment", "0"),
                Saved("SpaceCenter/Administration", "0"),
                Saved("SpaceCenter/FlagPole", "0"),
            };
        }

        // catches: the install baseline recording no facility in the Space Center (no
        // building registered at OnLoad), so the install levels read empty.
        [Fact]
        public void TryReadNormalized_NoBuildingRegistered_ReadsTheSavedLevels()
        {
            var levels = new Dictionary<string, float>(StringComparer.Ordinal);
            bool read = StockFacilityLevels.TryReadNormalized(
                MidCareerSpaceCenterOnLoad(), levels, out int fromSave, out string deferral);

            Assert.True(read);
            Assert.Null(deferral);
            Assert.Equal(10, fromSave);
            Assert.Equal(10, levels.Count);
            Assert.Equal(0.5f, levels["SpaceCenter/LaunchPad"]);
            Assert.Equal(0.5f, levels["SpaceCenter/MissionControl"]);
            Assert.Equal(0f, levels["SpaceCenter/Runway"]);
        }

        // catches: a registered building's level losing to the save's (stock's GetLevel order).
        [Fact]
        public void TryReadNormalized_RegisteredBuilding_WinsOverTheSavedLevel()
        {
            var probes = new List<StockFacilityProbe>
            {
                Live("SpaceCenter/VehicleAssemblyBuilding", 2),
                Saved("SpaceCenter/LaunchPad", "0.5"),
            };
            var levels = new Dictionary<string, float>(StringComparer.Ordinal);
            Assert.True(StockFacilityLevels.TryReadNormalized(probes, levels, out int fromSave, out _));
            Assert.Equal(1, fromSave);
            Assert.Equal(1f, levels["SpaceCenter/VehicleAssemblyBuilding"]);
            Assert.Equal(0.5f, levels["SpaceCenter/LaunchPad"]);
        }

        // catches: an empty facility scenario (ParsekScenario loaded first) read as "every
        // facility at level 1" instead of a deferral.
        [Fact]
        public void TryReadNormalized_NoFacilityYet_DefersAndLeavesTheLevels()
        {
            var levels = new Dictionary<string, float>(StringComparer.Ordinal) { { "keep", 1f } };
            Assert.False(StockFacilityLevels.TryReadNormalized(
                new List<StockFacilityProbe>(), levels, out _, out string deferral));
            Assert.Equal("stock's facility scenario holds no facility yet", deferral);
            Assert.Single(levels);
        }

        // catches: the bug end to end - an install read in the Space Center, a pad the
        // player upgraded 2 -> 3 in Parsek, the row leaving the walk at a rewind: the patch
        // writes the pad back to the install level 2, not level 1.
        [Fact]
        public void SpaceCenterInstall_RowLeavesTheWalk_DefaultsToTheInstallLevel()
        {
            var install = new GameStateBaseline { ut = 185734 };
            Assert.True(StockFacilityLevels.TryReadNormalized(
                MidCareerSpaceCenterOnLoad(), install.facilityLevels, out _, out _));

            Dictionary<string, int> installLevels = FacilitiesModule.ResolveInstallLevels(
                new List<GameStateBaseline> { install }, new List<GameAction>(), out int paidFallbacks);
            Assert.Equal(0, paidFallbacks);
            Assert.Equal(2, installLevels["SpaceCenter/LaunchPad"]);
            Assert.Equal(2, installLevels["SpaceCenter/MissionControl"]);
            Assert.Equal(1, installLevels["SpaceCenter/Runway"]);

            Dictionary<string, FacilitiesModule.FacilityState> targets =
                FacilityStatePatcher.BuildFacilityPatchTargets(
                    new Dictionary<string, FacilitiesModule.FacilityState>(),
                    new[] { "SpaceCenter/LaunchPad" },
                    knownFacilityIdsToDefault: null,
                    installLevels: installLevels,
                    installDefaultCount: out int installDefaults);
            Assert.Equal(1, installDefaults);
            Assert.Equal(2, targets["SpaceCenter/LaunchPad"].Level);
        }

        // catches: the deferred install baseline never completed, or completed over levels
        // it already holds.
        [Fact]
        public void TryCompleteDeferredFacilityLevels_FillsOnceAndClearsTheReason()
        {
            var baseline = new GameStateBaseline
            {
                ut = 100,
                facilityLevelsDeferral = "stock's facility scenario holds no facility yet"
            };

            Assert.False(GameStateBaseline.TryCompleteDeferredFacilityLevels(
                baseline, new List<StockFacilityProbe>(), out _, out string still));
            Assert.NotNull(still);
            Assert.NotNull(baseline.facilityLevelsDeferral);
            Assert.Empty(baseline.facilityLevels);

            Assert.True(GameStateBaseline.TryCompleteDeferredFacilityLevels(
                baseline, MidCareerSpaceCenterOnLoad(), out int fromSave, out string deferral));
            Assert.Null(deferral);
            Assert.Equal(10, fromSave);
            Assert.Null(baseline.facilityLevelsDeferral);
            Assert.Equal(0.5f, baseline.facilityLevels["SpaceCenter/LaunchPad"]);

            // Nothing owed any more: a second completion changes nothing.
            baseline.facilityLevels["SpaceCenter/LaunchPad"] = 1f;
            Assert.False(GameStateBaseline.TryCompleteDeferredFacilityLevels(
                baseline, MidCareerSpaceCenterOnLoad(), out _, out _));
            Assert.Equal(1f, baseline.facilityLevels["SpaceCenter/LaunchPad"]);
        }

        [Fact]
        public void TryCompleteDeferredFacilityLevels_NothingOwed_ReturnsFalse()
        {
            Assert.False(GameStateBaseline.TryCompleteDeferredFacilityLevels(
                null, MidCareerSpaceCenterOnLoad(), out _, out _));
            var read = new GameStateBaseline();
            Assert.False(GameStateBaseline.TryCompleteDeferredFacilityLevels(
                read, MidCareerSpaceCenterOnLoad(), out _, out _));
            Assert.Empty(read.facilityLevels);
        }

        // catches: a sandbox or science game (no facility scenario) retrying for nothing,
        // or a career deferral never retried.
        [Fact]
        public void ShouldRetryDeferredFacilityLevels_CareerDeferralOnly()
        {
            var deferred = new GameStateBaseline { facilityLevelsDeferral = "x" };
            Assert.True(GameStateBaseline.ShouldRetryDeferredFacilityLevels(deferred, isCareer: true));
            Assert.False(GameStateBaseline.ShouldRetryDeferredFacilityLevels(deferred, isCareer: false));
            Assert.False(GameStateBaseline.ShouldRetryDeferredFacilityLevels(new GameStateBaseline(), isCareer: true));
            Assert.False(GameStateBaseline.ShouldRetryDeferredFacilityLevels(null, isCareer: true));
        }

        [Theory]
        [InlineData(1, 0f)]
        [InlineData(2, 0.5f)]
        [InlineData(3, 1f)]
        [InlineData(0, 0f)]
        [InlineData(7, 1f)]
        public void NormalizedFromLedgerLevel_IsTheInverseOfTheLedgerMapping(int ledger, float expected)
        {
            float norm = StockFacilityLevels.NormalizedFromLedgerLevel("SpaceCenter/LaunchPad", ledger);
            Assert.Equal(expected, norm);
            Assert.Equal(Math.Max(1, Math.Min(3, ledger)), FacilitiesModule.LedgerLevelFromNormalized("SpaceCenter/LaunchPad", norm));
        }

        // The capture line's facility clause (MCI-1 reads it): the upgraded facilities named,
        // sorted, invariant.
        [Fact]
        public void FormatFacilityLevels_NamesTheUpgradedFacilities()
        {
            var levels = new Dictionary<string, float>(StringComparer.Ordinal);
            StockFacilityLevels.TryReadNormalized(MidCareerSpaceCenterOnLoad(), levels, out int fromSave, out _);
            Assert.Equal(
                "facility levels: 10 read, 10 from the save's facility node, 4 above level 1 ["
                + "SpaceCenter/AstronautComplex:2,SpaceCenter/LaunchPad:2,"
                + "SpaceCenter/MissionControl:2,SpaceCenter/TrackingStation:2]",
                StockFacilityLevels.FormatReadLevels(levels, fromSave, null));
            Assert.Equal("facility levels deferred: why",
                StockFacilityLevels.FormatReadLevels(levels, 0, "why"));
        }

        // catches: the read levels not reaching the baseline file, or the runtime-only
        // deferral reason leaking into it.
        [Fact]
        public void ReadLevels_SurviveTheBaselineFile_DeferralDoesNot()
        {
            var baseline = new GameStateBaseline { ut = 42, facilityLevelsDeferral = "x" };
            StockFacilityLevels.TryReadNormalized(MidCareerSpaceCenterOnLoad(), baseline.facilityLevels, out _, out _);
            var node = new ConfigNode("BASELINE");
            baseline.SerializeInto(node);
            foreach (ConfigNode.Value v in node.values)
                Assert.DoesNotContain("defer", v.name, StringComparison.OrdinalIgnoreCase);

            GameStateBaseline loaded = GameStateBaseline.DeserializeFrom(node);
            Assert.Null(loaded.facilityLevelsDeferral);
            Assert.Equal(10, loaded.facilityLevels.Count);
            Assert.Equal(0.5f, loaded.facilityLevels["SpaceCenter/TrackingStation"]);
        }
        // catches: the capture going back to reading only the registered buildings
        // (facilityRefs), which are empty in every scene at OnLoad.
        [Fact]
        public void CaptureCurrentState_ReadsFacilitiesThroughTheProbeResolver()
        {
            string path = Path.Combine(OptimizerRepeatPassSweepTests.RepoRoot(),
                "Source", "Parsek", "GameActions", "GameStateBaseline.cs");
            string text = SourceScanText.StripCSharpComments(SourceTextCache.ReadAllText(path));
            int start = text.IndexOf("public static GameStateBaseline CaptureCurrentState()", StringComparison.Ordinal);
            int end = text.IndexOf("internal static bool TryCompleteDeferredFacilityLevels(", StringComparison.Ordinal);
            Assert.True(start >= 0 && end > start);
            string body = text.Substring(start, end - start);
            Assert.Contains("StockFacilityLevels.TryReadNormalized(StockFacilityLevels.ReadLive(),", body);
            Assert.DoesNotContain("facilityRefs", body);
        }
    }
}
