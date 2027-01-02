using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.TestCommands;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The pure half and dispatch rows of <c>CheatTeleport op=orbit body= sma= confirm=</c>: a
    /// player's Set Orbit teleport through the teleport test mode's scope and dialog
    /// (docs/dev/design-teleport-test-mode.md, todo CHEAT-TELEPORT-TEST-MODE).
    /// </summary>
    [Collection("Sequential")]
    public class TestCommandCheatTeleportTests : IDisposable
    {
        private const string Verb = "CheatTeleport";

        public TestCommandCheatTeleportTests()
        {
            CheatTeleportTestMode.ResetForTesting();
            ParsekLog.SuppressLogging = true;
        }

        public void Dispose()
        {
            CheatTeleportTestMode.ResetForTesting();
            ParsekLog.ResetTestOverrides();
        }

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

        // ----- dispatch -----

        [Fact]
        public void Dispatch_InFlight_Executes()
        {
            var r = TestCommandDispatcher.DecideDispatch(Cmd("op=orbit body=Kerbin sma=900000"),
                At(TestCommandScene.Flight));
            Assert.Equal(DispatchDecision.Execute, r.Decision);
        }

        [Theory]
        [InlineData("SpaceCenter")]
        [InlineData("TrackingStation")]
        [InlineData("Editor")]
        public void Dispatch_OutsideFlight_DoesNotExecute(string sceneName)
        {
            var scene = (TestCommandScene)Enum.Parse(typeof(TestCommandScene), sceneName);
            var r = TestCommandDispatcher.DecideDispatch(Cmd("op=orbit body=Kerbin sma=900000"), At(scene));
            Assert.NotEqual(DispatchDecision.Execute, r.Decision);
        }

        [Fact]
        public void Dispatch_LoadOrMergeJournalInFlight_Rejects()
        {
            var st = At(TestCommandScene.Flight);
            st.LoadInFlight = true;
            Assert.Equal("load-in-flight",
                TestCommandDispatcher.DecideDispatch(Cmd("op=orbit body=Kerbin sma=900000"), st).Reason);
            st.LoadInFlight = false;
            st.MergeJournalInFlight = true;
            Assert.Equal("merge-journal-in-flight",
                TestCommandDispatcher.DecideDispatch(Cmd("op=orbit body=Kerbin sma=900000"), st).Reason);
        }

        [Fact]
        public void Budget_Requirement_Class_AndMutation()
        {
            Assert.Equal(TestCommandCheatTeleport.Verb, Verb);
            Assert.Equal(240.0, DeferralBudget.BudgetSeconds(Verb));
            Assert.Equal(VerbSceneRequirement.RequiresFlight, TestCommandDispatcher.RequirementFor(Verb));
            Assert.Equal(TestCommandVerbClass.Implemented, TestCommandVerbs.Classify(Verb));
            Assert.True(TestCommandVerbs.IsStateMutatingVerb(Verb));
        }

        // ----- args -----

        [Theory]
        [InlineData("orbit-direct", null, null, null)]
        [InlineData("orbit", null, null, null)]
        [InlineData("orbit-direct", "1234.5", null, 1234.5)]
        [InlineData("orbit", "1234.5", "cheatteleport-axisut-arg-invalid", null)]
        [InlineData("orbit-direct", "soon", "cheatteleport-axisut-arg-invalid", null)]
        [InlineData("orbit-direct", "NaN", "cheatteleport-axisut-arg-invalid", null)]
        public void AxisUT_OnlyTheDirectOpTakesADate(string op, string raw, string reason, double? expected)
        {
            double? axisUT;
            Assert.Equal(reason, TestCommandCheatTeleport.ParseAxisUT(op, raw, out axisUT));
            Assert.Equal(expected, axisUT);
        }

        [Theory]
        [InlineData("orbit-direct", null, null, true, 0.0, 0.0)]
        [InlineData("orbit", null, null, true, 0.0, 0.0)]
        [InlineData("orbit-direct", "12.5", "340", true, 12.5, 340.0)]
        [InlineData("orbit-direct", "90", null, true, 90.0, 0.0)]
        [InlineData("orbit-direct", null, "-20", true, 0.0, -20.0)]
        [InlineData("orbit", "12.5", null, false, 0.0, 0.0)]
        [InlineData("orbit-direct", "181", "1", false, 0.0, 0.0)]
        [InlineData("orbit-direct", "NaN", null, false, 0.0, 0.0)]
        [InlineData("orbit-direct", "1", "far", false, 0.0, 0.0)]
        public void Angles_OnlyTheDirectOpTakesThem(string op, string rawInc, string rawLan, bool taken, double inc, double lan)
        {
            Assert.Equal(taken ? null : "cheatteleport-angle-arg-invalid", TestCommandCheatTeleport.ParseAngles(op, rawInc, rawLan, out double readInc, out double readLan));
            Assert.Equal(inc, readInc);
            Assert.Equal(lan, readLan);
        }

        [Fact]
        public void MeanAnomaly_IsZeroAtTheAxisDateAndGoesRoundOnce()
        {
            const double mu = 3.5316e12, sma = 850000;
            double period = 2 * Math.PI * Math.Sqrt(sma * sma * sma / mu);
            Assert.Equal(0.0, TestCommandCheatTeleport.MeanAnomaly(null, 5000, sma, mu));
            Assert.Equal(0.0, TestCommandCheatTeleport.MeanAnomaly(5000, 5000, sma, mu));
            Assert.Equal(Math.PI / 2, TestCommandCheatTeleport.MeanAnomaly(5000, 5000 + 2.25 * period, sma, mu), 6);
            Assert.Equal(3 * Math.PI / 2, TestCommandCheatTeleport.MeanAnomaly(5000, 5000 - 0.25 * period, sma, mu), 6);
        }

        [Theory]
        [InlineData(null, "Kerbin", "900000", null, TestCommandCheatTeleport.OpArgMissingReason)]
        [InlineData("rendezvous", "Kerbin", "900000", null, TestCommandCheatTeleport.OpArgInvalidReason)]
        [InlineData("Orbit", "Kerbin", "900000", null, TestCommandCheatTeleport.OpArgInvalidReason)]
        [InlineData("orbit", null, "900000", null, TestCommandCheatTeleport.BodyArgMissingReason)]
        [InlineData("orbit", " ", "900000", null, TestCommandCheatTeleport.BodyArgMissingReason)]
        [InlineData("orbit", "Kerbin", null, null, TestCommandCheatTeleport.SmaArgMissingReason)]
        [InlineData("orbit", "Kerbin", "abc", null, TestCommandCheatTeleport.SmaArgInvalidReason)]
        [InlineData("orbit", "Kerbin", "-5", null, TestCommandCheatTeleport.SmaArgInvalidReason)]
        [InlineData("orbit", "Kerbin", "0", null, TestCommandCheatTeleport.SmaArgInvalidReason)]
        [InlineData("orbit", "Kerbin", "NaN", null, TestCommandCheatTeleport.SmaArgInvalidReason)]
        [InlineData("orbit", "Kerbin", "900000", "yes", TestCommandCheatTeleport.ConfirmArgInvalidReason)]
        [InlineData("orbit", "Kerbin", "900000", "2", TestCommandCheatTeleport.ConfirmArgInvalidReason)]
        // op=orbit-direct has no dialog to press.
        [InlineData("orbit-direct", "Mun", "300000", "1", TestCommandCheatTeleport.ConfirmArgInvalidReason)]
        [InlineData("escape-direct", "Sun", "12500000000", "1", TestCommandCheatTeleport.ConfirmArgInvalidReason)]
        [InlineData("Orbit-Direct", "Mun", "300000", null, TestCommandCheatTeleport.OpArgInvalidReason)]
        [InlineData("orbit-direct", null, "300000", null, TestCommandCheatTeleport.BodyArgMissingReason)]
        public void ParseArgs_RefusesWithItsReason(string op, string body, string sma, string confirm, string reason)
        {
            Assert.Equal(reason, TestCommandCheatTeleport.ParseArgs(op, body, sma, confirm,
                out _, out _, out _));
        }

        [Theory]
        [InlineData(null, false)]
        [InlineData("0", false)]
        [InlineData("1", true)]
        public void ParseArgs_Accepts_ConfirmDefaultsToZero(string confirm, bool expected)
        {
            Assert.Null(TestCommandCheatTeleport.ParseArgs("orbit", " Mun ", "250000.5", confirm,
                out string body, out double sma, out bool parsed));
            Assert.Equal("Mun", body);
            Assert.Equal(250000.5, sma);
            Assert.Equal(expected, parsed);
        }

        // catches: the direct op refused, or read as a confirmed (dialog-pressing) teleport.
        [Theory]
        [InlineData(null)]
        [InlineData("0")]
        public void ParseArgs_AcceptsTheDirectOp_NeverConfirmed(string confirm)
        {
            Assert.Null(TestCommandCheatTeleport.ParseArgs("orbit-direct", "Mun", "300000", confirm,
                out string body, out double sma, out bool parsed));
            Assert.Equal("Mun", body);
            Assert.Equal(300000.0, sma);
            Assert.False(parsed);
            Assert.True(TestCommandCheatTeleport.IsDirect("orbit-direct"));
            Assert.True(TestCommandCheatTeleport.IsDirect("escape-direct"));
            Assert.False(TestCommandCheatTeleport.IsDirect("orbit"));
            Assert.False(TestCommandCheatTeleport.IsDirect(null));
        }

        [Theory]
        [InlineData("Kerbin", "pad", null, null, 0.0)]
        [InlineData(" Kerbin ", " Monolith01 ", "60.5", null, 60.5)]
        [InlineData("Kerbin", "runway", "1000000", null, 1000000.0)]
        [InlineData("Kerbin", "grounds", null, null, 0.0)]
        [InlineData(null, "pad", null, "cheatteleport-body-arg-missing", 0.0)]
        [InlineData("Kerbin", " ", null, "cheatteleport-at-arg-missing", 0.0)]
        [InlineData("Kerbin", "pad", "", "cheatteleport-alt-arg-invalid", 0.0)]
        [InlineData("Kerbin", "pad", "-1", "cheatteleport-alt-arg-invalid", 0.0)]
        [InlineData("Kerbin", "pad", "NaN", "cheatteleport-alt-arg-invalid", 0.0)]
        [InlineData("Kerbin", "pad", "1000001", "cheatteleport-alt-arg-invalid", 0.0)]
        public void PositionDirect_TakesAPlaceAndAHeight(string body, string at, string alt, string reason, double expected)
        {
            Assert.Equal(reason, TestCommandCheatTeleportPosition.ParseArgs(body, at, alt, out string readBody, out string readAt, out double readAlt));
            Assert.Equal(reason == null ? body.Trim() : null, readBody);
            Assert.Equal(reason == null ? at.Trim() : null, readAt);
            Assert.Equal(expected, readAlt);
            if (reason != null)
                Assert.Contains(reason, TestCommandCheatTeleport.Reasons);
            Assert.True(TestCommandCheatTeleportPosition.IsPosition("position-direct"));
            Assert.False(TestCommandCheatTeleportPosition.IsPosition("orbit-direct"));
        }

        // catches: a craft set into the paving, or too high above it on ground under the sea level.
        [Theory]
        [InlineData(70.0, 0.0, 5.0, 65.0, 10.3)]
        [InlineData(70.0, 75000.0, 5.0, 65.0, 75010.3)]
        [InlineData(3.0, 0.0, 2.0, -40.0, 5.3)]
        [InlineData(60.0, 0.0, 0.0, 65.0, 0.1)]
        public void PositionDirect_StandsOnThePlace(double place, double alt, double lowest, double ground, double expected)
        {
            Assert.Equal(expected, TestCommandCheatTeleportPosition.StockAltitude(place, alt, lowest, ground), 6);
        }

        [Fact]
        public void PositionDirect_AnswersWhatItLogs()
        {
            Assert.Equal("cheatteleport position: stock SetVesselPosition ran outside the player scope vessel=Jumping Flea body=Kerbin at=runway alt=0 "
                + "lat=-0.0486 lon=12.2756 ut=33.5",
                TestCommandCheatTeleportPosition.FormatLine("Jumping Flea", "Kerbin", "runway", 0, -0.0486, 12.2756, 33.5));
            Assert.Equal("op=position-direct body=Kerbin at=runway alt=0 vessel=Jumping Flea lat=-0.0486 lon=12.2756 ut=33.5", string.Join(" ",
                TestCommandCheatTeleportPosition.BuildOkPayload("Jumping Flea", "Kerbin", "runway", 0, -0.0486, 12.2756, 33.5).Select(p => p.Key + "=" + p.Value)));
        }

        [Fact]
        public void ParseArgs_IsCultureInvariant()
        {
            var prior = System.Threading.Thread.CurrentThread.CurrentCulture;
            try
            {
                System.Threading.Thread.CurrentThread.CurrentCulture =
                    System.Globalization.CultureInfo.GetCultureInfo("de-DE");
                Assert.Null(TestCommandCheatTeleport.ParseArgs("orbit", "Kerbin", "900000.25", "1",
                    out _, out double sma, out _));
                Assert.Equal(900000.25, sma);
            }
            finally
            {
                System.Threading.Thread.CurrentThread.CurrentCulture = prior;
            }
        }

        [Theory]
        [InlineData(700001.0, 600000.0, 70000.0, true)]
        [InlineData(670000.0, 600000.0, 70000.0, false)]
        [InlineData(669999.0, 600000.0, 70000.0, false)]
        [InlineData(200001.0, 200000.0, 0.0, true)]
        [InlineData(200000.0, 200000.0, 0.0, false)]
        [InlineData(200001.0, 200000.0, -5.0, true)]
        public void OrbitClearsBody_NeedsRoomAboveTheSurfaceAndTheAtmosphere(
            double sma, double radius, double atmosphere, bool expected)
        {
            Assert.Equal(expected, TestCommandCheatTeleport.OrbitClearsBody(sma, radius, atmosphere));
        }

        [Fact]
        public void Reasons_AreDistinct_AndPrefixed()
        {
            var all = TestCommandCheatTeleport.Reasons.Concat(TestCommandCheatTeleport.ErrorReasons).ToArray();
            Assert.Equal(all.Length, all.Distinct().Count());
            Assert.All(all, r => Assert.StartsWith("cheatteleport-", r));
            Assert.Equal(new[]
            {
                TestCommandCheatTeleport.OpArgMissingReason, TestCommandCheatTeleport.OpArgInvalidReason,
                TestCommandCheatTeleport.BodyArgMissingReason, TestCommandCheatTeleport.SmaArgMissingReason,
                TestCommandCheatTeleport.SmaArgInvalidReason, TestCommandCheatTeleport.ConfirmArgInvalidReason,
                TestCommandCheatTeleport.AxisUtArgInvalidReason, TestCommandCheatTeleport.AngleArgInvalidReason,
                TestCommandCheatTeleport.AtArgMissingReason, TestCommandCheatTeleport.AltArgInvalidReason, TestCommandCheatTeleport.PlaceNotFoundReason,
                TestCommandCheatTeleport.NoActiveVesselReason, TestCommandCheatTeleport.BodyNotFoundReason,
                TestCommandCheatTeleport.SmaBelowSurfaceReason, TestCommandCheatTeleport.RefusedReason,
                TestCommandCheatTeleport.NotInterceptedReason,
            }, TestCommandCheatTeleport.Reasons);
            Assert.Equal(new[]
            {
                TestCommandCheatTeleport.DialogMissingReason, TestCommandCheatTeleport.EntryRefusedReason,
                TestCommandCheatTeleport.EntryFailedReason, TestCommandCheatTeleport.ReplayFailedReason,
                TestCommandCheatTeleport.ReturnedToMenuReason, TestCommandCheatTeleport.TimeoutReason,
            }, TestCommandCheatTeleport.ErrorReasons);
        }

        // ----- poll -----

        [Theory]
        [InlineData("Flight", false, null, false, "NotYet")]
        [InlineData("Loading", false, null, false, "NotYet")]
        [InlineData("Flight", true, "replayed", false, "Ok")]
        [InlineData("Flight", true, "replayed", true, "Ok")]
        [InlineData("Flight", true, "refused:ReFlyActive", false, "EntryRefused")]
        [InlineData("Flight", true, "entry-failed:return-save-not-written", false, "EntryFailed")]
        [InlineData("Flight", true, "intent-dropped:Expired", false, "EntryFailed")]
        [InlineData("Flight", true, "replay-failed:no flight", false, "ReplayFailed")]
        [InlineData("Flight", true, "replay-gave-up", false, "ReplayFailed")]
        // An outcome the seam did not wait for (the count did not move) is ignored.
        [InlineData("Flight", false, "replayed", false, "NotYet")]
        [InlineData("MainMenu", false, null, false, "ReturnedToMenu")]
        [InlineData("Flight", false, null, true, "Timeout")]
        [InlineData("Flight", true, "something-else", true, "Timeout")]
        public void DecidePoll_Table(string sceneName, bool advanced, string outcome, bool expired,
            string expectedName)
        {
            var scene = (TestCommandScene)Enum.Parse(typeof(TestCommandScene), sceneName);
            var expected = (CheatTeleportPollAction)Enum.Parse(typeof(CheatTeleportPollAction), expectedName);
            Assert.Equal(expected, TestCommandCheatTeleport.DecidePoll(scene, advanced, outcome, expired));
        }

        // ----- lines and payload -----

        [Fact]
        public void OkPayload_Unconfirmed_NamesTheDialogOnly()
        {
            var p = TestCommandCheatTeleport.BuildOkPayload("Kerbin", 900000.0, false, null, null, double.NaN);
            Assert.Equal("orbit", Value(p, "op"));
            Assert.Equal("Kerbin", Value(p, "body"));
            Assert.Equal("900000", Value(p, "sma"));
            Assert.Equal("shown", Value(p, "dialog"));
            Assert.Equal("false", Value(p, "confirmed"));
            Assert.DoesNotContain(p, kv => kv.Key == "outcome");
        }

        [Fact]
        public void OkPayload_Confirmed_NamesTheOutcomeVesselAndUt()
        {
            var p = TestCommandCheatTeleport.BuildOkPayload("Kerbin", 900000.0, true, "replayed", "Probe", 1234.56);
            Assert.Equal("true", Value(p, "confirmed"));
            Assert.Equal("replayed", Value(p, "outcome"));
            Assert.Equal("Probe", Value(p, "vessel"));
            Assert.Equal("1234.6", Value(p, "ut"));
        }

        [Fact]
        public void DirectOkPayload_NamesBothBodiesVesselAndUt()
        {
            var p = TestCommandCheatTeleport.BuildDirectOkPayload("orbit-direct", "Mun", 300000.0, "Kerbal X", "Kerbin", "Mun", 425.04);
            Assert.Equal(new[] { "op", "body", "sma", "vessel", "from", "to", "ut" }, p.Select(kv => kv.Key).ToArray());
            Assert.Equal("orbit-direct", Value(p, "op"));
            Assert.Equal("300000", Value(p, "sma"));
            Assert.Equal("Kerbin", Value(p, "from"));
            Assert.Equal("Mun", Value(p, "to"));
            Assert.Equal("425.0", Value(p, "ut"));
        }

        [Fact]
        public void DirectLine_CarriesItsAnchor_AndIsInvariant()
        {
            var prior = System.Threading.Thread.CurrentThread.CurrentCulture;
            try
            {
                System.Threading.Thread.CurrentThread.CurrentCulture =
                    System.Globalization.CultureInfo.GetCultureInfo("de-DE");
                Assert.Equal("cheatteleport direct: stock SetShipOrbit ran outside the player scope vessel=Kerbal X "
                    + "from=Kerbin to=Mun bodyIndex=2 sma=300000.5 ut=425.0",
                    TestCommandCheatTeleport.FormatDirectLine("Kerbal X", "Kerbin", "Mun", 2, 300000.5, 425.04));
                Assert.Contains("from=(null) to=(null)",
                    TestCommandCheatTeleport.FormatDirectLine(null, null, null, 0, 1.0, 0.0));
            }
            finally
            {
                System.Threading.Thread.CurrentThread.CurrentCulture = prior;
            }
        }

        [Fact]
        public void EscapeDirect_HandsStockAnOpenOrbit()
        {
            Assert.Null(TestCommandCheatTeleport.ParseArgs("escape-direct", "Sun", "12500000000", null,
                out string body, out double sma, out _));
            Assert.Equal("Sun", body);
            Assert.True(TestCommandCheatTeleport.DirectEccentricity("escape-direct") > 1.0);
            Assert.Equal(-sma, TestCommandCheatTeleport.DirectSma("escape-direct", sma));
            Assert.Equal(0.0, TestCommandCheatTeleport.DirectEccentricity("orbit-direct"));
            Assert.Equal(sma, TestCommandCheatTeleport.DirectSma("orbit-direct", sma));
        }

        [Fact]
        public void Lines_CarryTheirAnchors()
        {
            Assert.StartsWith("cheatteleport intercepted: dialog=shown vessel=Probe op=orbit body=Kerbin bodyIndex=1 sma=900000 confirm=1 ut=",
                TestCommandCheatTeleport.FormatInterceptedLine("Probe", "Kerbin", 1, 900000.0, true, 10.0));
            Assert.Equal("cheatteleport confirm pressed: button=Teleport outcomeSeq=3",
                TestCommandCheatTeleport.FormatPressedLine("Teleport", 3));
            Assert.Equal("cheatteleport complete: outcome=replayed vessel=Probe ut=10.0 elapsed=2.5s",
                TestCommandCheatTeleport.FormatTerminalLine(true, "replayed", null, "Probe", 10.0, 2.5));
            Assert.Equal("cheatteleport failed: reason=cheatteleport-timeout outcome=none vessel= ut=NaN elapsed=240.0s",
                TestCommandCheatTeleport.FormatTerminalLine(false, null, "cheatteleport-timeout", null, double.NaN, 240.0));
        }

        // ----- the outcome the poll reads -----

        [Fact]
        public void RecordOutcome_MovesTheCount_AndResetClearsIt()
        {
            Assert.Equal(0, CheatTeleportTestMode.OutcomeSeq);
            Assert.Null(CheatTeleportTestMode.LastOutcome);
            CheatTeleportTestMode.RecordOutcome(CheatTeleportTestMode.OutcomeRefusedPrefix + "NoVessel");
            CheatTeleportTestMode.RecordOutcome(CheatTeleportTestMode.OutcomeReplayed);
            Assert.Equal(2, CheatTeleportTestMode.OutcomeSeq);
            Assert.Equal("replayed", CheatTeleportTestMode.LastOutcome);
            CheatTeleportTestMode.ClearPending("test");
            Assert.Equal(2, CheatTeleportTestMode.OutcomeSeq);
            CheatTeleportTestMode.ResetForTesting();
            Assert.Equal(0, CheatTeleportTestMode.OutcomeSeq);
            Assert.Null(CheatTeleportTestMode.LastOutcome);
        }
    }
}
