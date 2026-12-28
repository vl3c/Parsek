using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.Rendering;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// <see cref="RivalGroundLift"/> (multiplayer, todo MP-RIVAL-TAIL-LIFT): a rival's ship that lands comes down onto the ground
    /// of this PC, as a ghost of the player's own does.
    /// </summary>
    [Collection("Sequential")]
    public class RivalGroundLiftTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();
        private readonly CelestialBody kerbin;

        public RivalGroundLiftTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.ResetRateLimitsForTesting();
            RecordingStore.ResetForTesting();
            ParsekFlight.InvalidateTailLiftPlanCache();
            TerrainCacheBuckets.ResetForTesting();
            kerbin = TestBodyRegistry.CreateBody("Kerbin", radius: 600000.0, gravParameter: 3.5316e12);
        }

        public void Dispose()
        {
            RecordingStore.ResetForTesting();
            ParsekFlight.InvalidateTailLiftPlanCache();
            TerrainCacheBuckets.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private static void GroundIs(Func<double, double> at)
        {
            TerrainCacheBuckets.ResetForTesting();
            TerrainCacheBuckets.TerrainResolverForTesting = (name, lat, lon) => at(lon);
        }

        private static TrajectoryPoint At(double ut, double lon, double alt) => new TrajectoryPoint
        {
            ut = ut, bodyName = "Kerbin", latitude = 1, longitude = lon, altitude = alt, rotation = new UnityEngine.Quaternion(0f, 0f, 0f, 1f), recordedGroundClearance = double.NaN,
        };

        // Down at 100 beside a hill, over ground 98 m high; it stands there until 160.
        private static Recording Landed(TerminalState? end = TerminalState.Landed, double terrain = 98)
        {
            var rec = new Recording
            {
                RecordingId = "lander", VesselName = "Lander", TerminalStateValue = end, TerrainHeightAtEnd = terrain,
                TerminalPosition = new SurfacePosition { body = "Kerbin", latitude = 1, longitude = 2, altitude = 100 },
            };
            rec.Points.AddRange(new[] { At(0, 1.9, 9000), At(60, 1.99, 900), At(100, 2, 100) });
            return rec;
        }

        private static RivalFlight Rival(Recording rec, bool opened = true)
        {
            RivalFlightHeader header = RivalFlightFlattenTests.HeaderOf(rec);
            header.TerminalStateValue = rec.TerminalStateValue;
            header.TerrainHeightAtEnd = rec.TerrainHeightAtEnd;
            header.TerminalPosition = rec.TerminalPosition;
            var flight = new RivalFlight(header);
            if (opened)
                Open(flight, rec);
            return flight;
        }

        private static void Open(RivalFlight flight, Recording rec)
            => Assert.True(flight.AttachPayload(new RivalFlightPayload { Points = rec.Points.ToList() }, RivalFlightFlattenTests.Body, out string reason), reason);

        private static readonly double[] Dates = { 0, 60, 70, 85, 100, 130 };

        private double[] Lifts(RivalFlight flight, params double[] dates)
        {
            var lift = new RivalGroundLift(new[] { flight });
            return (dates.Length > 0 ? dates : Dates).Select(ut => lift.At(flight.RecordingId, kerbin, ut)).ToArray();
        }

        [Fact]
        public void ALanding_IsRaisedAsTheOwnGhostIs()
        {
            GroundIs(lon => 110);
            Recording own = Landed();
            RecordingStore.AddCommittedInternal(own);
            double[] his = Lifts(Rival(Landed()));
            Assert.Equal(new[] { 0.0, 0, 0, 6, 12, 12 }, his);
            Assert.Equal(Dates.Select(ut => ParsekFlight.ResolveEffectiveAltitudeWithTailLift(kerbin, 1, 2, 0, double.NaN, ReferenceFrame.Absolute, ut, own.RecordingId)), his);
            Assert.Contains(logLines, l => l.Contains("[RivalLane]") && l.Contains("ground under the landing: rec=lander/ana lift=12.00m reason=none"));
            Assert.DoesNotContain(logLines, l => l.Contains("recording-missing"));
        }

        [Theory]
        [InlineData(TerminalState.Landed, 99.0, "delta-below-threshold")]
        [InlineData(TerminalState.Orbiting, 110.0, "non-surface-terminal")]
        [InlineData(TerminalState.Destroyed, 110.0, "non-surface-terminal")]
        public void NothingToRaise_IsAskedOnce(TerminalState end, double ground, string reason)
        {
            GroundIs(lon => ground);
            Assert.All(Lifts(Rival(Landed(end))), l => Assert.Equal(0.0, l));
            Assert.Single(logLines, l => l.Contains("ground under the landing") && l.Contains("reason=" + reason));
        }

        [Fact]
        public void AStoredHeightThatIsNoTerrainHeight_RaisesNothing()
        {
            GroundIs(lon => 98);
            Assert.All(Lifts(Rival(Landed(terrain: 2))), l => Assert.Equal(0.0, l));
            Assert.All(Lifts(Rival(Landed(terrain: double.NaN))), l => Assert.Equal(0.0, l));
        }

        [Fact]
        public void AShipWhoseLastStretchIsMissing_IsNotRaisedWhereItsSamplesStop()
        {
            GroundIs(lon => 110);
            Recording cut = Landed();
            cut.Points.RemoveAt(2);
            Assert.All(Lifts(Rival(cut)), l => Assert.Equal(0.0, l));
            Assert.Contains(logLines, l => l.Contains("reason=ends-elsewhere"));
        }

        [Fact]
        public void TheGroundOrTheFilesNotThereYet_AreAskedForAgain()
        {
            double ground = double.NaN;
            GroundIs(lon => ground);
            Recording rec = Landed();
            RivalFlight flight = Rival(rec, opened: false);
            var lift = new RivalGroundLift(new[] { flight });
            Assert.Equal(0.0, lift.At(flight.RecordingId, kerbin, 100));
            Open(flight, rec);
            Assert.Equal(0.0, lift.At(flight.RecordingId, kerbin, 100));
            ground = 110;
            TerrainCacheBuckets.Clear();
            Assert.Equal(0.0, lift.At(flight.RecordingId, TestBodyRegistry.CreateBody("Mun", 200000, 6.5138398e10), 100));
            Assert.Equal(12.0, lift.At(flight.RecordingId, kerbin, 100));
            Assert.Equal(0.0, lift.At("lander", kerbin, 100));
            Assert.Equal(0.0, lift.At(null, kerbin, 100));
        }

        /// <summary>A looped ship has one id for all its launches, and stands where it came down until the loop takes it away.</summary>
        [Fact]
        public void EachLaunch_IsRaisedAtItsOwnLanding_AndStaysUpWhileItStands()
        {
            GroundIs(lon => 110);
            RivalFlight flown = Rival(Landed());
            RivalFlight launch(double by) => flown.MovedCopy(new RivalMove { Seconds = by, ShownFromUT = double.NegativeInfinity, ShownUntilUT = double.PositiveInfinity, DrawnUntilUT = by + 900 },
                RivalFlightFlattenTests.Body, null, 1);
            var places = new List<RivalFlight> { launch(5000) };
            var lift = new RivalGroundLift(places);
            Assert.Equal(new[] { 0.0, 6, 12, 12 }, new[] { 5060.0, 5085, 5100, 5800 }.Select(ut => lift.At(places[0].RecordingId, kerbin, ut)));
            places[0] = launch(9000);
            Assert.Equal(new[] { 0.0, 6, 12 }, new[] { 9060.0, 9085, 9100 }.Select(ut => lift.At(places[0].RecordingId, kerbin, ut)));
        }

        [Fact]
        public void AShipThatStoodAWhile_IsUpWhenItTouchesDown_NotWhenItsRecordingEnds()
        {
            GroundIs(lon => 110);
            Recording rec = Landed();
            rec.Points.Add(At(400, 2, 100.1));
            rec.Points.Add(At(700, 2, 100.1));
            Assert.Equal(new[] { 0.0, 6, 12, 12, 12 }, Lifts(Rival(rec), 70, 85, 100, 390, 700));
        }

        /// <summary>The height it was recorded over is of the place it was flown to.</summary>
        [Fact]
        public void ALaunchThatComesDownElsewhere_IsNotRaised()
        {
            GroundIs(lon => 110);
            var loop = new StandingLoop { TreeId = "t", FromUT = 5000 };
            var way = new StandingLoopWay();
            var ship = new StandingLoopWayShip { RecordingId = "lander" };
            ship.Parts.Add(new StandingLoopPart { AfterSeconds = 0, RecordedUT = 0, Seconds = 100, Orbit = -1 });
            way.Ships.Add(ship);
            loop.LoopWays.Add(way);
            double day = RivalFlightFlattenTests.Body("Kerbin").Value.Rotation.RotationPeriod;
            loop.Launches.Add(new StandingLoopLaunch { UT = 5000, TurnDegrees = 5000 / day * 360 % 360 });
            loop.Launches.Add(new StandingLoopLaunch { UT = 9000, TurnDegrees = 9000 / day * 360 % 360 + 3 });
            RivalFlight flown = Rival(Landed());
            var looped = new RivalLoopShip(flown);
            looped.AddListed(loop);
            RivalFlight at(double ut) => flown.MovedCopy(looped.At(ut).Move, RivalFlightFlattenTests.Body);
            Assert.Equal(12.0, Lifts(at(5000), 5100).Single(), 6);
            Assert.Equal(0.0, Lifts(at(9000), 9100).Single());
            Assert.Contains(logLines, l => l.Contains("reason=lands-elsewhere"));
        }
    }
}
