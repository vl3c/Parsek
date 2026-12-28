using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Parsek.Tests.Generators;
using Parsek.Tests.Race.Sim;
using Xunit;

namespace Parsek.Tests.Race
{
    /// <summary>
    /// The deletion of this player's old shared files (multiplayer R3E-21; design 6.3): when, in which order,
    /// and what is still known of a standing that is gone. Through the driver, over a synced folder in memory.
    /// </summary>
    [Collection("Sequential")]
    public class RaceSyncPruneTests : IDisposable
    {
        private static readonly string Me = InMemoryRaceFolder.PlayerId('1');
        private const string Pc = "me";
        private static string Mine => "players/" + Me + "/";

        private readonly List<string> logLines = new List<string>();
        private readonly InMemoryRaceFolder folder = new InMemoryRaceFolder().With("local.cfg", InMemoryRaceFolder.LocalCfg());
        private readonly FakeSyncedStore store = new FakeSyncedStore(SimSchedule.FromSeed(21));
        private readonly FakeClock clock = new FakeClock(new DateTime(2026, 12, 1, 20, 0, 0, DateTimeKind.Utc));
        private readonly FakePublicState.Flight a = new FakePublicState.Flight { Id = "a" };
        private readonly RaceManifest race;
        private FakeRaceTransport transport;
        private FakePublicState source;
        private SyncMemory memory;

        public RaceSyncPruneTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.ScreenMessageSinkForTesting = (text, seconds) => { };
            RaceGate.Clear(out _);
            RaceFreeze.ResetForTesting();
            store.AddMachine(Pc);
            store.Write(Pc, "race.cfg", Encoding.UTF8.GetBytes(InMemoryRaceFolder.CfgText(InMemoryRaceFolder.RaceCfg())));
            store.Write(Pc, Mine + "player.cfg", Encoding.UTF8.GetBytes(InMemoryRaceFolder.CfgText(InMemoryRaceFolder.PlayerCfg(Me))));
            Assert.True(RaceManifestCodec.TryReadRace(InMemoryRaceFolder.RaceCfg(), out race, out _));
            race.EndRealTime = null;
            StartGame();
            source.Flights.Add(a);
        }

        public void Dispose()
        {
            RaceFreeze.ResetForTesting();
            RaceGate.Clear(out _);
            SettledSceneNotices.Clear();
            ParsekLog.ResetTestOverrides();
        }

        private void StartGame()
        {
            memory = new SyncMemory();
            var before = source;
            source = new FakePublicState(memory.Files, before != null ? before.Flights.ToArray() : new FakePublicState.Flight[0]);
            if (before != null)
                source.Milestones.AddRange(before.Milestones);
            transport = new FakeRaceTransport(store, Pc, folder);
        }

        /// <summary>One scene, stayed in until everything is done.</summary>
        private void Scene(bool loadedSave = false, bool leaves = false, bool inFlight = false)
        {
            logLines.Clear();
            transport.Deleted.Clear();
            var driver = new RaceSyncDriver(folder);
            driver.OnSessionStart(source, clock, transport, new SyncInputs
            {
                PlayerId = Me, RaceId = InMemoryRaceFolder.RaceId, RaceFormat = 1, Race = race, Memory = memory, LoadedSave = loadedSave, InFlight = leaves || inFlight,
                Look = new StandingLook { DisplayName = "Vera", Look = 1, SiteSlot = 2 },
            });
            for (int frame = 0; driver.Step(); frame++)
                Assert.True(frame < 1000, "it does not end");
            if (leaves)
                driver.Leave(60000);
            driver.Stop();
        }

        /// <summary>So many shares, one an hour: the flight is flown on each time.</summary>
        private void Share(int count)
        {
            for (int i = 0; i < count; i++)
            {
                a.Version++;
                a.EndUT++;
                clock.AdvanceReal(TimeSpan.FromHours(1));
                Scene();
            }
        }

        private void DaysLater(double days)
        {
            clock.AdvanceReal(TimeSpan.FromDays(days));
        }

        private string[] There(string directory)
        {
            return store.List(Pc, Mine + directory).Select(f => f.Path.Substring((Mine + directory + "/").Length))
                .Where(n => n.IndexOf('/') < 0).ToArray();
        }

        private string[] Here(string directory)
        {
            string prefix = "own/" + directory + "/";
            return folder.Files.Keys.Where(p => p.StartsWith(prefix)).Select(p => p.Substring(prefix.Length))
                .Where(n => n.IndexOf('/') < 0).OrderBy(n => n, StringComparer.Ordinal).ToArray();
        }

        private static string[] Names(IEnumerable<int> seqs)
        {
            return seqs.Select(RaceFileNames.Standing).ToArray();
        }

        /// <summary>The same files in both places, and for each of the last three standings two files of the flight and one of the mission.</summary>
        private void AssertKept(int withFiles, IEnumerable<int> standings)
        {
            Assert.Equal(Names(standings), There("standings"));
            Assert.Equal(withFiles * 2, There("payload").Length);
            foreach (string directory in new[] { "standings", "payload", "payload/trees" })
                Assert.Equal(There(directory).OrderBy(n => n, StringComparer.Ordinal), Here(directory));
            foreach (string seq in There("standings").Reverse().Take(3))
            {
                Standing s;
                Assert.True(StandingCodec.TryRead(folder.Files["own/standings/" + seq], out s, out _));
                Assert.Contains(RaceFileNames.Payload("a", s.Recordings[0].Prec, ".prec"), There("payload"));
                Assert.Contains(RaceFileNames.Payload("a", s.Recordings[0].Ghost, "_ghost.craft"), There("payload"));
                Assert.Contains(RaceFileNames.Payload("t1", s.Trees[0].Hash, ".cfg"), There("payload/trees"));
            }
        }

        private Standing Newest()
        {
            return OwnMirror.Scan(folder, Me).Latest;
        }

        [Fact]
        public void WhatIsOfNoUse_GoesAfterThreeDays_ThereAndHere()
        {
            Share(24);
            DaysLater(2);
            Scene();
            AssertKept(24, Enumerable.Range(1, 24));
            Assert.Empty(transport.Deleted);

            DaysLater(1.1);
            Scene();
            AssertKept(3, Enumerable.Range(5, 20));
            Assert.Contains(logLines, l => l.Contains("[RaceSync] deleting old shared files: standings=4 others="));
            Assert.Contains(Mine + "player.cfg", store.List(Pc, "").Select(f => f.Path));

            // Nothing of it comes back, in this game or in the next.
            transport.Sent.Clear();
            Scene();
            StartGame();
            Scene(loadedSave: true);
            AssertKept(3, Enumerable.Range(5, 20));
            Assert.Empty(transport.Sent);
            Share(1);
            Assert.Equal(25, Newest().Seq);
            Assert.DoesNotContain(logLines, l => l.Contains("[WARN]"));
        }

        /// <summary>From the files, on every visit of the save again (R6-03).</summary>
        [Fact]
        public void AfterTheEnd_TheFinalBoardGoesByTheOwnStandingFromBeforeIt()
        {
            source.Milestones.Add(new PublicMilestone { MilestoneId = "Mun/Orbit", UT = a.EndUT - 1, RecordingId = "a" });
            Share(2);
            Assert.DoesNotContain(logLines, l => l.Contains("Final board"));
            race.EndRealTime = clock.UtcNow.AddMinutes(1);
            source.Milestones.Add(new PublicMilestone { MilestoneId = "Mun/Landing", UT = a.EndUT - 1, RecordingId = "a" });
            Share(2);
            string final = "[RaceBoard] Final board: winners=" + Me + " cutoffs=" + Me + ":2 held Mun/Orbit=" + Me + "@";
            Assert.Contains(logLines, l => l.Contains(final) && !l.Contains("Mun/Landing"));
            StartGame();
            Scene(loadedSave: true);
            Assert.Contains(logLines, l => l.Contains(final) && !l.Contains("Mun/Landing"));
        }

        [Fact]
        public void TheLastStandingBeforeTheEnd_StaysForGood_WithItsFiles()
        {
            Share(6);
            race.EndRealTime = clock.UtcNow.AddMinutes(1);
            Share(24);
            DaysLater(30);
            Scene();
            Scene();
            AssertKept(4, new[] { 6 }.Concat(Enumerable.Range(11, 20)));
        }

        /// <summary>
        /// A date that was away for a long time (an older save was played on) comes back with the number it first had,
        /// also when no standing is left that lists it: another one could be later than a rival's.
        /// </summary>
        [Fact]
        public void ADateThatComesBack_KeepsItsNumber()
        {
            source.Milestones.Add(new PublicMilestone { MilestoneId = "Kerbin/Orbit", UT = 50, RecordingId = "a" });
            Share(2);
            Assert.Equal(1, Newest().Milestones.Single().Since);
            source.Milestones.Clear();
            Share(25);
            DaysLater(4);
            Scene();
            Assert.Equal(Names(Enumerable.Range(8, 20)), Here("standings"));

            StartGame();
            source.Milestones.Add(new PublicMilestone { MilestoneId = "Kerbin/Orbit", UT = 50, RecordingId = "a" });
            Share(1);
            Assert.Equal(1, Newest().Milestones.Single().Since);
        }

        /// <summary>The own notes are held by another program for a moment: they are the only ones that know the date's number.</summary>
        [Theory]
        [InlineData(1)]
        [InlineData(3)]
        public void NotesThatDoNotOpen_AreNotWrittenAnew(int scenes)
        {
            source.Milestones.Add(new PublicMilestone { MilestoneId = "Kerbin/Orbit", UT = 50, RecordingId = "a" });
            Share(2);
            source.Milestones.Clear();
            Share(25);
            DaysLater(4);
            Scene();
            byte[] notes = folder.Files["own/index.cfg"];

            StartGame();
            source.Milestones.Add(new PublicMilestone { MilestoneId = "Kerbin/Orbit", UT = 50, RecordingId = "a" });
            folder.FailReadOf = "own/index.cfg";
            DaysLater(4);
            Share(scenes);
            Assert.Contains(logLines, l => l.Contains("not shared: reason=own-index:io:IOException"));
            Assert.Same(notes, folder.Files["own/index.cfg"]);
            Assert.Equal(27, Newest().Seq);
            Assert.Empty(transport.Deleted);

            folder.FailReadOf = null;
            Share(1);
            Assert.Equal(28, Newest().Seq);
            Assert.Equal(1, Newest().Milestones.Single().Since);
            Assert.Equal(28, StandingSeqThere());
        }

        private int StandingSeqThere()
        {
            return OwnMirror.GivenOut(There("standings"), new List<string>()).Last();
        }

        /// <summary>The rivals see no standing that is not in the folder, so it does not count at the end here either.</summary>
        [Fact]
        public void AStandingThatDidNotGoOut_DoesNotCountAtTheEnd()
        {
            Share(2);
            race.EndRealTime = clock.UtcNow.AddHours(2);
            transport.Missing = true;
            source.Milestones.Add(new PublicMilestone { MilestoneId = "Mun/Landing", UT = 53, RecordingId = "a" });
            Share(1);
            DaysLater(1);
            StartGame();
            Scene();
            // The first look after the end writes that the third one counts, which goes out with it.
            Assert.Equal(4, Newest().Seq);
            Assert.Equal(3, Newest().Counts.Share.Seq);
            Assert.DoesNotContain("Mun/Landing", memory.Final.Board.HoldersText());
            Assert.Equal(2, memory.Final.Board.Players.Single().BeforeEnd.Seq);
            transport.Missing = false;
            Scene();
            Scene();
            Assert.Contains("Mun/Landing", memory.Final.Board.HoldersText());
        }

        /// <summary>
        /// The own last standing from before the end is still here when the race ends: the result is told once, with it.
        /// </summary>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void TheResult_IsNotToldBeforeTheOwnLastStandingIsOut(bool folderIsAway)
        {
            var said = new List<string>();
            ParsekLog.TestSinkForTesting = line => { logLines.Add(line); said.Add(line); };
            Share(1);
            race.EndRealTime = clock.UtcNow.AddHours(2);
            clock.AdvanceReal(TimeSpan.FromHours(1));
            source.Milestones.Add(new PublicMilestone { MilestoneId = "Mun/Landing", UT = 53, RecordingId = "a" });
            a.Version++;
            a.EndUT++;
            transport.Missing = folderIsAway;
            Scene(inFlight: true);
            Assert.Equal(2, Newest().Seq);
            clock.AdvanceReal(TimeSpan.FromHours(folderIsAway ? 12 : 2));
            transport.Missing = false;
            if (folderIsAway)
                StartGame();
            Scene();
            Scene();
            Assert.Contains("Mun/Landing", memory.Final.Board.HoldersText());
            Assert.Single(said, l => l.Contains("The game has ended: "));
            Assert.DoesNotContain(said, l => l.Contains("A late share"));
        }

        /// <summary>What cannot go out may never do: the result is told by what the others have.</summary>
        [Theory]
        [InlineData("held")]
        [InlineData("held-file")]
        [InlineData("other-bytes")]
        public void TheResult_IsTold_WhenTheOwnLastStandingCannotGoOut(string why)
        {
            var said = new List<string>();
            ParsekLog.TestSinkForTesting = said.Add;
            Share(1);
            race.EndRealTime = clock.UtcNow.AddHours(5);
            source.Milestones.Add(new PublicMilestone { MilestoneId = "Mun/Landing", UT = 53, RecordingId = "a" });
            clock.AdvanceReal(TimeSpan.FromHours(1));
            a.Version++;
            a.EndUT++;
            Scene(inFlight: true);
            string file = RaceFileNames.Payload("a", Newest().Recordings[0].Prec, RaceFileNames.TrajectorySuffix);
            if (why == "other-bytes")
                store.Write(Pc, Mine + "standings/000002.pstd", folder.Files["own/standings/000001.pstd"]);
            else
                transport.Fails[Mine + (why == "held" ? "standings/000002.pstd" : "payload/" + file)] = "io:IOException";
            DaysLater(1);
            // The first look finds out that it does not go.
            Scene();
            Scene();
            Scene();
            Assert.Single(said, l => l.Contains("The game has ended: "));
        }

        /// <summary>Its flights were all shared once, so it is a look, though no standing is left that has them.</summary>
        [Fact]
        public void AnOlderSave_FromTheTimeOfADeletedStanding_StillTakesNothingBack()
        {
            Share(1);
            double end = a.EndUT;
            int version = a.Version;
            source.Flights.Add(new FakePublicState.Flight { Id = "b", Tree = "t2" });
            Share(24);
            DaysLater(4);
            Scene();
            Assert.DoesNotContain(RaceFileNames.Standing(1), Here("standings"));

            StartGame();
            source.Flights.RemoveAt(1);
            a.EndUT = end;
            a.Version = version;
            Scene(loadedSave: true);
            Assert.Contains(logLines, l => l.Contains("not shared: reason=withdrawal"));
            Assert.Equal(25, Newest().Seq);
        }

        [Fact]
        public void WhileAnythingIsNotOut_NothingIsDeleted()
        {
            transport.Missing = true;
            Share(30);
            DaysLater(5);
            Scene();
            Assert.Equal(30, Here("standings").Length);

            transport.Missing = false;
            Scene();
            AssertKept(30, Enumerable.Range(1, 30));
            DaysLater(3);
            Scene();
            AssertKept(3, Enumerable.Range(11, 20));
        }

        /// <summary>The flight as it was: its files are shared again after two days, and then have their three days anew.</summary>
        [Fact]
        public void AFileThatIsOfUseAgain_GetsItsWholeTimeAnew()
        {
            Share(1);
            string first = There("payload")[0];
            int version = a.Version;
            Share(4);
            int newest = a.Version;
            DaysLater(2);
            a.Version = version;
            a.EndUT++;
            Scene();
            Assert.Contains(first, There("payload"));
            a.Version = newest;
            Share(3);
            DaysLater(2);
            Scene();
            Assert.Contains(first, There("payload"));
            DaysLater(1.5);
            Scene();
            Assert.DoesNotContain(first, There("payload"));
        }

        [Fact]
        public void AFileThatCannotBeDeletedThere_StaysHereToo_AndIsTriedAgain()
        {
            Share(24);
            DaysLater(4);
            transport.Fails[Mine + "standings/000002.pstd"] = "io:UnauthorizedAccessException";
            foreach (bool isNews in new[] { true, false })
            {
                Scene();
                Assert.Equal(Names(new[] { 2 }.Concat(Enumerable.Range(5, 20))), There("standings"));
                Assert.Equal(There("standings"), Here("standings"));
                Assert.Equal(isNews, logLines.Any(l => l.Contains("[WARN][RaceSync] old shared file not deleted: file=000002.pstd")));
            }
            transport.Fails.Clear();
            Scene();
            AssertKept(3, Enumerable.Range(5, 20));
        }

        /// <summary>A game that ends between the two deletions of a file: the next one finds it here alone.</summary>
        [Fact]
        public void AFileThatIsGoneThere_GoesHereToo()
        {
            Share(24);
            DaysLater(4);
            store.Delete(Pc, Mine + "standings/000002.pstd");
            StartGame();
            Scene(loadedSave: true);
            AssertKept(3, Enumerable.Range(5, 20));
            Assert.DoesNotContain(Mine + "standings/000002.pstd", transport.Deleted);
        }

        /// <summary>The notes keep what no standing says any more, so they come first.</summary>
        [Fact]
        public void WithoutTheNotesOnTheDisk_NothingIsDeleted()
        {
            Share(24);
            DaysLater(4);
            folder.FailWriteTo = RacePaths.OwnIndex;
            Scene();
            AssertKept(24, Enumerable.Range(1, 24));
            folder.FailWriteTo = null;
            Scene();
            AssertKept(3, Enumerable.Range(5, 20));
        }

        [Theory]
        [InlineData("own/standings/000023.pstd", false)]
        [InlineData("own/standings/000012.pstd", true)]
        [InlineData("own/standings/000002.pstd", false)]
        public void AStandingThatDoesNotRead_AndCouldDecide_KeepsEverything(string damaged, bool ended)
        {
            Share(8);
            if (ended)
                race.EndRealTime = clock.UtcNow.AddMinutes(1);
            Share(16);
            folder.With(damaged, "not a standing");
            DaysLater(4);
            StartGame();
            Scene(loadedSave: true);
            bool decides = !damaged.Contains("000002");
            Assert.Equal(decides ? 24 : 20, There("standings").Length);
            Assert.Equal(decides, transport.Deleted.Count == 0);
        }

        [Fact]
        public void WithoutTheRacesRules_OrOnTheWayToTheMainMenu_NothingIsDeleted()
        {
            Share(24);
            DaysLater(4);
            Scene(leaves: true);
            Assert.Empty(transport.Deleted);
            var driver = new RaceSyncDriver(folder);
            driver.OnSessionStart(source, clock, transport, new SyncInputs
            {
                PlayerId = Me, RaceId = InMemoryRaceFolder.RaceId, RaceFormat = 1, Memory = memory,
                Look = new StandingLook { DisplayName = "Vera", Look = 1, SiteSlot = 2 },
            });
            while (driver.Step())
            {
            }
            driver.Stop();
            Assert.Empty(transport.Deleted);
        }

        [Fact]
        public void ACopyThatWasCutOff_GoesToo_AndNobodyElsesFileDoes()
        {
            Share(2);
            foreach (string name in new[] { "standings/000009.pstd.parsek-part", "payload/a.0123456789abcdef.prec.parsek-part", "payload/trees/t9.0123456789abcdef.cfg",
                "standings/000001 (1).pstd", "standings/999999999.pstd", "payload/notes.txt" })
                store.Write(Pc, Mine + name, new byte[] { 1 });
            store.Write(Pc, "players/p_other/standings/000001.pstd", new byte[] { 1 });
            Scene();
            DaysLater(3.1);
            Scene();
            Assert.Equal(new[] { Mine + "payload/a.0123456789abcdef.prec.parsek-part", Mine + "payload/trees/t9.0123456789abcdef.cfg", Mine + "standings/000009.pstd.parsek-part" },
                transport.Deleted.OrderBy(p => p, StringComparer.Ordinal));
            Assert.Equal(4, There("standings").Length);
        }

        /// <summary>A clock that was a year ahead for an evening must not keep the files for a year.</summary>
        [Fact]
        public void AClockThatWasAhead_CountsFromWhenItIsRight()
        {
            DateTime now = clock.UtcNow;
            clock.AdvanceReal(TimeSpan.FromDays(365));
            Share(24);
            clock.SetUtc(now.AddDays(1));
            Scene();
            Share(1);
            Assert.Empty(transport.Deleted);
            DaysLater(3.1);
            Scene();
            Assert.Equal(20, There("standings").Length);
        }

        [Fact]
        public void TheOwnNotes_ReadBackAsTheyWere()
        {
            var files = new OwnMirrorIndex();
            DateTime now = clock.UtcNow;
            Assert.True(files.NoteUnkept(new[] { "000001.pstd", "000002.pstd.parsek-part" }, now));
            Assert.False(files.NoteUnkept(new[] { "000001.pstd", "000002.pstd.parsek-part" }, now.AddDays(1)));
            var s = new Standing { Seq = 7 };
            s.Recordings.Add(new StandingRecording { Id = "a", EndUT = 0.1 + 0.2 });
            s.Milestones.Add(new StandingMilestone { MilestoneId = "Mun/Landing", UT = 1.1, RecordingId = "a", Since = 3 });
            s.Milestones.Add(new StandingMilestone { MilestoneId = "RecordsSpeed", UT = 2, RecordingId = "", Since = 2 });
            files.History.Add(s);
            s.Recordings[0] = new StandingRecording { Id = "a", EndUT = 9 };
            files.History.Add(s);

            Assert.False(files.HasAwaitedFor(TimeSpan.Zero, now.AddDays(9)));
            Assert.True(files.BeginAwaiting(now.AddDays(5)));
            Assert.True(files.BeginAwaiting(now));
            Assert.False(files.BeginAwaiting(now.AddDays(1)));

            byte[] bytes;
            Assert.True(files.TryWrite(out bytes, out _));
            var read = new OwnMirrorIndex();
            Assert.True(read.TryRead(bytes, out _));
            Assert.True(read.HasAwaitedFor(TimeSpan.FromDays(3), now.AddDays(3)));
            Assert.False(read.HasAwaitedFor(TimeSpan.FromDays(3), now.AddDays(2.9)));
            Assert.Equal(new[] { 0.1 + 0.2, 9 }, read.History.Flights["a"].OrderBy(e => e));
            Assert.Equal(files.History.FirstShared.OrderBy(d => d.Key), read.History.FirstShared.OrderBy(d => d.Key));
            Assert.Equal(new[] { "000001.pstd", "000002.pstd.parsek-part" }, read.UnkeptFor(TimeSpan.FromDays(3), now.AddDays(3)));
            Assert.Empty(read.UnkeptFor(TimeSpan.FromDays(3), now.AddDays(2.9)));
            byte[] again;
            Assert.True(read.TryWrite(out again, out _));
            Assert.Equal(bytes, again);

            // An update that makes other files from the same flights starts anew with the files, not with what was shared.
            var other = new OwnMirrorIndex();
            Assert.False(other.TryRead(Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(bytes).Replace("indexVersion = 1", "indexVersion = 2")), out _));
            Assert.Equal(2, other.History.Flights["a"].Count);
            Assert.Empty(other.UnkeptFor(TimeSpan.Zero, now.AddDays(9)));
        }
    }
}
