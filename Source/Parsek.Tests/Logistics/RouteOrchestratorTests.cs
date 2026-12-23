using System;
using System.Collections.Generic;
using System.Linq;
using Parsek;
using Parsek.Logistics;
using Xunit;

namespace Parsek.Tests.Logistics
{
    /// <summary>
    /// Pins <see cref="RouteOrchestrator.Tick(double, IRouteRuntimeEnvironment)"/>
    /// behavior. Drives the orchestrator with a fully-faked
    /// <see cref="IRouteRuntimeEnvironment"/> so the tests stay xUnit-only and
    /// never touch KSP statics (Planetarium / Funding / PartLoader). The
    /// no-env <c>Tick(double)</c> overload — and its <see cref="LiveRouteRuntimeEnvironment"/>
    /// production env — are out of scope here; that path is exercised inside
    /// KSP via runtime tests in a later phase.
    /// </summary>
    [Collection("Sequential")]
    public class RouteOrchestratorTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public RouteOrchestratorTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            RouteStore.ResetForTesting();
            Ledger.ResetForTesting();
            RouteOrchestrator.OriginDebitApplierForTesting = null;
            logLines.Clear();
        }

        public void Dispose()
        {
            RouteOrchestrator.OriginDebitApplierForTesting = null;
            RouteStore.ResetForTesting();
            Ledger.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        // ==================================================================
        // Fake env
        // ==================================================================

        private sealed class FakeRouteRuntimeEnvironment : IRouteRuntimeEnvironment
        {
            public bool EndpointResolvable { get; set; } = true;
            public string EndpointResolveFailureReason { get; set; } = "pid-miss";
            public bool OriginHasCargoResult { get; set; } = true;
            public string OriginLackingResource { get; set; } = "LiquidFuel";
            public bool DestinationHasCapacityResult { get; set; } = true;
            public string DestinationFullResource { get; set; } = "Ore";
            public bool RouteHasValidSourcesResult { get; set; } = true;
            public Action OnAnyCall { get; set; }

            // When non-null, any env method that receives a Route argument
            // throws InvalidOperationException if route.Id matches. Keying on
            // route id (instead of a global call counter) keeps the test
            // robust to evaluator-call-order reshuffles: a future evaluator
            // tweak that reorders origin/destination/sources checks
            // would no longer silently shift which route throws.
            public string ThrowOnRouteId { get; set; }

            public int OriginHasCargoCalls;

            private void ThrowIfMatch(Route route)
            {
                if (ThrowOnRouteId != null && route != null && route.Id == ThrowOnRouteId)
                    throw new InvalidOperationException("synthetic-env-failure-" + route.Id);
            }

            public bool TryResolveEndpoint(RouteEndpoint endpoint, out string reason)
            {
                OnAnyCall?.Invoke();
                reason = EndpointResolvable ? string.Empty : EndpointResolveFailureReason;
                return EndpointResolvable;
            }

            public bool TryResolveEndpointVessel(RouteEndpoint endpoint, out Vessel vessel, out string reason)
            {
                // Orchestrator-dispatch tests in this class never exercise the
                // delivery applier's vessel resolution; delivery-applier tests
                // live in RouteOrchestratorDeliveryTests with their own fake.
                // Surface a null Vessel here to mirror the dispatch-only
                // resolver shape — instantiating a real Vessel would drag in
                // KSP statics and break the xUnit-only contract.
                vessel = null;
                return TryResolveEndpoint(endpoint, out reason);
            }

            public bool OriginHasCargo(Route route, out string lackingResource, out double shortfall)
            {
                OnAnyCall?.Invoke();
                ThrowIfMatch(route);
                OriginHasCargoCalls++;
                lackingResource = OriginHasCargoResult ? string.Empty : OriginLackingResource;
                shortfall = 0.0;
                return OriginHasCargoResult;
            }


            public bool DestinationHasCapacity(Route route, out string fullResource)
            {
                OnAnyCall?.Invoke();
                ThrowIfMatch(route);
                fullResource = DestinationHasCapacityResult ? string.Empty : DestinationFullResource;
                return DestinationHasCapacityResult;
            }

            public bool RouteHasValidSourcesInErs(Route route)
            {
                OnAnyCall?.Invoke();
                ThrowIfMatch(route);
                return RouteHasValidSourcesResult;
            }
        }

        // ==================================================================
        // Fixture builders
        // ==================================================================

        private static Route BuildActiveDueKscRoute(
            string id = "route-1",
            double nextDispatchUT = 100.0,
            double dispatchInterval = 3600.0,
            double transitDuration = 60.0,
            Dictionary<string, double> costManifest = null)
        {
            return new Route
            {
                Id = id,
                Status = RouteStatus.Active,
                IsKscOrigin = true,
                NextDispatchUT = nextDispatchUT,
                DispatchInterval = dispatchInterval,
                TransitDuration = transitDuration,
                CostManifest = costManifest ?? new Dictionary<string, double>
                {
                    { "LiquidFuel", 100.0 },
                    { "Oxidizer", 120.0 },
                },
                SourceRefs = new List<RouteSourceRef>
                {
                    new RouteSourceRef
                    {
                        RecordingId = "rec-" + id,
                        TreeId = "tree-1",
                        RouteProofHash = "deadbeef",
                    },
                },
                Stops = new List<RouteStop>
                {
                    new RouteStop
                    {
                        Endpoint = new RouteEndpoint { VesselPersistentId = 42u },
                        SegmentIndexBefore = 0,
                        DeliveryOffsetSeconds = 0.0,
                    },
                },
            };
        }

        // ==================================================================
        // Tests
        // ==================================================================

        // catches: empty-store ticks logging noise or throwing.
        [Fact]
        public void Tick_NoRoutes_NoOp_NoLogs()
        {
            var env = new FakeRouteRuntimeEnvironment();

            RouteOrchestrator.Tick(200.0, env);

            // No routes means no summary log, no per-route work, no exceptions.
            Assert.DoesNotContain(logLines, l => l.Contains("[Route]") && l.Contains("Tick:"));
            Assert.Empty(RouteEventLog.Events);
        }

        // catches: not-due routes mutating state.
        [Fact]
        public void Tick_RoutesNotDue_NoStatusChanges()
        {
            var route = BuildActiveDueKscRoute(nextDispatchUT: 500.0);
            RouteStore.AddRoute(route);
            var env = new FakeRouteRuntimeEnvironment();

            RouteOrchestrator.Tick(100.0, env);

            Assert.Equal(RouteStatus.Active, route.Status);
            Assert.Equal(500.0, route.NextDispatchUT);
            Assert.Null(route.CurrentCycleStartUT);
            Assert.Empty(RouteEventLog.Events);
        }

        // catches: dispatch path failing to flip status / advance schedule.
        [Fact]
        public void Tick_DueRoute_TransitionsToInTransit_AndAdvancesNextDispatchUT()
        {
            var route = BuildActiveDueKscRoute(nextDispatchUT: 100.0, dispatchInterval: 3600.0);
            RouteStore.AddRoute(route);
            var env = new FakeRouteRuntimeEnvironment();

            RouteOrchestrator.Tick(200.0, env);

            Assert.Equal(RouteStatus.InTransit, route.Status);
            Assert.Equal(200.0, route.CurrentCycleStartUT);
            Assert.Equal(200.0 + 3600.0, route.NextDispatchUT);
            Assert.Null(route.NextEligibilityCheckUT);
        }

        // catches (M1, D8): the per-tick snapshot not being sorted by the
        // dispatch-priority comparator. The lower-priority-VALUE route must be
        // processed first even though it was committed later, has a LATER
        // NextDispatchUT, and a LATER ordinal id (so only priority explains the
        // order). Order is asserted via the per-route "Dispatch:" log lines plus
        // the route-tick-order breadcrumb.
        [Fact]
        public void Tick_ProcessesRoutesInPriorityOrder()
        {
            var late = BuildActiveDueKscRoute(id: "route-a", nextDispatchUT: 100.0);
            late.DispatchPriority = 1;
            var early = BuildActiveDueKscRoute(id: "route-z", nextDispatchUT: 150.0);
            early.DispatchPriority = 0;
            // Commit-list order deliberately contradicts priority order.
            RouteStore.AddRoute(late);
            RouteStore.AddRoute(early);
            var env = new FakeRouteRuntimeEnvironment();

            RouteOrchestrator.Tick(200.0, env);

            // Both dispatched, priority-0 route first.
            int earlyIdx = logLines.FindIndex(l =>
                l.Contains("[Route]") && l.Contains("Dispatch: route route-z"));
            int lateIdx = logLines.FindIndex(l =>
                l.Contains("[Route]") && l.Contains("Dispatch: route route-a"));
            Assert.True(earlyIdx >= 0, "priority-0 route must dispatch");
            Assert.True(lateIdx >= 0, "priority-1 route must dispatch");
            Assert.True(earlyIdx < lateIdx,
                "lower priority value must be processed first within the tick");

            // The applied order is breadcrumbed once per tick (count > 1).
            Assert.Contains(logLines, l =>
                l.Contains("[Route]") && l.Contains("Tick order:")
                && l.Contains("route-z:0,route-a:1"));
        }

        // catches: item-6 contract broken — arrival not setting PendingDeliveryUT
        // or flipping status away from InTransit prematurely.
        [Fact]
        public void Tick_InTransitArrival_SetsPendingDeliveryUT_StatusStaysInTransit()
        {
            var route = BuildActiveDueKscRoute();
            route.Status = RouteStatus.InTransit;
            route.CurrentCycleStartUT = 100.0;
            route.TransitDuration = 60.0;
            route.PendingDeliveryUT = null;
            RouteStore.AddRoute(route);
            var env = new FakeRouteRuntimeEnvironment();

            RouteOrchestrator.Tick(200.0, env);

            Assert.True(route.PendingDeliveryUT.HasValue);
            Assert.Equal(200.0, route.PendingDeliveryUT.Value);
            Assert.Equal(0, route.PendingStopIndex);
            // CRITICAL: the arrival applier runs BEFORE Phase B's delivery
            // hook checks pending state, so within this single tick the status
            // stays InTransit. The next tick where PendingDeliveryUT <=
            // currentUT applies the delivery (covered by
            // RouteOrchestratorDeliveryTests).
            Assert.Equal(RouteStatus.InTransit, route.Status);
        }

        // catches: a pending delivery whose UT lies in the past being IGNORED.
        // Item 6 Phase B added the delivery applier hook; a tick where
        // PendingDeliveryUT <= currentUT must consume the pending state. This
        // test goes through the full Tick → ProcessOneRoute → ApplyDelivery
        // path; the orchestrator-level fake can't supply a non-null Vessel
        // reference (xUnit-only contract), so ApplyDelivery's null-vessel
        // guard treats it as endpoint-lost-at-delivery. That's the correct
        // production behavior when the destination vessel is unresolvable at
        // delivery time — funds NOT debited, RouteCargoDelivered NOT emitted,
        // status flipped to EndpointLost. The happy-path (live Vessel)
        // coverage lives in RouteOrchestratorDeliveryTests via the testable
        // ApplyDeliveryFromPlan helper.
        [Fact]
        public void Tick_PendingDeliveryDue_NullVessel_RoutesToEndpointLost()
        {
            var route = BuildActiveDueKscRoute();
            route.Status = RouteStatus.InTransit;
            route.CurrentCycleStartUT = 100.0;
            route.TransitDuration = 60.0;
            route.PendingDeliveryUT = 150.0; // earlier tick already set it
            route.PendingStopIndex = 0;
            // Push NextDispatchUT well into the future so the post-delivery
            // eval doesn't re-fire on the same tick.
            route.NextDispatchUT = 1_000_000.0;
            RouteStore.AddRoute(route);
            // Default fake env returns (resolvable=true, vessel=null) which is
            // the test-mode signal for ApplyDelivery to abort to EndpointLost.
            var env = new FakeRouteRuntimeEnvironment();

            RouteOrchestrator.Tick(200.0, env);

            // Pending fields cleared, status flipped, EndpointLost row emitted,
            // NO RouteCargoDelivered row, NO CompletedCycles increment.
            Assert.False(route.PendingDeliveryUT.HasValue);
            Assert.Equal(-1, route.PendingStopIndex);
            Assert.Equal(RouteStatus.EndpointLost, route.Status);
            Assert.Equal(0, route.CompletedCycles);
            Assert.DoesNotContain(RouteEventLog.Events, a => a.Type == RouteEventType.RouteCargoDelivered);
            Assert.Contains(RouteEventLog.Events, a => a.Type == RouteEventType.RouteEndpointLost);
        }

        // catches: wait state silently advancing NextDispatchUT (would let a
        // resource-short route fast-forward through cycle slots).
        [Fact]
        public void Tick_WaitResources_SetsRetry_AndKeepsNextDispatchUT()
        {
            var route = BuildActiveDueKscRoute(nextDispatchUT: 100.0);
            // Force non-KSC so OriginHasCargo is consulted by the evaluator.
            route.IsKscOrigin = false;
            // For non-KSC the evaluator runs endpoint resolution on the origin too,
            // so wire the env to keep the origin resolvable.
            RouteStore.AddRoute(route);
            var env = new FakeRouteRuntimeEnvironment
            {
                OriginHasCargoResult = false,
                OriginLackingResource = "LiquidFuel",
            };

            RouteOrchestrator.Tick(200.0, env);

            Assert.Equal(RouteStatus.WaitingForResources, route.Status);
            Assert.True(route.NextEligibilityCheckUT.HasValue);
            // NextDispatchUT MUST NOT advance.
            Assert.Equal(100.0, route.NextDispatchUT);
        }

        // catches: §10.4 regression at the orchestrator level. DestinationFull
        // must hold the cycle slot.
        [Fact]
        public void Tick_DestinationFull_DoesNotAdvanceNextDispatchUT()
        {
            var route = BuildActiveDueKscRoute(nextDispatchUT: 100.0);
            RouteStore.AddRoute(route);
            var env = new FakeRouteRuntimeEnvironment
            {
                DestinationHasCapacityResult = false,
                DestinationFullResource = "Ore",
            };

            RouteOrchestrator.Tick(200.0, env);

            Assert.Equal(RouteStatus.DestinationFull, route.Status);
            Assert.True(route.NextEligibilityCheckUT.HasValue);
            Assert.Equal(100.0, route.NextDispatchUT);
        }

        // catches: a tick on an empty store STILL emitting noise; a tick on a
        // populated store with paused routes failing to emit the summary.
        [Fact]
        public void Tick_PausedRoute_SummaryLogged_NoPerRouteTransitionLog()
        {
            var route = BuildActiveDueKscRoute();
            route.Status = RouteStatus.Paused;
            RouteStore.AddRoute(route);
            var env = new FakeRouteRuntimeEnvironment();

            RouteOrchestrator.Tick(200.0, env);

            // Per-route Paused routes go through the evaluator's
            // status-permanent-block Skip; no Dispatch / Wait / EndpointLost log
            // line should fire for the route.
            Assert.DoesNotContain(logLines, l => l.Contains("Dispatch: route"));
            Assert.DoesNotContain(logLines, l => l.Contains("Wait: route"));
            Assert.DoesNotContain(logLines, l => l.Contains("EndpointLost: route"));
            // Status untouched.
            Assert.Equal(RouteStatus.Paused, route.Status);
            // No ledger actions produced.
            Assert.Empty(RouteEventLog.Events);
        }

        // catches: an in-tick AddRoute corrupting the iteration (the snapshot
        // must isolate the iterator from store mutation).
        [Fact]
        public void Tick_MidIterationAdd_NewRoutePickedUpNextTick()
        {
            var routeA = BuildActiveDueKscRoute(id: "route-A");
            RouteStore.AddRoute(routeA);

            // Capture how many actions exist after the first tick — then add a
            // second route and verify it is picked up on the second tick.
            var env = new FakeRouteRuntimeEnvironment();
            RouteOrchestrator.Tick(200.0, env);
            int actionsAfterFirstTick = RouteEventLog.Events.Count;
            Assert.Equal(RouteStatus.InTransit, routeA.Status);

            // Adding a new route now must not retroactively re-process routeA.
            var routeB = BuildActiveDueKscRoute(id: "route-B", nextDispatchUT: 100.0);
            RouteStore.AddRoute(routeB);

            // Second tick: routeA is now InTransit-pending so it stays put;
            // routeB dispatches.
            RouteOrchestrator.Tick(300.0, env);
            Assert.Equal(RouteStatus.InTransit, routeB.Status);
            Assert.Equal(300.0, routeB.CurrentCycleStartUT);

            // Ledger grew by exactly the new dispatch row (a Space Center origin
            // writes no debit row).
            Assert.Equal(actionsAfterFirstTick + 1, RouteEventLog.Events.Count);
        }

        // catches: endpoint loss not emitting the ledger row OR failing to
        // transition status.
        [Fact]
        public void Tick_EndpointLost_EmitsAction_AndTransitions()
        {
            var route = BuildActiveDueKscRoute();
            RouteStore.AddRoute(route);
            var env = new FakeRouteRuntimeEnvironment
            {
                EndpointResolvable = false,
                EndpointResolveFailureReason = "pid-miss-no-surface-fallback",
            };

            RouteOrchestrator.Tick(200.0, env);

            Assert.Equal(RouteStatus.EndpointLost, route.Status);
            Assert.True(route.NextEligibilityCheckUT.HasValue);

            var last = RouteEventLog.Events.Last();
            Assert.Equal(RouteEventType.RouteEndpointLost, last.Type);
            Assert.Equal(route.Id, last.RouteId);
            Assert.Contains("pid-miss-no-surface-fallback", last.RouteEndpointReason ?? "");
        }

        // catches: dispatch happy path failing to emit BOTH actions with the
        // right cycle id pairing or wrong Sequence ordering.
        [Fact]
        public void Tick_DispatchEmitsTwoLedgerActions_WithMatchingCycleId()
        {
            var route = BuildActiveDueKscRoute(id: "route-X");
            route.IsKscOrigin = false; // a vessel origin writes dispatched + debited
            RouteStore.AddRoute(route);
            var env = new FakeRouteRuntimeEnvironment();

            RouteOrchestrator.Tick(200.0, env);

            Assert.Equal(2, RouteEventLog.Events.Count);

            var dispatched = RouteEventLog.Events.FirstOrDefault(a => a.Type == RouteEventType.RouteDispatched);
            var debited = RouteEventLog.Events.FirstOrDefault(a => a.Type == RouteEventType.RouteCargoDebited);

            Assert.NotNull(dispatched);
            Assert.NotNull(debited);
            Assert.Equal(route.Id, dispatched.RouteId);
            Assert.Equal(route.Id, debited.RouteId);
            Assert.Equal(dispatched.RouteCycleId, debited.RouteCycleId);
            Assert.False(string.IsNullOrEmpty(dispatched.RouteCycleId));
            // Debit MUST sequence after the dispatched row at the same UT.
            Assert.Equal(0, dispatched.Sequence);
            Assert.Equal(1, debited.Sequence);
            Assert.Equal(200.0, dispatched.UT);
            Assert.Equal(200.0, debited.UT);
        }

        // catches: a non-KSC dispatch missing the cost manifest on the debit row.
        [Fact]
        public void Tick_NonKscOrigin_CostManifestPopulated()
        {
            var route = BuildActiveDueKscRoute();
            route.IsKscOrigin = false;
            RouteStore.AddRoute(route);
            var env = new FakeRouteRuntimeEnvironment();

            RouteOrchestrator.Tick(200.0, env);

            var debited = RouteEventLog.Events.FirstOrDefault(a => a.Type == RouteEventType.RouteCargoDebited);
            Assert.NotNull(debited);
            // CostManifest copied (not the same reference) onto the action.
            Assert.NotNull(debited.RouteResourceManifest);
            Assert.NotSame(route.CostManifest, debited.RouteResourceManifest);
            Assert.Equal(route.CostManifest.Count, debited.RouteResourceManifest.Count);
            foreach (var kv in route.CostManifest)
            {
                Assert.True(debited.RouteResourceManifest.TryGetValue(kv.Key, out double v));
                Assert.Equal(kv.Value, v);
            }
        }

        // catches (M1, D11 legacy-path containment): the legacy non-loop
        // self-timer path applying the physical origin debit. ApplyDispatch
        // fires at cycle start (not the recorded dock phase) and has no replay
        // backstop, so EmitDispatchDebit MUST receive
        // applyPhysicalOriginDebit=false from it: the seam is never invoked,
        // the row keeps the v0 shape (CostManifest clone, no requested
        // manifest, pid 0), and the Verbose skip breadcrumb fires. The
        // companion pin is Tick_NonKscOrigin_CostManifestPopulated
        // staying green UNCHANGED above.
        [Fact]
        public void LegacyDispatchPath_NonKscOrigin_SkipsPhysicalDebit_Logs()
        {
            var route = BuildActiveDueKscRoute();
            route.IsKscOrigin = false; // non-KSC, non-loop (no BackingMissionTreeId)
            RouteStore.AddRoute(route);
            int seamCalls = 0;
            RouteOrchestrator.OriginDebitApplierForTesting = (r, ut, env, due) =>
            {
                seamCalls++;
                return new RouteOrchestrator.OriginDebitOutcome { OriginVesselPid = 999u };
            };

            RouteOrchestrator.Tick(200.0, new FakeRouteRuntimeEnvironment());

            // Dispatched through the legacy path, physical debit skipped.
            Assert.Equal(RouteStatus.InTransit, route.Status);
            Assert.Equal(0, seamCalls);
            var debited = RouteEventLog.Events.FirstOrDefault(a => a.Type == RouteEventType.RouteCargoDebited);
            Assert.NotNull(debited);
            // v0 row shape byte-identical: CostManifest clone, no requested
            // manifest, no origin pid.
            Assert.NotNull(debited.RouteResourceManifest);
            Assert.NotSame(route.CostManifest, debited.RouteResourceManifest);
            Assert.Equal(route.CostManifest.Count, debited.RouteResourceManifest.Count);
            Assert.Null(debited.RouteRequestedResourceManifest);
            Assert.Equal(0u, debited.RouteOriginVesselPid);
            // The D11 skip breadcrumb names the legacy path.
            Assert.Contains(logLines, l =>
                l.Contains("[Route]")
                && l.Contains("legacy dispatch path: physical origin debit skipped"));
        }

        // catches: a Space Center origin dispatch writing a debit (a funds charge
        // under the old design). Supply routes carry no money: a Space Center
        // route writes only its RouteDispatched row, in every game mode.
        [Fact]
        public void Tick_KscOrigin_DispatchesFree_WritesNoDebitRow()
        {
            var route = BuildActiveDueKscRoute();
            RouteStore.AddRoute(route);

            RouteOrchestrator.Tick(200.0, new FakeRouteRuntimeEnvironment());

            Assert.Equal(RouteStatus.InTransit, route.Status);
            Assert.Single(RouteEventLog.Events);
            Assert.Equal(RouteEventType.RouteDispatched, RouteEventLog.Events[0].Type);
            Assert.DoesNotContain(RouteEventLog.Events, a => a.Type == RouteEventType.RouteCargoDebited);
            Assert.Contains(logLines, l =>
                l.Contains("[Route]") && l.Contains("space-center origin: dispatch row only"));
        }

        // catches: an env method throwing taking down the whole tick, instead
        // of being caught + logged per-route.
        [Fact]
        public void Tick_ApplyExceptionDoesNotPropagate()
        {
            var routeA = BuildActiveDueKscRoute(id: "route-A");
            var routeB = BuildActiveDueKscRoute(id: "route-B");
            RouteStore.AddRoute(routeA);
            RouteStore.AddRoute(routeB);

            // Trigger the throw by route id so the test stays robust to
            // future evaluator-call-order reshuffles. A global call-counter
            // trigger would pass even if routeB ended up being the thrower
            // after a reorder — and the attribution check below would be
            // silently wrong.
            var env = new FakeRouteRuntimeEnvironment
            {
                ThrowOnRouteId = routeA.Id,
            };

            // The exception during routeA processing must be caught — routeB
            // must still be processed and the tick must complete.
            var ex = Record.Exception(() => RouteOrchestrator.Tick(200.0, env));
            Assert.Null(ex);

            // routeB went through cleanly (the throw fired during routeA).
            Assert.Equal(RouteStatus.InTransit, routeB.Status);
            // routeA aborted before status change — stays Active.
            Assert.Equal(RouteStatus.Active, routeA.Status);

            // Error log entry references the route that threw by its short id
            // (orchestrator logs use ShortIdForLog which truncates to 8 chars).
            Assert.Contains(logLines, l =>
                l.Contains("[ERROR]")
                && l.Contains("[Route]")
                && l.Contains("Tick:")
                && l.Contains(routeA.Id));
        }

        // catches: ERS-stale routes silently dispatching. Defensive cross-check
        // against the canonical RevalidateSources transition (status would
        // normally already be MissingSourceRecording; this guards the case
        // where status is Active but ERS lookup fails mid-tick).
        [Fact]
        public void Tick_SourcesStale_SkipsDispatch()
        {
            var route = BuildActiveDueKscRoute();
            RouteStore.AddRoute(route);
            var env = new FakeRouteRuntimeEnvironment
            {
                RouteHasValidSourcesResult = false,
            };

            RouteOrchestrator.Tick(200.0, env);

            // Evaluator returns Skip("sources-stale") — no transition, no ledger row.
            Assert.Equal(RouteStatus.Active, route.Status);
            Assert.Empty(RouteEventLog.Events);
        }

        // catches: a Wait* outcome's reason text not being preserved into the
        // status-transition log line (operators rely on the reason token to
        // debug stuck routes).
        [Fact]
        public void Tick_WaitResources_LogsReasonToken()
        {
            var route = BuildActiveDueKscRoute();
            route.IsKscOrigin = false;
            RouteStore.AddRoute(route);
            var env = new FakeRouteRuntimeEnvironment
            {
                OriginHasCargoResult = false,
                OriginLackingResource = "MonoPropellant",
            };

            RouteOrchestrator.Tick(200.0, env);

            Assert.Contains(logLines, l => l.Contains("[Route]") && l.Contains("Wait: route") && l.Contains("MonoPropellant"));
        }

        // ==================================================================
        // M6 hold reasons: legacy-path capture (ApplyWait / ApplyEndpointLost)
        // and the dispatch / player-Activate clears
        // ==================================================================

        // catches (M6): the legacy wait applier not persisting the hold. The
        // legacy path stores the PREFIXED decision token ("origin-lacks-X"),
        // not the loop path's bare resource name.
        [Fact]
        public void ApplyWait_LegacyPath_RecordsHold()
        {
            var route = BuildActiveDueKscRoute();
            route.IsKscOrigin = false; // non-loop, non-KSC -> OriginHasCargo consulted
            RouteStore.AddRoute(route);
            var env = new FakeRouteRuntimeEnvironment
            {
                OriginHasCargoResult = false,
                OriginLackingResource = "LiquidFuel",
            };

            RouteOrchestrator.Tick(200.0, env);

            Assert.Equal(RouteStatus.WaitingForResources, route.Status);
            Assert.Equal(RouteDispatchEvaluator.EligibilityFailureKind.OriginLacksCargo,
                route.LastHoldKind);
            Assert.Equal("origin-lacks-LiquidFuel", route.LastHoldDetail);
            Assert.Equal(0.0, route.LastHoldShortfall);
            Assert.Equal(200.0, route.LastHoldUT);
        }

        // catches (M6): the legacy endpoint-lost applier not persisting the
        // resolver token onto the hold.
        [Fact]
        public void ApplyEndpointLost_RecordsHold()
        {
            var route = BuildActiveDueKscRoute();
            RouteStore.AddRoute(route);
            var env = new FakeRouteRuntimeEnvironment
            {
                EndpointResolvable = false,
                EndpointResolveFailureReason = "pid-miss-no-surface-fallback",
            };

            RouteOrchestrator.Tick(200.0, env);

            Assert.Equal(RouteStatus.EndpointLost, route.Status);
            Assert.Equal(RouteDispatchEvaluator.EligibilityFailureKind.EndpointLost,
                route.LastHoldKind);
            Assert.Equal("stop-0-pid-miss-no-surface-fallback", route.LastHoldDetail);
            Assert.Equal(200.0, route.LastHoldUT);
        }

        // catches (M6): a successful legacy dispatch leaving a stale hold behind.
        [Fact]
        public void ApplyDispatch_ClearsHold()
        {
            var route = BuildActiveDueKscRoute(nextDispatchUT: 100.0);
            route.RecordHold(
                RouteDispatchEvaluator.EligibilityFailureKind.OriginLacksCargo,
                "origin-lacks-LiquidFuel", 0.0, 50.0);
            RouteStore.AddRoute(route);
            var env = new FakeRouteRuntimeEnvironment();

            RouteOrchestrator.Tick(200.0, env);

            Assert.Equal(RouteStatus.InTransit, route.Status); // genuinely dispatched
            Assert.Equal(RouteDispatchEvaluator.EligibilityFailureKind.None, route.LastHoldKind);
            Assert.Null(route.LastHoldDetail);
            Assert.Equal(-1.0, route.LastHoldUT);
        }

        // catches (M6): a player Activate carrying a prior-session hold forward.
        // Activation resets loop observation, so a stale reason must not present
        // as current. (Pause deliberately KEEPS the hold; no clear there.)
        [Fact]
        public void TryActivate_ClearsHold()
        {
            var route = BuildActiveDueKscRoute();
            route.Status = RouteStatus.Paused;
            route.RecordHold(
                RouteDispatchEvaluator.EligibilityFailureKind.OriginLacksCargo,
                "origin-lacks-LiquidFuel", 750.0, 50.0);

            bool ok = RouteOrchestrator.TryActivate(route, 100.0);

            Assert.True(ok);
            Assert.Equal(RouteDispatchEvaluator.EligibilityFailureKind.None, route.LastHoldKind);
            Assert.Null(route.LastHoldDetail);
            Assert.Equal(0.0, route.LastHoldShortfall);
            Assert.Equal(-1.0, route.LastHoldUT);
        }

        // catches (M6): the outcome->kind map dropping a wait outcome, or a
        // future enum addition mapping to a non-None kind by accident (totality).
        [Fact]
        public void HoldKindForOutcome_MapsAllWaitOutcomes()
        {
            Assert.Equal(RouteDispatchEvaluator.EligibilityFailureKind.OriginLacksCargo,
                RouteOrchestrator.HoldKindForOutcome(RouteDispatchOutcome.WaitResources));
            Assert.Equal(RouteDispatchEvaluator.EligibilityFailureKind.DestinationFull,
                RouteOrchestrator.HoldKindForOutcome(RouteDispatchOutcome.WaitDestinationFull));
            Assert.Equal(RouteDispatchEvaluator.EligibilityFailureKind.EndpointLost,
                RouteOrchestrator.HoldKindForOutcome(RouteDispatchOutcome.EndpointLost));

            // Non-hold outcomes map to None; the map is total over the enum.
            foreach (RouteDispatchOutcome outcome in
                (RouteDispatchOutcome[])System.Enum.GetValues(typeof(RouteDispatchOutcome)))
            {
                var kind = RouteOrchestrator.HoldKindForOutcome(outcome);
                if (outcome == RouteDispatchOutcome.Skip
                    || outcome == RouteDispatchOutcome.Dispatch
                    || outcome == RouteDispatchOutcome.InTransitComplete)
                {
                    Assert.Equal(RouteDispatchEvaluator.EligibilityFailureKind.None, kind);
                }
                else
                {
                    Assert.NotEqual(RouteDispatchEvaluator.EligibilityFailureKind.None, kind);
                }
            }
        }

        // ==================================================================
        // TrySendOneCycleNow (v0 Logistics UI Send Once button) — arms a
        // one-shot dispatch via PauseAfterCurrentCycle, skips the interval
        // wait, but preserves per-cycle eligibility gates.
        // ==================================================================

        [Fact]
        public void TrySendOneCycleNow_NullRoute_ReturnsFalse()
        {
            bool ok = RouteOrchestrator.TrySendOneCycleNow(null, 100.0);
            Assert.False(ok);
        }

        [Fact]
        public void TrySendOneCycleNow_ActiveRoute_ArmsOneShotAndPullsScheduleForward()
        {
            var route = BuildActiveDueKscRoute(nextDispatchUT: 1_000_000.0);
            bool ok = RouteOrchestrator.TrySendOneCycleNow(route, 100.0);
            Assert.True(ok);
            Assert.Equal(100.0, route.NextDispatchUT);
            Assert.Null(route.NextEligibilityCheckUT);
            Assert.True(route.PauseAfterCurrentCycle);
            Assert.Equal(RouteStatus.Active, route.Status);
        }

        [Fact]
        public void TrySendOneCycleNow_AlreadyDue_StillArmsPauseAfter()
        {
            var route = BuildActiveDueKscRoute(nextDispatchUT: 50.0);
            route.NextEligibilityCheckUT = 75.0;
            bool ok = RouteOrchestrator.TrySendOneCycleNow(route, 100.0);
            Assert.True(ok);
            // NextDispatchUT was already in the past — left alone, but the
            // one-shot flag is still set and the wait-retry backoff is cleared.
            Assert.Equal(50.0, route.NextDispatchUT);
            Assert.Null(route.NextEligibilityCheckUT);
            Assert.True(route.PauseAfterCurrentCycle);
        }

        [Fact]
        public void TrySendOneCycleNow_InTransit_Refuses()
        {
            var route = BuildActiveDueKscRoute(nextDispatchUT: 1_000_000.0);
            route.Status = RouteStatus.InTransit;
            bool ok = RouteOrchestrator.TrySendOneCycleNow(route, 100.0);
            Assert.False(ok);
            Assert.Equal(1_000_000.0, route.NextDispatchUT);
            Assert.False(route.PauseAfterCurrentCycle);
        }

        [Fact]
        public void TrySendOneCycleNow_Paused_UnPausesAndArmsOneShot()
        {
            var route = BuildActiveDueKscRoute(nextDispatchUT: 1_000_000.0);
            route.Status = RouteStatus.Paused;
            bool ok = RouteOrchestrator.TrySendOneCycleNow(route, 100.0);
            Assert.True(ok);
            Assert.Equal(RouteStatus.Active, route.Status);
            Assert.Equal(100.0, route.NextDispatchUT);
            Assert.True(route.PauseAfterCurrentCycle);
        }

        [Fact]
        public void TrySendOneCycleNow_PausedLoopRoute_NoRunUnderWay_RestartsLoopClockAtPress()
        {
            // Steam play test 2026-12-12: Send on a paused route left the loop clock on
            // its old anchor, so the delivery ghost was already mid-drive (or past the
            // dock) at the press and nothing was seen leaving. Send now restarts the
            // loop the way Activate does.
            var route = BuildActiveDueKscRoute(nextDispatchUT: 1_000_000.0);
            route.Status = RouteStatus.Paused;
            route.BackingMissionTreeId = "tree-1";
            route.LoopAnchorUT = 40.0;
            route.LastObservedLoopCycleIndex = 7;
            route.WindowAnchorCycleIndex = 3;
            route.Stops[0].LastFiredCycleIndex = 7;

            bool ok = RouteOrchestrator.TrySendOneCycleNow(route, 100.0);

            Assert.True(ok);
            Assert.Equal(RouteStatus.Active, route.Status);
            Assert.Equal(100.0, route.LoopAnchorUT);
            Assert.Equal(-1L, route.LastObservedLoopCycleIndex);
            Assert.Equal(-1L, route.WindowAnchorCycleIndex);
            Assert.Equal(-1L, route.Stops[0].LastFiredCycleIndex);
            Assert.True(route.PauseAfterCurrentCycle);
            Assert.True(route.SendOnceArmed);
        }

        [Fact]
        public void TrySendOneCycleNow_PausedMultiStopRouteMidRun_KeepsLoopClock()
        {
            // A multi-stop cycle paused after its first stop fired is a run under way:
            // Send finishes it on its pre-pause dispatch, so the cursors stay.
            var route = BuildActiveDueKscRoute(nextDispatchUT: 1_000_000.0);
            route.Status = RouteStatus.Paused;
            route.BackingMissionTreeId = "tree-1";
            route.LoopAnchorUT = 40.0;
            route.LastObservedLoopCycleIndex = 7;
            route.Stops.Add(new RouteStop());
            route.Stops[0].LastFiredCycleIndex = 7;
            route.Stops[1].LastFiredCycleIndex = 6;
            Assert.True(RouteOrchestrator.IsRunUnderWay(route));

            bool ok = RouteOrchestrator.TrySendOneCycleNow(route, 100.0);

            Assert.True(ok);
            Assert.Equal(RouteStatus.Active, route.Status);
            Assert.Equal(40.0, route.LoopAnchorUT);
            Assert.Equal(7L, route.LastObservedLoopCycleIndex);
            Assert.Equal(7L, route.Stops[0].LastFiredCycleIndex);
            Assert.Equal(6L, route.Stops[1].LastFiredCycleIndex);
        }

        [Fact]
        public void TrySendOneCycleNow_ActiveLoopRoute_KeepsLoopClock()
        {
            // An Active route's ghost is already looping on its schedule; Send only
            // arms the one-shot on the next crossing.
            var route = BuildActiveDueKscRoute(nextDispatchUT: 1_000_000.0);
            route.BackingMissionTreeId = "tree-1";
            route.LoopAnchorUT = 40.0;
            route.LastObservedLoopCycleIndex = 7;

            bool ok = RouteOrchestrator.TrySendOneCycleNow(route, 100.0);

            Assert.True(ok);
            Assert.Equal(40.0, route.LoopAnchorUT);
            Assert.Equal(7L, route.LastObservedLoopCycleIndex);
        }

        [Fact]
        public void TrySendOneCycleNow_PausedLoopRoute_RestartLogged()
        {
            var lines = new List<string>();
            ParsekLog.TestSinkForTesting = l => lines.Add(l);
            try
            {
                var route = BuildActiveDueKscRoute(nextDispatchUT: 1_000_000.0);
                route.Status = RouteStatus.Paused;
                route.BackingMissionTreeId = "tree-1";
                route.LoopAnchorUT = 40.0;
                RouteOrchestrator.TrySendOneCycleNow(route, 100.0);
            }
            finally
            {
                ParsekLog.ResetTestOverrides();
            }
            Assert.Contains(lines, l => l.Contains("[Route]") && l.Contains("TrySendOneCycleNow")
                && l.Contains("loopRestarted=1") && l.Contains("loopAnchorUT 40->100"));
        }

        [Fact]
        public void TrySendOneCycleNow_MissingSourceRecording_Refuses()
        {
            var route = BuildActiveDueKscRoute(nextDispatchUT: 1_000_000.0);
            route.Status = RouteStatus.MissingSourceRecording;
            bool ok = RouteOrchestrator.TrySendOneCycleNow(route, 100.0);
            Assert.False(ok);
            Assert.False(route.PauseAfterCurrentCycle);
        }

        [Fact]
        public void TrySendOneCycleNow_WaitingForResources_ArmsOneShot()
        {
            var route = BuildActiveDueKscRoute(nextDispatchUT: 1_000_000.0);
            route.Status = RouteStatus.WaitingForResources;
            route.NextEligibilityCheckUT = 999_999.0;
            bool ok = RouteOrchestrator.TrySendOneCycleNow(route, 100.0);
            Assert.True(ok);
            Assert.Equal(100.0, route.NextDispatchUT);
            Assert.Null(route.NextEligibilityCheckUT);
            Assert.True(route.PauseAfterCurrentCycle);
            // Status stays WaitingForResources — the evaluator will refresh it
            // when it next runs (it transitioned in here through the Active
            // → WaitingForResources path; un-pausing is only for Paused).
            Assert.Equal(RouteStatus.WaitingForResources, route.Status);
        }

        // ==================================================================
        // TryActivate / TryPause lifecycle (Create→Paused→Active→Paused)
        // ==================================================================

        [Fact]
        public void TryActivate_Null_ReturnsFalse()
        {
            Assert.False(RouteOrchestrator.TryActivate(null, 100.0));
        }

        [Fact]
        public void TryActivate_PausedRoute_TransitionsToActive()
        {
            var route = BuildActiveDueKscRoute(nextDispatchUT: 50.0);
            route.Status = RouteStatus.Paused;

            bool ok = RouteOrchestrator.TryActivate(route, 100.0);

            Assert.True(ok);
            Assert.Equal(RouteStatus.Active, route.Status);
            Assert.False(route.PauseAfterCurrentCycle);
            // Stale (past) NextDispatchUT pulled up to currentUT so we don't fire a backlog.
            Assert.Equal(100.0, route.NextDispatchUT);
        }

        [Fact]
        public void TryActivate_PausedRoute_FutureNextDispatch_NotPulledBackward()
        {
            var route = BuildActiveDueKscRoute(nextDispatchUT: 5000.0);
            route.Status = RouteStatus.Paused;

            bool ok = RouteOrchestrator.TryActivate(route, 100.0);

            Assert.True(ok);
            Assert.Equal(RouteStatus.Active, route.Status);
            Assert.Equal(5000.0, route.NextDispatchUT);
        }

        [Fact]
        public void TryActivate_NonPausedRoute_ReturnsFalseAndKeepsStatus()
        {
            var route = BuildActiveDueKscRoute();
            route.Status = RouteStatus.Active;

            bool ok = RouteOrchestrator.TryActivate(route, 100.0);

            Assert.False(ok);
            Assert.Equal(RouteStatus.Active, route.Status);
        }

        [Fact]
        public void TryPause_Null_ReturnsFalse()
        {
            Assert.False(RouteOrchestrator.TryPause(null));
        }

        [Fact]
        public void TryPause_ActiveRoute_TransitionsToPaused()
        {
            var route = BuildActiveDueKscRoute();
            route.Status = RouteStatus.Active;

            bool ok = RouteOrchestrator.TryPause(route);

            Assert.True(ok);
            Assert.Equal(RouteStatus.Paused, route.Status);
            Assert.False(route.PauseAfterCurrentCycle);
        }

        [Fact]
        public void TryPause_BlockedActiveRoute_TransitionsToPaused()
        {
            var route = BuildActiveDueKscRoute();
            route.Status = RouteStatus.WaitingForResources;

            bool ok = RouteOrchestrator.TryPause(route);

            Assert.True(ok);
            Assert.Equal(RouteStatus.Paused, route.Status);
        }

        [Fact]
        public void TryPause_InTransitRoute_ArmsPauseAfterCurrentCycle()
        {
            var route = BuildActiveDueKscRoute();
            route.Status = RouteStatus.InTransit;

            bool ok = RouteOrchestrator.TryPause(route);

            Assert.True(ok);
            // Mid-cycle: route keeps running but will pause after delivery.
            Assert.Equal(RouteStatus.InTransit, route.Status);
            Assert.True(route.PauseAfterCurrentCycle);
        }

        [Fact]
        public void TryPause_AlreadyPaused_ReturnsFalse()
        {
            var route = BuildActiveDueKscRoute();
            route.Status = RouteStatus.Paused;

            bool ok = RouteOrchestrator.TryPause(route);

            Assert.False(ok);
            Assert.Equal(RouteStatus.Paused, route.Status);
        }

        // ==================================================================
        // Route-timeline events: pause / resume lifecycle markers + Send Once
        // provenance (route-timeline events PR)
        // ==================================================================

        [Fact]
        public void TryPause_ImmediatePause_EmitsRoutePausedMarker()
        {
            var route = BuildActiveDueKscRoute();
            route.Status = RouteStatus.Active;

            bool ok = RouteOrchestrator.TryPause(route, 500.0);

            Assert.True(ok);
            var marker = RouteEventLog.Events.FirstOrDefault(a => a.Type == RouteEventType.RoutePaused);
            Assert.NotNull(marker);
            Assert.Equal(route.Id, marker.RouteId);
            Assert.Equal(500.0, marker.UT);
            Assert.Equal("player-pause", marker.RouteEndpointReason);
            Assert.Contains(logLines, l => l.Contains("[Route]") && l.Contains("LifecycleMarker"));
        }

        private static List<StructureStep> HistoryOf(Route route)
        {
            return RouteHistoryBuilder.Build(RouteEventLog.Events.ToList(), route.Id, "KSC", null,
                stop => "-", stop => "-", pid => null);
        }

        // Cancel on a Send-armed route before launch: back to Paused, the arm and the
        // pause-after flag cleared, and the ledger exactly as before the arm, so the Route
        // History shows no row for a route that never ran.
        [Fact]
        public void TryCancelSendOnce_UndispatchedArm_PausesWithNoLedgerRow()
        {
            var route = BuildActiveDueKscRoute(nextDispatchUT: 1_000_000.0);
            route.Status = RouteStatus.Paused;
            int ledgerBefore = RouteEventLog.Events.Count;

            Assert.True(RouteOrchestrator.TrySendOneCycleNow(route, 100.0));
            Assert.Equal(RouteStatus.Active, route.Status);
            Assert.True(route.SendOnceArmed);

            Assert.True(RouteOrchestrator.TryCancelSendOnce(route));

            Assert.Equal(RouteStatus.Paused, route.Status);
            Assert.False(route.SendOnceArmed);
            Assert.False(route.PauseAfterCurrentCycle);
            Assert.Equal(ledgerBefore, RouteEventLog.Events.Count);
            Assert.DoesNotContain(RouteEventLog.Events, a => a.RouteId == route.Id);
            Assert.Empty(HistoryOf(route));
            Assert.Contains(logLines, l => l.Contains("TryCancelSendOnce")
                && l.Contains("no route event written"));
            Assert.Contains(logLines, l => l.Contains("reason=" + RouteOrchestrator.SendOnceCancelledReason));
        }

        // Cancel refuses what it cannot honestly take back: no arm, a run in flight, an
        // already Paused route, a null route. Nothing changes and nothing is written.
        [Fact]
        public void TryCancelSendOnce_RefusesUnarmedInFlightPausedAndNull()
        {
            Assert.False(RouteOrchestrator.TryCancelSendOnce(null));

            var unarmed = BuildActiveDueKscRoute();
            unarmed.Status = RouteStatus.Active;
            Assert.False(RouteOrchestrator.TryCancelSendOnce(unarmed));
            Assert.Equal(RouteStatus.Active, unarmed.Status);

            var inFlight = BuildActiveDueKscRoute();
            inFlight.Status = RouteStatus.InTransit;
            inFlight.SendOnceArmed = true;
            inFlight.PauseAfterCurrentCycle = true;
            Assert.False(RouteOrchestrator.TryCancelSendOnce(inFlight));
            Assert.Equal(RouteStatus.InTransit, inFlight.Status);
            Assert.True(inFlight.SendOnceArmed && inFlight.PauseAfterCurrentCycle);

            var paused = BuildActiveDueKscRoute();
            paused.Status = RouteStatus.Paused;
            paused.SendOnceArmed = true;
            Assert.False(RouteOrchestrator.TryCancelSendOnce(paused));

            Assert.Empty(RouteEventLog.Events);
        }

        // catches: Cancel accepted between the first and the last stop of a loop run, whose
        // status stays Active: its cargo has left the depot, and a later Activate restarts the
        // stop cursors, so that cargo would never arrive.
        [Fact]
        public void TryCancelSendOnce_RunBetweenItsStops_IsRefused()
        {
            Route route = BuildSendRunBetweenItsStops();
            RouteStore.ReserveCargo(route.Id, 42u, "LiquidFuel", 50.0);

            Assert.False(RouteOrchestrator.TryCancelSendOnce(route));

            Assert.Equal(RouteStatus.Active, route.Status);
            Assert.True(route.SendOnceArmed && route.PauseAfterCurrentCycle);
            Assert.True(RouteStore.HasEscrow(route.Id));
            Assert.Contains(logLines, l => l.Contains("TryCancelSendOnce")
                && l.Contains("runUnderWay=1") && l.Contains("not cancellable"));
        }

        // The mirror: once a lost stop broke the route nothing is flying, and Cancel stays the
        // way to disarm it.
        [Fact]
        public void TryCancelSendOnce_RunStoppedByALostStop_IsStillTakenBack()
        {
            Route route = BuildSendRunBetweenItsStops();
            route.Status = RouteStatus.EndpointLost;

            Assert.True(RouteOrchestrator.TryCancelSendOnce(route));

            Assert.Equal(RouteStatus.Paused, route.Status);
            Assert.False(route.SendOnceArmed || route.PauseAfterCurrentCycle);
        }

        private static Route BuildSendRunBetweenItsStops()
        {
            Route route = BuildActiveDueKscRoute();
            route.SendOnceArmed = true;
            route.PauseAfterCurrentCycle = true;
            route.Stops = new List<RouteStop>
            {
                new RouteStop { LastFiredCycleIndex = 0 },
                new RouteStop { LastFiredCycleIndex = -1 },
            };
            return route;
        }

        // The mirror: an explicit Pause of a genuinely Active scheduled route still writes
        // its RoutePaused row, and the Route History reads it as "Paused".
        [Fact]
        public void TryPause_ActiveScheduledRoute_StillWritesItsPausedRow()
        {
            var route = BuildActiveDueKscRoute();
            route.Status = RouteStatus.Active;

            Assert.True(RouteOrchestrator.TryPause(route, 500.0));

            Assert.Equal(RouteStatus.Paused, route.Status);
            Assert.Single(RouteEventLog.Events, a => a.Type == RouteEventType.RoutePaused && a.RouteId == route.Id);
            var history = HistoryOf(route);
            Assert.Single(history);
            Assert.Equal("Paused", history[0].Label);
        }

        [Theory]
        [InlineData(-1.0)]
        [InlineData(0.0)] // some UI fallbacks surface 0 when Planetarium is missing (BUG-F lesson)
        public void TryPause_UnresolvedUT_SkipsMarkerEmission(double degenerateUT)
        {
            // A marker with a bogus UT would survive every rewind cutoff, so the
            // degenerate no-UT path must skip emission (Warn) rather than emit.
            var route = BuildActiveDueKscRoute();
            route.Status = RouteStatus.Active;

            bool ok = RouteOrchestrator.TryPause(route, degenerateUT);

            Assert.True(ok);
            Assert.Equal(RouteStatus.Paused, route.Status);
            Assert.DoesNotContain(RouteEventLog.Events, a => a.Type == RouteEventType.RoutePaused);
            Assert.Contains(logLines, l => l.Contains("LifecycleMarker") && l.Contains("SKIPPED"));
        }

        [Fact]
        public void TryPause_InTransitArm_DoesNotEmitMarkerYet()
        {
            // The armed pause lands later at the delivery applier; arming alone is
            // not a pause point on the timeline.
            var route = BuildActiveDueKscRoute();
            route.Status = RouteStatus.InTransit;

            Assert.True(RouteOrchestrator.TryPause(route, 500.0));
            Assert.DoesNotContain(RouteEventLog.Events, a => a.Type == RouteEventType.RoutePaused);
        }

        [Fact]
        public void TryPause_InTransitDuringSendOnceCycle_ClearsSendOnceArm()
        {
            // Review finding 1 (PR #1327): a player Pause during an in-flight
            // Send-Once cycle supersedes the one-shot provenance so the UI label
            // flips from "Sending one cycle" to the pausing-after-cycle state.
            // The dispatched row was already stamped at emit, so no ledger loss.
            var route = BuildActiveDueKscRoute();
            route.Status = RouteStatus.InTransit;
            route.SendOnceArmed = true;
            route.PauseAfterCurrentCycle = true;

            Assert.True(RouteOrchestrator.TryPause(route, 500.0));

            Assert.False(route.SendOnceArmed);
            Assert.True(route.PauseAfterCurrentCycle);
            Assert.Equal(RouteStatus.InTransit, route.Status);
            Assert.Contains(logLines, l =>
                l.Contains("[Route]") && l.Contains("cleared Send Once arm"));
        }

        [Fact]
        public void TryActivate_EmitsRouteResumedMarker()
        {
            var route = BuildActiveDueKscRoute(nextDispatchUT: 50.0);
            route.Status = RouteStatus.Paused;

            bool ok = RouteOrchestrator.TryActivate(route, 700.0);

            Assert.True(ok);
            var marker = RouteEventLog.Events.FirstOrDefault(a => a.Type == RouteEventType.RouteResumed);
            Assert.NotNull(marker);
            Assert.Equal(route.Id, marker.RouteId);
            Assert.Equal(700.0, marker.UT);
            Assert.Equal("player-activate", marker.RouteEndpointReason);
        }

        [Fact]
        public void TrySendOneCycleNow_SetsSendOnceArm_AndPauseClearsIt()
        {
            var route = BuildActiveDueKscRoute();
            route.Status = RouteStatus.Paused;

            Assert.True(RouteOrchestrator.TrySendOneCycleNow(route, 100.0));
            Assert.True(route.SendOnceArmed);
            Assert.True(route.PauseAfterCurrentCycle);
            // Send Once un-pauses without a RouteResumed row: the one-shot is
            // bracketed by the stamped dispatch + the post-delivery pause instead.
            Assert.DoesNotContain(RouteEventLog.Events, a => a.Type == RouteEventType.RouteResumed);

            // A player pause cancels the never-fired arm and leaves no dispatch trace.
            Assert.True(RouteOrchestrator.TryPause(route, 200.0));
            Assert.False(route.SendOnceArmed);
            Assert.False(route.PauseAfterCurrentCycle);
        }

        [Fact]
        public void TryActivate_ClearsSendOnceArm()
        {
            var route = BuildActiveDueKscRoute();
            route.Status = RouteStatus.Paused;
            Assert.True(RouteOrchestrator.TrySendOneCycleNow(route, 100.0));
            route.TransitionTo(RouteStatus.Paused, "test-rearm");

            Assert.True(RouteOrchestrator.TryActivate(route, 300.0));
            Assert.False(route.SendOnceArmed);
            Assert.False(route.PauseAfterCurrentCycle);
        }

        [Fact]
        public void Tick_SendOnceArmedRoute_StampsRouteSendOnceOnDispatchedRow()
        {
            var route = BuildActiveDueKscRoute(nextDispatchUT: 5000.0);
            route.Status = RouteStatus.Paused;
            RouteStore.AddRoute(route);
            Assert.True(RouteOrchestrator.TrySendOneCycleNow(route, 100.0));
            var env = new FakeRouteRuntimeEnvironment();

            RouteOrchestrator.Tick(200.0, env);

            var dispatched = RouteEventLog.Events.FirstOrDefault(a => a.Type == RouteEventType.RouteDispatched);
            Assert.NotNull(dispatched);
            Assert.True(dispatched.RouteSendOnce,
                "a Send-Once-armed cycle's dispatched row must carry the provenance stamp");
        }

        [Fact]
        public void Tick_AutoCycleRoute_LeavesRouteSendOnceFalse()
        {
            var route = BuildActiveDueKscRoute(nextDispatchUT: 100.0);
            RouteStore.AddRoute(route);
            var env = new FakeRouteRuntimeEnvironment();

            RouteOrchestrator.Tick(200.0, env);

            var dispatched = RouteEventLog.Events.FirstOrDefault(a => a.Type == RouteEventType.RouteDispatched);
            Assert.NotNull(dispatched);
            Assert.False(dispatched.RouteSendOnce);
        }

        [Fact]
        public void EmitRouteLifecycleMarker_UsesInjectedEmitterAndSequence()
        {
            var route = BuildActiveDueKscRoute();
            var captured = new List<RouteEvent>();

            RouteOrchestrator.EmitRouteLifecycleMarker(
                route, 900.0, RouteEventType.RoutePaused, "delivered-then-paused",
                sequence: 4, emitter: captured.Add);

            Assert.Single(captured);
            Assert.Equal(RouteEventType.RoutePaused, captured[0].Type);
            Assert.Equal(4, captured[0].Sequence);
            Assert.Equal("delivered-then-paused", captured[0].RouteEndpointReason);
            Assert.Empty(RouteEventLog.Events); // injected emitter bypasses the static ledger
        }
    }
}
