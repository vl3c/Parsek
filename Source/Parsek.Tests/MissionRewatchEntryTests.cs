using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Xunit;
using Xunit.Abstractions;

namespace Parsek.Tests
{
    /// <summary>
    /// Mission Rewatch's faster entry (docs/dev/design-mission-rewatch.md 5.2, 6.2, 6.4, 11.19;
    /// the owner's Steam playtest froze 6.8 s on the press): the return point records no digests
    /// and the copy is the reference, the restore and the recovery compare with the copy byte for
    /// byte, an older marker with digests still restores, and the preparing message goes up a
    /// frame before the copy.
    /// </summary>
    [Collection("Sequential")]
    public class MissionRewatchEntryTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();
        private readonly List<string> screenMessages = new List<string>();
        private readonly string tempDir;
        private readonly ITestOutputHelper output;

        public MissionRewatchEntryTests(ITestOutputHelper output)
        {
            this.output = output;
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.ScreenMessageSinkForTesting = (m, d) => screenMessages.Add(m);
            RewatchSession.ResetForTesting();
            RewatchSession.InstallHooks();
            tempDir = Path.Combine(Path.GetTempPath(), "parsek_rewatch_entry_" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(tempDir);
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            RewatchSession.ResetForTesting();
            try { Directory.Delete(tempDir, true); } catch (Exception) { }
        }

        private string MakeFolder(string name, int files, int bytesEach, DateTime writtenUtc)
        {
            string dir = Path.Combine(tempDir, "saves", name);
            var rng = new Random(11);
            var buf = new byte[bytesEach];
            for (int i = 0; i < files; i++)
            {
                string sub = Path.Combine(dir, "Parsek", "Recordings", (i % 20).ToString("00"));
                Directory.CreateDirectory(sub);
                string p = Path.Combine(sub, "r" + i.ToString("0000") + ".prec");
                rng.NextBytes(buf);
                File.WriteAllBytes(p, buf);
                File.SetLastWriteTimeUtc(p, writtenUtc);
            }
            Directory.CreateDirectory(Path.Combine(dir, "Backup"));
            File.WriteAllText(Path.Combine(dir, "Backup", "persistent (old).sfs"), "backup");
            File.WriteAllText(Path.Combine(dir, "persistent.sfs"), "GAME { UT = 1 }");
            return dir;
        }

        private static string Rec(string save, int i)
        {
            return Path.Combine(save, "Parsek", "Recordings", (i % 20).ToString("00"), "r" + i.ToString("0000") + ".prec");
        }

        private static string Copy(string point, int i)
        {
            return Path.Combine(point, "copy", "Parsek", "Recordings", (i % 20).ToString("00"), "r" + i.ToString("0000") + ".prec");
        }

        // A same-size rewrite in the visit (the case the size check alone cannot see).
        private static void Rewrite(string path)
        {
            byte[] b = File.ReadAllBytes(path);
            b[b.Length / 2] ^= 0x5A;
            File.WriteAllBytes(path, b);
        }

        private RewatchMarker NewMarker(string folder, string process, DateTime started)
        {
            return new RewatchMarker { SaveFolder = folder, ProcessSessionId = process, StartedUtcTicks = started.Ticks };
        }

        // ------------------------------------------------------------------ the entry (5.2)

        // catches: the entry still hashing every file (the 6.8 s freeze), or a marker that loses
        // the size and time the restore's prefilter needs.
        [Fact]
        public void Prepare_RecordsSizeAndTime_ADigestForTheCareerFileOnly_AndLogsTheSplit()
        {
            DateTime old = DateTime.UtcNow.AddHours(-2);
            string save = MakeFolder("e1", 12, 300, old);
            string point = Path.Combine(tempDir, "Rewatch", "e1");
            Assert.Null(RewatchReturnPoint.Prepare(save, point, NewMarker("e1", "p", DateTime.UtcNow), null));

            RewatchMarker m = RewatchReturnPoint.ReadMarker(point);
            Assert.Equal(RewatchMarkerPhase.Ready, m.Phase);
            Assert.All(m.Files.Where(f => f.Path != "persistent.sfs"), f => Assert.Null(f.Sha1));
            Assert.False(string.IsNullOrEmpty(m.Files.Single(f => f.Path == "persistent.sfs").Sha1));
            RewatchFileEntry r0 = m.Files.Single(f => f.Path == "Parsek/Recordings/00/r0000.prec");
            Assert.Equal(300, r0.Size);
            Assert.Equal(new FileInfo(Rec(save, 0)).LastWriteTimeUtc.Ticks, r0.MTimeUtcTicks);
            // Only that entry carries a sha1 key (an empty one would read as a digest of "").
            string text = File.ReadAllText(Path.Combine(point, RewatchReturnPoint.MarkerFileName));
            Assert.Equal(1, text.Split(new[] { "sha1" }, StringSplitOptions.None).Length - 1);
            Assert.Contains(logLines, l => l.Contains("[Rewatch]") && l.Contains("Return point saved folder=e1 files=13 ")
                && l.Contains(" saveMs=") && l.Contains(" copyMs=") && l.Contains(" reference=copy digest="));
        }

        [Fact]
        public void Marker_AnEmptyOrMissingDigestReadsAsNone()
        {
            var n = new ConfigNode(RewatchMarker.NodeName);
            n.AddValue("phase", "Ready");
            var a = n.AddNode(RewatchMarker.FileNodeName);
            a.AddValue("path", "a");
            a.AddValue("size", "1");
            a.AddValue("sha1", "");
            var b = n.AddNode(RewatchMarker.FileNodeName);
            b.AddValue("path", "b");
            b.AddValue("size", "1");
            var c = n.AddNode(RewatchMarker.FileNodeName);
            c.AddValue("path", "c");
            c.AddValue("size", "1");
            c.AddValue("sha1", "abcd");
            RewatchMarker m = RewatchMarker.FromNode(n);
            Assert.Null(m.Files[0].Sha1);
            Assert.Null(m.Files[1].Sha1);
            Assert.Equal("abcd", m.Files[2].Sha1);
            ConfigNode back = m.ToNode();
            Assert.Null(back.GetNodes(RewatchMarker.FileNodeName)[0].GetValue("sha1"));
            Assert.Equal("abcd", back.GetNodes(RewatchMarker.FileNodeName)[2].GetValue("sha1"));
        }

        [Fact]
        public void FilesEqual_ComparesLengthAndEveryByte()
        {
            string a = Path.Combine(tempDir, "a.bin");
            string b = Path.Combine(tempDir, "b.bin");
            var bytes = new byte[200000];
            new Random(3).NextBytes(bytes);
            File.WriteAllBytes(a, bytes);
            File.WriteAllBytes(b, bytes);
            Assert.True(RewatchReturnPoint.FilesEqual(a, b));
            bytes[199999] ^= 1;
            File.WriteAllBytes(b, bytes);
            Assert.False(RewatchReturnPoint.FilesEqual(a, b));
            File.WriteAllBytes(b, bytes.Take(1000).ToArray());
            Assert.False(RewatchReturnPoint.FilesEqual(a, b));
            File.WriteAllBytes(a, new byte[0]);
            File.WriteAllBytes(b, new byte[0]);
            Assert.True(RewatchReturnPoint.FilesEqual(a, b));
        }

        // ------------------------------------------------------------------ the restore (6.2)

        // catches: a new marker's same-size rewrite read as unchanged (no digest to compare), or
        // a restore that hashes when the copy is there to compare with.
        [Fact]
        public void Restore_NewMarkerComparesWithTheCopyAndPutsEverythingBack()
        {
            DateTime old = DateTime.UtcNow.AddHours(-2);
            string save = MakeFolder("e2", 30, 400, old);
            string point = Path.Combine(tempDir, "Rewatch", "e2");
            Assert.Null(RewatchReturnPoint.Prepare(save, point, NewMarker("e2", "p", DateTime.UtcNow), null));

            byte[] original = File.ReadAllBytes(Rec(save, 4));
            Rewrite(Rec(save, 4));
            File.WriteAllText(Path.Combine(save, "persistent.sfs"), "GAME { UT = 2 }");
            File.WriteAllText(Path.Combine(save, "Parsek", "new.cfg"), "x");
            File.Delete(Rec(save, 9));

            RewatchReturnPoint.RestoreOutcome o = RewatchReturnPoint.Restore(save, point, "Return restore", false);
            Assert.True(o.Ok, o.Problem);
            Assert.True(o.Verified);
            Assert.Equal(3, o.Restored);
            Assert.Equal(1, o.Deleted);
            Assert.Equal(original, File.ReadAllBytes(Rec(save, 4)));
            Assert.True(File.Exists(Rec(save, 9)));
            Assert.Equal("GAME { UT = 1 }", File.ReadAllText(Path.Combine(save, "persistent.sfs")));
            // The career file alone carries a digest: read once for the copy check, once in place.
            Assert.Equal(2, o.HashedFiles);
            Assert.True(o.ComparedFiles >= 2, "compared=" + o.ComparedFiles);
            Assert.Equal(28, o.StatOnly);
            Assert.Contains(logLines, l => l.Contains("[Rewatch]") && l.Contains("Return restore folder=e2 restored=3 deleted=1 ")
                && l.Contains("verified=True statOnly=28 hashed=2 hashedBytes=30 compared="));
        }

        // catches: a copied-back file vouched for by its size and time (File.Copy keeps the
        // time) instead of checked against its copy.
        [Fact]
        public void Plan_AFileCopiedBackIsJudgedByItsContentNotItsTime()
        {
            long start = new DateTime(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc).Ticks;
            long trust = RewatchRestorePlan.StatTrustBefore(start);
            long old = start - TimeSpan.FromMinutes(5).Ticks;
            var marker = new List<RewatchFileEntry> { new RewatchFileEntry { Path = "a", Size = 5, MTimeUtcTicks = old } };
            var after = new List<RewatchFileEntry> { new RewatchFileEntry { Path = "a", Size = 5, MTimeUtcTicks = old } };
            Assert.Empty(RewatchRestorePlan.Compute(marker, after, trust, (m, c) => false).Restore);
            var required = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "a" };
            Assert.Equal(new[] { "a" }, RewatchRestorePlan.Compute(marker, after, trust, (m, c) => false, required).Restore.ToArray());
            Assert.Empty(RewatchRestorePlan.Compute(marker, after, trust, (m, c) => true, required).Restore);
        }

        // catches: a damaged copy (resized or gone) restored as if whole. Its file stays as it is and
        // is named, the rest is put back, and the point is closed: no later try could do better.
        [Theory]
        [InlineData(true, "return point copy resized path=Parsek/Recordings/02/r0002.prec")]
        [InlineData(false, "return point copy missing path=Parsek/Recordings/02/r0002.prec")]
        public void Restore_ADamagedCopyIsNeverPutInPlace_TheRestIs(bool resized, string warned)
        {
            DateTime old = DateTime.UtcNow.AddHours(-2);
            string save = MakeFolder("e3", 6, 200, old);
            string point = Path.Combine(tempDir, "Rewatch", "e3");
            Assert.Null(RewatchReturnPoint.Prepare(save, point, NewMarker("e3", "p", DateTime.UtcNow), null));
            Rewrite(Rec(save, 2));
            byte[] visits = File.ReadAllBytes(Rec(save, 2));
            File.WriteAllText(Path.Combine(save, "persistent.sfs"), "GAME { UT = 2 }");
            if (resized)
                File.WriteAllBytes(Copy(point, 2), new byte[150]);
            else
                File.Delete(Copy(point, 2));

            RewatchReturnPoint.RestoreOutcome o = RewatchReturnPoint.Restore(save, point, "Return restore", false);
            Assert.True(o.Ok, o.Problem);
            Assert.Equal(1, o.Damaged);
            Assert.Equal(visits, File.ReadAllBytes(Rec(save, 2)));
            Assert.Equal("GAME { UT = 1 }", File.ReadAllText(Path.Combine(save, "persistent.sfs")));
            Assert.Equal(RewatchMarkerPhase.Restored, RewatchReturnPoint.ReadMarker(point).Phase);
            Assert.Contains(logLines, l => l.Contains("[WARN][Rewatch]") && l.Contains(warned) && l.Contains("the rest is put back"));
        }

        // An older marker (step 1's entry): every file carried its SHA-1, the copy was made the same way.
        private string PrepareOldMarker(string save, string point, RewatchMarker marker)
        {
            RewatchReturnPoint.CopyStats stats;
            List<RewatchFileEntry> listing = RewatchReturnPoint.CopyFolder(save, point, out stats);
            foreach (RewatchFileEntry f in listing)
                if (!f.IsBackupName)
                    f.Sha1 = RewatchReturnPoint.Sha1Of(Path.Combine(save, f.Path));
            marker.Phase = RewatchMarkerPhase.Ready;
            marker.Files.AddRange(listing);
            RewatchReturnPoint.WriteMarker(point, marker);
            return point;
        }

        // catches: a marker written before this change (digests, no copy reference) refused or
        // judged against the copy instead of its digests.
        [Fact]
        public void Restore_AnOlderMarkerWithDigestsStillRestoresByHash()
        {
            DateTime old = DateTime.UtcNow.AddHours(-2);
            string save = MakeFolder("e4", 10, 256, old);
            string point = Path.Combine(tempDir, "Rewatch", "e4");
            PrepareOldMarker(save, point, NewMarker("e4", "p", DateTime.UtcNow));
            Assert.All(RewatchReturnPoint.ReadMarker(point).Files.Where(f => !f.IsBackupName), f => Assert.NotNull(f.Sha1));

            byte[] original = File.ReadAllBytes(Rec(save, 1));
            Rewrite(Rec(save, 1));
            File.WriteAllText(Path.Combine(save, "persistent.sfs"), "GAME { UT = 3 }");
            RewatchReturnPoint.RestoreOutcome o = RewatchReturnPoint.Restore(save, point, "Return restore", false);
            Assert.True(o.Ok, o.Problem);
            Assert.True(o.Verified);
            Assert.Equal(2, o.Restored);
            Assert.Equal(original, File.ReadAllBytes(Rec(save, 1)));
            Assert.Equal(0, o.ComparedFiles);
            Assert.True(o.HashedFiles >= 2);
        }

        // ------------------------------------------------------------------ recovery (6.4)

        // catches: the recovery reading a new marker's missing digests as "every file changed"
        // (then every untouched file, older than the start, reads as changed before the visit
        // and nothing is put back).
        [Fact]
        public void Recovery_PutsBackANewMarkersVisitByComparingWithTheCopy()
        {
            DateTime old = DateTime.UtcNow.AddHours(-2);
            string save = MakeFolder("e5", 10, 128, old);
            string root = Path.Combine(tempDir, "Rewatch");
            Assert.Null(RewatchReturnPoint.Prepare(save, Path.Combine(root, "e5"),
                NewMarker("e5", "crashed", DateTime.UtcNow.AddMinutes(-1)), null));
            byte[] original = File.ReadAllBytes(Rec(save, 3));
            Rewrite(Rec(save, 3));
            int restored = RewatchRecoveryAddon.RunRecovery(root, "this-process", false, f => Path.Combine(tempDir, "saves", f));
            Assert.Equal(1, restored);
            Assert.Equal(original, File.ReadAllBytes(Rec(save, 3)));
            Assert.Contains(logLines, l => l.Contains("[Rewatch]") && l.Contains("recovery: compared folder=e5 differing=1 hashed=1 compared=")
                && l.Contains("stillTheVisits=True"));
        }

        // The recovery's decision reads every file. Other bytes under a date before the visit that
        // is not the recorded one: somebody put another file there, nothing is restored over it.
        // Other bytes under exactly the recorded size and date: what a power loss leaves (the
        // file system kept the entry, not the data). Nobody plays or copies a file and gets its
        // old date to the tick, and the restore would leave the file alone anyway, so it is
        // counted as damaged and does not cost the player the rest of his career.
        [Theory]
        [InlineData(0, 1)]
        [InlineData(-60, 0)]
        public void Recovery_KeepsTheFullCompareForItsDecision(int secondsFromTheRecordedDate, int expected)
        {
            DateTime old = DateTime.UtcNow.AddHours(-2);
            string save = MakeFolder("e6", 8, 128, old);
            string root = Path.Combine(tempDir, "Rewatch");
            Assert.Null(RewatchReturnPoint.Prepare(save, Path.Combine(root, "e6"),
                NewMarker("e6", "crashed", DateTime.UtcNow.AddMinutes(-1)), null));
            // The dates decide for a marker of the builds before the visit's stamp.
            RewatchMarker dates = RewatchReturnPoint.ReadMarker(Path.Combine(root, "e6"));
            dates.RecoveryRule = RewatchMarker.RecoveryRuleDates;
            RewatchReturnPoint.WriteMarker(Path.Combine(root, "e6"), dates);
            File.WriteAllText(Path.Combine(save, "persistent.sfs"), "GAME { UT = 8 }");
            Rewrite(Rec(save, 5));
            File.SetLastWriteTimeUtc(Rec(save, 5), old.AddSeconds(secondsFromTheRecordedDate));
            byte[] edited = File.ReadAllBytes(Rec(save, 5));
            Assert.Equal(expected, RewatchRecoveryAddon.RunRecovery(root, "this-process", false, f => Path.Combine(tempDir, "saves", f)));
            Assert.Equal(edited, File.ReadAllBytes(Rec(save, 5)));
            Assert.Equal(expected == 1 ? "GAME { UT = 1 }" : "GAME { UT = 8 }", File.ReadAllText(Path.Combine(save, "persistent.sfs")));
            Assert.Contains(logLines, l => l.Contains("recovery: compared folder=e6") && l.Contains(" damagedCopies=" + expected));
            Assert.Equal(expected == 0, logLines.Exists(l => l.Contains("recovery: folder=e6 changed before the visit started")));
        }

        [Fact]
        public void Recovery_AnOlderMarkerStillRestores()
        {
            DateTime old = DateTime.UtcNow.AddHours(-2);
            string save = MakeFolder("e7", 6, 128, old);
            string root = Path.Combine(tempDir, "Rewatch");
            PrepareOldMarker(save, Path.Combine(root, "e7"), NewMarker("e7", "crashed", DateTime.UtcNow.AddMinutes(-1)));
            File.WriteAllText(Path.Combine(save, "persistent.sfs"), "GAME { UT = 8 }");
            Assert.Equal(1, RewatchRecoveryAddon.RunRecovery(root, "this-process", false, f => Path.Combine(tempDir, "saves", f)));
            Assert.Equal("GAME { UT = 1 }", File.ReadAllText(Path.Combine(save, "persistent.sfs")));
            Assert.Contains(logLines, l => l.Contains("recovery: compared folder=e7 differing=1 hashed=") && l.Contains(" compared=0 "));
        }

        // catches: a damaged copy of the career file thrown out of the main menu's Awake (aborting
        // every other return point) or restored from. Nothing is touched and the copy is kept.
        [Fact]
        public void Recovery_ADamagedCareerCopyIsKeptAndNothingRestored()
        {
            DateTime old = DateTime.UtcNow.AddHours(-2);
            string save = MakeFolder("e8", 6, 128, old);
            string root = Path.Combine(tempDir, "Rewatch");
            string point = Path.Combine(root, "e8");
            RewatchMarker entry = NewMarker("e8", "crashed", DateTime.UtcNow.AddMinutes(-1));
            Assert.Null(RewatchReturnPoint.Prepare(save, point, entry, null));
            File.Delete(Path.Combine(point, "copy", "persistent.sfs"));
            // No game in it, so the dates say it is the visit's.
            File.WriteAllText(Path.Combine(save, "persistent.sfs"), "rewound");
            Rewrite(Rec(save, 1));
            byte[] visits = File.ReadAllBytes(Rec(save, 1));
            Assert.Equal(0, RewatchRecoveryAddon.RunRecovery(root, "this-process", false, f => Path.Combine(tempDir, "saves", f)));
            Assert.Equal("rewound", File.ReadAllText(Path.Combine(save, "persistent.sfs")));
            Assert.Equal(visits, File.ReadAllBytes(Rec(save, 1)));
            // Final like every skip (6.4).
            string kept = Path.Combine(tempDir, RewatchReturnPoint.KeptDirName, RewatchReturnPoint.KeptNameFor("e8", entry.StartedUtcTicks));
            Assert.Equal(RewatchMarkerPhase.Skipped, RewatchReturnPoint.ReadMarker(kept).Phase);
            Assert.True(File.Exists(Copy(kept, 2)));
            Assert.Contains(logLines, l => l.Contains("[Rewatch]") && l.Contains("folder=e8 problem=career-copy-damaged; nothing was changed"));
            Assert.Contains(logLines, l => l.Contains("skip is final folder=e8 reason=copy-damaged recorded=marker"));
        }

        // ------------------------------------------------------------------ the preparing message (5.2)

        [Theory]
        [InlineData(false, 0, true, true, (int)RewatchPendingStartStep.ShowMessage)]
        [InlineData(false, 0, true, false, (int)RewatchPendingStartStep.Refuse)]
        [InlineData(false, 0, false, true, (int)RewatchPendingStartStep.Refuse)]
        [InlineData(true, 0, true, true, (int)RewatchPendingStartStep.Wait)]
        [InlineData(true, 1, true, true, (int)RewatchPendingStartStep.Wait)]
        [InlineData(true, 2, true, true, (int)RewatchPendingStartStep.Start)]
        [InlineData(true, 5, true, true, (int)RewatchPendingStartStep.Start)]
        public void PendingStart_ShowsTheMessageThenStartsTwoTicksLater(bool shown, int ticks, bool idle, bool allowed, int expected)
        {
            Assert.Equal((RewatchPendingStartStep)expected,
                RewatchDecisions.DecidePendingStart(shown, ticks, RewatchSession.StartQueueTicks, idle, allowed));
        }

        // catches: the copy running in the same frame as the press, so the press looks frozen
        // with nothing on screen (the owner's 6.8 s).
        [Fact]
        public void Press_ShowsThePreparingMessageAFrameBeforeTheStart()
        {
            var started = new List<string>();
            RewatchSession.EntryVerdictForTesting = t => default(RewatchEntryVerdict);
            RewatchSession.StartForTesting = t => { started.Add(t); return true; };
            RewatchSession.RequestStart("t1");
            RewatchSession.Tick();
            Assert.Equal(RewatchDecisions.PreparingText, screenMessages.Last());
            Assert.Empty(started);
            Assert.Contains(logLines, l => l.Contains("[Rewatch]") && l.Contains("Preparing message shown mission=t1"));
            RewatchSession.Tick();
            Assert.Empty(started);
            RewatchSession.Tick();
            Assert.Equal(new[] { "t1" }, started.ToArray());
            RewatchSession.Tick();
            Assert.Single(started);
            Assert.Single(screenMessages, m => m == RewatchDecisions.PreparingText);
        }

        [Fact]
        public void Press_ARefusedGateShowsNothingAndStartsNothing()
        {
            var started = new List<string>();
            RewatchSession.EntryVerdictForTesting = t => RewatchEntryVerdict.Refuse("no-launch-save", "hover");
            RewatchSession.StartForTesting = t => { started.Add(t); return true; };
            int attempts = RewatchSession.StartAttempts;
            RewatchSession.RequestStart("t2");
            for (int i = 0; i < 4; i++)
                RewatchSession.Tick();
            Assert.Empty(started);
            Assert.Empty(screenMessages);
            Assert.Equal(attempts + 1, RewatchSession.StartAttempts);
            Assert.Contains(logLines, l => l.Contains("start from the Missions window refused reason=no-launch-save"));
        }

        // catches: the Parsek windows standing frozen on screen through the rewatch's save and
        // load (owner 2026-12-14): the press hides them, remembering the layout, on the tick
        // that puts up the preparing message, before the start.
        [Fact]
        public void Press_HidesTheParsekWindowsWithTheMessage_AndARefusedStartShowsThemAgain()
        {
            var calls = new List<string>();
            var host = new object();
            ParsekWindowsHost.Register(host, v => { calls.Add("hide-" + v); return true; },
                v => { calls.Add("show-" + v); return true; });
            try
            {
                var started = new List<string>();
                RewatchSession.EntryVerdictForTesting = t => default(RewatchEntryVerdict);
                RewatchSession.StartForTesting = t => { started.Add(t); calls.Add("start"); return false; };
                RewatchSession.RequestStart("t3");
                RewatchSession.Tick();
                Assert.Equal(new[] { "hide-rewatch" }, calls.ToArray());
                RewatchSession.Tick();
                RewatchSession.Tick();
                // The start never left the Space Center: the windows come back.
                Assert.Equal(new[] { "hide-rewatch", "start", "show-rewatch-refused" }, calls.ToArray());

                calls.Clear();
                RewatchSession.StartForTesting = t => { calls.Add("start"); return true; };
                RewatchSession.RequestStart("t4");
                for (int i = 0; i < 4; i++)
                    RewatchSession.Tick();
                Assert.Equal(new[] { "hide-rewatch", "start" }, calls.ToArray());
            }
            finally
            {
                ParsekWindowsHost.Unregister(host);
            }
        }

        [Fact]
        public void Press_WithTheWindowsAlreadyHidden_ShowsNothingAfterARefusedStart()
        {
            var calls = new List<string>();
            var host = new object();
            ParsekWindowsHost.Register(host, v => { calls.Add("hide-" + v); return false; },
                v => { calls.Add("show-" + v); return true; });
            try
            {
                RewatchSession.EntryVerdictForTesting = t => default(RewatchEntryVerdict);
                RewatchSession.StartForTesting = t => false;
                RewatchSession.RequestStart("t5");
                for (int i = 0; i < 4; i++)
                    RewatchSession.Tick();
                Assert.Equal(new[] { "hide-rewatch" }, calls.ToArray());
            }
            finally
            {
                ParsekWindowsHost.Unregister(host);
            }
        }

        // ------------------------------------------------------------------ measurement

        // The owner's folder (1188 files, 71 MB). Runs only with PARSEK_REWATCH_TIMING=1. Before:
        // step 1's entry (list + SHA-1 of every file, then the copy), with SHA1.Create() (native
        // CAPI on .NET Framework) and SHA1Managed (a managed SHA-1, nearer Mono's); after: the
        // copy alone; the restore after a 3-file visit for both markers.
        [Fact]
        public void Timing_EntryOfAPlaytestSizedFolder()
        {
            if (Environment.GetEnvironmentVariable("PARSEK_REWATCH_TIMING") != "1")
                return;
            DateTime old = DateTime.UtcNow.AddHours(-2);
            string save = MakeFolder("big", 1187, 71_000_000 / 1187, old);
            var sw = Stopwatch.StartNew();
            List<RewatchFileEntry> list = RewatchReturnPoint.ListFolder(save, hash: false);
            long listMs = sw.ElapsedMilliseconds;
            sw.Restart();
            foreach (RewatchFileEntry f in list)
                if (!f.IsBackupName)
                    RewatchReturnPoint.Sha1Of(Path.Combine(save, f.Path));
            long hashNativeMs = sw.ElapsedMilliseconds;
            sw.Restart();
            using (var managed = new System.Security.Cryptography.SHA1Managed())
                foreach (RewatchFileEntry f in list)
                    if (!f.IsBackupName)
                        using (FileStream fs = File.OpenRead(Path.Combine(save, f.Path)))
                            managed.ComputeHash(fs);
            long hashManagedMs = sw.ElapsedMilliseconds;

            string pointOld = Path.Combine(tempDir, "Rewatch", "big-old");
            sw.Restart();
            PrepareOldMarker(save, pointOld, NewMarker("big", "p", DateTime.UtcNow));
            long oldEntryMs = sw.ElapsedMilliseconds;

            string pointNew = Path.Combine(tempDir, "Rewatch", "big");
            sw.Restart();
            Assert.Null(RewatchReturnPoint.Prepare(save, pointNew, NewMarker("big", "p", DateTime.UtcNow), null));
            long newEntryMs = sw.ElapsedMilliseconds;

            Action visit = () =>
            {
                File.WriteAllText(Path.Combine(save, "persistent.sfs"), "GAME { UT = 2 }");
                Rewrite(Rec(save, 1));
                Rewrite(Rec(save, 2));
            };
            visit();
            sw.Restart();
            RewatchReturnPoint.RestoreOutcome n = RewatchReturnPoint.Restore(save, pointNew, "Return restore", false);
            long newRestoreMs = sw.ElapsedMilliseconds;
            Assert.True(n.Verified);
            visit();
            sw.Restart();
            RewatchReturnPoint.RestoreOutcome o = RewatchReturnPoint.Restore(save, pointOld, "Return restore", false);
            long oldRestoreMs = sw.ElapsedMilliseconds;
            Assert.True(o.Verified);
            visit();
            RewatchReturnPoint.Discard(pointOld, "timing");
            RewatchMarker again = RewatchReturnPoint.ReadMarker(pointNew);
            again.Phase = RewatchMarkerPhase.Ready;
            RewatchReturnPoint.WriteMarker(pointNew, again);
            sw.Restart();
            List<RewatchFileEntry> cur;
            RewatchReturnPoint.ContentCheck full;
            RewatchReturnPoint.PlanFull(save, pointNew, again, out cur, out full);
            long fullCompareMs = sw.ElapsedMilliseconds;
            sw.Restart();
            int n0 = 0;
            foreach (RewatchFileEntry f in cur)
                if (!f.IsBackupName && f.Path.EndsWith(".prec", StringComparison.Ordinal))
                    n0 += RewatchReturnPoint.Sha1Of(Path.Combine(save, f.Path)).Length > 0 ? 1 : 0;
            long fullHashMs = sw.ElapsedMilliseconds;
            output.WriteLine("full compare ms=" + fullCompareMs + " compared=" + full.ComparedFiles + " one-side sha1 ms=" + fullHashMs);
            Console.WriteLine("REWATCH-FULL compare ms=" + fullCompareMs + " compared=" + full.ComparedFiles + " one-side sha1 ms=" + fullHashMs);
            sw.Restart();
            Assert.Equal(1, RewatchRecoveryAddon.RunRecovery(Path.Combine(tempDir, "Rewatch"), "this-process", false,
                f => f == "big" ? save : Path.Combine(tempDir, "nowhere", f)));
            long recoveryMs = sw.ElapsedMilliseconds;

            string line = "REWATCH-ENTRY-TIMING files=" + list.Count + " list ms=" + listMs + " sha1-native ms=" + hashNativeMs
                + " sha1-managed ms=" + hashManagedMs + " entry-before ms=" + oldEntryMs + " entry-after ms=" + newEntryMs
                + " restore-new ms=" + newRestoreMs + " (compared=" + n.ComparedFiles + " bytes=" + n.ComparedBytes + ")"
                + " restore-old ms=" + oldRestoreMs + " (hashed=" + o.HashedFiles + ") recovery-full ms=" + recoveryMs;
            output.WriteLine(line);
            Console.WriteLine(line);
        }
    }
}
