using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.Tests.Generators;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>Which launches a loop's row lists from share to share (multiplayer R7-12; design 7.7): 12 ahead, filled up when 4 are
    /// left, the newest 40 past ones, and none that was written ever changes.</summary>
    public class LoopLaunchesTests
    {
        private const double Gap = 25503.765;
        private readonly Dictionary<string, string> treeOf = new Dictionary<string, string> { { "a", "t1" }, { "a2", "t1" }, { "b", "t2" } };
        private readonly HashSet<string> waiting = new HashSet<string>();
        private List<StandingLoop> rows = new List<StandingLoop>();

        /// <summary>A loop that leaves at first + n x gap, as its game knows it at a date: from the launch under way on, so many ahead.</summary>
        internal static StandingLoop Plan(double now, double first = 50000, double gap = Gap, string rec = "a", string tree = "t1", int ahead = 12, double noise = 0.0,
            double orbit = 0.0)
        {
            long from = Math.Max(0, (long)Math.Floor((now - first) / gap));
            int count = ahead + (now >= first ? 1 : 0);
            return List(tree, rec, Enumerable.Range(0, count).Select(i => first + (from + i) * gap + noise), noise, orbit);
        }

        private static StandingLoop List(string tree, string rec, IEnumerable<double> dates, double noise = 0.0, double orbit = 0.0)
        {
            var loop = new StandingLoop { TreeId = tree };
            foreach (double ut in dates)
            {
                var way = new StandingLoopWay();
                var ship = new StandingLoopWayShip { RecordingId = rec };
                ship.Parts.Add(new StandingLoopPart { RecordedUT = 100 + noise, Seconds = 5000, Orbit = -1 });
                ship.Parts.Add(new StandingLoopPart { AfterSeconds = 5000, RecordedUT = 5100 + noise, Seconds = 4000, Orbit = 0 });
                way.Ships.Add(ship);
                var launch = new StandingLoopLaunch { UT = ut, TurnDegrees = Math.IEEERemainder((ut - noise) / 60.0, 360.0) + noise / 50.0 };
                launch.Orbits.Add(new OrbitSegment { bodyName = "Kerbin", semiMajorAxis = 2.5e7 + orbit, eccentricity = 0.95, inclination = (ut - noise) % 30.0, epoch = 4000 });
                LoopLaunches.Add(loop, way, launch);
            }
            return loop;
        }

        private string Share(double now, params StandingLoop[] plans)
        {
            string before = StandingCodec.LoopsText(rows);
            List<StandingLoop> was = rows;
            rows = LoopRows.Next(rows, new PublicLoops(now, plans), treeOf, waiting);
            // They are the newest standing's own.
            Assert.Equal(before, StandingCodec.LoopsText(was));
            return Text(now);
        }

        private string Text(double now) => string.Join("; ", rows.Select(r => FormattableString.Invariant($"{r.TreeId} {r.FromUT}..{r.UntilUT} ")
            + (r.IsListed ? r.Launches.Count - LoopLaunches.Ahead(r, now) + "+" + LoopLaunches.Ahead(r, now) : "even")));

        /// <summary>The hidden parts go on with the row, and a stop with another station is another loop.</summary>
        [Fact]
        public void HiddenParts_StayWithTheRow_AndOthersAreAnotherLoop()
        {
            Func<double, uint[], StandingLoop> plan = (now, parts) =>
            {
                StandingLoop loop = Plan(now);
                LoopLaunches.AddHides(loop, new[] { "a" }, parts);
                return loop;
            };
            Share(0, plan(0, new[] { 5u, 3u }));
            double later = 50000 + 9 * Gap;
            Share(later, plan(later, new[] { 3u, 5u }));
            StandingLoop row = Assert.Single(rows);
            Assert.Equal(12, LoopLaunches.Ahead(row, later));
            Assert.Equal(new[] { 3u, 5u }, Assert.Single(row.Hides).Parts);
            Share(later + 1, plan(later + 1, new[] { 3u }));
            Assert.Equal(new[] { 2, 1 }, rows.Select(r => r.Hides.Single().Parts.Count));
            Share(later + 2, Plan(later + 2));
            Assert.Empty(rows.Last().Hides);
        }

        /// <summary>The turn into a station's orbit is worked out from where that station is now, which shakes a little; by more it is
        /// another launch. Two small turns about far-apart axes are nearly the same one.</summary>
        [Theory]
        [InlineData(10.0, 20.0, 6.0, 1)]
        [InlineData(10.0, 20.0, 6.05, 1)]
        [InlineData(-10.0, 200.0, -6.0, 1)]
        [InlineData(10.0, 20.0, 6.2, 2)]
        [InlineData(14.0, 20.0, 6.0, 2)]
        [InlineData(null, 0.0, 0.0, 2)]
        public void ALaunchTurnedOtherwise_IsAnotherLoop(double? latitude, double longitude, double degrees, int loops)
        {
            Func<StandingLoop, double?, double, double, StandingLoop> tilted = (loop, lat, lon, by) =>
            {
                foreach (StandingLoopLaunch launch in loop.Launches)
                    if (lat.HasValue)
                        launch.Tilts.Add(new StandingLoopTilt { BodyName = "Mun", AxisLatitude = lat.Value, AxisLongitude = lon, Degrees = by });
                return loop;
            };
            Share(40000, tilted(Plan(40000), 10.0, 20.0, 6.0));
            Share(50001, tilted(Plan(50001), latitude, longitude, degrees));
            Assert.Equal(loops, rows.Count);
        }

        /// <summary>Of a flight that is at one body twice, the first turn there and the second are not to be mixed up, nor which part has which.</summary>
        [Theory]
        [InlineData(6.0, 0.0, 1, 1)]
        [InlineData(6.05, 0.05, 1, 1)]
        [InlineData(0.0, 6.0, 1, 2)]
        [InlineData(6.0, 6.0, 1, 2)]
        [InlineData(6.0, 0.0, 0, 2)]
        public void ALaunchWithItsTurnsMixedUp_IsAnotherLoop(double first, double second, int number, int loops)
        {
            Func<double, double, double, int, StandingLoop> twice = (now, one, two, of) =>
            {
                StandingLoop loop = Plan(now);
                foreach (StandingLoopWay way in loop.LoopWays)
                {
                    StandingLoopPart part = way.Ships[0].Parts[1];
                    part.Tilt = of;
                    way.Ships[0].Parts[1] = part;
                }
                foreach (StandingLoopLaunch launch in loop.Launches)
                    foreach (double by in new[] { one, two })
                        launch.Tilts.Add(new StandingLoopTilt { BodyName = "Mun", AxisLatitude = 10.0, AxisLongitude = 20.0, Degrees = by });
                return loop;
            };
            Share(40000, twice(40000, 6.0, 0.0, 1));
            Share(50001, twice(50001, first, second, number));
            Assert.Equal(loops, rows.Count);
        }

        /// <summary>How much a ship hurries follows its station, which shakes a little; by more it is another launch.</summary>
        [Theory]
        [InlineData(-3.0, 0.0, 1)]
        [InlineData(-3.6, 0.4, 1)]
        [InlineData(-5.0, 0.0, 2)]
        // It is where it was to a hundredth of a second.
        [InlineData(-3.0, 5.0, 1)]
        [InlineData(-3.0, 300.0, 2)]
        [InlineData(3.0, 0.0, 2)]
        [InlineData(null, 0.0, 2)]
        public void ALaunchThatHurriesOtherwise_IsAnotherLoop(double? seconds, double later, int loops)
        {
            Func<StandingLoop, double?, double, StandingLoop> hurried = (loop, by, on) =>
            {
                foreach (StandingLoopLaunch launch in loop.Launches)
                    if (by.HasValue)
                        launch.Hurries.Add("a", new List<StationHurry> { new StationHurry { Seconds = by.Value, FromUT = launch.UT + 1000 + on, UntilUT = launch.UT + 2000 + on } });
                return loop;
            };
            Share(40000, hurried(Plan(40000), -3.0, 0.0));
            Share(50001, hurried(Plan(50001), seconds, later));
            Assert.Equal(loops, rows.Count);
        }

        /// <summary>How far beside its orbit a ship begins to circle follows its station, which shakes and turns a little.</summary>
        [Theory]
        [InlineData(60.0, 0.0, 1)]
        [InlineData(140.0, 0.4, 1)]
        [InlineData(180.0, 0.0, 2)]
        [InlineData(60.0, 30.0, 2)]
        // None at all is one of no metres.
        [InlineData(null, 0.0, 1)]
        public void AShipThatBeginsToCircleElsewhere_IsAnotherLoop(double? meters, double later, int loops)
        {
            Func<StandingLoop, double?, double, StandingLoop> aside = (loop, by, on) =>
            {
                foreach (StandingLoopLaunch launch in loop.Launches)
                    if (by.HasValue)
                        launch.Asides.Add("a", new ShipAside { FromUT = launch.UT + 100, UntilUT = launch.UT + 5000 + on, Offset = new Vector3d(0.0, by.Value, 0.0) });
                return loop;
            };
            Share(40000, aside(Plan(40000), 60.0, 0.0));
            Share(50001, aside(Plan(50001), meters, later));
            Assert.Equal(loops, rows.Count);
            Assert.All(rows[0].Launches, l => Assert.Equal(60.0, l.AsideOf("a").Value.Offset.y));
        }

        /// <summary>Another way in along the station's orbit is another loop. One that moved with a shake of the station is not, also
        /// where it has one row more: 0.1 degrees seen from 9 km are 16 m.</summary>
        [Theory]
        [InlineData(0.0, 1)]
        [InlineData(12.0, 1)]
        [InlineData(500.0, 2)]
        public void AShipLedInAnotherWay_IsAnotherLoop(double meters, int loops)
        {
            Func<StandingLoop, double, StandingLoop> led = (loop, by) =>
            {
                var beside = new StandingLoopBeside();
                beside.Along.Add(new StandingLoopPlace { RecordedUT = 200, Y = -9000 + by, RotationW = 1f });
                if (by > 0.0)
                    beside.Along.Add(new StandingLoopPlace { RecordedUT = 250, Y = -4550 + 0.5 * by, RotationW = 1f });
                beside.Along.Add(new StandingLoopPlace { RecordedUT = 300, Y = -100, RotationW = 1f });
                loop.LoopWays[0].Ships[0].Besides.Add(beside);
                return loop;
            };
            Share(40000, led(Plan(40000), 0.0));
            Share(50001, led(Plan(50001), meters));
            Assert.Equal(loops, rows.Count);
        }

        /// <summary>The hurries of two shares are compared by where they have the ship, not one by one.</summary>
        [Fact]
        public void AHairOfAHurryBeforeARealOne_IsNoOtherLoop()
        {
            Share(40000, Hurried(40000, false));
            Share(50001, Hurried(50001, true));
            Assert.Single(rows);

            StandingLoop Hurried(double now, bool withHair)
            {
                StandingLoop loop = Plan(now);
                foreach (StandingLoopLaunch launch in loop.Launches)
                {
                    var of = new List<StationHurry>();
                    if (withHair)
                    {
                        of.Add(new StationHurry { Seconds = 0.0011, FromUT = launch.UT + 100, UntilUT = launch.UT + 200 });
                        of.Add(new StationHurry { Seconds = -0.0011, FromUT = launch.UT + 300, UntilUT = launch.UT + 400 });
                    }
                    of.Add(new StationHurry { Seconds = 3, FromUT = launch.UT + 1000, UntilUT = launch.UT + 2000 });
                    launch.Hurries.Add("a", of);
                }
                return loop;
            }
        }

        /// <summary>A ship that comes a hair early or late may be said to hurry at one share and not at the next.</summary>
        [Fact]
        public void AHairOfAHurry_IsNoOtherLoop()
        {
            StandingLoop with = Plan(50001);
            with.Launches[1].Hurries.Add("a", new List<StationHurry> { new StationHurry { Seconds = 0.2, FromUT = with.Launches[1].UT + 1000, UntilUT = with.Launches[1].UT + 2000 } });
            Share(40000, Plan(40000));
            Share(50001, with);
            Assert.Single(rows);
        }

        [Fact]
        public void TwelveAhead_AreFilledUpWhenFourAreLeft_AndTheNewestFortyArePast()
        {
            Assert.Equal("t1 50000.. 0+12", Share(40000, Plan(40000)));
            Assert.Single(rows[0].LoopWays);
            int texts = 0;
            string text = StandingCodec.LoopsText(rows);
            for (int launch = 0; launch < 200; launch++)
                foreach (double into in new[] { 1.0, 0.3 * Gap, Gap - 1.0 })
                {
                    double now = 50000 + launch * Gap + into;
                    Share(now, Plan(now));
                    string next = StandingCodec.LoopsText(rows);
                    if (next != text)
                    {
                        texts++;
                        Assert.Equal(12, LoopLaunches.Ahead(rows[0], now));
                    }
                    text = next;
                    int ahead = LoopLaunches.Ahead(rows[0], now), past = rows[0].Launches.Count - ahead;
                    Assert.InRange(ahead, 5, 12);
                    Assert.Equal(Math.Min(launch + 1, 40), Math.Min(past, 40));
                    Assert.True(past <= 48);
                }
            // Every eighth launch.
            Assert.Equal(25, texts);
            Assert.Single(rows);
            Assert.Equal(50000, rows[0].FromUT);
        }

        [Fact]
        public void ALaunchWritten_StaysAsItWasWritten_WhenAnotherSceneCountsALittleDifferently()
        {
            Share(60000, Plan(60000));
            string text = StandingCodec.LoopsText(rows);
            Share(60000, Plan(60000, noise: 0.05, orbit: 10));
            Assert.Equal(text, StandingCodec.LoopsText(rows));
            // The new ones are as the plan has them now, the old ones stay.
            double now = 50000 + 8.5 * Gap;
            List<double> before = rows[0].Launches.Select(l => l.UT).ToList();
            Assert.Equal("t1 50000.. 9+12", Share(now, Plan(now, noise: 0.05)));
            Assert.Equal(before, rows[0].Launches.Take(13).Select(l => l.UT));
            Assert.Equal(50000 + 13 * Gap + 0.05, rows[0].Launches[13].UT);
            // More than that is another loop, by its date or by its orbit.
            Assert.Equal("t1 50000.." + FormattableString.Invariant($"{now}") + " 9+0; t1 " + FormattableString.Invariant($"{50000 + 8 * Gap + 0.2}") + ".. 1+12",
                Share(now, Plan(now, noise: 0.2)).Replace(FormattableString.Invariant($"t1 {now}.."), "t1 " + FormattableString.Invariant($"{50000 + 8 * Gap + 0.2}") + ".."));
        }

        [Fact]
        public void AnotherOrbitOrAnotherShip_IsAnotherLoop()
        {
            Share(60000, Plan(60000));
            Share(60001, Plan(60001, orbit: 1000));
            Assert.Equal("t1 50000..60001 1+0; t1 60001.. 1+12", Text(60001));
            Share(60002, Plan(60002, orbit: 1000, rec: "a2"));
            Assert.Equal("t1 50000..60001 1+0; t1 60001..60002 1+0; t1 60002.. 1+12", Text(60002));
        }

        /// <summary>Two ships of one mission under way at once: each has its row, and each goes on by itself.</summary>
        [Fact]
        public void EachShipOfAMission_HasItsOwnRow()
        {
            StandingLoop second(double now, double orbit = 0.0)
            {
                StandingLoop plan = Plan(now, first: 55000, orbit: orbit);
                plan.Number = 1;
                return plan;
            }
            Assert.Equal("t1 50000.. 0+12; t1 55000.. 0+12", Share(40000, Plan(40000), second(40000)));
            Assert.Equal(new[] { 0, 1 }, rows.Select(r => r.Number));
            Share(60000, Plan(60000), second(60000));
            Assert.Equal(2, rows.Count);
            Share(60001, Plan(60001), second(60001, 1000));
            Assert.Equal("t1 50000.. 1+11; t1 55000..60001 1+0; t1 60001.. 1+12", Text(60001));
            Assert.Equal(new[] { 0, 1, 1 }, rows.Select(r => r.Number));
            Share(60002, Plan(60002));
            Assert.Equal(new[] { 0 }, rows.Where(r => !r.UntilUT.HasValue).Select(r => r.Number));
        }

        [Fact]
        public void TurnedOff_ItKeepsItsPastLaunches_AndNoneAfterTheDate()
        {
            Share(60000, Plan(60000));
            Assert.Equal("t1 50000..160000 5+0", Share(160000));
            Assert.Equal("t1 50000..160000 5+0", Share(170000));
            Assert.Equal("t1 50000..160000 5+0; t1 300000.. 0+12", Share(171000, Plan(171000, first: 300000)));
        }

        [Fact]
        public void TurnedOffBeforeItsFirstLaunch_NothingFlew()
        {
            Share(40000, Plan(40000));
            Assert.Equal("", Share(45000));
        }

        [Fact]
        public void APlainLoopThatIsNoneAnyMore_AndBack()
        {
            Share(60000, LoopRowsTests.Plan());
            Assert.Equal("t1 50000..90000 even; t1 90000.. 1+12", Share(90000, Plan(90000, first: 70000)));
            Assert.Equal("t1 50000..90000 even; t1 90000..95000 1+0; t1 95000.. even", Share(95000, LoopRowsTests.Plan()));
        }

        [Fact]
        public void WithNoPlanKnown_OrNotReadYet_OrWaiting_EveryRowStays()
        {
            Share(60000, Plan(60000), Plan(60000, rec: "b", tree: "t2"));
            string text = StandingCodec.LoopsText(rows);
            foreach (PublicLoops now in new[] { null, new PublicLoops(900000, null), new PublicLoops(900000, new StandingLoop[0], new[] { "t1", "t2" }) })
            {
                rows = LoopRows.Next(rows, now, treeOf, waiting);
                Assert.Equal(text, StandingCodec.LoopsText(rows));
            }
            waiting.Add("t1");
            double later = 50000 + 9 * Gap + 1;
            Assert.Equal("t1 50000.. 10+3; t2 50000.. 10+12", Share(later, Plan(later, gap: 2 * Gap), Plan(later, rec: "b", tree: "t2")));
        }

        [Fact]
        public void FewerKnownAhead_AreTakenAsTheyCome()
        {
            Assert.Equal("t1 50000.. 1+2", Share(60000, Plan(60000, ahead: 2)));
            Assert.Equal("t1 50000.. 1+2", Share(60001, Plan(60001, ahead: 2)));
            Assert.Equal("t1 50000.. 1+12", Share(60002, Plan(60002)));
        }

        /// <summary>Whoever warps on for longer than the list reaches has a gap in it, and no second row.</summary>
        [Fact]
        public void AfterAGap_TheListGoesOn()
        {
            Share(60000, Plan(60000));
            double later = 50000 + 100 * Gap + 1;
            Assert.Equal("t1 50000.. 14+12", Share(later, Plan(later)));
        }

        // ------------------------------------------------------------------ rewinds

        [Fact]
        public void AfterARewind_ALoopThatStillFlies_KeepsEveryLaunch()
        {
            double later = 50000 + 20 * Gap + 1, back = 50000 + 12 * Gap + 1;
            for (int i = 0; i <= 20; i++)
                Share(50000 + i * Gap + 1, Plan(50000 + i * Gap + 1));
            string text = StandingCodec.LoopsText(rows);
            Share(back, Plan(back));
            Assert.Equal(text, StandingCodec.LoopsText(rows));
            Assert.Equal("t1 50000.. 13+16", Text(back));
            // Over more than is kept: those of the date come back.
            for (int i = 21; i <= 90; i++)
                Share(50000 + i * Gap + 1, Plan(50000 + i * Gap + 1));
            Assert.True(rows[0].Launches[0].UT > back);
            double before = rows[0].Launches[0].UT - 5 * Gap + 1;
            Share(before, Plan(before));
            Assert.Equal(before - 1, rows.Single().Launches[0].UT, 3);
            Assert.True(rows[0].Launches.Zip(rows[0].Launches.Skip(1), (a, b) => b.UT - a.UT).All(g => Math.Abs(g - Gap) < 1e-3));
            Share(60000, Plan(60000));
            Assert.Equal("t1 50000.. 1+12", Text(60000));
        }

        /// <summary>Rewind after rewind, each over less than the list holds: nearly all of it is ahead of the clock then.</summary>
        [Fact]
        public void AfterManyRewinds_TheListIsNoLongerThanAReaderTakes()
        {
            double now = 50000 + 200 * Gap + 1;
            Share(now, Plan(now));
            for (int i = 0; i < 15; i++)
            {
                now -= 12 * Gap;
                Share(now, Plan(now));
                Assert.InRange(rows.Single().Launches.Count, 1, LoopLaunches.Most);
                Assert.Equal(now - 1, rows[0].Launches[0].UT, 3);
                Assert.True(LoopLaunches.Ahead(rows[0], now) >= 12);
                AssertReadsBack();
            }
            // Played on again, the ones that were dropped come back.
            for (int i = 0; i < 100; i++, now += Gap)
            {
                Share(now, Plan(now));
                Assert.True(LoopLaunches.Ahead(rows.Single(), now) > LoopLaunches.FewAhead);
            }
        }

        [Fact]
        public void AfterARewind_AnEndAheadOfTheClock_IsCut_WithItsLaunches()
        {
            Share(60000, Plan(60000));
            Share(50000 + 7.5 * Gap);
            Assert.Equal("t1 50000..80000 2+0", Share(80000));
            Assert.Equal("", Share(40000));
        }

        [Fact]
        public void MoreRowsThanAStandingTakes_LoseLaunchesThatHaveLeft_BeforeALoopThatFlies()
        {
            double now = 50000 + 60 * Gap + 1;
            var plans = new List<StandingLoop>();
            for (int i = 0; i < 50; i++)
            {
                treeOf["r" + i] = "m" + i.ToString("00");
                plans.Add(List("m" + i.ToString("00"), "r" + i, Enumerable.Range(20, 53).Select(n => 50000 + n * Gap)));
            }
            Share(now, plans.ToArray());
            Assert.Equal(50, rows.Count);
            Assert.True(rows.Sum(StandingCodec.LoopRows) <= StandingCodec.MaxLoopRows);
            Assert.All(rows, r => Assert.Equal(12, LoopLaunches.Ahead(r, now)));
        }

        // catches: a loop that flies gone from the board of the others because the next twelve launches of every loop do not fit.
        [Fact]
        public void MoreLaunchesAheadThanAStandingTakes_LoseTheFurthest_BeforeALoopThatFlies()
        {
            double now = 50000 + 0.5 * Gap;
            StandingLoop[] Plans(int first) => Enumerable.Range(0, 160).Select(i =>
            {
                treeOf["r" + i] = "m" + i.ToString("000");
                return List("m" + i.ToString("000"), "r" + i, Enumerable.Range(first, 12).Select(n => 50000 + n * Gap));
            }).ToArray();
            Assert.True(Plans(1).Sum(StandingCodec.LoopRows) > StandingCodec.MaxLoopRows);
            string told = Share(now, Plans(1));
            void Check()
            {
                Assert.Equal(160, rows.Count);
                Assert.True(rows.Sum(StandingCodec.LoopRows) <= StandingCodec.MaxLoopRows);
                Assert.All(rows, r => Assert.InRange(LoopLaunches.Ahead(r, now), LoopLaunches.FewAhead + 1, 12));
            }
            Check();
            Assert.Contains(rows, r => LoopLaunches.Ahead(r, now) == LoopLaunches.FewAhead + 1);
            // Nothing is told anew while nothing leaves.
            Assert.Equal(told, Share(now, Plans(1)));
            now += Gap;
            Share(now, Plans(2));
            Check();
        }

        // ------------------------------------------------------------------ what is written is read

        private void AssertReadsBack(string context = "")
        {
            ConfigNode node = StandingBuilder.Node();
            ConfigNode trees = node.GetNode("STANDING").GetNode("TREES"), recs = node.GetNode("STANDING").GetNode("RECORDINGS");
            trees.GetNodes("TREE")[0].SetValue("id", "t1");
            foreach (ConfigNode rec in recs.GetNodes("RECORDING"))
                rec.SetValue("tree", "t1");
            StandingBuilder.AddRec(recs, "a").SetValue("tree", "t1");
            Standing s, back;
            string reason;
            Assert.True(StandingCodec.TryRead(StandingBuilder.Bytes(node), out s, out reason), reason);
            s.Loops.AddRange(rows);
            Assert.True(StandingCodec.TryRead(StandingCodec.Write(s, 1), out back, out reason), reason);
            Assert.True(back.LoopsPassedOver.Count == 0, context + string.Join(" ", back.LoopsPassedOver));
            Assert.Equal(StandingCodec.LoopsText(rows), StandingCodec.LoopsText(back.Loops));
        }

        /// <summary>
        /// Days of play with a loop whose launches leave the moment the one before is over, each plan made with a little noise in
        /// its dates and lengths, some of them another loop, with rewinds and with warps past the end of the list.
        /// </summary>
        [Theory]
        [InlineData(1)]
        [InlineData(2)]
        [InlineData(3)]
        public void WhateverIsWritten_IsReadBackWhole(int seed)
        {
            var random = new Random(seed);
            double now = 100000, first = 60007, gap = 20000;
            int sameLoop = 0;
            for (int d = 0; d < 400; d++)
            {
                now += gap * random.NextDouble() * (random.Next(15) == 0 ? 30 : 4);
                if (random.Next(12) == 0)
                    now = Math.Max(100000, now - random.NextDouble() * 25 * gap);
                bool changed = random.Next(25) == 0;
                if (changed)
                    first += random.NextDouble() * gap;
                if (random.Next(50) == 0)
                    gap = 10000 + 20000 * random.NextDouble();
                Func<double> noise = () => 0.0499 * (2 * random.NextDouble() - 1);
                double late = noise(), longer = noise();
                long from = Math.Max(0, (long)Math.Floor((now - first) / gap));
                StandingLoop plan = List("t1", "a", Enumerable.Range(0, 13).Select(i => first + (from + i) * gap + late), late);
                foreach (StandingLoopWay way in plan.LoopWays)
                {
                    StandingLoopPart last = way.Ships[0].Parts[1];
                    last.Seconds = gap - 5000 + longer;
                    way.Ships[0].Parts[1] = last;
                }
                int before = rows.Count;
                Share(now, plan);
                if (rows.Count == before)
                    sameLoop++;
                rows.RemoveAll(r => r.UntilUT < now - 100 * gap);
                AssertReadsBack("day " + d + ": ");
                Assert.All(rows, r => Assert.InRange(r.Launches.Count, 1, LoopLaunches.Most));
            }
            // Noise alone ends no row.
            Assert.True(sameLoop > 300, "only " + sameLoop);
        }

        /// <summary>The list ran out while nothing was shared, and what flies now left before its last launch was over: another loop.</summary>
        [Fact]
        public void APlanThatLeavesTooSoonAfterTheLastLaunch_IsAnotherLoop()
        {
            Share(60000, Plan(60000));
            double last = 50000 + 12 * Gap;
            Share(last + 7000, List("t1", "a", new[] { last + 6000, last + 6000 + Gap }));
            Assert.Equal(2, rows.Count);
            Assert.Equal(last + 7000, rows[0].UntilUT);
            AssertReadsBack();
        }

        // catches: launches told ahead that are no longer planned, left in the row because the new plan begins after the last of them.
        // While none is ahead the row goes on: those of the old plan have flown.
        [Theory]
        [InlineData(1.0, 2)]
        [InlineData(11.5, 2)]
        [InlineData(12.5, 1)]
        public void APlanThatBeginsAfterTheLastLaunch_EndsARowWithLaunchesAhead(double gaps, int loops)
        {
            Share(60000, Plan(60000));
            Assert.Equal(13, rows[0].Launches.Count);
            double now = 60000 + gaps * Gap, far = 50000 + 40 * Gap;
            Share(now, List("t1", "a", new[] { far, far + Gap }));
            Assert.Equal(loops, rows.Count);
            Assert.All(rows.Take(rows.Count - 1), r => Assert.True(r.UntilUT == now && LoopLaunches.Ahead(r, now) == 0));
            Assert.Equal(new[] { far, far + Gap }, rows.Last().Launches.Where(l => l.UT > now).Select(l => l.UT));
            AssertReadsBack();
        }

        // ------------------------------------------------------------------ against a brute-force answer

        /// <summary>
        /// 1,000 days of a player who switches a loop on and off, changes it, rewinds and works in the editor. Beside the rows a
        /// plain list is kept of every launch the game would have shown, a rewind taking back what comes after it, and at every
        /// date the rows show just those, as far back as they are kept.
        /// </summary>
        [Theory]
        [InlineData(1)]
        [InlineData(2)]
        [InlineData(3)]
        public void OverAThousandDaysOfPlay_TheRowsShowWhatFlew(int seed)
        {
            var random = new Random(seed);
            const double day = 21549.425;
            // The game reads its launches on from where it was, so it knows those passed since the last share.
            double now = 100000, first = 0, gap = 0, orbit = 0, read = 0;
            bool on = false;
            // From when on which loop flew: null for none.
            var flew = new List<(double From, double First, double Gap, double Orbit, bool On)>();
            int written = 0;
            for (int d = 0; d < 1000; d++)
            {
                now += day * random.NextDouble() * (random.Next(20) == 0 ? 10 : 2);
                int what = random.Next(40);
                bool changed = true;
                if (what == 0 || (!on && what < 8))
                {
                    on = true;
                    first = now + random.NextDouble() * day;
                    gap = day * (0.8 + 3 * random.NextDouble());
                    orbit = 1000 * d;
                }
                else if (what == 1)
                    on = false;
                else if (what == 2 && now > 200000)
                {
                    now -= random.NextDouble() * Math.Min(now - 100000, 8 * day);
                    flew.RemoveAll(f => f.From > now);
                    // A loop that began later is stamped back to the clock, as MissionStore.RestampLoopsAheadOfClock does.
                    if (on && first > now)
                    {
                        first = now + 100;
                        orbit = 1000 * d + 500;
                    }
                }
                else
                    changed = false;
                if (changed)
                {
                    flew.Add((now, first, gap, orbit, on));
                    read = now;
                }
                bool editor = what == 3 && !changed;
                StandingLoop plan = on ? Plan(read, first, gap, orbit: orbit, ahead: 12 + (int)(Math.Floor((now - first) / gap) - Math.Max(-1, Math.Floor((read - first) / gap)))) : null;
                Func<string> state = () => string.Join(" ", rows.Select(r => FormattableString.Invariant($"{r.FromUT:R} {r.UntilUT:R} {r.Launches.Count} {r.Launches[r.Launches.Count - 1].UT:R}")));
                string text = state();
                rows = LoopRows.Next(rows, new PublicLoops(now, editor ? null : on ? new[] { plan } : new StandingLoop[0]), treeOf, waiting);
                if (!editor)
                    read = now;
                if (state() != text)
                    written++;
                foreach (double back in new[] { 0.0, 0.5 * day, 3 * day, 9 * day, 20 * day * random.NextDouble() })
                {
                    double ut = now - back;
                    int at = flew.FindLastIndex(f => f.From <= ut);
                    double? wants = at < 0 || !flew[at].On || ut < flew[at].First ? (double?)null
                        : flew[at].First + Math.Floor((ut - flew[at].First) / flew[at].Gap) * flew[at].Gap;
                    StandingLoop row = rows.Find(r => r.FromUT <= ut && ut < (r.UntilUT ?? double.PositiveInfinity) || (r.FromUT <= ut && ut == now && !r.UntilUT.HasValue));
                    double? shows = row?.Launches.Where(l => l.UT <= ut).Select(l => (double?)l.UT).LastOrDefault();
                    Assert.True(wants.HasValue == shows.HasValue && (!wants.HasValue || Math.Abs(wants.Value - shows.Value) < 1e-3),
                        FormattableString.Invariant($"day {d} now {now} at {ut}: flew {wants}, shown {shows} of {Text(now)}"));
                }
            }
            Assert.InRange(written, 50, 500);
        }
    }
}
