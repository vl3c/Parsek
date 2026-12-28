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
            // The reading before the fix: the joined leg keeps the orbit of the piece flown longest, and the other piece has another.
            Recording rec = Load("pol-orbit-recorded");
            OrbitSegment drawn = TrajectoryMath.FindOrbitSegment(MapRenderProbe.DrawnLegs(rec), 29202289.2).Value;
            OrbitSegment[] pieces = rec.OrbitSegments.Where(o => o.startUT >= drawn.startUT && o.endUT <= drawn.endUT).ToArray();
            Assert.Equal(2, pieces.Length);
            OrbitSegment other = Assert.Single(pieces, p => !MapRenderProbe.AreSameConicElements(drawn, p));
            Assert.Null(MapRenderProbe.ResolveSeamSeedKind(drawn, other, rec.OrbitSegments, mayBeReaimed: false));
        }

        [Theory]
        // A new copy, still on its stored piece's own epoch.
        [InlineData("bop-orbit-recorded", 29535048.3, 2178029.7, 29535048.3, false)]
        [InlineData("pol-orbit-recorded", 30101207.1, 2705707.9, 30101207.1, false)]
        // OC-2 2026-12-23_0441: one frame after a clock jump the copy drew the orbit of before it (ratio 319.8).
        [InlineData("kerbin-return-recorded", 60365921.1, 32606578.5, 56198631.8, true)]
        public void ACopyWaitsUntilItsOrbitIsTheOneItsSeedAsksFor(
            string fixture, double driveUT, double shift, double drawnFromUT, bool driven)
        {
            Recording rec = Load(fixture);
            OrbitSegment seed = TrajectoryMath.FindOrbitSegment(MapRenderProbe.DrawnLegs(rec), driveUT).Value;
            double drawn = driven
                ? TrajectoryMath.FindOrbitSegment(MapRenderProbe.DrawnLegs(rec), drawnFromUT).Value.epoch + shift
                : TrajectoryMath.FindOrbitSegmentForMapDisplay(rec.OrbitSegments, drawnFromUT).Value.epoch;
            int behind = 0;
            Assert.True(MapRenderProbe.WaitsForSeedOrbit(drawn, seed, shift, ref behind));
            Assert.False(MapRenderProbe.WaitsForSeedOrbit(seed.epoch + shift, seed, shift, ref behind));
        }

        [Fact]
        public void BothLensesLookTheLegUpAmongTheDrawnOnes()
        {
            string probe = SourceScanText.ReadCode(Path.Combine(
                FixtureCorpus.RepoRoot(), "Source", "Parsek", "MapRender", "MapRenderProbe.cs"));
            string faithful = Body(probe, "FaithfulParitySample ComputeFaithfulOrbitParity(");
            string seam = Body(probe, "SeamEndpointSample ComputeSeamEndpointGeometry(");
            Assert.Contains("TrajectoryMath.FindOrbitSegment(DrawnLegs(rec), lookupUT)", faithful);
            Assert.Contains("List<OrbitSegment> legs = DrawnLegs(rec);", seam);
            // The leg is looked up where the loop clock stands while the ship flies on to a later arrival.
            Assert.Contains("double lookupUT = ResolveSeamLookupUT(loopUnit, currentUT, loopShift);", seam);
            Assert.Contains("string notRead = ResolveSeamInstants(", seam);
            Assert.Contains("OrbitChangesBefore(legs, coveringIndex, nextIndex)", Body(probe, "string ResolveSeamInstants("));
            // Every ghost waits for its orbit, a replayed recording's included.
            Assert.Contains("SeamEndpointSample sample = renderedOrbit != null", probe);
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
