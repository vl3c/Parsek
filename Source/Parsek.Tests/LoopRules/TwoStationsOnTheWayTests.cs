using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests.LoopRules
{
    /// <summary>
    /// Flights that dock with two stations of a planet on the way to its moon, or after the way home from it
    /// (<see cref="StationHop"/>), made up and played through the product.
    /// </summary>
    [Collection("Sequential")]
    public class TwoStationsOnTheWayTests : IDisposable
    {
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        private readonly ITestOutputHelper output;
        private readonly LoopWorld world;

        public TwoStationsOnTheWayTests(ITestOutputHelper output)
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
            Stop pad = Stop.Ground("Kerbin", -0.0972, -74.5577), low = Stop.Station("A", "Kerbin", 150e3), high = Stop.Station("B", "Kerbin", 300e3);
            Stop mun = Stop.Station("M", "Mun", 50e3), minmus = Stop.Station("N", "Minmus", 50e3);
            switch (shape)
            {
                case "out-minmus": return new[] { low, high, minmus };
                case "pad-out-minmus": return new[] { pad, low, high, minmus };
                case "down-first": return new[] { pad, high, low, mun };
                case "out-ground": return new[] { low, high, Stop.Ground("Mun") };
                case "pad-out-ground": return new[] { pad, low, high, Stop.Ground("Mun") };
                case "out-and-back": return new[] { low, high, mun, Stop.Again("A") };
                case "back-and-on": return new[] { low, mun, Stop.Again("A"), high };
                case "minmus-back-and-on": return new[] { low, minmus, Stop.Again("A"), high };
                case "back-and-on-tilted": return new[] { low, mun, Stop.Again("A"), Stop.Station("B", "Kerbin", 300e3, 5.0) };
                case "tilted-back-and-on": return new[] { Stop.Station("A", "Kerbin", 150e3, 5.0), mun, Stop.Again("A"), Stop.Station("B", "Kerbin", 300e3, 5.0) };
                case "tilted-back-and-on-level": return new[] { Stop.Station("A", "Kerbin", 150e3, 2.5), mun, Stop.Again("A"), high };
                case "tilted-minmus-back-and-on": return new[] { Stop.Station("A", "Kerbin", 150e3, 5.0), minmus, Stop.Again("A"), Stop.Station("B", "Kerbin", 300e3, 5.0) };
                case "home-steep": return new[] { mun, Stop.Station("A", "Kerbin", 150e3, 5.0), high };
                case "home-eccentric": return new[] { mun, Stop.Station("A", "Kerbin", 150e3, ecc: 0.05), high };
                case "home-steep-both": return new[] { mun, Stop.Station("A", "Kerbin", 150e3, 5.0, ecc: 0.02), Stop.Station("B", "Kerbin", 300e3, 5.0, ecc: 0.02) };
                case "orbits-back-and-on": return new[] { low, Stop.Orbit("Kerbin", 100e3), mun, Stop.Orbit("Kerbin", 100e3), Stop.Again("A"), high };
                case "pad-out-base": return new[] { pad, low, high, mun, Stop.AtBase("Mun Base", "Mun") };
                case "pad-out-third": return new[] { pad, low, high, mun, Stop.Station("C", "Kerbin", 500e3) };
                case "pad-out-minmus-third": return new[] { pad, low, high, minmus, Stop.Station("C", "Kerbin", 500e3) };
                case "pad-mun-home": return new[] { pad, mun, low, high };
                case "ground-home": return new[] { Stop.Ground("Mun"), low, high };
                case "pad-out-tilted": return new[] { pad, Stop.Station("A", "Kerbin", 150e3, 0.3), Stop.Station("B", "Kerbin", 300e3, 0.3), mun };
                case "out-tilted": return new[] { low, Stop.Station("B", "Kerbin", 300e3, 0.5), mun };
                case "home-tilted": return new[] { mun, Stop.Station("A", "Kerbin", 150e3, 0.5), high };
                case "pad-out-stretched": return new[] { pad, Stop.Station("A", "Kerbin", 150e3, ecc: 0.01), high, mun };
                case "home-stretched": return new[] { mun, Stop.Station("A", "Kerbin", 150e3, ecc: 0.01), high };
                case "tilted-out": return new[] { Stop.Station("A", "Kerbin", 150e3, 5.0), Stop.Station("B", "Kerbin", 300e3, 5.0), mun };
                case "pad-tilted-out": return new[] { pad, Stop.Station("A", "Kerbin", 150e3, 5.0), Stop.Station("B", "Kerbin", 300e3, 5.0), mun };
                case "tilted-out-level": return new[] { Stop.Station("B", "Kerbin", 300e3, 20.0), low, mun };
                case "pad-tilted-out-level": return new[] { pad, Stop.Station("A", "Kerbin", 150e3, 5.0), high, mun };
                case "pad-tilted-out-minmus": return new[] { pad, Stop.Station("A", "Kerbin", 150e3, 5.0), Stop.Station("B", "Kerbin", 300e3, 5.0), minmus };
                case "tilted-out-low-orbit": return new[] { Stop.Station("A", "Kerbin", 150e3, 5.0), Stop.Station("B", "Kerbin", 300e3, 5.0), Stop.Orbit("Kerbin", 310e3, 3.0, 0.0), mun };
                case "pad-tilted-out-low-orbit": return new[] { pad, Stop.Station("A", "Kerbin", 150e3, 5.0), Stop.Station("B", "Kerbin", 300e3, ecc: 0.05), Stop.Orbit("Kerbin", 200e3, 3.0, 0.0), mun };
                case "eccentric-out-and-back": return new[] { Stop.Station("A", "Kerbin", 150e3, ecc: 0.05), high, mun, Stop.Again("A") };
                case "pad-eccentric-out": return new[] { pad, Stop.Station("A", "Kerbin", 150e3, ecc: 0.05), high, mun };
                case "ike": return new[] { Stop.Station("A", "Duna", 80e3), Stop.Station("B", "Duna", 200e3), Stop.Station("I", "Ike", 50e3) };
                case "gilly-home": return new[] { Stop.Station("G", "Gilly", 15e3, 0.0), Stop.Station("A", "Eve", 150e3), Stop.Station("B", "Eve", 300e3) };
                case "minmus-home": return new[] { minmus, low, high };
                case "three": return new[] { pad, low, high, Stop.Station("C", "Kerbin", 500e3), mun };
                default: throw new ArgumentException(shape);
            }
        }

        private LoopFlight Fly(string shape, bool route)
        {
            ForgedFlight made = FlightForge.Forge(world, ForgedFlights.FromUT, Shape(shape));
            made.Name = shape;
            LoopFlight f = ForgedFlights.Play(world, made, route);
            Assert.True(f.Refusal == null, f.Refusal);
            return f;
        }

        // catches: a launch that misses one of the two stations, the moon's edge or the ground, one that waits for years, and a
        // dock drawn on the recorded path alone. On a stretched orbit: a ship that waits beside the first station on a circle, which
        // takes another time for a lap than the station does (jumps of 75 and 1,485 km as it flew on).
        // With a first station tilted by over 2 degrees, stretched or met from a tilted moon: a path turned with it, which hardly ever
        // meets the second, and a second dock held to the first one's limit (18 to 46 km short). On the way out: a launch that is timed by
        // the first one alone (1,800 km beside the second), and a wait beside the first one in the plane of the turned path (a step of 241 km), or docked at a tilted second one by a ship that turns to
        // the moon in a level orbit after it (1,800 km as it leaves that orbit).
        [Theory]
        [InlineData("out-minmus", false, 52.0)]
        [InlineData("pad-out-minmus", true, 52.0)]
        [InlineData("down-first", false, 5.0)]
        [InlineData("out-ground", false, 5.0)]
        [InlineData("out-ground", true, 5.0)]
        [InlineData("pad-out-ground", false, 5.0)]
        [InlineData("out-and-back", false, 7.0)]
        [InlineData("out-and-back", true, 7.0)]
        [InlineData("back-and-on", false, 5.0)]
        [InlineData("back-and-on", true, 5.0)]
        [InlineData("minmus-back-and-on", false, 20.0)]
        [InlineData("back-and-on-tilted", false, 7.0)]
        [InlineData("tilted-back-and-on", false, 40.0)]
        [InlineData("tilted-back-and-on", true, 40.0)]
        [InlineData("tilted-back-and-on-level", false, 40.0)]
        [InlineData("tilted-minmus-back-and-on", false, 60.0)]
        [InlineData("home-steep", false, 40.0)]
        [InlineData("home-steep-both", true, 40.0)]
        [InlineData("home-eccentric", false, 40.0)]
        [InlineData("minmus-home", false, 60.0)]
        [InlineData("gilly-home", false, 60.0)]
        [InlineData("orbits-back-and-on", false, 7.0)]
        [InlineData("pad-out-base", false, 6.0)]
        [InlineData("pad-out-base", true, 6.0)]
        [InlineData("pad-out-third", false, 35.0)]
        [InlineData("pad-out-minmus-third", false, 55.0)]
        [InlineData("pad-mun-home", false, 7.0)]
        [InlineData("pad-mun-home", true, 7.0)]
        [InlineData("ground-home", false, 7.0)]
        [InlineData("pad-out-tilted", false, 7.0)]
        [InlineData("out-tilted", true, 7.0)]
        [InlineData("home-tilted", false, 7.0)]
        [InlineData("pad-out-stretched", false, 7.0)]
        [InlineData("pad-out-stretched", true, 7.0)]
        [InlineData("home-stretched", false, 15.0)]
        [InlineData("home-stretched", true, 15.0)]
        [InlineData("tilted-out", false, 60.0)]
        [InlineData("tilted-out", true, 60.0)]
        [InlineData("tilted-out-level", false, 50.0)]
        [InlineData("eccentric-out-and-back", false, 25.0)]
        [InlineData("pad-tilted-out", false, 60.0)]
        [InlineData("pad-tilted-out", true, 60.0)]
        [InlineData("pad-tilted-out-level", false, 20.0)]
        [InlineData("pad-tilted-out-minmus", false, 60.0)]
        [InlineData("pad-eccentric-out", true, 25.0)]
        [InlineData("tilted-out-low-orbit", false, 60.0)]
        [InlineData("pad-tilted-out-low-orbit", true, 60.0)]
        [InlineData("ike", false, 12.0)]
        public void ItMeetsBoth_OnEveryLaunch(string shape, bool route, double longestDays)
        {
            LoopFlight f = Fly(shape, route);
            AuditResult audit = RuleAudit.Run(f, 4);
            output.WriteLine(string.Format(IC, "{0} route={1} jump {2:F1} m, longest gap {3:F1} days, edge {4:F5}\n{5}\n{6}", shape, route, audit.WorstJump,
                audit.LongestSpacing / 21600.0, audit.WorstEdgeFraction, f.Unit.RelaunchSchedule?.LadderGrid, audit.Table()));
            foreach (LoopEventKind kind in new[] { LoopEventKind.Undock, LoopEventKind.Dock, LoopEventKind.Landing, LoopEventKind.Liftoff })
                Assert.True(audit.Worst(kind) < 5.0, kind + "\n" + audit.Table());
            Assert.True(audit.WorstJump < 100.0 && audit.WorstEdgeFraction < 1e-3, audit.Table());
            Assert.True(audit.LongestSpacing < longestDays * 21600.0, audit.Table());
            foreach (AuditRow dock in audit.Of(LoopEventKind.Dock).Where(d => !d.Event.OnGround))
            {
                LoopStationApproachPlan plan = f.Unit.StationApproach;
                while (plan != null && plan.StationPid != dock.Event.StationPid)
                    plan = plan.Next;
                Assert.True(plan != null, "no approach to " + dock.Event.StationPid);
            }
        }

        // A loop of 1.0.6 passed this flight's last station by 1,900 km, as the first one was counted twice.
        // catches: its ship thrown onto the new timing in the middle of its flight at the update, and a loop that goes on missing
        // that station after it.
        [Theory]
        [InlineData("back-and-on", 0.4)]
        [InlineData("back-and-on", 0.95)]
        [InlineData("tilted-back-and-on", 0.4)]
        [InlineData("tilted-back-and-on", 0.95)]
        [InlineData("tilted-out", 0.4)]
        [InlineData("tilted-out", 0.95)]
        [InlineData("pad-tilted-out", 0.4)]
        [InlineData("pad-tilted-out", 0.95)]
        public void TheShipUnderWayAtTheUpdate_FinishesAsItStarted(string shape, double part)
        {
            LoopFlight l = Fly(shape, false);
            double onUT = l.Mission.LoopAnchorUT, lasts = l.Unit.SpanEndUT - l.Unit.SpanStartUT;
            LoopFlight At(double updateUT, double loadUT, bool savedBy106 = true)
            {
                l.Mission.LoopRules107FromUT = updateUT;
                LoopFlight again = l.Reload(loadUT, savedByThisBuild: !savedBy106);
                Assert.True(again.Refusal == null, again.Refusal);
                return again;
            }
            LoopFlight before = At(onUT + 1000.0 * lasts, onUT);
            double leftUT = LaunchTable.First(before.Unit.EarlierRun.Unit, 3)[2].UT, updatedUT = leftUT + part * lasts;
            LoopFlight after = At(updatedUT, updatedUT);
            // Where 1.0.6 waited for no moon it has a ship on every lap of the station, and all under way finish.
            long last = FirstPassLandingTests.ShipsAt(before, updatedUT).Keys.Max();
            for (double ut = updatedUT + 1.0; ut < leftUT + 0.99 * lasts; ut += lasts / 97.0)
            {
                List<double> were = FirstPassLandingTests.ShipsAt(before, ut).Where(s => s.Key <= last).Select(s => s.Value).ToList();
                Assert.NotEmpty(were);
                foreach (double was in were)
                    Assert.Contains(FirstPassLandingTests.ShipsAt(after, ut).Values, now => Math.Abs(now - was) < 1.0);
            }
            AuditResult audit = RuleAudit.Run(At(updatedUT, updatedUT + 2.0 * lasts, savedBy106: false), 3);
            Assert.True(audit.Worst(LoopEventKind.Dock) < 5.0 && audit.Worst(LoopEventKind.Undock) < 5.0, audit.Table());
        }

        // catches, on one launch in 60 to 250 each: a wait of half a lap past some whole ones flown on a circle, as no other orbit
        // near the station's takes that long, and a ship that comes up to the station where it is over 50 km ahead or behind at
        // the undock (jumps of 50 to 90 km).
        [Theory]
        [InlineData("pad", 0.012, 24)]
        [InlineData("pad", 0.015, 90)]
        [InlineData("home", 0.015, 30)]
        public void OnAMoreStretchedOrbit_NoLaunchJumps(string from, double ecc, int launches)
        {
            Stop first = Stop.Station("A", "Kerbin", 150e3, ecc: ecc), high = Stop.Station("B", "Kerbin", 300e3), mun = Stop.Station("M", "Mun", 50e3);
            ForgedFlight made = FlightForge.Forge(world, ForgedFlights.FromUT,
                from == "pad" ? new[] { Stop.Ground("Kerbin", -0.0972, -74.5577), first, high, mun } : new[] { mun, first, high });
            made.Name = from;
            AuditResult audit = RuleAudit.Run(ForgedFlights.Play(world, made, false), launches);
            output.WriteLine(audit.Table());
            Assert.True(audit.WorstJump < 1000.0 && audit.Worst(LoopEventKind.Dock) < 5.0, "jump " + audit.WorstJump.ToString("F0", IC));
        }

        // A start station whose orbit is tilted by more than 2 degrees: the path would only leave it where the station stands turned
        // as the path is, which is hardly ever. The ship leaves it on whole laps of it, and waits for its moon at the second one.
        // catches: a loop or route that never launches, or only after years, because the recorded flight itself was counted as a launch.
        [Theory]
        [InlineData(2.5, false)]
        [InlineData(3.0, true)]
        [InlineData(10.0, false)]
        public void ATiltedStartStation_StillLaunches(double tilt, bool route)
        {
            ForgedFlight made = FlightForge.Forge(world, ForgedFlights.FromUT, new[]
            {
                Stop.Station("A", "Kerbin", 150e3, tilt), Stop.Station("B", "Kerbin", 300e3, tilt), Stop.Station("M", "Mun", 50e3),
            });
            made.Name = "tilted start";
            LoopFlight f = ForgedFlights.Play(world, made, route);
            Assert.True(f.Refusal == null, f.Refusal);
            Assert.IsType<MoonMeeting>(f.Unit.RelaunchSchedule?.LadderGrid);
            List<LaunchTable.Launch> launches = LaunchTable.First(f.Unit, 5).ToList();
            output.WriteLine(string.Join(" ", launches.Select(l => (l.UT / 21600.0).ToString("F1", IC))));
            Assert.Equal(5, launches.Count);
            Assert.True(launches[4].UT - launches[0].UT < 200.0 * 21600.0);
        }

        // catches: a flight by three stations taken for one by two of them.
        [Fact]
        public void ThreeStationsOnOneWay_AreNotTimedAsTwo()
        {
            LoopFlight f = Fly("three", false);
            Assert.False(f.Unit.RelaunchSchedule?.LadderGrid is MoonMeeting);
        }
    }
}
