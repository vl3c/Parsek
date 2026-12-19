using System;
using System.Collections.Generic;
using System.IO;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The placement surface of an OrbitalCheckpoint section in flight playback
    /// (todo COAST-CHECKPOINT-SINGLE-FRAME-HOLD): the recorded orbit segment whenever one
    /// covers the playback UT, never a held or rotated frame; the frames only fill a UT no
    /// segment covers.
    /// </summary>
    public class CheckpointPlacementSurfaceTests
    {
        private static List<TrajectoryPoint> Frames(params double[] uts)
        {
            var list = new List<TrajectoryPoint>();
            foreach (double ut in uts)
                list.Add(new TrajectoryPoint { ut = ut, bodyName = "Kerbin", altitude = 100000 });
            return list;
        }

        private static ParsekFlightGhostPositioner.CheckpointPlacementSurface Decide(
            bool hasSegment, List<TrajectoryPoint> frames, double ut, out string reason)
        {
            return ParsekFlightGhostPositioner.DecideCheckpointPlacementSurface(hasSegment, frames, ut, out reason);
        }

        [Fact]
        public void OneFrameAtSectionEnd_UtAtSectionStart_PlacesFromOrbit()
        {
            // The Duna rewatch shape: the section's only frame is its closing sample.
            var surface = Decide(true, Frames(1657.0), 1000.0, out string reason);
            Assert.Equal(ParsekFlightGhostPositioner.CheckpointPlacementSurface.Orbit, surface);
            Assert.Equal("segment-covers frames=single", reason);
        }

        [Fact]
        public void OneFrameAtSectionStart_PlacesFromOrbit()
        {
            var surface = Decide(true, Frames(1000.0), 1300.0, out string reason);
            Assert.Equal(ParsekFlightGhostPositioner.CheckpointPlacementSurface.Orbit, surface);
            Assert.Equal("segment-covers frames=single", reason);
        }

        [Fact]
        public void TwoFramesCoveringUt_StillPlacesFromOrbit()
        {
            // Densified frames of existing recordings are turned by the body's spin since the
            // recorder stopped, so they are never the surface while a segment covers the UT.
            var surface = Decide(true, Frames(1000.0, 2000.0), 1500.0, out string reason);
            Assert.Equal(ParsekFlightGhostPositioner.CheckpointPlacementSurface.Orbit, surface);
            Assert.Equal("segment-covers frames=cover", reason);
        }

        [Fact]
        public void UtBeforeFirstFrame_PlacesFromOrbit()
        {
            var surface = Decide(true, Frames(1200.0, 2000.0), 1100.0, out string reason);
            Assert.Equal(ParsekFlightGhostPositioner.CheckpointPlacementSurface.Orbit, surface);
            Assert.Equal("segment-covers frames=before-first", reason);
        }

        [Fact]
        public void UtAfterLastFrame_PlacesFromOrbit()
        {
            var surface = Decide(true, Frames(1000.0, 1800.0), 1900.0, out string reason);
            Assert.Equal(ParsekFlightGhostPositioner.CheckpointPlacementSurface.Orbit, surface);
            Assert.Equal("segment-covers frames=after-last", reason);
        }

        [Fact]
        public void NoFrames_PlacesFromOrbit()
        {
            var surface = Decide(true, null, 1500.0, out string reason);
            Assert.Equal(ParsekFlightGhostPositioner.CheckpointPlacementSurface.Orbit, surface);
            Assert.Equal("segment-covers frames=none", reason);
            Assert.Equal(ParsekFlightGhostPositioner.CheckpointPlacementSurface.Orbit,
                Decide(true, new List<TrajectoryPoint>(), 1500.0, out _));
        }

        [Fact]
        public void NoCoveringSegment_FallsBackToFrames()
        {
            var covered = Decide(false, Frames(1000.0, 2000.0), 1500.0, out string coveredReason);
            Assert.Equal(ParsekFlightGhostPositioner.CheckpointPlacementSurface.Frames, covered);
            Assert.Equal("no-covering-segment frames=cover", coveredReason);

            var single = Decide(false, Frames(2000.0), 1500.0, out string singleReason);
            Assert.Equal(ParsekFlightGhostPositioner.CheckpointPlacementSurface.Frames, single);
            Assert.Equal("no-covering-segment frames=single", singleReason);
        }

        [Theory]
        [InlineData(999.9999999, "cover")]
        [InlineData(2000.0000001, "cover")]
        [InlineData(999.99, "before-first")]
        [InlineData(2000.01, "after-last")]
        [InlineData(1000.0, "cover")]
        [InlineData(2000.0, "cover")]
        public void FrameCoverage_EdgesUseATinyEpsilon(double ut, string expected)
        {
            Assert.Equal(expected,
                ParsekFlightGhostPositioner.ClassifyCheckpointFrameCoverage(Frames(1000.0, 2000.0), ut));
        }

        [Fact]
        public void OrbitTurn_OutsideALoop_IsZero()
        {
            Assert.Equal(0.0, ParsekFlightGhostPositioner.ResolveCheckpointOrbitTurnSeconds(
                default(LoopTurnBack), "Kerbin"));
            // An offset with no replay set is not a loop placement.
            Assert.Equal(0.0, ParsekFlightGhostPositioner.ResolveCheckpointOrbitTurnSeconds(
                new LoopTurnBack(7200.0, null), "Kerbin"));
        }

        [Fact]
        public void OrbitTurn_InALoop_MatchesWhereTheFramesWouldDraw()
        {
            var bodies = new LoopTurnBackBodies(
                new HashSet<string>(StringComparer.Ordinal) { "Kerbin" }, null, null);
            var turnBack = new LoopTurnBack(7200.0, bodies);

            // Orbit-only body: the frames are turned back onto the conic, so the conic is drawn as is.
            Assert.Equal(0.0, ParsekFlightGhostPositioner.ResolveCheckpointOrbitTurnSeconds(turnBack, "Mun"));
            // Surface-coupled body: the frames ride the planet by the replay offset, so the conic
            // turns with the planet (the predicted tail's sign: drawn UT minus live UT).
            Assert.Equal(-7200.0, ParsekFlightGhostPositioner.ResolveCheckpointOrbitTurnSeconds(turnBack, "Kerbin"));
        }

        [Fact]
        public void Gate_TheSingleFrameHoldIsGoneFromTheCheckpointPositioner()
        {
            string root = Path.GetFullPath(Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", ".."));
            string text = SourceTextCache.ReadAllText(Path.Combine(
                root, "Source", "Parsek", "Controllers", "ParsekFlightGhostPositioner.Checkpoint.cs"));
            Assert.DoesNotContain("before = section.frames[0]", text);
            Assert.Contains("DecideCheckpointPlacementSurface(", text);
        }
    }
}
