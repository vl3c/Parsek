using System.Collections.Generic;
using Parsek.InGameTests;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>The pure core of the in-game <c>SpawnTailPlacement</c> cell (lane SPW-12).</summary>
    public class SpawnTailPlacementTests
    {
        private const double KerbinPeriod = 21549.425;

        [Fact]
        public void LongitudeAtUT_AddsTheGroundsTurnSinceThen()
        {
            // A place under the same star: a quarter turn ago the ground there was 90 degrees on.
            Assert.Equal(100.0, SpawnTailPlacement.LongitudeAtUT(
                10.0, KerbinPeriod * 1.25, KerbinPeriod, true, KerbinPeriod), 9);
            Assert.Equal(-170.0, SpawnTailPlacement.LongitudeAtUT(
                100.0, KerbinPeriod * 0.25, 0.0, true, KerbinPeriod), 9);
            Assert.Equal(10.0, SpawnTailPlacement.LongitudeAtUT(10.0, 5000.0, 0.0, false, KerbinPeriod), 9);
        }

        [Fact]
        public void MissMeters_IsTheStraightDistance()
        {
            Assert.Equal(0.0, SpawnTailPlacement.MissMeters(5.0, 180.0, 1e5, 5.0, -180.0, 1e5, 6e5), 3);
            Assert.Equal(250.0, SpawnTailPlacement.MissMeters(5.0, 40.0, 1e5, 5.0, 40.0, 1e5 + 250.0, 6e5), 6);
            // One second of Kerbin's turn at 100 km: the error a late spawn used to grow by.
            Assert.InRange(SpawnTailPlacement.MissMeters(
                0.0, 0.0, 1e5, 0.0, 360.0 / KerbinPeriod, 1e5, 6e5), 203.0, 205.0);
        }

        [Fact]
        public void TailFrames_NeedsAnAbsoluteCoastSectionOnTheBodyAtTheVeryEnd()
        {
            Assert.Null(SpawnTailPlacement.TailFrames(null, "Kerbin"));
            Assert.Null(SpawnTailPlacement.TailFrames(new Recording(), "Kerbin"));

            TrackSection coast = Section(SegmentEnvironment.ExoBallistic, ReferenceFrame.Absolute, "Kerbin");
            Assert.Single(SpawnTailPlacement.TailFrames(Ending(coast), "Kerbin"));
            Assert.Null(SpawnTailPlacement.TailFrames(Ending(coast), "Mun"));
            Assert.Null(SpawnTailPlacement.TailFrames(
                Ending(Section(SegmentEnvironment.ExoPropulsive, ReferenceFrame.Absolute, "Kerbin")), "Kerbin"));
            Assert.Null(SpawnTailPlacement.TailFrames(
                Ending(Section(SegmentEnvironment.ExoBallistic, ReferenceFrame.Relative, "Kerbin")), "Kerbin"));
            Assert.Null(SpawnTailPlacement.TailFrames(Ending(coast,
                Section(SegmentEnvironment.ExoPropulsive, ReferenceFrame.Absolute, "Kerbin")), "Kerbin"));
        }

        // The literals SPW-12's log contract matches.
        [Fact]
        public void Lines_CarryTheVerdictAndTheCounts()
        {
            Assert.Equal("SpawnTailPlacement: rec=r1 vessel='A B' pid=7 body=Kerbin frames=11 sinceTailS=560.5 "
                + "missM=12.3 verdict=ok",
                SpawnTailPlacement.FormatLine("r1", "A B", 7, "Kerbin", 11, 560.5, 12.34));
            Assert.EndsWith("verdict=off-flown-orbit",
                SpawnTailPlacement.FormatLine("r1", "A", 7, "Kerbin", 11, 560.5, 501.0));
            Assert.EndsWith("verdict=off-flown-orbit",
                SpawnTailPlacement.FormatLine("r1", "A", 7, "Kerbin", 11, 560.5, double.NaN));
            Assert.Equal("SpawnTailPlacement summary: scene=FLIGHT compared=3 ok=3 bad=0 absent=0 noTail=1",
                SpawnTailPlacement.FormatSummary("FLIGHT", 3, 3, 0, 0, 1));
        }

        private static Recording Ending(params TrackSection[] sections)
        {
            var rec = new Recording();
            rec.TrackSections.AddRange(sections);
            return rec;
        }

        private static TrackSection Section(SegmentEnvironment env, ReferenceFrame frame, string body)
            => new TrackSection
            {
                environment = env, referenceFrame = frame,
                frames = new List<TrajectoryPoint> { new TrajectoryPoint { ut = 10.0, bodyName = body } },
            };
    }
}
