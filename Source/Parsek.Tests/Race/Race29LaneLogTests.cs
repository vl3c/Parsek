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
    /// The lane RACE-29-gameplay-mods (multiplayer R1-28) before it flies: the refused load, the two refused
    /// creates, the game with three mods, a flight with a part of one and the join are played through the code that
    /// writes the lines in the game, and every pattern of the lane is matched against them.
    /// </summary>
    [Collection("Sequential")]
    public class Race29LaneLogTests : RaceLaneRig, IDisposable
    {
        private const string Lane = "RACE-29-gameplay-mods", Ana = "fresh-sandbox-a", Bob = "fresh-sandbox-b", Case = "mumech.MJ2.AR202";
        private const string RejectedLine = "racesetup rejected reason=";

        /// <summary>stock-minimal, as the automation has it.</summary>
        private static readonly List<RaceInstalledMod> Mods = new List<RaceInstalledMod>
        {
            new RaceInstalledMod { FolderName = "CommunityTechTree", Title = "Community Tech Tree", Version = "3.4.4", IsGameplay = true },
            new RaceInstalledMod { FolderName = "MechJeb2", Title = "MechJeb 2", Version = "2.14.3.0", IsGameplay = true, IsTestTool = true, Parts = 2 },
            new RaceInstalledMod { FolderName = "ProbesBeforeCrew", Title = "Probes Before Crew", Version = "2.93", IsGameplay = true },
        };

        public Race29LaneLogTests()
        {
            ParsekRaceContentGate.ResetForTesting();
            RaceContentTables.ExtraForTesting = SyntheticRaceContent.Table();
            RaceContentTables.ResetGamesForTesting();
            RaceModProbe.ReadForTesting = () => Mods;
            ContentProbe.ResetForTesting();
            ContentProbe.ReadForTesting = Seen;
            ContentProbe.ReadWorldForTesting = World;
        }

        void IDisposable.Dispose()
        {
            Dispose();
            ParsekRaceContentGate.ResetForTesting();
            RaceContentTables.ExtraForTesting = null;
            RaceContentTables.ResetGamesForTesting();
            RaceModProbe.ResetForTesting();
            ContentProbe.ResetForTesting();
        }

        /// <summary>The made-up install with the parts of the craft.</summary>
        private static RaceContentSeen Seen()
        {
            RaceContentSeen seen = SyntheticRaceContent.Seen();
            RaceContentTable shipped;
            Assert.True(RaceContentTables.TryGet(RaceContentTables.CurrentId, out shipped));
            foreach (KeyValuePair<string, string> body in shipped.Bodies)
                seen.Bodies[body.Key] = body.Value;
            RaceSeenPart box = seen.Parts.Single(p => p.FolderName == "MechJeb2");
            foreach (string name in new[] { Case, "mk1pod.v2", "solidBooster.sm.v2", "parachuteSingle" })
                seen.Parts.Add(new RaceSeenPart { Name = name, Title = name, Node = "start", Values = box.Values, FolderName = "MechJeb2" });
            return seen;
        }

        /// <summary>KSP's own physics and planets, as the shipped table has them.</summary>
        private static RaceWorldReading World()
        {
            RaceContentTable shipped;
            Assert.True(RaceContentTables.TryGet(RaceContentTables.CurrentId, out shipped));
            return shipped.World;
        }

        private static new RaceInstall Install()
        {
            RaceInstall install = RaceLaneRig.Install();
            install.Mods = Mods;
            install.ReadContent = Seen;
            install.ReadWorld = World;
            return install;
        }

        /// <summary>The seam's check before it leaves the loaded game, and the setup's own at the main menu.</summary>
        private static void CheckTwice(RaceSavePlan plan)
        {
            for (int i = 0; i < 2; i++)
                Assert.Null(RaceContentCheck.Ask(plan.Link.ContentTableId, ContentProbe.DiffFor(plan.Link, false), plan.Link.AllowUnscoredPlay, text => false));
        }

        private void RefuseTheLoad()
        {
            ConfigNode mark;
            RaceLink link = RaceOverlayTests.Link("sandbox/slot0", out mark);
            var game = new ParsekRaceBoot.GameFacts { HasGame = true, RaceNode = mark, ActiveGameMode = true, SaveFolder = "fresh-sandbox" };
            RaceContentTables.ExtraForTesting = RaceOverlays.Table();
            ParsekRaceContentGate.ArmForSeam();
            string reason = ParsekRaceBoot.RefuseStart(game, "SPACECENTER",
                asked => ParsekRaceContentGate.Judge(null, asked, false, true, null, new InMemoryRaceFolder(), null, out _));
            RaceContentTables.ExtraForTesting = SyntheticRaceContent.Table();
            Assert.NotNull(reason);
            ParsekLog.Warn("Race", "Race load refused: reason=" + reason + " path=MAINMENU->SPACECENTER save=fresh-sandbox");
        }

        private RaceCreatePlan Plan(string expected, params string[] mods)
        {
            RaceCreatePlan plan;
            string reason;
            RaceCreatePlan.TryBuild(new RaceCreateRequest
            {
                RaceName = "Mods", DisplayName = "Ana", SharedFolderPath = SharedPath, SaveName = Ana, PartSets = new string[0], TestGame = true,
                AllowUnscoredPlay = false, Mods = mods,
            }, Install(), out plan, out reason);
            Assert.Equal(expected, reason);
            if (reason != null)
                ParsekLog.Warn(Seam, RejectedLine + reason);
            return plan;
        }

        private string PlayLane()
        {
            RefuseTheLoad();
            Label("race29-host");
            Plan("mods-not-allowed Community Tech Tree, Probes Before Crew", new string[0]);
            Plan("mods-missing NearFutureSolar", "CommunityTechTree", "ProbesBeforeCrew", "NearFutureSolar");
            Label("race29-not-made");

            RaceCreatePlan create = Plan(null, "MechJeb2", "CommunityTechTree", "ProbesBeforeCrew");
            CheckTwice(create);
            Setup(create);
            Sync();
            Label("race29-made");

            Begin(inFlight: true);
            ParsekLog.Info(Seam, TestCommandEditorRoute.FormatLaunchCompleteLine("Uncounted Flea", 7, "LaunchPad", "PRELAUNCH", 4));
            Label("race29-on-pad");
            FramesFor(0.05);
            ParsekLog.Info(FactCapture.Tag, "Tool used in this flight: kind=" + ToolKind.CheatTeleport + " detail=none ut=40 rec=x");
            Label("race29-in-orbit");
            foreach (string id in new[] { "ReachedSpace", "Kerbin/Orbit" })
                ParsekLog.Info("GameStateRecorder", "Game state: MilestoneAchieved '" + id + "' (awaiting reward enrichment)");
            Recording flight = Fly(Case);
            Commit(flight);
            BookMilestones(flight.RecordingId, "ReachedSpace", "Kerbin/Orbit");
            Begin();
            Sync();
            ListHandles(ListHandlesKind.Board);
            Label("race29-flew");

            RaceContentTables.ResetGamesForTesting();
            RaceJoinView view;
            RaceJoinPlan join;
            string reason;
            Assert.True(RaceJoinView.TryRead(RaceSharedFolder.Open(SharedPath), out view, out reason), reason);
            Assert.True(RaceJoinPlan.TryBuild(new RaceJoinRequest { DisplayName = "Bob", SharedFolderPath = SharedPath, SaveName = Bob },
                view, Install(), n => false, out join, out reason), reason);
            CheckTwice(join);
            Setup(join);
            Sync();
            ListHandles(ListHandlesKind.Board);
            Label("race29-b-has-it");
            session.Sync.Stop();
            return string.Join("\n", log) + "\n";
        }

        /// <summary>It waits for the exchange's own second, so it is played once.</summary>
        private static string played;

        private string Played => played ?? (played = PlayLane());

        private static string[] Patterns(string key)
        {
            return SinglePlayerInertnessTests.Patterns(File.ReadAllText(Race1LaneLogTests.Repo("harness", "scenarios", Lane + ".toml")), key);
        }

        [Fact]
        public void EveryPattern_ReadsWhatTheGameWrites()
        {
            Assert.All(Patterns("required"), p => Assert.Matches(p, Played));
            Assert.All(Patterns("forbidden"), p => Assert.DoesNotMatch(p, Played));
        }

        /// <summary>What each kind of defect would write instead; every one turns the lane red.</summary>
        [Theory]
        [InlineData("the load is let in", ".*Race load refused.*\n", "")]
        [InlineData("the load is refused for something else", "reason=content-not-confirmed path", "reason=content-table-unknown path")]
        [InlineData("the mods passed over", " mods=differ", " mods=same")]
        [InlineData("the test tool keeps players out", "Community Tech Tree, Probes", "Community Tech Tree, MechJeb 2, Probes")]
        [InlineData("a game that leaves mods out is made", ".*racesetup rejected reason=mods-not-allowed.*\n", "")]
        [InlineData("a game with a mod nobody has is made", ".*racesetup rejected reason=mods-missing.*\n", "")]
        [InlineData("the table comes after the race file", "content\\.cfg,race\\.cfg", "race.cfg,content.cfg")]
        [InlineData("the creator differs from his own game", "result=pass (.*) differences=0", "result=warn $1 differences=3")]
        [InlineData("a mod is lost", " mods=3 ", " mods=2 ")]
        [InlineData("the player is told that it does not count", "(.*MISSIONMARK label=race29-in-orbit.*)", "[Race] Unscored flight warned: vessel=x\n$1")]
        [InlineData("the part marks the date", ":tool:CheatTeleport", ":tool:CheatTeleport:parts:mumech.MJ2.AR202")]
        [InlineData("Bob counts another way", " uncounted=0 ", " uncounted=1 ")]
        [InlineData("Bob is in a game with another table", "(b slot=1 [\\s\\S]*?contentTable=game-)[0-9a-f]{4}", "${1}0000")]
        public void ADefect_TurnsTheLaneRed(string defect, string line, string instead)
        {
            string changed = Regex.Replace(Played, line, instead);
            Assert.True(changed != Played, defect + ": nothing to change");
            Assert.True(Patterns("required").Any(p => !Regex.IsMatch(changed, p)) || Patterns("forbidden").Any(p => Regex.IsMatch(changed, p)),
                defect + " passes the lane");
        }

        [Fact]
        public void TheRejectedLine_IsTheSeams()
        {
            string path = Directory.GetFiles(Race1LaneLogTests.Repo("Source", "Parsek"), "ParsekTestCommandAddon.RaceSetup.cs", SearchOption.AllDirectories).Single();
            Assert.Contains("\"" + RejectedLine, SourceTextCache.ReadAllText(path));
        }
    }
}
