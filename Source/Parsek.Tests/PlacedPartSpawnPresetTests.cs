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
    /// The <c>placed-part-spawn</c> preset behind lane PLH-2 (todo PLACED-PART-SPAWN-FLOATS):
    /// the part's end snapshot is an anchored ground part standing inside the old 2 m landed
    /// floor, 0.15 m above its stored terrain height, its recording ends before the lane's warp
    /// target and the kerbal's after the lane, and the spec's required and forbidden lines are
    /// the ones the spawn writes for the preset's altitude: seated on a collider with the fix,
    /// the PQS fallback when the ray misses, and the old landed clamp without the fix.
    /// </summary>
    [Collection("Sequential")]
    public class PlacedPartSpawnPresetTests : IDisposable
    {
        private const double BaseUT = SyntheticRecordingTests.PlacedPartSpawnSaveUT;
        private const string SpecFile = "PLH-2-placed-part-spawns-on-ground.toml";
        private readonly List<string> logLines = new List<string>();

        public PlacedPartSpawnPresetTests()
        {
            ParsekLog.ResetTestOverrides();
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            RecordingStore.ResetForTesting();
        }

        private static RecordingTree PresetTree()
        {
            var preset = SyntheticRecordingTests.PlacedPartSpawnPreset(BaseUT);
            RecordingTree tree = ScenarioWriter.MaterializeTree(preset.builders, branchPoints: preset.branchPoints);
            foreach (RecordingBuilder b in preset.builders)
                TrajectoryTextSidecarCodec.DeserializeTrajectoryFrom(
                    b.BuildTrajectoryNode(), tree.Recordings[b.GetRecordingId()]);
            return tree;
        }

        private static string ReadSpec()
        {
            string path = Path.Combine(SyntheticRecordingTests.ProjectRoot, "harness", "scenarios", SpecFile);
            Assert.True(File.Exists(path), "spec missing: " + path);
            return File.ReadAllText(path).Replace("\r\n", "\n");
        }

        /// <summary>The TOML basic-string contents of a logContracts list, unescaped to regexes.</summary>
        private static List<string> SpecPatterns(string spec, string facet)
        {
            Match block = Regex.Match(spec, @"\n" + facet + @"\s*=\s*\[(.*?)\n\]", RegexOptions.Singleline);
            Assert.True(block.Success, "no logContracts." + facet + " list in " + SpecFile);
            return Regex.Matches(block.Groups[1].Value, "\"((?:[^\"\\\\]|\\\\.)*)\"")
                .Cast<Match>()
                .Select(m => m.Groups[1].Value.Replace("\\\\", "\u0001").Replace("\\\"", "\"").Replace("\u0001", "\\"))
                .ToList();
        }

        [Fact]
        public void Preset_PartIsAnAnchoredGroundPartInsideTheOldFloor()
        {
            RecordingTree tree = PresetTree();
            Recording part = tree.Recordings[SyntheticRecordingTests.PlacedPartSpawnPartRecordingId];
            Recording kerbal = tree.Recordings[SyntheticRecordingTests.PlacedPartSpawnKerbalRecordingId];

            Assert.True(GroundPartPlacement.IsPlacedPartMember(tree, part));
            Assert.False(GroundPartPlacement.IsPlacedPartMember(tree, kerbal));
            Assert.Equal(SyntheticRecordingTests.PlacedPartSpawnVesselType, part.VesselSnapshot.GetValue("type"));
            Assert.True(VesselSpawner.IsAnchoredGroundPartSnapshot(part.VesselSnapshot));
            Assert.False(VesselSpawner.IsAnchoredGroundPartSnapshot(kerbal.VesselSnapshot));
            Assert.Equal(TerminalState.Landed, part.TerminalStateValue);
            Assert.Equal("LANDED", part.VesselSnapshot.GetValue("sit"));

            // The spawn reads the snapshot altitude (a non-EVA end); 0 <= clearance < 2 m.
            double alt = double.Parse(part.VesselSnapshot.GetValue("alt"), CultureInfo.InvariantCulture);
            Assert.Equal(SyntheticRecordingTests.PlacedPartSpawnSiteAlt, alt, 6);
            double clearance = alt - SyntheticRecordingTests.PlacedPartSpawnSitePqsTerrain;
            Assert.InRange(clearance, 0.0, VesselSpawner.UndergroundSafetyFloorMeters - 0.5);
            Assert.Equal(SyntheticRecordingTests.PlacedPartSpawnSitePqsTerrain, part.TerrainHeightAtEnd, 6);

            // Outside the 50 m pad circle: the KSC end-of-flight retirement never takes it.
            Assert.Equal(KscExclusionZone.None, SpawnCollisionDetector.ClassifyKscExclusionZone(
                SyntheticRecordingTests.PlacedPartSpawnSiteLat, SyntheticRecordingTests.PlacedPartSpawnSiteLon,
                600000.0, SpawnCollisionDetector.DefaultKscExclusionRadiusMeters));

            Assert.True(SplitRuleV4.IsOrganizedRow(part));
            Assert.True(SplitRuleV4.IsOrganizedRow(kerbal));
        }

        [Fact]
        public void Spec_WarpTargetCrossesThePartsEndOnly()
        {
            RecordingTree tree = PresetTree();
            Recording part = tree.Recordings[SyntheticRecordingTests.PlacedPartSpawnPartRecordingId];
            Recording kerbal = tree.Recordings[SyntheticRecordingTests.PlacedPartSpawnKerbalRecordingId];

            string spec = ReadSpec();
            Assert.Contains("injectedRecordings = \"placed-part-spawn\"", spec);
            Assert.Contains("saveTemplate = \"fixtures/saves/gloops-airshow\"", spec);
            List<double> warps = Regex.Matches(spec, @"\n\s*\{ cmd = ""WarpToUT"",\s*args = \{ ut = ""([0-9.]+)""")
                .Cast<Match>()
                .Select(m => double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture))
                .ToList();
            Assert.Equal(new List<double> { SyntheticRecordingTests.PlacedPartSpawnWarpTargetUT }, warps);

            Assert.True(part.EndUT < warps[0], "the warp crosses the part's end");
            Assert.True(part.StartUT > BaseUT, "the part starts after the save's clock");
            Assert.True(kerbal.EndUT > warps[0] + 600.0, "the kerbal never ends (or spawns) in the lane");
        }

        /// <summary>A collider surface like the KSC pad grounds' at the site: metres above the PQS height.</summary>
        private const double SampleColliderAlt = 67.54;

        [Fact]
        public void Clearance_IsTheRecordedHeightAboveTheStoredTerrain()
        {
            Recording part = PresetTree().Recordings[SyntheticRecordingTests.PlacedPartSpawnPartRecordingId];
            double clearance = VesselSpawner.ResolvePlacedGroundPartClearance(
                SyntheticRecordingTests.PlacedPartSpawnSiteAlt, part.TerrainHeightAtEnd);
            Assert.Equal(0.15, clearance, 9);
            Assert.InRange(clearance, 0.0, VesselSpawner.PlacedGroundPartMaxClearanceMeters);
        }

        [Fact]
        public void Seating_WithTheFix_WritesTheRequiredLineAndNoForbiddenOne()
        {
            // Index -1 and site resolve-spawn-position: the chain-tip spawn path the lane's end
            // spawn takes (VesselGhoster -> VesselSpawner.ResolveSpawnPosition).
            string spec = ReadSpec();
            Recording part = PresetTree().Recordings[SyntheticRecordingTests.PlacedPartSpawnPartRecordingId];
            double clearance = VesselSpawner.ResolvePlacedGroundPartClearance(
                SyntheticRecordingTests.PlacedPartSpawnSiteAlt, part.TerrainHeightAtEnd);
            double seated = VesselSpawner.ResolvePlacedGroundPartAltitude(
                SyntheticRecordingTests.PlacedPartSpawnSiteAlt, clearance, SampleColliderAlt,
                SyntheticRecordingTests.PlacedPartSpawnSitePqsTerrain,
                -1, SyntheticRecordingTests.PlacedPartSpawnPartVesselName, "resolve-spawn-position",
                null, SyntheticRecordingTests.PlacedPartSpawnSiteAlt);
            // The pad grounds stand metres above the recorded rest: the root goes on the hit and
            // the PQS-based clearance is not added on top (todo PLACED-PART-SPAWN-HOVERS).
            Assert.Equal(SampleColliderAlt, seated, 9);

            string text = string.Join("\n", logLines);
            Assert.Matches(new Regex(SpecPatterns(spec, "required")[0]), text);
            foreach (string forbidden in SpecPatterns(spec, "forbidden"))
                Assert.DoesNotMatch(new Regex(forbidden), text);
        }

        [Fact]
        public void Seating_WithNoColliderHit_IsForbidden()
        {
            // The ray missing (the ground not loaded) falls back to the PQS height: the part
            // keeps its recorded altitude, the seating is not proven, and the spec reds.
            string spec = ReadSpec();
            double kept = VesselSpawner.ResolvePlacedGroundPartAltitude(
                SyntheticRecordingTests.PlacedPartSpawnSiteAlt, 0.15, double.NaN,
                SyntheticRecordingTests.PlacedPartSpawnSitePqsTerrain,
                -1, SyntheticRecordingTests.PlacedPartSpawnPartVesselName, "resolve-spawn-position");
            Assert.Equal(SyntheticRecordingTests.PlacedPartSpawnSiteAlt, kept);

            string text = string.Join("\n", logLines);
            Assert.DoesNotMatch(new Regex(SpecPatterns(spec, "required")[0]), text);
            Assert.Contains(SpecPatterns(spec, "forbidden"), p => Regex.IsMatch(text, p));
        }

        [Fact]
        public void Clamp_WithoutTheFix_LiftsThePartAndTheSpecReds()
        {
            // The mutation: the placed-part branch removed, so the part takes the landed floor
            // every other vessel takes. The preset's altitude is lifted to terrain + 2 m, the
            // forbidden clamp line is written, the seated line is not.
            string spec = ReadSpec();
            double lifted = VesselSpawner.ClampAltitudeForLanded(
                SyntheticRecordingTests.PlacedPartSpawnSiteAlt, SyntheticRecordingTests.PlacedPartSpawnSitePqsTerrain,
                -1, SyntheticRecordingTests.PlacedPartSpawnPartVesselName);
            Assert.Equal(SyntheticRecordingTests.PlacedPartSpawnSitePqsTerrain
                + VesselSpawner.UndergroundSafetyFloorMeters, lifted, 9);

            string text = string.Join("\n", logLines);
            Assert.DoesNotMatch(new Regex(SpecPatterns(spec, "required")[0]), text);
            Assert.Contains(SpecPatterns(spec, "forbidden"), p => Regex.IsMatch(text, p));
        }
    }
}
