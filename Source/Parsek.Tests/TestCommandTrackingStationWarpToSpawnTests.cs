using System;
using System.Globalization;
using System.Linq;
using System.Threading;
using Parsek.TestCommands;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The pure half and dispatch rows of <c>TrackingStationWarpToSpawn rec=</c>: a ghost's popup
    /// in the Tracking Station and its Warp to Spawn button.
    /// </summary>
    public class TestCommandTrackingStationWarpToSpawnTests
    {
        private const string Verb = "TrackingStationWarpToSpawn";

        private static string Poll(string phase, int frames = 0, bool inTs = true, bool popup = false,
            bool button = true, bool enabled = false, bool ship = false, bool selected = false, bool expired = false)
            => TestCommandTrackingStationWarpToSpawn.DecidePoll(
                (TsWarpPhase)Enum.Parse(typeof(TsWarpPhase), phase),
                inTs, frames, popup, button, enabled, ship, selected, expired).ToString();

        [Fact]
        public void ParseRec_RequiresAnId()
        {
            Assert.Equal("tswarp-rec-arg-missing", TestCommandTrackingStationWarpToSpawn.ParseRec(null));
            Assert.Equal("tswarp-rec-arg-missing", TestCommandTrackingStationWarpToSpawn.ParseRec(" "));
            Assert.Null(TestCommandTrackingStationWarpToSpawn.ParseRec("abc"));
        }

        [Theory]
        [InlineData("SpaceCenter", true, true, true, true, "tswarp-wrong-scene")]
        [InlineData("Flight", true, true, true, true, "tswarp-wrong-scene")]
        [InlineData("TrackingStation", false, true, true, true, "tswarp-wrong-scene")]
        [InlineData("TrackingStation", true, false, false, true, "tswarp-recording-not-found")]
        [InlineData("TrackingStation", true, true, false, true, "tswarp-no-ghost")]
        [InlineData("TrackingStation", true, true, true, false, "tswarp-click-unavailable")]
        [InlineData("TrackingStation", true, true, true, true, null)]
        public void Gate_OnlyAGhostInTheTrackingStation(string scene, bool up, bool rec, bool ghost,
            bool click, string expected)
        {
            Assert.Equal(expected, TestCommandTrackingStationWarpToSpawn.DecideGate(
                (TestCommandScene)Enum.Parse(typeof(TestCommandScene), scene), up, rec, ghost, click));
        }

        [Fact]
        public void Poll_PressesOnlyTheLiveButtonOfTheGhostsOwnPopup()
        {
            int wait = TestCommandTrackingStationWarpToSpawn.PopupWaitFrames;
            Assert.Equal("NotYet", Poll("Opening", frames: wait - 1));
            Assert.Equal("PopupNotOpened", Poll("Opening", frames: wait));
            Assert.Equal("PopupNotOpened", Poll("Opening", frames: wait, popup: true, button: false));
            Assert.Equal("ButtonGreyed", Poll("Opening", popup: true));
            Assert.Equal("Press", Poll("Opening", popup: true, enabled: true));
        }

        [Fact]
        public void Poll_AnswersOkOnlyForAShipThatIsThereAndSelected()
        {
            int settle = TestCommandTrackingStationWarpToSpawn.SpawnSettleFrames;
            int wait = TestCommandTrackingStationWarpToSpawn.SpawnWaitFrames;
            Assert.Equal("NotYet", Poll("Pressed", frames: settle - 1, ship: true, selected: true));
            Assert.Equal("Ok", Poll("Pressed", frames: settle, ship: true, selected: true));
            Assert.Equal("NotYet", Poll("Pressed", frames: wait - 1, ship: true));
            Assert.Equal("NotSelected", Poll("Pressed", frames: wait, ship: true));
            Assert.Equal("NotSpawned", Poll("Pressed", frames: wait));
        }

        [Theory]
        [InlineData("Opening")]
        [InlineData("Pressed")]
        public void Poll_LeavingOrExpiring_EndsEveryPhase(string phase)
        {
            Assert.Equal("LeftTrackingStation", Poll(phase, inTs: false, popup: true, enabled: true));
            Assert.Equal("Timeout", Poll(phase, expired: true, popup: true, enabled: true));
        }

        [Fact]
        public void Reasons_AreTheDeclaredConstants_InGateOrder()
        {
            Assert.Equal(new[]
            {
                TestCommandTrackingStationWarpToSpawn.RecArgMissingReason,
                TestCommandTrackingStationWarpToSpawn.WrongSceneReason,
                TestCommandTrackingStationWarpToSpawn.RecordingNotFoundReason,
                TestCommandTrackingStationWarpToSpawn.NoGhostReason,
                TestCommandTrackingStationWarpToSpawn.ClickUnavailableReason,
                TestCommandTrackingStationWarpToSpawn.ButtonGreyedReason,
            }, TestCommandTrackingStationWarpToSpawn.Reasons);
            Assert.Equal(new[]
            {
                TestCommandTrackingStationWarpToSpawn.PopupNotOpenedReason,
                TestCommandTrackingStationWarpToSpawn.NotSpawnedReason,
                TestCommandTrackingStationWarpToSpawn.NotSelectedReason,
                TestCommandTrackingStationWarpToSpawn.LeftTrackingStationReason,
                TestCommandTrackingStationWarpToSpawn.TimeoutReason,
            }, TestCommandTrackingStationWarpToSpawn.ErrorReasons);
        }

        [Fact]
        public void Lines_AreInvariant_AndSayWhetherTheClockLandedWhereTheButtonPromised()
        {
            CultureInfo saved = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = new CultureInfo("de-DE");
                Assert.Equal("tswarp pressed rec=r1 ghostPid=5 label='Warp to Spawn (20s)' ut=370.25 promisedUT=390.50",
                    TestCommandTrackingStationWarpToSpawn.FormatPressedLine("r1", 5u, "Warp to Spawn (20s)", 370.25, 390.5));
                var p = TestCommandTrackingStationWarpToSpawn.BuildOkPayload("r1", 5u, 390.5, 390.5, 77u, "Probe", true);
                Assert.Equal("tswarp complete rec=r1 ghostPid=5 promisedUT=390.50 landedUT=390.50 onTime=true "
                    + "pid=77 vessel=Probe selected=true fly=true",
                    TestCommandTrackingStationWarpToSpawn.FormatCompleteLine(p));
                p = TestCommandTrackingStationWarpToSpawn.BuildOkPayload("r1", 5u, 390.5, 390.6, 77u, "Probe", false);
                Assert.Equal("false", p.Single(kv => kv.Key == "onTime").Value);
                Assert.Equal("false", p.Single(kv => kv.Key == "fly").Value);
                // The recording was gone at the press: never on time.
                Assert.False(TestCommandTrackingStationWarpToSpawn.IsOnTime(double.NaN, 390.5));
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = saved;
            }
        }

        [Fact]
        public void Dispatch_ExecutesInTheTrackingStationAndNotOverALoadOrAMergeJournal()
        {
            var cmd = TestCommandParser.ParseLine("id=1 cmd=" + Verb + " rec=abc", 1);
            var st = new DispatchState
            {
                Scene = TestCommandScene.TrackingStation, GameLoaded = true, SettingsPresent = true,
            };
            Assert.Equal(DispatchDecision.Execute, TestCommandDispatcher.DecideDispatch(cmd, st).Decision);
            st.MergeJournalInFlight = true;
            Assert.Equal("merge-journal-in-flight", TestCommandDispatcher.DecideDispatch(cmd, st).Reason);
            st.LoadInFlight = true;
            Assert.Equal("load-in-flight", TestCommandDispatcher.DecideDispatch(cmd, st).Reason);
            Assert.Equal(60.0, DeferralBudget.BudgetSeconds(Verb));
        }
    }
}
