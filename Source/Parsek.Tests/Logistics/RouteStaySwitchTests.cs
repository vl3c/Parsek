using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Parsek;
using Parsek.Logistics;
using Xunit;
using LoopUnit = Parsek.GhostPlaybackLogic.LoopUnit;

namespace Parsek.Tests.Logistics
{
    /// <summary>
    /// A supply route moving to the run without its docked wait (<see cref="RouteStaySwitch"/>,
    /// plan-route-instant-docks.md 9.2, rulings O1 and O8), on the committed ground relay
    /// <c>rover-relay-c-recorded</c> and the live loop unit: recorded run 162.74 s with docks 44.38
    /// and 162.74 s after a launch, cut run 116.02 s with docks 44.38 and 116.02 s after it.
    /// </summary>
    [Collection("Sequential")]
    public class RouteStaySwitchTests : IDisposable
    {
        private const double Recorded = 162.74;
        private const double Cut = 116.02;
        private const double FirstDock = 44.38;
        private const double Anchor = 5000.0;

        private readonly List<string> logLines = new List<string>();

        public RouteStaySwitchTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            GhostPlaybackLogic.ResetForTesting();
            ResourceTransferability.ResetForTesting();
            RecordingStore.ResetForTesting();
            RouteStore.ResetForTesting();
            RouteOrchestrator.FreezeCatchUpClockForTesting();
            RouteEventLog.ResetForTesting();
            MissionStore.ResetForTesting();
            Ledger.ResetForTesting();
            RouteOrchestrator.LoopUnitResolverForTesting = null;
            RouteOrchestrator.LoopUnitBodyInfoForTesting = new Bodies();
            RouteOrchestrator.DeliveryRowEmitterForTesting = (route, ut, env, cycleId, stop, bump) =>
                RouteEventLog.Add(new RouteEvent
                {
                    Type = RouteEventType.RouteCargoDelivered, UT = ut, RouteId = route.Id,
                    RouteCycleId = cycleId, RouteStopIndex = stop
                });
        }

        public void Dispose()
        {
            RouteOrchestrator.LoopUnitBodyInfoForTesting = null;
            RouteOrchestrator.LoopUnitResolverForTesting = null;
            RouteOrchestrator.DeliveryRowEmitterForTesting = null;
            Ledger.ResetForTesting();
            MissionStore.ResetForTesting();
            RouteEventLog.ResetForTesting();
            RouteStore.ResetForTesting();
            RecordingStore.ResetForTesting();
            ResourceTransferability.ResetForTesting();
            GhostPlaybackLogic.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        internal sealed class Bodies : IBodyInfo
        {
            public double KerbinRadius = 600000.0;
            public double RotationPeriod(string body) => body == "Kerbin" ? 21549.425 : double.NaN;
            public double OrbitPeriod(string body) => double.NaN;
            public string ReferenceBodyName(string body) => null;
            public double SoiRadius(string body) => 8.4e7;
            public double Radius(string body) => KerbinRadius;
            public double OrbitalVelocity(string body) => 9285.0;
            public double GravParameter(string body) => 3.5316e12;
            public bool TryGetVesselOrbit(uint pid, string guid, out double period, out string body)
            {
                period = double.NaN;
                body = null;
                return false;
            }
        }

        private sealed class OpenEnv : IRouteRuntimeEnvironment
        {
            public bool TryResolveEndpoint(RouteEndpoint endpoint, out string reason) { reason = ""; return true; }
            public bool TryResolveEndpointVessel(RouteEndpoint endpoint, out Vessel vessel, out string reason) { vessel = null; reason = ""; return true; }
            public bool OriginHasCargo(Route route, out string lacking, out double shortfall) { lacking = ""; shortfall = 0.0; return true; }
            public bool DestinationHasCapacity(Route route, out string full) { full = ""; return true; }
            public bool RouteHasValidSourcesInErs(Route route) => true;
        }

        private static readonly OpenEnv Env = new OpenEnv();

        /// <summary>The relay's tree committed and its route stored, as a save written before the
        /// docked wait was left out holds it.</summary>
        private static Route StoreRelay(RouteStatus status, int cadence = 1, Action<RecordingTree> change = null)
        {
            RecordingTree tree = StructureListBdockFixtureTests.LoadFixtureTrees("rover-relay-c-recorded", -1)
                .Single(t => t.Id == RoverRelayCOracleTests.TreeId);
            change?.Invoke(tree);
            foreach (Recording rec in tree.Recordings.Values)
                RecordingStore.AddCommittedInternal(rec);
            RecordingStore.CommittedTrees.Add(tree);
            RouteAnalysisResult analysis = RouteAnalysisEngine.AnalyzeTree(tree, RouteAnalysisLogMode.Quiet);
            Route route = RouteBuilder.BuildRoute(analysis, tree, RouteTrimTests.Inputs(cadence * Recorded),
                Game.Modes.SANDBOX, idFactory: () => "relay-c", initialStatus: status,
                allowIntervalBelowTransit: true).Route;
            Assert.NotNull(route);
            Assert.Equal(Recorded, route.TransitDuration, 3);
            Assert.False(route.HasCutRun);
            route.CadenceMultiplier = cadence;
            route.DispatchInterval = cadence * route.TransitDuration;
            route.LoopAnchorUT = Anchor;
            RouteStore.AddRoute(route);
            return route;
        }

        private static void Tick(double from, double to, double step = 1.0)
        {
            for (double ut = from; ut <= to + 1e-9; ut += step)
                RouteOrchestrator.Tick(ut, Env);
        }

        // The windows flown: a run is dispatched at its first dock (the pickup at B, stop 0) and
        // delivers at its second (A, stop 1).
        private static List<RouteEvent> Windows()
        {
            return RouteEventLog.Events.Where(e => e.Type == RouteEventType.RouteDispatched
                || e.Type == RouteEventType.RouteCargoDelivered).ToList();
        }

        private static int StopOf(RouteEvent e)
        {
            return e.Type == RouteEventType.RouteDispatched ? 0 : e.RouteStopIndex;
        }

        // The instants the flown windows belong to, rounded to 0.01 s.
        private static string Flown()
        {
            return string.Join(" ", Windows().Select(e =>
                StopOf(e) + "@" + e.RunUT.ToString("0.00", CultureInfo.InvariantCulture)));
        }

        private static string Expected(params double[] stopZeroThenOne)
        {
            return string.Join(" ", stopZeroThenOne.Select((ut, i) =>
                (i % 2) + "@" + ut.ToString("0.00", CultureInfo.InvariantCulture)));
        }

        // ------------------------------------------------------------------
        // A running route
        // ------------------------------------------------------------------

        // catches: the switch cutting short the run that was flying at the load, a delivery lost
        // or doubled around it, or the later runs still waiting docked. Loaded 10 s into a run:
        // that run docks at 44.38 and 162.74 s after its launch, every later one at 116.02 s.
        [Fact]
        public void RunningRoute_TheRunUnderWayEndsOnTheOldTiming_ThenEveryRunIsShorter()
        {
            Route route = StoreRelay(RouteStatus.Active);

            Tick(Anchor + 10.0, Anchor + 160.0);
            Assert.False(route.HasCutRun);
            Assert.Equal(Expected(Anchor + FirstDock), Flown());

            Tick(Anchor + 161.0, Anchor + 520.0);

            double launch = Anchor + Recorded;
            Assert.Equal(Cut, route.RunLengthSeconds, 3);
            Assert.Equal(Cut, route.RunSeconds, 3);
            Assert.Equal(Cut, route.DispatchInterval, 3);
            Assert.Equal(Recorded, route.TransitDuration, 3);
            Assert.Equal(launch, route.LoopAnchorUT, 3);
            Assert.Equal(Expected(
                Anchor + FirstDock, launch,
                launch + FirstDock, launch + Cut,
                launch + Cut + FirstDock, launch + 2 * Cut,
                launch + 2 * Cut + FirstDock, launch + 3 * Cut), Flown());
            Assert.Equal(4, route.CompletedCycles);
            Assert.Equal(0, route.SkippedCycles);
            Assert.Single(logLines, l => l.Contains("[Route]") && l.Contains("Route run length: route relay-c recorded=")
                && l.Contains("site=running"));
        }

        // catches: the ghost jumping at the switch: the clock reads the same recorded instant
        // just before and just after it.
        [Fact]
        public void RunningRoute_TheGhostDoesNotJumpAtTheSwitch()
        {
            Route route = StoreRelay(RouteStatus.Active);
            Tick(Anchor + 10.0, Anchor + 162.0);
            double ut = Anchor + 163.0;
            LoopUnit before = RouteOrchestrator.ResolveLoopUnit(route, ut).Value;
            if (route.HasCutRun)
                throw new InvalidOperationException("switched before the tick under test");
            RouteLoopClock.TryGetRouteLoopState(before, ut, out double was, out _, out _);

            RouteOrchestrator.Tick(ut, Env);

            Assert.True(route.HasCutRun);
            LoopUnit after = RouteOrchestrator.ResolveLoopUnit(route, ut).Value;
            Assert.True(GhostPlaybackLogic.CarriesStaticCuts(after));
            RouteLoopClock.TryGetRouteLoopState(after, ut, out double now, out long cycle, out _);
            Assert.Equal(was, now, 6);
            Assert.Equal(0, cycle);
        }

        // catches: a switch in the middle of a later run (its first dock already flown would fly
        // again), or one that drops the dock a coarse tick still owes. Ticks 70 s apart.
        [Theory]
        [InlineData(70.0)]
        [InlineData(97.0)]
        [InlineData(400.0)]
        public void CoarseTicks_NoDeliveryIsLostOrDoubled(double step)
        {
            Route route = StoreRelay(RouteStatus.Active);
            double end = Anchor + 6000.0;
            Tick(Anchor + 10.0, end, step);
            Tick(end, end);

            // Whatever tick the switch came at, the two docks alternate, every run is wholly on
            // one timing, and the next run starts where the last one ended.
            List<RouteEvent> rows = Windows();
            Assert.True(rows.Count > 60, "only " + rows.Count + " windows");
            double launch = Anchor;
            bool cut = false;
            for (int i = 0; i + 1 < rows.Count; i += 2)
            {
                Assert.Equal(0, StopOf(rows[i]));
                Assert.Equal(1, StopOf(rows[i + 1]));
                Assert.Equal(launch + FirstDock, rows[i].RunUT, 2);
                double run = rows[i + 1].RunUT - launch;
                Assert.True(!cut || Math.Abs(run - Cut) < 0.01, "back on the old timing at " + launch);
                cut |= Math.Abs(run - Cut) < 0.01;
                Assert.Equal(cut ? Cut : Recorded, run, 2);
                launch = rows[i + 1].RunUT;
            }
            Assert.True(cut && route.HasCutRun);
        }

        // catches: a longer interval lost (ruling O8: the same multiple), or the wait between runs
        // not shortened with the run.
        [Fact]
        public void RunningRoute_KeepsItsMultiple()
        {
            Route route = StoreRelay(RouteStatus.Active, cadence: 3);
            // First seen parked between two runs: nothing is on the way, so it switches there.
            Tick(Anchor + 200.0, Anchor + 200.0);

            Assert.Equal(3, route.CadenceMultiplier);
            Assert.Equal(3 * Cut, route.DispatchInterval, 3);
            Assert.Equal(Anchor + 3 * Cut, route.LoopAnchorUT, 3);
            string before = Flown();
            Tick(Anchor + 201.0, Anchor + 3 * Cut + 130.0);
            Assert.Equal((before + " " + Expected(Anchor + 3 * Cut + FirstDock, Anchor + 4 * Cut)).Trim(), Flown());
        }

        // catches: an extra delivery at the load itself (ruling O8).
        [Fact]
        public void LoadedRoute_DeliversNothingAtTheLoad()
        {
            Route route = StoreRelay(RouteStatus.Active);
            for (int i = 0; i < route.Stops.Count; i++)
                route.Stops[i].LastFiredCycleIndex = 9;
            route.LastObservedLoopCycleIndex = 9;
            route.CompletedCycles = 10;
            // Twenty seconds into run 10.
            double ut = Anchor + 10 * Recorded + 20.0;
            Tick(ut, ut + 20.0);
            Assert.Equal("", Flown());
        }

        // ------------------------------------------------------------------
        // A route with no run on the way
        // ------------------------------------------------------------------

        // catches: a paused route keeping the long run until its first run after Activate, or its
        // status or cursors moved by the switch.
        [Fact]
        public void PausedRoute_SwitchesAtOnce_AndRunsShortFromItsActivation()
        {
            Route route = StoreRelay(RouteStatus.Paused);
            Tick(9000.0, 9001.0);
            Assert.Equal(Cut, route.RunLengthSeconds, 3);
            Assert.Equal(RouteStatus.Paused, route.Status);
            Assert.Equal(Anchor, route.LoopAnchorUT);
            Assert.Equal(-1, route.LastObservedLoopCycleIndex);
            Assert.Single(logLines, l => l.Contains("Route run length: route relay-c") && l.Contains("site=paused"));

            Assert.True(RouteOrchestrator.TryActivate(route, 9100.0));
            Tick(9101.0, 9100.0 + 2 * Cut + 1.0);
            Assert.Equal(Expected(9100.0 + FirstDock, 9100.0 + Cut, 9100.0 + Cut + FirstDock, 9100.0 + 2 * Cut), Flown());
        }

        // catches: Send once flying a run of the old length, or more than one run.
        [Fact]
        public void SendOnce_FliesOneShortRun()
        {
            Route route = StoreRelay(RouteStatus.Paused);
            Assert.True(RouteOrchestrator.TrySendOneCycleNow(route, 9100.0));
            Assert.Equal(Cut, route.RunLengthSeconds, 3);
            Tick(9101.0, 9500.0);
            Assert.Equal(Expected(9100.0 + FirstDock, 9100.0 + Cut), Flown());
            Assert.Equal(RouteStatus.Paused, route.Status);
        }

        // catches: a send that was paused between its docks losing its second dock, or flying it
        // on the new timing.
        [Fact]
        public void PausedMidRun_WaitsForThatRunToEnd()
        {
            Route route = StoreRelay(RouteStatus.Active);
            Tick(Anchor + 10.0, Anchor + 60.0);
            Assert.True(RouteOrchestrator.IsRunUnderWay(route));
            route.Status = RouteStatus.Paused;
            Tick(Anchor + 61.0, Anchor + 70.0);
            Assert.False(route.HasCutRun);
        }

        // catches: the run length written while the loop cannot take the cuts: the game would show
        // 116 s and play 162.74 s. The dry build answers once per loop, not every tick.
        [Fact]
        public void LoopThatRefusesTheCuts_KeepsTheRecordedRun()
        {
            Route route = StoreRelay(RouteStatus.Active);
            LoopUnit plain = RouteOrchestrator.ResolveLoopUnit(route, Anchor + 1.0).Value;
            Assert.Null(plain.LoiterCuts);
            RouteOrchestrator.LoopUnitResolverForTesting = (r, ut) => plain;
            Tick(Anchor + 10.0, Anchor + 700.0);
            Assert.False(route.HasCutRun);
            Assert.Equal(Recorded, route.DispatchInterval, 3);
            Assert.Single(logLines, l => l.Contains("dry loop build refuses the docked stay cuts"));
        }

        // catches: a route that keeps the short run after its loop stopped taking the cuts.
        [Fact]
        public void CutsRefusedLater_GoesBackToTheRecordedRun()
        {
            Route route = StoreRelay(RouteStatus.Paused);
            LoopUnit plain = RouteOrchestrator.ResolveLoopUnit(route, Anchor + 1.0).Value;
            Tick(9000.0, 9000.0);
            Assert.True(route.HasCutRun);

            RouteOrchestrator.LoopUnitResolverForTesting = (r, ut) => plain;
            route.StaySwitch = null; // a load
            Tick(9001.0, 9001.0);
            Assert.False(route.HasCutRun);
            Assert.Equal(Recorded, route.DispatchInterval, 3);
        }

        // catches: a body that does not resolve yet read as "nothing to leave out" for good.
        [Fact]
        public void BodyNotLoadedYet_TriesAgain()
        {
            var bodies = new Bodies { KerbinRadius = double.NaN };
            RouteOrchestrator.LoopUnitBodyInfoForTesting = bodies;
            Route route = StoreRelay(RouteStatus.Paused);
            Tick(9000.0, 9000.0);
            Assert.Null(route.StayCutPlan);
            Assert.False(route.HasCutRun);
            bodies.KerbinRadius = 600000.0;
            Tick(9001.0, 9001.0);
            Assert.True(route.HasCutRun);
        }

        // ------------------------------------------------------------------
        // A docked pair that drives
        // ------------------------------------------------------------------

        // catches: cutting a stay in which the docked pair drove, so the ghost jumps to where the
        // drive ended. The fixture's own pair settles half a metre and is cut (every cell above).
        [Fact]
        public void DockedPairThatDrives_KeepsItsStay()
        {
            Route route = StoreRelay(RouteStatus.Active, change: tree =>
            {
                Recording docked = tree.Recordings[RoverRelayCOracleTests.PickupRecordingId];
                foreach (TrackSection s in docked.TrackSections)
                {
                    for (int i = 0; i < s.frames.Count; i++)
                    {
                        TrajectoryPoint p = s.frames[i];
                        // 5 m north and back around the middle of the stay.
                        if (p.ut > 175.0 && p.ut < 190.0)
                            p.latitude += 5.0 / (600000.0 * Math.PI / 180.0);
                        s.frames[i] = p;
                    }
                }
            });
            Tick(Anchor + 10.0, Anchor + 700.0);
            Assert.False(route.HasCutRun);
            Assert.Equal(Recorded, route.DispatchInterval, 3);
            RouteKeptStay kept = Assert.Single(route.StayCutPlan.Kept);
            Assert.Equal(RouteStayCuts.KeptMoved, kept.Reason);
            Assert.InRange(kept.Stay.MovedMeters, 4.4, 5.6);
            Assert.Single(logLines, l => l.Contains("Docked stay cuts: id=relay-c") && l.Contains("moved-while-docked moved="));
        }

        // ------------------------------------------------------------------
        // Saves
        // ------------------------------------------------------------------

        // catches: the run length not saved, written for a route that plays its recorded run, or
        // a damaged value taken as it is.
        [Fact]
        public void RunLength_IsSavedOnlyWhileARunIsCut()
        {
            Route route = StoreRelay(RouteStatus.Paused);
            var node = new ConfigNode("ROUTE");
            route.SerializeInto(node);
            Assert.False(node.HasValue("runLength"));
            Assert.False(Route.DeserializeFrom(node).HasCutRun);

            Tick(9000.0, 9000.0);
            node = new ConfigNode("ROUTE");
            route.SerializeInto(node);
            Route back = Route.DeserializeFrom(node);
            Assert.Equal(route.RunLengthSeconds, back.RunLengthSeconds);
            Assert.Equal(route.DispatchInterval, back.DispatchInterval);

            foreach (string bad in new[] { "-3", "0", "162.75", "NaN" })
            {
                node.SetValue("runLength", bad);
                back = Route.DeserializeFrom(node);
                Assert.False(back.HasCutRun, bad);
                if (bad != "NaN")
                    Assert.Equal(back.TransitDuration, back.DispatchInterval);
            }
        }

        // catches: going back in time to a save from before the switch leaving the loop on the
        // new timing with the save's cursors (they count the old one), so runs are lost or fly
        // twice. The kept route goes back to the recorded run, ends the run it was flying there
        // and moves again.
        [Fact]
        public void GoingBackBeforeTheSwitch_ReplaysTheSameRuns()
        {
            Route route = StoreRelay(RouteStatus.Active);
            Tick(Anchor + 10.0, Anchor + 60.0);
            var node = new ConfigNode("ROUTE");
            route.SerializeInto(node);
            Route saved = Route.DeserializeFrom(node);
            double saveUT = Anchor + 60.0;
            Tick(Anchor + 61.0, Anchor + 520.0);
            string first = Flown();
            Assert.True(route.HasCutRun);

            RouteEventLog.RetireFutureRouteActionsAtRewind(saveUT, out _);
            int restored = RouteLoadReconcile.RestoreLoopPositionFromSave(
                new List<Route> { route }, new List<Route> { saved }, saveUT, saveUT, out int changed, out _);

            Assert.Equal(1, restored);
            Assert.Equal(0, changed);
            Assert.False(route.HasCutRun);
            Assert.Equal(Recorded, route.DispatchInterval, 3);
            Assert.Equal(Anchor, route.LoopAnchorUT);
            Tick(Anchor + 61.0, Anchor + 520.0);
            Assert.Equal(first, Flown());
        }

        // catches: a route whose interval the player changed after the save losing that change.
        [Fact]
        public void GoingBack_KeepsAnEditMadeAfterTheSave()
        {
            Route route = StoreRelay(RouteStatus.Paused);
            var node = new ConfigNode("ROUTE");
            route.SerializeInto(node);
            Route saved = Route.DeserializeFrom(node);
            Tick(9000.0, 9000.0);
            Assert.True(RouteCadence.ApplyMultiplier(route, 2, 9000.0));
            Assert.Equal(2 * Cut, route.DispatchInterval, 3);

            RouteLoadReconcile.RestoreLoopPositionFromSave(
                new List<Route> { route }, new List<Route> { saved }, 8000.0, 8000.0, out int changed, out _);
            Assert.Equal(1, changed);
            Assert.Equal(Cut, route.RunLengthSeconds, 3);
            Assert.Equal(2 * Cut, route.DispatchInterval, 3);
        }

        // catches: warp catch-up timing the runs of a skipped stretch by the recorded length.
        [Fact]
        public void WarpOverManyRuns_FliesEachAtItsShortTiming()
        {
            Route route = StoreRelay(RouteStatus.Paused);
            Assert.True(RouteOrchestrator.TryActivate(route, 9100.0));
            Tick(9100.0 + 20 * Cut + 1.0, 9100.0 + 20 * Cut + 1.0);
            var expected = new List<double>();
            for (int k = 0; k < 20; k++)
            {
                expected.Add(9100.0 + k * Cut + FirstDock);
                expected.Add(9100.0 + (k + 1) * Cut);
            }
            Assert.Equal(Expected(expected.ToArray()), Flown());
        }
    }
}
