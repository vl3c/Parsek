using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using Parsek.TestCommands;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The pure half and dispatch rows of <c>CleanVessel pid= guid=</c>: stock's auto-clean
    /// (a quick recovery) of a named non-active, unloaded vessel on the home world in FLIGHT
    /// (todo ABANDONED-STAGE-REFLY-RECOVERY-LANE).
    /// </summary>
    public class TestCommandCleanVesselTests
    {
        private const string Verb = "CleanVessel";
        private const string GuidN = "0123456789abcdef0123456789abcdef";

        private static DispatchState At(TestCommandScene scene) => new DispatchState
        {
            Scene = scene,
            GameLoaded = true,
            SettingsPresent = true,
        };

        private static ParsedCommand Cmd(string args)
            => TestCommandParser.ParseLine("id=1 cmd=" + Verb + " " + args, 1);

        private static string Value(List<KeyValuePair<string, string>> payload, string key)
            => payload.Single(kv => kv.Key == key).Value;

        // DecidePoll with every input named; defaults describe a settled FLIGHT scene a few
        // frames after a clean that recovered and removed the vessel.
        private static CleanVesselPollAction Poll(
            TestCommandScene scene = TestCommandScene.Flight, bool gameLoaded = true,
            int sinceClean = 5, bool recovered = true, int sinceRecovered = 5,
            bool present = false, bool expired = false)
            => TestCommandCleanVessel.DecidePoll(
                scene, gameLoaded, sinceClean, recovered, sinceRecovered, present, expired);

        // ----- dispatch -----

        [Fact]
        public void Dispatch_InFlight_Executes()
        {
            var r = TestCommandDispatcher.DecideDispatch(
                Cmd("pid=42 guid=" + GuidN), At(TestCommandScene.Flight));
            Assert.Equal(DispatchDecision.Execute, r.Decision);
        }

        [Theory]
        [InlineData("SpaceCenter")]
        [InlineData("TrackingStation")]
        [InlineData("Editor")]
        public void Dispatch_OutsideFlight_DoesNotExecute(string sceneName)
        {
            var scene = (TestCommandScene)Enum.Parse(typeof(TestCommandScene), sceneName);
            var r = TestCommandDispatcher.DecideDispatch(Cmd("pid=42 guid=" + GuidN), At(scene));
            Assert.NotEqual(DispatchDecision.Execute, r.Decision);
        }

        [Fact]
        public void Dispatch_LoadInFlight_RejectsAheadOfMergeJournal()
        {
            var st = At(TestCommandScene.Flight);
            st.LoadInFlight = true;
            st.MergeJournalInFlight = true;
            var r = TestCommandDispatcher.DecideDispatch(Cmd("pid=42 guid=" + GuidN), st);
            Assert.Equal(DispatchDecision.Reject, r.Decision);
            Assert.Equal("load-in-flight", r.Reason);
        }

        [Fact]
        public void Dispatch_MergeJournalInFlight_Rejects()
        {
            var st = At(TestCommandScene.Flight);
            st.MergeJournalInFlight = true;
            var r = TestCommandDispatcher.DecideDispatch(Cmd("pid=42 guid=" + GuidN), st);
            Assert.Equal(DispatchDecision.Reject, r.Decision);
            Assert.Equal("merge-journal-in-flight", r.Reason);
        }

        [Fact]
        public void Budget_Requirement_Class_AndMutation()
        {
            Assert.Equal(TestCommandCleanVessel.Verb, Verb);
            Assert.Equal(60.0, DeferralBudget.BudgetSeconds(Verb));
            Assert.Equal(VerbSceneRequirement.RequiresFlight, TestCommandDispatcher.RequirementFor(Verb));
            Assert.Equal(TestCommandVerbClass.Implemented, TestCommandVerbs.Classify(Verb));
            Assert.True(TestCommandVerbs.IsStateMutatingVerb(Verb));
        }

        // ----- args -----

        [Theory]
        [InlineData("1", 1u)]
        [InlineData("1344998135", 1344998135u)]
        [InlineData("4294967295", 4294967295u)]
        public void ParsePid_Accepts(string raw, uint expected)
        {
            Assert.Null(TestCommandCleanVessel.ParsePid(raw, out uint pid));
            Assert.Equal(expected, pid);
        }

        [Theory]
        [InlineData(null, "cleanvessel-pid-arg-missing")]
        [InlineData("", "cleanvessel-pid-arg-missing")]
        [InlineData("0", "cleanvessel-pid-arg-invalid")]
        [InlineData("-5", "cleanvessel-pid-arg-invalid")]
        [InlineData(" 5", "cleanvessel-pid-arg-invalid")]
        [InlineData("1.0", "cleanvessel-pid-arg-invalid")]
        [InlineData("4294967296", "cleanvessel-pid-arg-invalid")]
        [InlineData("${stage.pid}", "cleanvessel-pid-arg-invalid")]
        public void ParsePid_Refuses(string raw, string reason)
        {
            Assert.Equal(reason, TestCommandCleanVessel.ParsePid(raw, out uint pid));
            Assert.Equal(0u, pid);
        }

        [Theory]
        [InlineData(GuidN)]
        [InlineData("01234567-89ab-cdef-0123-456789abcdef")]
        [InlineData("{01234567-89AB-CDEF-0123-456789ABCDEF}")]
        public void ParseGuid_AcceptsEveryGuidFormat_AsOneLaunch(string raw)
        {
            Assert.Null(TestCommandCleanVessel.ParseGuid(raw, out Guid guid));
            Assert.Equal(GuidN, TestCommandCleanVessel.FormatGuid(guid));
        }

        [Theory]
        [InlineData(null, "cleanvessel-guid-arg-missing")]
        [InlineData("", "cleanvessel-guid-arg-missing")]
        [InlineData("00000000000000000000000000000000", "cleanvessel-guid-arg-invalid")]
        [InlineData("not-a-guid", "cleanvessel-guid-arg-invalid")]
        [InlineData(" " + GuidN, "cleanvessel-guid-arg-invalid")]
        [InlineData("${stage.guid}", "cleanvessel-guid-arg-invalid")]
        public void ParseGuid_Refuses(string raw, string reason)
        {
            Assert.Equal(reason, TestCommandCleanVessel.ParseGuid(raw, out Guid guid));
            Assert.Equal(Guid.Empty, guid);
        }

        // ----- gate -----

        [Theory]
        // ghost, pidFound, guidMatches, drone, active, loaded, home -> reason
        [InlineData(false, true, true, false, false, false, true, null)]
        [InlineData(true, false, false, false, false, false, false, "cleanvessel-target-is-ghost")]
        [InlineData(false, false, false, false, false, false, false, "cleanvessel-vessel-not-found")]
        // A real vessel with the pid but another launch: a craft-baked pid, never a match.
        [InlineData(false, true, false, false, false, false, true, "cleanvessel-launch-mismatch")]
        [InlineData(true, true, false, false, false, false, true, "cleanvessel-launch-mismatch")]
        [InlineData(false, true, true, true, false, false, true, "cleanvessel-target-is-drone")]
        [InlineData(false, true, true, false, true, true, true, "cleanvessel-target-is-active")]
        [InlineData(false, true, true, false, false, true, true, "cleanvessel-target-loaded")]
        // Away from the home world stock's clean removes the vessel with no recovery.
        [InlineData(false, true, true, false, false, false, false, "cleanvessel-not-home-world")]
        public void DecideGate_RefusesInOrder(
            bool ghost, bool found, bool guidMatches, bool drone, bool active, bool loaded,
            bool home, string expected)
        {
            Assert.Equal(expected, TestCommandCleanVessel.DecideGate(
                ghost, found, guidMatches, drone, active, loaded, home));
        }

        [Fact]
        public void Reasons_AreTheNamedConstants_InGateOrder()
        {
            Assert.Equal(new[]
            {
                TestCommandCleanVessel.PidArgMissingReason,
                TestCommandCleanVessel.PidArgInvalidReason,
                TestCommandCleanVessel.GuidArgMissingReason,
                TestCommandCleanVessel.GuidArgInvalidReason,
                TestCommandCleanVessel.TargetIsGhostReason,
                TestCommandCleanVessel.VesselNotFoundReason,
                TestCommandCleanVessel.LaunchMismatchReason,
                TestCommandCleanVessel.TargetIsDroneReason,
                TestCommandCleanVessel.TargetIsActiveReason,
                TestCommandCleanVessel.TargetLoadedReason,
                TestCommandCleanVessel.NotHomeWorldReason,
            }, TestCommandCleanVessel.Reasons);
            Assert.Equal(new[]
            {
                TestCommandCleanVessel.NotRecoveredReason,
                TestCommandCleanVessel.NotRemovedReason,
                TestCommandCleanVessel.ReturnedToMenuReason,
                TestCommandCleanVessel.TimeoutReason,
            }, TestCommandCleanVessel.ErrorReasons);
            var all = TestCommandCleanVessel.Reasons.Concat(TestCommandCleanVessel.ErrorReasons).ToArray();
            Assert.Equal(all.Length, all.Distinct().Count());
            Assert.All(all, r => Assert.StartsWith("cleanvessel-", r));
        }

        // ----- completion -----

        [Fact]
        public void Poll_RecoveredRemovedAndSettled_IsOk()
        {
            int settle = TestCommandCleanVessel.SettleFrames;
            Assert.Equal(CleanVesselPollAction.Ok, Poll(sinceRecovered: settle));
            Assert.Equal(CleanVesselPollAction.NotYet, Poll(sinceRecovered: settle - 1));
            // Not settled into a loaded FLIGHT scene: wait, never OK.
            Assert.Equal(CleanVesselPollAction.NotYet, Poll(scene: TestCommandScene.Loading));
            Assert.Equal(CleanVesselPollAction.NotYet, Poll(gameLoaded: false));
        }

        [Fact]
        public void Poll_NoRecovery_WaitsThenFails()
        {
            int bound = TestCommandCleanVessel.RecoverWaitFrames;
            Assert.Equal(CleanVesselPollAction.NotYet, Poll(recovered: false, sinceClean: bound - 1));
            Assert.Equal(CleanVesselPollAction.NotRecovered, Poll(recovered: false, sinceClean: bound));
            Assert.Equal(CleanVesselPollAction.NotRecovered, Poll(recovered: false, sinceClean: 0, expired: true));
        }

        [Fact]
        public void Poll_RecoveredButStillPresent_WaitsThenFails()
        {
            int bound = TestCommandCleanVessel.RemoveWaitFrames;
            Assert.Equal(CleanVesselPollAction.NotYet, Poll(present: true, sinceRecovered: bound - 1));
            Assert.Equal(CleanVesselPollAction.NotRemoved, Poll(present: true, sinceRecovered: bound));
            Assert.Equal(CleanVesselPollAction.NotRemoved, Poll(present: true, sinceRecovered: 0, expired: true));
        }

        [Fact]
        public void Poll_ExpiredAfterTheRecovery_TimesOut()
        {
            Assert.Equal(CleanVesselPollAction.Timeout,
                Poll(scene: TestCommandScene.Loading, expired: true));
        }

        [Fact]
        public void Poll_MainMenu_IsAFastFailure()
        {
            Assert.Equal(CleanVesselPollAction.ReturnedToMenu, Poll(scene: TestCommandScene.MainMenu));
            Assert.Equal(CleanVesselPollAction.ReturnedToMenu,
                Poll(scene: TestCommandScene.MainMenu, recovered: false, expired: true));
        }

        // ----- payload and lines -----

        [Fact]
        public void OkPayloadAndLines_AreInvariant()
        {
            CultureInfo saved = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = new CultureInfo("de-DE");
                Guid g = new Guid(GuidN);
                var p = TestCommandCleanVessel.BuildOkPayload(77u, g, "Stage Debris", "SUB_ORBITAL", true, 1234.56);
                Assert.Equal(new[] { "pid", "guid", "vessel", "situation", "recovered", "quick", "ut" },
                    p.Select(kv => kv.Key).ToArray());
                Assert.Equal("77", Value(p, "pid"));
                Assert.Equal(GuidN, Value(p, "guid"));
                Assert.Equal("Stage Debris", Value(p, "vessel"));
                Assert.Equal("SUB_ORBITAL", Value(p, "situation"));
                Assert.Equal("true", Value(p, "recovered"));
                Assert.Equal("true", Value(p, "quick"));
                Assert.Equal("1234.6", Value(p, "ut"));
                Assert.Equal(
                    "cleanvessel cleaning pid=77 guid=" + GuidN + " vessel=Stage Debris situation=SUB_ORBITAL body=Kerbin altitude=41235 ut=1234.5",
                    TestCommandCleanVessel.FormatCleaningLine(77u, g, "Stage Debris", "SUB_ORBITAL", "Kerbin", 41234.7, 1234.5));
                Assert.Equal("cleanvessel observed onVesselRecovered pid=77 guid=" + GuidN + " vessel=Stage Debris quick=true",
                    TestCommandCleanVessel.FormatObservedLine(77u, g, "Stage Debris", true));
                Assert.Equal("cleanvessel complete pid=77 guid=" + GuidN + " vessel=Stage Debris quick=true elapsed=0.2s",
                    TestCommandCleanVessel.FormatCompleteLine(77u, g, "Stage Debris", true, 0.2));
                Assert.Equal("cleanvessel rejected reason=cleanvessel-target-loaded pid=77 loaded=true elapsed=0.0s",
                    TestCommandCleanVessel.FormatTerminalLine(true, "cleanvessel-target-loaded", 77u, "loaded=true", 0.0));
                Assert.Equal("cleanvessel error reason=cleanvessel-timeout pid=77 elapsed=60.0s",
                    TestCommandCleanVessel.FormatTerminalLine(false, "cleanvessel-timeout", 77u, null, 60.0));
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = saved;
            }
        }
    }
}
