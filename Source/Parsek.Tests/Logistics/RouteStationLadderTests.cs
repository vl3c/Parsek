using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Parsek;
using Parsek.Logistics;
using Xunit;

namespace Parsek.Tests.Logistics
{
    /// <summary>
    /// The route side of the station ladder (docs/dev/plans/plan-route-destination-lock.md 4.6
    /// item 4, step 2b part 2): the route's chain base and announced launch, how a tick records
    /// them, how every reset forgets them, their codec keys, the direct dock instant, and the
    /// warp catch-up over a ladder unit. Synthetic stations: the start station S on a
    /// 2000 s orbit, the destination D on 2003 s with a 10 s tolerance (the destination drifts
    /// 3 s per S lap, so the chain flies rung 1 for a few laps and rung 4 after), spacing 300 s,
    /// floor 1000, a span [0, 300] docking at 150. The loop-unit resolver builds the unit the
    /// way the builder does on every call: the base from the route
    /// (<see cref="RouteBackingMission.CopyLadderChain"/>), the pins from the session's
    /// commitment or else the route's announced launch.
    /// </summary>
    [Collection("Sequential")]
    public class RouteStationLadderTests : IDisposable
    {
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        private readonly List<string> logLines = new List<string>();

        private const double TS = 2000.0;
        private const double TD = 2003.0;
        private const double Spacing = 300.0;
        private const double Floor = 1000.0;
        private const double DockOffset = 150.0;

        private double biasS;
        private double biasD;
        private int builds;

        public RouteStationLadderTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            MissionPeriodicity.SuppressLogging = true;
            GhostPlaybackLogic.ResetForTesting();
            RouteStore.ResetForTesting();
            StationLaunchCommitment.ResetForTesting();
            RouteOrchestrator.FreezeCatchUpClockForTesting();
            Ledger.ResetForTesting();
            RouteOrchestrator.LoopUnitResolverForTesting = null;
            RouteOrchestrator.DeliveryApplierForTesting = null;
            RouteOrchestrator.OriginDebitApplierForTesting = null;
            RouteOrchestrator.DeliveryRowEmitterForTesting = null;
        }

        public void Dispose()
        {
            RouteOrchestrator.LoopUnitResolverForTesting = null;
            RouteOrchestrator.DeliveryApplierForTesting = null;
            RouteOrchestrator.OriginDebitApplierForTesting = null;
            RouteOrchestrator.DeliveryRowEmitterForTesting = null;
            RouteStore.ResetForTesting();
            StationLaunchCommitment.ResetForTesting();
            Ledger.ResetForTesting();
            GhostPlaybackLogic.ResetForTesting();
            MissionPeriodicity.SuppressLogging = false;
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        // ==================================================================
        // Fixture
        // ==================================================================

        private static PhaseConstraint Station(StationRole role, double period, double bias, double tol, uint pid)
        {
            return new PhaseConstraint
            {
                Kind = ConstraintKind.VesselOrbital, BodyName = "Kerbin",
                PeriodSeconds = period, PhaseOffsetSeconds = 100.0, AnchorVesselPid = pid,
                StationLocked = true, LivePhaseBiasSeconds = bias, StationToleranceSeconds = tol,
                Role = role,
            };
        }

        // The unit the builder would make for the route at ut: the ladder schedule over the
        // route's base and pins, the phase anchor at its first launch, the cadence its spacing.
        private GhostPlaybackLogic.LoopUnit BuildUnit(Route route, double ut)
        {
            builds++;
            var mission = new Mission("m-" + route.Id, "tree-1", route.Name);
            RouteBackingMission.CopyLadderChain(route, mission, ut);
            Assert.False(mission.RouteLadderBaseDeferred, "the synthetic ticks always carry a usable UT");
            IReadOnlyList<StationCommittedLaunch> pins = StationLaunchCommitment.For(mission.Id, route.DispatchInterval);
            if (pins == null && mission.RouteLadderNextSet)
                pins = new[] { mission.RouteLadderNext };
            var constraints = new List<PhaseConstraint>
            {
                Station(StationRole.Destination, TD, biasD, 10.0, 200u),
                Station(StationRole.Origin, TS, biasS, 5.0, 100u),
            };
            Assert.True(MissionPeriodicity.TryBuildRelaunchSchedule(
                constraints, Support.Supported, 0.0, Floor, null, out MissionRelaunchSchedule s,
                route.DispatchInterval, committedLaunches: pins, ladderBase: mission.RouteLadderBase, ladderTag: mission.Id,
                ladderBuildUT: mission.RouteLadderBuildUT));
            Assert.True(s.IsStationLadder);
            StationLaunchCommitment.Publish(mission.Id, route.DispatchInterval, s.ResolvedStationLaunches);
            double cadence = Math.Max(300.0, s.MinIntervalSeconds);
            return new GhostPlaybackLogic.LoopUnit(
                ownerIndex: 0, memberIndices: new[] { 0 }, spanStartUT: 0.0, spanEndUT: 300.0,
                cadenceSeconds: cadence, phaseAnchorUT: s.FirstLaunchUT,
                overlapCadenceSeconds: cadence, memberWindows: null, relaunchSchedule: s);
        }

        private void InstallLadderResolver()
        {
            RouteOrchestrator.LoopUnitResolverForTesting = (r, ut) => BuildUnit(r, ut);
        }

        private static Route LadderRoute(long cursor = -1, string id = "route-ladder")
        {
            return new Route
            {
                Id = id,
                Name = id,
                Status = RouteStatus.Active,
                IsKscOrigin = true,
                BackingMissionTreeId = "tree-1",
                RecordedDockUT = DockOffset,
                DockMemberRecordingId = "rec-dock",
                LoopAnchorUT = Floor,
                LastObservedLoopCycleIndex = cursor,
                DispatchInterval = Spacing,
                TransitDuration = Spacing,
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

        private sealed class OpenEnv : IRouteRuntimeEnvironment
        {
            public bool TryResolveEndpoint(RouteEndpoint endpoint, out string reason) { reason = string.Empty; return true; }
            public bool TryResolveEndpointVessel(RouteEndpoint endpoint, out Vessel vessel, out string reason) { vessel = null; reason = string.Empty; return true; }
            public bool OriginHasCargo(Route route, out string lackingResource, out double shortfall) { lackingResource = string.Empty; shortfall = 0.0; return true; }
            public bool DestinationHasCapacity(Route route, out string fullResource) { fullResource = string.Empty; return true; }
            public bool RouteHasValidSourcesInErs(Route route) => true;
        }

        private static void InstallFakeDelivery()
        {
            RouteOrchestrator.DeliveryApplierForTesting = (route, currentUT, e) =>
            {
                RouteEventLog.Add(new RouteEvent
                {
                    Type = RouteEventType.RouteCargoDelivered,
                    UT = currentUT,
                    RouteId = route.Id,
                    RouteCycleId = "cycle-" + (route.CompletedCycles + route.SkippedCycles).ToString(IC),
                    RouteStopIndex = 0,
                    Sequence = 0,
                });
                route.CompletedCycles += 1;
                route.TransitionTo(RouteStatus.Active, "delivered-loop-fake");
            };
            RouteOrchestrator.OriginDebitApplierForTesting = (route, ut, e, due) => new RouteOrchestrator.OriginDebitOutcome
            {
                ActualDebited = new Dictionary<string, double>(StringComparer.Ordinal) { { "LiquidFuel", 100.0 } },
                OriginVesselPid = 0u,
            };
        }

        private static double[] DeliveredRunUTs(string routeId = "route-ladder") =>
            RouteEventLog.Events.Where(e => e != null && e.Type == RouteEventType.RouteCargoDelivered && e.RouteId == routeId)
                .Select(e => e.RunUT).ToArray();

        private static Route Live(string id = "route-ladder") => RouteStore.CommittedRoutes.Single(r => r.Id == id);

        private static Route RoundTrip(Route route)
        {
            var node = new ConfigNode("ROUTE");
            RouteCodec.SerializeInto(route, node);
            return RouteCodec.DeserializeFrom(node);
        }

        // The dock instants of a fresh chain's cycles 0..count-1 (no stored base, no pins).
        private double[] FreshChainDocks(int count, out byte[] rungs)
        {
            StationLaunchCommitment.ResetForTesting();
            GhostPlaybackLogic.LoopUnit unit = BuildUnit(LadderRoute(), Floor);
            StationLaunchCommitment.ResetForTesting();
            var docks = new double[count];
            rungs = new byte[count];
            for (int c = 0; c < count; c++)
            {
                Assert.True(unit.RelaunchSchedule.TryGetLadderLaunch(c, out LadderLaunch l));
                docks[c] = l.LaunchUT + DockOffset;
                rungs[c] = l.Rung;
            }
            return docks;
        }

        // ==================================================================
        // Warp catch-up over the ladder
        // ==================================================================

        // catches (lock plan 4.6 item 1, todo ROUTES-FINISH-1-0-6 C3): a warp over many ladder
        // launches owing a run twice, skipping one, or flying them out of order; or a chain
        // that a tick-by-tick rebuild from the recorded base resolves differently from one
        // long tick. Fifteen runs, rung 1 and rung 4 among them: one tick to 31000 and 25 s
        // ticks deliver the same runs at the fresh chain's dock instants, each once.
        [Fact]
        public void WarpOverManyLadderLaunches_EachRunOnceInOrder_BigTickEqualsSmallTicks()
        {
            const double End = 31000.0;
            double[] docks = FreshChainDocks(20, out byte[] rungs);
            double[] expected = docks.Where(d => d <= End).ToArray();
            Assert.True(expected.Length >= 12, "runs owed: " + expected.Length);
            byte[] owedRungs = rungs.Take(expected.Length).ToArray();
            Assert.Contains((byte)1, owedRungs);
            Assert.Contains((byte)4, owedRungs);

            double[] Run(bool oneBigTick)
            {
                RouteStore.ResetForTesting();
                RouteEventLog.ResetForTesting();
                StationLaunchCommitment.ResetForTesting();
                RouteOrchestrator.FreezeCatchUpClockForTesting();
                RouteStore.AddRoute(LadderRoute());
                InstallLadderResolver();
                InstallFakeDelivery();
                var env = new OpenEnv();
                if (oneBigTick)
                    RouteOrchestrator.Tick(End, env);
                else
                    for (double ut = Floor + 1.0; ut <= End; ut += 25.0)
                        RouteOrchestrator.Tick(ut, env);
                Route r = Live();
                Assert.Equal(expected.Length, r.CompletedCycles);
                Assert.Equal(0, r.SkippedCycles);
                Assert.Equal((long)expected.Length - 1, r.LastObservedLoopCycleIndex);
                Assert.True(r.HasLadderBase);
                return DeliveredRunUTs();
            }

            double[] big = Run(true);
            double[] small = Run(false);
            Assert.Equal(expected.Length, big.Length);
            for (int i = 0; i < expected.Length; i++)
            {
                Assert.True(Math.Abs(expected[i] - big[i]) <= 2e-3, "big run " + i + ": " + big[i] + " vs " + expected[i]);
                Assert.True(Math.Abs(expected[i] - small[i]) <= 2e-3, "small run " + i + ": " + small[i] + " vs " + expected[i]);
            }
        }

        // catches: a route before its first ladder launch recording a base, or losing the launch it
        // announced across a load, or stalling / flying a run twice across a save and load
        // there. Fresh route: a tick before the first launch stores that launch alone. A 1.0.5 route
        // (cursor 5, no stamp): the tick stores the virtual base it was built from; across a
        // codec round trip the next ladder runs (cycles 6, 7, ...) each fly once and nothing
        // runs for a cycle the cursors consumed.
        [Fact]
        public void BeforeTheFirstLaunch_FreshStoresTheAnnouncedLaunch_VirtualBaseSurvivesALoad()
        {
            var env = new OpenEnv();
            InstallLadderResolver();
            InstallFakeDelivery();

            RouteStore.AddRoute(LadderRoute());
            RouteOrchestrator.Tick(1500.0, env);
            Assert.False(Live().HasLadderBase);
            Assert.True(Live().HasLadderNext);
            // The first run was announced for later than the floor gives now (its reading moved, and
            // it was derived again): a load keeps it and does not start over from the floor.
            Route fresh = RoundTrip(Live());
            double announced = 12.0 * TD - biasD; // a launch on Station B's grid
            Assert.True(announced > fresh.LadderNextUT);
            fresh.LadderNextUT = announced;
            fresh.LadderNextRung = 4;
            StationLaunchCommitment.ResetForTesting();
            Assert.True(BuildUnit(fresh, 1501.0).RelaunchSchedule.TryGetLadderLaunch(0, out LadderLaunch kept));
            Assert.Equal(announced, kept.LaunchUT, 6);
            Assert.Equal(LadderLaunchSource.Commitment, kept.Source);
            StationLaunchCommitment.ResetForTesting();
            RouteStore.ResetForTesting();

            RouteStore.AddRoute(LadderRoute(cursor: 5));
            RouteOrchestrator.Tick(1500.0, env);
            Route r = Live();
            Assert.True(r.HasLadderBase);
            Assert.Equal(5L, r.LadderBaseCycle);
            Assert.Equal((byte)0, r.LadderBaseRung);
            Assert.Equal(1500.0, r.LadderBaseUT);
            Assert.Equal(6L, r.LadderNextCycle);
            Assert.Empty(DeliveredRunUTs());

            // A save and a cold load: the route's keys, no session commitment.
            Route loaded = RoundTrip(r);
            Assert.Equal(5L, loaded.LadderBaseCycle);
            Assert.Equal((byte)0, loaded.LadderBaseRung);
            Assert.Equal(1500.0, loaded.LadderBaseUT);
            Assert.Equal(r.LadderNextUT, loaded.LadderNextUT);
            double firstLaunch = loaded.LadderNextUT;
            RouteStore.ResetForTesting();
            StationLaunchCommitment.ResetForTesting();
            RouteStore.AddRoute(loaded);

            RouteOrchestrator.Tick(firstLaunch + DockOffset + 1.0, env);
            Assert.Equal(new[] { firstLaunch + DockOffset }, DeliveredRunUTs());
            Assert.Equal(6L, Live().LastObservedLoopCycleIndex);
            RouteOrchestrator.Tick(firstLaunch + DockOffset + 2.0, env);
            Assert.Single(DeliveredRunUTs());

            RouteOrchestrator.Tick(firstLaunch + 3.0 * TS + 1000.0, env);
            double[] runs = DeliveredRunUTs();
            Assert.True(runs.Length >= 3);
            for (int i = 1; i < runs.Length; i++)
                Assert.True(runs[i] > runs[i - 1] + Spacing - 1e-6);
            Assert.Equal(5L + runs.Length, Live().LastObservedLoopCycleIndex);
        }

        // catches: the run in flight at the switch (its old-clock launch passed, its dock not
        // yet) dropped or delivered twice. Cursor 5 on a stamped 300 s clock from 0: cycle 6
        // launched at 1800 and docks at 1950. Its base is real, its run flies once at 1950,
        // and the next run is the ladder's.
        [Fact]
        public void StampedRunInFlight_OwesItsRunOnce()
        {
            var env = new OpenEnv();
            InstallLadderResolver();
            InstallFakeDelivery();
            Route route = LadderRoute(cursor: 5);
            route.BackingCadenceSeconds = 300.0;
            route.BackingPhaseAnchorUT = 0.0;
            RouteStore.AddRoute(route);

            RouteOrchestrator.Tick(1900.0, env);
            Route r = Live();
            Assert.Equal(6L, r.LadderBaseCycle);
            Assert.Equal(1800.0, r.LadderBaseUT);
            Assert.Equal((byte)1, r.LadderBaseRung);
            Assert.False(r.HasBackingClock);
            Assert.Empty(DeliveredRunUTs());
            Assert.Contains(logLines, l => l.Contains("[Route]") && l.Contains("Route ladder base: route ")
                && l.Contains("derived source=StampedRunInFlight") && l.Contains("consumed=5 stamped=yes"));

            RouteOrchestrator.Tick(1960.0, env);
            Assert.Equal(new[] { 1950.0 }, DeliveredRunUTs());
            RouteOrchestrator.Tick(1970.0, env);
            Assert.Single(DeliveredRunUTs());
            Assert.Equal(6L, Live().LastObservedLoopCycleIndex);

            double next = Live().LadderNextUT;
            Assert.Equal(7L, Live().LadderNextCycle);
            Assert.True(next >= 1800.0 + Spacing);
            RouteOrchestrator.Tick(next + DockOffset + 1.0, env);
            Assert.Equal(new[] { 1950.0, next + DockOffset }, DeliveredRunUTs());
        }

        private sealed class DepotEnv : IRouteRuntimeEnvironment
        {
            internal bool Dry;

            public bool TryResolveEndpoint(RouteEndpoint endpoint, out string reason)
            {
                reason = string.Empty;
                return true;
            }

            public bool TryResolveEndpointVessel(RouteEndpoint endpoint, out Vessel vessel, out string reason)
            {
                vessel = null;
                return TryResolveEndpoint(endpoint, out reason);
            }

            public bool OriginHasCargo(Route route, out string lackingResource, out double shortfall)
            {
                lackingResource = Dry ? "LiquidFuel" : string.Empty;
                shortfall = Dry ? 100.0 : 0.0;
                return !Dry;
            }

            public bool DestinationHasCapacity(Route route, out string fullResource)
            {
                fullResource = string.Empty;
                return true;
            }

            public bool RouteHasValidSourcesInErs(Route route) => true;
        }

        // catches: the first launch of a ladder that goes on at a later number (the station came back to its
        // orbit) never checked, so its ship leaves a dry depot and delivers.
        [Theory]
        [InlineData(-1L)]
        [InlineData(5L)]
        public void TheFirstLaunchOfALadderIsCheckedWhateverItsNumber(long cursor)
        {
            var env = new DepotEnv { Dry = true };
            InstallLadderResolver();
            InstallFakeDelivery();
            Route route = LadderRoute(cursor: cursor);
            route.LaunchesCheckedUT = 1500.0;
            RouteStore.AddRoute(route);
            RouteOrchestrator.Tick(1500.0, env);
            double launch = Live().LadderNextUT;
            for (double ut = 1501.0; ut <= launch + 5.0; ut += 1.0)
                RouteOrchestrator.Tick(ut, env);
            env.Dry = false;
            RouteOrchestrator.Tick(launch + DockOffset + 1.0, env);
            Assert.Empty(DeliveredRunUTs());
        }

        // catches: a run that left early (a flight between planets waits for its pad and turns the wait
        // into an earlier launch) taken for one still to come until its step's own time, so its run was
        // never owed once the route's unit became a ladder. Cycle 5 of this clock steps at 16000 and
        // leaves at 15400.
        [Fact]
        public void StampedRunInFlight_CountsFromTheLaunchThatLeftEarly()
        {
            var plain = RouteWindowBasisTests.BuildReaimUnit(
                spanStartUT: 0.0, spanEndUT: 300.0, synodicCadence: 3000.0, phaseAnchorUT: 1000.0);
            var held = new GhostPlaybackLogic.LoopUnit(
                ownerIndex: 0, memberIndices: new[] { 0 }, spanStartUT: 0.0, spanEndUT: 300.0,
                cadenceSeconds: 3000.0, phaseAnchorUT: 1000.0, overlapCadenceSeconds: 3000.0,
                memberWindows: null, relaunchSchedule: null,
                reaimPlan: plain.ReaimPlan, reaimSchedule: plain.ReaimSchedule,
                launchBodyRotationPeriodSeconds: 700.0, launchHoldEngaged: true, recordedSoiExitUT: 200.0);
            Route route = LadderRoute(cursor: 4);
            RouteOrchestrator.ReconcileCursorClock(route, held, 13100.0);
            Assert.True(route.HasBackingClock);
            Assert.Equal(15400.0, RouteLadderChain.StampedLaunchUT(route, 5), 6);

            StationLadderBase b = RouteLadderChain.ResolveForBuild(route, 15500.0, out RouteLadderChain.BaseSource source, out _);
            Assert.Equal(RouteLadderChain.BaseSource.StampedRunInFlight, source);
            Assert.Equal((5L, 15400.0), (b.Cycle, b.LaunchUT));
            RouteLadderChain.ResolveForBuild(route, 15399.0, out source, out _);
            Assert.Equal(RouteLadderChain.BaseSource.StampedVirtual, source);

            // Only the step is saved, so after a load it answers until the next tick stamps again.
            route.BackingLaunches = null;
            Assert.Equal(16000.0, RouteLadderChain.StampedLaunchUT(route, 5));
            route.ClearBackingClock();
            Assert.Null(route.BackingLaunches);

            // A list keeps its own numbers, which the step's arithmetic never meant.
            RouteOrchestrator.ReconcileCursorClock(route, held, 13100.0);
            Assert.NotNull(route.BackingLaunches);
            RouteOrchestrator.ReconcileCursorClock(route, BuildUnit(LadderRoute(), 1000.0), 13100.0);
            Assert.Null(route.BackingLaunches);
        }

        // catches: a start station's phase change building a backlog (every cycle between the
        // old and the new chain owed) or a jump in the cursors. After two runs the start
        // station moves 60 s along its orbit: the next tick flies nothing, later runs fly once
        // each on the new grid, and the cursor counts on by one per run.
        [Fact]
        public void BiasChange_AddsNoBacklog()
        {
            var env = new OpenEnv();
            InstallLadderResolver();
            InstallFakeDelivery();
            RouteStore.AddRoute(LadderRoute());
            double[] docks = FreshChainDocks(4, out _);

            double t = docks[1] + 10.0;
            RouteOrchestrator.Tick(t, env);
            Assert.Equal(2, DeliveredRunUTs().Length);
            Assert.Equal(1L, Live().LastObservedLoopCycleIndex);

            biasS += 60.0;
            RouteOrchestrator.Tick(t + 1.0, env);
            Assert.Equal(2, DeliveredRunUTs().Length);
            Assert.Equal(1L, Live().LastObservedLoopCycleIndex);

            RouteOrchestrator.Tick(t + 4.0 * TS, env);
            double[] runs = DeliveredRunUTs();
            Assert.True(runs.Length >= 4, "runs: " + runs.Length);
            Assert.True(runs[2] > t + 1.0);
            Assert.True(Math.Abs(runs[2] - docks[2]) > 1.0, "the third run kept the old grid");
            for (int i = 1; i < runs.Length; i++)
                Assert.True(runs[i] > runs[i - 1] + Spacing - 1e-6);
            Assert.Equal((long)runs.Length - 1, Live().LastObservedLoopCycleIndex);
        }

        // catches (4.6 item 3 after a load): a cold load re-resolving the announced launch from
        // scratch (it may move or change rung under a new reading). The route's next launch
        // pins the rebuilt chain: the same cycle at the same UT, kept from the route.
        [Fact]
        public void ColdLoad_KeepsTheAnnouncedLaunch()
        {
            var env = new OpenEnv();
            InstallLadderResolver();
            InstallFakeDelivery();
            RouteStore.AddRoute(LadderRoute());
            double[] docks = FreshChainDocks(3, out _);
            RouteOrchestrator.Tick(docks[0] + 10.0, env);
            Route r = Live();
            Assert.True(r.HasLadderNext);
            Assert.Equal(1L, r.LadderNextCycle);

            Route loaded = RoundTrip(r);
            StationLaunchCommitment.ResetForTesting();
            GhostPlaybackLogic.LoopUnit unit = BuildUnit(loaded, docks[0] + 20.0);
            Assert.Equal(1, unit.RelaunchSchedule.CommittedLaunchesKept);
            Assert.True(unit.RelaunchSchedule.TryGetLadderLaunch(1, out LadderLaunch l));
            Assert.Equal(loaded.LadderNextUT, l.LaunchUT);
            Assert.Equal(loaded.LadderNextRung, l.Rung);
        }

        // ==================================================================
        // The direct dock instant
        // ==================================================================

        // catches: the ladder's direct dock instant (launch + recorded launch-to-dock time)
        // disagreeing with the drawn clock's bisection, on rung 1 or rung 4.
        [Fact]
        public void LadderDockInstant_EqualsTheBisection_OnRung1AndRung4()
        {
            GhostPlaybackLogic.LoopUnit unit = BuildUnit(LadderRoute(), Floor);
            Assert.True(unit.Launches.TryGetEventUT(unit.RelaunchSchedule.LadderFirstCycle, unit.SpanEndUT, out _));
            bool sawRung1 = false, sawRung4 = false;
            for (long c = 0; c < 14; c++)
            {
                Assert.True(unit.RelaunchSchedule.TryGetLadderLaunch(c, out LadderLaunch l));
                double lo = l.LaunchUT - 100.0, hi = l.LaunchUT + 400.0;
                Assert.True(RouteLoopClock.TryGetDockInstant(unit, DockOffset, c, lo, hi,
                    out double ut, out DockInstantMethod method, out DockInstantRefusal refusal), "cycle " + c + " " + refusal);
                Assert.Equal(DockInstantMethod.Ladder, method);
                Assert.True(RouteLoopClock.TryBisectDockInstant(unit, DockOffset, c, lo, hi, out double bisected, out _));
                Assert.True(Math.Abs(ut - bisected) <= RouteLoopClock.DockInstantToleranceSeconds,
                    "cycle " + c + ": ladder " + ut + " bisection " + bisected);
                Assert.True(Math.Abs(ut - (l.LaunchUT + DockOffset)) <= RouteLoopClock.DockInstantToleranceSeconds);
                sawRung1 |= l.Rung == 1;
                sawRung4 |= l.Rung == 4;
            }
            Assert.True(sawRung1 && sawRung4);
        }

        // ==================================================================
        // Every reset forgets the base
        // ==================================================================

        private static Route WithBase(Route route)
        {
            route.LadderBaseCycle = 9; route.LadderBaseUT = 9000.0; route.LadderBaseRung = 1;
            route.LadderNextCycle = 10; route.LadderNextUT = 11000.0; route.LadderNextRung = 4;
            Assert.True(route.HasLadderBase && route.HasLadderNext);
            return route;
        }

        // catches: a reset that restarts the cursors keeping the old chain base (the next
        // build would install a base whose cycles the cursors no longer count, owing or
        // skipping runs): activation, the rewind reset, the materialize reset, and both
        // cadence rebases.
        [Fact]
        public void EveryCursorReset_ClearsTheBase()
        {
            Route paused = WithBase(LadderRoute(cursor: 9));
            paused.Status = RouteStatus.Paused;
            Assert.True(RouteOrchestrator.TryActivate(paused, 12000.0));
            Assert.False(paused.HasLadderBase);
            Assert.False(paused.HasLadderNext);

            Route rewound = WithBase(LadderRoute(cursor: 9));
            RouteRewindClassifier.ResetCycleStateForRewind(rewound, 500.0);
            Assert.False(rewound.HasLadderBase);

            Route materialized = WithBase(LadderRoute(cursor: 9));
            RouteRewindClassifier.ResetToFreshForMaterialize(materialized);
            Assert.False(materialized.HasLadderBase);

            RouteOrchestrator.LoopUnitResolverForTesting = (r, ut) => RouteDockInstantTests.FlatUnit(cadence: 300.0);
            Route cadence = WithBase(LadderRoute(cursor: 9));
            cadence.StaySwitch = new RouteStaySwitchState { IdleChecked = true };
            Assert.True(RouteCadence.ApplyMultiplier(cadence, 2, 12000.0));
            Assert.False(cadence.HasLadderBase);
            // The next tick looks at a paused route again: its row reads the launches of that look.
            Assert.False(cadence.StaySwitch.IdleChecked);

            GhostPlaybackLogic.LoopUnit reaim = RouteWindowBasisTests.BuildReaimUnit();
            RouteOrchestrator.LoopUnitResolverForTesting = (r, ut) => reaim;
            Route windowed = WithBase(LadderRoute(cursor: 9));
            windowed.RecordedDockUT = 1150.0;
            Assert.True(RouteCadence.ApplyMultiplier(windowed, 3, 7200.0));
            Assert.Contains(logLines, l => l.Contains("WINDOWED rebase"));
            Assert.False(windowed.HasLadderBase);
        }

        // catches: a cadence change that forgets the chain and starts it over from the loop anchor.
        // The new chain's launches then lie in the past at other times: a ship appears in
        // mid-flight and its cargo is delivered at once. The chain goes on instead: what has flown
        // stays and is not owed again, a run under way still delivers, and the next launch is at
        // or after the change, the new interval after the last one.
        [Theory]
        [InlineData(1, 12, 10.0)]
        [InlineData(1, 7, 10.0)]
        [InlineData(1, 12, 200.0)]
        [InlineData(1, 40, 200.0)]
        [InlineData(20, 1, 200.0)]
        [InlineData(20, 1, 5000.0)]
        [InlineData(20, 1, 10.0)]
        public void CadenceChangeOnALadder_KeepsWhatFlew_AndLaunchesNothingBeforeTheChange(
            int fromN, int toN, double afterLaunch)
        {
            var env = new OpenEnv();
            InstallLadderResolver();
            InstallFakeDelivery();
            Route added = LadderRoute();
            added.CadenceMultiplier = fromN;
            added.DispatchInterval = fromN * Spacing;
            RouteStore.AddRoute(added);
            double ut = Floor + 1.0;
            for (; Live().LadderBaseCycle < 3; ut += 50.0)
                RouteOrchestrator.Tick(ut, env);
            double lastLaunch = Live().LadderBaseUT, now = lastLaunch + afterLaunch;
            RouteOrchestrator.Tick(now, env);
            Route r = Live();
            Assert.Equal(3L, r.LadderBaseCycle);
            double[] before = DeliveredRunUTs();
            bool underWay = afterLaunch < DockOffset;
            Assert.Equal(underWay ? 3 : 4, before.Length);

            Assert.True(RouteCadence.ApplyMultiplier(r, toN, now));
            Assert.Equal(toN * Spacing, r.DispatchInterval);

            GhostPlaybackLogic.LoopUnit unit = BuildUnit(r, now);
            Assert.True(unit.RelaunchSchedule.TryGetLadderLaunchAtOrBefore(now, out LadderLaunch flying));
            Assert.Equal(lastLaunch, flying.LaunchUT);
            Assert.Equal(3L, flying.Cycle);
            Assert.True(unit.RelaunchSchedule.TryGetLadderLaunchAfter(now, out LadderLaunch next));
            Assert.Equal(4L, next.Cycle);
            Assert.True(next.LaunchUT >= lastLaunch + toN * Spacing - 1e-6, "next launch " + next.LaunchUT);

            RouteOrchestrator.Tick(now + 1.0, env);
            Assert.Equal(before, DeliveredRunUTs());
            for (ut = now + 26.0; ut <= next.LaunchUT + DockOffset + 1.0; ut += 25.0)
                RouteOrchestrator.Tick(ut, env);
            RouteOrchestrator.Tick(next.LaunchUT + DockOffset + 1.0, env);
            var expected = before.ToList();
            if (underWay)
                expected.Add(lastLaunch + DockOffset);
            expected.Add(next.LaunchUT + DockOffset);
            double[] runs = DeliveredRunUTs();
            Assert.Equal(expected.Count, runs.Length);
            for (int i = 0; i < runs.Length; i++)
                Assert.Equal(expected[i], runs[i], 2);
        }

        // catches: a route still waiting for its first launch losing the one it announced to a
        // cadence change, or getting one before the change. The interval says nothing about it.
        [Fact]
        public void CadenceChangeBeforeTheFirstLaunch_KeepsTheAnnouncedOne()
        {
            var env = new OpenEnv();
            InstallLadderResolver();
            InstallFakeDelivery();
            RouteStore.AddRoute(LadderRoute());
            RouteOrchestrator.Tick(1500.0, env);
            Route r = Live();
            Assert.False(r.HasLadderBase);
            double announced = r.LadderNextUT;
            Assert.True(RouteCadence.ApplyMultiplier(r, 12, 1500.0));
            Assert.Equal(announced, r.LadderNextUT);
            Assert.True(BuildUnit(r, 1500.0).RelaunchSchedule.TryGetLadderLaunch(0, out LadderLaunch first));
            Assert.Equal(announced, first.LaunchUT);
            RouteOrchestrator.Tick(1501.0, env);
            Assert.Empty(DeliveredRunUTs());
            RouteOrchestrator.Tick(announced + DockOffset + 1.0, env);
            Assert.Equal(new[] { announced + DockOffset }, DeliveredRunUTs());
        }

        // catches: a cadence change that prices the interval by the whole recorded flight on a
        // route whose docked time is cut: every other branch counts the run the route flies.
        [Fact]
        public void CadenceChange_OnACutRun_CountsTheRunTheRouteFlies()
        {
            InstallLadderResolver();
            Route r = LadderRoute();
            r.RunLengthSeconds = r.TransitDuration - 100.0;
            Assert.True(r.HasCutRun);
            Assert.True(RouteCadence.ApplyMultiplier(r, 12, 1500.0));
            Assert.Equal(12 * r.RunLengthSeconds, r.DispatchInterval, 6);
            Assert.Contains(logLines, l => l.Contains("station ladder kept")
                && l.Contains(" span=" + r.RunLengthSeconds.ToString("R", CultureInfo.InvariantCulture) + " "));
        }

        // catches: a route whose unit stops being a ladder (a station moved, the lattice is
        // back) keeping its base, so a later ladder build installs a stale chain. One Info line.
        [Fact]
        public void LadderToLattice_ClearsTheBase_OneInfoLine()
        {
            Route route = WithBase(LadderRoute(cursor: 9));
            RouteOrchestrator.ReconcileCursorClock(route, RouteDockInstantTests.FlatUnit(cadence: 300.0), 12000.0);
            Assert.False(route.HasLadderBase);
            Assert.False(route.HasLadderNext);
            Assert.Single(logLines, l => l.Contains("[INFO][Route]") && l.Contains("Route ladder base: route ") && l.Contains(" cleared (was")
                && l.Contains("(was cycle=9 rung=1 laps=0 ut=9000;") && l.Contains("reserved=0 scheduled=0"));
            logLines.Clear();
            RouteOrchestrator.ReconcileCursorClock(route, RouteDockInstantTests.FlatUnit(cadence: 300.0), 12001.0);
            Assert.DoesNotContain(logLines, l => l.Contains("Route ladder base:"));
        }

        // catches: a tick recording a base past the first cycle a stop has not consumed (a
        // rebuild would then drop that stop's owed run). Three-station shape: the route has
        // observed cycle 12 but stop 1 last fired cycle 10, so the base stays at cycle 11.
        [Fact]
        public void RecordedBase_NeverPastTheSmallestStopCursorPlusOne()
        {
            Route route = LadderRoute(cursor: 12);
            route.Stops.Add(new RouteStop
            {
                Endpoint = new RouteEndpoint { VesselPersistentId = 43u },
                LastFiredCycleIndex = 10,
            });
            route.Stops[0].LastFiredCycleIndex = 12;
            Assert.Equal(10L, RouteLadderChain.ConsumedCursor(route));
            GhostPlaybackLogic.LoopUnit unit = BuildUnit(LadderRoute(), Floor);
            Assert.True(unit.RelaunchSchedule.TryGetLadderLaunch(14, out LadderLaunch l14));
            Assert.True(RouteOrchestrator.RecordLadderBase(route, unit.RelaunchSchedule, l14.LaunchUT + 1.0));
            Assert.Equal(11L, route.LadderBaseCycle);
            Assert.True(unit.RelaunchSchedule.TryGetLadderLaunch(11, out LadderLaunch l11));
            Assert.Equal(l11.LaunchUT, route.LadderBaseUT);
            Assert.Equal(15L, route.LadderNextCycle);
            // Idempotent: the same tick again changes nothing.
            Assert.False(RouteOrchestrator.RecordLadderBase(route, unit.RelaunchSchedule, l14.LaunchUT + 1.0));
        }

        // catches: a stored real base later than the build UT (time went back without the
        // cursors) installed as is. It is dropped with one Warn, and the cursors derive one.
        [Fact]
        public void StoredBaseInTheFuture_DroppedWithAWarn()
        {
            Route route = WithBase(LadderRoute(cursor: 3));
            StationLadderBase b = RouteLadderChain.ResolveForBuild(route, 5000.0,
                out RouteLadderChain.BaseSource source, out bool dropped);
            Assert.True(dropped);
            Assert.Equal(RouteLadderChain.BaseSource.UnstampedVirtual, source);
            Assert.Equal(3L, b.Cycle);
            Assert.True(b.IsVirtual);

            var mission = new Mission("m", "tree-1", "n");
            RouteBackingMission.CopyLadderChain(route, mission, 5000.0);
            Assert.Contains(logLines, l => l.Contains("[WARN][Route]") && l.Contains("stored base cycle=9")
                && l.Contains("is later than ut=5000; dropped"));
            Assert.False(mission.RouteLadderNextSet);

            // A virtual base is never in the future: it is the floor.
            route.LadderBaseRung = 0;
            RouteLadderChain.ResolveForBuild(route, 5000.0, out source, out dropped);
            Assert.False(dropped);
            Assert.Equal(RouteLadderChain.BaseSource.Route, source);
        }

        // ==================================================================
        // ROUTE-SCHEDULED-CURSOR-AFTER-STATION-MOVE
        // ==================================================================

        // catches (todo ROUTE-SCHEDULED-CURSOR-AFTER-STATION-MOVE): cursors stamped on the
        // plain lattice (the station was moved) converted through the lattice formula onto a
        // relaunch schedule, whose index counts its launch list: the route stalled or owed a
        // backlog. They are clamped into the schedule's current launch instead and the stamp
        // is dropped (a scheduled unit is never stamped); before the first launch the clamp
        // waits with the stamp kept.
        [Fact]
        public void ScheduledUnit_StampedLatticeCursors_ClampedIntoTheCurrentLaunch()
        {
            GhostPlaybackLogic.LoopUnit unit = RouteDockInstantTests.NonUniformScheduledUnit();
            Route route = LadderRoute(cursor: 400);
            route.RecordedDockUT = 25.0;
            route.LoopAnchorUT = 0.0;
            route.BackingCadenceSeconds = 10.0;
            route.BackingPhaseAnchorUT = 0.0;

            Assert.False(RouteOrchestrator.ReconcileCursorClock(route, unit, 100.0));
            Assert.True(route.HasBackingClock);
            Assert.Equal(400L, route.LastObservedLoopCycleIndex);
            Assert.Contains(logLines, l => l.Contains("stamped cursors meet a relaunch schedule with no launch yet"));

            double ut = 20000.0;
            long dock = RouteLoopClock.DockCycleIndexAt(unit, 25.0, ut);
            Assert.True(dock > 0 && dock < 400);
            Assert.True(RouteOrchestrator.ReconcileCursorClock(route, unit, ut));
            Assert.False(route.HasBackingClock);
            Assert.InRange(route.LastObservedLoopCycleIndex, dock - 1, dock);
            Assert.InRange(route.Stops[0].LastFiredCycleIndex, dock - 1, dock);
            Assert.Contains(logLines, l => l.Contains("[INFO][Route]")
                && l.Contains("cursors moved from the stamped clock cadence=10 anchor=0 onto the relaunch schedule (clamped into its current launch)")
                && l.Contains("lastObserved 400->"));

            // Idempotent: no stamp left, the next tick converts nothing.
            logLines.Clear();
            Assert.False(RouteOrchestrator.ReconcileCursorClock(route, unit, ut + 1.0));
            Assert.DoesNotContain(logLines, l => l.Contains("cursors moved from the stamped clock"));
        }

        // ==================================================================
        // ROUTE-DENSER-LAUNCH-LIST-OWES-OLD-LAUNCHES
        // ==================================================================

        private static GhostPlaybackLogic.LoopUnit ListedUnit(double everySeconds, double shiftSeconds = 0.0)
        {
            var schedule = new MissionRelaunchSchedule(
                shiftSeconds, everySeconds, null, null, floorUT: 0.0, lookaheadMultiples: 100);
            return new GhostPlaybackLogic.LoopUnit(
                ownerIndex: 0, memberIndices: new[] { 0 }, spanStartUT: 0.0, spanEndUT: 50.0,
                cadenceSeconds: everySeconds, phaseAnchorUT: schedule.FirstLaunchUT,
                overlapCadenceSeconds: everySeconds, memberWindows: null, relaunchSchedule: schedule);
        }

        private static int Owed(Route route, GhostPlaybackLogic.LoopUnit unit, double ut)
        {
            int owed = 0;
            for (long cycle = route.LastObservedLoopCycleIndex + 1;
                RouteOrchestrator.IsWindowOwed(unit, 25.0, cycle, ut); cycle++)
                owed++;
            return owed;
        }

        // catches: a route whose launch list has more launches than before (a station whose orbit changed)
        // delivering every one between its old place in the list and its new, or one it did owe dropped; the
        // same after a load; and a launch that moved by seconds taken for another.
        [Theory]
        [InlineData(1000.0, 100.0, 0.0, 0)]
        [InlineData(1000.0, 100.0, 0.0, 3)]
        [InlineData(1000.0, 300.0, 0.0, 0)]
        [InlineData(1000.0, 1000.0, 7.0, 0)]
        [InlineData(1000.0, 1000.0, 0.0, 2)]
        public void AListWithMoreLaunches_OwesWhatWasOwed(double every, double then, double shift, int behind)
        {
            const double ut = 20060.0;
            GhostPlaybackLogic.LoopUnit before = ListedUnit(every), after = ListedUnit(then, shift);
            long dock = RouteLoopClock.DockCycleIndexAt(before, 25.0, ut);
            Assert.True(dock > 10);
            Route route = LadderRoute(cursor: dock - behind);
            route.RecordedDockUT = 25.0;
            route.LoopAnchorUT = 0.0;
            RouteOrchestrator.ReconcileCursorClock(route, before, ut);
            Assert.Equal(behind, Owed(route, before, ut));
            Assert.True(route.HasCountedLaunch);
            var node = new ConfigNode("ROUTE");
            route.SerializeInto(node);
            Route loaded = Route.DeserializeFrom(node);
            Assert.Equal(route.CountedLaunchUT, loaded.CountedLaunchUT);

            foreach (Route r in new[] { route, loaded })
            {
                for (int tick = 0; tick < 2; tick++)
                {
                    RouteOrchestrator.ReconcileCursorClock(r, after, ut + tick);
                    Assert.Equal(behind, Owed(r, after, ut + tick));
                    Assert.Equal(r.LastObservedLoopCycleIndex, r.Stops[0].LastFiredCycleIndex);
                }
            }
            Assert.Equal(every != then, logLines.Any(l => l.Contains("its launch list has more launches than before")));
            // The next dock on the new list is owed.
            double next = after.Launches.NextLaunchUT(ut);
            Assert.Equal(behind + 1, Owed(route, after, next + 30.0));
        }

        // catches: launches of the denser list between the launch that was up and the change paid at once; the first
        // run's cursor of -1 left behind, so that every new place before it is paid (on the later stop of a
        // half-flown run too); a list with a launch before the first look; and a time jump after the change not paid.
        [Theory]
        [InlineData(20900.0, 0, 0, 0)]      // launch 20000 paid; the new list has nine more by now
        [InlineData(20900.0, 1, 1, 1)]
        [InlineData(20060.0, 0, 1, 0)]      // the first stop has fired, the second has not
        [InlineData(1010.0, null, null, 0)] // the first run is in the air, nothing fired
        [InlineData(910.0, null, null, 0)]  // no run had left on the old list
        public void AListWithMoreLaunches_OwesNoneThatNeverFlew(double ut, int? behind0, int? behind1, int owed)
        {
            GhostPlaybackLogic.LoopUnit before = ListedUnit(1000.0, 1000.0), after = ListedUnit(100.0, 100.0);
            long dock = RouteLoopClock.DockCycleIndexAt(before, 25.0, ut);
            Route route = LadderRoute(cursor: behind0.HasValue ? dock - behind0.Value : -1);
            route.RecordedDockUT = 25.0;
            route.LoopAnchorUT = 0.0;
            route.Stops[0].RecordedDockUT = 25.0;
            route.Stops.Add(new RouteStop
            {
                RecordedDockUT = 40.0, LastFiredCycleIndex = behind1.HasValue ? dock - behind1.Value : -1,
            });
            RouteOrchestrator.ReconcileCursorClock(route, before, ut);
            Assert.True(route.HasCountedLaunch);
            var node = new ConfigNode("ROUTE");
            route.SerializeInto(node);
            Route loaded = Route.DeserializeFrom(node);
            Assert.Equal((route.CountedLaunch, route.CountedLaunchUT, route.CountedDock, route.CountedUntilUT),
                (loaded.CountedLaunch, loaded.CountedLaunchUT, loaded.CountedDock, loaded.CountedUntilUT));

            foreach (Route r in new[] { route, loaded })
            {
                RouteOrchestrator.ReconcileCursorClock(r, after, ut + 1.0);
                Assert.Equal(owed, Owed(r, after, ut + 1.0));
                long second = r.Stops[1].LastFiredCycleIndex, first = r.Stops[0].LastFiredCycleIndex;
                Assert.InRange(first - second, 0, 1);
                Assert.Equal(first, r.LastObservedLoopCycleIndex);
                // The run in the air docks once, and so does every launch after it.
                double up = after.Launches.LaunchUT(RouteLoopClock.DockCycleIndexAt(after, 25.0, ut) + 1);
                Assert.Equal(owed + 1, Owed(r, after, up + 30.0));
                Assert.Equal(owed + 6, Owed(r, after, up + 530.0));
            }
        }

        private static Route ListRoute(double dockUT, long first, long second)
        {
            Route route = LadderRoute(cursor: first);
            route.RecordedDockUT = dockUT;
            route.LoopAnchorUT = 0.0;
            route.Stops[0].RecordedDockUT = dockUT;
            route.Stops.Add(new RouteStop { RecordedDockUT = 49.0, LastFiredCycleIndex = second });
            return route;
        }

        // catches, for a list that changes: launches put in after an unmoved one paid; a run in the air lost or paid
        // twice, because the list has one launch fewer, because its launch or its dock moves by seconds across the
        // tick, or because it had no launch for a while; the second stop of a run in the air left behind.
        [Theory]
        // The launch stays at its place and nine more follow it.
        [InlineData(25.0, 0, 0, 1000, 0, 1900, 100, 900, 0, 1)]
        // One launch fewer: the run in the air docks, the one that docked does not again, a backlog stays.
        [InlineData(25.0, 17, 17, 1000, 0, 19010, 1000, 1000, 0, 1)]
        [InlineData(25.0, 18, 18, 1000, 0, 19030, 1000, 1000, 0, 0)]
        [InlineData(25.0, 15, 15, 1000, 0, 19030, 1000, 1000, 3, 3)]
        // A launch moved by five seconds over the tick, in the air and docked.
        [InlineData(25.0, 18, 18, 1000, 0, 20002, 1000, 5, 0, 1)]
        [InlineData(25.0, 19, 19, 1000, 0, 20026, 1000, 5, 0, 0)]
        [InlineData(25.0, 18, 18, 1000, 0, 20022, 1000, -5, 1, 1)]
        // Back to back: the next launch has left, and the dock of the one before moved over the tick.
        [InlineData(48.0, 18, 18, 50, 0, 1047, 50, -7, 1, 2)]
        public void AListThatChanges_PaysTheRunInTheAirOnce(double dockUT, long first, long second,
            double every, double shift, double ut, double then, double thenShift, int owedNow, int owedNext)
        {
            GhostPlaybackLogic.LoopUnit before = ListedUnit(every, shift), after = ListedUnit(then, thenShift);
            Route route = ListRoute(dockUT, first, second);
            RouteOrchestrator.ReconcileCursorClock(route, before, ut);
            int OwedNow(double at)
            {
                int owed = 0;
                while (RouteOrchestrator.IsWindowOwed(after, dockUT, route.LastObservedLoopCycleIndex + 1 + owed, at))
                    owed++;
                return owed;
            }

            RouteOrchestrator.ReconcileCursorClock(route, after, ut + 1.0);
            Assert.Equal(owedNow, OwedNow(ut + 1.0));
            Assert.Equal(owedNext, OwedNow(ut + 48.0));
            Assert.Equal(first - second, route.LastObservedLoopCycleIndex - route.Stops[1].LastFiredCycleIndex);
        }

        // catches: a list without a launch yet noted as "none has left" while the cursors count the one before, so
        // that they move on too far when it comes back and a dock is lost.
        [Theory]
        [InlineData(0L, 0L, 1900.0, 1990.0, 2010.0, 2026.0)]
        [InlineData(18L, 17L, 19030.0, 19031.0, 19032.0, 20026.0)] // between its two docks
        public void AListWithNoLaunchForAWhile_LosesNoDock(
            long first, long second, double ut, double emptyUT, double backUT, double nextDockUT)
        {
            GhostPlaybackLogic.LoopUnit list = ListedUnit(1000.0), empty = ListedUnit(1000.0, 50000.0);
            foreach (bool noted in new[] { true, false })
            {
                Route route = ListRoute(25.0, first, second);
                if (noted)
                    RouteOrchestrator.ReconcileCursorClock(route, list, ut);
                RouteOrchestrator.ReconcileCursorClock(route, empty, emptyUT);
                Assert.Equal(noted, route.HasCountedLaunch);
                RouteOrchestrator.ReconcileCursorClock(route, list, backUT);
                Assert.Equal((first, second),
                    (route.LastObservedLoopCycleIndex, route.Stops[1].LastFiredCycleIndex));
                Assert.Equal(1, Owed(route, list, nextDockUT));
            }
        }

        // catches: a dock that was paid and then moved to later by the list read as not passed, so that the next
        // list starts one place too far on and its first dock is lost.
        [Fact]
        public void AListThatChangesTwice_LosesNoDock()
        {
            Route route = ListRoute(25.0, 0, 0);
            GhostPlaybackLogic.LoopUnit first = ListedUnit(1000.0), later = ListedUnit(1000.0, 20.0);
            Assert.Equal((1000.0, 1020.0), (first.Launches.LaunchUT(0), later.Launches.LaunchUT(0)));
            RouteOrchestrator.ReconcileCursorClock(route, first, 1026.0);
            RouteOrchestrator.ReconcileCursorClock(route, later, 1027.0);
            Assert.Equal((0L, 0L, 0L),
                (route.LastObservedLoopCycleIndex, route.CountedLaunch, route.CountedDock));
            GhostPlaybackLogic.LoopUnit last = ListedUnit(5000.0, -3500.0);
            Assert.Equal(1500.0, last.Launches.LaunchUT(0));
            RouteOrchestrator.ReconcileCursorClock(route, last, 1028.0);
            RouteOrchestrator.ReconcileCursorClock(route, last, 1501.0);
            Assert.Equal(1, Owed(route, last, 1530.0));
        }

        // catches: the run in the air paid more than once when launches after it have docked on the new list.
        [Theory]
        [InlineData(0L, -1L, 0L, 1L, 0L)]   // in the air, and the launch after it has docked
        [InlineData(0L, -1L, 0L, 4L, 3L)]
        [InlineData(19L, 18L, 19L, 19L, 18L)]
        [InlineData(19L, 18L, 19L, 18L, 18L)]
        [InlineData(19L, 19L, 19L, 18L, 19L)] // docked, and its dock moved to later
        [InlineData(19L, 19L, 40L, 45L, 45L)]
        [InlineData(19L, 18L, -1L, 7L, 7L)]
        public void TheCaughtUpPlace_OwesTheRunInTheAirOnce(
            long counted, long countedDock, long same, long dockPassed, long expected)
        {
            Assert.Equal(expected, RouteOrchestrator.CaughtUpPlaceOnNewList(counted, countedDock, same, dockPassed));
        }

        // catches: a run between its two docks while its cursors wait to be seeded, one stop moved without the other;
        // and a route that has fired nothing moved before its seed.
        [Theory]
        [InlineData(0L, -1L, 8L, 7L)]
        [InlineData(-1L, -1L, -1L, -1L)]
        public void AListThatChangesBeforeTheSeed_MovesBothStopsOrNone(long first, long second, long to0, long to1)
        {
            GhostPlaybackLogic.LoopUnit after = ListedUnit(100.0, 100.0);
            Route route = ListRoute(25.0, first, second);
            RouteOrchestrator.ReconcileCursorClock(route, ListedUnit(1000.0), 1030.0);
            route.CursorSeedPending = true;
            RouteOrchestrator.ReconcileCursorClock(route, after, 1031.0);
            Assert.Equal((to0, to1), (route.LastObservedLoopCycleIndex, route.Stops[1].LastFiredCycleIndex));
        }

        // catches: the note of the old list read against a new one after another "every N loops", a restart, or a
        // stretch on a station chain, which counts its own launches: cursors moved up that nothing asked to move.
        [Fact]
        public void TheNotedLaunch_IsDroppedWithTheListItWasReadIn()
        {
            Route route = LadderRoute(cursor: 0);
            route.Status = RouteStatus.Active;
            route.RecordedDockUT = 25.0;
            route.LoopAnchorUT = 0.0;
            route.CadenceMultiplier = 6;
            route.DispatchInterval = RouteCadence.DeriveDispatchInterval(6, route.RunSeconds);
            GhostPlaybackLogic.LoopUnit Listed(Route r)
            {
                var schedule = new MissionRelaunchSchedule(
                    r.LoopAnchorUT, r.DispatchInterval, null, null, floorUT: r.LoopAnchorUT, lookaheadMultiples: 100);
                return new GhostPlaybackLogic.LoopUnit(
                    ownerIndex: 0, memberIndices: new[] { 0 }, spanStartUT: 0.0, spanEndUT: 50.0,
                    cadenceSeconds: r.DispatchInterval, phaseAnchorUT: schedule.FirstLaunchUT,
                    overlapCadenceSeconds: r.DispatchInterval, memberWindows: null, relaunchSchedule: schedule);
            }
            RouteOrchestrator.LoopUnitResolverForTesting = (r, ut) => Listed(r);
            double now = 3.0 * route.DispatchInterval + 100.0;
            long up = RouteLoopClock.DockCycleIndexAt(Listed(route), 25.0, now);
            Assert.True(up >= 2);
            route.LastObservedLoopCycleIndex = up;
            foreach (RouteStop stop in route.Stops)
                stop.LastFiredCycleIndex = up;
            RouteOrchestrator.ReconcileCursorClock(route, Listed(route), now);
            Assert.Equal(up, route.CountedLaunch);

            Assert.True(RouteCadence.ApplyMultiplier(route, 1, now));
            Assert.Equal(RouteCadence.DeriveDispatchInterval(1, route.RunSeconds), route.DispatchInterval);
            Assert.False(route.HasCountedLaunch);
            long moved = route.LastObservedLoopCycleIndex;
            RouteOrchestrator.ReconcileCursorClock(route, Listed(route), now + 1.0);
            Assert.Equal(moved, route.LastObservedLoopCycleIndex);
            Assert.True(route.HasCountedLaunch);
            Assert.Equal(0, Owed(route, Listed(route), now + 1.0));

            RouteOrchestrator.ReconcileCursorClock(route, BuildUnit(LadderRoute(), 1000.0), now + 2.0);
            Assert.False(route.HasCountedLaunch);
        }

        // ==================================================================
        // LOOP-SCHEDULE-STOPS-AT-8192
        // ==================================================================

        // catches: a route saved while its loop stood at the old last launch (cursor 8191) owing
        // every launch since then once the schedule runs on, which the warp catch-up delivers in
        // one burst. Only the current run is owed, and only the first look at a loaded route may
        // clamp: a route that reaches launch 8191 by flying keeps the runs it owes.
        [Theory]
        [InlineData(8191L, false, true)]
        [InlineData(8191L, true, false)]
        [InlineData(8190L, false, false)]
        [InlineData(9000L, false, false)]
        public void ScheduledUnit_CursorParkedAtTheOldCap_OwesOnlyTheCurrentRun(
            long cursor, bool alreadyChecked, bool clamps)
        {
            Assert.Equal(8192, (int)RouteOrchestrator.OldLaunchCapLastIndex + 1);
            Assert.True(MissionPeriodicity.MaxScheduleSteps > 8192);
            GhostPlaybackLogic.LoopUnit unit = RouteDockInstantTests.NonUniformScheduledUnit();
            double ut = 0.0;
            long dock = -1;
            for (double t = 1.0e6; dock < 12000; t *= 1.5)
            {
                ut = t;
                dock = RouteLoopClock.DockCycleIndexAt(unit, 25.0, ut);
                Assert.True(t < 1.0e12);
            }
            Route route = LadderRoute(cursor: cursor);
            route.RecordedDockUT = 25.0;
            route.LoopAnchorUT = 0.0;
            route.OldLaunchCapChecked = alreadyChecked;

            // Before the first launch the look waits.
            if (!alreadyChecked)
            {
                RouteOrchestrator.ReconcileCursorClock(route, unit, 100.0);
                Assert.False(route.OldLaunchCapChecked);
            }
            RouteOrchestrator.ReconcileCursorClock(route, unit, ut);
            Assert.True(route.OldLaunchCapChecked);
            if (clamps)
            {
                Assert.InRange(route.LastObservedLoopCycleIndex, dock - 1, dock);
                Assert.InRange(route.Stops[0].LastFiredCycleIndex, dock - 1, dock);
            }
            else
            {
                Assert.Equal(cursor, route.LastObservedLoopCycleIndex);
                Assert.Equal(cursor, route.Stops[0].LastFiredCycleIndex);
            }
            Assert.Equal(clamps, logLines.Any(l => l.Contains("[INFO][Route]")
                && l.Contains("was parked at the old last launch") && l.Contains("lastObserved 8191->")));
        }

        // catches: a rewind to a save the old build wrote while the loop was parked. It copies the
        // save's cursors into the route already in memory, whose first look is long done, so the
        // parked cursor came back and the whole burst was owed again.
        [Fact]
        public void RewindToASaveParkedAtTheOldCap_OwesOnlyTheCurrentRun()
        {
            GhostPlaybackLogic.LoopUnit unit = RouteDockInstantTests.NonUniformScheduledUnit();
            double ut = 1.0e6;
            while (RouteLoopClock.DockCycleIndexAt(unit, 25.0, ut) < 12000)
                ut *= 1.5;
            long dock = RouteLoopClock.DockCycleIndexAt(unit, 25.0, ut);
            Route saved = LadderRoute(cursor: 8191);
            Route kept = LadderRoute(cursor: 8191);
            foreach (Route r in new[] { saved, kept })
            {
                r.RecordedDockUT = 25.0;
                r.LoopAnchorUT = 0.0;
            }
            RouteOrchestrator.ReconcileCursorClock(kept, unit, ut);
            Assert.InRange(kept.LastObservedLoopCycleIndex, dock - 1, dock);

            Assert.Equal(1, RouteLoadReconcile.RestoreLoopPositionFromSave(
                new[] { kept }, new[] { saved }, ut, ut - 100.0, out _, out _));
            Assert.Equal(8191L, kept.LastObservedLoopCycleIndex);
            RouteOrchestrator.ReconcileCursorClock(kept, unit, ut);
            Assert.InRange(kept.LastObservedLoopCycleIndex, dock - 1, dock);
            Assert.InRange(kept.Stops[0].LastFiredCycleIndex, dock - 1, dock);
        }

        // ==================================================================
        // Codec and load reconcile
        // ==================================================================

        // catches: the ladder keys written for a route that has none (a bloated save), lost on
        // a round trip, or a half-written point loaded as a base.
        [Fact]
        public void Codec_SparseRoundTrip_HalfWrittenDropped()
        {
            var empty = new ConfigNode("ROUTE");
            RouteCodec.SerializeInto(LadderRoute(), empty);
            Assert.DoesNotContain(empty.values.Cast<ConfigNode.Value>(), v => v.name.StartsWith("ladder", StringComparison.Ordinal));
            Route none = RouteCodec.DeserializeFrom(empty);
            Assert.False(none.HasLadderBase);
            Assert.False(none.HasLadderNext);

            Route full = WithBase(LadderRoute(cursor: 9));
            full.LadderBaseRung = 2;
            full.LadderBaseLaps = 2;
            full.LadderNextRung = 2;
            full.LadderNextLaps = -1;
            full.LadderBaseUT = 9000.123456789;
            full.LadderBaseCoastLapSeconds = 1925.437123456789;
            full.LadderNextCoastLapSeconds = 1925.5;
            Route back = RoundTrip(full);
            Assert.Equal(9L, back.LadderBaseCycle);
            Assert.Equal(9000.123456789, back.LadderBaseUT);
            Assert.Equal((byte)2, back.LadderBaseRung);
            Assert.Equal(2L, back.LadderBaseLaps);
            Assert.Equal(10L, back.LadderNextCycle);
            Assert.Equal(11000.0, back.LadderNextUT);
            Assert.Equal((byte)2, back.LadderNextRung);
            Assert.Equal(-1L, back.LadderNextLaps);
            Assert.Equal(1925.437123456789, back.LadderBaseCoastLapSeconds);
            Assert.Equal(1925.5, back.LadderNextCoastLapSeconds);

            Route mixed = RoundTrip(WithBase(LadderRoute(cursor: 9)));
            Assert.Equal((byte)1, mixed.LadderBaseRung);
            Assert.Equal((byte)4, mixed.LadderNextRung);

            Route virt = LadderRoute(cursor: 9);
            virt.LadderBaseCycle = 9; virt.LadderBaseUT = 8000.0; virt.LadderBaseRung = 0;
            Route virtBack = RoundTrip(virt);
            Assert.True(virtBack.HasLadderBase);
            Assert.Equal((byte)0, virtBack.LadderBaseRung);

            ConfigNode Node(params string[] kv)
            {
                var n = new ConfigNode("ROUTE");
                RouteCodec.SerializeInto(LadderRoute(cursor: 9), n);
                for (int i = 0; i < kv.Length; i += 2)
                    n.AddValue(kv[i], kv[i + 1]);
                return n;
            }
            // A base with no UT, with no rung, with a bad rung, or with changed laps on a rung
            // that flies none: dropped whole.
            Assert.False(RouteCodec.DeserializeFrom(Node("ladderBaseCycle", "9", "ladderBaseRung", "1")).HasLadderBase);
            Assert.False(RouteCodec.DeserializeFrom(Node("ladderBaseCycle", "9", "ladderBaseUT", "9000")).HasLadderBase);
            Assert.False(RouteCodec.DeserializeFrom(Node("ladderBaseCycle", "9", "ladderBaseUT", "9000", "ladderBaseRung", "3")).HasLadderBase);
            Route negLaps = RouteCodec.DeserializeFrom(Node("ladderBaseCycle", "9", "ladderBaseUT", "9000",
                "ladderBaseRung", "1", "ladderBaseLaps", "-1", "ladderNextCycle", "10", "ladderNextUT", "9500", "ladderNextRung", "1"));
            Assert.False(negLaps.HasLadderBase);
            Assert.False(negLaps.HasLadderNext);
            // A next launch without a base is a route that waits for its first run: kept.
            Route waits = RoundTrip(RouteCodec.DeserializeFrom(
                Node("ladderNextCycle", "0", "ladderNextUT", "9500", "ladderNextRung", "1")));
            Assert.False(waits.HasLadderBase);
            Assert.True(waits.HasLadderNext);
            Assert.Equal((byte)0, waits.LadderBaseRung);
            // A lap with no changed laps, and a bad one, are not kept.
            Route noLaps = RouteCodec.DeserializeFrom(Node("ladderBaseCycle", "9", "ladderBaseUT", "9000", "ladderBaseRung", "1",
                "ladderBaseCoastLap", "1925", "ladderNextCycle", "10", "ladderNextUT", "9500", "ladderNextRung", "2",
                "ladderNextLaps", "1", "ladderNextCoastLap", "-5"));
            Assert.Equal(0.0, noLaps.LadderBaseCoastLapSeconds);
            Assert.True(noLaps.HasLadderNext);
            Assert.Equal(0.0, noLaps.LadderNextCoastLapSeconds);
            // A next launch not after the base: dropped.
            Route notAfter = RouteCodec.DeserializeFrom(Node("ladderBaseCycle", "9", "ladderBaseUT", "9000", "ladderBaseRung", "1",
                "ladderNextCycle", "9", "ladderNextUT", "9500", "ladderNextRung", "1"));
            Assert.True(notAfter.HasLadderBase);
            Assert.False(notAfter.HasLadderNext);
            // A next launch is never virtual.
            Route virtNext = RouteCodec.DeserializeFrom(Node("ladderBaseCycle", "9", "ladderBaseUT", "9000", "ladderBaseRung", "1",
                "ladderNextCycle", "10", "ladderNextUT", "9500", "ladderNextRung", "0"));
            Assert.False(virtNext.HasLadderNext);
        }

        // catches: a rewind or load that restores the save's cursors leaving the reset's
        // cleared base (the next build would derive a base from cursors the save counted on
        // another chain) or keeping the old session's.
        [Fact]
        public void LoadReconcile_RestoresTheSavesBaseWithItsCursors()
        {
            Route saved = WithBase(LadderRoute(cursor: 9));
            Route kept = LadderRoute(cursor: 14);
            kept.LadderBaseCycle = 13; kept.LadderBaseUT = 13000.0; kept.LadderBaseRung = 4;
            RouteRewindClassifier.ResetCycleStateForRewind(kept, 500.0);
            Assert.False(kept.HasLadderBase);

            int restored = RouteLoadReconcile.RestoreLoopPositionFromSave(
                new[] { kept }, new[] { saved }, 500.0, 400.0, out int changed, out int missing);
            Assert.Equal(1, restored);
            Assert.Equal(0, changed);
            Assert.Equal(0, missing);
            Assert.Equal(9L, kept.LastObservedLoopCycleIndex);
            Assert.Equal(9L, kept.LadderBaseCycle);
            Assert.Equal(9000.0, kept.LadderBaseUT);
            Assert.Equal(10L, kept.LadderNextCycle);
        }

        // catches: the copy helper missing a field or keeping a stale one from a null source.
        [Fact]
        public void CopyLadderBaseFrom_CopiesEveryField_NullClears()
        {
            Route from = WithBase(LadderRoute());
            from.LadderBaseLaps = 3; from.LadderNextLaps = 1;
            Route to = LadderRoute();
            to.CopyLadderBaseFrom(from);
            Assert.Equal(from.LadderBaseCycle, to.LadderBaseCycle);
            Assert.Equal(from.LadderBaseUT, to.LadderBaseUT);
            Assert.Equal(from.LadderBaseRung, to.LadderBaseRung);
            Assert.Equal(from.LadderBaseLaps, to.LadderBaseLaps);
            Assert.Equal(from.LadderNextCycle, to.LadderNextCycle);
            Assert.Equal(from.LadderNextUT, to.LadderNextUT);
            Assert.Equal(from.LadderNextRung, to.LadderNextRung);
            Assert.Equal(from.LadderNextLaps, to.LadderNextLaps);
            to.CopyLadderBaseFrom(null);
            Assert.False(to.HasLadderBase);
            Assert.False(to.HasLadderNext);
            Assert.Equal(0L, to.LadderBaseLaps);
        }
    }
}
