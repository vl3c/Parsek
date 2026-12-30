using System;
using Parsek.TestCommands;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>The pure half and dispatch rows of <c>KrashPractice op=</c>.</summary>
    [Collection("Sequential")]
    public class TestCommandKrashPracticeTests : IDisposable
    {
        public TestCommandKrashPracticeTests() { ParsekLog.SuppressLogging = true; }

        public void Dispose() { ParsekLog.ResetTestOverrides(); }

        private static DispatchResult Dispatch(TestCommandScene scene, bool loadInFlight = false)
        {
            return TestCommandDispatcher.DecideDispatch(
                TestCommandParser.ParseLine("id=1 cmd=KrashPractice op=over", 1),
                new DispatchState { Scene = scene, GameLoaded = true, SettingsPresent = true, LoadInFlight = loadInFlight });
        }

        [Fact]
        public void ItRunsInAnySceneOfALoadedGame_ButNotDuringALoad()
        {
            Assert.Equal(DispatchDecision.Execute, Dispatch(TestCommandScene.Editor).Decision);
            Assert.Equal(DispatchDecision.Execute, Dispatch(TestCommandScene.Flight).Decision);
            Assert.Equal(DispatchDecision.Execute, Dispatch(TestCommandScene.SpaceCenter).Decision);
            DispatchResult r = Dispatch(TestCommandScene.SpaceCenter, loadInFlight: true);
            Assert.NotEqual(DispatchDecision.Execute, r.Decision);
        }

        [Fact]
        public void TheOp_ParsesAndPrintsBack()
        {
            foreach (string raw in new[] { "start", "restart", "end", "over" })
            {
                Assert.Null(TestCommandKrashPractice.ParseOp(raw, out KrashPracticeOp op));
                Assert.Equal(raw, TestCommandKrashPractice.Token(op));
            }
            Assert.Equal(TestCommandKrashPractice.OpArgMissingReason, TestCommandKrashPractice.ParseOp(null, out _));
            Assert.Equal(TestCommandKrashPractice.OpArgInvalidReason, TestCommandKrashPractice.ParseOp("Start", out _));
        }

        [Theory]
        [InlineData("start", "Editor", false, 3, null)]
        [InlineData("start", "Editor", false, 0, "krashpractice-no-ship")]
        [InlineData("start", "Editor", true, 3, "krashpractice-already-running")]
        [InlineData("start", "Flight", false, 3, "krashpractice-wrong-scene")]
        [InlineData("restart", "Flight", true, 0, null)]
        [InlineData("restart", "Flight", false, 0, "krashpractice-not-running")]
        [InlineData("end", "Flight", true, 0, null)]
        [InlineData("end", "SpaceCenter", true, 0, "krashpractice-wrong-scene")]
        [InlineData("over", "SpaceCenter", true, 0, null)]
        public void TheGate(string raw, string sceneName, bool running, int parts, string expected)
        {
            TestCommandKrashPractice.ParseOp(raw, out KrashPracticeOp op);
            var scene = (TestCommandScene)Enum.Parse(typeof(TestCommandScene), sceneName);
            Assert.Equal(expected, TestCommandKrashPractice.DecideGate(op, scene, running, parts));
        }

        [Fact]
        public void Start_PressesLaunchAfterTheWindowWasDrawn_AndEndsWhenThePracticeFliesSettled()
        {
            KrashPracticePollAction Poll(bool pressed, int frames, int settled) => TestCommandKrashPractice.DecidePoll(
                KrashPracticeOp.Start, TestCommandScene.Editor, pressed, frames, 0, settled, false);
            Assert.Equal(KrashPracticePollAction.NotYet, Poll(false, TestCommandKrashPractice.WindowFrames - 1, 0));
            Assert.Equal(KrashPracticePollAction.PressLaunch, Poll(false, TestCommandKrashPractice.WindowFrames, 0));
            Assert.Equal(KrashPracticePollAction.NotYet, Poll(true, 999, TestCommandKrashPractice.SettleFrames - 1));
            Assert.Equal(KrashPracticePollAction.Ok, Poll(true, 999, TestCommandKrashPractice.SettleFrames));
        }

        [Fact]
        public void End_ClosesTheResultsWindow_AndEndsInTheEditor()
        {
            Assert.Equal(KrashPracticePollAction.NotYet, TestCommandKrashPractice.DecidePoll(KrashPracticeOp.End,
                TestCommandScene.Flight, false, 5, TestCommandKrashPractice.ResultsFrames - 1, 0, false));
            Assert.Equal(KrashPracticePollAction.CloseResults, TestCommandKrashPractice.DecidePoll(KrashPracticeOp.End,
                TestCommandScene.Flight, false, 40, TestCommandKrashPractice.ResultsFrames, 0, false));
            Assert.True(TestCommandKrashPractice.IsSettled(KrashPracticeOp.End, TestCommandScene.Editor, false, true));
            Assert.False(TestCommandKrashPractice.IsSettled(KrashPracticeOp.End, TestCommandScene.Flight, false, true));
        }

        [Fact]
        public void APracticeIsOnlyOver_WhenItsFlagIsGoneFromTheLoadedGame()
        {
            Assert.False(TestCommandKrashPractice.IsSettled(KrashPracticeOp.Over, TestCommandScene.SpaceCenter, true, true));
            Assert.True(TestCommandKrashPractice.IsSettled(KrashPracticeOp.Over, TestCommandScene.SpaceCenter, false, true));
            Assert.True(TestCommandKrashPractice.IsSettled(KrashPracticeOp.Start, TestCommandScene.Flight, true, true));
            Assert.False(TestCommandKrashPractice.IsSettled(KrashPracticeOp.Restart, TestCommandScene.Flight, true, false));
        }

        [Fact]
        public void TheMainMenuAndTheBudget_EndTheStep()
        {
            Assert.Equal(KrashPracticePollAction.ReturnedToMenu, TestCommandKrashPractice.DecidePoll(
                KrashPracticeOp.End, TestCommandScene.MainMenu, false, 5, 0, 0, false));
            Assert.Equal(KrashPracticePollAction.Timeout, TestCommandKrashPractice.DecidePoll(
                KrashPracticeOp.Over, TestCommandScene.SpaceCenter, false, 5, 0, 0, true));
        }

        [Fact]
        public void TheCompleteLine_NamesWhatALaneReads()
        {
            Assert.Equal("krashpractice complete: op=end scene=EDITOR running=false parsekOff=false ut=123.4"
                + " funds=24500.5 elapsed=6.0s", TestCommandKrashPractice.FormatCompleteLine(KrashPracticeOp.End,
                "EDITOR", false, false, 123.44, TestCommandKrashPractice.FormatFunds(24500.5), 6.0));
            Assert.Equal("n/a", TestCommandKrashPractice.FormatFunds(null));
        }
    }
}
