using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.Tests.Generators;
using Xunit;
using static Parsek.Tests.Generators.InMemoryRaceFolder;

namespace Parsek.Tests
{
    /// <summary>
    /// The race session and its status (multiplayer R1-08, R1-09; design 15.7): what a session
    /// knows with each of its files there, missing or damaged, who attaches and detaches it, and
    /// what it says of the shared folder.
    /// </summary>
    [Collection("Sequential")]
    public class RaceSessionTests : IDisposable
    {
        private const string OtherRace = "race_ffffffffffffffffffffffffffffffff";
        private readonly List<string> logLines = new List<string>();

        public RaceSessionTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
            ParsekGameModeGate.ResetForTesting();
            ParsekGameModeGate.ModeOverrideForTesting = Game.Modes.CAREER;
            RaceGate.Clear(out _);
        }

        public void Dispose()
        {
            RaceGate.Clear(out _);
            ParsekRaceBoot.ReconcileSession(false);
            ParsekGameModeGate.ResetForTesting();
            ParsekLog.ResetTestOverrides();
        }

        internal static RaceLink Link()
        {
            RaceLink link;
            string reason;
            Assert.True(RaceLinkCodec.TryRead(RaceLinkCodecTests.BuildLinkNode(), out link, out reason), reason);
            return link;
        }

        private static InMemoryRaceFolder WholeLocal()
        {
            return new InMemoryRaceFolder().With("local.cfg", LocalCfg()).With("race.cfg", RaceCfg());
        }

        private string[] SessionLines()
        {
            string[] lines = logLines.Where(l => l.Contains("[Race]")).ToArray();
            logLines.Clear();
            return lines;
        }

        // ------------------------------------------------------------------ the session's own files

        [Fact]
        public void WithBothFiles()
        {
            InMemoryRaceFolder folder = WholeLocal();
            RaceSession session = RaceSession.Open(Link(), folder);
            Assert.Equal("Vera", session.DisplayName);
            Assert.Equal(1, session.Look);
            Assert.True(session.HasFolder);
            Assert.Equal("Mun or Bust", session.Manifest.Name);
            Assert.Equal(new[] { "local.cfg", "race.cfg" }, folder.Reads);
            Assert.Equal(new[] { "local.cfg@0" }, folder.Repairs);
            Assert.Contains("Session: raceId=" + RaceId + " folder=set name=Vera look=1", Assert.Single(SessionLines()));
            Assert.Null(RaceSession.Current);
        }

        [Fact]
        public void WithNoLocalCfg_TheNameAndLookComeFromTheJoinRecord_AndThereIsNoFolder()
        {
            InMemoryRaceFolder folder = new InMemoryRaceFolder().With("race.cfg", RaceCfg())
                .With("own/player.cfg", PlayerCfg(name: "Vera at the join", look: 3));
            RaceSession session = RaceSession.Open(Link(), folder);
            Assert.Null(session.Local);
            Assert.Equal("Vera at the join", session.DisplayName);
            Assert.Equal(3, session.Look);
            Assert.False(session.HasFolder);
            string[] lines = SessionLines();
            Assert.Equal(2, lines.Length);
            Assert.Contains("Session: local.cfg not used, reason=not-found", lines[0]);
            Assert.Contains("folder=missing name=Vera at the join look=3", lines[1]);
        }

        [Fact]
        public void WithNoFileAtAll_ItOpens()
        {
            RaceSession session = RaceSession.Open(Link(), new InMemoryRaceFolder { FailWith = "io:IOException" });
            Assert.Null(session.Manifest);
            Assert.Null(session.DisplayName);
            Assert.Equal(-1, session.Look);
            Assert.False(session.HasFolder);
            string[] lines = SessionLines();
            Assert.Equal(4, lines.Length);
            Assert.All(lines.Take(3), l => Assert.Contains("reason=io:IOException", l));
            Assert.Contains("folder=missing name= look=-1", lines[3]);
        }

        [Fact]
        public void DamagedFiles_AreNotUsed()
        {
            InMemoryRaceFolder folder = WholeLocal().With("own/player.cfg", PlayerCfg());
            folder.Files["local.cfg"] = folder.Files["local.cfg"].Take(20).ToArray();
            folder.Files["race.cfg"] = new byte[RaceCfgText.MaxBytes + 1];
            RaceSession session = RaceSession.Open(Link(), folder);
            Assert.Null(session.Manifest);
            Assert.False(session.HasFolder);
            Assert.Equal("Vera", session.DisplayName);
            string[] lines = SessionLines();
            Assert.Contains("local.cfg not used, reason=truncated", lines[0]);
            Assert.Contains("race.cfg not used, reason=too-large", lines[1]);
        }

        [Fact]
        public void AnotherRacesFile_AndAnotherPlayersRecord_AreNotUsed()
        {
            InMemoryRaceFolder folder = new InMemoryRaceFolder().With("race.cfg", RaceCfg(OtherRace))
                .With("own/player.cfg", PlayerCfg(PlayerId('a')));
            RaceSession session = RaceSession.Open(Link(), folder);
            Assert.Null(session.Manifest);
            Assert.Null(session.DisplayName);
            string[] lines = SessionLines();
            Assert.Contains(lines, l => l.Contains("race.cfg not used, reason=other-race"));
            Assert.Contains(lines, l => l.Contains("own/player.cfg not used, reason=other-player"));

            session = RaceSession.Open(Link(), new InMemoryRaceFolder().With("own/player.cfg", PlayerCfg(raceId: OtherRace)));
            Assert.Null(session.DisplayName);
            Assert.Contains(SessionLines(), l => l.Contains("own/player.cfg not used, reason=other-race"));
        }

        [Fact]
        public void AFolderPathThatIsNotSafe_IsNotUsed_AndNotPrinted()
        {
            RaceSession session = RaceSession.Open(Link(),
                WholeLocal().With("local.cfg", LocalCfg(sharedFolder: "..\\secret")));
            Assert.False(session.HasFolder);
            Assert.Equal("Vera", session.DisplayName);
            string[] lines = SessionLines();
            Assert.Contains(lines, l => l.Contains("sharedFolderPath not used, reason=unsafe-path"));
            Assert.DoesNotContain(lines, l => l.Contains("secret"));
        }

        // ------------------------------------------------------------------ attach and detach

        [Fact]
        public void AttachAndDetach_AnOlderSessionNeverDropsANewerOne()
        {
            RaceSession older = RaceSession.Open(Link(), WholeLocal());
            RaceSession newer = RaceSession.Open(Link(), WholeLocal());
            older.Attach();
            Assert.Same(older, RaceSession.Current);
            Assert.Same(older.Runtime, RaceRuntime.Current);
            newer.Attach();
            older.Detach();
            Assert.Same(newer, RaceSession.Current);
            newer.Detach();
            Assert.Null(RaceSession.Current);
            Assert.Null(RaceRuntime.Current);
        }

        // ------------------------------------------------------------------ the mark as it counts now

        private static InMemoryRaceFolder Moved(int slot, string player = LocalPlayerId)
        {
            ConfigNode local = LocalCfg();
            local.AddNode(RaceManifestCodec.WriteMoved(player, slot));
            return new InMemoryRaceFolder().With("local.cfg", local);
        }

        [Fact]
        public void AMove_ChangesTheSiteOfTheMark_AndNothingElse()
        {
            ConfigNode saved = RaceLinkCodecTests.BuildLinkNode();
            saved.AddValue("ofANewerBuild", "7");
            saved.AddNode("RACE_FACTS").AddValue("x", "1");
            string before = saved.ToString();
            InMemoryRaceFolder folder = Moved(3);
            ConfigNode now = RaceSession.MarkNow(saved, folder);
            Assert.Equal(before, saved.ToString());
            Assert.Equal(before.Replace("siteSlot = 2", "siteSlot = 3"), now.ToString());
            Assert.Contains("Mark: moved before the first launch, slot=3 was=2", Assert.Single(SessionLines()));
            // A cut-off save of the settings is put right first.
            Assert.Equal(new[] { "local.cfg@0" }, folder.Repairs);
            // Saved with it, it is as it should be.
            Assert.Same(now, RaceSession.MarkNow(now, folder));
            Assert.Empty(SessionLines());
        }

        [Fact]
        public void WithoutAMoveOfHis_TheMarkIsTheSaves()
        {
            ConfigNode saved = RaceLinkCodecTests.BuildLinkNode();
            Assert.Same(saved, RaceSession.MarkNow(saved, new InMemoryRaceFolder()));
            Assert.Same(saved, RaceSession.MarkNow(saved, WholeLocal()));
            Assert.Same(saved, RaceSession.MarkNow(saved, new InMemoryRaceFolder().With("local.cfg", "playerId = {")));
            Assert.Empty(SessionLines());
            // The settings of another save, copied by hand.
            Assert.Same(saved, RaceSession.MarkNow(saved, Moved(3, PlayerId('a'))));
            Assert.Contains("Mark: MOVED not used, player=" + LocalPlayerId, Assert.Single(SessionLines()));

            InMemoryRaceFolder untouched = Moved(3);
            Assert.Null(RaceSession.MarkNow(null, untouched));
            ConfigNode newer = RaceLinkCodecTests.BuildLinkNode("2");
            Assert.Same(newer, RaceSession.MarkNow(newer, untouched));
            Assert.Empty(untouched.Reads);
            Assert.Empty(untouched.Repairs);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void TheRaceScenario_SavesTheNewSite_UnlessParsekIsOff(bool inert)
        {
            if (inert)
                ParsekGameModeGate.ModeOverrideForTesting = Game.Modes.MISSION;
            var scenario = new ParsekRaceScenario { FolderForTesting = Moved(3) };
            scenario.OnAwake();
            scenario.OnLoad(RaceLinkCodecTests.BuildLinkNode());
            Assert.Equal(inert ? null : "3", RaceGate.CurrentLink?.SiteSlot.ToString());
            Assert.Equal(inert ? null : "3", RaceSession.Current?.Link.SiteSlot.ToString());
            var saved = new ConfigNode("SCENARIO");
            scenario.OnSave(saved);
            Assert.Equal(inert ? "2" : "3", saved.GetValue("siteSlot"));
            scenario.OnDestroy();
        }

        [Fact]
        public void TheRaceScenario_AttachesASessionPerScene_AndDetachesItsOwn()
        {
            var first = new ParsekRaceScenario();
            first.OnAwake();
            first.OnLoad(RaceLinkCodecTests.BuildLinkNode());
            RaceSession firstSession = RaceSession.Current;
            Assert.NotNull(firstSession);
            Assert.Equal(RaceId, firstSession.Link.RaceId);

            // The next scene's module loads before the old one is destroyed, or after: both hold.
            var second = new ParsekRaceScenario();
            second.OnAwake();
            second.OnLoad(RaceLinkCodecTests.BuildLinkNode());
            RaceSession secondSession = RaceSession.Current;
            Assert.NotSame(firstSession, secondSession);
            first.OnDestroy();
            Assert.Same(secondSession, RaceSession.Current);
            second.OnDestroy();
            Assert.Null(RaceSession.Current);
        }

        [Theory]
        [InlineData("inert")]
        [InlineData("newer")]
        [InlineData("invalid")]
        public void ARaceThatIsNotActive_HasNoSession(string state)
        {
            RaceSession.Open(Link(), WholeLocal()).Attach();
            ConfigNode node = RaceLinkCodecTests.BuildLinkNode(state == "newer" ? "2" : "1");
            if (state == "inert")
                ParsekGameModeGate.ModeOverrideForTesting = Game.Modes.MISSION;
            if (state == "invalid")
                node.SetValue(RaceLinkCodec.KeySiteSlot, "9");
            var scenario = new ParsekRaceScenario();
            scenario.OnAwake();
            scenario.OnLoad(node);
            Assert.False(RaceGate.IsRaceActive);
            Assert.Null(RaceSession.Current);
            scenario.OnDestroy();
        }

        [Fact]
        public void TheCorrectionAfterTheLoad_FollowsTheGate()
        {
            var scenario = new ParsekRaceScenario();
            scenario.OnAwake();
            scenario.OnLoad(RaceLinkCodecTests.BuildLinkNode());
            RaceSession session = RaceSession.Current;
            // Nothing changed: the same session, no file read again.
            logLines.Clear();
            Assert.Same(session, ParsekRaceBoot.ReconcileSession(false));
            Assert.Empty(logLines);

            // Parsek turned itself off after the race module loaded.
            ParsekRaceBoot.ApplyAfterLoad(Decide(inert: true), "FLIGHT");
            Assert.Null(ParsekRaceBoot.ReconcileSession(false));
            Assert.Null(RaceSession.Current);

            // And back on.
            ParsekRaceBoot.ApplyAfterLoad(Decide(inert: false), "FLIGHT");
            Assert.NotNull(ParsekRaceBoot.ReconcileSession(false));
            Assert.NotNull(RaceSession.Current);
            Assert.NotSame(session, RaceSession.Current);
        }

        [Fact]
        public void TheMainMenu_DropsASessionItsScenarioLeft()
        {
            RaceSession.Open(Link(), WholeLocal()).Attach();
            new ParsekRaceBoot().DecideAtRequest(GameScenes.MAINMENU, default(ParsekRaceBoot.GameFacts));
            Assert.Null(RaceSession.Current);
        }

        private static RaceGateDecision Decide(bool inert)
        {
            return ParsekRaceBoot.DecideFor(new ParsekRaceBoot.GameFacts
            {
                HasGame = true, RaceNode = RaceLinkCodecTests.BuildLinkNode(), ActiveGameMode = true,
                ParsekInert = inert, SaveFolder = "race save",
            });
        }

        // ------------------------------------------------------------------ the shared folder

        private static RaceStatus Status(IRaceSharedFolder shared, string name = "Vera", int look = 1)
        {
            return RaceSession.Open(Link(), WholeLocal().With("local.cfg", LocalCfg(name, look))).Runtime.ReadStatus(shared);
        }

        private static InMemoryRaceFolder Shared()
        {
            return new InMemoryRaceFolder().With("race.cfg", RaceCfg());
        }

        private static string Seats(RaceStatus status)
        {
            return string.Join(" ", status.Seats.Select(p => p.PlayerId[2] + ":" + p.SiteSlot + ":" + p.Look).ToArray());
        }

        [Fact]
        public void NoFolder()
        {
            RaceStatus status = RaceSession.Open(Link(), new InMemoryRaceFolder()).Runtime.ReadStatus(false);
            Assert.Equal("missing", status.Folder);
            Assert.Empty(status.Seats);
            Assert.Null(status.Clash);
        }

        [Fact]
        public void AFolderThatIsNotThere_IsAskedAndSaysSo()
        {
            string gone = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "parsek-gone-" + Guid.NewGuid().ToString("N"));
            RaceSession session = RaceSession.Open(Link(), WholeLocal().With("local.cfg", LocalCfg(sharedFolder: gone)));
            Assert.True(session.HasFolder);
            RaceStatus status = session.Runtime.ReadStatus(false);
            Assert.Equal("no-race:not-found", status.Folder);
            Assert.Equal("not-found", status.PlayersReason);
        }

        [Fact]
        public void TheSeats_WithThisPlayerAsHeIsNow()
        {
            // His join record says look 0 and site 0; since then he took look 2, and the save says site 2.
            RaceStatus status = Status(Shared()
                .WithPlayer(PlayerCfg(PlayerId('a'), "Bob", 1, 1, "2026-12-22T18:00:00Z"))
                .WithPlayer(PlayerCfg(name: "Old name", look: 0, slot: 0)), look: 2);
            Assert.Equal("ok", status.Folder);
            Assert.Null(status.PlayersReason);
            Assert.Equal("a:1:1 f:2:2", Seats(status));
            Assert.Equal("Vera", status.Seats[1].DisplayName);
            Assert.Equal(3, status.FreeSlot);
            Assert.Equal(new[] { 0, 3 }, status.FreeLooks);
            Assert.Null(status.Clash.SameSiteAs);
            Assert.False(status.NameTaken);
        }

        [Fact]
        public void Clashes()
        {
            RaceStatus status = Status(Shared()
                .WithPlayer(PlayerCfg(PlayerId('a'), " vera", 1, 2, "2026-12-22T18:00:00Z")).WithPlayer(PlayerCfg()));
            Assert.Equal(PlayerId('a'), status.Clash.SameSiteAs);
            Assert.True(status.Clash.LaterAtSite);
            Assert.Equal(1, status.Clash.MoveToSlot);
            Assert.Equal(-1, RaceSession.Open(Link(), WholeLocal()).Runtime.ReadStatus(Shared()
                .WithPlayer(PlayerCfg(PlayerId('a'), " vera", 1, 2, "2026-12-22T18:00:00Z")).WithPlayer(PlayerCfg()), true).Clash.MoveToSlot);
            Assert.Equal(0, status.Clash.Look);
            Assert.True(status.Clash.LookChanged);
            Assert.True(status.NameTaken);
        }

        [Fact]
        public void FoldersThatAreNoPlayers()
        {
            InMemoryRaceFolder shared = Shared().WithPlayer(PlayerCfg())
                .With("players/desktop.ini", "x = 1\n")
                .With("players/" + LocalPlayerId + " (1)/player.cfg", PlayerCfg())
                .With("players/" + LocalPlayerId.ToUpperInvariant() + "/player.cfg", PlayerCfg())
                .With("players/" + PlayerId('b') + "/player.cfg", PlayerCfg())
                .With("players/" + PlayerId('c') + "/player.cfg", "raceFormat = 1\nplayerId = p_c")
                .With("players/" + PlayerId('d') + "/flights/x.cfg", "x = 1\n");
            RaceStatus status = Status(shared);
            Assert.Equal("f:2:1", Seats(status));
            Assert.Equal(new[]
            {
                PlayerId('b') + ":player-id-mismatch",
                PlayerId('c') + ":truncated",
                PlayerId('d') + ":not-found",
            }, status.Refused);
            Assert.DoesNotContain(shared.Reads, r => r.Contains("(1)") || r.Contains("desktop"));
        }

        [Fact]
        public void FivePlayers()
        {
            InMemoryRaceFolder shared = Shared().WithPlayer(PlayerCfg(joined: "2026-12-22T19:00:00Z"));
            for (int i = 0; i < 4; i++)
                shared.WithPlayer(PlayerCfg(PlayerId((char)('a' + i)), "P" + i, i, i, "2026-12-22T18:0" + i + ":00Z"));
            RaceStatus status = Status(shared);
            Assert.Equal("a:0:0 b:1:1 c:2:2 d:3:3", Seats(status));
            Assert.Equal(LocalPlayerId, Assert.Single(status.Ignored).PlayerId);
            Assert.Equal(-1, status.FreeSlot);
            Assert.Empty(status.FreeLooks);
            Assert.Null(status.Clash);
        }

        // c has launched in his own save and shared nothing; d has shared. All five PCs read the same
        // folder and have to name the same four players, c's own too.
        [Fact]
        public void FivePlayers_OneLaunchNotShared_EveryPcGivesTheSameSeats()
        {
            InMemoryRaceFolder shared = Shared().With("players/" + PlayerId('d') + "/standings/00001.pstd", "x");
            for (int i = 0; i < 5; i++)
                shared.WithPlayer(PlayerCfg(PlayerId((char)('a' + i)), "P" + i, i % 4, i, "2026-12-22T18:0" + i + ":00Z"));
            // The fifth joined at the same moment as d and was given the same site.
            shared.WithPlayer(PlayerCfg(PlayerId('e'), "P4", 3, 3, "2026-12-22T18:01:30Z"));
            for (int i = 0; i < 5; i++)
            {
                ConfigNode mark = RaceLinkCodecTests.BuildLinkNode();
                mark.SetValue("playerId", PlayerId((char)('a' + i)));
                mark.SetValue("siteSlot", Math.Min(i, 3).ToString());
                RaceLink link;
                string reason;
                Assert.True(RaceLinkCodec.TryRead(mark, out link, out reason), reason);
                RaceStatus status = RaceSession.Open(link, new InMemoryRaceFolder()).Runtime.ReadStatus(shared, i == 2);
                Assert.Equal("a:0:0 b:1:1 e:3:3 d:3:3", Seats(status));
                Assert.Equal(PlayerId('c'), Assert.Single(status.Ignored).PlayerId);
                Assert.Equal(i == 2, status.Clash == null);
            }
        }

        [Fact]
        public void AnotherRacesFolder_HasNoSeatsHere()
        {
            InMemoryRaceFolder shared = new InMemoryRaceFolder().With("race.cfg", RaceCfg(OtherRace)).WithPlayer(PlayerCfg());
            RaceStatus status = Status(shared);
            Assert.Equal("other-race", status.Folder);
            Assert.Empty(status.Seats);
            Assert.Equal(new[] { "race.cfg" }, shared.Reads);
        }

        [Fact]
        public void APlayerOfAnotherRace_HasNoSeatHere()
        {
            RaceStatus status = Status(Shared().WithPlayer(PlayerCfg(raceId: RaceId))
                .WithPlayer(PlayerCfg(PlayerId('a'), "Vera", 1, 2, "2026-12-22T18:00:00Z", OtherRace)));
            Assert.Equal("f:2:1", Seats(status));
            Assert.Equal(new[] { PlayerId('a') }, status.OtherRace);
            Assert.Null(status.Clash.SameSiteAs);
            Assert.False(status.Clash.LookChanged || status.NameTaken);
        }

        [Fact]
        public void AFloodedPlayersFolder_IsNotRead()
        {
            InMemoryRaceFolder shared = Shared();
            for (int i = 0; i <= RacePlayerFolders.MaxEntries; i++)
                shared.With("players/x" + i, "");
            RaceStatus status = Status(shared);
            Assert.Equal("too-many-entries", status.PlayersReason);
            Assert.Empty(status.Seats);
        }
    }
}
