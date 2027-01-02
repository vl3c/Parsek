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
    /// When the exchange works (multiplayer R3E-17; design 7.5): at the start of a scene, after a commit, once
    /// a minute, and on the way to the main menu; what a flight leaves alone; and what holds a withdrawal
    /// and the import back.
    /// </summary>
    [Collection("Sequential")]
    public class RaceSyncTickTests : IDisposable
    {
        private static readonly string Me = InMemoryRaceFolder.PlayerId('1');
        private const string Pc = "me";
        private static string Mine => "players/" + Me + "/";
        private static readonly DateTime Eight = new DateTime(2026, 12, 22, 20, 0, 0, DateTimeKind.Utc);

        private readonly List<string> logLines = new List<string>();
        private readonly InMemoryRaceFolder folder = new InMemoryRaceFolder().With("local.cfg", InMemoryRaceFolder.LocalCfg());
        private readonly FakeSyncedStore store = new FakeSyncedStore(SimSchedule.FromSeed(17));
        private readonly FakeClock clock = new FakeClock(Eight);
        private readonly FakePublicState.Flight a = new FakePublicState.Flight { Id = "a" };
        private readonly FakePublicState.Flight b = new FakePublicState.Flight { Id = "b", Tree = "t2" };
        private readonly FakePublicState.Flight c = new FakePublicState.Flight { Id = "c", Tree = "t3" };
        private readonly SyncMemory memory = new SyncMemory();
        private readonly FakeRaceTransport transport;
        private readonly FakePublicState source;
        private string pilot = "Vera";
        private bool rewatching;
        private RaceManifest race;

        public RaceSyncTickTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            RaceGate.Clear(out _);
            RaceFreeze.ResetForTesting();
            RaceFreeze.Install(() => rewatching);
            store.AddMachine(Pc);
            Put("race.cfg", InMemoryRaceFolder.RaceCfg());
            Put(Mine + "player.cfg", InMemoryRaceFolder.PlayerCfg(Me));
            source = new FakePublicState(memory.Files, a);
            transport = new FakeRaceTransport(store, Pc, folder);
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
            store.Write(Pc, path, Encoding.UTF8.GetBytes(InMemoryRaceFolder.CfgText(node)));
        }

        private RaceSyncDriver Begin(bool inFlight = false, bool loadedSave = false)
        {
            logLines.Clear();
            var driver = new RaceSyncDriver(folder);
            driver.OnSessionStart(source, clock, transport, new SyncInputs
            {
                PlayerId = Me, RaceId = InMemoryRaceFolder.RaceId, RaceFormat = 1, Race = race, Memory = memory, InFlight = inFlight, LoadedSave = loadedSave,
                Look = new StandingLook { DisplayName = pilot, Look = 1, SiteSlot = 2 },
            });
            return driver;
        }

        private static void Finish(RaceSyncDriver driver)
        {
            for (int frame = 0; driver.Step(); frame++)
                Assert.True(frame < 1000, "it does not end");
        }

        /// <summary>One scene, stayed in until everything is done.</summary>
        private void Scene(bool inFlight = false, bool loadedSave = false)
        {
            RaceSyncDriver driver = Begin(inFlight, loadedSave);
            Finish(driver);
            driver.Stop();
        }

        private void After(RaceSyncDriver driver, double seconds)
        {
            clock.AdvanceReal(TimeSpan.FromSeconds(seconds));
            Finish(driver);
        }

        private int Shared()
        {
            return store.List(Pc, Mine + "standings").Count();
        }

        private OwnMirrorState Own()
        {
            return OwnMirror.Scan(folder, Me);
        }

        private string Newest()
        {
            Standing latest = Own().Latest;
            return latest.Seq + ": " + string.Join(" ", latest.Recordings.Select(r => r.Id));
        }

        private bool Said(string text)
        {
            return logLines.Any(l => l.Contains("[RaceSync] " + text));
        }

        private string Noted(string key)
        {
            ConfigNode node;
            Assert.True(RaceCfgText.TryParse(folder.Files["local.cfg"], out node, out _));
            return node.GetValue(key);
        }

        // ------------------------------------------------------------------ when it works

        /// <summary>Nothing waits for the player's numbers: what was flown goes out at once, and they follow in one more share.</summary>
        [Fact]
        public void TheNumbersOfTheFlights_Follow_InOneMoreShare()
        {
            source.Stats = new OwnStats(new StandingStat[0], new[] { "most-stops" });
            source.WhenCounted = new OwnStats(new[] { new StandingStat { Id = "most-stops", RuleNumber = 1, Value = 2, UT = 50, RecordingId = "a" } }, new string[0]);
            source.CountSteps = int.MaxValue;
            RaceSyncDriver driver = Begin();
            for (int frame = 0; Shared() == 0; frame++)
            {
                Assert.True(frame < 1000, "it waits");
                driver.Step();
            }
            Assert.Empty(Own().Latest.Stats);
            // A frame has its two milliseconds for them and ends, and they are no work that the driver says it has.
            Finish(driver);
            int before = source.CountSteps;
            Assert.False(driver.Step());
            Assert.InRange(source.CountSteps, 1, before - 1);
            Assert.True(driver.HasNumbersToShare);
            source.CountSteps = 2;
            Assert.False(driver.Step());
            Assert.Equal(0, source.CountSteps);
            Assert.Equal(1, Shared());
            Assert.True(driver.HasNumbersToShare);
            int polls = transport.Polls;
            After(driver, 1);
            Assert.Equal(2, Shared());
            Assert.False(driver.HasNumbersToShare);
            // For them alone the folder is not asked.
            Assert.Equal(polls, transport.Polls);
            Assert.Equal(2, Own().Latest.Stats.Single().Value);
            for (int minute = 0; minute < 5; minute++)
                After(driver, 61);
            Assert.Equal(2, Shared());

            // While the player watches an old flight nothing is counted, and not when he leaves either.
            source.CountSteps = int.MaxValue;
            rewatching = true;
            After(driver, 61);
            int left = source.CountSteps;
            driver.Step();
            Assert.Equal(left, source.CountSteps);
            rewatching = false;
            After(driver, 1);
            Assert.True(source.CountSteps < left);
            source.CountSteps = 2;
            driver.Stop();

            // In a flight they are counted too, and the next scene shares them.
            source.WhenCounted = new OwnStats(new[] { new StandingStat { Id = "most-stops", RuleNumber = 1, Value = 3, UT = 60, RecordingId = "a" } }, new string[0]);
            driver = Begin(inFlight: true);
            Finish(driver);
            After(driver, 61);
            Assert.Equal(0, source.CountSteps);
            Assert.Equal(2, Shared());
            driver.Stop();
            Scene();
            Assert.Equal(3, Own().Latest.Stats.Single().Value);
        }

        [Fact]
        public void ACommit_GoesOutWithinASecond_WithoutAskingTheFolderAgain()
        {
            RaceSyncDriver driver = Begin();
            Finish(driver);
            Assert.Equal(1, Shared());
            int snapshots = source.Snapshots;

            source.Flights.Add(b);
            After(driver, 0.9);
            Assert.Equal(1, Shared());
            After(driver, 0.1);
            Assert.Equal(2, Shared());
            Assert.Equal("2: a b", Newest());
            Assert.Equal(1, transport.Polls);

            // A second in which nothing happened reads nothing.
            snapshots = source.Snapshots;
            for (int i = 0; i < 20; i++)
                After(driver, 1);
            Assert.Equal(snapshots, source.Snapshots);

            // Something was booked, and nothing of it is shared.
            source.Booked++;
            After(driver, 1);
            Assert.Equal(snapshots + 1, source.Snapshots);
            Assert.Equal(2, Own().HighestSeq);

            driver.Stop();
            source.Flights.Add(c);
            clock.AdvanceReal(TimeSpan.FromMinutes(5));
            Assert.False(driver.Step());
            Assert.Equal(2, Own().HighestSeq);
        }

        [Fact]
        public void OnceAMinute_TheFolderIsAskedAnew_AndNothingIsSaidTwice()
        {
            transport.Missing = true;
            RaceSyncDriver driver = Begin();
            Finish(driver);
            Assert.True(Said("shared folder: state=Offline"));
            transport.Missing = false;
            After(driver, 59);
            Assert.Equal(0, Shared());
            Assert.Equal(1, transport.Polls);
            After(driver, 1);
            Assert.Equal(1, Shared());
            Assert.Equal(2, transport.Polls);

            After(driver, 60);
            Assert.True(Said("nothing new: digest="));
            logLines.Clear();
            for (int minute = 0; minute < 3; minute++)
                After(driver, 60);
            Assert.Equal(6, transport.Polls);
            Assert.Empty(logLines);

            // Nor of a file that cannot be written, which every poll tries again.
            source.Flights.Add(b);
            folder.FailWriteTo = RacePaths.OwnPayload + "/" + RaceFileNames.Payload("b", RaceHash.Name64(b.Bytes("Prec")), RaceFileNames.TrajectorySuffix);
            After(driver, 60);
            logLines.Clear();
            for (int minute = 0; minute < 3; minute++)
                After(driver, 60);
            Assert.Empty(logLines);
        }

        [Fact]
        public void SyncNow_LooksAtTheFolderAtOnce_AndOnceForEveryPress()
        {
            RaceSyncDriver driver = Begin();
            driver.RequestSyncNow();
            driver.RequestSyncNow();
            // The first look is under way: it ends before the one that was asked for begins.
            Finish(driver);
            Assert.Equal(1, transport.Polls);
            Finish(driver);
            Assert.Equal(2, transport.Polls);
            Finish(driver);
            Assert.Equal(2, transport.Polls);
            transport.Missing = true;
            driver.RequestSyncNow();
            Assert.True(Said("Sync now requested"));
            Finish(driver);
            Assert.Equal(3, transport.Polls);
            Assert.Equal(ShareState.Offline, driver.Report.Share);
            transport.Missing = false;
            driver.RequestSyncNow();
            Finish(driver);
            Assert.Equal(ShareState.UpToDate, driver.Report.Share);
            // The minute counts from it.
            After(driver, 59);
            Assert.Equal(4, transport.Polls);
            After(driver, 1);
            Assert.Equal(5, transport.Polls);
        }

        [Fact]
        public void SyncNow_InAFlight_LeavesTheFolderAlone()
        {
            Scene();
            int polls = transport.Polls;
            RaceSyncDriver driver = Begin(inFlight: true);
            Finish(driver);
            driver.RequestSyncNow();
            Finish(driver);
            Assert.Equal(polls, transport.Polls);
            Assert.True(driver.Report.InFlight);
            Assert.False(driver.Step());
        }

        // catches: "up to date" while a mission of the player's stays behind for good.
        [Fact]
        public void AMissionWhoseFilesAreGone_IsSaidInSettings_OnceItIsInNoShare()
        {
            source.AlsoHeld.Add(new PublicTreeNotReady { TreeId = "t9", Reason = "file-missing", FlightIds = new[] { "z" }, Recordings = new[]
                { new PublicRecording("z", "t9", 1, 200, "Z", false, "0", "z.pprec", "0", false, "z.pghost", 2, 4, null) } });
            source.AlsoHeld.Add(new PublicTreeNotReady { TreeId = "t8", Reason = "inert" });
            RaceSyncDriver driver = Begin();
            Finish(driver);
            Assert.Equal(2, driver.Report.NeverOut);
            Assert.StartsWith("2 of your missions cannot be shared", RaceSettingsText.Sync(driver.Report, clock.UtcNow));
            driver.Stop();
            source.AlsoHeld.Clear();
            Scene();
            // One that was shared before its files went stays in the shares.
            string shared = Own().Latest.Recordings[0].TreeId;
            source.Held[shared] = "file-missing";
            driver = Begin();
            Finish(driver);
            Assert.Equal(0, driver.Report.NeverOut);
        }

        [Fact]
        public void TheReport_SaysNothingBeforeTheFirstLook_AndThatItIsPaused()
        {
            Assert.Null(new RaceSyncDriver(folder).Report.LookedAt);
            RaceSyncDriver driver = Begin();
            Assert.Equal(SyncOutcome.Asking, driver.Report.Outcome);
            Finish(driver);
            Assert.Equal(Eight, driver.Report.LookedAt);
            Assert.Null(driver.Report.Freeze);
            rewatching = true;
            Assert.Equal(RaceFreeze.ReasonRewatch, driver.Report.Freeze);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AFlightCommittedWhileFilesAreMade_IsSharedToo(bool inFlight)
        {
            Scene();
            source.Flights.Add(b);
            source.StepMs = 3;
            RaceSyncDriver driver = Begin(inFlight);
            while (source.Derived < 3)
                Assert.True(driver.Step());
            source.Flights.Add(c);
            After(driver, 1);
            Assert.Equal("2: a b c", Newest());
            Assert.DoesNotContain(logLines, l => l.Contains("[WARN]"));
        }

        [Fact]
        public void FilesThatAreNeverMade_EndTheRun_UntilTheNextPoll()
        {
            source.DerivesNothing = true;
            RaceSyncDriver driver = Begin();
            Finish(driver);
            Assert.Contains(logLines, l => l.Contains("[WARN][RaceSync] not shared: files are missing after deriving them"));
            Assert.Null(Own().Latest);
            source.DerivesNothing = false;
            After(driver, 60);
            Assert.Equal("1: a", Newest());
        }

        [Fact]
        public void AClockThatIsSetBack_StopsNothing()
        {
            RaceSyncDriver driver = Begin();
            Finish(driver);
            source.Flights.Add(b);
            After(driver, -3600);
            Assert.Equal(2, Shared());
            Assert.Equal(1, transport.Polls);
            After(driver, 60);
            Assert.Equal(2, transport.Polls);
        }

        [Fact]
        public void WhileTheGameIsFrozen_NothingRuns_AndWhatWaitedComesAtOnce()
        {
            RaceSyncDriver driver = Begin();
            Finish(driver);
            source.Flights.Add(b);
            rewatching = true;
            int asked = source.Snapshots;
            for (int i = 0; i < 3; i++)
                After(driver, 60);
            Assert.Equal(asked, source.Snapshots);
            Assert.Equal(1, transport.Polls);

            rewatching = false;
            Finish(driver);
            Assert.Equal(2, transport.Polls);
            Assert.Equal(2, Shared());
            driver.Stop();

            // A scene that begins frozen, in a flight too.
            source.Flights.Add(c);
            rewatching = true;
            driver = Begin(inFlight: true);
            After(driver, 1);
            Assert.Equal("2: a b", Newest());
            rewatching = false;
            Finish(driver);
            Assert.Equal("3: a b c", Newest());
        }

        // ------------------------------------------------------------------ in flight

        [Fact]
        public void AFlight_SharesIntoTheOwnMirrorOnly_AndAfterACommitOnly()
        {
            Scene();
            transport.Sent.Clear();
            Assert.Equal(1, transport.Polls);

            source.PrepareSteps = 5;
            RaceSyncDriver driver = Begin(inFlight: true);
            Finish(driver);
            Assert.True(Said("nothing new: digest="));
            Assert.False(Said("shared folder:"));
            Assert.True(Said("import held: reason=in-flight"));

            source.Flights.Add(b);
            source.Prepared = 0;
            int snapshots = source.Snapshots;
            clock.AdvanceReal(TimeSpan.FromSeconds(1));
            Finish(driver);
            Assert.Equal("2: a b", Newest());
            Assert.True(Said("shared folder: state=Held reason=in-flight left=1"));
            // Once before the files are derived and once after.
            Assert.Equal(2, source.Snapshots - snapshots);
            Assert.InRange(source.Prepared, 6, 2 * source.PrepareSteps);

            snapshots = source.Snapshots;
            for (int minute = 0; minute < 3; minute++)
                After(driver, 60);
            Assert.Equal(snapshots, source.Snapshots);
            Assert.Equal(1, transport.Polls);
            Assert.Empty(transport.Sent);
            Assert.False(transport.HasWork);
            driver.Stop();

            Scene();
            Assert.Equal(2, Shared());
            Assert.True(Said("shared folder: state=UpToDate left=0"));
        }

        // catches: a mission that waits for the end of the flight because the save rewrote its trajectory while
        // its files were made.
        [Fact]
        public void FilesThatAreMissingInAFlight_AreMadeAtTheNextLook()
        {
            Scene();
            RaceSyncDriver driver = Begin(inFlight: true);
            Finish(driver);
            source.Flights.Add(b);
            source.DerivesNothing = true;
            After(driver, 1);
            After(driver, 1);
            Assert.Equal("1: a", Newest());
            Assert.Single(logLines, l => l.Contains("[WARN][RaceSync] not shared: files are missing after deriving them"));
            source.DerivesNothing = false;
            After(driver, 1);
            Assert.Equal("2: a b", Newest());
        }

        /// <summary>There is no poll in a flight that would try it again.</summary>
        [Fact]
        public void ARunThatFailsInAFlight_IsTriedAgainAtTheNextLook()
        {
            Scene();
            RaceSyncDriver driver = Begin(inFlight: true);
            Finish(driver);
            source.Flights.Add(b);
            source.Faults = 2;
            After(driver, 1);
            Assert.Equal("1: a", Newest());
            Assert.Contains(logLines, l => l.Contains("[ERROR][RaceSync] failed: ") && l.Contains("planted fault"));
            After(driver, 1);
            Assert.Equal("1: a", Newest());
            After(driver, 1);
            Assert.Equal("2: a b", Newest());
            Assert.Single(logLines, l => l.Contains("[ERROR]"));
        }

        [Fact]
        public void AFlightFrame_TakesNoMoreThanItsPart_OfTheReading()
        {
            Scene();
            source.PrepareSteps = 400;
            source.Prepared = 0;
            source.PrepareMs = 1;
            RaceSyncDriver driver = Begin(inFlight: true);
            int frames = 0, most = 0;
            for (int before = 0; driver.Step(); before = source.Prepared)
            {
                most = Math.Max(most, source.Prepared - before);
                frames++;
            }
            Assert.InRange(most, 1, 4);
            Assert.True(frames > 50, frames + " frames");
        }

        [Fact]
        public void AGameThatBeginsInAFlight_GivesNoNumberOut_BeforeTheFolderWasAsked()
        {
            RaceSyncDriver driver = Begin(inFlight: true);
            Finish(driver);
            Assert.True(Said("not shared: reason=not-asked"));
            Assert.True(Said("shared folder: state=Held reason=not-asked left=0"));
            Assert.Null(Own().Latest);
            Assert.Equal(2, source.Derived);
            driver.Stop();

            clock.AdvanceReal(TimeSpan.FromMinutes(40));
            Scene();
            Assert.Equal("1: a", Newest());
            // Dated by when it was there to share.
            Assert.Equal(Eight, Own().Latest.ExportedRealTime);
            Assert.Equal(2, source.Derived);
        }

        // ------------------------------------------------------------------ to the main menu

        [Fact]
        public void LeavingAFlightForTheMainMenu_TakesTheMergedFlightOut()
        {
            Scene();
            RaceSyncDriver driver = Begin(inFlight: true);
            Finish(driver);
            source.Flights.Add(b);
            transport.Sent.Clear();
            driver.Leave();
            Assert.Equal(2, Shared());
            Assert.EndsWith("000002.pstd", transport.Sent.Last());
            Assert.Equal(4, transport.Sent.Count);
            Assert.True(Said("left the flight: tookMs="));
            Assert.Contains(logLines, l => l.EndsWith(" finished=True"));
            Assert.True(Said("import held: reason=leaving"));
            Assert.False(driver.Step());
            Assert.False(transport.HasWork);
            Assert.Equal(RaceTimestamp.Format(Eight), Noted("lastSyncRealTime"));

            // From elsewhere it is an end like any other.
            int polls = transport.Polls;
            driver = Begin();
            Finish(driver);
            source.Flights.Add(c);
            driver.Leave();
            Assert.Equal(polls + 1, transport.Polls);
            Assert.Equal(2, Shared());
        }

        [Fact]
        public void WhatDoesNotFit_GoesOutTheNextTime_AndNoStandingBeforeItsFiles()
        {
            Scene();
            RaceSyncDriver driver = Begin(inFlight: true);
            Finish(driver);
            source.Flights.Add(b);
            transport.PerStep = 1;
            // Long beside the 15 ms that a sleep may take too long on Windows.
            transport.StepMs = 60;
            transport.Sent.Clear();
            driver.Leave(390);
            Assert.InRange(transport.Sent.Count, 0, 3);
            Assert.Equal(1, Shared());
            Assert.Equal("2: a b", Newest());
            Assert.Contains(logLines, l => l.EndsWith(" finished=False"));
            Assert.False(transport.HasWork);

            transport.PerStep = int.MaxValue;
            transport.StepMs = 0;
            Scene();
            Assert.Equal(2, Shared());

            // Frozen to the end: nothing at all.
            driver = Begin(inFlight: true);
            Finish(driver);
            source.Flights.Add(c);
            rewatching = true;
            driver.Leave();
            Assert.Equal("2: a b", Newest());
        }

        // ------------------------------------------------------------------ the last sync

        [Fact]
        public void TheLastSync_IsNoted_WhenTheFolderWasReached()
        {
            transport.Missing = true;
            RaceSyncDriver driver = Begin();
            Finish(driver);
            Assert.Null(Noted("lastSyncRealTime"));
            transport.Missing = false;
            After(driver, 60);
            Assert.Equal(RaceTimestamp.Format(Eight.AddSeconds(60)), Noted("lastSyncRealTime"));
            Assert.Equal("Vera", Noted("displayName"));
            Assert.NotNull(Noted("lastStandingDigest"));

            // A commit in between asks nobody.
            source.Flights.Add(b);
            After(driver, 5);
            Assert.Equal(RaceTimestamp.Format(Eight.AddSeconds(60)), Noted("lastSyncRealTime"));
            transport.Missing = true;
            After(driver, 60);
            Assert.Equal(RaceTimestamp.Format(Eight.AddSeconds(60)), Noted("lastSyncRealTime"));
            transport.Missing = false;
            Put("race.cfg", InMemoryRaceFolder.RaceCfg("race_ffffffffffffffffffffffffffffffff"));
            After(driver, 60);
            Assert.True(Said("shared folder: state=Held reason=other-race"));
            Assert.Equal(RaceTimestamp.Format(Eight.AddSeconds(60)), Noted("lastSyncRealTime"));
        }

        // ------------------------------------------------------------------ what the player is told

        private ConfigNode Local()
        {
            ConfigNode node;
            Assert.True(RaceCfgText.TryParse(folder.Files["local.cfg"], out node, out _));
            return node;
        }

        // R4-07: what the player was told is the one thing the next game can compare with.
        [Fact]
        public void WhatThePlayerWasTold_IsNoted_ByARunThatCouldSeeTheRivals()
        {
            Assert.True(RaceManifestCodec.TryReadRace(InMemoryRaceFolder.RaceCfg(), out race, out _));
            source.Pending = true;
            Scene();
            Assert.Null(Local().GetNode("TOLD"));
            source.Pending = false;
            Scene(inFlight: true);
            Assert.Null(Local().GetNode("TOLD"));
            var screen = new List<string>();
            ParsekLog.ScreenMessageSinkForTesting = (text, seconds) => screen.Add(text);
            Scene();
            Assert.NotNull(Local().GetNode("TOLD"));
            Assert.Equal("Vera", Noted("displayName"));
            Assert.NotNull(memory.Told);
            Assert.Empty(screen);
        }

        [Fact]
        public void EveryMessage_IsPostedOnce_AndThenNoted()
        {
            var screen = new List<string>();
            ParsekLog.ScreenMessageSinkForTesting = (text, seconds) => screen.Add(text);
            RaceSyncDriver driver = Begin();
            Finish(driver);
            var told = new RaceTold();
            told.Rows["Mun/Landing"] = new RaceToldRow { UT = 3600.5, Holders = new[] { Me } };
            var result = new SyncResult { Told = told };
            result.Messages.Add("One thing");
            result.Messages.Add(new RaceMessage("Another thing", 1));
            driver.Post(result);
            Assert.Equal(new[] { "One thing", "<color=#4FA83A>Another thing</color>" }, screen);
            Assert.True(Said("Message posted: One thing"));
            Assert.True(Said("Message posted: Another thing color=#4FA83A"));
            RaceToldRow noted = RaceTold.Read(Local().GetNode("TOLD")).Of("Mun/Landing");
            Assert.Equal(3600.5, noted.UT);
            Assert.Equal(new[] { Me }, noted.Holders);

            // A later run with nothing new writes nothing; another one leaves no old row behind.
            folder.Writes.Clear();
            driver.Post(new SyncResult { Told = told });
            Assert.Empty(folder.Writes);
            driver.Post(new SyncResult { Told = new RaceTold() });
            Assert.Single(Local().GetNodes("TOLD"));
            Assert.Empty(Local().GetNode("TOLD").GetNodes("ROW"));
            Assert.Equal(2, screen.Count);
        }

        [Fact]
        public void AMessage_ThatStockDrops_WaitsForTheNextScene_ButNotForTheMainMenu()
        {
            // Without a sink the screen takes nothing, as while a scene loads.
            RaceSyncDriver driver = Begin();
            Finish(driver);
            var result = new SyncResult();
            result.Messages.Add("One thing");
            driver.Post(result);
            SettledSceneNotice waits = Assert.Single(SettledSceneNotices.TakePending());
            Assert.Equal("One thing", waits.Text);
            Assert.True(waits.StillWanted(GameScenes.SPACECENTER));
            Assert.True(waits.StillWanted(GameScenes.FLIGHT));
            Assert.False(waits.StillWanted(GameScenes.MAINMENU));
        }

        // ------------------------------------------------------------------ a look at an older save

        [Fact]
        public void AnOlderSave_ThatIsLookedAt_TakesNothingBack_UntilThePlayerFliesOnInIt()
        {
            source.Flights.Add(b);
            Scene();

            source.Flights.Remove(b);
            pilot = "Vera K.";
            Scene(loadedSave: true);
            Assert.True(Said("not shared: reason=withdrawal"));
            for (int scene = 0; scene < 3; scene++)
            {
                RaceSyncDriver driver = Begin(inFlight: scene == 1);
                Finish(driver);
                After(driver, 60);
                Assert.True(Said("not shared: reason=withdrawal"));
                driver.Stop();
            }
            Assert.Equal("1: a b", Newest());

            // The flight is merged while the scene changes, so no driver runs then.
            source.Flights.Add(c);
            Scene();
            Assert.Equal("2: a c", Newest());
            Assert.Equal("Vera K.", Own().Latest.Look.DisplayName);
            Scene();
            Assert.Equal(2, Own().HighestSeq);

            // The hold is over for good: what is taken back now is meant.
            source.Flights.Remove(c);
            Scene();
            Assert.Equal("3: a", Newest());
        }

        /// <summary>Without a flight: a launch pad was bought, or a contract taken.</summary>
        [Fact]
        public void AnythingBookedInTheOlderSave_IsPlayingOn()
        {
            source.Flights.Add(b);
            Scene();
            source.Flights.Remove(b);
            RaceSyncDriver driver = Begin(loadedSave: true);
            Finish(driver);
            Assert.Equal("1: a b", Newest());
            source.Booked++;
            After(driver, 1);
            Assert.Equal("2: a", Newest());
        }

        /// <summary>The flights of a mission that is flown are out of the committed ones, which is no doing yet.</summary>
        [Fact]
        public void WhileAMissionIsFlown_TheHoldStays()
        {
            source.Flights.Add(b);
            Scene();
            source.Flights.Remove(b);
            source.Pending = true;
            Scene(inFlight: true, loadedSave: true);
            source.Booked++;
            Scene(inFlight: true);
            Assert.True(Said("not shared: reason=withdrawal"));
            Assert.Equal("1: a b", Newest());
            source.Pending = false;
            Scene();
            Assert.Equal("2: a", Newest());
        }

        /// <summary>The quicksave of a flight that was landed and shared since is loaded, and that flight discarded.</summary>
        [Fact]
        public void TheEndOfAMission_ThatTheSaveWasLoadedWith_IsPlayingOn()
        {
            source.Flights.Add(b);
            Scene();
            source.Flights.Remove(b);
            source.Pending = true;
            Scene(inFlight: true, loadedSave: true);
            RaceSyncDriver driver = Begin();
            Finish(driver);
            Assert.True(Said("not shared: reason=withdrawal"));
            After(driver, 60);
            Assert.Equal("1: a b", Newest());
            // Discarded: the content is what was loaded.
            source.Discards++;
            source.Pending = false;
            After(driver, 1);
            Assert.Equal("2: a", Newest());
            Assert.Equal(2, Shared());
        }

        /// <summary>
        /// The quicksave was made beside a station, and Parsek drops the unchanged visit when the player goes on to
        /// the space center. He decided nothing, so that is still a look, also when he flies and discards then.
        /// </summary>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void AMissionThatTheSaveWasLoadedWith_AndThatParsekDropsItself_IsNoDoing(bool endsInTheScene)
        {
            source.Discards = 3;
            source.Flights.Add(b);
            Scene();
            source.Flights.Remove(b);
            source.Pending = true;
            RaceSyncDriver driver = Begin(inFlight: true, loadedSave: true);
            Finish(driver);
            if (endsInTheScene)
            {
                source.Pending = false;
                After(driver, 1);
            }
            driver.Stop();
            source.Pending = false;
            Scene();
            Assert.True(Said("not shared: reason=withdrawal"));
            Assert.Equal("1: a b", Newest());

            source.Pending = true;
            Scene(inFlight: true);
            source.Discards++;
            source.Pending = false;
            Scene();
            Assert.True(Said("not shared: reason=withdrawal"));
            Assert.Equal("1: a b", Newest());
            Assert.Equal(1, Shared());

            source.Flights.Add(c);
            Scene();
            Assert.Equal("2: a c", Newest());
        }

        /// <summary>It leaves the older save as it was, so that is still a look.</summary>
        [Fact]
        public void AFlightBegunAndDiscarded_InTheOlderSave_IsNoDoing()
        {
            source.Flights.Add(b);
            Scene();
            source.Flights.Remove(b);
            Scene(loadedSave: true);
            source.Pending = true;
            Scene(inFlight: true);
            source.Discards++;
            source.Pending = false;
            Scene();
            Assert.True(Said("not shared: reason=withdrawal"));
            Assert.Equal("1: a b", Newest());
        }

        /// <summary>The flights that an open Re-Fly would replace are out of the committed ones, whatever is being flown.</summary>
        [Fact]
        public void AReFlyThatIsGivenUp_InTheOlderSave_IsNoDoing()
        {
            source.Flights.Add(b);
            source.Flights.Add(c);
            Scene();
            source.Flights.Remove(c);
            Scene(loadedSave: true);
            source.NotReady = "re-fly";
            source.Flights.Remove(b);
            Scene();
            source.NotReady = null;
            source.Flights.Add(b);
            Scene();
            Assert.True(Said("not shared: reason=withdrawal"));
            Assert.Equal("1: a b c", Newest());
        }

        /// <summary>The player goes on from the older save, and then only looks into the one he left.</summary>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ALook_BringsNothingBack(bool flownOn)
        {
            if (flownOn)
            {
                Scene();
                a.EndUT = 200;
            }
            else
                source.Flights.Add(b);
            Scene();
            int seq = Own().HighestSeq;
            Action today = () => { a.EndUT = 100; source.Flights.Remove(b); };
            today();
            RaceSyncDriver driver = Begin(loadedSave: true);
            Finish(driver);
            source.Booked++;
            After(driver, 1);
            Assert.Equal(seq + 1, Own().HighestSeq);

            Action other = () => { if (flownOn) a.EndUT = 200; else source.Flights.Add(b); };
            other();
            Scene(loadedSave: true);
            Assert.True(Said("not shared: reason=withdrawal"));
            // Its flights were all out once, so nothing is flown blind.
            Assert.False(Said("import held"));
            Scene();
            Assert.Equal(seq + 1, Own().HighestSeq);
            today();
            Scene(loadedSave: true);
            Assert.True(Said("nothing new: digest="));
            Assert.Equal(seq + 1, Own().HighestSeq);

            // And when he plays on there after all, it is what counts.
            other();
            Scene(loadedSave: true);
            source.Booked++;
            Scene();
            Assert.Equal(seq + 2, Own().HighestSeq);
            Assert.Equal(flownOn ? 200 : 100, Own().Latest.Recordings.Last().EndUT);
            Assert.Equal(flownOn ? 1 : 2, Own().Latest.Recordings.Count);
        }

        /// <summary>The folder can take its time to answer, and the player does not wait for it.</summary>
        [Fact]
        public void WhatIsDoneInTheOlderSave_BeforeTheFolderAnswers_IsPlayingOn()
        {
            source.Flights.Add(b);
            Scene();
            source.Flights.Remove(b);
            RaceSyncDriver driver = Begin(loadedSave: true);
            source.Booked++;
            Finish(driver);
            Assert.Equal("2: a", Newest());
        }

        [Fact]
        public void AnOlderSave_FromBeforeAFlightWasFlownOn_IsHeldToo()
        {
            a.EndUT = 200;
            Scene();
            a.EndUT = 100;
            Scene(loadedSave: true);
            Assert.True(Said("not shared: reason=withdrawal"));
            a.EndUT = 150;
            Scene();
            Assert.Equal(150, Own().Latest.Recordings[0].EndUT);
        }

        [Fact]
        public void TodaysSave_HoldsNothingBack()
        {
            source.Flights.Add(b);
            Scene();
            pilot = "Vera K.";
            Scene(loadedSave: true);
            Assert.Equal("2: a b", Newest());

            // Flown on by a build or in a game that could not share it.
            source.Flights.Add(c);
            Scene(loadedSave: true);
            Assert.Equal("3: a b c", Newest());

            source.Flights.Remove(b);
            Scene();
            Assert.Equal("4: a c", Newest());

            // The game ended before it could share these: a flight that was never out, or never this far, says that it
            // was played on.
            a.EndUT = 300;
            source.Flights.Remove(c);
            Scene(loadedSave: true);
            Assert.Equal("5: a", Newest());
            source.Flights.Add(c);
            Scene();
            a.EndUT = 100;
            source.Flights.Remove(c);
            source.Flights.Add(new FakePublicState.Flight { Id = "d", Tree = "t4" });
            Scene(loadedSave: true);
            Assert.Equal("7: a d", Newest());
        }

        // ------------------------------------------------------------------ what holds the import back

        private string ImportHold(Action<SyncInputs> with = null)
        {
            var inputs = new SyncInputs
            {
                PlayerId = Me, RaceId = InMemoryRaceFolder.RaceId, RaceFormat = 1, Memory = memory, Mirror = Own(),
                Look = new StandingLook { DisplayName = pilot, Look = 1, SiteSlot = 2 },
            };
            with?.Invoke(inputs);
            return RaceSync.Run(new SyncPorts { Local = folder, Clock = clock, Own = source }, inputs).ImportHold;
        }

        [Fact]
        public void NothingOfARival_ComesIn_BeforeTheOwnFlightIsOut()
        {
            Assert.Equal("deriving", ImportHold());
            Scene();
            Assert.Null(ImportHold());
            Assert.Equal("in-flight", ImportHold(i => i.InFlight = true));
            Assert.Equal("leaving", ImportHold(i => i.Leaving = true));
            Assert.Equal("no-race-file", ImportHold(i => i.RaceFormat = 0));

            source.NotReady = "re-fly";
            Assert.Equal("re-fly", ImportHold());
            source.NotReady = null;
            source.Pending = true;
            Assert.Equal("not-merged", ImportHold());
            source.Pending = false;

            // Merged, and its files are not written yet.
            source.Flights.Add(b);
            source.Held["t2"] = "files-dirty";
            Assert.Equal("own-flight:files-dirty", ImportHold());
            // Damaged for good: it would keep the rivals away for good.
            source.Held["t2"] = "no-trajectory";
            Assert.Null(ImportHold());
            source.Held["t2"] = "inert";
            Assert.Null(ImportHold());
            source.Held.Clear();
            Scene();
            Assert.Null(ImportHold());

            // It was out, so what became of its file since hides nothing.
            source.Held["t2"] = "files-dirty";
            Assert.Null(ImportHold());
            // It was flown on, and that part is not out.
            b.EndUT = 300;
            Assert.Equal("own-flight:files-dirty", ImportHold());
            source.Held.Clear();
            b.EndUT = 100;

            source.Flights.Add(c);
            Assert.Equal("deriving", ImportHold());
            RaceSyncDriver driver = Begin();
            folder.FailWriteTo = RacePaths.OwnPayload + "/" + RaceFileNames.Payload("c", RaceHash.Name64(c.Bytes("Prec")), RaceFileNames.TrajectorySuffix);
            Finish(driver);
            Assert.True(Said("import held: reason=own-flight:refused"));
            folder.FailWriteTo = null;
            logLines.Clear();
            After(driver, 60);
            Assert.Equal("3: a b c", Newest());
            Assert.True(Said("import free"));
        }

        [Fact]
        public void AStandingThatCouldNotBeWritten_HoldsTheImport()
        {
            Scene();
            a.EndUT = 300;
            folder.FailWriteTo = "own/standings/000002.pstd";
            RaceSyncDriver driver = Begin();
            Finish(driver);
            Assert.True(Said("import held: reason=own-flight:write:io:IOException"));
        }

        // ------------------------------------------------------------------ the host

        [Theory]
        [InlineData(LoadKind.Cold, true)]
        [InlineData(LoadKind.QuickloadFlight, true)]
        [InlineData(LoadKind.InSessionOther, false)]
        [InlineData(LoadKind.StockRevert, false)]
        [InlineData(LoadKind.PlainRewind, false)]
        [InlineData(LoadKind.ReFlyStart, false)]
        [InlineData(LoadKind.DiscardReFly, false)]
        public void OnlyALoadedSave_CanBeAnOlderOne(object loadedAs, bool isOne)
        {
            Assert.Equal(isOne, ParsekRaceBoot.CameFromSave((LoadKind)loadedAs));
            Assert.False(ParsekRaceBoot.CameFromSave(null));
        }

        /// <summary>The handler of the scene request, which stock runs before it destroys the scenario modules.</summary>
        [Theory]
        [InlineData(GameScenes.MAINMENU, 2)]
        [InlineData(GameScenes.SPACECENTER, 1)]
        [InlineData(GameScenes.FLIGHT, 1)]
        public void TheRaceScenario_EndsTheExchange_WithItsScene(GameScenes to, int shared)
        {
            Scene();
            ConfigNode node = RaceLinkCodecTests.BuildLinkNode();
            node.SetValue("playerId", Me, true);
            RaceLink link;
            Assert.True(RaceLinkCodec.TryRead(node, out link, out _));
            folder.With("race.cfg", InMemoryRaceFolder.RaceCfg(link.RaceId));
            Put("race.cfg", InMemoryRaceFolder.RaceCfg(link.RaceId));
            RaceSession session = RaceSession.Open(link, folder);
            session.Attach();
            try
            {
                session.StartSync(source, transport, memory, null, new StandingGame(), true, false, "save");
                Finish(session.Sync);
                source.Flights.Add(b);
                var scenario = (ParsekRaceScenario)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(ParsekRaceScenario));
                typeof(ParsekRaceScenario).GetMethod("EndSync", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                    .Invoke(scenario, new object[] { to });
                Assert.Equal(shared, Shared());
                Assert.False(session.Sync.Step());
                Assert.Equal(shared, Own().HighestSeq);
            }
            finally
            {
                session.Detach();
            }
        }
    }
}
