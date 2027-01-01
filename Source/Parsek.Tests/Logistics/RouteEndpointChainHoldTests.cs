using System;
using System.Collections.Generic;
using System.Linq;
using Parsek;
using Parsek.Logistics;
using Xunit;

namespace Parsek.Tests.Logistics
{
    /// <summary>
    /// The route side of the saved-flight hold (ROUTE-ENDPOINT-CHAIN-GHOST-PROXIMITY-REBIND and
    /// DESIGN-REVIEW-2026-12-23 X1-G1): a route end whose ship is held back for a saved flight
    /// waits with a date, is never handed to a neighbour, and is never called lost.
    /// <see cref="SavedFlightHoldTests"/> covers the question itself.
    ///
    /// <para>The mirror direction is pinned too: a genuinely lost endpoint (its chain is
    /// terminated - destroyed or recovered in the committed future - or no claim names it)
    /// is NOT held and still transfers to a nearby craft as before.</para>
    /// </summary>
    [Collection("Sequential")]
    public class RouteEndpointChainHoldTests : IDisposable
    {
        private const uint BasePid = 4242u;
        private const string BaseGuid = "aaaaaaaabbbbccccddddeeeeeeeeeeee";
        private const string OtherLaunchGuid = "11111111222233334444555555555555";
        private const RouteDispatchEvaluator.EligibilityFailureKind EndpointLost =
            RouteDispatchEvaluator.EligibilityFailureKind.EndpointLost;

        private readonly List<string> logLines = new List<string>();

        public RouteEndpointChainHoldTests()
        {
            Reset();
            ParsekLog.SuppressLogging = false;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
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

        private static RouteEndpoint BaseEndpoint(string guid = BaseGuid, uint pid = BasePid)
        {
            return new RouteEndpoint
            {
                VesselPersistentId = pid,
                RootPartUId = 5000u,
                LaunchGuid = guid,
                BodyName = "Mun",
                IsSurface = true,
            };
        }

        private static GhostChain Chain(
            uint pid = BasePid, string guid = BaseGuid, double spawnUT = 2000.0, bool terminated = false)
        {
            return new GhostChain
            {
                OriginalVesselPid = pid, LaunchGuid = guid, SpawnUT = spawnUT, IsTerminated = terminated, TipRecordingId = "tip",
            };
        }

        // The chains the flight still lists as waiting for their tip spawn.
        private static bool PendingHeld(RouteEndpoint endpoint, double now, params GhostChain[] flightChains)
        {
            return SavedFlightHold.IsHeld(endpoint.VesselPersistentId, endpoint.LaunchGuid,
                endpoint.RootPartUId, now, flightChains, out _);
        }

        // catches: the flight's blocked chain tip (spawn UT passed, the spawn refused by a
        // collision - possibly with the very neighbour proximity would pick) not holding.
        [Fact]
        public void PendingTipPastSpawnUT_IsHeld()
        {
            Assert.True(PendingHeld(BaseEndpoint(), 2500.0, Chain()));
            Assert.True(PendingHeld(BaseEndpoint(), 1000.0, Chain()));
        }

        // Mirror: a base destroyed or recovered in the committed future is genuinely lost, and
        // its route keeps the transfer-to-a-nearby-craft behaviour; so does an unclaimed one.
        [Fact]
        public void TerminatedChainOrNoClaim_IsNotHeld()
        {
            Assert.False(PendingHeld(BaseEndpoint(), 1000.0, Chain(terminated: true)));
            Assert.False(PendingHeld(BaseEndpoint(), 1000.0, Chain(pid: 9999u, guid: OtherLaunchGuid)));
            Assert.False(PendingHeld(BaseEndpoint(), 1000.0));
        }

        // catches: a craft-baked pid shared by a DIFFERENT launch of the same craft holding
        // the route; an unknown guid on either side is no evidence and still holds.
        [Fact]
        public void LaunchGuidGate()
        {
            Assert.False(PendingHeld(BaseEndpoint(), 1000.0, Chain(guid: OtherLaunchGuid)));
            Assert.True(PendingHeld(BaseEndpoint(guid: null), 1000.0, Chain(guid: OtherLaunchGuid)));
            Assert.True(PendingHeld(BaseEndpoint(), 1000.0, Chain(guid: null)));
            // With neither a pid nor a guid no chain can be matched.
            Assert.False(PendingHeld(BaseEndpoint(guid: null, pid: 0u), 1000.0, Chain(pid: 0u, guid: null)));
        }

        // A chain holds back its key vessel and every vessel folded into it.
        [Fact]
        public void BuildChainClaims_OnePerHeldBackVessel()
        {
            GhostChain folded = Chain(pid: 1u, guid: "g1", spawnUT: 100.0);
            folded.ClaimedVessels = new List<ChainClaimedVessel> { new ChainClaimedVessel { Pid = 3u, LaunchGuid = "g3" } };
            List<SavedFlightHold.Claim> claims = SavedFlightHold.BuildChainClaims(
                new List<GhostChain> { folded, Chain(pid: 2u, guid: null, spawnUT: 200.0, terminated: true), null }, pending: false);

            Assert.Equal(new[] { 1u, 2u, 3u }, claims.Select(c => c.VesselPid).OrderBy(p => p).ToArray());
            Assert.All(claims, c => Assert.Equal(SavedFlightHold.Source.Chain, c.Source));
            Assert.True(claims.Single(c => c.VesselPid == 3u).ComesBack);
            Assert.Equal(100.0, claims.Single(c => c.VesselPid == 3u).ReturnUT);
            Assert.False(claims.Single(c => c.VesselPid == 2u).ComesBack);
            Assert.Empty(SavedFlightHold.BuildChainClaims(null, pending: false));
        }

        // A ship put back counts as away for the runs due before the end of its saved flight, also when
        // the spawn came later than that end; not for one due after it, not for another vessel, not
        // once the clock was turned back behind the return, and not after the routes were loaded.
        [Fact]
        public void ReturnedShip_WasAwayOnlyForRunsBeforeItsReturn()
        {
            var end = new Recording { RecordingId = "end", ExplicitStartUT = 1000.0, ExplicitEndUT = 2000.0 };
            RouteEndpointChainHold.NoteReturned(7u, end, nowUT: 9000.0);

            Assert.True(RouteEndpointChainHold.AnyShipReturnedAfter(1999.0));
            Assert.False(RouteEndpointChainHold.AnyShipReturnedAfter(2000.0));
            Assert.True(RouteEndpointChainHold.ReturnedAfter(7u, 1999.0, 9000.0, out double returnUT));
            Assert.Equal(2000.0, returnUT);
            Assert.False(RouteEndpointChainHold.ReturnedAfter(7u, 2000.0, 9000.0, out _));
            Assert.False(RouteEndpointChainHold.ReturnedAfter(8u, 1999.0, 9000.0, out _));
            Assert.False(RouteEndpointChainHold.ReturnedAfter(7u, 1500.0, 1600.0, out _));

            // A ship Parsek put back for no saved flight was never a replay.
            RouteEndpointChainHold.NoteReturned(8u, null, nowUT: 9000.0);
            Assert.False(RouteEndpointChainHold.ReturnedAfter(8u, 1999.0, 9000.0, out _));

            // A derelict held until its crew is picked up, or a ship held until the last hit, counts too.
            var held = new RewindVesselHold.Hold { Entry = new ReFlyHoldEntry { Pid = 9u, FirstClaimUT = 3000.0 } };
            Assert.Equal(0u, ParsekScenario.NoteHeldShipReturned(held, 0u));
            Assert.Equal(9u, ParsekScenario.NoteHeldShipReturned(held, 9u));
            Assert.True(RouteEndpointChainHold.ReturnedAfter(9u, 2999.0, 9000.0, out _));
            Assert.False(RouteEndpointChainHold.ReturnedAfter(9u, 3000.0, 9000.0, out _));

            RouteOrchestrator.ResetCatchUpSessionState("test");
            Assert.False(RouteEndpointChainHold.AnyShipReturnedAfter(0.0));
        }

        // The reason token: stable for the whole wait (a hold episode keeps one row), readable
        // back in every wrapping, and the older undated token still a hold.
        [Fact]
        public void ReasonToken_CarriesTheReturnDate()
        {
            Assert.Equal("endpoint-chain-ghosted:2000.5", RouteEndpointChainHold.FormatReason(2000.5));
            Assert.Equal("endpoint-chain-ghosted", RouteEndpointChainHold.FormatReason(double.NaN));
            foreach (string wrap in new[] { "", "stop-1-", "origin-", "endpoint-destroyed-at-delivery:" })
            {
                Assert.True(RouteEndpointChainHold.TryParseUntil(
                    wrap + RouteEndpointChainHold.FormatReason(2000.5), out double until));
                Assert.Equal(2000.5, until);
                Assert.True(RouteEndpointChainHold.IsHold(wrap + "endpoint-chain-ghosted"));
                Assert.False(RouteEndpointChainHold.TryParseUntil(wrap + "endpoint-chain-ghosted", out _));
            }
            Assert.False(RouteEndpointChainHold.IsHold("stop-0-no-vessel-within-radius"));
            Assert.False(RouteEndpointChainHold.IsHold(null));
            Assert.False(RouteEndpointChainHold.TryParseUntil("stop-0-pid-miss:2000", out _));
        }

        // ---------- the route ----------

        // The base's own saved flight ends at 2000 and replays.
        private static void CommitBaseFlight()
        {
            var snapshot = new ConfigNode("VESSEL");
            snapshot.AddValue("sit", "LANDED");
            snapshot.AddValue("type", "Base");
            snapshot.AddNode("PART").AddValue("name", "probeCoreOcto");
            RecordingStore.AddRecordingWithTreeForTesting(new Recording
            {
                RecordingId = "base-flight", VesselName = "Base", VesselPersistentId = BasePid, RecordedVesselGuid = BaseGuid,
                ExplicitStartUT = 1100.0, ExplicitEndUT = 2000.0, TerminalStateValue = TerminalState.Landed, VesselSnapshot = snapshot,
            });
            PlaybackScopeTracker.NotePlayhead("base-flight", 1000.0, 1100.0);
        }

        private static Route LoopRoute(RouteStatus status = RouteStatus.Active)
        {
            return new Route
            {
                Id = "route-1", Name = "Base run", Status = status, IsKscOrigin = true, BackingMissionTreeId = "t1",
                CompletedCycles = 3,
                Stops = new List<RouteStop>
                {
                    new RouteStop
                    {
                        Endpoint = BaseEndpoint(),
                        DeliveryManifest = new Dictionary<string, double> { { "LiquidFuel", 10.0 } },
                    },
                },
            };
        }

        // What the live resolver does with a missing end: the hold question, else a real miss.
        private static bool ResolveMissing(RouteEndpoint endpoint, double nowUT, out string reason)
        {
            reason = RouteEndpointChainHold.IsEndpointHeldLive(endpoint, nowUT, out SavedFlightHold.Answer hold)
                ? RouteEndpointChainHold.FormatReason(hold.UntilUT)
                : "no-vessel-within-radius";
            return false;
        }

        private sealed class MissingEndEnv : IRouteRuntimeEnvironment
        {
            internal string MissAtDelivery;
            internal double NowUT;
            public bool TryResolveEndpoint(RouteEndpoint endpoint, out string reason)
            {
                reason = string.Empty;
                return MissAtDelivery != null || ResolveMissing(endpoint, NowUT, out reason);
            }
            public bool TryResolveEndpointVessel(RouteEndpoint endpoint, out Vessel vessel, out string reason)
            {
                vessel = null;
                reason = MissAtDelivery;
                return false;
            }
            public bool OriginHasCargo(Route route, out string lackingResource, out double shortfall) { lackingResource = string.Empty; shortfall = 0.0; return true; }
            public bool DestinationHasCapacity(Route route, out string fullResource) { fullResource = string.Empty; return true; }
            public bool RouteHasValidSourcesInErs(Route route) => true;
        }

        // catches X1-G1 in the window: the row waiting for the next crossing (or keeping an old
        // text) instead of saying at once that the route waits for the ship, and until when.
        [Fact]
        public void WindowRow_HeldEnd_SaysUntilWhenAtOnce()
        {
            CommitBaseFlight();
            Route route = LoopRoute();
            // An older hold of the same route, from before the rewind.
            route.RecordHold(EndpointLost, "stop-0-no-vessel-within-radius", 0.0, 900.0);
            var leg = new LogisticsWindowUI.RouteLegibility();
            LogisticsWindowUI.ApplyStandingEndpointHold(route, ref leg, 1200.0,
                (RouteEndpoint e, out string reason) => ResolveMissing(e, 1200.0, out reason), ut => "Y1, D05, 12:00");

            Assert.Equal("Held: destination back on Y1, D05, 12:00", leg.HoldCellText);
            Assert.Equal("Held: destination is used by a later flight until Y1, D05, 12:00"
                + " - deliveries resume when it is back.", leg.HoldText);
            var status = LogisticsRoutePresentation.ClassifyStatus(route.Status, false, false, leg.HoldCellText, 3, false);
            Assert.Equal(LogisticsRoutePresentation.StatusWord.Held, status.Word);
        }

        [Fact]
        public void WindowRow_EndThatIsThereOrLost_OrARouteThatRunsNothing_IsLeftAlone()
        {
            CommitBaseFlight();
            void AssertUntouched(Route route, double nowUT, RouteEndpointChainHold.EndpointProbe resolve)
            {
                var leg = new LogisticsWindowUI.RouteLegibility();
                LogisticsWindowUI.ApplyStandingEndpointHold(route, ref leg, nowUT, resolve, null);
                Assert.Null(leg.HoldCellText);
            }
            // The ship is in the world although a saved flight uses it (a vessel no rewind took out).
            AssertUntouched(LoopRoute(), 1200.0, (RouteEndpoint e, out string r) => { r = string.Empty; return true; });
            AssertUntouched(LoopRoute(RouteStatus.Paused), 1200.0,
                (RouteEndpoint e, out string r) => ResolveMissing(e, 1200.0, out r));
            // The saved flight ended and its ship came back; it is missing now, so it is lost, and
            // the lost end is not re-resolved from here (a resolve may rebind the route).
            RecordingStore.CommittedRecordings[0].VesselSpawned = true;
            bool resolved = false;
            AssertUntouched(LoopRoute(), 2500.0,
                (RouteEndpoint e, out string r) => { resolved = true; return ResolveMissing(e, 2500.0, out r); });
            Assert.False(resolved);
        }

        // The origin's hold carries the origin token, and only when a vessel is the origin.
        [Fact]
        public void StandingHold_Origin_OnlyAVesselOrigin()
        {
            CommitBaseFlight();
            Route route = LoopRoute();
            route.Stops[0].Endpoint = BaseEndpoint(guid: OtherLaunchGuid, pid: 6u);
            route.Origin = BaseEndpoint();
            RouteEndpointChainHold.EndpointProbe resolve = (RouteEndpoint e, out string r) => ResolveMissing(e, 1200.0, out r);
            Assert.False(RouteEndpointChainHold.TryGetStandingHold(route, 1200.0, resolve, out _));
            route.IsKscOrigin = false;
            Assert.True(RouteEndpointChainHold.TryGetStandingHold(route, 1200.0, resolve, out string detail));
            Assert.Equal("origin-endpoint-chain-ghosted:2000", detail);
            Assert.Equal(detail, RouteDispatchEvaluator.CheckEligibility(
                OriginOnly(route), 1200.0, new MissingEndEnv { NowUT = 1200.0 }).Reason);
        }

        private static Route OriginOnly(Route route)
        {
            route.Stops.Clear();
            return route;
        }

        // The run a crossing refuses records the same detail the window shows.
        [Fact]
        public void Eligibility_HeldEnd_IsRefusedWithTheDate()
        {
            CommitBaseFlight();
            RouteDispatchEvaluator.EligibilityResult result = RouteDispatchEvaluator.CheckEligibility(
                LoopRoute(), 1200.0, new MissingEndEnv { NowUT = 1200.0 });
            Assert.Equal(EndpointLost, result.Kind);
            Assert.Equal("stop-0-endpoint-chain-ghosted:2000", result.Reason);
        }

        private static Route InTransitRoute()
        {
            Route route = LoopRoute(RouteStatus.InTransit);
            route.BackingMissionTreeId = null;
            route.PendingDeliveryUT = 1150.0;
            route.PendingStopIndex = 0;
            route.NextDispatchUT = 9000.0;
            RouteStore.AddRoute(route);
            return route;
        }

        // catches X1-G1 at the delivery: a trip that reaches an end held for a saved flight
        // writing "endpoint lost" and stopping the route for good.
        [Fact]
        public void Delivery_HeldEnd_DeliversNothingAndTheRouteKeepsRunning()
        {
            Route route = InTransitRoute();
            RouteOrchestrator.Tick(1200.0, new MissingEndEnv { MissAtDelivery = "endpoint-chain-ghosted:2000" });

            Assert.Equal(RouteStatus.Active, route.Status);
            Assert.Null(route.PendingDeliveryUT);
            Assert.Equal(3, route.CompletedCycles);
            Assert.Equal(1, route.SkippedCycles);
            Assert.Equal(EndpointLost, route.LastHoldKind);
            Assert.Equal("stop-0-endpoint-chain-ghosted:2000", route.LastHoldDetail);
            RouteEvent held = Assert.Single(RouteEventLog.Events, e => e.RouteId == route.Id);
            Assert.Equal(RouteEventType.RouteHeld, held.Type);
            Assert.Contains(logLines, l => l.Contains("HELD at delivery reason=endpoint-chain-ghosted:2000"));
        }

        [Fact]
        public void Delivery_LostEnd_StillStopsTheRoute()
        {
            Route route = InTransitRoute();
            RouteOrchestrator.Tick(1200.0, new MissingEndEnv { MissAtDelivery = "no-vessel-within-radius" });
            Assert.Equal(RouteStatus.EndpointLost, route.Status);
            Assert.Equal(0, route.SkippedCycles);
        }

        // A multi-stop cycle whose last window found its end held and that delivered nothing
        // counts as skipped, like one that lost an endpoint; one that delivered elsewhere completed.
        [Fact]
        public void MultiStopCycle_HeldEndAndNothingDelivered_CountsAsSkipped()
        {
            Route route = LoopRoute();
            Assert.False(RouteOrchestrator.IsLostUndeliveredMultiStopCycle(route, "cycle-3"));
            route.RecordHold(EndpointLost, "stop-1-endpoint-chain-ghosted:2000", 0.0, 1200.0);
            Assert.True(RouteOrchestrator.IsLostUndeliveredMultiStopCycle(route, "cycle-3"));
            RouteEventLog.Add(new RouteEvent
            {
                Type = RouteEventType.RouteCargoDelivered, UT = 1190.0, RouteId = route.Id, RouteCycleId = "cycle-3", RouteStopIndex = 0,
            });
            Assert.False(RouteOrchestrator.IsLostUndeliveredMultiStopCycle(route, "cycle-3"));
        }
    }
}
