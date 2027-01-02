using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>What the watch over the flown ship notes, and when (multiplayer R9-03), for a ship made of numbers.</summary>
    [Collection("Sequential")]
    public class FlightNoteWatchTests
    {
        private sealed class Ship : INotedShip
        {
            public double GForce { get; set; }
            public bool IsDown { get; set; }
            public double SinkSpeed { get; set; }
            public string World { get; set; } = "Kerbin";
            public bool InOrbit { get; set; }
            public int PartCount { get; set; } = 10;
            public double Thrust { get; set; }
            public double Antennas { get; set; } = double.NaN;
            public double Hottest { get; set; } = double.NaN;
            public double Coldest { get; set; } = double.NaN;
            public double Pressure { get; set; } = double.NaN;
            public double Gravity { get; set; } = double.NaN;
            public double Signal { get; set; } = double.NaN;
            public double Ore { get; set; } = double.NaN;
            internal double Weight = 20, Value = 5000;
            internal object Busy;
            internal int Weighings;

            public bool IsSending(object antenna) => ReferenceEquals(antenna, Busy);

            public bool Weigh(out double weight, out double value, out int parts)
            {
                Weighings++;
                weight = Weight;
                value = Value;
                parts = PartCount;
                return PartCount > 0;
            }
        }

        private readonly Ship ship = new Ship();
        private readonly FlightNoteWatch watch = new FlightNoteWatch();
        private List<FlightNote> notes;
        private double ut = 1000;

        private void Begin(bool isLaunch = false) => watch.Begin(ship, notes, note => FlightNoteList.Insert(ref notes, note), ut, isLaunch);

        /// <summary>Fifty ticks a second.</summary>
        private void Fly(double seconds, Action each = null)
        {
            for (int i = (int)Math.Round(seconds * 50); i > 0; i--)
            {
                ut += 0.02;
                each?.Invoke();
                watch.Tick(ut, ut);
            }
        }

        private double[] Values(FlightNoteKind kind) => (notes ?? new List<FlightNote>()).Where(n => n.Kind == kind).Select(n => n.Value).ToArray();

        private double? Last(FlightNoteKind kind) => FlightNoteList.Best(notes, kind)?.Value;

        [Fact]
        public void AtItsLaunch_AShipIsWeighedOnce()
        {
            ship.IsDown = true;
            Begin(isLaunch: true);
            Assert.Equal(new[] { 20.0 }, Values(FlightNoteKind.LaunchWeight));
            Assert.Equal(new[] { 5000.0 }, Values(FlightNoteKind.LaunchValue));
            ship.Weight = 10;
            Begin(isLaunch: true);
            Assert.Single(Values(FlightNoteKind.LaunchWeight));
            notes = null;
            Begin();
            Assert.Null(notes);
        }

        [Fact]
        public void AnOrbitIsNoted_OnceItHolds()
        {
            Begin();
            ship.InOrbit = true;
            Fly(1.9);
            Assert.Empty(Values(FlightNoteKind.OrbitWeight));
            ship.InOrbit = false;
            Fly(1);
            ship.InOrbit = true;
            Fly(1.9);
            Assert.Empty(Values(FlightNoteKind.OrbitWeight));
            Fly(0.5);
            Assert.Equal(new[] { 20.0 }, Values(FlightNoteKind.OrbitWeight));
            Assert.Equal(new[] { 5000.0 }, Values(FlightNoteKind.OrbitValue));
            Assert.Equal(new[] { 10.0 }, Values(FlightNoteKind.OrbitParts));
            Assert.Equal("Kerbin", notes[0].World);
            // It stays there, and no part is walked again.
            Fly(100);
            Assert.Equal(1, ship.Weighings);

            // Back from a burn it is lighter: nothing new. Round another world it is.
            ship.Weight = 18;
            ship.InOrbit = false;
            Fly(5);
            ship.InOrbit = true;
            Fly(5);
            Assert.Single(Values(FlightNoteKind.OrbitWeight));
            ship.InOrbit = false;
            Fly(5);
            ship.InOrbit = true;
            ship.World = "Mun";
            Fly(5);
            Assert.Equal(new[] { 20.0, 18 }, Values(FlightNoteKind.OrbitWeight));
        }

        [Theory]
        [InlineData(10.5, 1)]
        [InlineData(9.5, 0)]
        public void ATouch_ComesAfterTenSecondsOffTheGround(double off, int touches)
        {
            ship.IsDown = true;
            Begin();
            Fly(5);
            ship.IsDown = false;
            ship.SinkSpeed = 3.5;
            Fly(off);
            ship.IsDown = true;
            ship.SinkSpeed = 0;
            Fly(9);
            Assert.Equal(Enumerable.Repeat(3.5, touches), Values(FlightNoteKind.Touchdown));
            Assert.Empty(Values(FlightNoteKind.LandedWeight));
            Fly(2);
            Assert.Equal(touches, Values(FlightNoteKind.LandedWeight).Length);
            Fly(50);
            Assert.Equal(touches, ship.Weighings);
        }

        [Fact]
        public void AStopWeighsWhatIsLeftBeforeItsTime_ButNotTwoShipsThatDocked()
        {
            Begin();
            Fly(1);
            ship.IsDown = ship.InOrbit = true;
            Fly(1);
            watch.Flush(ut, isStop: false);
            Assert.Equal(0, ship.Weighings);
            ship.PartCount = 25;
            watch.Flush(ut, isStop: true);
            Assert.Equal(0, ship.Weighings);
            ship.PartCount = 10;
            watch.Flush(ut, isStop: true);
            Assert.Equal(new[] { 20.0 }, Values(FlightNoteKind.LandedWeight));
            Assert.Equal(new[] { 20.0 }, Values(FlightNoteKind.OrbitWeight));
        }

        /// <summary>The rule is the lowest of a whole second, so a jolt is none.</summary>
        [Fact]
        public void AGForceMustHoldForASecond()
        {
            Begin();
            ship.GForce = 1;
            Fly(3);
            ship.GForce = 9;
            Fly(0.9);
            ship.GForce = 1;
            Fly(3);
            watch.Flush(ut, false);
            Assert.Equal(1, Last(FlightNoteKind.GForce));
            ship.GForce = 9;
            Fly(0.5);
            ship.GForce = 6;
            Fly(0.54);
            ship.GForce = 1;
            Fly(1);
            Assert.Equal(6, Last(FlightNoteKind.GForce));
            ship.GForce = 9;
            Fly(1.1);
            Assert.Equal(9, Last(FlightNoteKind.GForce));
        }

        [Fact]
        public void AGForceOverATimeNobodySaw_IsNone()
        {
            Begin();
            ship.GForce = 9;
            Fly(0.6);
            ut += 5;
            Fly(0.6);
            Assert.Null(Last(FlightNoteKind.GForce));
            ut -= 3;
            Fly(0.9);
            Assert.Null(Last(FlightNoteKind.GForce));
            Fly(0.2);
            Assert.Equal(9, Last(FlightNoteKind.GForce));
        }

        /// <summary>The same numbers as a search over every second of a noisy flight.</summary>
        // catches: the low of before a parachute opened, held against the whole time that the g-force fell after it.
        [Fact]
        public void AFallingGForce_IsNotHeldDownByWhatWasBeforeIt()
        {
            Begin();
            ship.GForce = 0;
            Fly(2);
            double g = 3;
            Fly(20, () => ship.GForce = g -= 0.001);
            watch.Flush(ut, false);
            Assert.InRange(Last(FlightNoteKind.GForce) ?? 0, 2.9, 3.0);
        }

        [Fact]
        public void TheGForce_IsTheHighestLowOfAnySecond()
        {
            var random = new Random(3);
            var seen = new List<double>();
            Begin();
            double g = 1;
            Fly(120, () =>
            {
                g = Math.Max(0, g + random.NextDouble() - 0.497);
                ship.GForce = g;
                seen.Add(g);
            });
            watch.Flush(ut, false);
            double best = Enumerable.Range(0, seen.Count - 50).Max(i => seen.Skip(i).Take(51).Min());
            Assert.InRange(Last(FlightNoteKind.GForce).Value, best - 0.6, best + 0.001);
        }

        [Fact]
        public void ABestIsNotedInSteps_AndExactlyAtAFlush()
        {
            Begin();
            ship.Thrust = 1000;
            Fly(0.3);
            ship.Thrust = 1090;
            Fly(0.3);
            Assert.Equal(new[] { 1000.0 }, Values(FlightNoteKind.Thrust));
            double at = ut;
            ship.Thrust = 200;
            Fly(5);
            watch.Flush(ut, false);
            watch.Flush(ut, false);
            Assert.Equal(new[] { 1000.0, 1090 }, Values(FlightNoteKind.Thrust));
            Assert.InRange(notes.Last(n => n.Kind == FlightNoteKind.Thrust).UT, at - 0.31, at);
            ship.Thrust = 1200;
            Fly(0.3);
            Assert.Equal(1200, Last(FlightNoteKind.Thrust));
            Assert.Equal(3, watch.Written);
        }

        [Fact]
        public void TheCostOfAWatch_LeavesItsLongestTickOutOfTheMean()
        {
            long second = System.Diagnostics.Stopwatch.Frequency;
            var cost = new FlightNoteCost();
            Assert.Equal("Watch cost: rec=r ticks=0 ms=0.00 longestMs=0.000 usEach=0.0", cost.Line("r"));
            cost.Add(second / 50);
            Assert.Equal("Watch cost: rec=r ticks=1 ms=20.00 longestMs=20.000 usEach=0.0", cost.Line("r"));
            for (int i = 0; i < 100; i++)
                cost.Add(second / 50000);
            Assert.Equal("Watch cost: rec=r ticks=101 ms=22.00 longestMs=20.000 usEach=20.0", cost.Line("r"));
        }

        [Fact]
        public void TheColdestIsTheLeast_AndWhatCannotBeReadIsNone()
        {
            Begin();
            ship.Coldest = ship.Hottest = 290;
            Fly(0.3);
            ship.Coldest = ship.Hottest = 120;
            Fly(0.3);
            Assert.Equal(120, Last(FlightNoteKind.Coldest));
            Assert.Equal(290, Last(FlightNoteKind.Hottest));
            ship.Coldest = double.NaN;
            ship.Antennas = 0;
            Fly(0.3);
            foreach (FlightNoteKind kind in new[] { FlightNoteKind.Antennas, FlightNoteKind.Pressure, FlightNoteKind.Gravity, FlightNoteKind.Signal, FlightNoteKind.Ore, FlightNoteKind.Transmission })
                Assert.Empty(Values(kind));
        }

        /// <summary>A drill is asked once a second, and the lower of two looks in a row counts.</summary>
        [Fact]
        public void OreNeedsTwoLooks()
        {
            Begin();
            ship.Ore = 0.12;
            Fly(0.3);
            Assert.Empty(Values(FlightNoteKind.Ore));
            ship.Ore = double.NaN;
            Fly(3);
            Assert.Empty(Values(FlightNoteKind.Ore));
            ship.Ore = 0.12;
            Fly(2.3);
            Assert.Equal(new[] { 0.12 }, Values(FlightNoteKind.Ore));
        }

        [Fact]
        public void ATransmission_IsAllThatOneAntennaSentWithoutABreak()
        {
            object dish = new object(), stick = new object();
            Begin();
            ship.Busy = dish;
            watch.Sent(dish, 10, ut);
            Fly(1);
            watch.Sent(dish, 5, ut);
            watch.Sent(stick, 12, ut);
            Assert.Equal(15, Last(FlightNoteKind.Transmission));
            ship.Busy = null;
            Fly(0.1);
            ship.Busy = dish;
            watch.Sent(dish, 14, ut);
            watch.Flush(ut, false);
            Assert.Equal(15, Last(FlightNoteKind.Transmission));
            watch.Sent(dish, 2, ut);
            watch.Sent(null, 200, ut);
            watch.Sent(dish, 0, ut);
            watch.Flush(ut, false);
            Assert.Equal(16, Last(FlightNoteKind.Transmission));
        }

        /// <summary>A recording that is taken up again goes on from its bests.</summary>
        [Fact]
        public void TakenUpAgain_ItGoesOn()
        {
            FlightNoteList.Insert(ref notes, FlightNote.Of(FlightNoteKind.Thrust, 500, 900, "Kerbin"));
            Begin();
            ship.Thrust = 800;
            Fly(1);
            watch.Flush(ut, false);
            Assert.Single(notes);
            watch.End();
            ship.Thrust = 5000;
            Fly(1);
            watch.Flush(ut, true);
            watch.Sent(ship, 5, ut);
            Assert.Single(notes);
            Assert.False(watch.IsOn);
        }

        /// <summary>A flight to the Mun and back with every instrument aboard stays small in the save, and a range however long stays whole.</summary>
        [Fact]
        public void TheNotesOfAFlight_AreFew()
        {
            ship.IsDown = true;
            Begin(isLaunch: true);
            ship.IsDown = false;
            double t = 0;
            Fly(600, () =>
            {
                t += 1.0 / 30000;
                ship.GForce = 1 + 4 * Math.Sin(t * 30) * Math.Sin(t * 30);
                ship.Thrust = 1500 * (1 - t) + 300 * Math.Sin(t * 50);
                ship.Hottest = 290 + 1500 * t * t;
                ship.Coldest = 290 - 220 * t;
                ship.Pressure = 101 * Math.Exp(-t * 60);
                ship.Gravity = 9.8 * (1 - 0.9 * t);
                ship.Signal = 600000 + 12000000 * t;
                ship.Antennas = t < 0.1 ? double.NaN : 3;
                ship.InOrbit = t > 0.1;
            });
            ship.IsDown = true;
            Fly(20);
            watch.Flush(ut, true);
            Assert.InRange(BytesOf(notes), 1000, 2600);
            FlightNoteKind[] instruments = { FlightNoteKind.Hottest, FlightNoteKind.Coldest, FlightNoteKind.Pressure, FlightNoteKind.Gravity };
            Assert.InRange(BytesOf(notes.FindAll(n => !instruments.Contains(n.Kind))), 500, 1400);
            Assert.All(notes.GroupBy(n => n.Kind), k => Assert.InRange(k.Count(), 1, FlightNoteList.MaxOfAKind));

            for (int i = 0; i < 400; i++)
            {
                ship.Pressure = Math.Pow(1.12, i);
                Fly(0.22);
            }
            Assert.InRange(Values(FlightNoteKind.Pressure).Length, 16, FlightNoteList.MaxOfAKind);
            Assert.InRange(Last(FlightNoteKind.Pressure).Value, Math.Pow(1.12, 399) * 0.2, Math.Pow(1.12, 399) * 1.01);
        }

        private static int BytesOf(List<FlightNote> notes)
        {
            var rec = new ConfigNode("RECORDING");
            FlightNotesCodec.Serialize(rec, notes);
            return rec.ToString().Length;
        }

        [Fact]
        public void ATick_MakesNoGarbage()
        {
            Begin();
            ship.GForce = 1;
            ship.Thrust = 100;
            ship.Hottest = 300;
            Fly(5);
            long before = GC.CollectionCount(0);
            for (int i = 0; i < 2000000; i++)
            {
                ut += 0.02;
                watch.Tick(ut, ut);
            }
            // One object of 24 bytes a tick would be 48 MB: many collections.
            Assert.InRange(GC.CollectionCount(0) - before, 0, 2);
        }
    }
}
