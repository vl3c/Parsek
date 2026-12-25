using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Parsek.Reaim;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests.LoopRules
{
    /// <summary>
    /// A loop flies the true transfer windows only where it has room to come up to a day of its launch planet early and
    /// still wait at its target. The wait is for what the flight meets there: a moon to come round, not the planet to turn.
    /// Each flight stays so long at its end that just the seconds a case names are left before the next window, or the one after it.
    /// </summary>
    [Collection("Sequential")]
    public class RoomToWaitTests : IDisposable
    {
        private const double KerbinDay = 21549.425183089825, GillyLap = 388587.377542, HaleLap = 23555.313838, VallLap = 105962.1;
        private readonly ITestOutputHelper output;
        private readonly List<string> log = new List<string>();
        private LoopWorld world;

        public RoomToWaitTests(ITestOutputHelper output)
        {
            this.output = output;
            LoopFlight.ResetProduct();
        }

        public void Dispose()
        {
            world?.Dispose();
            LoopFlight.ResetProduct();
            ParsekLog.ResetTestOverrides();
        }

        private static Stop[] Flight(string name)
        {
            Stop pad = Stop.Ground("Kerbin", -0.0972, -74.5577);
            switch (name)
            {
                case "Gilly": return new[] { pad, Stop.Orbit("Gilly", 20e3, 2.0) };
                case "Gilly's ground": return new[] { pad, Stop.Ground("Gilly"), Stop.Orbit("Gilly", 20e3, 2.0) };
                case "Hale": return new[] { Stop.Ground("Jool", 0.0, 0.0), Stop.Orbit("Hale", 12e3, 2.0) };
                case "Laythe and Vall": return new[] { Stop.Ground("Dres", 0.0, 0.0), Stop.Orbit("Laythe", 60e3, 2.0), Stop.Orbit("Vall", 40e3, 2.0) };
                case "a station far out at Eve": return new[] { pad, Stop.Station("H", "Eve", 15000e3) };
                case "a station low at Duna": return new[] { pad, Stop.Station("D", "Duna", 100e3) };
                default: throw new ArgumentException(name);
            }
        }

        private static double Synodic(LoopFlight l) => TransferWindowMath.SynodicPeriodSeconds(
            l.World.Bodies.OrbitPeriod(l.Unit.ReaimPlan.Value.LaunchBody), l.World.Bodies.OrbitPeriod(l.Unit.ReaimPlan.Value.TargetBody));

        private static double Left(LoopFlight l, int windows)
            => windows * Synodic(l) - (l.Unit.SpanEndUT - l.Unit.SpanStartUT) + (l.Unit.LoiterCuts ?? new List<GhostPlaybackLogic.LoopCut>())
                .Where(c => c.EndUT <= l.Unit.ReaimPlan.Value.RecordedArrivalUT).Sum(c => c.LengthSeconds);

        private LoopFlight Leaving(string flight, double leftSeconds, Func<LoopWorld> make, int windows = 1)
        {
            // The laps of a short stay are not all in the flight, so the second length is still off by a part of one.
            double stay = 5000.0;
            LoopFlight l = Staying(stay);
            for (int i = 0; i < 2; i++)
                l = Staying(stay += Left(l, windows) - leftSeconds);
            Assert.Equal(leftSeconds, Left(l, windows), 1);
            foreach (string s in log.Where(s => s.Contains(" windows") || s.Contains(" ground launch ") || s.Contains("TRUE WINDOWS") || s.Contains("ARRIVAL HOLD")))
                output.WriteLine(s);
            return l;

            LoopFlight Staying(double seconds)
            {
                world?.Dispose();
                LoopFlight.ResetProduct();
                world = make();
                log.Clear();
                ForgedFlight f = FlightForge.Forge(world, ForgedFlights.FromUT, Flight(flight).Concat(new[] { Stop.End(seconds) }).ToArray());
                f.Name = "to " + flight;
                f.AddStationsTo(world);
                f.PutInStore();
                ParsekLog.TestSinkForTesting = log.Add;
                MissionLoopUnitBuilder.SuppressLogging = false;
                LoopFlight made = LoopFlight.FromStore(world, f.Name).Loop();
                Assert.True(made.Refusal == null, made.Refusal);
                Assert.True(made.Unit.IsReaim);
                return made;
            }
        }

        private void Flies(LoopFlight l, bool trueWindows, int everyNth = 1)
        {
            Assert.Equal(trueWindows, log.Any(s => s.Contains("TIMED to its ground")));
            Assert.Equal(!trueWindows, log.Any(s => s.Contains(" keeps whole days: reason=no-room")));
            Assert.Equal(everyNth, (int)Math.Round(l.Unit.CadenceSeconds / Synodic(l)));
            if (everyNth == 1)
                Assert.Equal(trueWindows, Math.Abs(l.Unit.CadenceSeconds - Synodic(l)) < 0.01);
        }

        // catches: the room of a flight to a moon asked for by the planet's day. Gilly goes round Eve in 4.8 days of Eve: the
        // loop took the true windows, had no room there for a launch day and a lap, and launched every second window.
        [Theory]
        [InlineData(GillyLap - 15000.0, true, 2)] // no room every window either way
        [InlineData(GillyLap - 5000.0, false, 1)]
        [InlineData(GillyLap + 5000.0, false, 1)]
        [InlineData(GillyLap + KerbinDay - 500.0, false, 1)]
        [InlineData(GillyLap + KerbinDay + 500.0, true, 1)]
        public void AFlightToAMoon_IsAskedForALapOfIt(double left, bool trueWindows, int everyNth)
        {
            foreach (string flight in new[] { "Gilly", "Gilly's ground" })
            {
                LoopFlight l = Leaving(flight, left, () => LoopWorld.Stock());
                Flies(l, trueWindows, everyNth);
                ParsekLog.SuppressLogging = true;
                AuditResult audit = RuleAudit.Run(l);
                output.WriteLine(audit.Table());
                Assert.DoesNotContain(Situations.Judge(l, audit), b => b.Rule == LoopRule.EdgeJump || b.Rule == LoopRule.Jump || b.Rule == LoopRule.Ground);
            }
        }

        // catches: true windows refused for a day of the planet (28,500 s at Sarnus) where the moon comes round sooner.
        [Theory]
        [InlineData(HaleLap + 36000.0 - 500.0, false)]
        [InlineData(HaleLap + 36000.0 + 500.0, true)]
        [InlineData(28500.0 + 36000.0 + 500.0, true)]
        public void AMoonQuickerThanItsPlanetTurns_AsksForLess(double left, bool trueWindows)
            => Flies(Leaving("Hale", left, () => OuterPlanetsTable.World()), trueWindows);

        // Two moons are waited for until both stand as they did, here one lap of Vall. With less room than that nothing is
        // waited for, and the day of the planet is asked for as ever.
        [Theory]
        [InlineData(VallLap - 5000.0, true)]
        [InlineData(VallLap + 5000.0, false)]
        [InlineData(VallLap + 34800.0 - 500.0, false)]
        [InlineData(VallLap + 34800.0 + 500.0, true)]
        public void AFlightToTwoMoons_IsAskedForTheTimeThatBringsBothBack(double left, bool trueWindows)
            => Flies(Leaving("Laythe and Vall", left, () => LoopWorld.Stock()), trueWindows);

        // catches: the wait asked for as if every flight had one window. This one lasts between one and two: it flew by the hour
        // with no room to wait, and met neither moon.
        [Theory]
        [InlineData(VallLap + 34800.0 - 5000.0, false)]
        [InlineData(VallLap + 34800.0 + 500.0, true)]
        public void ALongerFlightToTwoMoons_IsAskedForItToo(double left, bool trueWindows)
        {
            LoopFlight l = Leaving("Laythe and Vall", left, () => LoopWorld.Stock(), 2);
            Flies(l, trueWindows, 2);
            // With the true windows the ship is aimed at both moons, and may use all the time there is for it.
            Assert.Equal(trueWindows ? left - 34800.0 : VallLap, l.Unit.ArrivalAlignPeriodSeconds, 0);
        }

        // A station at the target is waited for alone: 136,733 s and 3,115 s round.
        [Theory]
        [InlineData("a station far out at Eve", 136733.0 + KerbinDay - 500.0, false)]
        [InlineData("a station far out at Eve", 136733.0 + KerbinDay + 500.0, true)]
        [InlineData("a station low at Duna", 3116.0 + KerbinDay - 500.0, false)]
        [InlineData("a station low at Duna", 3116.0 + KerbinDay + 500.0, true)]
        public void AFlightToAStation_IsAskedForALapOfIt(string flight, double left, bool trueWindows)
            => Flies(Leaving(flight, left, () => LoopWorld.Stock()), trueWindows);

        // A moon that turns once and a half on its way round finds no turn with its landing place there, so the loop waits until
        // the moon and its ground are both back: two laps.
        [Theory]
        [InlineData(2.0 * GillyLap + KerbinDay - 500.0, false)]
        [InlineData(2.0 * GillyLap + KerbinDay + 500.0, true)]
        public void AMoonWhoseGroundComesBackLater_IsAskedForThat(double left, bool trueWindows)
        {
            LoopFlight l = Leaving("Gilly's ground", left, () =>
            {
                LoopWorldBody[] table = LoopWorld.StockTable();
                table.Single(b => b.Name == "Gilly").RotationPeriod = GillyLap / 1.5;
                return LoopWorld.From(table);
            });
            Assert.Equal(2.0 * GillyLap, l.Unit.ArrivalAlignPeriodSeconds, 0);
            Flies(l, trueWindows);
        }
    }
}
