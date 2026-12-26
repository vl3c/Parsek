using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Parsek.TestCommands;
using Parsek.Tests.Generators;
using Xunit;

namespace Parsek.Tests.Race
{
    /// <summary>
    /// The lane RACE-1-setup-create-join (multiplayer T-13) before it flies: its steps are played
    /// here through the code that writes the log lines it reads, and every pattern of the lane is
    /// matched against them. A reworded line is red here, not on a flight.
    /// </summary>
    [Collection("Sequential")]
    public class Race1LaneLogTests : IDisposable
    {
        private const string Seam = "TestCommands";
        private const string SharedPath = "C:\\Sync\\Race";

        internal readonly List<string> log = new List<string>();
        private readonly ParsekRaceBoot boot = new ParsekRaceBoot();
        private readonly InMemoryRaceFolder shared = new InMemoryRaceFolder();
        private DateTime now = RaceCreatePlanTests.Now;

        public Race1LaneLogTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = log.Add;
            ParsekGameModeGate.ResetForTesting();
            ParsekGameModeGate.ModeOverrideForTesting = Game.Modes.CAREER;
            RaceSites.WorldForTesting = new FakeRaceSitesWorld();
            RaceGate.Clear(out _);
            RaceFreeze.ResetForTesting();
        }

        public void Dispose()
        {
            RaceSession.Current?.Detach();
            RaceSites.Reconcile(SitesState.Stock, "test");
            RaceSites.WorldForTesting = null;
            RaceGate.Clear(out _);
            RaceFreeze.ResetForTesting();
            ParsekGameModeGate.ResetForTesting();
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        // ------------------------------------------------------------------ the lane's steps

        internal sealed class Player
        {
            internal RaceSavePlan Plan;
            internal RaceSetupRunTests.FakeSave Save;
        }

        private static ConfigNode Mark(RaceLink link)
        {
            var node = new ConfigNode("SCENARIO");
            RaceLinkCodec.Write(node, link);
            return node;
        }

        internal void MainMenu()
        {
            boot.DecideAtRequest(GameScenes.MAINMENU, default(ParsekRaceBoot.GameFacts));
        }

        /// <summary>The Space Center of a save, null for the single-player one: both decisions of the gate.</summary>
        internal void Enter(string saveName, RaceLink link)
        {
            var facts = new ParsekRaceBoot.GameFacts
            {
                HasGame = true, RaceNode = link != null ? Mark(link) : null, ActiveGameMode = true, SaveFolder = saveName,
            };
            // Game.Start asks first, and moves the sites, before it asks for the scene (Patches.RaceLoadGatePatch).
            Assert.Null(ParsekRaceBoot.RefuseStart(facts, "SPACECENTER"));
            boot.DecideAtRequest(GameScenes.SPACECENTER, facts);
            ParsekRaceBoot.ApplyAfterLoad(ParsekRaceBoot.DecideFor(facts), "SPACECENTER");
        }

        private void Setup(Player player)
        {
            RaceSavePlan plan = player.Plan;
            player.Save = new RaceSetupRunTests.FakeSave();
            MainMenu();
            player.Save.BeforeStart = () => Enter(plan.SaveName, plan.Link);
            string reason;
            Assert.True(ParsekRaceSetup.Run(plan, player.Save, shared, out reason), reason);
            // NewGame's own answer comes after it (ParsekTestCommandAddon.FinishNewGame).
            ParsekLog.Info(Seam, TestCommandNewGame.FormatCompleteLine(TestCommandRaceSetup.BuildCompletePayload(plan,
                TestCommandNewGame.BuildCompletePayload(NewGameMode.Career, NewGamePreset.Normal, plan.SaveName,
                    "SPACECENTER", 1, 25000, 0, 0)), 11.0));
        }

        private RaceInstall Install()
        {
            now = now.AddSeconds(12);
            RaceInstall install = RaceCreatePlanTests.Install();
            install.UtcNow = now;
            return install;
        }

        internal Player Create(bool allowTeleport = true)
        {
            RaceCreatePlan plan;
            string reason;
            Assert.True(RaceCreatePlan.TryBuild(new RaceCreateRequest
            {
                RaceName = "Mun or Bust", DisplayName = "Ana", SharedFolderPath = SharedPath, SaveName = "fresh-career-a",
                // The seam's answer to a parts= the lane leaves out, and what it always asks for.
                PartSets = new string[0], TestGame = true, AllowTeleportTest = allowTeleport,
            }, Install(), out plan, out reason), reason);
            var player = new Player { Plan = plan };
            Setup(player);
            return player;
        }

        private string Join(RaceJoinRequest request, string saveName, out RaceJoinPlan plan)
        {
            request.SharedFolderPath = SharedPath;
            request.SaveName = saveName;
            plan = null;
            RaceJoinView view;
            string reason;
            if (RaceJoinView.TryRead(shared, out view, out reason))
                RaceJoinPlan.TryBuild(request, view, Install(), n => false, out plan, out reason);
            return reason;
        }

        internal Player Joined(RaceJoinRequest request, string saveName)
        {
            RaceJoinPlan plan;
            Assert.Null(Join(request, saveName, out plan));
            var player = new Player { Plan = plan };
            Setup(player);
            return player;
        }

        private void Refused(string reason)
        {
            Assert.NotNull(reason);
            // The words around the reason are the applier's (TheSeamsOwnWords_AreInItsSource).
            ParsekLog.Warn(Seam, "racesetup rejected reason=" + reason);
        }

        private void RefusedJoin(RaceJoinRequest request)
        {
            Refused(Join(request, "fresh-career-x", out _));
        }

        internal RaceSession Status(Player player)
        {
            RaceSession session = player == null ? null : RaceSession.Open(player.Plan.Link, player.Save.Folder);
            ParsekLog.Info(Seam, TestCommandRaceCommand.FormatLine(TestCommandRaceCommand.BuildStatusPayload(
                RaceGate.HasRaceMark, RaceGate.IsRaceActive, RaceGate.CurrentReason, RaceGate.CurrentLink,
                session, session?.Runtime.ReadStatus(shared), ParsekRaceBoot.OwnDisclosure(0))));
            return session;
        }

        /// <summary>What a game does soon after it started: it shares, though nothing has been flown yet.</summary>
        private void Share(Player player, int seq = 1)
        {
            RaceLink link = player.Plan.Link;
            now = now.AddSeconds(4);
            RaceLocal local = RaceSession.Open(link, player.Save.Folder).Local;
            var standing = new Standing
            {
                RaceFormat = 1, Seq = seq, PlayerId = link.PlayerId, ExportedRealTime = now,
                Look = new StandingLook { DisplayName = local.DisplayName, Look = player.Plan.Look, SiteSlot = link.SiteSlot },
            };
            if (seq > 1)
            {
                standing.PrevSeq = seq - 1;
                standing.PrevHash = RaceHash.Proof256(shared.Files[StandingPath(link, seq - 1)]);
            }
            shared.Files[StandingPath(link, seq)] = StandingCodec.Write(standing, 1);
            local.LastSyncRealTime = RaceTimestamp.Format(now);
            player.Save.Folder.With(RaceManifestCodec.LocalFileName, RaceManifestCodec.WriteLocal(local));
        }

        private static string StandingPath(RaceLink link, int seq)
        {
            return RacePaths.SharedStandings(link.PlayerId) + "/" + RaceFileNames.Standing(seq);
        }

        private void NoRecordings()
        {
            var payload = TestCommandListHandles.BuildCommittedPayload(new List<IReadOnlyList<CommittedRow>>());
            ParsekLog.Info(Seam, string.Format("listhandles kind={0} count={1} truncated={2}{3}",
                TestCommandListHandles.KindToken(ListHandlesKind.Committed),
                TestCommandListHandles.CountFromPayload(payload, ListHandlesKind.Committed),
                TestCommandListHandles.TruncatedFromPayload(payload),
                TestCommandListHandles.ChainsLogTail(payload, ListHandlesKind.Committed)));
        }

        internal void Label(string label)
        {
            ParsekLog.Info(Seam, TestCommandMissionMark.FormatMarkMessage(label, 12.5));
        }

        /// <summary>The whole lane, in the order of its steps.</summary>
        private string Fly()
        {
            log.Clear();
            MainMenu();
            Enter("fresh-career", null);
            Status(null);
            RefusedJoin(new RaceJoinRequest { DisplayName = "Bob" });

            Player ana = Create();
            Status(ana);
            NoRecordings();
            Share(ana);
            RaceSession session = RaceSession.Open(ana.Plan.Link, ana.Save.Folder);
            Label("race1-a");
            Refused(RaceFolderCheck.CheckForCreate(shared, SharedPath.Length));
            RefusedJoin(new RaceJoinRequest { DisplayName = "ana" });
            RefusedJoin(new RaceJoinRequest { DisplayName = "Bob", Look = 0 });
            string before = session.Local.SharedFolderPath, reason;
            Assert.True(RacePlayerSettings.TrySetFolder(session, SharedPath, false, ana.Save.Folder, path => shared, out reason), reason);
            ParsekLog.Info(Seam, TestCommandRaceCommand.FormatLine(
                TestCommandRaceCommand.BuildSetFolderPayload(session, before != session.Local.SharedFolderPath)));
            Label("race1-refused");

            Player bob = null;
            foreach (string name in new[] { "Bob", "Cleo", "Dan" })
            {
                string letter = name.Substring(0, 1).ToLowerInvariant();
                Player player = Joined(new RaceJoinRequest { DisplayName = name }, "fresh-career-" + letter);
                bob = bob ?? player;
                Status(player);
                NoRecordings();
                Share(player);
                Label("race1-" + letter);
            }
            RefusedJoin(new RaceJoinRequest { DisplayName = "Eve" });
            Label("race1-full");
            Player again = Joined(new RaceJoinRequest { StartOverPlayerId = bob.Plan.Link.PlayerId }, "fresh-career-b2");
            Status(again);
            NoRecordings();
            Share(again, 2);
            Label("race1-b2");

            Enter("fresh-career", null);
            Status(null);
            Label("race1-single");
            Enter("fresh-career-a", ana.Plan.Link);
            Status(ana);
            Label("race1-a-again");
            return string.Join("\n", log) + "\n";
        }

        // ------------------------------------------------------------------ the lane's patterns

        internal static string Repo(params string[] path)
        {
            return Path.Combine(new[] { AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", ".." }.Concat(path).ToArray());
        }

        private static string[] Patterns(string key)
        {
            string spec = File.ReadAllText(Repo("harness", "scenarios", "RACE-1-setup-create-join.toml"));
            return SinglePlayerInertnessTests.Patterns(spec, key);
        }

        [Fact]
        public void EveryPattern_ReadsTheLinesTheGameWrites()
        {
            string text = Fly();
            string[] required = Patterns("required"), forbidden = Patterns("forbidden");
            Assert.Equal(21, required.Length);
            Assert.All(required, p => Assert.Matches(p, text));
            Assert.All(forbidden, p => Assert.DoesNotMatch(p, text));
            Assert.DoesNotContain(SharedPath, text);
        }

        /// <summary>What each kind of defect would write instead; every one turns the lane red.</summary>
        [Theory]
        [InlineData("race file before the player's", "(players/p_\\w+/player\\.cfg),race\\.cfg", "race.cfg,$1")]
        [InlineData("seat before the save", "wrote=save,(players/\\S+)", "wrote=$1,save")]
        [InlineData("start over writes a seat", "wrote=save late", "wrote=save,players/p_1/player.cfg late")]
        [InlineData("not a test game", "testGame=true", "testGame=false")]
        [InlineData("two on one look", "slot=2 look=2", "slot=2 look=1")]
        [InlineData("two at one site", "slot=3 look=3", "slot=2 look=3")]
        [InlineData("no mark in the scene", "Gate: race save .*slot=1 .*", "Gate: not a race save")]
        [InlineData("gate kept at the main menu", ".*Gate: cleared at main menu.*", "")]
        [InlineData("sites kept at the main menu", ".*Reconcile: scene=MAINMENU.*", "")]
        [InlineData("sites moved by the scene, not at the start", ".*Reconcile: scene=start-SPACECENTER.*", "")]
        [InlineData("sites moved again by the scene", "scene=SPACECENTER applied=(\\S+) wanted=\\1 action=Nothing", "scene=SPACECENTER applied=stock wanted=$1 action=Apply")]
        [InlineData("another player's home site", "wanted=(\\S+)/2 ", "wanted=$1/1 ")]
        [InlineData("a mark in the single-player save", "mark=false active=false reason=no-mark", "mark=true active=false reason=inert")]
        [InlineData("a recording", "count=0", "count=1")]
        [InlineData("nobody shares after the setup", "late=true", "late=false")]
        [InlineData("a taken name nobody shared under", "(reason=display-name-taken p_\\w+)", "$1 nothing-shared")]
        [InlineData("Ana's game forgets that it shared", "name=Ana look=0 lastSync=2\\S+", "name=Ana look=0 lastSync=none")]
        [InlineData("a fifth player let in", ".*reason=race-full.*", "")]
        [InlineData("a second race", ".*reason=folder-has-race.*", "")]
        [InlineData("a taken name", ".*reason=display-name-taken.*", "")]
        [InlineData("a taken look", ".*reason=look-taken.*", "")]
        [InlineData("a join with no race", ".*reason=folder-no-race.*", "")]
        [InlineData("another folder", "changed=false", "changed=true")]
        [InlineData("different mods", "modsExtra=none", "modsExtra=Mech")]
        public void ADefect_TurnsTheLaneRed(string defect, string line, string instead)
        {
            string text = Fly();
            string changed = Regex.Replace(text, line, instead);
            Assert.True(changed != text, defect + ": nothing to change");
            Assert.True(Patterns("required").Any(p => !Regex.IsMatch(changed, p)), defect + " passes the lane");
        }

        /// <summary>The first game of the lane, as its flight of 2026-12-23 wrote it.</summary>
        [Fact]
        public void TheSitesMoveAsTheGameStarts_AndTheSceneFindsThemThere()
        {
            Fly();
            string[] first = log.Where(l => l.Contains("Reconcile: ") && l.Contains("wanted=kerbin-equator-1/0")).Take(2).ToArray();
            Assert.EndsWith("[RaceSites] Reconcile: scene=start-SPACECENTER applied=stock wanted=kerbin-equator-1/0 action=Apply", first[0]);
            Assert.EndsWith("[RaceSites] Reconcile: scene=SPACECENTER applied=kerbin-equator-1/0 wanted=kerbin-equator-1/0 action=Nothing", first[1]);
        }

        [Fact]
        public void AnotherRaceOrPlayerOnTheWayBack_TurnsTheLaneRed()
        {
            string text = Fly();
            int back = text.IndexOf("MISSIONMARK label=race1-single", StringComparison.Ordinal);
            foreach (string prefix in new[] { "race_", "p_" })
            {
                string changed = text.Substring(0, back)
                    + Regex.Replace(text.Substring(back), prefix + "[0-9a-f]{32}", prefix + new string('0', 32));
                Assert.Contains(Patterns("required"), p => !Regex.IsMatch(changed, p));
            }
        }

        /// <summary>Each forbidden pattern, against a line the code writes when that happens.</summary>
        [Fact]
        public void EveryForbiddenPattern_ReadsItsOwnLine()
        {
            Fly();
            log.Clear();
            RaceLink link = RaceSessionTests.Link();

            // A setup that fails, by each of its three names.
            RaceJoinPlan join, startOver;
            string lastJoined = shared.Files.Keys.Last(k => k.EndsWith("/player.cfg", StringComparison.Ordinal)).Split('/')[1];
            foreach (string path in shared.Files.Keys.Where(k => k.Contains(lastJoined)).ToArray())
                shared.Files.Remove(path);
            Assert.Null(Join(new RaceJoinRequest { DisplayName = "Eve" }, "fresh-career-x", out join));
            string someone = shared.Files.Keys.First(k => k.StartsWith("players/", StringComparison.Ordinal)).Split('/')[1];
            Assert.Null(Join(new RaceJoinRequest { StartOverPlayerId = someone }, "fresh-career-y", out startOver));
            foreach (RaceSavePlan plan in new RaceSavePlan[] { RaceCreatePlanTests.Plan(), join, startOver })
                Assert.False(ParsekRaceSetup.Run(plan, new RaceSetupRunTests.FakeSave { FailAt = "mark" }, shared, out _));
            string undone = Forbidden("undone");
            Assert.Equal(3, log.Count(l => Regex.IsMatch(l, undone)));

            // The gate: a mark that is another one after the load, and one that does not read.
            MainMenu();
            Enter("fresh-career", null);
            var module = new ParsekRaceScenario();
            module.OnAwake();
            module.OnLoad(Mark(link));
            boot.DecideAtRequest(GameScenes.SPACECENTER, new ParsekRaceBoot.GameFacts
            {
                HasGame = true, RaceNode = Mark(link), ActiveGameMode = true, ParsekInert = true, SaveFolder = "fresh-career-x",
            });
            module.OnLoad(Mark(join.Link));
            var damaged = new ConfigNode("SCENARIO");
            damaged.AddValue("raceLinkFormat", "x");
            module.OnLoad(damaged);
            module.OnDestroy();

            // A race that does not say it is a test game, and one whose file is missing.
            Enter("fresh-career-x", link);
            RaceSites.CheckLoadedGame(SitesState.Stock, "SPACECENTER");
            Status(new Player { Plan = RaceCreatePlanTests.Plan(), Save = WithRace(RaceCreatePlanTests.Plan()) });
            Status(new Player { Plan = RaceCreatePlanTests.Plan(), Save = new RaceSetupRunTests.FakeSave() });
            ParsekLog.Info(Seam, "listhandles kind=" + TestCommandListHandles.KindToken(ListHandlesKind.Committed) + " count=2 truncated=false");
            ParsekLog.Error("Race", "anything");

            Assert.All(Patterns("forbidden"), p => Assert.Contains(log, l => Regex.IsMatch(l, p)));
            string testGame = Forbidden("testGame");
            Assert.Equal(2, log.Count(l => Regex.IsMatch(l, testGame)));
        }

        private static RaceSetupRunTests.FakeSave WithRace(RaceSavePlan plan)
        {
            var save = new RaceSetupRunTests.FakeSave();
            save.Folder.Files[RaceManifestCodec.RaceFileName] = plan.RaceFile;
            return save;
        }

        private static string Forbidden(string word)
        {
            return Patterns("forbidden").Single(p => p.Contains(word));
        }

        /// <summary>The two lines whose words are in the seam's appliers, which need the live game.</summary>
        [Fact]
        public void TheSeamsOwnWords_AreInItsSource()
        {
            foreach (string[] line in new[]
            {
                new[] { "ParsekTestCommandAddon.RaceSetup.cs", "\"racesetup rejected reason=\" + reject" },
                new[] { "ParsekTestCommandAddon.ListHandles.cs", "\"listhandles kind={0} count={1} truncated={2}{3}\"" },
            })
            {
                string file = Directory.GetFiles(Repo("Source", "Parsek"), line[0], SearchOption.AllDirectories).Single();
                Assert.Contains(line[1], File.ReadAllText(file));
            }
        }
    }
}
