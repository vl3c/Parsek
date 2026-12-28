using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Text.RegularExpressions;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The switch for the facts only a race reads (multiplayer R3E-06): what it logs, which loads
    /// arm and disarm it, and that no load can leave it disarmed in a running race because the
    /// save-scoped reset came after the arm.
    /// </summary>
    [Collection("Sequential")]
    public class FactCaptureTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();

        public FactCaptureTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekGameModeGate.ResetForTesting();
            ParsekGameModeGate.ModeOverrideForTesting = Game.Modes.CAREER;
            RaceGate.Clear(out _);
            FactCapture.ArmForLoadedSave(false, "test");
            FactCapture.ResetForTesting();
            ParsekLog.TestSinkForTesting = line => logLines.Add(line);
        }

        public void Dispose()
        {
            RaceGate.Clear(out _);
            ParsekRaceBoot.ReconcileSession(false);
            FactCapture.ResetForTesting();
            ParsekGameModeGate.ResetForTesting();
            ParsekLog.ResetTestOverrides();
        }

        /// <summary>The switch's own lines since the last call.</summary>
        private string[] Lines()
        {
            string[] lines = logLines.Where(l => l.Contains("[FactCapture]"))
                .Select(l => l.Substring(l.IndexOf("[FactCapture]", StringComparison.Ordinal))).ToArray();
            logLines.Clear();
            return lines;
        }

        // ------------------------------------------------------------------ the switch

        [Fact]
        public void ItStartsDisarmed()
        {
            // No initializer at all, so the value before any load is the CLR's false.
            Assert.Null(typeof(FactCapture).TypeInitializer);
            Assert.False(FactCapture.Armed);
        }

        [Fact]
        public void ArmingAndDisarming_LogOnce_AndARepeatLogsNothing()
        {
            FactCapture.ArmForLoadedSave(false, "no-mark");
            Assert.False(FactCapture.Armed);
            Assert.Empty(Lines());

            FactCapture.ArmForLoadedSave(true, "race");
            Assert.True(FactCapture.Armed);
            Assert.Equal(new[] { "[FactCapture] Armed: reason=race" }, Lines());
            FactCapture.ArmForLoadedSave(true, "race again");
            Assert.True(FactCapture.Armed);
            Assert.Empty(Lines());

            FactCapture.ArmForLoadedSave(false, "no-mark");
            Assert.False(FactCapture.Armed);
            Assert.Equal(new[] { "[FactCapture] Disarmed: reason=no-mark" }, Lines());
            FactCapture.ArmForLoadedSave(false, null);
            Assert.Empty(Lines());
        }

        [Fact]
        public void TheSaveScopedReset_Disarms()
        {
            FactCapture.ArmForLoadedSave(true, "race");
            Lines();
            ParsekScenario.ResetSaveScopedSessionState("save-file");
            Assert.False(FactCapture.Armed);
            Assert.Equal(new[] { "[FactCapture] Disarmed: reason=save-scoped-reset:save-file" }, Lines());
        }

        // ------------------------------------------------------------------ the loads

        private static ParsekRaceBoot.GameFacts Facts(bool race, bool inert = false)
        {
            return new ParsekRaceBoot.GameFacts
            {
                HasGame = true, RaceNode = race ? RaceLinkCodecTests.BuildLinkNode() : null,
                ActiveGameMode = true, ParsekInert = inert, SaveFolder = "save",
            };
        }

        /// <param name="facts">The save's race facts say that test tools ran in it.</param>
        private static ParsekRaceScenario LoadRaceModule(bool facts = false)
        {
            var scenario = new ParsekRaceScenario();
            scenario.OnAwake();
            ConfigNode node = RaceLinkCodecTests.BuildLinkNode();
            if (facts)
                node.AddNode("RACE_FACTS").AddValue("testTooling", "True");
            scenario.OnLoad(node);
            return scenario;
        }

        private static string FactsIn(ParsekRaceScenario scenario)
        {
            var saved = new ConfigNode("SCENARIO");
            scenario.OnSave(saved);
            return saved.GetNode("RACE_FACTS")?.GetValue("testTooling");
        }

        /// <summary>The race host's pass one frame after a load.</summary>
        private static void AfterLoad(ParsekRaceBoot.GameFacts game)
        {
            ParsekRaceBoot.ApplyAfterLoad(ParsekRaceBoot.DecideFor(game), "FLIGHT");
            ParsekRaceBoot.ReconcileSession(false);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void AColdLoadOfARace_EndsArmed_WhicheverModuleTheSaveNamesFirst(bool raceModuleFirst)
        {
            if (raceModuleFirst)
                LoadRaceModule();
            ParsekScenario.ResetSaveScopedSessionState("boot");
            if (!raceModuleFirst)
                LoadRaceModule();
            RaceSession session = RaceSession.Current;
            AfterLoad(Facts(race: true));
            Assert.True(FactCapture.Armed);
            // The session the module opened stays, so the arm cannot hang on a new one.
            Assert.NotNull(session);
            Assert.Same(session, RaceSession.Current);
        }

        [Fact]
        public void ARevertOrQuickloadInARace_StaysArmed_AndLogsNothing()
        {
            LoadRaceModule();
            AfterLoad(Facts(race: true));
            Lines();
            // Neither runs the save-scoped reset: only the scene is asked for and loaded again.
            new ParsekRaceBoot().DecideAtRequest(GameScenes.FLIGHT, Facts(race: true));
            Assert.True(FactCapture.Armed);
            LoadRaceModule();
            AfterLoad(Facts(race: true));
            Assert.True(FactCapture.Armed);
            Assert.Empty(Lines());
        }

        [Fact]
        public void ASinglePlayerSaveLoadedAfterARace_IsDisarmed_WithNoResetOfItsOwn()
        {
            LoadRaceModule();
            Lines();
            // A game Parsek stays out of (a backup folder's, a mission) returns from
            // ParsekScenario.OnLoad before the reset, and a single-player save has no race module.
            new ParsekRaceBoot().DecideAtRequest(GameScenes.SPACECENTER, Facts(race: false));
            AfterLoad(Facts(race: false));
            Assert.False(FactCapture.Armed);
            Assert.Equal(new[] { "[FactCapture] Disarmed: reason=no-mark" }, Lines());
        }

        [Fact]
        public void TheMainMenu_Disarms()
        {
            LoadRaceModule();
            Lines();
            new ParsekRaceBoot().DecideAtRequest(GameScenes.MAINMENU, default(ParsekRaceBoot.GameFacts));
            Assert.False(FactCapture.Armed);
            Assert.Equal(new[] { "[FactCapture] Disarmed: reason=no-mark" }, Lines());
        }

        [Fact]
        public void ARaceSaveParsekIsOffIn_IsDisarmed_AndArmedAgainWhenParsekIsBack()
        {
            LoadRaceModule();
            Lines();
            AfterLoad(Facts(race: true, inert: true));
            Assert.True(RaceGate.HasRaceMark);
            Assert.False(FactCapture.Armed);
            AfterLoad(Facts(race: true));
            Assert.True(FactCapture.Armed);
            Assert.Equal(new[]
            {
                "[FactCapture] Disarmed: reason=inert",
                "[FactCapture] Armed: reason=race",
            }, Lines());
        }

        // ------------------------------------------------------------------ the test-tooling mark

        [Fact]
        public void TestTooling_MarksARaceSaveOnce_AndNothingElse()
        {
            FactCapture.NoteTestTooling("autorun");
            Assert.False(FactCapture.TestToolingUsed);
            Assert.Empty(Lines());

            FactCapture.ArmForLoadedSave(true, "race");
            Assert.False(FactCapture.TestToolingUsed);
            FactCapture.NoteTestTooling("autorun");
            FactCapture.NoteTestTooling("in-game-tests");
            Assert.True(FactCapture.TestToolingUsed);
            Assert.Equal(new[]
            {
                "[FactCapture] Armed: reason=race",
                "[FactCapture] Test tooling ran in this save: first=autorun",
            }, Lines());
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void TheSeamArmedBeforeTheSaveLoads_StillMarksIt_WhicheverModuleTheSaveNamesFirst(bool raceModuleFirst)
        {
            FactCapture.NoteCommandSeamArmed();
            Assert.False(FactCapture.TestToolingUsed);
            if (raceModuleFirst)
                LoadRaceModule();
            ParsekScenario.ResetSaveScopedSessionState("boot");
            if (!raceModuleFirst)
                LoadRaceModule();
            AfterLoad(Facts(race: true));
            Assert.True(FactCapture.Armed);
            Assert.True(FactCapture.TestToolingUsed);
            Assert.Equal("[FactCapture] Test tooling ran in this save: first=command-seam", Lines().Last());

            // The next race save of the same game process is marked the same way.
            ParsekScenario.ResetSaveScopedSessionState("save-file");
            Assert.False(FactCapture.TestToolingUsed);
            AfterLoad(Facts(race: true));
            Assert.True(FactCapture.TestToolingUsed);
        }

        [Fact]
        public void TheSeamArmed_MarksNoSinglePlayerSave()
        {
            FactCapture.NoteCommandSeamArmed();
            ParsekScenario.ResetSaveScopedSessionState("boot");
            AfterLoad(Facts(race: false));
            Assert.False(FactCapture.TestToolingUsed);
            Assert.Empty(Lines());
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void ABatchThatLoadsARaceSave_MarksIt_AndOneThatEndedBeforeDoesNot(bool running)
        {
            FactCapture.NoteTestBatchStarted(FactCapture.TestRunnerTool, () => running);
            ParsekScenario.ResetSaveScopedSessionState("save-file");
            LoadRaceModule();
            AfterLoad(Facts(race: true));
            Assert.Equal(running, FactCapture.TestToolingUsed);
            Assert.Equal(running ? new List<string> { "in-game-tests" } : null, FactCapture.LiveTestTooling());
        }

        [Fact]
        public void TheMark_OutlivesAMomentWithParsekOff_InTheSameSave()
        {
            LoadRaceModule();
            AfterLoad(Facts(race: true));
            FactCapture.NoteTestTooling("in-game-tests");
            AfterLoad(Facts(race: true, inert: true));
            AfterLoad(Facts(race: true));
            Assert.True(FactCapture.TestToolingUsed);
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void ASaveInWhichTestToolsRan_IsStillMarkedInALaterGame_WhicheverModuleTheSaveNamesFirst(bool raceModuleFirst)
        {
            ParsekRaceScenario scenario = null;
            if (raceModuleFirst)
                scenario = LoadRaceModule(facts: true);
            ParsekScenario.ResetSaveScopedSessionState("boot");
            if (!raceModuleFirst)
                scenario = LoadRaceModule(facts: true);
            // Saved between the load and the host's pass.
            Assert.Equal("True", FactsIn(scenario));
            AfterLoad(Facts(race: true));
            Assert.True(FactCapture.TestToolingUsed);
            Assert.True(ParsekRaceBoot.TestToolingUsed);
            Assert.Null(FactCapture.LiveTestTooling());
            Assert.Equal("True", FactsIn(scenario));
        }

        [Fact]
        public void ARewindToBeforeTheTestToolsRan_KeepsTheMark_AndAColdLoadOfThatSaveDoesNot()
        {
            LoadRaceModule(facts: true);
            AfterLoad(Facts(race: true));
            ParsekRaceScenario rewound = LoadRaceModule();
            AfterLoad(Facts(race: true));
            Assert.True(FactCapture.TestToolingUsed);
            Assert.Equal("True", FactsIn(rewound));

            ParsekScenario.ResetSaveScopedSessionState("save-file");
            ParsekRaceScenario older = LoadRaceModule();
            AfterLoad(Facts(race: true));
            Assert.False(FactCapture.TestToolingUsed);
            Assert.False(ParsekRaceBoot.TestToolingUsed);
            Assert.Null(FactsIn(older));
        }

        // ------------------------------------------------------------------ what the install differs in

        private static string Differs()
        {
            return string.Join(" ", new[]
            {
                FactCapture.ContentTreeDiffers ? "tree" : null, FactCapture.ContentPhysicsDiffers ? "physics" : null,
                FactCapture.ContentPlanetsDiffer ? "planets" : null, FactCapture.ContentModsDiffer ? "mods" : null,
                FactCapture.ChangedPartNames != null ? string.Join(",", FactCapture.ChangedPartNames.OrderBy(n => n, StringComparer.Ordinal)) : null,
            }.Where(s => s != null));
        }

        [Fact]
        public void WhatTheInstallDiffersIn_IsOfARaceSaveAlone_SaidWholeEachTime_AndGoesWithTheSwitch()
        {
            FactCapture.NoteContentDiffers(true, true, true, true, new[] { "rtg" });
            Assert.Equal("", Differs());
            Assert.Empty(Lines());

            FactCapture.ArmForLoadedSave(true, "race");
            Lines();
            FactCapture.NoteContentDiffers(false, false, false, false, new string[0]);
            Assert.Null(FactCapture.ChangedPartNames);
            Assert.Empty(Lines());
            FactCapture.NoteContentDiffers(true, false, true, false, new[] { "rtg", "adapter:Solid" });
            Assert.Equal("tree planets adapter:Solid,rtg", Differs());
            FactCapture.NoteContentDiffers(true, false, true, false, new[] { "adapter:Solid", "rtg" });
            Assert.Equal(new[] { "[FactCapture] Install differs from the race: tree=True physics=False planets=True mods=False changedParts=2" }, Lines());
            FactCapture.NoteContentDiffers(false, true, false, true, null);
            Assert.Equal("physics mods", Differs());
            FactCapture.NoteContentDiffers(true, true, true, true, new[] { "rtg" });
            FactCapture.ArmForLoadedSave(false, "no-mark");
            Assert.Equal("", Differs());
        }

        [Fact]
        public void TheRaceHost_SaysWhatTheInstallDiffersIn_AfterTheLoad_AndTheResetForgetsIt()
        {
            RaceContentTables.ExtraForTesting = Generators.SyntheticRaceContent.Table();
            RaceContentSeen install = Generators.SyntheticRaceContent.Seen();
            install.Nodes.RemoveAt(0);
            install.Parts.Single(p => p.Name == "rtg").Values = install.Parts.Single(p => p.Name == "probeCore").Values;
            RaceWorldReading world = Generators.SyntheticRaceContent.World();
            ContentProbe.ResetForTesting();
            ContentProbe.ReadForTesting = () => install;
            ContentProbe.ReadWorldForTesting = () => world;
            RaceModProbe.ReadForTesting = () => new List<RaceInstalledMod>();
            HighLogic.fetch = BackgroundRecorderCharacterizationSupport.Alive<HighLogic>();
            var game = (Game)FormatterServices.GetUninitializedObject(typeof(Game));
            game.Parameters = (GameParameters)FormatterServices.GetUninitializedObject(typeof(GameParameters));
            game.Parameters.Difficulty = new GameParameters.DifficultyParams();
            HighLogic.CurrentGame = game;
            // A loaded game's settings are read through GameParameters, whose type initializer fails outside KSP.
            ParsekSettings.CurrentOverrideForTesting = new ParsekSettings();
            try
            {
                ConfigNode mark = RaceLinkCodecTests.BuildLinkNode();
                mark.AddValue(RaceLinkCodec.KeyContentTableId, Generators.SyntheticRaceContent.TableId);
                ParsekRaceBoot.GameFacts race = Facts(race: true);
                race.RaceNode = mark;
                ParsekScenario.ResetSaveScopedSessionState("boot");
                AfterLoad(race);
                Assert.Equal("tree rtg", Differs());
                Assert.Equal("tree,parts", ParsekRaceBoot.ContentDiffers());

                // A scene later the session is kept, and the physics settings are asked for again.
                double atRace = world.Physics["KerbalCrewMass"][0];
                world.Physics["KerbalCrewMass"][0] = 2;
                AfterLoad(race);
                Assert.Equal("tree physics rtg", Differs());
                Assert.Equal("tree,physics,parts", ParsekRaceBoot.ContentDiffers());

                // Within a scene a flight asks. The whole is read at the first look and when a setting moved.
                var settings = new double[] { 1, 2 };
                ParsekRaceBoot.ReadSettingsForTesting = () => settings;
                world.Physics["KerbalCrewMass"][0] = atRace;
                FactCapture.InstallContentLook(null);
                FactCapture.LookAtContentAgain();
                Assert.Equal("tree physics rtg", Differs());
                FactCapture.InstallContentLook(ParsekRaceBoot.LookAtContentAgain);
                FactCapture.LookAtContentAgain();
                Assert.Equal("tree rtg", Differs());
                world.Physics["KerbalCrewMass"][0] = 2;
                FactCapture.LookAtContentAgain();
                Assert.Equal("tree rtg", Differs());
                settings = new double[] { 1, 3 };
                FactCapture.LookAtContentAgain();
                Assert.Equal("tree physics rtg", Differs());

                ParsekScenario.ResetSaveScopedSessionState("save-file");
                Assert.Equal("", Differs());
                Assert.Null(ParsekRaceBoot.ContentDiffers());
                AfterLoad(Facts(race: true));
                Assert.Equal("", Differs());
            }
            finally
            {
                ParsekSettings.CurrentOverrideForTesting = null;
                HighLogic.fetch = null;
                ContentProbe.ResetForTesting();
                RaceModProbe.ResetForTesting();
                FactCapture.InstallContentLook(null);
                ParsekRaceBoot.ReadSettingsForTesting = null;
                RaceContentTables.ExtraForTesting = null;
            }
        }

        // ------------------------------------------------------------------ the save's dated marks

        private const string Research = FactCapture.ResearchUnderOtherTree;

        private static string Marks()
        {
            return string.Join(" ", FactCapture.SaveMarks().Select(m =>
                m.Kind + "/" + m.Detail + "@" + m.UT.ToString("R", System.Globalization.CultureInfo.InvariantCulture)));
        }

        [Fact]
        public void ASaveMark_IsKeptOncePerKindAndDetail_AtItsFirstDate_InARaceSaveAlone()
        {
            FactCapture.NoteSaveMark(Research, "start", 5);
            Assert.Equal("", Marks());
            Assert.Empty(Lines());

            FactCapture.ArmForLoadedSave(true, "race");
            Lines();
            FactCapture.NoteSaveMark(Research, "start", 50.5);
            FactCapture.NoteSaveMark(Research, "start", 60);
            FactCapture.NoteSaveMark(Research, "aviation", 7);
            FactCapture.NoteSaveMark(Research, "heavy", double.NaN);
            FactCapture.NoteSaveMark(Research, null, 1);
            FactCapture.NoteSaveMark(null, "start", 1);
            Assert.Equal(Research + "/aviation@7 " + Research + "/start@50.5", Marks());
            Assert.Equal(new[]
            {
                "[FactCapture] Save marked: kind=" + Research + " detail=start ut=50.5",
                "[FactCapture] Save marked: kind=" + Research + " detail=aviation ut=7",
            }, Lines());
            FactCapture.NoteSaveMark(Research, "start", 6);
            Assert.Equal(Research + "/start@6 " + Research + "/aviation@7", Marks());

            // Of the save, not of the switch.
            FactCapture.ArmForLoadedSave(false, "inert");
            Assert.Equal(2, FactCapture.SaveMarks().Count);
            ParsekScenario.ResetSaveScopedSessionState("save-file");
            Assert.Empty(FactCapture.SaveMarks());
        }

        private static ParsekRaceScenario LoadMarked(string detail, double ut)
        {
            var scenario = new ParsekRaceScenario();
            scenario.OnAwake();
            ConfigNode node = RaceLinkCodecTests.BuildLinkNode();
            ConfigNode mark = node.AddNode("RACE_FACTS").AddNode("SAVE_MARK");
            mark.AddValue("kind", Research);
            mark.AddValue("detail", detail);
            mark.AddValue("ut", ut);
            scenario.OnLoad(node);
            return scenario;
        }

        private static string MarksIn(ParsekRaceScenario scenario)
        {
            var saved = new ConfigNode("SCENARIO");
            scenario.OnSave(saved);
            return string.Join(" ", (saved.GetNode("RACE_FACTS")?.GetNodes("SAVE_MARK") ?? new ConfigNode[0])
                .Select(m => m.GetValue("detail") + "@" + m.GetValue("ut")));
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void TheMarksOfASave_AreKnownAfterAColdLoad_WhicheverModuleTheSaveNamesFirst(bool raceModuleFirst)
        {
            ParsekRaceScenario scenario = null;
            if (raceModuleFirst)
                scenario = LoadMarked("start", 12.5);
            ParsekScenario.ResetSaveScopedSessionState("boot");
            if (!raceModuleFirst)
                scenario = LoadMarked("start", 12.5);
            Assert.Equal("start@12.5", MarksIn(scenario));
            AfterLoad(Facts(race: true));
            Assert.Equal(Research + "/start@12.5", Marks());
            Assert.Equal("start@12.5", MarksIn(scenario));
        }

        /// <summary>Through the race scenario node and back, whichever half forgets it first.</summary>
        [Fact]
        public void WhatADebugButtonCompleted_IsSaved_AndKnownAfterTheLoad()
        {
            var scenario = new ParsekRaceScenario();
            scenario.OnAwake();
            scenario.OnLoad(RaceLinkCodecTests.BuildLinkNode());
            AfterLoad(Facts(race: true));
            Assert.True(FactCapture.NoteDebugCompletion("Mun/Orbit", 0.1 + 0.2));
            Assert.False(FactCapture.NoteDebugCompletion("Mun/Orbit", 0.1 + 0.2));
            Assert.False(FactCapture.NoteDebugCompletion("", 5));
            Assert.False(FactCapture.NoteDebugCompletion("Mun/Orbit", double.NaN));
            var saved = new ConfigNode("SCENARIO");
            scenario.OnSave(saved);

            ParsekScenario.ResetSaveScopedSessionState("save-file");
            Assert.Empty(FactCapture.DebugCompletions());
            Assert.False(FactCapture.NoteDebugCompletion("Mun/Flyby", 5));
            var loaded = new ParsekRaceScenario();
            loaded.OnAwake();
            loaded.OnLoad(saved);
            AfterLoad(Facts(race: true));
            DebugCompletion kept = Assert.Single(FactCapture.DebugCompletions());
            Assert.Equal("Mun/Orbit", kept.MilestoneId);
            Assert.Equal(0.1 + 0.2, kept.UT);
        }

        [Fact]
        public void TheListOfDebugCompletions_HasAnEnd()
        {
            FactCapture.ArmForLoadedSave(true, "race");
            for (int i = 0; i < FactCapture.MaxDebugCompletions; i++)
                Assert.True(FactCapture.NoteDebugCompletion("Mun/Orbit", i));
            Assert.False(FactCapture.NoteDebugCompletion("Mun/Orbit", -1));
            Assert.Equal(FactCapture.MaxDebugCompletions, FactCapture.DebugCompletions().Count);
        }

        [Fact]
        public void AMark_StaysThroughARewindToBeforeIt_AndAColdLoadOfThatSaveHasItNot()
        {
            LoadMarked("start", 12.5);
            AfterLoad(Facts(race: true));
            FactCapture.NoteSaveMark(Research, "aviation", 40);
            ParsekRaceScenario rewound = LoadMarked("start", 20);
            AfterLoad(Facts(race: true));
            Assert.Equal(new[] { "start@12.5", "aviation@40" }, MarksIn(rewound).Split(' '));
            Assert.Equal(new[] { "start", "aviation" }, ParsekRaceBoot.SaveMarks().Select(m => m.Detail));

            ParsekScenario.ResetSaveScopedSessionState("save-file");
            ParsekRaceScenario older = LoadRaceModule();
            AfterLoad(Facts(race: true));
            Assert.Empty(ParsekRaceBoot.SaveMarks());
            Assert.Equal("", MarksIn(older));
        }

        /// <summary>After the check for a success, in the one handler of a node opened in the game, and before it is told whether science was paid.</summary>
        [Fact]
        public void ANodeBoughtUnderAnotherTree_MarksTheSave()
        {
            string handler = Collapse(Body(Prepared("GameActions/GameStateRecorder.Handlers.cs"),
                "private void OnTechResearched(GameEvents.HostTargetAction<RDTech, RDTech.OperationResult> data)"));
            int mark = handler.IndexOf("if (FactCapture.ContentTreeDiffers) FactCapture.NoteSaveMark("
                + "FactCapture.ResearchUnderOtherTree, techId, ut);", StringComparison.Ordinal);
            Assert.True(mark > handler.IndexOf("if (IsReplayingActions)", StringComparison.Ordinal));
            Assert.True(mark > handler.IndexOf("data.target != RDTech.OperationResult.Successful", StringComparison.Ordinal));
            Assert.True(mark < handler.IndexOf("CaptureTechResearch(techId", StringComparison.Ordinal));
        }

        // ------------------------------------------------------------------ the order in the source

        private const string Boot = "Controllers/ParsekRaceBoot.cs";
        private const string Arm = "FactCapture.ArmForLoadedSave(";

        [Fact]
        public void TheArmFollowsTheSaveScopedReset_OnEveryLoadPath()
        {
            // The reset runs once, inside OnLoad itself and never on a later frame: OnLoad is void.
            string onLoad = Body(Prepared("Controllers/ParsekScenario.cs"),
                "public override void OnLoad(ConfigNode node)");
            Assert.Equal(1, Occurrences(onLoad, "ResetSaveScopedSessionState("));
            Assert.DoesNotContain(Arm, onLoad);
            Assert.Contains(Arm + "false,", Body(Prepared("Controllers/ParsekScenario.SessionReset.cs"),
                "internal static void ResetSaveScopedSessionState(string reason)"));

            // The host's pass is the one place after every load, whichever module loaded first: it
            // is started for every scene but the main menu and waits a frame before it reads.
            string boot = Prepared(Boot);
            Assert.Contains("if (scene != GameScenes.MAINMENU) StartCoroutine(DecideWhenLoaded(scene, requestSerial));",
                Collapse(Body(boot, "private void HandleLevelLoaded(GameScenes scene)")));
            string whenLoaded = Body(boot, "private IEnumerator DecideWhenLoaded(GameScenes scene, int serial)");
            int yield = whenLoaded.IndexOf("yield return null;", StringComparison.Ordinal);
            int reconcile = whenLoaded.IndexOf("ReconcileSession(false);", StringComparison.Ordinal);
            Assert.True(yield >= 0 && yield < reconcile,
                "fact capture gate: the pass after the load waits a frame, then reconciles");

            // Before every way out, and before the branch for a race that is not active.
            string session = Body(boot, "internal static RaceSession ReconcileSession(bool fresh)");
            int arm = session.IndexOf(Arm + "RaceGate.IsRaceActive,", StringComparison.Ordinal);
            Assert.True(arm >= 0 && arm < session.IndexOf("if (", StringComparison.Ordinal)
                && arm < session.IndexOf("return ", StringComparison.Ordinal),
                "fact capture gate: ReconcileSession arms before anything can leave it");
        }

        [Fact]
        public void OnlyTheResetAndTheRaceHostSetTheSwitch()
        {
            string root = SourceRoot();
            var callers = new List<string>();
            foreach (string path in Directory.EnumerateDirectories(root)
                .Where(d => !new[] { "bin", "obj" }.Contains(Path.GetFileName(d)))
                .SelectMany(d => Directory.EnumerateFiles(d, "*.cs", SearchOption.AllDirectories)))
            {
                string raw = SourceTextCache.ReadAllText(path);
                if (!raw.Contains("ArmForLoadedSave") || Path.GetFileName(path) == "FactCapture.cs")
                    continue;
                int calls = Occurrences(SourceScanText.StripCommentsAndMaskLiterals(raw), "ArmForLoadedSave");
                callers.Add(Path.GetFileName(path) + ":" + calls);
            }
            callers.Sort(StringComparer.Ordinal);
            Assert.Equal(new[] { "ParsekRaceBoot.cs:1", "ParsekScenario.SessionReset.cs:1" }, callers);
        }

        private static string SourceRoot()
        {
            return Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
                "..", "..", "..", "..", "..", "Source", "Parsek"));
        }

        private static string Prepared(string relPath)
        {
            string path = Path.Combine(SourceRoot(), relPath.Replace('/', Path.DirectorySeparatorChar));
            // ParsekScenario.cs reads as the joined class text with OnLoad's flow methods inlined;
            // its partials read as themselves.
            return SourceScanText.StripCommentsAndMaskLiterals(ParsekScenarioSourceFiles.ReadText(path));
        }

        private static string Body(string prepared, string signature)
        {
            int at = prepared.IndexOf(signature, StringComparison.Ordinal);
            Assert.True(at >= 0, "method not found: " + signature);
            return SourceScanText.BraceMatchedBlock(prepared, prepared.IndexOf('{', at));
        }

        private static int Occurrences(string text, string needle)
        {
            return Regex.Matches(text, Regex.Escape(needle)).Count;
        }

        private static string Collapse(string text)
        {
            return Regex.Replace(text, @"\s+", " ");
        }
    }
}
