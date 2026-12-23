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
    /// This player's own shared history comes back from the shared folder (multiplayer R3E-29; design 7.2): the
    /// race directory of the save is lost, or older than the folder. Through the driver, over a synced folder in
    /// memory.
    /// </summary>
    [Collection("Sequential")]
    public class RaceSyncRebuildTests : IDisposable
    {
        private static readonly string Me = InMemoryRaceFolder.PlayerId('1');
        private const string Pc = "me";
        private static string Mine => "players/" + Me + "/";

        private readonly List<string> logLines = new List<string>();
        private readonly InMemoryRaceFolder folder = new InMemoryRaceFolder();
        private readonly FakeSyncedStore store = new FakeSyncedStore(SimSchedule.FromSeed(29));
        private readonly FakeClock clock = new FakeClock(new DateTime(2026, 12, 1, 20, 0, 0, DateTimeKind.Utc));
        private readonly FakePublicState.Flight a = new FakePublicState.Flight { Id = "a" };
        private readonly RaceManifest race;
        private FakeRaceTransport transport;
        private FakePublicState source;
        private SyncMemory memory;
        private SyncInputs inputs;
        /// <summary>What the save's SHARED node says.</summary>
        private int through;

        public RaceSyncRebuildTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.ScreenMessageSinkForTesting = (text, seconds) => { };
            RaceGate.Clear(out _);
            RaceFreeze.ResetForTesting();
            store.AddMachine(Pc);
            byte[] raceFile = Encoding.UTF8.GetBytes(InMemoryRaceFolder.CfgText(InMemoryRaceFolder.RaceCfg()));
            store.Write(Pc, "race.cfg", raceFile);
            folder.Files["race.cfg"] = raceFile;
            folder.With("local.cfg", InMemoryRaceFolder.LocalCfg());
            store.Write(Pc, Mine + "player.cfg", Encoding.UTF8.GetBytes(InMemoryRaceFolder.CfgText(InMemoryRaceFolder.PlayerCfg(Me))));
            Assert.True(RaceManifestCodec.TryReadRace(InMemoryRaceFolder.RaceCfg(), out race, out _));
            race.EndRealTime = null;
            StartGame();
            source.Flights.Add(a);
            source.Milestones.Add(new PublicMilestone { MilestoneId = "Kerbin/Orbit", UT = 50, RecordingId = "a" });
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
        private void Scene(bool inFlight = false, int frames = 1000, bool withTransport = true)
        {
            logLines.Clear();
            transport.Sent.Clear();
            ConfigNode node;
            RaceLocal local = null;
            if (RaceSession.TryReadNode(folder, "local.cfg", out node, out _))
                Assert.True(RaceManifestCodec.TryReadLocal(node, out local, out _));
            bool hasRace = folder.Files.ContainsKey("race.cfg");
            var driver = new RaceSyncDriver(folder);
            inputs = new SyncInputs
            {
                PlayerId = Me, RaceId = InMemoryRaceFolder.RaceId, RaceFormat = hasRace ? 1 : 0, Race = hasRace ? race : null, Memory = memory,
                SharedThrough = through,
                LastStandingDigest = local != null ? local.LastStandingDigest : RaceSync.DigestNotKnown,
                LoadedSave = memory.LoadedContent == null && !memory.FilesRead, InFlight = inFlight,
                Look = new StandingLook { DisplayName = "Vera", Look = 1, SiteSlot = 2 },
            };
            driver.OnSessionStart(source, clock, withTransport ? transport : null, inputs);
            for (int frame = 0; driver.Step() && frame < frames; frame++)
                Assert.True(frame < 999, "it does not end");
            driver.Stop();
            through = driver.SharedThrough;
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

        /// <summary>The save on a new PC, its race directory left behind.</summary>
        private void LoseDirectory(bool butLocal = true)
        {
            foreach (string path in folder.Files.Keys.Where(p => !butLocal || p != "local.cfg").ToArray())
                folder.Files.Remove(path);
            StartGame();
        }

        private string[] There(string directory)
        {
            return store.List(Pc, Mine + directory).Select(f => f.Path.Substring((Mine + directory + "/").Length))
                .Where(n => n.IndexOf('/') < 0).OrderBy(n => n, StringComparer.Ordinal).ToArray();
        }

        private string[] Here(string directory)
        {
            string prefix = "own/" + directory + "/";
            return folder.Files.Keys.Where(p => p.StartsWith(prefix)).Select(p => p.Substring(prefix.Length))
                .Where(n => n.IndexOf('/') < 0).OrderBy(n => n, StringComparer.Ordinal).ToArray();
        }

        private void AssertSameHistory()
        {
            Assert.Equal(There("standings"), Here("standings"));
            foreach (string name in Here("standings"))
                Assert.Equal(Shared("standings/" + name), folder.Files["own/standings/" + name]);
            Assert.DoesNotContain(folder.Files.Keys, p => p.StartsWith("incoming/own/"));
        }

        private byte[] Shared(string path)
        {
            byte[] bytes;
            Assert.True(store.TryOpen(Pc, Mine + path, out bytes, out _));
            return bytes;
        }

        private void AssertSaid(string text)
        {
            Assert.True(logLines.Exists(l => l.Contains(text)), text + " is not in:\n" + string.Join("\n", logLines));
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void ALostDirectory_ComesBack_WithItsDates_AndNothingIsSent(bool butLocal)
        {
            Share(4);
            StandingMilestone date = OwnMirror.Scan(folder, Me).Latest.Milestones.Single();
            Assert.Equal(1, date.Since);
            string[] payload = There("payload");
            LoseDirectory(butLocal);
            clock.AdvanceReal(TimeSpan.FromDays(9));
            Scene();
            AssertSaid("[INFO][RaceSync] own mirror rebuilt: standings=4 files=9 through=4");
            AssertSaid("race file put back from the shared folder");
            AssertSameHistory();
            Assert.Equal(payload.Skip(0).Count(), There("payload").Length);
            Assert.Empty(transport.Sent);
            Assert.DoesNotContain(logLines, l => l.Contains("[WARN]") || l.Contains("exported seq="));
            Assert.True(folder.Files.ContainsKey("race.cfg"));

            Share(1);
            Standing next = OwnMirror.Scan(folder, Me).Latest;
            Assert.Equal(5, next.Seq);
            Assert.Equal(4, next.PrevSeq);
            Assert.Equal(1, next.Milestones.Single().Since);
            Assert.Contains(Mine + "standings/000005.pstd", transport.Sent);
        }

        [Fact]
        public void WhileTheFolderIsAway_NothingIsExported()
        {
            Share(3);
            LoseDirectory();
            folder.With("race.cfg", InMemoryRaceFolder.RaceCfg());
            transport.Missing = true;
            Scene();
            AssertSaid("not shared: reason=own-history");
            a.Version++;
            a.EndUT++;
            Scene();
            Scene(inFlight: true);
            Scene(withTransport: false);
            Assert.Empty(Here("standings"));

            transport.Missing = false;
            Scene();
            AssertSaid("own mirror rebuilt: standings=3");
            Assert.Equal(4, There("standings").Length);
            Assert.Equal(1, OwnMirror.Scan(folder, Me).Latest.Milestones.Single().Since);
        }

        /// <summary>
        /// Shared once, and nothing of it is there: the sync program may still bring it, so it is waited for, over
        /// games too, but not for ever.
        /// </summary>
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void WhereTheFolderHasNothing_TheHistoryBeginsAnew_AfterThreeDays(bool butLocal)
        {
            Share(2);
            DeleteShared(1, 2);
            LoseDirectory(butLocal);
            transport.Missing = true;
            clock.AdvanceReal(TimeSpan.FromDays(9));
            Scene();
            transport.Missing = false;
            Scene();
            AssertSaid("not shared: reason=own-history");
            clock.AdvanceReal(TimeSpan.FromDays(2.9));
            StartGame();
            Scene();
            Assert.Empty(There("standings"));
            clock.AdvanceReal(TimeSpan.FromDays(0.2));
            Scene();
            AssertSaid("[WARN][RaceSync] own history does not come any more: through=2 here=0");
            Assert.Equal(new[] { "000001.pstd" }, There("standings"));
            AssertSameHistory();
            // Not waited for once more, in this game or the next one, on the way to the old number.
            StartGame();
            Share(1);
            Assert.Equal(2, There("standings").Length);
            Share(1);
            Assert.Equal(3, There("standings").Length);
            Assert.DoesNotContain("historyAwaitedSince", Encoding.UTF8.GetString(folder.Files["own/index.cfg"]));
        }

        /// <summary>What never was in the folder is not waited for.</summary>
        [Fact]
        public void WhatNeverWentOut_IsNotWaitedFor()
        {
            transport.Missing = true;
            Share(2);
            LoseDirectory();
            transport.Missing = false;
            Scene();
            Assert.Equal(new[] { "000001.pstd" }, There("standings"));
        }

        private Dictionary<string, byte[]> DeleteShared(int first, int last)
        {
            var gone = Enumerable.Range(first, last - first + 1).Select(RaceFileNames.Standing).ToDictionary(n => n, n => Shared("standings/" + n));
            foreach (string name in gone.Keys)
                store.Delete(Pc, Mine + "standings/" + name);
            return gone;
        }

        /// <summary>The number that was given out counts, whatever the save can show of its flights just now.</summary>
        [Theory]
        [InlineData("files-dirty")]
        [InlineData("not-merged")]
        [InlineData("no-trajectory")]
        [InlineData(null)]
        public void WhileTheSaveShowsNoFlight_ANumberIsNotGivenOutTwice(string held)
        {
            Share(5);
            Dictionary<string, byte[]> late = DeleteShared(4, 5);
            LoseDirectory();
            if (held != null)
                source.Held["t1"] = held;
            else
                source.Flights.Clear();
            Scene();
            Assert.Equal(3, Here("standings").Length);
            source.Held.Clear();
            if (held == null)
                source.Flights.Add(a);
            Share(1);
            AssertSaid("not shared: reason=own-history");
            Assert.Equal(3, Here("standings").Length);
            foreach (KeyValuePair<string, byte[]> file in late)
                store.Write(Pc, Mine + "standings/" + file.Key, file.Value);
            Scene();
            AssertSameHistory();
            Assert.Equal(6, OwnMirror.Scan(folder, Me).HighestSeq);
        }

        /// <summary>The save on the new PC may be an older one than the last that was played.</summary>
        [Fact]
        public void AnOlderSaveFirst_ThenTheNewest_StillWaits()
        {
            Share(3);
            double end = a.EndUT;
            int version = a.Version;
            Share(2);
            double newestEnd = a.EndUT;
            int newestVersion = a.Version;
            DeleteShared(4, 5);
            LoseDirectory();
            through = 3;
            a.EndUT = end;
            a.Version = version;
            Scene();
            Assert.Equal(3, Here("standings").Length);
            StartGame();
            through = 5;
            a.EndUT = newestEnd;
            a.Version = newestVersion;
            Scene();
            AssertSaid("not shared: reason=own-history");
            Assert.Equal(3, Here("standings").Length);
        }

        /// <summary>A save that was written before the last share was out learns of it from the folder, at the next visit.</summary>
        [Fact]
        public void ASaveThatIsBehindTheFolder_CatchesUp()
        {
            Share(3);
            through = 2;
            StartGame();
            Scene();
            Assert.Equal(3, through);
            DeleteShared(3, 3);
            LoseDirectory();
            Share(1);
            Assert.Equal(2, There("standings").Length);
            AssertSaid("not shared: reason=own-history");
        }

        /// <summary>The own mirror is whole and only <c>local.cfg</c> is gone, with a flight that was not shared yet.</summary>
        [Fact]
        public void ALostLocalFile_AndANewFlight_AreNotHeld()
        {
            Share(3);
            folder.Files.Remove("local.cfg");
            StartGame();
            Share(1);
            Assert.Equal(4, There("standings").Length);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void TheOwnJoinRecord_ComesBack_IfItIsThisPlayers(bool isAnothers)
        {
            Share(1);
            if (isAnothers)
                store.Write(Pc, Mine + "player.cfg", Encoding.UTF8.GetBytes(InMemoryRaceFolder.CfgText(InMemoryRaceFolder.PlayerCfg(InMemoryRaceFolder.PlayerId('2')))));
            LoseDirectory();
            Scene();
            AssertSaid(isAnothers ? "own file not brought back: file=player.cfg reason=other-player" : "own join record put back from the shared folder");
            Assert.Equal(!isAnothers, folder.Files.ContainsKey("own/player.cfg"));
            Assert.DoesNotContain(folder.Files.Keys, p => p.StartsWith("incoming/own/"));
            Share(1);
            Assert.Equal(2, There("standings").Length);
        }

        /// <summary>A new PC: the sync program brings the player's folder while the game already runs.</summary>
        [Theory]
        [InlineData(0, true)]
        [InlineData(3, true)]
        [InlineData(4, true)]
        [InlineData(0, false)]
        [InlineData(3, false)]
        [InlineData(4, false)]
        public void AFolderThatIsStillArriving_IsWaitedFor(int arrived, bool butLocal)
        {
            Share(3);
            source.Milestones.Add(new PublicMilestone { MilestoneId = "Mun/Landing", UT = 53, RecordingId = "a" });
            Share(2);
            Dictionary<string, byte[]> late = DeleteShared(arrived + 1, 5);
            LoseDirectory(butLocal);
            Scene();
            AssertSaid("not shared: reason=own-history");
            Assert.Equal(arrived, Here("standings").Length);

            // Played on in the meantime, and a new game.
            Share(1);
            StartGame();
            Scene();
            Assert.Equal(arrived, Here("standings").Length);
            Assert.Empty(transport.Sent);

            foreach (KeyValuePair<string, byte[]> file in late)
                store.Write(Pc, Mine + "standings/" + file.Key, file.Value);
            Scene();
            AssertSaid("own mirror rebuilt: standings=" + (5 - arrived));
            AssertSameHistory();
            Standing newest = OwnMirror.Scan(folder, Me).Latest;
            Assert.Equal(6, newest.Seq);
            Assert.Equal(new[] { 1, 4 }, newest.Milestones.Select(m => m.Since).OrderBy(s => s));
            Assert.Equal(0, OwnMirror.Scan(folder, Me).ChainBrokenAt);
        }

        /// <summary>With the own mirror whole, a <c>local.cfg</c> that Settings made anew holds nothing back.</summary>
        [Fact]
        public void ALostLocalFile_WithTheHistoryHere_HoldsNothing()
        {
            Share(3);
            folder.Files.Remove("local.cfg");
            StartGame();
            Scene();
            Share(1);
            Assert.Equal(4, There("standings").Length);
        }

        [Fact]
        public void APlayerWhoNeverShared_IsNotHeldByAFolderThatIsAway()
        {
            transport.Missing = true;
            Scene();
            Assert.Equal(new[] { "000001.pstd" }, Here("standings"));
        }

        [Fact]
        public void AnOlderBackup_GoesOnFromWhatIsInTheFolder()
        {
            Share(2);
            var backup = folder.Files.ToDictionary(f => f.Key, f => f.Value);
            Share(3);
            folder.Files.Clear();
            foreach (KeyValuePair<string, byte[]> file in backup)
                folder.Files[file.Key] = file.Value;
            StartGame();
            Scene();
            AssertSaid("own mirror rebuilt: standings=3");
            AssertSameHistory();
        }

        [Fact]
        public void AChangedOneInTheMiddle_TheGoodOnesBeforeItAreTaken()
        {
            Share(5);
            // Another whole standing of this player under its number: the next one names other bytes.
            Standing third;
            Assert.True(StandingCodec.TryRead(Shared("standings/000003.pstd"), out third, out _));
            third.ShareNote = "changed";
            store.Write(Pc, Mine + "standings/000003.pstd", StandingCodec.Write(third, 1));
            LoseDirectory();
            Scene();
            Assert.Equal(new[] { "000001.pstd", "000002.pstd", "000003.pstd" }, Here("standings"));
            AssertSaid("[WARN][RaceSync] own mirror not rebuilt past: file=000004.pstd reason=other-chain");
            AssertSaid("shared folder: state=Held reason=shared-newer:000005.pstd");
            Assert.Empty(transport.Sent);
            Assert.DoesNotContain(folder.Files.Keys, p => p.StartsWith("incoming/own/"));
        }

        [Theory]
        [InlineData(3)]
        [InlineData(5)]
        public void AHalfArrivedOne_IsWaitedFor(int seq)
        {
            Share(5);
            string path = Mine + "standings/" + RaceFileNames.Standing(seq);
            byte[] whole = Shared("standings/" + RaceFileNames.Standing(seq));
            store.Write(Pc, path, whole.Take(whole.Length / 2).ToArray());
            LoseDirectory();
            Scene();
            Assert.Equal(seq - 1, Here("standings").Length);
            Assert.Empty(transport.Sent);
            store.Write(Pc, path, whole);
            Scene();
            AssertSameHistory();
            AssertSaid("shared folder: state=UpToDate");
        }

        [Fact]
        public void AStandingThatDoesNotComeNow_IsWaitedFor()
        {
            Share(3);
            LoseDirectory();
            transport.Fails[Mine + "standings/000002.pstd"] = "io:IOException";
            Scene();
            Assert.Equal(new[] { "000001.pstd" }, Here("standings"));
            Assert.Empty(transport.Sent);
            transport.Fails.Clear();
            Scene();
            AssertSameHistory();
        }

        [Fact]
        public void CutOffAnywhere_TheNextSceneGoesOn()
        {
            Share(4);
            LoseDirectory();
            transport.PerStep = 1;
            for (int frames = 1; frames < 25; frames += 3)
            {
                Scene(frames: frames);
                Assert.Empty(transport.Sent);
                Assert.DoesNotContain(logLines, l => l.Contains("exported seq="));
            }
            Scene();
            AssertSameHistory();
        }

        [Fact]
        public void APrunedFolder_EveryOneIsTaken()
        {
            Share(30);
            clock.AdvanceReal(TimeSpan.FromDays(4));
            Scene();
            Scene();
            string[] kept = There("standings");
            Assert.Equal(21, kept.Length);
            LoseDirectory();
            Scene();
            AssertSaid("own mirror rebuilt: standings=21");
            AssertSameHistory();
            Assert.Equal(1, OwnMirror.Scan(folder, Me).Latest.Milestones.Single().Since);
        }

        /// <summary>A flight's file that was lost here comes back with the first look, and never holds anything up.</summary>
        [Fact]
        public void TheFlightsFiles_ComeWhereTheyCan()
        {
            Share(2);
            LoseDirectory();
            string lost = There("payload").Last();
            transport.Fails[Mine + "payload/" + lost] = "io:IOException";
            Scene();
            AssertSaid("[WARN][RaceSync] own file not brought back: file=" + lost + " reason=io:IOException");
            AssertSameHistory();
        }

        /// <summary>They are not on this PC until they are opened, which is not done at once.</summary>
        [Fact]
        public void FlightsFilesThatAreKeptOnline_HoldNothingUp()
        {
            Share(2);
            LoseDirectory();
            foreach (string name in There("payload"))
                store.MakePlaceholder(Pc, Mine + "payload/" + name);
            Share(1);
            Assert.Equal(3, There("standings").Length);
            AssertSaid("shared folder: state=UpToDate");
        }

        /// <summary>What a second PC on the same save writes while this one plays is not this game's history.</summary>
        [Fact]
        public void WhatAnotherPcWritesMeanwhile_IsNotTaken()
        {
            Share(2);
            Standing third;
            Assert.True(StandingCodec.TryRead(Shared("standings/000002.pstd"), out third, out _));
            third.Seq = 3;
            third.PrevSeq = 2;
            third.PrevHash = RaceHash.Proof256(Shared("standings/000002.pstd"));
            store.Write(Pc, Mine + "standings/000003.pstd", StandingCodec.Write(third, 1));
            Scene();
            // It is followed by a standing of this game instead (R3E-20).
            Assert.Equal(new[] { "000001.pstd", "000002.pstd", "000004.pstd" }, Here("standings"));
            StartGame();
            Scene();
            Assert.Equal(new[] { "000001.pstd", "000002.pstd", "000004.pstd" }, Here("standings"));
        }

        [Fact]
        public void ARaceFileThatIsHere_IsLeftAlone()
        {
            byte[] mine = folder.Files["race.cfg"];
            Scene();
            Assert.Same(mine, folder.Files["race.cfg"]);
            Assert.DoesNotContain(logLines, l => l.Contains("race file"));
        }
    }
}
