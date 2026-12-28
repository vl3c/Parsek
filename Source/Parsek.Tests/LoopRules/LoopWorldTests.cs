using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Parsek.Reaim;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests.LoopRules
{
    /// <summary><see cref="LoopWorld"/>: one set of numbers behind the KSP objects, the body source and the stations, and
    /// those numbers are the ones the committed flights were flown in.</summary>
    [Collection("Sequential")]
    public class LoopWorldTests : IDisposable
    {
        private static readonly CultureInfo IC = CultureInfo.InvariantCulture;
        private readonly ITestOutputHelper output;

        public LoopWorldTests(ITestOutputHelper output)
        {
            this.output = output;
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            RecordingStore.SuppressLogging = true;
            OptimizerRepeatPassSweepTests.Reset();
        }

        public void Dispose()
        {
            OptimizerRepeatPassSweepTests.Reset();
            RecordingStore.SuppressLogging = false;
            ParsekLog.ResetTestOverrides();
        }

        // catches: a body whose IBodyInfo numbers part from the KSP object the resolver reads, or from the tables the
        // existing tests use.
        [Fact]
        public void TheBodySource_ReadsTheSameNumbersAsTheObjects()
        {
            using (LoopWorld w = LoopWorld.Stock())
            {
                Assert.Equal(17, w.Names.Count());
                var game = new OrbitArrivalTurnFixtureTests.RotatingStockBodies(gameYears: true);
                foreach (string n in w.Names)
                {
                    CelestialBody b = w[n];
                    Assert.Equal(b.Radius, w.Bodies.Radius(n));
                    Assert.Equal(b.gravParameter, w.Bodies.GravParameter(n));
                    Assert.Equal(b.rotationPeriod, w.Bodies.RotationPeriod(n));
                    Assert.Equal(w.ParentOf(n), w.Bodies.ReferenceBodyName(n));
                    if (n == "Sun")
                    {
                        Assert.Null(w.Bodies.ReferenceBodyName(n));
                        Assert.True(double.IsNaN(w.Bodies.OrbitPeriod(n)));
                        continue;
                    }
                    Assert.Equal(w.ParentOf(n), b.referenceBody.bodyName);
                    Assert.Equal(b.orbit.period, w.Bodies.OrbitPeriod(n));
                    Assert.InRange(w.Bodies.OrbitPeriod(n) / game.OrbitPeriod(n), 1 - 1e-6, 1 + 1e-6);
                    Assert.InRange(w.Bodies.RotationPeriod(n) / game.RotationPeriod(n), 1 - 1e-6, 1 + 1e-6);
                    Assert.InRange(w.Bodies.OrbitalVelocity(n) / game.OrbitalVelocity(n), 1 - 1e-3, 1 + 1e-3);
                }
                Assert.True(((IBodyOrbitLimitsSource)w.Bodies).TryGetOrbitLimits("Jool", out BodyOrbitLimits jool));
                Assert.Equal(5, jool.Moons.Length);
                Assert.True(((IStationGeometrySource)w.Bodies).BodyRotationOf("Ike").HasValue);
                Assert.Null(((IStationGeometrySource)w.Bodies).BodyRotationOf("Nowhere"));
            }
        }

        // A moon's position is its planet's plus its own orbit; turning the world frame turns everything alike.
        // catches: a parent left out of the sum, a frame that does not turn with the rest.
        [Fact]
        public void EveryPosition_IsRelativeToTheSun_InOneFrame()
        {
            const double ut = 12345678.9;
            double Between(LoopWorld w) => (w.SurfacePos("Kerbin", -0.1, -74.6, 70.0, ut) - w.BodyPos("Mun", ut)).magnitude
                + (w.BodyPos("Laythe", ut) - w.BodyPos("Minmus", ut)).magnitude;
            double flat;
            using (LoopWorld w = LoopWorld.Stock())
            {
                Assert.Equal(0.0, w.BodyPos("Sun", ut).magnitude);
                Assert.Equal(12000000.0, (w.BodyPos("Mun", ut) - w.BodyPos("Kerbin", ut)).magnitude, 3);
                Vector3d v = (w.BodyPos("Mun", ut + 1.0) - w.BodyPos("Mun", ut - 1.0)) / 2.0;
                Assert.True((v - w.BodyVel("Mun", ut)).magnitude < 0.01);
                flat = Between(w);
            }
            using (LoopWorld w = LoopWorld.Stock(137.0))
                Assert.InRange(Between(w) - flat, -1.0, 1.0);
        }

        // catches: a body without its spin, or turning the wrong way. The first loops followed in the game (CLG-2 to 4) stood up to
        // 46 m beside the calculated ones in every burn: without the spin a burn is drawn straight from point to point (CoastArc).
        [Fact]
        public void TheSpinOfABody_IsHowItsGroundMoves()
        {
            const double ut = 12345678.9;
            using (LoopWorld w = LoopWorld.Stock())
            {
                w.SpinBodies();
                foreach (string n in new[] { "Kerbin", "Mun", "Duna" })
                {
                    Vector3d At(double t)
                    {
                        w.StandAt(t, n);
                        return w[n].GetWorldSurfacePosition(20.0, 50.0, 1000.0) - w[n].position;
                    }
                    Vector3d moves = (At(ut + 1.0) - At(ut - 1.0)) / 2.0;
                    Assert.InRange((Vector3d.Cross(w[n].angularVelocity, At(ut)) - moves).magnitude / moves.magnitude, 0.0, 1e-4);
                }
            }
        }

        // catches: a test seam left installed, which would make the next class of the collection read this world.
        [Fact]
        public void Dispose_PutsEverySeamBack()
        {
            Planetarium.CelestialFrame zup = Planetarium.Zup;
            using (LoopWorld.Stock(55.0))
            {
                Assert.NotNull(ReaimPlaybackResolver.BodyLookupForTesting("Pol"));
                Assert.Equal(17, ParsekFlight.PlaybackBodies().Count);
            }
            Assert.Null(ReaimPlaybackResolver.BodyLookupForTesting);
            Assert.Null(ParsekFlight.PlaybackBodiesForTesting);
            Assert.Null(LiveVesselSnapshot.BodyResolverForTesting);
            Assert.Equal(zup.X.x, Planetarium.Zup.X.x);
        }

        // A planet pack: another table, a moon named before its planet, another root.
        [Fact]
        public void From_TakesAnotherSystem()
        {
            var table = new[]
            {
                new LoopWorldBody { Name = "Tekto", Parent = "Sarnus", Sma = 97355304, Ecc = 0.028, IncDeg = 9.4, Radius = 280000, Mu = 1.92e11, RotationPeriod = 1, Soi = 8637005, AtmosphereDepth = 95000, TidallyLocked = true },
                new LoopWorldBody { Name = "Sarnus", Parent = "Helios", Sma = 125798522368, Ecc = 0.0534, IncDeg = 2.02, LanDeg = 184, Radius = 5300000, Mu = 8.2089702e13, RotationPeriod = 28500, Soi = 2740000000, AtmosphereDepth = 580000 },
                new LoopWorldBody { Name = "Helios", Radius = 261600000, Mu = 1.1723328e18, RotationPeriod = 432000 },
            };
            using (LoopWorld w = LoopWorld.From(table))
            {
                Assert.Equal("Helios", w.Root);
                Assert.Equal(w.Bodies.OrbitPeriod("Tekto"), w.Bodies.RotationPeriod("Tekto"));
                Assert.InRange((w.BodyPos("Tekto", 5.0) - w.BodyPos("Sarnus", 5.0)).magnitude, 9.4e7, 1.01e8);
                Assert.False(w.Has("Kerbin"));
            }
        }

        // A live station answers the product's own identity rule, and its place is its orbit's.
        [Fact]
        public void Stations_AreFoundByTheProductsIdentityRule()
        {
            using (LoopWorld w = LoopWorld.Stock())
            {
                var orbit = new OrbitSegment { bodyName = "Mun", semiMajorAxis = 250000, eccentricity = 0.01, inclination = 3, epoch = 100 };
                w.AddStation(7, "11111111111111111111111111111111", "Mun Station", orbit);
                w.AddBase(8, "22222222222222222222222222222222", "Mun Base", "Mun", 1.0, 2.0, 600.0);
                Assert.True(w.Bodies.TryGetVesselOrbit(7, null, out double period, out string body));
                Assert.Equal("Mun", body);
                Assert.Equal(new Orbit(3, 0.01, 250000, 0, 0, 0, 100, w["Mun"]).period, period, 6);
                Assert.False(w.Bodies.TryGetVesselOrbit(7, "33333333333333333333333333333333", out _, out _)); // another launch of the craft
                Assert.False(w.Bodies.TryGetVesselOrbit(8, null, out _, out _));                              // landed: no phase reference
                Assert.True(((IStationGeometrySource)w.Bodies).ReadStationOrbit(8, null).OnSurface);
                Assert.Equal(200600.0, (w.StationPos(8, 5000.0) - w.BodyPos("Mun", 5000.0)).magnitude, 3);
                w.AddStation(7, "11111111111111111111111111111111", "Mun Station", orbit); // replaces, never doubles
                Assert.Equal(2, w.StationPids.Count());
            }
        }

        // The bodies are the ones the flights were flown in: where a recording has a place over the ground at an instant
        // that an orbit piece of the same recording also covers, both must be the same place in space. That holds the
        // rotation, the start angle, GM and the orbit frame of each body at once.
        // catches: a wrong stock constant, which every audit row would read as a miss of the game.
        [Fact]
        public void TheStockBodies_AreTheOnesTheRecordingsWereFlownIn()
        {
            var worst = new SortedDictionary<string, (int n, double metres, double deg)>(StringComparer.Ordinal);
            using (LoopWorld w = LoopWorld.Stock())
                foreach (string f in new[] { "mun-duna-recorded", "minmus-ground-duna-recorded", "duna-direct-landing-recorded", "eve3-landing-stock",
                    "moho2-landing-stock", "dres-orbit-recorded", "eeloo-orbit-recorded", "gilly-orbit-recorded", "ike-orbit-recorded",
                    "jool-orbit-recorded", "jool-laythe-recorded", "jool-vall-recorded", "jool-tylo-recorded", "jool-bop-recorded", "jool-pol-recorded",
                    "mun-landing-recorded", "bop-orbit-recorded", "pol-orbit-recorded", "tylo-orbit-recorded" })
                {
                    OptimizerRepeatPassSweepTests.Reset();
                    OptimizerRepeatPassSweepTests.LoadFixture(Path.Combine(FixtureCorpus.HarnessSavesRoot(), f));
                    foreach (Recording r in RecordingStore.CommittedRecordings)
                        foreach (OrbitSegment s in (r.OrbitSegments ?? new List<OrbitSegment>()).Where(x => !x.isPredicted))
                            foreach (TrajectoryPoint p in FramePoints(r).Where(p => p.bodyName == s.bodyName && p.ut >= s.startUT && p.ut <= s.endUT))
                            {
                                Vector3d ground = w.SurfaceOffset(p.bodyName, p.latitude, p.longitude, p.altitude, p.ut), orbit = w.OrbitPos(s, p.ut);
                                double deg = (Math.Atan2(orbit.y, orbit.x) - Math.Atan2(ground.y, ground.x)) * 180.0 / Math.PI;
                                deg = OrbitArrivalTurn.Wrap180(deg);
                                worst.TryGetValue(p.bodyName, out var o);
                                double miss = (ground - orbit).magnitude;
                                worst[p.bodyName] = (o.n + 1, Math.Max(o.metres, miss), miss > o.metres ? deg : o.deg);
                            }
                }
            Assert.Equal(17, worst.Count); // every stock body has a witness
            foreach (var kv in worst)
            {
                Assert.True(kv.Value.n >= 5 && Math.Abs(kv.Value.deg) <= 0.002, kv.Key + ": " + kv.Value);
                output.WriteLine(string.Format(IC, "{0}: {1} places, worst {2:F1} m, {3:F4} deg", kv.Key, kv.Value.n, kv.Value.metres, kv.Value.deg));
            }
        }

        // The recorded places over the ground, never a Relative section's offsets.
        private static IEnumerable<TrajectoryPoint> FramePoints(Recording r)
            => (r.TrackSections ?? new List<TrackSection>()).Where(s => s.referenceFrame == ReferenceFrame.Absolute && s.frames != null).SelectMany(s => s.frames);
    }
}
