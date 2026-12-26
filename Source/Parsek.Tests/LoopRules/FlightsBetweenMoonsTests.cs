using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests.LoopRules
{
    /// <summary>
    /// Flights from a moon to a station round another moon of the same planet (docs/dev/route-and-loop-rules.md section 7; todo
    /// MOON-TO-MOON-STATION-SELDOM): the coast between the moons is flown up to 5% longer or shorter, until the station stands
    /// where the ship comes to it. On the simulator's own trips, played through the product and measured by <see cref="RuleAudit"/>.
    /// </summary>
    [Collection("Sequential")]
    public class FlightsBetweenMoonsTests : IDisposable
    {
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        private readonly ITestOutputHelper output;
        private readonly LoopWorld world;
        private readonly List<string> log = new List<string>();

        public FlightsBetweenMoonsTests(ITestOutputHelper output)
        {
            this.output = output;
            ParsekLog.ResetTestOverrides();
            LoopFlight.ResetProduct();
            ParsekLog.TestSinkForTesting = log.Add;
            ParsekLog.VerboseOverrideForTesting = true;
            world = LoopWorld.Stock();
        }

        public void Dispose()
        {
            world.Dispose();
            LoopFlight.ResetProduct();
            ParsekLog.ResetTestOverrides();
        }

        private LoopFlight Play(string trip, bool route)
        {
            LoopFlight l = ForgedFlights.Play(world, SimulatorGame.Forge(world, SimulatorGame.Trips().First(t => t.Name == trip)), route);
            Assert.True(l.Refusal == null, l.Refusal);
            return l;
        }

        // catches: launches only when both stations stand to each other as recorded (Laythe to Tylo every 34 days, Tylo to Bop every
        // 67), a dock beside the station, a jump at an edge, a coast changed by more than 5%, and one that is only ever longer.
        [Theory]
        [InlineData("Laythe station > Tylo station", false, 24.0)]
        [InlineData("Laythe station > Tylo station", true, 24.0)]
        [InlineData("Tylo station > Laythe station", false, 30.0)]
        [InlineData("Laythe station > Vall station", true, 30.0)]
        [InlineData("Vall station > Tylo station", false, 60.0)]
        [InlineData("Mun station > Minmus station", false, 68.0)]
        [InlineData("Minmus station > Mun station", true, 68.0)]
        [InlineData("Mun base > Minmus station", false, 88.7)]
        [InlineData("Vall base > Tylo station", true, 60.0)]
        [InlineData("Tylo station > Bop station", false, 180.0)]
        public void AShipLeavesOften_AndReachesTheStation(string trip, bool route, double mostHours)
        {
            LoopFlight l = Play(trip, route);
            var meeting = Assert.IsType<MoonMeeting>(l.Unit.RelaunchSchedule.LadderGrid);
            string last = trip.Split('>')[1].Trim().Split(' ')[0];
            Assert.True(meeting.Moon.EndsWhenItFits, meeting.Moon.ToString());
            Assert.Contains(last + "(station) reached later or sooner", meeting.Moon.ToString());

            List<LaunchTable.Launch> at = LaunchTable.First(l.Unit, 13);
            double mean = (at[12].UT - at[0].UT) / 12.0 / 3600.0;
            output.WriteLine(string.Format(IC, "every {0:F2} h", mean));
            Assert.True(mean < mostHours, string.Format(IC, "a launch every {0:F2} h", mean));

            var extras = new List<double>();
            foreach (LaunchTable.Launch launch in at)
            {
                Assert.True(l.Unit.Launches.TryGetAimedLaunch(launch.Cycle, out _, out MoonLaunch flown));
                extras.Add(flown.Home.ExtraSeconds);
            }
            output.WriteLine(string.Join(" ", extras.Select(x => x.ToString("F1", IC))));
            double coast = l.Committed.SelectMany(r => r.OrbitSegments).Where(o => o.bodyName == PlanetOf(last)).Max(o => o.endUT - o.startUT);
            Assert.True(extras.All(x => Math.Abs(x) <= MoonWay.MaxStretch * coast + 1e-6), "a coast changed by too much");
            // From a base it leaves some steps beside the moons' line-up, and those may all want a longer coast.
            Assert.True(extras.Max() > 0.0 && (extras.Min() < 0.0 || trip.Contains("base >")), "every coast is changed the same way");

            AuditResult audit = RuleAudit.Run(l, 5);
            List<RuleBreak> broken = Situations.Judge(l, audit)
                .Where(b => b.Rule != LoopRule.Parts && b.Rule != LoopRule.Seen && b.Rule != LoopRule.Wait).ToList();
            Assert.True(broken.Count == 0, string.Join("; ", broken) + "\n" + audit.Table());
            Assert.True(audit.Worst(LoopEventKind.Dock) < 5.0 && audit.WorstJump < 5.0, audit.Table());
        }

        // The ships in the air then, by the unit whose clock runs at that time.
        private static List<ProbeGhost> Flown(LoopFlight f, double ut)
        {
            GhostPlaybackLogic.LoopUnit built = f.Unit;
            f.SetUnit(built.At(ut));
            List<ProbeGhost> shown = new ReplayProbe(f).Flight(ut).ToList();
            f.SetUnit(built);
            return shown;
        }

        private static string PlanetOf(string moon) => moon == "Mun" || moon == "Minmus" ? "Kerbin" : "Jool";

        // catches: a flight from a base, which only the line-up of the moons times, that gets one try in each of them: it launched up
        // to ten times more rarely than when the station had to be met at the recorded time (`before`, hours).
        [Theory]
        [InlineData("Bop", 10.0, "Tylo", 1000e3, 201.0)]
        [InlineData("Minmus", 10.0, "Mun", 20e3, 147.7)]
        [InlineData("Minmus", 10.0, "Mun", 600e3, 432.4)]
        [InlineData("Tylo", 20.0, "Bop", 30e3, 241.0)]
        [InlineData("Tylo", 200.0, "Laythe", 1500e3, 41.0)]
        [InlineData("Vall", 20.0, "Tylo", 1500e3, 235.4)]
        [InlineData("Bop", 10.0, "Pol", 20e3, 2004.0)]
        [InlineData("Mun", 200.0, "Minmus", 20e3, 88.7)]
        [InlineData("Mun", 20.0, "Minmus", 20e3, 70.2)]
        [InlineData("Mun", 30.0, "Minmus", 15e3, 72.1)]
        public void FromABase_ItLeavesNoMoreRarelyThanBefore(string from, double longitude, string to, double height, double before)
        {
            LoopFlight l = ForgedFlights.Play(world, FlightForge.Forge(world, ForgedFlights.FromUT,
                Stop.AtBase(from + " Base", from, 0.0, longitude), Stop.Station("S", to, height)), false);
            Assert.True(l.Refusal == null, l.Refusal);
            List<LaunchTable.Launch> at = LaunchTable.First(l.Unit, 13);
            double mean = (at[12].UT - at[0].UT) / 12.0 / 3600.0;
            output.WriteLine(string.Format(IC, "every {0:F2} h", mean));
            Assert.True(mean <= 1.02 * before, string.Format(IC, "a launch every {0:F2} h", mean));
            AuditResult audit = RuleAudit.Run(l, 4);
            // Known gap, older than this timing (todo LOOP-LEAVES-ITS-SECOND-STATION-WITH-A-STEP): 10 s after the undock from a high
            // station the ship steps onto its own path.
            bool stepsAfterTheUndock = from == "Bop" && to == "Tylo";
            Assert.True(audit.Worst(LoopEventKind.Dock) < 5.0 && (stepsAfterTheUndock || audit.WorstJump < 5.0), audit.Table());
        }

        // catches: the interval the player has set lost when a station is pushed: the next ship left as soon as the last was back.
        [Fact]
        public void AStationThatIsPushed_LeavesTheSetIntervalAsItIs()
        {
            LoopFlight l = ForgedFlights.Play(world, "mun-station-minmus-station", route: false);
            const double interval = 40.0 * 21600.0;
            l.Mission.LoopTimeUnit = LoopTimeUnit.Sec;
            l.Mission.LoopIntervalSeconds = interval;
            l.Rebuild();
            Assert.True(l.Refusal == null, l.Refusal);
            LaunchTable.Launch second = LaunchTable.First(l.Unit, 2)[1];
            Assert.True(second.UT - LaunchTable.First(l.Unit, 1)[0].UT >= interval - 1.0);
            double now = second.UT + 0.5 * (l.Unit.SpanEndUT - l.Unit.SpanStartUT);
            world.PushStationsAlong(700.0, l.Unit.StationApproach.StationPid);
            world.ClockUT = now;
            l.BuildAgain(now);
            Assert.True(l.Refusal == null, l.Refusal);
            double next = LaunchTable.First(l.Unit, 1, now)[0].UT;
            Assert.True(next >= second.UT + interval - 1.0, string.Format(IC, "{0:F0} s after the last one", next - second.UT));
        }

        // catches: a ship under way that is drawn thousands of km further on when a station is pushed: the launch keeps its time,
        // and the path at a moon with a station is read off that station's orbit. Also when the flight goes on to the ground.
        [Theory]
        [InlineData("mun-station-minmus-station", "Minmus", 0.4, 700.0)]
        [InlineData("mun-station-minmus-station", "Mun", 0.4, 700.0)]
        [InlineData("minmus-station-mun-station", "Mun", 0.05, -700.0)]
        [InlineData("laythe-base-vall-station", "Vall", 0.8, 500.0)]
        [InlineData("mun-minmus-stations-and-home", "Minmus", 0.4, 700.0)]
        [InlineData("mun-station-minmus-station", "Minmus", 0.5, 0.0, 0.2)]
        [InlineData("mun-minmus-stations-and-home", "Minmus", 0.4, 0.0, 0.4)]
        public void AShipUnderWay_FliesOnAsItLeft_AndTheNextMeetsThePushedStation(
            string name, string body, double share, double aheadSeconds, double tiltDegrees = 0.0)
        {
            LoopFlight l = ForgedFlights.Play(world, name, route: false);
            Assert.True(l.Refusal == null, l.Refusal);
            LaunchTable.Launch second = LaunchTable.First(l.Unit, 2)[1];
            Assert.True(GhostPlaybackLogic.TryGetRunUnderWay(l.Unit, second.UT + 100.0, out _, out double endUT));
            double now = second.UT + share * (endUT - second.UT), dock = double.NegativeInfinity;
            for (LoopStationApproachPlan plan = l.Unit.StationApproach; plan != null; plan = plan.Next)
                dock = Math.Max(dock, plan.DockUT);
            // Up to its last dock: only a launch that meets the station is drawn docked on it after.
            Dictionary<string, Vector3d> Way(LoopFlight f) => Enumerable.Range(0, 40).Select(k => now + (endUT - now) * k / 40.0)
                .SelectMany(t => Flown(f, t).Where(g => g.Placed && g.ReplayUT < dock)
                    .Select(g => (Key: string.Format(IC, "{0} at {1:F0}", f.Committed[g.Member].VesselName, t), g.Pos)))
                .GroupBy(g => g.Key).ToDictionary(g => g.Key, g => g.First().Pos);
            Dictionary<string, Vector3d> was = Way(l);
            Assert.True(was.Count > 5, was.Count + " places");

            uint pid = world.StationPids.First(p => world.StationBody(p) == body);
            world.PushStationsAlong(aheadSeconds, pid);
            if (tiltDegrees != 0.0)
            {
                OrbitSegment orbit = world.StationOrbit(pid);
                orbit.inclination += tiltDegrees;
                world.RemoveStation(pid);
                world.AddStation(pid, null, "tilted", orbit);
            }
            world.ClockUT = now;
            l.BuildAgain(now);
            Assert.True(l.Refusal == null, l.Refusal);
            Dictionary<string, Vector3d> isNow = Way(l);
            foreach (KeyValuePair<string, Vector3d> place in was)
            {
                Assert.True(isNow.TryGetValue(place.Key, out Vector3d there), place.Key + " is gone");
                Assert.True((there - place.Value).magnitude < 5.0, string.Format(IC, "{0}: moved by {1:F0} m", place.Key, (there - place.Value).magnitude));
            }
            // The next one leaves when this one is over, and docks with the station where it is now.
            AuditResult audit = RuleAudit.Run(l, 3, endUT + 1.0);
            output.WriteLine(audit.Table());
            Assert.True(audit.Launches.Count > 0 && audit.Launches.All(x => x.LaunchUT >= endUT - 1.0),
                string.Format(IC, "{0} launches from {1:F1}, over at {2:F1}", audit.Launches.Count, audit.Launches.Select(x => x.LaunchUT).FirstOrDefault(), endUT));
            Assert.True(audit.Worst(LoopEventKind.Dock) < 5.0 && audit.Worst(LoopEventKind.Undock) < 5.0, audit.Table());
        }

        // catches: the coast to a moon changed for its station while the ship still has to be somewhere on time after it.
        [Theory]
        [InlineData("mun-minmus-stations-and-home")]
        [InlineData("minmus-station-mun-base")]
        [InlineData("laythe-vall-tylo")]
        public void AFlightThatDoesNotEndAtAStationOfAMoon_IsTimedAsBefore(string name)
        {
            LoopFlight l = ForgedFlights.Play(world, name, route: false);
            Assert.True(l.Refusal == null, l.Refusal);
            Assert.DoesNotContain(log, x => x.Contains("reached later or sooner"));
        }
    }
}
