using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The put-back after a crashed or failed rewatch (docs/dev/design-mission-rewatch.md 6.2, 6.4):
    /// every copy checked first, the career file last and by rename, and the save opens only once
    /// its own folder is back. The visits here are what a crash inside a rewatch leaves: the
    /// marker of another process, the copy, and the files a visit writes (persistent.sfs, its
    /// loadmeta, a GameState mirror, a new backup).
    /// </summary>
    [Collection("Sequential")]
    public partial class RewatchPutBackTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();
        private readonly List<string> screen = new List<string>();
        private readonly string tempDir;
        private readonly string root;

        public RewatchPutBackTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.ScreenMessageSinkForTesting = (m, d) => screen.Add(m);
            CameraDroneIdentity.ResetForTesting();
            RewatchSession.ResetForTesting();
            RewatchPutBackGate.RealtimeForTesting = () => 1f;
            tempDir = Path.Combine(Path.GetTempPath(), "parsek_putback_" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(tempDir);
            root = Path.Combine(tempDir, "Rewatch");
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            CameraDroneIdentity.ResetForTesting();
            RewatchSession.ResetForTesting();
            try { Directory.Delete(tempDir, true); } catch (Exception) { }
        }

        // ------------------------------------------------------------------ helpers

        private string SaveDir(string name) => Path.Combine(tempDir, "saves", name);
        private string PointDir(string name) => Path.Combine(root, name);
        private string CopyOf(string name, string rel) => Path.Combine(PointDir(name), "copy", rel);

        private static void W(string path, string text)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, text);
        }

        // A save file reads as the name of its world.
        private static string R(string path)
        {
            if (!File.Exists(path)) return "(gone)";
            string text = File.ReadAllText(path);
            return text.StartsWith("GAME") ? ConfigNode.Load(path).GetNode("GAME").GetValue("Title") : text;
        }

        // The parts of a career file the put-back reads, as the game writes them: the Parsek node with
        // the clock of Parsek's last save and, inside a visit, the visit's stamp; stock's own clock.
        private static string Sfs(string world, double clock, double? savedAt = null, long visit = 0) =>
            "GAME\n{\n\tversion = 1.12.5\n\tTitle = " + world + "\n\tSCENARIO\n\t{\n\t\tname = ParsekScenario\n\t\tscene = 7, 8, 5, 6\n"
            + (savedAt.HasValue ? "\t\tsavedAtUT = " + savedAt.Value.ToString("R", IC) + "\n" : "")
            + (visit != 0 ? "\t\trewatchVisit = " + visit.ToString(IC) + "\n" : "")
            + "\t}\n\tFLIGHTSTATE\n\t{\n\t\tversion = 1.12.5\n\t\tUT = " + clock.ToString("R", IC) + "\n\t}\n}\n";

        private static readonly System.Globalization.CultureInfo IC = System.Globalization.CultureInfo.InvariantCulture;
        private static readonly string Career = Sfs("CAREER", 5000.25, 5000.25);
        private static string Rewound(long visit) => Sfs("REWOUND", 101.64000000000001, 101.64000000000001, visit);
        private string InSave(string name, string rel) => R(Path.Combine(SaveDir(name), rel));

        private static readonly string Mirror = Path.Combine("Parsek", "GameState", "events.pgse");
        private static readonly string Craft = Path.Combine("Ships", "VAB", "A.craft");
        private static readonly string VisitBackup = Path.Combine("Backup", "persistent (visit).sfs");

        // CAREER is the world at the click, REWOUND what the visit wrote.
        private string CrashedVisit(string name, params string[] extraFiles)
        {
            string s = SaveDir(name);
            W(Path.Combine(s, "persistent.sfs"), Career);
            W(Path.Combine(s, "persistent.loadmeta"), "career-meta");
            W(Path.Combine(s, "quicksave.sfs"), "CAREER-quick");
            W(Path.Combine(s, Mirror), "career-events");
            W(Path.Combine(s, "Parsek", "Recordings", "r1.prec"), "r1");
            W(Path.Combine(s, Craft), "craftA");
            for (int i = 0; i < extraFiles.Length; i++)
                W(Path.Combine(s, extraFiles[i]), "extra " + i + new string('x', 10 * i));
            DateTime started = DateTime.UtcNow.AddMinutes(-5);
            foreach (string f in Directory.GetFiles(s, "*", SearchOption.AllDirectories))
                File.SetLastWriteTimeUtc(f, started.AddDays(-1));
            for (int i = 0; i < extraFiles.Length; i++)
                File.SetLastWriteTimeUtc(Path.Combine(s, extraFiles[i]), started.AddDays(-2 - i));
            var marker = new RewatchMarker { SaveFolder = name, ProcessSessionId = "crashed", StartedUtcTicks = started.Ticks };
            Assert.Null(RewatchReturnPoint.Prepare(s, PointDir(name), marker, null));
            W(Path.Combine(s, "persistent.sfs"), Rewound(started.Ticks));
            W(Path.Combine(s, "persistent.loadmeta"), "rewound-meta");
            W(Path.Combine(s, Mirror), "rewound-events");
            W(Path.Combine(s, VisitBackup), "REWOUND-backup");
            return s;
        }

        private void PlayAnEvening(string name)
        {
            string s = SaveDir(name);
            W(Path.Combine(s, "persistent.sfs"), Sfs("EVENING", 5600.5, 5600.5));
            W(Path.Combine(s, "my named save.sfs"), "EVENING-named");
            W(Path.Combine(s, "Parsek", "Recordings", "newflight.prec"), "newflight");
        }

        private int Recover(string process = "p2", List<string> folders = null) =>
            RewatchRecoveryAddon.RunRecovery(root, process, false, SaveDir, folders);

        // A file that refuses every write on every platform, for as long as the test wants: a
        // directory stands under its name (Linux lets a rename replace a file someone holds open).
        private void Block(string name, string rel)
        {
            string p = Path.Combine(SaveDir(name), rel);
            if (File.Exists(p)) File.Delete(p);
            Directory.CreateDirectory(p);
        }

        private void Unblock(string name, string rel) => Directory.Delete(Path.Combine(SaveDir(name), rel), true);

        private void AssertCareerBack(string name)
        {
            Assert.Equal("CAREER", InSave(name, "persistent.sfs"));
            Assert.Equal("career-meta", InSave(name, "persistent.loadmeta"));
            Assert.Equal("CAREER-quick", InSave(name, "quicksave.sfs"));
            Assert.Equal("career-events", InSave(name, Mirror));
            Assert.Equal("(gone)", InSave(name, VisitBackup));
            Assert.False(Directory.Exists(Path.Combine(SaveDir(name), "Parsek", "RewatchStaging")));
        }

        // ------------------------------------------------------------------ the put-back (6.2)

        // catches: the career file written in the middle, so a save with one craft or quicksave
        // still missing looked finished, was played, and was overwritten at the next main menu.
        [Theory]
        [InlineData("quicksave.sfs")]
        [InlineData("Ships/VAB/A.craft")]
        [InlineData("persistent.loadmeta")]
        [InlineData("Parsek/GameState/events.pgse")]
        public void TheCareerFileComesLast_OneRefusedFileLeavesItAlone(string rel)
        {
            CrashedVisit("last1");
            Block("last1", rel);
            Assert.Equal(0, Recover());
            Assert.Equal("REWOUND", InSave("last1", "persistent.sfs"));
            Unblock("last1", rel);
            Assert.Equal(1, Recover());
            AssertCareerBack("last1");
            Assert.Equal("craftA", InSave("last1", Craft));
        }

        // catches: a career file cut or emptied by a refused copy straight over it.
        [Fact]
        public void AHeldCareerFileIsNeverLeftHalfWritten()
        {
            string s = CrashedVisit("held1");
            using (new FileStream(Path.Combine(s, "persistent.sfs"), FileMode.Open, FileAccess.ReadWrite, FileShare.None))
                Recover();
            string now = InSave("held1", "persistent.sfs");
            Assert.True(now == "CAREER" || now == "REWOUND", "persistent.sfs='" + now + "'");
        }

        // catches WAT-4 / T7: a copy that is gone found after the first writes, and the career put
        // back again at every main menu, over whatever was played in between.
        [Fact]
        public void AMissingCopyOfOneFile_TheRestIsPutBackOnce_AndLaterPlayStays()
        {
            CrashedVisit("gone1");
            File.Delete(CopyOf("gone1", Craft));
            File.Delete(Path.Combine(SaveDir("gone1"), Craft));
            Assert.Equal(1, Recover());
            AssertCareerBack("gone1");
            PlayAnEvening("gone1");
            Assert.Equal(0, Recover());
            Assert.Equal(0, Recover("p3"));
            Assert.Equal("EVENING", InSave("gone1", "persistent.sfs"));
            Assert.Equal("newflight", InSave("gone1", Path.Combine("Parsek", "Recordings", "newflight.prec")));
        }

        // catches T14: the bad copy of a file the visit never touched gave the whole career up.
        [Fact]
        public void ADamagedCopyOfAnUntouchedFileIsNotNeeded()
        {
            CrashedVisit("spare1");
            File.WriteAllText(CopyOf("spare1", Path.Combine("Parsek", "Recordings", "r1.prec")), "longer than recorded");
            Assert.Equal(1, Recover());
            AssertCareerBack("spare1");
            Assert.Equal("r1", InSave("spare1", Path.Combine("Parsek", "Recordings", "r1.prec")));
        }

        // catches T5: a copy of the right size but full of zeros (power loss just after the entry)
        // put over the career, called verified, and then deleted.
        [Fact]
        public void AZeroedCareerCopyIsNeverPutBack_NothingIsTouched_AndItIsKept()
        {
            CrashedVisit("zero1");
            string copy = CopyOf("zero1", "persistent.sfs");
            DateTime t = File.GetLastWriteTimeUtc(copy);
            File.WriteAllBytes(copy, new byte[Career.Length]);
            File.SetLastWriteTimeUtc(copy, t);
            Assert.Equal(0, Recover());
            Assert.Equal("REWOUND", InSave("zero1", "persistent.sfs"));
            Assert.Equal("rewound-events", InSave("zero1", Mirror));
            Assert.Single(Directory.GetDirectories(Path.Combine(tempDir, RewatchReturnPoint.KeptDirName)));
        }

        // catches WAT-2 (a case-sensitive disk): two names differing only by capitals swapped
        // their content, and the leave or the next start failed.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void TwoNamesDifferingOnlyByCapitalsKeepTheirOwnContent(bool atTheNextStart)
        {
            string[] pair = { Path.Combine("Ships", "VAB", "Foo.craft"), Path.Combine("Ships", "VAB", "foo.craft") };
            string s = CrashedVisit("case1", pair);
            if (Directory.GetFiles(Path.Combine(s, "Ships", "VAB")).Length < 3) return; // a case-blind disk
            if (atTheNextStart)
                Assert.Equal(1, Recover());
            else
                Assert.True(RewatchReturnPoint.Restore(s, PointDir("case1"), "Return restore").Ok);
            AssertCareerBack("case1");
            Assert.Equal("extra 0", InSave("case1", pair[0]));
            Assert.Equal("extra 1" + new string('x', 10), InSave("case1", pair[1]));
        }

        // catches WAT-3: stock's ConfigNode turns braces in the marker into brackets, so the file
        // looked missing with no copy, and every leave failed.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ABraceInAFileNameDoesNotStopThePutBack(bool atTheNextStart)
        {
            string rel = Path.Combine("Ships", "VAB", "Lander {v2}.craft");
            string s = CrashedVisit("brace1", rel);
            if (atTheNextStart)
                Assert.Equal(1, Recover());
            else
                Assert.True(RewatchReturnPoint.Restore(s, PointDir("brace1"), "Return restore").Ok);
            AssertCareerBack("brace1");
            Assert.Equal("extra 0", InSave("brace1", rel));
        }

        // ------------------------------------------------------------------ the save waits (6.4)

        // catches T2 / T13: the failed put-back let the save load without a word, and the next
        // main menu put the old career over the evening played in it.
        [Fact]
        public void ASaveNotYetPutBackDoesNotLoad()
        {
            CrashedVisit("wait1");
            Block("wait1", "persistent.loadmeta");
            Assert.Equal(0, Recover());
            Assert.False(RewatchPutBackGate.AllowSceneLoad("SPACECENTER", "wait1"));
            Assert.True(RewatchPutBackGate.AllowSceneLoad("SPACECENTER", "another save"));
        }

        private bool ClickLoad(string name, float at)
        {
            RewatchPutBackGate.RealtimeForTesting = () => at;
            return RewatchHooks.CallAllowMenuLoad(name);
        }

        private string[] Kept()
        {
            string dir = Path.Combine(tempDir, RewatchReturnPoint.KeptDirName);
            return Directory.Exists(dir) ? Directory.GetDirectories(dir) : new string[0];
        }

        // Story S2: a file is in use at the start and at the first click; the second click finds it
        // free, puts the save back and lets stock read it.
        [Fact]
        public void TheLoadIsRefusedWithOneMessage_ThenFinishesOnALaterClick()
        {
            CrashedVisit("My Career");
            Block("My Career", "persistent.loadmeta");
            Assert.Equal(0, Recover());
            Assert.Empty(screen);
            Assert.True(ClickLoad("another save", 5f));

            Assert.False(ClickLoad("My Career", 10f));
            Assert.Equal("REWOUND", InSave("My Career", "persistent.sfs"));
            string text = Assert.Single(screen);
            Assert.StartsWith("'My Career' is still being put back after a rewatch: persistent.loadmeta ", text);
            Assert.EndsWith("Try again in a moment.", text);
            Assert.Contains(logLines, l => l.Contains("[INFO][Rewatch]")
                && l.Contains("Load refused folder=My Career from=menu-load try=1 file=persistent.loadmeta "));

            Unblock("My Career", "persistent.loadmeta");
            Assert.True(ClickLoad("My Career", 12f));
            AssertCareerBack("My Career");
            Assert.Equal(new[] { text, RewatchPutBackGate.RecoveryMessage }, screen.ToArray());
            Assert.Contains(logLines, l => l.Contains("Put-back finished folder=My Career from=menu-load result=PutBack refusedLoads=1 lastTry=False"));

            // From here on it is an ordinary save: no gate, and no later main menu touches it.
            PlayAnEvening("My Career");
            Assert.Equal(0, Recover());
            Assert.True(ClickLoad("My Career", 20f));
            Assert.Equal("EVENING", InSave("My Career", "persistent.sfs"));
            Assert.Equal(2, screen.Count);
        }

        [Theory]
        [InlineData(0, 0f, false)]
        [InlineData(2, 600f, false)]
        [InlineData(3, 59.9f, false)]
        [InlineData(3, 60f, true)]
        [InlineData(9, 1f, false)]
        [InlineData(9, 61f, true)]
        public void TheLastTryNeedsThreeRefusalsAndAMinute(int refusals, float seconds, bool last)
        {
            Assert.Equal(last, RewatchRecovery.IsLastTry(refusals, seconds));
        }

        // A file that never lets go: the career still comes back and the player gets in, with the
        // whole copy kept beside.
        [Fact]
        public void AFileThatNeverLetsGo_TheCareerIsPutBackWithoutIt()
        {
            CrashedVisit("stuck1");
            Block("stuck1", "persistent.loadmeta");
            Recover();
            Assert.False(ClickLoad("stuck1", 10f));
            Assert.False(ClickLoad("stuck1", 20f));
            Assert.False(ClickLoad("stuck1", 30f));
            Assert.False(ClickLoad("stuck1", 40f));
            Assert.Equal("REWOUND", InSave("stuck1", "persistent.sfs"));
            Assert.True(ClickLoad("stuck1", 71f));
            Assert.Equal("CAREER", InSave("stuck1", "persistent.sfs"));
            Assert.Equal("career-events", InSave("stuck1", Mirror));
            Assert.Equal("'stuck1' was put back as it was before the rewatch, but for persistent.loadmeta. A full copy is now the save '"
                + AssertOneOwnSave("stuck1") + "'.", screen.Last());
            Assert.True(ClickLoad("stuck1", 72f));
            Assert.Equal(0, Recover("p3"));
            Assert.Equal("CAREER", InSave("stuck1", "persistent.sfs"));
        }

        // The career file itself never lets go: the click that gives up says where the copy is, the
        // next one opens the save, and no later main menu puts the copy over what is played then.
        [Fact]
        public void ACareerFileThatNeverLetsGo_IsSaid_ThenTheSaveOpens_AndPlayStays()
        {
            CrashedVisit("stuck2");
            Block("stuck2", "persistent.sfs");
            Recover();
            for (int i = 0; i < 3; i++)
                Assert.False(ClickLoad("stuck2", 10f + 20f * i));
            Assert.False(ClickLoad("stuck2", 90f));
            Assert.Equal("'stuck2' could not be put back as it was before the rewatch. It loads as it is now. Your save from before is now '"
                + AssertOneOwnSave("stuck2") + "'.", screen.Last());
            Assert.True(ClickLoad("stuck2", 91f));
            Assert.Equal(4, screen.Count);
            Unblock("stuck2", "persistent.sfs");
            PlayAnEvening("stuck2");
            Assert.Equal(0, Recover("p3"));
            Assert.Equal("EVENING", InSave("stuck2", "persistent.sfs"));
        }

        // The backstop (another mod's load button): the game was read before the put-back, so this
        // load is refused even when the try finishes; the next one goes through.
        [Fact]
        public void ALoadPastTheMenuIsRefusedOnce_EvenWhenThePutBackFinishes()
        {
            CrashedVisit("mod1");
            Block("mod1", Craft);
            Recover();
            Unblock("mod1", Craft);
            Assert.True(RewatchPutBackGate.AllowSceneLoad("MAINMENU", "mod1"));
            Assert.True(RewatchPutBackGate.AllowSceneLoad("SETTINGS", "mod1"));
            Assert.False(RewatchPutBackGate.AllowSceneLoad("FLIGHT", "mod1"));
            AssertCareerBack("mod1");
            Assert.True(RewatchPutBackGate.AllowSceneLoad("FLIGHT", "mod1"));
        }

        // T15: stock asked, the player overwrote the waiting save with a new game: the new game stays,
        // the old save's copy is kept.
        [Fact]
        public void ANewGameOverAWaitingSaveIsNeverOverwritten()
        {
            string s = CrashedVisit("over1");
            Block("over1", Craft);
            Recover();
            Directory.Delete(s, true);
            W(Path.Combine(s, "persistent.sfs"), "NEWGAME");
            RewatchPutBackGate.OnNewGameStarted("over1");
            Assert.Empty(screen);
            RewatchPutBackGate.TickNotice();
            RewatchPutBackGate.TickNotice();
            Assert.Equal("Your old 'over1' from before its rewatch is now '" + AssertOneOwnSave("over1") + "'.", Assert.Single(screen));
            Assert.True(RewatchPutBackGate.AllowSceneLoad("SPACECENTER", "over1"));
            Assert.Equal(0, Recover("p3"));
            Assert.Equal("NEWGAME", InSave("over1", "persistent.sfs"));
        }

        // A marker that cannot be read keeps its save waiting too, and its copy is kept in the end.
        [Fact]
        public void AnUnreadableMarkerWaits_ThenItsCopyIsKept()
        {
            CrashedVisit("mark1");
            File.WriteAllText(Path.Combine(PointDir("mark1"), RewatchReturnPoint.MarkerFileName), "");
            Assert.Equal(0, Recover());
            for (int i = 0; i < 3; i++)
                Assert.False(ClickLoad("mark1", 10f + 30f * i));
            Assert.False(ClickLoad("mark1", 100f));
            Assert.True(ClickLoad("mark1", 101f));
            Assert.Equal("CAREER", R(Path.Combine(Assert.Single(Kept()), "copy", "persistent.sfs")));
        }

        // ------------------------------------------------------------------ a give-up is always recorded (6.4)

        private string MarkerOf(string name) => Path.Combine(PointDir(name), RewatchReturnPoint.MarkerFileName);
        private string UndatedNote(string name) => Path.Combine(SaveDir(name), "Parsek", "rewatch-skipped.txt");
        // A file under the kept folder's name refuses every move there, and the copy cannot become a
        // save of its own; a folder under the marker's temp name refuses every write of it.
        private void RefuseTheMove()
        {
            W(Path.Combine(tempDir, RewatchReturnPoint.KeptDirName), "");
            RewatchOwnSave.StepForTesting = step => throw new IOException("refused " + step);
        }

        private void AllowTheMove()
        {
            File.Delete(Path.Combine(tempDir, RewatchReturnPoint.KeptDirName));
            RewatchOwnSave.StepForTesting = null;
        }
        private void RefuseTheMarkerWrite(string name) => Directory.CreateDirectory(MarkerOf(name) + ".tmp");

        // catches: the give-up of a marker that cannot be read recorded nowhere when the copy could
        // not be moved either, so the next start read the marker and put the old career over the evening.
        [Fact]
        public void AnUnreadableMarkerGivenUp_WithTheMoveRefused_LaterPlayStays()
        {
            string s = CrashedVisit("nm1");
            string marker = R(MarkerOf("nm1"));
            File.WriteAllText(MarkerOf("nm1"), "");
            RefuseTheMove();
            Recover();
            for (int i = 0; i < 4; i++)
                Assert.False(ClickLoad("nm1", 10f + 30f * i));
            Assert.True(ClickLoad("nm1", 101f));
            PlayAnEvening("nm1");
            File.WriteAllText(MarkerOf("nm1"), marker);
            Assert.Equal(0, Recover("p4"));
            Assert.Equal("EVENING", InSave("nm1", "persistent.sfs"));
            AllowTheMove();
            Assert.Equal(0, Recover("p5"));
            Assert.Equal("EVENING", InSave("nm1", "persistent.sfs"));
            AssertOneOwnSave("nm1");
            // The note never speaks for a later visit of the same save.
            var again = new RewatchMarker { SaveFolder = "nm1", ProcessSessionId = "p5", StartedUtcTicks = DateTime.UtcNow.Ticks };
            Assert.Null(RewatchReturnPoint.Prepare(s, PointDir("nm1"), again, null));
            Assert.False(File.Exists(UndatedNote("nm1")));
            W(Path.Combine(s, "persistent.sfs"), Rewound(again.StartedUtcTicks));
            Assert.Equal(1, Recover("p6"));
            Assert.Equal("EVENING", InSave("nm1", "persistent.sfs"));
        }

        // Given up once is enough: a marker that stays unreadable does not hold the save again.
        [Fact]
        public void AnUnreadableMarkerGivenUpHoldsTheSaveOnlyOnce()
        {
            CrashedVisit("nm4");
            File.WriteAllText(MarkerOf("nm4"), "");
            RefuseTheMove();
            Recover();
            for (int i = 0; i < 4; i++)
                Assert.False(ClickLoad("nm4", 10f + 30f * i));
            PlayAnEvening("nm4");
            Assert.Equal(0, Recover("p3"));
            Assert.True(ClickLoad("nm4", 200f));
            AllowTheMove();
            Assert.Equal(0, Recover("p4"));
            Assert.Single(Kept());
            Assert.Equal("EVENING", InSave("nm4", "persistent.sfs"));
        }

        // The folder is gone as well: no note makes it anew, and the copy stays.
        [Fact]
        public void AnUnreadableMarkerOfAnAbsentFolder_MakesNoFolder()
        {
            string s = CrashedVisit("nm5");
            File.WriteAllText(MarkerOf("nm5"), "");
            Directory.Move(s, s + ".away");
            RefuseTheMove();
            Recover();
            for (int i = 0; i < 5; i++)
                Assert.False(ClickLoad("nm5", 10f + 30f * i));
            Assert.False(Directory.Exists(s));
            Assert.Equal("CAREER", R(CopyOf("nm5", "persistent.sfs")));
        }

        // Nothing at all can record the give-up: the save stays closed until something can.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AGiveUpThatCannotBeRecordedKeepsTheSaveClosed(bool markerReadable)
        {
            string s = CrashedVisit("nm2");
            string marker = R(MarkerOf("nm2"));
            RefuseTheMove();
            string note = UndatedNote("nm2");
            if (markerReadable)
            {
                note = RewatchReturnPoint.SkipNotePath(s, RewatchReturnPoint.ReadMarker(PointDir("nm2")).StartedUtcTicks);
                RefuseTheMarkerWrite("nm2");
            }
            else
                File.WriteAllText(MarkerOf("nm2"), "");
            Directory.CreateDirectory(note);
            Recover();
            for (int i = 0; i < 6; i++)
                Assert.False(ClickLoad("nm2", 10f + 30f * i));
            Assert.Empty(Kept());
            Directory.Delete(note);
            if (markerReadable)
                Directory.Delete(MarkerOf("nm2") + ".tmp");
            else
                File.WriteAllText(MarkerOf("nm2"), marker);
            Assert.True(ClickLoad("nm2", 300f));
            AssertCareerBack("nm2");
        }

        // catches: a marker another program has open for a moment read as a broken one.
        [Fact]
        public void AHeldMarkerIsReadOnceItIsFree()
        {
            CrashedVisit("nm3");
            var held = new FileStream(MarkerOf("nm3"), FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            var release = new System.Threading.Thread(() => { System.Threading.Thread.Sleep(60); held.Dispose(); });
            release.Start();
            RewatchMarker m = RewatchReturnPoint.ReadMarker(PointDir("nm3"));
            release.Join();
            Assert.NotNull(m);
            Assert.Equal(RewatchMarkerPhase.Ready, m.Phase);
        }

        // catches: the only copy of the career deleted because the player renamed the save folder
        // after the crash (or the drive of `saves` was not there at that start).
        [Fact]
        public void ARenamedSaveFolder_TheCopyIsKept()
        {
            string s = CrashedVisit("ren1");
            Directory.Move(s, SaveDir("ren1 mine"));
            var kept = new List<KeyValuePair<string, string>>();
            Assert.Equal(0, RewatchRecoveryAddon.RunRecovery(root, "p2", false, SaveDir, null, kept));
            string own = AssertOneOwnSave("ren1");
            Assert.False(Directory.Exists(s));
            Assert.Equal("REWOUND", InSave("ren1 mine", "persistent.sfs"));
            // Renamed back and played on: the kept copy is never put over it.
            Directory.Move(SaveDir("ren1 mine"), s);
            PlayAnEvening("ren1");
            Assert.Equal(0, Recover("p3"));
            Assert.Equal("EVENING", InSave("ren1", "persistent.sfs"));
            Assert.Equal("The save folder 'ren1' is gone. Your save from before its rewatch is now '" + own + "'.", Assert.Single(kept).Value);
        }

        // The folder is away and nothing can be written: no folder is made in its place, and when it
        // comes back the save waits for its put-back.
        [Fact]
        public void AnAbsentSaveFolder_WithEveryWriteRefused_IsPutBackWhenItReturns()
        {
            string s = CrashedVisit("away1");
            Directory.Move(s, s + ".away");
            RefuseTheMove();
            RefuseTheMarkerWrite("away1");
            Recover();
            Assert.False(Directory.Exists(s));
            Directory.Move(s + ".away", s);
            Assert.False(ClickLoad("away1", 10f));
            Directory.Delete(MarkerOf("away1") + ".tmp");
            Assert.True(ClickLoad("away1", 20f));
            AssertCareerBack("away1");
        }

        // ------------------------------------------------------------------ what decides the put-back (6.4)

        // A power loss leaves a file with its recorded size and date but other bytes, in the save or
        // in the copy: a damaged file, not the player's change, so it does not give the career up.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AFileOfTheRecordedDateWithOtherBytesDoesNotStopThePutBack(bool inTheCopy)
        {
            string s = CrashedVisit("power1");
            string f = inTheCopy ? CopyOf("power1", Craft) : Path.Combine(s, Craft);
            DateTime t = File.GetLastWriteTimeUtc(f);
            File.WriteAllBytes(f, new byte["craftA".Length]);
            File.SetLastWriteTimeUtc(f, t);
            Assert.Equal(1, Recover());
            AssertCareerBack("power1");
            if (inTheCopy)
                Assert.Equal("craftA", InSave("power1", Craft));
            Assert.Contains(logLines, l => l.Contains("recovery: compared folder=power1") && l.Contains(" damagedCopies=1"));
        }

        // catches: 1.0.5 left its marker Restoring after a refused put-back and let the save load, so
        // the evening played since was still overwritten by the first start of this build.
        [Theory]
        [InlineData(2, false)]
        [InlineData(RewatchMarker.RecoveryRuleDates, true)]
        public void A105MarkerWithPlaySinceIsNotPutBack(int rule, bool putBack)
        {
            CrashedVisit("r105");
            RewatchMarker m = RewatchReturnPoint.ReadMarker(PointDir("r105"));
            m.RecoveryRule = rule;
            m.Phase = RewatchMarkerPhase.Restoring;
            RewatchReturnPoint.WriteMarker(PointDir("r105"), m);
            PlayAnEvening("r105");
            Assert.Equal(putBack ? 1 : 0, Recover());
            Assert.Equal(putBack ? "CAREER" : "EVENING", InSave("r105", "persistent.sfs"));
        }

        // A disk too full for the marker (the marker's drive, not the save's): one that already says
        // Restoring needs no write, and a finished put-back that cannot say so drops its marker.
        [Fact]
        public void ARestoringMarkerThatCannotBeWrittenDoesNotStopThePutBack()
        {
            CrashedVisit("full1");
            RewatchMarker m = RewatchReturnPoint.ReadMarker(PointDir("full1"));
            m.Phase = RewatchMarkerPhase.Restoring;
            RewatchReturnPoint.WriteMarker(PointDir("full1"), m);
            RefuseTheMarkerWrite("full1");
            Assert.Equal(1, Recover());
            AssertCareerBack("full1");
            PlayAnEvening("full1");
            Assert.Equal(0, Recover("p3"));
            Assert.Equal("EVENING", InSave("full1", "persistent.sfs"));
            Assert.False(Directory.Exists(PointDir("full1")));
        }

        // P1 on the real files: cut before each step of the put-back, the career file is whole at every
        // cut and is the player's own only when everything else is; the next start finishes.
        [Fact]
        public void CutAtAnyStep_TheCareerFileIsWhole_AndTheNextStartFinishes()
        {
            string[] steps = { Mirror, "persistent.loadmeta", VisitBackup, "persistent.sfs" };
            for (int stop = 0; stop <= steps.Length; stop++)
            {
                string name = "cut" + stop;
                string s = CrashedVisit(name);
                string staging = Path.Combine(s, "Parsek", "RewatchStaging");
                RewatchMarker m = RewatchReturnPoint.ReadMarker(PointDir(name));
                m.Phase = RewatchMarkerPhase.Restoring;
                RewatchReturnPoint.WriteMarker(PointDir(name), m);
                W(Path.Combine(staging, "persistent.sfs"), "CAR"); // a cut inside the staging copy
                for (int k = 0; k < stop; k++)
                    if (steps[k] == VisitBackup) File.Delete(Path.Combine(s, VisitBackup));
                    else File.Copy(CopyOf(name, steps[k]), Path.Combine(s, steps[k]), true);
                Assert.Equal(1, Recover());
                AssertCareerBack(name);
            }
        }

        // ------------------------------------------------------------------ the entry's copy (5.2)

        // WAT-5: a read-only copy made the return point impossible to delete on Windows, and Rewatch
        // stayed greyed.
        [Fact]
        public void ACopyIsNeverReadOnly_AndTheCareerFileCarriesItsDigest()
        {
            string s = SaveDir("ro1");
            W(Path.Combine(s, "persistent.sfs"), "CAREER");
            W(Path.Combine(s, Craft), "craftA");
            File.SetAttributes(Path.Combine(s, Craft), FileAttributes.ReadOnly);
            try
            {
                var marker = new RewatchMarker { SaveFolder = "ro1", ProcessSessionId = "p", StartedUtcTicks = DateTime.UtcNow.Ticks };
                Assert.Null(RewatchReturnPoint.Prepare(s, PointDir("ro1"), marker, null));
                Assert.Equal((FileAttributes)0, File.GetAttributes(CopyOf("ro1", Craft)) & FileAttributes.ReadOnly);
                List<RewatchFileEntry> files = RewatchReturnPoint.ReadMarker(PointDir("ro1")).Files;
                Assert.Equal(RewatchReturnPoint.Sha1Of(Path.Combine(s, "persistent.sfs")),
                    files.Single(f => f.Path == "persistent.sfs").Sha1);
                Assert.Null(files.Single(f => f.Path == "Ships/VAB/A.craft").Sha1);
            }
            finally
            {
                File.SetAttributes(Path.Combine(s, Craft), FileAttributes.Normal);
            }
        }

        // ------------------------------------------------------------------ wiring

        // The patch target exists with this signature in the game's assembly, and the refusal does
        // what stock's own early return does first.
        [Fact]
        public void Wiring_TheMenuGateSitsOnStocksLoadCallback()
        {
            var target = typeof(MainMenu).GetMethod("OnLoadDialogFinished",
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic,
                null, new[] { typeof(string) }, null);
            Assert.NotNull(target);
            string patch = FarWatchSource.Strip(FarWatchSource.Read("Patches", "MainMenuLoadRewatchGatePatch.cs"));
            int ask = patch.IndexOf("RewatchHooks.CallAllowMenuLoad(__0)", StringComparison.Ordinal);
            int unlock = patch.IndexOf("InputLockManager.RemoveControlLock(LoadDialogLockId)", StringComparison.Ordinal);
            Assert.True(ask > 0 && unlock > ask);
            Assert.Equal("loadGameDialog", MainMenuLoadRewatchGatePatch.LoadDialogLockId);
            string addon = FarWatchSource.Strip(FarWatchSource.Read("Controllers", "RewatchRecoveryAddon.cs"));
            Assert.Contains("GameEvents.onGameNewStart.Add(OnGameNewStart)", FarWatchSource.Body(addon, "public void Awake()"));
            Assert.Contains("GameEvents.onGameNewStart.Remove(OnGameNewStart)", FarWatchSource.Body(addon, "public void OnDestroy()"));
        }

        [Fact]
        public void TheWaitingMessageNamesTheFileAndTheLikelyCause()
        {
            var f = RewatchFinish.Of(RewatchFinishResult.Pending);
            f.ProblemPath = "persistent.sfs";
            f.ProblemHeld = true;
            Assert.Equal("'My Career' is still being put back after a rewatch: persistent.sfs is in use by another program. Try again in a moment.",
                RewatchPutBackGate.MessageFor("My Career", f));
            f.ProblemHeld = false;
            Assert.Equal("'My Career' is still being put back after a rewatch: persistent.sfs could not be read or written (is the disk full?). Try again in a moment.",
                RewatchPutBackGate.MessageFor("My Career", f));
            // Another program is named only when one really holds a file.
            f.ProblemPath = null;
            Assert.Equal("'My Career' is still being put back after a rewatch: a file could not be read or written (is the disk full?). Try again in a moment.",
                RewatchPutBackGate.MessageFor("My Career", f));
            Assert.Null(RewatchPutBackGate.MessageFor("My Career", RewatchFinish.Of(RewatchFinishResult.Nothing)));
        }
    }
}
