using System.Collections.Generic;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>The hand-over from the live station to the ship's own path at the end of a stretch
    /// recorded beside it (<see cref="StationLeaveBlend"/>).</summary>
    public class StationLeaveBlendTests
    {
        private static readonly Dictionary<string, Recording> Tree = new Dictionary<string, Recording>
        {
            ["a1"] = new Recording { RecordingId = "a1", VesselPersistentId = 7 },
            ["a2"] = new Recording { RecordingId = "a2", VesselPersistentId = 7 },
            ["b"] = new Recording { RecordingId = "b", VesselPersistentId = 8 },
        };

        private static TrackSection Beside(string anchor, double from, double to, double metresPerSecond, double at = 0.0)
        {
            var s = new TrackSection
            {
                referenceFrame = ReferenceFrame.Relative, anchorRecordingId = anchor, startUT = from, endUT = to,
                frames = new List<TrajectoryPoint>(),
            };
            for (double ut = from; ut <= to; ut += 1.0)
                s.frames.Add(new TrajectoryPoint { ut = ut, altitude = at + (ut - from) * metresPerSecond });
            return s;
        }

        private static TrackSection Own(double from, double to) => new TrackSection
        { referenceFrame = ReferenceFrame.Absolute, startUT = from, endUT = to };

        private static bool Find(int section, out double start, out double end, params TrackSection[] sections)
            => StationLeaveBlend.TryFindHandOver(new List<TrackSection>(sections), section, Tree, out start, out end);

        [Fact]
        public void TheHandOver_StartsWhenTheShipIsLastCloseAndEndsWithTheStretch()
        {
            Assert.True(Find(0, out double start, out double end, Beside("a1", 0, 100, 5.0), Own(100, 200)));
            Assert.Equal(39.0, start, 6); // the last sample under 200 m
            Assert.Equal(100.0, end, 6);
        }

        [Fact]
        public void AShipStillClose_GetsTheShortestHandOver()
        {
            Assert.True(Find(0, out double start, out double end, Beside("a1", 0, 100, 0.5), Own(100, 200)));
            Assert.Equal(LoopStationAnchor.MinHandOverSeconds, end - start, 6);
        }

        // catches: a ship that leaves its station in the last stretch of a recording and is drawn on from there, 9 km
        // aside in one frame (lane LP-17).
        [Fact]
        public void AStretchThatEndsTheRecording_HandsOverOnlyWhenTheShipIsDrawnOnFromIt()
        {
            var sections = new List<TrackSection> { Beside("a1", 0, 45, 0.5) };
            Assert.False(StationLeaveBlend.TryFindHandOver(sections, 0, Tree, out _, out _));
            Assert.True(StationLeaveBlend.TryFindHandOver(sections, 0, Tree, out double start, out double end, fliesOn: true));
            Assert.Equal((25.0, 45.0), (start, end));
        }

        [Fact]
        public void AShortStretch_HandsOverFromItsStart()
        {
            Assert.True(Find(0, out double start, out double end, Beside("a1", 50, 60, 1.0), Own(60, 200)));
            Assert.Equal(50.0, start, 6);
            Assert.Equal(60.0, end, 6);
        }

        // catches: the recorder's two frames on the ship's own path taken for the end of the stretch (3 s after an undock),
        // or the station's next recording taken for another station.
        [Theory]
        [InlineData(0)]
        [InlineData(2)]
        [InlineData(3)]
        public void AStretchInPieces_IsOneStretch(int section)
        {
            Assert.True(Find(section, out double start, out double end,
                Beside("a1", 0, 3.2, 1.0), Own(3.2, 3.24), Beside("a1", 3.24, 60, 1.0, 3.0), Beside("a2", 60, 100, 1.0, 60.0), Own(100, 200)));
            Assert.Equal(80.0, start, 6);
            Assert.Equal(100.0, end, 6);
        }

        private static readonly List<TrackSection> Blink = new List<TrackSection>
        {
            Beside("a1", 0, 3.2, 1.0), Own(3.2, 3.24), Beside("a1", 3.24, 60, 1.0), Own(60, 100),
        };

        // catches: the ship drawn on its own path, kilometres from the live station, for the frame or two the recorder
        // lost the station (LOOP-SHIP-BLINKS-BESIDE-A-STATION).
        [Theory]
        [InlineData(3.1, 0)]
        [InlineData(3.2, 0)]
        [InlineData(3.21, 0)]
        [InlineData(3.23, 2)]
        [InlineData(3.24, 2)]
        [InlineData(60.5, 3)]
        [InlineData(101.0, -1)]
        public void AMomentOnItsOwnPath_IsDrawnByTheNearerStretchBesideTheStation(double ut, int drawn)
        {
            Assert.Equal(drawn, StationLeaveBlend.DrawnSectionAt(Blink, ut));
            var rec = new Recording { RecordingId = "ship", TrackSections = Blink };
            Assert.Equal(drawn == 0 || drawn == 2, GhostPlaybackEngine.TryGetRelativeSectionAtUT(rec, ut, out RelativeSectionPlaybackTarget target));
            if (drawn == 0 || drawn == 2)
                Assert.Equal(drawn, target.SectionIndex);
        }

        [Fact]
        public void ALongerPieceOrAnotherStation_IsDrawnWhereItWasRecorded()
        {
            Assert.Equal(1, StationLeaveBlend.DrawnSectionAt(
                new List<TrackSection> { Beside("a1", 0, 3, 1.0), Own(3, 4.5), Beside("a1", 4.5, 60, 1.0) }, 3.1));
            Assert.Equal(1, StationLeaveBlend.DrawnSectionAt(
                new List<TrackSection> { Beside("a1", 0, 3, 1.0), Own(3, 3.04), Beside("b", 3.04, 60, 1.0) }, 3.01));
            Assert.Equal(1, StationLeaveBlend.DrawnSectionAt(
                new List<TrackSection> { Beside("", 0, 3, 1.0), Own(3, 3.04), Beside("", 3.04, 60, 1.0) }, 3.01));
            // A stage beside its ship, and a ship laps away from its station, keep the recorded one.
            Assert.Equal(1, GhostPlaybackEngine.DrawnSectionIndex(new Recording { TrackSections = Blink, ParentAnchorRecordingId = "a1" }, 3.21, false));
            Assert.Equal(1, GhostPlaybackEngine.DrawnSectionIndex(new Recording { TrackSections = Blink }, 3.21, true));
        }

        // catches: the ship gone for that moment when the station has no pose, its last own sample being before the piece.
        [Fact]
        public void WithNoStation_TheMomentIsDrawnFromTheSamplesAroundIt()
        {
            TrackSection a = Beside("a1", 0, 3.2, 1.0), own = Own(3.2, 3.22), b = Beside("a1", 3.22, 60, 1.0);
            a.bodyFixedFrames = new List<TrajectoryPoint> { new TrajectoryPoint { ut = 0 }, new TrajectoryPoint { ut = 1 } };
            own.frames = new List<TrajectoryPoint> { new TrajectoryPoint { ut = 3.2 } };
            b.bodyFixedFrames = new List<TrajectoryPoint> { new TrajectoryPoint { ut = 3.22 }, new TrajectoryPoint { ut = 5 } };
            var sections = new List<TrackSection> { a, own, b };
            Assert.True(StationLeaveBlend.TryGetSamplesAcross(sections, 0, 3.205, out TrajectoryPoint from, out TrajectoryPoint to));
            Assert.Equal(3.2, from.ut);
            Assert.Equal(3.22, to.ut);
            Assert.True(StationLeaveBlend.TryGetSamplesAcross(sections, 2, 3.215, out _, out _));
            Assert.False(StationLeaveBlend.TryGetSamplesAcross(sections, 2, 3.205, out _, out _));
            Assert.False(StationLeaveBlend.TryGetSamplesAcross(sections, 0, 2.0, out _, out _));
        }

        // catches: the map marker left on the ship's own path for that moment while the ghost stands beside the station.
        [Fact]
        public void TheMarker_TurnsWithTheStationInThatMoment()
        {
            TrajectoryPoint P(double ut) => new TrajectoryPoint { ut = ut, bodyName = "Kerbin", altitude = 100000.0 };
            TrackSection a = Beside("a1", 0, 3.2, 1.0), own = Own(3.2, 3.24), b = Beside("a1", 3.24, 60, 1.0);
            a.bodyFixedFrames = new List<TrajectoryPoint> { P(0), P(3.2) };
            own.frames = new List<TrajectoryPoint> { P(3.2), P(3.22), P(3.24) };
            b.bodyFixedFrames = new List<TrajectoryPoint> { P(3.24), P(60) };
            var rec = new Recording
            {
                RecordingId = "ship", TrackSections = new List<TrackSection> { a, own, b },
                Points = new List<TrajectoryPoint> { P(0), P(3.2), P(3.22), P(3.24), P(60) },
            };
            int cached = 0;
            foreach (double ut in new[] { 3.1, 3.21, 3.23, 3.3 })
            {
                GhostMapPlacementResolver.PlacementPlan plan = GhostMapPlacementResolver.Plan(rec, ut, ref cached);
                Assert.True(plan.FromRelativeShadow, "ut=" + ut + " " + plan.Refusal);
                Assert.Equal("a1", plan.ShadowAnchorRecordingId);
            }
        }

        [Fact]
        public void AStretchThatEndsTheRecording_OrMeetsAnotherStation_IsLeftAlone()
        {
            Assert.False(Find(1, out _, out _, Own(0, 10), Beside("a1", 10, 100, -1.0, 100.0)));
            Assert.False(Find(0, out _, out _, Beside("a1", 0, 100, 5.0), Beside("b", 100, 200, 5.0), Own(200, 300)));
            Assert.False(Find(1, out _, out _, Beside("a1", 0, 100, 5.0), Own(100, 200)));
            Assert.False(Find(5, out _, out _, Own(0, 10)));
        }

        private static TrackSection Sampled(ReferenceFrame frame, double from, double to, params double[] at)
        {
            var points = new List<TrajectoryPoint>();
            foreach (double ut in at)
                points.Add(new TrajectoryPoint { ut = ut, bodyName = "Duna" });
            return new TrackSection
            {
                referenceFrame = frame, startUT = from, endUT = to, anchorRecordingId = frame == ReferenceFrame.Relative ? "a1" : null,
                frames = points, bodyFixedFrames = frame == ReferenceFrame.Relative ? points : null,
            };
        }

        // The shape of a recorded undock at Duna: a section one sample long, one whose last sample lies 3.5 s before its end, one sample more.
        // catches: a ship on its own path that stands still for the 3.5 s and then steps 2.6 km, or that is drawn beside a far station
        // for the first frame because one sample alone gives no speed.
        [Theory]
        [InlineData(1, 12.0, "10.04 13 16.5")]
        [InlineData(1, 18.0, "16.5 20")]
        [InlineData(1, 10.03, "9.9 10.04")]
        [InlineData(2, 20.01, "20 20.04")]
        [InlineData(3, 29.0, "20.04 25")] // nothing follows: its own, carried on
        public void BeyondASectionsOwnSamples_TheNextOnesPlaceTheShip(int section, double ut, string samples)
        {
            var sections = new List<TrackSection>
            {
                Sampled(ReferenceFrame.Absolute, 0.0, 10.02, 0.0, 9.9),
                Sampled(ReferenceFrame.Relative, 10.02, 20.0, 10.04, 13.0, 16.5),
                Sampled(ReferenceFrame.Relative, 20.0, 20.02, 20.0),
                Sampled(ReferenceFrame.Relative, 20.02, 30.0, 20.04, 25.0),
            };
            Assert.Equal(samples, Uts(StationLeaveBlend.OwnSamplesAt(sections, section, ut, new List<TrajectoryPoint>())));
        }

        [Fact]
        public void ASingleSampleWithNothingBefore_TakesTheOneAfter_AndAloneIsNoPath()
        {
            var sections = new List<TrackSection>
            {
                Sampled(ReferenceFrame.Relative, 5.0, 5.02, 5.01), Sampled(ReferenceFrame.Relative, 5.02, 9.0, 5.03, 9.0),
            };
            var pair = new List<TrajectoryPoint>();
            Assert.Equal("5.01 5.03", Uts(StationLeaveBlend.OwnSamplesAt(sections, 0, 5.0, pair)));
            sections.RemoveAt(1);
            Assert.Null(StationLeaveBlend.OwnSamplesAt(sections, 0, 5.0, pair));
        }

        private static string Uts(List<TrajectoryPoint> samples)
            => string.Join(" ", samples.ConvertAll(p => p.ut.ToString(System.Globalization.CultureInfo.InvariantCulture)));

        [Fact]
        public void TheWeight_FallsFromTheStationToTheOwnPath()
        {
            Assert.Equal(1.0, StationLeaveBlend.LiveWeight(39.9, 40, 60));
            Assert.Equal(0.5, StationLeaveBlend.LiveWeight(50, 40, 60), 9);
            Assert.Equal(0.0, StationLeaveBlend.LiveWeight(60, 40, 60));
            double last = 1.0;
            for (double ut = 40; ut <= 60; ut += 0.5)
            {
                double w = StationLeaveBlend.LiveWeight(ut, 40, 60);
                Assert.True(w <= last);
                last = w;
            }
        }

        [Fact]
        public void AStationFarFromItsRecordedPlace_KeepsTheShipBesideIt()
        {
            var at = new Vector3d(0, 0, 0);
            Quaternion rot = Quaternion.identity;
            Assert.True(StationLeaveBlend.TryApply(0.25, new Vector3d(4000, 0, 0), Quaternion.identity, ref at, ref rot, out double gap));
            Assert.Equal(4000.0, gap, 6);
            Assert.Equal(3000.0, at.x, 6);

            at = new Vector3d(0, 0, 0);
            Assert.False(StationLeaveBlend.TryApply(0.25, new Vector3d(60000, 0, 0), Quaternion.identity, ref at, ref rot, out gap));
            Assert.Equal(0.0, at.x);
            Assert.Equal(60000.0, gap, 6);
            Assert.False(StationLeaveBlend.TryApply(0.25, new Vector3d(double.NaN, 0, 0), Quaternion.identity, ref at, ref rot, out _));
        }
    }
}
