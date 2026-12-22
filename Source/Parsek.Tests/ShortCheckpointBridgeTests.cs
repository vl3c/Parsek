using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;
using Parsek;
using Parsek.Display;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The one short-checkpoint rule (<see cref="ShortCheckpointBridge"/>) every map surface reads:
    /// the icon resolver's forwarders, and the map chain and the trajectory polyline cover (todo
    /// MAP-LINE-SHORT-CHECKPOINT-STOCKCONIC-FLASH).
    /// </summary>
    public class ShortCheckpointBridgeTests
    {
        private static TrackSection Section(ReferenceFrame frame, double start, double end)
            => new TrackSection { referenceFrame = frame, startUT = start, endUT = end };

        private static OrbitSegment Seg(double start, double end)
            => new OrbitSegment { startUT = start, endUT = end, bodyName = "Eve", semiMajorAxis = 8e5 };

        private static List<TrackSection> V3LShape(double checkpointStart, double checkpointEnd)
        {
            return new List<TrackSection>
            {
                Section(ReferenceFrame.Absolute, 281.70, 345.46),
                Section(ReferenceFrame.OrbitalCheckpoint, checkpointStart, checkpointEnd),
                Section(ReferenceFrame.Absolute, checkpointEnd, 540.24),
            };
        }

        [Fact]
        public void IsBridgeSegment_TheShortCheckpointsOwnConic()
        {
            List<TrackSection> sections = V3LShape(345.84, 346.50);
            Assert.True(ShortCheckpointBridge.IsBridgeSegment(Seg(345.84, 346.50), sections));
            Assert.True(ShortCheckpointBridge.IsBridgeSegment(Seg(345.8405, 346.4995), sections));
            // A segment reaching outside the section (a coalesced coast) is never one.
            Assert.False(ShortCheckpointBridge.IsBridgeSegment(Seg(300.0, 346.50), sections));
            Assert.False(ShortCheckpointBridge.IsBridgeSegment(Seg(345.84, 400.0), sections));
            // Degenerate segment, null or short section lists.
            Assert.False(ShortCheckpointBridge.IsBridgeSegment(Seg(346.0, 346.0), sections));
            Assert.False(ShortCheckpointBridge.IsBridgeSegment(Seg(345.84, 346.50), null));
            Assert.False(ShortCheckpointBridge.IsBridgeSegment(Seg(345.84, 346.50), sections.GetRange(1, 2)));
        }

        [Fact]
        public void IsBridgeSegment_ALongOrEdgeCheckpointIsAConicPhase()
        {
            // Over the 2 s bridge from the section before to the one after.
            List<TrackSection> longer = V3LShape(345.84, 347.60);
            Assert.False(ShortCheckpointBridge.IsBridgeSegment(Seg(345.84, 347.60), longer));
            // At an end of the recording.
            var edge = new List<TrackSection>
            {
                Section(ReferenceFrame.Absolute, 281.70, 345.46),
                Section(ReferenceFrame.OrbitalCheckpoint, 345.84, 346.50),
            };
            Assert.False(ShortCheckpointBridge.IsBridgeSegment(Seg(345.84, 346.50), edge));
            // Between two checkpoints.
            var between = V3LShape(345.84, 346.50);
            between[0] = Section(ReferenceFrame.OrbitalCheckpoint, 281.70, 345.46);
            Assert.False(ShortCheckpointBridge.IsBridgeSegment(Seg(345.84, 346.50), between));
        }

        [Fact]
        public void TheIconResolverReadsTheSameRule()
        {
            Assert.Equal(ShortCheckpointBridge.MaxSeconds, GhostMapPlacementResolver.ShortCheckpointBridgeMaxSeconds);
            List<TrackSection> sections = V3LShape(345.84, 346.50);
            Assert.Equal(ShortCheckpointBridge.IsShortCheckpointBridge(sections, 1),
                GhostMapPlacementResolver.IsShortCheckpointBridge(sections, 1));
            Assert.True(GhostMapPlacementResolver.IsShortCheckpointBridge(sections, 1));
        }

        [Fact]
        public void TheCoverLeavesTheBridgeOut_OnlyWithSections()
        {
            var segs = new List<OrbitSegment> { Seg(200.0, 281.70), Seg(345.84, 346.50) };
            List<TrackSection> sections = V3LShape(345.84, 346.50);
            Assert.Equal(2, GhostTrajectoryPolylineRenderer.ComputeOrbitalCoverIntervals(segs).Count);
            var cover = GhostTrajectoryPolylineRenderer.ComputeOrbitalCoverIntervals(segs, null, sections);
            Assert.Single(cover);
            Assert.Equal(200.0, cover[0].startUT);
        }

        private static string ReadCode(params string[] parts)
        {
            string root = Path.GetFullPath(Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", ".."));
            string text = SourceTextCache.ReadAllText(Path.Combine(root, Path.Combine(parts)));
            string noBlock = Regex.Replace(text, @"/\*.*?\*/", string.Empty, RegexOptions.Singleline);
            string noLine = Regex.Replace(noBlock, @"//[^\n]*", string.Empty);
            return Regex.Replace(noLine, @"\s+", " ");
        }

        private static string MethodBody(string source, string signature)
        {
            int at = source.IndexOf(signature, StringComparison.Ordinal);
            Assert.True(at >= 0, "missing " + signature);
            int open = source.IndexOf('{', at);
            int depth = 0;
            for (int i = open; i < source.Length; i++)
            {
                if (source[i] == '{') depth++;
                else if (source[i] == '}' && --depth == 0)
                    return source.Substring(open, i - open + 1);
            }
            throw new InvalidOperationException("unbalanced " + signature);
        }

        /// <summary>
        /// The map chain and the polyline cover read the bridge rule over the recording's own
        /// sections. Red when either drops the sections (the stock line flashes again).
        /// </summary>
        [Fact]
        public void TheChainAndThePolylineCoverReadTheRecordingsSections()
        {
            string chain = ReadCode("Source", "Parsek", "MapRender", "ChainAssembler.cs");
            Assert.Contains("ComputeOrbitalCoverIntervals(orbitSegs, surface, sections);", chain);
            Assert.Contains("if (ShortCheckpointBridge.IsBridgeSegment(seg, sections))", chain);
            string builder = ReadCode("Source", "Parsek", "Display", "GhostTrajectoryPolylineRenderer.Builder.cs");
            Assert.Contains("ComputeOrbitalCoverIntervals(playbackSegments, surface, rec.TrackSections);", builder);
            Assert.Contains("ShortCheckpointBridge.IsBridgeSegment(", MethodBody(builder,
                "internal static List<(double startUT, double endUT)> ComputeOrbitalCoverIntervals("));
        }
    }
}
