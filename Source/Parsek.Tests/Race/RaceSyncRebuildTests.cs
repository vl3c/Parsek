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

        public RaceSyncRebuildTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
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
                LastStandingDigest = local != null ? local.LastStandingDigest : RaceSync.DigestNotKnown,
                LoadedSave = memory.LoadedContent == null && !memory.FilesRead, InFlight = inFlight,
                Look = new StandingLook { DisplayName = "Vera", Look = 1, SiteSlot = 2 },
            };
            driver.OnSessionStart(source, clock, withTransport ? transport : null, inputs);
            for (int frame = 0; driver.Step() && frame < frames; frame++)
                Assert.True(frame < 999, "it does not end");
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

        /// <summary>The digest says that a standing was written; that one never reached the folder.</summary>
        [Fact]
        public void WhereTheFolderHasNothing_TheHistoryBeginsAnew()
        {
            transport.Missing = true;
            Share(2);
            LoseDirectory();
            transport.Missing = false;
            Scene();
            Assert.Equal(new[] { "000001.pstd" }, There("standings"));
            AssertSameHistory();
            Assert.DoesNotContain(logLines, l => l.Contains("rebuilt"));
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
            AssertSaid("shared folder: state=Held reason=shared-newer:000003.pstd");
            Assert.Equal(2, Here("standings").Length);
            StartGame();
            Scene();
            AssertSameHistory();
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
