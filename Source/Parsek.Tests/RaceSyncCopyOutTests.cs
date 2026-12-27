using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.Tests.Generators;
using Parsek.Tests.Race.Sim;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The copy of the own standings to the shared folder (multiplayer R3E-16; design 6.3, 7.5): in which
    /// order, what is never written over, what holds it, and what a run that is cut off leaves. It runs
    /// through the driver, over a synced folder in memory.
    /// </summary>
    [Collection("Sequential")]
    public class RaceSyncCopyOutTests : IDisposable
    {
        private static readonly string Me = InMemoryRaceFolder.PlayerId('1');
        private const string Pc = "me";
        private static string Mine => "players/" + Me + "/";
        private static readonly DateTime Eight = new DateTime(2026, 12, 22, 20, 0, 0, DateTimeKind.Utc);

        private readonly List<string> logLines = new List<string>();
        private readonly InMemoryRaceFolder folder = new InMemoryRaceFolder().With("local.cfg", InMemoryRaceFolder.LocalCfg());
        private readonly FakeSyncedStore store = new FakeSyncedStore(SimSchedule.FromSeed(16));
        private readonly FakeClock clock = new FakeClock(Eight);
        private readonly FakePublicState.Flight a = new FakePublicState.Flight { Id = "a" };
        private readonly FakePublicState.Flight b = new FakePublicState.Flight { Id = "b", Tree = "t2" };
        private readonly FakePublicState.Flight c = new FakePublicState.Flight { Id = "c", Tree = "t3" };
        private FakeRaceTransport transport;
        private FakePublicState source;
        private SyncMemory memory;

        public RaceSyncCopyOutTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            RaceGate.Clear(out _);
            RaceFreeze.ResetForTesting();
            store.AddMachine(Pc);
            folder.With("own/player.cfg", InMemoryRaceFolder.PlayerCfg(Me));
            Put("race.cfg", InMemoryRaceFolder.RaceCfg());
            Put(Mine + "player.cfg", InMemoryRaceFolder.PlayerCfg(Me));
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

        private void Put(string path, ConfigNode node)
        {
            store.Write(Pc, path, System.Text.Encoding.UTF8.GetBytes(InMemoryRaceFolder.CfgText(node)));
        }

        private void StartGame()
        {
            memory = new SyncMemory();
            source = new FakePublicState(memory.Files, source != null ? source.Flights.ToArray() : new FakePublicState.Flight[0]);
            transport = new FakeRaceTransport(store, Pc, folder) { Missing = transport != null && transport.Missing };
        }

        private RaceSyncDriver Begin(bool loadedSave = false)
        {
            logLines.Clear();
            transport.Sent.Clear();
            transport.Compared.Clear();
            ConfigNode node;
            RaceLocal local;
            Assert.True(RaceCfgText.TryParse(folder.Files["local.cfg"], out node, out _));
            RaceManifestCodec.TryReadLocal(node, out local, out _);
            var driver = new RaceSyncDriver(folder);
            driver.OnSessionStart(source, clock, transport, new SyncInputs
            {
                PlayerId = Me, RaceId = InMemoryRaceFolder.RaceId, RaceFormat = 1, Memory = memory, LoadedSave = loadedSave,
                Look = new StandingLook { DisplayName = "Vera", Look = 1, SiteSlot = 2 }, LastStandingDigest = local.LastStandingDigest,
            });
            return driver;
        }

        /// <summary>One scene, stayed in until everything is done.</summary>
        private void Session(bool loadedSave = false)
        {
            RaceSyncDriver driver = Begin(loadedSave);
            for (int frame = 0; driver.Step(); frame++)
                Assert.True(frame < 1000, "it does not end");
            driver.Stop();
            AssertSharedIsSound();
        }

        private byte[] SharedBytes(string path)
        {
            byte[] bytes;
            string reason;
            Assert.True(store.TryOpen(Pc, path, out bytes, out reason), path + ": " + reason);
            return bytes;
        }

        private string[] SharedStandings()
        {
            return store.List(Pc, Mine + "standings").Select(f => f.Path.Substring((Mine + "standings/").Length)).ToArray();
        }

        /// <summary>Whatever is there: every file a standing names is there too, as it is proven.</summary>
        private void AssertSharedIsSound()
        {
            foreach (string name in SharedStandings())
            {
                Standing s;
                string reason;
                if (!StandingCodec.TryRead(SharedBytes(Mine + "standings/" + name), out s, out reason))
                    continue;
                foreach (StandingRecording rec in s.Recordings)
                {
                    Assert.Equal(rec.Prec, RaceHash.Name64(SharedBytes(Mine + "payload/" + RaceFileNames.Payload(rec.Id, rec.Prec, ".prec"))));
                    Assert.Equal(rec.Ghost, RaceHash.Name64(SharedBytes(Mine + "payload/" + RaceFileNames.Payload(rec.Id, rec.Ghost, "_ghost.craft"))));
                }
                foreach (StandingTree tree in s.Trees)
                    Assert.Equal(tree.Proof, RaceHash.Proof256(SharedBytes(Mine + "payload/trees/" + RaceFileNames.Payload(tree.Id, tree.Hash, ".cfg"))));
            }
        }

        private string[] SentKinds()
        {
            return transport.Sent.Select(p => p.EndsWith(".pstd") ? p.Substring(p.Length - 11, 6) : p.Contains("/trees/") ? "tree" : "payload").ToArray();
        }

        private void AssertState(string said)
        {
            Assert.Contains(logLines, l => l.Contains("[RaceSync] shared folder: state=" + said));
        }

        private int Warnings()
        {
            return logLines.Count(l => l.Contains("[WARN]"));
        }

        // ------------------------------------------------------------------ the order

        [Fact]
        public void TheFirstShare_GoesOutWithItsFilesFirst_AndIsNotSentAgain()
        {
            source.Flights.Add(b);
            Session();
            Assert.Equal(new[] { "payload", "payload", "payload", "payload", "tree", "tree", "000001" }, SentKinds());
            Assert.Contains(logLines, l => l.Contains("[INFO][RaceSync] copied out seq=1 files=6 of=6"));
            AssertState("UpToDate left=0");
            Assert.Equal(folder.Files["own/standings/000001.pstd"], SharedBytes(Mine + "standings/000001.pstd"));

            Session();
            Assert.Empty(transport.Sent);
            Assert.DoesNotContain(logLines, l => l.Contains("shared folder: state="));
            StartGame();
            Session();
            Assert.Empty(transport.Sent);
            Assert.Empty(transport.Compared);
            AssertState("UpToDate left=0");

            source.Flights.Add(c);
            Session();
            Assert.Equal(new[] { "payload", "payload", "tree", "000002" }, SentKinds());
            Assert.Contains(logLines, l => l.Contains("copied out seq=2 files=3 of=9"));
        }

        [Fact]
        public void AFolderThatWasAway_GetsEverythingOldestFirst()
        {
            transport.Missing = true;
            Session();
            AssertState("Offline reason=offline left=1");
            Assert.Equal(1, Warnings());
            a.Version = 2;
            Session();
            source.Flights.Add(b);
            Session();
            // Said once for as long as it lasts, over scenes.
            Assert.Equal(0, Warnings());
            Assert.Equal(new[] { 1, 2, 3 }, OwnMirror.Scan(folder, Me).Standings.Keys);
            Assert.Empty(SharedStandings());

            transport.Missing = false;
            Session();
            Assert.Equal(new[] { "payload", "payload", "tree", "000001", "payload", "payload", "tree", "000002", "payload", "payload", "tree", "000003" },
                SentKinds());
            AssertState("UpToDate left=0");
        }

        [Fact]
        public void WhereverItIsCutOff_WhatIsThereIsWhole_AndTheNextGameSendsTheRest()
        {
            transport.Missing = true;
            Session();
            source.Flights.Add(b);
            Session();
            transport.Missing = false;
            string[] all = null;
            // Requests: five to ask, three files, the import's list of the players and the standing, three files and the next standing.
            for (int frames = 0; frames <= 15; frames++)
            {
                foreach (string path in store.List(Pc, Mine + "payload").Concat(store.List(Pc, Mine + "standings")).Select(f => f.Path).ToArray())
                    store.Delete(Pc, path);
                byte[] index = folder.Files["own/index.cfg"];
                StartGame();
                transport.PerStep = 1;
                RaceSyncDriver driver = Begin();
                for (int i = 0; i < frames; i++)
                {
                    driver.Step();
                    AssertSharedIsSound();
                }
                driver.Stop();
                Assert.False(transport.HasWork);
                Assert.False(driver.Step());
                Assert.Equal(frames < 10 ? 0 : frames < 14 ? 1 : 2, SharedStandings().Length);

                // The game was killed before it could note what is out, or it was not.
                if (frames % 2 == 0)
                    folder.Files["own/index.cfg"] = index;
                StartGame();
                Session();
                Assert.Equal(new[] { "000001.pstd", "000002.pstd" }, SharedStandings());
                string[] now = store.List(Pc, "").Select(f => f.Path).ToArray();
                Assert.Equal(all = all ?? now, now);
                folder.Files["own/index.cfg"] = index;
            }
        }

        [Fact]
        public void AnOlderStandingWhoseFilesAreGone_IsPassedOver()
        {
            transport.Missing = true;
            Session();
            string old = folder.Files.Keys.Single(p => p.EndsWith(".prec"));
            a.Version = 2;
            Session();
            folder.Files.Remove(old);
            transport.Missing = false;
            Session();
            Assert.Equal(new[] { "000002.pstd" }, SharedStandings());
            Assert.Contains(logLines, l => l.Contains("[WARN][RaceSync] standing passed over: seq=1 file=" + old.Substring("own/payload/".Length) + " reason=not-found"));
            AssertState("UpToDate left=0");
            Session();
            Assert.Equal(0, Warnings());
            Assert.Empty(transport.Sent);
        }

        [Theory]
        [InlineData(".prec")]
        [InlineData(".cfg")]
        public void AnOwnFileWithOtherBytes_IsNotSent_AndIsMadeAgain(string suffix)
        {
            transport.Missing = true;
            Session();
            string path = folder.Files.Keys.Single(p => p.StartsWith("own/payload/") && p.EndsWith(suffix));
            byte[] good = folder.Files[path];
            folder.Files[path] = new byte[good.Length];
            transport.Missing = false;
            Session();
            Assert.Empty(SharedStandings());
            Assert.DoesNotContain(transport.Sent, p => p.EndsWith(suffix));
            AssertState("Held reason=own-files left=0");
            Session();
            Assert.Equal(good, folder.Files[path]);
            Assert.Equal(new[] { "000001.pstd" }, SharedStandings());
        }

        /// <summary>
        /// An older standing's file is not made again by the export, so with the index lost nothing but its
        /// name says what it must hold. Under that name it would stay there for good.
        /// </summary>
        [Theory]
        [InlineData(".prec")]
        [InlineData("_ghost.craft")]
        public void WithoutItsIndex_ADamagedFileOfAnOlderStanding_IsNotSent(string suffix)
        {
            transport.Missing = true;
            Session();
            string old = folder.Files.Keys.Single(p => p.EndsWith(suffix));
            a.Version = 2;
            Session();
            folder.Files[old] = new byte[folder.Files[old].Length];
            folder.Files.Remove("own/index.cfg");
            StartGame();
            transport.Missing = false;
            Session();
            Assert.DoesNotContain(transport.Sent, p => p.EndsWith(old.Substring("own/".Length)));
            Assert.Contains(logLines, l => l.Contains("standing passed over: seq=1 file=" + old.Substring("own/payload/".Length) + " reason=other-bytes"));
            Assert.Equal(new[] { "000002.pstd" }, SharedStandings());
            AssertState("UpToDate left=0");
        }

        /// <summary>
        /// The newest own standing is damaged. Before it went out nobody else has it, so it is said again;
        /// after that the rivals have it, and an older one that still reads does not say what they know.
        /// </summary>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ADamagedNewestStanding_IsSaidAgain_OnlyWhenItNeverWentOut(bool wentOut)
        {
            Session();
            transport.Missing = !wentOut;
            source.Flights.Add(b);
            Session();
            folder.Files["own/standings/000002.pstd"] = new byte[] { 1 };
            transport.Missing = false;
            // Taken back while nobody had it: the state is again what standing 1 says, which reads.
            if (!wentOut)
                source.Flights.Remove(b);
            StartGame();
            Session(loadedSave: true);
            Assert.Equal(wentOut ? new[] { "000001.pstd", "000002.pstd" } : new[] { "000001.pstd", "000003.pstd" }, SharedStandings());
            AssertState("UpToDate left=0");
            Assert.Equal(new[] { "a" }, OwnMirror.Scan(folder, Me).Latest.Recordings.Select(r => r.Id));
            if (!wentOut)
                return;

            // Taken back by a doing.
            Assert.DoesNotContain(logLines, l => l.Contains("import held"));
            source.Booked++;
            source.Flights.Remove(b);
            Session();
            Assert.Equal(new[] { "a" }, OwnMirror.Scan(folder, Me).Latest.Recordings.Select(r => r.Id));
            Assert.Equal(new[] { "000001.pstd", "000002.pstd", "000003.pstd" }, SharedStandings());
            Assert.Equal(1, OwnMirror.Scan(folder, Me).Latest.PrevSeq);
        }

        /// <summary>The first standing: only local.cfg says that it was written, and nobody has it.</summary>
        [Fact]
        public void ADamagedFirstStanding_ThatNeverWentOut_IsSaidAgain()
        {
            transport.Missing = true;
            Session();
            folder.Files["own/standings/000001.pstd"] = new byte[] { 1 };
            StartGame();
            // While the folder is away nobody knows whether it has it, and nothing could go there.
            Session(loadedSave: true);
            Assert.Equal(1, OwnMirror.Scan(folder, Me).HighestSeq);
            transport.Missing = false;
            Session();
            Assert.Equal(new[] { "000002.pstd" }, SharedStandings());
            AssertState("UpToDate left=0");
        }

        private void HoldsWithTheNewestUnread(string goneBy)
        {
            Session();
            source.Flights.Add(b);
            Session();
            source.Flights.Add(c);
            Session();
            folder.Files["own/standings/000003.pstd"] = new byte[] { 1 };
            StartGame();
            if (goneBy == "save")
                source.Flights.Remove(c);
            else
                source.Held[c.Tree] = goneBy;
            Session(loadedSave: true);
            AssertState("Held reason=own-newest:000003.pstd left=0");
            Session();
            Assert.Contains(logLines, l => l.Contains("[RaceSync] not shared: reason=own-newest:000003.pstd"));
            Assert.Equal(new[] { "000001.pstd", "000002.pstd", "000003.pstd" }, SharedStandings());
            Assert.Equal(3, OwnMirror.Scan(folder, Me).HighestSeq);
        }

        /// <summary>
        /// The flight that only the unread standing lists is out of this save, or its mission cannot be read. A new
        /// standing would take it from the rivals.
        /// </summary>
        [Theory]
        [InlineData("save")]
        [InlineData("inert")]
        [InlineData("files-dirty")]
        public void WhileTheNewestStandingDoesNotRead_NothingIsTakenBack_UntilItReadsAgain(string goneBy)
        {
            HoldsWithTheNewestUnread(goneBy);
            folder.Files["own/standings/000003.pstd"] = SharedBytes(Mine + "standings/000003.pstd");
            Session();
            if (goneBy == "save")
                Assert.Contains(logLines, l => l.Contains("[RaceSync] not shared: reason=withdrawal"));
            else
                Assert.Contains(logLines, l => l.Contains("[RaceSync] nothing new: digest="));
            Assert.Equal(3, OwnMirror.Scan(folder, Me).HighestSeq);
        }

        [Fact]
        public void WhileTheNewestStandingDoesNotRead_SomethingFlownIsShared_OnceEveryMissionCanBeRead()
        {
            HoldsWithTheNewestUnread("inert");
            source.Flights.Add(new FakePublicState.Flight { Id = "d", Tree = "t4" });
            Session();
            // The mission that is held is in no standing that reads, so it could not be repeated.
            Assert.Contains(logLines, l => l.Contains("[RaceSync] not shared: reason=own-newest:000003.pstd"));
            Assert.Contains(logLines, l => l.Contains("[RaceSync] import held: reason=own-flight:own-newest:000003.pstd"));
            source.Held.Clear();
            Session();
            Assert.Equal(new[] { "a", "b", "c", "d" }, OwnMirror.Scan(folder, Me).Latest.Recordings.Select(r => r.Id));
            Assert.Contains("000004.pstd", SharedStandings());
        }

        /// <summary>A program held the file while the scene began, and lets go of it before the next poll.</summary>
        [Fact]
        public void ANewestStandingThatWasHeldForAMoment_IsReadAgainAtTheNextPoll()
        {
            Session();
            source.Flights.Add(b);
            Session();
            byte[] good = folder.Files["own/standings/000002.pstd"];
            folder.Files["own/standings/000002.pstd"] = new byte[] { 1 };
            StartGame();
            source.Held[b.Tree] = "inert";
            RaceSyncDriver driver = Begin(loadedSave: true);
            while (driver.Step()) { }
            Assert.Contains(logLines, l => l.Contains("[RaceSync] not shared: reason=own-newest:000002.pstd"));
            folder.Files["own/standings/000002.pstd"] = good;
            clock.AdvanceReal(TimeSpan.FromSeconds(60));
            while (driver.Step()) { }
            Assert.Contains(logLines, l => l.EndsWith("[INFO][RaceSync] own standing reads again: 000002.pstd"));
            Assert.Contains(logLines, l => l.Contains("[RaceSync] nothing new: digest="));
            Assert.Contains(logLines, l => l.EndsWith("[INFO][RaceSync] carried trees=1 reasons=inert"));
        }

        /// <summary>
        /// A flight was taken back, and only the standing before that lists it. While that standing's file does not read
        /// a look at the older save, which still has the flight, is no playing on.
        /// </summary>
        [Fact]
        public void AnOlderStandingThatDoesNotRead_StillSaysWhatWasOut()
        {
            source.Flights.Add(b);
            Session();
            source.Flights.Remove(b);
            Session();
            folder.Files["own/standings/000001.pstd"] = new byte[] { 1 };
            source.Flights.Add(b);
            StartGame();
            Session(loadedSave: true);
            Assert.Contains(logLines, l => l.Contains("[RaceSync] not shared: reason=withdrawal"));
            Assert.Equal(2, OwnMirror.Scan(folder, Me).HighestSeq);
        }

        /// <summary>The scene ended while the standing was copied out, so nobody has it, and then its file is damaged.</summary>
        [Fact]
        public void ADamagedNewestStanding_ThatNeverWentOut_IsSaidAgain_AlsoAfterOthers()
        {
            Session();
            source.Flights.Add(b);
            RaceSyncDriver driver = Begin();
            // A step ends by the clock, so a slow machine takes more of them.
            for (int frame = 0; OwnMirror.Scan(folder, Me).HighestSeq < 2 && frame < 100; frame++)
                Assert.True(driver.Step());
            driver.Stop();
            Assert.Equal(new[] { "000001.pstd" }, SharedStandings());
            Assert.Equal(2, OwnMirror.Scan(folder, Me).HighestSeq);
            folder.Files["own/standings/000002.pstd"] = new byte[] { 1 };
            StartGame();
            Session(loadedSave: true);
            Assert.Equal(new[] { "000001.pstd", "000003.pstd" }, SharedStandings());
        }

        /// <summary>Two flights were shared while the folder was away, and the save of between them is loaded.</summary>
        [Fact]
        public void DamagedStandings_ThatNeverWentOut_HoldNothingBack()
        {
            Session();
            transport.Missing = true;
            source.Flights.Add(b);
            Session();
            source.Flights.Add(c);
            Session();
            folder.Files["own/standings/000002.pstd"] = folder.Files["own/standings/000003.pstd"] = new byte[] { 1 };
            source.Flights.Remove(c);
            transport.Missing = false;
            StartGame();
            Session(loadedSave: true);
            Assert.Equal(new[] { "000001.pstd", "000004.pstd" }, SharedStandings());
        }

        /// <summary>The standing before it is dated ahead, and the unread one had set that right.</summary>
        [Fact]
        public void AnUnreadStanding_ThatSetTheClockRight_IsNotFollowedByAnother()
        {
            clock.AdvanceReal(TimeSpan.FromDays(2));
            Session();
            clock.AdvanceReal(TimeSpan.FromDays(-2));
            StartGame();
            Session(loadedSave: true);
            Assert.Equal("clock-set-right", OwnMirror.Scan(folder, Me).Latest.ShareNote);
            folder.Files["own/standings/000002.pstd"] = new byte[] { 1 };
            StartGame();
            Session(loadedSave: true);
            Assert.Contains(logLines, l => l.Contains("[RaceSync] nothing new: digest="));
            source.Booked++;
            Session();
            Assert.Equal(2, OwnMirror.Scan(folder, Me).HighestSeq);
        }

        /// <summary>The game ended after the copy and before it noted it: the folder's listing says that it is out.</summary>
        [Fact]
        public void AnUnreadStanding_IsOut_AlsoWhenOnlyTheFolderSaysSo()
        {
            Session();
            source.Flights.Add(b);
            Session();
            folder.Files["own/standings/000002.pstd"] = new byte[] { 1 };
            folder.Files.Remove("own/index.cfg");
            source.Flights.Remove(b);
            foreach (bool away in new[] { true, false })
            {
                StartGame();
                transport.Missing = away;
                Session(loadedSave: true);
                Assert.Contains(logLines, l => l.Contains("[RaceSync] not shared: reason=own-newest:000002.pstd"));
                Assert.Equal(2, OwnMirror.Scan(folder, Me).HighestSeq);
            }
        }

        [Fact]
        public void AFileThatIsGoneThere_GoesOutAgainBeforeTheNextStandingThatNamesIt()
        {
            Session();
            string prec = store.List(Pc, Mine).Select(f => f.Path).Single(p => p.EndsWith(".prec"));
            store.Delete(Pc, prec);
            source.Flights.Add(b);
            RaceSyncDriver driver = Begin();
            while (driver.Step()) { }
            Assert.Contains(prec, transport.Sent);
            AssertSharedIsSound();
        }

        [Fact]
        public void WithoutItsIndex_ItAsksWhatIsThereAndWritesNothingTwice()
        {
            Session();
            a.Version = 2;
            Session();
            folder.Files.Remove("own/index.cfg");
            StartGame();
            Session();
            Assert.Empty(transport.Sent);
            Assert.Equal(new[] { Mine + "standings/000001.pstd", Mine + "standings/000002.pstd" }, transport.Compared);
            source.Flights.Add(b);
            StartGame();
            Session();
            Assert.Equal(new[] { "payload", "payload", "tree", "000003" }, SentKinds());
        }

        // ------------------------------------------------------------------ what is never written over

        /// <summary>For the first poll. In the next one, a minute later, they are replaced (RaceSyncHealTests).</summary>
        [Fact]
        public void OtherBytesUnderAName_AreLeftAlone_AndSaidOnce()
        {
            transport.Missing = true;
            Session();
            transport.Missing = false;
            string name = folder.Files.Keys.Single(p => p.EndsWith(".prec")).Substring("own/".Length);
            byte[] other = { 1, 2, 3 };
            store.Write(Pc, Mine + name, other);
            Session();
            Assert.Equal(other, SharedBytes(Mine + name));
            Assert.DoesNotContain(transport.Sent, p => p.EndsWith(".pstd"));
            string file = name.Substring(name.LastIndexOf('/') + 1);
            Assert.Contains(logLines, l => l.Contains("[WARN][RaceSync] not copied out: file=" + file + " reason=already-exists"));
            AssertState("Held reason=conflict:" + file + " left=1");
            Session();
            Assert.Equal(0, Warnings());
            Assert.Equal(other, SharedBytes(Mine + name));

            store.Delete(Pc, Mine + name);
            Session();
            Assert.Equal(new[] { "000001.pstd" }, SharedStandings());
        }

        // ------------------------------------------------------------------ what holds a standing

        /// <summary>A seat is played on in a fresh save, or in one from before its last shares.</summary>
        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        public void AFolderThatKnowsMoreThanTheMirror_GetsNothing_UntilTheMirrorHasItToo(int ownStandings)
        {
            RacePlayerBuilder before = new RaceFolderBuilder().Player("Vera")
                .Fly(RaceFolderBuilder.Flight("old", 10, 40)).Share("2026-12-20T19:00:00Z")
                .Fly(RaceFolderBuilder.Flight("old2", 10, 40)).Share("2026-12-20T20:00:00Z")
                .Fly(RaceFolderBuilder.Flight("old3", 10, 40)).Share("2026-12-20T21:00:00Z");
            Assert.Equal(Me, before.Id);
            SortedDictionary<string, byte[]> shared = before.Files();
            foreach (KeyValuePair<string, byte[]> file in shared)
                store.Write(Pc, Mine + file.Key, file.Value);
            for (int seq = 1; seq <= ownStandings; seq++)
                folder.Files[RacePaths.OwnStanding(seq)] = shared["standings/" + RaceFileNames.Standing(seq)];
            string[] there = store.List(Pc, "").Select(f => f.Path).ToArray();

            // They do not come yet.
            foreach (string standing in SharedStandings())
                transport.Fails[Mine + "standings/" + standing] = "io:IOException";
            Session();
            Assert.Contains(logLines, l => l.Contains("[INFO][RaceSync] not shared: reason=shared-newer:000003.pstd"));
            AssertState("Held reason=shared-newer:000003.pstd left=" + ownStandings);
            Assert.Empty(transport.Sent);
            Assert.Equal(there, store.List(Pc, "").Select(f => f.Path));
            Assert.Equal(ownStandings, OwnMirror.Scan(folder, Me).Standings.Count);
            Assert.DoesNotContain("lastStandingDigest", System.Text.Encoding.UTF8.GetString(folder.Files["local.cfg"]));
            // Its files are made already.
            Assert.Equal(2, source.Derived);

            transport.Fails.Clear();
            Session();
            Assert.Equal(2, source.Derived);
            Standing newest = OwnMirror.Scan(folder, Me).Latest;
            Assert.Equal(4, newest.Seq);
            Assert.Equal(3, newest.PrevSeq);
            Assert.Equal(new[] { "000001.pstd", "000002.pstd", "000003.pstd", "000004.pstd" }, SharedStandings());
        }

        [Fact]
        public void AStrayNumberThere_HoldsNothing()
        {
            store.Write(Pc, Mine + "standings/999999999.pstd", new byte[] { 1 });
            store.Write(Pc, Mine + "standings/000009 (conflict me 1).pstd", new byte[] { 1 });
            Session();
            Assert.Equal(1, OwnMirror.Scan(folder, Me).HighestSeq);
            Assert.Contains("000001.pstd", SharedStandings());
        }

        [Fact]
        public void AStandingThatTakesFlightsBack_Waits_WhileAnOlderSaveIsOnlyLookedAt()
        {
            source.Flights.Add(b);
            transport.Missing = true;
            Session();
            transport.Missing = false;

            // An older save is looked at: it lacks a flight and has an older version of the other. What was
            // shared before goes out all the same.
            StartGame();
            source.Flights.Remove(b);
            a.Version = 7;
            Session(true);
            Assert.Contains(logLines, l => l.Contains("not shared: reason=withdrawal"));
            AssertState("Held reason=withdrawal left=0");
            Assert.Equal(new[] { "000001.pstd" }, SharedStandings());
            Assert.Equal(1, OwnMirror.Scan(folder, Me).Latest.Seq);

            // And today's save again.
            source.Flights.Add(b);
            a.Version = 1;
            Session(true);
            Assert.Contains(logLines, l => l.Contains("nothing new: digest="));
            AssertState("UpToDate left=0");

            source.Flights.Remove(b);
            source.Flights.Add(c);
            Session();
            Assert.Equal(new[] { "000001.pstd", "000002.pstd" }, SharedStandings());
            Assert.Equal(new[] { "a", "c" }, OwnMirror.Scan(folder, Me).Latest.Recordings.Select(r => r.Id));
        }

        /// <summary>The older save holds a flight that a merged Re-Fly has replaced since.</summary>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AFlightThatWasReplacedSince_IsNoNewOne(bool inANewGame)
        {
            source.Flights.Add(b);
            Session();
            source.Flights.Remove(b);
            source.Flights.Add(c);
            Session();
            Assert.Equal(new[] { "000001.pstd", "000002.pstd" }, SharedStandings());

            if (inANewGame)
                StartGame();
            source.Flights.Remove(c);
            source.Flights.Add(b);
            for (int scene = 0; scene < 2; scene++)
            {
                Session(scene == 0);
                Assert.Contains(logLines, l => l.Contains("not shared: reason=withdrawal"));
                Assert.Empty(transport.Sent);
                Assert.Equal(2, OwnMirror.Scan(folder, Me).HighestSeq);
            }

            // Playing on in it is meant.
            source.Flights.Add(new FakePublicState.Flight { Id = "d", Tree = "t4" });
            Session();
            Assert.Equal(new[] { "000001.pstd", "000002.pstd", "000003.pstd" }, SharedStandings());
            Assert.Equal(new[] { "a", "b", "d" }, OwnMirror.Scan(folder, Me).Latest.Recordings.Select(r => r.Id));
        }

        [Fact]
        public void WhileTheExportIsHeld_TheStateNeverReadsUpToDate()
        {
            Session();
            source.NotReady = "re-fly";
            Session();
            AssertState("Held reason=re-fly left=0");
            source.NotReady = null;
            Session();
            AssertState("UpToDate left=0");
        }

        // ------------------------------------------------------------------ whose folder it is

        [Fact]
        public void AnotherRacesFolder_GetsNothing()
        {
            Put("race.cfg", InMemoryRaceFolder.RaceCfg("race_ffffffffffffffffffffffffffffffff"));
            Session();
            Assert.Empty(transport.Sent);
            AssertState("Held reason=other-race left=1");
            Assert.Single(OwnMirror.Scan(folder, Me).Standings);
        }

        [Fact]
        public void ARaceFileThatDoesNotRead_Holds()
        {
            byte[] good = SharedBytes("race.cfg");
            store.Write(Pc, "race.cfg", good.Take(20).ToArray());
            Session();
            Assert.Empty(transport.Sent);
            AssertState("Held reason=shared-race:truncated left=1");
            store.Write(Pc, "race.cfg", good);
            Session();
            Assert.Equal(new[] { "000001.pstd" }, SharedStandings());
        }

        [Fact]
        public void WithoutARaceFile_TheOwnFolderSaysWhoseItIs()
        {
            store.Delete(Pc, "race.cfg");
            store.Delete(Pc, Mine + "player.cfg");
            Session();
            Assert.Empty(transport.Sent);
            AssertState("Held reason=no-race left=1");
            Put(Mine + "player.cfg", InMemoryRaceFolder.PlayerCfg(Me));
            Session();
            Assert.Equal(new[] { "000001.pstd" }, SharedStandings());
        }

        [Fact]
        public void ARaceFileKeptOnline_HoldsTheCopy_NotTheExport()
        {
            byte[] race = SharedBytes("race.cfg");
            store.Policy(Pc).PlaceholderPerMille = 1000;
            store.DeliverDue();
            store.ForeignEdit("race.cfg", race);
            store.DeliverDue();
            Assert.Contains(store.List(Pc, ""), f => f.IsPlaceholder);
            for (int scene = 0; scene < RaceMainThreadTransport.PinPolls; scene++)
            {
                Session();
                Assert.Empty(transport.Sent);
                if (scene == 0)
                    AssertState("Held reason=no-answer left=1");
            }
            Assert.Single(OwnMirror.Scan(folder, Me).Standings);
            Session();
            Assert.Equal(new[] { "000001.pstd" }, SharedStandings());
        }

        // ------------------------------------------------------------------ failures

        [Fact]
        public void AFileThatCannotBeWritten_IsTriedInTheNextScene()
        {
            transport.Fails[Mine + "standings/000001.pstd"] = "io:IOException";
            Session();
            AssertState("Held reason=copy:io:IOException left=1");
            Assert.Equal(1, Warnings());
            Session();
            Assert.Equal(0, Warnings());
            transport.Fails.Clear();
            Session();
            Assert.Equal(new[] { "000001" }, SentKinds());

            transport.Fails[Mine + "payload"] = "io:IOException";
            source.Flights.Add(b);
            Session();
            AssertState("Held reason=shared-list:io:IOException left=1");
            Assert.Equal(2, OwnMirror.Scan(folder, Me).Latest.Seq);
        }

        /// <summary>It is asked for in every frame at the end of a tick, and once more as the scene ends.</summary>
        [Fact]
        public void AnIndexThatCannotBeWritten_IsLeftAloneUntilTheSceneEnds()
        {
            // More files than one save of the index waits for.
            for (int i = 0; i < 80; i++)
                source.Flights.Add(new FakePublicState.Flight { Id = "f" + i, Tree = "t2" });
            folder.FailWriteTo = "own/index.cfg";
            transport.PerStep = 1;
            for (int scene = 0; scene < 2; scene++)
            {
                folder.Writes.Clear();
                Session();
                Assert.Equal(2, folder.Writes.Count(w => w == "own/index.cfg"));
                Assert.Equal(1 - scene, logLines.Count(l => l.Contains("[WARN][RaceSync] own index not written, reason=io:IOException")));
                Assert.Equal(1 - scene, Warnings());
                Assert.Equal(scene + 1, SharedStandings().Length);
                source.Flights.Add(new FakePublicState.Flight { Id = "g" + scene, Tree = "t3" });
            }
            folder.FailWriteTo = null;
            Session();
            StartGame();
            Session();
            Assert.Empty(transport.Compared);
            Assert.Equal(0, source.Derived);
        }

        /// <summary>With no standing to ask, the digest in local.cfg would say for good that it was shared.</summary>
        [Fact]
        public void AFirstStandingThatCouldNotBeWritten_IsNotTakenForShared()
        {
            folder.FailWriteTo = "own/standings/000001.pstd";
            Session();
            Assert.Contains(logLines, l => l.Contains("not shared: reason=write:io:IOException"));
            folder.FailWriteTo = null;
            StartGame();
            Session();
            Assert.Equal(new[] { "000001.pstd" }, SharedStandings());
        }

        [Fact]
        public void AFreezeThatBegins_StopsTheCopy()
        {
            bool rewatching = false;
            RaceFreeze.Install(() => rewatching);
            transport.PerStep = 1;
            RaceSyncDriver driver = Begin();
            for (int i = 0; i < 7; i++)
                Assert.True(driver.Step());
            rewatching = true;
            int sent = transport.Sent.Count;
            folder.Writes.Clear();
            Assert.False(driver.Step());
            driver.Stop();
            Assert.Equal(sent, transport.Sent.Count);
            Assert.Empty(folder.Writes);
            Assert.Contains(logLines, l => l.Contains("stopped, reason=frozen:rewatch"));
            Session();
            Assert.Empty(transport.Sent);
            AssertState("Held reason=frozen:rewatch left=0");
            rewatching = false;
            Session();
            Assert.Equal(new[] { "000001.pstd" }, SharedStandings());
        }
    }
}
