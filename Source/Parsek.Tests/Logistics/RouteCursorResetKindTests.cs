using System;
using System.Collections.Generic;
using System.Globalization;
using Parsek;
using Parsek.Logistics;
using Xunit;

namespace Parsek.Tests.Logistics
{
    /// <summary>
    /// Warp catch-up step 2a (docs/dev/plans/plan-route-warp-catch-up.md 4.2 and appendix B):
    /// every loop cursor reset and every way back to a running status leaves
    /// <see cref="Route.CursorSeedPending"/> in the state its kind asks for. A kind-1 reset
    /// (the anchor moves to the press: <c>RestartLoopObservation</c>) clears it; a kind-2
    /// reset (the anchor is kept) sets it; the tick's run queue applies the seed (step 2b,
    /// <c>RouteWarpCatchUpTests</c>), so the cells here pin only the flag, the cursors and the
    /// anchor each site leaves.
    /// The source-recovery site is pinned in <c>RouteStoreValidationTests</c>, beside its
    /// ERS fixtures.
    /// </summary>
    [Collection("Sequential")]
    public class RouteCursorResetKindTests : IDisposable
    {
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        private readonly List<string> logLines = new List<string>();

        public RouteCursorResetKindTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            GhostPlaybackLogic.ResetForTesting();
            RouteStore.ResetForTesting();
            Ledger.ResetForTesting();
            RouteOrchestrator.LoopUnitResolverForTesting = null;
            RouteOrchestrator.DeliveryApplierForTesting = null;
            RouteOrchestrator.OriginDebitApplierForTesting = null;
            RouteOrchestrator.ResetWindowBasisTransitionCountsForTesting();
        }

        public void Dispose()
        {
            RouteOrchestrator.LoopUnitResolverForTesting = null;
            RouteOrchestrator.DeliveryApplierForTesting = null;
            RouteOrchestrator.OriginDebitApplierForTesting = null;
            RouteOrchestrator.ResetWindowBasisTransitionCountsForTesting();
            RouteStore.ResetForTesting();
            Ledger.ResetForTesting();
            GhostPlaybackLogic.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        // Flat unit: span [1000, 1300], cadence 300, anchor 1000; a dock at 1150 is reached
        // at 1150 + 300k.
        private static GhostPlaybackLogic.LoopUnit Flat()
        {
            return RouteDockInstantTests.FlatUnit(cadence: 300.0);
        }

        private static Route LoopRoute(
            RouteStatus status = RouteStatus.Active, long cursor = 7, bool loop = true)
        {
            return new Route
            {
                Id = "route-reset-kind",
                Name = "Reset kind",
                Status = status,
                IsKscOrigin = true,
                BackingMissionTreeId = loop ? "tree-1" : null,
                RecordedDockUT = 1150.0,
                DockMemberRecordingId = "rec-dock",
                LoopAnchorUT = 1000.0,
                LastObservedLoopCycleIndex = cursor,
                WindowAnchorCycleIndex = 3,
                DispatchInterval = 300.0,
                TransitDuration = 300.0,
                CadenceMultiplier = 1,
                CostManifest = new Dictionary<string, double> { { "LiquidFuel", 100.0 } },
                Stops = new List<RouteStop>
                {
                    new RouteStop
                    {
                        Endpoint = new RouteEndpoint { VesselPersistentId = 42u },
                        DeliveryManifest = new Dictionary<string, double> { { "LiquidFuel", 100.0 } },
                        LastFiredCycleIndex = cursor,
                    },
                },
                SourceRefs = new List<RouteSourceRef>
                {
                    new RouteSourceRef { RecordingId = "rec-dock", TreeId = "tree-1", RouteProofHash = "deadbeef" },
                },
            };
        }

        private static Route MultiStopLoopRoute(RouteStatus status, long cursorA, long cursorB)
        {
            Route route = LoopRoute(status, cursor: Math.Max(cursorA, cursorB));
            route.RecordedDockUT = 1200.0;
            route.Stops = new List<RouteStop>
            {
                new RouteStop
                {
                    RecordedDockUT = 1100.0, LastFiredCycleIndex = cursorA,
                    Endpoint = new RouteEndpoint { VesselPersistentId = 42u },
                    DeliveryManifest = new Dictionary<string, double> { { "LiquidFuel", 50.0 } },
                },
                new RouteStop
                {
                    RecordedDockUT = 1200.0, LastFiredCycleIndex = cursorB,
                    Endpoint = new RouteEndpoint { VesselPersistentId = 43u },
                    DeliveryManifest = new Dictionary<string, double> { { "LiquidFuel", 50.0 } },
                },
            };
            return route;
        }

        private static Route CopyOf(Route route)
        {
            var node = new ConfigNode("ROUTE");
            route.SerializeInto(node);
            return Route.DeserializeFrom(node);
        }

        private sealed class EligibleEnv : IRouteRuntimeEnvironment
        {
            public bool TryResolveEndpoint(RouteEndpoint endpoint, out string reason) { reason = string.Empty; return true; }
            public bool TryResolveEndpointVessel(RouteEndpoint endpoint, out Vessel vessel, out string reason) { vessel = null; reason = string.Empty; return true; }
            public bool OriginHasCargo(Route route, out string lackingResource, out double shortfall) { shortfall = 0.0; lackingResource = string.Empty; return true; }
            public bool DestinationHasCapacity(Route route, out string fullResource) { fullResource = string.Empty; return true; }
            public bool RouteHasValidSourcesInErs(Route route) => true;
        }

        private int SeedPendingLines(string reason)
            => logLines.FindAll(l => l.Contains("[Route]") && l.Contains("seed pending (" + reason + ")")).Count;

        // ==================================================================
        // Kind 2: the anchor is kept, the flag is set
        // ==================================================================

        // catches: an unwindowed cadence change resetting the cursors to -1 on the kept
        // anchor without asking for a seed (step 2b would read every cycle since the anchor
        // as owed).
        [Fact]
        public void CadenceChange_Flat_SetsTheSeed_KeepsTheAnchor()
        {
            RouteOrchestrator.LoopUnitResolverForTesting = (r, ut) => Flat();
            Route route = LoopRoute();
            Assert.True(RouteCadence.ApplyMultiplier(route, 2, 2600.0));
            Assert.True(route.CursorSeedPending);
            Assert.Equal(-1L, route.LastObservedLoopCycleIndex);
            Assert.Equal(-1L, route.Stops[0].LastFiredCycleIndex);
            Assert.Equal(1000.0, route.LoopAnchorUT);
            Assert.Equal(1, SeedPendingLines("cadence-change"));
        }

        // catches: the cadence reset flagging a non-loop route, which has no loop cursor
        // for a seed to raise.
        [Fact]
        public void CadenceChange_NonLoopRoute_LeavesTheFlagClear()
        {
            Route route = LoopRoute(loop: false);
            Assert.True(RouteCadence.ApplyMultiplier(route, 2, 2600.0));
            Assert.False(route.CursorSeedPending);
        }

        // catches: the windowed cadence rebase (ReaimWindows) re-baselining the cursors on
        // the kept anchor without the flag, unlike every other anchor-keeping reset.
        [Fact]
        public void CadenceChange_Windowed_SetsTheSeed_KeepsTheAnchor()
        {
            GhostPlaybackLogic.LoopUnit unit = RouteWindowBasisTests.BuildReaimUnit();
            RouteOrchestrator.LoopUnitResolverForTesting = (r, ut) => unit;
            Route route = LoopRoute();
            Assert.True(RouteCadence.ApplyMultiplier(route, 3, 7200.0));
            Assert.Contains(logLines, l => l.Contains("WINDOWED rebase"));
            Assert.True(route.CursorSeedPending);
            Assert.Equal(1000.0, route.LoopAnchorUT);
            Assert.Equal(1, SeedPendingLines("cadence-change-windowed"));
        }

        // catches: the rewind reset leaving the flag clear, so a route the save does not
        // restore (missing from it, clock changed, save newer than the cutoff) keeps -1
        // cursors on an old anchor; and the flag folded into the reconcile count.
        [Fact]
        public void RewindReset_SetsTheSeed_WithoutCountingAsAChange()
        {
            Route route = LoopRoute(cursor: -1);
            route.WindowAnchorCycleIndex = -1;
            // Nothing else to reset: the return stays false (the batch count is unchanged).
            Assert.False(RouteRewindClassifier.ResetCycleStateForRewind(route, 500.0));
            Assert.True(route.CursorSeedPending);
            Assert.Equal(1, SeedPendingLines("rewind-reset"));
        }

        // catches: a restored save's cursors keeping the reset's seed request (the seed would
        // then skip runs the save still owes), or not taking the save's own request.
        [Fact]
        public void RewindReset_RestoreFromSave_TakesTheSavesFlagWithTheCursors()
        {
            Route saved = LoopRoute(cursor: 5);
            Route kept = LoopRoute(cursor: 9);
            Assert.True(RouteRewindClassifier.ResetCycleStateForRewind(kept, 500.0));
            Assert.True(kept.CursorSeedPending);

            int restored = RouteLoadReconcile.RestoreLoopPositionFromSave(
                new[] { kept }, new[] { saved }, 500.0, 400.0, out int changed, out int missing);
            Assert.Equal(1, restored);
            Assert.Equal(0, changed);
            Assert.Equal(0, missing);
            Assert.False(kept.CursorSeedPending);
            Assert.Equal(5L, kept.LastObservedLoopCycleIndex);
            Assert.Equal(5L, kept.Stops[0].LastFiredCycleIndex);

            Route savedPending = LoopRoute(cursor: 5);
            savedPending.CursorSeedPending = true;
            Route kept2 = LoopRoute(cursor: 9);
            RouteRewindClassifier.ResetCycleStateForRewind(kept2, 500.0);
            RouteLoadReconcile.RestoreLoopPositionFromSave(
                new[] { kept2 }, new[] { savedPending }, 500.0, 400.0, out _, out _);
            Assert.True(kept2.CursorSeedPending);
        }

        // catches: a clock-definition change (the save's anchor goes back, the cursors stay
        // -1) dropping the request, which would owe every cycle of the save's anchor.
        [Fact]
        public void RewindReset_ClockChanged_KeepsTheSeed_OnTheSavesAnchor()
        {
            Route saved = LoopRoute(cursor: 5);
            saved.LoopAnchorUT = 800.0;
            saved.CadenceMultiplier = 2;
            saved.DispatchInterval = 600.0;
            Route kept = LoopRoute(cursor: 9);
            RouteRewindClassifier.ResetCycleStateForRewind(kept, 500.0);

            RouteLoadReconcile.RestoreLoopPositionFromSave(
                new[] { kept }, new[] { saved }, 500.0, 400.0, out int changed, out _);
            Assert.Equal(1, changed);
            Assert.Equal(800.0, kept.LoopAnchorUT);
            Assert.Equal(-1L, kept.LastObservedLoopCycleIndex);
            Assert.True(kept.CursorSeedPending);

            Route missing = LoopRoute(cursor: 9);
            RouteRewindClassifier.ResetCycleStateForRewind(missing, 500.0);
            RouteLoadReconcile.RestoreLoopPositionFromSave(
                new[] { missing }, new Route[0], 500.0, 400.0, out _, out int missingCount);
            Assert.Equal(-1L, missing.LastObservedLoopCycleIndex);
            Assert.True(missing.CursorSeedPending);
        }

        // catches: the Engage re-baseline (cursors moved into window space on the kept
        // anchor) without the flag; and a flag whose seed would then move a cursor (the
        // re-baselined cursors already owe exactly the newest crossing).
        [Fact]
        public void BasisEngage_SetsTheSeed_AndTheSeedMovesNothing()
        {
            Route route = LoopRoute(cursor: 5000);
            route.ReaimWindowBasisEngaged = false;
            // Flat clock at 2400: cycle 4, loopUT 1200, its dock (1150) passed.
            Assert.Equal(WindowBasisTransitionKind.Engage, RouteOrchestrator.ApplyWindowBasisTransition(
                route, RouteWindowBasis.ReaimWindows, loopUT: 1200.0, cycleIndex: 4, currentUT: 2400.0));
            Assert.Equal(3L, route.LastObservedLoopCycleIndex);
            Assert.True(route.CursorSeedPending);
            Assert.Equal(1, SeedPendingLines("basis-engage"));

            Assert.True(RouteOrchestrator.SeedPendingCursors(route, Flat(), 2400.0));
            Assert.Equal(3L, route.LastObservedLoopCycleIndex);
            Assert.Contains(logLines, l => l.Contains("Route cursor seed:") && l.Contains("cursorsRaised=0"));
        }

        // catches: Appendix B's note on a multi-stop Engage drifting from the code. Engage owes
        // each stop's latest passed window (A in cycle 4, B in cycle 3); the seed owes the
        // cycle whole, so it raises B by one. Step 2b picks one of the two.
        [Fact]
        public void BasisEngage_MultiStop_TheSeedRaisesTheStopNotYetDocked()
        {
            Route route = MultiStopLoopRoute(RouteStatus.Active, cursorA: 5000, cursorB: 5000);
            // Flat clock at 2350: cycle 4, loopUT 1150; A's dock (1100) passed, B's (1200) not.
            RouteOrchestrator.ApplyWindowBasisTransition(
                route, RouteWindowBasis.ReaimWindows, loopUT: 1150.0, cycleIndex: 4, currentUT: 2350.0);
            Assert.Equal(3L, route.Stops[0].LastFiredCycleIndex);
            Assert.Equal(2L, route.Stops[1].LastFiredCycleIndex);
            Assert.True(route.CursorSeedPending);

            Assert.True(RouteOrchestrator.SeedPendingCursors(route, Flat(), 2350.0));
            Assert.Equal(3L, route.Stops[0].LastFiredCycleIndex);
            Assert.Equal(3L, route.Stops[1].LastFiredCycleIndex);
        }

        // catches: the Engage floor (no dock passed yet in the new index space) writing a
        // cursor below -1, or skipping the flag on that branch.
        [Fact]
        public void BasisEngage_Floor_SetsTheSeed_CursorAtMinusOne()
        {
            Route route = LoopRoute(cursor: 5000);
            // Cycle 0 before its dock: the dock cycle index is -1, Engage floors at -1.
            RouteOrchestrator.ApplyWindowBasisTransition(
                route, RouteWindowBasis.ReaimWindows, loopUT: 1100.0, cycleIndex: 0, currentUT: 1100.0);
            Assert.Equal(-1L, route.LastObservedLoopCycleIndex);
            Assert.Equal(-1L, route.Stops[0].LastFiredCycleIndex);
            Assert.True(route.CursorSeedPending);
        }

        // catches: the Decline re-baseline (back to flat space on the kept anchor) without
        // the flag.
        [Fact]
        public void BasisDecline_SetsTheSeed()
        {
            Route route = LoopRoute(cursor: 2);
            route.ReaimWindowBasisEngaged = true;
            Assert.Equal(WindowBasisTransitionKind.Decline, RouteOrchestrator.ApplyWindowBasisTransition(
                route, RouteWindowBasis.FlatInterval, loopUT: 1200.0, cycleIndex: 4, currentUT: 2400.0));
            Assert.Equal(4L, route.LastObservedLoopCycleIndex);
            Assert.True(route.CursorSeedPending);
            Assert.Equal(1, SeedPendingLines("basis-decline"));
        }

        // catches: a stretch with no resolvable loop unit leaving the cursors standing on the
        // kept anchor with no request (they would read as a backlog when the unit returns),
        // re-logging the request every tick, or asking on the first frame (open point "no
        // unit after a load": a short gap must keep the backlog). The request comes once the
        // stretch has lasted NoLoopUnitSeedGraceSeconds of game time.
        [Fact]
        public void NoLoopUnitTick_SetsTheSeedOnceAfterTheGrace_MovesNoCursor()
        {
            Route route = LoopRoute(cursor: 2);
            RouteStore.AddRoute(route);
            RouteOrchestrator.LoopUnitResolverForTesting = (r, ut) => null;

            RouteOrchestrator.Tick(2600.0, new EligibleEnv());
            RouteOrchestrator.Tick(2601.0, new EligibleEnv());
            Assert.False(route.CursorSeedPending);

            RouteOrchestrator.Tick(2600.0 + RouteOrchestrator.NoLoopUnitSeedGraceSeconds, new EligibleEnv());
            RouteOrchestrator.Tick(2700.0, new EligibleEnv());

            Assert.True(route.CursorSeedPending);
            Assert.Equal(2L, route.LastObservedLoopCycleIndex);
            Assert.Equal(1000.0, route.LoopAnchorUT);
            Assert.Equal(1, SeedPendingLines("no-loop-unit"));
            Assert.Empty(RouteEventLog.Events);
        }

        // catches: the no-unit request firing for a route that is not running (the status
        // gate returns first; its way back to running is audited on its own).
        [Fact]
        public void NoLoopUnitTick_PausedRoute_LeavesTheFlagClear()
        {
            Route route = LoopRoute(status: RouteStatus.Paused, cursor: 2);
            RouteStore.AddRoute(route);
            RouteOrchestrator.LoopUnitResolverForTesting = (r, ut) => null;
            RouteOrchestrator.Tick(2600.0, new EligibleEnv());
            Assert.False(route.CursorSeedPending);
        }

        // catches: Send once on a route paused mid-run going back to Active on cursors that
        // stood still while paused, with no request (R3: the paused time owes nothing).
        [Fact]
        public void SendOnce_PausedWithARunUnderWay_SetsTheSeed_KeepsCursorsAndAnchor()
        {
            Route route = MultiStopLoopRoute(RouteStatus.Paused, cursorA: 4, cursorB: 3);
            Assert.True(RouteOrchestrator.IsRunUnderWay(route));
            Assert.True(RouteOrchestrator.TrySendOneCycleNow(route, 9000.0));
            Assert.Equal(RouteStatus.Active, route.Status);
            Assert.True(route.CursorSeedPending);
            Assert.Equal(4L, route.Stops[0].LastFiredCycleIndex);
            Assert.Equal(3L, route.Stops[1].LastFiredCycleIndex);
            Assert.Equal(1000.0, route.LoopAnchorUT);
            Assert.Equal(1, SeedPendingLines("send-once-run-under-way"));
        }

        // catches: Send once on an Active route (no way back to running) setting the flag.
        [Fact]
        public void SendOnce_ActiveRoute_LeavesTheFlagClear()
        {
            Route route = MultiStopLoopRoute(RouteStatus.Active, cursorA: 4, cursorB: 3);
            Assert.True(RouteOrchestrator.TrySendOneCycleNow(route, 9000.0));
            Assert.False(route.CursorSeedPending);
        }

        // ==================================================================
        // Kind 1: the anchor moves to the press, the flag is cleared
        // ==================================================================

        // catches: Send once from Paused with no run under way restarting the clock but
        // leaving an older request standing (its seed would drop the runs after the press).
        [Fact]
        public void SendOnce_PausedNoRunUnderWay_MovesTheAnchor_ClearsTheSeed()
        {
            Route route = LoopRoute(status: RouteStatus.Paused, cursor: 7);
            route.CursorSeedPending = true;
            Assert.True(RouteOrchestrator.TrySendOneCycleNow(route, 9000.0));
            Assert.False(route.CursorSeedPending);
            Assert.Equal(9000.0, route.LoopAnchorUT);
            Assert.Equal(-1L, route.LastObservedLoopCycleIndex);
        }

        // catches: the endpoint rescan recovery (restart at the press) keeping a request.
        [Fact]
        public void EndpointRescan_ToActive_MovesTheAnchor_ClearsTheSeed()
        {
            Route route = LoopRoute(status: RouteStatus.EndpointLost, cursor: 7);
            route.PreMissingStatus = RouteStatus.Active;
            route.CursorSeedPending = true;
            Assert.True(RouteOrchestrator.TryRecoverEndpointLostAfterRescan(route, 9000.0));
            Assert.Equal(RouteStatus.Active, route.Status);
            Assert.False(route.CursorSeedPending);
            Assert.Equal(9000.0, route.LoopAnchorUT);
        }

        // catches: the rescan's Paused baseline (no restart, the later Activate restarts)
        // setting a request it has no reason for.
        [Fact]
        public void EndpointRescan_ToPaused_LeavesTheFlagClear()
        {
            Route route = LoopRoute(status: RouteStatus.EndpointLost, cursor: 7);
            route.PreMissingStatus = RouteStatus.Paused;
            Assert.True(RouteOrchestrator.TryRecoverEndpointLostAfterRescan(route, 9000.0));
            Assert.Equal(RouteStatus.Paused, route.Status);
            Assert.False(route.CursorSeedPending);
        }

        // catches: a dormant route materialized with a request left over from the abandoned
        // future (it comes back Paused with no anchor; Activate or Send once restarts it).
        [Fact]
        public void Materialize_ClearsTheSeed_AndTheAnchor()
        {
            Route route = LoopRoute(status: RouteStatus.Active, cursor: 7);
            route.CursorSeedPending = true;
            RouteRewindClassifier.ResetToFreshForMaterialize(route);
            Assert.False(route.CursorSeedPending);
            Assert.Equal(RouteStatus.Paused, route.Status);
            Assert.Equal(-1.0, route.LoopAnchorUT);
            Assert.Equal(-1L, route.LastObservedLoopCycleIndex);
        }

        // ==================================================================
        // Not a reset: the live tick's own fire
        // ==================================================================

        // catches: the ordinary fire path (cursor advance, delivered -> Active) setting the
        // flag; step 2a changes nothing the tick does.
        [Fact]
        public void OrdinaryFire_LeavesTheFlagClear()
        {
            Route route = LoopRoute(cursor: -1);
            RouteStore.AddRoute(route);
            RouteOrchestrator.LoopUnitResolverForTesting = (r, ut) => Flat();
            RouteOrchestrator.DeliveryApplierForTesting = (r, ut, env) =>
            {
                RouteEventLog.Add(new RouteEvent
                {
                    Type = RouteEventType.RouteCargoDelivered, UT = ut, RouteId = r.Id,
                    RouteCycleId = "cycle-" + (r.CompletedCycles + r.SkippedCycles).ToString(IC),
                    RouteStopIndex = 0, Sequence = 0,
                });
                r.CompletedCycles += 1;
                r.TransitionTo(RouteStatus.Active, "delivered-loop-fake");
            };
            RouteOrchestrator.Tick(1150.0, new EligibleEnv());
            Assert.Equal(0L, route.LastObservedLoopCycleIndex);
            Assert.Equal(1, route.CompletedCycles);
            Assert.False(route.CursorSeedPending);
            Assert.DoesNotContain(logLines, l => l.Contains("seed pending"));
        }
    }
}
