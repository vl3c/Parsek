using System.Globalization;
using System.Linq;
using System.Threading;
using Parsek.TestCommands;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The pure half and dispatch rows of <c>TrackingStationTerminate pid=</c>: a player's
    /// Delete in the Tracking Station. The live presses are the applier's, proved by lanes
    /// TSD-1 / TSD-2.
    /// </summary>
    public class TestCommandTrackingStationTerminateTests
    {
        private const string Verb = "TrackingStationTerminate";

        private static TsTerminatePollAction Poll(
            string phase, bool inTs = true, int frames = 1, bool selected = false,
            bool deleteLive = false, bool popup = false, bool present = true, bool expired = false)
            => TestCommandTrackingStationTerminate.DecidePoll(
                (TsTerminatePhase)System.Enum.Parse(typeof(TsTerminatePhase), phase),
                inTs, frames, selected, deleteLive, popup, present, expired);

        [Theory]
        [InlineData(null, "tsterminate-pid-arg-missing")]
        [InlineData("", "tsterminate-pid-arg-missing")]
        [InlineData("0", "tsterminate-pid-arg-invalid")]
        [InlineData("-5", "tsterminate-pid-arg-invalid")]
        [InlineData("4294967296", "tsterminate-pid-arg-invalid")]
        [InlineData("12", null)]
        public void ParsePid_RefusesTyped(string raw, string reason)
        {
            Assert.Equal(reason, TestCommandTrackingStationTerminate.ParsePid(raw, out uint pid));
            Assert.Equal(reason == null ? 12u : 0u, pid);
        }

        [Theory]
        [InlineData("TrackingStation", true, false, true, true, null)]
        [InlineData("SpaceCenter", true, false, true, true, "tsterminate-wrong-scene")]
        [InlineData("Flight", true, false, true, true, "tsterminate-wrong-scene")]
        [InlineData("TrackingStation", false, false, true, true, "tsterminate-wrong-scene")]
        [InlineData("TrackingStation", true, true, false, false, "tsterminate-target-is-ghost")]
        [InlineData("TrackingStation", true, false, false, false, "tsterminate-vessel-not-found")]
        [InlineData("TrackingStation", true, false, true, false, "tsterminate-not-owned")]
        public void DecideGate_RefusesBeforeAnySideEffect(
            string scene, bool tsUp, bool ghost, bool found, bool owned, string expected)
        {
            Assert.Equal(expected, TestCommandTrackingStationTerminate.DecideGate(
                (TestCommandScene)System.Enum.Parse(typeof(TestCommandScene), scene), tsUp, ghost, found, owned));
        }

        [Fact]
        public void Poll_SelectsThenPressesOnlyALiveDeleteButton()
        {
            int retry = TestCommandTrackingStationTerminate.SelectRetryFrames;
            Assert.Equal(TsTerminatePollAction.SelectVessel, Poll("Selecting", frames: retry - 1));
            Assert.Equal(TsTerminatePollAction.SelectFailed, Poll("Selecting", frames: retry));
            Assert.Equal(TsTerminatePollAction.PressDelete, Poll("Selecting", selected: true, deleteLive: true));
            // The claimed-vessel hold: a greyed Delete is refused, never pressed.
            Assert.Equal(TsTerminatePollAction.ButtonLocked, Poll("Selecting", selected: true));
        }

        [Fact]
        public void Poll_AnswersTheConfirmThenWaitsForTheVesselToGo()
        {
            int wait = TestCommandTrackingStationTerminate.ConfirmWaitFrames;
            Assert.Equal(TsTerminatePollAction.NotYet, Poll("Confirming", frames: wait - 1));
            Assert.Equal(TsTerminatePollAction.AnswerConfirm, Poll("Confirming", frames: wait, popup: true));
            Assert.Equal(TsTerminatePollAction.ConfirmNotFound, Poll("Confirming", frames: wait));

            int settle = TestCommandTrackingStationTerminate.RemovedSettleFrames;
            int gone = TestCommandTrackingStationTerminate.RemovedWaitFrames;
            Assert.Equal(TsTerminatePollAction.NotYet, Poll("Terminated", frames: settle - 1, present: false));
            Assert.Equal(TsTerminatePollAction.Ok, Poll("Terminated", frames: settle, present: false));
            Assert.Equal(TsTerminatePollAction.NotYet, Poll("Terminated", frames: gone - 1));
            Assert.Equal(TsTerminatePollAction.NotRemoved, Poll("Terminated", frames: gone));
        }

        [Theory]
        [InlineData("Selecting")]
        [InlineData("Confirming")]
        [InlineData("Terminated")]
        public void Poll_LeavingTheSceneOrTheBudgetEndsEveryPhase(string phase)
        {
            Assert.Equal(TsTerminatePollAction.LeftTrackingStation, Poll(phase, inTs: false, present: false));
            Assert.Equal(TsTerminatePollAction.Timeout, Poll(phase, expired: true, popup: true, selected: true));
        }

        [Fact]
        public void Reasons_AreTheWireContract()
        {
            Assert.Equal(new[]
            {
                TestCommandTrackingStationTerminate.PidArgMissingReason,
                TestCommandTrackingStationTerminate.PidArgInvalidReason,
                TestCommandTrackingStationTerminate.WrongSceneReason,
                TestCommandTrackingStationTerminate.TargetIsGhostReason,
                TestCommandTrackingStationTerminate.VesselNotFoundReason,
                TestCommandTrackingStationTerminate.NotOwnedReason,
                TestCommandTrackingStationTerminate.ButtonLockedReason,
            }, TestCommandTrackingStationTerminate.Reasons);
            Assert.Equal(new[]
            {
                TestCommandTrackingStationTerminate.SelectFailedReason,
                TestCommandTrackingStationTerminate.ConfirmNotFoundReason,
                TestCommandTrackingStationTerminate.NotTerminatedReason,
                TestCommandTrackingStationTerminate.NotRemovedReason,
                TestCommandTrackingStationTerminate.LeftTrackingStationReason,
                TestCommandTrackingStationTerminate.TimeoutReason,
            }, TestCommandTrackingStationTerminate.ErrorReasons);
        }

        [Fact]
        public void PayloadAndLines_AreInvariantAndGrepStable()
        {
            CultureInfo saved = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = new CultureInfo("de-DE");
                var p = TestCommandTrackingStationTerminate.BuildOkPayload(77u, "Pod", 1, 1234.5);
                Assert.Equal("pid=77 vessel=Pod crew=1 terminated=true ut=1234.5",
                    string.Join(" ", p.Select(kv => kv.Key + "=" + kv.Value)));
                Assert.Equal("tsterminate pressed pid=77 vessel=Pod situation=ORBITING crew=1 ut=1234.5",
                    TestCommandTrackingStationTerminate.FormatPressedLine(77u, "Pod", "ORBITING", 1, 1234.5));
                Assert.Equal("tsterminate complete pid=77 vessel=Pod ut=1234.5 crew=[Jeb:Missing@8434.5] elapsed=0.2s",
                    TestCommandTrackingStationTerminate.FormatCompleteLine(77u, "Pod", 1234.5,
                        TestCommandTrackingStationTerminate.FormatCrewStatus("Jeb", "Missing", 8434.5), 0.2));
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = saved;
            }
        }

        [Fact]
        public void Dispatch_ExecutesInTheTrackingStationAndNotOverALoadOrAMergeJournal()
        {
            var cmd = TestCommandParser.ParseLine("id=1 cmd=" + Verb + " pid=42", 1);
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
