using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Parsek;
using Parsek.Logistics;
using Xunit;

namespace Parsek.Tests.Logistics
{
    /// <summary>
    /// Go-back rewind route reconciliation (preservation-branch audit,
    /// 2026-07-19): the plain Rewind-to-Launch / warp-back OnLoad exit
    /// (<c>ParsekScenario.HandleRewindOnLoad</c>) must run the SAME route
    /// reconciliation as the Re-Fly seam. Covers the in-place route event retire
    /// (<see cref="RouteEventLog.RetireFutureRouteActionsAtRewind"/>), both-exits
    /// parity for the shared
    /// <see cref="RouteRewindClassifier.ReconcileStoreAtRewind"/> helper
    /// (direct call == <c>ReconciliationBundle.Restore(cutoff)</c> on the
    /// same fixture), and a source-text gate on the HandleRewindOnLoad
    /// hookup (the scenario's OnLoad is not xUnit-drivable; same gate
    /// pattern as <see cref="RouteStoreScenarioIntegrationTests"/>).
    /// [Collection("Sequential")] + full static reset per the shared-static
    /// rule (mirrors <see cref="RouteRewindDormantTests"/>).
    /// </summary>
    [Collection("Sequential")]
    public class RouteGoBackRewindReconcileTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public RouteGoBackRewindReconcileTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);

            ParsekScenario.ResetInstanceForTesting();
            RecordingStore.ResetForTesting();
            RouteStore.ResetForTesting();
            Ledger.ResetForTesting();
            CrewReservationManager.ResetReplacementsForTesting();
            GroupHierarchyStore.ResetForTesting();
            GroupHierarchyStore.ResetGroupsForTesting();
            MilestoneStore.ResetForTesting();
        }

        public void Dispose()
        {
            RecordingStore.ResetForTesting();
            RouteStore.ResetForTesting();
            Ledger.ResetForTesting();
            ParsekScenario.ResetInstanceForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        // ------------------------------------------------------------------
        // Fixtures
        // ------------------------------------------------------------------

        private static Route MakeRoute(
            string id, double createdUT, RouteStatus status = RouteStatus.Active)
        {
            return new Route
            {
                Id = id,
                Name = "route-" + id,
                Status = status,
                CreatedUT = createdUT,
                Stops = new List<RouteStop>(),
            };
        }

        private static RouteEvent Marker(
            string routeId, RouteEventType type, double ut, int sequence = 0)
        {
            return new RouteEvent
            {
                Type = type,
                UT = ut,
                RouteId = routeId,
                RouteStopIndex = -1,
                Sequence = sequence,
                RouteEndpointReason = "test",
            };
        }

        private static RouteEvent Dispatched(string routeId, string cycleId, double ut)
        {
            return new RouteEvent
            {
                Type = RouteEventType.RouteDispatched,
                UT = ut,
                RouteId = routeId,
                RouteCycleId = cycleId,
                RouteStopIndex = 0,
                Sequence = 0,
            };
        }

        private static RouteEvent Delivered(string routeId, string cycleId, double ut)
        {
            return new RouteEvent
            {
                Type = RouteEventType.RouteCargoDelivered,
                UT = ut,
                RouteId = routeId,
                RouteCycleId = cycleId,
                RouteStopIndex = 0,
                Sequence = 3,
            };
        }

        private static GameAction NonRoute(double ut)
        {
            return new GameAction { Type = GameActionType.FundsEarning, UT = ut };
        }

        // ------------------------------------------------------------------
        // RouteEventLog.RetireFutureRouteActionsAtRewind (in-place go-back retire)
        // ------------------------------------------------------------------

        [Fact]
        public void RetireInPlace_DropsOnlyFutureRouteEvents_LeavesTheLedger_BumpsVersion()
        {
            Ledger.AddAction(NonRoute(100.0));
            RouteEventLog.Add(Dispatched("r", "cycle-0", 200.0));   // kept (<= cutoff)
            RouteEventLog.Add(Dispatched("r", "cycle-1", 700.0));   // retired
            RouteEventLog.Add(Delivered("r", "cycle-1", 710.0));    // retired
            Ledger.AddAction(NonRoute(800.0));                      // ledger: never touched
            int versionBefore = RouteEventLog.StateVersion;
            int ledgerVersionBefore = Ledger.StateVersion;

            int retired = RouteEventLog.RetireFutureRouteActionsAtRewind(
                500.0, out IReadOnlyList<RouteEvent> kept);

            Assert.Equal(2, retired);
            Assert.Single(RouteEventLog.Events);
            Assert.Equal("cycle-0", RouteEventLog.Events[0].RouteCycleId);
            // The ledger is untouched (the determinism invariant): the go-back path keeps
            // the committed timeline's future rows.
            Assert.Equal(2, Ledger.Actions.Count);
            Assert.Equal(ledgerVersionBefore, Ledger.StateVersion);
            // Kept list mirrors the surviving log for the store reconcile, as a copy.
            Assert.Single(kept);
            Assert.NotSame(RouteEventLog.Events, kept);
            Assert.True(RouteEventLog.StateVersion > versionBefore,
                "in-place retire must bump the route event log StateVersion");
            Assert.Contains(logLines, l =>
                l.Contains("[RouteEventLog]") && l.Contains("RetireFutureRouteActionsAtRewind: removed 2 free-standing route"));
        }

        [Fact]
        public void RetireInPlace_NoFutureRouteEvents_NoOpNoVersionBump()
        {
            RouteEventLog.Add(Dispatched("r", "cycle-0", 200.0));
            Ledger.AddAction(NonRoute(900.0));
            int versionBefore = RouteEventLog.StateVersion;

            int retired = RouteEventLog.RetireFutureRouteActionsAtRewind(
                500.0, out IReadOnlyList<RouteEvent> kept);

            Assert.Equal(0, retired);
            Assert.Single(RouteEventLog.Events);
            Assert.Single(kept);
            Assert.Equal(versionBefore, RouteEventLog.StateVersion);
            Assert.Contains(logLines, l => l.Contains("[RouteEventLog]")
                && l.Contains("RetireFutureRouteActionsAtRewind: no free-standing route actions after UT 500"));
        }

        [Fact]
        public void RetireInPlace_BoundaryEventAtCutoff_IsKept()
        {
            // Strict > per the Rec-1 emit-ordering contract: an event stamped
            // exactly at the cutoff has its physical effect in the reverted
            // world, so it must survive.
            RouteEventLog.Add(Dispatched("r", "cycle-0", 500.0));

            int retired = RouteEventLog.RetireFutureRouteActionsAtRewind(500.0, out _);

            Assert.Equal(0, retired);
            Assert.Single(RouteEventLog.Events);
        }

        // ------------------------------------------------------------------
        // Both-exits parity: ReconcileStoreAtRewind direct call must equal
        // the Restore(cutoff) result on the same fixture.
        // ------------------------------------------------------------------

        /// <summary>Installs the shared fixture into RouteStore + Ledger.
        /// Returns the four route instances (pre, post, q, sleeper).
        /// "pre" carries a non-default abandoned-future value in EVERY field
        /// <see cref="RouteRewindClassifier.ResetCycleStateForRewind"/>
        /// reconciles (review finding B-1), so a divergence between the two
        /// rewind exits in any of them surfaces in the parity snapshot.</summary>
        private static (Route pre, Route post, Route q, Route sleeper) InstallFixture()
        {
            // "pre": kept; abandoned-future cursor, armed flags, inflated
            // counters, linked to the future route "post"; InTransit on an
            // abandoned-future cycle with the full in-flight / hold /
            // partial-report / recovery-credit / schedule state populated.
            var pre = MakeRoute("pre", 100.0, RouteStatus.InTransit);
            pre.LastObservedLoopCycleIndex = 9;
            pre.PauseAfterCurrentCycle = true;
            pre.SendOnceArmed = true;
            pre.CompletedCycles = 9;
            pre.SkippedCycles = 9;
            pre.LinkedRouteId = "post";
            pre.CurrentCycleStartUT = 800.0;          // > cutoff: clears, InTransit -> Active
            pre.PendingDeliveryUT = 850.0;
            pre.PendingStopIndex = 0;
            pre.CurrentSegmentIndex = 2;
            pre.NextEligibilityCheckUT = 900.0;
            pre.NextDispatchUT = 4400.0;              // abandoned-future legacy schedule
            pre.RecordHold(RouteDispatchEvaluator.EligibilityFailureKind.OriginLacksCargo,
                "origin-lacks-Ore", 5.0, 700.0);           // hold stamped after the cutoff
            pre.LastPartialDeliverySummary = "Ore 1/2";
            pre.LastPartialDeliveryUT = 750.0;
            pre.LastPartialDeliveryCycleId = "cycle-6";
            // "post": created after the cutoff -> dormant.
            var post = MakeRoute("post", 900.0);
            post.LinkedRouteId = "pre";
            // "q": Paused at capture; kept markers end in RouteResumed; carries
            // a PRE-cutoff hold that both exits must preserve identically.
            var q = MakeRoute("q", 100.0, RouteStatus.Paused);
            q.RecordHold(RouteDispatchEvaluator.EligibilityFailureKind.DestinationFull,
                "Ore", 0.0, 490.0);
            // an earlier-rewind sleeper carried forward.
            var sleeper = MakeRoute("older-sleeper", 950.0);

            RouteStore.InstallRoutesAtRewind(
                new List<Route> { pre, post, q },
                new List<Route> { sleeper });

            RouteEventLog.Add(Dispatched("pre", "cycle-0", 200.0));
            RouteEventLog.Add(Delivered("pre", "cycle-0", 210.0));
            RouteEventLog.Add(Dispatched("pre", "cycle-1", 300.0));
            RouteEventLog.Add(Marker("pre", RouteEventType.RoutePaused, 400.0));
            RouteEventLog.Add(Marker("pre", RouteEventType.RouteResumed, 700.0)); // retired
            RouteEventLog.Add(Marker("q", RouteEventType.RoutePaused, 200.0));
            RouteEventLog.Add(Marker("q", RouteEventType.RouteResumed, 300.0));
            RouteEventLog.Add(Marker("q", RouteEventType.RoutePaused, 800.0));    // retired
            Ledger.AddAction(NonRoute(100.0));

            return (pre, post, q, sleeper);
        }

        /// <summary>Order-independent, field-complete snapshot of the
        /// post-reconcile route-store state for parity comparison. Covers
        /// every field <see cref="RouteRewindClassifier.ResetCycleStateForRewind"/>
        /// reconciles (review finding B-1) in addition to the
        /// status/counter/flag/link fields.</summary>
        private static List<string> SnapshotStoreState()
        {
            var ic = System.Globalization.CultureInfo.InvariantCulture;
            string D(double v) => v.ToString("R", ic);
            string DN(double? v) => v.HasValue ? v.Value.ToString("R", ic) : "<null>";

            string Describe(Route r) =>
                $"{r.Id}|{r.Status}|completed={r.CompletedCycles}|skipped={r.SkippedCycles}" +
                $"|cursor={r.LastObservedLoopCycleIndex}|anchor={r.WindowAnchorCycleIndex}" +
                $"|linked={r.LinkedRouteId ?? "<null>"}|partnerCycle={r.LastConsumedPartnerCycle}" +
                $"|pauseAfter={r.PauseAfterCurrentCycle}|sendOnce={r.SendOnceArmed}" +
                $"|cycleStart={DN(r.CurrentCycleStartUT)}|pendingDelivery={DN(r.PendingDeliveryUT)}" +
                $"|pendingStop={r.PendingStopIndex}|segment={r.CurrentSegmentIndex}" +
                $"|nextEligibility={DN(r.NextEligibilityCheckUT)}|nextDispatch={D(r.NextDispatchUT)}" +
                $"|holdKind={r.LastHoldKind}|holdDetail={r.LastHoldDetail ?? "<null>"}" +
                $"|holdShortfall={D(r.LastHoldShortfall)}|holdUT={D(r.LastHoldUT)}" +
                $"|partialSummary={r.LastPartialDeliverySummary ?? "<null>"}" +
                $"|partialUT={D(r.LastPartialDeliveryUT)}" +
                $"|partialCycle={r.LastPartialDeliveryCycleId ?? "<null>"}";

            var lines = new List<string>();
            lines.AddRange(RouteStore.CommittedRoutes
                .Select(r => "committed:" + Describe(r)).OrderBy(s => s, StringComparer.Ordinal));
            lines.AddRange(RouteStore.DormantRoutes
                .Select(r => "dormant:" + Describe(r)).OrderBy(s => s, StringComparer.Ordinal));
            return lines;
        }

        [Fact]
        public void ReconcileStoreAtRewind_DirectCall_EqualsBundleRestoreResult()
        {
            const double cutoffUT = 500.0;

            // --- Exit A: the Re-Fly seam (Restore(bundle, cutoff)). ---
            InstallFixture();
            var bundle = ReconciliationBundle.Capture();
            ReconciliationBundle.Restore(bundle, cutoffUT);
            List<string> reFlyOutcome = SnapshotStoreState();

            // --- Reset, rebuild the identical fixture. ---
            RouteStore.ResetForTesting();
            Ledger.ResetForTesting();
            InstallFixture();

            // --- Exit B: the go-back seam, HandleRewindOnLoad's call: in-place
            // ledger retire, then the shared reconcile over live RouteStore
            // snapshots. No rewind-save route copy, so the cutoff is the clock
            // and the loop-position restore is skipped (the reset stands). ---
            double goBackCutoff = RouteLoadReconcile.ReconcileAtGoBackRewind(
                cutoffUT, rewindSaveRoutes: null, rewindSaveUT: double.NaN);
            Assert.Equal(cutoffUT, goBackCutoff);
            List<string> goBackOutcome = SnapshotStoreState();

            Assert.Equal(reFlyOutcome, goBackOutcome);

            // Spot-check the semantics both exits must produce: "pre" kept +
            // fully reconciled (cursor reset, derived Paused from the kept
            // marker at 400, flags cleared, counters rebuilt from kept rows:
            // 1 delivered, maxOrdinal 1 -> 1 skipped), link severed two-sided;
            // "post" + "older-sleeper" dormant, "post" keeping its
            // former-partner hint.
            Route pre = RouteStore.CommittedRoutes.First(r => r.Id == "pre");
            Assert.Equal(RouteStatus.Paused, pre.Status);
            Assert.Equal(-1, pre.LastObservedLoopCycleIndex);
            Assert.False(pre.PauseAfterCurrentCycle);
            Assert.False(pre.SendOnceArmed);
            Assert.Equal(1, pre.CompletedCycles);
            Assert.Equal(1, pre.SkippedCycles);
            Assert.Null(pre.LinkedRouteId);
            // The abandoned-future in-flight / hold / partial / schedule state
            // cleared (B-1 field coverage).
            Assert.Null(pre.CurrentCycleStartUT);
            Assert.Null(pre.PendingDeliveryUT);
            Assert.Null(pre.NextEligibilityCheckUT);
            Assert.Equal(cutoffUT, pre.NextDispatchUT); // pulled back to the cutoff
            Assert.Equal(RouteDispatchEvaluator.EligibilityFailureKind.None, pre.LastHoldKind);
            Assert.Null(pre.LastPartialDeliverySummary);
            Route q = RouteStore.CommittedRoutes.First(r => r.Id == "q");
            Assert.Equal(RouteStatus.Active, q.Status);
            // q's PRE-cutoff hold survives (both exits preserve it).
            Assert.Equal(RouteDispatchEvaluator.EligibilityFailureKind.DestinationFull, q.LastHoldKind);
            Assert.Equal(490.0, q.LastHoldUT);
            Assert.Equal(2, RouteStore.DormantRoutes.Count);
            Assert.Equal("pre",
                RouteStore.DormantRoutes.First(r => r.Id == "post").LinkedRouteId);

            // The go-back caller's log identity (grep-stable per exit).
            Assert.Contains(logLines, l =>
                l.Contains("[Rewind]") && l.Contains("OnLoad go-back: routes at rewind cutoff"));
            Assert.Contains(logLines, l =>
                l.Contains("[Rewind]") && l.Contains("OnLoad go-back: kept-route status fidelity"));
            // The Re-Fly exit kept its historical log identity (asserted in
            // RouteRewindStatusFidelityTests too; re-checked here so the
            // parity refactor cannot silently retag it).
            Assert.Contains(logLines, l =>
                l.Contains("[ReconciliationBundle]") && l.Contains("Restore: kept-route status fidelity"));
        }

        [Fact]
        public void ReconcileStoreAtRewind_NullKeptActions_TreatedAsEmpty()
        {
            var route = MakeRoute("r", 100.0);
            route.CompletedCycles = 4;
            RouteStore.InstallRoutesAtRewind(
                new List<Route> { route }, new List<Route>());

            RouteRewindClassifier.ReconcileStoreAtRewind(
                new List<Route>(RouteStore.CommittedRoutes),
                new List<Route>(RouteStore.DormantRoutes),
                500.0,
                keptActions: null,
                logTag: "Rewind",
                logPrefix: "OnLoad go-back");

            // No kept dispatch rows -> counters reset to zero; store intact.
            Assert.Single(RouteStore.CommittedRoutes);
            Assert.Equal(0, route.CompletedCycles);
        }

        // ------------------------------------------------------------------
        // Hookup gate: HandleRewindOnLoad must invoke the reconcile.
        // ------------------------------------------------------------------

        // We cannot drive ParsekScenario.OnLoad/HandleRewindOnLoad from xUnit
        // (Unity GameEvents, HighLogic, StartCoroutine, RewindContext scene
        // flow), so a source-text gate catches a literal deletion of the
        // go-back hookup - same pattern as
        // RouteStoreScenarioIntegrationTests.Scenario_OnSaveAndOnLoad_InvokeRouteStoreCodec.
        // The ordering matters: the go-back route reconcile
        // (RouteLoadReconcile.ReconcileAtGoBackRewind, whose in-place ledger
        // retire must precede the store reconcile that consumes the kept rows)
        // must run before the career-state cutoff walk (GameStateStore baseline
        // prune + recalc), all inside HandleRewindOnLoad while RewindAdjustedUT
        // is still populated (EndRewind clears it).
        [Fact]
        public void HandleRewindOnLoad_RunsRetireThenReconcileBeforeCareerRestore()
        {
            string projectRoot = Path.GetFullPath(
                Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                    "..", "..", "..", "..", ".."));
            string scenarioPath = Path.Combine(projectRoot,
                "Source", "Parsek", "Controllers", "ParsekScenario.cs");
            if (!File.Exists(scenarioPath))
            {
                scenarioPath = Path.Combine(projectRoot,
                    "Parsek", "Controllers", "ParsekScenario.cs");
            }
            Assert.True(File.Exists(scenarioPath),
                $"ParsekScenario.cs not found at {scenarioPath}");

            string source = SourceScanText.StripCSharpComments(ParsekScenarioSourceFiles.ReadText(scenarioPath));

            // B-2: anchor every search INSIDE the HandleRewindOnLoad body
            // (between its entry and exit RecState markers) so an unrelated
            // occurrence of any gate string elsewhere in the file can never
            // satisfy or weaken the ordering assertion.
            int entryIdx = source.IndexOf(
                "HandleRewindOnLoad:entry", StringComparison.Ordinal);
            int exitIdx = source.IndexOf(
                "HandleRewindOnLoad:exit", StringComparison.Ordinal);
            Assert.True(entryIdx >= 0, "HandleRewindOnLoad entry marker missing");
            Assert.True(exitIdx > entryIdx, "HandleRewindOnLoad exit marker missing or before entry");
            string body = source.Substring(entryIdx, exitIdx - entryIdx);

            int routeIdx = body.IndexOf(
                "Logistics.RouteLoadReconcile.ReconcileAtGoBackRewind(", StringComparison.Ordinal);
            int pruneIdx = body.IndexOf(
                "GameStateStore.PruneBaselinesAfterUT(", StringComparison.Ordinal);

            Assert.True(routeIdx >= 0,
                "HandleRewindOnLoad must call RouteLoadReconcile.ReconcileAtGoBackRewind " +
                "(go-back route-row retire + store reconcile) inside its entry/exit markers");
            Assert.True(pruneIdx > routeIdx,
                "the route reconcile must run BEFORE the career-state cutoff walk " +
                "(GameStateStore.PruneBaselinesAfterUT + recalc) inside HandleRewindOnLoad");

            // Inside the helper: retire, then the shared reconcile over the kept rows, then the
            // loop-position restore (which the reconcile's cursor reset needs).
            string reconcileSource = SourceScanText.StripCSharpComments(SourceTextCache.ReadAllText(Path.Combine(projectRoot,
                "Source", "Parsek", "Logistics", "RouteLoadReconcile.cs"))).Replace("\r\n", "\n");
            int start = reconcileSource.IndexOf(
                "internal static double ReconcileAtGoBackRewind(", StringComparison.Ordinal);
            Assert.True(start >= 0, "RouteLoadReconcile.ReconcileAtGoBackRewind is missing");
            int end = reconcileSource.IndexOf("\n        }\n", start, StringComparison.Ordinal);
            string helper = reconcileSource.Substring(start, end - start);
            int retireIdx = helper.IndexOf(
                "RouteEventLog.RetireFutureRouteActionsAtRewind(", StringComparison.Ordinal);
            int reconcileIdx = helper.IndexOf(
                "RouteRewindClassifier.ReconcileStoreAtRewind(", StringComparison.Ordinal);
            int restoreIdx = helper.IndexOf(
                "RestoreLoopPositionAtRewindExit(", StringComparison.Ordinal);
            Assert.True(retireIdx >= 0, "the go-back helper must retire the post-cutoff route rows");
            Assert.True(reconcileIdx > retireIdx,
                "the shared store reconcile must run AFTER the route event retire (it consumes the kept events)");
            Assert.True(restoreIdx > reconcileIdx,
                "the loop-position restore must run AFTER the reconcile (which resets the cursors)");
        }
    }
}
