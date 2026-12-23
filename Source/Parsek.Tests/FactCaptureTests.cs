using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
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
            Assert.True(RaceInstallFacts.ReadRunning().TestTooling);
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
            Assert.False(RaceInstallFacts.ReadRunning().TestTooling);
            Assert.Null(FactsIn(older));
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
