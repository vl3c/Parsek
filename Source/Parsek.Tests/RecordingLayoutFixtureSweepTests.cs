using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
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
            foreach (string dir in tempDirs) DeleteScratch(dir);
        }

        private static void DeleteScratch(string dir)
        {
            try { Directory.Delete(dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }

        /// <summary>Everything one recording's check reads: its save node, and its .prec and
        /// snapshot bytes (a missing file reads as such).</summary>
        private static string CheckInputKey(ConfigNode recNode, string saveDir, int format)
        {
            string stem = Path.Combine(saveDir, "Parsek", "Recordings", recNode.GetValue("recordingId") ?? "");
            using (var all = new MemoryStream())
            {
                var text = new StringBuilder().Append(format).Append('\n');
                SplitRuleFrozenProofTests.AppendNodeText(text, recNode, "");
                byte[] node = Encoding.UTF8.GetBytes(text.ToString());
                all.Write(node, 0, node.Length);
                foreach (string suffix in new[] { ".prec", "_vessel.craft", "_ghost.craft" })
                {
                    byte[] file = File.Exists(stem + suffix) ? File.ReadAllBytes(stem + suffix) : null;
                    byte[] head = Encoding.UTF8.GetBytes("\n" + suffix + (file == null ? " missing" : " " + file.Length) + "\n");
                    all.Write(head, 0, head.Length);
                    if (file != null) all.Write(file, 0, file.Length);
                }
                return FixtureCorpus.Hash(all.ToArray());
            }
        }

        private string NewScratch()
        {
            string scratch = Path.Combine(Path.GetTempPath(), "parsek-layout-sweep-" + Guid.NewGuid().ToString("N"));
            tempDirs.Add(scratch);
            Directory.CreateDirectory(Path.Combine(scratch, "Parsek", "Recordings"));
            return scratch;
        }

        /// <summary>Copies every file of one recording (its id, then "." or "_") into the scratch
        /// save, so the check and the save gate never touch the committed fixture.</summary>
        private static void StageRecording(string saveDir, string scratch, string recordingId)
        {
            string from = Path.Combine(saveDir, "Parsek", "Recordings");
            string to = Path.Combine(scratch, "Parsek", "Recordings");
            if (string.IsNullOrEmpty(recordingId) || !Directory.Exists(from)) return;
            foreach (string file in Directory.GetFiles(from, recordingId + "*"))
                File.Copy(file, Path.Combine(to, Path.GetFileName(file)), overwrite: true);
        }

        // catches: the bump making a 1.0 recording unloadable (no registered step), the load or
        // the metadata save relabelling it to 2, or the save gate rewriting (re-encoding) a file
        // whose only difference from a new recording is its layout.
        // In three parts of the fixture list: one pass took 10 to 14 s, most of it stock's parse of the
        // snapshots production loads.
        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        [InlineData(2)]
        public void EveryCommittedFixtureRecording_LoadsAtOne_StaysOne_AndTheSaveGateKeepsItsBytes(int part)
        {
            Assert.Equal(2, RecordingStore.CurrentRecordingFormatVersion);
            int fixtures = 0, recordings = 0, kept = 0, newLayout = 0, harvestedTwo = 0, harvestedTwoKept = 0;
            var problems = new List<string>();
            var notCurrentReasons = new Dictionary<string, int>(StringComparer.Ordinal);
            // Many fixtures are later states or career copies of another one and carry the same
            // recording, node and files byte for byte: a repeat answers what the first one did, so
            // it is counted and not hydrated again. A recording with a problem is never remembered.
            var checkedBefore = new Dictionary<string, (bool Kept, string Reason)>(StringComparer.Ordinal);
            bool Check(string saveDir, string scratch, ConfigNode recNode, int format)
            {
                string key = CheckInputKey(recNode, saveDir, format);
                if (!checkedBefore.TryGetValue(key, out (bool Kept, string Reason) answer))
                {
                    int before = problems.Count;
                    StageRecording(saveDir, scratch, recNode.GetValue("recordingId"));
                    answer.Kept = CheckRecordingKeepsItsLayout(Path.GetFileName(saveDir), recNode, format, problems, out answer.Reason);
                    if (problems.Count == before) checkedBefore[key] = answer;
                }
                if (answer.Reason != null)
                {
                    notCurrentReasons.TryGetValue(answer.Reason, out int n);
                    notCurrentReasons[answer.Reason] = n + 1;
                }
                return answer.Kept;
            }
            string[] all = OptimizerRepeatPassSweepTests.FixtureSaveDirs().ToArray();
            int from = all.Length * part / 3, to = all.Length * (part + 1) / 3;
            foreach (string saveDir in all.Skip(from).Take(to - from))
            {
                ConfigNode scenario = FixtureCorpus.ScenarioNode(saveDir);
                if (scenario == null)
                    continue;
                ConfigNode[] treeNodes = scenario.GetNodes("RECORDING_TREE");
                if (treeNodes.Length == 0)
                    continue;
                fixtures++;
                string fixture = Path.GetFileName(saveDir);
                string scratch = NewScratch();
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
                                if (Check(saveDir, scratch, recNode, 2))
                                    harvestedTwoKept++;
                                continue;
                            }
                            // A recording a format-2 build made (the v3 format golden's new tree,
                            // and the race flights of v5):
                            // not an old recording, so not this cell's subject.
                            if (fixture != "v3" && fixture != "v5") newLayout++;
                            continue;
                        }
                        if (stored != "1")
                        {
                            problems.Add(fixture + "/" + recNode.GetValue("recordingId")
                                + ": committed fixture recording at format " + (stored ?? "<none>"));
                            continue;
                        }
                        recordings++;
                        if (Check(saveDir, scratch, recNode, 1))
                            kept++;
                    }
                }
                RecordingPaths.SaveRootOverrideForTesting = null;
                // The staged copies of every fixture together are over 100 MB.
                DeleteScratch(scratch);
            }

            Assert.True(fixtures >= 17, "each part must cover its part of the fixture inventory (covered " + fixtures + ")");
            Assert.True(problems.Count == 0, problems.Count + " problem(s):\n" + string.Join("\n", problems.Take(40)));
            Assert.True(newLayout == 0, newLayout + " committed fixture recordings are at format 2; only those "
                + "of the v3 and v5 format goldens may be (a harvested fixture at format 2 would need its own cell)");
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
            "bdock-origin-redock-recorded",
            "bdock-redock-transfer-recorded",
            "bdock-relative-recorded",
            "bdock-station-flown-recorded",
            "dkn-dock-rewound",
            "duna-aerocapture-recorded",
            "duna-direct-landing-recorded",
            "duna-long-park-landing-recorded",
            "duna-station-ike-recorded", // the hop to Ike; the rest is a 1.0 flight's
            "duna-station-landing-recorded", // the lap and the landing; the rest is a 1.0 flight's
            "duna-two-stations-recorded", // four of its seventeen; the other thirteen are a 1.0 flight's
            "duna3-landing-stock",
            "eve3-landing-stock",
            "fw24",
            "fw24-switch-link-105",
            "ike-station-recorded", // the hop to Ike and the dock there
            "ike-first-station", // the hop to Ike again
            "miner-launch-lost-record",
            "miner-launch-recorded",
            "minmus-dock-ship-recorded",
            "minmus-duna-recorded",
            "minmus-first-station",
            "minmus-station-recorded",
            "minmus-ground-duna-recorded",
            "minmus-kpark-duna-recorded",
            "moho2-landing-stock",
            "mun-duna-recorded",
            "rover-two-flights-unmarked",
            "station-direct-recorded",
            "station-phasing-recorded",
            "station-stay-recorded",
            "sun-orbit-dres-recorded",
            "duna-slow-trip-recorded",
            "jool-fast-trip-recorded",
            "station-trio-recorded",
        };

        // One committed recording: loads at its stored format, hydrates at it, the save gate
        // keeps its .prec bytes and the metadata it writes back carries the same format.
        // Returns true when it reached the byte check; notCurrentReason is set when the save gate
        // found the files not current.
        private static bool CheckRecordingKeepsItsLayout(string fixture, ConfigNode recNode, int format,
            List<string> problems, out string notCurrentReason)
        {
            notCurrentReason = null;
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
                notCurrentReason = reason ?? "<none>";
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
