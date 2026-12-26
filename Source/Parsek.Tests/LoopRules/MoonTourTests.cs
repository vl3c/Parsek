using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests.LoopRules
{
    /// <summary>Flights that visit several moons of one planet (<c>MoonTour</c>, rules file section 7), beyond the first
    /// launches that the matrix rows look at.</summary>
    [Collection("Sequential")]
    public class MoonTourTests : IDisposable
    {
        private readonly List<string> lines = new List<string>();
        private readonly LoopWorld world;

        public MoonTourTests()
        {
            LoopFlight.ResetProduct();
            ParsekLog.TestSinkForTesting = line => lines.Add(line);
            world = LoopWorld.Stock();
        }

        public void Dispose()
        {
            world.Dispose();
            LoopFlight.ResetProduct();
            ParsekLog.ResetTestOverrides();
        }

        private LoopFlight Fly(string name)
            => name.EndsWith("-recorded", StringComparison.Ordinal) ? LoopFlight.Fixture(world, name).Loop() : ForgedFlights.Play(world, name, false);

        // catches: a tour that waits until all its moons are back at their recorded places (17 years for Mun to Minmus),
        // and one that leaves a moon further behind on every launch.
        [Theory]
        [InlineData("mun-minmus-recorded", 0.04)]
        [InlineData("minmus-mun-recorded", 0.2)]
        [InlineData("tylo-bop-recorded", 0.5)]
        [InlineData("laythe-tylo-recorded", 0.03)]
        [InlineData("vall-tylo-recorded", 0.06)]
        [InlineData("vall-transfer-recorded", 0.02)]
        [InlineData("laythe-vall-tylo", 0.03)]
        [InlineData("bop-pol-orbits", 5.0)]
        public void ATour_LeavesOften_AndMeetsItsMoonsForTwoCenturies(string name, double yearsApart)
        {
            LoopFlight f = Fly(name);
            Assert.True(f.Refusal == null, f.Refusal);
            Assert.Contains(lines, l => l.Contains("method=turned-to-moon"));
            List<LaunchTable.Launch> launches = LaunchTable.First(f.Unit, 100);
            Assert.Equal(100, launches.Count);
            for (int i = 1; i < launches.Count; i++)
                Assert.InRange(launches[i].UT - launches[i - 1].UT,
                    f.Unit.SpanEndUT - f.Unit.SpanStartUT, yearsApart * Situations.YearSeconds);
            foreach (double years in new[] { 0.0, 60.0, 200.0 })
            {
                AuditResult audit = RuleAudit.Run(f, 4, f.NowUT + years * Situations.YearSeconds);
                Assert.Equal(4, audit.Launches.Count);
                List<RuleBreak> broken = Situations.Judge(f, audit);
                Assert.True(broken.Count == 0, name + " after " + years + " years: " + string.Join("; ", broken) + "\n" + audit.Table());
            }
        }

        // One ship at a time round one planet (owner ruling 2026-12-24), where the old windows had several under way.
        [Fact]
        public void ATour_FliesOneShipAtATime()
        {
            LoopFlight f = Fly("vall-transfer-recorded");
            Assert.False(GhostPlaybackLogic.OverlapsItself(f.Unit));
        }

        // Laythe, Vall and Tylo go round in 1 : 2 : 4, but for a hair: after a century and a half no launch reaches all three
        // for the usual price. Dearer ones are flown then, not none for centuries.
        [Fact]
        public void MoonsThatDriftOutOfLine_AreFlownToForMore()
        {
            LoopFlight f = Fly("laythe-vall-tylo");
            Assert.Contains(lines, l => l.Contains(" turns to Laythe and Vall and Tylo round Jool: ") && l.Contains("droughts="));
            double last = f.NowUT;
            for (int years = 20; years <= 320; years += 20)
            {
                double ut = LaunchTable.First(f.Unit, 1, f.NowUT + years * Situations.YearSeconds).Single().UT;
                Assert.InRange(ut - last, 0.0, 41.0 * Situations.YearSeconds);
                last = ut;
            }
        }

        // catches: a tour with a part missing between two moons timed as if the ship had flown there.
        [Fact]
        public void ARecordingThatJumpsFromMoonToMoon_IsNotATour()
        {
            Recording At(string moon, double from, double to, uint ship) => new Recording
            {
                RecordingId = moon + from, VesselPersistentId = ship,
                OrbitSegments = new List<OrbitSegment>
                {
                    new OrbitSegment { bodyName = moon, startUT = from, endUT = to, semiMajorAxis = 300e3 },
                },
            };
            bool Read(out MoonTrip trip, out string reason, params Recording[] recordings)
                => MoonTrip.TryRead(recordings.Select(r => new MoonTrip.Piece
                    { Recording = r, FromUT = double.NegativeInfinity, ToUT = double.PositiveInfinity }).ToList(),
                    new HashSet<string>(), world.Bodies, out trip, out reason);

            Assert.True(Read(out MoonTrip tour, out string why, At("Mun", 0, 100, 1), At("Kerbin", 100, 200, 1), At("Minmus", 200, 300, 1),
                At("Kerbin", 300, 400, 1), At("Mun", 400, 500, 1)), why);
            Assert.Equal(new[] { "Mun", "Minmus" }, tour.Moons);
            Assert.True(tour.VisitsSeveralMoons);
            Assert.Equal(4, tour.ShipCrossings.Length);

            Assert.False(Read(out _, out why, At("Mun", 0, 100, 1), At("Kerbin", 100, 200, 1), At("Minmus", 200, 300, 1), At("Mun", 300, 400, 1)));
            Assert.Equal("the recording jumps from one moon to another", why);
            Assert.False(Read(out _, out why, At("Mun", 0, 100, 1), At("Kerbin", 100, 200, 1), At("Duna", 200, 300, 1)));
            Assert.Equal("the flight is not between a planet and its own moons", why);
            Assert.False(Read(out _, out why, At("Mun", 0, 100, 1), At("Kerbin", 100, 200, 1), At("Minmus", 0, 800, 2)));
            Assert.Equal("the flight reaches a moon that nobody is seen to fly to", why);
        }
    }
}
