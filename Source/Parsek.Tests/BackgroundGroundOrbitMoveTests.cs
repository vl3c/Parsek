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
            LedgerOrchestrator.ResetForTesting();
            KspStatePatcher.SuppressUnityCallsForTesting = true;
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            RecordingStore.ResetForTesting();
            LedgerOrchestrator.ResetForTesting();
            KspStatePatcher.ResetForTesting();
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
            Assert.Equal(500.0, rec.EndUT);
            // The place has no time: with it the replay would stand there during the coast too.
            Assert.False(rec.SurfacePos.HasValue);
            Assert.False(recorder.GetOnRailsHasOpenSegment(Pid));
            Assert.True(recorder.GetOnRailsIsLanded(Pid));
            Assert.Contains(log, l => l.Contains("[INFO][BgRecorder]")
                && l.Contains("Coasting ship put on the ground on rails, not by stock: pid=100"));

            recorder.WriteGroundStaySoFarForTesting(Pid, 501.0);
            Assert.Equal(new[] { 500.0, 501.0 }, rec.Points.Select(p => p.ut));

            // And back up again.
            recorder.GoFromGroundToOrbitForTesting(Pid, Circle(700.0, 80000.0), false, 80000.0);
            Assert.Equal(new[] { 500.0, 501.0, 700.0 }, rec.Points.Select(p => p.ut));
            Assert.False(rec.SurfacePos.HasValue);
        }

        // What the commit and the optimizer pass leave of it: the commit rebuilds the flat samples
        // from the sections, and the coast is one.
        private static List<Recording> Committed(RecordingTree tree, Recording rec, TerminalState ending)
        {
            tree.ActiveRecordingId = rec.RecordingId;
            rec.TreeId = tree.Id;
            rec.StampTerminalState(ending, "test");
            Assert.True(TreeCommitService.CommitTree(tree));
            CommittedListOptimizer.RunOptimizationPass();
            return RecordingStore.CommittedRecordings.OrderBy(r => r.StartUT).ToList();
        }

        private static TrajectoryPoint At(double ut, double altitude) => new TrajectoryPoint
        {
            ut = ut, bodyName = "Kerbin", latitude = -0.0972, longitude = -74.5577, altitude = altitude,
            rotation = new Quaternion(0f, 0.6f, 0f, 0.8f), recordedGroundClearance = double.NaN
        };

        private static void AddSection(Recording rec, SegmentEnvironment environment, params TrajectoryPoint[] frames)
        {
            rec.TrackSections.Add(new TrackSection
            {
                referenceFrame = ReferenceFrame.Absolute, environment = environment,
                startUT = frames[0].ut, endUT = frames[frames.Length - 1].ut, source = TrackSectionSource.Active,
                frames = new List<TrajectoryPoint>(frames), checkpoints = new List<OrbitSegment>()
            });
            foreach (TrajectoryPoint p in frames)
                if (rec.Points.Count == 0 || rec.Points[rec.Points.Count - 1].ut < p.ut)
                    rec.Points.Add(p);
        }

        // catches: the stay kept as flat samples alone, which the commit drops: the replay then had
        // no place at all until the move. 0: no samples, 1: the one it was backgrounded with, 2: a
        // recorded stay.
        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        [InlineData(2)]
        public void GroundToOrbit_AfterTheCommit_StillStandsUntilTheMove(int recorded)
        {
            RecordingTree tree = Tree(out Recording rec);
            if (recorded == 1)
                rec.Points.Add(At(100.0, 70.6));
            if (recorded == 2)
                AddSection(rec, SegmentEnvironment.SurfaceStationary, At(100.0, 70.6), At(150.0, 70.6), At(200.0, 70.6));
            var recorder = new BackgroundRecorder(tree);
            recorder.InjectGroundPlaceForTesting(Pid, Pad());
            recorder.GoFromGroundToOrbitForTesting(Pid, Circle(500.0, 100000.0), false, 100000.0);
            recorder.Shutdown(900.0);

            List<Recording> rows = Committed(tree, rec, TerminalState.Orbiting);

            Assert.Equal(2, rows.Count);
            Assert.Equal(100.0, rows[0].Points[0].ut);
            Assert.Equal(500.0, rows[0].Points[rows[0].Points.Count - 1].ut);
            Assert.All(rows[0].Points, p => Assert.Equal(70.6, p.altitude));
            Assert.Empty(rows[0].OrbitSegments);
            Assert.Equal(500.0, rows[0].EndUT);
            Assert.Equal(500.0, Assert.Single(rows[1].OrbitSegments).startUT);
            Assert.Equal(900.0, rows[1].EndUT);
        }

        // catches: the place shown during the coast
        [Fact]
        public void OrbitToGround_AfterTheCommit_StillCoastsUntilTheMove()
        {
            RecordingTree tree = Tree(out Recording rec);
            var recorder = new BackgroundRecorder(tree);
            recorder.InjectOpenOrbitSegmentForTesting(Pid, Circle(100.0, 100000.0));
            recorder.GoFromOrbitToGroundForTesting(Pid, Pad(), 500.0, 100000.0);
            recorder.WriteGroundStaySoFarForTesting(Pid, 501.0);
            recorder.Shutdown(900.0);
            rec.ExplicitEndUT = 900.0; // UpdateOnRails keeps it at the clock

            List<Recording> rows = Committed(tree, rec, TerminalState.Landed);

            Assert.Equal(2, rows.Count);
            Assert.Equal(500.0, Assert.Single(rows[0].OrbitSegments).endUT);
            Assert.Empty(rows[0].Points);
            Assert.False(rows[0].SurfacePos.HasValue);
            Assert.Equal(new[] { 500.0, 501.0 }, rows[1].Points.Select(p => p.ut));
            Assert.Equal(TerminalState.Landed, rows[1].TerminalStateValue);
        }

        // catches: the coast cut away as an idle landed tail, because the samples after the last
        // burn are all at the landing place: the ship was then on the ground long before the move.
        [Fact]
        public void OrbitToGround_AfterTheCommit_IsNotDownBeforeTheMove()
        {
            RecordingTree tree = Tree(out Recording rec);
            rec.SplitRuleVersion = new Recording().SplitRuleVersion;
            rec.VesselSnapshot = new ConfigNode("VESSEL");
            AddSection(rec, SegmentEnvironment.Atmospheric, At(100.0, 70.0), At(200.0, 30000.0), At(300.0, 70000.0));
            AddSection(rec, SegmentEnvironment.ExoPropulsive, At(300.0, 70000.0), At(350.0, 90000.0), At(394.0, 100000.0));
            AddSection(rec, SegmentEnvironment.ExoBallistic, At(394.0, 100000.0), At(400.0, 100000.0));
            rec.ExplicitEndUT = 400.0;
            rec.TerminalPosition = Pad();
            var recorder = new BackgroundRecorder(tree);
            recorder.InjectOpenOrbitSegmentForTesting(Pid, Circle(400.0, 100000.0));
            recorder.GoFromOrbitToGroundForTesting(Pid, Pad(), 5000.0, 100000.0);
            recorder.WriteGroundStaySoFarForTesting(Pid, 5001.0);
            recorder.Shutdown(6000.0);

            Recording last = Committed(tree, rec, TerminalState.Landed).Last();

            Assert.Equal(TerminalState.Landed, last.TerminalStateValue);
            Assert.True(last.EndUT >= 5000.0, "landed at UT " + last.EndUT);
            Assert.Contains(log, l => l.Contains("[Optimizer]") && l.Contains("coasts until ut=5000.00"));
        }
    }
}
