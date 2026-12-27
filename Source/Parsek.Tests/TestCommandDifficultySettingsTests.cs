using System.Globalization;
using System.Linq;
using System.Threading;
using Parsek.TestCommands;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The pure half and dispatch rows of <c>DifficultySettings</c>: the career's difficulty
    /// sliders through stock's own mid-career dialog, or read. The live dialog is the
    /// applier's, proved by lanes DIF-1 to DIF-3.
    /// </summary>
    public class TestCommandDifficultySettingsTests
    {
        private const string Verb = "DifficultySettings";

        private static string Parse(string args, out DifficultySettingsChange change, out string badKey)
        {
            var map = args.Split(new[] { ' ' }, System.StringSplitOptions.RemoveEmptyEntries)
                .Select(a => a.Split('=')).ToDictionary(a => a[0], a => a[1]);
            return TestCommandDifficultySettings.ParseChange(
                k => map.TryGetValue(k, out string v) ? v : null, out change, out badKey);
        }

        private static DifficultySettingsValues Normal() => new DifficultySettingsValues
        {
            FundsGain = 1f, ScienceGain = 1f, RepGain = 1f, FundsLoss = 1f, RepLoss = 1f,
            CrewRespawn = true, AllowNegative = false, Preset = "Normal", AllowNegativeLock = "off",
        };

        [Fact]
        public void Parse_NoArgsIsARead()
        {
            Assert.Null(Parse("", out var change, out _));
            Assert.True(change.IsEmpty);
        }

        [Theory]
        [InlineData("0.1", 0.1f)]
        [InlineData("0.5", 0.5f)]
        [InlineData("1", 1f)]
        [InlineData("1.3", 1.3f)]
        [InlineData("10", 10f)]
        public void Parse_MultiplierIsASliderPosition(string raw, float expected)
        {
            Assert.Null(Parse("fundsGain=" + raw, out var change, out _));
            Assert.Equal(expected, change.FundsGain);
            Assert.False(change.IsEmpty);
            Assert.Null(change.RepLoss);
        }

        [Theory]
        [InlineData("fundsGain=0", "difficultysettings-multiplier-arg-invalid", "fundsGain")]
        [InlineData("scienceGain=0.55", "difficultysettings-multiplier-arg-invalid", "scienceGain")]
        [InlineData("repGain=10.1", "difficultysettings-multiplier-arg-invalid", "repGain")]
        [InlineData("fundsLoss=-1", "difficultysettings-multiplier-arg-invalid", "fundsLoss")]
        [InlineData("repLoss=1e1", "difficultysettings-multiplier-arg-invalid", "repLoss")]
        [InlineData("crewRespawn=yes", "difficultysettings-switch-arg-invalid", "crewRespawn")]
        [InlineData("allowNegative=True", "difficultysettings-switch-arg-invalid", "allowNegative")]
        public void Parse_RefusesWhatTheDialogCannotHold(string args, string reason, string key)
        {
            Assert.Equal(reason, Parse(args, out _, out string badKey));
            Assert.Equal(key, badKey);
        }

        [Theory]
        [InlineData("SpaceCenter", true, true, false, null)]
        [InlineData("Flight", true, true, false, null)]
        [InlineData("TrackingStation", true, true, false, "difficultysettings-wrong-scene")]
        [InlineData("Editor", true, false, false, "difficultysettings-wrong-scene")]
        [InlineData("SpaceCenter", false, true, false, "difficultysettings-not-career")]
        [InlineData("SpaceCenter", true, true, true, "difficultysettings-dialog-already-open")]
        [InlineData("SpaceCenter", true, false, true, null)]
        public void DecideGate_RefusesBeforeTheDialogOpens(
            string scene, bool career, bool change, bool open, string expected)
        {
            Assert.Equal(expected, TestCommandDifficultySettings.DecideGate(
                (TestCommandScene)System.Enum.Parse(typeof(TestCommandScene), scene), career, change, open));
        }

        [Fact]
        public void Poll_LeavesTheDialogUpUntilItsStartRan_ThenWaitsForItsLockToDrop()
        {
            int settle = TestCommandDifficultySettings.OpenSettleFrames;
            int wait = TestCommandDifficultySettings.DialogWaitFrames;
            int close = TestCommandDifficultySettings.CloseSettleFrames;
            Assert.Equal(DifficultySettingsPollAction.NotYet, Poll(false, true, true, settle - 1));
            Assert.Equal(DifficultySettingsPollAction.ApplyAndAccept, Poll(false, true, true, settle));
            Assert.Equal(DifficultySettingsPollAction.NotYet, Poll(false, false, true, wait - 1));
            Assert.Equal(DifficultySettingsPollAction.DialogNotFound, Poll(false, false, true, wait));
            Assert.Equal(DifficultySettingsPollAction.NotYet, Poll(true, false, false, close - 1));
            Assert.Equal(DifficultySettingsPollAction.Ok, Poll(true, false, false, close));
            Assert.Equal(DifficultySettingsPollAction.NotYet, Poll(true, false, true, wait - 1));
            Assert.Equal(DifficultySettingsPollAction.DialogNotClosed, Poll(true, false, true, wait));
            Assert.Equal(DifficultySettingsPollAction.DialogNotClosed, Poll(true, true, false, wait));
            Assert.Equal(DifficultySettingsPollAction.Timeout,
                TestCommandDifficultySettings.DecidePoll(true, false, false, close, true));
        }

        private static DifficultySettingsPollAction Poll(bool pressed, bool dialog, bool locked, int frames)
            => TestCommandDifficultySettings.DecidePoll(pressed, dialog, locked, frames, false);

        [Fact]
        public void Expected_ChangesOnlyWhatWasAsked_AndSameSettingsSeesEveryField()
        {
            Assert.Null(Parse("fundsGain=0.5 crewRespawn=false", out var change, out _));
            var after = TestCommandDifficultySettings.Expected(Normal(), change);
            Assert.Equal(0.5f, after.FundsGain);
            Assert.False(after.CrewRespawn);
            Assert.Equal(1f, after.RepLoss);
            Assert.False(TestCommandDifficultySettings.SameSettings(Normal(), after));

            foreach (string one in new[] { "fundsGain=2", "scienceGain=2", "repGain=2", "fundsLoss=2",
                "repLoss=2", "crewRespawn=false", "allowNegative=true" })
            {
                Assert.Null(Parse(one, out var c, out _));
                Assert.False(TestCommandDifficultySettings.SameSettings(
                    Normal(), TestCommandDifficultySettings.Expected(Normal(), c)), one);
            }
            var custom = Normal();
            custom.Preset = "Custom";
            Assert.True(TestCommandDifficultySettings.SameSettings(Normal(), custom));
        }

        [Fact]
        public void Reasons_AreTheWireContract()
        {
            Assert.Equal(new[]
            {
                TestCommandDifficultySettings.MultiplierArgInvalidReason,
                TestCommandDifficultySettings.SwitchArgInvalidReason,
                TestCommandDifficultySettings.WrongSceneReason,
                TestCommandDifficultySettings.NotCareerReason,
                TestCommandDifficultySettings.DialogAlreadyOpenReason,
                TestCommandDifficultySettings.AllowNegativeLockedReason,
            }, TestCommandDifficultySettings.Reasons);
            Assert.Equal(new[]
            {
                TestCommandDifficultySettings.DialogNotFoundReason,
                TestCommandDifficultySettings.ButtonNotFoundReason,
                TestCommandDifficultySettings.NotAppliedReason,
                TestCommandDifficultySettings.DialogNotClosedReason,
                TestCommandDifficultySettings.TimeoutReason,
            }, TestCommandDifficultySettings.ErrorReasons);
        }

        [Fact]
        public void FormatLine_IsInvariantAndGrepStable()
        {
            CultureInfo saved = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = new CultureInfo("de-DE");
                Assert.Equal("difficultysettings op=read fundsGain=1.0 scienceGain=1.0 repGain=1.0 fundsLoss=1.0 "
                    + "repLoss=1.0 crewRespawn=true allowNegative=false allowNegativeLock=off preset=Normal",
                    TestCommandDifficultySettings.FormatLine("read", Normal()));
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = saved;
            }
        }

        [Fact]
        public void Dispatch_WaitsForAGameThenExecutes()
        {
            var cmd = TestCommandParser.ParseLine("id=1 cmd=" + Verb + " fundsGain=0.5", 1);
            var st = new DispatchState
            {
                Scene = TestCommandScene.Flight, GameLoaded = true, SettingsPresent = true,
            };
            Assert.Equal(DispatchDecision.Execute, TestCommandDispatcher.DecideDispatch(cmd, st).Decision);
            st.Scene = TestCommandScene.Loading;
            Assert.Equal(DispatchDecision.Defer, TestCommandDispatcher.DecideDispatch(cmd, st).Decision);
            Assert.Equal(60.0, DeferralBudget.BudgetSeconds(Verb));
        }
    }
}
