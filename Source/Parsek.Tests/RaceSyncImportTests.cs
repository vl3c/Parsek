using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Parsek.Tests.Generators;
using Parsek.Tests.Race.Sim;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The import of the rivals' standings (multiplayer R3E-18; design 6.3, 7.6): which standing is in
    /// effect, what reaches the cache and what never does, and what the player is told. It runs through the
    /// driver, over a synced folder in memory that <see cref="RaceFolderBuilder"/> fills.
    /// </summary>
    [Collection("Sequential")]
    public partial class RaceSyncImportTests : IDisposable
    {
        private const string Me = InMemoryRaceFolder.LocalPlayerId, Pc = "me";
        private const string AnaCache = "rivals/p_111111/", BoCache = "rivals/p_222222/";
        private static readonly string Ana = InMemoryRaceFolder.PlayerId('1'), Bo = InMemoryRaceFolder.PlayerId('2');

        private readonly List<string> logLines = new List<string>();
        private readonly List<string> messages = new List<string>();
        private readonly InMemoryRaceFolder folder = new InMemoryRaceFolder();
        private readonly FakeSyncedStore store = new FakeSyncedStore(SimSchedule.FromSeed(18));
        private readonly FakeClock clock = new FakeClock(RaceFolderBuilder.Utc("2026-12-23T20:00:00Z"));
        private readonly string temp = Path.Combine(Path.GetTempPath(), "parsek-race-import-" + Guid.NewGuid().ToString("N"));
        private StandingLook look = new StandingLook { DisplayName = "Vera", Look = 3, SiteSlot = 3 };
        private RaceFolderBuilder race;
        private FakeRaceTransport transport;
        private FakePublicState source;
        private SyncMemory memory;
        private SyncResult last;
        /// <summary>By the test, until the import has made it good.</summary>
        private bool cacheIsDamaged;
        /// <summary>The save's own <c>race.cfg</c> does not read.</summary>
        private bool withoutRaceFile;
        /// <summary>Null in a race without a content table.</summary>
        private CountedReader payload;

        public RaceSyncImportTests()
        {
            ParsekLog.ResetTestOverrides();
            RecordingStore.ResetForTesting();
            EffectiveState.ResetCachesForTesting();
            RaceGate.Clear(out _);
            RaceFreeze.ResetForTesting();
            Directory.CreateDirectory(temp);
            store.AddMachine(Pc);
            race = TwoPlayers();
            Joined(false);
            folder.With("own/player.cfg", OwnRecord());
            Put("players/" + Me + "/player.cfg", Bytes(OwnRecord()));
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.ScreenMessageSinkForTesting = (text, seconds) => messages.Add(text);
            StartGame();
        }

        public void Dispose()
        {
            RaceFreeze.ResetForTesting();
            RaceGate.Clear(out _);
            SettledSceneNotices.Clear();
            RecordingStore.ResetForTesting();
            EffectiveState.ResetCachesForTesting();
            ParsekLog.ResetTestOverrides();
            Directory.Delete(temp, true);
        }

        /// <summary>Ana has shared three times, three missions of four flights in all; Bo twice.</summary>
        private static RaceFolderBuilder TwoPlayers(string third = "a4")
        {
            var race = new RaceFolderBuilder();
            race.Player("Ana")
                .Fly(RaceFolderBuilder.Flight("a1", 100, 150, "Hopper")).Share("2026-12-22T18:30:00Z")
                .Fly(RaceFolderBuilder.Flight("a2", 200, 260, "Lander"), RaceFolderBuilder.Flight("a3", 210, 250)).Share("2026-12-22T19:00:00Z")
                .Fly(RaceFolderBuilder.Flight(third, 300, 400, "Orbiter").WithTerminalOrbit("Kerbin", 700000, 0.01, 0, 0, 0, 0, 400))
                .Share("2026-12-22T19:30:00Z");
            race.Player("Bo")
                .Fly(RaceFolderBuilder.Flight("b1", 90, 120)).Share("2026-12-22T18:40:00Z")
                .Fly(RaceFolderBuilder.Flight("b2", 130, 170)).Share("2026-12-22T18:50:00Z");
            return race;
        }

        // ------------------------------------------------------------------ the folder and the game

        private static ConfigNode OwnRecord(string joined = "2026-12-22T18:10:00Z")
        {
            return InMemoryRaceFolder.PlayerCfg(Me, "Vera", 3, 3, joined, InMemoryRaceFolder.RaceId);
        }

        private static byte[] Bytes(ConfigNode node)
        {
            return Encoding.UTF8.GetBytes(InMemoryRaceFolder.CfgText(node));
        }

        private void Put(string path, byte[] bytes)
        {
            store.Write(Pc, path, bytes);
        }

        /// <summary>What <c>local.cfg</c> says: false of a game that just joined, null of the creator's.</summary>
        private void Joined(bool? firstImportDone)
        {
            ConfigNode local = InMemoryRaceFolder.LocalCfg("Vera", 3);
            if (firstImportDone.HasValue)
                local.AddValue("firstImportDone", firstImportDone.Value ? "True" : "False");
            folder.With("local.cfg", local);
        }

        /// <summary>Makes the shared folder hold what the builder says, the files that are kept online as placeholders.</summary>
        private void WriteShared()
        {
            SortedDictionary<string, byte[]> files = race.Files();
            string[] online = race.Placeholders();
            foreach (string path in store.List(Pc, "").Select(f => f.Path).Where(p => !p.Contains(Me) && !files.ContainsKey(p)).ToArray())
            {
                store.Delete(Pc, path);
                Deliver();
            }
            foreach (KeyValuePair<string, byte[]> file in files)
            {
                byte[] there;
                Deliver();
                if (online.Contains(file.Key))
                    PutOnline(file.Key, file.Value);
                else if (!store.TryOpen(Pc, file.Key, out there, out _) || !there.SequenceEqual(file.Value))
                    Put(file.Key, file.Value);
            }
            store.RunUntilQuiet();
        }

        /// <summary>The store looks through all that is under way for each delivery: with ten thousand files that takes half a minute.</summary>
        private void Deliver()
        {
            if (store.PendingCount >= 100)
                store.RunUntilQuiet();
        }

        private void PutOnline(string path, byte[] bytes)
        {
            store.RunUntilQuiet();
            store.Policy(Pc).PlaceholderPerMille = 1000;
            store.ForeignEdit(path, bytes);
            store.RunUntilQuiet();
            store.Policy(Pc).PlaceholderPerMille = 0;
        }

        private byte[] SharedBytes(string path)
        {
            byte[] bytes;
            Assert.True(store.TryReadCloud(path, out bytes) || store.TryOpen(Pc, path, out bytes, out _), path);
            return bytes;
        }

        private void StartGame()
        {
            memory = new SyncMemory();
            source = new FakePublicState(memory.Files, source != null ? source.Flights.ToArray() : new FakePublicState.Flight[0]);
            transport = new FakeRaceTransport(store, Pc, folder) { Missing = transport != null && transport.Missing };
        }

        private RaceSyncDriver Begin(bool inFlight = false)
        {
            ConfigNode node;
            RaceLocal local;
            Assert.True(RaceCfgText.TryParse(folder.Files["local.cfg"], out node, out _));
            Assert.True(RaceManifestCodec.TryReadLocal(node, out local, out _));
            var driver = new RaceSyncDriver(folder);
            driver.OnSessionStart(source, clock, transport, new SyncInputs
            {
                PlayerId = Me, RaceId = InMemoryRaceFolder.RaceId, RaceFormat = withoutRaceFile ? 0 : 1, Memory = memory,
                Look = new StandingLook { DisplayName = look.DisplayName, Look = local.Look, Suit = local.Suit, SiteSlot = look.SiteSlot },
                LastStandingDigest = local.LastStandingDigest, FirstImportDone = local.FirstImportDone, Told = RaceTold.Read(local.Told),
                Race = withoutRaceFile ? null : race.Manifest, InFlight = inFlight,
            }, payload);
            return driver;
        }

        /// <summary>What Settings says of the sharing once the last look is over.</summary>
        private string line;
        private RaceBoard board;

        /// <summary>So many looks at the shared folder, each stayed in until everything is done.</summary>
        private void Poll(int polls = 1, int secondsApart = 60)
        {
            for (int i = 0; i < polls; i++)
            {
                RaceSyncDriver driver = Begin();
                for (int frame = 0; driver.Step(); frame++)
                {
                    Assert.True(frame < 5000, "it does not end");
                    if (!cacheIsDamaged)
                        AssertCacheIsSound();
                }
                last = RaceSimMachine.ResultOf(driver);
                line = RaceSettingsText.Sync(driver.Report, clock.UtcNow);
                board = driver.Board;
                driver.Stop();
                clock.AdvanceReal(TimeSpan.FromSeconds(secondsApart));
                AssertCacheIsSound();
                Assert.DoesNotContain(logLines, l => l.Contains("[ERROR]"));
            }
        }

        /// <summary>Whatever the folder holds: what has a name in the cache is what its owner proved.</summary>
        private void AssertCacheIsSound()
        {
            foreach (KeyValuePair<string, byte[]> file in folder.Files.Where(f => f.Key.StartsWith("rivals/") && f.Key.Contains("/")).ToArray())
            {
                string[] parts = file.Key.Split('/');
                string name = parts[parts.Length - 1];
                RaceFileName parsed;
                Standing standing;
                string reason;
                if (parts[2 < parts.Length ? 2 : 1] == "standings")
                {
                    bool read = StandingCodec.TryRead(file.Value, out standing, out reason);
                    Assert.True(read ? standing.PlayerId.StartsWith(parts[1]) && name == RaceFileNames.Standing(standing.Seq)
                        : reason == RaceLinkCodec.ReasonFormatNewer, file.Key + " " + reason);
                }
                else if (parts.Length > 3 && parts[2] == "payload")
                {
                    Assert.True(RaceFileNames.TryParse(name, out parsed, out _), file.Key);
                    Assert.Equal(parsed.Hash, RaceHash.Name64(file.Value));
                }
            }
        }

        private RivalStandingVerdict VerdictOf(string playerId)
        {
            return last.Verdicts.Single(v => v.PlayerId == playerId);
        }

        private string Said(string playerId)
        {
            RivalStandingVerdict v = VerdictOf(playerId);
            return string.Format(CultureInfo.InvariantCulture, "{0} {1} {2}/{3}", v.Outcome, v.AppliedSeq, v.FilesDone, v.FilesTotal);
        }

        private string[] Cached(string cache)
        {
            return folder.Files.Keys.Where(p => p.StartsWith(cache)).Select(p => p.Substring(cache.Length)).OrderBy(p => p, StringComparer.Ordinal).ToArray();
        }

        private int Exported()
        {
            return folder.Files.Keys.Count(p => p.StartsWith("own/standings/"));
        }

        private int Warnings()
        {
            return logLines.Count(l => l.Contains("[WARN]"));
        }

        /// <summary>The newest of Ana's files of that kind: a trajectory, a ghost or a tree file of her last mission.</summary>
        private string AnaNewest(string suffix)
        {
            Standing newest = race.Players[0].Newest;
            StandingRecording rec = newest.Recordings.Single(r => r.Id == "a4");
            return "players/" + Ana + "/payload/" + (suffix == ".cfg"
                ? "trees/" + RaceFileNames.Payload("tree-a4", newest.Trees.Single(t => t.Id == "tree-a4").Hash, suffix)
                : RaceFileNames.Payload("a4", suffix == ".prec" ? rec.Prec : rec.Ghost, suffix));
        }

        // ------------------------------------------------------------------ a folder without a fault

        [Fact]
        public void ANewcomer_HasEveryRivalsNewestStandingAndItsFiles_AndThenShares()
        {
            source.Flights.Add(new FakePublicState.Flight { Id = "v1" });
            WriteShared();
            Poll();
            Assert.Equal("Applied 3 11/11", Said(Ana));
            Assert.Equal("Applied 2 6/6", Said(Bo));
            Assert.Equal(17, last.FilesDone);
            Assert.Equal(17, last.FilesTotal);
            Assert.Equal(AnaCache.TrimEnd('/'), VerdictOf(Ana).CacheDir);
            Assert.Equal("Ana", VerdictOf(Ana).Manifest.DisplayName);
            Assert.Equal(new[] { "a1", "a2", "a3", "a4" }, VerdictOf(Ana).Shared.Recordings.Select(r => r.Id));
            // The names are the owner's; the older standing nobody needs is not fetched.
            string[] named = store.List(Pc, "players/" + Ana + "/payload").Select(f => f.Path.Substring(("players/" + Ana + "/").Length)).ToArray();
            Assert.Equal(named.Concat(new[] { "player.cfg", "standings/000003.pstd", "witness.cfg" }).OrderBy(p => p, StringComparer.Ordinal), Cached(AnaCache));
            Assert.Equal(1, Exported());
            Assert.Contains("firstImportDone = True", Encoding.UTF8.GetString(folder.Files["local.cfg"]));
            Assert.Contains(logLines, l => l.Contains("[INFO][RaceSync] rival: player=" + Ana + " outcome=Applied seq=3 flights=4"));
            Assert.Contains(logLines, l => l.Contains("[INFO][RaceSync] rivals' files: receiving done=0 of=17"));
            Assert.Contains(logLines, l => l.Contains("[INFO][RaceSync] rivals' files: received done=17 of=17"));
            Assert.Equal(0, Warnings());
            // To a newcomer everybody is new.
            Assert.Empty(messages);

            logLines.Clear();
            int writes = folder.Writes.Count;
            Poll();
            Assert.Equal("Applied 3 11/11", Said(Ana));
            Assert.DoesNotContain(folder.Writes.Skip(writes), p => p.StartsWith("rivals/"));
            StartGame();
            Poll();
            Assert.Equal("Applied 3 11/11", Said(Ana));
            // Her newest standing and the one before it are read again, and nothing that stays is written.
            Assert.DoesNotContain(folder.Writes.Skip(writes), p => p.StartsWith("rivals/") && p != "rivals/index.cfg" && !p.Contains("/incoming/"));
        }

        /// <summary>What a scene load finds the cache by (R3W-05's <c>RivalCache</c>), to the letter.</summary>
        [Fact]
        public void TheIndex_IsWhatTheReaderOfTheCacheExpects()
        {
            WriteShared();
            Poll();
            Assert.Equal("indexVersion = 1\nRIVAL\n{\n\tplayerId = " + Ana + "\n\tfolder = p_111111\n}\nRIVAL\n{\n\tplayerId = " + Bo
                + "\n\tfolder = p_222222\n}\n", Encoding.UTF8.GetString(folder.Files["rivals/index.cfg"]).Replace("\r\n", "\n"));
        }

        [Fact]
        public void TwoRivalsWhoseIdsBeginAlike_HaveFoldersOfTheirOwn_ForGood()
        {
            race = new RaceFolderBuilder();
            string twin = Ana.Substring(0, 20) + "22222222222222";
            race.Player("Ana").Fly(RaceFolderBuilder.Flight("a1", 100, 150)).Share("2026-12-22T18:30:00Z");
            WriteShared();
            Poll();
            Standing hers = race.Players[0].Newest;
            hers.PlayerId = twin;
            foreach (SyncedFileInfo file in store.List(Pc, "players/" + Ana).ToArray())
                Put(file.Path.Replace(Ana, twin), SharedBytes(file.Path));
            Put("players/" + twin + "/standings/000001.pstd", StandingCodec.Write(hers, 1));
            Put("players/" + twin + "/player.cfg", Bytes(InMemoryRaceFolder.PlayerCfg(twin, "Twin", 1, 1)));
            Poll();
            Assert.Equal("rivals/p_1111111111", VerdictOf(twin).CacheDir);
            Assert.Equal("Applied 1 3/3", Said(twin));
            StartGame();
            Poll();
            Assert.Equal("rivals/p_111111", VerdictOf(Ana).CacheDir);
            Assert.Equal("rivals/p_1111111111", VerdictOf(twin).CacheDir);
        }

        [Fact]
        public void TheExportComesFirst_AndTheTreesBeforeTheNewestFlights()
        {
            Joined(true);
            source.Flights.Add(new FakePublicState.Flight { Id = "v1" });
            WriteShared();
            RaceSyncDriver driver = Begin();
            int exported = -1, applied = -1;
            for (int frame = 0; driver.Step(); frame++)
            {
                if (exported < 0 && Exported() == 1)
                    exported = frame;
                if (applied < 0 && folder.Files.ContainsKey(AnaCache + "standings/000003.pstd"))
                    applied = frame;
            }
            Assert.InRange(exported, 0, applied - 1);
            string[] files = folder.Writes.Where(p => p.StartsWith(AnaCache + "payload/")).ToArray();
            Assert.All(files.Take(3), p => Assert.Contains("/trees/", p));
            Assert.Equal(new[] { "a4", "a4", "a2", "a2", "a3", "a3", "a1", "a1" }, files.Skip(3).Select(p => p.Split('/')[3].Split('.')[0]));
        }

        [Fact]
        public void TheStandingIsInEffect_BeforeItsFilesAreHere_AndTheCountRuns()
        {
            Joined(true);
            WriteShared();
            transport.PerStep = 1;
            RaceSyncDriver driver = Begin();
            var counts = new List<string>();
            while (driver.Step())
            {
                if (RaceSimMachine.ResultOf(driver).Verdicts.Exists(v => v.PlayerId == Ana && v.AppliedSeq == 3))
                    counts.Add(RaceSimMachine.ResultOf(driver).FilesDone + "/" + RaceSimMachine.ResultOf(driver).FilesTotal);
            }
            Assert.Equal("0/11", counts[0]);
            Assert.Contains("9/17", counts);
            Assert.Equal("17/17", RaceSimMachine.ResultOf(driver).FilesDone + "/" + RaceSimMachine.ResultOf(driver).FilesTotal);
        }

        [Fact]
        public void WhereverItIsCutOff_TheNextGameHasTheRest()
        {
            Joined(true);
            WriteShared();
            string[] all = null;
            for (int frames = 1; frames < 40; frames += 3)
            {
                foreach (string path in folder.Files.Keys.Where(p => p.StartsWith("rivals/")).ToArray())
                    folder.Files.Remove(path);
                StartGame();
                transport.PerStep = 1;
                RaceSyncDriver driver = Begin();
                for (int i = 0; i < frames; i++)
                {
                    driver.Step();
                    AssertCacheIsSound();
                }
                driver.Stop();
                Assert.False(driver.Step());
                StartGame();
                Poll();
                string[] now = folder.Files.Keys.Where(p => p.StartsWith("rivals/")).OrderBy(p => p).ToArray();
                Assert.Equal(all = all ?? now, now);
            }
        }

        // ------------------------------------------------------------------ which standing

        [Fact]
        public void AHalfSentNewest_HoldsNothingBack_AndAppliesWhenItIsWhole()
        {
            source.Flights.Add(new FakePublicState.Flight { Id = "v1" });
            race.Players[0].With(RaceFault.HalfSynced);
            WriteShared();
            Poll();
            Assert.Equal("KeptPrevious 2 8/8", Said(Ana));
            Assert.Equal("Something the others shared is still on its way.", line);
            Assert.Equal(1, Exported());
            Assert.Contains(logLines, l => l.Contains("[INFO][RaceSync] rival's standing is still arriving: player=" + Ana + " seq=3 reason=still-arriving"));
            race.Players[0].Repair();
            WriteShared();
            Poll();
            Assert.Equal("Applied 3 11/11", Said(Ana));
            Assert.Equal("Synced just now.", line);
            Assert.Equal(0, Warnings());
        }

        // catches: "up to date" while nobody knows what the rivals shared.
        [Fact]
        public void SettingsSaysUpToDate_OnlyWhenTheRivalsWereLookedAt()
        {
            WriteShared();
            Poll();
            Assert.Equal("Synced just now.", line);
            foreach (string fails in new[] { "players", "players/" + Ana + "/standings" })
            {
                transport.Fails[fails] = "io:IOException";
                // The import stops waiting for it at the third.
                for (int poll = 0; poll < 4; poll++)
                {
                    Poll();
                    Assert.Equal("A file cannot be read or written now. Parsek tries again every minute.", line);
                }
                transport.Fails.Clear();
            }
            RaceSyncDriver driver = Begin();
            var said = new List<string>();
            do
                said.Add(RaceSettingsText.Sync(driver.Report, clock.UtcNow));
            while (driver.Step());
            Assert.DoesNotContain(said, s => s.StartsWith("Synced "));
            Assert.Contains("Looking at what the others shared.", said);
            Assert.Equal("Synced just now.", RaceSettingsText.Sync(driver.Report, clock.UtcNow));
            transport.Missing = true;
            Poll();
            Assert.StartsWith("The folder is not there now.", line);
        }

        [Fact]
        public void SharesWhoseOwnersFileIsNotHereYet_AreStillOnTheirWay()
        {
            WriteShared();
            store.Delete(Pc, "players/" + Ana + "/player.cfg");
            Poll();
            Assert.Equal("KeptPrevious 0 0/0", Said(Ana));
            Assert.Equal("Something the others shared is still on its way.", line);
        }

        // catches: a file that did not come over leaves "up to date" standing.
        [Fact]
        public void AFileThatDidNotComeOver_IsStillOnItsWay()
        {
            WriteShared();
            transport.Fails[SharedPayloadOfAna()] = "io:IOException";
            Poll();
            Assert.Equal("Something the others shared is still on its way.", line);
            transport.Fails.Clear();
            Poll();
            Assert.Equal("Synced just now.", line);
        }

        private string SharedPayloadOfAna()
        {
            return store.List(Pc, "players/" + Ana + "/payload").First().Path;
        }

        /// <summary>A poll that is still asking says nothing new, and neither does one that gets no answer.</summary>
        [Fact]
        public void WhileTheNewestIsStillArriving_TheVerdictIsSaidOnce()
        {
            race.Players[0].With(RaceFault.HalfSynced);
            WriteShared();
            Poll();
            Assert.Equal("KeptPrevious 2 8/8", Said(Ana));
            logLines.Clear();
            transport.PerStep = 1;
            Poll(3);
            foreach (string fails in new[] { "players", "players/" + Ana + "/standings" })
            {
                transport.Fails[fails] = "io:IOException";
                Poll();
                Assert.Equal("KeptPrevious 2 8/8", Said(Ana));
                transport.Fails.Clear();
            }
            Assert.DoesNotContain(logLines, l => l.Contains(" outcome="));
            race.Players[0].Repair();
            WriteShared();
            Poll(2);
            Assert.Contains("rival: player=" + Ana + " outcome=Applied seq=3", Assert.Single(logLines, l => l.Contains(" outcome=")));
            // Its owner takes the new one back before it was whole.
            race.Players[0].Fly(RaceFolderBuilder.Flight("a5", 500, 510)).Share("2026-12-22T19:40:00Z").With(RaceFault.HalfSynced);
            WriteShared();
            Poll();
            Assert.Equal("KeptPrevious 3 11/11", Said(Ana));
            store.Delete(Pc, "players/" + Ana + "/standings/000004.pstd");
            Poll();
            Assert.Equal("Applied 3 11/11", Said(Ana));
        }

        /// <summary>A rival who stopped playing with a half-sent first share never keeps a newcomer from sharing.</summary>
        [Fact]
        public void ARivalWithNoWholeStanding_DoesNotHoldTheNewcomer()
        {
            source.Flights.Add(new FakePublicState.Flight { Id = "v1" });
            WriteShared();
            foreach (int seq in new[] { 1, 2 })
                store.Delete(Pc, "players/" + Ana + "/standings/" + RaceFileNames.Standing(seq));
            Put("players/" + Ana + "/standings/000003.pstd", SharedBytes("players/" + Ana + "/standings/000003.pstd").Take(400).ToArray());
            Poll();
            Assert.Equal("KeptPrevious 0 0/0", Said(Ana));
            Assert.Equal(1, Exported());
            Assert.DoesNotContain(Ana, Encoding.UTF8.GetString(folder.Files["rivals/index.cfg"]));
        }

        [Fact]
        public void AStandingKeptOnline_IsWaitedFor_AndHoldsANewcomerSoLong()
        {
            source.Flights.Add(new FakePublicState.Flight { Id = "v1" });
            WriteShared();
            string path = "players/" + Ana + "/standings/000003.pstd";
            PutOnline(path, SharedBytes(path));
            Poll(3);
            Assert.Equal("KeptPrevious 0 0/0", Said(Ana));
            Assert.Equal("Applied 2 6/6", Said(Bo));
            Assert.Equal(0, Exported());
            Assert.Contains(logLines, l => l.Contains("[INFO][RaceSync] not shared: reason=first-import"));
            Assert.Contains(Bo, Encoding.UTF8.GetString(folder.Files["rivals/index.cfg"]));
            // Who is ready does not wait for who is not, his name neither.
            Assert.Contains("player.cfg", Cached(BoCache));
            Assert.DoesNotContain("player.cfg", Cached(AnaCache));
            Poll();
            Assert.Equal("Applied 3 11/11", Said(Ana));
            Assert.Equal(1, Exported());
        }

        [Fact]
        public void FilesKeptOnline_FollowTheStanding_AndDoNotHoldTheOthersUp()
        {
            race.Players[0].With(RaceFault.Placeholder);
            WriteShared();
            Poll();
            Assert.Equal("Applied 3 9/11", Said(Ana));
            Assert.Equal("Applied 2 6/6", Said(Bo));
            Assert.Equal("15/17", last.FilesDone + "/" + last.FilesTotal);
            Assert.Contains("firstImportDone = True", Encoding.UTF8.GetString(folder.Files["local.cfg"]));
            Poll(3);
            Assert.Equal("Applied 3 11/11", Said(Ana));
        }

        [Fact]
        public void TheStandingInEffect_NeverGoesBack_WhateverTheFolderSays()
        {
            WriteShared();
            Poll();
            byte[] kept = folder.Files[AnaCache + "standings/000003.pstd"];
            race.Players[0].With(RaceFault.DeletedLatest);
            WriteShared();
            Poll();
            Assert.Equal("Applied 3 11/11", Said(Ana));
            foreach (SyncedFileInfo file in store.List(Pc, "players/" + Ana).ToArray())
                store.Delete(Pc, file.Path);
            StartGame();
            Poll();
            Assert.Equal("Applied 3 11/11", Said(Ana));
            Assert.Equal(kept, folder.Files[AnaCache + "standings/000003.pstd"]);
            Assert.Contains(Ana, Encoding.UTF8.GetString(folder.Files["rivals/index.cfg"]));
        }

        [Fact]
        public void ACacheThatWasDeletedOrDamaged_IsMadeAgain()
        {
            WriteShared();
            Poll();
            string[] all = folder.Files.Keys.OrderBy(p => p).ToArray();
            folder.Files.Remove(AnaCache + "standings/000003.pstd");
            folder.Files.Remove(folder.Files.Keys.First(p => p.StartsWith(AnaCache) && p.EndsWith(".prec")));
            Poll();
            Assert.Equal(all, folder.Files.Keys.OrderBy(p => p));
            Assert.Equal("Applied 3 11/11", Said(Ana));

            folder.Files[AnaCache + "standings/000003.pstd"] = new byte[10];
            StartGame();
            cacheIsDamaged = true;
            Poll();
            Assert.Equal("Applied 3 11/11", Said(Ana));
            Assert.Contains(logLines, l => l.Contains("[WARN][RaceSync] rival's kept standing not used: player=" + Ana + " seq=3 reason=other-bytes"));
            Assert.Empty(messages);
        }

        /// <summary>A power cut can leave a file under its name with nothing in it: the next game takes it again.</summary>
        [Theory]
        [InlineData(".cfg")]
        [InlineData(".prec")]
        [InlineData("_ghost.craft")]
        public void ADamagedFileOfTheCache_IsRightAgain_InTheNextGame(string suffix)
        {
            WriteShared();
            Poll();
            string shared = AnaNewest(suffix), kept = AnaCache + shared.Substring(("players/" + Ana + "/").Length);
            byte[] good = folder.Files[kept];
            folder.Files[kept] = new byte[good.Length];
            // One is missing too: what proves it is not read before it is right itself.
            Assert.True(folder.Files.Remove(AnaCache + AnaNewest(suffix == ".prec" ? "_ghost.craft" : ".prec").Substring(("players/" + Ana + "/").Length)));
            cacheIsDamaged = true;
            StartGame();
            Poll();
            Assert.Equal(good, folder.Files[kept]);
            Assert.Equal("Applied 3 11/11", Said(Ana));
            Assert.Equal(17, last.FilesTotal);

            // With nothing to take it from it is no file that is here.
            folder.Files[kept] = new byte[good.Length];
            store.Delete(Pc, shared);
            StartGame();
            Poll();
            Assert.False(folder.Files.ContainsKey(kept));
            Assert.Equal("Applied 3 10/11", Said(Ana));
            Assert.Equal("Applied 2 6/6", Said(Bo));
        }

        /// <summary>Another program holds it: that says nothing against its bytes.</summary>
        [Fact]
        public void AFileOfTheCacheThatCannotBeRead_IsStillHere_AndAskedForInTheNextPoll()
        {
            WriteShared();
            Poll();
            StartGame();
            string path = AnaNewest(".prec");
            transport.Fails[path] = "io:IOException";
            Poll();
            Assert.Equal("Applied 3 11/11", Said(Ana));
            transport.Fails.Clear();
            transport.AskedFor.Clear();
            Poll();
            Assert.Equal(new[] { path }, transport.AskedFor.Where(p => p.Contains("/payload/")));
        }

        [Fact]
        public void WhatIsHere_IsProvenOnceInAGame_AfterWhatIsNot()
        {
            WriteShared();
            Poll();
            race.Players[1].Fly(RaceFolderBuilder.Flight("b3", 180, 190)).Share("2026-12-22T19:00:00Z");
            WriteShared();
            StartGame();
            logLines.Clear();
            transport.PerStep = 1;
            Poll();
            string[] asked = transport.AskedFor.Where(p => p.Contains("/payload/")).Select(p => p.Split('/').Last()).ToArray();
            Assert.Equal(20, asked.Length);
            Assert.Equal(20, asked.Distinct().Count());
            int newest = Array.FindLastIndex(asked, p => p.StartsWith("b3."));
            // Her tree files prove the rest, so they come early; her eight flights' files after everything of Bo's that is new.
            Assert.Equal(3 + 2 + 1 + 2, newest + 1);
            Assert.All(asked.Skip(8), p => Assert.False(p.EndsWith(".cfg")));
            // What is only proven is not on its way.
            Assert.Contains(logLines, l => l.Contains("rivals' files: receiving done=17 of=20"));
            Assert.Contains(logLines, l => l.Contains("rivals' files: received done=20 of=20"));
            Assert.Equal(2, logLines.Count(l => l.Contains("rivals' files: rec")));

            transport.AskedFor.Clear();
            Poll(2);
            Assert.DoesNotContain(transport.AskedFor, p => p.Contains("/payload/"));
        }

        /// <summary>The transport works in the order it was asked, so what is open is what the next poll waits for.</summary>
        [Fact]
        public void OfManyFiles_SomeAreAskedForAtATime()
        {
            race = new RaceFolderBuilder();
            for (int i = 0; i < 70; i++)
                (i == 0 ? race.Player("Ana") : race.Players[0]).Fly(RaceFolderBuilder.Flight("a" + i, 100 + i, 150 + i));
            race.Players[0].Share("2026-12-22T18:30:00Z");
            WriteShared();
            transport.PerStep = 10;
            Poll();
            Assert.Equal("Applied 1 210/210", Said(Ana));
            Assert.Equal(RivalImport.MaxOpenFiles, transport.MostOpen);
            Assert.Contains(logLines, l => l.Contains("rivals' files: receiving done=0 of=210"));
            logLines.Clear();
            // The same for those that are only proven again.
            StartGame();
            transport.PerStep = 10;
            Poll();
            Assert.Equal(210, transport.AskedFor.Count(p => p.Contains("/payload/")));
            // And her standing, which is read again beside them.
            Assert.Equal(RivalImport.MaxOpenFiles + 1, transport.MostOpen);
            Assert.DoesNotContain(logLines, l => l.Contains("rivals' files: receiving"));
        }

        [Fact]
        public void AsManyFilesKeptOnline_DoNotHoldUpTheOneThatIsHere()
        {
            race = new RaceFolderBuilder();
            race.Player("Ana").Fly(Enumerable.Range(0, 34).Select(i => RaceFolderBuilder.Flight("a" + i, 100 + i, 150 + i)).ToArray()).Share("2026-12-22T18:30:00Z");
            WriteShared();
            foreach (string path in store.List(Pc, "players/" + Ana + "/payload").Select(f => f.Path).ToArray())
            {
                if (!path.Contains("/trees/") && !path.Contains("/a0."))
                    PutOnline(path, SharedBytes(path));
            }
            Poll();
            // The tree file, and the oldest flight's two behind the 66 that wait.
            Assert.Equal("Applied 1 3/69", Said(Ana));
        }

        [Fact]
        public void TheLastStandingBeforeTheEnd_IsFetchedToo_WithItsFiles()
        {
            race.EndsAt("2026-12-22T19:10:00Z");
            race.Players[0].Fly(RaceFolderBuilder.Flight("a5", 500, 510)).Share("2026-12-22T19:40:00Z").TakeBack("a2").Share("2026-12-22T19:50:00Z");
            WriteShared();
            Poll();
            Assert.Equal("Applied 5 9/9", Said(Ana));
            Assert.Equal(new[] { "standings/000002.pstd", "standings/000005.pstd" }, Cached(AnaCache).Where(p => p.StartsWith("standings/")));
            // The mission that was taken back since is in the last standing before the end.
            Assert.Contains(Cached(AnaCache), p => p.StartsWith("payload/a2.") && p.EndsWith(".prec"));
            Assert.Contains(logLines, l => l.Contains("rival's standing applied: player=" + Ana + " seq=2 flights=3 stamp=2026-12-22T19:00:00Z as the last before the end"));
            Assert.Equal("Applied 2 6/6", Said(Bo));
            Assert.Equal(new[] { "standings/000002.pstd" }, Cached(BoCache).Where(p => p.StartsWith("standings/")));

            int writes = folder.Writes.Count;
            Poll();
            StartGame();
            Poll();
            Assert.DoesNotContain(folder.Writes.Skip(writes), p => p.StartsWith(AnaCache + "standings/"));
            Assert.Equal("Applied 5 9/9", Said(Ana));
        }

        /// <summary>Of a clock that was set back the number decides, not the stamp (design 7.10).</summary>
        [Fact]
        public void TheHighestNumberBeforeTheEnd_Counts_NotTheLatestStamp()
        {
            race.EndsAt("2026-12-22T20:00:00Z");
            race.Players[0].Fly(RaceFolderBuilder.Flight("a5", 500, 510)).Share("2026-12-22T20:40:00Z")
                .Fly(RaceFolderBuilder.Flight("a6", 520, 530)).Share("2026-12-22T19:05:00Z")
                .Fly(RaceFolderBuilder.Flight("a7", 540, 550)).Share("2026-12-22T21:00:00Z");
            WriteShared();
            Poll();
            Assert.Equal(new[] { "standings/000005.pstd", "standings/000006.pstd" }, Cached(AnaCache).Where(p => p.StartsWith("standings/")));
        }

        /// <summary>The one that counts at the end can be the one in effect, and what the rows of the board ask of an older one is here.</summary>
        [Fact]
        public void TheVerdict_NamesTheLastBeforeTheEnd_AndGivesTheOlderOnes()
        {
            race.EndsAt("2026-12-22T19:30:00Z");
            WriteShared();
            Poll();
            // The end itself is after it.
            Assert.Equal(3, VerdictOf(Ana).Shared.Seq);
            Assert.Equal(2, VerdictOf(Ana).BeforeEnd.Seq);
            Assert.Same(VerdictOf(Bo).Shared, VerdictOf(Bo).BeforeEnd);
            Assert.Same(VerdictOf(Ana).BeforeEnd, VerdictOf(Ana).Kept(2));
            Assert.Null(VerdictOf(Ana).Kept(1));
            Assert.Null(VerdictOf(Bo).Kept(7));

            race.Manifest.EndRealTime = null;
            StartGame();
            Poll();
            Assert.Null(VerdictOf(Ana).BeforeEnd);
            Assert.Equal(2, VerdictOf(Ana).Kept(2).Seq);
        }

        // ------------------------------------------------------------------ what is of no use any more

        /// <summary>Ana's flight a4 goes on, a share a day, each brought here.</summary>
        private void AnaFliesOn(int first, int count, bool polls = true)
        {
            for (int day = first; day < first + count; day++)
            {
                race.Players[0].Fly(RaceFolderBuilder.Flight("a4", 300, 400 + day, "Orbiter").WithTerminalOrbit("Kerbin", 700000, 0.01, 0, 0, 0, 0, 400 + day))
                    .Share(string.Format(CultureInfo.InvariantCulture, "2026-12-23T{0:00}:00:00Z", day));
                if (!polls)
                    continue;
                WriteShared();
                Poll();
            }
        }

        private string[] CachedStandings()
        {
            return Cached(AnaCache).Where(p => p.StartsWith("standings/")).Select(p => p.Substring("standings/".Length, 6)).ToArray();
        }

        [Fact]
        public void OfARival_ThisPcKeepsWhatHisFolderKeeps()
        {
            race.Players[0].Reaches("Kerbin/Orbit", 350, "a4");
            WriteShared();
            Poll();
            AnaFliesOn(1, 3);
            // The date was new in 4: Ana's third was before the milestone.
            int since = VerdictOf(Ana).Shared.Milestones.Single().Since;
            Assert.Equal(4, since);
            // Of the three newest: a1, a2 and a3 with two files each, and three versions of a4 that look alike; and the missions of all.
            Assert.Equal(6 + 3 + 1, Cached(AnaCache).Count(p => p.StartsWith("payload/") && !p.StartsWith("payload/trees/")));
            Assert.Equal(2 + 3, Cached(AnaCache).Count(p => p.StartsWith("payload/trees/")));
            Assert.Contains(logLines, l => l.Contains("[INFO][RaceSync] rival's old files deleted: player=" + Ana + " standings=0 others=2 first="));
            Assert.Equal("Applied 6 11/11", Said(Ana));

            AnaFliesOn(4, 20);
            Assert.Equal(new[] { "000004" }.Concat(Enumerable.Range(7, 20).Select(n => n.ToString("000000", CultureInfo.InvariantCulture))), CachedStandings());
            Assert.Equal(6 + 3 + 1, Cached(AnaCache).Count(p => p.StartsWith("payload/") && !p.StartsWith("payload/trees/")));
            Assert.Equal(4, VerdictOf(Ana).Kept(since).Seq);
            Assert.Equal("Applied 26 11/11", Said(Ana));
            // Bo's are his own affair.
            Assert.Equal("Applied 2 6/6", Said(Bo));

            int deletions = logLines.Count(l => l.Contains("old files deleted"));
            StartGame();
            Poll(2);
            Assert.Equal(deletions, logLines.Count(l => l.Contains("old files deleted")));
            Assert.Equal(0, Warnings());
        }

        /// <summary>The scene ended, or the game, before anybody judged them.</summary>
        [Fact]
        public void ACopyThatNobodyTook_IsGoneAfterTheNextLook()
        {
            WriteShared();
            Poll();
            foreach (string name in new[] { "000002.pstd", "000003.pstd" + RaceFileNames.PartSuffix, "player.cfg", "notes.txt" })
                folder.Files[AnaCache + "incoming/" + name] = SharedBytes("players/" + Ana + "/player.cfg");
            Poll();
            Assert.Equal(new[] { "incoming/notes.txt" }, Cached(AnaCache).Where(p => p.StartsWith("incoming/")));
            Assert.Equal("Applied 3 11/11", Said(Ana));
            Assert.Equal(3, logLines.Count(l => l.Contains("[INFO][RaceSync] rival's stray copy deleted: player=" + Ana + " file=")));
        }

        /// <summary>The last before the end stays with its files, however many follow; what came after the end goes.</summary>
        [Fact]
        public void TheLastBeforeTheEnd_StaysWithItsFiles()
        {
            race.EndsAt("2026-12-22T19:10:00Z");
            race.Players[0].TakeBack("a2");
            WriteShared();
            Poll();
            AnaFliesOn(0, 23);
            Assert.Equal(2, VerdictOf(Ana).BeforeEnd.Seq);
            Assert.Contains("000002", CachedStandings());
            Assert.Equal(21, CachedStandings().Length);
            Assert.Contains(Cached(AnaCache), p => p.StartsWith("payload/a2.") && p.EndsWith(".prec"));
        }

        /// <summary>
        /// The save's race file is damaged, and the shared one takes its place or is out of reach. What is not
        /// known then deletes nothing, and the final board is the right one as soon as there is one.
        /// </summary>
        [Theory]
        [InlineData("cached", 1)]
        [InlineData("cached", 23)]
        [InlineData("offline", 1)]
        [InlineData("newpc", 1)]
        public void WithoutTheRaceFile_NothingWrongIsToldOrDeleted(string how, int more)
        {
            race = new RaceFolderBuilder();
            race.Player("Ana")
                .Fly(RaceFolderBuilder.Flight("a1", 100, 150, "Hopper")).Share("2026-12-22T18:30:00Z")
                .Fly(RaceFolderBuilder.Flight("a2", 200, 260, "Lander")).Reaches("Mun/Landing", 220, "a2").Share("2026-12-22T19:00:00Z")
                .Fly(RaceFolderBuilder.Flight("a4", 300, 400, "Orbiter")).Share("2026-12-22T19:30:00Z");
            race.Player("Bo")
                .Fly(RaceFolderBuilder.Flight("b1", 90, 120)).Share("2026-12-22T18:40:00Z")
                .Fly(RaceFolderBuilder.Flight("b2", 230, 270)).Reaches("Mun/Landing", 250, "b2").Share("2026-12-22T18:50:00Z");
            race.EndsAt("2026-12-22T19:10:00Z");
            WriteShared();
            if (how != "newpc")
                Poll();
            AnaFliesOn(0, more, how != "newpc");
            WriteShared();
            StartGame();
            withoutRaceFile = true;
            transport.Missing = how == "offline";
            Poll();
            withoutRaceFile = transport.Missing = false;
            for (int i = 0; i < 2; i++)
            {
                if (how != "offline" || i > 0)
                {
                    Assert.Equal(2, VerdictOf(Ana).BeforeEnd.Seq);
                    Assert.StartsWith("winners=" + Ana + " cutoffs=" + Ana + ":2,", last.Final.Describe());
                }
                Assert.Contains("000002", how == "newpc" && i == 0 ? new[] { "000002" } : CachedStandings());
                Poll();
            }
            Assert.Contains(Cached(AnaCache), p => p.StartsWith("payload/a2."));
            Assert.Single(messages, m => m.StartsWith("The game has ended"));
            Assert.Contains(messages, m => m.Contains("so far Ana leads"));
            Assert.DoesNotContain(messages, m => m.Contains("changed the final board"));
        }

        // ------------------------------------------------------------------ the older ones that "no retakes" asks

        /// <summary>Ana reaches a first with each of six shares, and shares once more.</summary>
        private void AnaReachesSixFirsts()
        {
            race = new RaceFolderBuilder();
            race.Manifest.NoRetakes = true;
            string[] firsts = { "Kerbin/Orbit", "Mun/Flyby", "Mun/Orbit", "Mun/Landing", "Minmus/Flyby", "Minmus/Orbit" };
            RacePlayerBuilder ana = race.Player("Ana");
            for (int i = 0; i <= firsts.Length; i++)
            {
                ana.Fly(RaceFolderBuilder.Flight("a" + i, 100 * i + 100, 100 * i + 150));
                if (i < firsts.Length)
                    ana.Reaches(firsts[i], 100 * i + 120, "a" + i);
                ana.Share(string.Format(CultureInfo.InvariantCulture, "2026-12-22T{0:00}:00:00Z", 10 + i));
            }
            race.Player("Bo").Fly(RaceFolderBuilder.Flight("b1", 90, 120)).Share("2026-12-22T18:40:00Z");
        }

        /// <summary>The older standings come all at once, and what the newcomer flew does not wait for them (design 7.6).</summary>
        [Fact]
        public void OlderStandingsKeptOnline_ComeTogether_AndDoNotHoldANewcomer()
        {
            AnaReachesSixFirsts();
            source.Flights.Add(new FakePublicState.Flight { Id = "v1" });
            WriteShared();
            foreach (string path in store.List(Pc, "players/" + Ana + "/standings").Select(f => f.Path).ToArray())
                PutOnline(path, SharedBytes(path));
            Poll(3);
            Assert.Equal(0, Exported());
            Poll();
            Assert.Equal(7, VerdictOf(Ana).AppliedSeq);
            Assert.Equal(1, Exported());
            Assert.Null(VerdictOf(Ana).Kept(1));
            Poll(3);
            Assert.All(Enumerable.Range(1, 6), seq => Assert.Equal(seq, VerdictOf(Ana).Kept(seq).Seq));
        }

        /// <summary>Of an older standing the rule asks what was seen. The files of its flights can be gone from the rival's folder.</summary>
        [Fact]
        public void AnOlderStandingWhoseFilesAreGone_IsKept()
        {
            AnaReachesSixFirsts();
            // The flight that won it goes on, so what the third standing names is of no use any more.
            race.Players[0].Fly(RaceFolderBuilder.Flight("a2", 300, 999)).Share("2026-12-22T19:00:00Z");
            WriteShared();
            Standing newest = race.Players[0].Newest;
            var named = new HashSet<string>(RivalFile.Of(newest).Select(f => f.Name));
            string[] old = store.List(Pc, "players/" + Ana + "/payload").Select(f => f.Path).Where(p => p.Split('/').Last().StartsWith("a2.")
                || p.Split('/').Last().StartsWith("a2_")).Where(p => !named.Contains(p.Split('/').Last())).ToArray();
            Assert.NotEmpty(old);
            foreach (string path in old)
                store.Delete(Pc, path);
            store.RunUntilQuiet();
            Poll();
            Assert.Equal(8, VerdictOf(Ana).AppliedSeq);
            Assert.Equal(3, VerdictOf(Ana).Kept(3).Seq);
        }

        /// <summary>
        /// The newest is withdrawn for a wrong file in the look in which the older ones come: they were asked for its
        /// dates, and none of them may come into effect without its own files.
        /// </summary>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void OlderStandings_ThatComeAfterTheNewestIsWithdrawn_AreNotTaken(bool hasOneBefore)
        {
            AnaReachesSixFirsts();
            if (hasOneBefore)
            {
                WriteShared();
                foreach (int seq in Enumerable.Range(3, 5))
                    store.Delete(Pc, "players/" + Ana + "/standings/" + RaceFileNames.Standing(seq));
                store.RunUntilQuiet();
                Poll();
                Assert.Equal(2, VerdictOf(Ana).AppliedSeq);
                AnaReachesSixFirsts();
                race.Players[0].Fly(RaceFolderBuilder.Flight("a2", 300, 999)).Share("2026-12-22T19:00:00Z");
            }
            WriteShared();
            Standing newest = race.Players[0].Newest;
            var named = new HashSet<string>(RivalFile.Of(newest).Select(f => f.Name));
            foreach (string path in store.List(Pc, "players/" + Ana).Select(f => f.Path).ToArray())
            {
                string name = path.Split('/').Last();
                if (name.StartsWith("a2.") && !named.Contains(name))
                    store.Delete(Pc, path);
                else if (path.Contains("/standings/") && name != RaceFileNames.Standing(newest.Seq))
                    PutOnline(path, SharedBytes(path));
            }
            Put("players/" + Ana + "/payload/" + RaceFileNames.Payload("a6", newest.Recordings.Single(r => r.Id == "a6").Prec, ".prec"), new byte[] { 1, 2, 3 });
            // The third look that counts is the fourth one, in which the files kept online are opened.
            Poll(1, 20);
            Poll(6);
            Assert.Contains(logLines, l => l.Contains("rival's standing withdrawn: player=" + Ana));
            if (hasOneBefore)
                Assert.StartsWith("KeptPrevious 2 ", Said(Ana));
        }

        /// <summary>The one before the newest was changed, and "no retakes" asks for it too: it is not taken for its dates.</summary>
        [Fact]
        public void AChangedOneBeforeTheNewest_ThatADateNames_IsStillNoticed()
        {
            race = new RaceFolderBuilder();
            race.Manifest.NoRetakes = true;
            RacePlayerBuilder ana = race.Player("Ana").Fly(RaceFolderBuilder.Flight("a1", 100, 150)).Share("2026-12-22T10:00:00Z")
                .Fly(RaceFolderBuilder.Flight("a2", 200, 250)).Reaches("Kerbin/Orbit", 220, "a2").Share("2026-12-22T11:00:00Z")
                .Fly(RaceFolderBuilder.Flight("a3", 300, 350)).Share("2026-12-22T12:00:00Z");
            ana.With(RaceFault.EditedOlder);
            WriteShared();
            Poll(2);
            Assert.Equal(3, VerdictOf(Ana).AppliedSeq);
            Assert.Null(VerdictOf(Ana).Kept(2));
            Poll(2);
            Assert.Equal(new[] { WitnessLog.Mark(WitnessLog.WordChain) }, VerdictOf(Ana).Marks);
        }

        /// <summary>The board is there without it, but what the rule could still take back is not told.</summary>
        [Fact]
        public void AMessage_WaitsForAnOlderStandingThatIsOnItsWay()
        {
            AnaReachesSixFirsts();
            race.EndsAt("2026-12-22T20:00:00Z");
            WriteShared();
            string path = "players/" + Ana + "/standings/000002.pstd";
            PutOnline(path, SharedBytes(path));
            Poll(3);
            Assert.NotNull(last.Final);
            Assert.Null(VerdictOf(Ana).Kept(2));
            Assert.Empty(messages);
            Poll();
            Assert.Equal(2, VerdictOf(Ana).Kept(2).Seq);
            Assert.Single(messages, m => m.StartsWith("The game has ended: so far Ana leads"));
            Poll();
            Assert.Single(messages);
        }

        /// <summary>A standing that is out of effect for one wrong file keeps the others until it is back.</summary>
        [Fact]
        public void AWithdrawnStanding_KeepsItsFiles()
        {
            race = new RaceFolderBuilder();
            race.Player("Ana")
                .Fly(RaceFolderBuilder.Flight("a1", 100, 150, "Hopper")).Share("2026-12-22T18:30:00Z")
                .Fly(RaceFolderBuilder.Flight("a2", 200, 260, "Lander"), RaceFolderBuilder.Flight("a3", 210, 250)).Share("2026-12-22T19:00:00Z");
            race.Player("Bo").Fly(RaceFolderBuilder.Flight("b1", 90, 120)).Share("2026-12-22T18:40:00Z");
            WriteShared();
            Poll();
            race = TwoPlayers();
            WriteShared();
            string path = AnaNewest(".prec");
            byte[] bad = (byte[])SharedBytes(path).Clone();
            bad[bad.Length / 2] ^= 1;
            Put(path, bad);
            Poll(4);
            Assert.StartsWith("KeptPrevious 2 ", Said(Ana));
            // What the withdrawn one names is not of no use: the file at fault can be right again.
            Assert.Contains(Cached(AnaCache), p => p.StartsWith("payload/a4."));
            WriteShared();
            Poll(3);
            Assert.Equal("Applied 3 11/11", Said(Ana));
            Assert.DoesNotContain(logLines, l => l.Contains("old files deleted"));
        }

        /// <summary>An update of a rival's Parsek, or a file that nobody knows, does not stop it; and a copy that is still made is no old file.</summary>
        [Fact]
        public void WhatCannotBeRead_StopsNothing_AndIsKept()
        {
            WriteShared();
            Poll();
            AnaFliesOn(1, 4);
            string part = AnaCache + "payload/" + RaceFileNames.Payload("a4", VerdictOf(Ana).Shared.Recordings.Single(r => r.Id == "a4").Prec, RaceFileNames.TrajectorySuffix)
                + RaceFileNames.PartSuffix;
            string oldPart = AnaCache + "payload/a4.0123456789abcdef.prec" + RaceFileNames.PartSuffix;
            cacheIsDamaged = true;
            folder.Files[part] = folder.Files[oldPart] = folder.Files[AnaCache + "payload/notes.txt"] = new byte[] { 1 };
            race.Players[0].With(RaceFault.NewerRaceFormat);
            AnaFliesOn(5, 1, false);
            WriteShared();
            RaceSyncDriver driver = Begin();
            while (driver.Step()) { }
            last = RaceSimMachine.ResultOf(driver);
            driver.Stop();
            Assert.StartsWith("NewerFormat 7 ", Said(Ana));
            Assert.Contains("000008", CachedStandings());
            Assert.True(folder.Files.ContainsKey(part));
            Assert.True(folder.Files.ContainsKey(AnaCache + "payload/notes.txt"));
            Assert.False(folder.Files.ContainsKey(oldPart));
        }

        // ------------------------------------------------------------------ files that are wrong

        [Theory]
        [InlineData(".cfg")]
        [InlineData(".prec")]
        [InlineData("_ghost.craft")]
        public void AFileThatStaysWrong_WithdrawsTheStanding_UntilItIsRight(string suffix)
        {
            WriteShared();
            string path = AnaNewest(suffix);
            byte[] good = SharedBytes(path), bad = (byte[])good.Clone();
            bad[bad.Length / 2] ^= 1;
            Put(path, bad);
            Poll(2);
            Assert.Equal("Applied 3 " + (suffix == ".cfg" ? 8 : 10) + "/11", Said(Ana));
            Poll();
            Assert.Equal("KeptPrevious 2 8/8", Said(Ana));
            Assert.Contains(logLines, l => l.Contains("[WARN][RaceSync] rival's standing withdrawn: player=" + Ana + " seq=3 file=" + path.Split('/').Last() + " reason=changed"));
            Assert.Equal(new[] { "standings/000002.pstd" }, Cached(AnaCache).Where(p => p.StartsWith("standings/")));
            Assert.Equal("Applied 2 6/6", Said(Bo));
            int warnings = Warnings();
            Poll(2);
            Assert.Equal("KeptPrevious 2 8/8", Said(Ana));
            Assert.Equal(warnings, Warnings());

            Put(path, good);
            Poll();
            Assert.Equal("Applied 3 11/11", Said(Ana));
            Assert.Contains(logLines, l => l.Contains("[INFO][RaceSync] rival's file is right again: player=" + Ana + " seq=3 file=" + path.Split('/').Last()));
        }

        /// <summary>A sync program writes a file under its own name while it arrives: other wrong bytes at each poll.</summary>
        [Fact]
        public void AFileThatStillGrows_WithdrawsNothing()
        {
            WriteShared();
            string path = AnaNewest(".prec");
            byte[] good = SharedBytes(path);
            for (int part = 1; part <= 5; part++)
            {
                Put(path, good.Take(good.Length * part / 6).ToArray());
                Poll();
                Assert.Equal("Applied 3 10/11", Said(Ana));
            }
            Put(path, good);
            Poll();
            Assert.Equal("Applied 3 11/11", Said(Ana));
        }

        [Fact]
        public void AFileOverItsLimit_IsNeverRead_AndSaidOnce()
        {
            race.Players[0].With(RaceFault.TooLargeStanding);
            WriteShared();
            Poll(2);
            Assert.Equal("KeptPrevious 2 8/8", Said(Ana));
            Assert.Equal(1, logLines.Count(l => l.Contains("[WARN][RaceSync] rival's standing refused: player=" + Ana + " seq=3 reason=too-large")));
            Assert.DoesNotContain(folder.Writes, p => p.EndsWith("incoming/000003.pstd"));
            // The two payload limits are the ones of the codecs that read the files.
            Assert.Equal(TrajectorySidecarV2.MaxBodyBytes, RacePayloadLimits.MaxTrajectoryFileBytes);
            Assert.Equal(SnapshotSidecarCodec.MaxPayloadBytes, RacePayloadLimits.MaxGhostFileBytes);
        }

        [Fact]
        public void ConflictCopies_AreNeverOpened_AndSaidOncePerFolder()
        {
            race.Players[0].With(RaceFault.ConflictCopies);
            WriteShared();
            Poll(2);
            Assert.Equal("Applied 3 11/11", Said(Ana));
            Assert.Equal(1, logLines.Count(l => l.Contains("[WARN][RaceSync] rival's files ignored: folder=players/" + Ana + "/standings count=3 first=000003 (1).pstd:conflict-copy")));
            Assert.Equal(1, logLines.Count(l => l.Contains("[WARN][RaceSync] rival's files ignored: folder=players/" + Ana + "/payload count=3 first=")));
            Assert.DoesNotContain(folder.Writes, p => p.Contains("(") || p.Contains("conflict"));
        }

        [Fact]
        public void APlayerCfgThatDoesNotRead_LeavesTheKeptOne()
        {
            WriteShared();
            Poll();
            byte[] kept = folder.Files[AnaCache + "player.cfg"];
            race.Players[0].With(RaceFault.HalfJoinRecord);
            WriteShared();
            StartGame();
            Poll();
            Assert.Equal(kept, folder.Files[AnaCache + "player.cfg"]);
            Assert.Equal("Ana", VerdictOf(Ana).Manifest.DisplayName);

            foreach (string path in folder.Files.Keys.Where(p => p.StartsWith("rivals/")).ToArray())
                folder.Files.Remove(path);
            StartGame();
            Poll();
            // Whose race it is cannot be told, so nothing of it is used, and nobody waits for it.
            Assert.Equal("KeptPrevious 0 0/0", Said(Ana));
            Assert.Empty(Cached(AnaCache));
            Assert.Contains(logLines, l => l.Contains("[WARN][RaceSync] rival's join record not used: player=" + Ana + " reason=truncated"));
            Assert.Equal("Applied 2 6/6", Said(Bo));
        }

        [Fact]
        public void APlayerOfAnotherRace_IsNoRival()
        {
            WriteShared();
            Put("players/" + Ana + "/player.cfg", Bytes(InMemoryRaceFolder.PlayerCfg(Ana, "Ana", 0, 0, raceId: "race_" + new string('9', 32))));
            Poll();
            Assert.Equal(new[] { Bo }, last.Verdicts.Select(v => v.PlayerId));
            Assert.Empty(Cached(AnaCache));
        }

        [Fact]
        public void ARecordOfAnotherPlayer_NamesNobody()
        {
            WriteShared();
            Put("players/" + Ana + "/player.cfg", SharedBytes("players/" + Bo + "/player.cfg"));
            Poll();
            Assert.Null(VerdictOf(Ana).Manifest);
            Assert.Empty(Cached(AnaCache));
            Assert.Contains(logLines, l => l.Contains("rival's join record not used: player=" + Ana + " reason=player-id-mismatch"));
            Assert.Equal("Applied 2 6/6", Said(Bo));
        }

        /// <summary>A name that a shared file brings is raw in the verdict (the reader of the cache cleans it) and clean on the screen.</summary>
        [Fact]
        public void ATaggedName_IsOnePlainLineInAMessage()
        {
            Joined(true);
            race.Players.RemoveAt(0);
            WriteShared();
            Poll();
            race = TwoPlayers();
            race.Players[0].With(RaceFault.NameWithTags);
            WriteShared();
            Poll();
            Assert.Contains("<b>", VerdictOf(Ana).Shared.Look.DisplayName);
            string said = Assert.Single(messages);
            Assert.Equal("b Ana joined the game", said);
        }

        // ------------------------------------------------------------------ what holds it, and the board after it

        private int Applied()
        {
            return logLines.Count(l => l.Contains("rival's standing applied"));
        }

        /// <summary>
        /// A flight that is done while the import runs was flown before what is still to come could be seen
        /// (design 7.5), so nothing more is taken in until it is out. Wherever that falls.
        /// </summary>
        [Fact]
        public void AFlightThatEndsInTheMiddle_HoldsTheRestBack_UntilItIsOut()
        {
            Joined(true);
            WriteShared();
            int stoppedShort = 0;
            for (int frames = 1; frames < 30; frames += 2)
            {
                foreach (string path in folder.Files.Keys.Where(p => p.StartsWith("rivals/") || p.StartsWith("own/standings/")).ToArray())
                    folder.Files.Remove(path);
                foreach (SyncedFileInfo file in store.List(Pc, "players/" + Me).Where(f => !f.Path.EndsWith("player.cfg")).ToArray())
                    store.Delete(Pc, file.Path);
                source = null;
                StartGame();
                transport.PerStep = 1;
                RaceSyncDriver driver = Begin();
                for (int i = 0; i < frames; i++)
                    driver.Step();
                int mark = logLines.Count;
                source.Pending = true;
                source.Flights.Add(new FakePublicState.Flight { Id = "v" + frames });
                clock.AdvanceReal(TimeSpan.FromSeconds(1));
                driver.Step();
                int applied = Applied(), cached = Cached(AnaCache).Length;
                for (int i = 0; i < 30; i++)
                    driver.Step();
                Assert.Equal(applied, Applied());
                Assert.Equal(cached, Cached(AnaCache).Length);
                stoppedShort += cached < 13 ? 1 : 0;

                source.Pending = false;
                clock.AdvanceReal(TimeSpan.FromSeconds(1));
                for (int i = 0; driver.Step(); i++)
                    Assert.True(i < 5000);
                last = RaceSimMachine.ResultOf(driver);
                driver.Stop();
                int isOut = logLines.FindIndex(mark, l => l.Contains("exported seq="));
                int at = logLines.FindIndex(mark, l => l.Contains("rival's standing applied"));
                Assert.True(isOut >= 0 && (at < 0 || at > isOut), frames + " frames: " + isOut + " " + at);
                Assert.Equal("Applied 3 11/11", Said(Ana));
                Assert.Equal("Applied 2 6/6", Said(Bo));
                logLines.Clear();
            }
            Assert.InRange(stoppedShort, 8, 15);
        }

        /// <summary>
        /// A scene that ends while rivals' files are on their way leaves nothing behind that the next one waits
        /// for: with the shared folder away, that one would be at work for ever and never ask again.
        /// </summary>
        [Theory]
        [InlineData(1)]
        [InlineData(2)]
        [InlineData(3)]
        [InlineData(5)]
        [InlineData(int.MaxValue)]
        public void ASceneThatEndsInTheMiddle_DoesNotKeepTheNextOneFromAskingAgain(int perStep)
        {
            WriteShared();
            for (int frames = 1; frames < 30; frames += 2)
            {
                foreach (string path in folder.Files.Keys.Where(p => p.StartsWith("rivals/")).ToArray())
                    folder.Files.Remove(path);
                StartGame();
                transport.PerStep = perStep;
                RaceSyncDriver driver = Begin();
                for (int i = 0; i < frames; i++)
                    driver.Step();
                driver.Stop();

                // Each scene has its own.
                transport = new FakeRaceTransport(store, Pc, folder) { Missing = true };
                driver = Begin();
                for (int i = 0; driver.Step(); i++)
                    Assert.True(i < 1000, "at work for ever after " + frames + " frames");
                transport.Missing = false;
                int polls = transport.Polls;
                clock.AdvanceReal(TimeSpan.FromSeconds(61));
                for (int i = 0; driver.Step(); i++)
                    Assert.True(i < 1000);
                Assert.Equal(polls + 1, transport.Polls);
                last = RaceSimMachine.ResultOf(driver);
                driver.Stop();
                Assert.Equal("Applied 3 11/11", Said(Ana));
            }
        }

        [Fact]
        public void InAFlight_NothingOfARivalComesIn_AndTheBoardHasWhatIsHere()
        {
            WriteShared();
            Poll();
            race.Players[0].Fly(RaceFolderBuilder.Flight("a5", 500, 600)).Share("2026-12-22T19:45:00Z");
            WriteShared();
            StartGame();
            int polls = transport.Polls;
            RaceSyncDriver driver = Begin(inFlight: true);
            for (int i = 0; i < 200; i++)
            {
                clock.AdvanceReal(TimeSpan.FromSeconds(1));
                driver.Step();
            }
            Assert.Equal(polls, transport.Polls);
            Assert.Equal(new[] { Ana, Bo, Me }.OrderBy(p => p, StringComparer.Ordinal),
                driver.Board.Players.Select(p => p.PlayerId).OrderBy(p => p, StringComparer.Ordinal));
            driver.Stop();
            Poll();
            Assert.Equal("Applied 4 14/14", Said(Ana));
        }

        /// <summary>A board from before the import can call a first new that a rival had taken by then.</summary>
        [Fact]
        public void TheNews_ComeOnlyAfterTheImportIsThrough()
        {
            WriteShared();
            transport.PerStep = 1;
            RaceSyncDriver driver = Begin();
            for (int i = 0; Applied() < 2; i++)
            {
                Assert.True(i < 200);
                Assert.Null(memory.Told);
                driver.Step();
            }
            for (int i = 0; driver.Step(); i++)
                Assert.True(i < 5000);
            Assert.NotNull(memory.Told);
            Assert.Equal(3, driver.Board.Players.Count);
            driver.Stop();

            // Away: the board stands on the cache, and nobody seems to have lost a first.
            StartGame();
            transport.Missing = true;
            driver = Begin();
            for (int i = 0; driver.Step(); i++)
                Assert.True(i < 100);
            Assert.Equal(3, driver.Board.Players.Count);
            Assert.Null(memory.Told);
        }

        // ------------------------------------------------------------------ when the folder cannot be read

        [Fact]
        public void AFolderThatIsAway_ChangesNothing_AndANewcomerWaits()
        {
            source.Flights.Add(new FakePublicState.Flight { Id = "v1" });
            WriteShared();
            transport.Missing = true;
            Poll(4);
            Assert.Equal(0, Exported());
            Assert.DoesNotContain(folder.Files.Keys, p => p.StartsWith("rivals/"));
            transport.Missing = false;
            Poll();
            Assert.Equal(1, Exported());
            transport.Missing = true;
            Poll();
            Assert.Contains(AnaCache + "standings/000003.pstd", folder.Files.Keys);
        }

        [Fact]
        public void AFolderThatGoesAwayInTheMiddle_LeavesASoundCache()
        {
            source.Flights.Add(new FakePublicState.Flight { Id = "v1" });
            WriteShared();
            transport.PerStep = 1;
            RaceSyncDriver driver = Begin();
            for (int i = 0; i < 14; i++)
                driver.Step();
            transport.Missing = true;
            for (int i = 0; driver.Step(); i++)
                Assert.True(i < 100);
            AssertCacheIsSound();
            Assert.Equal(0, Exported());
            driver.Stop();
            transport.Missing = false;
            transport.PerStep = int.MaxValue;
            Poll();
            Assert.Equal("Applied 3 11/11", Said(Ana));
            Assert.Equal(1, Exported());
        }

        /// <summary>A scene load reads the rivals the index names: a poll that is cut short must take none out of it.</summary>
        [Fact]
        public void WheneverTheFolderGoesAway_TheIndexAndTheVerdictsKeepEveryRival()
        {
            WriteShared();
            Poll();
            byte[] index = folder.Files["rivals/index.cfg"];
            int cutOff = 0;
            for (int frames = 0; frames < 45; frames++)
            {
                transport.Missing = false;
                StartGame();
                transport.PerStep = 1;
                RaceSyncDriver driver = Begin();
                for (int i = 0; i < frames; i++)
                    driver.Step();
                cutOff += transport.HasWork ? 1 : 0;
                transport.Missing = true;
                for (int i = 0; driver.Step(); i++)
                    Assert.True(i < 100);
                last = RaceSimMachine.ResultOf(driver);
                driver.Stop();
                Assert.Equal(index, folder.Files["rivals/index.cfg"]);
                Assert.Equal("Applied 3 11/11", Said(Ana));
                Assert.Equal("Applied 2 6/6", Said(Bo));
            }
            Assert.InRange(cutOff, 25, 44);
        }

        /// <summary>At the end of a Mission Rewatch the save's folder is put back as it was, the cache with it.</summary>
        [Fact]
        public void ARewatch_LeavesTheCacheAlone()
        {
            bool rewatching = false;
            RaceFreeze.Install(() => rewatching);
            WriteShared();
            transport.PerStep = 1;
            RaceSyncDriver driver = Begin();
            for (int frame = 0; frame < 20; frame++)
                Assert.True(driver.Step());
            int writes = folder.Writes.Count;
            rewatching = true;
            Assert.False(driver.Step());
            Assert.Equal(writes, folder.Writes.Count);
            RivalImport import = new RivalImport();
            import.Begin(new SyncPorts { Local = folder, Transport = transport }, new SharedOwnFiles(), new ImportingPlayer { PlayerId = Me });
            Assert.Null(import.Poll);
            Assert.False(import.HasWork);
        }

        [Fact]
        public void AnotherRacesFolder_IsNotImported()
        {
            WriteShared();
            Put("race.cfg", Bytes(InMemoryRaceFolder.RaceCfg("race_" + new string('9', 32))));
            Poll();
            Assert.Empty(last.Verdicts);
            Assert.DoesNotContain(folder.Files.Keys, p => p.StartsWith("rivals/"));
            // Somebody deleted it: this player's own folder says whose it is.
            store.Delete(Pc, "race.cfg");
            Poll();
            Assert.Equal("Applied 3 11/11", Said(Ana));
        }

        /// <summary>A file that something on this PC holds: the newcomer waits for three polls and no longer.</summary>
        [Theory]
        [InlineData("/standings/000003.pstd", "KeptPrevious 2 8/8")]
        [InlineData("/payload", "KeptPrevious 0 0/0")]
        [InlineData("/player.cfg", "KeptPrevious 0 0/0")]
        public void WhatCannotBeRead_HoldsANewcomerForThreePolls(string path, string verdict)
        {
            source.Flights.Add(new FakePublicState.Flight { Id = "v1" });
            WriteShared();
            transport.Fails["players/" + Ana + path] = "io:IOException";
            Poll(2);
            Assert.Equal(verdict, Said(Ana));
            Assert.Equal(0, Exported());
            Poll();
            Assert.Equal(1, Exported());
            transport.Fails.Clear();
            Poll();
            Assert.Equal("Applied 3 11/11", Said(Ana));
        }

        [Fact]
        public void WhenThePlayersCannotBeListed_TheKeptOnesStay()
        {
            WriteShared();
            Poll();
            transport.Fails["players"] = "io:IOException";
            StartGame();
            transport.Fails["players"] = "io:IOException";
            Poll();
            Assert.Equal("Applied 3 11/11", Said(Ana));
            Assert.Contains(logLines, l => l.Contains("[WARN][RaceSync] rivals not listed: reason=io:IOException"));
        }

        [Fact]
        public void AStandingThatCannotBeKept_IsNotInEffect()
        {
            WriteShared();
            folder.FailWriteTo = AnaCache + "standings/000003.pstd";
            Poll();
            Assert.Equal("KeptPrevious 2 8/8", Said(Ana));
            Assert.Contains(logLines, l => l.Contains("[WARN][RaceSync] rival's standing not kept: player=" + Ana + " seq=3 reason=io:IOException"));
            folder.FailWriteTo = null;
            Poll();
            Assert.Equal("Applied 3 11/11", Said(Ana));
        }

        // ------------------------------------------------------------------ seats, clashes and messages

        [Fact]
        public void SomebodyNew_IsToldOnce_AndNotWhenTheCacheIsMadeAgain()
        {
            Joined(null);
            Poll();
            Assert.Empty(messages);
            WriteShared();
            Poll();
            Assert.Equal(new[] { "Ana joined the game", "Bo joined the game" }, messages);
            Assert.Contains(logLines, l => l.Contains("[INFO][RaceSync] Message posted: Ana joined the game"));
            Poll();
            StartGame();
            Poll();
            foreach (string path in folder.Files.Keys.Where(p => p.StartsWith("rivals/")).ToArray())
                folder.Files.Remove(path);
            StartGame();
            Poll();
            Assert.Equal(2, messages.Count);
        }

        [Theory]
        [InlineData("2026-12-24T00:00:00Z", true)]
        [InlineData("2026-12-23T00:00:00Z", false)]
        public void SomebodyNewAfterTheEnd_IsNotAnnounced(string end, bool told)
        {
            race.EndsAt(end);
            Joined(null);
            Poll();
            WriteShared();
            Poll();
            Assert.Equal(told ? new[] { "Ana joined the game", "Bo joined the game" } : new string[0], messages.Where(m => m.EndsWith(" joined the game")));
            Assert.Equal(!told, logLines.Any(l => l.Contains("[INFO][RaceSync] joined after the end, not announced: player=" + Ana)));
        }

        /// <summary>His first import takes more than a game: the index is there by the second one, and still nobody is new.</summary>
        [Fact]
        public void ANewcomer_IsToldOfNobody_AlsoInHisSecondGame()
        {
            WriteShared();
            string path = "players/" + Ana + "/standings/000003.pstd";
            PutOnline(path, SharedBytes(path));
            Poll();
            Assert.Contains(Bo, Encoding.UTF8.GetString(folder.Files["rivals/index.cfg"]));
            StartGame();
            Poll(4);
            Assert.Equal("Applied 3 11/11", Said(Ana));
            Assert.Empty(messages);
        }

        [Fact]
        public void SomebodyWhoSharedNothingYet_IsNotNew()
        {
            Joined(null);
            Poll();
            WriteShared();
            foreach (SyncedFileInfo file in store.List(Pc, "players/" + Ana + "/standings").ToArray())
                store.Delete(Pc, file.Path);
            Poll();
            Assert.Equal(new[] { "Bo joined the game" }, messages);
            Assert.Equal("KeptPrevious 0 0/0", Said(Ana));
            Assert.Equal("Ana", VerdictOf(Ana).Manifest.DisplayName);
        }

        [Fact]
        public void TheFifthPlayer_IsToldOnce_AndSharesNothing()
        {
            race = new RaceFolderBuilder();
            foreach (string name in new[] { "Ana", "Bo", "Cy", "Dan" })
                race.Player(name).Fly(RaceFolderBuilder.Flight("f-" + name, 100, 150)).Share("2026-12-22T19:00:00Z");
            source.Flights.Add(new FakePublicState.Flight { Id = "v1" });
            WriteShared();
            Poll(2);
            Assert.Equal(new[] { "This game already has four players." }, messages);
            Assert.Equal(0, Exported());
            StartGame();
            source.Flights.Add(new FakePublicState.Flight { Id = "v2", Tree = "t2" });
            Poll();
            Assert.Single(messages);
            Assert.Equal(0, Exported());
            Assert.Contains(logLines, l => l.Contains("[INFO][RaceSync] not shared: reason=no-seat"));
            Assert.Equal(4, last.Verdicts.Count);
        }

        /// <summary>His record came late, with an earlier join time than four who have shared.</summary>
        [Fact]
        public void ALateRecord_TakesNobodysSeat()
        {
            race = new RaceFolderBuilder();
            foreach (string name in new[] { "Ana", "Bo", "Cy" })
                race.Player(name).Fly(RaceFolderBuilder.Flight("f-" + name, 100, 150)).Share("2026-12-22T19:00:00Z");
            source.Flights.Add(new FakePublicState.Flight { Id = "v1" });
            WriteShared();
            Poll();
            Assert.Equal(1, Exported());
            race.Player("Eve", joined: "2026-12-22T17:56:00Z");
            WriteShared();
            Poll();
            Assert.Equal(3, last.Verdicts.Count);
            Assert.Contains(logLines, l => l.Contains("[WARN][RaceSync] no seat: player=" + race.Players[3].Id));
            Assert.DoesNotContain(race.Players[3].Id, Encoding.UTF8.GetString(folder.Files["rivals/index.cfg"]));
            Assert.Empty(messages);
        }

        /// <summary>A fifth whose game shared all the same: a scene load must not find him among the rivals.</summary>
        [Fact]
        public void AFifthWhoSharedNevertheless_IsNoRival()
        {
            race = new RaceFolderBuilder();
            foreach (string name in new[] { "Ana", "Bo", "Cy" })
                race.Player(name).Fly(RaceFolderBuilder.Flight("f-" + name, 100, 150)).Share("2026-12-22T19:00:00Z");
            source.Flights.Add(new FakePublicState.Flight { Id = "v1" });
            WriteShared();
            Poll();
            race.Player("Eve", joined: "2026-12-22T19:30:00Z").Fly(RaceFolderBuilder.Flight("f-Eve", 100, 150)).Share("2026-12-22T19:40:00Z");
            WriteShared();
            Poll(2);
            string eve = race.Players[3].Id, index = Encoding.UTF8.GetString(folder.Files["rivals/index.cfg"]);
            Assert.DoesNotContain(last.Verdicts, v => v.PlayerId == eve);
            Assert.DoesNotContain(eve, index);
            Assert.Contains(Ana, index);
            Assert.Empty(messages);
        }

        /// <summary>Four have shared and I am one of them: a folder that cannot be asked does not take my seat.</summary>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void MyOwnStandings_CountForMySeat_WhenTheirFolderCannotBeListed(bool deleted)
        {
            race = new RaceFolderBuilder();
            foreach (string name in new[] { "Ana", "Bo", "Cy" })
                race.Player(name).Fly(RaceFolderBuilder.Flight("f-" + name, 100, 150)).Share("2026-12-22T19:00:00Z");
            source.Flights.Add(new FakePublicState.Flight { Id = "v1" });
            WriteShared();
            Poll();
            race.Player("Eve", joined: "2026-12-22T19:30:00Z").Fly(RaceFolderBuilder.Flight("f-Eve", 100, 150)).Share("2026-12-22T19:40:00Z");
            WriteShared();
            string own = "players/" + Me + "/standings";
            StartGame();
            if (deleted)
                store.Delete(Pc, own + "/000001.pstd");
            else
                transport.Fails[own] = "io:IOException";
            Poll();
            // Where the folder answers, it is what all the others go by.
            Assert.Equal(deleted, messages.Contains("This game already has four players."));
            Assert.Equal(deleted, last.Verdicts.Exists(v => v.PlayerId == race.Players[3].Id));
        }

        [Fact]
        public void ALookThatAnEarlierJoinerHas_ChangesForGood_AndIsToldOnce()
        {
            race.Players[1].Look.Look = 3;
            race.Players[1].Fly(RaceFolderBuilder.Flight("b3", 180, 190)).Share("2026-12-22T19:00:00Z");
            source.Flights.Add(new FakePublicState.Flight { Id = "v1" });
            WriteShared();
            Poll();
            Assert.Equal(new[] { "Bo already has your color. Yours changes at the next load." }, messages);
            Assert.Contains("look = 1", Encoding.UTF8.GetString(folder.Files["local.cfg"]));
            Standing own = OwnMirror.Scan(folder, Me).Latest;
            Assert.Equal(1, own.Look.Look);
            // Another color, the same suit.
            Assert.Equal(3, own.Look.Wears);
            StartGame();
            Poll();
            Assert.Single(messages);
            Assert.Equal(1, Exported());
        }

        /// <summary>Change player writes the file while the driver holds what the visit began with.</summary>
        [Theory]
        [InlineData("3", "2", "1", "2")]
        [InlineData("2", "0", "2", "0")]
        [InlineData("2", null, "2", null)]
        public void ALookPickedInTheSameVisit_StaysWhenTheColorsClash(string color, string suit, string colorAfter, string suitAfter)
        {
            race.Players[1].Look.Look = 3;
            race.Players[1].Fly(RaceFolderBuilder.Flight("b3", 180, 190)).Share("2026-12-22T19:00:00Z");
            WriteShared();
            RaceSyncDriver driver = Begin();
            ConfigNode local;
            Assert.True(RaceCfgText.TryParse(folder.Files["local.cfg"], out local, out _));
            local.SetValue("look", color, true);
            if (suit != null)
                local.SetValue("suit", suit, true);
            folder.With("local.cfg", local);
            while (driver.Step()) { }
            driver.Stop();
            Assert.Single(messages);
            Assert.True(RaceCfgText.TryParse(folder.Files["local.cfg"], out local, out _));
            Assert.Equal(colorAfter, local.GetValue("look"));
            Assert.Equal(suitAfter, local.GetValue("suit"));
        }

        [Fact]
        public void TheEarlierJoiner_KeepsTheLook()
        {
            folder.With("own/player.cfg", OwnRecord("2026-12-22T17:57:00Z"));
            race.Players[1].Look.Look = 3;
            race.Players[1].Fly(RaceFolderBuilder.Flight("b3", 180, 190)).Share("2026-12-22T19:00:00Z");
            WriteShared();
            Poll();
            Assert.Empty(messages);
            Assert.Contains("look = 3", Encoding.UTF8.GetString(folder.Files["local.cfg"]));
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void OnOneSite_TheLaterJoinerMoves_OrIsToldThatHeStays_AndOnce(bool launched)
        {
            race = new RaceFolderBuilder();
            race.Player("Ana").Fly(RaceFolderBuilder.Flight("a1", 100, 150)).Share("2026-12-22T19:00:00Z");
            race.Player("Bo", site: 3).Fly(RaceFolderBuilder.Flight("b1", 100, 150)).Share("2026-12-22T19:00:00Z");
            if (launched)
                source.Flights.Add(new FakePublicState.Flight { Id = "v1" });
            WriteShared();
            Poll();
            Assert.Contains(logLines, l => l.Contains("[WARN][RaceSync] same space center: player=" + Bo + " later=True moveTo=" + (launched ? "-1" : "1")));
            Assert.Equal(launched ? 3 : 1, OwnMirror.Scan(folder, Me).Latest.Look.SiteSlot);
            Assert.Equal(launched ? 3 : 1, SiteNow());
            look.SiteSlot = SiteNow();
            StartGame();
            Poll();
            Assert.Equal(launched ? "Bo has the same space center as you. You both keep it."
                : "Bo joined at the same moment and has space center 4. Yours is now space center 2, from the next scene on.", Assert.Single(messages));
        }

        /// <summary>The site that the next scene of this save is entered at.</summary>
        private int SiteNow()
        {
            ConfigNode mark = RaceLinkCodecTests.BuildLinkNode();
            mark.SetValue("playerId", Me);
            mark.SetValue("siteSlot", "3");
            return int.Parse(RaceSession.MarkNow(mark, folder).GetValue("siteSlot"));
        }

        /// <summary>The later look and the later site are settled in one go, and one standing says both.</summary>
        [Fact]
        public void OnOneSiteInOneLook_BothChangeAtOnce()
        {
            race = new RaceFolderBuilder();
            race.Player("Ana").Fly(RaceFolderBuilder.Flight("a1", 100, 150)).Share("2026-12-22T19:00:00Z");
            race.Player("Bo", site: 3).Fly(RaceFolderBuilder.Flight("b1", 100, 150)).Share("2026-12-22T19:00:00Z");
            race.Players[1].Look.Look = 3;
            race.Players[1].Fly(RaceFolderBuilder.Flight("b2", 180, 190)).Share("2026-12-22T19:10:00Z");
            WriteShared();
            Joined(true);
            Poll();
            Assert.Equal(2, messages.Count);
            Assert.StartsWith("Bo already has your color.", messages[0]);
            Assert.StartsWith("Bo joined at the same moment", messages[1]);
            Standing own = OwnMirror.Scan(folder, Me).Latest;
            Assert.Equal(1, own.Look.SiteSlot);
            Assert.Equal(1, own.Look.Look);
        }

        /// <summary>He started over: the shared folder knows more of him than this save, which may be a flight.</summary>
        [Fact]
        public void WithMoreOfHimInTheSharedFolder_HeStays()
        {
            race = new RaceFolderBuilder();
            race.Player("Ana").Fly(RaceFolderBuilder.Flight("a1", 100, 150)).Share("2026-12-22T19:00:00Z");
            race.Player("Bo", site: 3).Fly(RaceFolderBuilder.Flight("b1", 100, 150)).Share("2026-12-22T19:00:00Z");
            WriteShared();
            Put(RacePaths.SharedStandings(Me) + "/" + RaceFileNames.Standing(4), new byte[] { 1 });
            store.RunUntilQuiet();
            Poll();
            Assert.Equal(3, SiteNow());
            Assert.Empty(messages);
        }

        // ------------------------------------------------------------------ flights that left (R3E-22)

        [Fact]
        public void AnOlderSave_SaysHowManyFlightsLeft_Once()
        {
            Joined(true);
            foreach (int i in new[] { 1, 2, 3 })
                source.Flights.Add(new FakePublicState.Flight { Id = "v" + i, Tree = "t" + i });
            Poll();
            Assert.Empty(messages);
            // A quickload: two missions are gone, and a new flight says that this is the save he plays.
            source.Flights.RemoveRange(1, 2);
            source.Flights.Add(new FakePublicState.Flight { Id = "v4", Tree = "t4" });
            Poll();
            Assert.Equal(new[] { "2 shared flights left the game" }, messages);
            Assert.Equal(1, logLines.Count(l => l.Contains("[INFO][RaceSync] Message posted: 2 shared flights left the game")));
            Poll();
            Assert.Single(messages);
            source.Flights.RemoveAt(0);
            Poll();
            Assert.Equal("1 shared flight left the game", messages[1]);
        }

        /// <summary>In a flight the shared folder still has them. One that comes back before its end never left.</summary>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void WhatLeftDuringAFlight_IsSaidAfterIt(bool oneComesBack)
        {
            Joined(true);
            foreach (int i in new[] { 1, 2, 3 })
                source.Flights.Add(new FakePublicState.Flight { Id = "v" + i, Tree = "t" + i });
            WriteShared();
            Poll();
            FakePublicState.Flight back = source.Flights[1];
            source.Flights.RemoveRange(1, 2);
            RaceSyncDriver driver = Begin(inFlight: true);
            source.Flights.Add(new FakePublicState.Flight { Id = "v4", Tree = "t4" });
            int before = Exported();
            Seconds(driver, 3);
            Assert.Equal(before + 1, Exported());
            Assert.Empty(messages);
            if (oneComesBack)
                source.Flights.Add(back);
            Seconds(driver, 3);
            driver.Stop();
            Assert.Empty(messages);
            Poll();
            Assert.Equal(new[] { oneComesBack ? "1 shared flight left the game" : "2 shared flights left the game" }, messages);
            Poll();
            Assert.Single(messages);
        }

        /// <summary>A flight has no polls, and a save changes nothing that the player has.</summary>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AFlightWhoseFilesAreSavedLater_IsSharedASecondAfterTheSave(bool inFlight)
        {
            Joined(true);
            WriteShared();
            Poll();
            RaceSyncDriver driver = Begin(inFlight);
            source.Held["t1"] = "files-dirty";
            source.Flights.Add(new FakePublicState.Flight { Id = "v1", Tree = "t1" });
            Seconds(driver, 5);
            int before = Exported(), snapshots = source.Snapshots;
            Seconds(driver, 5);
            Assert.Equal(snapshots, source.Snapshots);
            source.Held.Clear();
            Seconds(driver, 2);
            Assert.Equal(before + 1, Exported());
            driver.Stop();
        }

        [Fact]
        public void AReFly_AndAMissionThatCannotBeRead_AreNoneThatLeft()
        {
            Joined(true);
            source.Flights.Add(new FakePublicState.Flight { Id = "v1" });
            source.Flights.Add(new FakePublicState.Flight { Id = "v2" });
            source.Flights.Add(new FakePublicState.Flight { Id = "w1", Tree = "t2" });
            Poll();
            source.Flights[1] = new FakePublicState.Flight { Id = "v3" };
            Poll();
            Assert.Equal(2, Exported());
            source.Held["t2"] = "dirty";
            source.Flights[1].Version = 2;
            Poll();
            Assert.Equal(3, Exported());
            Assert.Contains(OwnMirror.Scan(folder, Me).Latest.Recordings, r => r.Id == "w1");
            Assert.Empty(messages);
        }

        /// <summary>It is flown again and its new files are not ready: it is gone from this standing and not from the race.</summary>
        [Fact]
        public void AMissionThatWaitsForItsFiles_HasNotLeft()
        {
            Joined(true);
            source.Flights.Add(new FakePublicState.Flight { Id = "v1" });
            source.Flights.Add(new FakePublicState.Flight { Id = "w1", Tree = "t2" });
            Poll();
            source.Flights[1] = new FakePublicState.Flight { Id = "w2", Tree = "t2" };
            source.Held["t2"] = "files-dirty";
            source.Flights.Add(new FakePublicState.Flight { Id = "x1", Tree = "t3" });
            Poll();
            Assert.Equal(new[] { "t1", "t3" }, OwnMirror.Scan(folder, Me).Latest.Trees.Select(t => t.Id));
            Assert.Empty(messages);
            source.Held.Clear();
            Poll();
            Assert.Equal(new[] { "t1", "t2", "t3" }, OwnMirror.Scan(folder, Me).Latest.Trees.Select(t => t.Id));
            Assert.Empty(messages);
        }
    }
}
