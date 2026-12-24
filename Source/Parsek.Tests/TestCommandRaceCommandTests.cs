using System.Collections.Generic;
using System.Linq;
using Parsek.TestCommands;
using Parsek.Tests.Generators;
using Xunit;
using static Parsek.Tests.Generators.InMemoryRaceFolder;

namespace Parsek.Tests
{
    /// <summary>
    /// The pure half of the <c>RaceCommand</c> seam verb (<see cref="TestCommandRaceCommand"/>): the
    /// action parse and the payloads and log lines of its actions.
    /// </summary>
    [Collection("Sequential")]
    public class TestCommandRaceCommandTests : System.IDisposable
    {
        public TestCommandRaceCommandTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => { };
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
        }

        [Theory]
        [InlineData("status", null)]
        [InlineData("set-folder", null)]
        [InlineData(null, "missing-arg")]
        [InlineData("", "missing-arg")]
        [InlineData("Status", "unknown-action")]
        [InlineData("sync", null)]
        [InlineData("offline", null)]
        [InlineData("online", null)]
        [InlineData("Offline", "unknown-action")]
        public void ParseAction(string action, string reason)
        {
            Assert.Equal(reason, TestCommandRaceCommand.ParseAction(action));
        }

        private static string Line(bool mark, bool active, string reason, RaceLink link, RaceSession session,
            RaceStatus status, RaceDisclosure here = null)
        {
            List<KeyValuePair<string, string>> payload =
                TestCommandRaceCommand.BuildStatusPayload(mark, active, reason, link, session, status, here ?? new RaceDisclosure());
            Assert.Equal("status", payload[0].Value);
            Assert.All(payload, f => Assert.False(string.IsNullOrEmpty(f.Value), f.Key));
            Assert.Equal(payload.Count, payload.Select(f => f.Key).Distinct().Count());
            return TestCommandRaceCommand.FormatLine(payload);
        }

        private static RaceSession Session(ConfigNode local)
        {
            return RaceSession.Open(RaceSessionTests.Link(),
                new InMemoryRaceFolder().With("local.cfg", local).With("race.cfg", RaceCfg()));
        }

        [Fact]
        public void SetFolder_SaysWhichRaceAndWhetherItChanged_AndNoPath()
        {
            Assert.Equal("racecommand set-folder: raceId=" + RaceId + " folder=ok changed=true",
                TestCommandRaceCommand.FormatLine(TestCommandRaceCommand.BuildSetFolderPayload(Session(LocalCfg()), true)));
            Assert.Equal("ERROR", TestCommandRaceCommand.SetFolderVerdict("local-not-written io:IOException"));
            Assert.Equal("REJECTED", TestCommandRaceCommand.SetFolderVerdict(RacePlayerSettings.LocalNewer));
            foreach (string refused in new[] { "racecommand-no-race", "missing-arg path", "other-race", "folder-missing" })
                Assert.Equal("REJECTED", TestCommandRaceCommand.SetFolderVerdict(refused));
        }

        [Fact]
        public void Offline_SaysWhetherItChangedAnything()
        {
            Assert.Equal("racecommand offline: changed=true",
                TestCommandRaceCommand.FormatLine(TestCommandRaceCommand.BuildHoldPayload("offline", true)));
            Assert.Equal("racecommand online: changed=false",
                TestCommandRaceCommand.FormatLine(TestCommandRaceCommand.BuildHoldPayload("online", false)));
        }

        [Theory]
        [InlineData(false, false, false, null, "racecommand-no-race")]
        [InlineData(true, false, true, null, "folder-missing")]
        [InlineData(true, true, true, "rewatch", "racecommand-in-flight")]
        [InlineData(true, true, false, "rewatch", "race-frozen rewatch")]
        [InlineData(true, true, false, null, null)]
        public void Sync_IsRefusedWhereNoExchangeCanEnd(bool session, bool folder, bool inFlight, string frozen, string reason)
        {
            Assert.Equal(reason, TestCommandRaceCommand.DecideSyncStart(session, folder, inFlight, frozen));
        }

        /// <summary>The first look of the scene is over, another was taken since the verb began, and nothing is at work.</summary>
        [Theory]
        [InlineData(null, null, 9, false, false)]
        [InlineData("t1", "t1", 9, false, false)]
        [InlineData("t1", null, 9, false, false)]
        [InlineData("t1", "t2", 1.4, false, false)]
        [InlineData("t1", "t2", 9, true, false)]
        [InlineData("t1", "t2", 1.5, false, true)]
        [InlineData(null, "t1", 1.5, false, true)]
        public void Sync_IsDoneWhenNothingIsLeftToDo(string before, string now, double seconds, bool works, bool done)
        {
            Assert.Equal(done, TestCommandRaceCommand.IsSyncDone(before, now, seconds, works));
        }

        /// <summary>The poll that was asked for has begun, and nothing is at work any more. Offline it ends too.</summary>
        [Theory]
        [InlineData(true, 9, false, false)]
        [InlineData(false, 9, true, false)]
        [InlineData(false, 1.4, false, false)]
        [InlineData(false, 1.5, false, true)]
        public void SyncNow_IsDoneWhenItsPollIsOver(bool waits, double seconds, bool works, bool done)
        {
            Assert.Equal(done, TestCommandRaceCommand.IsRequestedSyncDone(waits, seconds, works));
        }

        [Fact]
        public void Sync_SaysWhereEveryPlayerStands()
        {
            var own = new Standing { Seq = 3 };
            own.Recordings.Add(new StandingRecording { Id = "a" });
            Assert.Equal("racecommand sync: lastSync=2026-12-23T20:00:00Z ownSeq=3 ownFlights=1 rivals=2 rival1="
                + PlayerId('1') + ",2,1,2/3 rival2=" + PlayerId('2') + ",0,0,0/0",
                TestCommandRaceCommand.FormatLine(TestCommandRaceCommand.BuildSyncPayload("2026-12-23T20:00:00Z", own,
                    new List<RivalStandingVerdict>
                    {
                        new RivalStandingVerdict { PlayerId = PlayerId('1'), AppliedSeq = 2, Shared = own, FilesDone = 2, FilesTotal = 3 },
                        new RivalStandingVerdict { PlayerId = PlayerId('2') },
                    })));
            Assert.EndsWith(" ownSeq=0 ownFlights=0 rivals=0", TestCommandRaceCommand.FormatLine(
                TestCommandRaceCommand.BuildSyncPayload("t", null, new List<RivalStandingVerdict>())));
            Assert.StartsWith("racecommand sync: lastSync=none ", TestCommandRaceCommand.FormatLine(
                TestCommandRaceCommand.BuildSyncPayload(null, null, new List<RivalStandingVerdict>())));
        }

        private const string Marked = "racecommand status: mark=true active=true reason=race raceId=" + RaceId
            + " playerId=" + LocalPlayerId + " slot=2 session=true race=Mun or Bust testGame=false name=Vera look=1 ";

        /// <summary>The race of <see cref="Marked"/> names no content table, and nothing is known against its game.</summary>
        private const string Clean = " content=unchecked notScoring=false saveMark=none debugCompleted=0";

        [Fact]
        public void ASinglePlayerSave()
        {
            Assert.Equal("racecommand status: mark=false active=false reason=no-mark session=false",
                Line(false, false, "no-mark", null, null, null));
        }

        [Fact]
        public void APausedRace()
        {
            Assert.Equal("racecommand status: mark=true active=false reason=inert raceId=" + RaceId + " playerId="
                + LocalPlayerId + " slot=2 session=false",
                Line(true, false, "inert", RaceSessionTests.Link(), null, null));
        }

        [Fact]
        public void ARaceWithNoFolder()
        {
            RaceSession session = Session(LocalCfg(sharedFolder: null));
            Assert.Equal(Marked + "lastSync=none folder=missing" + Clean,
                Line(true, true, "race", session.Link, session, session.Runtime.ReadStatus(null)));
        }

        [Fact]
        public void ATestGame()
        {
            ConfigNode race = RaceCfg();
            race.AddValue("testGame", "True");
            RaceSession session = RaceSession.Open(RaceSessionTests.Link(),
                new InMemoryRaceFolder().With("local.cfg", LocalCfg(sharedFolder: null)).With("race.cfg", race));
            Assert.Contains(" race=Mun or Bust testGame=true name=",
                Line(true, true, "race", session.Link, session, session.Runtime.ReadStatus(null)));
        }

        [Fact]
        public void ARaceWithNoFilesAtAll()
        {
            RaceSession session = RaceSession.Open(RaceSessionTests.Link(), new InMemoryRaceFolder());
            Assert.EndsWith("session=true race=none testGame=none name=none look=-1 lastSync=none folder=missing" + Clean,
                Line(true, true, "race", session.Link, session, session.Runtime.ReadStatus(null)));
        }

        [Fact]
        public void TheSeats()
        {
            ConfigNode local = LocalCfg();
            local.AddValue("lastSyncRealTime", "2026-12-22T19:00:00Z");
            RaceSession session = Session(local);
            InMemoryRaceFolder shared = new InMemoryRaceFolder().With("race.cfg", RaceCfg())
                .WithPlayer(PlayerCfg(PlayerId('a'), "Bob, Jr", 1, 2, "2026-12-22T18:00:00Z"))
                .WithPlayer(PlayerCfg())
                .WithPlayer(PlayerCfg(PlayerId('c'), "Cleo", 0, 0, raceId: "race_ffffffffffffffffffffffffffffffff"))
                .With("players/" + PlayerId('b') + "/player.cfg", "");
            string line = Line(true, true, "race", session.Link, session, session.Runtime.ReadStatus(shared));
            Assert.Equal(Marked + "lastSync=2026-12-22T19:00:00Z folder=ok seats=2"
                + " seat1=" + PlayerId('a') + ",2,1,Bob, Jr seat2=" + LocalPlayerId + ",2,1,Vera"
                + " ignored=none otherRace=" + PlayerId('c') + " refused=1 firstRefused=" + PlayerId('b') + ":empty freeSlot=3 freeLooks=2,3"
                + " seated=true sameSiteAs=" + PlayerId('a') + " laterAtSite=true moveToSlot=1 settledLook=0 lookChanged=true"
                + " nameTaken=false" + Clean, line);
        }

        [Fact]
        public void AFolderWithNoPlayers_AndAnotherRacesFolder()
        {
            RaceSession session = Session(LocalCfg());
            InMemoryRaceFolder shared = new InMemoryRaceFolder().With("race.cfg", RaceCfg());
            Assert.EndsWith("folder=ok players=not-found" + Clean,
                Line(true, true, "race", session.Link, session, session.Runtime.ReadStatus(shared)));
            shared.With("race.cfg", RaceCfg("race_ffffffffffffffffffffffffffffffff"));
            Assert.EndsWith("folder=other-race" + Clean,
                Line(true, true, "race", session.Link, session, session.Runtime.ReadStatus(shared)));
        }

        [Fact]
        public void ASeatedPlayersRace_WithoutThisPlayer()
        {
            RaceSession session = Session(LocalCfg());
            InMemoryRaceFolder shared = new InMemoryRaceFolder().With("race.cfg", RaceCfg())
                .WithPlayer(PlayerCfg(PlayerId('a'), "Bob", 1, 0));
            string line = Line(true, true, "race", session.Link, session, session.Runtime.ReadStatus(shared));
            Assert.Contains("seated=false nameTaken=false", line);
        }

        // ------------------------------------------------------------------ what is known against this game

        /// <summary>The words of a rival's header, for the player's own game: nothing of it has to be shared first.</summary>
        [Theory]
        [InlineData(null, double.NaN, 0, " content=same notScoring=false saveMark=none debugCompleted=0")]
        [InlineData("tree,parts", double.NaN, 0, " content=tree,parts notScoring=true saveMark=none debugCompleted=0")]
        [InlineData("parts", double.NaN, 2, " content=parts notScoring=false saveMark=none debugCompleted=2")]
        [InlineData(null, 900.5, 0, " content=same notScoring=true saveMark=debug-progression@900.5 debugCompleted=0")]
        [InlineData(null, 1000.5, 0, " content=same notScoring=false saveMark=debug-progression@1000.5 debugCompleted=0")]
        public void WhatIsKnownAgainstThisGame(string differs, double markUT, int completed, string tail)
        {
            var standing = new Standing { FrontierUT = 1000, Game = new StandingGame { ContentDiffers = differs } };
            if (!double.IsNaN(markUT))
                standing.SaveMarks.Add(new StandingMark { MarkKind = FactCapture.DebugProgression, Detail = "funds", UT = markUT });
            for (int i = 0; i < completed; i++)
                standing.DebugCompletions.Add(new StandingDebugCompletion { MilestoneId = "Kerbin/Orbit", UT = i });
            ConfigNode mark = RaceLinkCodecTests.BuildLinkNode();
            mark.AddValue(RaceLinkCodec.KeyContentTableId, "race-content-1");
            RaceLink link;
            Assert.True(RaceLinkCodec.TryRead(mark, out link, out _));
            RaceSession session = RaceSession.Open(link, new InMemoryRaceFolder().With("local.cfg", LocalCfg(sharedFolder: null)).With("race.cfg", RaceCfg()));
            Assert.EndsWith(" folder=missing" + tail, Line(true, true, "race", session.Link, session, session.Runtime.ReadStatus(null),
                RaceDisclosure.Of(standing, new RaceManifest())));
        }
    }
}
