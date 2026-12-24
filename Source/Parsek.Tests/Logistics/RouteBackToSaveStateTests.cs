using System;
using System.Collections.Generic;
using System.Linq;
using Parsek;
using Parsek.Logistics;
using Xunit;

namespace Parsek.Tests.Logistics
{
    /// <summary>
    /// Going back in time gives a supply route the state the loaded save holds for it (todo
    /// ROUTE-STATE-KEPT-WHEN-GOING-BACK): whether it runs, its Send and pause-after-run arms, and
    /// the vessels it serves (<see cref="RouteLoadReconcile.RestorePlayerStateFromSave"/>,
    /// <see cref="RouteLoadReconcile.RestoreEndpointIdentitiesFromSave"/>). The cells run on the
    /// four exits that keep the route store in memory (a stock revert, the go-back rewind, the
    /// Re-Fly start and Discard Re-fly, whose loaded file carries the abandoned session's own
    /// routes), except the kept newer rows, which only a go-back window leaves. Fixture: the recorded flight spans [1000, 1300], one run per 300 s, the save is
    /// at 5000, and the phase anchor is the one <c>MissionLoopUnitBuilder</c> derives (the route's
    /// anchor, never before the span's end), so a route running on a never-activated anchor owes
    /// every run since 1300.
    /// </summary>
    [Collection("Sequential")]
    public class RouteBackToSaveStateTests : IDisposable
    {
        private const string RouteId = "route-back";
        private const double SaveUT = 5000.0;
        private readonly List<string> logLines = new List<string>();

        public enum Exit { Revert, GoBack, ReFlyStart, DiscardReFly }

        public RouteBackToSaveStateTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.ScreenMessageSinkForTesting = (msg, _) => { };
            ResetStores();
        }

        public void Dispose()
        {
            ResetStores();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private static void ResetStores()
        {
            RouteOrchestrator.LoopUnitResolverForTesting = null;
            RouteOrchestrator.DeliveryApplierForTesting = null;
            RouteOrchestrator.OriginDebitApplierForTesting = null;
            ParsekScenario.ResetInstanceForTesting();
            RecordingStore.ResetForTesting();
            RouteStore.ResetForTesting();
            Ledger.ResetForTesting();
            RewindContext.ResetForTesting();
            DiscardReFlyLoadIntent.ResetForTesting();
            CrewReservationManager.ResetReplacementsForTesting();
            GroupHierarchyStore.ResetForTesting();
            GroupHierarchyStore.ResetGroupsForTesting();
            MilestoneStore.ResetForTesting();
        }

        // ------------------------------------------------------------------
        // Fixtures
        // ------------------------------------------------------------------

        // A route as RouteBuilder creates it: Paused, never activated, loop anchor -1.
        private static Route AddNewRoute(string id = RouteId)
        {
            var route = new Route
            {
                Id = id,
                Name = "Fuel run",
                Status = RouteStatus.Paused,
                CreatedUT = 1900.0,
                IsKscOrigin = true,
                BackingMissionTreeId = "tree-" + id,
                RecordedDockUT = 1150.0,
                DockMemberRecordingId = "rec-" + id,
                LoopAnchorUT = -1.0,
                LastObservedLoopCycleIndex = -1,
                DispatchInterval = 300.0,
                TransitDuration = 300.0,
                CostManifest = new Dictionary<string, double> { { "LiquidFuel", 100.0 } },
                Stops = new List<RouteStop> { BuildStop(42u, 1150.0) },
                SourceRefs = new List<RouteSourceRef>
                {
                    new RouteSourceRef { RecordingId = "rec-" + id, TreeId = "tree-" + id, RouteProofHash = "deadbeef" },
                },
            };
            RouteStore.AddRoute(route);
            return route;
        }

        private static RouteStop BuildStop(uint pid, double dockUT)
        {
            return new RouteStop
            {
                RecordedDockUT = dockUT,
                Endpoint = new RouteEndpoint
                {
                    VesselPersistentId = pid,
                    RootPartUId = pid * 1000u,
                    BodyName = "Kerbin",
                    Latitude = 0.1 * pid,
                    Longitude = -74.5,
                    Altitude = 70.0,
                    IsSurface = true,
                },
                DeliveryManifest = new Dictionary<string, double> { { "LiquidFuel", 100.0 } },
            };
        }

        // The delivery half follows ApplyDelivery: an armed route lands in Paused with its arms
        // cleared.
        private static void InstallLoop()
        {
            RouteOrchestrator.LoopUnitResolverForTesting = (r, ut) => new GhostPlaybackLogic.LoopUnit(
                ownerIndex: 0, memberIndices: new[] { 0 },
                spanStartUT: 1000.0, spanEndUT: 1300.0,
                cadenceSeconds: 300.0, phaseAnchorUT: Math.Max(r.LoopAnchorUT, 1300.0));
            RouteOrchestrator.DeliveryApplierForTesting = (route, currentUT, env) =>
            {
                RouteEventLog.Add(new RouteEvent
                {
                    Type = RouteEventType.RouteCargoDelivered,
                    UT = currentUT,
                    RouteId = route.Id,
                    RouteCycleId = "cycle-" + (route.CompletedCycles + route.SkippedCycles)
                        .ToString(System.Globalization.CultureInfo.InvariantCulture),
                    RouteStopIndex = 0,
                });
                route.CompletedCycles += 1;
                bool pause = route.PauseAfterCurrentCycle;
                route.PauseAfterCurrentCycle = false;
                route.SendOnceArmed = false;
                route.TransitionTo(pause ? RouteStatus.Paused : RouteStatus.Active, "delivered-loop-fake");
            };
        }

        private sealed class EligibleEnv : IRouteRuntimeEnvironment
        {
            public bool TryResolveEndpoint(RouteEndpoint endpoint, out string reason) { reason = string.Empty; return true; }
            public bool TryResolveEndpointVessel(RouteEndpoint endpoint, out Vessel vessel, out string reason) { vessel = null; reason = string.Empty; return true; }
            public bool OriginHasCargo(Route route, out string lackingResource, out double shortfall) { shortfall = 0.0; lackingResource = string.Empty; return true; }
            public bool DestinationHasCapacity(Route route, out string fullResource) { fullResource = string.Empty; return true; }
            public bool RouteHasValidSourcesInErs(Route route) => true;
        }

        private static Route SnapshotAsSaved(Route route)
        {
            var node = new ConfigNode("ROUTE");
            route.SerializeInto(node);
            return Route.DeserializeFrom(node);
        }

        private static Route Live(string id = RouteId)
        {
            return RouteStore.CommittedRoutes.Single(r => r.Id == id);
        }

        // Each way back in time that keeps the route store in memory, landing exactly at the save.
        private static Route GoBack(Exit exit, params Route[] savedRoutes)
        {
            switch (exit)
            {
                case Exit.Revert:
                    RouteLoadReconcile.ReconcileAtInSessionLoad(
                        LoadKind.StockRevert, SaveUT, SaveUT, savedRoutes);
                    break;
                case Exit.DiscardReFly:
                    DiscardReFly(ParsekNode(savedRoutes));
                    break;
                case Exit.GoBack:
                    RouteLoadReconcile.ReconcileAtGoBackRewind(SaveUT, savedRoutes, SaveUT);
                    break;
                default:
                    ReconciliationBundle.Restore(
                        ReconciliationBundle.Capture(), SaveUT, savedRoutes, SaveUT);
                    break;
            }
            return RouteStore.CommittedRoutes.FirstOrDefault(r => r.Id == RouteId);
        }

        private static ConfigNode ParsekNode(params Route[] routes)
        {
            var node = new ConfigNode("SCENARIO");
            node.AddValue("name", "ParsekScenario");
            ConfigNode list = node.AddNode("ROUTES");
            foreach (Route r in routes)
                r.SerializeInto(list.AddNode("ROUTE"));
            return node;
        }

        // The session's autosave right before the discard: its routes and events as they are now.
        private static ConfigNode SessionAutosaveNode()
        {
            var node = new ConfigNode("SCENARIO");
            node.AddValue("name", "ParsekScenario");
            RouteStore.SaveRoutesTo(node);
            return node;
        }

        // The discard as RevertInterceptor.DiscardReFlyHandler and OnLoad run it: the rewind
        // point's routes are copied, the session's node is spliced over them in the file the scene
        // loads, and the load reads that file's node.
        private static void DiscardReFly(ConfigNode rewindPointNode)
        {
            ConfigNode copy = RouteStore.CopySavedRouteState(rewindPointNode);
            Assert.Null(RevertInterceptor.SpliceLiveParsekScenarioNode(rewindPointNode, SessionAutosaveNode()));
            DiscardReFlyLoadIntent.Arm(RevertTarget.Launch, "sess-discard", SaveUT, copy);
            LandDiscard(rewindPointNode);
        }

        private static void LandDiscard(ConfigNode loadedNode)
        {
            Assert.True(DiscardReFlyLoadIntent.TryConsume(
                GameScenes.SPACECENTER, "test", out _, out ConfigNode routeState, SaveUT));
            Assert.Equal(RouteLoadReconcileOutcome.Reconciled, RouteLoadReconcile.ReconcileAtInSessionLoad(
                LoadKind.DiscardReFly,
                RouteLoadReconcile.ResolveCutoffUT(LoadKind.DiscardReFly, SaveUT, double.NaN),
                SaveUT,
                RouteLoadReconcile.ResolveSavedRouteNode(LoadKind.DiscardReFly, loadedNode, routeState)));
        }

        private static int RunsFlown(double toUT)
        {
            int before = Dispatches();
            var env = new EligibleEnv();
            for (double ut = SaveUT + 1.0; ut <= toUT; ut += 10.0)
                RouteOrchestrator.Tick(ut, env);
            return Dispatches() - before;
        }

        private static int Dispatches()
        {
            return RouteEventLog.Events.Count(e => e.Type == RouteEventType.RouteDispatched);
        }

        private bool LoggedBackToSave(string change)
        {
            return logLines.Any(l => l.Contains("back to the loaded save:") && l.Contains(change));
        }

        // ------------------------------------------------------------------
        // Status and arms: changed after the save
        // ------------------------------------------------------------------

        // catches: Activate after the save surviving the way back. The save's anchor (-1) comes
        // back with the route still running, so twelve runs count as owed and fly at once.
        [Theory]
        [InlineData(Exit.Revert)]
        [InlineData(Exit.GoBack)]
        [InlineData(Exit.ReFlyStart)]
        [InlineData(Exit.DiscardReFly)]
        public void ActivatedAfterTheSave_IsPausedAgainAndFliesNothing(Exit exit)
        {
            Route route = AddNewRoute();
            InstallLoop();
            Route saved = SnapshotAsSaved(route);
            Assert.True(RouteOrchestrator.TryActivate(route, 5050.0));

            Route live = GoBack(exit, saved);

            Assert.Equal(RouteStatus.Paused, live.Status);
            Assert.Equal(-1.0, live.LoopAnchorUT);
            Assert.False(live.CursorSeedPending);
            Assert.Equal(0, RunsFlown(5700.0));
            Assert.Single(logLines, l => l.Contains("back to the loaded save:"));
            Assert.True(LoggedBackToSave("status=Active->Paused"));
        }

        // catches: the Send form. One Send after the save: the way back clears the one-shot arms,
        // so with the running status kept a single ordered run becomes a route that never stops.
        [Theory]
        [InlineData(Exit.Revert)]
        [InlineData(Exit.GoBack)]
        [InlineData(Exit.ReFlyStart)]
        [InlineData(Exit.DiscardReFly)]
        public void SentOnceAfterTheSave_DoesNotBecomeARunningRoute(Exit exit)
        {
            Route route = AddNewRoute();
            InstallLoop();
            Route saved = SnapshotAsSaved(route);
            Assert.True(RouteOrchestrator.TrySendOneCycleNow(route, 5050.0));

            Route live = GoBack(exit, saved);

            Assert.Equal(RouteStatus.Paused, live.Status);
            Assert.False(live.SendOnceArmed || live.PauseAfterCurrentCycle);
            Assert.Equal(0, RunsFlown(5700.0));
        }

        // catches: the mirror. A route activated once and paused after the save stays off, because
        // a kept resume row with no kept pause before it is not trusted.
        [Theory]
        [InlineData(Exit.Revert)]
        [InlineData(Exit.GoBack)]
        [InlineData(Exit.ReFlyStart)]
        [InlineData(Exit.DiscardReFly)]
        public void PausedAfterTheSave_IsRunningAgainFromItsSavedLoopPosition(Exit exit)
        {
            Route route = AddNewRoute();
            InstallLoop();
            Assert.True(RouteOrchestrator.TryActivate(route, 4900.0));
            Route saved = SnapshotAsSaved(route);
            Assert.True(RouteOrchestrator.TryPause(route, 5050.0));

            Route live = GoBack(exit, saved);

            Assert.Equal(RouteStatus.Active, live.Status);
            Assert.Equal(4900.0, live.LoopAnchorUT);
            Assert.False(live.CursorSeedPending);
            // Docks at 5050 and 5350.
            Assert.Equal(2, RunsFlown(5400.0));
        }

        // catches: a lost endpoint kept after the world that lost it is gone.
        [Theory]
        [InlineData(Exit.Revert)]
        [InlineData(Exit.GoBack)]
        [InlineData(Exit.ReFlyStart)]
        [InlineData(Exit.DiscardReFly)]
        public void EndpointLostAfterTheSave_IsRunningAgain(Exit exit)
        {
            Route route = AddNewRoute();
            Assert.True(RouteOrchestrator.TryActivate(route, 4900.0));
            Route saved = SnapshotAsSaved(route);
            route.TransitionTo(RouteStatus.EndpointLost, "test");

            Assert.Equal(RouteStatus.Active, GoBack(exit, saved).Status);
        }

        // catches: the mirror. The endpoint was lost at the save and found again after it.
        [Theory]
        [InlineData(Exit.Revert)]
        [InlineData(Exit.GoBack)]
        [InlineData(Exit.ReFlyStart)]
        [InlineData(Exit.DiscardReFly)]
        public void EndpointLostAtTheSave_IsLostAgainWithItsBaseline(Exit exit)
        {
            Route route = AddNewRoute();
            route.Status = RouteStatus.EndpointLost;
            route.PreMissingStatus = RouteStatus.Paused;
            Route saved = SnapshotAsSaved(route);
            Assert.True(RouteOrchestrator.TryRecoverEndpointLostAfterRescan(route, 5050.0));
            Assert.True(RouteOrchestrator.TryActivate(route, 5060.0));

            Route live = GoBack(exit, saved);

            Assert.Equal(RouteStatus.EndpointLost, live.Status);
            Assert.Equal(RouteStatus.Paused, live.PreMissingStatus);
        }

        // ------------------------------------------------------------------
        // Discard Re-fly: the loaded file holds the abandoned session's routes
        // ------------------------------------------------------------------

        // catches: a route the player had paused before the rewind point coming back running
        // because the session activated it. The kept pause row alone says Paused; the session's
        // copy in the loaded file overruled it.
        [Fact]
        public void PausedBeforeTheRewindPoint_ActivatedInTheReFly_IsPausedAfterTheDiscard()
        {
            Route route = AddNewRoute();
            InstallLoop();
            Assert.True(RouteOrchestrator.TryActivate(route, 4000.0));
            Assert.True(RouteOrchestrator.TryPause(route, 4500.0));
            Route saved = SnapshotAsSaved(route);
            Assert.True(RouteOrchestrator.TryActivate(route, 5200.0));

            Route live = GoBack(Exit.DiscardReFly, saved);

            Assert.Equal(RouteStatus.Paused, live.Status);
            Assert.Equal(4000.0, live.LoopAnchorUT);
            Assert.Equal(0, RunsFlown(5900.0));
        }

        // catches: the runs the session flew after the rewind point counted as flown. Their cargo
        // is not in the world the discard lands in.
        [Fact]
        public void RunsFlownInTheReFly_FlyAgainAfterTheDiscard()
        {
            Route route = AddNewRoute();
            InstallLoop();
            Assert.True(RouteOrchestrator.TryActivate(route, 4900.0));
            Route saved = SnapshotAsSaved(route);
            Assert.Equal(2, RunsFlown(5400.0));                // docks at 5050 and 5350
            Assert.Equal(2, route.CompletedCycles);

            Route live = GoBack(Exit.DiscardReFly, saved);

            Assert.Equal(-1, live.LastObservedLoopCycleIndex);
            Assert.Equal(0, live.CompletedCycles);
            Assert.Equal(2, RunsFlown(5400.0));
        }

        // catches: the session's node used when no copy of the rewind point's routes was taken.
        [Fact]
        public void DiscardWithNoCopy_KeepsTheRowDerivation()
        {
            Route route = AddNewRoute();
            Assert.True(RouteOrchestrator.TryActivate(route, 4000.0));
            Assert.True(RouteOrchestrator.TryPause(route, 4500.0));
            Assert.True(RouteOrchestrator.TryActivate(route, 5200.0));
            ConfigNode file = ParsekNode();
            Assert.Null(RevertInterceptor.SpliceLiveParsekScenarioNode(file, SessionAutosaveNode()));
            DiscardReFlyLoadIntent.Arm(RevertTarget.Launch, "sess-discard", SaveUT);

            LandDiscard(file);

            Assert.Equal(RouteStatus.Paused, Live().Status);
        }

        // catches: the session's floor and event log read instead of the rewind point's. The point
        // was written at 5000 inside a go-back window that ends at 5100 and holds a dispatch at
        // 5060; the session's clock passed the floor, so its own node carries none.
        [Fact]
        public void RewindPointInsideAGoBackWindow_KeepsItsFloorAndItsRows()
        {
            Route route = AddNewRoute();
            RouteEventLog.Add(new RouteEvent
            {
                Type = RouteEventType.RouteDispatched, UT = 5060.0, RouteId = RouteId, RouteCycleId = "cycle-0",
            });
            RouteStore.StateFloorUT = 5100.0;
            ConfigNode rewindPoint = SessionAutosaveNode();
            RouteStore.StateFloorUT = double.NaN;
            RouteEventLog.Add(new RouteEvent
            {
                Type = RouteEventType.RouteDispatched, UT = 5400.0, RouteId = RouteId, RouteCycleId = "cycle-1",
            });

            DiscardReFly(rewindPoint);

            Assert.Equal(5100.0, RouteStore.StateFloorUT);
            Assert.Equal(5060.0, Assert.Single(RouteEventLog.Events).UT);
        }

        // persistent.sfs as the discard writes it (RevertInterceptor.WriteRewindPointGameAsPersistent):
        // the rewind point's file with the session's Parsek node in it and the rewind point's
        // routes beside them.
        private static ConfigNode DiscardedFile(ConfigNode rewindPointNode)
        {
            ConfigNode copy = RouteStore.CopySavedRouteState(rewindPointNode);
            Assert.Null(RevertInterceptor.SpliceLiveParsekScenarioNode(rewindPointNode, SessionAutosaveNode()));
            rewindPointNode.AddNode(copy);
            return rewindPointNode;
        }

        private static bool ColdLoad(ConfigNode file)
        {
            RouteStore.LoadRoutesFrom(file);
            return RouteLoadReconcile.ReconcileColdLoadAfterDiscard(file, SaveUT);
        }

        // catches: the game stopped after a discard and before the next save. The file it cold
        // loads holds the rewind point's world and the abandoned session's routes: a route the
        // session activated kept running, the runs it flew were not flown again, and their rows
        // stayed. The cold load must land where the discard's own load does.
        [Fact]
        public void ColdLoadOfTheDiscardedFile_LandsWhereTheDiscardDoes()
        {
            Route route = AddNewRoute();
            Route off = AddNewRoute("route-off");
            InstallLoop();
            Assert.True(RouteOrchestrator.TryActivate(route, 4750.0));   // docks at 4900, 5200, 5500
            var env = new EligibleEnv();
            for (double ut = 4751.0; ut < SaveUT; ut += 10.0)
                RouteOrchestrator.Tick(ut, env);
            Assert.Equal(1, route.CompletedCycles);
            ConfigNode rewindPoint = SessionAutosaveNode();
            // The Re-Fly session: two more runs, the other route switched on, a route made.
            Assert.True(RouteOrchestrator.TryActivate(off, 5010.0));
            RunsFlown(5600.0);
            Assert.Equal(3, route.CompletedCycles);
            Assert.True(off.CompletedCycles > 0);
            AddNewRoute("route-new").CreatedUT = 5590.0;
            ConfigNode file = DiscardedFile(rewindPoint);

            DiscardReFlyLoadIntent.Arm(RevertTarget.Launch, "sess-discard", SaveUT,
                file.GetNode(RouteStore.SavedRouteStateNodeName));
            LandDiscard(file);
            string landed = SessionAutosaveNode().ToString();
            RouteStore.ResetForTesting();
            Assert.True(ColdLoad(file));

            Assert.Equal(landed, SessionAutosaveNode().ToString());
            Assert.Equal(RouteStatus.Paused, Live("route-off").Status);
            Assert.Equal(1, Live().CompletedCycles);
            Assert.All(RouteEventLog.Events, e => Assert.True(e.UT <= SaveUT));
            // Made after the rewind point, so it waits for its own time; it is not lost.
            Assert.Equal("route-new", Assert.Single(RouteStore.DormantRoutes).Id);
            Assert.Equal(2, RunsFlown(5580.0));
        }

        // The mirror: every other save carries no copy, so its own routes stand, and the next
        // save after the landing writes none.
        [Fact]
        public void ColdLoadOfAnyOtherSave_KeepsItsRoutes()
        {
            Route route = AddNewRoute();
            InstallLoop();
            Assert.True(RouteOrchestrator.TryActivate(route, 4900.0));
            RunsFlown(5400.0);
            ConfigNode save = SessionAutosaveNode();
            Assert.False(save.HasNode(RouteStore.SavedRouteStateNodeName));

            Assert.False(ColdLoad(save));

            Assert.Equal(2, Live().CompletedCycles);
            Assert.Equal(save.ToString(), SessionAutosaveNode().ToString());
        }

        // catches: an earlier discard's copy carried into the file of a later way back, whose
        // world is another.
        [Fact]
        public void Splice_DropsAnEarlierDiscardsRouteCopy()
        {
            ConfigNode live = SessionAutosaveNode();
            live.AddNode(RouteStore.CopySavedRouteState(ParsekNode(AddNewRoute())));
            ConfigNode target = ParsekNode();

            Assert.Null(RevertInterceptor.SpliceLiveParsekScenarioNode(target, live));

            Assert.False(target.HasNode(RouteStore.SavedRouteStateNodeName));
        }

        // catches: a copy outliving its discard. Any other load, a failed dispatch and a save
        // change drop it with the intent.
        [Fact]
        public void ParkedRoutes_AreDroppedWithTheIntent()
        {
            ConfigNode copy = RouteStore.CopySavedRouteState(ParsekNode(AddNewRoute()));
            DiscardReFlyLoadIntent.Arm(RevertTarget.Launch, "sess-1", SaveUT, copy);
            Assert.False(DiscardReFlyLoadIntent.TryConsume(GameScenes.FLIGHT, "test", out _, out ConfigNode stale));
            Assert.Null(stale);

            DiscardReFlyLoadIntent.Arm(RevertTarget.Launch, "sess-2", SaveUT, copy);
            DiscardReFlyLoadIntent.Clear("main-menu");
            DiscardReFlyLoadIntent.Arm(RevertTarget.Launch, "sess-3");
            Assert.True(DiscardReFlyLoadIntent.TryConsume(GameScenes.SPACECENTER, "test", out _, out ConfigNode next));
            Assert.Null(next);

            Assert.Null(RouteStore.CopySavedRouteState(null));
        }

        // Every other in-session load reads its own node, a parked copy or not.
        [Fact]
        public void SavedRouteNode_IsTheLoadsOwnExceptOnDiscardReFly()
        {
            var own = new ConfigNode("own");
            var parked = new ConfigNode("parked");
            foreach (LoadKind kind in (LoadKind[])Enum.GetValues(typeof(LoadKind)))
                Assert.Same(kind == LoadKind.DiscardReFly ? parked : own,
                    RouteLoadReconcile.ResolveSavedRouteNode(kind, own, parked));
            Assert.Null(RouteLoadReconcile.ResolveSavedRouteNode(LoadKind.DiscardReFly, own, null));
        }

        // ------------------------------------------------------------------
        // Edited, trimmed or created after the save
        // ------------------------------------------------------------------

        // catches: the status restored only after the clock comparison, which skips an edited
        // route. Its cursors stay reset, so the seed request must stay too.
        [Theory]
        [InlineData(Exit.Revert)]
        [InlineData(Exit.GoBack)]
        [InlineData(Exit.ReFlyStart)]
        [InlineData(Exit.DiscardReFly)]
        public void ActivatedAndRetimedAfterTheSave_IsPausedAgain(Exit exit)
        {
            Route route = AddNewRoute();
            InstallLoop();
            Route saved = SnapshotAsSaved(route);
            Assert.True(RouteOrchestrator.TryActivate(route, 5050.0));
            route.CadenceMultiplier = 2;
            route.DispatchInterval = 600.0;
            route.TransitDuration -= 50.0;

            Route live = GoBack(exit, saved);

            Assert.Equal(RouteStatus.Paused, live.Status);
            Assert.Equal(2, live.CadenceMultiplier);
            Assert.True(live.CursorSeedPending);
            Assert.Equal(0, RunsFlown(5700.0));
        }

        // catches: a trimmed route given the endpoints of stops it no longer has. The trim is
        // kept; whether the route runs is the save's.
        [Theory]
        [InlineData(Exit.Revert)]
        [InlineData(Exit.GoBack)]
        [InlineData(Exit.ReFlyStart)]
        [InlineData(Exit.DiscardReFly)]
        public void PausedAndTrimmedAfterTheSave_RunsAgainOnItsTrimmedStops(Exit exit)
        {
            Route route = AddNewRoute();
            route.Stops.Add(BuildStop(43u, 1250.0));
            Assert.True(RouteOrchestrator.TryActivate(route, 4900.0));
            Route saved = SnapshotAsSaved(route);
            Assert.True(RouteOrchestrator.TryPause(route, 5050.0));
            route.Stops.RemoveAt(0);

            Route live = GoBack(exit, saved);

            Assert.Equal(RouteStatus.Active, live.Status);
            Assert.Equal(43u, Assert.Single(live.Stops).Endpoint.VesselPersistentId);
        }

        // The save has nothing to say about a route it does not hold: one created after it goes
        // dormant, one created before it keeps what its pause and resume rows give.
        [Theory]
        [InlineData(Exit.Revert)]
        [InlineData(Exit.GoBack)]
        [InlineData(Exit.ReFlyStart)]
        [InlineData(Exit.DiscardReFly)]
        public void RouteTheSaveDoesNotHold_KeepsTheRowDerivation(Exit exit)
        {
            Route held = AddNewRoute();
            Route saved = SnapshotAsSaved(held);
            Route older = AddNewRoute("route-not-held");
            Assert.True(RouteOrchestrator.TryActivate(older, 4000.0));
            Assert.True(RouteOrchestrator.TryPause(older, 4100.0));
            Assert.True(RouteOrchestrator.TryActivate(older, 5050.0));
            Route newer = AddNewRoute("route-created-later");
            newer.CreatedUT = 5060.0;

            GoBack(exit, saved);

            Assert.Equal(RouteStatus.Paused, Live("route-not-held").Status);
            Assert.DoesNotContain(RouteStore.CommittedRoutes, r => r.Id == "route-created-later");
            Assert.Contains(RouteStore.DormantRoutes, r => r.Id == "route-created-later");
        }

        // ------------------------------------------------------------------
        // Armed or under way at the save
        // ------------------------------------------------------------------

        // catches: "Active, not armed" from an armed save, a route that never stops.
        [Theory]
        [InlineData(Exit.Revert)]
        [InlineData(Exit.GoBack)]
        [InlineData(Exit.ReFlyStart)]
        [InlineData(Exit.DiscardReFly)]
        public void SendArmedAtTheSave_FliesItsOneRunAgain(Exit exit)
        {
            Route route = AddNewRoute();
            InstallLoop();
            Assert.True(RouteOrchestrator.TrySendOneCycleNow(route, 4950.0));
            Route saved = SnapshotAsSaved(route);
            Assert.Equal(1, RunsFlown(5500.0));                // the abandoned future
            Assert.Equal(RouteStatus.Paused, route.Status);

            Route live = GoBack(exit, saved);

            Assert.Equal(RouteStatus.Active, live.Status);
            Assert.True(live.SendOnceArmed && live.PauseAfterCurrentCycle);
            Assert.Equal(1, RunsFlown(6500.0));
            Assert.Equal(RouteStatus.Paused, live.Status);
        }

        // catches: a run half delivered at the save that cannot finish (its route left Paused or
        // unarmed), and the abandoned run's cargo reservation holding other routes off the depot.
        [Theory]
        [InlineData(Exit.Revert)]
        [InlineData(Exit.GoBack)]
        [InlineData(Exit.ReFlyStart)]
        [InlineData(Exit.DiscardReFly)]
        public void SendRunUnderWayAtTheSave_IsUnderWayAgain(Exit exit)
        {
            Route route = AddNewRoute();
            route.Stops.Add(BuildStop(43u, 1250.0));
            Assert.True(RouteOrchestrator.TrySendOneCycleNow(route, 4800.0));
            route.LastObservedLoopCycleIndex = -1;
            route.Stops[0].LastFiredCycleIndex = 0;
            Route saved = SnapshotAsSaved(route);
            route.Stops[1].LastFiredCycleIndex = 0;            // finished after the save
            route.LastObservedLoopCycleIndex = 0;
            route.CompletedCycles = 1;
            route.SendOnceArmed = false;
            route.PauseAfterCurrentCycle = false;
            route.Status = RouteStatus.Paused;
            RouteStore.ReserveCargo(route.Id, 77u, "LiquidFuel", 50.0);

            Route live = GoBack(exit, saved);

            Assert.Equal(RouteStatus.Active, live.Status);
            Assert.True(live.SendOnceArmed && live.PauseAfterCurrentCycle);
            Assert.True(RouteOrchestrator.IsRunUnderWay(live));
            Assert.Equal(0, live.CompletedCycles);
            Assert.False(RouteStore.HasEscrow(live.Id));
        }

        // The self-timer path (a route with no backing mission): a run in transit at the save and
        // delivered after it is in transit again, with the arrival it had.
        [Theory]
        [InlineData(Exit.Revert)]
        [InlineData(Exit.GoBack)]
        [InlineData(Exit.ReFlyStart)]
        [InlineData(Exit.DiscardReFly)]
        public void SelfTimerRunInTransitAtTheSave_StillArrives(Exit exit)
        {
            Route route = AddNewRoute();
            route.BackingMissionTreeId = null;
            route.Status = RouteStatus.InTransit;
            route.CurrentCycleStartUT = 4900.0;
            route.PendingDeliveryUT = 5200.0;
            route.PendingStopIndex = 0;
            Route saved = SnapshotAsSaved(route);
            route.PendingDeliveryUT = null;
            route.PendingStopIndex = -1;
            route.Status = RouteStatus.Active;

            Route live = GoBack(exit, saved);

            Assert.Equal(RouteStatus.InTransit, live.Status);
            Assert.Equal(4900.0, live.CurrentCycleStartUT);
            Assert.Equal(5200.0, live.PendingDeliveryUT);
            Assert.Equal(0, live.PendingStopIndex);
        }

        // ------------------------------------------------------------------
        // Source problems, linked routes
        // ------------------------------------------------------------------

        // catches: a route whose flight is missing now put back to running by the save. The
        // recordings are not the save's; the save's answer is what the route recovers to.
        [Theory]
        [InlineData(Exit.Revert)]
        [InlineData(Exit.GoBack)]
        [InlineData(Exit.ReFlyStart)]
        [InlineData(Exit.DiscardReFly)]
        public void FlightMissingNow_KeepsTheProblemAndRecoversToTheSavedStatus(Exit exit)
        {
            Route route = AddNewRoute();
            Route saved = SnapshotAsSaved(route);
            Assert.True(RouteOrchestrator.TryActivate(route, 5050.0));
            route.Status = RouteStatus.MissingSourceRecording;
            route.PreMissingStatus = RouteStatus.Active;

            Route live = GoBack(exit, saved);

            Assert.Equal(RouteStatus.MissingSourceRecording, live.Status);
            Assert.Equal(RouteStatus.Paused, live.PreMissingStatus);
        }

        // catches: the mirror. The flight was missing at the save and is there now.
        [Theory]
        [InlineData(Exit.Revert)]
        [InlineData(Exit.GoBack)]
        [InlineData(Exit.ReFlyStart)]
        [InlineData(Exit.DiscardReFly)]
        public void FlightMissingAtTheSave_GetsTheStatusItWouldHaveRecoveredTo(Exit exit)
        {
            Route route = AddNewRoute();
            route.Status = RouteStatus.MissingSourceRecording;
            route.PreMissingStatus = RouteStatus.Paused;
            Route saved = SnapshotAsSaved(route);
            route.Status = RouteStatus.Paused;
            route.PreMissingStatus = RouteStatus.Active;
            Assert.True(RouteOrchestrator.TryActivate(route, 5050.0));

            Route live = GoBack(exit, saved);

            Assert.Equal(RouteStatus.Paused, live.Status);
            Assert.Equal(RouteStatus.Active, live.PreMissingStatus);
        }

        // catches: every run missed while the flight was missing at the save flown at once. The
        // route recovered after the save, where the recovery asked for the seed; its cursors go
        // back to where they stood when it broke.
        [Theory]
        [InlineData(Exit.Revert)]
        [InlineData(Exit.GoBack)]
        [InlineData(Exit.ReFlyStart)]
        [InlineData(Exit.DiscardReFly)]
        public void FlightMissingAtTheSave_OwesNoRunMissedWhileItWasMissing(Exit exit)
        {
            Route route = AddNewRoute();
            InstallLoop();
            Assert.True(RouteOrchestrator.TryActivate(route, 1900.0));
            route.LastObservedLoopCycleIndex = 0;              // broke after its first run
            route.Status = RouteStatus.MissingSourceRecording;
            route.PreMissingStatus = RouteStatus.Active;
            Route saved = SnapshotAsSaved(route);
            route.Status = RouteStatus.Active;

            Route live = GoBack(exit, saved);

            Assert.Equal(RouteStatus.Active, live.Status);
            Assert.True(live.CursorSeedPending);
            // The dock that last passed before the save, then the ones at 5050 and 5350.
            Assert.Equal(3, RunsFlown(5400.0));
        }

        // catches: one half of a linked pair taking the other's state, or the pair losing its link.
        [Theory]
        [InlineData(Exit.Revert)]
        [InlineData(Exit.GoBack)]
        [InlineData(Exit.ReFlyStart)]
        [InlineData(Exit.DiscardReFly)]
        public void LinkedPair_EachHalfTakesItsOwnSavedState(Exit exit)
        {
            Route a = AddNewRoute();
            Route b = AddNewRoute("route-partner");
            a.LinkedRouteId = b.Id;
            b.LinkedRouteId = a.Id;
            Assert.True(RouteOrchestrator.TryActivate(a, 4900.0));
            a.CompletedCycles = 2;
            b.LastConsumedPartnerCycle = 2;
            Route savedA = SnapshotAsSaved(a);
            Route savedB = SnapshotAsSaved(b);
            Assert.True(RouteOrchestrator.TryPause(a, 5050.0));
            Assert.True(RouteOrchestrator.TryActivate(b, 5060.0));
            b.LastConsumedPartnerCycle = 5;

            GoBack(exit, savedA, savedB);

            Assert.Equal(RouteStatus.Active, Live().Status);
            Assert.Equal(RouteStatus.Paused, Live("route-partner").Status);
            Assert.Equal(2, Live().CompletedCycles);
            Assert.Equal(2, Live("route-partner").LastConsumedPartnerCycle);
            Assert.Equal("route-partner", Live().LinkedRouteId);
        }

        // ------------------------------------------------------------------
        // A kept pause / resume row newer than the save
        // ------------------------------------------------------------------

        // A save written inside an earlier go-back's window: its clock is 5000, the route rows up
        // to the floor 5100 are kept.
        private static void GoBackToWindowSave(Route saved, IReadOnlyList<RouteEvent> savedEvents)
        {
            RouteLoadReconcile.ReconcileAtGoBackRewind(SaveUT, new[] { saved }, 5100.0, SaveUT, savedEvents);
        }

        // catches: the save overruling a kept pause it does not know about.
        [Fact]
        public void KeptPauseNewerThanTheSave_Wins()
        {
            Route route = AddNewRoute();
            Assert.True(RouteOrchestrator.TryActivate(route, 4900.0));
            Route saved = SnapshotAsSaved(route);
            Assert.True(RouteOrchestrator.TryPause(route, 5050.0));

            GoBackToWindowSave(saved, new List<RouteEvent>());

            Assert.Equal(RouteStatus.Paused, Live().Status);
        }

        // catches: a kept resume put on the save's older anchor, which owes every run since the
        // recorded flight. Its press restarted the loop clock.
        [Fact]
        public void KeptResumeNewerThanTheSave_RunsFromItsPressWithNoBacklog()
        {
            Route route = AddNewRoute();
            InstallLoop();
            Route saved = SnapshotAsSaved(route);
            Assert.True(RouteOrchestrator.TryActivate(route, 5050.0));

            GoBackToWindowSave(saved, new List<RouteEvent>());

            Assert.Equal(RouteStatus.Active, Live().Status);
            Assert.Equal(5050.0, Live().LoopAnchorUT);
            Assert.False(Live().CursorSeedPending);
            // Docks at 5200.
            Assert.Equal(1, RunsFlown(5250.0));
        }

        // catches: a row the save holds read as newer because its UT is past the save's clock. The
        // save was written after the row, so the status it carries is the later answer.
        [Fact]
        public void KeptPauseTheSaveHolds_DoesNotOverruleTheSave()
        {
            Route route = AddNewRoute();
            Assert.True(RouteOrchestrator.TryActivate(route, 4900.0));
            Assert.True(RouteOrchestrator.TryPause(route, 5050.0));
            route.Status = RouteStatus.Active;
            Route saved = SnapshotAsSaved(route);
            List<RouteEvent> savedEvents = RouteEventLog.Events.ToList();

            GoBackToWindowSave(saved, savedEvents);

            Assert.Equal(RouteStatus.Active, Live().Status);
        }

        // catches: a pause that ended an armed run overruling the save. The player pressed Send
        // before the save; the run flew after it and is not in the loaded world, so it is owed.
        [Fact]
        public void KeptPauseOfAFinishedSend_DoesNotOverruleTheSave()
        {
            Route route = AddNewRoute();
            Assert.True(RouteOrchestrator.TrySendOneCycleNow(route, 4950.0));
            Route saved = SnapshotAsSaved(route);
            RouteEventLog.Add(new RouteEvent
            {
                Type = RouteEventType.RoutePaused, UT = 5050.0, RouteId = RouteId,
                RouteEndpointReason = RouteOrchestrator.DeliveredThenPausedReason,
            });

            GoBackToWindowSave(saved, new List<RouteEvent>());

            Assert.Equal(RouteStatus.Active, Live().Status);
            Assert.True(Live().SendOnceArmed && Live().PauseAfterCurrentCycle);
        }

        [Fact]
        public void NewerRowSelection_TakesTheLatestPlayerPressOnly()
        {
            RouteEvent Row(RouteEventType type, double ut, string reason) => new RouteEvent
            {
                Type = type, UT = ut, RouteId = RouteId, RouteEndpointReason = reason,
            };
            var rows = new List<RouteEvent>
            {
                Row(RouteEventType.RoutePaused, 5000.0, "player-pause"),      // at the save's clock
                Row(RouteEventType.RouteResumed, 5040.0, "player-activate"),
                Row(RouteEventType.RoutePaused, 5020.0, "player-pause"),
                Row(RouteEventType.RoutePaused, 5080.0, "AutoPause:SourceChanged"),
                Row(RouteEventType.RoutePaused, 5081.0, "delivered-then-paused"),
                Row(RouteEventType.RoutePaused, 5082.0, "delivered-partial-then-paused"),
                Row(RouteEventType.RoutePaused, 5083.0, "delivered-replay-then-paused"),
                Row(RouteEventType.RoutePaused, 5084.0, "blocked-then-paused"),
                Row(RouteEventType.RouteResumed, 5085.0, "endpoint-rescan"),
                Row(RouteEventType.RouteDispatched, 5090.0, null),
            };

            Dictionary<string, RouteEvent> newest =
                RouteLoadReconcile.SelectPlayerStateRowsNewerThanTheSave(rows, SaveUT, 5100.0, null);

            Assert.Equal(5040.0, Assert.Single(newest).Value.UT);
            Assert.Empty(RouteLoadReconcile.SelectPlayerStateRowsNewerThanTheSave(rows, SaveUT, SaveUT, null));
            Assert.Empty(RouteLoadReconcile.SelectPlayerStateRowsNewerThanTheSave(rows, double.NaN, 5100.0, null));
        }

        // ------------------------------------------------------------------
        // Endpoint vessels
        // ------------------------------------------------------------------

        private static void TakeOver(Route route, RouteEndpoint recorded)
        {
            int rebound = RouteEndpointTransfer.ApplyTransfers(
                RouteEndpointTransfer.FindOwners(new List<Route> { route }, recorded), recorded,
                resolvedPid: 77u,
                resolvedLaunchGuid: "33333333333333333333333333333333",
                resolvedName: "Nearby craft",
                resolvedRootPartFlightId: 987654u,
                step: RouteEndpointResolver.EndpointResolutionStep.SurfaceProximity,
                distanceMeters: 40.0, distanceKnown: true, ut: 5050.0);
            Assert.Equal(1, rebound);
        }

        // catches: the stop still naming the substitute (pid 77) after going back to before the
        // recorded depot (pid 42) was lost; both stand there again and the root part step would
        // keep picking the substitute.
        [Theory]
        [InlineData(Exit.Revert)]
        [InlineData(Exit.GoBack)]
        [InlineData(Exit.ReFlyStart)]
        [InlineData(Exit.DiscardReFly)]
        public void DestinationTakenOverAfterTheSave_IsTheRecordedDepotAgain(Exit exit)
        {
            Route route = AddNewRoute();
            Route saved = SnapshotAsSaved(route);
            TakeOver(route, route.Stops[0].Endpoint);

            RouteEndpoint live = GoBack(exit, saved).Stops[0].Endpoint;

            Assert.True(RouteEndpointTransfer.SameEndpoint(saved.Stops[0].Endpoint, live));
            Assert.Equal(42u, live.VesselPersistentId);
            Assert.Equal(42000u, live.RootPartUId);
            Assert.True(LoggedBackToSave("stop0Vessel=pid:77/"));
        }

        [Theory]
        [InlineData(Exit.Revert)]
        [InlineData(Exit.GoBack)]
        [InlineData(Exit.ReFlyStart)]
        [InlineData(Exit.DiscardReFly)]
        public void OriginTakenOverAfterTheSave_IsTheRecordedDepotAgain_AdoptedPartsStay(Exit exit)
        {
            Route route = AddNewRoute();
            route.IsKscOrigin = false;
            route.Origin = BuildStop(44u, 0.0).Endpoint;
            Route saved = SnapshotAsSaved(route);
            TakeOver(route, route.Origin);
            route.AdoptedEndpointParts = new List<RouteEndpointAdoptedParts>
            {
                new RouteEndpointAdoptedParts { EndpointRootPartUId = 44000u, PartFlightIds = { 5u } },
            };

            Route live = GoBack(exit, saved);

            Assert.Equal(44u, live.Origin.VesselPersistentId);
            Assert.Equal(44000u, live.Origin.RootPartUId);
            Assert.True(string.IsNullOrEmpty(live.Origin.LaunchGuid));
            Assert.Single(live.AdoptedEndpointParts);
        }

        // catches: the mirror. A takeover made before the save is the save's own answer.
        [Theory]
        [InlineData(Exit.Revert)]
        [InlineData(Exit.GoBack)]
        [InlineData(Exit.ReFlyStart)]
        [InlineData(Exit.DiscardReFly)]
        public void TakenOverBeforeTheSave_StaysTakenOver_AndNothingIsLogged(Exit exit)
        {
            Route route = AddNewRoute();
            TakeOver(route, route.Stops[0].Endpoint);
            Route saved = SnapshotAsSaved(route);

            Assert.Equal(77u, GoBack(exit, saved).Stops[0].Endpoint.VesselPersistentId);
            Assert.DoesNotContain(logLines, l => l.Contains("back to the loaded save:"));
        }

        // catches: a trimmed route whose start is now another depot given the old origin's vessel.
        [Theory]
        [InlineData(Exit.Revert)]
        [InlineData(Exit.GoBack)]
        [InlineData(Exit.ReFlyStart)]
        [InlineData(Exit.DiscardReFly)]
        public void OriginMovedByATrimAfterTheSave_KeepsItsOwnVessel(Exit exit)
        {
            Route route = AddNewRoute();
            route.IsKscOrigin = false;
            route.Origin = BuildStop(44u, 0.0).Endpoint;
            Route saved = SnapshotAsSaved(route);
            route.Origin = BuildStop(45u, 0.0).Endpoint;
            route.StartKind = (RouteStartKind)1;
            route.StartWindowId = "window-1";

            Assert.Equal(45u, GoBack(exit, saved).Origin.VesselPersistentId);
        }
    }
}
