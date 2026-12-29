using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.Serialization;
using System.Text;
using Parsek.Tests.Generators;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>The Start New window and the pages behind it (multiplayer R1-14): which page follows what.</summary>
    public class RaceSetupFlowTests
    {
        private static readonly RaceSetupPage[] Pages = (RaceSetupPage[])Enum.GetValues(typeof(RaceSetupPage));
        private static readonly RaceSetupAct[] Acts = (RaceSetupAct[])Enum.GetValues(typeof(RaceSetupAct));

        [Theory]
        [InlineData("Closed", "Open", "StartNew")]
        [InlineData("Closed", "ChangeFolder", "ChangeFolder")]
        [InlineData("ChangeFolder", "Saved", "Closed")]
        [InlineData("Closed", "ChangePlayer", "ChangePlayer")]
        [InlineData("ChangePlayer", "Saved", "Closed")]
        [InlineData("ChangePlayer", "Back", "ChangePlayer")]
        [InlineData("StartNew", "ChangeFolder", "StartNew")]
        [InlineData("CreateGame", "Saved", "CreateGame")]
        [InlineData("StartNew", "Singleplayer", "Closed")]
        [InlineData("StartNew", "Multiplayer", "Multiplayer")]
        [InlineData("Multiplayer", "Continue", "Continue")]
        [InlineData("Multiplayer", "Back", "StartNew")]
        [InlineData("Continue", "Back", "Multiplayer")]
        [InlineData("Continue", "Load", "Closed")]
        [InlineData("Multiplayer", "Create", "CreateGame")]
        [InlineData("CreateGame", "Next", "CreateMods")]
        [InlineData("CreateMods", "Next", "CreateRules")]
        [InlineData("CreateRules", "Back", "CreateMods")]
        [InlineData("CreateMods", "Back", "CreateGame")]
        [InlineData("CreateMods", "Started", "CreateMods")]
        [InlineData("CreateGame", "Back", "Multiplayer")]
        [InlineData("CreateRules", "Started", "Closed")]
        [InlineData("Multiplayer", "JoinGame", "JoinFolder")]
        [InlineData("JoinFolder", "Next", "JoinSeat")]
        [InlineData("JoinSeat", "Back", "JoinFolder")]
        [InlineData("JoinFolder", "Back", "Multiplayer")]
        [InlineData("JoinSeat", "Started", "Closed")]
        [InlineData("Closed", "WhatNext", "StageEnd")]
        [InlineData("StageEnd", "NewStage", "NewStage")]
        [InlineData("NewStage", "Back", "StageEnd")]
        [InlineData("NewStage", "Saved", "Closed")]
        [InlineData("StageEnd", "Stop", "Stopping")]
        [InlineData("Stopping", "Stopped", "Closed")]
        // An act that is not on the page does nothing.
        [InlineData("StageEnd", "Stopped", "StageEnd")]
        [InlineData("Stopping", "Back", "Stopping")]
        [InlineData("Closed", "Load", "Closed")]
        [InlineData("Closed", "Back", "Closed")]
        [InlineData("StartNew", "Load", "StartNew")]
        [InlineData("Multiplayer", "Open", "Multiplayer")]
        [InlineData("Continue", "Singleplayer", "Continue")]
        [InlineData("CreateGame", "Started", "CreateGame")]
        [InlineData("CreateRules", "Next", "CreateRules")]
        [InlineData("StartNew", "Create", "StartNew")]
        public void Next(string page, string act, string expected)
        {
            Assert.Equal(expected, RaceSetupFlow.Next(Parse<RaceSetupPage>(page), Parse<RaceSetupAct>(act)).ToString());
        }

        [Fact]
        public void EveryPageHasAWayOut()
        {
            foreach (RaceSetupPage page in Pages)
            {
                Assert.Equal(RaceSetupPage.Closed, RaceSetupFlow.Next(page, RaceSetupAct.Cancel));
                Assert.Equal(RaceSetupPage.Closed, RaceSetupFlow.Next(page, RaceSetupAct.Escape));
            }
        }

        [Fact]
        public void EveryPageIsReached_AndEveryButtonOfTheFirstOneLeads()
        {
            foreach (RaceSetupPage page in Pages)
                Assert.Contains(Pages, from => from != page && Acts.Any(act => RaceSetupFlow.Next(from, act) == page));
            Assert.True(RaceSetupFlow.Leads(RaceSetupPage.Multiplayer, RaceSetupAct.Continue));
            Assert.True(RaceSetupFlow.Leads(RaceSetupPage.Multiplayer, RaceSetupAct.Create));
            Assert.True(RaceSetupFlow.Leads(RaceSetupPage.Multiplayer, RaceSetupAct.JoinGame));
        }

        private static T Parse<T>(string name)
        {
            return (T)Enum.Parse(typeof(T), name);
        }
    }

    /// <summary>The frame of the pages where no window can be built: this test host has no Unity.</summary>
    [Collection("Sequential")]
    public class RaceSetupDialogTests : IDisposable
    {
        private readonly string saves = Path.Combine(Path.GetTempPath(), "parsek-race-setup-" + Guid.NewGuid().ToString("N"));
        private readonly List<string> log = new List<string>();

        public RaceSetupDialogTests()
        {
            Directory.CreateDirectory(saves);
            ParsekLog.TestSinkForTesting = log.Add;
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            InputLockManager.RemoveControlLock(RaceSetupDialog.LockId);
            Directory.Delete(saves, true);
        }

        private sealed class Host : IRaceSetupHost
        {
            internal int StockOpened;
            internal bool StockThrows;
            internal ulong LockWhenStockOpened;
            internal bool HasArt;
            internal string Saves;
            internal RaceSaveScan Scan;
            internal readonly List<string> Continued = new List<string>();
            internal InMemoryRaceFolder Shared;
            internal readonly List<string> Asked = new List<string>();
            internal Func<string, bool?> IsThere = path => true;

            public RaceSetupArt ReadArt()
            {
                if (!HasArt)
                    throw new InvalidOperationException("no skin");
                return new RaceSetupArt();
            }

            public RaceSaveScan FindSaves()
            {
                return Scan = new RaceSaveScan(Saves, path =>
                {
                    Asked.Add(path);
                    return IsThere(path);
                });
            }

            public void OpenStockNewGame()
            {
                StockOpened++;
                LockWhenStockOpened = InputLockManager.GetControlLock(RaceSetupDialog.LockId) == ControlTypes.None ? 0UL : 1UL;
                if (StockThrows)
                    throw new InvalidOperationException("stock");
            }

            public bool CanContinue => true;

            public void Continue(RaceSaveRow save)
            {
                Continued.Add(save.Save);
            }

            public RaceInstall ReadInstall(Game.Modes mode, GameParameters parameters, out string reason)
            {
                throw new NotSupportedException();
            }

            public bool CheckCreate(RaceCreateRequest request, Game.Modes mode, GameParameters parameters, out string reason)
            {
                throw new NotSupportedException();
            }

            /// <summary>What a create or join would warn about; null: nothing.</summary>
            internal string Warning;
            internal string Refusal;
            internal int Made;

            private bool Make(Func<string, bool> confirmUnscored, out string reason)
            {
                reason = Warning != null && !confirmUnscored(Warning) ? RaceSetupReasons.ContentNotConfirmed : Refusal;
                if (reason == null)
                    Made++;
                return reason == null;
            }

            public bool Create(RaceCreateRequest request, Game.Modes mode, GameParameters parameters, Func<string, bool> confirmUnscored,
                out string reason)
            {
                return Make(confirmUnscored, out reason);
            }

            public bool ReadRace(string folder, out RaceJoinView view, out RaceInstall install, out string reason)
            {
                install = RaceJoinPlanTests.Install();
                return RaceJoinView.TryRead(Shared, out view, out reason);
            }

            public bool Join(RaceJoinRequest request, Func<string, bool> confirmUnscored, out string reason)
            {
                return Make(confirmUnscored, out reason);
            }
        }

        /// <summary>The dialog over windows that only stand and fall, opened as stock's <c>SpawnPopupDialog</c> does.</summary>
        private sealed class Shown : RaceSetupDialog
        {
            private RaceSetupPage standingPage;

            internal readonly List<PopupDialog> Standing = new List<PopupDialog>();
            internal int Opened;
            internal bool FailsToOpen;

            internal Shown(IRaceSetupHost host) : base(host)
            {
            }

            internal Shown(RaceSession session, InMemoryRaceFolder own, InMemoryRaceFolder shared)
                : base(session, own, path => shared, () => new RaceSetupArt())
            {
            }

            protected override PopupDialog OpenWindow()
            {
                if (FailsToOpen)
                    throw new InvalidOperationException("no window");
                bool searches = Busy;
                // A window of the same name goes first, and the new one is updated once before it is handed over.
                if (standingPage == Page)
                    Standing.Clear();
                standingPage = Page;
                var window = (PopupDialog)FormatterServices.GetUninitializedObject(typeof(PopupDialog));
                Standing.Add(window);
                Opened++;
                if (searches)
                    Search();
                return window;
            }

            protected override bool AskedToLoad()
            {
                return false;
            }

            internal bool SaveFails;
            internal readonly List<string> Left = new List<string>();

            protected override bool TrySaveGame()
            {
                Left.Add("save");
                return !SaveFails;
            }

            protected override void GoToMainMenu()
            {
                Left.Add("menu");
            }

            internal string Question;
            internal Action Yes, No;

            protected override PopupDialog OpenQuestion(string name, string text, string title, string yes, Action onYes, Action onNo, float width)
            {
                Question = text;
                standingPage = RaceSetupPage.Closed;
                var window = (PopupDialog)FormatterServices.GetUninitializedObject(typeof(PopupDialog));
                // Stock closes a question after what its button does.
                Yes = () => { onYes(); Dismiss(window); };
                No = () => { onNo(); Dismiss(window); };
                Standing.Add(window);
                return window;
            }

            protected override void Dismiss(PopupDialog window)
            {
                Standing.RemoveAll(w => ReferenceEquals(w, window));
            }
        }

        private Shown OnContinue(Host host, params string[] folders)
        {
            host.HasArt = true;
            host.Saves = Path.Combine(saves, "saves");
            Directory.CreateDirectory(host.Saves);
            foreach (string folder in folders)
                Directory.CreateDirectory(Path.Combine(host.Saves, folder));
            var dialog = new Shown(host);
            foreach (RaceSetupAct act in new[] { RaceSetupAct.Open, RaceSetupAct.Multiplayer, RaceSetupAct.Continue })
                dialog.Press(act);
            Assert.Equal(RaceSetupPage.Continue, dialog.Page);
            return dialog;
        }

        private static readonly DateTime Now = new DateTime(2026, 12, 21, 20, 14, 0, DateTimeKind.Local);

        /// <param name="ago">How many minutes before the other saves it was played.</param>
        private void WriteSave(string name, string linkFormat, int ago = 0, bool files = true)
        {
            RaceCreatePlan plan = RaceCreatePlanTests.Plan();
            var mark = new ConfigNode("SCENARIO");
            mark.AddValue("name", RaceFormat.ScenarioModuleName);
            RaceLinkCodec.Write(mark, plan.Link);
            if (linkFormat != null)
                mark.SetValue(RaceLinkCodec.KeyRaceLinkFormat, linkFormat);
            var root = new ConfigNode();
            root.AddNode("GAME").AddNode(mark);
            string folder = Path.Combine(Path.Combine(saves, "saves"), name);
            Directory.CreateDirectory(folder);
            string save = Path.Combine(folder, "persistent.sfs");
            root.Save(save);
            File.SetLastWriteTime(save, Now.AddMinutes(-ago));
            if (!files)
                return;
            string race = Directory.CreateDirectory(Path.Combine(Path.Combine(folder, "Parsek"), "Race")).FullName;
            File.WriteAllBytes(Path.Combine(race, RaceManifestCodec.RaceFileName), plan.RaceFile);
            File.WriteAllBytes(Path.Combine(race, RaceManifestCodec.LocalFileName), plan.LocalFile);
        }

        [Theory]
        [InlineData(0)]
        [InlineData(1)]
        [InlineData(3)]
        public void TheSearchNeverReplacesAWindowThatIsStillOpening(int folders)
        {
            var host = new Host();
            Shown dialog = OnContinue(host, Enumerable.Range(0, folders).Select(i => "save" + i).ToArray());
            // Even a search with nothing to read is shown first and ends in the window's next update.
            Assert.True(dialog.Busy);
            Assert.Same(dialog.Popup, Assert.Single(dialog.Standing));
            for (int i = 0; dialog.Busy; i++)
            {
                Assert.True(i < 10);
                dialog.Search();
            }
            Assert.Equal(4, dialog.Opened);
            Assert.Same(dialog.Popup, Assert.Single(dialog.Standing));

            dialog.Press(RaceSetupAct.Back);
            Assert.Equal(RaceSetupPage.Multiplayer, dialog.Page);
            Assert.Same(dialog.Popup, Assert.Single(dialog.Standing));
            dialog.Press(RaceSetupAct.Cancel);
            Assert.Empty(dialog.Standing);
            Assert.Equal(ControlTypes.None, InputLockManager.GetControlLock(RaceSetupDialog.LockId));
            Assert.Equal(0, host.StockOpened);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void TheSearchWindowGoesWhenTheListCannotBeShown(bool stockThrows)
        {
            var host = new Host { StockThrows = stockThrows };
            Shown dialog = OnContinue(host);
            dialog.FailsToOpen = true;
            Exception thrown = Record.Exception(() => dialog.Search());
            Assert.Equal(stockThrows, thrown != null);
            Assert.Empty(dialog.Standing);
            Assert.Null(dialog.Popup);
            Assert.Equal(1, host.StockOpened);
            Assert.Equal(RaceSetupPage.Closed, dialog.Page);
            Assert.Equal(ControlTypes.None, InputLockManager.GetControlLock(RaceSetupDialog.LockId));
        }

        private static Shown OnJoinSeat(Host host)
        {
            host.HasArt = true;
            host.Shared = RaceJoinPlanTests.Shared();
            var dialog = new Shown(host);
            foreach (RaceSetupAct act in new[] { RaceSetupAct.Open, RaceSetupAct.Multiplayer, RaceSetupAct.JoinGame, RaceSetupAct.Next })
                dialog.Press(act);
            Assert.Equal(RaceSetupPage.JoinSeat, dialog.Page);
            return dialog;
        }

        [Fact]
        public void StartingOverIsJudgedByTheFolderAsItIsNow()
        {
            var host = new Host();
            Shown dialog = OnJoinSeat(host);
            PlayerManifest shown = dialog.ReadPlayerAgain(RaceJoinPlanTests.CreatorId);
            Assert.Contains("nothing is lost", RaceJoinForm.StartOverWarning(shown));
            // His first flight arrives while the page stands.
            host.Shared.Files["players/" + RaceJoinPlanTests.CreatorId + "/standings/1.cfg"] = new byte[] { 1 };
            PlayerManifest now = dialog.ReadPlayerAgain(RaceJoinPlanTests.CreatorId);
            Assert.Contains("Everything Vera has flown", RaceJoinForm.StartOverWarning(now));
        }

        [Fact]
        public void AnAnswerStaysOnThePageItWasAskedOn()
        {
            Shown dialog = OnJoinSeat(new Host());
            dialog.Press(RaceSetupAct.Back);
            Assert.NotNull(dialog.ReadPlayerAgain(RaceJoinPlanTests.CreatorId));
            Assert.Equal(RaceSetupText.PlayersFound(1), dialog.joinAnswer);
            // The second page says how many there are itself.
            dialog.Press(RaceSetupAct.Next);
            Assert.Equal(" ", dialog.joinAnswer);

            // Nor is an old answer there when the page is opened again.
            dialog.Press(RaceSetupAct.Back);
            dialog.ReadPlayerAgain(RaceJoinPlanTests.CreatorId);
            dialog.createAnswer = dialog.changeAnswer = "old";
            dialog.Press(RaceSetupAct.Cancel);
            Assert.Equal(new[] { " ", " ", " " }, new[] { dialog.joinAnswer, dialog.createAnswer, dialog.changeAnswer });
        }

        /// <summary>Each field of a page is wired to it in <c>PrepareFields</c>, which takes a live window (lane RACE-21).</summary>
        [Fact]
        public void TypingTakesTheAnswerAway_AndLeavesThePage()
        {
            Shown dialog = OnJoinSeat(new Host());
            PopupDialog window = dialog.Popup;
            dialog.createAnswer = dialog.joinAnswer = dialog.changeAnswer = "old";
            dialog.ForgetAnswers();
            // A blank, not nothing: the line keeps its place on the page.
            Assert.Equal(new[] { " ", " ", " " }, new[] { dialog.joinAnswer, dialog.createAnswer, dialog.changeAnswer });
            Assert.Equal(RaceSetupPage.JoinSeat, dialog.Page);
            Assert.Same(window, dialog.Popup);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void APlayerWhoIsGoneIsNotAskedAbout_AndThePageIsShownAgain(bool failsToOpen)
        {
            var host = new Host();
            Shown dialog = OnJoinSeat(host);
            PopupDialog before = dialog.Popup;
            host.Shared = RaceJoinPlanTests.Shared(creator: false);
            dialog.FailsToOpen = failsToOpen;
            dialog.AskStartOver(RaceJoinPlanTests.CreatorId);
            // The same page's window never stays behind with buttons that lead nowhere.
            Assert.DoesNotContain(dialog.Standing, w => ReferenceEquals(w, before));
            Assert.Equal(failsToOpen ? 0 : 1, dialog.Standing.Count);
            Assert.Equal(failsToOpen ? 1 : 0, host.StockOpened);
            Assert.Equal(failsToOpen ? RaceSetupPage.Closed : RaceSetupPage.JoinSeat, dialog.Page);
            Assert.Equal(failsToOpen, InputLockManager.GetControlLock(RaceSetupDialog.LockId) == ControlTypes.None);
        }

        [Fact]
        public void AJoinThatWouldNotScore_IsAskedInThePagesPlace()
        {
            var host = new Host { Warning = "The tech tree has no Rockets." };
            Shown dialog = OnJoinSeat(host);
            dialog.JoinNow(new RaceJoinRequest(), null);
            Assert.Equal(host.Warning, dialog.Question);
            Assert.Equal(0, host.Made);
            Assert.Same(dialog.Popup, Assert.Single(dialog.Standing));

            dialog.No();
            Assert.Equal(RaceSetupPage.JoinSeat, dialog.Page);
            Assert.Equal(0, host.Made);
            Assert.Contains(log, l => l.Contains("[Race] Content warning: choice=cancel source=dialog"));

            dialog.JoinNow(new RaceJoinRequest(), null);
            dialog.Yes();
            Assert.Equal(1, host.Made);
            Assert.Equal(RaceSetupPage.Closed, dialog.Page);
            Assert.Empty(dialog.Standing);
            Assert.Contains(log, l => l.Contains("[Race] Content warning: choice=continue source=dialog"));
            Assert.Equal(ControlTypes.None, InputLockManager.GetControlLock(RaceSetupDialog.LockId));
        }

        /// <summary>The folder can change while the question stands: Continue is for the text that was read.</summary>
        [Fact]
        public void AnotherWarningThanTheAcceptedOne_IsAskedAnew()
        {
            var host = new Host { Warning = "one" };
            Shown dialog = OnJoinSeat(host);
            dialog.JoinNow(new RaceJoinRequest(), null);
            host.Warning = "two";
            dialog.Yes();
            Assert.Equal("two", dialog.Question);
            Assert.Equal(0, host.Made);
            host.Warning = null;
            host.Refusal = RaceSetupReasons.SeatTaken;
            dialog.Yes();
            // The page again, with its problem line.
            Assert.Equal(0, host.Made);
            Assert.Equal(RaceSetupPage.JoinSeat, dialog.Page);
            Assert.Same(dialog.Popup, Assert.Single(dialog.Standing));
        }

        [Fact]
        public void AGreyedSaveNeverLoads()
        {
            WriteSave("newer", "99");
            var host = new Host();
            Shown dialog = OnContinue(host);
            while (dialog.Busy)
                dialog.Search();
            RaceSaveScan scan = host.FindSaves();
            scan.ReadNext();
            RaceSaveRow newer = Assert.Single(scan.Rows);
            Assert.False(newer.Loads);
            // Unity's toggle group turns its first row on, greyed or not.
            dialog.OnRow(newer, true);
            dialog.Press(RaceSetupAct.Load);
            Assert.Empty(host.Continued);
            Assert.Equal(RaceSetupPage.Continue, dialog.Page);
            Assert.Single(dialog.Standing);
        }

        [Fact]
        public void TheLastPlayedSaveInOrderIsPicked_AndAGreyedRowDoesNotTakeItsPlace()
        {
            WriteSave("newer", "99");
            WriteSave("no-files", null, 1, files: false);
            WriteSave("mine", null, 2);
            WriteSave("older", null, 3);
            var host = new Host();
            Shown dialog = OnContinue(host);
            while (dialog.Busy)
                dialog.Search();
            dialog.OnRow(new RaceSaveRow { Save = "newer" }, true);
            dialog.Press(RaceSetupAct.Load);
            Assert.Equal("mine", Assert.Single(host.Continued));
            Assert.Equal(RaceSetupPage.Closed, dialog.Page);
            Assert.Empty(dialog.Standing);
        }

        [Fact]
        public void NoneIsPicked_WhenNoSaveIsInOrder()
        {
            WriteSave("no-files", null, files: false);
            var host = new Host();
            Shown dialog = OnContinue(host);
            while (dialog.Busy)
                dialog.Search();
            dialog.Press(RaceSetupAct.Load);
            Assert.Empty(host.Continued);
            Assert.Equal(RaceSetupPage.Continue, dialog.Page);
            // It has its note already, so its folder is not asked for.
            Assert.False(dialog.AsksFolders);
        }

        /// <summary>With none in order the pick stays: a game whose folder is away can be played, and its sharing waits.</summary>
        [Fact]
        public void EachFolderIsAskedForOnce_AfterTheRowsAreUp_AndThePickStays()
        {
            WriteSave("a", null);
            WriteSave("b", null, 1);
            var host = new Host { IsThere = path => false };
            Shown dialog = OnContinue(host);
            while (dialog.Busy)
            {
                dialog.AskFolder();
                Assert.Empty(host.Asked);
                dialog.Search();
            }
            Assert.Empty(host.Asked);
            PopupDialog rows = dialog.Popup;
            dialog.AskFolder();
            Assert.Single(host.Asked);
            Assert.True(dialog.AsksFolders);
            for (int i = 0; i < 5; i++)
                dialog.AskFolder();
            Assert.Equal(2, host.Asked.Count);
            Assert.False(dialog.AsksFolders);
            Assert.Same(rows, dialog.Popup);
            dialog.Press(RaceSetupAct.Load);
            Assert.Equal("a", Assert.Single(host.Continued));
        }

        /// <summary>The good game is played before one whose folder is away and one whose files are.</summary>
        [Theory]
        [InlineData(null, "good")]
        [InlineData("older", "older")]
        public void OnceTheFoldersAnswered_AGameInOrderIsPicked_UnlessThePlayerPicked(string byPlayer, string loaded)
        {
            WriteSave("away", null);
            WriteSave("no-files", null, 1, files: false);
            WriteSave("good", null, 2);
            WriteSave("older", null, 3);
            int asked = 0;
            var host = new Host { IsThere = path => asked++ > 0 };
            Shown dialog = OnContinue(host);
            while (dialog.Busy)
                dialog.Search();
            PopupDialog rows = dialog.Popup;
            dialog.AskFolder();
            Assert.Same(rows, dialog.Popup);
            if (byPlayer != null)
                dialog.OnRow(host.Scan.Rows.Single(r => r.Save == byPlayer), true);
            while (dialog.AsksFolders)
                dialog.AskFolder();
            Assert.Same(dialog.Popup, Assert.Single(dialog.Standing));
            Assert.Equal(byPlayer == "older", ReferenceEquals(rows, dialog.Popup));
            dialog.Press(RaceSetupAct.Load);
            Assert.Equal(loaded, Assert.Single(host.Continued));
        }

        [Fact]
        public void NoFolderIsAskedForOnceThePageIsLeft()
        {
            WriteSave("a", null);
            var host = new Host();
            Shown dialog = OnContinue(host);
            while (dialog.Busy)
                dialog.Search();
            dialog.Press(RaceSetupAct.Back);
            dialog.AskFolder();
            Assert.Empty(host.Asked);
        }

        [Fact]
        public void AWindowThatCannotBeBuiltOpensStocks()
        {
            var host = new Host();
            var dialog = new RaceSetupDialog(host);
            dialog.Press(RaceSetupAct.Open);
            Assert.Equal(1, host.StockOpened);
            // The menu behind never wakes between the two windows.
            Assert.Equal(1UL, host.LockWhenStockOpened);
            Assert.Equal(RaceSetupPage.Closed, dialog.Page);
            Assert.Equal(ControlTypes.None, InputLockManager.GetControlLock(RaceSetupDialog.LockId));
            Assert.Contains(log, l => l.Contains("[ERROR][StartNew]") && l.Contains("StartNew could not be shown"));

            // And the next press tries again.
            dialog.Press(RaceSetupAct.Open);
            Assert.Equal(2, host.StockOpened);
        }

        [Fact]
        public void TheLockGoesAlsoWhenStocksWindowFails()
        {
            var host = new Host { StockThrows = true };
            var dialog = new RaceSetupDialog(host);
            Assert.Throws<InvalidOperationException>(() => dialog.Press(RaceSetupAct.Open));
            Assert.Equal(RaceSetupPage.Closed, dialog.Page);
            Assert.Equal(ControlTypes.None, InputLockManager.GetControlLock(RaceSetupDialog.LockId));
        }

        // ---- from Settings, in a running race (R1-18)

        [Fact]
        public void SettingsChangesTheLook_AndTheWholeGameSleepsMeanwhile()
        {
            InMemoryRaceFolder own = new InMemoryRaceFolder().With("local.cfg", InMemoryRaceFolder.LocalCfg());
            InMemoryRaceFolder shared = new InMemoryRaceFolder().With("race.cfg", InMemoryRaceFolder.RaceCfg())
                .WithPlayer(InMemoryRaceFolder.PlayerCfg())
                .WithPlayer(InMemoryRaceFolder.PlayerCfg(InMemoryRaceFolder.PlayerId('a'), "Ana", 0, 0));
            RaceSession session = RaceSession.Open(RaceSessionTests.Link(), own);
            var dialog = new Shown(session, own, shared);
            dialog.ChangePlayer();
            Assert.Equal(RaceSetupPage.ChangePlayer, dialog.Page);
            Assert.Equal(ControlTypes.All, InputLockManager.GetControlLock(RaceSetupDialog.LockId));

            // Refused: the page again, and nothing kept.
            dialog.SavePlayer("Vera", 0);
            Assert.Equal(RaceSetupPage.ChangePlayer, dialog.Page);
            Assert.Same(dialog.Popup, Assert.Single(dialog.Standing));
            Assert.Equal(1, session.Look);

            dialog.SavePlayer("Vera", 2);
            Assert.Equal(2, session.Look);
            Assert.Equal(RaceSetupPage.Closed, dialog.Page);
            Assert.Empty(dialog.Standing);
            Assert.Equal(ControlTypes.None, InputLockManager.GetControlLock(RaceSetupDialog.LockId));
        }

        [Fact]
        public void NoLookPageWithoutTheFolder_AndTheFolderPageOpens()
        {
            InMemoryRaceFolder own = new InMemoryRaceFolder().With("local.cfg", InMemoryRaceFolder.LocalCfg());
            var shared = new InMemoryRaceFolder { CannotWrite = "not-found" };
            RaceSession session = RaceSession.Open(RaceSessionTests.Link(), own);
            var dialog = new Shown(session, own, shared);
            dialog.ChangePlayer();
            Assert.Equal(RaceSetupPage.Closed, dialog.Page);
            Assert.Equal("folder-missing", session.FolderSeen);

            dialog.ChangeFolder();
            Assert.Equal(RaceSetupPage.ChangeFolder, dialog.Page);
            dialog.SaveFolder(true);
            Assert.Equal(RaceSetupPage.ChangeFolder, dialog.Page);
            dialog.Press(RaceSetupAct.Cancel);
            Assert.Empty(dialog.Standing);

            // A page that cannot be built opens nothing of stock's in a running game, and leaves no lock.
            dialog.FailsToOpen = true;
            dialog.ChangeFolder();
            Assert.Equal(RaceSetupPage.Closed, dialog.Page);
            Assert.Equal(ControlTypes.None, InputLockManager.GetControlLock(RaceSetupDialog.LockId));
            Assert.Contains(log, l => l.Contains("[ERROR][StartNew] Setup page ChangeFolder could not be shown: "));
        }

        // ---- at the end of a stage (R7-16)

        /// <summary>A game that ended an hour ago.</summary>
        /// <param name="rivalsEnd">The end of the next stage that a rival chose; null for a game of one player.</param>
        private Shown AtTheEnd(out RaceSession session, DateTime? rivalsEnd = null)
        {
            RaceFreeze.ResetForTesting();
            ParsekLog.ScreenMessageSinkForTesting = (text, seconds) => log.Add("shown: " + text);
            ConfigNode race = InMemoryRaceFolder.RaceCfg();
            race.SetValue("endRealTime", RaceTimestamp.Format(DateTime.UtcNow.AddHours(-1)), true);
            InMemoryRaceFolder own = new InMemoryRaceFolder().With("local.cfg", InMemoryRaceFolder.LocalCfg()).With("race.cfg", race);
            if (rivalsEnd.HasValue)
            {
                string rival = InMemoryRaceFolder.PlayerId('2');
                Standing standing;
                DateTime end = RaceTimestampOf(race.GetValue("endRealTime"));
                Assert.True(StandingCodec.TryRead(Generators.StandingBuilder.Bytes(Generators.StandingBuilder.Node(1, null, RaceTimestamp.Format(DateTime.UtcNow), rival)), out standing, out _));
                standing.Counts = new StandingCounts { At = end };
                standing.Next = new StageChoice { From = end, To = rivalsEnd.Value };
                own.Files["rivals/" + rival + "/standings/" + RaceFileNames.Standing(1)] = StandingCodec.Write(standing, 1);
                own.With("rivals/index.cfg", "indexVersion = 1\nRIVAL\n{\nplayerId = " + rival + "\nfolder = " + rival + "\n}\n");
            }
            session = RaceSession.Open(RaceSessionTests.Link(), own);
            var memory = new SyncMemory();
            session.Sync.TakesResult = () => true;
            session.StartSync(new FakePublicState(memory.Files), null, memory, null, default(StandingGame), false, false, null);
            Steps(session);
            return new Shown(session, own, own);
        }

        private static DateTime RaceTimestampOf(string text)
        {
            DateTime utc;
            Assert.True(RaceTimestamp.TryParse(text, out utc));
            return utc;
        }

        private static void Steps(RaceSession session)
        {
            for (int i = 0; i < 20; i++)
                session.Sync.Step();
        }

        [Fact]
        public void PlayAnotherStage_SetsTheEnd_AndTheDialogGoes()
        {
            RaceSession session;
            // The rival's date is too near by now, so this player sets one, which starts the stage at once.
            Shown dialog = AtTheEnd(out session, DateTime.UtcNow.AddDays(3));
            // The dialog says who won, so no message does.
            Assert.DoesNotContain(log, l => l.StartsWith("shown: The game has ended"));
            Assert.Contains(log, l => l.Contains("Message left to the dialog: The game has ended"));
            Assert.True(session.Sync.IsAskDue);
            session.Sync.NoteAsked();
            Assert.False(session.Sync.IsAskDue);

            dialog.AskWhatNext();
            Assert.Equal(RaceSetupPage.StageEnd, dialog.Page);
            dialog.WatchStages();
            Assert.Equal(1, dialog.Opened);
            dialog.PlayAnotherStage();
            foreach (string wrong in new[] { "", "soon", RaceSetupText.EndToOffer(DateTime.Now.AddDays(-27)), "2099-01-01 20:00" })
            {
                dialog.StartStage(wrong);
                Assert.Equal(RaceSetupPage.NewStage, dialog.Page);
                Assert.NotEqual(" ", dialog.changeAnswer);
            }
            dialog.StartStage(RaceSetupText.EndToOffer(DateTime.Now));
            Assert.Equal(RaceSetupPage.Closed, dialog.Page);
            Assert.Empty(dialog.Standing);
            Assert.Equal(ControlTypes.None, InputLockManager.GetControlLock(RaceSetupDialog.LockId));
            Steps(session);
            Assert.True(session.Sync.CurrentEnd > DateTime.UtcNow);
            Assert.Contains(log, l => l.StartsWith("shown: The next stage has started and ends on "));
            Assert.Null(session.Runtime.View().Winners);
            // Nothing to ask while a stage runs.
            dialog.AskWhatNext();
            Assert.Equal(RaceSetupPage.Closed, dialog.Page);
        }

        [Fact]
        public void AStageThatSomebodyElseStarts_ClosesTheDialog()
        {
            RaceSession session;
            Shown dialog = AtTheEnd(out session, DateTime.UtcNow.AddDays(30));
            dialog.AskWhatNext();
            Assert.True(session.Sync.Choose(DateTime.UtcNow.AddDays(20)));
            Steps(session);
            dialog.WatchStages();
            Assert.Equal(RaceSetupPage.Closed, dialog.Page);
            Assert.Empty(dialog.Standing);
        }

        /// <summary>One click for the date that the rival proposed.</summary>
        [Fact]
        public void PlayAnotherStage_AcceptsTheRivalsEnd()
        {
            RaceSession session;
            DateTime end = DateTime.UtcNow.Date.AddDays(30);
            Shown dialog = AtTheEnd(out session, end);
            dialog.AskWhatNext();
            dialog.PlayAnotherStage();
            Assert.Equal(RaceSetupPage.Closed, dialog.Page);
            Steps(session);
            Assert.Equal(end, session.Sync.CurrentEnd);
            Assert.Null(session.Runtime.View().Winners);
        }

        /// <summary>Alone the choice waits for another player, and "Play on" takes it back.</summary>
        [Fact]
        public void AChoice_WaitsForAnotherPlayer_AndPlayOnTakesItBack()
        {
            RaceSession session;
            Shown dialog = AtTheEnd(out session);
            dialog.AskWhatNext();
            dialog.PlayAnotherStage();
            Assert.Equal(RaceSetupPage.NewStage, dialog.Page);
            dialog.StartStage(RaceSetupText.EndToOffer(DateTime.Now));
            Assert.Equal(RaceSetupPage.Closed, dialog.Page);
            Steps(session);
            Assert.NotNull(session.Sync.OwnChoice);
            Assert.NotNull(session.Runtime.View().Winners);
            dialog.AskWhatNext();
            dialog.PlayOn();
            Assert.Equal(RaceSetupPage.Closed, dialog.Page);
            Steps(session);
            Assert.Null(session.Sync.OwnChoice);
            Assert.Contains(log, l => l.Contains("stage chosen: ") && l.Contains("to=<none>"));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void StopHere_SyncsAndSavesFirst_ThenLeaves(bool saveFails)
        {
            RaceSession session;
            Shown dialog = AtTheEnd(out session);
            dialog.SaveFails = saveFails;
            dialog.AskWhatNext();
            dialog.Press(RaceSetupAct.Stop);
            dialog.WatchStages();
            Assert.Empty(dialog.Left);
            Steps(session);
            Assert.Contains(log, l => l.Contains("exported seq=2"));
            dialog.WatchStages();
            Assert.Equal(saveFails ? new[] { "save" } : new[] { "save", "menu" }, dialog.Left);
            Assert.Equal(RaceSetupPage.Closed, dialog.Page);
            Steps(session);
            // Who could not leave plays on, and the others wait for him again.
            Assert.Equal(saveFails, log.Exists(l => l.Contains("exported seq=3")));
            Assert.Equal(saveFails, log.Contains("shown: " + SpaceRaceText.NotSaved));
        }

        [Fact]
        public void StopHere_CanBeCalledOff()
        {
            RaceSession session;
            Shown dialog = AtTheEnd(out session);
            dialog.AskWhatNext();
            dialog.Press(RaceSetupAct.Stop);
            dialog.Press(RaceSetupAct.Escape);
            Steps(session);
            Assert.DoesNotContain(log, l => l.Contains("exported seq=2"));
            Assert.Empty(dialog.Left);
        }

        [Fact]
        public void StockStillHasTheCodeBehindResumeSaved()
        {
            Assert.NotNull(ParsekRaceMenu.ResumeSaved);
            Assert.Equal(typeof(void), ParsekRaceMenu.ResumeSaved.ReturnType);
        }

        [Fact]
        public void TheButtonIsTakenOnlyOnceStockFilledIt()
        {
            Assert.True(ParsekRaceMenu.IsStillEmpty(null));
            Assert.False(ParsekRaceMenu.IsStillEmpty(Dispose));
            // The callback of the button's constructor lives in the class the compiler nests in it.
            Type nested = typeof(TextProButton3D).GetNestedType("<>c", System.Reflection.BindingFlags.NonPublic);
            Assert.NotNull(nested);
            object owner = Activator.CreateInstance(nested);
            var empty = nested.GetMethods(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                .Where(m => m.ReturnType == typeof(void) && m.GetParameters().Length == 0 && m.Name.Contains(".ctor"))
                .Select(m => (Callback)Delegate.CreateDelegate(typeof(Callback), owner, m)).ToList();
            Assert.Equal(3, empty.Count);
            Assert.All(empty, callback => Assert.True(ParsekRaceMenu.IsStillEmpty(callback)));
        }
    }

    /// <summary>The multiplayer saves of this PC, as Continue lists them (multiplayer R1-14, R1-26).</summary>
    [Collection("Sequential")]
    public class RaceSaveListingTests : IDisposable
    {
        private readonly string root = Path.Combine(Path.GetTempPath(), "parsek-race-saves-" + Guid.NewGuid().ToString("N"));
        private readonly List<string> log = new List<string>();

        public RaceSaveListingTests()
        {
            Directory.CreateDirectory(root);
            ParsekLog.TestSinkForTesting = log.Add;
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
            Directory.Delete(root, true);
        }

        private static ConfigNode MarkNode(RaceLink link)
        {
            var mark = new ConfigNode("SCENARIO");
            mark.AddValue("name", RaceFormat.ScenarioModuleName);
            mark.AddValue("scene", "7, 8, 5, 6");
            RaceLinkCodec.Write(mark, link);
            ConfigNode later = mark.AddNode("LATER");
            later.AddValue("name", "Other");
            later.AddNode("DEEPER").AddValue("a", "b");
            return mark;
        }

        private static ConfigNode SaveWith(params ConfigNode[] scenarios)
        {
            var file = new ConfigNode();
            ConfigNode game = file.AddNode("GAME");
            game.AddValue("Title", "x (CAREER)");
            ConfigNode parsek = game.AddNode("SCENARIO");
            parsek.AddValue("name", "ParsekScenario");
            // The mark's own words inside another module are not a mark.
            ConfigNode decoy = parsek.AddNode("SCENARIO");
            decoy.AddValue("name", RaceFormat.ScenarioModuleName);
            foreach (ConfigNode scenario in scenarios)
                game.AddNode(scenario);
            game.AddNode("FLIGHTSTATE").AddValue("UT", "12");
            return file;
        }

        private void Write(string save, ConfigNode file, RaceCreatePlan plan, DateTime played, bool race = true, bool local = true)
        {
            string directory = Path.Combine(root, save);
            string files = Path.Combine(Path.Combine(directory, "Parsek"), "Race");
            Directory.CreateDirectory(files);
            string path = Path.Combine(directory, "persistent.sfs");
            file.Save(path);
            File.SetLastWriteTime(path, played);
            if (race)
                File.WriteAllBytes(Path.Combine(files, RaceManifestCodec.RaceFileName), plan.RaceFile);
            if (local)
                File.WriteAllBytes(Path.Combine(files, RaceManifestCodec.LocalFileName), plan.LocalFile);
        }

        private List<RaceSaveRow> Scan(Func<string, bool?> isThere = null)
        {
            var scan = new RaceSaveScan(root, isThere ?? (path => true));
            for (int i = 0; !scan.Done; i++)
            {
                Assert.True(i < 50);
                scan.ReadNext();
            }
            while (scan.AsksFolders)
                scan.AskNextFolder();
            return scan.Rows;
        }

        [Fact]
        public void TheMarkIsCutOutWhole()
        {
            ConfigNode mark = MarkNode(RaceCreatePlanTests.Plan().Link);
            string path = Path.Combine(root, "one.sfs");
            SaveWith(mark, new ConfigNode("SCENARIO")).Save(path);
            string cut;
            using (var reader = new StreamReader(path))
                cut = RaceSaveListing.CutMark(reader);

            var expected = new ConfigNode();
            mark.CopyTo(expected);
            // What ConfigNode.Parse calls the node it returns.
            expected.name = "root";
            Assert.Equal(expected.ToString(), ConfigNode.Parse(cut).ToString());
        }

        [Fact]
        public void ASinglePlayerCareerHasNoMark()
        {
            int read = 0;
            foreach (string save in FixtureCorpus.SaveDirs().Take(3))
            {
                using (var reader = new StreamReader(Path.Combine(save, "persistent.sfs")))
                    Assert.Null(RaceSaveListing.CutMark(reader));
                read++;
            }
            Assert.Equal(3, read);
            Assert.Null(RaceSaveListing.CutMark(new StringReader("")));
            // A file cut off inside the mark is no mark either.
            Assert.Null(RaceSaveListing.CutMark(new StringReader(
                "GAME\n{\n\tSCENARIO\n\t{\n\t\tname = " + RaceFormat.ScenarioModuleName + "\n")));
        }

        [Fact]
        public void Rows_NamesDatesNotesAndOrder()
        {
            RaceCreatePlan plan = RaceCreatePlanTests.Plan(), other = RaceCreatePlanTests.Plan();
            ConfigNode save = SaveWith(MarkNode(plan.Link));
            var day = new DateTime(2026, 12, 21, 20, 14, 0, DateTimeKind.Local);

            Write("good", SaveWith(MarkNode(other.Link)), other, day);
            Write("copy-a", save, plan, day.AddDays(-1));
            Write("copy-b", save, plan, day.AddDays(-2));
            Write("no-files", SaveWith(MarkNode(RaceCreatePlanTests.Plan().Link)), plan, day.AddDays(-3), race: false, local: false);
            // race.cfg of another race beside the save: its name is not this game's.
            Write("other-race-file", SaveWith(MarkNode(RaceCreatePlanTests.Plan().Link)), plan, day.AddDays(-4));
            ConfigNode newer = MarkNode(plan.Link), broken = MarkNode(plan.Link);
            newer.SetValue(RaceLinkCodec.KeyRaceLinkFormat, "99");
            broken.SetValue(RaceLinkCodec.KeySiteSlot, "many");
            Write("newer", SaveWith(newer), plan, day.AddDays(-5));
            Write("broken", SaveWith(broken), plan, day.AddDays(-6));
            Write("single", SaveWith(), plan, day);
            Write("backup", save, plan, day);
            File.WriteAllText(Path.Combine(Path.Combine(root, "backup"), PreParsekBackup.SentinelName), "good");
            Directory.CreateDirectory(Path.Combine(root, "scenarios"));

            List<RaceSaveRow> rows = Scan();
            Assert.Equal(new[] { "good", "copy-a", "copy-b", "no-files", "other-race-file", "newer", "broken" }, rows.Select(r => r.Save));
            Assert.Equal(new[] { "Mun or Bust", "Mun or Bust", "Mun or Bust", "no-files", "other-race-file", "newer", "broken" },
                rows.Select(r => r.Title));
            Assert.Equal(new[] { true, true, true, true, true, false, false }, rows.Select(r => r.Loads));
            Assert.Equal(new[] { null, "Same game and player as copy-b. Play only one.", "Same game and player as copy-a. Play only one.",
                RaceSaveListing.NoteFilesMissing, RaceSaveListing.NoteFilesMissing,
                RaceSaveListing.NoteNewer, RaceSaveListing.NoteUnreadable }, rows.Select(r => r.Problem));
            Assert.Equal(new[] { false, true, true, false, false, false, false }, rows.Select(r => r.HasTwin));
            Assert.Contains(log, l => l.Contains("[Race] Continue: saves=10 rows=7"));

            Assert.Equal("You play as Vera. mode of CAREER", RaceSetupDialog.DetailLine(rows[0], m => "mode of " + m));
            Assert.Equal(RaceSaveListing.NoteNewer, RaceSetupDialog.DetailLine(rows[5], m => m));
            Assert.Equal("Last played 21 Dec 2026, 20:14", RaceSetupDialog.DateLine(rows[0]));
            Assert.Equal("Last played 20 Dec 2026, 20:14. Save: copy-a", RaceSetupDialog.DateLine(rows[1]));
            rows[0].LastShared = rows[1].LastShared = day.AddMinutes(1);
            Assert.Equal("Last played 21 Dec 2026, 20:14. Shared 21 Dec, 20:15", RaceSetupDialog.DateLine(rows[0]));
            Assert.Equal("Last played 20 Dec 2026, 20:14. Save: copy-a", RaceSetupDialog.DateLine(rows[1]));
            Assert.Same(rows[0], RaceSaveListing.FirstToOffer(rows));
            rows.RemoveAt(0);
            Assert.Null(RaceSaveListing.FirstToOffer(rows));
        }

        [Theory]
        [InlineData("gone", RaceSaveListing.NoteFolderMissing, "missing=1 networkNotAsked=0")]
        [InlineData("there", null, "missing=0 networkNotAsked=0")]
        [InlineData("network", null, "missing=0 networkNotAsked=1")]
        [InlineData("throws", null, "missing=0 networkNotAsked=0")]
        public void TheFolderNote(string answer, string note, string logged)
        {
            RaceCreatePlan plan = RaceCreatePlanTests.Plan();
            Write("one", SaveWith(MarkNode(plan.Link)), plan, DateTime.Now);
            string asked = null;
            RaceSaveRow row = Assert.Single(Scan(path =>
            {
                asked = path;
                if (answer == "throws")
                    throw new IOException();
                return answer == "network" ? (bool?)null : answer == "there";
            }));
            Assert.Equal(RaceCreatePlanTests.Request().SharedFolderPath, asked);
            Assert.Equal(note, row.Problem);
            Assert.True(row.Loads);
            Assert.Contains(log, l => l.Contains("[Race] Continue: shared folders=1 " + logged));
            Assert.Equal(note != null, log.Any(l => l.Contains("Continue: save=one loads=True note=[" + note + "]")));
        }

        /// <summary>The game ended between the two renames of a swap; the main menu reads and puts nothing back.</summary>
        [Fact]
        public void ASwapCutOffHalfWay_IsReadRight_AndNothingIsWritten()
        {
            RaceCreatePlan plan = RaceCreatePlanTests.Plan();
            Write("cut", SaveWith(MarkNode(plan.Link)), plan, DateTime.Now);
            string files = Path.Combine(root, "cut", "Parsek", "Race"), local = Path.Combine(files, RaceManifestCodec.LocalFileName);
            File.Move(local, local + ".bak." + new string('a', 32));
            File.WriteAllBytes(local + ".tmp", new byte[] { 1 });
            string[] before = Directory.GetFiles(files).OrderBy(f => f, StringComparer.Ordinal).ToArray();
            RaceSaveRow row = Assert.Single(Scan());
            Assert.Null(row.Problem);
            Assert.Equal("Vera", row.PlayerName);
            Assert.Equal(before, Directory.GetFiles(files).OrderBy(f => f, StringComparer.Ordinal));

            // Two old files: nobody knows which one was whole.
            File.Copy(local + ".bak." + new string('a', 32), local + ".bak." + new string('b', 32));
            Assert.Equal(RaceSaveListing.NoteFilesMissing, Assert.Single(Scan()).Problem);
        }

        [Fact]
        public void ATestGameSaysSoAfterItsName()
        {
            RaceCreateRequest request = RaceCreatePlanTests.Request();
            request.TestGame = true;
            RaceCreatePlan plan;
            string reason;
            Assert.True(RaceCreatePlan.TryBuild(request, RaceCreatePlanTests.Install(), out plan, out reason), reason);
            Write("test", SaveWith(MarkNode(plan.Link)), plan, new DateTime(2026, 12, 21, 20, 14, 0, DateTimeKind.Local));
            Assert.Equal("Mun or Bust - Test game", Assert.Single(Scan()).Title);
        }

        [Fact]
        public void NoSavesFolderIsAnEmptyList()
        {
            var scan = new RaceSaveScan(Path.Combine(root, "missing"), path => true);
            scan.ReadNext();
            Assert.True(scan.Done);
            Assert.Empty(scan.Rows);
        }

        [Theory]
        // 1280x720 at UI scale 1, 1.5 and 2; 1920x1080 at 2.
        [InlineData(720f, 220f)]
        [InlineData(480f, 165f)]
        [InlineData(360f, 0f)]
        [InlineData(540f, 220f)]
        [InlineData(435f, 120f)]
        public void TheListOfModsLeavesRoomForTheRestOfItsPage(float room, float expected)
        {
            Assert.Equal(expected, RaceSetupDialog.ModListHeight(room));
        }
    }
}
