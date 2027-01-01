using System.Collections.Generic;
using System.Linq;
using Parsek.Logistics;
using Xunit;

namespace Parsek.Tests.Logistics
{
    /// <summary>The cargo rows of a route's details block (<see cref="RouteCargoPresentation"/>).</summary>
    public class RouteCargoPresentationTests
    {
        private static RouteStop Drop(params InventoryPayloadItem[] parts) => new RouteStop
        {
            DeliveryManifest = new Dictionary<string, double> { { "Oxidizer", 50.0 }, { "LiquidFuel", 200.0 } },
            InventoryDeliveryManifest = parts.ToList(),
        };

        private static InventoryPayloadItem Part(string name, int quantity, string kind = null) =>
            new InventoryPayloadItem { PartName = name, IdentityHash = kind ?? name, Quantity = quantity };

        private static string Title(string part) => part == "evaScienceKit" ? "EVA Science Kit" : null;

        // catches: a row per variant (they share one setting), the recorded amounts missing, or rows in
        // the order of a dictionary.
        [Fact]
        public void OneRowPerItem_VariantsTogether()
        {
            RouteStop stop = Drop(Part("evaScienceKit", 2, "white"), Part("evaChute", 1), Part("evaScienceKit", 1, "orange"));
            RouteCargoSettings.SetDelivers(stop, "Oxidizer", isPart: false, deliver: false);
            RouteCargoSettings.SetSpaces(stop, "evaScienceKit", 4);

            List<RouteCargoPresentation.Row> rows = RouteCargoPresentation.BuildRows(new[] { stop }, null, Title);

            Assert.Equal(new[] { "LiquidFuel 200.0", "Oxidizer 50.0", "1x evaChute", "3x EVA Science Kit" },
                rows.Select(r => r.Label));
            Assert.Equal(new[] { true, false, true, true }, rows.Select(r => r.Deliver));
            Assert.Equal(new[] { false, false, true, true }, rows.Select(r => r.IsPart));
            Assert.Equal(new[] { 0, 0, 1, 4 }, rows.Select(r => r.Spaces));
            Assert.All(rows, r => Assert.Null(r.Heading));
        }

        // catches: a row whose stop the player cannot tell, a line over the only stop, or an index that
        // sends a click to another stop when a pickup stop stands between.
        [Fact]
        public void WithTwoDeliveringStops_EachStopIsNamed()
        {
            var pickup = new RouteStop { PickupManifest = new Dictionary<string, double> { { "Ore", 5.0 } } };
            var stops = new[] { Drop(), pickup, Drop() };

            List<RouteCargoPresentation.Row> rows = RouteCargoPresentation.BuildRows(
                stops, new[] { "Mun Base", "Mine", null }, Title);

            Assert.Equal(new[] { "At Mun Base:", null, null, "At stop 3:", null, null }, rows.Select(r => r.Heading));
            Assert.Equal(new[] { 0, 0, 0, 2, 2, 2 }, rows.Select(r => r.StopIndex));
            Assert.All(RouteCargoPresentation.BuildRows(stops.Take(2).ToList(), null, Title), r => Assert.Null(r.Heading));
            Assert.Empty(RouteCargoPresentation.BuildRows(null, null, null));
        }

        // catches: a "-" or "+" that does nothing without saying why.
        // The skin draws a toggle's text against its box: the row's text starts with a gap.
        [Fact]
        public void TickText_StartsWithAGap()
        {
            Assert.Equal("  LiquidFuel 154.4", RouteCargoPresentation.TickText("LiquidFuel 154.4"));
        }

        [Theory]
        [InlineData(1, true, RouteCargoPresentation.AtFewestReason, null)]
        [InlineData(5, true, null, null)]
        [InlineData(99, true, null, RouteCargoPresentation.AtMostReason)]
        [InlineData(5, false, RouteCargoPresentation.LeftOutReason, RouteCargoPresentation.LeftOutReason)]
        public void AGreyedStepSaysWhy(int spaces, bool deliver, string fewer, string more)
        {
            var row = new RouteCargoPresentation.Row { Spaces = spaces, Deliver = deliver, IsPart = true };

            Assert.Equal(fewer, row.StepBlockedReason(-1));
            Assert.Equal(more, row.StepBlockedReason(+1));
        }

        // catches: the Delivers line, the route table's cell or the capacity line still telling cargo
        // that is left out.
        [Fact]
        public void TheDeliversTextsTellWhatIsDelivered()
        {
            RouteStop stop = Drop(Part("evaChute", 1));
            var one = new List<RouteStop> { stop };
            RouteCargoSettings.SetDelivers(stop, "Oxidizer", isPart: false, deliver: false);
            RouteCargoSettings.SetDelivers(stop, "evaChute", isPart: true, deliver: false);

            Assert.Equal("200.0 LiquidFuel", LogisticsDeliveryPresentation.FormatRouteDeliveryPerCycle(one));

            var two = new List<RouteStop> { stop, Drop() };
            string line = LogisticsDeliveryPresentation.FormatRouteDeliveryPerCycle(two);
            Assert.Contains("400.0 LiquidFuel", line);
            Assert.Contains("50.0 Oxidizer", line);

            RouteCargoSettings.SetDelivers(stop, "LiquidFuel", isPart: false, deliver: false);
            Assert.Equal("(nothing)", LogisticsDeliveryPresentation.FormatRouteDeliveryPerCycle(one));
        }

        // catches: a hover of the rows outgrowing the window's one-line help strip.
        [Fact]
        public void TheHoversFitTheHelpStrip()
        {
            int budget = TooltipEchoBudgetTests.BudgetChars(LogisticsWindowUI.DefaultWindowWidth, TooltipEchoBox.SingleLine);
            foreach (string text in new[]
                     {
                         RouteCargoPresentation.DeliverTooltip, RouteCargoPresentation.SlotsTooltip,
                         RouteCargoPresentation.FewerSlotsTooltip, RouteCargoPresentation.MoreSlotsTooltip,
                         RouteCargoPresentation.AtFewestReason, RouteCargoPresentation.AtMostReason,
                         RouteCargoPresentation.LeftOutReason,
                     })
                Assert.True(text.Length <= budget, text);
        }
    }
}
