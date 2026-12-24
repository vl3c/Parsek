using System;
using System.Collections.Generic;
using Parsek;
using Parsek.Logistics;
using Parsek.Tests.Generators;
using Xunit;

namespace Parsek.Tests.Logistics
{
    /// <summary>
    /// M4b Phase B2 (plan D11 / OQ7): pins the RAM-only cargo ESCROW map on
    /// <see cref="RouteStore"/> - the reserve / release / drop / clear lifecycle and
    /// the competing-route NET semantics. The escrow is a static map (shared state),
    /// so this class is <c>[Collection("Sequential")]</c> and resets it in the ctor
    /// + Dispose; a leaked reservation would corrupt a later test in the collection.
    ///
    /// <para><b>NET semantics under test (the crux):</b> the amount route R may rely
    /// on for a source pid+resource = live stored MINUS the sum of reservations held
    /// by EVERY OTHER route on that pid+resource. R does NOT subtract its OWN
    /// reservation (it owns what it reserved). Each test states the regression it
    /// guards.</para>
    ///
    /// <para>The production gate (<see cref="LiveRouteRuntimeEnvironment"/>) wraps
    /// its live stored-amount reader as
    /// <c>name =&gt; max(0, live(name) - RouteStore.OtherRoutesReservedFor(routeId, pid, name))</c>;
    /// these tests reproduce that exact wrap via <see cref="GateAvailable"/> and also
    /// drive the pure <see cref="RoutePickupSourceGate"/> end-to-end so the
    /// competing-route hold is proven through the real all-or-nothing decision.</para>
    /// </summary>
    [Collection("Sequential")]
    public class RouteCargoEscrowTests : System.IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public RouteCargoEscrowTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            RouteStore.ResetForTesting();
            logLines.Clear();
        }

        public void Dispose()
        {
            RouteStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        // ---- the production net wrap, reproduced for the gate-available read ----

        /// <summary>
        /// The amount route <paramref name="routeId"/> sees as available on
        /// <paramref name="pid"/> for <paramref name="resource"/>, given a live
        /// stored amount: the exact production wrap from
        /// <see cref="LiveRouteRuntimeEnvironment"/>, which calls the SAME pure
        /// <see cref="RoutePickupSourceGate.NettedAvailable"/> this helper does - so
        /// the helper cannot drift away from the live reader.
        /// </summary>
        private static double GateAvailable(
            string routeId, uint pid, string resource, double liveStored)
        {
            return RoutePickupSourceGate.NettedAvailable(
                liveStored, RouteStore.OtherRoutesReservedFor(routeId, pid, resource));
        }

        // ---- the reserve/release PRE-IMAGE identity (C10) ---------------------

        // catches: any future change that lets the escrow withhold MORE than the
        // holder's debit takes (over-block: a competitor held out of cargo nobody
        // consumed) or LESS (double-claim: a competitor promised cargo the holder is
        // about to take). Both would break the identity
        //     NettedAvailable(S0 - fired, M - fired) == NettedAvailable(S0 - M, 0)
        // over EVERY split of the summed reservation M into a fired and an unfired
        // part. This is the headless statement of what the RouteEscrowContention
        // in-game cells drive live; it is also the reason a competitor cannot become
        // eligible from the release at the holder's own window.
        [Fact]
        public void NettedAvailable_IsInvariantAcrossEveryWindowSplitOfTheReservation()
        {
            // A cycle reserving M = 10 against a source holding S0, released and
            // debited window by window. The competitor's availability must read the
            // same at EVERY intermediate point as it does at the end.
            double[] stored = { 0.0, 3.0, 9.5, 10.0, 15.0, 200.0 };
            double[][] windowSets =
            {
                new[] { 10.0 },
                new[] { 4.0, 6.0 },
                new[] { 1.0, 2.0, 3.0, 4.0 },
            };

            foreach (double s0 in stored)
            {
                foreach (double[] windows in windowSets)
                {
                    double m = 0.0;
                    foreach (double w in windows) m += w;

                    double endState = RoutePickupSourceGate.NettedAvailable(s0 - m, 0.0);

                    double fired = 0.0;
                    // Before any window fires: the whole reservation is unfired.
                    Assert.Equal(endState, RoutePickupSourceGate.NettedAvailable(s0 - fired, m - fired));
                    foreach (double w in windows)
                    {
                        fired += w; // the release and the debit are the SAME amount
                        Assert.Equal(
                            endState,
                            RoutePickupSourceGate.NettedAvailable(s0 - fired, m - fired));
                    }
                    Assert.Equal(m, fired);
                }
            }
        }

        // catches: a removed ZERO CLAMP. The invariance cell above is clamp-BLIND by
        // algebra - both sides of its identity reduce to `s0 - m`, so they agree whether
        // or not the floor is applied, and deleting the clamp from
        // RoutePickupSourceGate.NettedAvailable leaves it green. The clamp is real
        // behaviour: LiveRouteRuntimeEnvironment's reader must never hand the gate a
        // NEGATIVE availability (a reservation larger than the tank), because
        // RoutePickupSourceGate.Evaluate compares it against a positive need and a
        // negative would only deepen an already-failing comparison while making the
        // logged `netted=` value nonsense. Pinned directly, at both the strictly-negative
        // case and the exact zero boundary.
        [Fact]
        public void NettedAvailable_FloorsAtZero_WhenOthersReservedMoreThanIsStored()
        {
            // Strictly negative before the clamp: 3 stored, 10 held by others.
            Assert.Equal(0.0, RoutePickupSourceGate.NettedAvailable(3.0, 10.0));
            // Exactly zero - the boundary the `> 0.0` test decides.
            Assert.Equal(0.0, RoutePickupSourceGate.NettedAvailable(10.0, 10.0));
            // And the unclamped side is untouched: a positive remainder passes through.
            Assert.Equal(2.0, RoutePickupSourceGate.NettedAvailable(12.0, 10.0));
        }

        // catches: the same identity re-stated as the OBSERVABLE consequence the
        // C10 lane pins - across the holder's window the competitor's hold CAUSE
        // flips escrow -> physical while its availability does not move. A change
        // that made the release free MORE than the debit took would turn the
        // post-window reading eligible and silently invalidate the lane's phase 3.
        [Fact]
        public void HoldCause_FlipsEscrowToPhysical_AcrossTheHoldersWindow_OnUnchangedNumbers()
        {
            const double s0 = 15.0;       // shared source stored
            const double windowA0 = 4.0;  // holder window 0
            const double windowA1 = 6.0;  // holder window 1 (the residual)
            const double needB = 8.0;     // competitor need

            // WHILE the holder holds window 1: window 0 already debited, so raw is
            // s0 - windowA0 and the residual windowA1 is still reserved.
            double rawDuringHold = s0 - windowA0;
            double nettedDuringHold = RoutePickupSourceGate.NettedAvailable(rawDuringHold, windowA1);
            Assert.True(RoutePickupSourceGate.IsEscrowCausedShort(needB, rawDuringHold, nettedDuringHold));

            // AFTER the holder's window 1 fires: the reserved amount is physically
            // gone and nothing is held.
            double rawAfterDebit = s0 - windowA0 - windowA1;
            double nettedAfterDebit = RoutePickupSourceGate.NettedAvailable(rawAfterDebit, 0.0);

            // The numbers the competitor can rely on did NOT move ...
            Assert.Equal(nettedDuringHold, nettedAfterDebit);
            // ... but the CAUSE did: raw no longer covers the need.
            Assert.False(RoutePickupSourceGate.IsEscrowCausedShort(needB, rawAfterDebit, nettedAfterDebit));
            // And the competitor is short in BOTH readings - the release alone can
            // never make it eligible.
            Assert.True(nettedDuringHold < needB);
            Assert.True(nettedAfterDebit < needB);
        }

        // catches: a regression in the ONLY shape that does free a competitor - a
        // release that takes no cargo (RouteStore.RemoveRoute -> DropRouteEscrow,
        // an endpoint lost mid-cycle, a scene-change ClearAllEscrow). Here the
        // residual is dropped while the cargo is still in the tank.
        [Fact]
        public void DroppingTheHoldersEscrowWithoutADebit_MakesTheCompetitorEligible()
        {
            const uint depot = 4242u;
            const double s0 = 15.0;
            const double windowA0 = 4.0;
            const double windowA1 = 6.0;
            const double needB = 8.0;

            // The holder reserved its summed manifest and released only window 0.
            RouteStore.ReserveCargo("holder", depot, "LiquidFuel", windowA0 + windowA1);
            RouteStore.ReleaseCargo("holder", depot, "LiquidFuel", windowA0);
            double rawDuringHold = s0 - windowA0; // window 0's debit took its own amount
            Assert.True(GateAvailable("competitor", depot, "LiquidFuel", rawDuringHold) < needB);

            // The holder is removed mid-cycle: the residual is dropped and window 1
            // never debits, so the raw amount does NOT move.
            RouteStore.DropRouteEscrow("holder");
            Assert.Equal(rawDuringHold,
                GateAvailable("competitor", depot, "LiquidFuel", rawDuringHold));
            Assert.True(GateAvailable("competitor", depot, "LiquidFuel", rawDuringHold) >= needB);
        }

        // ---- A reserves: B sees less, A excludes its own ---------------------

        // catches: a competing route NOT seeing another route's reservation
        // (double-claim hazard) AND a route wrongly subtracting its OWN reservation
        // (it owns what it reserved).
        [Fact]
        public void Reserve_OtherRouteSeesLess_OwnerExcludesOwn()
        {
            const uint depotX = 100u;
            RouteStore.ReserveCargo("route-A", depotX, "LiquidFuel", 100.0);

            // Depot X has 300 LF live. Route B (a different route) sees 300 - 100.
            Assert.Equal(200.0, GateAvailable("route-B", depotX, "LiquidFuel", 300.0));
            // Route A (the owner) sees the full 300 - it does not subtract its own.
            Assert.Equal(300.0, GateAvailable("route-A", depotX, "LiquidFuel", 300.0));

            // The reserve logged a new-total line for audit.
            Assert.Contains(logLines, l => l.Contains("[Route]")
                && l.Contains("ReserveCargo") && l.Contains("newTotal=100"));
        }

        // ---- escrow-strand fix (PR #1180 review): mid-cycle quiesce drops escrow ----

        // catches the MAJOR escrow-strand defect: a multi-origin route reserves its
        // per-source escrow at dispatch and the player Pauses it MID-cycle (before its
        // last window fires), so it never reaches the cycle-complete DropRouteEscrow
        // sweep. Without the TryPause-immediate-branch drop, the stale reservation keeps
        // OtherRoutesReservedFor subtracting it, mis-gating a competing route B sharing
        // the source until the next scene switch.
        [Fact]
        public void TryPause_MidCycle_DropsHeldEscrow_SoCompetingRouteNotMisGated()
        {
            const uint depotX = 100u;
            var routeA = new RouteFixtureBuilder()
                .WithId("route-A").WithStatus(RouteStatus.Active).Build();
            RouteStore.AddRoute(routeA);
            // Simulate the dispatch-time reservation A holds while in flight.
            RouteStore.ReserveCargo("route-A", depotX, "LiquidFuel", 100.0);

            // Before the pause, competing route B is mis-gated by A's reservation.
            Assert.Equal(100.0, RouteStore.OtherRoutesReservedFor("route-B", depotX, "LiquidFuel"));

            // Pause A mid-cycle (immediate-pause branch; null env -> the recovery-credit
            // flush no-ops, the escrow drop still runs).
            Assert.True(RouteOrchestrator.TryPause(routeA, -1.0));
            Assert.Equal(RouteStatus.Paused, routeA.Status);

            // The stale reservation is gone: B is no longer mis-gated, and A holds nothing.
            Assert.Equal(0.0, RouteStore.OtherRoutesReservedFor("route-B", depotX, "LiquidFuel"));
            Assert.Equal(0.0, RouteStore.ReservedByRoute("route-A", depotX, "LiquidFuel"));
            Assert.Contains(logLines, l => l.Contains("[Route]") && l.Contains("DropRouteEscrow"));
        }

        // catches a regression where the new TryPause drop fires on a route that holds
        // NO escrow (a delivery-only or between-cycles route): DropRouteEscrow must be a
        // clean no-op (no spurious drop line, no exception) so pausing an ordinary route
        // is unaffected.
        [Fact]
        public void TryPause_NoHeldEscrow_DropIsCleanNoOp()
        {
            var routeA = new RouteFixtureBuilder()
                .WithId("route-A").WithStatus(RouteStatus.Active).Build();
            RouteStore.AddRoute(routeA);

            Assert.True(RouteOrchestrator.TryPause(routeA, -1.0));
            Assert.Equal(RouteStatus.Paused, routeA.Status);
            // No escrow was held, so no drop line is emitted (DropRouteEscrow returns early).
            Assert.DoesNotContain(logLines, l => l.Contains("[Route]") && l.Contains("DropRouteEscrow"));
        }

        // catches: the net leaking across resource names (LF reservation reducing
        // Oxidizer availability) or across pids.
        [Fact]
        public void Reserve_NetIsPerResourceAndPerPid()
        {
            const uint depotX = 100u;
            const uint depotY = 200u;
            RouteStore.ReserveCargo("route-A", depotX, "LiquidFuel", 100.0);

            // Same pid, DIFFERENT resource: untouched.
            Assert.Equal(50.0, GateAvailable("route-B", depotX, "Oxidizer", 50.0));
            // DIFFERENT pid, same resource: untouched.
            Assert.Equal(80.0, GateAvailable("route-B", depotY, "LiquidFuel", 80.0));
        }

        // ---- two routes reserve; a third sees both; release one --------------

        // catches: the net summing only ONE competing reservation instead of ALL
        // other routes' reservations on the pid+resource.
        [Fact]
        public void TwoRoutesReserve_ThirdSeesBoth_ReleaseRaisesAvailable()
        {
            const uint depotX = 100u;
            RouteStore.ReserveCargo("route-A", depotX, "Ore", 100.0);
            RouteStore.ReserveCargo("route-B", depotX, "Ore", 200.0);

            // Route C (neither A nor B) sees 500 - (100 + 200) = 200.
            Assert.Equal(200.0, GateAvailable("route-C", depotX, "Ore", 500.0));

            // Release A's reservation -> C now sees 500 - 200 = 300.
            RouteStore.ReleaseCargo("route-A", depotX, "Ore", 100.0);
            Assert.Equal(300.0, GateAvailable("route-C", depotX, "Ore", 500.0));

            // A's own reservation is gone (released to zero -> key removed).
            Assert.Equal(0.0, RouteStore.ReservedByRoute("route-A", depotX, "Ore"));
            // B's reservation is intact.
            Assert.Equal(200.0, RouteStore.ReservedByRoute("route-B", depotX, "Ore"));
        }

        // catches: a partial release clamping wrong, or a release below zero
        // producing a negative residual the net would then ADD back to availability.
        [Fact]
        public void Release_PartialThenOverRelease_ClampsAtZero()
        {
            const uint depotX = 100u;
            RouteStore.ReserveCargo("route-A", depotX, "Ore", 100.0);

            // Partial release: 100 - 30 = 70 remains.
            RouteStore.ReleaseCargo("route-A", depotX, "Ore", 30.0);
            Assert.Equal(70.0, RouteStore.ReservedByRoute("route-A", depotX, "Ore"));
            Assert.Equal(30.0, GateAvailable("route-B", depotX, "Ore", 100.0));

            // Over-release: clamps to zero, key removed (no negative residual).
            RouteStore.ReleaseCargo("route-A", depotX, "Ore", 999.0);
            Assert.Equal(0.0, RouteStore.ReservedByRoute("route-A", depotX, "Ore"));
            Assert.Equal(100.0, GateAvailable("route-B", depotX, "Ore", 100.0));
        }

        // catches: accumulate semantics broken (a second reserve replacing instead
        // of summing) - two same-pid windows must accumulate (OQ6).
        [Fact]
        public void Reserve_Accumulates()
        {
            const uint depotX = 100u;
            RouteStore.ReserveCargo("route-A", depotX, "LiquidFuel", 100.0);
            RouteStore.ReserveCargo("route-A", depotX, "LiquidFuel", 50.0);
            Assert.Equal(150.0, RouteStore.ReservedByRoute("route-A", depotX, "LiquidFuel"));
            // A competing route sees the full accumulated reservation subtracted.
            Assert.Equal(150.0, GateAvailable("route-B", depotX, "LiquidFuel", 300.0));
        }

        // ---- DropRouteEscrow / RemoveRoute -----------------------------------

        // catches: DropRouteEscrow leaving stragglers (B's available not fully
        // restored) or dropping the WRONG route's reservation.
        [Fact]
        public void DropRouteEscrow_RemovesAllOfARoute_RaisesCompetitorAvailable()
        {
            const uint depotX = 100u;
            const uint depotY = 200u;
            RouteStore.ReserveCargo("route-A", depotX, "LiquidFuel", 100.0);
            RouteStore.ReserveCargo("route-A", depotY, "Oxidizer", 60.0);
            RouteStore.ReserveCargo("route-B", depotX, "LiquidFuel", 40.0);

            // Before drop: C sees 300 - (A 100 + B 40) = 160 on depotX.
            Assert.Equal(160.0, GateAvailable("route-C", depotX, "LiquidFuel", 300.0));

            RouteStore.DropRouteEscrow("route-A");

            // After drop: A's reservations (both pids) are gone; C sees only B's 40.
            Assert.Equal(260.0, GateAvailable("route-C", depotX, "LiquidFuel", 300.0));
            Assert.Equal(0.0, RouteStore.ReservedByRoute("route-A", depotX, "LiquidFuel"));
            Assert.Equal(0.0, RouteStore.ReservedByRoute("route-A", depotY, "Oxidizer"));
            // B untouched.
            Assert.Equal(40.0, RouteStore.ReservedByRoute("route-B", depotX, "LiquidFuel"));

            Assert.Contains(logLines, l => l.Contains("[Route]")
                && l.Contains("DropRouteEscrow") && l.Contains("droppedPids=2"));
        }

        // catches: RemoveRoute NOT dropping the removed route's escrow (a tombstoned
        // route leaving a phantom reservation that strands a competitor forever).
        [Fact]
        public void RemoveRoute_DropsItsEscrow()
        {
            const uint depotX = 100u;
            var routeA = new Route { Id = "route-A", Stops = new List<RouteStop>() };
            RouteStore.AddRoute(routeA);
            RouteStore.ReserveCargo("route-A", depotX, "Ore", 100.0);

            // Competitor sees the reservation before removal.
            Assert.Equal(150.0, GateAvailable("route-B", depotX, "Ore", 250.0));

            bool removed = RouteStore.RemoveRoute("route-A");
            Assert.True(removed);

            // Removal dropped the escrow -> competitor's available fully restored.
            Assert.Equal(250.0, GateAvailable("route-B", depotX, "Ore", 250.0));
            Assert.Equal(0, RouteStore.EscrowRouteCountForTesting);
        }

        // ---- ClearAllEscrow / ResetForTesting --------------------------------

        // catches: ClearAllEscrow (the scene-change / main-menu lifecycle clear)
        // leaving any reservation behind.
        [Fact]
        public void ClearAllEscrow_EmptiesEveryRoute()
        {
            RouteStore.ReserveCargo("route-A", 100u, "LiquidFuel", 100.0);
            RouteStore.ReserveCargo("route-B", 200u, "Oxidizer", 50.0);
            Assert.Equal(2, RouteStore.EscrowRouteCountForTesting);

            RouteStore.ClearAllEscrow("test-scene-change");

            Assert.Equal(0, RouteStore.EscrowRouteCountForTesting);
            Assert.Equal(100.0, GateAvailable("route-C", 100u, "LiquidFuel", 100.0));
            Assert.Contains(logLines, l => l.Contains("[Route]")
                && l.Contains("ClearAllEscrow") && l.Contains("clearedRoutes=2"));
        }

        // catches: ResetForTesting NOT clearing the escrow -> a reservation leaking
        // across [Collection("Sequential")] tests (the steady-state guard for the
        // whole class).
        [Fact]
        public void ResetForTesting_ClearsEscrow_NoLeak()
        {
            RouteStore.ReserveCargo("route-A", 100u, "Ore", 100.0);
            Assert.Equal(1, RouteStore.EscrowRouteCountForTesting);

            RouteStore.ResetForTesting();

            Assert.Equal(0, RouteStore.EscrowRouteCountForTesting);
            Assert.Equal(0.0, RouteStore.OtherRoutesReservedFor("route-B", 100u, "Ore"));
        }

        // ---- not serialized --------------------------------------------------

        // catches: the escrow accidentally being persisted into the save (it MUST be
        // RAM-only) - a SaveRoutesTo / LoadRoutesFrom round-trip must leave the map
        // untouched and a loaded route must carry no escrow.
        [Fact]
        public void Escrow_IsNotSerialized_RoundTripLeavesItUntouched()
        {
            const uint depotX = 100u;
            var routeA = new Route
            {
                Id = "route-A",
                IsKscOrigin = true,
                Stops = new List<RouteStop>(),
                SourceRefs = new List<RouteSourceRef>
                {
                    new RouteSourceRef { RecordingId = "rec-1" }
                },
            };
            RouteStore.AddRoute(routeA);
            RouteStore.ReserveCargo("route-A", depotX, "LiquidFuel", 100.0);

            // Save writes ONLY route data; the escrow value never enters the node.
            var scenarioNode = new ConfigNode("SCENARIO");
            RouteStore.SaveRoutesTo(scenarioNode);
            string saved = scenarioNode.ToString();
            Assert.DoesNotContain("cargoEscrow", saved, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("escrow", saved, StringComparison.OrdinalIgnoreCase);

            // Reservation survives the save in RAM (save is read-only over escrow).
            Assert.Equal(100.0, RouteStore.ReservedByRoute("route-A", depotX, "LiquidFuel"));

            // Load wholesale-replaces routes from the node; the loaded route carries
            // NO escrow (the map is not touched by the load path either - the
            // pre-load reservation persists because nothing in load clears it; a
            // freshly loaded route's escrow is whatever RAM holds, here still A's
            // pre-existing reservation, which the lifecycle clears handle in prod).
            RouteStore.LoadRoutesFrom(scenarioNode);

            // The decisive point: the loaded ROUTE data carried no escrow into RAM
            // (the value present is the live reservation, not a deserialized one).
            // Prove the load did not ADD or CHANGE escrow by clearing first then
            // loading: a clean-RAM load yields zero escrow.
            RouteStore.ClearAllEscrow("pre-load-check");
            RouteStore.LoadRoutesFrom(scenarioNode);
            Assert.Equal(0, RouteStore.EscrowRouteCountForTesting);
            Assert.Equal(0.0, RouteStore.ReservedByRoute("route-A", depotX, "LiquidFuel"));
        }

        // ---- competing-route case end-to-end through the real gate -----------

        // catches: the headline B2 invariant through the PRODUCTION decision path -
        // route A reserves a depot's cargo at dispatch, and route B gating the SAME
        // depot before A's physical debit is HELD (the depot's available, net of A's
        // reservation, no longer covers B's pickup). Proven through the real
        // RoutePickupSourceGate all-or-nothing Evaluate, with the resource reader
        // wrapped exactly as production wraps it.
        [Fact]
        public void CompetingRoute_HeldByReservation_ThroughRealGate()
        {
            const uint depotX = 100u;
            const double depotLiveLf = 400.0;

            // Route A reserves 300 LF from depot X at its dispatch (B3 will do this
            // in production; B2 lets a test reserve directly).
            RouteStore.ReserveCargo("route-A", depotX, "LiquidFuel", 300.0);

            // Route B wants to pick up 200 LF from the SAME depot X. Build B's pickup
            // stop + run it through the real gate with B's net-wrapped reader.
            var routeB = new Route
            {
                Id = "route-B",
                IsKscOrigin = false,
                Stops = new List<RouteStop>
                {
                    new RouteStop
                    {
                        Endpoint = new RouteEndpoint { VesselPersistentId = depotX },
                        PickupManifest = new Dictionary<string, double> { { "LiquidFuel", 200.0 } },
                        RecordedDockUT = 1000.0,
                    }
                },
            };

            RoutePickupSourceGate.PickupSourceResolution Resolver(RouteEndpoint ep)
            {
                // Net wrap identical to LiveRouteRuntimeEnvironment: live MINUS other
                // routes' reservations (B does not subtract its own).
                Func<string, double> nettedReader = name =>
                {
                    double live = string.Equals(name, "LiquidFuel", StringComparison.Ordinal)
                        ? depotLiveLf : 0.0;
                    double avail = live - RouteStore.OtherRoutesReservedFor("route-B", depotX, name);
                    return avail > 0.0 ? avail : 0.0;
                };
                return RoutePickupSourceGate.PickupSourceResolution.Ok(
                    depotX, "Depot X", nettedReader, hash => 0);
            }

            bool built = RoutePickupSourceGate.TryBuildSourceGroups(
                routeB, RouteRunCargo.NewRun(routeB).Forecast(0, null), Resolver, out var groups, out string unresolved);
            Assert.True(built, "expected depot to resolve; unresolved=" + unresolved);

            // Depot live 400, A reserved 300 -> B sees 100 available < 200 needed: HOLD.
            RoutePickupSourceGate.GateResult heldResult = RoutePickupSourceGate.Evaluate(groups);
            Assert.False(heldResult.Covered);
            Assert.Equal(depotX, heldResult.ShortSourcePid);
            Assert.Equal("LiquidFuel", heldResult.ShortResource);

            // Now A's cycle physically debits + releases its 300 reservation. B
            // gating again sees the full 400 (minus A's now-zero reservation) and
            // dispatches.
            RouteStore.ReleaseCargo("route-A", depotX, "LiquidFuel", 300.0);

            bool builtAgain = RoutePickupSourceGate.TryBuildSourceGroups(
                routeB, RouteRunCargo.NewRun(routeB).Forecast(0, null), Resolver, out var groupsAgain, out _);
            Assert.True(builtAgain);
            RoutePickupSourceGate.GateResult coveredResult =
                RoutePickupSourceGate.Evaluate(groupsAgain);
            Assert.True(coveredResult.Covered);
        }

        // catches: a no-reservation gate read differing by a single bit from B1 (the
        // net must be a NO-OP when nothing is reserved - byte-behaviour-identical to
        // B1 in production until B3 wires the reserve).
        [Fact]
        public void NoReservation_NetIsNoOp()
        {
            Assert.Equal(0.0, RouteStore.OtherRoutesReservedFor("route-A", 100u, "LiquidFuel"));
            Assert.Equal(300.0, GateAvailable("route-A", 100u, "LiquidFuel", 300.0));
            Assert.Equal(0, RouteStore.EscrowRouteCountForTesting);
        }

        // ---- M6 escrow-hold legibility: the reserving-route lookup -----------

        // catches: the lookup returning the gating route's OWN reservation as the
        // "competitor" (a route never competes with itself - the same own-route
        // exclusion as OtherRoutesReservedFor).
        [Fact]
        public void TryGetReservingRoute_ExcludesOwnRoute()
        {
            const uint depotX = 100u;
            RouteStore.ReserveCargo("route-A", depotX, "LiquidFuel", 100.0);

            // A itself sees no competitor (its own 100 is excluded).
            Assert.False(RouteStore.TryGetReservingRoute(
                depotX, "LiquidFuel", "route-A", out string idForA, out double amtForA));
            Assert.Null(idForA);
            Assert.Equal(0.0, amtForA, 6);

            // B sees A as the competitor.
            Assert.True(RouteStore.TryGetReservingRoute(
                depotX, "LiquidFuel", "route-B", out string idForB, out double amtForB));
            Assert.Equal("route-A", idForB);
            Assert.Equal(100.0, amtForB, 6);
        }

        // catches: the lookup naming a smaller competitor when several routes hold
        // reservations on the same pid+resource (the LARGEST reservation is the
        // route that explains the shortfall best).
        [Fact]
        public void TryGetReservingRoute_LargestReservationWins()
        {
            const uint depotX = 100u;
            RouteStore.ReserveCargo("route-A", depotX, "LiquidFuel", 50.0);
            RouteStore.ReserveCargo("route-B", depotX, "LiquidFuel", 200.0);
            RouteStore.ReserveCargo("route-C", depotX, "LiquidFuel", 120.0);

            Assert.True(RouteStore.TryGetReservingRoute(
                depotX, "LiquidFuel", "route-D", out string id, out double amt));
            Assert.Equal("route-B", id);
            Assert.Equal(200.0, amt, 6);
        }

        // catches: a non-deterministic winner on an exact amount tie (dictionary
        // iteration order is unspecified; the ordinal-smaller route id must win).
        [Fact]
        public void TryGetReservingRoute_ExactTie_OrdinalSmallerIdWins()
        {
            const uint depotX = 100u;
            RouteStore.ReserveCargo("route-Z", depotX, "LiquidFuel", 100.0);
            RouteStore.ReserveCargo("route-A", depotX, "LiquidFuel", 100.0);

            Assert.True(RouteStore.TryGetReservingRoute(
                depotX, "LiquidFuel", "route-D", out string id, out double amt));
            Assert.Equal("route-A", id);
            Assert.Equal(100.0, amt, 6);
        }

        // catches: the lookup fabricating a competitor from a different pid, a
        // different resource, an empty escrow, or a null/empty resource name -
        // all must return false so the gate falls back to the physical token.
        [Fact]
        public void TryGetReservingRoute_NoMatch_ReturnsFalse()
        {
            const uint depotX = 100u;
            Assert.False(RouteStore.TryGetReservingRoute(
                depotX, "LiquidFuel", "route-B", out _, out _)); // empty escrow

            RouteStore.ReserveCargo("route-A", depotX, "LiquidFuel", 100.0);
            Assert.False(RouteStore.TryGetReservingRoute(
                999u, "LiquidFuel", "route-B", out _, out _)); // other pid
            Assert.False(RouteStore.TryGetReservingRoute(
                depotX, "Oxidizer", "route-B", out _, out _)); // other resource
            Assert.False(RouteStore.TryGetReservingRoute(
                depotX, null, "route-B", out _, out _)); // null resource
            Assert.False(RouteStore.TryGetReservingRoute(
                depotX, "", "route-B", out _, out _)); // empty resource
        }
    }
}
