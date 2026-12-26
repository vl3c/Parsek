using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests.LoopRules
{
    /// <summary>
    /// Flights from a moon to a station round its planet and back to that moon (<see cref="MoonRoundTrip"/>), made up and
    /// played through the product.
    /// </summary>
    [Collection("Sequential")]
    public class MoonRoundTripTests : IDisposable
    {
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;

        private readonly ITestOutputHelper output;
        private readonly LoopWorld world;

        public MoonRoundTripTests(ITestOutputHelper output)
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
            Stop k = Stop.Station("K", "Kerbin", 150e3), minmus = Stop.AtBase("Minmus Base", "Minmus", 0.0, 10.0, 60.0), mun = Stop.AtBase("Mun Base", "Mun", 0.0, 10.0, 60.0);
            switch (shape)
            {
                case "minmus": return new[] { minmus, k, Stop.AgainAtBase("Minmus Base") };
                case "minmus-elsewhere": return new[] { minmus, k, Stop.Ground("Minmus") };
                case "minmus-low-orbits": return new[] { minmus, Stop.Orbit("Minmus", 20e3, 3), k, Stop.Orbit("Minmus", 20e3, 3), Stop.AgainAtBase("Minmus Base") };
                case "minmus-kerbin-orbits": return new[] { minmus, Stop.Orbit("Kerbin", 100e3, 3), k, Stop.AgainAtBase("Minmus Base") };
                case "minmus-high": return new[] { minmus, Stop.Station("K", "Kerbin", 2868e3), Stop.AgainAtBase("Minmus Base") };
                case "minmus-orbit": return new[] { Stop.Orbit("Minmus", 40e3, 2), k, Stop.Orbit("Minmus", 40e3, 2) };
                case "mun": return new[] { mun, k, Stop.Ground("Mun") };
                case "mun-low-orbits": return new[] { mun, Stop.Orbit("Mun", 30e3, 2), k, Stop.Orbit("Mun", 30e3, 2), Stop.AgainAtBase("Mun Base") };
                case "gilly": return new[] { Stop.AtBase("Gilly Base", "Gilly", 0.0, 10.0, 60.0), Stop.Station("E", "Eve", 200e3), Stop.AgainAtBase("Gilly Base") };
                case "ike": return new[] { Stop.AtBase("Ike Base", "Ike", 0.0, 10.0, 60.0), Stop.Station("D", "Duna", 150e3), Stop.Ground("Ike") };
                case "mun-high": return new[] { Stop.Ground("Mun"), Stop.Station("K", "Kerbin", 4000e3), Stop.Ground("Mun") };
                case "mun-slow": return new[] { Stop.Ground("Mun"), Stop.Station("K", "Kerbin", 14000e3), Stop.Ground("Mun") };
                case "vall-slow": return new[] { Stop.Ground("Vall"), Stop.Station("J", "Jool", 60000e3), Stop.Ground("Vall") };
                case "tylo-slow": return new[] { Stop.Ground("Tylo"), Stop.Station("J", "Jool", 120000e3), Stop.Ground("Tylo") };
                case "one-way-high": return new[] { Stop.Ground("Mun"), Stop.Station("K", "Kerbin", 4000e3) };
                case "orbits": return new[] { Stop.Ground("Mun"), Stop.Orbit("Kerbin", 500e3, 2), k, Stop.Orbit("Kerbin", 300e3, 2), Stop.Ground("Mun") };
                case "stations": return new[] { Stop.Station("M", "Mun", 50e3), k, Stop.Again("M") };
                case "stations-minmus": return new[] { Stop.Station("N", "Minmus", 50e3), k, Stop.Again("N") };
                case "stations-ike": return new[] { Stop.Station("I", "Ike", 50e3), Stop.Station("D", "Duna", 200e3), Stop.Again("I") };
                case "stations-gilly": return new[] { Stop.Station("G", "Gilly", 15e3), Stop.Station("E", "Eve", 150e3), Stop.Again("G") };
                case "two-stations": return new[] { Stop.Station("M", "Mun", 50e3), k, Stop.Station("H", "Mun", 80e3) };
                case "station-to-base": return new[] { Stop.Station("M", "Mun", 50e3), k, Stop.AtBase("B", "Mun") };
                case "station-to-ground": return new[] { Stop.Station("N", "Minmus", 50e3), k, Stop.Ground("Minmus") };
                case "ground-to-station": return new[] { Stop.Ground("Minmus"), k, Stop.Station("N", "Minmus", 50e3) };
                case "base-on-the-way": return new[] { Stop.Station("M", "Mun", 50e3), k, Stop.AtBase("B", "Mun"), Stop.Again("M") };
                default: throw new ArgumentException(shape);
            }
        }

        private LoopFlight Fly(string shape, bool route)
        {
            ForgedFlight made = FlightForge.Forge(world, ForgedFlights.FromUT, Shape(shape));
            made.Name = shape;
            LoopFlight f = ForgedFlights.Play(world, made, route);
            Assert.True(f.Refusal == null, f.Refusal);
            Assert.True(f.Unit.RelaunchSchedule?.LadderGrid is MoonRoundTrip, "not timed to its station: " + f.Unit.RelaunchSchedule?.LadderGrid);
            return f;
        }

        // catches: a launch that misses the station or the ground, or that jumps at the moon's edge on one of the two ways.
        [Theory]
        [InlineData("minmus", false, 52.0)]
        [InlineData("minmus", true, 52.0)]
        [InlineData("minmus-elsewhere", false, 52.0)]
        [InlineData("minmus-low-orbits", false, 52.0)]
        [InlineData("minmus-low-orbits", true, 52.0)]
        [InlineData("minmus-kerbin-orbits", false, 52.0)]
        [InlineData("minmus-high", false, 52.0)]
        [InlineData("minmus-orbit", false, 52.0)]
        [InlineData("mun", false, 7.0)]
        [InlineData("mun-low-orbits", false, 7.0)]
        [InlineData("mun-low-orbits", true, 7.0)]
        [InlineData("gilly", false, 20.0)]
        [InlineData("ike", false, 7.0)]
        [InlineData("stations", false, 7.0)]
        [InlineData("stations", true, 7.0)]
        [InlineData("stations-minmus", false, 52.0)]
        [InlineData("stations-minmus", true, 52.0)]
        [InlineData("stations-ike", false, 34.0)]
        [InlineData("stations-gilly", false, 20.0)]
        [InlineData("two-stations", false, 7.0)]
        [InlineData("two-stations", true, 7.0)]
        [InlineData("station-to-base", false, 7.0)]
        [InlineData("station-to-ground", false, 52.0)]
        [InlineData("ground-to-station", false, 52.0)]
        [InlineData("base-on-the-way", false, 7.0)]
        public void ItMeetsItsStationAndTheGround_OnEveryLaunch(string shape, bool route, double longestDays)
        {
            LoopFlight f = Fly(shape, route);
            AuditResult audit = RuleAudit.Run(f, 6);
            output.WriteLine(string.Format(IC, "{0} route={1} jump {2:F1} m, longest gap {3:F1} days, edge {4:F5}\n{5}\n{6}", shape, route, audit.WorstJump,
                audit.LongestSpacing / 21600.0, audit.WorstEdgeFraction, f.Unit.RelaunchSchedule.LadderGrid, audit.Table()));
            foreach (LoopEventKind kind in new[] { LoopEventKind.Undock, LoopEventKind.Dock, LoopEventKind.Landing, LoopEventKind.Liftoff })
                Assert.True(audit.Worst(kind) < 5.0, kind + "\n" + audit.Table());
            Assert.True(audit.WorstJump < 1600.0, audit.Table());
            Assert.True(audit.WorstEdgeFraction < 1e-3, audit.Table());
            Assert.True(audit.LongestSpacing < longestDays * 21600.0, audit.Table());
            // catches: a dock back at the moon that is in time and yet drawn on the recorded path alone. A base stands on its ground and needs none.
            foreach (AuditRow dock in audit.Of(LoopEventKind.Dock).Where(d => !d.Event.OnGround))
            {
                LoopStationApproachPlan plan = f.Unit.StationApproach;
                while (plan != null && plan.StationPid != dock.Event.StationPid)
                    plan = plan.Next;
                Assert.True(plan != null, "no approach to " + dock.Event.StationPid);
            }
        }

        // A station that goes round slower than the moon, or so high that the path to it is bent far aside.
        // catches: a loop that never launches because the wait beside such a station never settles, and a ship drawn some
        // hundred km aside where its coast ends, before it docks.
        [Theory]
        [InlineData("mun-high", 30.0)]
        [InlineData("mun-slow", 200.0)]
        [InlineData("vall-slow", 180.0)]
        [InlineData("tylo-slow", 55.0)]
        [InlineData("one-way-high", 30.0)]
        public void AHighStation_IsMetToo(string shape, double longestDays)
        {
            ForgedFlight made = FlightForge.Forge(world, ForgedFlights.FromUT, Shape(shape));
            made.Name = shape;
            LoopFlight f = ForgedFlights.Play(world, made, false);
            Assert.True(f.Refusal == null, f.Refusal);
            Assert.True(f.Unit.RelaunchSchedule?.LadderGrid is LowOrbitMeeting, "not timed");
            AuditResult audit = RuleAudit.Run(f, 4);
            Assert.Equal(4, audit.Launches.Count);
            Assert.True(audit.Launches[0].LaunchUT - f.NowUT < longestDays * 21600.0 && audit.LongestSpacing < longestDays * 21600.0, audit.Table());
            Assert.True(audit.Worst(LoopEventKind.Dock) < 5.0 && audit.WorstJump < 50.0 && audit.WorstEdgeFraction < 1e-3, audit.Table());
        }

        // A stage let go on the way to the edge of the moon's space passes it 2 s after the ship, or before it.
        // catches: that stage read as the ship, and the low orbit the ship waits in not found.
        [Theory]
        [InlineData(2.0)]
        [InlineData(-2.0)]
        public void AStageThatPassesTheEdgeBesideTheShip_IsNotTakenForIt(double laterSeconds)
        {
            ForgedFlight made = FlightForge.Forge(world, ForgedFlights.FromUT, Shape("orbits"));
            double edge = LandingCompanionTests.ShipRows(made).SelectMany(r => r.OrbitSegments).Where(o => o.bodyName == "Kerbin").Min(o => o.startUT);
            OrbitSegment Later(OrbitSegment o)
            {
                o.startUT += Math.Abs(o.startUT - edge) < 1.0 ? laterSeconds : 0.0;
                o.endUT += Math.Abs(o.endUT - edge) < 1.0 ? laterSeconds : 0.0;
                return o;
            }
            foreach (Recording stage in LandingCompanionTests.LetGo(made, edge - 600.0).ToList())
            {
                if (stage.StartUT >= edge + 3000.0)
                {
                    LandingCompanionTests.Drop(made, stage);
                    continue;
                }
                if (stage.EndUT > edge + 3000.0)
                    LandingCompanionTests.Until(stage, edge + 3000.0);
                stage.OrbitSegments = stage.OrbitSegments.Select(Later).ToList();
                stage.TrackSections = stage.TrackSections.Select(t =>
                {
                    t.startUT += Math.Abs(t.startUT - edge) < 1.0 ? laterSeconds : 0.0;
                    t.endUT += Math.Abs(t.endUT - edge) < 1.0 ? laterSeconds : 0.0;
                    t.checkpoints = t.checkpoints?.Select(Later).ToList();
                    return t;
                }).ToList();
                if (Math.Abs(stage.StartUT - edge) < 1.0)
                    stage.ExplicitStartUT = edge + laterSeconds;
                if (Math.Abs(stage.EndUT - edge) < 1.0)
                    stage.ExplicitEndUT = edge + laterSeconds;
            }
            made.Name = "stage";
            LoopFlight f = ForgedFlights.Play(world, made, false);
            Assert.True(f.Refusal == null, f.Refusal);
            Assert.True(f.Unit.RelaunchSchedule?.LadderGrid is MoonRoundTrip, "not timed");
            // Waited for in the ship's own low orbit nearly every lap of the station has a launch.
            Assert.True(((MoonRoundTrip)f.Unit.RelaunchSchedule.LadderGrid).UsableShare > 0.9, f.Unit.RelaunchSchedule.LadderGrid.ToString());
        }

        // catches: a ship on its way that is put somewhere else because its station was pushed meanwhile.
        [Theory]
        [InlineData("minmus", 0.2)]
        [InlineData("minmus", 0.7)]
        [InlineData("minmus-low-orbits", 0.05)]
        [InlineData("minmus-low-orbits", 0.95)]
        public void AShipOnItsWay_FliesOnAsItLeft_WhenItsStationIsPushed(string shape, double share)
        {
            LoopFlight f = Fly(shape, false);
            LaunchTable.Launch flight = LaunchTable.First(f.Unit, 1).Single();
            double now = flight.UT + share * (flight.EndUT - flight.UT);
            Assert.True(f.Unit.RelaunchSchedule.TryGetLadderLaunch(0, out LadderLaunch was));
            world.PushStationsAlong(900.0);
            f.BuildAgain(now);
            Assert.True(f.Refusal == null, f.Refusal);
            Assert.True(f.Unit.RelaunchSchedule.TryGetLadderLaunch(0, out LadderLaunch kept));
            Assert.Equal(was.LaunchUT, kept.LaunchUT, 6);
            Assert.Equal(was.Circling?.Seconds ?? 0.0, kept.Circling?.Seconds ?? 0.0, 6);
            Assert.Equal((was.Later ?? new LadderWait[0]).Select(w => w.Steps * w.StepSeconds), (kept.Later ?? new LadderWait[0]).Select(w => w.Steps * w.StepSeconds));
        }

        // catches: a launch read again from a save that waits elsewhere, or for another time.
        [Theory]
        [InlineData("minmus")]
        [InlineData("minmus-low-orbits")]
        [InlineData("minmus-kerbin-orbits")]
        [InlineData("mun")]
        public void ALaunchReadAgain_IsTheSame(string shape)
        {
            var round = (MoonRoundTrip)Fly(shape, false).Unit.RelaunchSchedule.LadderGrid;
            int read = 0;
            for (long step = 1; step < 4000 && read < 40; step++)
            {
                if (!round.TryReadLaunch(step, out LowOrbitMeeting.Launch made))
                    continue;
                read++;
                LowOrbitMeeting.Launch again = round.Restore(made.LeavesAfterSeconds, made.Wait, made.ToWaits(), out string problem);
                Assert.True(again != null, problem);
                Assert.Equal(made.Changes.Select(c => c.AtUT), again.Changes.Select(c => c.AtUT));
                Assert.All(made.Changes.Zip(again.Changes, (a, b) => Math.Abs(a.Seconds - b.Seconds)), off => Assert.True(off < 1e-3));
                Assert.Equal(made.OfTheMoon.Value.OffsetSeconds, again.OfTheMoon.Value.OffsetSeconds, 3);
                Assert.Equal(made.OfTheMoon.Value.LaterSeconds, again.OfTheMoon.Value.LaterSeconds, 3);
            }
            Assert.True(read >= 40, read.ToString(IC));
        }
    }
}
