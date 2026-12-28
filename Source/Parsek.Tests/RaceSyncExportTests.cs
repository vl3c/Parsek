using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Parsek.Tests.Generators;
using Parsek.Tests.Race.Sim;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Writing a standing to the own mirror (multiplayer R3E-04; design 6.3, 6.5, 7.5): what is written
    /// and in which order, when nothing is, how it is stamped, and what a game that ends in between leaves.
    /// Everything runs through the driver, as a session does it.
    /// </summary>
    [Collection("Sequential")]
    public partial class RaceSyncExportTests : IDisposable
    {
        private const string Me = InMemoryRaceFolder.LocalPlayerId;
        private static readonly DateTime Eight = new DateTime(2026, 12, 22, 20, 0, 0, DateTimeKind.Utc);

        private readonly List<string> logLines = new List<string>();
        private readonly InMemoryRaceFolder folder = new InMemoryRaceFolder().With("local.cfg", InMemoryRaceFolder.LocalCfg());
        private readonly FakeClock clock = new FakeClock(Eight);
        private readonly FakePublicState.Flight a = new FakePublicState.Flight { Id = "a" };
        private readonly FakePublicState.Flight b = new FakePublicState.Flight { Id = "b", Tree = "t2" };
        private StandingLook look = new StandingLook { DisplayName = "Vera", Look = 1, SiteSlot = 2 };
        private StandingGame game;
        private int raceFormat = 1;
        private RaceManifest race;
        private SyncMemory memory;
        private FakePublicState source;

        public RaceSyncExportTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekLog.VerboseOverrideForTesting = true;
            RaceGate.Clear(out _);
            RaceFreeze.ResetForTesting();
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

        /// <summary>The game is started again: nothing is remembered but what the files say.</summary>
        private void StartGame()
        {
            memory = new SyncMemory();
            source = new FakePublicState(memory.Files, source != null ? source.Flights.ToArray() : new FakePublicState.Flight[0]);
        }

        private RaceSyncDriver Begin()
        {
            folder.Writes.Clear();
            folder.Reads.Clear();
            logLines.Clear();
            byte[] bytes;
            ConfigNode node = null;
            RaceLocal local = null;
            if (folder.Files.TryGetValue("local.cfg", out bytes) && RaceCfgText.TryParse(bytes, out node, out _))
                RaceManifestCodec.TryReadLocal(node, out local, out _);
            var driver = new RaceSyncDriver(folder);
            driver.OnSessionStart(source, clock, null, new SyncInputs
            {
                PlayerId = Me, RaceFormat = raceFormat, Race = race, Look = look, Game = game, Memory = memory, LastStandingDigest = local?.LastStandingDigest,
            });
            return driver;
        }

        /// <summary>One scene, stayed in until everything is done. The folder must then be sound.</summary>
        private void Session()
        {
            RaceSyncDriver driver = Begin();
            while (driver.Step()) { }
            AssertSound();
        }

        private OwnMirrorState Mirror()
        {
            return OwnMirror.Scan(folder, Me);
        }

        private Standing Newest()
        {
            return Mirror().Latest;
        }

        private byte[] FileAt(string path)
        {
            byte[] bytes;
            Assert.True(folder.Files.TryGetValue(path, out bytes), "no file " + path);
            return bytes;
        }

        /// <summary>Every file a standing names is there with the bytes it is named after, and the chain holds.</summary>
        private void AssertSound()
        {
            OwnMirrorState mirror = Mirror();
            Assert.Equal(0, mirror.ChainBrokenAt);
            foreach (int seq in mirror.Standings.Keys)
            {
                Standing s;
                string reason;
                Assert.True(StandingCodec.TryRead(FileAt(RacePaths.OwnStanding(seq)), out s, out reason), reason);
                foreach (StandingRecording rec in s.Recordings)
                {
                    Assert.Equal(rec.Prec, RaceHash.Name64(FileAt("own/payload/" + RaceFileNames.Payload(rec.Id, rec.Prec, ".prec"))));
                    Assert.Equal(rec.Ghost, RaceHash.Name64(FileAt("own/payload/" + RaceFileNames.Payload(rec.Id, rec.Ghost, "_ghost.craft"))));
                    Assert.Contains(s.Trees, t => t.Id == rec.TreeId);
                }
                foreach (StandingTree tree in s.Trees)
                    Assert.Equal(tree.Proof, RaceHash.Proof256(FileAt("own/payload/trees/" + RaceFileNames.Payload(tree.Id, tree.Hash, ".cfg"))));
            }
        }

        private void AssertNothingWritten(string said)
        {
            Assert.Empty(folder.Writes);
            Assert.Contains(logLines, l => l.Contains(said));
        }

        private static string[] Ids(Standing s)
        {
            return s.Recordings.Select(r => r.Id).ToArray();
        }

        // ------------------------------------------------------------------ what is written, and when nothing is

        [Fact]
        public void TheFirstShare_WritesTheStandingAfterEverythingItNames()
        {
            source.Flights.Add(b);
            Session();
            string[] kinds = folder.Writes.Select(p => p.EndsWith(".prec") || p.EndsWith("_ghost.craft") ? "payload"
                : p.StartsWith("own/payload/trees/") ? "tree" : p).ToArray();
            Assert.Equal(new[] { "payload", "payload", "payload", "payload", "own/index.cfg", "tree", "tree",
                "own/standings/000001.pstd", "local.cfg" }, kinds);

            Standing s = Newest();
            Assert.Equal(1, s.Seq);
            Assert.Equal(0, s.PrevSeq);
            Assert.Null(s.PrevHash);
            Assert.Equal(Me, s.PlayerId);
            Assert.Equal(Eight, s.ExportedRealTime);
            Assert.Equal(100, s.FrontierUT);
            Assert.Equal("Vera 1 2", s.Look.DisplayName + " " + s.Look.Look + " " + s.Look.SiteSlot);
            Assert.Equal(new[] { "a", "b" }, Ids(s));
            Assert.Equal(new[] { "t1", "t2" }, s.Trees.Select(t => t.Id));
            Assert.Equal("Ship", s.VesselNames["a"]);
            Assert.Equal("Trip t2", s.MissionNames["t2"]);
            Assert.Contains(logLines, l => l.Contains("[INFO][RaceSync] exported seq=1 flights=2 trees=2 bytes=")
                && l.Contains(" stamp=2026-12-22T20:00:00Z note=none"));

            ConfigNode local;
            Assert.True(RaceCfgText.TryParse(folder.Files["local.cfg"], out local, out _));
            Assert.Equal(StandingCodec.Digest(s), local.GetValue("lastStandingDigest"));
            Assert.Equal("C:\\Sync\\Race", local.GetValue("sharedFolderPath"));
        }

        [Fact]
        public void NothingNew_WritesNothing_InTheSameGameAndTheNext()
        {
            Session();
            int derived = source.Derived;
            clock.AdvanceReal(TimeSpan.FromDays(3));
            Session();
            AssertNothingWritten("nothing new: digest=");
            StartGame();
            Session();
            AssertNothingWritten("nothing new: digest=");
            Assert.Equal(0, source.Derived);
            Assert.Equal(2, derived);

            // The digest in local.cfg is no more than a hint while a standing is there to be asked.
            folder.With("local.cfg", InMemoryRaceFolder.LocalCfg());
            Session();
            Assert.Equal(new[] { "local.cfg" }, folder.Writes);
        }

        [Fact]
        public void AnEmptyMirror_OfOneWhoSharedBefore_WaitsForTheFolder()
        {
            Session();
            foreach (string path in folder.Files.Keys.Where(p => p.StartsWith("own/standings/")).ToArray())
                folder.Files.Remove(path);
            Session();
            Assert.Empty(Mirror().Standings);
            Assert.Contains(logLines, l => l.Contains("not shared: reason=own-history"));
        }

        [Fact]
        public void EveryChange_IsOneStanding_ChainedToTheOneBefore()
        {
            Session();
            source.Flights.Add(b);
            Session();
            Assert.DoesNotContain(folder.Writes, p => p.Contains("/a."));
            a.Name = "Ship Two";
            Session();
            Assert.Equal(new[] { "own/standings/000003.pstd", "local.cfg" }, folder.Writes);
            a.Version = 2;
            a.EndUT = 250;
            Session();
            look.DisplayName = "Ada";
            Session();
            source.Flights.Remove(b);
            Session();
            OwnMirrorState mirror = Mirror();
            Assert.Equal(new[] { 1, 2, 3, 4, 5, 6 }, mirror.Standings.Keys);
            Assert.Equal(0, mirror.Gaps);
            Assert.Equal(5, mirror.Latest.PrevSeq);
            Assert.Equal(mirror.Standings[5], mirror.Latest.PrevHash);
            Assert.Equal(new[] { "a" }, Ids(mirror.Latest));
            Assert.Equal(250, mirror.Latest.FrontierUT);
        }

        [Fact]
        public void TheNextNumber_IsAfterEveryNumberThereIs()
        {
            Session();
            // A damaged one was given out too, and a name no game wrote was not.
            folder.With("own/standings/000007.pstd", "half").With("own/standings/999999999.pstd", "x");
            source.Flights.Add(b);
            Session();
            Standing s = Newest();
            Assert.Equal(8, s.Seq);
            Assert.Equal(1, s.PrevSeq);
            Assert.Equal(RaceHash.Proof256(folder.Files["own/standings/000001.pstd"]), s.PrevHash);
        }

        [Fact]
        public void AnOlderSaveIsOpened_ItsStateIsTheNextStanding()
        {
            source.Flights.Add(b);
            Session();
            StartGame();
            source.Flights.Remove(b);
            Session();
            Assert.Equal(new[] { "own/standings/000002.pstd", "local.cfg" }, folder.Writes);
            Assert.Equal(new[] { "a" }, Ids(Newest()));
            // And back again: every file is still there.
            source.Flights.Add(b);
            Session();
            Assert.Equal(0, source.Derived);
            Assert.Equal(3, Newest().Seq);
        }

        // ------------------------------------------------------------------ what is not shared

        [Fact]
        public void WhileNothingMayBeShared_NothingIsWritten()
        {
            source.NotReady = "re-fly";
            Session();
            AssertNothingWritten("[INFO][RaceSync] not shared: reason=re-fly");
            source.NotReady = null;

            raceFormat = 0;
            Session();
            AssertNothingWritten("not shared: reason=no-race-file");
            raceFormat = 1;

            bool rewatching = true;
            RaceFreeze.Install(() => rewatching);
            Session();
            AssertNothingWritten("not shared: reason=frozen:rewatch");
            Assert.Equal(0, source.Derived);

            // It begins while the files are derived: what is there stays, nothing more is written.
            rewatching = false;
            RaceSyncDriver driver = Begin();
            rewatching = true;
            Assert.False(driver.Step());
            AssertNothingWritten("stopped, reason=frozen:rewatch");
            // And what waited comes in the first frame after it.
            rewatching = false;
            Assert.True(driver.Step());
            while (driver.Step()) { }
            Assert.Equal(1, Newest().Seq);
        }

        [Fact]
        public void AMirrorThatCannotBeListed_GetsNoStanding()
        {
            Session();
            source.Flights.Add(b);
            folder.FailWith = "io:IOException";
            RaceSyncDriver driver = Begin();
            Assert.False(driver.Step());
            AssertNothingWritten("not shared: reason=own-mirror:io:IOException");
        }

        [Fact]
        public void AMissionThatIsNotReady_WaitsAlone()
        {
            source.Flights.Add(b);
            source.Held["t2"] = "files-dirty";
            Session();
            Assert.Equal(new[] { "a" }, Ids(Newest()));
            source.Held.Clear();
            Session();
            Assert.Equal(new[] { "a", "b" }, Ids(Newest()));
        }

        [Fact]
        public void AFileThatCannotBeWritten_HoldsItsMission_AndIsTriedAgain()
        {
            source.Flights.Add(b);
            folder.FailWriteTo = "own/payload/" + RaceFileNames.Payload("b", RaceHash.Name64(b.Bytes("Ghost")), "_ghost.craft");
            Session();
            Assert.Equal(new[] { "a" }, Ids(Newest()));
            folder.FailWriteTo = null;
            Session();
            Assert.Equal(new[] { "a", "b" }, Ids(Newest()));
            Assert.Equal(5, source.Derived);
        }

        [Fact]
        public void ATreeFileThatCannotBeWritten_LeavesNoStandingThatNamesIt_AndTheIndexIsNoCondition()
        {
            Session();
            string tree = folder.Files.Keys.Single(k => k.Contains("/trees/"));
            foreach (string path in folder.Files.Keys.Where(k => k.StartsWith("own/")).ToArray())
                folder.Files.Remove(path);
            folder.With("local.cfg", InMemoryRaceFolder.LocalCfg());
            StartGame();
            folder.FailWriteTo = tree;
            Session();
            Assert.Empty(Mirror().Standings);
            Assert.Contains(logLines, l => l.Contains("not shared: reason=write:io:IOException"));
            folder.FailWriteTo = "own/index.cfg";
            source.Flights.Add(b);
            Session();
            Assert.Equal(2, Newest().Trees.Count);
            Assert.Contains(logLines, l => l.Contains("[WARN][RaceSync] own index not written, reason=io:IOException"));
        }

        // ------------------------------------------------------------------ the game ends, or the disk is full

        [Fact]
        public void WhereverTheGameEnds_TheNextOneSharesTheSame()
        {
            source.Flights.Add(b);
            Session();
            string[] whole = folder.Files.Keys.OrderBy(k => k).ToArray();
            byte[] standing = folder.Files["own/standings/000001.pstd"];
            int writes = folder.Writes.Count;
            Assert.Equal(9, writes);
            for (int done = 0; done <= writes; done++)
            {
                folder.Files.Clear();
                folder.With("local.cfg", InMemoryRaceFolder.LocalCfg());
                StartGame();
                folder.WritesLeft = done;
                RaceSyncDriver driver = Begin();
                while (driver.Step()) { }
                // Whatever is there is sound: a standing is there only with all its files.
                AssertSound();
                Assert.Equal(done >= 8 ? 1 : 0, Mirror().Standings.Count);

                folder.WritesLeft = int.MaxValue;
                StartGame();
                Session();
                Assert.Equal(whole, folder.Files.Keys.OrderBy(k => k));
                Assert.Equal(standing, folder.Files["own/standings/000001.pstd"]);
                Session();
                Assert.Empty(folder.Writes);
            }
        }

        [Fact]
        public void AFileThatIsGoneOrDamaged_IsMadeAgain()
        {
            Session();
            string prec = folder.Files.Keys.Single(k => k.EndsWith(".prec")), tree = folder.Files.Keys.Single(k => k.Contains("/trees/"));
            byte[] precBytes = folder.Files[prec], treeBytes = folder.Files[tree];
            folder.Files.Remove(prec);
            folder.Files.Remove(tree);
            Session();
            Assert.Equal(precBytes, folder.Files[prec]);
            Assert.Equal(treeBytes, folder.Files[tree]);
            Assert.Equal(1, Newest().Seq);

            // Its name is there and the index that knows it is not, so its bytes are asked.
            folder.Files.Remove("own/index.cfg");
            folder.Files[prec] = precBytes.Take(3).ToArray();
            StartGame();
            Session();
            Assert.Equal(precBytes, folder.Files[prec]);
            folder.Files.Remove("own/index.cfg");
            folder.Files[prec] = precBytes.Concat(new byte[] { 1 }).ToArray();
            StartGame();
            Session();
            Assert.Equal(precBytes, folder.Files[prec]);
            Assert.Equal(1, Newest().Seq);
        }

        [Fact]
        public void ASceneThatEndsWhileDeriving_LeavesTheRestToTheNext()
        {
            Begin();
            Assert.Empty(folder.Writes);
            // The scene ends before the first frame; the change was seen, and that is its time.
            clock.AdvanceReal(TimeSpan.FromMinutes(5));
            Session();
            Assert.Equal(Eight, Newest().ExportedRealTime);
        }

        [Fact]
        public void AFrame_TakesAPartOfTheWork()
        {
            source.Flights.Add(b);
            source.StepMs = 3;
            RaceSyncDriver driver = Begin();
            int frames = 0;
            while (driver.Step())
            {
                frames++;
                Assert.Equal(frames, source.Derived);
                Assert.Empty(Mirror().Standings);
            }
            Assert.Equal(4, frames);
            Assert.Equal(1, Newest().Seq);
            Assert.False(driver.Step());
        }

        [Fact]
        public void TheIndex_IsSavedOnTheWay_SoALongFirstShareIsNotLost()
        {
            source.Flights.AddRange(Enumerable.Range(10, 39).Select(i => new FakePublicState.Flight { Id = "f" + i, Tree = "t" + i }));
            Session();
            Assert.Equal(80, source.Derived);
            Assert.Equal(new[] { 64, 81 }, folder.Writes.Select((p, i) => p == "own/index.cfg" ? i : -1).Where(i => i >= 0));
        }

        [Fact]
        public void AFaultInTheModel_CostsTheShare_NotTheScene()
        {
            source.Flights.Add(null);
            RaceSyncDriver driver = Begin();
            Assert.False(driver.Step());
            Assert.Empty(folder.Writes);
            Assert.Contains(logLines, l => l.Contains("[ERROR][RaceSync] failed: System."));
        }

        // ------------------------------------------------------------------ the stamp

        private static DateTime At(int hour, int minute)
        {
            return new DateTime(2026, 12, 22, hour, minute, 0, DateTimeKind.Utc);
        }

        private Standing SessionAt(DateTime when)
        {
            clock.SetUtc(when);
            Session();
            return Newest();
        }

        [Fact]
        public void AChange_CarriesTheTimeItWasFirstSeen()
        {
            Assert.Equal(At(19, 0), SessionAt(At(19, 0)).ExportedRealTime);
            source.Flights.Add(b);
            source.Held["t2"] = "files-dirty";
            Assert.Equal(1, SessionAt(At(19, 58)).Seq);
            source.Held.Clear();
            Standing late = SessionAt(At(20, 3));
            Assert.Equal(2, late.Seq);
            Assert.Equal(At(19, 58), late.ExportedRealTime);
        }

        [Fact]
        public void TwoChangesTogether_CarryTheLaterTime()
        {
            SessionAt(At(19, 0));
            source.Flights.Add(b);
            source.Held["t2"] = "files-dirty";
            SessionAt(At(19, 58));
            source.Held.Clear();
            source.Flights.Add(new FakePublicState.Flight { Id = "c", Tree = "t3" });
            Assert.Equal(At(20, 3), SessionAt(At(20, 3)).ExportedRealTime);
        }

        [Fact]
        public void AStamp_IsNeverBeforeTheStandingItRepeats()
        {
            SessionAt(At(19, 0));
            source.Flights.Add(b);
            source.Held["t2"] = "files-dirty";
            SessionAt(At(19, 58));
            source.Flights.Add(new FakePublicState.Flight { Id = "c", Tree = "t3" });
            Assert.Equal(At(20, 3), SessionAt(At(20, 3)).ExportedRealTime);
            source.Held.Clear();
            Standing late = SessionAt(At(20, 9));
            Assert.Equal(3, late.Seq);
            Assert.Equal(At(20, 3), late.ExportedRealTime);
        }

        [Fact]
        public void AFlightFlownOn_IsANewChange_AndOneWhoseFilesTookLongIsNot()
        {
            SessionAt(At(19, 0));
            a.Version = 2;
            a.EndUT = 300;
            source.Held["t1"] = "files-dirty";
            SessionAt(At(19, 30));
            a.EndUT = 400;
            SessionAt(At(19, 40));
            source.Held.Clear();
            Assert.Equal(At(19, 40), SessionAt(At(19, 50)).ExportedRealTime);
        }

        [Fact]
        public void TheSameKindOfChangeAgain_CarriesItsOwnTime()
        {
            SessionAt(At(18, 0));
            a.Name = "One";
            Assert.Equal(At(19, 0), SessionAt(At(19, 0)).ExportedRealTime);
            a.Name = "Two";
            Assert.Equal(At(20, 30), SessionAt(At(20, 30)).ExportedRealTime);
            // The dates stay, the files do not.
            a.Version = 2;
            Assert.Equal(At(21, 0), SessionAt(At(21, 0)).ExportedRealTime);
            a.Version = 3;
            Standing last = SessionAt(At(21, 30));
            Assert.Equal(At(21, 30), last.ExportedRealTime);
            Assert.Equal(5, last.Seq);
        }

        [Fact]
        public void AClockSetBackAMonth_GivesALowerStampAndAHigherNumber()
        {
            SessionAt(Eight);
            source.Flights.Add(b);
            DateTime november = new DateTime(2026, 11, 22, 20, 0, 0, DateTimeKind.Utc);
            Standing s = SessionAt(november);
            Assert.Equal(2, s.Seq);
            Assert.Equal(november, s.ExportedRealTime);
            Assert.Null(s.ShareNote);
        }

        [Fact]
        public void AChangeSeenBeforeTheClockWasSetBack_IsNotDatedAhead()
        {
            SessionAt(At(12, 0));
            source.Flights.Add(b);
            source.Held["t2"] = "files-dirty";
            SessionAt(At(20, 0));
            source.Held.Clear();
            Assert.Equal(At(13, 0), SessionAt(At(13, 0)).ExportedRealTime);
        }

        [Fact]
        public void ANewestStampAheadOfTheClock_IsSetRight_Once()
        {
            SessionAt(At(20, 6));
            Assert.Equal(1, SessionAt(At(20, 2)).Seq);
            Assert.Empty(folder.Writes);
            Standing s = SessionAt(At(20, 0));
            Assert.Equal(2, s.Seq);
            Assert.Equal(At(20, 0), s.ExportedRealTime);
            Assert.Equal("clock-set-right", s.ShareNote);
            Assert.Equal(new[] { "own/standings/000002.pstd" }, folder.Writes);
            Assert.Equal(2, SessionAt(At(20, 0)).Seq);
        }

        [Fact]
        public void TheCulture_ChangesNothing()
        {
            a.EndUT = -12.5;
            StandingDigestTests.UnderOddCulture(Session);
            byte[] odd = folder.Files["own/standings/000001.pstd"];
            folder.Files.Remove("own/standings/000001.pstd");
            folder.With("local.cfg", InMemoryRaceFolder.LocalCfg());
            StartGame();
            Session();
            Assert.Equal(Encoding.UTF8.GetString(folder.Files["own/standings/000001.pstd"]), Encoding.UTF8.GetString(odd));
        }

        // ------------------------------------------------------------------ the dates

        private void Reach(string id, double ut, string flight = "")
        {
            source.Milestones.Add(new PublicMilestone { MilestoneId = id, UT = ut, RecordingId = flight });
        }

        private string Dates()
        {
            return string.Join(" ", Newest().Milestones.Select(m => m.MilestoneId + "@" + m.UT + ":" + m.RecordingId + "/" + m.Since));
        }

        [Fact]
        public void ADate_IsSharedOnce_AndKeepsItsNumberWhileAnOlderSaveIsOpen()
        {
            Session();
            Reach("Mun/Landing", 50, "a");
            Session();
            Assert.Equal("Mun/Landing@50:a/2", Dates());
            Assert.Contains(logLines, l => l.Contains(" milestones=1 withoutFlight=0 leftOut=0"));
            Session();
            AssertNothingWritten("nothing new: digest=");

            // A save of before the landing, then of before the flight.
            PublicMilestone[] all = source.Milestones.ToArray();
            source.Milestones.Clear();
            Session();
            Assert.Equal("", Dates());
            source.Flights.Remove(a);
            Session();
            Assert.Equal(4, Newest().Seq);
            StartGame();
            source.Flights.Add(a);
            source.Milestones.AddRange(all);
            Reach("Mun/Orbit", 40, "a");
            Session();
            Assert.Equal("Mun/Landing@50:a/2 Mun/Orbit@40:a/5", Dates());
        }

        [Fact]
        public void ADateThatComesWithItsFlight_IsAsOldAsTheFlight()
        {
            SessionAt(At(19, 0));
            source.Flights.Add(b);
            source.Held["t2"] = "files-dirty";
            Reach("Mun/Landing", 50, "b");
            SessionAt(At(19, 58));
            source.Held.Clear();
            Assert.Equal(At(19, 58), SessionAt(At(20, 3)).ExportedRealTime);
            Assert.Equal("Mun/Landing@50:b/2", Dates());

        }

        /// <summary>A share is never dated before something it holds.</summary>
        [Fact]
        public void ADateOfAFlightThatWasThere_HasTheTimeItWasSeen()
        {
            SessionAt(At(18, 0));
            source.Flights.Add(b);
            source.Held["t2"] = "files-dirty";
            SessionAt(At(19, 58));
            source.Held.Clear();
            Reach("Mun/Orbit", 40, "a");
            Assert.Equal(At(20, 3), SessionAt(At(20, 3)).ExportedRealTime);
        }

        /// <summary>The same date of the same flight, which a later build found to have been in orbit: it scores from then on.</summary>
        [Fact]
        public void ADockingThatIsFoundToHaveBeenInOrbit_HasTheTimeItWasFound_AndKeepsItsNumber()
        {
            Reach("Kerbin/Docking", 40, "a");
            SessionAt(At(18, 0));
            Assert.False(Newest().Milestones.Single().InOrbit);
            source.Flights.Add(b);
            source.Held["t2"] = "files-dirty";
            SessionAt(At(19, 58));
            source.Held.Clear();
            source.Milestones[0] = new PublicMilestone { MilestoneId = "Kerbin/Docking", UT = 40, RecordingId = "a", InOrbit = true };
            Assert.Equal(At(20, 3), SessionAt(At(20, 3)).ExportedRealTime);
            Assert.True(Newest().Milestones.Single().InOrbit);
            Assert.Equal("Kerbin/Docking@40:a/1", Dates());
            Assert.Equal(2, SessionAt(At(20, 9)).Seq);
        }

        [Fact]
        public void DatesThatWereAwayWithTheirMission_DateNothing()
        {
            Reach("Mun/Orbit", 40, "a");
            SessionAt(At(18, 0));
            source.Held["t1"] = "files-dirty";
            SessionAt(At(19, 0));
            source.Held.Clear();
            Reach("Mun/Landing", 50, "a");
            Assert.Equal(At(20, 3), SessionAt(At(20, 3)).ExportedRealTime);
        }

        // --- what the flights left standing ---

        private string Stands()
        {
            Standing s = Newest();
            return string.Join(" ", s.Leftovers.Select(l => l.RecordingId + ":" + l.TypeName + "-" + l.UntilUT)
                .Concat(s.Flags.Select(f => f.RecordingId + ":" + f.SiteName + "-" + f.PickupUT)));
        }

        private static StandingFlag Flag(string flight, double? pickUp = null)
        {
            return new StandingFlag { RecordingId = flight, SiteName = "Site", PlacedBy = "Bill Kerman", Plaque = "a\nb", FlagUrl = "x", BodyName = "Mun",
                Rotation = new double[] { 0, 0, 0, 1 }, UT = 50, PickupUT = pickUp };
        }

        [Fact]
        public void WhatAFlightLeft_IsShared_AndThatItWentIsAChangeOfItsOwn()
        {
            source.Leftovers.Add(new StandingLeftover { RecordingId = "a", FromUT = 100, TypeName = "Station" });
            source.Flags.Add(Flag("a"));
            SessionAt(At(18, 0));
            Assert.Equal("a:Station- a:Site-", Stands());
            Assert.Contains(logLines, l => l.Contains(" leftovers=1 flags=1"));
            Session();
            AssertNothingWritten("nothing new: digest=");

            source.Flights.Add(b);
            source.Held["t2"] = "files-dirty";
            SessionAt(At(19, 58));
            source.Held.Clear();
            source.Leftovers[0] = new StandingLeftover { RecordingId = "a", FromUT = 100, UntilUT = 200, TypeName = "Station" };
            Assert.Equal(At(20, 3), SessionAt(At(20, 3)).ExportedRealTime);
            Assert.Equal("a:Station-200 a:Site-", Stands());
            source.Flags[0] = Flag("a", 210);
            Assert.Equal(At(20, 5), SessionAt(At(20, 5)).ExportedRealTime);
            Assert.Equal("a:Station-200 a:Site-210", Stands());
            Session();
            AssertNothingWritten("nothing new: digest=");
        }

        [Theory]
        [InlineData("files-dirty")]
        [InlineData("inert")]
        [InlineData("not-merged")]
        public void DatesOfAMissionThatStaysAsItWas_StayWithTheirNumbers(string reason)
        {
            source.Flights.Add(b);
            Reach("Mun/Orbit", 40, "a");
            Session();
            source.Held["t1"] = reason;
            Reach("Mun/Flyby", 30, "b");
            Session();
            Assert.Equal("Mun/Flyby@30:b/2 Mun/Orbit@40:a/1", Dates());
            Assert.Contains(logLines, l => l.Contains("carried trees=1 reasons=" + reason));
            Session();
            AssertNothingWritten("nothing new: digest=");
            source.Held.Clear();
            Session();
            AssertNothingWritten("nothing new: digest=");
        }

        [Fact]
        public void WhatAFlightLeft_IsAsOldAsTheFlight()
        {
            SessionAt(At(19, 0));
            source.Flights.Add(b);
            source.Held["t2"] = "files-dirty";
            source.Leftovers.Add(new StandingLeftover { RecordingId = "b", FromUT = 100, TypeName = "Lander" });
            source.Flags.Add(Flag("b"));
            SessionAt(At(19, 58));
            source.Held.Clear();
            Assert.Equal(At(19, 58), SessionAt(At(20, 3)).ExportedRealTime);
            Assert.Equal("b:Lander- b:Site-", Stands());
        }

        [Fact]
        public void TheBoard_HasThePlayersOwnDates()
        {
            race = new RaceManifest { LadderId = RaceFormat.LadderStandard1 };
            Reach("Mun/Landing", 50, "a");
            Reach("Mun/Flyby", 500);
            RaceSyncDriver driver = Begin();
            while (driver.Step()) { }
            Assert.Equal(1, driver.Board.HeldCounts[0]);
        }

        // --- the tools ---

        [Fact]
        public void ATool_IsSharedWithItsFlight_AndOneNotedLaterIsAChangeOfItsOwn()
        {
            SessionAt(At(18, 0));
            source.Flights.Add(b);
            source.Held["t2"] = "files-dirty";
            SessionAt(At(19, 58));
            source.Held.Clear();
            a.Tools = new[] { new StandingMark { MarkKind = "CheatOption", Detail = "InfinitePropellant", UT = 30.25 } };
            Standing shared = SessionAt(At(20, 3));
            Assert.Equal(At(20, 3), shared.ExportedRealTime);
            Assert.Equal(a.Tools, shared.Recordings.Single(r => r.Id == a.Id).Tools);
            Session();
            AssertNothingWritten("nothing new: digest=");
        }

        [Fact]
        public void AnUncountedPart_IsSharedWithItsFlight_AndOneFoundLaterIsAChange()
        {
            SessionAt(At(18, 0));
            source.Flights.Add(b);
            source.Held["t2"] = "files-dirty";
            SessionAt(At(19, 58));
            source.Held.Clear();
            a.Uncounted = new[] { new StandingMark { MarkKind = "outside", Detail = "mod.engine", UT = 30.25 } };
            Standing shared = SessionAt(At(20, 3));
            Assert.Equal(At(20, 3), shared.ExportedRealTime);
            Assert.Equal(a.Uncounted, shared.Recordings.Single(r => r.Id == a.Id).Uncounted);
            Assert.Empty(shared.Recordings.Single(r => r.Id == b.Id).Uncounted);
            Session();
            AssertNothingWritten("nothing new: digest=");
        }

        // --- what the game runs with ---

        [Fact]
        public void TheMarksOfTheSave_AreShared_AndANewOneIsAChange()
        {
            Assert.Empty(SessionAt(At(18, 0)).SaveMarks);
            // A flight that waited since before gives the standing no earlier time than the mark has.
            source.Flights.Add(b);
            source.Held["t2"] = "files-dirty";
            SessionAt(At(18, 58));
            source.Held.Clear();
            source.SaveMarks = new[] { new StandingMark { MarkKind = "research-under-other-tree", Detail = "start", UT = 0.1 } };
            Standing marked = SessionAt(At(19, 0));
            Assert.Equal(At(19, 0), marked.ExportedRealTime);
            Assert.Equal(source.SaveMarks, marked.SaveMarks);
            Session();
            AssertNothingWritten("nothing new: digest=");
            source.DebugCompletions = new[] { new StandingDebugCompletion { MilestoneId = "Mun/Orbit", UT = 7.5 } };
            Assert.Equal(source.DebugCompletions, SessionAt(At(20, 0)).DebugCompletions);
            Session();
            AssertNothingWritten("nothing new: digest=");
        }

        [Fact]
        public void ThatTestToolsRan_IsShared_AndIsAChange()
        {
            Assert.False(SessionAt(At(18, 0)).Game.TestTooling);
            game.TestTooling = true;
            Standing marked = SessionAt(At(19, 0));
            Assert.Equal(At(19, 0), marked.ExportedRealTime);
            Assert.True(marked.Game.TestTooling);
            Session();
            AssertNothingWritten("nothing new: digest=");
        }

        [Fact]
        public void WhatTheInstallDiffersIn_IsShared_AndIsAChange_AlsoWhenItIsOver()
        {
            Assert.Null(SessionAt(At(18, 0)).Game.ContentDiffers);
            game.ContentDiffers = "tree,parts";
            Assert.Equal("tree,parts", SessionAt(At(19, 0)).Game.ContentDiffers);
            Session();
            AssertNothingWritten("nothing new: digest=");
            game.ContentDiffers = null;
            Standing whole = SessionAt(At(20, 0));
            Assert.Equal(At(20, 0), whole.ExportedRealTime);
            Assert.Null(whole.Game.ContentDiffers);
        }

        [Fact]
        public void TheModsAndTheDifficulty_AreShared_AndAChangeOfEitherIsShared()
        {
            ConfigNode difficulty = new ConfigNode("DIFFICULTY"), mods = Race.RaceDisclosureTests.Mods("FAR 0.16", "Parsek 1.1.0");
            difficulty.AddValue("ReentryHeatScale", "0.9");
            game = new StandingGame { Mods = mods, Difficulty = difficulty };
            SessionAt(At(18, 0));
            Assert.Contains(logLines, l => l.Contains(" mods=2"));
            Assert.Equal(mods.ToString(), Newest().Game.Mods.ToString());
            Assert.Equal(difficulty.ToString(), Newest().Game.Difficulty.ToString());
            Session();
            AssertNothingWritten("nothing new: digest=");

            // Held flights of an hour before give the standing no earlier time than the change has.
            source.Flights.Add(b);
            source.Held["t2"] = "files-dirty";
            SessionAt(At(19, 0));
            source.Held.Clear();
            game.Difficulty = difficulty.CreateCopy();
            game.Difficulty.SetValue("ReentryHeatScale", "0.5");
            Standing changed = SessionAt(At(20, 0));
            Assert.Equal(At(20, 0), changed.ExportedRealTime);
            Assert.Equal("0.5", changed.Game.Difficulty.GetValue("ReentryHeatScale"));
            source.Flights.Add(new FakePublicState.Flight { Id = "c", Tree = "t3" });
            source.Held["t3"] = "files-dirty";
            SessionAt(At(20, 1));
            source.Held.Clear();
            game.Mods = Race.RaceDisclosureTests.Mods("Parsek 1.1.0");
            Assert.Equal(At(20, 5), SessionAt(At(20, 5)).ExportedRealTime);
            Assert.Single(Newest().Game.Mods.GetNodes("MOD"));
        }

        // --- the board ---

        [Fact]
        public void EachRunWorksOutTheBoard_AndSaysSoAgainOnlyWhenItChanged()
        {
            race = new RaceManifest { LadderId = RaceFormat.LadderStandard1 };
            RaceSyncDriver driver = Begin();
            Assert.Equal("Vera", Assert.Single(driver.Board.Players).DisplayName);
            Assert.Null(driver.Board.Players[0].Applied);
            while (driver.Step()) { }
            Assert.Equal(1, driver.Board.Players[0].Applied.Seq);
            Assert.Equal(new[]
            {
                "[Parsek][INFO][RaceBoard] Board computed: players=1 rows=116 held=0",
                "[Parsek][VERBOSE][RaceBoard] Board computed: players=1 rows=116 held=0",
            }, logLines.FindAll(l => l.Contains("[RaceBoard]")));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void WithoutRulesThisBuildKnows_ThereIsNoBoard_AndTheFlightsAreSharedAllTheSame(bool newerLadder)
        {
            race = newerLadder ? new RaceManifest { LadderId = "standard-2" } : null;
            RaceSyncDriver driver = Begin();
            while (driver.Step()) { }
            Assert.Null(driver.Board);
            Assert.Equal(1, Newest().Seq);
        }
    }
}
