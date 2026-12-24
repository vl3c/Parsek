using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Parsek.Tests.Generators;
using Parsek.Tests.Race.Sim;
using Xunit;

namespace Parsek.Tests.Race
{
    /// <summary>
    /// This player's files in the shared folder stay as this game made them (multiplayer R3E-20; design 7.15): what
    /// is put back and when, what follows a standing of another computer, and where it stops. Through the driver,
    /// over a synced folder in memory.
    /// </summary>
    [Collection("Sequential")]
    public class RaceSyncHealTests : IDisposable
    {
        private static readonly string Me = InMemoryRaceFolder.PlayerId('1');
        private const string Pc = "me";
        private static string Mine => "players/" + Me + "/";

        private readonly List<string> logLines = new List<string>(), messages = new List<string>();
        private InMemoryRaceFolder folder = new InMemoryRaceFolder();
        private readonly FakeSyncedStore store = new FakeSyncedStore(SimSchedule.FromSeed(20));
        private readonly FakeClock clock = new FakeClock(new DateTime(2026, 12, 1, 20, 0, 0, DateTimeKind.Utc));
        private readonly FakePublicState.Flight a = new FakePublicState.Flight { Id = "a" };
        private readonly RaceManifest race;
        private readonly string top = Path.Combine(Path.GetTempPath(), "parsek-heal-" + Guid.NewGuid().ToString("N"));
        private FakeRaceTransport transport;
        private FakePublicState source;
        private SyncMemory memory;
        private int through;
        private ConfigNode mods;

        public RaceSyncHealTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.ScreenMessageSinkForTesting = (text, seconds) => messages.Add(text);
            RaceGate.Clear(out _);
            RaceFreeze.ResetForTesting();
            store.AddMachine(Pc);
            byte[] raceFile = Encoding.UTF8.GetBytes(InMemoryRaceFolder.CfgText(InMemoryRaceFolder.RaceCfg()));
            byte[] record = Encoding.UTF8.GetBytes(InMemoryRaceFolder.CfgText(InMemoryRaceFolder.PlayerCfg(Me)));
            store.Write(Pc, "race.cfg", raceFile);
            store.Write(Pc, Mine + "player.cfg", record);
            folder.Files["race.cfg"] = raceFile;
            folder.Files["own/player.cfg"] = record;
            folder.With("local.cfg", InMemoryRaceFolder.LocalCfg());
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
            if (Directory.Exists(top))
                Directory.Delete(top, true);
        }

        private void StartGame()
        {
            memory = new SyncMemory();
            var before = source;
            source = new FakePublicState(memory.Files, before != null ? before.Flights.ToArray() : new FakePublicState.Flight[0]);
            transport = new FakeRaceTransport(store, Pc, folder) { Missing = transport != null && transport.Missing };
        }

        /// <summary>One scene, stayed in until everything is done.</summary>
        private void Scene(bool inFlight = false, bool leaves = false, string newSaveFolder = null, bool syncNow = false)
        {
            logLines.Clear();
            messages.Clear();
            transport.Sent.Clear();
            transport.Proven.Clear();
            ConfigNode node;
            RaceLocal local;
            Assert.True(RaceSession.TryReadNode(folder, "local.cfg", out node, out _));
            Assert.True(RaceManifestCodec.TryReadLocal(node, out local, out _));
            var driver = new RaceSyncDriver(folder);
            driver.OnSessionStart(source, clock, transport, new SyncInputs
            {
                PlayerId = Me, RaceId = InMemoryRaceFolder.RaceId, RaceFormat = 1, Race = race, Memory = memory, SharedThrough = through,
                LastStandingDigest = local.LastStandingDigest, SaveFolder = "Race 2", NewSaveFolder = newSaveFolder,
                LoadedSave = memory.LoadedContent == null && !memory.FilesRead, InFlight = inFlight || leaves,
                Look = new StandingLook { DisplayName = "Vera", Look = 1, SiteSlot = 2 }, Game = new StandingGame { Mods = mods },
            });
            for (int frame = 0; driver.Step(); frame++)
                Assert.True(frame < 1000, "it does not end");
            if (syncNow)
            {
                messages.Clear();
                driver.RequestSyncNow();
                for (int frame = 0; driver.Step(); frame++)
                    Assert.True(frame < 1000, "it does not end");
            }
            if (leaves)
                driver.Leave(60000);
            driver.Stop();
            through = driver.SharedThrough;
        }

        private void AMinuteLater(double minutes = 1)
        {
            clock.AdvanceReal(TimeSpan.FromMinutes(minutes));
            Scene();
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

        /// <summary>The path in the shared folder of the newest own file with this ending.</summary>
        private string Newest(string ending)
        {
            return ending == "race.cfg" ? ending : store.List(Pc, Mine.TrimEnd('/')).Select(f => f.Path)
                .Where(p => p.EndsWith(ending) && (ending != ".cfg" || p.Contains("/trees/"))).Last();
        }

        private byte[] There(string path)
        {
            byte[] bytes;
            store.TryPeek(Pc, path, out bytes);
            return bytes;
        }

        private byte[] TakeAway(string path)
        {
            byte[] was = There(path);
            Assert.NotNull(was);
            Assert.True(store.Delete(Pc, path));
            return was;
        }

        private int[] Seqs(bool there)
        {
            string prefix = there ? Mine + "standings/" : "own/standings/";
            return (there ? store.List(Pc, prefix.TrimEnd('/')).Select(f => f.Path) : folder.Files.Keys.Where(p => p.StartsWith(prefix)))
                .Select(p => int.Parse(p.Substring(prefix.Length, 6))).OrderBy(n => n).ToArray();
        }

        private Standing Own(int seq)
        {
            Standing s;
            Assert.True(StandingCodec.TryRead(folder.Files[RacePaths.OwnStanding(seq)], out s, out _));
            return s;
        }

        /// <summary>Another computer that plays this save shares a standing with this number.</summary>
        private byte[] AnotherPcShares(int seq, int after, string note = "from the other one")
        {
            Standing s = Own(after);
            s.Seq = seq;
            s.PrevSeq = after;
            s.PrevHash = RaceHash.Proof256(folder.Files[RacePaths.OwnStanding(after)]);
            s.ShareNote = note;
            byte[] bytes = StandingCodec.Write(s, 1);
            store.Write(Pc, Mine + "standings/" + RaceFileNames.Standing(seq), bytes);
            return bytes;
        }

        private bool Said(string text)
        {
            return logLines.Exists(l => l.Contains(text));
        }

        private void AssertSaid(string text)
        {
            Assert.True(Said(text), text + " is not in:\n" + string.Join("\n", logLines));
        }

        private static readonly byte[] Other = { 1, 2, 3 };

        // ------------------------------------------------------------------ what is gone or changed

        [Theory]
        [InlineData("000002.pstd", true)]
        [InlineData("000002.pstd", false)]
        [InlineData("000001.pstd", true)]
        [InlineData(".prec", true)]
        [InlineData(".prec", false)]
        [InlineData("_ghost.craft", false)]
        [InlineData(".cfg", true)]
        [InlineData(".cfg", false)]
        [InlineData("player.cfg", true)]
        [InlineData("player.cfg", false)]
        public void AFileThatIsGoneOrChanged_IsPutBack_OnceItWasSoInTwoPolls(string ending, bool isGone)
        {
            Share(2);
            Scene();
            string path = Newest(ending), name = path.Substring(path.LastIndexOf('/') + 1);
            byte[] was = There(path);
            if (isGone)
                store.Delete(Pc, path);
            else
                store.Write(Pc, path, Other);

            AMinuteLater();
            Assert.Empty(transport.Sent);
            Assert.Empty(messages);
            AMinuteLater();
            Assert.Equal(new[] { path }, transport.Sent);
            Assert.Equal(was, There(path));
            AssertSaid("[INFO][RaceSync] put back into the shared folder: files=1 first=" + name);
            Assert.Equal("UpToDate", memory.LoggedShare);
            Assert.Equal(new[] { RaceSync.MessagePutBack }, messages);

            AMinuteLater();
            Assert.Empty(transport.Sent);
            Assert.Empty(messages);
            Assert.False(Said("[WARN]"));
        }

        /// <summary>Several files are one event, and a standing is not there before its files.</summary>
        [Fact]
        public void AnEmptiedFolder_IsFilledAgain_TheStandingsLast()
        {
            Share(3);
            string[] paths = store.List(Pc, Mine.TrimEnd('/')).Select(f => f.Path).ToArray();
            foreach (string path in paths.Where(p => !p.EndsWith("player.cfg")))
                store.Delete(Pc, path);
            AMinuteLater();
            Assert.Empty(transport.Sent);
            AMinuteLater();
            Assert.Equal(paths.Length - 1, transport.Sent.Count);
            Assert.Equal(new[] { "000001.pstd", "000002.pstd", "000003.pstd" }, transport.Sent.Skip(transport.Sent.Count - 3).Select(p => p.Substring(p.Length - 11)));
            Assert.Equal(new[] { RaceSync.MessagePutBack }, messages);
        }

        [Fact]
        public void PollsWithinSeconds_CountOnce()
        {
            Share(1);
            TakeAway(Newest(".prec"));
            for (int scene = 0; scene < 5; scene++)
            {
                AMinuteLater(0.1);
                Assert.Empty(transport.Sent);
            }
            AMinuteLater(0.5);
            Assert.Single(transport.Sent);
        }

        [Fact]
        public void AFileThatChangesAgain_OrIsRightAgain_IsWaitedForAnew()
        {
            Share(1);
            string path = Newest(".prec");
            byte[] was = There(path);
            store.Write(Pc, path, Other);
            AMinuteLater();
            store.Write(Pc, path, new byte[] { 1, 2, 3, 4 });
            AMinuteLater();
            Assert.Empty(transport.Sent);
            store.Write(Pc, path, was);
            AMinuteLater();
            store.Write(Pc, path, Other);
            AMinuteLater();
            Assert.Empty(transport.Sent);
            AMinuteLater();
            Assert.Equal(new[] { path }, transport.Sent);
        }

        /// <summary>A sync program on a new PC brings one file after the other.</summary>
        [Fact]
        public void WhileMissingFilesComeByThemselves_NothingIsPutThere()
        {
            Share(2);
            var gone = new Dictionary<string, byte[]>();
            foreach (string path in store.List(Pc, Mine + "payload").Select(f => f.Path).ToArray())
                gone.Add(path, TakeAway(path));
            foreach (KeyValuePair<string, byte[]> file in gone.Take(3))
            {
                AMinuteLater();
                Assert.Empty(transport.Sent);
                store.Write(Pc, file.Key, file.Value);
            }
            AMinuteLater();
            Assert.Empty(transport.Sent);
            AMinuteLater();
            Assert.Equal(gone.Count - 3, transport.Sent.Count);
        }

        [Theory]
        [InlineData("flight")]
        [InlineData("rewatch")]
        [InlineData("rewatch-meanwhile")]
        [InlineData("leaving")]
        [InlineData("away")]
        public void NothingIsPutBack_WhileItMayNotBe(string when)
        {
            Share(1);
            string path = Newest(".prec");
            byte[] was = TakeAway(path);
            AMinuteLater();
            clock.AdvanceReal(TimeSpan.FromMinutes(1));
            if (when == "rewatch")
                RaceFreeze.Install(() => true);
            // It begins while the shared folder is being asked.
            if (when == "rewatch-meanwhile")
                RaceFreeze.Install(() => memory.Shared != null && memory.Shared.Answered);
            transport.Missing = when == "away";
            Scene(when == "flight", when == "leaving");
            transport.Missing = false;
            RaceFreeze.ResetForTesting();
            Assert.Empty(transport.Sent);
            Assert.Null(There(path));
            AMinuteLater();
            Assert.Equal(was, There(path));
        }

        [Fact]
        public void AFileThatWasRight_IsNotOpenedAgain_UntilItsSizeOrTimeChanges()
        {
            Share(1);
            Scene();
            StartGame();
            Scene();
            Assert.Empty(transport.Proven);
            string path = Newest(".prec");
            Assert.Contains("rightAt = ", Encoding.UTF8.GetString(folder.Files[RacePaths.OwnIndex]));
            store.Write(Pc, path, There(path));
            Scene();
            Assert.Equal(new[] { path }, transport.Proven);
            Scene();
            Assert.Empty(transport.Proven);
            // One that is wrong is read once, not at each poll that waits.
            store.Write(Pc, path, Other);
            Scene();
            Assert.Equal(new[] { path }, transport.Proven);
            Scene();
            Assert.Empty(transport.Proven);
        }

        [Fact]
        public void AFileKeptOnline_IsNeitherOpenedNorReplaced()
        {
            Share(1);
            string path = Newest(".prec");
            store.Write(Pc, path, Other);
            store.MakePlaceholder(Pc, path);
            for (int poll = 0; poll < 4; poll++)
            {
                AMinuteLater();
                Assert.True(store.IsPlaceholder(Pc, path));
                Assert.Empty(transport.Sent);
                Assert.False(Said("[WARN]"));
            }
        }

        // ------------------------------------------------------------------ what is not put back

        [Fact]
        public void WhatWasDeletedOnPurpose_StaysDeleted_AndAnOldStandingThatIsKept_ComesBackWithoutItsFiles()
        {
            Share(22);
            for (int days = 0; days < 3; days++)
                AMinuteLater(4 * 24 * 60);
            int[] kept = Seqs(true);
            Assert.Equal(Enumerable.Range(3, 20), kept);
            string[] files = store.List(Pc, Mine + "payload").Select(f => f.Path).ToArray();
            Assert.Equal(3 * 3, files.Length);
            for (int poll = 0; poll < 3; poll++)
            {
                AMinuteLater();
                Assert.Empty(transport.Sent);
            }
            string old = Mine + "standings/" + RaceFileNames.Standing(5);
            byte[] was = TakeAway(old);
            AMinuteLater();
            AMinuteLater();
            Assert.Equal(new[] { old }, transport.Sent);
            Assert.Equal(was, There(old));
            Assert.Equal(files, store.List(Pc, Mine + "payload").Select(f => f.Path));
        }

        /// <summary>
        /// With one of them lost here, one more of the older ones is among the last twenty of the own mirror. The
        /// shared folder still has them all, and by those it is of no use and on its way out.
        /// </summary>
        [Fact]
        public void WhatIsToBeDeleted_IsNotPutBack_AlsoWhenTheOwnMirrorAloneWouldKeepIt()
        {
            Share(22);
            Assert.True(folder.Files.Remove(RacePaths.OwnStanding(10)));
            StartGame();
            AMinuteLater();
            AMinuteLater();
            Assert.True(memory.Files.IsUnkept("000002.pstd"));
            TakeAway(Mine + "standings/000002.pstd");
            TakeAway(Mine + "standings/000005.pstd");
            AMinuteLater();
            AMinuteLater();
            Assert.Equal(new[] { Mine + "standings/000005.pstd" }, transport.Sent);
        }

        [Fact]
        public void ADamagedOwnFile_IsNotPutThere_AndIsMadeAnew()
        {
            Share(1);
            string path = Newest(".prec"), own = "own/" + path.Substring(Mine.Length);
            byte[] was = TakeAway(path);
            folder.Files[own] = Other;
            AMinuteLater();
            AMinuteLater();
            Assert.Null(There(path));
            AssertSaid("[WARN][RaceSync] own shared file is gone or changed and cannot be put back: file=" + path.Substring(path.LastIndexOf('/') + 1) + " reason=other-bytes");
            Assert.Empty(messages);
            for (int poll = 0; poll < 3; poll++)
                AMinuteLater();
            Assert.Equal(was, folder.Files[own]);
            Assert.Equal(was, There(path));
        }

        [Fact]
        public void AStandingThatIsLostHereToo_IsLeft_AndSaidOnce()
        {
            Share(2);
            TakeAway(Mine + "standings/000001.pstd");
            folder.Files[RacePaths.OwnStanding(1)] = Other;
            int said = 0;
            for (int poll = 0; poll < 4; poll++)
            {
                AMinuteLater();
                said += logLines.Count(l => l.Contains("cannot be put back: file=000001.pstd reason="));
                Assert.Empty(transport.Sent);
            }
            Assert.Equal(1, said);
        }

        // ------------------------------------------------------------------ standings of another computer

        [Fact]
        public void AnUnknownNewerStanding_IsFollowedByAFreshOne_AtOnce()
        {
            Share(2);
            byte[] other = AnotherPcShares(3, 2);
            AnotherPcShares(4, 2);
            Scene();
            Assert.Equal(new[] { 1, 2, 5 }, Seqs(false));
            Assert.Equal(new[] { 1, 2, 3, 4, 5 }, Seqs(true));
            Assert.Equal(other, There(Mine + "standings/000003.pstd"));
            Standing fresh = Own(5);
            Assert.Equal("replaces 3..4", fresh.ShareNote);
            Assert.Equal(2, fresh.PrevSeq);
            Assert.Equal(RaceHash.Proof256(folder.Files[RacePaths.OwnStanding(2)]), fresh.PrevHash);
            Assert.Equal(StandingCodec.Digest(Own(2)), StandingCodec.Digest(fresh));
            Assert.Equal(new[] { RaceSync.MessageReplaced }, messages);
            AssertSaid("shared folder: state=UpToDate");
            Scene();
            Assert.Empty(transport.Sent);
            Assert.Empty(messages);
            Assert.Equal(new[] { 1, 2, 5 }, Seqs(false));
        }

        /// <summary>In the first look of a visit it is taken for the own history, and it is not when it does not fit.</summary>
        [Fact]
        public void WhereTheHistoryCannotBeBroughtBack_NothingIsShared()
        {
            Share(2);
            Standing s = Own(2);
            s.Seq = 3;
            s.PrevSeq = 2;
            s.PrevHash = new string('0', 64);
            store.Write(Pc, Mine + "standings/000003.pstd", StandingCodec.Write(s, 1));
            StartGame();
            a.EndUT++;
            for (int poll = 0; poll < 4; poll++)
            {
                AMinuteLater();
                Assert.Equal(new[] { 1, 2 }, Seqs(false));
                Assert.Empty(transport.Sent);
                Assert.Empty(messages);
            }
            Assert.Equal("Held reason=shared-newer:000003.pstd", memory.LoggedShare.Replace(" left=0", ""));
        }

        [Fact]
        public void ALookAtAnOlderSave_DoesNotFollowOneThatDoesNotFit_UntilThePlayerIsBack()
        {
            Share(1);
            var b = new FakePublicState.Flight { Id = "b", Tree = "t2" };
            source.Flights.Add(b);
            Share(1);
            StartGame();
            source.Flights.Remove(b);
            Scene();
            AssertSaid("not shared: reason=withdrawal");
            Standing foreign = Own(2);
            foreign.Seq = 3;
            foreign.PrevSeq = 2;
            foreign.PrevHash = new string('0', 64);
            store.Write(Pc, Mine + "standings/000003.pstd", StandingCodec.Write(foreign, 1));
            AMinuteLater();
            Assert.Equal(new[] { 1, 2 }, Seqs(false));
            Assert.Empty(messages);
            source.Flights.Add(b);
            AMinuteLater();
            Assert.Equal("replaces 3..3", Own(4).ShareNote);
            Assert.Equal(2, Own(4).Recordings.Count);
        }

        // catches: the player's own later results, which the sync program brings after the first look, taken for another
        // computer's: an old copy of the save withdrew them and gave their numbers out again.
        [Theory]
        [InlineData(3, 4)]
        [InlineData(4, 3)]
        public void AnOlderBackup_TakesInWhatCameAfterIt_WhenTheFolderBringsItLate(int first, int second)
        {
            Share(2);
            Dictionary<string, byte[]> backup = folder.Files.ToDictionary(f => f.Key, f => f.Value);
            int throughThen = through, versionThen = a.Version;
            double endThen = a.EndUT;
            var b = new FakePublicState.Flight { Id = "b", Tree = "t2" };
            var c = new FakePublicState.Flight { Id = "c", Tree = "t3" };
            source.Flights.Add(b);
            Share(1);
            source.Flights.Add(c);
            Share(1);
            var real = new Dictionary<int, byte[]>();
            foreach (int seq in new[] { 3, 4 })
                real[seq] = TakeAway(Mine + "standings/" + RaceFileNames.Standing(seq));
            folder.Files.Clear();
            foreach (KeyValuePair<string, byte[]> file in backup)
                folder.Files[file.Key] = file.Value;
            through = throughThen;
            a.Version = versionThen;
            a.EndUT = endThen;
            source.Flights.Remove(b);
            source.Flights.Remove(c);
            StartGame();
            Scene();
            foreach (int seq in new[] { first, second })
            {
                store.Write(Pc, Mine + "standings/" + RaceFileNames.Standing(seq), real[seq]);
                for (int poll = 0; poll < 3; poll++)
                {
                    AMinuteLater();
                    Assert.Empty(messages);
                    AssertSaid("reason=withdrawal");
                }
            }
            Assert.Equal(4, Seqs(false).Last());
            Assert.All(real, r => Assert.Equal(r.Value, There(Mine + "standings/" + RaceFileNames.Standing(r.Key))));
            // It leaves once the player flies on in the old save.
            Share(1);
            Assert.Equal(new[] { "a" }, Own(5).Recordings.Select(r => r.Id));
            Assert.Equal(4, Own(5).PrevSeq);
            Assert.Null(Own(5).ShareNote);
        }

        // catches: the own standing that replaced another PC's taken for foreign, because that one had come before it.
        [Theory]
        [InlineData(4, 5)]
        [InlineData(5, 4)]
        public void AnOlderBackup_TakesInAnOwnStandingThatReplacedAnother_InAnyOrder(int first, int second)
        {
            Share(2);
            source.Flights.Add(new FakePublicState.Flight { Id = "b", Tree = "t2" });
            Share(1);
            Dictionary<string, byte[]> backup = folder.Files.ToDictionary(f => f.Key, f => f.Value);
            int throughThen = through;
            AnotherPcShares(4, 3);
            var c = new FakePublicState.Flight { Id = "c", Tree = "t3" };
            source.Flights.Add(c);
            clock.AdvanceReal(TimeSpan.FromHours(1));
            Scene();
            Assert.Equal(3, Own(5).PrevSeq);
            var real = new Dictionary<int, byte[]>();
            foreach (int seq in new[] { 4, 5 })
                real[seq] = TakeAway(Mine + "standings/" + RaceFileNames.Standing(seq));
            source.Flights.Remove(c);
            folder.Files.Clear();
            foreach (KeyValuePair<string, byte[]> file in backup)
                folder.Files[file.Key] = file.Value;
            through = throughThen;
            StartGame();
            Scene();
            foreach (int seq in new[] { first, second })
            {
                store.Write(Pc, Mine + "standings/" + RaceFileNames.Standing(seq), real[seq]);
                for (int poll = 0; poll < 3; poll++)
                {
                    AMinuteLater();
                    Assert.Empty(messages);
                }
            }
            Assert.Equal(new[] { 1, 2, 3, 4, 5 }, Seqs(true));
            Assert.Equal(real[5], There(Mine + "standings/000005.pstd"));
            Assert.DoesNotContain(folder.Files.Keys, k => k.StartsWith("incoming/own/"));
        }

        // catches: a standing of an older copy of the save, on another PC, taken for the own history, so that the newest
        // flight left the race and no doing of the player's was seen to bring it back.
        // catches: another PC's standing taken in where the first look had to bring the own ones back.
        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        [InlineData(2)]
        public void AStandingThatGoesOnFromAnOlderOne_IsNoOwnHistory_AlsoInALoadedSave(int standingsLost)
        {
            Share(2);
            source.Flights.Add(new FakePublicState.Flight { Id = "d", Tree = "t9" });
            Share(1);
            for (int seq = 3; standingsLost > 0 && seq > (standingsLost == 1 ? 2 : 0); seq--)
                folder.Files.Remove(RacePaths.OwnStanding(seq));
            StartGame();
            Scene();
            AnotherPcShares(4, 2);
            AMinuteLater();
            Assert.Equal("replaces 4..4", Own(5).ShareNote);
            Assert.Equal(new[] { "a", "d" }, Own(5).Recordings.Select(r => r.Id));
            Assert.Equal(new[] { 1, 2, 3, 5 }, Seqs(false));
            Assert.Equal(new[] { 1, 2, 3, 4, 5 }, Seqs(true));
        }

        // catches: two PCs whose mods differ, both only standing in the Space Center, that share in turn without end.
        [Fact]
        public void TwoIdlePcsWithOtherMods_ComeToAnEnd()
        {
            Share(2);
            Dictionary<string, byte[]> copy = folder.Files.ToDictionary(f => f.Key, f => f.Value);
            InMemoryRaceFolder firstFolder = folder, otherFolder = new InMemoryRaceFolder();
            foreach (KeyValuePair<string, byte[]> file in copy)
                otherFolder.Files[file.Key] = file.Value;
            StartGame();
            SyncMemory firstMemory = memory;
            FakePublicState firstSource = source;
            FakeRaceTransport firstTransport = transport;
            folder = otherFolder;
            StartGame();
            SyncMemory otherMemory = memory;
            FakePublicState otherSource = source;
            FakeRaceTransport otherTransport = transport;
            var said = new List<string>();
            var throughs = new[] { through, through };
            int last = 0, quiet = 0;
            for (int poll = 0; poll < 40; poll++)
            {
                bool isFirst = poll % 2 == 0;
                folder = isFirst ? firstFolder : otherFolder;
                memory = isFirst ? firstMemory : otherMemory;
                source = isFirst ? firstSource : otherSource;
                transport = isFirst ? firstTransport : otherTransport;
                through = throughs[poll % 2];
                mods = new ConfigNode("MODS");
                ConfigNode mod = mods.AddNode("MOD");
                mod.AddValue("name", isFirst ? "one" : "other");
                mod.AddValue("version", "1.0");
                AMinuteLater();
                throughs[poll % 2] = through;
                said.AddRange(messages);
                quiet = Seqs(true).Last() == last ? quiet + 1 : 0;
                last = Seqs(true).Last();
            }
            Assert.True(quiet > 20, "it goes on up to " + last);
            Assert.Contains(RaceSync.MessageTwoComputers, said);
        }

        // catches: the newest results renumbered without end because of an older one that never went out.
        [Fact]
        public void ATakenNumberBelowTheLastOneThatWentOut_IsPassedOver()
        {
            Share(1);
            transport.Missing = true;
            Share(1);
            folder.Files.Remove(folder.Files.Keys.Last(p => p.EndsWith(".prec") && There(Mine + p.Substring("own/".Length)) == null));
            Share(1);
            transport.Missing = false;
            Scene();
            Assert.Equal(new[] { 1, 3 }, Seqs(true));
            store.Write(Pc, Mine + "standings/000002.pstd", Other);
            Share(1);
            Assert.Equal(new[] { 1, 2, 3, 4 }, Seqs(true));
            Assert.Equal(new[] { 1, 2, 3, 4 }, Seqs(false));
            Assert.False(Said("renumbered"));
            Assert.DoesNotContain("conflict", memory.LoggedShare);
        }

        [Fact]
        public void InAFlight_NothingFollowsAnUnknownOne()
        {
            Share(1);
            AnotherPcShares(2, 1);
            Scene(inFlight: true);
            Assert.Equal(new[] { 1 }, Seqs(false));
            Assert.Empty(messages);
        }

        /// <summary>A mission that does not read is in the fresh standing as it was shared last.</summary>
        [Fact]
        public void AnUnreadableMission_IsCarriedIntoTheFreshOne()
        {
            source.Flights.Add(new FakePublicState.Flight { Id = "b", Tree = "t2" });
            Share(2);
            AnotherPcShares(3, 2);
            source.Held["t2"] = "inert";
            Scene();
            Assert.Equal(new[] { "a", "b" }, Own(4).Recordings.Select(r => r.Id));
        }

        // ------------------------------------------------------------------ a number that is taken

        [Fact]
        public void OwnStandingsThatNeverWentOut_GetNumbersAfterTheOneThatIsThere()
        {
            transport.Missing = true;
            Share(2);
            Standing first = Own(1), second = Own(2);
            transport.Missing = false;
            store.Write(Pc, Mine + "standings/000001.pstd", Other);
            Scene();
            AssertSaid("[INFO][RaceSync] own standings renumbered: from=1..2 to=3..4 because=000001.pstd");
            Assert.Equal(new[] { 3, 4 }, Seqs(false));
            Assert.Equal(new[] { 1, 3, 4 }, Seqs(true));
            Assert.Equal(Other, There(Mine + "standings/000001.pstd"));
            Assert.Equal(0, Own(3).PrevSeq);
            Assert.Equal(3, Own(4).PrevSeq);
            Assert.Equal(RaceHash.Proof256(folder.Files[RacePaths.OwnStanding(3)]), Own(4).PrevHash);
            Assert.Equal(new[] { first.ExportedRealTime, second.ExportedRealTime }, new[] { Own(3).ExportedRealTime, Own(4).ExportedRealTime });
            Assert.Equal(StandingCodec.Digest(second), StandingCodec.Digest(Own(4)));
            AssertSaid("shared folder: state=UpToDate");
            StartGame();
            Scene();
            Assert.Empty(transport.Sent);
        }

        // catches: the other PC's answer to a renumbering taken in as this game's own late standing.
        [Fact]
        public void AfterARenumberingInALoadedSave_WhatTheOtherPcAnswersIsNoOwnHistory()
        {
            Share(2);
            transport.Missing = true;
            source.Flights.Add(new FakePublicState.Flight { Id = "d", Tree = "t9" });
            Share(1);
            transport.Missing = false;
            StartGame();
            byte[] third = AnotherPcShares(3, 2);
            Scene();
            AssertSaid("own standings renumbered: from=3..3 to=4..4 because=000003.pstd");
            Standing answer = Own(2);
            answer.Seq = 5;
            answer.PrevSeq = 3;
            answer.PrevHash = RaceHash.Proof256(third);
            store.Write(Pc, Mine + "standings/000005.pstd", StandingCodec.Write(answer, 1));
            AMinuteLater();
            Assert.Equal(new[] { 1, 2, 4, 6 }, Seqs(false));
            Assert.Equal("replaces 5..5", Own(6).ShareNote);
            Assert.Equal(new[] { "a", "d" }, Own(6).Recordings.Select(r => r.Id));
        }

        // catches: a game that ends in the middle of it and goes on with an older result as its newest.
        [Fact]
        public void ARenumberingThatIsCutOff_LeavesTheNewestContentNewest()
        {
            transport.Missing = true;
            Share(2);
            string newest = StandingCodec.Digest(Own(2));
            transport.Missing = false;
            store.Write(Pc, Mine + "standings/000001.pstd", Other);
            Dictionary<string, byte[]> before = folder.Files.ToDictionary(f => f.Key, f => f.Value);
            folder.Writes.Clear();
            Scene();
            Assert.Equal(new[] { 3, 4 }, Seqs(false));
            Assert.Equal(new[] { 4, 3 }.Select(RacePaths.OwnStanding), folder.Writes.Where(w => w.StartsWith("own/standings/")));
            byte[] first = folder.Files[RacePaths.OwnStanding(4)];
            folder.Files.Clear();
            foreach (KeyValuePair<string, byte[]> file in before)
                folder.Files[file.Key] = file.Value;
            // The first of the two writes was done.
            folder.Files[RacePaths.OwnStanding(4)] = first;
            Assert.True(store.Delete(Pc, Mine + "standings/000003.pstd"));
            Assert.True(store.Delete(Pc, Mine + "standings/000004.pstd"));
            StartGame();
            Scene();
            Assert.Equal(new[] { 5, 6, 7 }, Seqs(false));
            Assert.Equal(newest, StandingCodec.Digest(Own(7)));
            Assert.Equal(new[] { 1, 5, 6, 7 }, Seqs(true));
        }

        /// <summary>The file that is there can be the own one, sent by a game that ended before it noted so.</summary>
        [Fact]
        public void ANumberThatIsTakenByTheOwnFile_IsKept()
        {
            transport.Missing = true;
            Share(2);
            transport.Missing = false;
            store.Write(Pc, Mine + "standings/000001.pstd", folder.Files[RacePaths.OwnStanding(1)]);
            Scene();
            Assert.False(Said("renumbered"));
            Assert.Equal(new[] { 1, 2 }, Seqs(true));
        }

        [Fact]
        public void AStandingThatWasOut_IsNeverRenumbered()
        {
            Share(2);
            byte[] was = There(Mine + "standings/000002.pstd");
            store.Write(Pc, Mine + "standings/000002.pstd", Other);
            transport.Missing = true;
            Share(1);
            transport.Missing = false;
            AMinuteLater();
            AMinuteLater();
            Assert.False(Said("renumbered"));
            Assert.Equal(new[] { 1, 2, 3 }, Seqs(true));
            Assert.Equal(was, There(Mine + "standings/000002.pstd"));
        }

        [Fact]
        public void ARenumberingThatCannotBeWritten_ChangesNothing()
        {
            transport.Missing = true;
            Share(2);
            transport.Missing = false;
            store.Write(Pc, Mine + "standings/000001.pstd", Other);
            byte[] first = folder.Files[RacePaths.OwnStanding(1)], second = folder.Files[RacePaths.OwnStanding(2)];
            folder.FailWriteTo = RacePaths.OwnStanding(4);
            for (int scene = 0; scene < 2; scene++)
            {
                Scene();
                Assert.Equal(new[] { 1, 2 }, Seqs(false));
                Assert.Equal(first, folder.Files[RacePaths.OwnStanding(1)]);
                Assert.Equal(second, folder.Files[RacePaths.OwnStanding(2)]);
                Assert.Equal(scene == 0, Said("[WARN][RaceSync] own standings not renumbered: file=000001.pstd reason=io:IOException"));
            }
            Assert.Contains("reason=conflict:000001.pstd", memory.LoggedShare);
            folder.FailWriteTo = null;
            Scene();
            Assert.Equal(new[] { 3, 4 }, Seqs(false));
        }

        /// <summary>The hash is in the name, so other bytes under it are of no use to anybody.</summary>
        [Fact]
        public void TheFileOfAStandingOnItsWay_ReplacesAWrongOne()
        {
            transport.Missing = true;
            Share(1);
            transport.Missing = false;
            string own = folder.Files.Keys.Single(p => p.EndsWith(".prec")), path = Mine + own.Substring("own/".Length);
            store.Write(Pc, path, Other);
            Scene();
            Assert.Equal(Other, There(path));
            Assert.Contains("Held reason=conflict:", memory.LoggedShare);
            AMinuteLater();
            Assert.Equal(folder.Files[own], There(path));
            Assert.Equal(new[] { 1 }, Seqs(true));
        }

        // ------------------------------------------------------------------ two computers

        private void PutBackTwice(string path)
        {
            for (int time = 0; time < 2; time++)
            {
                store.Write(Pc, path, Other);
                AMinuteLater();
                AMinuteLater();
                Assert.Equal(new[] { path }, transport.Sent);
                Assert.Equal(new[] { RaceSync.MessagePutBack }, messages);
            }
        }

        [Fact]
        public void AFileThatIsWrongAgainAfterTwoTimes_StopsTheSharing_UntilTheSaveIsLoadedAgain()
        {
            Share(1);
            string path = Newest("000001.pstd");
            byte[] was = There(path);
            PutBackTwice(path);
            store.Write(Pc, path, Other);
            AMinuteLater();
            Assert.Empty(messages);
            AMinuteLater();
            AssertSaid("[WARN][RaceSync] sharing stopped, two computers write as this player: file=000001.pstd");
            Assert.Equal(new[] { RaceSync.MessageTwoComputers }, messages);
            Assert.EndsWith("Close the game on the other computer, then press Sync now in Settings.", RaceSync.MessageTwoComputers);
            AssertSaid("shared folder: state=Held reason=two-computers");
            // What is flown on is kept here, and nothing goes there.
            Share(1);
            Assert.Equal(new[] { 1, 2 }, Seqs(false));
            Assert.Equal(new[] { 1 }, Seqs(true));
            Assert.Empty(transport.Sent);
            Assert.Empty(messages);
            Assert.Equal(Other, There(path));

            StartGame();
            AMinuteLater();
            AMinuteLater();
            Assert.Equal(was, There(path));
            Assert.Equal(new[] { 1, 2 }, Seqs(true));
        }

        // catches: a stop that a player who closed the other game cannot end, or one that ends for good.
        [Fact]
        public void SyncNow_EndsTheStop_AndItIsSaidAgainWhenItComesBack()
        {
            Share(1);
            string path = Newest("000001.pstd");
            PutBackTwice(path);
            for (int stops = 0; stops < 2; stops++)
            {
                store.Write(Pc, path, Other);
                AMinuteLater();
                AMinuteLater();
                Assert.Equal(new[] { RaceSync.MessageTwoComputers }, messages);
                Scene(syncNow: true);
                AssertSaid("sharing goes on after the stop for two computers");
                Assert.DoesNotContain("reason=two-computers", memory.LoggedShare);
                Assert.Empty(messages);
                // Twice more, by the same rule.
                AMinuteLater();
                Assert.Equal(new[] { RaceSync.MessagePutBack }, messages);
                store.Write(Pc, path, Other);
                AMinuteLater();
                AMinuteLater();
                Assert.Equal(new[] { RaceSync.MessagePutBack }, messages);
            }
        }

        // catches: a press while a file is waited for that makes the wait begin anew.
        [Fact]
        public void SyncNow_WithoutAStop_ForgetsNothing()
        {
            Share(1);
            string path = Newest(".prec");
            byte[] was = TakeAway(path);
            Scene();
            clock.AdvanceReal(TimeSpan.FromSeconds(30));
            Scene(syncNow: true);
            Assert.Null(There(path));
            clock.AdvanceReal(TimeSpan.FromSeconds(30));
            Scene();
            Assert.Equal(was, There(path));
        }

        [Fact]
        public void AFileThatStayedRightForLong_StartsAnew()
        {
            Share(1);
            string path = Newest(".prec");
            PutBackTwice(path);
            for (int poll = 0; poll < 10; poll++)
                AMinuteLater();
            PutBackTwice(path);
        }

        [Fact]
        public void NewerStandingsForTheThirdTime_StopTheSharing()
        {
            Share(2);
            foreach (int seq in new[] { 3, 5 })
            {
                AnotherPcShares(seq, 2);
                AMinuteLater();
                Assert.Equal(seq + 1, Seqs(true).Last());
                Assert.Equal(new[] { RaceSync.MessageReplaced }, messages);
            }
            AnotherPcShares(7, 2);
            AMinuteLater();
            Assert.Equal(new[] { 1, 2, 4, 6 }, Seqs(false));
            Assert.Equal(new[] { RaceSync.MessageTwoComputers }, messages);
            Assert.StartsWith("Held reason=two-computers", memory.LoggedShare);
            AMinuteLater();
            Assert.Empty(messages);
        }

        // ------------------------------------------------------------------ the race's own file

        [Fact]
        public void TheRaceFile_IsWrittenAgain_WithoutAMessage()
        {
            Share(1);
            byte[] was = TakeAway("race.cfg");
            AMinuteLater();
            Assert.Null(There("race.cfg"));
            AMinuteLater();
            Assert.Equal(was, There("race.cfg"));
            AssertSaid("put back into the shared folder: files=1 first=race.cfg");
            Assert.Empty(messages);
        }

        // catches: a joiner who finds the race file and not the table it names, and a warning of a second computer.
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void TheRacesOwnTable_IsWrittenAgainBeforeTheRaceFile(bool bothGone)
        {
            byte[] table = RaceGameTableTests.Bytes(SyntheticRaceContent.Seen(), "MechJeb2");
            race.ContentTableId = RaceGameTable.IdOf(table);
            store.Write(Pc, "content.cfg", table);
            folder.Files["content.cfg"] = table;
            Share(1);
            TakeAway("race.cfg");
            if (bothGone)
                TakeAway("content.cfg");
            AMinuteLater();
            AMinuteLater();
            Assert.Equal(table, There("content.cfg"));
            Assert.NotNull(There("race.cfg"));
            AssertSaid("put back into the shared folder: " + (bothGone ? "files=2 first=content.cfg" : "files=1 first=race.cfg"));
            Assert.Empty(messages);
        }

        [Fact]
        public void ARaceFileOfAnotherRace_IsLeftAlone()
        {
            Share(1);
            byte[] other = Encoding.UTF8.GetBytes(InMemoryRaceFolder.CfgText(InMemoryRaceFolder.RaceCfg("race_ffffffffffffffffffffffffffffffff")));
            store.Write(Pc, "race.cfg", other);
            TakeAway(Newest(".prec"));
            for (int poll = 0; poll < 3; poll++)
                AMinuteLater();
            Assert.Empty(transport.Sent);
            Assert.Equal(other, There("race.cfg"));
        }

        [Fact]
        public void AFolderWithNothingOfThisPlayer_GetsNoRaceFile()
        {
            Share(1);
            foreach (string path in store.List(Pc, "").Select(f => f.Path).ToArray())
                store.Delete(Pc, path);
            for (int poll = 0; poll < 3; poll++)
                AMinuteLater();
            Assert.Empty(store.List(Pc, ""));
            Assert.Contains("reason=no-race", memory.LoggedShare);
        }

        // ------------------------------------------------------------------ a save that was copied

        [Fact]
        public void ACopyOfASave_SharesNothing_AndIsHeldWithoutAMessage()
        {
            Share(1);
            TakeAway(Newest(".prec"));
            memory.CopyOf = "Race 1";
            transport.AskedFor.Clear();
            for (int poll = 0; poll < 3; poll++)
                AMinuteLater();
            Assert.Empty(transport.Sent);
            Assert.Empty(transport.AskedFor);
            Assert.Empty(messages);
            Assert.StartsWith("Held reason=save-copy:Race 1", memory.LoggedShare);
        }

        // catches: a copy that shares after Sync now, and is a copy again after the next load.
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void SyncNow_TakesTheCopyOver(bool inFlight)
        {
            memory.CopyOf = "Race 1";
            Scene();
            Assert.Empty(Seqs(true));
            Assert.NotEqual("Race 2", SaveNamedInLocalCfg());
            Scene(inFlight, syncNow: true);
            AssertSaid("this save is no copy any more: of=Race 1");
            Assert.Null(memory.CopyOf);
            Assert.Equal("Race 2", SaveNamedInLocalCfg());
            Assert.Equal(inFlight ? new int[0] : new[] { 1 }, Seqs(true));
            Scene();
            Assert.Equal(new[] { 1 }, Seqs(true));
        }

        [Fact]
        public void TheSavesFolderName_IsWrittenIntoLocalCfg()
        {
            Scene(newSaveFolder: "Race 2");
            Assert.Equal("Race 2", SaveNamedInLocalCfg());
        }

        private string SaveNamedInLocalCfg()
        {
            ConfigNode node;
            RaceLocal local;
            Assert.True(RaceSession.TryReadNode(folder, "local.cfg", out node, out _));
            Assert.True(RaceManifestCodec.TryReadLocal(node, out local, out _));
            return local.SaveFolder;
        }

        private RaceFolder WriteSave(string name, RaceCreatePlan plan, string playerId = null)
        {
            string directory = Path.Combine(top, name), files = Path.Combine(directory, "Parsek", "Race");
            Directory.CreateDirectory(files);
            var mark = new ConfigNode("SCENARIO");
            mark.AddValue("name", RaceFormat.ScenarioModuleName);
            RaceLinkCodec.Write(mark, plan.Link);
            mark.SetValue("playerId", playerId ?? plan.Link.PlayerId);
            var root = new ConfigNode();
            root.AddNode("GAME").AddNode(mark);
            root.Save(Path.Combine(directory, "persistent.sfs"));
            File.WriteAllBytes(Path.Combine(files, RaceManifestCodec.RaceFileName), plan.RaceFile);
            File.WriteAllBytes(Path.Combine(files, RaceManifestCodec.LocalFileName), plan.LocalFile);
            return RaceFolder.ForSave(directory);
        }

        [Fact]
        public void ACopiedSave_IsToldFromARenamedOne_ByTheSaveItNames()
        {
            RaceCreatePlan plan = RaceCreatePlanTests.Plan();
            WriteSave("Race 1", plan);
            RaceFolder copy = WriteSave("Race 1 copy", plan);
            var local = new RaceLocal();
            logLines.Clear();
            // A save from before the name was noted, and one that has its own.
            Assert.Equal("Race 1 copy", RaceSaveCopy.Check(copy, plan.Link, local, "Race 1 copy", memory, RaceSaveScan.Read));
            local.SaveFolder = "Race 1 copy";
            Assert.Null(RaceSaveCopy.Check(copy, plan.Link, local, "Race 1 copy", memory, RaceSaveScan.Read));
            Assert.Null(memory.CopyOf);
            Assert.Empty(logLines);

            local.SaveFolder = "Race 1";
            Assert.Null(RaceSaveCopy.Check(copy, plan.Link, local, "Race 1 copy", memory, RaceSaveScan.Read));
            Assert.Equal("Race 1", memory.CopyOf);
            AssertSaid("[INFO][RaceSync] this save is a copy, nothing is shared from it: of=Race 1");

            // Another game has the name now, or nothing has.
            foreach (string save in new[] { "Race 1", "Gone", "../Race 1" })
            {
                memory = new SyncMemory();
                local.SaveFolder = save;
                WriteSave("Race 1", plan, InMemoryRaceFolder.PlayerId('7'));
                Assert.Equal("Race 1 copy", RaceSaveCopy.Check(copy, plan.Link, local, "Race 1 copy", memory, RaceSaveScan.Read));
                Assert.Null(memory.CopyOf);
                AssertSaid("[INFO][RaceSync] this save has a new name: before=" + save);
            }
        }
    }
}
