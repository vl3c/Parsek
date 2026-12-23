using System;
using System.Collections.Generic;
using Parsek;
using Parsek.Logistics;
using Xunit;

namespace Parsek.Tests.Logistics
{
    /// <summary>
    /// A lost route's row looks lost (todo DESIGN-REVIEW-2026-12-23 S7-G3 / S8-G3): a running route
    /// whose end is gone keeps its status, so the row and the main window's red Logistics button
    /// read <see cref="RouteLostEnd"/>. Driven through the window's own hold step and the Status
    /// cell and hover it feeds.
    /// </summary>
    [Collection("Sequential")]
    public class RouteLostEndTests : IDisposable
    {
        private const RouteDispatchEvaluator.EligibilityFailureKind EndpointLost =
            RouteDispatchEvaluator.EligibilityFailureKind.EndpointLost;
        private const string BaseGuid = "aaaaaaaabbbbccccddddeeeeeeeeeeee";

        public RouteLostEndTests()
        {
            Reset();
        }

        public void Dispose()
        {
            Reset();
        }

        private static void Reset()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            RecordingStore.ResetForTesting();
            RouteStore.ResetForTesting();
            Ledger.ResetForTesting();
            EffectiveState.ResetCachesForTesting();
            RewindVesselHold.ResetForTesting();
            PlaybackScopeTracker.Reset();
            SavedFlightHold.ResetForTesting();
        }

        private static RouteStop Stop(uint pid, string guid = null)
            => new RouteStop
            {
                Endpoint = new RouteEndpoint { VesselPersistentId = pid, LaunchGuid = guid, BodyName = "Mun", IsSurface = true },
                DeliveryManifest = new Dictionary<string, double> { { "LiquidFuel", 10.0 } },
            };

        private static Route LostRoute(string detail, RouteStatus status = RouteStatus.Active)
        {
            var route = new Route
            {
                Id = "route-lost", Name = "Base run", Status = status, IsKscOrigin = true, BackingMissionTreeId = "t1",
                CompletedCycles = 3, Stops = new List<RouteStop> { Stop(4242u, BaseGuid), Stop(77u) },
            };
            route.RecordHold(EndpointLost, detail, 0.0, 900.0);
            return route;
        }

        private static bool Missing(RouteEndpoint endpoint, out string reason)
        {
            reason = "no-vessel-within-radius";
            return false;
        }

        // The Status cell and hover the window builds for the route.
        private static LogisticsRoutePresentation.StatusCell Row(Route route, out string hover)
        {
            var leg = new LogisticsWindowUI.RouteLegibility
            {
                HoldCellText = LogisticsHoldPresentation.StatusCellText(route.LastHoldKind, route.LastHoldDetail, 0.0),
            };
            LogisticsWindowUI.ApplyStandingEndpointHold(route, ref leg, 1200.0, Missing, ut => "Y1, D05, 12:00");
            var cell = LogisticsRoutePresentation.ClassifyStatus(
                route.Status, false, false, leg.HoldCellText, route.CompletedCycles, leg.OriginLost, leg.EndLost);
            hover = LogisticsRoutePresentation.StatusTooltip(cell, route.Status, leg.HoldText, route.CompletedCycles,
                0.0, double.NaN, leg.OriginLost, ut => "Y1, D05, 12:00");
            return cell;
        }

        // catches S7-G3: the row of a route whose base is gone reading "Held: destination vessel
        // lost" in yellow, like a full tank, with a hover that names a button nobody draws.
        [Theory]
        [InlineData("stop-0-no-vessel-within-radius", "Broken: destination lost",
            "Last run held on Y1, D05, 12:00: destination vessel could not be found - each run looks again"
            + " within 100 m of its place; delete this route if it is gone for good.")]
        [InlineData("stop-0-pid-miss-no-surface-fallback", "Broken: destination lost",
            "Last run held on Y1, D05, 12:00: destination vessel could not be found - create the route again"
            + " from a new flight.")]
        [InlineData("origin-no-vessel-within-radius", "Broken: origin lost",
            "Last run held on Y1, D05, 12:00: origin vessel could not be found - each run looks again"
            + " within 100 m of its place; delete this route if it is gone for good.")]
        [InlineData("stop-0-endpoint-station-off-orbit:Gone", "Broken: destination lost",
            "Last run held on Y1, D05, 12:00: destination station is gone - the route cannot deliver without it.")]
        public void Row_RunningRouteThatLostAnEnd_IsRedAndSaysWhatToDo(string detail, string text, string sentence)
        {
            Route route = LostRoute(detail);
            var cell = Row(route, out string hover);
            Assert.Equal(LogisticsRoutePresentation.StatusWord.Broken, cell.Word);
            Assert.Equal(text, cell.Text);
            Assert.Equal(ParsekUI.StatusColorKind.Red, cell.Color);
            Assert.Equal(sentence, hover);
            Assert.True(RouteLostEnd.Any(new List<Route> { null, route }, 1200.0));
        }

        // Mirror: an end that comes back by itself, a station that is only off its orbit, any other
        // hold, and a route that runs nothing keep their own word, and the button stays plain.
        [Theory]
        [InlineData("stop-0-endpoint-station-off-orbit:Moved", (int)RouteStatus.Active)]
        [InlineData("stop-0-endpoint-chain-ghosted:2000", (int)RouteStatus.Active)]
        [InlineData("stop-0-endpoint-chain-ghosted", (int)RouteStatus.Active)]
        [InlineData("stop-0-no-vessel-within-radius", (int)RouteStatus.Paused)]
        public void Row_NotLost_IsHeld(string detail, int status)
        {
            Route route = LostRoute(detail, (RouteStatus)status);
            Assert.Equal(LogisticsRoutePresentation.StatusWord.Held, Row(route, out _).Word);
            Assert.False(RouteLostEnd.Any(new List<Route> { route }, 1200.0));
        }

        [Fact]
        public void OtherKinds_AreNoLoss()
        {
            foreach (RouteDispatchEvaluator.EligibilityFailureKind kind in
                (RouteDispatchEvaluator.EligibilityFailureKind[])Enum.GetValues(typeof(RouteDispatchEvaluator.EligibilityFailureKind)))
                Assert.Equal(kind == EndpointLost, RouteLostEnd.IsLoss(kind, "stop-0-no-live-vessels"));
            Assert.True(RouteLostEnd.IsLoss(EndpointLost, null));
            Assert.False(RouteLostEnd.Any(null, 0.0));
        }

        // The seam to X1-G1: an older run recorded the end as lost, and now a rewind holds the ship
        // back for its saved flight. It is not lost, and the row says until when.
        [Fact]
        public void EndHeldForASavedFlightNow_IsNotLost()
        {
            CommitBaseFlight();
            Route route = LostRoute("stop-0-no-vessel-within-radius");
            Assert.False(RouteLostEnd.TryGet(route, 1200.0, out _));
            // The other stop is lost: no ship coming back makes the route run.
            route.RecordHold(EndpointLost, "stop-1-no-vessel-within-radius", 0.0, 900.0);
            Assert.Equal("Broken: destination lost", Row(route, out _).Text);
        }

        private static void CommitBaseFlight()
        {
            var snapshot = new ConfigNode("VESSEL");
            snapshot.AddValue("sit", "LANDED");
            snapshot.AddValue("type", "Base");
            snapshot.AddNode("PART").AddValue("name", "probeCoreOcto");
            RecordingStore.AddRecordingWithTreeForTesting(new Recording
            {
                RecordingId = "base-flight", VesselName = "Base", VesselPersistentId = 4242u, RecordedVesselGuid = BaseGuid,
                ExplicitStartUT = 1100.0, ExplicitEndUT = 2000.0, TerminalStateValue = TerminalState.Landed, VesselSnapshot = snapshot,
            });
            PlaybackScopeTracker.NotePlayhead("base-flight", 1000.0, 1100.0);
        }

        // A stopped route's hover names Re-scan only where the detail block draws a live one.
        [Fact]
        public void StoppedRoute_HoverNamesRescanOnlyWhenOffered()
        {
            var cell = LogisticsRoutePresentation.ClassifyStatus(RouteStatus.EndpointLost, false, false, null, 0, false);
            string Hover(bool offered) => LogisticsRoutePresentation.StatusTooltip(
                cell, RouteStatus.EndpointLost, null, 0, 0.0, double.NaN, false, null, offered);
            Assert.Contains("Use Re-scan", Hover(true));
            Assert.DoesNotContain("Re-scan", Hover(false));
        }
    }
}
