using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The list of what each save of a folder names, kept between runs of the game
    /// (<see cref="SaveReferenceListFile"/>): when it is believed, and that no file is deleted on
    /// its word alone. A new run of the game is modelled by
    /// <see cref="ParsekFileCollector.ResetForTesting"/>, which forgets all this process read.
    /// </summary>
    [Collection("Sequential")]
    [SaveRoundTrip.SaveRoundTripCovers(typeof(SaveReferenceListFile))]
    public class SaveReferenceListFileTests : IDisposable
    {
        private const string HashA = "0123456789abcdef";
        private const string HashB = "fedcba9876543210";
        private const string OtherRules = "ffffffffffffffff";
        private static readonly DateTime Old = new DateTime(2026, 5, 1, 12, 0, 0, DateTimeKind.Utc);
        private static readonly DateTime Today = new DateTime(2026, 6, 30, 12, 0, 0, DateTimeKind.Utc);

        private readonly List<string> logLines = new List<string>();
        private readonly List<string> opened = new List<string>();
        private readonly string root;
        private readonly string dir;

        public SaveReferenceListFileTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.VerboseOverrideForTesting = true;
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            RecordingStore.ResetForTesting();
            ParsekScenario.ResetInstanceForTesting();
            root = Path.Combine(Path.GetTempPath(), "parsek-savelist-" + Guid.NewGuid().ToString("N"));
            dir = Path.Combine(root, "career");
            Directory.CreateDirectory(Path.Combine(dir, "Parsek", "Recordings"));
            NewGameRun(dir);
        }

        public void Dispose()
        {
            ParsekFileCollector.ResetForTesting();
            RecordingStore.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            try { Directory.Delete(root, true); } catch { }
        }

        private void NewGameRun(string saveDir)
        {
            ParsekFileCollector.ResetForTesting();
            ParsekFileCollector.SaveDirectoryOverrideForTesting = saveDir;
            ParsekFileCollector.UtcNowForTesting = () => Today;
            ParsekFileCollector.OpenReferrerForTesting = path =>
            {
                opened.Add(Path.GetFileName(path));
                return new StreamReader(path);
            };
            opened.Clear();
            logLines.Clear();
        }

        private string ListFile => SaveReferenceListFile.PathFor(dir);

        private static string SaveText(params string[] body)
        {
            return "GAME\n{\n\tSCENARIO\n\t{\n\t\tname = ParsekScenario\n" + string.Concat(body) + "\t}\n}\n";
        }

        private static string Rec(string id, string hash, string rewindSave = "none")
        {
            return "\t\tRECORDING\n\t\t{\n\t\t\trecordingId = " + id + "\n\t\t\tprecHash = " + hash
                + "\n\t\t\trewindSave = " + rewindSave + "\n\t\t}\n";
        }

        private static string Point(string id)
        {
            return "\t\tREWIND_POINTS\n\t\t{\n\t\t\tPOINT\n\t\t\t{\n\t\t\t\trewindPointId = " + id + "\n\t\t\t}\n\t\t}\n";
        }

        private static string Write(string saveDir, string relative, string content, DateTime? written = null)
        {
            string path = Path.Combine(saveDir, relative.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, content);
            File.SetLastWriteTimeUtc(path, written ?? Old);
            return path;
        }

        /// <summary>Two saves read by an earlier run of the game, which left its list file.</summary>
        private void TwoSavesReadByAnEarlierRun()
        {
            Write(dir, "persistent.sfs", SaveText(Rec("rec-a", HashA)));
            Write(dir, "Backup/persistent (1).sfs", SaveText(Rec("rec-b", HashB), Point("rp-b")));
            var first = ParsekFileCollector.Run("test", null);
            Assert.True(first.Ran);
            Assert.Equal(2, first.Scanned);
            Assert.True(File.Exists(ListFile));
            NewGameRun(dir);
        }

        // ------------------------------------------------------------- the file is believed

        [Fact]
        public void NextRunOfTheGame_ReadsNoUnchangedSave_AndKeepsWhatTheyName()
        {
            string version = Write(dir, "Parsek/Recordings/_versions/"
                + SidecarVersions.VersionFileName("rec-b", HashB, SidecarKind.Prec), "x");
            string head = Write(dir, "Parsek/Recordings/rec-a.prec", "x");
            string point = Write(dir, "Parsek/RewindPoints/rp-b.sfs", "x");
            TwoSavesReadByAnEarlierRun();

            var result = ParsekFileCollector.Run("test", null);

            Assert.True(result.Ran);
            Assert.Empty(opened);
            Assert.Equal(2, result.Remembered);
            Assert.Equal(0, result.Scanned);
            Assert.True(File.Exists(version));
            Assert.True(File.Exists(head));
            Assert.True(File.Exists(point));
            Assert.Contains(logLines, l => l.Contains("[FileCollector]")
                && l.Contains("remembered from an earlier run of the game: saves=2 readAgainBeforeDeleting=0"));
        }

        [Fact]
        public void ChangedSave_IsReadAgain_ByLengthOrByTime_TheOthersAreNot()
        {
            TwoSavesReadByAnEarlierRun();
            Write(dir, "persistent.sfs", SaveText(Rec("rec-a", HashA), Rec("rec-new", HashA)));
            var byLength = ParsekFileCollector.Run("test", null);
            Assert.Equal(new[] { "persistent.sfs" }, opened);
            Assert.Equal(1, byLength.Remembered);

            // The same length, a later time.
            NewGameRun(dir);
            Write(dir, "Backup/persistent (1).sfs", SaveText(Rec("rec-c", HashB), Point("rp-b")), Old.AddSeconds(1));
            string head = Write(dir, "Parsek/Recordings/rec-c.prec", "x");
            ParsekFileCollector.Run("test", null);
            Assert.Equal(new[] { "persistent (1).sfs" }, opened);
            Assert.True(File.Exists(head));

            // Both reads reached the file.
            NewGameRun(dir);
            Assert.Equal(2, ParsekFileCollector.Run("test", null).Remembered);
            Assert.Empty(opened);
        }

        [Fact]
        public void NewAndDeletedSaves_AreSeen()
        {
            TwoSavesReadByAnEarlierRun();
            File.Delete(Path.Combine(dir, "Backup", "persistent (1).sfs"));
            Write(dir, "quicksave.sfs", SaveText(Rec("rec-q", HashA)));
            string gone = Write(dir, "Parsek/Recordings/rec-b.prec", "x");
            string kept = Write(dir, "Parsek/Recordings/rec-q.prec", "x");

            var result = ParsekFileCollector.Run("test", null);

            Assert.Equal(new[] { "quicksave.sfs" }, opened);
            Assert.Equal(2, result.Referrers);
            Assert.False(File.Exists(gone));
            Assert.Equal(1, result.HeadsQuarantined);
            Assert.True(File.Exists(kept));
        }

        [Fact]
        public void SaveWrittenJustBeforeItWasRead_IsNotRemembered()
        {
            Write(dir, "persistent.sfs", SaveText(Rec("rec-a", HashA)));
            Write(dir, "quicksave.sfs", SaveText(Rec("rec-q", HashA)), DateTime.UtcNow);
            ParsekFileCollector.Run("test", null);
            NewGameRun(dir);

            Assert.Equal(1, ParsekFileCollector.Run("test", null).Remembered);
            Assert.Equal(new[] { "quicksave.sfs" }, opened);
        }

        [Fact]
        public void NoParsekFolder_NoFileIsMade()
        {
            string bare = Path.Combine(root, "bare");
            Write(bare, "persistent.sfs", SaveText());
            NewGameRun(bare);
            ParsekFileCollector.Run("test", null);
            Assert.False(Directory.Exists(Path.Combine(bare, "Parsek")));
        }

        [Fact]
        public void SecondCollectionOfARun_WritesNothingWhenNothingChanged()
        {
            TwoSavesReadByAnEarlierRun();
            DateTime stamp = Old.AddDays(1);
            File.SetLastWriteTimeUtc(ListFile, stamp);
            ParsekFileCollector.Run("test", null);
            ParsekFileCollector.Run("test", null);
            Assert.Equal(stamp, File.GetLastWriteTimeUtc(ListFile));
        }

        // ------------------------------------------------------------- the file is not believed

        private void AssertAllSavesAreRead(string reason)
        {
            string head = Write(dir, "Parsek/Recordings/rec-b.prec", "x");
            var result = ParsekFileCollector.Run("test", null);
            Assert.True(result.Ran);
            Assert.Equal(0, result.Remembered);
            Assert.Equal(2, result.Scanned);
            Assert.True(File.Exists(head));
            Assert.Contains(logLines, l => l.Contains("Save list file not used: reason=" + reason));

            // The run that read everything leaves a good file again.
            NewGameRun(dir);
            Assert.Equal(2, ParsekFileCollector.Run("test", null).Remembered);
        }

        [Fact]
        public void MissingFile_ReadsEverySave()
        {
            TwoSavesReadByAnEarlierRun();
            File.Delete(ListFile);
            AssertAllSavesAreRead("no-file");
        }

        [Fact]
        public void ForeignFile_ReadsEverySave()
        {
            TwoSavesReadByAnEarlierRun();
            File.WriteAllText(ListFile, new string('p', 500));
            AssertAllSavesAreRead("not-a-list-file");
        }

        [Fact]
        public void NewerVersion_ReadsEverySave()
        {
            TwoSavesReadByAnEarlierRun();
            byte[] data = File.ReadAllBytes(ListFile);
            BitConverter.GetBytes(SaveReferenceListFile.CurrentVersion + 1).CopyTo(data, 4);
            BitConverter.GetBytes(Crc32.Compute(data, 0, data.Length - 4)).CopyTo(data, data.Length - 4);
            File.WriteAllBytes(ListFile, data);
            AssertAllSavesAreRead("other-version");
        }

        [Fact]
        public void ListMadeByOtherReadingRules_ReadsEverySave()
        {
            TwoSavesReadByAnEarlierRun();
            var entries = SaveReferenceListFile.TryRead(dir, SaveReferenceListFile.ReadingRules, out _);
            File.WriteAllBytes(ListFile, SaveReferenceListFile.Encode(dir, OtherRules, entries));
            AssertAllSavesAreRead("other-rules");
        }

        /// <summary>The list of Parsek 1.0.6: version 1, with the build's id where the rules stand now.</summary>
        [Fact]
        public void ListOfParsek106_ReadsEverySave()
        {
            TwoSavesReadByAnEarlierRun();
            byte[] data = File.ReadAllBytes(ListFile);
            BitConverter.GetBytes(1).CopyTo(data, 4);
            Guid.NewGuid().ToByteArray().CopyTo(data, 8);
            BitConverter.GetBytes(Crc32.Compute(data, 0, data.Length - 4)).CopyTo(data, data.Length - 4);
            File.WriteAllBytes(ListFile, data);
            AssertAllSavesAreRead("other-version");
        }

        /// <summary>An update of Parsek is another build with another module id. Nothing of the
        /// build is in the file, so the next build believes it.</summary>
        [Fact]
        public void ListFile_NamesNoBuild_SoTheNextBuildBelievesIt()
        {
            TwoSavesReadByAnEarlierRun();
            byte[] data = File.ReadAllBytes(ListFile);
            System.Reflection.Assembly parsek = typeof(SaveReferenceListFile).Assembly;
            string bytes = BitConverter.ToString(data);
            Guid build = parsek.ManifestModule.ModuleVersionId;
            Assert.DoesNotContain(BitConverter.ToString(build.ToByteArray()), bytes);
            Encoding latin1 = Encoding.GetEncoding("ISO-8859-1");
            Assert.DoesNotContain(build.ToString("N").Substring(0, 16), latin1.GetString(data));
            Assert.DoesNotContain(parsek.GetName().Version.ToString(3), latin1.GetString(data));
            Assert.Equal(SaveReferenceListFile.ReadingRules, Encoding.ASCII.GetString(data, 8, 16));
        }

        [Fact]
        public void CopiedSaveFolder_ReadsEverySave()
        {
            TwoSavesReadByAnEarlierRun();
            string copy = Path.Combine(root, "career copy");
            foreach (string file in Directory.GetFiles(dir, "*", SearchOption.AllDirectories))
            {
                string target = copy + file.Substring(dir.Length);
                Directory.CreateDirectory(Path.GetDirectoryName(target));
                File.Copy(file, target);
                File.SetLastWriteTimeUtc(target, File.GetLastWriteTimeUtc(file));
            }
            NewGameRun(copy);
            var result = ParsekFileCollector.Run("test", null);
            Assert.Equal(0, result.Remembered);
            Assert.Equal(2, result.Scanned);
            Assert.Contains(logLines, l => l.Contains("not used: reason=other-folder"));
        }

        [Fact]
        public void FileCutAtAnyLength_OrWithAnyByteChanged_IsNoFile()
        {
            TwoSavesReadByAnEarlierRun();
            byte[] data = File.ReadAllBytes(ListFile);
            const string rules = SaveReferenceListFile.ReadingRules;
            Assert.Equal(2, SaveReferenceListFile.TryDecode(data, dir, rules, out _).Count);
            for (int length = 0; length < data.Length; length++)
            {
                Assert.Null(SaveReferenceListFile.TryDecode(data.Take(length).ToArray(), dir, rules, out string cut));
                Assert.NotNull(cut);
            }
            for (int i = 0; i < data.Length; i++)
            {
                byte[] changed = (byte[])data.Clone();
                changed[i] ^= 0x41;
                Assert.Null(SaveReferenceListFile.TryDecode(changed, dir, rules, out string flipped));
                Assert.NotNull(flipped);
            }
            File.WriteAllBytes(ListFile, data.Take(data.Length / 2).ToArray());
            AssertAllSavesAreRead("damaged");
        }

        [Fact]
        public void RoundTrip_KeepsEveryNameOfEverySave()
        {
            var refs = new SaveReferences();
            refs.AddRecording("rec-a", HashA, HashB, null);
            refs.AddRewindPoint("rp-1", "rp-1.sfs");
            refs.AddRewindSave("parsek_rw_1");
            var none = new SaveReferences();
            var entries = new List<SaveReferenceListFile.Entry>
            {
                new SaveReferenceListFile.Entry { RelativePath = "Backup/s \u00e4.sfs", Length = 7, LastWriteUtc = Old, References = refs },
                new SaveReferenceListFile.Entry { RelativePath = "b.sfs", Length = 9, LastWriteUtc = Today, References = none },
            };
            const string rules = OtherRules;
            var back = SaveReferenceListFile.TryDecode(SaveReferenceListFile.Encode(dir, rules, entries), dir, rules, out _);
            Assert.Equal(2, back.Count);
            Assert.Equal("Backup/s \u00e4.sfs", back[0].RelativePath);
            Assert.Equal(7, back[0].Length);
            Assert.Equal(Old, back[0].LastWriteUtc);
            // By reflection, so a new kind of name fails here until the file carries it.
            System.Reflection.FieldInfo[] sets = typeof(SaveReferences).GetFields(System.Reflection.BindingFlags.Instance
                | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);
            Assert.True(sets.Length >= 4);
            foreach (System.Reflection.FieldInfo field in sets)
            {
                var written = (HashSet<string>)field.GetValue(refs);
                Assert.NotEmpty(written);
                Assert.True(written.SetEquals((HashSet<string>)field.GetValue(back[0].References)), field.Name);
            }
            Assert.Empty(back[1].References.RecordingIds);
        }

        [Fact]
        public void ListFile_HoldsNoFolderPath()
        {
            TwoSavesReadByAnEarlierRun();
            string text = Encoding.GetEncoding("ISO-8859-1").GetString(File.ReadAllBytes(ListFile));
            Assert.DoesNotContain(Path.GetFileName(root), text);
        }

        // ------------------------------------------------------------- nothing is deleted on its word

        /// <summary>
        /// The worst case: a list that is wrong although length and time agree (a save changed
        /// outside the game with its old time put back). Everything the save names now must live.
        /// </summary>
        private void AWrongListFromAnEarlierRun(string saveNow)
        {
            string text = SaveText(Rec("rec-a", HashA));
            string padded = text + new string(' ', saveNow.Length - text.Length);
            Write(dir, "persistent.sfs", padded);
            ParsekFileCollector.Run("test", null);
            NewGameRun(dir);
            Write(dir, "persistent.sfs", saveNow);
        }

        [Fact]
        public void WrongList_DeletesNoRewindSaveOrPointTheSaveNames()
        {
            AWrongListFromAnEarlierRun(SaveText(Rec("rec-a", HashA, "parsek_rw_live"), Point("rp-live")));
            string rewindSave = Write(dir, "Parsek/Saves/parsek_rw_live.sfs", "x");
            string deadSave = Write(dir, "Parsek/Saves/parsek_rw_dead.sfs", "x");
            string point = Write(dir, "Parsek/RewindPoints/rp-live.sfs", "x");
            string deadPoint = Write(dir, "Parsek/RewindPoints/rp-dead.sfs", "x");

            var result = ParsekFileCollector.Run("test", null);

            Assert.Equal(1, result.RememberedReadAgain);
            Assert.True(File.Exists(rewindSave));
            Assert.True(File.Exists(point));
            Assert.False(File.Exists(deadSave));
            Assert.False(File.Exists(deadPoint));
        }

        [Fact]
        public void WrongList_PurgesNoQuarantinedFileTheSaveNames()
        {
            AWrongListFromAnEarlierRun(SaveText(Rec("rec-a", HashA), Rec("rec-live", HashB)));
            string day = Today.AddDays(-30).ToString("yyyy-MM-dd");
            string head = Write(dir, "Parsek/Recordings/_quarantine/" + day + "/rec-live.prec", "x");
            string dead = Write(dir, "Parsek/Recordings/_quarantine/" + day + "/rec-dead.prec", "x");
            string version = Write(dir, "Parsek/Recordings/_versions/_quarantine/" + day + "/"
                + SidecarVersions.VersionFileName("rec-live", HashB, SidecarKind.Prec), "x");

            ParsekFileCollector.Run("test", null);

            Assert.True(File.Exists(version) || File.Exists(Path.Combine(dir, "Parsek", "Recordings", "_versions",
                SidecarVersions.VersionFileName("rec-live", HashB, SidecarKind.Prec))));
            Assert.True(File.Exists(head) || File.Exists(Path.Combine(dir, "Parsek", "Recordings", "rec-live.prec")));
            Assert.False(File.Exists(dead));

            // The run after it puts both back in place.
            ParsekFileCollector.Run("test", null);
            Assert.True(File.Exists(Path.Combine(dir, "Parsek", "Recordings", "rec-live.prec")));
        }

        [Fact]
        public void ExpiredQuarantine_WaitsUpToAWeekForARunThatReadEverySave()
        {
            TwoSavesReadByAnEarlierRun();
            string expired = Write(dir, "Parsek/Recordings/_quarantine/" + Today.AddDays(-14).ToString("yyyy-MM-dd")
                + "/rec-dead.prec", "x");
            string versionExpired = Write(dir, "Parsek/Recordings/_versions/_quarantine/"
                + Today.AddDays(-14).ToString("yyyy-MM-dd") + "/"
                + SidecarVersions.VersionFileName("rec-dead", HashB, SidecarKind.Prec), "x");

            ParsekFileCollector.Run("test", null);
            Assert.True(File.Exists(expired));
            Assert.True(File.Exists(versionExpired));
            Assert.Empty(opened);

            ParsekFileCollector.UtcNowForTesting = () => Today.AddDays(ParsekFileCollector.QuarantinePurgeWaitDays);
            ParsekFileCollector.Run("test", null);
            Assert.False(File.Exists(expired));
            Assert.False(File.Exists(versionExpired));
            Assert.Equal(2, opened.Count);
        }

        [Fact]
        public void SaveUnreadableAtTheSecondLook_NothingIsDeleted()
        {
            TwoSavesReadByAnEarlierRun();
            string rewindSave = Write(dir, "Parsek/Saves/parsek_rw_dead.sfs", "x");
            string point = Write(dir, "Parsek/RewindPoints/rp-dead.sfs", "x");
            ParsekFileCollector.OpenReferrerForTesting = path => throw new IOException("locked");

            var result = ParsekFileCollector.Run("test", null);

            Assert.True(result.ReadAgainFailed);
            Assert.True(File.Exists(rewindSave));
            Assert.True(File.Exists(point));
            Assert.Contains(logLines, l => l.Contains("Deletions stopped reason=unreadable-referrer"));
        }

        [Fact]
        public void Revert_PointOfThisFlight_GoesWithoutReadingTheSaves_AnOlderOneOnlyAfterReadingThem()
        {
            TwoSavesReadByAnEarlierRun();
            ParsekFileCollector.Run("test", null);
            // A file written in the clock tick the lists were taken over in counts as older.
            DateTime taken = DateTime.UtcNow;
            while (DateTime.UtcNow <= taken)
                System.Threading.Thread.Sleep(1);
            string fresh = Write(dir, "Parsek/RewindPoints/rp-now.sfs", "x", DateTime.UtcNow);
            Assert.Equal(1, ParsekFileCollector.DeleteRewindPointFilesDroppedByRevert(new[] { "rp-now" }, null));
            Assert.False(File.Exists(fresh));
            Assert.Empty(opened);

            string older = Write(dir, "Parsek/RewindPoints/rp-old.sfs", "x");
            Assert.Equal(1, ParsekFileCollector.DeleteRewindPointFilesDroppedByRevert(new[] { "rp-old" }, null));
            Assert.False(File.Exists(older));
            Assert.Equal(2, opened.Count);
        }

        [Fact]
        public void Revert_SeveralPoints_ASaveThatCannotBeReadAgainKeepsThemAll()
        {
            AWrongListFromAnEarlierRun(SaveText(Rec("rec-a", HashA), Point("rp-b")));
            string first = Write(dir, "Parsek/RewindPoints/rp-a.sfs", "x");
            string named = Write(dir, "Parsek/RewindPoints/rp-b.sfs", "x");
            ParsekFileCollector.OpenReferrerForTesting = path => throw new IOException("locked");

            Assert.Equal(0, ParsekFileCollector.DeleteRewindPointFilesDroppedByRevert(new[] { "rp-a", "rp-b" }, null));
            Assert.True(File.Exists(first));
            Assert.True(File.Exists(named));
        }
    }
}
