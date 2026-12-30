using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Parsek.Logistics;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests.LoopRules
{
    // A supply route turns its path at each dock (owner, 2026-12-27): it flies on to the next station as soon as that stands
    // where the path, turned with the station the ship leaves, ends, where that is sooner than whole laps or circling and keeps
    // the ship docked no longer.
    [Collection("Sequential")]
    public class RouteTurnedAfterDockTests : IDisposable
    {
        private LoopWorld world;
        private readonly ITestOutputHelper output;
        private readonly List<string> lines = new List<string>();
        private readonly Endpoints endpoints = new Endpoints();

        public RouteTurnedAfterDockTests(ITestOutputHelper output)
        {
            this.output = output;
            LoopFlight.ResetProduct();
            world = LoopWorld.Stock();
            RouteOrchestrator.FreezeCatchUpClockForTesting();
        }

        public void Dispose()
        {
            MissionLoopUnitBuilder.KeepsRecordedPlacesForTesting = false;
            RouteOrchestrator.LoopUnitBodyInfoForTesting = null;
            RouteOrchestrator.DeliveryRowEmitterForTesting = null;
            RouteOrchestrator.OriginDebitApplierForTesting = null;
            RouteOrchestrator.SetClockRate(1.0);
            RouteEventLog.ResetForTesting();
            world.Dispose();
            LoopFlight.ResetProduct();
            ParsekLog.ResetTestOverrides();
        }

        private sealed class Endpoints : IRouteRuntimeEnvironment
        {
            internal bool Full;

            public bool TryResolveEndpoint(RouteEndpoint endpoint, out string reason) { reason = ""; return true; }
            public bool TryResolveEndpointVessel(RouteEndpoint endpoint, out Vessel vessel, out string reason) { vessel = null; reason = ""; return true; }
            public bool OriginHasCargo(Route route, out string lacking, out double shortfall) { lacking = ""; shortfall = 0.0; return true; }
            public bool DestinationHasCapacity(Route route, out string full) { full = Full ? "LiquidFuel" : ""; return !Full; }
            public bool RouteHasValidSourcesInErs(Route route) => true;
        }

        private static string F(double v) => v.ToString("F1", CultureInfo.InvariantCulture);

        private LoopFlight Play(string name)
        {
            bool minor = name.StartsWith("zore", StringComparison.Ordinal), outer = name.StartsWith("slate", StringComparison.Ordinal);
            if (minor || outer)
            {
                world.Dispose();
                world = minor ? MinorPlanetsTable.World() : OuterPlanetsTable.World();
                step = 100.0;
            }
            LoopFlight f = minor ? ForgedFlights.Play(world, MinorPlanetsFlights.Make(world, name), true)
                : outer ? ForgedFlights.Play(world, OuterPlanetsFlights.Make(world, name), true) : ForgedFlights.Play(world, name, true);
            Assert.True(f.Refusal == null, f.Refusal);
            return f;
        }

        private LoopFlight Play(params Stop[] stops)
        {
            LoopFlight f = ForgedFlights.Play(world, FlightForge.Forge(world, ForgedFlights.FromUT, stops), true);
            Assert.True(f.Refusal == null, f.Refusal);
            return f;
        }

        private struct Run
        {
            public long Cycle;
            public double LaunchUT, EndUT, DockedSeconds;
            public LadderLaunch Ladder;
        }

        private static List<Run> Runs(LoopFlight f, int count)
        {
            var runs = new List<Run>();
            foreach (LaunchTable.Launch at in LaunchTable.First(f.Unit, count))
            {
                Assert.True(f.Unit.Launches.StationLadder.TryGetLadderLaunch(at.Cycle, out LadderLaunch ladder));
                Assert.True(f.Unit.Launches.TryGetEventUT(at.Cycle, f.Unit.SpanEndUT, out double end));
                double docked = 0.0;
                foreach (MissionTripStop stop in f.Trip().Stops.Where(s => s.UndockUT < f.Unit.SpanEndUT))
                {
                    Assert.True(f.Unit.Launches.TryGetEventUT(at.Cycle, stop.DockUT, out double from));
                    Assert.True(f.Unit.Launches.TryGetEventUT(at.Cycle, stop.UndockUT, out double to));
                    docked += to - from;
                }
                runs.Add(new Run { Cycle = at.Cycle, LaunchUT = at.UT, EndUT = end, DockedSeconds = docked, Ladder = ladder });
            }
            return runs;
        }

        // catches: a route that waits whole laps docked, or circles, where a path turned at the dock is there sooner, and one
        // whose turned path costs a launch time in flight or time docked.
        [Theory]
        [InlineData("kerbin-three-stations")]
        [InlineData("kerbin-station-and-back")]
        [InlineData("kerbin-station-long-stay")]
        [InlineData("slate-station-long-stay")]
        [InlineData("zore-three-stations")]
        public void TurnedAtTheDock_NoRunAndNoStopGetsLonger(string name)
        {
            LoopFlight f = Play(name);
            Assert.NotNull(f.Unit.RelaunchSchedule.LadderAfterDock);
            List<Run> turned = Runs(f, 30);
            var flown = turned.Where(r => r.Ladder.TurnedWaits != null).ToList();
            Assert.InRange(flown.Count, 3, 30);
            Assert.All(flown, r => Assert.InRange(Math.Abs(double.IsNaN(r.Ladder.NextErrorSeconds) ? r.Ladder.ReturnErrorSeconds : r.Ladder.NextErrorSeconds), 0.0, 1.0));
            AuditResult audit = RuleAudit.Run(f, 8);
            Assert.True(audit.Worst(LoopEventKind.Dock) < 5.0 && audit.Worst(LoopEventKind.Undock) < 5.0 && audit.WorstJump < 10.0,
                F(audit.Worst(LoopEventKind.Dock)) + " " + F(audit.Worst(LoopEventKind.Undock)) + " " + F(audit.WorstJump));

            MissionLoopUnitBuilder.KeepsRecordedPlacesForTesting = true;
            LoopFlight.ForgetBuilds();
            f.Rebuild();
            Assert.Null(f.Unit.RelaunchSchedule.LadderAfterDock);
            List<Run> before = Runs(f, 60);
            int same = 0;
            foreach (Run now in turned)
            {
                int i = before.FindIndex(b => Math.Abs(b.LaunchUT - now.LaunchUT) < 1e-3 && b.Ladder.Rung == now.Ladder.Rung);
                if (i < 0)
                    continue;
                same++;
                Assert.True(now.EndUT <= before[i].EndUT + 1e-3, "launch " + now.Cycle + " takes longer");
                Assert.True(now.DockedSeconds <= before[i].DockedSeconds + 1e-3, "launch " + now.Cycle + " stays docked longer");
                if (now.Ladder.TurnedWaits == null)
                    Assert.Equal(before[i].EndUT, now.EndUT, 3);
            }
            Assert.InRange(same, 3, 30);
            double Gap(List<Run> r) => (r[29].LaunchUT - r[0].LaunchUT) / 29.0;
            output.WriteLine(name + ": " + F(Gap(before)) + " -> " + F(Gap(turned)) + " s between launches, " + flown.Count + " of 30 turned");
            Assert.True(Gap(turned) < Gap(before));
        }

        // catches: a launch flown where it was recorded that is drawn on the turned path of the others.
        [Fact]
        public void ALaunchThatGainsNothing_IsDrawnWhereItWas()
        {
            LoopFlight f = Play("kerbin-station-and-back");
            List<Run> runs = Runs(f, 12);
            Run plain = runs.First(r => r.Ladder.TurnedWaits == null), turned = runs.First(r => r.Ladder.TurnedWaits != null);
            Assert.False(f.Unit.Launches.TurnsItsPathAt(plain.LaunchUT + 1.0));
            Assert.True(f.Unit.Launches.TurnsItsPathAt(turned.LaunchUT + 1.0));
            var probe = new ReplayProbe(f);
            double[] at = Enumerable.Range(1, 19).Select(i => plain.LaunchUT + i * 0.05 * (plain.EndUT - plain.LaunchUT)).ToArray();
            List<Vector3d> Places() => at.Select(t => probe.Flight(t).First(g => g.Placed && !g.NextCopy).Pos).ToList();
            List<Vector3d> now = Places();
            f.Route.LadderBaseCycle = -1L;
            MissionLoopUnitBuilder.KeepsRecordedPlacesForTesting = true;
            LoopFlight.ForgetBuilds();
            f.Rebuild();
            // The same launch may have another number: fewer launches come before it.
            Assert.Contains(Runs(f, 24), r => Math.Abs(r.LaunchUT - plain.LaunchUT) < 1e-3);
            probe = new ReplayProbe(f);
            List<Vector3d> before = Places();
            for (int i = 0; i < at.Length; i++)
                Assert.True((now[i] - before[i]).magnitude < 0.01, F((now[i] - before[i]).magnitude) + " m at step " + i);
        }

        // catches: a turned path that ends beside a tilted station, timed as if it met it.
        [Theory]
        [InlineData(0.0, 60.0)]
        [InlineData(20.0, 0.0)]
        public void WhereNoTurnFits_TheRouteWaitsAsBefore_AndSaysWhy(double incB, double incC)
        {
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = lines.Add;
            LoopFlight f = Play(Stop.Station("A", "Kerbin", 150e3), Stop.Station("B", "Kerbin", 400e3, incB), Stop.Station("C", "Kerbin", 900e3, incC));
            List<Run> now = Runs(f, 5);
            Assert.All(now, r => Assert.Null(r.Ladder.TurnedWaits));
            Assert.Contains(lines, l => l.Contains("Route station ladder:") && l.Contains("afterDock=recorded-places (a turned path does not meet the next station)"));
            MissionLoopUnitBuilder.KeepsRecordedPlacesForTesting = true;
            LoopFlight.ForgetBuilds();
            ParsekLog.ResetRateLimitsForTesting();
            f.Rebuild();
            Assert.Equal(Runs(f, 5).Select(r => r.LaunchUT), now.Select(r => r.LaunchUT));
            Assert.Contains(lines, l => l.Contains("station ladder: base=") && l.Contains("afterDock=[none: it is told to keep the recorded places]"));
        }

        private readonly List<(int Stop, double UT, string Cycle)> paid = new List<(int, double, string)>();
        private readonly List<double> debits = new List<double>();

        private void PayOut()
        {
            RouteOrchestrator.LoopUnitBodyInfoForTesting = world.Bodies;
            RouteOrchestrator.OriginDebitApplierForTesting = (r, ut, e, due) =>
            {
                debits.Add(ut);
                return new RouteOrchestrator.OriginDebitOutcome { ActualDebited = new Dictionary<string, double>(due.Resources), OriginVesselPid = 77u };
            };
            RouteOrchestrator.DeliveryRowEmitterForTesting = (r, ut, e, cycleId, stop, bump) =>
            {
                paid.Add((stop, ut, cycleId));
                RouteEventLog.Add(new RouteEvent { Type = RouteEventType.RouteCargoDelivered, UT = ut, RouteId = r.Id, RouteCycleId = cycleId, RouteStopIndex = stop });
            };
            RouteEventLog.ResetForTesting();
        }

        private double step = 20.0;

        private void Ticks(double from, double to)
        {
            RouteOrchestrator.SetClockRate(1000.0);
            for (double ut = from; ut < to; ut += step)
            {
                world.ClockUT = ut;
                RouteOrchestrator.Tick(ut, endpoints);
            }
        }

        private void SaveAndLoad(LoopFlight f, double ut, Action<ConfigNode> change = null)
        {
            var node = new ConfigNode("ROUTE");
            RouteCodec.SerializeInto(f.Route, node);
            change?.Invoke(node);
            f.Route = RouteCodec.DeserializeFrom(node);
            Assert.NotNull(f.Route);
            RouteStore.ResetForTesting();
            RouteStore.AddRoute(f.Route);
            LoopFlight.ForgetBuilds();
            world.ClockUT = ut;
        }

        private static GhostPlaybackLogic.LoopUnit UnitNow(LoopFlight f, double ut)
        {
            GhostPlaybackLogic.LoopUnit? unit = RouteOrchestrator.ResolveLoopUnit(f.Route, ut);
            Assert.True(unit.HasValue);
            return unit.Value;
        }

        private static double[] DocksOf(LoopFlight f, in GhostPlaybackLogic.LoopUnit unit, long cycle)
        {
            GhostPlaybackLogic.LoopUnit u = unit;
            return f.Route.Stops.Select(s =>
            {
                double dock = s.RecordedDockUT > 0.0 ? s.RecordedDockUT : f.Route.RecordedDockUT;
                Assert.True(u.Launches.TryGetEventUT(cycle, dock, out double at));
                return at;
            }).ToArray();
        }

        // catches: the update that changes the times of a run under way, or that pays a stop twice or not at all. The run in the
        // air ends as it was launched; the launch announced after it keeps its time; every later stop is paid once, when the ship is there.
        [Theory]
        [InlineData("zore-three-stations", 0.1)]
        [InlineData("zore-three-stations", 0.6)]
        [InlineData("kerbin-station-and-back", 0.5)]
        [InlineData("slate-station-long-stay", 0.3)]
        [InlineData("slate-station-long-stay", 0.8)]
        public void ARouteUnderWayWhenTheGameIsUpdated_EndsItsRunOnItsOldTimes_ThenTurns(string name, double share)
        {
            MissionLoopUnitBuilder.KeepsRecordedPlacesForTesting = true;
            LoopFlight f = Play(name);
            PayOut();
            GhostPlaybackLogic.LoopUnit old = UnitNow(f, f.NowUT);
            LaunchTable.Launch second = LaunchTable.First(old, 2)[1];
            double[] first = DocksOf(f, old, 0), flown = DocksOf(f, old, second.Cycle);
            Assert.True(old.Launches.TryGetEventUT(second.Cycle, old.SpanEndUT, out double end));
            double update = second.UT + share * (end - second.UT);
            Ticks(f.NowUT, update);
            Assert.Equal(first.Length + flown.Count(d => d < update - step), paid.Count);
            LaunchTable.Launch announced = LaunchTable.First(UnitNow(f, update), 1, end)[0];

            // The new build loads the save.
            MissionLoopUnitBuilder.KeepsRecordedPlacesForTesting = false;
            SaveAndLoad(f, update);
            GhostPlaybackLogic.LoopUnit unit = UnitNow(f, update);
            Assert.NotNull(unit.RelaunchSchedule.LadderAfterDock);
            Assert.Equal(flown, DocksOf(f, unit, second.Cycle));
            Assert.False(unit.Launches.TurnsItsPathAt(update));
            Assert.Equal(announced.UT, LaunchTable.First(unit, 1, end)[0].UT, 3);

            double stop = end + 8.0 * (end - second.UT);
            Ticks(update, stop);
            unit = UnitNow(f, stop);
            var due = first.Concat(flown).ToList();
            var turned = 0;
            for (long c = second.Cycle + 1; unit.Launches.LaunchUT(c) < stop; c++)
            {
                double[] docks = DocksOf(f, unit, c);
                due.AddRange(docks.Where(d => d < stop - step));
                Assert.True(unit.Launches.StationLadder.TryGetLadderLaunch(c, out LadderLaunch l));
                turned += l.TurnedWaits != null ? 1 : 0;
            }
            output.WriteLine(name + ": " + paid.Count + " stops paid, " + turned + " runs turned");
            Assert.True(turned > 0, "none of the later launches is turned");
            Assert.True(due.Count > first.Length + flown.Length + 3, due.Count + " docks due");
            Assert.True(due.Count == paid.Count, due.Count + " docks, paid " + paid.Count);
            for (int i = 0; i < due.Count; i++)
                Assert.InRange(paid[i].UT, due[i] - 1.0, due[i] + 2.0 * step);
            Assert.Equal(paid.Count, paid.Select(p => (p.Cycle, p.Stop)).Distinct().Count());
            Assert.Equal(paid.Select(p => p.Cycle).Distinct().Count(), debits.Count);
        }

        // catches: a turned run that is on another clock after a load, and a save that a 1.0.6 build cannot read: it does not
        // know the turned waits, takes the stay as recorded and still loads the route.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ATurnedRunUnderWay_IsKeptOverALoad_AndAnOlderBuildStillReadsIt(bool olderBuild)
        {
            LoopFlight f = Play("kerbin-three-stations");
            PayOut();
            GhostPlaybackLogic.LoopUnit unit = UnitNow(f, f.NowUT);
            Run turned = Runs(f, 12).First(r => r.Ladder.TurnedWaits != null);
            double[] docks = DocksOf(f, unit, turned.Cycle);
            double now = docks[0] + 0.5 * turned.DockedSeconds;
            Ticks(f.NowUT, now);
            unit = UnitNow(f, now);
            Assert.Equal(docks, DocksOf(f, unit, turned.Cycle));
            Assert.Equal(turned.Cycle, f.Route.LadderBaseCycle);
            int before = paid.Count;

            ConfigNode saved = null;
            SaveAndLoad(f, now, node =>
            {
                saved = node.CreateCopy();
                foreach (ConfigNode wait in node.GetNodes("LADDER_WAIT"))
                    if (olderBuild)
                        wait.RemoveValue("turned");
            });
            Assert.Contains(saved.GetNodes("LADDER_WAIT"), w => w.GetValue("turned") == "True");
            if (olderBuild)
            {
                MissionLoopUnitBuilder.KeepsRecordedPlacesForTesting = true;
                unit = UnitNow(f, now);
                Assert.True(unit.Launches.StationLadder.TryGetLadderLaunch(turned.Cycle, out LadderLaunch asRecorded));
                Assert.Equal(turned.LaunchUT, asRecorded.LaunchUT);
                Assert.Null(asRecorded.TurnedWaits);
                return;
            }
            unit = UnitNow(f, now);
            Assert.True(unit.Launches.TurnsItsPathAt(now));
            Assert.Equal(docks, DocksOf(f, unit, turned.Cycle));
            Ticks(now, docks[1] + 3.0 * step);
            Assert.Equal(before + 1, paid.Count);
            Assert.InRange(paid[before].UT, docks[1] - 1.0, docks[1] + 2.0 * step);
        }

        // catches: a route that flies its turned path to a station that is not there, or that loses its times while it holds.
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void TheNextStationAway_TheRouteHolds_AndGoesOnWhenItIsBack(bool moved)
        {
            LoopFlight f = Play("kerbin-three-stations");
            PayOut();
            Ticks(f.NowUT, f.NowUT + 40000.0);
            double away = f.NowUT + 40000.0;
            uint pid = world.StationPids.OrderByDescending(p => world.StationOrbit(p).semiMajorAxis).First();
            OrbitSegment there = world.StationOrbit(pid), higher = there;
            higher.semiMajorAxis *= 1.3;
            world.RemoveStation(pid);
            if (moved)
                world.AddStation(pid, null, "moved", higher);
            Ticks(away, away + 30000.0);
            Assert.True(RouteStationOrbitGate.TryGetHold(f.Route, out _, out _, out _));
            int while_ = paid.Count;
            Ticks(away + 30000.0, away + 60000.0);
            Assert.Equal(while_, paid.Count);
            world.RemoveStation(pid);
            world.AddStation(pid, null, "back", there);
            Ticks(away + 60000.0, away + 160000.0);
            Assert.False(RouteStationOrbitGate.TryGetHold(f.Route, out _, out _, out _));
            Assert.True(paid.Count > while_ + 4);
            Assert.Equal(paid.Count, paid.Select(p => (p.Cycle, p.Stop)).Distinct().Count());
        }

        // catches: runs that overlap, or that leave sooner than the player asked for, now that a run is over sooner.
        [Theory]
        [InlineData(1.0)]
        [InlineData(6.0)]
        public void OneShipAtATime_AndThePlayersInterval_AreKept(double runs)
        {
            LoopFlight f = Play("kerbin-three-stations");
            f.Route.DispatchInterval = runs * f.Route.RunSeconds;
            f.Mission = RouteBackingMission.BuildMission(f.Route, f.NowUT);
            LoopFlight.ForgetBuilds();
            f.Rebuild();
            List<Run> all = Runs(f, 20);
            Assert.Contains(all, r => r.Ladder.TurnedWaits != null);
            for (int i = 1; i < all.Count; i++)
            {
                Assert.True(all[i].LaunchUT >= all[i - 1].EndUT - 1e-3, "launch " + i + " leaves before the run before it is over");
                Assert.True(all[i].LaunchUT - all[i - 1].LaunchUT >= f.Route.DispatchInterval - 1e-3);
            }
        }

        // A few seconds of burn of the station: its orbit is as much wider from ut on, and it is where it was then.
        private void PushStation(uint pid, double metres, double ut, double tiltDegrees = 0.0)
        {
            OrbitSegment orbit = world.StationOrbit(pid);
            orbit.meanAnomalyAtEpoch = (orbit.meanAnomalyAtEpoch
                + Math.Sqrt(world[orbit.bodyName].gravParameter / Math.Pow(orbit.semiMajorAxis, 3)) * (ut - orbit.epoch)) % (2.0 * Math.PI);
            orbit.epoch = ut;
            orbit.semiMajorAxis += metres;
            orbit.inclination += tiltDegrees;
            world.RemoveStation(pid);
            world.AddStation(pid, null, "pushed", orbit);
        }

        // A supply flight with its second launch or a later one, which waits for a good while at each of its docks.
        private sealed class Tour
        {
            public LoopFlight Flight;
            public double LaunchUT, EndUT;
            // Of that launch. NaN: it ends there.
            public double[] Docks, Undocks;
            // The station the flight starts at, then those of its stops.
            public uint[] Pids;

            // "dock1": a third into its stay at the second stop; "way1": a third into the way there.
            public double At(string place)
            {
                int stop = place[place.Length - 1] - '0';
                double from = place.StartsWith("dock", StringComparison.Ordinal) ? Docks[stop] : stop == 0 ? LaunchUT + 30.0 : Undocks[stop - 1];
                return from + 0.3 * ((place.StartsWith("dock", StringComparison.Ordinal) ? Undocks[stop] : Docks[stop]) - from);
            }
        }

        private Tour Fly(string name)
        {
            Stop a = Stop.Station("A", "Kerbin", 150e3), b = Stop.Station("B", "Kerbin", 400e3), c = Stop.Station("C", "Kerbin", 900e3);
            LoopFlight f = name == "abca" ? Play(a, b, c, Stop.Again("A")) : name == "abab" ? Play(a, b, Stop.Again("A"), Stop.Again("B")) : Play(name);
            bool betweenMoons = !name.StartsWith("ab", StringComparison.Ordinal);
            if (betweenMoons)
                step = 997.0;
            PayOut();
            GhostPlaybackLogic.LoopUnit unit = f.Unit;
            double Event(long cycle, double recordedUT)
            {
                Assert.True(unit.Launches.TryGetEventUT(cycle, recordedUT, out double ut));
                return ut;
            }
            List<MissionTripStop> stops = f.Trip().Stops.ToList();
            bool EndsAt(MissionTripStop s) => s.UndockUT > unit.SpanEndUT - 1.0;
            LaunchTable.Launch launch = LaunchTable.First(unit, 40).Skip(1).First(l => stops.All(
                s => betweenMoons || EndsAt(s) || Event(l.Cycle, s.UndockUT) - Event(l.Cycle, s.DockUT) > 300.0));
            return new Tour
            {
                Flight = f, LaunchUT = launch.UT, EndUT = Event(launch.Cycle, unit.SpanEndUT),
                Docks = stops.Select(s => Event(launch.Cycle, s.DockUT)).ToArray(),
                Undocks = stops.Select(s => EndsAt(s) ? double.NaN : Event(launch.Cycle, s.UndockUT)).ToArray(),
                Pids = new[] { world.StationPids.First() }.Concat(stops.Select(s => s.StationPid)).ToArray(),
            };
        }

        // Where the one ship is drawn, about Kerbin.
        private Vector3d ShipAt(LoopFlight f, double ut)
        {
            world.ClockUT = ut;
            f.SetUnit(UnitNow(f, ut).At(ut));
            List<ProbeGhost> drawn = new ReplayProbe(f).Flight(ut).Where(g => g.Placed && !g.NextCopy).ToList();
            Assert.True(drawn.Count > 0, "no ship is drawn at " + F(ut));
            return drawn[0].Pos - world.BodyPos("Kerbin", ut);
        }

        private double OffStation(Tour t, int stop, double ut)
            => (ShipAt(t.Flight, ut) - (world.StationPos(t.Pids[stop + 1], ut) - world.BodyPos("Kerbin", ut))).magnitude;

        // The rest of the run: at the real station at each dock, in the middle of each wait and at each undock.
        private void IsAtItsStations(Tour t, double fromUT)
        {
            double now = fromUT;
            var off = new List<(string, double)>();
            for (int i = 0; i < t.Docks.Length; i++)
            {
                if (t.Docks[i] > now)
                {
                    Ticks(now, t.Docks[i] - 1.0);
                    off.Add(("before dock " + i, OffStation(t, i, t.Docks[i] - 0.05)));
                    now = t.Docks[i] + 1.0;
                    if (!double.IsNaN(t.Undocks[i]))
                        off.Add(("dock " + i, OffStation(t, i, now)));
                }
                if (!(t.Undocks[i] > now))
                    continue;
                foreach (double ut in new[] { 0.5 * (now + t.Undocks[i]), t.Undocks[i] - 1.0 })
                {
                    Ticks(now, ut);
                    off.Add(("stay " + i, OffStation(t, i, ut)));
                    now = ut;
                }
            }
            Ticks(now, t.EndUT + 2.0 * step);
            string all = string.Join(", ", off.Select(o => o.Item1 + " " + F(o.Item2)));
            output.WriteLine(all);
            Assert.True(off.Count > 0 && off.All(o => o.Item2 < 1.0), all);
            Assert.Equal(t.Docks.Length, paid.Count(p => p.UT > t.LaunchUT && p.UT < t.EndUT + 3.0 * step));
        }

        // catches: a ship that leaves the station it is docked at when that one, or the next, is nudged by less than holds the
        // route (it was drawn by the build it launched with, 900 km off for the rest of its wait), and one that misses a nudged
        // station it is on its way to; and the seconds a ship is late at the next one after a nudge of the one before, taken as the
        // planet's turning on a path that turns with the station (it jumped 1 km onto the port). A ship already on its coast to the
        // pushed station is drawn on the coast to where it is now, up to half the push beside the old one
        // (todo SHIP-UNDER-WAY-STEPS-WHEN-ITS-STATION-IS-PUSHED). Pushed: 0 the station the flight starts at, then its stops.
        [Theory]
        [InlineData("abca", "way0", 1, -600.0, 1.0)]
        [InlineData("abca", "dock0", 1, 60.0, 61.0)]
        [InlineData("abca", "dock0", 2, 300.0, 1.0)]
        [InlineData("abca", "way1", 1, 60.0, 1.0)]
        [InlineData("abca", "way1", 1, 300.0, 1.0)]
        [InlineData("abca", "way1", 2, 300.0, 151.0)]
        [InlineData("abca", "way1", 2, -600.0, 301.0)]
        [InlineData("abca", "dock1", 2, 300.0, 301.0)]
        [InlineData("abca", "way2", 2, 60.0, 1.0)]
        [InlineData("abca", "way2", 0, 300.0, 1.0)]
        [InlineData("abab", "dock1", 0, 300.0, 301.0)]
        [InlineData("abab", "way2", 1, 300.0, 1.0)]
        [InlineData("mun-minmus-stations-and-home", "way0", 1, 100.0, 1.0)]
        [InlineData("mun-minmus-stations-and-home", "dock0", 1, 100.0, 101.0)]
        [InlineData("mun-minmus-stations-and-home", "dock0", 2, 100.0, 1.0)]
        [InlineData("mun-minmus-stations-and-home", "way1", 2, 100.0, 1.0)]
        public void ANudgedStation_IsStillDockedWith(string name, string place, int pushed, double metres, double stepsBy)
        {
            Tour t = Fly(name);
            double at = t.At(place);
            Ticks(t.Flight.NowUT, at);
            Vector3d before = ShipAt(t.Flight, at), then = ShipAt(t.Flight, at + 0.1);
            PushStation(t.Pids[pushed], metres, at + 0.1);
            double stepped = (ShipAt(t.Flight, at + 0.2) - then - (then - before)).magnitude;
            Assert.True(stepped < stepsBy, "the ship steps by " + F(stepped));
            Assert.False(RouteStationOrbitGate.TryGetHold(t.Flight.Route, out _, out _, out _));
            IsAtItsStations(t, at + 1.0);
        }

        // catches: a ship too late to make its time up at a station that was away and is back, which is still partly on its own
        // path at the dock and jumps when the stay draws it beside the station alone.
        [Fact]
        public void AStationPushedFarAndBack_IsDockedWithWithoutAJump()
        {
            Tour t = Fly("abca");
            double at = t.At("way0");
            Ticks(t.Flight.NowUT, at);
            // 4.5 km wider for one lap, and back, and farther out of its plane meanwhile than its ship can follow it.
            OrbitSegment orbit = world.StationOrbit(t.Pids[2]);
            double back = at + 2.0 * Math.PI * Math.Sqrt(Math.Pow(orbit.semiMajorAxis + 4500.0, 3) / world["Kerbin"].gravParameter);
            PushStation(t.Pids[2], 4500.0, at + 0.1, 8.0);
            Ticks(at + 0.2, back);
            Assert.True(RouteStationOrbitGate.TryGetHold(t.Flight.Route, out _, out _, out _));
            PushStation(t.Pids[2], -4500.0, back, -8.0);
            Ticks(back + 0.1, t.Docks[1] - 1.0);
            Vector3d At(double s) => ShipAt(t.Flight, t.Docks[1] + s) - (world.StationPos(t.Pids[2], t.Docks[1] + s) - world.BodyPos("Kerbin", t.Docks[1] + s));
            Vector3d earlier = At(-0.2), before = At(-0.1), after = At(0.1);
            Assert.True(before.magnitude < 5.0, "it docks " + F(before.magnitude) + " m off");
            double jump = (after - before - 2.0 * (before - earlier)).magnitude;
            Assert.True(jump < 1.0, "it jumps by " + F(jump));
        }

        // catches: the way a ship left on kept past its next dock, or taken for the way after it: two nudges one after the other on
        // one way, and one while docked with the next on the way after it.
        [Theory]
        [InlineData("way1", 1, "way1", 2)]
        [InlineData("dock0", 1, "way1", 1)]
        [InlineData("way1", 1, "dock1", 2)]
        public void TwoNudges_OneAfterTheOther(string firstAt, int first, string secondAt, int second)
        {
            Tour t = Fly("abca");
            double one = t.At(firstAt), other = t.At(secondAt) + 200.0;
            Ticks(t.Flight.NowUT, one);
            PushStation(t.Pids[first], 300.0, one);
            Ticks(one, other);
            Vector3d before = ShipAt(t.Flight, other), then = ShipAt(t.Flight, other + 0.1);
            PushStation(t.Pids[second], 300.0, other + 0.1);
            double stepped = (ShipAt(t.Flight, other + 0.2) - then - (then - before)).magnitude;
            Assert.True(stepped < 301.0, "the ship steps by " + F(stepped));
            IsAtItsStations(t, other + 1.0);
        }

        // catches: a run that a load, or a rewind to before the nudge, sends past its stations or pays for twice.
        [Theory]
        [InlineData("dock0", 1, false)]
        [InlineData("way1", 1, false)]
        [InlineData("dock1", 2, true)]
        [InlineData("way1", 1, true)]
        public void ANudge_ThenALoadOrARewind(string place, int pushed, bool rewinds)
        {
            Tour t = Fly("abca");
            double at = t.At(place);
            uint pid = t.Pids[pushed];
            OrbitSegment there = world.StationOrbit(pid);
            double back = 0.5 * (t.LaunchUT + t.Docks[0]);
            Ticks(t.Flight.NowUT, rewinds ? back : at);
            var saved = new ConfigNode("ROUTE");
            RouteCodec.SerializeInto(t.Flight.Route, saved);
            int paidThen = paid.Count;
            if (rewinds)
                Ticks(back, at);
            PushStation(pid, 300.0, at);
            Ticks(at, at + 100.0);
            if (rewinds)
            {
                world.RemoveStation(pid);
                world.AddStation(pid, null, "back", there);
                paid.RemoveRange(paidThen, paid.Count - paidThen);
                RouteEventLog.ResetForTesting();
                SaveAndLoad(t.Flight, back, node => { node.ClearData(); saved.CopyTo(node); });
            }
            else
                SaveAndLoad(t.Flight, at + 100.0);
            IsAtItsStations(t, rewinds ? back : at + 101.0);
        }

        // catches: a push large enough to hold the route, or a station that is gone, that no longer does. The run under way still
        // pays its stops, once.
        [Theory]
        [InlineData("dock0", 1, 200000.0)]
        [InlineData("way1", 2, double.NaN)]
        public void AStationMovedFarOrGone_HoldsTheRoute(string place, int pushed, double metres)
        {
            Tour t = Fly("abca");
            double at = t.At(place);
            Ticks(t.Flight.NowUT, at);
            if (double.IsNaN(metres))
                world.RemoveStation(t.Pids[pushed]);
            else
                PushStation(t.Pids[pushed], metres, at);
            Ticks(at, t.EndUT + 3.0 * (t.EndUT - t.LaunchUT));
            Assert.True(RouteStationOrbitGate.TryGetHold(t.Flight.Route, out _, out _, out _));
            Assert.Equal(t.Docks.Length, paid.Count(p => p.UT > t.LaunchUT));
        }
    }
}
