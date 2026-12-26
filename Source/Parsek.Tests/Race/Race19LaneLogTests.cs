using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Parsek.TestCommands;
using Parsek.Tests.Generators;
using Xunit;

namespace Parsek.Tests.Race
{
    /// <summary>
    /// The lane RACE-19-setup-screens (multiplayer T-43) before it flies. Its steps are read from the
    /// spec and played through the code that writes the log lines: the seam's own parse, find and
    /// check of a page, the forms and texts behind the pages, the setup itself, the search for saves.
    /// Only the windows are made up, from the same texts. A reworded page or line is red here, not
    /// on a flight.
    /// </summary>
    [Collection("Sequential")]
    public class Race19LaneLogTests : IDisposable
    {
        private const string Seam = "TestCommands", RunSave = "fresh-career", SharedPath = "C:\\Sync\\Race";

        private readonly List<string> log = new List<string>();
        private readonly InMemoryRaceFolder shared = new InMemoryRaceFolder();
        private readonly string saves = Path.Combine(Path.GetTempPath(), "parsek-race19-" + Guid.NewGuid().ToString("N"));

        public Race19LaneLogTests()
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
            if (Directory.Exists(saves))
                Directory.Delete(saves, true);
        }

        // ------------------------------------------------------------------ the spec

        private static string Repo(params string[] path)
        {
            return Path.Combine(new[] { AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", ".." }.Concat(path).ToArray());
        }

        private static readonly string Spec = File.ReadAllText(Repo("harness", "scenarios", "RACE-19-setup-screens.toml"));

        private sealed class Step
        {
            internal string Cmd, Expect;
            internal readonly Dictionary<string, string> Args = new Dictionary<string, string>();

            internal string Arg(string key)
            {
                string value;
                return Args.TryGetValue(key, out value) ? value : null;
            }
        }

        private static List<Step> Steps()
        {
            var steps = new List<Step>();
            foreach (Match line in Regex.Matches(Spec, "^  \\{ (?:cmd|harness) = \"(\\w+)\"(?:, args = \\{ (.*?) \\})?(?:, expect = \"(\\w+)\")?.*\\},\\r?$", RegexOptions.Multiline))
            {
                var step = new Step { Cmd = line.Groups[1].Value, Expect = line.Groups[3].Value };
                foreach (Match arg in Regex.Matches(line.Groups[2].Value, "(\\w+)\\s*= \"([^\"]*)\""))
                    step.Args[arg.Groups[1].Value] = arg.Groups[2].Value.Replace("${runSave}", RunSave).Replace("${raceShared}", SharedPath);
                steps.Add(step);
            }
            return steps;
        }

        private static string[] Patterns(string key)
        {
            return SinglePlayerInertnessTests.Patterns(Spec, key);
        }

        // ------------------------------------------------------------------ the game the lane drives

        /// <summary>The lane's saves, the window that stands, and what the player typed.</summary>
        private sealed class Game19
        {
            internal readonly Dictionary<string, InMemoryRaceFolder> Files = new Dictionary<string, InMemoryRaceFolder>();
            internal readonly Dictionary<string, RaceLink> Links = new Dictionary<string, RaceLink> { { RunSave, null } };
            internal readonly ParsekRaceBoot Boot = new ParsekRaceBoot();
            internal string Page = TestCommandUiSetup.PageClosed, Save, Answer = "", NewerIn, NewFolder = "";
            internal bool Multiplayer, Runs;
            /// <summary>Each picture and what stands when it is taken.</summary>
            internal readonly List<KeyValuePair<string, string>> Pictures = new List<KeyValuePair<string, string>>();
            internal string Mode = "";
            /// <summary>Parsek's windows that are open; a scene starts with none (<c>ParsekKSC.showUI</c> is false in each).</summary>
            internal readonly HashSet<string> Windows = new HashSet<string>();
            internal RaceSetupForm Create;
            internal RaceJoinForm Join;
            internal RaceSaveScan Scan;
            internal RaceSaveRow Picked;
            internal DateTime Now = RaceCreatePlanTests.Now;
        }

        private static ConfigNode Mark(RaceLink link)
        {
            var node = new ConfigNode("SCENARIO");
            RaceLinkCodec.Write(node, link);
            return node;
        }

        private static RaceInstall Install(Game19 game)
        {
            game.Now = game.Now.AddSeconds(12);
            RaceInstall install = RaceCreatePlanTests.Install();
            install.UtcNow = game.Now;
            return install;
        }

        private static void ToMenu(Game19 game)
        {
            RaceSession.Current?.Detach();
            game.Runs = false;
            game.Windows.Clear();
            game.Boot.DecideAtRequest(GameScenes.MAINMENU, default(ParsekRaceBoot.GameFacts));
        }

        private static void Enter(Game19 game, string save)
        {
            RaceLink link = game.Links[save];
            var facts = new ParsekRaceBoot.GameFacts
            {
                HasGame = true, RaceNode = link != null ? Mark(link) : null, ActiveGameMode = true, SaveFolder = save,
            };
            game.Boot.DecideAtRequest(GameScenes.SPACECENTER, facts);
            ParsekRaceBoot.ApplyAfterLoad(ParsekRaceBoot.DecideFor(facts), "SPACECENTER");
            game.Save = save;
            game.Runs = true;
            game.Windows.Clear();
            if (link != null)
                RaceSession.Open(link, game.Files[save]).Attach();
        }

        private void Start(Game19 game, RaceSavePlan plan)
        {
            var save = new RaceSetupRunTests.FakeSave();
            game.Files[plan.SaveName] = save.Folder;
            game.Links[plan.SaveName] = plan.Link;
            save.BeforeStart = () => Enter(game, plan.SaveName);
            string reason;
            Assert.True(ParsekRaceSetup.Run(plan, save, shared, out reason), reason);
        }

        /// <summary>The saves on disk, for the game's own search.</summary>
        private void WriteSaves(Game19 game)
        {
            string newer = File.ReadAllText(Repo("harness", "lib", "raceoverlay.py")).Replace("\r\n", "\n");
            newer = Regex.Match(newer, "NEWER_RACE_NODE: Tuple\\[str, \\.\\.\\.\\] = \\((.*?)\\)\\n", RegexOptions.Singleline).Groups[1].Value
                .Replace("\" + RACE_SCENARIO_NAME", RaceFormat.ScenarioModuleName + "\"");
            newer = string.Join("\n", Regex.Matches(newer, "\"([^\"]*)\"").Cast<Match>().Select(m => "\t" + m.Groups[1].Value.Replace("\\t", "\t")));
            foreach (string save in game.Links.Keys)
            {
                RaceLink link = game.Links[save];
                string directory = Path.Combine(saves, save), scenario = "";
                if (link != null)
                    scenario = "\tSCENARIO\n\t{\n\t\tname = " + RaceFormat.ScenarioModuleName + "\n"
                        + string.Concat(Mark(link).values.Cast<ConfigNode.Value>().Select(v => "\t\t" + v.name + " = " + v.value + "\n")) + "\t}\n";
                else if (game.NewerIn == save)
                    scenario = newer + "\n";
                Directory.CreateDirectory(directory);
                File.WriteAllText(Path.Combine(directory, "persistent.sfs"), "GAME\n{\n" + scenario + "}\n");
                string race = Path.Combine(directory, "Parsek", "Race");
                if (Directory.Exists(race))
                    Directory.Delete(race, true);
                if (link == null)
                    continue;
                foreach (KeyValuePair<string, byte[]> file in game.Files[save].Files)
                {
                    string path = Path.Combine(race, file.Key.Replace('/', Path.DirectorySeparatorChar));
                    Directory.CreateDirectory(Path.GetDirectoryName(path));
                    File.WriteAllBytes(path, file.Value);
                }
            }
        }

        // ------------------------------------------------------------------ the pages

        private static UiSetupPart Part(UiSetupPartKind kind, string label, bool live = true, bool on = false, string value = null)
        {
            return new UiSetupPart { Kind = kind, Label = TestCommandUiSetup.Clean(label), Live = live, On = on, Value = value };
        }

        private static UiSetupSight Sight(Game19 game)
        {
            Func<string, UiSetupPart> text = t => Part(UiSetupPartKind.Text, t), button = t => Part(UiSetupPartKind.Button, t);
            Func<string, string, UiSetupPart> field = (label, value) => Part(UiSetupPartKind.Field, label, value: value);
            var parts = new List<UiSetupPart>();
            switch (game.Page)
            {
                case "StartNew":
                    parts.AddRange(new[] { Part(UiSetupPartKind.Choice, "Singleplayer", on: !game.Multiplayer),
                        Part(UiSetupPartKind.Choice, "Multiplayer", on: game.Multiplayer), button("Cancel"), button("Next") });
                    break;
                case "Multiplayer":
                    parts.AddRange(new[] { button("Create a game"), button("Join a game"), button("Continue a game"), button("Back"), button("Cancel") });
                    break;
                case "CreateGame":
                    parts.AddRange(new[] { field("Name of the game:", game.Create.RaceName), field("Your name:", game.Create.DisplayName),
                        field("Shared folder:", game.Create.SharedFolder), button("Check"), text(game.Answer),
                        button("Back"), button("Cancel"), button("Next") });
                    break;
                case "CreateMods":
                    Assert.Empty(game.Create.Mods);
                    parts.AddRange(new[] { text(RaceSetupText.NoGameplayMods),
                        Part(UiSetupPartKind.Choice, RaceSetupText.OthersUnscored, on: game.Create.AllowUnscoredPlay),
                        Part(UiSetupPartKind.Choice, RaceSetupText.OthersRefused, on: !game.Create.AllowUnscoredPlay), button("Back"), button("Cancel"), button("Next") });
                    break;
                case "CreateRules":
                    parts.AddRange(new[] { Part(UiSetupPartKind.Choice, "No retakes", on: game.Create.NoRetakes),
                        Part(UiSetupPartKind.Choice, RaceSetupText.TeleportSwitch, on: game.Create.AllowTeleportTest),
                        text(RaceSetupText.DaysOf(GameCalendar.StockKerbin)), button("Back"), button("Cancel"), button("Create") });
                    break;
                case "JoinFolder":
                    parts.AddRange(new[] { field("Shared folder:", game.Join.SharedFolder), button("Check"), text(game.Answer),
                        button("Back"), button("Cancel"), button("Next") });
                    break;
                case "JoinSeat":
                    parts.AddRange(new[] { text(game.Join.GameName), text(game.Join.Rules(mode => mode)), field("Your name:", game.Join.DisplayName) });
                    for (int look = 0; look < RaceLookTable.LookCount; look++)
                    {
                        string owner = game.Join.WhoHasLook(look);
                        parts.Add(Part(UiSetupPartKind.Choice, "Suit " + look + (owner == null ? "" : "\n" + owner + " has it"),
                            owner == null, look == game.Join.Look));
                    }
                    parts.AddRange(new[] { button("Check again"), button("Back"), button("Cancel"), Part(UiSetupPartKind.Button, "Join", game.Join.CanJoin) });
                    parts.AddRange(game.Join.Players.Select(p => button(p.DisplayName)));
                    break;
                case "Continue":
                    parts.AddRange(game.Scan.Rows.Select(row => Part(UiSetupPartKind.Choice, row.Title + "\n"
                        + RaceSetupDialog.DetailLine(row, mode => mode) + "\n" + RaceSetupDialog.DateLine(row), row.Loads, row == game.Picked)));
                    parts.AddRange(new[] { button("Back"), button("Cancel"), Part(UiSetupPartKind.Button, "Load", game.Picked != null) });
                    break;
                case "ChangeFolder":
                    parts.AddRange(new[] { field("Shared folder:", game.NewFolder), button("Check"), button("Cancel"), button("Save") });
                    break;
                case "ChangePlayer":
                    parts.AddRange(new[] { field("Your name:", RaceSession.Current.DisplayName), button("Cancel"), button("Save") });
                    break;
            }
            bool closed = game.Page == TestCommandUiSetup.PageClosed, stock = game.Page == TestCommandUiSetup.PageStock;
            return new UiSetupSight
            {
                Page = game.Page, Windows = closed ? 0 : 1, OurLock = !closed && !stock, StockLock = stock, GameRuns = game.Runs, Parts = parts,
            };
        }

        /// <summary>What the page does with it, by the code behind the page.</summary>
        private void Act(Game19 game, UiSetupRequest request)
        {
            string reason, problem, was = game.Page, on = request.From ?? request.Label;
            if (request.Act == UiSetupAct.Escape || on == "Cancel")
                game.Page = TestCommandUiSetup.PageClosed;
            else if (request.Act == UiSetupAct.Open)
                Open(game, on);
            else if (request.Act == UiSetupAct.Type)
            {
                bool folder = on == "Shared folder:";
                if (was == "CreateGame" && folder) game.Create.SharedFolder = request.Text;
                else if (was == "CreateGame" && on == "Your name:") game.Create.DisplayName = request.Text;
                else if (was == "CreateGame") game.Create.RaceName = request.Text;
                else if (was == "ChangeFolder") game.NewFolder = request.Text;
                else if (folder) game.Join.SharedFolder = request.Text;
                else game.Join.DisplayName = request.Text;
            }
            else if (request.Act == UiSetupAct.Pick)
            {
                if (was == "StartNew") game.Multiplayer = on == "Multiplayer";
                else if (was == "CreateRules") game.Create.NoRetakes = true;
                else game.Picked = game.Scan.Rows.Single(r => (r.Title + " " + RaceSetupDialog.DetailLine(r, m => m)).Contains(on));
            }
            else if (request.Act == UiSetupAct.Press)
            {
                RaceCreateRequest create = null;
                RaceCreatePlan plan = null;
                switch (was + " " + on)
                {
                    case "StartNew Next": game.Page = game.Multiplayer ? "Multiplayer" : TestCommandUiSetup.PageStock; break;
                    case "Multiplayer Back": game.Page = "StartNew"; break;
                    case "Multiplayer Create a game": game.Page = "CreateGame"; break;
                    case "Multiplayer Join a game": game.Page = "JoinFolder"; break;
                    case "Multiplayer Continue a game":
                        WriteSaves(game);
                        game.Scan = new RaceSaveScan(saves, folder => folder == SharedPath);
                        while (!game.Scan.Done)
                            game.Scan.ReadNext();
                        while (game.Scan.AsksFolders)
                            game.Scan.AskNextFolder();
                        game.Picked = RaceSaveListing.FirstToOffer(game.Scan.Rows);
                        game.Page = "Continue";
                        break;
                    case "CreateGame Check":
                    case "CreateGame Next":
                    case "CreateRules Create":
                        Assert.True(game.Create.TryRequest(out create, out problem), problem);
                        bool ok = RaceCreatePlan.TryBuild(create, Install(game), out plan, out reason);
                        if (ok)
                            reason = RaceFolderCheck.CheckForCreate(shared, SharedPath.Length);
                        game.Answer = reason != null ? RaceSetupText.ForReason(reason) : RaceSetupText.FolderReady + " " + RaceSetupText.Ends(null);
                        if (reason != null || on == "Check")
                            break;
                        game.Page = on == "Next" ? "CreateMods" : TestCommandUiSetup.PageClosed;
                        if (on == "Create")
                            Start(game, plan);
                        break;
                    case "CreateMods Next": Assert.Null(game.Create.ModsProblem()); game.Page = "CreateRules"; break;
                    case "CreateMods Back": game.Page = "CreateGame"; break;
                    case "CreateRules Back": game.Page = "CreateMods"; break;
                    case "JoinFolder Check":
                    case "JoinFolder Next":
                    case "JoinSeat Join":
                        RaceJoinView view;
                        RaceJoinPlan join;
                        Assert.True(RaceJoinView.TryRead(shared, out view, out reason), reason);
                        game.Join.Show(view, Install(game));
                        game.Answer = RaceSetupText.PlayersFound(game.Join.PlayersFound);
                        if (on == "Next")
                            game.Page = "JoinSeat";
                        if (on != "Join")
                            break;
                        Assert.True(RaceJoinPlan.TryBuild(game.Join.Request(), view, Install(game), n => false, out join, out reason), reason);
                        game.Page = TestCommandUiSetup.PageClosed;
                        Start(game, join);
                        break;
                    case "Continue Load":
                        ParsekLog.Info("Race", "Continue: save=" + game.Picked.Save + " raceId=" + game.Picked.RaceId);
                        game.Page = TestCommandUiSetup.PageClosed;
                        Enter(game, game.Picked.Save);
                        break;
                    case "ChangeFolder Check": break;
                    case "ChangeFolder Save":
                        Assert.True(RacePlayerSettings.TrySetFolder(RaceSession.Current, game.NewFolder, false, game.Files[game.Save], p => shared, out reason), reason);
                        game.Page = TestCommandUiSetup.PageClosed;
                        break;
                    default: throw new InvalidOperationException("the lane presses " + on + " on " + was);
                }
            }
        }

        private void Open(Game19 game, string from)
        {
            if (from == TestCommandUiSetup.FromStartNew)
            {
                Assert.False(game.Runs);
                game.Page = "StartNew";
                game.Multiplayer = false;
                game.Create = new RaceSetupForm(RaceCreatePlanTests.Install().PartSets, RaceCreatePlanTests.Install().Mods);
                game.Join = new RaceJoinForm();
                game.Answer = "";
                return;
            }
            SettingsRaceButton button = from == TestCommandUiSetup.FromCheck ? SettingsRaceButton.Check
                : from == TestCommandUiSetup.FromSync ? SettingsRaceButton.SyncNow
                : from == TestCommandUiSetup.FromFolder ? SettingsRaceButton.ChangeFolder : SettingsRaceButton.ChangePlayer;
            Assert.Null(SettingsRaceSection.WhyGreyed(RaceSession.Current, button));
            if (button == SettingsRaceButton.SyncNow)
            {
                SettingsRaceSection.Press(RaceSession.Current, button);
                return;
            }
            if (button != SettingsRaceButton.ChangeFolder)
                RacePlayerSettings.CheckOwnFolder(RaceSession.Current, p => shared);
            game.Page = button == SettingsRaceButton.Check ? TestCommandUiSetup.PageClosed : button.ToString();
        }

        private static string Shown(string key)
        {
            RaceSession session = RaceSession.Current;
            return key == TestCommandUiWindowState.RaceFolderKey ? (session.HasFolder ? "set" : "none")
                : key == TestCommandUiWindowState.RaceStatusKey ? RaceSettingsText.Status(session.HasFolder, session.FolderSeen)
                : key == TestCommandUiWindowState.RaceSyncKey ? RaceSettingsText.Sync(
                    new RaceSyncReport { LookedAt = DateTime.UtcNow, Outcome = SyncOutcome.Unchanged, Share = ShareState.UpToDate }, DateTime.UtcNow)
                : "You: " + RaceText.TypedName(session.DisplayName);
        }

        /// <summary>The whole lane, step by step as the spec has it.</summary>
        private string Fly(IEnumerable<Step> steps = null)
        {
            return Fly(steps, out _);
        }

        private string Fly(IEnumerable<Step> steps, out Game19 game)
        {
            log.Clear();
            shared.Files.Clear();
            game = new Game19();
            ToMenu(game);
            foreach (Step step in steps ?? Steps())
            {
                switch (step.Cmd)
                {
                    case "LoadGame":
                        Enter(game, step.Arg("save"));
                        break;
                    case "ExitToMainMenu":
                        Assert.True(game.Runs);
                        ParsekLog.Info(Seam, "exittomainmenu driving scene-exit dest=MAINMENU from=SPACECENTER persisted=true save=" + game.Save);
                        ToMenu(game);
                        break;
                    case "raceSave":
                        Assert.False(game.Runs);
                        if (step.Arg("op") == "newer")
                            game.NewerIn = step.Arg("save");
                        else
                            Assert.True(game.Files[step.Arg("save")].Files.Remove("race.cfg") & game.Files[step.Arg("save")].Files.Remove("local.cfg"));
                        break;
                    case "RaceCommand":
                        ParsekLog.Info(Seam, TestCommandRaceCommand.FormatLine(TestCommandRaceCommand.BuildStatusPayload(RaceGate.HasRaceMark,
                            RaceGate.IsRaceActive, RaceGate.CurrentReason, RaceGate.CurrentLink, RaceSession.Current,
                            RaceSession.Current.Runtime.ReadStatus(shared), ParsekRaceBoot.OwnDisclosure(0))));
                        break;
                    case "MissionMark":
                        ParsekLog.Info(Seam, TestCommandMissionMark.FormatMarkMessage(step.Arg("label"), 12.5));
                        break;
                    case "CaptureScreenshot":
                        Assert.True(TestCommandCaptureScreenshot.IsValidLabel(step.Arg("label")), step.Arg("label"));
                        game.Pictures.Add(new KeyValuePair<string, string>(step.Arg("label"),
                            game.Page != TestCommandUiSetup.PageClosed ? game.Page
                                : game.Windows.Contains(TestCommandUiAction.SettingsWindow) ? "Settings " + game.Mode : "nothing"));
                        break;
                    case "UiAction":
                        if (step.Arg("op") == "setup")
                            SetupStep(game, step);
                        else if (step.Arg("op") == "complexity")
                            game.Mode = step.Arg("mode");
                        else if (step.Arg("op") == "state" && !TestCommandUiWindowState.IsReadOnlyKey(step.Arg("key")))
                        {
                            Assert.True(game.Windows.Contains(step.Arg("window")), step.Arg("window") + " is not open");
                            Assert.True(TestCommandUiWindowState.TryResolveKey(step.Arg("window"), step.Arg("key"), out _, out string refused), refused);
                            Assert.True(TestCommandUiWindowState.TryParseScrollOffset(step.Arg("value"), out _, out refused), refused);
                        }
                        else if (step.Arg("op") == "state")
                        {
                            Assert.True(game.Windows.Contains(step.Arg("window")), step.Arg("window") + " is not open");
                            string key = step.Arg("key"), after = Shown(key);
                            Assert.Equal(step.Arg("value"), after);
                            ParsekLog.Info(Seam, "uiaction state window=settings key=" + key + " want=" + after + " after=" + after + " changed=false frames=1");
                        }
                        else
                        {
                            Assert.Equal("open", step.Arg("op"));
                            string window = step.Arg("window");
                            game.Windows.Add(window);
                            // What the seam asks of a window it just opened, before it answers OK.
                            Assert.True(TestCommandUiAction.SettleChecksHostShowUi(UiActionOp.Open));
                            Assert.False(TestCommandUiAction.SettleRefusedForHiddenHost(window, game.Windows.Contains(TestCommandUiAction.MainWindow)),
                                window + ": " + TestCommandUiAction.WindowHostHiddenReason);
                        }
                        break;
                    default:
                        Assert.Equal("FlushAndQuit", step.Cmd);
                        break;
                }
            }
            return string.Join("\n", log) + "\n";
        }

        private void SetupStep(Game19 game, Step step)
        {
            UiSetupRequest request;
            string reason;
            Assert.True(TestCommandUiSetup.TryParse(step.Arg, out request, out reason), reason);
            UiSetupSight sight = Sight(game);
            bool finds = request.Label == null || TestCommandUiSetup.TryFind(sight, request, out _, out reason);
            Assert.True(finds == (step.Expect == "OK"), request.Label + " on " + game.Page + ": " + reason);
            if (!finds)
            {
                ParsekLog.Warn(Seam, TestCommandUiSetup.FormatRejected(request, sight.Page, reason));
                return;
            }
            Act(game, request);
            sight = Sight(game);
            string problem;
            Assert.True(TestCommandUiSetup.IsOver(sight, request.Then, TestCommandUiSetup.SettleFrames, 1.0, out problem));
            Assert.True(problem == null, request.Label + ": " + problem + " page=" + sight.Page);
            ParsekLog.Info(Seam, TestCommandUiSetup.FormatLine(request, TestCommandUiSetup.BuildPayload(request, sight), null, 5));
        }

        // ------------------------------------------------------------------ the lane's patterns

        [Fact]
        public void EveryPattern_ReadsTheLinesTheGameWrites()
        {
            Assert.Equal(Regex.Matches(Spec, "^  \\{ ", RegexOptions.Multiline).Count, Steps().Count);
            string text = Fly();
            string[] required = Patterns("required"), forbidden = Patterns("forbidden");
            Assert.Equal(18, required.Length);
            Assert.All(required, p => Assert.Matches(p, text));
            Assert.All(forbidden, p => Assert.DoesNotMatch(p, text));
            Assert.DoesNotContain(SharedPath, text);
        }

        /// <summary>The pictures are for a person and prove nothing here, but each page is on one, and no two share a name.</summary>
        [Fact]
        public void EveryPageAndBothModesOfSettings_AreOnAPicture()
        {
            Fly(null, out Game19 game);
            Assert.Equal(game.Pictures.Count, game.Pictures.Select(p => p.Key).Distinct().Count());
            string[] seen = game.Pictures.Select(p => p.Value).Distinct().ToArray();
            foreach (string page in new[] { "StartNew", "Multiplayer", "CreateGame", "CreateMods", "CreateRules", "JoinFolder", "JoinSeat", "Continue",
                "ChangeFolder", "ChangePlayer", "Settings advanced", "Settings basic" })
                Assert.Contains(page, seen);
            Assert.DoesNotContain("nothing", seen);
            Assert.DoesNotContain(Patterns("required").Concat(Patterns("forbidden")), p => p.Contains("r19-") || p.Contains("capturescreenshot"));
        }

        /// <summary>Settings opens in two loads of the Space Center, and each needs Parsek's main window first.</summary>
        [Fact]
        public void SettingsWithoutTheMainWindow_IsRefused()
        {
            List<Step> all = Steps();
            Step[] main = all.Where(s => s.Arg("op") == "open" && s.Arg("window") == "main").ToArray();
            Assert.Equal(2, main.Length);
            foreach (Step step in main)
            {
                var refused = Assert.ThrowsAny<Xunit.Sdk.XunitException>(() => { Fly(all.Where(s => s != step)); });
                Assert.Contains(TestCommandUiAction.WindowHostHiddenReason, refused.Message);
            }
        }

        /// <summary>What each kind of defect would write instead; every one turns the lane red.</summary>
        [Theory]
        [InlineData("a test game", "(race\\.cfg) testGame=false", "$1 testGame=true")]
        [InlineData("the race file before the player's", "(players/p_\\w+/player\\.cfg),race\\.cfg", "race.cfg,$1")]
        [InlineData("a lock left by Cancel", "(on=\\[Cancel\\] then=Closed page=Closed) lock=false", "$1 lock=true")]
        [InlineData("a lock left by Escape", "(act=escape then=Closed page=Closed) lock=false", "$1 lock=true")]
        [InlineData("our lock under stock's window", "(page=StockNewGame) lock=false", "$1 lock=true")]
        [InlineData("a lock in the started game", "(then=Game page=Closed) lock=false", "$1 lock=true")]
        [InlineData("a page left out", ".*then=CreateMods page=CreateMods .*", "")]
        [InlineData("the missing folder is not said", "Type the whole path of the folder", "Something is wrong")]
        [InlineData("the switch is forgotten", "No retakes\\|Allow", "Allow")]
        [InlineData("the rule is not told", " No retakes\\.", "")]
        [InlineData("a taken suit is offered", ".*on=\\[Rita has it\\].*", "")]
        [InlineData("the look is given twice", "slot=1 look=1", "slot=1 look=0")]
        [InlineData("the newer save loads", "loads=False", "loads=True")]
        [InlineData("the newer save can be picked", ".*on=\\[Made by a newer Parsek\\.\\].*", "")]
        [InlineData("the save without files is picked", "picked=\\[[^\\]\\n]*You play as Rita\\.[^\\]\\n]*\\]", "picked=[fresh-career - Sam / Some of its multiplayer files are missing.]")]
        [InlineData("missing files are not told", "note=\\[Some of its[^\\]]*\\]", "note=[]")]
        [InlineData("the folder is not taken", ".*Folder changed: .*", "")]
        [InlineData("Sync now does nothing", ".*Sync now requested.*", "")]
        [InlineData("the name is lost", "folder=missing name=Sam", "folder=missing name=")]
        public void ADefect_TurnsTheLaneRed(string defect, string line, string instead)
        {
            string text = Fly();
            string changed = Regex.Replace(text, line, instead);
            Assert.True(changed != text, defect + ": nothing to change");
            Assert.True(Patterns("required").Any(p => !Regex.IsMatch(changed, p)), defect + " passes the lane");
        }

        [Fact]
        public void AnotherRaceOrPlayerOnTheWayBack_TurnsTheLaneRed()
        {
            string text = Fly();
            int back = text.IndexOf("MISSIONMARK label=race19-sam ", StringComparison.Ordinal);
            foreach (string prefix in new[] { "race_", "p_" })
            {
                string changed = text.Substring(0, back)
                    + Regex.Replace(text.Substring(back), prefix + "[0-9a-f]{32}", prefix + new string('0', 32));
                Assert.Contains(Patterns("required"), p => !Regex.IsMatch(changed, p));
            }
        }

        [Fact]
        public void EveryForbiddenPattern_ReadsItsOwnLine()
        {
            Fly();
            log.Clear();
            RaceSession.Current?.Detach();
            shared.Files.Clear();
            RaceCreatePlan plan;
            string reason;
            Assert.True(RaceCreatePlan.TryBuild(new RaceCreateRequest
            {
                RaceName = "Mun or Bust", DisplayName = "Ana", SharedFolderPath = SharedPath, PartSets = new string[0], TestGame = true,
            }, RaceCreatePlanTests.Install(), out plan, out reason), reason);
            Assert.False(ParsekRaceSetup.Run(plan, new RaceSetupRunTests.FakeSave { FailAt = "mark" }, shared, out _));
            var game = new Game19();
            Start(game, plan);
            ParsekLog.Info(Seam, TestCommandRaceCommand.FormatLine(TestCommandRaceCommand.BuildStatusPayload(true, true, RaceGate.CurrentReason,
                RaceGate.CurrentLink, RaceSession.Current, RaceSession.Current.Runtime.ReadStatus(shared), ParsekRaceBoot.OwnDisclosure(0))));
            ToMenu(game);
            Enter(game, RunSave);
            var module = new ParsekRaceScenario();
            module.OnAwake();
            module.OnLoad(Mark(plan.Link));
            new ParsekRaceBoot().DecideAtRequest(GameScenes.SPACECENTER, new ParsekRaceBoot.GameFacts
            {
                HasGame = true, RaceNode = Mark(plan.Link), ActiveGameMode = true, ParsekInert = true, SaveFolder = "x",
            });
            module.OnDestroy();
            ParsekLog.Error("Race", "Continue: the save did not open: anything");
            ParsekLog.Warn(Seam, TestCommandUiSetup.FormatRejected(new UiSetupRequest { Act = UiSetupAct.Press, Label = "Next" },
                "StartNew", TestCommandUiSetup.NotFoundReason));
            Assert.All(Patterns("forbidden"), p => Assert.Contains(log, l => Regex.IsMatch(l, p)));
        }

        /// <summary>The made-up windows above say what the real ones do: every text the lane uses is in their source.</summary>
        [Fact]
        public void EveryTextTheLaneUses_IsOnItsPage()
        {
            string pages = string.Join("\n", Directory.GetFiles(Repo("Source", "Parsek", "UI"), "RaceSetupDialog*.cs").Select(File.ReadAllText));
            string[] labels = Steps().Select(s => s.Arg("setupLabel")).Where(l => l != null).Distinct().ToArray();
            // The texts with a name in them, the note of a save, stock's Cancel and a save's title.
            string[] built = { "Rita has it", "You play as Rita.", "Made by a newer Parsek.", "Cancel", RunSave + " - Sam" };
            Assert.All(labels.Except(built), label => Assert.Contains("\"" + label + "\"", pages));
            Assert.Contains("owner + \" has it\"", pages);
            Assert.StartsWith("Made by a newer Parsek.", RaceSaveListing.NoteNewer);
        }

        [Fact]
        public void TheWordsOfTheAppliers_AreInTheirSource()
        {
            foreach (string[] line in new[]
            {
                new[] { "ParsekRaceMenu.cs", "\"Continue: save=\" + save.Save + \" raceId=\" + save.RaceId" },
                new[] { "ParsekRaceMenu.cs", "\"Continue: the save did not open: \"" },
                new[] { "ParsekTestCommandAddon.ExitToMainMenu.cs", "\"exittomainmenu driving scene-exit dest=MAINMENU from=SPACECENTER persisted=true \"" },
                new[] { "ParsekTestCommandAddon.UiWindowState.cs", "$\"uiaction state window={pending.Window} \"" },
                new[] { "ParsekTestCommandAddon.UiWindowState.cs", "$\"key={pending.StateKey} want={pending.StateWant} after={after} \"" },
            })
            {
                string file = Directory.GetFiles(Repo("Source", "Parsek"), line[0], SearchOption.AllDirectories).Single();
                Assert.Contains(line[1], File.ReadAllText(file));
            }
        }
    }
}
