using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Xunit;
using G = Parsek.Tests.FormatGoldenV1GeneratorTests;
using V1 = Parsek.Tests.FormatGoldenV1Tests;

namespace Parsek.Tests
{
    /// <summary>
    /// Loads the frozen recording-format-2 golden (<c>Fixtures/FormatGolden/v3/</c>: recording
    /// format and PSK0 trajectory 2, design-recorder-format-step.md 6.2) through the same
    /// production load helpers as the v1 and v2 goldens. It is the mixed-layout save: the v1
    /// golden's recordings, loaded and saved by the format-2 build, keep their row-layout
    /// <c>.prec</c> files byte for byte; the new tree recorded at format 2 is column layout. A red
    /// cell here means a save written by a recording-format-2 build no longer loads; fix the
    /// reader or add an upgrade step, never the golden.
    /// </summary>
    [Collection("Sequential")]
    public class FormatGoldenV3Tests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();
        private readonly List<string> tempDirs = new List<string>();
        private readonly GameScenes originalScene;

        private static readonly string[] V1RecordingIds = { G.RootId, G.UpperId, G.DebrisId, G.ReflyId, G.RoverId };
        private static readonly string[] V2RecordingIds = { G.LayoutRootId, G.LayoutProbeId };

        public FormatGoldenV3Tests()
        {
            originalScene = HighLogic.LoadedScene;
            HighLogic.LoadedScene = GameScenes.SPACECENTER;
            G.ResetAllStores();
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
        }

        public void Dispose()
        {
            RecordingPaths.SaveRootOverrideForTesting = null;
            G.ResetAllStores();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            HighLogic.LoadedScene = originalScene;
            foreach (string dir in tempDirs)
            {
                try { Directory.Delete(dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
        }

        private string NewTempDir(string tag)
        {
            string dir = Path.Combine(Path.GetTempPath(), "parsek-golden-v3-" + tag + "-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            tempDirs.Add(dir);
            return dir;
        }

        private string Stage() => V1.StageFrom(3, "", NewTempDir("stage"));

        private static string GoldenPrec(int version, string recordingId) =>
            Path.Combine(FormatGolden.VersionDir(version), "Parsek", "Recordings", recordingId + ".prec");

        private static Recording Rec(string id)
        {
            Recording rec = RecordingStore.CommittedRecordings.FirstOrDefault(r => r.RecordingId == id);
            Assert.True(rec != null, "recording " + id + " did not load");
            return rec;
        }

        private static int Header(string prec)
        {
            Assert.True(TrajectorySidecarBinary.TryProbe(prec, out TrajectorySidecarProbe probe), prec);
            Assert.True(probe.Supported, Path.GetFileName(prec) + ": " + probe.FailureReason);
            return probe.FormatVersion;
        }

        // catches: a recording-format bump whose golden does not carry the new numbers.
        [Fact]
        public void TheManifest_NamesRecordingFormatAndTrajectoryTwo()
        {
            Dictionary<string, int> manifest = FormatGolden.ReadManifest(
                Path.Combine(FormatGolden.VersionDir(3), FormatGolden.ManifestFileName));
            Assert.Equal(2, manifest[SaveFormat.RecordingFormat.Name]);
            Assert.Equal(2, manifest[SaveFormat.TrajectoryBinary.Name]);
            Assert.Equal(2, manifest[SaveFormat.Save.Name]);
            Assert.Equal(4, manifest[SaveFormat.RecordingSchemaGeneration.Name]);
        }

        // catches (R1): a v1 recording re-encoded by the format-2 build's save. The file the v1
        // golden committed and the file the v3 golden carries for the same recording are the
        // same bytes; the new tree's files are column layout, one under each flat-list rule.
        [Fact]
        public void TheOldRecordings_KeepTheirV1Bytes_AndTheNewTreeIsColumnLayout()
        {
            foreach (string id in V1RecordingIds)
            {
                Assert.Equal(1, Header(GoldenPrec(3, id)));
                Assert.True(File.ReadAllBytes(GoldenPrec(1, id)).SequenceEqual(File.ReadAllBytes(GoldenPrec(3, id))),
                    id + ".prec differs from the v1 golden's");
            }

            var rules = new List<string>();
            foreach (string id in V2RecordingIds)
            {
                string prec = GoldenPrec(3, id);
                Assert.Equal(2, Header(prec));
                TrajectorySidecarV2.V2Header header = TrajectorySidecarV2.ParseHeader(
                    File.ReadAllBytes(prec), TrajectorySidecarV2.MaxBodyBytes);
                rules.Add(TrajectorySidecarV2.DescribeFlatRule(header.Flags));
            }
            Assert.Contains(TrajectorySidecarV2.FlatRuleSectionAuthoritative, rules);
            Assert.Contains(TrajectorySidecarV2.FlatRuleBodyFixedPrimary, rules);

            ConfigNode node = V1.ScenarioOf(Stage());
            var formats = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (ConfigNode tree in node.GetNodes("RECORDING_TREE"))
                foreach (ConfigNode rec in tree.GetNodes("RECORDING"))
                    formats[rec.GetValue("recordingId")] = rec.GetValue("recordingFormatVersion");
            foreach (string id in V1RecordingIds)
                Assert.Equal("1", formats[id]);
            foreach (string id in V2RecordingIds)
                Assert.Equal("2", formats[id]);
        }

        // catches: the mixed save failing to load, a v1 recording read as v2 (or relabelled), or the
        // column layout decoding to anything but the generator's lists.
        [Fact]
        public void Loads_EveryRecordingInItsOwnLayout_AndTheNewTreeBitForBit()
        {
            string saveDir = Stage();
            V1.LoadSave(saveDir, V1.ScenarioOf(saveDir), G.SaveUT);

            Assert.Equal(3, RecordingStore.CommittedTrees.Count);
            Assert.Equal(0, InertRecordingTrees.Count);
            Assert.Equal(7, RecordingStore.CommittedRecordings.Count);
            foreach (string id in V1RecordingIds)
            {
                Assert.Equal(1, Rec(id).RecordingFormatVersion);
                Assert.False(Rec(id).SidecarLoadFailed, id + ": " + Rec(id).SidecarLoadFailureReason);
            }
            foreach (string id in V2RecordingIds)
            {
                Assert.Equal(2, Rec(id).RecordingFormatVersion);
                Assert.False(Rec(id).SidecarLoadFailed, id + ": " + Rec(id).SidecarLoadFailureReason);
            }

            RecordingTree expected = G.BuildLayoutTree();
            foreach (string id in V2RecordingIds)
            {
                Recording want = expected.Recordings[id];
                Recording got = Rec(id);
                TrajectorySidecarV2Tests.AssertPointListsBitEqual(want.Points, got.Points, id + " flat points");
                Assert.Equal(want.TrackSections.Count, got.TrackSections.Count);
                for (int i = 0; i < want.TrackSections.Count; i++)
                {
                    TrajectorySidecarV2Tests.AssertPointListsBitEqual(
                        want.TrackSections[i].frames, got.TrackSections[i].frames, id + " section " + i + " frames");
                    TrajectorySidecarV2Tests.AssertPointListsBitEqual(
                        want.TrackSections[i].bodyFixedFrames ?? new List<TrajectoryPoint>(),
                        got.TrackSections[i].bodyFixedFrames ?? new List<TrajectoryPoint>(),
                        id + " section " + i + " bodyFixedFrames");
                }
                Assert.Equal(want.PartEvents.Count, got.PartEvents.Count);
            }
            Recording probe = Rec(G.LayoutProbeId);
            Assert.Equal(G.LayoutRootId, probe.ParentRecordingId);
            Assert.Equal(ReferenceFrame.Relative, probe.TrackSections[1].referenceFrame);
            Assert.Equal(G.LayoutRootId, probe.TrackSections[1].anchorRecordingId);

            // No recording logged an upgrade to 2: the v1 ones were kept at 1.
            Assert.DoesNotContain(logLines, l => l.Contains("Upgraded recording-format"));
        }

        // catches: a load-save-reload that relabels a layout or loses content.
        [Fact]
        public void LoadSaveReload_KeepsTheContent_AndEachRecordingsLayout()
        {
            string saveDir = Stage();
            ParsekScenario first = V1.LoadSave(saveDir, V1.ScenarioOf(saveDir), G.SaveUT);
            string before = V1.ContentSignature(first);

            string resaved = NewTempDir("resave");
            RecordingPaths.SaveRootOverrideForTesting = resaved;
            ConfigNode node = G.RunSaveWriters(first);
            var root = new ConfigNode();
            root.AddNode("GAME").AddNode(node);
            root.Save(Path.Combine(resaved, "persistent.sfs"));
            foreach (string id in V1RecordingIds)
                Assert.Equal(1, Header(Path.Combine(resaved, "Parsek", "Recordings", id + ".prec")));
            foreach (string id in V2RecordingIds)
                Assert.Equal(2, Header(Path.Combine(resaved, "Parsek", "Recordings", id + ".prec")));

            G.ResetAllStores();
            ParsekScenario second = V1.LoadSave(resaved, V1.ScenarioOf(resaved), G.SaveUT);
            Assert.Equal(before, V1.ContentSignature(second));
            foreach (string id in V1RecordingIds)
                Assert.Equal(1, Rec(id).RecordingFormatVersion);
            foreach (string id in V2RecordingIds)
                Assert.Equal(2, Rec(id).RecordingFormatVersion);
        }

        // catches: a stamp in the save that disagrees with the folder's manifest.
        [Fact]
        public void EveryPersistentSfsStamp_IsCurrentOrUpgradable_AndTheV1RecordingsAreUpgradable()
        {
            ConfigNode node = V1.ScenarioOf(Stage());
            Assert.Equal(SaveFormatClass.Current,
                SaveFormat.Save.Classify(SaveFormat.ParseStored(node.GetValue(SaveFormat.SaveFormatKey))));
            foreach (ConfigNode tree in node.GetNodes("RECORDING_TREE"))
            {
                foreach (ConfigNode rec in tree.GetNodes("RECORDING"))
                {
                    int? stored = SaveFormat.ParseStored(rec.GetValue("recordingFormatVersion"));
                    SaveFormatClass c = SaveFormat.RecordingFormat.Classify(stored);
                    Assert.True(c == SaveFormatClass.Current
                        || (c == SaveFormatClass.Upgradable && SaveFormat.HasUpgradePath(SaveFormat.RecordingFormat, stored.Value)),
                        rec.GetValue("recordingId") + " format " + stored);
                }
            }
        }
    }
}
