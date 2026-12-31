using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests.LoopRules
{
    /// <summary>
    /// Flights that dock with a station round the Sun (docs/dev/route-and-loop-rules.md, case 2 of the coverage check): it is
    /// timed like a planet, with a new path for every window, and every launch docks with it where it is then.
    /// </summary>
    [Collection("Sequential")]
    public class SunStationTests : IDisposable
    {
        private readonly ITestOutputHelper output;
        private readonly LoopWorld world;
        private readonly List<string> log = new List<string>();

        public SunStationTests(ITestOutputHelper output)
        {
            this.output = output;
            LoopFlight.ResetProduct();
            world = LoopWorld.Stock();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = log.Add;
        }

        public void Dispose()
        {
            world.Dispose();
            LoopFlight.ResetProduct();
            ParsekLog.ResetTestOverrides();
        }

        private const double Out = 16e9;
        private static Stop Pad() => Stop.Ground("Kerbin", -0.0972, -74.5577);
        private static Stop At(double altitude = Out, double inc = double.NaN, double ecc = 0.0, double wait = 600.0)
            => Stop.Station("S", "Sun", altitude, inc, ecc, waitSeconds: wait);

        private static Stop[] Way(string name)
        {
            const double Day = 21600.0;
            switch (name)
            {
                case "to it": return new[] { Pad(), At() };
                case "to a tilted one": return new[] { Pad(), At(inc: 5.0) };
                case "to a stretched one": return new[] { Pad(), At(ecc: 0.15) };
                case "to one inside Kerbin's orbit": return new[] { Pad(), At(10.5e9) };
                case "to it and home": return new[] { Pad(), At(), Pad() };
                case "to it, long docked, and home": return new[] { Pad(), At(wait: 200 * Day), Pad() };
                case "to it, then to Duna": return new[] { Pad(), At(wait: 50 * Day), Stop.Orbit("Duna", 100e3) };
                case "past Eve to it": return new[] { Pad(), Stop.FlyBy("Eve", 120e3), At() };
                case "to Duna, then to it": return new[] { Pad(), Stop.Orbit("Duna", 100e3, 3), At(28e9) };
                case "from it to Duna": return new[] { At(), Stop.Orbit("Duna", 100e3) };
                case "from it to Duna and back to it": return new[] { At(), Stop.Orbit("Duna", 100e3), Stop.Again("S") };
                case "from it to one of Duna": return new[] { At(), Stop.Station("D", "Duna", 100e3) };
                case "from one to another": return new[] { At(), Stop.Station("T", "Sun", 11e9) };
                case "to one near Kerbin's orbit": return new[] { Pad(), At(14.2e9) };
                case "to one that drifts off from Kerbin": return new[] { Pad(), At(12.6582e9, 0.0, 0.0273) };
                case "from one to another close by": return new[] { At(), Stop.Station("T", "Sun", 16.1e9) };
                case "to one, then to another": return new[] { Pad(), At(), Stop.Station("T", "Sun", 11e9) };
                case "from a station to it": return new[] { Stop.Station("K", "Kerbin", 200e3), At() };
                case "to it, then to a station of Duna": return new[] { Pad(), At(), Stop.Station("D", "Duna", 100e3) };
                default: throw new ArgumentException(name);
            }
        }

        private LoopFlight Fly(string way, bool route, Action<ForgedFlight> also = null)
        {
            ForgedFlight made = FlightForge.Forge(world, ForgedFlights.FromUT, Way(way));
            made.Name = "docks round the Sun";
            also?.Invoke(made);
            return ForgedFlights.Play(world, made, route);
        }

        private AuditResult Audit(LoopFlight f, int launches)
        {
            AuditResult audit = RuleAudit.Run(f, launches);
            foreach (string said in log.Where(l => l.Contains("tour=") || l.Contains("not timed past") || l.Contains("launch worked out") || l.Contains("Launch plan") || l.Contains("Station of a loop")).Distinct().Take(12))
                output.WriteLine(said);
            output.WriteLine(audit.Table());
            return audit;
        }

        private void DocksEveryTime(string way, LoopFlight f, int launches)
        {
            foreach (string said in log.Where(l => l.Contains("tour") || l.Contains("Launch plan") || l.Contains("Loop") || l.Contains("reaim")).Distinct().Take(12))
                output.WriteLine(said);
            Assert.True(f.Refusal == null, f.Refusal);
            Assert.True(f.Unit.DrawsEachLaunch, "is not aimed as a whole");
            AuditResult audit = Audit(f, launches);
            List<AuditRow> met = audit.Of(LoopEventKind.Dock).Concat(audit.Of(LoopEventKind.Undock)).ToList();
            Assert.NotEmpty(met);
            Assert.All(met, r => Assert.InRange(r.MissMeters, 0.0, 5.0));
            Assert.True(audit.WorstEdgeFraction < Situations.EdgeStepSpheres, "jumps at an edge");
            // The ship made up for the way back comes in at 7 km/s: its braking alone counts for 350 m in one step.
            Assert.InRange(audit.WorstJump, 0.0, way == "from it to Duna and back to it" ? 400.0 : Situations.JumpMeters);
            Assert.All(audit.Launches, l => Assert.Empty(l.Unplaced));
            Assert.InRange(WorstOnItsOwnPath(f, audit), 0.0, 20.0);
        }

        // catches: a launch that goes to where the station was when it was recorded, millions of km from it.
        [Theory]
        [InlineData("to it", false)]
        [InlineData("to it", true)]
        [InlineData("to a tilted one", false)]
        [InlineData("to a stretched one", false)]
        [InlineData("to one inside Kerbin's orbit", false)]
        [InlineData("to it and home", false)]
        [InlineData("to it, long docked, and home", false)]
        [InlineData("to it, then to Duna", false)]
        [InlineData("past Eve to it", false)]
        [InlineData("past Eve to it", true)]
        [InlineData("to Duna, then to it", false)]
        [InlineData("from it to Duna", false)]
        [InlineData("from one to another", true)]
        [InlineData("from a station to it", true)]
        [InlineData("from it to Duna and back to it", false)]
        [InlineData("from it to one of Duna", true)]
        [InlineData("from one to another", false)]
        [InlineData("to one near Kerbin's orbit", false)]
        [InlineData("to one that drifts off from Kerbin", false)]
        [InlineData("to one that drifts off from Kerbin", true)]
        [InlineData("to one, then to another", true)]
        [InlineData("from a station to it", false)]
        [InlineData("to it, then to a station of Duna", true)]
        public void EveryLaunch_DocksWhereTheStationIsThen(string way, bool route)
            => DocksEveryTime(way, Fly(way, route), way.Contains("Duna") && way.EndsWith("to it") ? 1 : 3);

        // Two that go round side by side line up as they were, and no new path is needed.
        // catches: a supply route between them, which flew before, left to a launch at any time, a million km from the second one.
        [Fact]
        public void ARouteBetweenTwoCloseBy_FliesWhenBothStandAsTheyDid()
        {
            LoopFlight f = Fly("from one to another close by", true);
            AuditResult audit = Audit(f, 2);
            Assert.InRange(audit.WorstJump, 0.0, Situations.JumpMeters);
            Assert.All(audit.Of(LoopEventKind.Dock), r => Assert.InRange(r.MissMeters, 0.0, 5.0));
        }

        // catches: a crash every frame for a stage dropped round the Sun, which is no member of the mission.
        [Fact]
        public void AStageDroppedRoundTheSun_RidesOnTheShip()
        {
            LoopFlight f = Fly("to it", false, made =>
            {
                Recording ship = made.Committed.First(r => Sampled(r) != null);
                TrackSection sampled = Sampled(ship).Value;
                var stage = new Recording
                {
                    RecordingId = "dropped-stage", TreeId = ship.TreeId, IsDebris = true, VesselName = "stage", VesselPersistentId = 777u,
                    ParentAnchorRecordingId = ship.RecordingId, ExplicitStartUT = sampled.startUT, ExplicitEndUT = sampled.endUT,
                };
                stage.TrackSections.Add(sampled);
                stage.Points.AddRange(sampled.frames);
                made.Committed.Add(stage);
                made.Tree.Recordings[stage.RecordingId] = stage;
            });
            CommittedListOptimizer.PopulateLoopSyncParentIndices(f.Committed);
            int at = f.Committed.ToList().FindIndex(r => r.RecordingId == "dropped-stage");
            Assert.DoesNotContain(at, f.Unit.MemberIndices);
            Assert.Contains(f.Committed[at].LoopSyncParentIdx, f.Unit.MemberIndices);
            List<IPlaybackTrajectory> slots = f.Committed.Cast<IPlaybackTrajectory>().ToList();
            double launch = RuleAudit.Run(f, 1).Launches[0].LaunchUT;
            Assert.True(ParsekFlightPlaybackHost.SubstituteLaunchPath(f.Unit, launch + 30.0, slots) > f.Unit.MemberIndices.Length);
            Assert.Equal(f.Committed[at].EndUT - f.Committed[at].StartUT, slots[at].EndUT - slots[at].StartUT, 0);
        }

        private static TrackSection? Sampled(Recording r)
        {
            foreach (TrackSection s in r.TrackSections)
                if (s.referenceFrame == ReferenceFrame.Absolute && s.frames != null && s.frames.Count > 1 && s.frames[0].bodyName == "Sun")
                    return s;
            return null;
        }

        // The recorder goes on with the station once the ship has left it, and writes down its orbit.
        // catches: the station taken for a second ship on its way round the Sun, and the loop for one that cannot be timed.
        [Theory]
        [InlineData("to it", 30.0)]
        [InlineData("to it", 1e9)]
        [InlineData("to it and home", 1e9)]
        [InlineData("from it to Duna", 1e9)]
        [InlineData("from one to another", 1e9)]
        public void TheStationThatStays_IsNoSecondShip(string way, double seconds)
            => DocksEveryTime(way, Fly(way, false, made =>
            {
                ForgedStation station = made.Stations[0];
                Recording left = made.Committed.Last(r => r.VesselPersistentId == station.Pid && r.OrbitSegments.Count == 0);
                OrbitSegment on = station.Orbit;
                on.startUT = left.EndUT;
                on.endUT = left.ExplicitEndUT = Math.Max(left.EndUT + 30.0, Math.Min(left.EndUT + seconds, made.EndUT));
                left.OrbitSegments.Add(on);
            }), 2);

        // Undocking pushes a station by about 1 m/s, and in the 295 days the ship waited there that is 70,000 km of its way.
        // catches: the way on read against where the station was a dock earlier, so that the ship jumps as it leaves.
        [Theory]
        [InlineData("to it and home", 0.0002)]
        [InlineData("to it and home", 1.0)]
        [InlineData("to it, long docked, and home", -0.3)]
        [InlineData("from it to Duna", 1.0)]
        [InlineData("from it to Duna and back to it", 0.3)]
        public void AStationPushedAsTheShipLeft_IsLeftWhereItIs(string way, double push)
        {
            LoopFlight f = Fly(way, false);
            uint pid = world.StationPids.First();
            double undocked = RuleAudit.ReadEvents(f).First(e => e.Kind == LoopEventKind.Undock).UT, mu = world.Bodies.GravParameter("Sun");
            Assert.True(BallisticExtrapolator.TwoBodyOrbit.TryCreateFromSegmentStoredFrame(world.StationOrbit(pid), mu, out var orbit));
            orbit.GetStateAtUT(undocked, out Vector3d at, out Vector3d goes);
            BallisticExtrapolator.TwoBodyOrbit.TryCreate(at, goes + push * goes.normalized, mu, undocked, out orbit);
            world.AddStation(pid, null, "pushed", BallisticExtrapolator.CreateSegmentStoredFrame(orbit, "Sun", undocked, undocked + 1e9));

            DocksEveryTime(way, Again(f, f.NowUT), 1);
        }

        // The last stretch is drawn against the live station, so the audit's dock is met on any path: how far the launch's own
        // orbit is from the station right before each dock and after each undock.
        private double WorstOnItsOwnPath(LoopFlight f, AuditResult audit)
        {
            double worst = 0.0;
            foreach (AuditRow met in audit.Of(LoopEventKind.Dock).Concat(audit.Of(LoopEventKind.Undock)).Where(r => r.Event.Body == "Sun"))
            {
                double off = met.Event.Kind == LoopEventKind.Dock ? -0.001 : 0.001;
                List<OrbitSegment> flown = f.Unit.PathOf(met.Launch).OrbitsOf(met.Event.Member, f.Committed[met.Event.Member].OrbitSegments);
                OrbitSegment orbit = flown.FirstOrDefault(s => s.startUT <= met.Event.UT + off && s.endUT >= met.Event.UT + off);
                Assert.True(orbit.bodyName == "Sun", met.Event.Name + " of launch " + met.Launch + " has no orbit");
                world.AddStation(1u, null, "the ship", orbit);
                // The audit reads its times to half of a tenth of a second, 425 m of the station's way.
                double apart = new[] { 0.0, 0.05, -0.05 }.Min(d =>
                    (world.StationPos(1u, met.Event.UT + off) - world.StationPos(met.Event.StationPid, met.LiveUT + off + d)).magnitude);
                world.RemoveStation(1u);
                output.WriteLine(met.Event.Name + " of launch " + met.Launch + " on its own path " + apart.ToString("F1") + " m from the station");
                worst = Math.Max(worst, apart);
            }
            return worst;
        }

        private LoopFlight Again(LoopFlight f, double now) => new LoopFlight
        {
            World = world, Name = f.Name, Tree = f.Tree, Trees = f.Trees, Committed = f.Committed, Mission = f.Mission, Route = f.Route, NowUT = now,
        }.Build();

        private void Move(double now, Func<OrbitSegment, OrbitSegment> change)
        {
            uint pid = world.StationPids.First();
            OrbitSegment orbit = world.StationOrbit(pid);
            double lap = 2.0 * Math.PI * Math.Sqrt(Math.Pow(orbit.semiMajorAxis, 3) / world.Bodies.GravParameter("Sun"));
            orbit.meanAnomalyAtEpoch = (orbit.meanAnomalyAtEpoch + 2.0 * Math.PI / lap * (now - orbit.epoch)) % (2.0 * Math.PI);
            orbit.epoch = now;
            world.AddStation(pid, null, "later", change(orbit));
            world.ClockUT = now;
        }

        // The player pushed the station along its orbit while a ship is on its way to it.
        // catches: that ship put on another path in mid flight; and launches that miss the station from then on.
        [Theory]
        [InlineData("to it", false, true)]
        [InlineData("to it", true, false)]
        [InlineData("to it and home", false, false)]
        public void AStationPushedAlong_LeavesTheRunUnderWay_AndTheNextOneMeetsIt(string way, bool route, bool finishes)
        {
            LoopFlight f = Fly(way, route);
            double launch = LaunchTable.First(f.Unit, 2)[1].UT, now = launch + 0.3 * (f.Unit.SpanEndUT - f.Unit.SpanStartUT);
            ILaunchPath path = f.Unit.PathOf(1);
            Move(now, orbit => { orbit.meanAnomalyAtEpoch -= 0.7; return orbit; });

            LoopFlight after = Again(f, now);

            // Its path was aimed at where the station was then, so a looped ship finishes that run with a ghost of it.
            GhostPlaybackLogic.LoopUnit flying = after.Unit.EarlierRun?.Unit ?? after.Unit;
            Assert.Equal(launch, LaunchTable.First(flying, 2)[1].UT, 3);
            Assert.Same(path, flying.PathOf(1));
            Assert.Equal(finishes, after.Unit.EarlierRun != null);
            AuditResult audit = Audit(after, 3);
            audit.Rows.RemoveAll(r => r.Launch < 2);
            Assert.NotEmpty(audit.Of(LoopEventKind.Dock));
            Assert.InRange(audit.Worst(LoopEventKind.Dock), 0.0, 5.0);
            Assert.InRange(WorstOnItsOwnPath(after, audit), 0.0, 20.0);
        }

        // The station is gone from its orbit: a loop flies on with a ghost of it, a supply route holds.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AStationThatWasMoved_ALoopFliesOnWithAGhostOfIt_AndARouteHolds(bool route)
        {
            LoopFlight f = Fly("to it", route);
            string Signature() => MissionLoopUnitBuilder.BuildSignature(new List<Mission> { f.Mission }, f.Trees, f.Committed, 30.0, world.Bodies);
            string before = Signature();
            double[] there = LaunchTable.First(f.Unit, 2).Select(l => l.UT).ToArray();
            Move(f.NowUT, orbit => { orbit.semiMajorAxis *= 1.2; return orbit; });
            Assert.NotEqual(before, Signature());

            LoopFlight after = Again(f, f.NowUT);

            Assert.Equal(route, Parsek.Logistics.RouteStationOrbitGate.TryGetHold(f.Route, f.Mission.Id, out _, out _, out _));
            if (route)
                return;
            Assert.True(after.Unit.DrawsEachLaunch, "is not aimed as a whole");
            double[] now = LaunchTable.First(after.Unit, 2).Select(l => l.UT).ToArray();
            for (int i = 0; i < 2; i++)
                Assert.InRange(now[i], there[i] - 60.0, there[i] + 60.0);
            AuditResult audit = Audit(after, 2);
            Assert.True(audit.WorstEdgeFraction < Situations.EdgeStepSpheres, "jumps at an edge");
            Assert.InRange(audit.WorstJump, 0.0, Situations.JumpMeters);
            Assert.All(audit.Launches, l => Assert.Empty(l.Unplaced));
        }
    }
}
