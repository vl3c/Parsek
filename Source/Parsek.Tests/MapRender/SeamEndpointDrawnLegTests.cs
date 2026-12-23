using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The map's two orbit lenses judge a ghost on the leg it is drawn on (todo
    /// SEAM-ENDPOINT-LENS-READS-A-LEG-LEFT-BY-A-BURN), at the clocks the copies of V16M, V29M, V30M
    /// and V8F had in their flights of 2026-12-23.
    /// </summary>
    [Collection("Sequential")]
    public class SeamEndpointDrawnLegTests : System.IDisposable
    {
        public SeamEndpointDrawnLegTests() { ParsekLog.SuppressLogging = true; }

        public void Dispose() => OptimizerRepeatPassSweepTests.Reset();

        private static Recording Load(string fixture)
        {
            string dir = OptimizerRepeatPassSweepTests.FixtureSaveDirs().Single(d => Path.GetFileName(d) == fixture);
            Assert.True(SplitRuleV4Phase0Tests.Load(dir, 0, snapshots: false));
            return RecordingStore.CommittedRecordings
                .Where(r => r.OrbitSegments != null).OrderByDescending(r => r.OrbitSegments.Count).First();
        }

        [Theory]
        // A burn still ahead: the leg never led to the seam.
        [InlineData("pol-orbit-recorded", 28300386.5, "Pol", true)]
        [InlineData("pol-orbit-recorded", 29202289.2, "Pol", true)]
        [InlineData("laythe-orbit-recorded", 27810292.8, "Laythe", true)]
        [InlineData("laythe-orbit-recorded", 27863273.6, "Laythe", true)]
        [InlineData("laythe-orbit-recorded", 28393083.1, "Laythe", true)]
        [InlineData("bop-orbit-recorded", 28500000.0, "Bop", true)]
        [InlineData("eve-orbit-recorded", 11732002.0, "Mun", true)]
        [InlineData("eve-orbit-recorded", 12520201.0, "Eve", true)]
        [InlineData("eve-orbit-recorded", 14884801.0, "Eve", true)]
        // The leg that leads in, on either stored piece.
        [InlineData("pol-orbit-recorded", 29500000.0, "Pol", false)]
        [InlineData("pol-orbit-recorded", 30101207.0, "Pol", false)]
        [InlineData("laythe-orbit-recorded", 28814276.8, "Laythe", false)]
        [InlineData("bop-orbit-recorded", 29535000.0, "Bop", false)]
        [InlineData("eve-orbit-recorded", 15673001.0, "Eve", false)]
        public void ACopyIsJudgedOnTheLegItIsDrawnOn(string fixture, double driveUT, string toBody, bool burnAhead)
        {
            Recording rec = Load(fixture);
            List<OrbitSegment> legs = MapRenderProbe.DrawnLegs(rec);
            // What the drive is fed: the assembler's joined list, at the copy's own clock.
            OrbitSegment seed = TrajectoryMath.FindOrbitSegment(
                TrajectoryMath.CoalesceSameOrbitFragments(rec.OrbitSegments), driveUT).Value;

            int covering = MapRenderProbe.FindCoveringOrbitSegmentIndex(legs, driveUT);
            Assert.True(MapRenderProbe.AreSameConicElements(seed, legs[covering]));
            Assert.Equal(MapRenderProbe.SeamSeedKindFaithful,
                MapRenderProbe.ResolveSeamSeedKind(seed, legs[covering], legs, mayBeReaimed: false));
            int next = MapRenderProbe.FindCrossBodySuccessorIndex(legs, covering, legs[covering].bodyName);
            Assert.Equal(toBody, legs[next].bodyName);
            Assert.Equal(burnAhead, MapRenderProbe.OrbitChangesBefore(legs, covering, next));
        }

        [Fact]
        public void ACoastStoredInTwoPieces_ReadsAsAnotherLeg_WhenComparedPieceByPiece()
        {
            // The reading before the fix: the joined leg keeps the first piece's epoch.
            Recording rec = Load("pol-orbit-recorded");
            OrbitSegment piece = TrajectoryMath.FindOrbitSegment(rec.OrbitSegments, 29202289.2).Value;
            OrbitSegment drawn = TrajectoryMath.FindOrbitSegment(MapRenderProbe.DrawnLegs(rec), 29202289.2).Value;
            Assert.False(MapRenderProbe.AreSameConicElements(drawn, piece));
            Assert.Null(MapRenderProbe.ResolveSeamSeedKind(drawn, piece, rec.OrbitSegments, mayBeReaimed: false));
        }

        [Theory]
        [InlineData("bop-orbit-recorded", 29535048.3, 2178029.7)]
        [InlineData("pol-orbit-recorded", 30101207.1, 2705707.9)]
        public void ANewCopyStillOnItsStoredPiece_IsReadOnTheRecordedClock(string fixture, double driveUT, double shift)
        {
            Recording rec = Load(fixture);
            double leg = TrajectoryMath.FindOrbitSegment(MapRenderProbe.DrawnLegs(rec), driveUT).Value.epoch;
            // What the create applies, a tick before the drive.
            OrbitSegment piece = TrajectoryMath.FindOrbitSegmentForMapDisplay(rec.OrbitSegments, driveUT).Value;
            Assert.True(System.Math.Abs(piece.epoch - leg) > 1.0);
            const double seam = 40000000.0;

            string Clock(double rendered, out double seamUT)
            {
                double epoch = MapRenderProbe.ResolveDrawnEpoch(rendered, leg, rec.OrbitSegments, driveUT, shift);
                seamUT = MapRenderProbe.ResolveSeamUTOnRenderedClock(rendered, epoch, shift, seam, out string clock);
                return clock;
            }

            Assert.Equal(MapRenderProbe.SeamClockRaw, Clock(piece.epoch, out double at));
            Assert.Equal(seam, at);
            Assert.Equal(MapRenderProbe.SeamClockBaked, Clock(piece.epoch + shift, out at));
            Assert.Equal(seam + shift, at);
            Assert.Equal(MapRenderProbe.SeamClockBaked, Clock(leg + shift, out at));
            Assert.Equal(seam + shift, at);
            Assert.Equal(MapRenderProbe.SeamClockRaw, Clock(leg, out at));
            Assert.Equal(seam, at);
            // An epoch of neither stays the re-aimed arc's case.
            Assert.Equal("assumed-live", Clock(leg + shift + 5000.0, out at));
            Assert.Equal(seam + shift, at);
        }

        [Fact]
        public void BothLensesLookTheLegUpAmongTheDrawnOnes()
        {
            string probe = SourceTextCache.ReadAllText(Path.Combine(
                FixtureCorpus.RepoRoot(), "Source", "Parsek", "MapRender", "MapRenderProbe.cs"));
            string faithful = Body(probe, "FaithfulParitySample ComputeFaithfulOrbitParity(");
            string seam = Body(probe, "SeamEndpointSample ComputeSeamEndpointGeometry(");
            Assert.Contains("TrajectoryMath.FindOrbitSegment(DrawnLegs(rec), lookupUT)", faithful);
            Assert.Contains("List<OrbitSegment> legs = DrawnLegs(rec);", seam);
            Assert.Contains("OrbitChangesBefore(legs, coveringIndex, nextIndex)", seam);
            Assert.Contains("ResolveDrawnEpoch(renderedOrbit.epoch, covering.epoch, rec.OrbitSegments, lookupUT, shift)", seam);
        }

        private static string Body(string source, string signature)
        {
            int start = source.IndexOf("internal static " + signature, System.StringComparison.Ordinal);
            Assert.True(start >= 0, signature);
            int end = source.IndexOf("\n        }", start, System.StringComparison.Ordinal);
            return source.Substring(start, end - start);
        }
    }
}
