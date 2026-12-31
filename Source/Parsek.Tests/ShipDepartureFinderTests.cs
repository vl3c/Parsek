using System;
using System.Collections.Generic;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// When a ship beside the player leaves its orbit before it becomes real (flight recorder design 14.6,
    /// "A ship that still has a move ahead"; owner, 2026-12-31: "we only allow Warp to departure in this
    /// type of case").
    /// </summary>
    public class ShipDepartureFinderTests
    {
        private const double Mu = 3.5316e12;
        private const double Never = double.NaN;

        private static OrbitSegment Circle(double altitude, string body = "Kerbin", double inc = 0.0) => new OrbitSegment
        {
            bodyName = body, semiMajorAxis = 600000.0 + altitude, inclination = inc,
        };

        private static ShipStretch Coast(double start, double end, OrbitSegment orbit, Recording rec = null) => new ShipStretch
        {
            StartUT = start, EndUT = end, Orbit = orbit, Recording = rec,
        };

        private static bool Find(double now, OrbitSegment on, out ShipDeparture departure, params ShipStretch[] coasts)
            => ShipDepartureFinder.TryFind(coasts, null, on, now, Never, Mu, out departure);

        // The owner's case: an 80 km station that a later flight takes to 120 km.
        [Fact]
        public void AStationThatGoesTo120Km_LeavesWhenItsCoastEnds()
        {
            Assert.True(Find(100, Circle(80000), out ShipDeparture d,
                Coast(0, 500, Circle(80000)), Coast(600, 900, Circle(120000)), Coast(900, 900, Circle(120000))));
            Assert.Equal(500.0, d.DepartureUT);
            Assert.Equal(100.0, d.CoastStartUT);
            Assert.Equal(DepartureKind.NewOrbit, d.Kind);
            Assert.Equal("Kerbin", d.Destination);
        }

        [Fact]
        public void AStationThatStays_NeverLeaves()
        {
            Assert.False(Find(100, Circle(80000), out _,
                Coast(0, 500, Circle(80000)), Coast(700, 900, Circle(80000)), Coast(900, 900, Circle(80000))));
            Assert.False(Find(100, Circle(80000), out _));
        }

        // "a bump or short rcs puff" keeps Warp to Real: 5 m/s is about 3 km of altitude at 80 km.
        [Theory]
        [InlineData(82500.0, false)]
        [InlineData(84000.0, true)]
        public void ASmallPushIsNoDeparture(double endAltitude, bool leaves)
        {
            Assert.Equal(leaves, Find(100, Circle(80000), out _,
                Coast(0, 500, Circle(80000)), Coast(500, 900, Circle(endAltitude))));
        }

        // Each push alone is small; together they are a move, and it leaves where they pass the limit.
        [Fact]
        public void SmallPushesAddUp()
        {
            Assert.True(Find(0, Circle(80000), out ShipDeparture d,
                Coast(0, 100, Circle(80000)), Coast(100, 200, Circle(82500)),
                Coast(200, 300, Circle(85000)), Coast(300, 400, Circle(87500))));
            Assert.Equal(200.0, d.DepartureUT);
            Assert.Equal(0.0, d.CoastStartUT);
        }

        // April's rule: a ship that is back on its orbit when it becomes real does not count as leaving.
        // An alarm that ends the jump while it is away makes it a departure all the same.
        [Theory]
        [InlineData(double.NaN, false)]
        [InlineData(300.0, false)]
        [InlineData(700.0, true)]
        [InlineData(950.0, false)]
        public void AShipThatComesBack_LeavesOnlyForAnAlarmWhileItIsAway(double alarmUT, bool leaves)
        {
            var coasts = new[]
            {
                Coast(0, 500, Circle(80000)), Coast(600, 800, Circle(120000)),
                Coast(900, 1000, Circle(80000)), Coast(1000, 1000, Circle(80000)),
            };
            Assert.Equal(leaves, ShipDepartureFinder.TryFind(
                coasts, null, Circle(80000), 100, alarmUT, Mu, out ShipDeparture d));
            Assert.Equal(leaves ? 500.0 : 0.0, d.DepartureUT);
        }

        [Fact]
        public void AnotherBody_IsNamed_AlsoWhenTheShipLandsThere()
        {
            var rec = new Recording { TerminalStateValue = TerminalState.Orbiting };
            Assert.True(Find(100, Circle(80000), out ShipDeparture d,
                Coast(0, 500, Circle(80000), rec), Coast(500, 800, Circle(11400000), rec),
                Coast(800, 900, Circle(20000, "Mun"), rec)));
            Assert.Equal(DepartureKind.OtherBody, d.Kind);
            Assert.Equal("Mun", d.Destination);

            var lands = new Recording
            {
                TerminalStateValue = TerminalState.Landed, EndpointBodyName = "Minmus",
            };
            Assert.True(Find(100, Circle(80000), out d,
                Coast(0, 500, Circle(80000), lands), Coast(500, 800, Circle(11400000), lands),
                new ShipStretch { StartUT = 900, EndUT = 900, Recording = lands, OnSurface = true }));
            Assert.Equal(500.0, d.DepartureUT);
            Assert.Equal(DepartureKind.Landing, d.Kind);
            Assert.Equal("Minmus", d.Destination);
        }

        // Physics is on and nothing stored says where the coast ends: the burn itself does.
        [Theory]
        [InlineData(130.0, 130.0)]
        [InlineData(90.0, 100.0)]
        [InlineData(700.0, 100.0)]
        public void WithNoCoastAhead_TheBurnIsTheDeparture(double burnUT, double expected)
        {
            Assert.True(ShipDepartureFinder.TryFind(
                new[] { Coast(600, 900, Circle(120000)) }, new[] { burnUT }, Circle(80000), 100, Never, Mu,
                out ShipDeparture d));
            Assert.Equal(expected, d.DepartureUT);
        }

        [Fact]
        public void TheLimit_IsTheOneOfRoutesAndLoops()
        {
            Assert.Equal(5.0, ShipDepartureFinder.MostPush(Circle(80000), Mu));
            // Round Gilly at 20 km a ship flies at about 16 m/s: a twentieth of that.
            var gilly = new OrbitSegment { bodyName = "Gilly", semiMajorAxis = 33000.0 };
            Assert.Equal(0.05 * Math.Sqrt(8289449.8 / 33000.0), ShipDepartureFinder.MostPush(gilly, 8289449.8), 6);
        }

        // After a stretch with no known coast the last one is what the jump may end on.
        [Fact]
        public void TheCoastItDepartsFrom_BeginsAfterTheGapBeforeIt()
        {
            Assert.True(Find(0, Circle(80000), out ShipDeparture d,
                Coast(0, 100, Circle(80000)), Coast(490, 500, Circle(80500)), Coast(600, 900, Circle(120000))));
            Assert.Equal(500.0, d.DepartureUT);
            Assert.Equal(490.0, d.CoastStartUT);
        }

        // The jump ends 15 s before the departure, on the coast it departs from.
        [Theory]
        [InlineData(500.0, 0.0, 100.0, 485.0)]
        [InlineData(500.0, 490.0, 100.0, 490.0)]
        [InlineData(500.0, double.NaN, 100.0, 485.0)]
        public void TheWarpEndsOnTheCoastBeforeTheDeparture(double departure, double coastStart, double now, double expected)
        {
            Assert.Equal(expected, TimeJumpManager.ResolveDepartureTarget(departure, coastStart, now), 9);
        }

        [Fact]
        public void Pairs_CoverARecordedCoast_AndNothingElse()
        {
            var frames = new List<TrajectoryPoint>();
            for (int i = 0; i <= 200; i++)
                frames.Add(new TrajectoryPoint { ut = 1000.0 + i * 0.5, bodyName = "Kerbin", altitude = 80000 });
            var section = new TrackSection
            {
                environment = SegmentEnvironment.ExoBallistic, referenceFrame = ReferenceFrame.Absolute,
                startUT = 1000, endUT = 1100, frames = frames,
            };
            var pairs = new List<ShipDepartureFinder.SamplePair>();
            ShipDepartureFinder.CollectPairs(section, pairs);
            Assert.InRange(pairs.Count, 2, ShipDepartureFinder.MaxPairsPerSection);
            Assert.Equal(1000.0, pairs[0].StartUT);
            Assert.Equal(1100.0, pairs[pairs.Count - 1].EndUT);
            for (int i = 0; i < pairs.Count; i++)
            {
                Assert.True(pairs[i].Next.ut - pairs[i].Previous.ut >= ShipDepartureFinder.MinPairSeconds);
                if (i > 0) Assert.Equal(pairs[i - 1].EndUT, pairs[i].StartUT);
            }

            pairs.Clear();
            section.environment = SegmentEnvironment.ExoPropulsive;
            ShipDepartureFinder.CollectPairs(section, pairs);
            Assert.Empty(pairs);
        }

        // Asked of every ship nearby every 1.5 s, so a station with a long life ahead must not cost a full
        // comparison (90 microseconds) per coast: 1000 coasts took 92 ms before, about 2 ms now.
        [Theory]
        [InlineData(80000.0)]
        [InlineData(120000.0)]
        public void AThousandCoastsAhead_CostNoStutter(double laterAltitude)
        {
            var coasts = new List<ShipStretch>();
            for (int i = 0; i < 1000; i++)
                coasts.Add(Coast(i * 100, i * 100 + 90, Circle((i < 500 ? 80000 : laterAltitude) + i % 3)));
            double best = double.PositiveInfinity;
            for (int run = 0; run < 5; run++)
            {
                var watch = System.Diagnostics.Stopwatch.StartNew();
                Assert.Equal(laterAltitude > 80000.0, Find(5, Circle(80000), out _, coasts.ToArray()));
                best = System.Math.Min(best, watch.Elapsed.TotalMilliseconds);
            }
            Assert.True(best < 20.0, "took " + best + " ms");
        }

        [Fact]
        public void ListFlights_WalksFromTheDrawnFlightToTheOneThatSpawns()
        {
            var a = new Recording { RecordingId = "a", ExplicitEndUT = 100 };
            var b = new Recording { RecordingId = "b", ExplicitEndUT = 200 };
            var c = new Recording { RecordingId = "c", ExplicitEndUT = 300 };
            Recording Next(Recording r, GhostChain chain) => r == a ? b : r == b ? c : null;
            Assert.Equal(new[] { a, b, c }, NearbySpawnTargetResolver.ListFlights(a, c, r => null, Next));
            Assert.Equal(new[] { c }, NearbySpawnTargetResolver.ListFlights(c, c, r => null, Next));
            // A step the list does not know still ends at the flight that spawns.
            Assert.Equal(new[] { a, c }, NearbySpawnTargetResolver.ListFlights(a, c, r => null, (r, k) => null));
        }
    }
}
