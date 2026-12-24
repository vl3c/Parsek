using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// A building another mod gave a different number of levels (CustomBarnKit): the upgrade
    /// row names the building's own level and count, so the patch sets exactly that level when
    /// the timeline reaches it, and two levels that share a ledger tier stay two purchases.
    /// </summary>
    [Collection("Sequential")]
    public class FacilityOwnLevelCountTests : IDisposable
    {
        private const string Pad = "SpaceCenter/LaunchPad";
        private const string Observatory = "SpaceCenter/Observatory";

        private readonly List<string> logLines = new List<string>();

        public FacilityOwnLevelCountTests()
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

        /// <summary>The row of a move to 0-based <paramref name="index"/> on a building with
        /// <paramref name="levels"/> levels, through the event the recorder writes.</summary>
        private static GameAction Row(int index, int levels, double ut, long cseq, float cost = 1000f, bool downgrade = false)
        {
            float top = levels - 1;
            string own = StockFacilityLevels.BuildOwnLevelDetail(Pad, index, levels - 1);
            GameAction row = GameStateEventConverter.ConvertEvent(new GameStateEvent
            {
                ut = ut,
                eventType = downgrade ? GameStateEventType.FacilityDowngraded : GameStateEventType.FacilityUpgraded,
                key = Pad,
                valueBefore = (downgrade ? index + 1 : index - 1) / top, valueAfter = index / top,
                detail = FacilityUpgradeCapture.BuildUpgradeDetail(cost) + (own == null ? "" : ";" + own),
            }, null);
            row.ActionId = "r" + cseq;
            row.CaptureSequence = cseq;
            return row;
        }

        private static FacilitiesModule.FacilityState Walk(IEnumerable<GameAction> rows, out double funds, double? now = null)
        {
            var modules = new RecalculationModuleSet();
            var facilities = new FacilitiesModule();
            var money = new FundsModule();
            modules.Register(money, RecalculationModuleSet.ModuleTier.SecondTier);
            modules.Register(facilities, RecalculationModuleSet.ModuleTier.Facilities);
            var all = new List<GameAction>
            {
                new GameAction { ActionId = "seed", UT = 0, Type = GameActionType.FundsInitial, InitialFunds = 10000f },
            };
            all.AddRange(rows);
            if (now.HasValue) RecalculationEngine.Recalculate(modules, all, now.Value);
            else RecalculationEngine.Recalculate(modules, all);
            funds = money.GetRunningBalance();
            return facilities.GetFacilityState(Pad);
        }

        private static FacilityStatePatcher.FacilityLevelDecision Patch(
            FacilitiesModule.FacilityState state, int live, int levels)
        {
            return FacilityStatePatcher.ResolveFacilityLevelPatch(
                Pad, live, state.Level, levels - 1, state.LevelIndex, state.LevelCount);
        }

        [Fact]
        public void OnlyABuildingWithAnotherCount_NamesItsOwnLevel()
        {
            Assert.Equal("levelIndex=3;levelCount=5", StockFacilityLevels.BuildOwnLevelDetail(Pad, 3, 4));
            Assert.Null(StockFacilityLevels.BuildOwnLevelDetail(Pad, 1, 2));
            Assert.Null(StockFacilityLevels.BuildOwnLevelDetail(Observatory, 1, 1));
            Assert.Equal("levelIndex=1;levelCount=3", StockFacilityLevels.BuildOwnLevelDetail(Observatory, 1, 2));
            Assert.Null(StockFacilityLevels.BuildOwnLevelDetail(Pad, 1, 0));   // not loaded

            GameAction stock = Row(1, 3, 10, 1);
            Assert.Equal(0, stock.FacilityLevelCount);
            Assert.Equal(2, stock.FacilityLevelNumber);
        }

        [Theory]
        [InlineData("-1", "5")]
        [InlineData("0", "1")]
        [InlineData("x", "5")]
        [InlineData("2", null)]
        public void AnImpossibleLevel_ReadsAsNone(string index, string count)
        {
            Assert.False(StockFacilityLevels.TryParseOwnLevel(index, count, out int i, out int c));
            Assert.Equal(0, i);
            Assert.Equal(0, c);
        }

        // catches: a level bought later on the timeline that never comes back after a rewind.
        [Theory]
        [InlineData(2)]
        [InlineData(4)]
        [InlineData(5)]
        [InlineData(7)]
        public void EveryLevel_ComesBack_WhenTheTimelineReachesIt(int levels)
        {
            var rows = new List<GameAction>();
            for (int i = 1; i < levels; i++)
                rows.Add(Row(i, levels, i * 100, i));

            for (int i = 1; i < levels; i++)
            {
                FacilitiesModule.FacilityState state = Walk(rows, out double _, now: i * 100 + 50);
                var back = Patch(state, live: i - 1, levels: levels);
                Assert.True(back.ShouldWrite);
                Assert.Equal(i, back.TargetKspLevel);
                Assert.False(Patch(state, live: i, levels: levels).ShouldWrite);
                // A higher level the ledger has no row for (bought while Parsek was uninstalled,
                // sharing the ledger's tier) is never taken back.
                if (i < levels - 1)
                    Assert.False(Patch(state, live: i + 1, levels: levels).ShouldWrite);
            }
            Assert.Contains(logLines, l => l.Contains("[Facilities]") && l.Contains("ownLevel=" + levels + " of " + levels));
        }

        // catches: a level written on a building the mod has not resized yet (or no longer resizes).
        [Fact]
        public void ACountThatDoesNotMatch_WritesNothing()
        {
            FacilitiesModule.FacilityState state = Walk(new[] { Row(1, 5, 100, 1) }, out double _);
            var d = Patch(state, live: 2, levels: 3);
            Assert.False(d.ShouldWrite);
            Assert.True(d.OtherLevelCount);
            Assert.Equal(2, d.TargetKspLevel);

            // An older save's row names no own level: the building keeps the level it has.
            GameAction old = Row(3, 5, 100, 1);
            old.FacilityLevelIndex = 0;
            old.FacilityLevelCount = 0;
            Assert.True(Patch(Walk(new[] { old }, out double _), live: 3, levels: 5).OtherLevelCount);
        }

        // catches: levels 4 and 5 of 5 share ledger tier 3, so buying level 4 earlier after a
        // rewind made the timeline's level 5 free and never set.
        [Fact]
        public void TwoLevelsOfOneTier_AreTwoPurchases_AfterARewind()
        {
            var rows = new List<GameAction>
            {
                Row(3, 5, 200, 10), Row(4, 5, 300, 11),
                // After a rewind the player buys level 4 earlier.
                Row(3, 5, 100, 20),
            };
            Assert.Equal(rows[0].ToLevel, rows[1].ToLevel);

            FacilitiesModule.FacilityState state = Walk(rows, out double funds);
            Assert.Equal(8000.0, funds, 3);
            Assert.Equal(4, state.LevelIndex);
            Assert.False(rows[0].Effective);
            Assert.True(rows[1].Effective);
        }

        [Fact]
        public void ARebuild_GoesToItsOwnLevel_AndTheUpgradeAfterItIsPaidAgain()
        {
            var rows = new List<GameAction>
            {
                Row(3, 5, 100, 1), Row(2, 5, 200, 2, downgrade: true), Row(3, 5, 300, 3),
            };
            Assert.Equal(2, Walk(rows, out double _, now: 250).LevelIndex);
            Assert.Equal(3, Walk(rows, out double funds).LevelIndex);
            Assert.Equal(7000.0, funds, 3);
        }

        // Rows of an older save (no own level) mixed with new ones are compared by tier, as before.
        [Fact]
        public void AnOlderSavesRow_IsComparedByTier()
        {
            GameAction old = Row(4, 5, 200, 10);
            old.FacilityLevelIndex = 0;
            old.FacilityLevelCount = 0;
            Walk(new[] { old, Row(4, 5, 100, 20) }, out double funds);
            Assert.Equal(9000.0, funds, 3);

            old = Row(4, 5, 200, 10);
            old.FacilityLevelIndex = 0;
            old.FacilityLevelCount = 0;
            Walk(new[] { old, Row(1, 5, 100, 20) }, out funds);
            Assert.Equal(8000.0, funds, 3);
        }

        [Fact]
        public void TheRow_RoundTrips_AndNamesTheLevelThePlayerSees()
        {
            GameAction row = Row(3, 5, 100, 1);
            var root = new ConfigNode("R");
            row.SerializeInto(root);
            GameAction back = GameAction.DeserializeFrom(root.GetNodes()[0]);
            Assert.Equal(3, back.FacilityLevelIndex);
            Assert.Equal(5, back.FacilityLevelCount);
            Assert.Contains("Lv.4 ", GameActionDisplay.GetDescription(back, null));

            var stock = new ConfigNode("R");
            Row(1, 3, 100, 1).SerializeInto(stock);
            Assert.Null(stock.GetNodes()[0].GetValue(StockFacilityLevels.OwnLevelIndexKey));
            Assert.Null(stock.GetNodes()[0].GetValue(StockFacilityLevels.OwnLevelCountKey));
        }
    }
}
