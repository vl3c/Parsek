using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// design-load-restores-the-save.md 4.5: the reference scanner over a save file and the
    /// collector's decision table, fail-closed rule, referrer cache and load-time skips.
    /// </summary>
    [Collection("Sequential")]
    public class ParsekFileCollectorTests : IDisposable
    {
        private const string HashA1 = "0123456789abcdef";
        private const string HashA2 = "fedcba9876543210";
        private const string HashB = "00112233aabbccdd";
        private const string HashM = "1111222233334444";

        private readonly List<string> logLines = new List<string>();
        private readonly List<string> cleanupRoots = new List<string>();

        public ParsekFileCollectorTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = false;
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            RecordingStore.SuppressLogging = true;
            RecordingStore.ResetForTesting();
            ParsekFileCollector.ResetForTesting();
            ParsekScenario.ResetInstanceForTesting();
            ParsekScenario.pendingActiveTreeResumeRewindSave = null;
            RewindContext.ResetForTesting();
        }

        public void Dispose()
        {
            ParsekFileCollector.ResetForTesting();
            ParsekScenario.ResetInstanceForTesting();
            ParsekScenario.pendingActiveTreeResumeRewindSave = null;
            RecordingStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            foreach (string root in cleanupRoots)
            {
                try { if (Directory.Exists(root)) Directory.Delete(root, true); }
                catch { }
            }
        }

        // ------------------------------------------------------------- scanner

        private static SaveReferences Scan(string text)
        {
            Assert.True(SaveReferenceScanner.TryScan(new StringReader(text), out var refs, out string failure),
                "scan failed: " + failure);
            return refs;
        }

        private static string ParsekScenarioText(string body)
        {
            return "GAME\n{\n\tversion = 1.12.5\n\tSCENARIO\n\t{\n\t\tname = ParsekScenario\n\t\tscene = 5, 7, 8\n"
                + body + "\n\t}\n}\n";
        }

        [Fact]
        public void Scanner_CollectsNestedRecordingsPointsAndRewindSaves()
        {
            string text = ParsekScenarioText(@"
        RECORDING_TREE
        {
            id = tree-1
            resumeRewindSave = parsek_rw_resume
            RECORDING
            {
                recordingId = rec-a
                precHash = " + HashA1 + @"
                vesselHash = " + HashB + @"
                rewindSave = parsek_rw_aaa
                BRANCH
                {
                    recordingId = not-a-recording-node
                }
            }
            RECORDING
            {
                recordingId = rec-b // trailing comment
            }
        }
        REWIND_POINTS
        {
            POINT
            {
                rewindPointId = rp-1
                quicksaveFilename = rp-1.sfs
                CHILD_SLOT
                {
                    originChildRecordingId = rec-a
                }
            }
        }");

            var refs = Scan(text);

            Assert.Equal(new[] { "rec-a", "rec-b" }, refs.RecordingIds.OrderBy(x => x).ToArray());
            Assert.True(refs.NamesVersion("rec-a", HashA1));
            Assert.True(refs.NamesVersion("rec-a", HashB));
            Assert.False(refs.NamesVersion("rec-b", HashA1));
            Assert.Equal(new[] { "rp-1" }, refs.RewindPointIds.ToArray());
            Assert.Contains("parsek_rw_aaa", refs.RewindSaveNames);
            Assert.Contains("parsek_rw_resume", refs.RewindSaveNames);
            Assert.DoesNotContain("not-a-recording-node", refs.RecordingIds);
        }

        [Fact]
        public void Scanner_IgnoresRecordingsOutsideTheParsekScenario()
        {
            string text = "GAME\n{\n\tSCENARIO\n\t{\n\t\tname = SomeOtherMod\n\t\tRECORDING\n\t\t{\n"
                + "\t\t\trecordingId = foreign\n\t\t\trewindSave = parsek_rw_foreign\n\t\t}\n\t}\n"
                + "\tFLIGHTSTATE\n\t{\n\t\tRECORDING\n\t\t{\n\t\t\trecordingId = flightstate\n\t\t}\n\t}\n"
                + "\tSCENARIO\n\t{\n\t\tname = ParsekScenario\n\t\tRECORDING\n\t\t{\n"
                + "\t\t\trecordingId = mine\n\t\t}\n\t}\n}\n";

            var refs = Scan(text);

            Assert.Equal(new[] { "mine" }, refs.RecordingIds.ToArray());
            Assert.Empty(refs.RewindSaveNames);
        }

        [Fact]
        public void Scanner_ParsekNameAfterChildren_StillCounts()
        {
            // The scenario's name line can follow its child nodes; the buffer is judged at close.
            string text = "GAME\n{\n\tSCENARIO\n\t{\n\t\tRECORDING\n\t\t{\n\t\t\trecordingId = late\n\t\t}\n"
                + "\t\tname = ParsekScenario\n\t}\n}\n";
            Assert.Equal(new[] { "late" }, Scan(text).RecordingIds.ToArray());
        }

        [Fact]
        public void Scanner_TruncatedFile_Fails()
        {
            string text = ParsekScenarioText("\t\tRECORDING\n\t\t{\n\t\t\trecordingId = rec-a\n\t\t}");
            string truncated = text.Substring(0, text.IndexOf("recordingId", StringComparison.Ordinal));
            Assert.False(SaveReferenceScanner.TryScan(new StringReader(truncated), out _, out string failure));
            Assert.StartsWith("truncated", failure);
        }

        [Fact]
        public void Scanner_UnbalancedClose_Fails()
        {
            Assert.False(SaveReferenceScanner.TryScan(new StringReader("GAME\n{\n}\n}\n"), out _, out string failure));
            Assert.StartsWith("unbalanced-close", failure);
        }

        [Fact]
        public void Scanner_EmptyFile_Fails()
        {
            Assert.False(SaveReferenceScanner.TryScan(new StringReader(""), out _, out string failure));
            Assert.Equal("no-nodes", failure);
        }

        [Fact]
        public void Scanner_SaveWithoutParsekNode_NamesNothing()
        {
            var refs = Scan("GAME\n{\n\tSCENARIO\n\t{\n\t\tname = ResearchAndDevelopment\n\t}\n}\n");
            Assert.Empty(refs.RecordingIds);
            Assert.Empty(refs.RewindPointIds);
            Assert.Empty(refs.RewindSaveNames);
        }

        [Fact]
        public void Scanner_ReadsWhatConfigNodeSaveWrites()
        {
            // KSP's own writer is the format the scanner must follow.
            var root = new ConfigNode();
            var game = root.AddNode("GAME");
            var scenario = game.AddNode("SCENARIO");
            scenario.AddValue("name", "ParsekScenario");
            var tree = scenario.AddNode("RECORDING_TREE");
            tree.AddValue("resumeRewindSave", "parsek_rw_written");
            var rec = tree.AddNode("RECORDING");
            rec.AddValue("recordingId", "rec-written");
            rec.AddValue("precHash", HashA1);
            var point = scenario.AddNode("REWIND_POINTS").AddNode("POINT");
            point.AddValue("rewindPointId", "rp-written");

            string dir = NewSaveDir("writer");
            string path = Path.Combine(dir, "persistent.sfs");
            root.Save(path);

            SaveReferences refs;
            using (var reader = new StreamReader(path))
                Assert.True(SaveReferenceScanner.TryScan(reader, out refs, out _));
            Assert.Contains("rec-written", refs.RecordingIds);
            Assert.True(refs.NamesVersion("rec-written", HashA1));
            Assert.Contains("rp-written", refs.RewindPointIds);
            Assert.Contains("parsek_rw_written", refs.RewindSaveNames);
        }

        // ------------------------------------------------------------- collector

        private string NewSaveDir(string label)
        {
            string dir = Path.Combine(Path.GetTempPath(), "parsek-collector-" + label + "-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            cleanupRoots.Add(dir);
            ParsekFileCollector.SaveDirectoryOverrideForTesting = dir;
            return dir;
        }

        private static string Write(string dir, string relative, string content = "x")
        {
            string path = Path.Combine(dir, relative.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, content);
            return path;
        }

        private static string RecordingNode(string id, string precHash = null, string vesselHash = null, string rewindSave = null)
        {
            string body = "\t\tRECORDING\n\t\t{\n\t\t\trecordingId = " + id + "\n";
            if (precHash != null) body += "\t\t\tprecHash = " + precHash + "\n";
            if (vesselHash != null) body += "\t\t\tvesselHash = " + vesselHash + "\n";
            if (rewindSave != null) body += "\t\t\trewindSave = " + rewindSave + "\n";
            return body + "\t\t}\n";
        }

        private static string PointsNode(params string[] rpIds)
        {
            string body = "\t\tREWIND_POINTS\n\t\t{\n";
            foreach (string rp in rpIds)
                body += "\t\t\tPOINT\n\t\t\t{\n\t\t\t\trewindPointId = " + rp + "\n\t\t\t}\n";
            return body + "\t\t}\n";
        }

        private static string VersionName(string id, string hash, SidecarKind kind)
        {
            return "Parsek/Recordings/_versions/" + SidecarVersions.VersionFileName(id, hash, kind);
        }

        private void AddMemoryRecording(string id, string precHash = null)
        {
            RecordingStore.AddRecordingWithTreeForTesting(new Recording
            {
                RecordingId = id,
                VesselName = id,
                PrecHash = precHash,
            });
        }

        [Fact]
        public void Collect_DecisionTable()
        {
            string dir = NewSaveDir("table");
            ParsekFileCollector.UtcNowForTesting = () => new DateTime(2026, 10, 23, 15, 0, 0, DateTimeKind.Utc);
            Write(dir, "persistent.sfs", ParsekScenarioText(
                RecordingNode("rec-a", precHash: HashA1, rewindSave: "parsek_rw_aaa") + PointsNode("rp-1")));
            AddMemoryRecording("rec-m", HashM);
            var scenario = new ParsekScenario
            {
                RewindPoints = new List<RewindPoint> { new RewindPoint { RewindPointId = "rp-3" } },
            };
            ParsekScenario.SetInstanceForTesting(scenario);
            ParsekScenario.pendingActiveTreeResumeRewindSave = "parsek_rw_ccc";

            string headA = Write(dir, "Parsek/Recordings/rec-a.prec");
            string headM = Write(dir, "Parsek/Recordings/rec-m.prec");
            string headOrphan = Write(dir, "Parsek/Recordings/rec-orphan_vessel.craft", "orphan");
            string transient = Write(dir, "Parsek/Recordings/rec-a.prec.tmp");
            string versionA1 = Write(dir, VersionName("rec-a", HashA1, SidecarKind.Prec));
            string versionA2 = Write(dir, VersionName("rec-a", HashA2, SidecarKind.Prec), "stale");
            string versionM = Write(dir, VersionName("rec-m", HashM, SidecarKind.Prec));
            string versionB = Write(dir, VersionName("rec-b", HashB, SidecarKind.Vessel));
            string unknownInVersions = Write(dir, "Parsek/Recordings/_versions/readme.txt");
            string rp1 = Write(dir, "Parsek/RewindPoints/rp-1.sfs");
            string rp2 = Write(dir, "Parsek/RewindPoints/rp-2.sfs");
            string rp3 = Write(dir, "Parsek/RewindPoints/rp-3.sfs");
            string rwA = Write(dir, "Parsek/Saves/parsek_rw_aaa.sfs");
            string rwB = Write(dir, "Parsek/Saves/parsek_rw_bbb.sfs");
            string rwC = Write(dir, "Parsek/Saves/parsek_rw_ccc.sfs");
            string careerStart = Write(dir, "Parsek/Saves/parsek_career_start.sfs");
            string unknownSave = Write(dir, "Parsek/Saves/someone_elses.sfs");

            var result = ParsekFileCollector.Run("test", scenario);

            Assert.True(result.Ran);
            Assert.True(File.Exists(headA), "expected kept: " + headA);
            Assert.True(File.Exists(headM), "expected kept: " + headM);
            Assert.False(File.Exists(headOrphan), "expected collected: " + headOrphan);
            Assert.Equal("orphan", File.ReadAllText(Path.Combine(dir, "Parsek", "Recordings",
                RecordingFileJanitor.OrphanQuarantineDirName, "2026-10-23", "rec-orphan_vessel.craft")));
            Assert.False(File.Exists(transient), "expected collected: " + transient);
            Assert.True(File.Exists(versionA1), "expected kept: " + versionA1);
            Assert.False(File.Exists(versionA2), "expected collected: " + versionA2);
            Assert.Equal("stale", File.ReadAllText(Path.Combine(dir, VersionQuarantined("2026-10-23",
                SidecarVersions.VersionFileName("rec-a", HashA2, SidecarKind.Prec)))));
            Assert.True(File.Exists(versionM), "expected kept: " + versionM);
            Assert.False(File.Exists(versionB), "expected collected: " + versionB);
            Assert.True(File.Exists(unknownInVersions), "expected kept: " + unknownInVersions);
            Assert.True(File.Exists(rp1), "expected kept: " + rp1);
            Assert.False(File.Exists(rp2), "expected collected: " + rp2);
            Assert.True(File.Exists(rp3), "expected kept: " + rp3);
            Assert.True(File.Exists(rwA), "expected kept: " + rwA);
            Assert.False(File.Exists(rwB), "expected collected: " + rwB);
            Assert.True(File.Exists(rwC), "expected kept: " + rwC);
            Assert.True(File.Exists(careerStart), "expected kept: " + careerStart);
            Assert.True(File.Exists(unknownSave), "expected kept: " + unknownSave);

            Assert.Equal(0, result.VersionsDeleted);
            Assert.Equal(2, result.VersionsQuarantined);
            Assert.Equal(1, result.HeadsQuarantined);
            Assert.Equal(1, result.RewindPointFilesDeleted);
            Assert.Equal(1, result.RewindSavesDeleted);
            Assert.Contains(logLines, l => l.Contains("[FileCollector]") && l.Contains("Collection:")
                && l.Contains("referrers=1") && l.Contains("versionsQuarantined=2")
                && l.Contains("headsQuarantined=1") && l.Contains("rewindPointFilesDeleted=1")
                && l.Contains("rewindSavesDeleted=1") && l.Contains("reason=test"));
        }

        // ------------------------------------------------------------- quarantine

        private static readonly DateTime QuarantineNow = new DateTime(2026, 10, 23, 15, 0, 0, DateTimeKind.Utc);

        private static string Quarantined(string folder, string fileName)
        {
            return "Parsek/Recordings/" + RecordingFileJanitor.OrphanQuarantineDirName + "/"
                + (folder == null ? "" : folder + "/") + fileName;
        }

        [Fact]
        public void Quarantine_GracePeriod_PurgesOnlyExpiredUnnamedFiles()
        {
            // 2026-10-09 is exactly 14 days before "now": purged. 2026-10-10 is 13 days: kept.
            string dir = NewSaveDir("q-grace");
            ParsekFileCollector.UtcNowForTesting = () => QuarantineNow;
            Write(dir, "persistent.sfs", ParsekScenarioText(RecordingNode("rec-live")));
            Write(dir, "Parsek/Recordings/rec-live.prec");
            string expired = Write(dir, Quarantined("2026-10-09", "rec-old.prec"));
            string expiredVessel = Write(dir, Quarantined("2026-10-09", "rec-old_vessel.craft"));
            string waiting = Write(dir, Quarantined("2026-10-10", "rec-young.prec"));
            string notOurs = Write(dir, Quarantined("not-a-date", "rec-x.prec"));
            string unrecognized = Write(dir, Quarantined("2026-01-01", "readme.txt"));

            var result = ParsekFileCollector.Run("test", null);

            Assert.True(result.Ran);
            Assert.False(File.Exists(expired), "expected purged: " + expired);
            Assert.False(File.Exists(expiredVessel), "expected purged: " + expiredVessel);
            Assert.False(Directory.Exists(Path.GetDirectoryName(expired)), "expected empty dated folder removed");
            Assert.True(File.Exists(waiting), "expected kept (in grace): " + waiting);
            Assert.True(File.Exists(notOurs), "expected untouched (undated folder): " + notOurs);
            Assert.True(File.Exists(unrecognized), "expected untouched (not a recording file): " + unrecognized);
            Assert.Equal(2, result.QuarantinePurged);
            Assert.Equal(0, result.QuarantineRestored);
            Assert.Contains(logLines, l => l.Contains("[FileCollector]") && l.Contains("Collection:")
                && l.Contains("quarantinePurged=2") && l.Contains("quarantineRestored=0"));
            Assert.Contains(logLines, l => l.Contains("[FileCollector]")
                && l.Contains("Quarantined recording file purged: rec-old.prec") && l.Contains("graceDays=14"));
        }

        [Fact]
        public void Quarantine_ExpiredButNamedAgain_IsRestoredNeverPurged()
        {
            // A save copied back into the folder names a recording quarantined long ago.
            string dir = NewSaveDir("q-named");
            ParsekFileCollector.UtcNowForTesting = () => QuarantineNow;
            Write(dir, "persistent.sfs", ParsekScenarioText(RecordingNode("rec-back") + RecordingNode("rec-both")));
            string old = Write(dir, Quarantined("2026-01-01", "rec-back.prec"), "back");
            string oldVessel = Write(dir, Quarantined("2026-01-01", "rec-back_vessel.craft.dup0123abcd"), "back-v");
            string head = Write(dir, "Parsek/Recordings/rec-both.prec", "current");
            string staleCopy = Write(dir, Quarantined("2026-01-01", "rec-both.prec"), "stale");

            var result = ParsekFileCollector.Run("test", null);

            Assert.False(File.Exists(old));
            Assert.False(File.Exists(oldVessel));
            Assert.Equal("back", File.ReadAllText(Path.Combine(dir, "Parsek", "Recordings", "rec-back.prec")));
            Assert.Equal("back-v", File.ReadAllText(Path.Combine(dir, "Parsek", "Recordings", "rec-back_vessel.craft")));
            Assert.Equal("current", File.ReadAllText(head));
            Assert.True(File.Exists(staleCopy), "a named copy is never purged, and never replaces a head");
            Assert.Equal(2, result.QuarantineRestored);
            Assert.Equal(0, result.QuarantinePurged);
            Assert.Contains(logLines, l => l.Contains("[FileCollector]")
                && l.Contains("Restored quarantined recording file: rec-back.prec")
                && l.Contains("reason=named-by-save-or-memory"));
        }

        [Fact]
        public void Quarantine_MemoryNamesIt_IsRestored()
        {
            string dir = NewSaveDir("q-memory");
            ParsekFileCollector.UtcNowForTesting = () => QuarantineNow;
            Write(dir, "persistent.sfs", ParsekScenarioText(RecordingNode("rec-a")));
            AddMemoryRecording("rec-m");
            Write(dir, Quarantined("2026-10-20", "rec-m.prec"), "m");

            var result = ParsekFileCollector.Run("test", null);

            Assert.Equal(1, result.QuarantineRestored);
            Assert.Equal("m", File.ReadAllText(Path.Combine(dir, "Parsek", "Recordings", "rec-m.prec")));
        }

        [Fact]
        public void Quarantine_UndatedFlatFile_IsFiledIntoTodaysFolder_StartingItsGrace()
        {
            // Files quarantined before the folders were dated start their 14 days now.
            string dir = NewSaveDir("q-flat");
            ParsekFileCollector.UtcNowForTesting = () => QuarantineNow;
            Write(dir, "persistent.sfs", ParsekScenarioText(RecordingNode("rec-a")));
            string flat = Write(dir, Quarantined(null, "rec-flat.prec"), "flat");

            var first = ParsekFileCollector.Run("test", null);

            string dated = Path.Combine(dir, "Parsek", "Recordings", RecordingFileJanitor.OrphanQuarantineDirName,
                "2026-10-23", "rec-flat.prec");
            Assert.False(File.Exists(flat));
            Assert.Equal("flat", File.ReadAllText(dated));
            Assert.Equal(1, first.QuarantineDated);
            Assert.Equal(0, first.QuarantinePurged);

            ParsekFileCollector.UtcNowForTesting = () => QuarantineNow.AddDays(13);
            var second = ParsekFileCollector.Run("test", null);
            Assert.True(File.Exists(dated), "13 days later: still in grace");
            Assert.Equal(0, second.QuarantinePurged);

            ParsekFileCollector.UtcNowForTesting = () => QuarantineNow.AddDays(14);
            var third = ParsekFileCollector.Run("test", null);
            Assert.False(File.Exists(dated), "14 days later: purged");
            Assert.Equal(1, third.QuarantinePurged);
        }

        [Fact]
        public void Quarantine_NewOrphan_GoesToTodaysFolder_AndWaitsOutTheGrace()
        {
            // V's case: a flight recorded after the save, the save loaded, no later save kept.
            string dir = NewSaveDir("q-new");
            ParsekFileCollector.UtcNowForTesting = () => QuarantineNow;
            Write(dir, "persistent.sfs", ParsekScenarioText(RecordingNode("rec-a")));
            Write(dir, "Parsek/Recordings/rec-a.prec");
            Write(dir, "Parsek/Recordings/rec-future.prec", "future");

            var first = ParsekFileCollector.Run("test", null);
            string dated = Path.Combine(dir, "Parsek", "Recordings", RecordingFileJanitor.OrphanQuarantineDirName,
                "2026-10-23", "rec-future.prec");
            Assert.Equal(1, first.HeadsQuarantined);
            Assert.Equal("future", File.ReadAllText(dated));
            Assert.Equal(0, first.QuarantinePurged);

            ParsekFileCollector.UtcNowForTesting = () => QuarantineNow.AddDays(20);
            var later = ParsekFileCollector.Run("test", null);
            Assert.False(File.Exists(dated));
            Assert.Equal(1, later.QuarantinePurged);
        }

        [Fact]
        public void Quarantine_UnnamedReadableMirror_IsDeletedAtOnce_TheRealSidecarsWaitOutTheGrace()
        {
            // Owner ruling 2026-12-01: a replaced debug text copy goes at once; the real
            // recording files keep their 14-day hold. A live mirror beside a named head stays.
            string dir = NewSaveDir("q-mirror");
            ParsekFileCollector.UtcNowForTesting = () => QuarantineNow;
            Write(dir, "persistent.sfs", ParsekScenarioText(RecordingNode("rec-live")));
            string liveHead = Write(dir, "Parsek/Recordings/rec-live.prec", "live");
            string liveMirrors0 = Write(dir, "Parsek/Recordings/rec-live.prec.txt", "live-text");
            string liveMirrors1 = Write(dir, "Parsek/Recordings/rec-live_vessel.craft.txt", "live-text");
            string liveMirrors2 = Write(dir, "Parsek/Recordings/rec-live_ghost.craft.txt", "live-text");
            string[] realNames = { "rec-gone.prec", "rec-gone_vessel.craft", "rec-gone_ghost.craft", "rec-gone.pann" };
            string[] mirrorNames = { "rec-gone.prec.txt", "rec-gone_vessel.craft.txt", "rec-gone_ghost.craft.txt" };
            foreach (string name in realNames)
                Write(dir, "Parsek/Recordings/" + name, "real");
            foreach (string name in mirrorNames)
                Write(dir, "Parsek/Recordings/" + name, "mirror-text");

            var result = ParsekFileCollector.Run("test", null);

            Assert.True(result.Ran);
            string today = Path.Combine(dir, "Parsek", "Recordings", RecordingFileJanitor.OrphanQuarantineDirName, "2026-10-23");
            foreach (string name in realNames)
                Assert.Equal("real", File.ReadAllText(Path.Combine(today, name)));
            foreach (string name in mirrorNames)
            {
                Assert.False(File.Exists(Path.Combine(dir, "Parsek", "Recordings", name)), "expected deleted: " + name);
                Assert.False(File.Exists(Path.Combine(today, name)), "a mirror is never quarantined: " + name);
            }
            Assert.Equal(realNames.Length, Directory.GetFiles(today).Length);
            Assert.Equal("live", File.ReadAllText(liveHead));
            Assert.Equal("live-text", File.ReadAllText(liveMirrors0));
            Assert.Equal("live-text", File.ReadAllText(liveMirrors1));
            Assert.Equal("live-text", File.ReadAllText(liveMirrors2));
            Assert.Equal(4, result.HeadsQuarantined);
            Assert.Equal(3, result.MirrorsDeleted);
            Assert.Equal(3L * "mirror-text".Length, result.MirrorBytesFreed);
            Assert.Contains(logLines, l => l.Contains("[FileCollector]") && l.Contains("Collection:")
                && l.Contains("headsQuarantined=4") && l.Contains("mirrorsDeleted=3")
                && l.Contains("mirrorBytes=" + (3 * "mirror-text".Length)));
            Assert.Contains(logLines, l => l.Contains("[FileCollector]")
                && l.Contains("deleted 3 unnamed readable mirror(s)"));
            Assert.DoesNotContain(logLines, l => l.Contains("Quarantined orphan recording file: rec-gone") && l.Contains(".txt"));
        }

        [Fact]
        public void Quarantine_MirrorAlreadyWaiting_IsDeletedOnTheNextPass_ARealFileOfTheSameAgeStays()
        {
            // Mirrors quarantined before the 2026-12-01 ruling: dated, flat, with a collision
            // suffix, or a named copy whose head mirror exists. None waits out the grace.
            string dir = NewSaveDir("q-mirror-old");
            ParsekFileCollector.UtcNowForTesting = () => QuarantineNow;
            Write(dir, "persistent.sfs", ParsekScenarioText(RecordingNode("rec-live")));
            Write(dir, "Parsek/Recordings/rec-live.prec", "live");
            string liveMirror = Write(dir, "Parsek/Recordings/rec-live.prec.txt", "live-text");
            string namedCopy = Write(dir, Quarantined("2026-10-20", "rec-live.prec.txt"), "old-text");
            string realWaiting = Write(dir, Quarantined("2026-10-20", "rec-old.prec"), "real");
            string mirrorWaiting = Write(dir, Quarantined("2026-10-20", "rec-old.prec.txt"), "text");
            string mirrorDup = Write(dir, Quarantined("2026-10-20", "rec-old_vessel.craft.txt.dup0123abcd"), "text");
            string mirrorFlat = Write(dir, Quarantined(null, "rec-flat_ghost.craft.txt"), "text");
            string realFlat = Write(dir, Quarantined(null, "rec-flat_ghost.craft"), "real");
            string lookalike = Write(dir, Quarantined("2026-10-20", "rec-odd.PREC.TXT"), "odd");

            var result = ParsekFileCollector.Run("test", null);

            Assert.True(result.Ran);
            Assert.False(File.Exists(namedCopy), "a quarantined copy of a live mirror goes");
            Assert.Equal("live-text", File.ReadAllText(liveMirror));
            Assert.False(File.Exists(mirrorWaiting));
            Assert.False(File.Exists(mirrorDup));
            Assert.False(File.Exists(mirrorFlat));
            Assert.False(File.Exists(Path.Combine(dir, Quarantined("2026-10-23", "rec-flat_ghost.craft.txt"))),
                "a flat mirror is deleted, not dated");
            Assert.Equal("real", File.ReadAllText(realWaiting));
            Assert.False(File.Exists(realFlat));
            Assert.Equal("real", File.ReadAllText(Path.Combine(dir, Quarantined("2026-10-23", "rec-flat_ghost.craft"))));
            Assert.Equal("odd", File.ReadAllText(lookalike));
            Assert.Equal(4, result.MirrorsDeleted);
            Assert.Equal(0, result.QuarantinePurged);
            Assert.Equal(1, result.QuarantineDated);
            Assert.Contains(logLines, l => l.Contains("[FileCollector]") && l.Contains("Quarantine judged:")
                && l.Contains("dated=1") && l.Contains("waiting=2") && l.Contains("mirrorsDeleted=4"));
        }

        [Theory]
        [InlineData("rec-a.prec.txt", true)]
        [InlineData("rec-a_vessel.craft.txt", true)]
        [InlineData("rec-a_ghost.craft.txt", true)]
        [InlineData(".prec.txt", false)]
        [InlineData("rec-a.prec", false)]
        [InlineData("rec-a_vessel.craft", false)]
        [InlineData("rec-a.pann", false)]
        [InlineData("rec-a.pann.txt", false)]
        [InlineData("rec-a.PREC.TXT", false)]
        [InlineData("rec-a.prec.txt.tmp", false)]
        [InlineData("rec-a.prec.txt.dup0123abcd", false)]
        [InlineData("readme.txt", false)]
        [InlineData("", false)]
        [InlineData(null, false)]
        public void IsReadableMirrorFileName_OnlyTheNamesTheMirrorWriterProduces(string fileName, bool expected)
        {
            Assert.Equal(expected, RecordingSidecarStore.IsReadableMirrorFileName(fileName));
            if (expected)
            {
                Assert.Equal(fileName, Path.GetFileName(RecordingSidecarStore.GetReadableMirrorPath(
                    Path.Combine("dir", fileName.Substring(0, fileName.Length - 4)))));
            }
        }

        [Fact]
        public void Quarantine_SeveralCopiesOfOneHead_TheCopyTheSaveNamesWins()
        {
            // The save names the OLDER copy's hash: it wins over the newer one.
            string dir = NewSaveDir("q-hash");
            ParsekFileCollector.UtcNowForTesting = () => QuarantineNow;
            string olderHash = SidecarContentHash.Compute(System.Text.Encoding.UTF8.GetBytes("older"));
            Write(dir, "persistent.sfs", ParsekScenarioText(RecordingNode("rec-h", precHash: olderHash)));
            string older = Write(dir, Quarantined("2026-09-01", "rec-h.prec"), "older");
            string newer = Write(dir, Quarantined("2026-10-20", "rec-h.prec"), "newer");

            var result = ParsekFileCollector.Run("test", null);

            Assert.Equal(1, result.QuarantineRestored);
            Assert.Equal("older", File.ReadAllText(Path.Combine(dir, "Parsek", "Recordings", "rec-h.prec")));
            Assert.False(File.Exists(older));
            Assert.True(File.Exists(newer), "the other copy stays, named, never purged");
            Assert.Equal(0, result.QuarantinePurged);
        }

        [Fact]
        public void Quarantine_SeveralCopiesNoHashMatch_TheNewestWins()
        {
            string dir = NewSaveDir("q-newest");
            ParsekFileCollector.UtcNowForTesting = () => QuarantineNow;
            Write(dir, "persistent.sfs", ParsekScenarioText(RecordingNode("rec-n")));
            Write(dir, Quarantined(null, "rec-n.prec"), "flat");
            Write(dir, Quarantined("2026-09-01", "rec-n.prec"), "older");
            Write(dir, Quarantined("2026-10-20", "rec-n.prec"), "newest");

            var result = ParsekFileCollector.Run("test", null);

            Assert.Equal(1, result.QuarantineRestored);
            Assert.Equal("newest", File.ReadAllText(Path.Combine(dir, "Parsek", "Recordings", "rec-n.prec")));
        }

        [Fact]
        public void Quarantine_ZeroKnownIds_OnlyQuarantinedFiles_TouchesNothing()
        {
            // No head on disk, no id named anywhere, only quarantined files: the guard still holds.
            string dir = NewSaveDir("q-zero-only");
            ParsekFileCollector.UtcNowForTesting = () => QuarantineNow;
            Write(dir, "persistent.sfs", ParsekScenarioText(""));
            string expired = Write(dir, Quarantined("2026-01-01", "rec-old.prec"));

            var result = ParsekFileCollector.Run("test", null);

            Assert.False(result.Ran);
            Assert.Equal("zero-known-ids", result.SkipReason);
            Assert.True(File.Exists(expired));
        }

        [Fact]
        public void Quarantine_ZeroKnownIds_TouchesNothingInQuarantine()
        {
            string dir = NewSaveDir("q-zero");
            ParsekFileCollector.UtcNowForTesting = () => QuarantineNow;
            Write(dir, "persistent.sfs", ParsekScenarioText(""));
            Write(dir, "Parsek/Recordings/rec-z.prec");
            string expired = Write(dir, Quarantined("2026-01-01", "rec-old.prec"));

            var result = ParsekFileCollector.Run("test", null);

            Assert.False(result.Ran);
            Assert.True(File.Exists(expired));
        }

        [Fact]
        public void RestoreQuarantinedNamedBy_LoadedSaveNamesIt_MovesItBackBeforeHydration()
        {
            string dir = NewSaveDir("q-load");
            string named = Write(dir, Quarantined("2026-01-01", "rec-back.prec"), "back");
            string namedFlat = Write(dir, Quarantined(null, "rec-back_vessel.craft"), "back-v");
            string other = Write(dir, Quarantined("2026-01-01", "rec-other.prec"));
            string head = Write(dir, "Parsek/Recordings/rec-kept.prec", "current");
            string namedHeadExists = Write(dir, Quarantined("2026-01-01", "rec-kept.prec"), "stale");

            var scenario = new ConfigNode("SCENARIO");
            scenario.AddValue("name", "ParsekScenario");
            var tree = scenario.AddNode("RECORDING_TREE");
            tree.AddNode("RECORDING").AddValue("recordingId", "rec-back");
            tree.AddNode("RECORDING").AddValue("recordingId", "rec-kept");
            tree.AddNode("BRANCH").AddValue("recordingId", "rec-other");

            int restored = ParsekFileCollector.RestoreQuarantinedNamedBy(scenario);

            Assert.Equal(2, restored);
            Assert.Equal("back", File.ReadAllText(Path.Combine(dir, "Parsek", "Recordings", "rec-back.prec")));
            Assert.Equal("back-v", File.ReadAllText(Path.Combine(dir, "Parsek", "Recordings", "rec-back_vessel.craft")));
            Assert.False(File.Exists(named));
            Assert.False(File.Exists(namedFlat));
            Assert.True(File.Exists(other), "a BRANCH recordingId is not a recording reference");
            Assert.Equal("current", File.ReadAllText(head));
            Assert.True(File.Exists(namedHeadExists));
            Assert.Contains(logLines, l => l.Contains("[FileCollector]")
                && l.Contains("Quarantine restore at load: restored=2 namedHeadExists=1"));
        }

        private static string VersionQuarantined(string folder, string fileName)
        {
            return "Parsek/Recordings/_versions/" + RecordingFileJanitor.OrphanQuarantineDirName + "/"
                + folder + "/" + fileName;
        }

        [Fact]
        public void Versions_UnnamedVersion_WaitsOutTheGraceThenGoes()
        {
            // GC-15: an unnamed version is quarantined like a head, never deleted at once.
            string dir = NewSaveDir("v-grace");
            ParsekFileCollector.UtcNowForTesting = () => QuarantineNow;
            Write(dir, "persistent.sfs", ParsekScenarioText(RecordingNode("rec-a", precHash: HashA1)));
            Write(dir, "Parsek/Recordings/rec-a.prec");
            string fresh = Write(dir, VersionName("rec-a", HashA2, SidecarKind.Prec), "newer");
            string expired = Write(dir, VersionQuarantined("2026-10-09",
                SidecarVersions.VersionFileName("rec-a", HashB, SidecarKind.Prec)));
            string waiting = Write(dir, VersionQuarantined("2026-10-10",
                SidecarVersions.VersionFileName("rec-a", HashM, SidecarKind.Prec)));

            var result = ParsekFileCollector.Run("test", null);

            Assert.False(File.Exists(fresh));
            string today = QuarantineNow.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
            Assert.Equal("newer", File.ReadAllText(Path.Combine(dir, VersionQuarantined(today,
                SidecarVersions.VersionFileName("rec-a", HashA2, SidecarKind.Prec)))));
            Assert.False(File.Exists(expired), "expected purged: " + expired);
            Assert.True(File.Exists(waiting), "expected kept (in grace): " + waiting);
            Assert.Equal(1, result.VersionsQuarantined);
            Assert.Equal(1, result.VersionsPurged);
            Assert.Equal(0, result.VersionsDeleted);
            Assert.Contains(logLines, l => l.Contains("[FileCollector]")
                && l.Contains("Version quarantined: rec=rec-a") && l.Contains("hash=" + HashA2));
            Assert.Contains(logLines, l => l.Contains("[FileCollector]")
                && l.Contains("Quarantined version purged:") && l.Contains("graceDays=14"));
        }

        [Fact]
        public void Versions_QuarantinedVersionNamedAgain_IsRestoredNeverPurged()
        {
            string dir = NewSaveDir("v-named");
            ParsekFileCollector.UtcNowForTesting = () => QuarantineNow;
            Write(dir, "persistent.sfs", ParsekScenarioText(RecordingNode("rec-a", precHash: HashA2)));
            Write(dir, "Parsek/Recordings/rec-a.prec");
            string old = Write(dir, VersionQuarantined("2026-01-01",
                SidecarVersions.VersionFileName("rec-a", HashA2, SidecarKind.Prec)), "back");

            var result = ParsekFileCollector.Run("test", null);

            Assert.False(File.Exists(old));
            Assert.Equal("back", File.ReadAllText(Path.Combine(dir, VersionName("rec-a", HashA2, SidecarKind.Prec))));
            Assert.Equal(1, result.VersionsRestored);
            Assert.Equal(0, result.VersionsPurged);
            Assert.Contains(logLines, l => l.Contains("[FileCollector]")
                && l.Contains("Restored quarantined version:") && l.Contains("reason=named-by-save-or-memory"));
        }

        [Fact]
        public void Versions_IdenticalCopyAlreadyWaiting_NewcomerGoes()
        {
            string dir = NewSaveDir("v-dup");
            ParsekFileCollector.UtcNowForTesting = () => QuarantineNow;
            Write(dir, "persistent.sfs", ParsekScenarioText(RecordingNode("rec-a", precHash: HashA1)));
            Write(dir, "Parsek/Recordings/rec-a.prec");
            string name = SidecarVersions.VersionFileName("rec-a", HashA2, SidecarKind.Prec);
            string waiting = Write(dir, VersionQuarantined("2026-10-20", name), "same");
            string again = Write(dir, VersionName("rec-a", HashA2, SidecarKind.Prec), "same");

            var result = ParsekFileCollector.Run("test", null);

            Assert.False(File.Exists(again));
            Assert.True(File.Exists(waiting), "the earlier copy keeps its own grace");
            Assert.Equal(1, result.VersionsDeleted);
            Assert.Equal(0, result.VersionsQuarantined);
        }

        [Fact]
        public void RestoreQuarantinedNamedBy_LoadedSaveNamesAVersion_MovesItBack()
        {
            // GC-15 swap-back: the newer save names rec-a at HashA2, whose copy an earlier load
            // promoted aside and the collection quarantined. It must be back before hydration.
            string dir = NewSaveDir("v-load");
            string named = Write(dir, VersionQuarantined("2026-10-22",
                SidecarVersions.VersionFileName("rec-a", HashA2, SidecarKind.Prec)), "newer");
            string other = Write(dir, VersionQuarantined("2026-10-22",
                SidecarVersions.VersionFileName("rec-a", HashB, SidecarKind.Prec)), "other");

            var scenario = new ConfigNode("SCENARIO");
            var rec = scenario.AddNode("RECORDING_TREE").AddNode("RECORDING");
            rec.AddValue("recordingId", "rec-a");
            rec.AddValue("precHash", HashA2);

            int restored = ParsekFileCollector.RestoreQuarantinedNamedBy(scenario);

            Assert.Equal(1, restored);
            Assert.False(File.Exists(named));
            Assert.Equal("newer", File.ReadAllText(Path.Combine(dir, VersionName("rec-a", HashA2, SidecarKind.Prec))));
            Assert.True(File.Exists(other), "a hash the save does not name stays in quarantine");
            Assert.Contains(logLines, l => l.Contains("[FileCollector]")
                && l.Contains("Quarantine restore at load:") && l.Contains("versionsRestored=1"));
        }

        [Fact]
        public void RestoreQuarantinedNamedBy_NoQuarantineFolder_IsANoOp()
        {
            NewSaveDir("q-none");
            var scenario = new ConfigNode("SCENARIO");
            scenario.AddNode("RECORDING").AddValue("recordingId", "rec-a");
            Assert.Equal(0, ParsekFileCollector.RestoreQuarantinedNamedBy(scenario));
            Assert.DoesNotContain(logLines, l => l.Contains("Quarantine restore at load"));
        }

        [Theory]
        [InlineData("rec-a.prec", "rec-a.prec")]
        [InlineData("rec-a.prec.dup0123abcd", "rec-a.prec")]
        [InlineData("rec-a_vessel.craft.dupABCDEF01", "rec-a_vessel.craft")]
        [InlineData("rec-a.prec.dup012", "rec-a.prec.dup012")]
        [InlineData("rec-a.prec.dupzzzzzzzz", "rec-a.prec.dupzzzzzzzz")]
        public void QuarantinedHeadFileName_StripsOnlyTheCollisionSuffix(string fileName, string expected)
        {
            Assert.Equal(expected, ParsekFileCollector.QuarantinedHeadFileName(fileName));
        }

        [Theory]
        [InlineData("2026-10-09", true)]
        [InlineData("2026-10-10", false)]
        [InlineData("2026-10-23", false)]
        [InlineData("2027-01-01", false)]
        public void IsQuarantineExpired_FourteenWholeUtcDays(string folder, bool expected)
        {
            Assert.True(ParsekFileCollector.TryParseQuarantineFolderDate(folder, out DateTime date));
            Assert.Equal(expected, ParsekFileCollector.IsQuarantineExpired(date, QuarantineNow));
        }

        [Fact]
        public void TryParseQuarantineFolderDate_RejectsOtherNames()
        {
            Assert.False(ParsekFileCollector.TryParseQuarantineFolderDate("_versions", out _));
            Assert.False(ParsekFileCollector.TryParseQuarantineFolderDate("2026-13-01", out _));
            Assert.False(ParsekFileCollector.TryParseQuarantineFolderDate("2026-1-1", out _));
        }

        [Fact]
        public void Collect_FilesIncomingFirst_ThenJudgesIt()
        {
            string dir = NewSaveDir("incoming");
            byte[] named = { 1, 2, 3 };
            byte[] unnamed = { 4, 5, 6 };
            string namedHash = SidecarContentHash.Compute(named);
            Write(dir, "persistent.sfs", ParsekScenarioText(RecordingNode("rec-a", precHash: namedHash)));
            AddMemoryRecording("rec-a");
            string versions = Path.Combine(dir, "Parsek", "Recordings", "_versions");
            Directory.CreateDirectory(versions);
            File.WriteAllBytes(Path.Combine(versions, SidecarVersions.IncomingFileName("rec-a", SidecarKind.Prec)), named);
            File.WriteAllBytes(Path.Combine(versions, SidecarVersions.IncomingFileName("rec-a", SidecarKind.Prec)), unnamed);

            var result = ParsekFileCollector.Run("test", null);

            Assert.Equal(2, result.IncomingFiled);
            Assert.Equal(1, result.VersionsQuarantined);
            string[] left = Directory.GetFiles(versions).Select(Path.GetFileName).ToArray();
            Assert.Equal(new[] { SidecarVersions.VersionFileName("rec-a", namedHash, SidecarKind.Prec) }, left);
        }

        [Fact]
        public void Collect_BackupSaveIsAReferrer()
        {
            string dir = NewSaveDir("backup");
            Write(dir, "persistent.sfs", ParsekScenarioText(RecordingNode("rec-a")));
            Write(dir, "Backup/persistent (2026-10-01).sfs",
                ParsekScenarioText(RecordingNode("rec-old", precHash: HashA2) + PointsNode("rp-old")));
            AddMemoryRecording("rec-a");
            string head = Write(dir, "Parsek/Recordings/rec-old.prec");
            string version = Write(dir, VersionName("rec-old", HashA2, SidecarKind.Prec));
            string rp = Write(dir, "Parsek/RewindPoints/rp-old.sfs");

            var result = ParsekFileCollector.Run("test", null);

            Assert.Equal(2, result.Referrers);
            Assert.True(File.Exists(head), "expected kept: " + head);
            Assert.True(File.Exists(version), "expected kept: " + version);
            Assert.True(File.Exists(rp), "expected kept: " + rp);
        }

        // plan-switch-link-old-saves.md 7.1: the lost switch link repair's copies of the saves live
        // under Parsek/Backups/pre-switch-link-repair and still keep the files they name, so a copy
        // put back into the save folder loads whole.
        // catches: the backup folder dropped from the referrers (the old head is quarantined, the
        // version and the rewind point deleted).
        [Fact]
        public void Collect_SwitchLinkRepairBackupIsAReferrer()
        {
            string dir = NewSaveDir("swbackup");
            Write(dir, "persistent.sfs", ParsekScenarioText(RecordingNode("rec-a")));
            Write(dir, RecordingPaths.SwitchLinkRepairBackupsSubdir + "/persistent.sfs",
                ParsekScenarioText(RecordingNode("rec-old", precHash: HashA2) + PointsNode("rp-old")));
            AddMemoryRecording("rec-a");
            string head = Write(dir, "Parsek/Recordings/rec-old.prec");
            string version = Write(dir, VersionName("rec-old", HashA2, SidecarKind.Prec));
            string rp = Write(dir, "Parsek/RewindPoints/rp-old.sfs");

            var result = ParsekFileCollector.Run("test", null);

            Assert.Equal(2, result.Referrers);
            Assert.True(File.Exists(head), "expected kept: " + head);
            Assert.True(File.Exists(version), "expected kept: " + version);
            Assert.True(File.Exists(rp), "expected kept: " + rp);
            Assert.Contains(ParsekFileCollector.ListReferrers(dir),
                p => p.EndsWith(Path.Combine("pre-switch-link-repair", "persistent.sfs"), StringComparison.Ordinal));
        }

        // catches: a recording of the game before a running Re-Fly collected while a Restart can
        // still go back to that game.
        [Fact]
        public void Collect_TheGameBeforeARunningReFlyIsAReferrer()
        {
            string dir = NewSaveDir("reflyreturn");
            Write(dir, "persistent.sfs", ParsekScenarioText(RecordingNode("rec-a")));
            Write(dir, "Parsek/ReFlyReturn/sess_x.sfs", ParsekScenarioText(RecordingNode("rec-before")));
            AddMemoryRecording("rec-a");
            string head = Write(dir, "Parsek/Recordings/rec-before.prec");

            var result = ParsekFileCollector.Run("test", null);

            Assert.Equal(2, result.Referrers);
            Assert.True(File.Exists(head), "expected kept: " + head);
        }

        [Fact]
        public void Collect_TwoSavesInOneFolder_TheOtherSavesFilesSurvive()
        {
            // S6: before.sfs is loaded (memory names its hash); after.sfs, written later,
            // names rec-a at another hash and a recording before.sfs never knew.
            string dir = NewSaveDir("s6");
            Write(dir, "before.sfs", ParsekScenarioText(RecordingNode("rec-a", precHash: HashA1)));
            Write(dir, "after.sfs", ParsekScenarioText(
                RecordingNode("rec-a", precHash: HashA2) + RecordingNode("rec-c", precHash: HashB)));
            AddMemoryRecording("rec-a", HashA1);
            string headA = Write(dir, "Parsek/Recordings/rec-a.prec");
            string afterVersion = Write(dir, VersionName("rec-a", HashA2, SidecarKind.Prec));
            string headC = Write(dir, "Parsek/Recordings/rec-c.prec");
            string headCVessel = Write(dir, "Parsek/Recordings/rec-c_vessel.craft");

            var result = ParsekFileCollector.Run("test", null);

            Assert.True(result.Ran);
            Assert.True(File.Exists(headA), "expected kept: " + headA);
            Assert.True(File.Exists(afterVersion), "expected kept: " + afterVersion);
            Assert.True(File.Exists(headC), "expected kept: " + headC);
            Assert.True(File.Exists(headCVessel), "expected kept: " + headCVessel);
            Assert.Equal(0, result.HeadsQuarantined);
            Assert.Equal(0, result.VersionsDeleted);
        }

        [Fact]
        public void Collect_TruncatedReferrer_FailsClosed_WarnsOncePerPath()
        {
            string dir = NewSaveDir("truncated");
            Write(dir, "persistent.sfs", ParsekScenarioText(RecordingNode("rec-a")));
            string broken = Write(dir, "quicksave.sfs", "GAME\n{\n\tSCENARIO\n\t{\n\t\tname = ParsekScenario\n");
            AddMemoryRecording("rec-a");
            string orphanVersion = Write(dir, VersionName("rec-z", HashB, SidecarKind.Prec));
            string orphanHead = Write(dir, "Parsek/Recordings/rec-z.prec");
            string orphanRp = Write(dir, "Parsek/RewindPoints/rp-z.sfs");

            var first = ParsekFileCollector.Run("test", null);
            var second = ParsekFileCollector.Run("test", null);

            Assert.False(first.Ran);
            Assert.Equal("unreadable-referrer", first.SkipReason);
            Assert.Equal("unreadable-referrer", second.SkipReason);
            Assert.True(File.Exists(orphanVersion), "expected kept: " + orphanVersion);
            Assert.True(File.Exists(orphanHead), "expected kept: " + orphanHead);
            Assert.True(File.Exists(orphanRp), "expected kept: " + orphanRp);
            Assert.Single(logLines.Where(l => l.Contains("[WARN][FileCollector]")
                && l.Contains("reason=unreadable-referrer") && l.Contains(Path.GetFileName(broken))));
        }

        [Fact]
        public void Collect_LockedReferrer_FailsClosed()
        {
            string dir = NewSaveDir("locked");
            Write(dir, "persistent.sfs", ParsekScenarioText(RecordingNode("rec-a")));
            string locked = Write(dir, "quicksave.sfs", ParsekScenarioText(RecordingNode("rec-z")));
            AddMemoryRecording("rec-a");
            string orphanVersion = Write(dir, VersionName("rec-y", HashB, SidecarKind.Prec));
            ParsekFileCollector.OpenReferrerForTesting = path =>
            {
                if (string.Equals(Path.GetFileName(path), "quicksave.sfs", StringComparison.Ordinal))
                    throw new IOException("simulated sharing violation");
                return new StreamReader(path);
            };

            var result = ParsekFileCollector.Run("test", null);

            Assert.Equal("unreadable-referrer", result.SkipReason);
            Assert.True(File.Exists(orphanVersion), "expected kept: " + orphanVersion);
            Assert.Contains(logLines, l => l.Contains("[FileCollector]") && l.Contains("open-failed")
                && l.Contains("simulated sharing violation") && l.Contains(Path.GetFileName(locked)));
        }

        [Fact]
        public void Collect_ReferrerCache_RescansOnlyWhenTheFileChanges()
        {
            string dir = NewSaveDir("cache");
            string persistent = Write(dir, "persistent.sfs", ParsekScenarioText(RecordingNode("rec-a", precHash: HashA1)));
            AddMemoryRecording("rec-a");

            var first = ParsekFileCollector.Run("test", null);
            Assert.Equal(1, first.Scanned);
            Assert.Equal(0, first.Cached);

            var second = ParsekFileCollector.Run("test", null);
            Assert.Equal(0, second.Scanned);
            Assert.Equal(1, second.Cached);

            // The save now names a second version; a stale cache would collect it.
            File.WriteAllText(persistent, ParsekScenarioText(
                RecordingNode("rec-a", precHash: HashA1) + RecordingNode("rec-a2", precHash: HashA2)));
            File.SetLastWriteTimeUtc(persistent, DateTime.UtcNow.AddMinutes(5));
            string version = Write(dir, VersionName("rec-a2", HashA2, SidecarKind.Prec));

            var third = ParsekFileCollector.Run("test", null);
            Assert.Equal(1, third.Scanned);
            Assert.True(File.Exists(version), "expected kept: " + version);
        }

        [Fact]
        public void Collect_SaveWithoutParsekNode_IsAValidReferrerNamingNothing()
        {
            string dir = NewSaveDir("noparsek");
            Write(dir, "persistent.sfs", ParsekScenarioText(RecordingNode("rec-a")));
            Write(dir, "stock-only.sfs", "GAME\n{\n\tSCENARIO\n\t{\n\t\tname = ProgressTracking\n\t}\n}\n");
            AddMemoryRecording("rec-a");
            string version = Write(dir, VersionName("rec-z", HashB, SidecarKind.Ghost));

            var result = ParsekFileCollector.Run("test", null);

            Assert.True(result.Ran);
            Assert.Equal(2, result.Referrers);
            Assert.False(File.Exists(version), "expected collected: " + version);
        }

        [Fact]
        public void Collect_ZeroKnownIds_WithHeadsOnDisk_TouchesNothing()
        {
            string dir = NewSaveDir("zero");
            Write(dir, "persistent.sfs", ParsekScenarioText(""));
            string head = Write(dir, "Parsek/Recordings/rec-a.prec");
            string version = Write(dir, VersionName("rec-a", HashA1, SidecarKind.Prec));
            string rp = Write(dir, "Parsek/RewindPoints/rp-1.sfs");

            var result = ParsekFileCollector.Run("test", null);

            Assert.Equal("zero-known-ids", result.SkipReason);
            Assert.True(File.Exists(head), "expected kept: " + head);
            Assert.True(File.Exists(version), "expected kept: " + version);
            Assert.True(File.Exists(rp), "expected kept: " + rp);
            Assert.Contains(logLines, l => l.Contains("[WARN][FileCollector]") && l.Contains("REFUSING to delete"));
        }

        [Fact]
        public void Collect_EmptyMemory_ReferrerNamesTheHead_RunsWithoutWarn_AndKeepsTheHead()
        {
            // An F9 (a cold load) to a save made before any flight was recorded: memory holds
            // no recording, but persistent.sfs names the head on disk. Not lost tree state.
            string dir = NewSaveDir("empty-memory");
            Write(dir, "persistent.sfs", ParsekScenarioText(RecordingNode("r1")));
            string head = Write(dir, "Parsek/Recordings/r1.prec");

            var result = ParsekFileCollector.Run("test", null);

            Assert.True(result.Ran);
            Assert.Null(result.SkipReason);
            Assert.True(File.Exists(head), "expected kept: " + head);
            Assert.Equal(0, result.HeadsQuarantined);
            Assert.DoesNotContain(logLines, l => l.Contains("[WARN][FileCollector]"));
        }

        [Fact]
        public void Collect_MemoryOnlyRecording_KeepsItsVersionAndRewindSave()
        {
            // A recording committed after the last save is named only by memory.
            string dir = NewSaveDir("memory");
            Write(dir, "persistent.sfs", ParsekScenarioText(""));
            RecordingStore.AddRecordingWithTreeForTesting(new Recording
            {
                RecordingId = "rec-new",
                VesselName = "New",
                PrecHash = HashM,
                RewindSaveFileName = "parsek_rw_new",
            });
            string version = Write(dir, VersionName("rec-new", HashM, SidecarKind.Prec));
            string rewindSave = Write(dir, "Parsek/Saves/parsek_rw_new.sfs");

            var result = ParsekFileCollector.Run("test", null);

            Assert.True(result.Ran);
            Assert.True(File.Exists(version), "expected kept: " + version);
            Assert.True(File.Exists(rewindSave), "expected kept: " + rewindSave);
        }

        [Fact]
        public void IsCollectableRewindSaveName_OnlyParsekRwSaves()
        {
            Assert.True(ParsekFileCollector.IsCollectableRewindSaveName("parsek_rw_abc123.sfs"));
            Assert.False(ParsekFileCollector.IsCollectableRewindSaveName("parsek_career_start.sfs"));
            Assert.False(ParsekFileCollector.IsCollectableRewindSaveName("parsek_rw_.sfs"));
            Assert.False(ParsekFileCollector.IsCollectableRewindSaveName("parsek_rw_abc.sfs.tmp"));
            Assert.False(ParsekFileCollector.IsCollectableRewindSaveName("quicksave.sfs"));
            Assert.False(ParsekFileCollector.IsCollectableRewindSaveName(null));
        }

        // ------------------------------------------------------------- when it runs

        [Theory]
        [InlineData((int)EarlyLoadKind.Cold, true, false, false, 0.0, double.NaN, null)]
        [InlineData((int)EarlyLoadKind.Cold, true, false, false, 5.0, 1.0, null)]
        [InlineData((int)EarlyLoadKind.InSession, false, false, false, 5.0, double.NaN, null)]
        [InlineData((int)EarlyLoadKind.InSession, false, false, false, 500.0, 1.0, "rate-limited")]
        [InlineData((int)EarlyLoadKind.InSession, false, false, false, 601.0, 1.0, null)]
        [InlineData((int)EarlyLoadKind.InSession, false, true, false, 5.0, double.NaN, "rewind")]
        [InlineData((int)EarlyLoadKind.PlainRewind, false, false, false, 5.0, double.NaN, "rewind")]
        [InlineData((int)EarlyLoadKind.ReFlyStart, false, false, false, 5.0, double.NaN, "refly-start")]
        [InlineData((int)EarlyLoadKind.DiscardReFly, false, false, false, 5.0, double.NaN, "discard-refly")]
        [InlineData((int)EarlyLoadKind.InSession, false, false, true, 5.0, double.NaN, "journal-open")]
        [InlineData((int)EarlyLoadKind.Cold, true, false, true, 5.0, double.NaN, "journal-open")]
        public void DecideSkipAtLoad_TruthTable(
            int kind, bool cold, bool rewinding, bool journalOpen,
            double now, double lastRun, string expected)
        {
            // xUnit theories must be public; EarlyLoadKind is internal, so the row carries its value.
            Assert.Equal(expected,
                ParsekFileCollector.DecideSkipAtLoad((EarlyLoadKind)kind, cold, rewinding, journalOpen, now, lastRun));
        }

        // catches: a collection inside a Mission Rewatch visit, whose moves keep the files' old
        // times and once made the crash recovery give the save up (design-mission-rewatch.md 6.4).
        [Fact]
        public void RunAtLoad_SkipsWhileARewatchIsActive_AndRunsAtItsColdReturn()
        {
            string dir = NewSaveDir("rewatch");
            Write(dir, "persistent.sfs", ParsekScenarioText(RecordingNode("rec-a")));
            AddMemoryRecording("rec-a");
            ParsekFileCollector.RealtimeClockForTesting = () => 5000.0;
            var skipped = ParsekFileCollector.RunAtLoad(EarlyLoadKind.InSession, coldBranch: false, scenario: null, rewatchActive: true);
            Assert.Equal("rewatch", skipped.SkipReason);
            Assert.Contains(logLines, l => l.Contains("[FileCollector]") && l.Contains("Collection skipped reason=rewatch"));
            Assert.True(ParsekFileCollector.RunAtLoad(EarlyLoadKind.Cold, coldBranch: true, scenario: null, rewatchActive: false).Ran);
        }

        // The cold return ends the visit (OnScenarioLoad sets Idle) before the collector reads it.
        [Fact]
        public void Wiring_OnLoadPassesTheRewatchStateAfterTheReturnEndedIt()
        {
            string src = SourceScanText.StripCSharpComments(ParsekScenarioSourceFiles.ReadText(Path.GetFullPath(Path.Combine(
                AppContext.BaseDirectory, "..", "..", "..", "..", "Parsek", "ParsekScenario.cs"))));
            int ended = src.IndexOf("RewatchSession.OnScenarioLoad(", StringComparison.Ordinal);
            int collect = src.IndexOf("rewatchActive: RewatchSession.IsActive", StringComparison.Ordinal);
            Assert.True(ended > 0 && collect > ended, "ended=" + ended + " collect=" + collect);
        }

        [Fact]
        public void RunAtLoad_InSession_RateLimitedTenMinutesAfterAnyRun()
        {
            string dir = NewSaveDir("rate");
            Write(dir, "persistent.sfs", ParsekScenarioText(RecordingNode("rec-a")));
            AddMemoryRecording("rec-a");
            double now = 100.0;
            ParsekFileCollector.RealtimeClockForTesting = () => now;

            Assert.True(ParsekFileCollector.RunAtLoad(EarlyLoadKind.Cold, coldBranch: true, scenario: null).Ran);
            now = 200.0;
            var limited = ParsekFileCollector.RunAtLoad(EarlyLoadKind.InSession, coldBranch: false, scenario: null);
            Assert.Equal("rate-limited", limited.SkipReason);
            now = 701.0;
            Assert.True(ParsekFileCollector.RunAtLoad(EarlyLoadKind.InSession, coldBranch: false, scenario: null).Ran);
            Assert.Contains(logLines, l => l.Contains("[FileCollector]") && l.Contains("Collection skipped reason=rate-limited"));
        }
    }
}
