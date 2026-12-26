using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Parsek.Logistics;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests.LoopRules
{
    /// <summary>
    /// Flights between a planet and its own moon whose planet's end is flown over the ground and docks with a station
    /// there too (<see cref="PlanetTie.StationOverGround"/>): from the ground to a station round the planet and on to
    /// one round the moon, and the same ways home. On made-up flights, played through the product.
    /// </summary>
    [Collection("Sequential")]
    public class StationOnTheWayTests : IDisposable
    {
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        private readonly ITestOutputHelper output;
        private readonly LoopWorld world;

        public StationOnTheWayTests(ITestOutputHelper output)
        {
            this.output = output;
            LoopFlight.ResetProduct();
            world = LoopWorld.Stock();
        }

        public void Dispose()
        {
            world.Dispose();
            LoopFlight.ResetProduct();
        }

        private static Stop[] Shape(string shape)
        {
            Stop k = Stop.Station("K", "Kerbin", 200e3), m = Stop.Station("M", "Mun", 50e3), low = Stop.Orbit("Kerbin", 100e3, 2.3),
                pad = Stop.Ground("Kerbin", -0.1, -74.6, 60.0), down = Stop.Ground("Kerbin", 0.0, 60.0, 3600.0);
            switch (shape)
            {
                case "out": return new[] { pad, k, m };
                case "out-low-orbit-first": return new[] { pad, low, k, m };
                case "out-low-orbit-after": return new[] { pad, k, low, m };
                case "out-high": return new[] { pad, Stop.Station("K", "Kerbin", 900e3), m };
                case "out-stretched": return new[] { pad, Stop.Station("K", "Kerbin", 200e3, ecc: 0.02), m };
                case "out-tilted-a-little": return new[] { pad, Stop.Station("K", "Kerbin", 200e3, inc: 0.3), m };
                case "out-minmus": return new[] { pad, k, Stop.Station("N", "Minmus", 30e3) };
                case "out-and-down": return new[] { pad, k, m, low, down };
                case "home": return new[] { m, k, down };
                case "home-low-orbit": return new[] { m, low, k, down };
                case "there-and-home": return new[] { pad, low, m, k, down };
                case "station-ground-moon": return new[] { k, down, low, m };
                default: throw new ArgumentException(shape);
            }
        }

        private LoopFlight Fly(string shape, bool route)
        {
            ForgedFlight made = FlightForge.Forge(world, ForgedFlights.FromUT, Shape(shape));
            made.Name = shape;
            LoopFlight f = ForgedFlights.Play(world, made, route);
            Assert.True(f.Refusal == null, f.Refusal);
            Assert.True(f.Unit.RelaunchSchedule?.LadderGrid is MoonMeeting, "not timed to its stations: " + f.Unit.RelaunchSchedule?.LadderGrid);
            return f;
        }

        // catches: a launch that misses one of the two stations or its ground, one that jumps on the way, and a flight
        // that leaves once in many months because both stations have to stand as recorded by themselves.
        [Theory]
        [InlineData("out", false, 6.0)]
        [InlineData("out", true, 6.0)]
        [InlineData("out-low-orbit-first", false, 6.0)]
        [InlineData("out-low-orbit-first", true, 6.0)]
        [InlineData("out-low-orbit-after", false, 6.0)]
        [InlineData("out-low-orbit-after", true, 6.0)]
        [InlineData("out-high", false, 20.0)]
        [InlineData("out-high", true, 20.0)]
        [InlineData("out-stretched", false, 20.0)]
        [InlineData("out-stretched", true, 20.0)]
        [InlineData("out-tilted-a-little", false, 20.0)]
        [InlineData("out-tilted-a-little", true, 20.0)]
        [InlineData("out-minmus", false, 60.0)]
        [InlineData("out-minmus", true, 60.0)]
        [InlineData("out-and-down", false, 40.0)]
        [InlineData("out-and-down", true, 40.0)]
        [InlineData("home", false, 20.0)]
        [InlineData("home", true, 20.0)]
        [InlineData("home-low-orbit", false, 20.0)]
        [InlineData("home-low-orbit", true, 20.0)]
        [InlineData("there-and-home", false, 40.0)]
        [InlineData("there-and-home", true, 40.0)]
        [InlineData("station-ground-moon", false, 40.0)]
        [InlineData("station-ground-moon", true, 40.0)]
        public void ItMeetsBothStationsAndItsGround_OnEveryLaunch(string shape, bool route, double longestDays)
        {
            LoopFlight f = Fly(shape, route);
            AuditResult audit = RuleAudit.Run(f, 6);
            output.WriteLine(string.Format(IC, "{0} route={1} jump {2:F1} m, longest gap {3:F1} days", shape, route, audit.WorstJump, audit.LongestSpacing / 21600.0));
            foreach (LoopEventKind kind in new[] { LoopEventKind.Undock, LoopEventKind.Dock, LoopEventKind.Landing, LoopEventKind.Liftoff })
                Assert.True(audit.Worst(kind) < 5.0, kind + "\n" + audit.Table());
            Assert.True(audit.WorstJump < 5.0, audit.Table());
            Assert.True(audit.WorstEdgeFraction < 1e-3, audit.Table());
            Assert.True(audit.LongestSpacing < longestDays * 21600.0, audit.Table());
        }

        // catches: the map's marker drawn over the turned ground after the first dock, or with the moon before it.
        [Theory]
        [InlineData("out")]
        [InlineData("out-low-orbit-after")]
        [InlineData("home-low-orbit")]
        public void TheMap_ShowsTheShipWhereItFlies(string shape)
        {
            LoopFlight f = Fly(shape, false);
            var probe = new ReplayProbe(f);
            int compared = 0;
            foreach (LaunchTable.Launch launch in LaunchTable.First(f.Unit, 3))
                for (int k = 1; k < 200; k++)
                {
                    double live = launch.UT + (launch.EndUT - launch.UT) * k / 200.0;
                    foreach (ProbeGhost g in probe.Flight(live).Where(x => x.Placed && x.Cycle == launch.Cycle))
                    {
                        if (!probe.Map(g.Member, live, out ProbeGhost m) || !m.Placed || m.Body != g.Body)
                            continue;
                        Assert.True((m.Pos - g.Pos).magnitude < 10.0, string.Format(IC, "{0:F1} m off, {1:F0} s after the launch, at {2}",
                            (m.Pos - g.Pos).magnitude, live - launch.UT, g.Body));
                        compared++;
                    }
                }
            output.WriteLine(compared.ToString(IC));
            Assert.True(compared > 300, compared.ToString(IC));
        }

        // catches: a ship on its way put somewhere else because a station was pushed along its orbit, and launches that go
        // on to where a station was before the push.
        [Theory]
        [InlineData("out", "Kerbin", 0.02, 300.0)]
        [InlineData("out", "Kerbin", 0.5, -300.0)]
        [InlineData("out", "Mun", 0.02, 900.0)]
        [InlineData("out", "Mun", 0.5, -900.0)]
        [InlineData("out-low-orbit-after", "Kerbin", 0.02, 300.0)]
        [InlineData("out-low-orbit-after", "Mun", 0.5, 900.0)]
        [InlineData("home", "Kerbin", 0.5, 300.0)]
        [InlineData("there-and-home", "Kerbin", 0.5, 300.0)]
        [InlineData("there-and-home", "Mun", 0.1, 300.0)]
        public void AShipOnItsWay_FliesOnAsItLeft_WhenAStationIsPushed(string shape, string body, double share, double aheadSeconds)
        {
            LoopFlight f = Fly(shape, false);
            LaunchTable.Launch flight = LaunchTable.First(f.Unit, 2).Last();
            double now = flight.UT + share * (flight.EndUT - flight.UT);
            uint pushed = world.StationPids.Single(p => world.StationBody(p) == body);
            double[] times = Enumerable.Range(0, 40).Select(k => now + 1.0 + (flight.EndUT - now - 2.0) * k / 40.0).ToArray();
            (double At, Vector3d Pos)[] was = times.Select(t => Place(f, t)).ToArray();
            (double From, double To)[] beside = BesideAStation(f);

            world.PushStationsAlong(aheadSeconds, pushed);
            f.BuildAgain(now);
            Assert.True(f.Refusal == null, f.Refusal);
            Assert.True(f.Unit.RelaunchSchedule?.LadderGrid is MoonMeeting, "not timed to its stations any more");
            Assert.True(f.Unit.RelaunchSchedule.TryGetLadderLaunch(1, out LadderLaunch kept));
            Assert.Equal(flight.UT, kept.LaunchUT, 6);
            int compared = 0;
            for (int i = 0; i < times.Length; i++)
            {
                if (beside.Any(b => was[i].At > b.From && was[i].At < b.To))
                    continue;
                (double at, Vector3d pos) = Place(f, times[i]);
                Assert.Equal(was[i].At, at, 3);
                Assert.True((pos - was[i].Pos).magnitude < 5.0,
                    string.Format(IC, "moved by {0:F0} m at {1} of {2}, recorded {3:F1}", (pos - was[i].Pos).magnitude, i, times.Length, at));
                compared++;
            }
            Assert.True(compared > 15, compared.ToString(IC));

            AuditResult audit = RuleAudit.Run(f, 5);
            output.WriteLine(audit.Table());
            var later = new HashSet<long>(audit.Launches.Where(l => l.LaunchUT > now).Select(l => l.Cycle));
            Assert.True(later.Count >= 3, audit.Table());
            foreach (AuditRow row in audit.Rows.Where(r => later.Contains(r.Launch) && (r.Event.Kind == LoopEventKind.Dock || r.Event.Kind == LoopEventKind.Undock)))
                Assert.True(row.MissMeters < 5.0, audit.Table());
        }

        // Beside its station a ship is drawn by that, wherever it is, and docked only while it is there: from where the
        // game itself begins to lead it to the station until a minute after the undock. The coast up to it
        // (StationApproachCoast), here the last 950 s, goes to where the station is, so it begins 960 s before the dock
        // at the latest.
        private static (double From, double To)[] BesideAStation(LoopFlight f)
        {
            List<BranchPoint> at = f.Trees.SelectMany(t => t.BranchPoints).OrderBy(b => b.UT).ToList();
            var led = new Dictionary<double, double>();
            foreach (int m in f.Unit.MemberIndices)
                for (LoopStationApproachPlan p = f.Unit.StationApproachOf(m); p != null; p = p.Next)
                    led[p.DockUT] = p.RampStartUT;
            return at.Where(b => b.Type == BranchPointType.Dock).Select(dock =>
            {
                double from = dock.UT - 960.0;
                if (led.TryGetValue(dock.UT, out double ramp))
                    from = Math.Min(from, ramp);
                return (from, (at.FirstOrDefault(b => b.Type == BranchPointType.Undock && b.UT > dock.UT)?.UT ?? double.MaxValue) + 60.0);
            }).ToArray();
        }

        private static (double At, Vector3d Pos) Place(LoopFlight f, double ut)
        {
            ProbeGhost g = new ReplayProbe(f).Flight(ut).FirstOrDefault(x => x.Placed && x.Cycle == 1);
            return g.Placed ? (g.ReplayUT, g.Pos) : (0.0, default);
        }

        // The start station itself stands over no ground: a stage that falls after the undock is left out of a launch, and
        // air on the way home is part of the turned path.
        // catches: such a flight that waits for its station to pass over the ground of the stage, or of the air it braked in.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AStageThatFalls_OrABrakeInTheAir_TiesNoStationToTheGround(bool brakes)
        {
            Stop k = Stop.Station("K", "Kerbin", 200e3, 30.0), m = Stop.Station("M", "Mun", 50e3);
            ForgedFlight made = FlightForge.Forge(world, ForgedFlights.FromUT, brakes ? new[] { m, Stop.AirBrake("Kerbin", 40e3, 1000e3), k } : new[] { k, m });
            made.Name = "tie";
            if (!brakes)
                DropAStage(made, 100.0, 1200.0);
            LoopFlight f = ForgedFlights.Play(world, made, false);
            Assert.True(f.Refusal == null, f.Refusal);
            Assert.True(f.Unit.RelaunchSchedule?.LadderGrid is MoonMeeting, "not timed to its stations: " + f.Unit.RelaunchSchedule?.LadderGrid);
            Assert.DoesNotContain("over the ground", f.Unit.RelaunchSchedule.LadderGrid.ToString());
            Assert.NotEmpty(LaunchTable.First(f.Unit, 1));
        }

        private static void DropAStage(ForgedFlight made, double afterUndock, double falls)
        {
            double drop = made.Itinerary.First(e => e.Kind == ForgedEventKind.Undock).UT + afterUndock;
            Recording ship = made.Committed.First(r => r.VesselPersistentId != made.Stations[0].Pid && r.StartUT <= drop && r.EndUT > drop && !r.IsDebris);
            var stage = new Recording
            {
                RecordingId = "stage", TreeId = ship.TreeId, VesselName = "Stage", VesselPersistentId = 991u, RecordedVesselGuid = "stage-launch",
                IsDebris = true, ParentAnchorRecordingId = ship.RecordingId, ExplicitStartUT = drop, ExplicitEndUT = drop + falls,
                TerminalStateValue = TerminalState.Destroyed, EndpointBodyName = "Kerbin",
            };
            for (int i = 0; i <= 20; i++)
                stage.Points.Add(new TrajectoryPoint
                {
                    ut = drop + falls * i / 20.0, bodyName = "Kerbin", longitude = 0.5 * i, altitude = 200e3 - 199e3 * i / 20.0,
                    rotation = UnityEngine.Quaternion.identity,
                });
            made.Tree.AddOrReplaceRecording(stage);
            made.Committed.Add(stage);
        }

        // Owner, 2026-12-24: no launch waits longer than 20 years.
        // catches: a flight that never leaves again because its first station all but stands still over the ground.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AStationThatHardlyPassesOverTheGround_LeavesTheFlightItsOldTiming(bool route)
        {
            ForgedFlight made = FlightForge.Forge(world, ForgedFlights.FromUT,
                Stop.Ground("Kerbin", -0.1, -74.6, 60.0), Stop.Station("K", "Kerbin", 2863.33e3), Stop.Station("M", "Mun", 50e3));
            made.Name = "sync";
            LoopFlight f = ForgedFlights.Play(world, made, route);
            Assert.True(f.Refusal == null, f.Refusal);
            Assert.False(f.Unit.RelaunchSchedule?.LadderGrid is MoonMeeting);
            Assert.Equal(3, LaunchTable.First(f.Unit, 3).Count());
        }

        // Owner, 2026-12-24: a loop goes on with a ghost of its station when that was moved or is gone, and never stops.
        // catches: a loop that loses the timing of both stations, or its ship on the way, because one was moved.
        [Theory]
        [InlineData("Kerbin", true)]
        [InlineData("Kerbin", false)]
        [InlineData("Mun", true)]
        [InlineData("Mun", false)]
        public void ALoopWhoseStationIsMovedOrGone_KeepsItsLaunches(string body, bool moved)
        {
            LoopFlight f = Fly("out", false);
            double[] before = LaunchTable.First(f.Unit, 5).Select(l => l.UT).ToArray();
            LaunchTable.Launch second = LaunchTable.First(f.Unit, 2).Last();
            uint pid = world.StationPids.Single(p => world.StationBody(p) == body);
            if (moved)
            {
                OrbitSegment orbit = world.StationOrbit(pid);
                orbit.semiMajorAxis *= 1.5;
                world.AddStation(pid, null, "moved", orbit);
            }
            else
                world.RemoveStation(pid);
            f.BuildAgain(second.UT + 0.3 * (second.EndUT - second.UT));
            Assert.True(f.Refusal == null, f.Refusal);
            double[] after = LaunchTable.First(f.Unit, 5).Select(l => l.UT).ToArray();
            for (int i = 0; i < before.Length; i++)
                Assert.InRange(after[i] - before[i], -1.0, 1.0);
        }
    }
}
