using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// A ship nobody flies that a mod moves between the ground and an orbit while it is on rails
    /// (todo UNFOCUSED-SHIP-MOVED-KEEPS-ITS-OLD-ORBIT): its recording changes over at the look that
    /// sees it, in both directions.
    /// </summary>
    [Collection("Sequential")]
    public class BackgroundGroundOrbitMoveTests : IDisposable
    {
        private const double KerbinMu = 3.5316e12;
        private const double KerbinRadius = 600000.0;
        private const uint Pid = 100;
        private readonly List<string> log = new List<string>();

        public BackgroundGroundOrbitMoveTests()
        {
            RecordingStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => log.Add(line);
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            RecordingStore.ResetForTesting();
        }

        private static SurfacePosition Pad() => new SurfacePosition
        {
            body = "Kerbin", latitude = -0.0972, longitude = -74.5577, altitude = 70.6,
            rotation = new Quaternion(0f, 0.6f, 0f, 0.8f), rotationRecorded = true,
            situation = SurfaceSituation.Landed
        };

        private static OrbitSegment Circle(double startUT, double height, string body = "Kerbin") => new OrbitSegment
        {
            startUT = startUT, semiMajorAxis = KerbinRadius + height, epoch = startUT, bodyName = body
        };

        private static RecordingTree Tree(out Recording rec)
        {
            rec = new Recording
            {
                RecordingId = "rec_lander", VesselName = "Lander", VesselPersistentId = Pid,
                ExplicitStartUT = 100.0, ExplicitEndUT = 200.0
            };
            var tree = new RecordingTree { Id = "tree", TreeName = "Tree", RootRecordingId = "rec_lander" };
            tree.Recordings[rec.RecordingId] = rec;
            tree.BackgroundMap[Pid] = rec.RecordingId;
            return tree;
        }

        [Fact]
        public void IsOffTheGround_OnlyAtAnotherHeightOrBody()
        {
            bool Off(OrbitSegment orbit) =>
                MovedOrbit.IsOffTheGround(orbit, KerbinMu, KerbinRadius, Pad(), 500.0, out double _);

            Assert.True(Off(Circle(500.0, 100000.0)));
            Assert.True(Off(Circle(500.0, 20000.0)));
            // The orbit a standing ship has: its highest point is the place itself.
            var standing = new OrbitSegment
            {
                startUT = 500.0, epoch = 500.0, meanAnomalyAtEpoch = Math.PI, bodyName = "Kerbin",
                eccentricity = 0.9948, semiMajorAxis = (KerbinRadius + 70.6) / 1.9948
            };
            Assert.False(Off(standing));
            Assert.True(Off(Circle(500.0, 70.6, "Mun")));
            OrbitSegment broken = Circle(500.0, 100000.0);
            broken.semiMajorAxis = double.NaN;
            Assert.False(Off(broken));

            MovedOrbit.IsOffTheGround(Circle(500.0, 100000.0), KerbinMu, KerbinRadius, Pad(), 500.0, out double height);
            Assert.Equal(100000.0, height, 1);
        }

        // catches: the lander's ghost standing on the ground for its whole recording because the
        // place alone, which has no time, was all it had.
        [Fact]
        public void GroundToOrbit_ShipWithoutSamples_StandsUntilTheMove_ThenCoasts()
        {
            RecordingTree tree = Tree(out Recording rec);
            var recorder = new BackgroundRecorder(tree);
            recorder.InjectGroundPlaceForTesting(Pid, Pad());

            recorder.GoFromGroundToOrbitForTesting(Pid, Circle(500.0, 100000.0), false, 100000.0);

            Assert.Equal(new[] { 100.0, 500.0 }, rec.Points.Select(p => p.ut));
            Assert.All(rec.Points, p =>
            {
                Assert.Equal(-74.5577, p.longitude);
                Assert.Equal(70.6, p.altitude);
                Assert.Equal("Kerbin", p.bodyName);
                Assert.Equal(Vector3.zero, p.velocity);
                Assert.Equal(0.8f, p.rotation.w);
            });
            Assert.False(rec.SurfacePos.HasValue);
            Assert.True(recorder.GetOnRailsHasOpenSegment(Pid));
            Assert.False(recorder.GetOnRailsIsLanded(Pid));
            Assert.False(recorder.GetOnRailsHasGroundPlaceForTesting(Pid));
            Assert.Contains(log, l => l.Contains("[INFO][BgRecorder]")
                && l.Contains("Ship on the ground put into orbit on rails, not by stock: pid=100 rec=rec_lander")
                && l.Contains("sma=700000.0") && l.Contains("groundPoints=2 UT=500.00"));

            recorder.Shutdown(900.0);
            OrbitSegment coast = Assert.Single(rec.OrbitSegments);
            Assert.Equal(500.0, coast.startUT);
            Assert.Equal(900.0, coast.endUT);
            Assert.Equal(900.0, rec.EndUT);
            // The replay: on the ground before the move, on the orbit after it.
            Assert.False(GhostPlaybackEngine.ShouldUseOrbitTailPlayback(rec, 499.0));
            Assert.True(GhostPlaybackEngine.ShouldUseOrbitTailPlayback(rec, 501.0));
        }

        [Fact]
        public void GroundToOrbit_ShipWithSamples_GetsOneMoreWhereItStood()
        {
            RecordingTree tree = Tree(out Recording rec);
            rec.Points.Add(new TrajectoryPoint { ut = 100.0, bodyName = "Kerbin", altitude = 3000.0 });
            rec.Points.Add(new TrajectoryPoint { ut = 180.0, bodyName = "Kerbin", altitude = 70.6 });
            var recorder = new BackgroundRecorder(tree);
            recorder.InjectGroundPlaceForTesting(Pid, Pad());

            recorder.GoFromGroundToOrbitForTesting(Pid, Circle(500.0, 60000.0), true, 60000.0);

            Assert.Equal(new[] { 100.0, 180.0, 500.0 }, rec.Points.Select(p => p.ut));
            Assert.True(recorder.GetOnRailsPackedInsideAtmosphereForTesting(Pid));
        }

        // The mirror: a coasting ship put on the ground must not go on circling.
        [Fact]
        public void OrbitToGround_EndsTheSegment_AndStands()
        {
            RecordingTree tree = Tree(out Recording rec);
            var recorder = new BackgroundRecorder(tree);
            recorder.InjectOpenOrbitSegmentForTesting(Pid, Circle(200.0, 100000.0));

            recorder.GoFromOrbitToGroundForTesting(Pid, Pad(), 500.0, 100000.0);

            OrbitSegment coast = Assert.Single(rec.OrbitSegments);
            Assert.Equal(500.0, coast.endUT);
            Assert.Equal(500.0, Assert.Single(rec.Points).ut);
            Assert.Equal(70.6, rec.SurfacePos.Value.altitude);
            Assert.False(recorder.GetOnRailsHasOpenSegment(Pid));
            Assert.True(recorder.GetOnRailsIsLanded(Pid));
            Assert.Contains(log, l => l.Contains("[INFO][BgRecorder]")
                && l.Contains("Coasting ship put on the ground on rails, not by stock: pid=100"));

            // And back up again.
            recorder.GoFromGroundToOrbitForTesting(Pid, Circle(700.0, 80000.0), false, 80000.0);
            Assert.Equal(new[] { 500.0, 700.0 }, rec.Points.Select(p => p.ut));
            Assert.False(rec.SurfacePos.HasValue);
        }
    }
}
