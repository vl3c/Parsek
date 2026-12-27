using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    // Newer play is never overwritten and the career from before the rewatch is never hidden
    // (docs/dev/design-mission-rewatch.md 6.4): the career file says whose world it is, and where
    // two worlds exist the copy becomes a save of its own.
    public partial class RewatchPutBackTests
    {
        // The save the copy became: a folder beside the save, as KSP's Load list reads them.
        private string[] OwnSaves(string name)
        {
            string saves = Path.Combine(tempDir, "saves");
            return Directory.GetDirectories(saves, name + " (before rewatch ????-??-?? ????)*");
        }

        private string AssertOneOwnSave(string name)
        {
            string own = Assert.Single(OwnSaves(name));
            Assert.Equal("CAREER", R(Path.Combine(own, "persistent.sfs")));
            Assert.Equal("CAREER-quick", R(Path.Combine(own, "quicksave.sfs")));
            Assert.Equal("career-events", R(Path.Combine(own, Mirror)));
            Assert.Equal("craftA", R(Path.Combine(own, Craft)));
            Assert.False(Directory.Exists(PointDir(name)));
            Assert.Empty(Kept());
            return Path.GetFileName(own);
        }

        // What a put-back judged by dates replaced: a whole save under its own name, or none.
        private string AssertOneReplaced(string name, string world)
        {
            string kept = Assert.Single(Directory.GetDirectories(Path.Combine(tempDir, "saves"), name + " (after rewatch*"));
            Assert.Matches(@" \(after rewatch \d{4}-\d\d-\d\d \d{4}\)$", kept);
            Assert.Equal(world, R(Path.Combine(kept, "persistent.sfs")));
            return Path.GetFileName(kept);
        }

        private string RecoverKeepingBoth(string name, string process = "p2")
        {
            var kept = new List<KeyValuePair<string, string>>();
            Assert.Equal(0, RewatchRecoveryAddon.RunRecovery(root, process, false, SaveDir, null, kept));
            Assert.Equal(name, Assert.Single(kept).Key);
            return kept[0].Value;
        }

        private RewatchMarker EditMarker(string name, Action<RewatchMarker> edit)
        {
            RewatchMarker m = RewatchReturnPoint.ReadMarker(PointDir(name));
            edit(m);
            RewatchReturnPoint.WriteMarker(PointDir(name), m);
            return m;
        }

        private long VisitOf(string name) => RewatchReturnPoint.ReadMarker(PointDir(name)).StartedUtcTicks;

        // ------------------------------------------------------------------ whose world (T3, T4, T6, T10, T12, T15, T16)

        // catches T10: a week of stock play after a crash in the visit, Parsek removed. Stock carries
        // the Parsek node along unread, so the stamp stays and only the clock goes on.
        [Fact]
        public void PlayedOnWithoutParsek_IsNeverOverwritten_AndTheOldCareerIsASaveOfItsOwn()
        {
            string s = CrashedVisit("My Career");
            string played = Sfs("STOCK-PLAY", 951.64, 101.64000000000001, VisitOf("My Career"));
            W(Path.Combine(s, "persistent.sfs"), played);
            W(Path.Combine(s, "Ships", "VAB", "New.craft"), "new craft");
            string text = RecoverKeepingBoth("My Career");
            string own = AssertOneOwnSave("My Career");
            Assert.Equal(played, File.ReadAllText(Path.Combine(s, "persistent.sfs")));
            Assert.Equal("new craft", InSave("My Career", Path.Combine("Ships", "VAB", "New.craft")));
            Assert.Equal("rewound-events", InSave("My Career", Mirror));
            Assert.Equal("'My Career' was played on after an interrupted rewatch and stays as it is. Your save from before the "
                + "rewatch is now '" + own + "'.", text);
            // What lane MRW-20 reads.
            Assert.Contains(logLines, l => l.Contains("[INFO][Rewatch] recovery: career file folder=My Career world=PlayedOn stamp=")
                && l.Contains(" clockUT=951.64 savedAtUT=101.64000000000001 sameAsCopy=False hasGame=True recoveryRule=4 phase=Ready"));
            Assert.Contains(logLines, l => l.Contains("[INFO][Rewatch] recovery: the copy is a save of its own folder=My Career save="
                + own + " files=6 duplicated=False missing=0"));
            Assert.Contains(logLines, l => l.Contains("[INFO][Rewatch] recovery: skip is final folder=My Career reason=played-on recorded=marker keptAs=- ownSave=" + own));
            // Over for good: the save opens, and no later start touches either of them.
            Assert.True(ClickLoad("My Career", 5f));
            Assert.Equal(0, Recover("p3"));
            Assert.Equal(played, File.ReadAllText(Path.Combine(s, "persistent.sfs")));
            Assert.Single(OwnSaves("My Career"));
        }

        // catches T10 / T15 for a file that carries no stamp: an older build's save, a quicksave
        // from before the rewatch loaded in stock, or a new game under the same name.
        [Theory]
        [InlineData(300.0, null)]
        [InlineData(101.64000000000001, 101.64000000000001)]
        [InlineData(0.0, null)]
        public void ACareerFileWithoutTheVisitsStampIsNeverOverwritten(double clock, double? savedAt)
        {
            string s = CrashedVisit("nostamp");
            W(Path.Combine(s, "persistent.sfs"), Sfs("OTHER", clock, savedAt));
            RecoverKeepingBoth("nostamp");
            AssertOneOwnSave("nostamp");
            Assert.Equal("OTHER", InSave("nostamp", "persistent.sfs"));
        }

        // catches T6: the visit's own leftover with an odd date (a clock set back, a sync tool's
        // dates) taken for the player's own, so the save stayed rewound.
        [Theory]
        [InlineData("persistent.sfs")]
        [InlineData("persistent.loadmeta")]
        public void TheVisitsLeftoverIsPutBackWhateverItsDate(string rel)
        {
            string s = CrashedVisit("odd1");
            File.SetLastWriteTimeUtc(Path.Combine(s, rel), DateTime.UtcNow.AddDays(-3));
            Assert.Equal(1, Recover());
            AssertCareerBack("odd1");
            Assert.Empty(OwnSaves("odd1"));
        }

        // A crash after the career file was swapped in, or before the rewind's first write: only the
        // leftovers are finished.
        [Fact]
        public void ACareerFileThatIsAlreadyBackIsFinished_NotKeptTwice()
        {
            string s = CrashedVisit("back1");
            File.Copy(CopyOf("back1", "persistent.sfs"), Path.Combine(s, "persistent.sfs"), true);
            Assert.Equal(1, Recover());
            AssertCareerBack("back1");
            Assert.Empty(OwnSaves("back1"));
        }

        // A power loss empties or zeroes the file the visit wrote: no play can be in it.
        [Theory]
        [InlineData(0)]
        [InlineData(400)]
        [InlineData(-1)]
        public void ACareerFileWithNoGameInItIsPutBack(int zeros)
        {
            string s = CrashedVisit("power2");
            string p = Path.Combine(s, "persistent.sfs");
            if (zeros < 0) File.Delete(p); else File.WriteAllBytes(p, new byte[zeros]);
            Assert.Equal(1, Recover());
            AssertCareerBack("power2");
        }

        // A file cut in the middle of a write cannot say whose it is: nothing is overwritten.
        [Fact]
        public void ACutCareerFileIsNotOverwritten()
        {
            string s = CrashedVisit("cutfile");
            string p = Path.Combine(s, "persistent.sfs");
            File.WriteAllText(p, File.ReadAllText(p).Substring(0, 60));
            string cut = File.ReadAllText(p);
            RecoverKeepingBoth("cutfile");
            AssertOneOwnSave("cutfile");
            Assert.Equal(cut, File.ReadAllText(p));
        }

        // catches T16: a 1.0.5 marker left Restoring by a refused put-back, then an evening at the
        // Space Center (no new recording, no named save), was overwritten. A marker of the builds
        // between 1.0.5 and the stamp keeps its dates, unless stock moved the clock.
        [Theory]
        [InlineData(0, true, null, true)]
        [InlineData(2, true, null, true)]
        [InlineData(3, true, null, false)]
        [InlineData(0, false, null, false)]
        [InlineData(2, false, null, false)]
        [InlineData(3, false, null, false)]
        [InlineData(3, false, 101.0, true)]
        [InlineData(3, true, 101.0, true)]
        [InlineData(2, false, 101.0, true)]
        [InlineData(3, false, 400.0, false)]
        public void AnOlderBuildsMarkerIsJudgedByWhatThatBuildDid(int rule, bool restoring, double? savedAt, bool kept)
        {
            string s = CrashedVisit("older");
            EditMarker("older", m => { m.RecoveryRule = rule; if (restoring) m.Phase = RewatchMarkerPhase.Restoring; });
            W(Path.Combine(s, "persistent.sfs"), Sfs("UNSTAMPED", 300.0, savedAt));
            if (!kept)
            {
                Assert.Equal(1, Recover());
                AssertCareerBack("older");
                AssertOneReplaced("older", "UNSTAMPED");
                return;
            }
            RecoverKeepingBoth("older");
            AssertOneOwnSave("older");
            Assert.Equal("UNSTAMPED", InSave("older", "persistent.sfs"));
        }

        // ------------------------------------------------------------------ an older marker's put-back destroys nothing

        private const string StockCraft = "Ships/VAB/Stock week.craft";

        // A crash in a rewatch of an older build, then a week of stock play with Parsek removed: the
        // file carries nothing that tells it from the visit's own leftover.
        private string PlayedAWeekOverAnOlderMarker(string name, int rule)
        {
            string s = CrashedVisit(name);
            EditMarker(name, m => m.RecoveryRule = rule);
            W(Path.Combine(s, "persistent.sfs"), Sfs("WEEK", 90000.0));
            W(Path.Combine(s, "quicksave.sfs"), "WEEK-quick");
            W(Path.Combine(s, StockCraft), "week craft");
            W(Path.Combine(s, Craft), "week edit of A");
            return s;
        }

        // catches: the week overwritten and deleted with no copy anywhere.
        [Theory]
        [InlineData(0)]
        [InlineData(2)]
        [InlineData(3)]
        public void AnOlderMarkersPutBackKeepsTheWorldItReplaces(int rule)
        {
            PlayedAWeekOverAnOlderMarker("week", rule);
            var folders = new List<string>();
            var kept = new List<KeyValuePair<string, string>>();
            Assert.Equal(1, RewatchRecoveryAddon.RunRecovery(root, "p2", false, SaveDir, folders, kept));
            AssertCareerBack("week");
            Assert.Equal("craftA", InSave("week", Craft));
            string after = AssertOneReplaced("week", "WEEK");
            Assert.Equal("WEEK-quick", InSave(after, "quicksave.sfs"));
            Assert.Equal("week craft", InSave(after, StockCraft));
            Assert.Equal("week edit of A", InSave(after, Craft));
            Assert.Equal("r1", InSave(after, Path.Combine("Parsek", "Recordings", "r1.prec")));
            // One message for this save, not two.
            Assert.Empty(folders);
            Assert.Equal("'week' was put back as it was before the rewatch. What it held until now is kept as the save '"
                + after + "', in case you had played on.", Assert.Single(kept).Value);
            Assert.Empty(OwnSaves("week"));
            Assert.Equal(0, Recover("p3"));
            AssertOneReplaced("week", "WEEK");
        }

        // catches: one refused rename of the finished copy (a scanner reads a file that was just written, and Windows
        // renames no folder then) that leaves the save waiting for the player's next click.
        [Fact]
        public void AShortHoldOfTheFinishedCopy_IsWaitedOut()
        {
            PlayedAWeekOverAnOlderMarker("scan1", 2);
            int refused = 0;
            RewatchOwnSave.StepForTesting = step => { if (step == "rename-duplicate" && refused++ < 3) throw new UnauthorizedAccessException("in use"); };
            Assert.Equal(1, Recover());
            AssertCareerBack("scan1");
            AssertOneReplaced("scan1", "WEEK");
        }

        // The hold outlasts the wait: nothing is lost or changed, and the next click on Load puts the save back.
        [Fact]
        public void ALongHoldOfTheFinishedCopy_LosesNothing_AndTheNextClickPutsTheSaveBack()
        {
            string s = PlayedAWeekOverAnOlderMarker("scan2", 2);
            RewatchOwnSave.StepForTesting = step => { if (step == "rename-duplicate") throw new UnauthorizedAccessException("in use"); };
            Assert.Equal(0, Recover());
            Assert.Equal("WEEK", InSave("scan2", "persistent.sfs"));
            Assert.Equal("week craft", InSave("scan2", StockCraft));
            Assert.Equal(new[] { s }, Directory.GetDirectories(Path.Combine(tempDir, "saves")));
            RewatchOwnSave.StepForTesting = null;
            Assert.True(ClickLoad("scan2", 10f));
            AssertCareerBack("scan2");
            AssertOneReplaced("scan2", "WEEK");
        }

        // This build's marker needs no such copy: its career file says that it is the visit's leftover.
        [Fact]
        public void APlainCrashOfThisBuildMakesNoExtraSave()
        {
            CrashedVisit("plain");
            var folders = new List<string>();
            Assert.Equal(1, Recover("p2", folders));
            Assert.Equal(new[] { "plain" }, folders.ToArray());
            Assert.Equal(new[] { SaveDir("plain") }, Directory.GetDirectories(Path.Combine(tempDir, "saves")));
        }

        // The disk refuses the extra copy: the put-back does not start, and the last try, which
        // needs no room, keeps both saves.
        [Fact]
        public void WhenTheReplacedWorldCannotBeKept_NothingIsPutBackOverIt()
        {
            string s = PlayedAWeekOverAnOlderMarker("nokeep", 2);
            RewatchOwnSave.StepForTesting = step => { if (step.StartsWith("duplicate:quicksave")) throw new IOException("disk full"); };
            Assert.Equal(0, Recover());
            for (int i = 0; i < 3; i++)
                Assert.False(ClickLoad("nokeep", 10f + 30f * i));
            Assert.Equal("'nokeep' is still being put back after a rewatch: quicksave.sfs could not be read or written (is the disk full?). "
                + "Try again in a moment.", screen.Last());
            Assert.Equal("WEEK", InSave("nokeep", "persistent.sfs"));
            Assert.Equal("WEEK-quick", InSave("nokeep", "quicksave.sfs"));
            Assert.Equal("week craft", InSave("nokeep", StockCraft));
            Assert.Equal(new[] { s }, Directory.GetDirectories(Path.Combine(tempDir, "saves")));
            Assert.False(ClickLoad("nokeep", 100f));
            Assert.Equal("'nokeep' could not be put back as it was before the rewatch. It loads as it is now. Your save from before is now '"
                + AssertOneOwnSave("nokeep") + "'.", screen.Last());
            Assert.True(ClickLoad("nokeep", 101f));
            Assert.Equal("WEEK", InSave("nokeep", "persistent.sfs"));
        }

        // catches: the first refused try left the older marker Restoring, and the next click read that as
        // an evening played after 1.0.5's own refused put-back. Tried again, it is still one extra save.
        [Theory]
        [InlineData(0)]
        [InlineData(2)]
        [InlineData(3)]
        public void AnOlderMarkersPutBackRefusedByAHeldFileGoesOnAtTheNextClick(int rule)
        {
            PlayedAWeekOverAnOlderMarker("oldheld", rule);
            Block("oldheld", "persistent.loadmeta");
            Assert.Equal(0, Recover());
            Assert.False(ClickLoad("oldheld", 10f));
            Assert.Equal("WEEK", InSave("oldheld", "persistent.sfs"));
            Unblock("oldheld", "persistent.loadmeta");
            Assert.True(ClickLoad("oldheld", 12f));
            AssertCareerBack("oldheld");
            Assert.Contains(AssertOneReplaced("oldheld", "WEEK"), screen.Last());
            Assert.Empty(OwnSaves("oldheld"));
        }

        // Refused, then Parsek removed again and the save played on: the extra save is not of that play.
        [Fact]
        public void AnOlderMarkersRefusedPutBack_PlayedOnAfterIt_KeepsBoth()
        {
            string s = PlayedAWeekOverAnOlderMarker("oldmore", 2);
            Block("oldmore", "persistent.loadmeta");
            Assert.Equal(0, Recover());
            Unblock("oldmore", "persistent.loadmeta");
            W(Path.Combine(s, "persistent.sfs"), Sfs("MORE", 95000.0));
            Assert.Equal(0, Recover("p3"));
            Assert.Equal("MORE", InSave("oldmore", "persistent.sfs"));
            AssertOneOwnSave("oldmore");
            AssertOneReplaced("oldmore", "WEEK");
        }

        // A power loss inside the extra copy leaves half of one, which is no save.
        [Fact]
        public void AHalfMadeExtraCopyIsMadeAgain()
        {
            PlayedAWeekOverAnOlderMarker("oldcut", 2);
            RewatchOwnSave.StepForTesting = step =>
            {
                if (step != "rename-duplicate") return;
                RewatchOwnSave.StepForTesting = null;
                CopyTree(Directory.GetDirectories(Path.Combine(tempDir, "saves"), "*.unfinished").Single(), Path.Combine(tempDir, "half"));
                throw new IOException("stopped");
            };
            Assert.Equal(0, Recover());
            string half = SaveDir(RewatchOwnSave.NameFor("oldcut", VisitOf("oldcut")).Replace("before", "after") + ".unfinished");
            CopyTree(Path.Combine(tempDir, "half"), half);
            W(Path.Combine(half, "stale.sfs"), "stale");
            Assert.Equal(1, Recover("p3"));
            AssertCareerBack("oldcut");
            string after = AssertOneReplaced("oldcut", "WEEK");
            Assert.Equal("(gone)", InSave(after, "stale.sfs"));
        }

        // catches: "was played on" said of a save that only crashed inside 1.0.5's own put-back.
        [Fact]
        public void ACutPutBackOf105IsNotCalledPlayedOn()
        {
            string s = CrashedVisit("cut105");
            EditMarker("cut105", m => { m.RecoveryRule = 2; m.Phase = RewatchMarkerPhase.Restoring; });
            W(Path.Combine(s, "persistent.sfs"), Sfs("REWOUND", 101.64));
            string text = RecoverKeepingBoth("cut105");
            Assert.Equal("'cut105' could not be put back as it was before the rewatch. It loads as it is now. Your save from before is now '"
                + AssertOneOwnSave("cut105") + "'.", text);
            Assert.DoesNotContain(logLines, l => l.Contains("folder=cut105") && l.Contains("played on"));
        }

        // An older marker cut in its put-back after the career file: still finished.
        [Fact]
        public void A105MarkerWhoseCareerIsAlreadyBackIsFinished()
        {
            string s = CrashedVisit("older2");
            EditMarker("older2", m => { m.RecoveryRule = 2; m.Phase = RewatchMarkerPhase.Restoring; });
            File.Copy(CopyOf("older2", "persistent.sfs"), Path.Combine(s, "persistent.sfs"), true);
            Assert.Equal(1, Recover());
            AssertCareerBack("older2");
        }

        // catches T12: a brace in the folder's name becomes a bracket in the marker, so the folder read
        // as gone although it is there.
        [Fact]
        public void ABraceInTheSaveFoldersNameDoesNotHideIt()
        {
            CrashedVisit("Kerbal {test}");
            Assert.NotEqual("Kerbal {test}", RewatchReturnPoint.ReadMarker(PointDir("Kerbal {test}")).SaveFolder);
            Assert.Equal(1, Recover());
            AssertCareerBack("Kerbal {test}");
        }

        // catches T3: a second KSP put the save back under the first one's running rewatch, whose next
        // save was then the career for good.
        [Fact]
        public void ASaveInARewatchOfAnotherRunningGameIsLeftAlone_AndClosedHere()
        {
            CrashedVisit("two1");
            RewatchSession.ResetForTesting();
            RewatchPutBackGate.RealtimeForTesting = () => 1f;
            using (new FileStream(Path.Combine(PointDir("two1"), "in-use.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
            {
                Assert.Equal(0, Recover());
                Assert.Equal("REWOUND", InSave("two1", "persistent.sfs"));
                // Never a last try: the other game's visit is not over.
                for (int i = 0; i < 6; i++)
                    Assert.False(ClickLoad("two1", 10f + 60f * i));
                Assert.Equal("REWOUND", InSave("two1", "persistent.sfs"));
                Assert.Equal("CAREER", R(CopyOf("two1", "persistent.sfs")));
                Assert.Equal("'two1' is being rewatched in another running KSP. Leave the rewatch there first, or end that KSP in Task Manager if it hangs.", screen.Last());
            }
            // That game crashed: its file is free, and the save is put back.
            Assert.True(ClickLoad("two1", 500f));
            AssertCareerBack("two1");
        }

        // catches: that game left its rewatch normally, which put the save back and deleted the return
        // point: the clicks here were refused with a false message, and the give-up wrote a note into
        // the healthy save, or named a kept copy that does not exist.
        [Theory]
        [InlineData("menu")]
        [InlineData("scene")]
        [InlineData("new-game")]
        public void TheOtherGameLeftNormally_NothingIsPendingAnyMore(string how)
        {
            string s = CrashedVisit("two2");
            RewatchSession.ResetForTesting();
            RewatchPutBackGate.RealtimeForTesting = () => 1f;
            using (new FileStream(Path.Combine(PointDir("two2"), "in-use.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
            {
                Assert.Equal(0, Recover());
                for (int i = 0; i < 4; i++)
                    Assert.False(ClickLoad("two2", 10f + 60f * i));
            }
            // The other game lets its own lock go before it deletes the return point (RewatchReturnPoint.Discard);
            // Windows deletes no folder with an open file in it.
            Assert.True(RewatchReturnPoint.Restore(s, PointDir("two2"), "Return restore").Ok);
            Assert.False(Directory.Exists(PointDir("two2")));
            screen.Clear();
            RewatchPutBackGate.RealtimeForTesting = () => 600f;
            if (how == "menu")
                Assert.True(RewatchHooks.CallAllowMenuLoad("two2"));
            else if (how == "scene")
                Assert.True(RewatchPutBackGate.AllowSceneLoad("SPACECENTER", "two2"));
            else
                RewatchPutBackGate.OnNewGameStarted("two2");
            RewatchPutBackGate.TickNotice();
            Assert.Empty(screen);
            Assert.False(RewatchPutBackGate.IsWaiting("two2"));
            AssertCareerBack("two2");
            Assert.False(File.Exists(UndatedNote("two2")));
            Assert.Empty(Kept());
        }

        // catches: clicks refused for the other game's sake counted as tries, so once it was gone the
        // first held file ended the wait and the save went back without it.
        [Fact]
        public void RefusalsForTheOtherGamesSakeAreNoTries()
        {
            CrashedVisit("two3");
            Block("two3", "persistent.loadmeta");
            RewatchSession.ResetForTesting();
            RewatchPutBackGate.RealtimeForTesting = () => 1f;
            using (new FileStream(Path.Combine(PointDir("two3"), "in-use.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
            {
                Recover();
                for (int i = 0; i < 5; i++)
                    Assert.False(ClickLoad("two3", 10f + 60f * i));
            }
            for (int i = 0; i < 3; i++)
                Assert.False(ClickLoad("two3", 500f + 30f * i));
            Assert.Equal("REWOUND", InSave("two3", "persistent.sfs"));
            Assert.Contains(logLines, l => l.Contains("Load refused folder=two3 from=menu-load try=1 file=persistent.loadmeta "));
            Assert.True(ClickLoad("two3", 561f));
            Assert.Equal("CAREER", InSave("two3", "persistent.sfs"));
        }

        // ------------------------------------------------------------------ this session's own failed put-back

        // catches: after a failed put-back in the rewatch's own session only a restart tried again, and
        // a Load click let stock rewrite the save before the scene gate refused it.
        [Fact]
        public void ALoadClickTriesTheSessionsOwnFailedPutBackAgain()
        {
            RewatchSession.SetStateForTesting(RewatchState.Rewinding, "t", "r");
            RewatchSession.RealtimeForTesting = () => 1f;
            bool ok = false;
            RewatchSession.RestoreForTesting = () => new RewatchReturnPoint.RestoreOutcome
            {
                Ok = ok, Verified = ok, Restored = ok ? 3 : 0, ProblemPath = "persistent.loadmeta", ProblemHeld = true, Problem = "files-refused",
            };
            RewatchSession.AllowSceneLoad("TRACKSTATION");
            for (int i = 0; i < 4; i++) RewatchSession.Tick();
            Assert.Equal(RewatchState.Restoring, RewatchSession.State);
            screen.Clear();
            Assert.False(RewatchHooks.CallAllowMenuLoad("any save"));
            Assert.EndsWith("persistent.loadmeta is in use by another program. Try again in a moment.", Assert.Single(screen));
            Assert.Equal(RewatchState.Restoring, RewatchSession.State);
            ok = true;
            Assert.True(RewatchHooks.CallAllowMenuLoad("any save"));
            Assert.Equal(RewatchState.Idle, RewatchSession.State);
            Assert.Equal(RewatchPutBackGate.RecoveryMessage, screen.Last());
            Assert.True(RewatchSession.AllowSceneLoad("SPACECENTER"));
        }

        // ------------------------------------------------------------------ the rule itself

        private static RewatchCareerWorld Classify(int rule, RewatchMarkerPhase phase, long stamp, double clock, double savedAt,
            bool same = false, bool game = true) =>
            RewatchRecovery.ClassifyCareerFile(new RewatchCareerFacts
            { HasGame = game, SameAsCopy = same, VisitStamp = stamp, ClockUT = clock, SavedAtUT = savedAt }, rule, phase, 77);

        // The table of design 6.4 for a marker of this build (the visit started at 77).
        [Theory]
        [InlineData(77L, 100.0, 100.0, false, (int)RewatchCareerWorld.TheVisits)]
        [InlineData(77L, 100.02, 100.0, false, (int)RewatchCareerWorld.PlayedOn)]
        [InlineData(77L, 90.0, 100.0, false, (int)RewatchCareerWorld.PlayedOn)]
        [InlineData(77L, 100.0, double.NaN, false, (int)RewatchCareerWorld.PlayedOn)]
        [InlineData(77L, double.NaN, 100.0, false, (int)RewatchCareerWorld.PlayedOn)]
        [InlineData(78L, 100.0, 100.0, false, (int)RewatchCareerWorld.PlayedOn)]
        [InlineData(0L, 100.0, 100.0, false, (int)RewatchCareerWorld.PlayedOn)]
        [InlineData(0L, 100.0, 100.0, true, (int)RewatchCareerWorld.AlreadyBack)]
        public void TheCareerFileSaysWhoseItIs(long stamp, double clock, double savedAt, bool same, int world)
        {
            foreach (RewatchMarkerPhase phase in new[] { RewatchMarkerPhase.Ready, RewatchMarkerPhase.Restoring })
                Assert.Equal((RewatchCareerWorld)world, Classify(RewatchMarker.CurrentRecoveryRule, phase, stamp, clock, savedAt, same));
            Assert.Equal(RewatchCareerWorld.ByDates, Classify(RewatchMarker.CurrentRecoveryRule, RewatchMarkerPhase.Ready, 0, double.NaN, double.NaN, game: false));
        }

        // P3: the rule on real saves: a visit's file as the game writes it, and the same file played on
        // in stock (the reinstall-gap fixture is one Parsek left at 351.64 and stock at 951.64).
        [Theory]
        [InlineData("duna-direct-landing-recorded", (int)RewatchCareerWorld.TheVisits)]
        [InlineData("station-phasing-recorded", (int)RewatchCareerWorld.TheVisits)]
        [InlineData("mci-reinstall-gap", (int)RewatchCareerWorld.PlayedOn)]
        public void TheRuleOnRealSaveFiles(string fixture, int stamped)
        {
            ConfigNode save = FixtureCorpus.LoadTextNode(Path.Combine(FixtureCorpus.HarnessSavesRoot(), fixture, "persistent.sfs"));
            string dir = SaveDir("real");
            Directory.CreateDirectory(dir);
            save.Save(Path.Combine(dir, "persistent.sfs"));
            Assert.Equal(RewatchCareerWorld.PlayedOn, ClassifyFile(dir));
            RewatchVisitStamp.Write(SavedAtUTStamp.FindParsekScenarioNode(save.GetNode("GAME")), 77);
            save.Save(Path.Combine(dir, "persistent.sfs"));
            Assert.Equal((RewatchCareerWorld)stamped, ClassifyFile(dir));
        }

        private static RewatchCareerWorld ClassifyFile(string dir) => RewatchRecovery.ClassifyCareerFile(
            RewatchReturnPoint.ReadCareerFacts(dir, false), RewatchMarker.CurrentRecoveryRule, RewatchMarkerPhase.Ready, 77);

        // ------------------------------------------------------------------ the stamp

        // Only the rewound world carries it: not the entry save, nothing after the put-back, no
        // normal play.
        [Theory]
        [InlineData((int)RewatchState.Idle, false)]
        [InlineData((int)RewatchState.Preparing, false)]
        [InlineData((int)RewatchState.Rewinding, true)]
        [InlineData((int)RewatchState.Entering, true)]
        [InlineData((int)RewatchState.Watching, true)]
        [InlineData((int)RewatchState.Ending, true)]
        [InlineData((int)RewatchState.Restoring, true)]
        [InlineData((int)RewatchState.Returning, false)]
        public void TheStampIsWrittenOnlyInTheRewoundWorld(int state, bool stamped)
        {
            Assert.Equal(stamped, RewatchDecisions.IsRewoundWorld((RewatchState)state));
            // What every save asks (RewatchHooks): the running visit's start in those states, then nothing.
            RewatchSession.SetStateForTesting((RewatchState)state, "t", "r");
            typeof(RewatchSession).GetField("visitStartedUtcTicks",
                System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic).SetValue(null, 77L);
            Assert.Equal(stamped ? 77L : 0L, RewatchHooks.CallVisitStampTicks());
            RewatchSession.ResetForTesting();
            RewatchSession.SetStateForTesting(RewatchState.Watching, "t", "r");
            Assert.Equal(0L, RewatchHooks.CallVisitStampTicks());
        }

        [Fact]
        public void TheStampRoundTrips_AndNoVisitRemovesIt()
        {
            var node = new ConfigNode("SCENARIO");
            RewatchVisitStamp.Write(node, 0);
            Assert.False(node.HasValue(RewatchVisitStamp.Key));
            Assert.Equal(0, RewatchVisitStamp.Read(node));
            RewatchVisitStamp.Write(node, 639019876543210000L);
            RewatchVisitStamp.Write(node, 639019876543210001L);
            Assert.Equal(new[] { "639019876543210001" }, node.GetValues(RewatchVisitStamp.Key));
            Assert.Equal(639019876543210001L, RewatchVisitStamp.Read(node));
            // A stale one (carried into a plain rewind's file) goes with the next write.
            RewatchVisitStamp.Write(node, 0);
            Assert.False(node.HasValue(RewatchVisitStamp.Key));
            Assert.Equal(0, RewatchHooks.CallVisitStampTicks());
        }

        // Both writers of the visit's persistent.sfs stamp it, and the rewind's file, whose Parsek node
        // is the career's, also gets its own clock; without it the leftover would read as played on.
        [Fact]
        public void Wiring_BothWritersOfTheRewoundWorldStampIt()
        {
            string save = FarWatchSource.Body(FarWatchSource.Strip(FarWatchSource.Read("Controllers", "ParsekScenario.cs")),
                "public override void OnSave(");
            Assert.Contains("SavedAtUTStamp.Write(node", save);
            Assert.True(save.IndexOf("SavedAtUTStamp.Write(node", StringComparison.Ordinal)
                < save.IndexOf("RewatchVisitStamp.Write(node, RewatchHooks.CallVisitStampTicks())", StringComparison.Ordinal));
            string rewind = FarWatchSource.Body(FarWatchSource.Strip(FarWatchSource.Read("Rewind", "RewindLauncher.PersistentWrite.cs")),
                "internal static bool WriteRewindGameAsPersistent(");
            int splice = rewind.IndexOf("SpliceLiveParsekScenarioNode(", StringComparison.Ordinal);
            int stamp = rewind.IndexOf("RewatchVisitStamp.Write(targetParsekNode, rewatchVisit)", StringComparison.Ordinal);
            int clock = rewind.IndexOf("SavedAtUTStamp.Write(targetParsekNode, game.flightState.universalTime)", StringComparison.Ordinal);
            int write = rewind.IndexOf("GamePersistence.SaveGame(", StringComparison.Ordinal);
            Assert.True(splice > 0 && stamp > splice && clock > stamp && write > clock);
        }

        // ------------------------------------------------------------------ the copy as a save of its own

        [Fact]
        public void TheOwnSavesName_IsTheVisitsStart_AndNeverATakenOne()
        {
            Assert.Equal("My Career (before rewatch 2026-12-22 0433)",
                RewatchOwnSave.NameFor("My Career", new DateTime(2026, 12, 22, 4, 33, 59)));
            string s = CrashedVisit("taken");
            string first = SaveDir(RewatchOwnSave.NameFor("taken", VisitOf("taken")));
            W(Path.Combine(first, "persistent.sfs"), "somebody's");
            W(Path.Combine(s, "persistent.sfs"), Sfs("OTHER", 9.0));
            Assert.EndsWith("'" + Path.GetFileName(first) + " 2'.", RecoverKeepingBoth("taken"));
            Assert.Equal("somebody's", R(Path.Combine(first, "persistent.sfs")));
            Assert.Equal("CAREER", R(Path.Combine(first + " 2", "persistent.sfs")));
        }

        private static void CopyTree(string from, string to)
        {
            Directory.CreateDirectory(to);
            foreach (string d in Directory.GetDirectories(from, "*", SearchOption.AllDirectories))
                Directory.CreateDirectory(to + d.Substring(from.Length));
            foreach (string f in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
            {
                // The running game's lock: nobody holds it in what a crash leaves.
                if (Path.GetFileName(f) == RewatchInUseLock.FileName) continue;
                File.Copy(f, to + f.Substring(from.Length), true);
                File.SetLastWriteTimeUtc(to + f.Substring(from.Length), File.GetLastWriteTimeUtc(f));
            }
        }

        // The game stops before each step of keeping both, by a rename and by a duplicate (`saves` on
        // another drive): at every cut the played save is untouched and the old career is whole in at
        // least one place, and the next start ends with exactly one save of its own.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void CutAtAnyStepOfKeepingBoth_NothingIsLost_AndTheNextStartEndsWithOneSave(bool otherDrive)
        {
            CrashedVisit("cutb");
            W(Path.Combine(SaveDir("cutb"), "persistent.sfs"), Sfs("PLAYED", 9000.0, 101.64000000000001, VisitOf("cutb")));
            string saves = Path.Combine(tempDir, "saves"), cuts = tempDir + "_cuts";
            var names = new List<string>();
            Action<string> cut = step =>
            {
                string at = Path.Combine(cuts, names.Count.ToString());
                names.Add(step);
                CopyTree(saves, Path.Combine(at, "saves"));
                CopyTree(root, Path.Combine(at, "Rewatch"));
                if (otherDrive && step == "rename") throw new IOException("another drive");
            };
            try
            {
                cut("before the mark");
                RewatchOwnSave.StepForTesting = cut;
                RecoverKeepingBoth("cutb");
                RewatchOwnSave.StepForTesting = null;
                cut("after the last step");
                AssertOneOwnSave("cutb");
                Assert.Equal(otherDrive ? 12 : 5, names.Count);
                for (int i = 0; i < names.Count; i++)
                {
                    string at = Path.Combine(cuts, i.ToString()), cutSaves = Path.Combine(at, "saves"), cutRoot = Path.Combine(at, "Rewatch");
                    string copy = Path.Combine(cutRoot, "cutb", "copy", "persistent.sfs");
                    string[] own = Directory.GetDirectories(cutSaves, "cutb (before*").Where(d => !d.EndsWith(".unfinished")).ToArray();
                    Assert.True(R(copy) == "CAREER" || own.Any(d => R(Path.Combine(d, "persistent.sfs")) == "CAREER"), names[i]);
                    for (int start = 0; start < 2; start++)
                        Assert.Equal(0, RewatchRecoveryAddon.RunRecovery(cutRoot, "next" + start, false, f => Path.Combine(cutSaves, f)));
                    Assert.Equal("PLAYED", R(Path.Combine(cutSaves, "cutb", "persistent.sfs")));
                    string only = Assert.Single(Directory.GetDirectories(cutSaves, "cutb (before*"));
                    Assert.Equal("CAREER", R(Path.Combine(only, "persistent.sfs")));
                    Assert.Equal("craftA", R(Path.Combine(only, Craft)));
                    Assert.Equal("r1", R(Path.Combine(only, "Parsek", "Recordings", "r1.prec")));
                    Assert.False(Directory.Exists(Path.Combine(cutRoot, "cutb")), names[i]);
                }
            }
            finally
            {
                try { Directory.Delete(cuts, true); } catch (Exception) { }
            }
        }

        // catches: a copy with files gone or cut called a whole save without a word.
        [Theory]
        [InlineData(1, "Ships/VAB/A.craft")]
        [InlineData(2, "Parsek/Recordings/r1.prec and 1 more file")]
        [InlineData(3, "Parsek/Recordings/r1.prec and 2 more files")]
        public void ACopyWithMissingFilesSaysSo(int gone, string but)
        {
            string s = CrashedVisit("holes");
            File.Delete(CopyOf("holes", Craft));
            if (gone > 1) File.WriteAllText(CopyOf("holes", Path.Combine("Parsek", "Recordings", "r1.prec")), "longer than listed");
            if (gone > 2) File.Delete(CopyOf("holes", "quicksave.sfs"));
            W(Path.Combine(s, "persistent.sfs"), Sfs("PLAYED", 9000.0));
            string text = RecoverKeepingBoth("holes");
            string own = Path.GetFileName(Assert.Single(OwnSaves("holes")));
            Assert.EndsWith("Your save from before the rewatch is now '" + own + "', but for " + but + ".", text);
            Assert.Contains(logLines, l => l.Contains("[WARN][Rewatch] recovery: the copy misses files folder=holes missing=" + gone)
                && l.Contains("Ships/VAB/A.craft"));
        }

        // The disk refuses the duplicate too (full): the copy is kept as before, whole, and said.
        [Fact]
        public void WhenNoSaveCanBeMade_TheCopyIsKeptAsBefore()
        {
            CrashedVisit("full2");
            W(Path.Combine(SaveDir("full2"), "persistent.sfs"), Sfs("PLAYED", 9000.0));
            RewatchOwnSave.StepForTesting = step => { if (step != "rename-duplicate") throw new IOException("disk full"); };
            string text = RecoverKeepingBoth("full2");
            Assert.Empty(Directory.GetDirectories(Path.Combine(tempDir, "saves"), "full2 (*"));
            Assert.Equal("CAREER", R(Path.Combine(Assert.Single(Kept()), "copy", "persistent.sfs")));
            Assert.Contains("GameData/Parsek/PluginData/RewatchKept/", text);
            Assert.Equal("PLAYED", InSave("full2", "persistent.sfs"));
        }

        // The lock is let go wherever the return point goes away, and a new visit takes it again.
        [Fact]
        public void TheLockLivesAsLongAsTheReturnPoint()
        {
            string s = CrashedVisit("lock1");
            string file = Path.Combine(PointDir("lock1"), RewatchInUseLock.FileName);
            Assert.Throws<IOException>(() => new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None));
            Assert.False(RewatchInUseLock.IsHeldByAnotherGame(Path.Combine(PointDir("lock1"), "..", "lock1")));
            Assert.True(RewatchReturnPoint.Restore(s, PointDir("lock1"), "Return restore").Ok);
            Assert.False(Directory.Exists(PointDir("lock1")));
            CrashedVisit("lock2");
            Assert.False(RewatchInUseLock.IsHeldByAnotherGame(PointDir("lock1")));
        }

        [Fact]
        public void TheTextsNameTheNewSave()
        {
            string Text(RewatchFinishResult result, RewatchKeepReason why, string file = null) => RewatchPutBackGate.MessageFor("A",
                new RewatchFinish { Result = result, Reason = why, OwnSave = "A (before rewatch 2026-12-22 0433)", ProblemPath = file });
            const string own = "'A (before rewatch 2026-12-22 0433)'.";
            Assert.Equal("'A' could not be put back as it was before the rewatch. It loads as it is now. Your save from before is now " + own,
                Text(RewatchFinishResult.KeptBoth, RewatchKeepReason.CouldNotPutBack));
            Assert.Equal("The save folder 'A' is gone. Your save from before its rewatch is now " + own,
                Text(RewatchFinishResult.KeptBoth, RewatchKeepReason.FolderGone));
            Assert.Equal("Your old 'A' from before its rewatch is now " + own,
                Text(RewatchFinishResult.KeptBoth, RewatchKeepReason.OldSaveOnly));
            Assert.Equal("'A' was put back as it was before the rewatch, but for x.craft. A full copy is now the save " + own,
                Text(RewatchFinishResult.PutBackPartly, RewatchKeepReason.CouldNotPutBack, "x.craft"));
        }
    }
}
