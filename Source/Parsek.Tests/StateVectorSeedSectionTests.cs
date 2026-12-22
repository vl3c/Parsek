using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Todo STATE-VECTOR-SECTION-END-NO-SECTION: a map ghost's state-vector seed point that is
    /// the last frame of a section followed by a hole (the frame <c>BracketPointAtUT</c> returns
    /// inside the hole) was mapped by the strict section lookup, found no section and took the
    /// <c>no-section</c> branch: an Absolute frame lost the inertial gap-glide seed and a
    /// Relative frame read anchor-local metres as latitude / longitude / altitude.
    /// </summary>
    public class StateVectorSeedSectionTests
    {
        private static TrackSection Section(ReferenceFrame frame, double start, double end) => new TrackSection
        {
            referenceFrame = frame, startUT = start, endUT = end, frames = new List<TrajectoryPoint>(),
        };

        // catches: the end frame before a hole mapped to no section (the strict lookup's answer).
        [Theory]
        [InlineData(ReferenceFrame.Absolute)]
        [InlineData(ReferenceFrame.Relative)]
        public void EndFrameBeforeAHole_BelongsToItsOwnSection(ReferenceFrame frame)
        {
            var sections = new List<TrackSection> { Section(frame, 0, 10), Section(frame, 20, 30) };

            Assert.Equal(-1, TrajectoryMath.FindTrackSectionForUT(sections, 10.0));
            Assert.Equal(0, GhostMapPresence.FindStateVectorSeedSection(sections, 10.0));
            Assert.Equal(0, GhostMapPresence.FindStateVectorSeedSection(sections, 5.0));
            Assert.Equal(1, GhostMapPresence.FindStateVectorSeedSection(sections, 25.0));
            Assert.Equal(-1, GhostMapPresence.FindStateVectorSeedSection(sections, 15.0));
        }

        // catches: the end-inclusive lookup taking the earlier section at a shared boundary.
        [Fact]
        public void SharedBoundary_StillGoesToTheLaterSection()
        {
            var sections = new List<TrackSection>
            {
                Section(ReferenceFrame.Absolute, 0, 10), Section(ReferenceFrame.Relative, 10, 20),
            };
            Assert.Equal(1, GhostMapPresence.FindStateVectorSeedSection(sections, 10.0));
            Assert.Equal(-1, GhostMapPresence.FindStateVectorSeedSection(new List<TrackSection>(), 10.0));
            Assert.Equal(-1, GhostMapPresence.FindStateVectorSeedSection(null, 10.0));
        }

        // catches: a Relative end frame resolved as surface lat/lon/alt (the no-section branch)
        // instead of through its anchor.
        [Fact]
        public void RelativeEndFrame_ResolvesOnTheRelativeBranch_NotAsSurfaceCoordinates()
        {
            var sections = new List<TrackSection>
            {
                Section(ReferenceFrame.Relative, 0, 10), Section(ReferenceFrame.Absolute, 20, 30),
            };
            var point = new TrajectoryPoint { ut = 10.0, latitude = 120.0, longitude = -340.0, altitude = 15.0 };
            int idx = GhostMapPresence.FindStateVectorSeedSection(sections, point.ut);
            bool surfaceRead = false;
            GhostMapPresence.StateVectorWorldFrame resolved = GhostMapPresence.ResolveStateVectorWorldPositionPure(
                point, sections[idx], 2,
                (lat, lon, alt) => { surfaceRead = true; return new Vector3d(lat, lon, alt); },
                anchorFound: true,
                anchorWorldPos: new Vector3d(1000, 0, 0),
                anchorWorldRot: Quaternion.identity,
                anchorVesselId: 7u);

            Assert.True(resolved.Resolved);
            Assert.Equal("relative", resolved.Branch);
            Assert.False(surfaceRead);
            Assert.Equal(1120.0, resolved.WorldPos.x, 6);
        }

        // catches: the live wrapper still mapping the seed point by the strict lookup.
        [Fact]
        public void Wiring_TheLiveResolver_MapsTheSeedPointByTheEndInclusiveLookup()
        {
            string path = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                "..", "..", "..", "..", "..", "Source", "Parsek", "Ghost", "GhostMapPresence.StateVectors.cs"));
            string source = SourceScanText.StripCSharpComments(SourceScanText.ReadSourceText(path));
            int start = source.IndexOf("internal static StateVectorWorldFrame ResolveStateVectorWorldPosition(\n",
                StringComparison.Ordinal);
            Assert.True(start >= 0, "ResolveStateVectorWorldPosition not found");
            int end = source.IndexOf("ResolveStateVectorWorldPositionPure(", start, StringComparison.Ordinal);
            string head = source.Substring(start, end - start);
            Assert.Contains("FindStateVectorSeedSection(traj.TrackSections, point.ut)", head);
            Assert.DoesNotContain("TrajectoryMath.FindTrackSectionForUT(", head);
        }
    }
}
