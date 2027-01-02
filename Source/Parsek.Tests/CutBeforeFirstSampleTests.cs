using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// A recording cut where a new section begins with a sample from before it (todo
    /// SECOND-PIECE-STARTS-BEFORE-ITS-SECTION; numbers of lane GS-8, run 2027-01-02_0230): the two pieces meet
    /// at the cut, and one saved with the hole plays without it.
    /// </summary>
    [Collection("Sequential")]
    public class CutBeforeFirstSampleTests : IDisposable
    {
        private const double Start = 147.88, LastInAir = 162.62, Cut = 162.76, FirstInSpace = 162.84, End = 170.0;

        public CutBeforeFirstSampleTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();
        }

        public void Dispose()
        {
            RecordingStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        private static TrajectoryPoint Pt(double ut, double scale = 1.0) => new TrajectoryPoint
        {
            ut = ut, latitude = scale * (ut - Start), longitude = 2.0 * scale * (ut - Start), altitude = 1000.0 * (ut - Start),
            rotation = Quaternion.identity, velocity = new Vector3(1500f, 0f, 0f), bodyName = "Kerbin",
            recordedGroundClearance = double.NaN,
        };

        private static TrackSection Section(
            SegmentEnvironment environment, ReferenceFrame frame, double startUT, double endUT, string anchor, params double[] uts) =>
            new TrackSection
            {
                environment = environment, referenceFrame = frame, startUT = startUT, endUT = endUT,
                anchorRecordingId = anchor,
                // Offsets from the anchor are in metres and follow another line than the places on the body.
                frames = uts.Select(ut => Pt(ut, frame == ReferenceFrame.Relative ? 100.0 : 1.0)).ToList(),
                bodyFixedFrames = frame == ReferenceFrame.Relative ? uts.Select(ut => Pt(ut)).ToList() : null,
                source = TrackSectionSource.Background,
            };

        private static Recording Probe(ReferenceFrame air, ReferenceFrame space, string anchorInSpace, params double[] inSpace)
        {
            var rec = new Recording
            {
                RecordingId = "probe", TreeId = "tree", ChainId = "chain", ChainIndex = 0, ParentAnchorRecordingId = "carrier",
            };
            rec.TrackSections.Add(Section(SegmentEnvironment.Atmospheric, air, Start, Cut,
                air == ReferenceFrame.Relative ? "carrier" : null, Start, 155.0, LastInAir));
            rec.TrackSections.Add(Section(SegmentEnvironment.ExoBallistic, space, Cut, End, anchorInSpace, inSpace));
            TrajectoryTextSidecarCodec.TrySyncFlatTrajectoryFromTrackSections(rec, allowRelativeSections: true);
            return rec;
        }

        private static void AssertOnPath(double ut, TrajectoryPoint p, double scale = 1.0)
        {
            Assert.Equal(ut, p.ut);
            Assert.Equal(Pt(ut, scale).latitude, p.latitude, 6);
            Assert.Equal(Pt(ut, scale).longitude, p.longitude, 6);
            Assert.Equal(Pt(ut, scale).altitude, p.altitude, 3);
        }

        // ---- new cuts ----

        // catches: the second piece under way 0.14 s before its first section, and the first one standing still there.
        [Fact]
        public void Cut_BothPiecesMeetAtIt()
        {
            Recording first = Probe(ReferenceFrame.Absolute, ReferenceFrame.Absolute, null, LastInAir, FirstInSpace, End);
            Recording second = RecordingOptimizer.SplitAtSection(first, 1);

            Assert.Equal(Cut, first.EndUT);
            Assert.Equal(Cut, second.StartUT);
            Assert.Equal(Cut, second.ExplicitStartUT);
            Assert.Equal(Cut, first.ExplicitEndUT);
            AssertOnPath(Cut, first.Points.Last());
            AssertOnPath(Cut, second.Points[0]);
            AssertOnPath(Cut, first.TrackSections.Last().frames.Last());
            Assert.Equal(new[] { Cut, FirstInSpace, End }, second.TrackSections[0].frames.Select(p => p.ut));
            Assert.Equal(new[] { Start, 155.0, LastInAir, Cut }, first.Points.Select(p => p.ut));
            second.ChainId = first.ChainId;
            second.ChainIndex = 1;
            Assert.Empty(SeamCarry.BuildLinks(new List<Recording> { first, second }));
        }

        [Fact]
        public void Cut_ASampleOnItIsKept_TheOneBeforeItIsNot()
        {
            Recording first = Probe(ReferenceFrame.Absolute, ReferenceFrame.Absolute, null, LastInAir, Cut, End);
            Recording second = RecordingOptimizer.SplitAtSection(first, 1);
            Assert.Equal(new[] { Cut, End }, second.Points.Select(p => p.ut));
            AssertOnPath(Cut, first.Points.Last());
        }

        [Fact]
        public void Cut_BesideTheSameShip_BothSurfacesMeet()
        {
            Recording first = Probe(ReferenceFrame.Relative, ReferenceFrame.Relative, "carrier", LastInAir, FirstInSpace, End);
            Recording second = RecordingOptimizer.SplitAtSection(first, 1);
            TrackSection head = first.TrackSections.Last(), tail = second.TrackSections[0];
            AssertOnPath(Cut, head.bodyFixedFrames.Last());
            AssertOnPath(Cut, tail.bodyFixedFrames[0]);
            AssertOnPath(Cut, head.frames.Last(), 100.0);
            AssertOnPath(Cut, tail.frames[0], 100.0);
        }

        // catches: an offset from one ship written into a section beside another.
        [Theory]
        [InlineData(ReferenceFrame.Relative, ReferenceFrame.Relative, "other")]
        [InlineData(ReferenceFrame.Relative, ReferenceFrame.Absolute, null)]
        public void Cut_WhereTheAnchorChanges_OnlyThePlaceOnTheBodyCrosses(ReferenceFrame air, ReferenceFrame space, string anchor)
        {
            Recording first = Probe(air, space, anchor, LastInAir, FirstInSpace, End);
            Recording second = RecordingOptimizer.SplitAtSection(first, 1);
            TrackSection head = first.TrackSections.Last(), tail = second.TrackSections[0];
            AssertOnPath(Cut, head.bodyFixedFrames.Last());
            Assert.Equal(LastInAir, head.frames.Last().ut);
            AssertOnPath(Cut, (tail.bodyFixedFrames ?? tail.frames)[0]);
            Assert.Equal(Cut, tail.frames[0].ut);
        }

        [Fact]
        public void Cut_WithNoSamplePastIt_LeavesTheSectionAsItWas()
        {
            Recording first = Probe(ReferenceFrame.Absolute, ReferenceFrame.Absolute, null, LastInAir);
            Recording second = RecordingOptimizer.SplitAtSection(first, 1);
            Assert.Equal(new[] { LastInAir }, second.TrackSections[0].frames.Select(p => p.ut));
            Assert.Equal(LastInAir, first.TrackSections.Last().frames.Last().ut);
        }

        // ---- recordings saved with the hole ----

        private static List<Recording> SavedPieces()
        {
            Recording first = Probe(ReferenceFrame.Absolute, ReferenceFrame.Absolute, null, LastInAir, FirstInSpace, End);
            var second = new Recording
            {
                RecordingId = "probe-2", TreeId = "tree", ChainId = "chain", ChainIndex = 1, ParentAnchorRecordingId = "carrier",
            };
            second.TrackSections.Add(first.TrackSections[1]);
            first.TrackSections.RemoveAt(1);
            foreach (Recording rec in new[] { first, second })
            {
                TrajectoryTextSidecarCodec.TrySyncFlatTrajectoryFromTrackSections(rec, allowRelativeSections: true);
                rec.ExplicitStartUT = rec.Points[0].ut;
                rec.ExplicitEndUT = rec.Points.Last().ut;
            }
            return new List<Recording> { first, second };
        }

        [Fact]
        public void Saved_TheSecondPieceIsUnderWayFromItsSectionOn_AndTheFirstGoesOnUntilThen()
        {
            List<Recording> pieces = SavedPieces();
            Assert.Equal(LastInAir, pieces[1].StartUT);
            double from = GhostPlaybackEngine.ResolveGhostActivationStartUT(pieces[1]);
            Assert.Equal(Cut, from);
            Assert.False(GhostPlaybackEngine.ShouldRetireParentAnchoredDebrisOutsideRecordedRelativeCoverage(pieces[1], from));

            SeamCarryLink link = Assert.Single(SeamCarry.BuildLinks(pieces));
            Assert.Equal(new[] { 1 }, link.Successors);
            Assert.Equal(LastInAir, link.FromUT);
            Assert.Equal(Cut, link.UntilUT);
            Assert.False(link.WaitsForBuild);
            Assert.True(SeamCarry.IsCarried(162.70, SeamCarry.BaseUT(pieces[0]), link.UntilUT, link.WaitsForBuild, false));
        }

        // A ship of its own is drawn from that sample on, so its start stays; a loop beside a live ship has its own rule.
        [Theory]
        [InlineData(null, 0u)]
        [InlineData("carrier", 7u)]
        public void Saved_OthersKeepTheirStart(string parent, uint loopAnchor)
        {
            Recording second = SavedPieces()[1];
            second.ParentAnchorRecordingId = parent;
            second.LoopAnchorVesselId = loopAnchor;
            Assert.Equal(LastInAir, GhostPlaybackEngine.ResolveGhostActivationStartUT(second));
        }

        // In space a ghost is drawn on to its recording's end, so there is nothing to carry.
        [Fact]
        public void Saved_APieceThatEndsInSpaceIsNotCarried()
        {
            List<Recording> pieces = SavedPieces();
            TrackSection last = pieces[0].TrackSections[0];
            last.environment = SegmentEnvironment.ExoBallistic;
            pieces[0].TrackSections[0] = last;
            Assert.Empty(SeamCarry.BuildLinks(pieces));
        }

        // A real one: the probe of the fixture was cut 0.06 s after its last sample in the air.
        [Fact]
        public void Saved_TheFixturesProbe_HasNoHole()
        {
            RecordingTree tree = RecordingTree.Load(
                FixtureCorpus.HarnessScenarioNode("refly-autopilot-recorded").GetNodes("RECORDING_TREE")[0]);
            string dir = Path.Combine(FixtureCorpus.HarnessSavesRoot(), "refly-autopilot-recorded", "Parsek", "Recordings");
            foreach (Recording rec in tree.Recordings.Values)
            {
                ConfigNode node = FixtureCorpus.LoadTextNode(Path.Combine(dir, rec.RecordingId + ".prec.txt"));
                if (node != null) TrajectoryTextSidecarCodec.DeserializeTrajectoryFrom(node, rec);
            }
            var rows = tree.Recordings.Values.ToList();
            int second = rows.FindIndex(r => r.RecordingId.StartsWith("99ae6e58", StringComparison.Ordinal));
            double sectionUT = rows[second].TrackSections[0].startUT;
            Assert.True(rows[second].StartUT < sectionUT - 0.05);
            Assert.Equal(sectionUT, GhostPlaybackEngine.ResolveGhostActivationStartUT(rows[second]));
            SeamCarryLink link = Assert.Single(SeamCarry.BuildLinks(rows),
                l => l.Successors != null && l.Successors.Contains(second));
            Assert.Equal(rows[second].StartUT, link.FromUT, 6);
            Assert.Equal(sectionUT, link.UntilUT, 6);
        }
    }
}
