using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Parsek.Tests.Generators;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The <c>placed-part-hold</c> preset behind lane PLH-1 (todo PLACED-PART-GHOST-LATE-START):
    /// the tree the injector writes has the Minmus 9 shape (a placed part whose recording starts
    /// at the placement and whose first sample comes later, on the surface), the flight engine
    /// holds its ghost across exactly the gap the lane's warps cross, nothing else in the preset
    /// is held or hidden, and the lane's warp targets and pinned UTs are the preset's.
    /// </summary>
    [Collection("Sequential")]
    public class PlacedPartHoldPresetTests : IDisposable
    {
        private const double BaseUT = SyntheticRecordingTests.PlacedPartHoldSaveUT;
        private const double PlacedUT = BaseUT + SyntheticRecordingTests.PlacedPartHoldPlacementOffsetSeconds;
        private const double FirstSampleUT = BaseUT + SyntheticRecordingTests.PlacedPartHoldFirstSampleOffsetSeconds;
        private const string SpecFile = "PLH-1-placed-part-hold-from-placement.toml";

        public PlacedPartHoldPresetTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            RecordingStore.ResetForTesting();
        }

        private static RecordingTree PresetTree()
        {
            var preset = SyntheticRecordingTests.PlacedPartHoldPreset(BaseUT);
            RecordingTree tree = ScenarioWriter.MaterializeTree(preset.builders, branchPoints: preset.branchPoints);
            // The tree carries metadata only; the trajectory lives in the sidecar the injector
            // writes, so read each builder's trajectory node the way the sidecar load does.
            foreach (RecordingBuilder b in preset.builders)
                TrajectoryTextSidecarCodec.DeserializeTrajectoryFrom(
                    b.BuildTrajectoryNode(), tree.Recordings[b.GetRecordingId()]);
            return tree;
        }

        [Fact]
        public void Preset_HasTheMinmus9Shape()
        {
            RecordingTree tree = PresetTree();
            Recording part = tree.Recordings[SyntheticRecordingTests.PlacedPartHoldPartRecordingId];
            Recording kerbal = tree.Recordings[SyntheticRecordingTests.PlacedPartHoldKerbalRecordingId];

            Assert.Equal(kerbal.RecordingId, tree.RootRecordingId);
            Assert.Equal(SyntheticRecordingTests.PlacedPartHoldKerbalName, kerbal.EvaCrewName);
            Assert.True(GroundPartPlacement.IsPlacedPartMember(tree, part));
            Assert.False(GroundPartPlacement.IsPlacedPartMember(tree, kerbal));
            // The kerbal keeps recording past a placement (a kerbal side branch).
            Assert.Null(kerbal.ChildBranchPointId);

            // Starts at the placement, first playable sample 120 s later, on the surface.
            Assert.Equal(PlacedUT, part.ExplicitStartUT);
            Assert.Equal(PlacedUT, part.StartUT);
            Assert.Equal(FirstSampleUT, PlaybackTrajectoryBoundsResolver.ResolveGhostActivationStartUT(part));
            Assert.True(GhostPlaybackLogic.IsFirstSampleOnSurface(part.TrackSections, FirstSampleUT));
            Assert.Contains(part.PartEvents, e => e.eventType == PartEventType.InventoryPartPlaced
                && e.ut == PlacedUT && e.partPersistentId == SyntheticRecordingTests.PlacedPartHoldPartPid);

            // The kerbal has no gap: his recording starts at his first sample.
            Assert.Equal(kerbal.StartUT, PlaybackTrajectoryBoundsResolver.ResolveGhostActivationStartUT(kerbal));

            // Organized rows: the load pass never merges, cuts or trims them.
            Assert.True(SplitRuleV4.IsOrganizedRow(part));
            Assert.True(SplitRuleV4.IsOrganizedRow(kerbal));
        }

        [Fact]
        public void Engine_HoldsThePartAcrossTheLanesGapOnly()
        {
            RecordingTree tree = PresetTree();
            RecordingStore.AddCommittedTreeForTesting(tree);
            Recording part = tree.Recordings[SyntheticRecordingTests.PlacedPartHoldPartRecordingId];
            Recording kerbal = tree.Recordings[SyntheticRecordingTests.PlacedPartHoldKerbalRecordingId];
            double activation = GhostPlaybackEngine.ResolveGhostActivationStartUT(part);

            var engine = new GhostPlaybackEngine(null);
            engine.IsPlacedGroundPart = GroundPartPlacement.IsCommittedPlacedPartMember;

            // The save's clock and the moment before the placement: no ghost.
            Assert.False(engine.IsInPlacedPartHold(part, BaseUT, activation));
            Assert.False(engine.IsInPlacedPartHold(part, PlacedUT - 0.01, activation));
            // From the placement through the lane's in-gap warp target: held.
            Assert.True(engine.IsInPlacedPartHold(part, PlacedUT, activation));
            Assert.True(engine.IsInPlacedPartHold(part, PlacedUT + 2.0, activation));
            Assert.True(engine.IsInPlacedPartHold(
                part, SyntheticRecordingTests.PlacedPartHoldGapWarpTargetUT, activation));
            // From the first sample on, the ordinary path draws it.
            Assert.False(engine.IsInPlacedPartHold(part, FirstSampleUT, activation));
            Assert.False(engine.IsInPlacedPartHold(
                part, SyntheticRecordingTests.PlacedPartHoldAfterWarpTargetUT, activation));
            // The kerbal is never held.
            Assert.False(engine.IsInPlacedPartHold(
                kerbal, PlacedUT + 2.0, GhostPlaybackEngine.ResolveGhostActivationStartUT(kerbal)));
        }

        [Fact]
        public void LaunchSiteRule_DoesNotHideThePart()
        {
            const double kerbinRadius = 600000.0;
            HashSet<string> hidden = LaunchSiteOnlyGhost.ComputeHiddenRecordingIds(
                new[] { PresetTree() },
                rec => new VesselSpawner.KscRetirementDecision { Zone = KscExclusionZone.Pad, IsKsc = true, SiteName = "KSC" },
                body => body == "Kerbin" ? (double?)kerbinRadius : null,
                null, logChanges: false);
            Assert.Empty(hidden);

            // The site stands outside the 50 m pad circle, which is what keeps it visible even
            // with a retirement that retires every end.
            Assert.Equal(KscExclusionZone.None, SpawnCollisionDetector.ClassifyKscExclusionZone(
                SyntheticRecordingTests.PlacedPartHoldSiteLat, SyntheticRecordingTests.PlacedPartHoldSiteLon,
                kerbinRadius, SpawnCollisionDetector.DefaultKscExclusionRadiusMeters));
        }

        // ------------------------------------------------------------------ spec literals

        private static string ReadSpec()
        {
            string path = Path.Combine(SyntheticRecordingTests.ProjectRoot, "harness", "scenarios", SpecFile);
            Assert.True(File.Exists(path), "spec missing: " + path);
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        [Fact]
        public void Spec_WarpTargetsAndPinnedUTsAreThePresets()
        {
            string spec = ReadSpec();
            Assert.Contains("injectedRecordings = \"placed-part-hold\"", spec);
            Assert.Contains("saveTemplate = \"fixtures/saves/gloops-airshow\"", spec);

            List<double> warps = Regex.Matches(spec, @"\n\s*\{ cmd = ""WarpToUT"",\s*args = \{ ut = ""([0-9.]+)""")
                .Cast<Match>()
                .Select(m => double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture))
                .ToList();
            Assert.Equal(new List<double>
            {
                SyntheticRecordingTests.PlacedPartHoldGapWarpTargetUT,
                SyntheticRecordingTests.PlacedPartHoldAfterWarpTargetUT,
            }, warps);
            Assert.True(PlacedUT < warps[0] && warps[0] < FirstSampleUT, "the first warp ends inside the gap");
            Assert.True(warps[1] > FirstSampleUT, "the second warp ends past the first sample");

            // The hold line's pinned UTs: the production format (F2) of the preset's values.
            string placed = PlacedUT.ToString("F2", CultureInfo.InvariantCulture).Replace(".", "\\\\.");
            string first = FirstSampleUT.ToString("F2", CultureInfo.InvariantCulture).Replace(".", "\\\\.");
            Assert.Contains("placedUT=" + placed + " firstSampleUT=" + first
                + " rec=" + SyntheticRecordingTests.PlacedPartHoldPartRecordingId, spec);
        }
    }
}
