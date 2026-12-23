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

        [Theory]
        [InlineData(1000.0)]
        [InlineData(-1000.0)]
        public void OrbitTurn_PastARetimedCoast_KeepsTheConicBesideTheStretchesNextToIt(double knobShift)
        {
            var bodies = new LoopTurnBackBodies(
                new HashSet<string>(StringComparer.Ordinal) { "Kerbin" }, null, null);
            var turnBack = new LoopTurnBack(7200.0, bodies) { KnobShiftSeconds = knobShift };

            // A body-fixed frame rides the planet by the replay offset, less the shift it is drawn with.
            Assert.Equal(turnBack.BodyFixedShiftFor("Kerbin").Seconds - 7200.0,
                ParsekFlightGhostPositioner.ResolveCheckpointOrbitTurnSeconds(turnBack, "Kerbin"));
            Assert.Equal(knobShift - 7200.0,
                ParsekFlightGhostPositioner.ResolveCheckpointOrbitTurnSeconds(turnBack, "Kerbin"));
            Assert.Equal(0.0, ParsekFlightGhostPositioner.ResolveCheckpointOrbitTurnSeconds(turnBack, "Mun"));
        }

        [Fact]
        public void Gate_TheSingleFrameHoldIsGoneFromTheCheckpointPositioner()
        {
            string root = Path.GetFullPath(Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", ".."));
            string text = SourceScanText.StripCSharpComments(SourceTextCache.ReadAllText(Path.Combine(
                root, "Source", "Parsek", "Controllers", "ParsekFlightGhostPositioner.Checkpoint.cs")));
            Assert.DoesNotContain("before = section.frames[0]", text);
            Assert.Contains("DecideCheckpointPlacementSurface(", text);
        }

        [Fact]
        public void Gate_TheSharedHelperOnlyRefusesTheOrbitWhenTheDecisionSaysFrames()
        {
            string body = MethodBody(CheckpointSource(), "bool TryResolveCheckpointSectionOrbitPoint(");
            Assert.Contains(
                "surface = DecideCheckpointPlacementSurface(hasCoveringSegment, section.frames, playbackUT, out reason); "
                + "if (surface != CheckpointPlacementSurface.Orbit) return false; "
                + "return TryComputeCheckpointOrbitPoint(",
                body);
            // The frames feed the decision and nothing else: no frame count or UT test of its own.
            Assert.Equal(1, Count(body, "section.frames"));
        }

        [Fact]
        public void Gate_TheDrawPlacesAFramedSectionThroughTheSharedHelper()
        {
            string body = MethodBody(CheckpointSource(), "bool TryInterpolateAndPositionCheckpointSection(");
            Assert.Contains(
                "else { placedFromOrbit = TryResolveCheckpointSectionOrbitPoint( recordingIndex, sectionIdx, section, playbackUT, activeLoopTurnBack, "
                + "traj?.RecordingId, out surface, out reason, out CheckpointOrbitPoint orbitPoint) && PlaceGhostAtCheckpointOrbitPoint(",
                body);
            Assert.Contains(
                "placedFromOrbit = surface == CheckpointPlacementSurface.Orbit && TryPositionFramelessCheckpointSectionFromOrbit(",
                body);
            // The frames are drawn only after the orbit was refused or could not be placed.
            Assert.Contains("if (placedFromOrbit) return true;", body);
            Assert.True(body.IndexOf("if (placedFromOrbit) return true;", StringComparison.Ordinal)
                < body.IndexOf("InterpolateAndPosition( ghost, section.frames,", StringComparison.Ordinal));
        }

        [Fact]
        public void Gate_TheWorldPositionReadUsesTheDrawsDecisionBeforeTheFrames()
        {
            string body = MethodBody(
                ReadSource("ParsekFlightGhostPositioner.WorldPosition.cs"),
                "internal bool TryResolvePlaybackWorldPosition(");
            string orbitRead = "else if (section.referenceFrame == ReferenceFrame.OrbitalCheckpoint && section.frames != null "
                + "&& section.frames.Count > 0) { if (TryResolveCheckpointSectionOrbitPoint( index, sectionIdx, section, playbackUT, "
                + "WorldPositionLoopTurnBack(state, playbackUT, coastLeadSeconds, unstampedCut), traj.RecordingId, out _, out _, out CheckpointOrbitPoint checkpointOrbitPoint, queryRiderState: state)) "
                + "{ worldPos = checkpointOrbitPoint.PlacedPos; return true; } if (TryResolvePointWorldPosition( section.frames,";
            Assert.Contains(orbitRead, body);
            // No other read of the checkpoint frames in the resolver.
            Assert.Equal(1, Count(body, "TryResolvePointWorldPosition( section.frames"));
        }

        private static string CheckpointSource()
        {
            return ReadSource("ParsekFlightGhostPositioner.Checkpoint.cs");
        }

        private static string ReadSource(string fileName)
        {
            string root = Path.GetFullPath(Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", ".."));
            return SourceScanText.StripCSharpComments(SourceTextCache.ReadAllText(Path.Combine(root, "Source", "Parsek", "Controllers", fileName)));
        }

        /// <summary>
        /// The body of the method whose declaration starts with <paramref name="signature"/>,
        /// comments stripped and whitespace collapsed to single spaces.
        /// </summary>
        private static string MethodBody(string text, string signature)
        {
            int start = text.IndexOf(signature, StringComparison.Ordinal);
            Assert.True(start >= 0, "method not found: " + signature);
            int open = text.IndexOf('{', start);
            int depth = 0;
            int end = open;
            for (; end < text.Length; end++)
            {
                if (text[end] == '{') depth++;
                else if (text[end] == '}' && --depth == 0) break;
            }
            string body = text.Substring(open, end - open + 1);
            var sb = new System.Text.StringBuilder();
            foreach (string line in body.Split('\n'))
            {
                int comment = line.IndexOf("//", StringComparison.Ordinal);
                sb.Append(comment >= 0 ? line.Substring(0, comment) : line).Append(' ');
            }
            return System.Text.RegularExpressions.Regex.Replace(sb.ToString(), @"\s+", " ");
        }

        private static int Count(string text, string token)
        {
            int count = 0;
            for (int i = text.IndexOf(token, StringComparison.Ordinal); i >= 0;
                i = text.IndexOf(token, i + token.Length, StringComparison.Ordinal))
                count++;
            return count;
        }
    }
}
