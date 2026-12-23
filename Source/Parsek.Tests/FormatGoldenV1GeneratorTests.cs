using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Parsek.Tests.Generators;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The one-shot writers of the frozen format goldens <c>Fixtures/FormatGolden/v1/</c> to
    /// <c>v3/</c>. Each runs the production save writers in <c>ParsekScenario.OnSave</c>'s phase
    /// order over generator-built state through <see cref="SaveWriterDriver"/> (the real OnSave
    /// needs a live game, so each phase is called directly) and writes a KSP-shaped save folder.
    /// Each is SKIPPED unless <c>PARSEK_WRITE_FORMAT_GOLDEN</c> names its version, so a normal
    /// run never rewrites the committed files; a golden is frozen once written (see
    /// FormatGolden/README.md).
    /// </summary>
    [Collection("Sequential")]
    public class FormatGoldenV1GeneratorTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();
        private readonly GameScenes originalScene;
        private readonly string staging;

        public FormatGoldenV1GeneratorTests()
        {
            originalScene = HighLogic.LoadedScene;
            HighLogic.LoadedScene = GameScenes.SPACECENTER;
            SaveWriterDriver.ResetAllStores();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            staging = Path.Combine(Path.GetTempPath(), "parsek-format-golden-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(staging);
        }

        public void Dispose()
        {
            RecordingPaths.SaveRootOverrideForTesting = null;
            SaveWriterDriver.ResetAllStores();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            HighLogic.LoadedScene = originalScene;
            try { Directory.Delete(staging, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }

        /// <summary>Set PARSEK_WRITE_FORMAT_GOLDEN=v1 to write the v1 golden (once; it is frozen).</summary>
        internal sealed class WriteFormatGoldenV1FactAttribute : FactAttribute
        {
            public WriteFormatGoldenV1FactAttribute()
            {
                if (Environment.GetEnvironmentVariable(FormatGolden.WriteEnvVar) != "v1")
                    Skip = "set " + FormatGolden.WriteEnvVar + "=v1 to write Fixtures/FormatGolden/v1 "
                           + "(frozen once written; a format bump adds a new vN folder instead)";
            }
        }

        /// <summary>Set PARSEK_WRITE_FORMAT_GOLDEN=v2 to write the v2 golden (once; it is frozen).</summary>
        internal sealed class WriteFormatGoldenV2FactAttribute : FactAttribute
        {
            public WriteFormatGoldenV2FactAttribute()
            {
                if (Environment.GetEnvironmentVariable(FormatGolden.WriteEnvVar) != "v2")
                    Skip = "set " + FormatGolden.WriteEnvVar + "=v2 to write Fixtures/FormatGolden/v2 "
                           + "(frozen once written; a format bump adds a new vN folder instead)";
            }
        }

        /// <summary>Set PARSEK_WRITE_FORMAT_GOLDEN=v3 to write the v3 golden (once; it is frozen).</summary>
        internal sealed class WriteFormatGoldenV3FactAttribute : FactAttribute
        {
            public WriteFormatGoldenV3FactAttribute()
            {
                if (Environment.GetEnvironmentVariable(FormatGolden.WriteEnvVar) != "v3")
                    Skip = "set " + FormatGolden.WriteEnvVar + "=v3 to write Fixtures/FormatGolden/v3 "
                           + "(frozen once written; a format bump adds a new vN folder instead)";
            }
        }

        // ---------------------------------------------------------------- the writer

        [Trait("Category", "Manual")]
        [WriteFormatGoldenV1Fact]
        public void WriteV1()
        {
            WriteGolden(1, copyCareer: true);
        }

        /// <summary>
        /// The save-format-2 golden (folders by id, 2026-12-07): the same generated state as v1,
        /// written by the build whose folder state is the <c>FOLDERS</c> node. No career copy:
        /// a harvested career at format 2 does not exist yet.
        /// </summary>
        [Trait("Category", "Manual")]
        [WriteFormatGoldenV2Fact]
        public void WriteV2()
        {
            WriteGolden(2, copyCareer: false);
        }

        /// <summary>
        /// The recording-format-2 golden (design-recorder-format-step.md 6.2; recording format and
        /// PSK0 trajectory 2, 2026-12-09): the frozen <c>v1/</c> save loaded and saved by the build
        /// whose new recordings take the column trajectory layout, plus one new committed tree
        /// recorded through the generators at format 2 (a section-authoritative root, so rule A
        /// fires, and a separated probe with a Relative section, so rule B fires). It is the
        /// mixed-layout save: the v1 recordings keep their row-layout <c>.prec</c> files byte for
        /// byte, the new tree's are column layout. No <c>career/</c> copy.
        /// </summary>
        [Trait("Category", "Manual")]
        [WriteFormatGoldenV3Fact]
        public void WriteV3()
        {
            WriteGolden(3, copyCareer: false, buildState: () =>
            {
                FormatGoldenV1Tests.StageFrom(1, "", staging);
                ParsekScenario loaded = FormatGoldenV1Tests.LoadSave(
                    staging, FormatGoldenV1Tests.ScenarioOf(staging), SaveWriterDriver.SaveUT);
                RecordingTree layout = SaveWriterDriver.BuildLayoutTree();
                TreeCommitService.CommitTree(layout);
                MissionStore.EnsureDefaultsForTrees(new[] { layout });
                // The commit's session merge rebuilds the probe's flat list from its frames
                // (anchor-local metres across the Relative span). Put back the body-fixed walk, the
                // flat list the load heal leaves for such a recording, so the writer's rule B fires
                // on a committed recording as it does on real saves.
                Recording probe = RecordingStore.CommittedRecordings.Single(r => r.RecordingId == SaveWriterDriver.LayoutProbeId);
                probe.Points = SaveWriterDriver.LayoutProbeFlatPoints();
                probe.MarkFilesDirty();
                return loaded;
            });
        }

        private void WriteGolden(int version, bool copyCareer)
        {
            WriteGolden(version, copyCareer, SaveWriterDriver.BuildState);
        }

        private void WriteGolden(int version, bool copyCareer, Func<ParsekScenario> buildState)
        {
            string repo = SyntheticRecordingTests.ResolveProjectRoot();
            RecordingPaths.SaveRootOverrideForTesting = staging;

            ParsekScenario scenario = buildState();
            ConfigNode parsek = SaveWriterDriver.RunSaveWriters(scenario);
            string sfs = WriteSave(staging, parsek);

            // The rewind point's quicksave: a KSP save of the same world, as RewindPointAuthor
            // copies it under Parsek/RewindPoints/.
            string rpDir = Path.Combine(staging, "Parsek", "RewindPoints");
            Directory.CreateDirectory(rpDir);
            File.Copy(sfs, Path.Combine(rpDir, SaveWriterDriver.RewindPointId + ".sfs"), overwrite: true);

            File.WriteAllText(Path.Combine(staging, FormatGolden.ManifestFileName),
                FormatGolden.BuildManifestText(SaveFormat.All));

            if (copyCareer)
            {
                string careerSource = Path.Combine(repo, "Source", "Parsek.Tests", "Fixtures", "C2CareerPostFix");
                FormatGolden.CopyTree(careerSource, Path.Combine(staging, FormatGolden.CareerFolderName));
            }
            Freeze(staging, version);
        }

        /// <summary>
        /// Writes <c>persistent.sfs</c>: <paramref name="scenarios"/> in a stock career save with no
        /// Parsek footprint. Returns its path.
        /// </summary>
        internal static string WriteSave(string staging, params ConfigNode[] scenarios)
        {
            string basePath = Path.Combine(SyntheticRecordingTests.ResolveProjectRoot(),
                "harness", "fixtures", "saves", "fresh-career", "persistent.sfs");
            ConfigNode baseRoot = ConfigNode.Load(basePath);
            Assert.NotNull(baseRoot);
            ConfigNode game = baseRoot.GetNode("GAME");
            Assert.NotNull(game);
            Assert.Null(game.GetNodes("SCENARIO").FirstOrDefault(s => s.GetValue("name") == "ParsekScenario"));
            foreach (ConfigNode scenario in scenarios)
                game.AddNode(scenario);
            string sfs = Path.Combine(staging, "persistent.sfs");
            baseRoot.Save(sfs);
            return sfs;
        }

        /// <summary>Moves a staged golden into the committed tree and lists its checksums.</summary>
        internal static void Freeze(string staging, int version)
        {
            string target = FormatGolden.VersionDir(version);
            if (Directory.Exists(target))
                Directory.Delete(target, recursive: true);
            FormatGolden.CopyTree(staging, target);

            // Checksums: this folder's lines are rewritten, every other folder's kept verbatim.
            string prefix = "v" + version.ToString(CultureInfo.InvariantCulture) + "/";
            string root = FormatGolden.Root();
            string checksumsPath = Path.Combine(root, FormatGolden.ChecksumsFileName);
            var map = File.Exists(checksumsPath)
                ? FormatGolden.ReadChecksums(checksumsPath)
                : new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (string key in map.Keys.Where(k => k.StartsWith(prefix, StringComparison.Ordinal)).ToList())
                map.Remove(key);
            foreach (string path in FormatGolden.FrozenFiles(target))
                map[FormatGolden.RelativeKey(root, path)] = FormatGolden.Sha256(path);
            File.WriteAllText(checksumsPath, FormatGolden.BuildChecksumsText(map));
        }
    }
}
