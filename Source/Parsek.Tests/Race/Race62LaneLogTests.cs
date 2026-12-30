using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Parsek.InGameTests;
using Parsek.TestCommands;
using Parsek.Tests.Generators;
using Xunit;

namespace Parsek.Tests.Race
{
    /// <summary>
    /// The lane RACE-62-planet-mod-game (multiplayer R7-17) before it flies: the refused load, the game with the planets of
    /// a mod, the orbit of one of them and the join are played through the code that writes the lines in the game. What only a
    /// running KSP writes has its texts looked up in the code.
    /// </summary>
    [Collection("Sequential")]
    public class Race62LaneLogTests : RaceLaneRig, IDisposable
    {
        private const string Lane = "RACE-62-planet-mod-game", Ana = "fresh-sandbox-a", Bob = "fresh-sandbox-b";

        private static readonly List<RaceInstalledMod> Mods = new List<RaceInstalledMod>
        {
            new RaceInstalledMod { FolderName = "CommunityTechTree", Title = "Community Tech Tree", Version = "3.4.4", IsGameplay = true },
            new RaceInstalledMod { FolderName = "MechJeb2", Title = "MechJeb 2", Version = "2.14.3.0", IsGameplay = true, IsTestTool = true, Parts = 2 },
            new RaceInstalledMod { FolderName = "OPM", Title = "Outer Planets Mod", Version = "2.2.12", IsGameplay = true },
        };

        public Race62LaneLogTests()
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

        private static RaceContentSeen Seen()
        {
            RaceContentSeen seen = SyntheticRaceContent.Seen();
            Install(seen, new RaceWorldReading());
            return seen;
        }

        private static RaceWorldReading World()
        {
            var world = new RaceWorldReading();
            Install(new RaceContentSeen(), world);
            return world;
        }

        /// <summary>KSP's own physics and planets, with Sarnus, a moon of it, and Eeloo as another one.</summary>
        private static void Install(RaceContentSeen seen, RaceWorldReading world)
        {
            RaceContentTable shipped;
            Assert.True(RaceContentTables.TryGet(RaceContentTables.CurrentId, out shipped));
            foreach (KeyValuePair<string, double[]> value in shipped.World.Physics)
                world.Physics.Add(value.Key, value.Value);
            foreach (KeyValuePair<string, double[]> planet in shipped.World.Planets)
            {
                world.Planets.Add(planet.Key, planet.Value);
                world.Places.Add(planet.Key, shipped.World.Places[planet.Key]);
                seen.Bodies[planet.Key] = shipped.Bodies[planet.Key];
            }
            LadderWorldsTests.Add(seen, world, "Sarnus", "Sun", 125798522368, 7, 580000, RacePlanetPlace.NoGround);
            LadderWorldsTests.Add(seen, world, "Hale", "Sarnus", 10488231, 8);
            LadderWorldsTests.Add(seen, world, "Eeloo", "Sarnus", 19105978, 8);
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
            RaceOverlayTests.Link("sandbox/slot0", out mark);
            var game = new ParsekRaceBoot.GameFacts { HasGame = true, RaceNode = mark, ActiveGameMode = true, SaveFolder = "fresh-sandbox" };
            RaceContentTables.ExtraForTesting = null;
            ParsekRaceContentGate.ArmForSeam();
            string reason = ParsekRaceBoot.RefuseStart(game, "SPACECENTER",
                asked => ParsekRaceContentGate.Judge(null, asked, true, true, null, new InMemoryRaceFolder(), null, out _));
            RaceContentTables.ExtraForTesting = SyntheticRaceContent.Table();
Assert.Equal("content-differs Eeloo's radius (280000, stock 210000, and 12 more). Hale is not in this game. Sarnus is not in this game. "
                + "All players need the same planets.", reason);
            ParsekLog.Warn("Race", "Race load refused: reason=" + reason + " path=MAINMENU->SPACECENTER save=fresh-sandbox");
        }

        private static void SitesAreRight()
        {
            SitesLaneReadings.Write(SitesLaneReadings.Rows[1], tolerance: 3.0, kopernicus: true);
        }

        private string PlayLane()
        {
            RefuseTheLoad();
            Label("race62-host");
            RaceCreatePlan create;
            string reason;
            Assert.True(RaceCreatePlan.TryBuild(new RaceCreateRequest
            {
                RaceName = "Planets", DisplayName = "Ana", SharedFolderPath = SharedPath, SaveName = Ana, PartSets = new string[0], TestGame = true,
                AllowUnscoredPlay = false,
            }, Install(), out create, out reason), reason);
            CheckTwice(create);
            Setup(create);
            Sync();
            Label("race62-made");

            Begin(inFlight: true);
            ParsekLog.Info(Seam, TestCommandEditorRoute.FormatLaunchCompleteLine("Uncounted Flea", 7, "LaunchPad", "PRELAUNCH", 4));
            Label("race62-on-pad");
            FramesFor(0.05);
            ParsekLog.Info(FactCapture.Tag, "Tool used in this flight: kind=" + ToolKind.CheatTeleport + " detail=none ut=40 rec=x");
            Label("race62-in-orbit");
            foreach (string id in new[] { "ReachedSpace", "Sarnus/Orbit" })
                ParsekLog.Info("GameStateRecorder", "Game state: MilestoneAchieved '" + id + "' (awaiting reward enrichment)");
            Recording flight = Fly();
            Commit(flight);
            BookMilestones(flight.RecordingId, "ReachedSpace", "Sarnus/Orbit");
            Begin();
            Sync();
            ListHandles(ListHandlesKind.Board);
            Label("race62-flew");

            RaceContentTables.ResetGamesForTesting();
            RaceJoinView view;
            RaceJoinPlan join;
            Assert.True(RaceJoinView.TryRead(RaceSharedFolder.Open(SharedPath), out view, out reason), reason);
            Assert.True(RaceJoinPlan.TryBuild(new RaceJoinRequest { DisplayName = "Bob", SharedFolderPath = SharedPath, SaveName = Bob },
                view, Install(), n => false, out join, out reason), reason);
            CheckTwice(join);
            Setup(join);
            Sync();
            ListHandles(ListHandlesKind.Board);
            SitesAreRight();
            double at = -(42.7 + SiteTable.Get(RaceFormat.SiteTableKerbinEquator1)[1].HeightAboveStockMeters);
            Race9LaneLogTests.Line("RaceSitesWorld.Move.cs", "RaceSites", "Space Center camera left: at=",
                at.ToString("F2", System.Globalization.CultureInfo.InvariantCulture), ", a mod put it at the site's height");
            Label("race62-b-has-it");
            ParsekLog.Info(Seam, TestCommandEditorRoute.FormatLaunchCompleteLine("Uncounted Flea", 7, "LaunchPad", "PRELAUNCH", 4));
            SitesAreRight();
            Label("race62-b-back");
            Cells();
            session.Sync.Stop();
            return string.Join("\n", log) + "\n";
        }

        private void Cells()
        {
            Race9LaneLogTests.Line("RaceSitesInGameTests.cs", "RaceSitesInGame", "CheckHome: slot=", "1", " cameraAboveSpaceCenter=", "459.00", " altitudeInitial=", "-111.70");
            foreach (string category in new[] { "RaceSites", "SpaceRace" })
                ParsekLog.Info(InGameTestRunner.BatchCompleteLogTag, InGameTestRunner.FormatBatchCompleteLine(
                    category == "RaceSites" ? 4 : 2, category == "RaceSites" ? 4 : 1, 0, category == "RaceSites" ? 0 : 1, category, "SPACECENTER"));
            const string ladder = "SpaceRaceInGameTests.cs", tag = "SpaceRaceInGame";
            Race9LaneLogTests.Line(ladder, tag, "LadderMembersExistInStock: rows=", "126", " found=", "160", " wrong=", "0", " absentBodies=", "0", " paid=", "160",
                " otherPay=", "9", " stockPay=", "false", " added=", "9", " changedBodies=", "1");
            RaceContentTable table;
            Assert.True(RaceContentTables.TryGet(links[Bob].ContentTableId, out table));
            foreach (LadderMilestone row in LadderWorlds.Rows(table))
                Race9LaneLogTests.Line(ladder, tag, "LadderMembersExistInStock: added ", row.Id, "=", row.Points.ToString());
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
        [InlineData("the load is only asked about", "result=refuse", "result=warn")]
        [InlineData("the planets are not named", "reason=content-differs .* path", "reason=content-not-confirmed path")]
        [InlineData("the creator differs from his own game", "result=pass (.*) differences=0", "result=warn $1 differences=3")]
        [InlineData("the game is made without the planets", "contentTable=game-[0-9a-f]+", "contentTable=race-content-1")]
        [InlineData("the added planet is no step of the game", ".*listhandles board row index=\\d+ id=Sarnus/Orbit.*\n", "")]
        [InlineData("Bob is in a game with another table", "(b slot=1 [\\s\\S]*?contentTable=game-)[0-9a-f]{4}", "${1}0000")]
        [InlineData("Bob's space center is off", "mismatches=0", "mismatches=2")]
        [InlineData("the space center stands where KSP has it, not Kopernicus", "lat=-0\\.0969099 lon=106\\.7396082 alt=111\\.798", "lat=-0.0917500 lon=106.7103150 alt=136.525")]
        [InlineData("the camera goes down twice", "Space Center camera left: at=.*", "Space Center camera lowered: by=69.0 to=-180.70 at=0.0,0.0,0.0 placed=True")]
        [InlineData("a step KSP does not have", " wrong=0 ", " wrong=7 ")]
        [InlineData("another count of points", "added Sarnus/Orbit=54", "added Sarnus/Orbit=19")]
        public void ADefect_TurnsTheLaneRed(string defect, string line, string instead)
        {
            string changed = Regex.Replace(Played, line, instead);
            Assert.True(changed != Played, defect + ": nothing to change");
            Assert.True(Patterns("required").Any(p => !Regex.IsMatch(changed, p)) || Patterns("forbidden").Any(p => Regex.IsMatch(changed, p)),
                defect + " passes the lane");
        }
    }
}
