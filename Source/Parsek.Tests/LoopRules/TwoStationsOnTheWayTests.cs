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
        [InlineData(0.4)]
        [InlineData(0.95)]
        public void TheShipUnderWayAtTheUpdate_FinishesAsItStarted(double part)
        {
            LoopFlight l = Fly("back-and-on", false);
            double onUT = l.Mission.LoopAnchorUT, lasts = l.Unit.SpanEndUT - l.Unit.SpanStartUT;
            LoopFlight At(double updateUT, double loadUT)
            {
                l.Mission.LoopRules107FromUT = updateUT;
                LoopFlight again = l.Reload(loadUT);
                Assert.True(again.Refusal == null, again.Refusal);
                return again;
            }
            LoopFlight before = At(onUT + 6.0 * lasts, onUT);
            double leftUT = LaunchTable.First(before.Unit.EarlierRun.Unit, 3)[2].UT, updatedUT = leftUT + part * lasts;
            LoopFlight after = At(updatedUT, updatedUT);
            for (double ut = updatedUT + 1.0; ut < leftUT + 0.99 * lasts; ut += lasts / 97.0)
            {
                double was = Assert.Single(FirstPassLandingTests.ShipsAt(before, ut).Values);
                Assert.Contains(FirstPassLandingTests.ShipsAt(after, ut).Values, now => Math.Abs(now - was) < 1.0);
            }
            AuditResult audit = RuleAudit.Run(At(updatedUT, updatedUT + 2.0 * lasts), 3);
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

        // The first station, met from a tilted moon, goes round in a tilted plane: the path does not turn with that, and the second one
        // hardly ever stands to it as recorded. The flight is timed without the second.
        // catches: a flight that misses the edge of the moon and the first station too, as it did when nothing timed it.
        [Theory]
        [InlineData("minmus-home", "Kerbin")]
        [InlineData("gilly-home", "Eve")]
        public void ATiltedFirstStation_IsMetStill(string shape, string planet)
        {
            LoopFlight f = Fly(shape, false);
            AuditResult audit = RuleAudit.Run(f, 4);
            output.WriteLine(audit.Table());
            uint first = world.StationPids.First(p => world.StationBody(p) == planet);
            Assert.All(audit.Of(LoopEventKind.Dock).Where(d => d.Event.StationPid == first), d => Assert.True(d.MissMeters < 5.0, audit.Table()));
            Assert.True(audit.WorstEdgeFraction < 1e-3 && audit.WorstJump < 5.0, audit.Table());
        }

        // A start station whose orbit is tilted by more than 2 degrees: the path would only leave it where the station stands turned
        // as the path is, which is hardly ever. The flight is timed as one without the hop.
        // catches: a loop or route that never launches, or only after years, because the recorded flight itself was counted as a launch.
        [Theory]
        [InlineData(2.5, false)]
        [InlineData(3.0, false)]
        [InlineData(3.0, true)]
        [InlineData(5.0, false)]
        public void ATiltedStartStation_StillLaunches(double tilt, bool route)
        {
            ForgedFlight made = FlightForge.Forge(world, ForgedFlights.FromUT, new[]
            {
                Stop.Station("A", "Kerbin", 150e3, tilt), Stop.Station("B", "Kerbin", 300e3, tilt), Stop.Station("M", "Mun", 50e3),
            });
            made.Name = "tilted start";
            LoopFlight f = ForgedFlights.Play(world, made, route);
            Assert.True(f.Refusal == null, f.Refusal);
            Assert.False(f.Unit.RelaunchSchedule?.LadderGrid is MoonMeeting);
            List<LaunchTable.Launch> launches = LaunchTable.First(f.Unit, 5).ToList();
            output.WriteLine(string.Join(" ", launches.Select(l => (l.UT / 21600.0).ToString("F1", IC))));
            Assert.Equal(5, launches.Count);
            Assert.True(launches[4].UT - launches[0].UT < 400.0 * 21600.0);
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
