using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// A mod's facility with two levels (ResearchBodies' Observatory, todo
    /// RESEARCHBODIES-SUPPORT): stock's normalized 1.0 is its level 2, so an upgrade is not
    /// filed as a level the building does not have and set again on every recalculation.
    /// </summary>
    [Collection("Sequential")]
    public class ModFacilityLevelTests
    {
        private const string Observatory = "SpaceCenter/Observatory";
        private const string LaunchPad = "SpaceCenter/LaunchPad";

        [Theory]
        [InlineData(Observatory, 0.0, 1)]
        [InlineData(Observatory, 1.0, 2)]
        [InlineData(LaunchPad, 0.5, 2)]
        [InlineData(LaunchPad, 1.0, 3)]
        [InlineData(null, 1.0, 3)]
        public void UpgradeEvent_FilesTheBuildingsOwnLevel(string facility, double normalized, int expected)
        {
            Assert.Equal(expected, StockFacilityLevels.LevelFromNormalized(facility, normalized));
            var evt = new GameStateEvent
            {
                ut = 10, eventType = GameStateEventType.FacilityUpgraded, key = facility,
                valueBefore = 0, valueAfter = normalized, detail = "cost=300000"
            };
            GameAction row = GameStateEventConverter.ConvertEvent(evt, null);
            Assert.Equal(expected, row.ToLevel);
            Assert.Equal(300000f, row.FacilityCost);
        }

        [Fact]
        public void LevelsReadFromTheSave_RoundTrip()
        {
            var levels = new Dictionary<string, float>();
            Assert.True(StockFacilityLevels.TryReadNormalized(new List<StockFacilityProbe>
            {
                new StockFacilityProbe { Id = Observatory, SavedLvl = "1", RefLevelIndex = -1 },
                new StockFacilityProbe { Id = LaunchPad, SavedLvl = "0.5", RefLevelIndex = -1 },
            }, levels, out _, out _));
            Assert.Equal(1f, levels[Observatory]);
            Assert.Equal(0.5f, levels[LaunchPad]);

            // The live building of the same save: 0-based level 1.
            Assert.Equal(2, StockFacilityLevels.ResolveLedgerLevels(new List<StockFacilityProbe>
            {
                new StockFacilityProbe { Id = Observatory, RefCount = 1, RefLevelIndex = 1 },
            }, out _, out _)[Observatory]);
        }

        // catches: SetLevel(2) on a two-level building on every recalculation (stock stops at its
        // highest level but fires the upgrade events each time).
        [Theory]
        [InlineData(1, 3, 1, false, 1)]
        [InlineData(0, 3, 1, true, 1)]
        [InlineData(1, 2, 1, false, 1)]
        [InlineData(1, 1, 1, true, 0)]
        [InlineData(1, 3, 2, true, 2)]
        [InlineData(1, 3, 0, true, 2)]
        public void Patch_NeverAsksForALevelTheBuildingDoesNotHave(
            int current, int ledger, int max, bool write, int target)
        {
            var d = FacilityStatePatcher.ResolveFacilityLevelPatch(current, ledger, max);
            Assert.Equal(write, d.ShouldWrite);
            Assert.Equal(target, d.TargetKspLevel);
        }

        [Fact]
        public void EventText_CountsTheBuildingsOwnLevels()
        {
            string text = GameStateEventDisplay.GetDisplayDescription(new GameStateEvent
            {
                eventType = GameStateEventType.FacilityUpgraded, key = Observatory, valueBefore = 0, valueAfter = 1
            });
            Assert.Contains("(lv 0 ", text);
            Assert.EndsWith(" 1)", text);
        }
    }
}
