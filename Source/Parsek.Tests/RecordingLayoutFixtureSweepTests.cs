using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Old recordings are immutable (owner ruling R1, design-recorder-format-step.md 4.1, 6.3):
    /// on the build whose current recording format is 2, every committed recording in every
    /// committed fixture save (each written in the row layout, format 1) loads through the
    /// registered decode-branch step, keeps format 1 in memory and in the metadata it writes back,
    /// and the save gate leaves its <c>.prec</c> byte for byte as it found it. Each fixture's
    /// recording files are copied to a scratch save root first, so nothing touches the committed
    /// files. A fixture harvested on a format-2 build (<c>HarvestedAtFormatTwo</c>) gets the
    /// same check at format 2.
    /// </summary>
    [Collection("Sequential")]
    public class RecordingLayoutFixtureSweepTests : IDisposable
    {
        private readonly List<string> tempDirs = new List<string>();

        public RecordingLayoutFixtureSweepTests()
        {
            OptimizerRepeatPassSweepTests.Reset();
            SaveFormat.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            RecordingStore.SuppressLogging = true;
            RecordingSidecarStore.WriteReadableSidecarMirrorsOverrideForTesting = false;
        }

        public void Dispose()
        {
            RecordingPaths.SaveRootOverrideForTesting = null;
            RecordingSidecarStore.WriteReadableSidecarMirrorsOverrideForTesting = null;
            OptimizerRepeatPassSweepTests.Reset();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            foreach (string dir in tempDirs)
            {
                try { Directory.Delete(dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
        }

        private string StageRecordings(string saveDir)
        {
            string scratch = Path.Combine(Path.GetTempPath(), "parsek-layout-sweep-" + Guid.NewGuid().ToString("N"));
            tempDirs.Add(scratch);
            string from = Path.Combine(saveDir, "Parsek", "Recordings");
            string to = Path.Combine(scratch, "Parsek", "Recordings");
            Directory.CreateDirectory(to);
            if (Directory.Exists(from))
            {
                foreach (string file in Directory.GetFiles(from))
                    File.Copy(file, Path.Combine(to, Path.GetFileName(file)));
            }
            return scratch;
        }

        // catches: the bump making a 1.0 recording unloadable (no registered step), the load or
        // the metadata save relabelling it to 2, or the save gate rewriting (re-encoding) a file
        // whose only difference from a new recording is its layout.
        [Fact]
        public void EveryCommittedFixtureRecording_LoadsAtOne_StaysOne_AndTheSaveGateKeepsItsBytes()
        {
            Assert.Equal(2, RecordingStore.CurrentRecordingFormatVersion);
            int fixtures = 0, recordings = 0, kept = 0, newLayout = 0, harvestedTwo = 0, harvestedTwoKept = 0;
            var problems = new List<string>();
            var notCurrentReasons = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (string saveDir in OptimizerRepeatPassSweepTests.FixtureSaveDirs())
            {
                ConfigNode scenario = FixtureCorpus.ScenarioNode(saveDir);
                if (scenario == null)
                    continue;
                ConfigNode[] treeNodes = scenario.GetNodes("RECORDING_TREE");
                if (treeNodes.Length == 0)
                    continue;
                fixtures++;
                string fixture = Path.GetFileName(saveDir);
                string scratch = StageRecordings(saveDir);
                RecordingPaths.SaveRootOverrideForTesting = scratch;

                foreach (ConfigNode treeNode in treeNodes)
                {
                    foreach (ConfigNode recNode in treeNode.GetNodes("RECORDING"))
                    {
                        string stored = recNode.GetValue("recordingFormatVersion");
                        if (stored == "2")
                        {
                            if (HarvestedAtFormatTwo.Contains(fixture))
                            {
                                // A fixture harvested on a format-2 build: the same byte check
                                // at its own format (a new recording is not relabelled either).
                                harvestedTwo++;
                                if (CheckRecordingKeepsItsLayout(fixture, recNode, 2, problems, notCurrentReasons))
                                    harvestedTwoKept++;
                                continue;
                            }
                            // A recording a format-2 build made (the v3 format golden's new tree):
                            // not an old recording, so not this cell's subject.
                            newLayout++;
                            continue;
                        }
                        if (stored != "1")
                        {
                            problems.Add(fixture + "/" + recNode.GetValue("recordingId")
                                + ": committed fixture recording at format " + (stored ?? "<none>"));
                            continue;
                        }
                        recordings++;
                        if (CheckRecordingKeepsItsLayout(fixture, recNode, 1, problems, notCurrentReasons))
                            kept++;
                    }
                }
                RecordingPaths.SaveRootOverrideForTesting = null;
            }

            Assert.True(fixtures >= 50, "the sweep must cover the fixture inventory (covered " + fixtures + ")");
            Assert.True(problems.Count == 0, problems.Count + " problem(s):\n" + string.Join("\n", problems.Take(40)));
            Assert.True(newLayout <= 2, newLayout + " committed fixture recordings are at format 2; only the v3 "
                + "format golden's new tree may be (a harvested fixture at format 2 would need its own cell)");
            // Most fixture recordings must reach the byte check, or the cell proves little.
            Assert.True(kept * 2 > recordings,
                "only " + kept + " of " + recordings + " fixture recordings reached the byte check; not current: "
                + string.Join(", ", notCurrentReasons.Select(kv => kv.Key + "=" + kv.Value)));
            // Each fixture harvested at format 2 must reach the byte check for most of its rows.
            Assert.True(harvestedTwo == 0 || harvestedTwoKept * 2 > harvestedTwo,
                "only " + harvestedTwoKept + " of " + harvestedTwo + " format-2 harvested fixture recordings "
                + "reached the byte check");
        }

        // Committed fixtures harvested on a build whose current recording format is 2: their
        // recordings are new-layout rows, checked at format 2 by the same byte check.
        private static readonly HashSet<string> HarvestedAtFormatTwo = new HashSet<string>(StringComparer.Ordinal)
        {
            "bdock-redock-transfer-recorded",
            "bdock-relative-recorded",
            "duna-direct-landing-recorded",
            "duna3-landing-stock",
            "eve3-landing-stock",
            "fw24",
            "fw24-switch-link-105",
            "moho2-landing-stock",
            "station-phasing-recorded",
        };

        // One committed recording: loads at its stored format, hydrates at it, the save gate
        // keeps its .prec bytes and the metadata it writes back carries the same format.
        // Returns true when it reached the byte check.
        private static bool CheckRecordingKeepsItsLayout(string fixture, ConfigNode recNode, int format,
            List<string> problems, Dictionary<string, int> notCurrentReasons)
        {
            var rec = new Recording();
            RecordingTree.LoadRecordingFrom(recNode, rec);
            if (rec.RecordingFormatVersion != format)
            {
                problems.Add(fixture + "/" + rec.RecordingId + ": loaded at format "
                    + rec.RecordingFormatVersion);
                return false;
            }

            string prec = RecordingPaths.ResolveSaveScopedPath(
                RecordingPaths.BuildTrajectoryRelativePath(rec.RecordingId));
            if (!File.Exists(prec))
                return false;
            byte[] before = File.ReadAllBytes(prec);
            if (!RecordingSidecarStore.LoadRecordingFiles(rec) || rec.SidecarLoadFailed)
                return false; // a stale or snapshot-less fixture member; not a layout question
            if (rec.RecordingFormatVersion != format)
            {
                problems.Add(fixture + "/" + rec.RecordingId + ": hydrated at format "
                    + rec.RecordingFormatVersion);
                return false;
            }

            if (!RecordingSidecarStore.AreRecordingFilesCurrentForSave(rec, out string reason))
            {
                // Not current for its own reason (a fixture written by an older
                // writer): the layout must never be that reason.
                if (reason == "trajectory-layout-mismatch" || reason == "trajectory-schema-mismatch")
                    problems.Add(fixture + "/" + rec.RecordingId + ": not current, reason=" + reason);
                notCurrentReasons.TryGetValue(reason ?? "<none>", out int n);
                notCurrentReasons[reason ?? "<none>"] = n + 1;
                return false;
            }
            Assert.True(ParsekScenario.EnsureRecordingFilesCurrentForSave(rec, ParsekScenario.CommittedTreeKind),
                fixture + "/" + rec.RecordingId);
            if (!before.SequenceEqual(File.ReadAllBytes(prec)))
                problems.Add(fixture + "/" + rec.RecordingId + ": .prec bytes changed by the save gate");
            var saved = new ConfigNode("RECORDING");
            RecordingTree.SaveRecordingInto(saved, rec);
            if (saved.GetValue("recordingFormatVersion") != format.ToString(System.Globalization.CultureInfo.InvariantCulture))
                problems.Add(fixture + "/" + rec.RecordingId + ": metadata written at format "
                    + saved.GetValue("recordingFormatVersion"));
            if (rec.RecordingFormatVersion != format)
                problems.Add(fixture + "/" + rec.RecordingId + ": relabelled to "
                    + rec.RecordingFormatVersion + " by the save");
            return true;
        }
    }
}
