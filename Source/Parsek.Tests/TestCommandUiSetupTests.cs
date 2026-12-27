using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.TestCommands;
using Parsek.Tests.Generators;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// <c>UiAction op=setup</c> (multiplayer T-43): what it accepts, how it finds a control, when a step
    /// is over and what it says. The applier is flown by the lane RACE-19-setup-screens.
    /// </summary>
    public class TestCommandUiSetupTests
    {
        private static UiSetupRequest Parse(out string reason, params string[] args)
        {
            UiSetupRequest request;
            Assert.Equal(TestCommandUiSetup.TryParse(key => args.Where(a => a.StartsWith(key + "=", StringComparison.Ordinal))
                .Select(a => a.Substring(key.Length + 1)).FirstOrDefault(), out request, out reason), reason == null);
            return request;
        }

        [Theory]
        [InlineData("setupAct=open setupFrom=startNew setupThen=StartNew")]
        [InlineData("setupAct=read")]
        [InlineData("setupAct=type setupLabel=x setupText=y")]
        [InlineData("setupAct=type setupLabel=x setupText=")]
        [InlineData("setupAct=pick setupLabel=x")]
        [InlineData("setupAct=press setupLabel=x setupThen=Game")]
        [InlineData("setupAct=escape setupThen=Closed")]
        public void AWholeStepIsAccepted(string step)
        {
            string reason;
            Assert.NotNull(Parse(out reason, step.Split(' ')));
            Assert.Null(reason);
        }

        [Theory]
        [InlineData("", "setup-act-arg-invalid")]
        [InlineData("setupAct=Open", "setup-act-arg-invalid")]
        [InlineData("setupAct=open", "setup-arg-missing setupFrom")]
        [InlineData("setupAct=open setupFrom=start", "setup-from-arg-invalid")]
        [InlineData("setupAct=press", "setup-arg-missing setupLabel")]
        [InlineData("setupAct=type setupLabel=x", "setup-arg-missing setupText")]
        [InlineData("setupAct=press setupLabel=x setupText=y", "setup-arg-unused setupText")]
        [InlineData("setupAct=read setupLabel=x", "setup-arg-unused setupLabel")]
        [InlineData("setupAct=escape setupFrom=startNew", "setup-arg-unused setupFrom")]
        [InlineData("setupAct=read setupThen=closed", "setup-then-arg-invalid")]
        public void AStepThatCannotBeMeantIsRejected(string step, string expected)
        {
            string reason;
            Assert.Null(Parse(out reason, step.Split(' ')));
            Assert.Equal(expected, reason);
        }

        [Fact]
        public void TheActTokensAreInTheOrderOfTheActs()
        {
            Assert.Equal(Enum.GetNames(typeof(UiSetupAct)).Select(n => n.ToLowerInvariant()), TestCommandUiSetup.ActTokens);
        }

        [Theory]
        [InlineData("ParsekRaceSetupCreateGame", "CreateGame")]
        [InlineData("CreateNewGame", "StockNewGame")]
        [InlineData("SaveOverwrite", null)]
        [InlineData(null, null)]
        public void APageIsKnownByTheNameOfItsWindow(string popup, string page)
        {
            Assert.Equal(page, TestCommandUiSetup.PageOf(popup));
            Assert.True(page == null || TestCommandUiSetup.ThenTokens.Contains(page));
        }

        [Fact]
        public void ALabelIsReadWithoutItsStyle()
        {
            Assert.Equal("Orange suit / Rita has it",
                TestCommandUiSetup.Clean(" <color=#ff8800>Orange suit</color>\r\n<b>Rita has it</b>"));
            // A name is no style.
            Assert.Equal("<Rita>", TestCommandUiSetup.Clean("<Rita>"));
        }

        // ----- finding a control -----

        private static UiSetupPart Part(UiSetupPartKind kind, string label, bool live = true, bool on = false, string value = null)
        {
            return new UiSetupPart { Kind = kind, Label = label, Live = live, On = on, Value = value };
        }

        private static UiSetupSight Page(string page, params UiSetupPart[] parts)
        {
            return new UiSetupSight { Page = page, Windows = 1, OurLock = true, Parts = parts.ToList() };
        }

        [Theory]
        [InlineData("Press", "Next", null)]
        [InlineData("Press", "Check", null)]      // also "Check again": the whole text goes first
        [InlineData("Press", "Che", "setup-ambiguous")]
        [InlineData("Press", "Join", "setup-greyed")]
        [InlineData("Press", "No retakes", "setup-not-found")]
        [InlineData("Pick", "No retakes", null)]
        [InlineData("Pick", "Rita has it", "setup-greyed")]
        [InlineData("Type", "Your name:", null)]
        [InlineData("Type", "Next", "setup-not-found")]
        public void AControlIsFoundByItsText(string act, string label, string expected)
        {
            UiSetupSight sight = Page("JoinSeat",
                Part(UiSetupPartKind.Text, "No retakes."), Part(UiSetupPartKind.Field, "Your name:"),
                Part(UiSetupPartKind.Choice, "No retakes"), Part(UiSetupPartKind.Choice, "Orange / Rita has it", live: false),
                Part(UiSetupPartKind.Button, "Check"), Part(UiSetupPartKind.Button, "Check again"),
                Part(UiSetupPartKind.Button, "Next"), Part(UiSetupPartKind.Button, "Join", live: false));
            var request = new UiSetupRequest { Act = (UiSetupAct)Enum.Parse(typeof(UiSetupAct), act), Label = label };
            UiSetupPart part;
            string reason;
            Assert.Equal(expected == null, TestCommandUiSetup.TryFind(sight, request, out part, out reason));
            Assert.Equal(expected, reason);
            Assert.Equal(expected == null ? label : null, part?.Label);
        }

        /// <summary>A suit is named in stock's own words, which an install in another language has not.</summary>
        [Theory]
        [InlineData("#1", "Standard / Rita has it", "setup-greyed")]
        [InlineData("#3", "Vintage", null)]
        [InlineData("#4", null, "setup-not-found")]
        [InlineData("#0", null, "setup-not-found")]
        public void AControlIsFoundByItsPlace(string label, string found, string expected)
        {
            UiSetupSight sight = Page("ChangePlayer", Part(UiSetupPartKind.Choice, "Standard / Rita has it", live: false),
                Part(UiSetupPartKind.Text, "Your color and suit:"), Part(UiSetupPartKind.Choice, "Slim"), Part(UiSetupPartKind.Choice, "Vintage"));
            UiSetupPart part;
            string reason;
            Assert.Equal(expected == null, TestCommandUiSetup.TryFind(sight, new UiSetupRequest { Act = UiSetupAct.Pick, Label = label }, out part, out reason));
            Assert.Equal(expected, reason);
            Assert.Equal(expected == null ? found : null, part?.Label);
        }

        [Fact]
        public void WithNoPageNothingIsFound()
        {
            string reason;
            Assert.False(TestCommandUiSetup.TryFind(new UiSetupSight(),
                new UiSetupRequest { Act = UiSetupAct.Press, Label = "Next" }, out _, out reason));
            Assert.Equal("setup-no-page", reason);
        }

        // ----- the end of a step -----

        private static string End(UiSetupSight sight, string then, double seconds = 1.0, int frames = TestCommandUiSetup.SettleFrames)
        {
            string problem;
            return TestCommandUiSetup.IsOver(sight, then, frames, seconds, out problem) ? problem ?? "ok" : "waits";
        }

        [Fact]
        public void AStepEndsOnThePageItNames()
        {
            Assert.Equal("waits", End(Page("CreateGame"), "CreateGame", frames: TestCommandUiSetup.SettleFrames - 1));
            Assert.Equal("ok", End(Page("CreateGame"), "CreateGame"));
            Assert.Equal("ok", End(Page("CreateGame"), null));
            Assert.Equal("setup-page-differs", End(Page("CreateGame"), "CreateRules"));
            Assert.Equal("setup-page-differs", End(Page("CreateGame"), "Closed"));
            UiSetupSight two = Page("CreateGame");
            two.Windows = 2;
            Assert.Equal("setup-two-windows", End(two, "CreateGame"));
        }

        [Fact]
        public void TheSearchForSavesIsWaitedFor()
        {
            UiSetupSight sight = Page("Continue", Part(UiSetupPartKind.Text, RaceSetupDialog.Searching));
            Assert.Equal("waits", End(sight, "Continue"));
            Assert.Equal("setup-timeout", End(sight, "Continue", TestCommandUiSetup.PageSeconds));
        }

        [Fact]
        public void AStartedGameIsWaitedFor_AndARefusedStartIsNot()
        {
            Assert.Equal("waits", End(new UiSetupSight(), "Game", TestCommandUiSetup.PageSeconds));
            Assert.Equal("setup-timeout", End(new UiSetupSight(), "Game", TestCommandUiSetup.GameSeconds));
            Assert.Equal("ok", End(new UiSetupSight { GameRuns = true }, "Game"));
            Assert.Equal("setup-lock-left", End(new UiSetupSight { GameRuns = true, OurLock = true }, "Game"));
            Assert.Equal("setup-page-differs", End(Page("CreateRules"), "Game"));
        }

        [Fact]
        public void TheMenuSleepsExactlyWhileAPageStands()
        {
            Assert.Equal("ok", End(new UiSetupSight(), "Closed"));
            Assert.Equal("setup-lock-left", End(new UiSetupSight { OurLock = true }, "Closed"));
            Assert.Equal("setup-lock-left", End(new UiSetupSight { StockLock = true }, "Closed"));
            Assert.Equal("setup-menu-dead", End(new UiSetupSight { MenuDead = true }, "Closed"));

            UiSetupSight ours = Page("StartNew");
            ours.OurLock = false;
            Assert.Equal("setup-lock-missing", End(ours, "StartNew"));

            UiSetupSight stock = Page("StockNewGame");
            Assert.Equal("setup-lock-left", End(stock, "StockNewGame"));
            stock.OurLock = false;
            Assert.Equal("setup-lock-missing", End(stock, "StockNewGame"));
            stock.StockLock = true;
            Assert.Equal("ok", End(stock, "StockNewGame"));
        }

        // ----- what it says -----

        [Fact]
        public void TheLineSaysThePage_ButNoFolder()
        {
            UiSetupSight sight = Page("CreateGame",
                Part(UiSetupPartKind.Text, "Create a game"), Part(UiSetupPartKind.Text, ""),
                Part(UiSetupPartKind.Field, "Your name:", value: "Rita"), Part(UiSetupPartKind.Field, "Ends on:", value: ""),
                Part(UiSetupPartKind.Field, "Shared folder:", value: "C:\\Users\\someone\\Race"),
                Part(UiSetupPartKind.Choice, "Career", on: true), Part(UiSetupPartKind.Choice, "Science"),
                Part(UiSetupPartKind.Choice, "Sandbox", live: false),
                Part(UiSetupPartKind.Button, "Back"), Part(UiSetupPartKind.Button, "Next", live: false));
            var request = new UiSetupRequest { Act = UiSetupAct.Press, Label = "Check", Then = "CreateGame" };
            List<KeyValuePair<string, string>> payload = TestCommandUiSetup.BuildPayload(request, sight);
            string line = TestCommandUiSetup.FormatLine(request, payload, null, 5);
            Assert.Equal("uiaction setup ok act=press on=[Check] then=CreateGame page=CreateGame lock=true stockLock=false "
                + "live=[Back] greyed=[Sandbox|Next] picked=[Career] offered=[Science] "
                + "fields=[Your name:Rita|Ends on:(empty)|Shared folder:(path)] says=[Create a game] frames=5", line);
            Assert.StartsWith("uiaction setup failed reason=setup-lock-left act=press ",
                TestCommandUiSetup.FormatLine(request, payload, "setup-lock-left", 5));
            Assert.Equal("uiaction setup rejected reason=setup-greyed act=press on=[Check] page=CreateGame",
                TestCommandUiSetup.FormatRejected(request, "CreateGame", "setup-greyed"));
        }

        // ----- dispatch -----

        [Theory]
        [InlineData("setup", "MainMenu", "Execute")]
        [InlineData("setup", "Loading", "Defer")]
        [InlineData("setup", "Editor", "Defer")]
        [InlineData("open", "MainMenu", "Defer")]
        [InlineData("dismiss", "MainMenu", "Defer")]
        public void OnlySetupRunsAtTheMenu(string op, string scene, string expected)
        {
            DispatchResult result = TestCommandDispatcher.DecideDispatch(
                TestCommandParser.ParseLine("id=1 cmd=UiAction op=" + op, 1),
                new DispatchState { Scene = (TestCommandScene)Enum.Parse(typeof(TestCommandScene), scene) });
            Assert.Equal(expected, result.Decision.ToString());
        }

        [Fact]
        public void ItIsAnOpOfUiAction()
        {
            UiActionOp op;
            Assert.True(TestCommandUiAction.TryParseOp("setup", out op, out _));
            Assert.Equal("setup", TestCommandUiAction.OpToken(op));
            Assert.True(TestCommandUiAction.OpIsTwoPhase(op));
        }
    }

    /// <summary>The Settings section's buttons, which the seam presses too (multiplayer T-43).</summary>
    [Collection("Sequential")]
    public class SettingsRaceButtonTests : IDisposable
    {
        public SettingsRaceButtonTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
            RaceGate.Clear(out _);
            RaceFreeze.ResetForTesting();
        }

        public void Dispose()
        {
            RaceFreeze.ResetForTesting();
            ParsekLog.ResetTestOverrides();
        }

        [Fact]
        public void WithoutAFolderOnlyChangingItIsLive_AndNothingDuringARewatch()
        {
            RaceSession none = RaceSession.Open(RaceSessionTests.Link(), new InMemoryRaceFolder());
            RaceSession set = RaceSession.Open(RaceSessionTests.Link(),
                new InMemoryRaceFolder().With("local.cfg", InMemoryRaceFolder.LocalCfg()));
            foreach (SettingsRaceButton button in Enum.GetValues(typeof(SettingsRaceButton)))
            {
                Assert.Equal(button == SettingsRaceButton.ChangeFolder ? null : RaceSettingsText.SetFolderFirst,
                    SettingsRaceSection.WhyGreyed(none, button));
                Assert.Null(SettingsRaceSection.WhyGreyed(set, button));
            }
            RaceFreeze.Install(() => true);
            foreach (SettingsRaceButton button in Enum.GetValues(typeof(SettingsRaceButton)))
                Assert.Equal(RewatchHooks.NotWhileRewatchingText, SettingsRaceSection.WhyGreyed(set, button));
        }
    }
}
