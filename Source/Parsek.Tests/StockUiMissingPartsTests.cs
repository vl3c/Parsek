using System;
using System.Collections.Generic;
using System.Linq;
using HarmonyLib;
using Parsek.Patches;
using PreFlightTests;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The purchase button on stock's "Unavailable Experimental Parts" launch window (owner
    /// ruling 2026-12-30, design 3.13): what it buys, its label and price, when it is greyed,
    /// the note about later purchases, and the stock members the patches rest on.
    /// </summary>
    [Collection("Sequential")]
    public class StockUiMissingPartsTests : IDisposable
    {
        private static readonly Func<double, string> Fmt = ut => "D" + ((long)ut).ToString();

        public StockUiMissingPartsTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => { };
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
        }

        private static StockUiMissingParts.ListedPart Part(string name, double cost, bool unlocked = true,
            string held = null, CommittedFutureEntry later = null, params string[] freeWithIt)
        {
            return new StockUiMissingParts.ListedPart
            {
                Name = name, Title = name + " title", Cost = cost, Unlocked = unlocked,
                HeldWhy = held, LaterPurchase = later, FreeWithIt = freeWithIt
            };
        }

        private static CommittedFutureEntry Later(string part, double ut, float cost)
        {
            var row = new GameAction
            {
                UT = ut, Type = GameActionType.FundsSpending, FundsSpendingSource = FundsSpendingSource.Other,
                FundsSpent = cost, DedupKey = part, CaptureSequence = 7
            };
            var index = CommittedFutureIndex.Build(new[] { row }, id => true, id => null, null);
            return StockUiReservationPredicates.PurchasesLeftToPurchaseRule(
                index, CommittedFutureKind.PartPurchase, part, 0)[0];
        }

        private static StockUiMissingParts.Offer Build(double funds, bool rndClosed,
            Func<double, PurchaseRefusal> reserve, params StockUiMissingParts.ListedPart[] parts)
        {
            return StockUiMissingParts.Build(parts, funds, reserve, rndClosed, Fmt);
        }

        private static StockUiMissingParts.Offer Build(double funds, params StockUiMissingParts.ListedPart[] parts)
        {
            return Build(funds, false, null, parts);
        }

        [Fact]
        public void EveryPartUnlocked_BuysAll()
        {
            var o = Build(50000, Part("a", 1200), Part("b", 10800));
            Assert.Equal("Buy all parts for 12,000 funds", o.Label);
            Assert.True(o.CanClick);
            Assert.Null(o.Note);
            Assert.Equal(12000, o.Total);
        }

        [Fact]
        public void SomePartsLocked_BuysTheUnlockedOnes_AndSaysHowMany()
        {
            var o = Build(50000, Part("a", 1200), Part("locked", 0, unlocked: false), Part("b", 800));
            Assert.Equal("Buy 2 unlocked parts for 2,000 funds", o.Label);
            Assert.Equal(new[] { "a", "b" }, o.Buy.Select(p => p.Name));

            o = Build(50000, Part("a", 1200), Part("locked", 0, unlocked: false));
            Assert.Equal("Buy 1 unlocked part for 1,200 funds", o.Label);
        }

        [Fact]
        public void EveryPartLocked_LeavesStocksWindowAlone()
        {
            var o = Build(50000, Part("a", 0, unlocked: false), Part("b", 0, unlocked: false));
            Assert.False(o.HasButton);
            Assert.False(o.CanClick);
            Assert.Null(o.Note);
        }

        [Fact]
        public void HeldPart_IsNotBought_AndItsReasonIsShown()
        {
            var o = Build(50000, Part("a", 1200), Part("held", 900, held: "Purchased on D5 on timeline."));
            Assert.Equal("Buy 1 unlocked part for 1,200 funds", o.Label);
            Assert.Equal("held title: Purchased on D5 on timeline.", o.Note);

            o = Build(50000, Part("held", 900, held: "Purchased on D5 on timeline."));
            Assert.False(o.HasButton);
            Assert.Equal("held title: Purchased on D5 on timeline.", o.Note);
        }

        [Fact]
        public void IdenticalPart_IsFreeWithTheOneBoughtBeforeIt()
        {
            Assert.Equal(1600, Build(50000, Part("pod.v2", 1600, freeWithIt: "pod"), Part("pod", 1600)).Total);
            // Bought the other way round, stock charges both unless the first names the second.
            Assert.Equal(3200, Build(50000, Part("pod", 1600), Part("pod.v2", 1600, freeWithIt: "pod")).Total);
            Assert.Equal(new[] { "mk1pod.v2", "b" }, StockUiMissingParts.ParseIdenticalParts("mk1pod_v2, b,"));
            Assert.Empty(StockUiMissingParts.ParseIdenticalParts(null));
        }

        // Stock charges a twin of another tech node, so the price must count it too.
        [Fact]
        public void FreeTwins_OnlyOfTheSameTechNode()
        {
            var techs = new Dictionary<string, string> { { "same", "basicRocketry" }, { "other", "stability" } };
            Assert.Equal(new[] { "same" }, StockUiMissingParts.FreeTwins("same,other,unknown", "basicRocketry",
                n => techs.TryGetValue(n, out string t) ? t : null));
        }

        [Fact]
        public void NotEnoughFunds_Greyed_WithTheNumbers()
        {
            var o = Build(1500, Part("a", 1200), Part("b", 800));
            Assert.True(o.HasButton);
            Assert.False(o.CanClick);
            Assert.Equal("Not enough funds. Needs 2,000 funds, 1,500 free.", o.Refusal);
            Assert.Equal(o.Refusal, o.Note);
            Assert.True(Build(2000, Part("a", 1200), Part("b", 800)).CanClick);
        }

        [Fact]
        public void ReservedFunds_Greyed_OverTheTotal_NotPerPart()
        {
            double asked = 0;
            Func<double, PurchaseRefusal> reserve = total =>
            {
                asked = total;
                return new PurchaseRefusal { Refused = total > 1500, Pool = StockPool.Funds, Cost = total, Spendable = 1500 };
            };
            var o = Build(50000, false, reserve, Part("a", 1200), Part("b", 800, later: Later("b", 500, 800f)));
            Assert.Equal(2000, asked);
            Assert.False(o.CanClick);
            Assert.StartsWith("Reserved for later costs", o.Refusal);
            Assert.Contains("Needs 2,000 funds, 1,500 free.", o.Refusal);
            // The refusal wins over the earlier-purchase note.
            Assert.Equal(o.Refusal, o.Note);
            Assert.True(Build(50000, false, reserve, Part("a", 1200)).CanClick);
        }

        [Fact]
        public void ResearchBuildingDestroyed_Greyed()
        {
            var o = Build(50000, true, null, Part("a", 1200));
            Assert.False(o.CanClick);
            Assert.Equal("Repair Research and Development to buy parts.", o.Note);
        }

        [Fact]
        public void NoFundsInThisGame_OrFreeParts_NeverGreyed()
        {
            Assert.True(Build(double.NaN, Part("a", 0)).CanClick);
            var o = Build(-5, Part("a", 0));
            Assert.True(o.CanClick);
            Assert.Equal("Buy all parts for 0 funds", o.Label);
        }

        [Fact]
        public void LaterPurchases_AreNoted()
        {
            Assert.Equal("Purchased on D500 on timeline. You can purchase earlier: the later purchase is then not charged.",
                Build(50000, Part("a", 1200, later: Later("a", 500, 1200f))).Note);
            Assert.Equal("The 2 unlocked parts are purchased later on timeline. You can purchase earlier: "
                + "the later purchases are then not charged.",
                Build(50000, Part("a", 1200, later: Later("a", 500, 1200f)),
                    Part("b", 800, later: Later("b", 600, 800f))).Note);
            Assert.Equal("1 of the 2 unlocked parts is purchased later on timeline. You can purchase earlier: "
                + "the later purchase is then not charged.",
                Build(50000, Part("a", 1200, later: Later("a", 500, 1200f)), Part("b", 800)).Note);
            Assert.Equal("The 2 unlocked parts are purchased later on timeline. You can purchase earlier: "
                + "you pay for it now, and no later purchase is charged.",
                Build(50000, Part("a", 1200, later: Later("a", 500, 1200f)),
                    Part("b", 800, later: Later("b", 600, 0f))).Note);
            Assert.Equal("The 2 unlocked parts are purchased later on timeline at no cost. You can purchase earlier, "
                + "but you pay for it now.",
                Build(50000, Part("a", 1200, later: Later("a", 500, 0f)),
                    Part("b", 800, later: Later("b", 600, 0f))).Note);
        }

        [Fact]
        public void Click_GoesAheadOnlyWithWhatTheWindowSaid()
        {
            var shown = Build(50000, Part("a", 1200), Part("b", 800));
            Assert.True(StockUiMissingParts.ClickMatches(shown, shown));
            Assert.True(StockUiMissingParts.ClickMatches(shown, Build(50000, Part("a", 1000), Part("b", 800))));
            Assert.False(StockUiMissingParts.ClickMatches(shown, Build(50000, Part("a", 1300), Part("b", 800))));
            Assert.False(StockUiMissingParts.ClickMatches(shown, Build(50000, Part("a", 1200))));
            Assert.False(StockUiMissingParts.ClickMatches(shown, Build(100, Part("a", 1200), Part("b", 800))));
        }

        /// <summary>A renamed stock member would leave the button launching the ship as it is.</summary>
        [Fact]
        public void StockMembers_TheButtonRestsOn_Resolve()
        {
            Assert.NotNull(MissingPartsPurchase.RunNextTestMethod);
            Assert.NotNull(AccessTools.Method(typeof(PreFlightCheck), "Abort"));
            Assert.Equal(typeof(List<IPreFlightTest>), AccessTools.Field(typeof(PreFlightCheck), "tests").FieldType);
            Assert.Equal(typeof(int), AccessTools.Field(typeof(PreFlightCheck), "currentTest").FieldType);
            Assert.Equal(typeof(MultiOptionDialog), AccessTools.Field(typeof(PreFlightCheck), "warningDialog").FieldType);
            Assert.Equal(typeof(Dictionary<AvailablePart, int>),
                AccessTools.Field(typeof(ExperimentalPartsAvailable), "expPartsOnShip").FieldType);
            Assert.Equal(typeof(double), AccessTools.Field(typeof(CanAffordLaunchTest), "fundsAvailable").FieldType);
        }
    }
}
