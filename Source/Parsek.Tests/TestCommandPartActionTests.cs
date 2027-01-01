using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using Parsek.TestCommands;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The pure half and dispatch rows of <c>PartAction button=undock|decouple|controlfrom|deploy|
    /// retract|startconverter|stopconverter|experiment|labprocess|labtransmit|inspect|radiatoron|
    /// radiatoroff|activate [part=]
    /// [converter=] [all=true] [pid=]</c>: one button of one part's stock right-click menu (vessel names,
    /// design 15.3; the ISRU / lab buttons).
    /// </summary>
    public class TestCommandPartActionTests
    {
        private const string Verb = "PartAction";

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

        // ----- table rows -----

        [Fact]
        public void TheVerbIsImplemented_FlightOnly_DefaultBudget_AndMutating()
        {
            Assert.Equal(TestCommandPartAction.Verb, Verb);
            Assert.Equal(TestCommandVerbClass.Implemented, TestCommandVerbs.Classify(Verb));
            Assert.Equal(VerbSceneRequirement.RequiresFlight, TestCommandDispatcher.RequirementFor(Verb));
            Assert.Equal(60.0, DeferralBudget.BudgetSeconds(Verb));
            Assert.True(TestCommandVerbs.IsStateMutatingVerb(Verb));
        }

        [Fact]
        public void Dispatch_ExecutesInFlight_EvenWithALiveRecorder()
        {
            var st = At(TestCommandScene.Flight);
            st.Recording = true;
            st.HasTree = true;
            var r = TestCommandDispatcher.DecideDispatch(Cmd("button=undock"), st);
            Assert.Equal(DispatchDecision.Execute, r.Decision);
        }

        [Fact]
        public void Dispatch_DefersOutsideFlight()
        {
            var r = TestCommandDispatcher.DecideDispatch(Cmd("button=undock"), At(TestCommandScene.TrackingStation));
            Assert.Equal(DispatchDecision.Defer, r.Decision);
            Assert.Equal(TestCommandDispatcher.NotInFlightReason, r.Reason);
        }

        // ----- args -----

        [Theory]
        [InlineData("undock", "Undock")]
        [InlineData("decouple", "Decouple")]
        [InlineData("controlfrom", "ControlFrom")]
        [InlineData("deploy", "Deploy")]
        [InlineData("retract", "Retract")]
        [InlineData("startconverter", "StartConverter")]
        [InlineData("stopconverter", "StopConverter")]
        [InlineData("experiment", "Experiment")]
        [InlineData("labprocess", "LabProcess")]
        [InlineData("labtransmit", "LabTransmit")]
        [InlineData("inspect", "Inspect")]
        [InlineData("radiatoron", "RadiatorOn")]
        [InlineData("radiatoroff", "RadiatorOff")]
        [InlineData("activate", "EngineActivate")]
        [InlineData("explode", "Explode")]
        [InlineData("chute", "ChuteDeploy")]
        [InlineData("runtest", "RunTest")]
        [InlineData("transfer", "Transfer")]
        [InlineData("jettison", "Jettison")]
        [InlineData("wildbluetransmit", "WildBlueTransmit")]
        [InlineData("repaint", "Repaint")]
        [InlineData("deploylimit", "DeployLimit")]
        [InlineData("drainvalve", "DrainValve")]
        public void ParseButton_AcceptsTheClosedVocabulary(string raw, string expected)
        {
            Assert.Null(TestCommandPartAction.ParseButton(raw, out PartActionKind kind));
            Assert.Equal(expected, kind.ToString());
            Assert.Equal(raw, TestCommandPartAction.Token(kind));
        }

        [Theory]
        [InlineData(44f, 100f)]
        [InlineData(100f, 20f)]
        [InlineData(20f, 0f)]
        [InlineData(0f, 100f)]
        public void DeployLimit_NextStopOfTheSlider(float percent, float next)
            => Assert.Equal(next, DeployLimitPress.NextPercent(percent));

        [Theory]
        [InlineData(null, "partaction-button-arg-missing")]
        [InlineData("", "partaction-button-arg-missing")]
        [InlineData("Undock", "partaction-button-arg-invalid")]
        [InlineData("stage", "partaction-button-arg-invalid")]
        [InlineData("control-from", "partaction-button-arg-invalid")]
        [InlineData("StartConverter", "partaction-button-arg-invalid")]
        [InlineData("start-converter", "partaction-button-arg-invalid")]
        [InlineData("process", "partaction-button-arg-invalid")]
        [InlineData("RadiatorOn", "partaction-button-arg-invalid")]
        [InlineData("radiator", "partaction-button-arg-invalid")]
        [InlineData("radiator-on", "partaction-button-arg-invalid")]
        [InlineData("Activate", "partaction-button-arg-invalid")]
        [InlineData("activateengine", "partaction-button-arg-invalid")]
        [InlineData("ignite", "partaction-button-arg-invalid")]
        public void ParseButton_RefusesAbsentAndUnknown(string raw, string reason)
        {
            Assert.Equal(reason, TestCommandPartAction.ParseButton(raw, out PartActionKind kind));
            Assert.Equal(PartActionKind.Unknown, kind);
        }

        [Fact]
        public void ButtonValues_AreTheParsedTokens_InOrder()
        {
            Assert.Equal(new[] { "undock", "decouple", "controlfrom", "deploy", "retract", "startconverter",
                "stopconverter", "experiment", "labprocess", "labtransmit", "inspect", "radiatoron",
                "radiatoroff", "activate", "explode", "chute", "runtest", "transfer", "servomax",
                "servomin", "rotoron", "rotoroff", "rotorbrake", "breakpanel", "breakwheel", "takedata",
                "collectall", "takeall", "jettison", "wildbluetransmit", "menu", "repaint",
                "deploylimit", "drainvalve" },
                TestCommandPartAction.ButtonValues);
            foreach (string v in TestCommandPartAction.ButtonValues)
                Assert.Null(TestCommandPartAction.ParseButton(v, out _));
        }

        [Fact]
        public void ParsePart_IsRequiredForDecoupleAndControlFrom_OptionalForUndock()
        {
            Assert.Null(TestCommandPartAction.ParsePart(null, PartActionKind.Undock, out string none));
            Assert.Null(none);
            Assert.Equal("partaction-part-arg-missing",
                TestCommandPartAction.ParsePart(null, PartActionKind.Decouple, out _));
            Assert.Equal("partaction-part-arg-missing",
                TestCommandPartAction.ParsePart("", PartActionKind.ControlFrom, out _));
            Assert.Null(TestCommandPartAction.ParsePart("Decoupler.1", PartActionKind.Decouple, out string name));
            Assert.Equal("Decoupler.1", name);
            Assert.Null(TestCommandPartAction.ParsePart("dockingPort2", PartActionKind.Undock, out string port));
            Assert.Equal("dockingPort2", port);
        }

        [Theory]
        [InlineData("decouple", true)]
        [InlineData("controlfrom", true)]
        [InlineData("deploy", true)]
        [InlineData("retract", true)]
        [InlineData("startconverter", true)]
        [InlineData("stopconverter", true)]
        [InlineData("experiment", true)]
        [InlineData("labprocess", true)]
        [InlineData("labtransmit", true)]
        [InlineData("inspect", true)]
        [InlineData("radiatoron", true)]
        [InlineData("radiatoroff", true)]
        [InlineData("activate", true)]
        [InlineData("undock", false)]
        public void RequiresPart_EveryButtonButUndock(string token, bool required)
        {
            Assert.Null(TestCommandPartAction.ParseButton(token, out PartActionKind kind));
            Assert.Equal(required, TestCommandPartAction.RequiresPart(kind));
            Assert.Equal(required ? "partaction-part-arg-missing" : null,
                TestCommandPartAction.ParsePart(null, kind, out _));
        }

        [Fact]
        public void RequiresPart_FalseForUnknown()
        {
            Assert.False(TestCommandPartAction.RequiresPart(PartActionKind.Unknown));
        }

        [Theory]
        [InlineData("startconverter", "Lf+Ox", null, "Lf+Ox")]
        [InlineData("stopconverter", "Surface Harvester", null, "Surface Harvester")]
        [InlineData("startconverter", null, null, null)]
        [InlineData("startconverter", "", null, null)]
        [InlineData("deploy", null, null, null)]
        [InlineData("inspect", "", null, null)]
        [InlineData("deploy", "Lf+Ox", "partaction-converter-arg-unexpected", null)]
        [InlineData("inspect", "Lf+Ox", "partaction-converter-arg-unexpected", null)]
        [InlineData("labtransmit", "Research", "partaction-converter-arg-unexpected", null)]
        [InlineData("undock", "x", "partaction-converter-arg-unexpected", null)]
        [InlineData("radiatoron", "Lf+Ox", "partaction-converter-arg-unexpected", null)]
        [InlineData("activate", "Lf+Ox", "partaction-converter-arg-unexpected", null)]
        public void ParseConverter_OnlyTheConverterButtonsTakeIt(
            string token, string raw, string reason, string expected)
        {
            Assert.Null(TestCommandPartAction.ParseButton(token, out PartActionKind kind));
            Assert.Equal(reason, TestCommandPartAction.ParseConverter(raw, kind, out string name));
            Assert.Equal(expected, name);
        }

        [Theory]
        [InlineData("deploy", null, null, false)]
        [InlineData("deploy", "", null, false)]
        [InlineData("deploy", "true", null, true)]
        [InlineData("retract", "true", null, true)]
        [InlineData("startconverter", "true", null, true)]
        [InlineData("stopconverter", "true", null, true)]
        [InlineData("experiment", "true", null, true)]
        [InlineData("labprocess", "true", null, true)]
        [InlineData("labtransmit", "true", null, true)]
        [InlineData("inspect", "true", null, true)]
        [InlineData("radiatoron", "true", null, true)]
        [InlineData("radiatoroff", "true", null, true)]
        [InlineData("radiatoroff", "True", "partaction-all-arg-invalid", false)]
        [InlineData("activate", "true", null, true)]
        [InlineData("activate", "yes", "partaction-all-arg-invalid", false)]
        [InlineData("undock", "true", "partaction-all-arg-unexpected", false)]
        [InlineData("decouple", "true", "partaction-all-arg-unexpected", false)]
        [InlineData("controlfrom", "true", "partaction-all-arg-unexpected", false)]
        [InlineData("explode", "true", "partaction-all-arg-unexpected", false)]
        [InlineData("undock", null, null, false)]
        [InlineData("deploy", "True", "partaction-all-arg-invalid", false)]
        [InlineData("deploy", "false", "partaction-all-arg-invalid", false)]
        [InlineData("deploy", "1", "partaction-all-arg-invalid", false)]
        [InlineData("decouple", "yes", "partaction-all-arg-invalid", false)]
        public void ParseAll_IsClosedToTrue_AndRefusedOnTheReshapingButtons(
            string token, string raw, string reason, bool expected)
        {
            Assert.Null(TestCommandPartAction.ParseButton(token, out PartActionKind kind));
            Assert.Equal(reason, TestCommandPartAction.ParseAll(raw, kind, out bool all));
            Assert.Equal(expected, all);
        }

        [Fact]
        public void AcceptsAll_EveryButtonButUndockDecoupleControlFromExplode()
        {
            foreach (string token in TestCommandPartAction.ButtonValues)
            {
                Assert.Null(TestCommandPartAction.ParseButton(token, out PartActionKind kind));
                Assert.Equal(token != "undock" && token != "decouple" && token != "controlfrom"
                    && token != "explode" && token != "transfer" && token != "takedata"
                    && token != "collectall" && token != "takeall",
                    TestCommandPartAction.AcceptsAll(kind));
            }
            Assert.False(TestCommandPartAction.AcceptsAll(PartActionKind.Unknown));
            Assert.Equal("all", TestCommandPartAction.AllKey);
            ParsedCommand cmd = Cmd("button=deploy part=MiniDrill all=true");
            Assert.True(cmd.ParseOk);
            Assert.Equal("true", cmd.Args["all"]);
        }

        [Fact]
        public void DecideCandidates_AllPressesEveryCandidate_ZeroStillRefuses()
        {
            // Four drills: ambiguous without all=, every one pressed with it.
            Assert.Equal("partaction-part-ambiguous", TestCommandPartAction.DecideCandidates(
                PartActionKind.Deploy, "MiniDrill", 4, null, 0, 0, 4, false));
            Assert.Null(TestCommandPartAction.DecideCandidates(
                PartActionKind.Deploy, "MiniDrill", 4, null, 0, 0, 4, true));
            Assert.Null(TestCommandPartAction.DecideCandidates(
                PartActionKind.Deploy, "MiniDrill", 4, null, 0, 0, 1, true));
            Assert.Equal("partaction-event-unavailable", TestCommandPartAction.DecideCandidates(
                PartActionKind.Deploy, "MiniDrill", 4, null, 0, 0, 0, true));
            Assert.Equal("partaction-part-not-found", TestCommandPartAction.DecideCandidates(
                PartActionKind.Deploy, "MiniDrill", 0, null, 0, 0, 0, true));
            Assert.Equal("partaction-converter-not-found", TestCommandPartAction.DecideCandidates(
                PartActionKind.StartConverter, "MiniDrill", 4, "Nope", 0, 0, 0, true));
            Assert.Equal("partaction-experiment-no-data", TestCommandPartAction.DecideCandidates(
                PartActionKind.LabProcess, "sensorThermometer", 4, null, 0, 4, 0, true));
            Assert.Null(TestCommandPartAction.DecideCandidates(
                PartActionKind.StartConverter, "MiniISRU", 4, null, 0, 0, 16, true));
        }

        [Fact]
        public void DecideCandidates_Radiator_NoModuleIsNotFound_AlreadyInStateIsUnavailable()
        {
            // The rover's four small radiators, all switched off: radiatoron presses all four.
            Assert.Null(TestCommandPartAction.DecideCandidates(
                PartActionKind.RadiatorOn, "radPanelSm", 4, null, 0, 0, 4, 4, true));
            Assert.Equal("partaction-part-ambiguous", TestCommandPartAction.DecideCandidates(
                PartActionKind.RadiatorOn, "radPanelSm", 4, null, 0, 0, 4, 4, false));
            Assert.Null(TestCommandPartAction.DecideCandidates(
                PartActionKind.RadiatorOff, "radPanelSm", 1, null, 0, 0, 1, 1, false));
            // A named part that carries no ModuleActiveRadiator is a spec fault.
            Assert.Equal("partaction-radiator-not-found", TestCommandPartAction.DecideCandidates(
                PartActionKind.RadiatorOn, "MiniDrill", 4, null, 0, 0, 0, 0, true));
            Assert.Equal("partaction-radiator-not-found", TestCommandPartAction.DecideCandidates(
                PartActionKind.RadiatorOff, "MiniDrill", 1, null, 0, 0, 0, 0, false));
            // Radiators that are there but already cooling (stock hides Activate): unavailable.
            Assert.Equal("partaction-event-unavailable", TestCommandPartAction.DecideCandidates(
                PartActionKind.RadiatorOn, "radPanelSm", 4, null, 0, 0, 4, 0, true));
            // A part the vessel does not carry is still part-not-found first.
            Assert.Equal("partaction-part-not-found", TestCommandPartAction.DecideCandidates(
                PartActionKind.RadiatorOn, "radPanelSm", 0, null, 0, 0, 0, 0, true));
            // The radiator count never refuses another button, and a negative count is
            // "not counted" (the older overloads).
            Assert.Null(TestCommandPartAction.DecideCandidates(
                PartActionKind.Deploy, "MiniDrill", 1, null, 0, 0, 0, 1, false));
            Assert.Equal("partaction-event-unavailable", TestCommandPartAction.DecideCandidates(
                PartActionKind.RadiatorOn, "radPanelSm", 4, null, 0, 0, 0, true));
        }

        [Fact]
        public void DecideCandidates_Engine_NoModuleIsNotFound_IgnitedIsUnavailable()
        {
            // The Flea's one ModuleEngines with its Activate live: one press.
            Assert.Null(TestCommandPartAction.DecideCandidates(
                PartActionKind.EngineActivate, "solidBooster.sm.v2", 1, null, 0, 0, 1, 1, false));
            // Four boosters of one name: ambiguous without all=, every one pressed with it.
            Assert.Equal("partaction-part-ambiguous", TestCommandPartAction.DecideCandidates(
                PartActionKind.EngineActivate, "solidBooster.sm.v2", 4, null, 0, 0, 4, 4, false));
            Assert.Null(TestCommandPartAction.DecideCandidates(
                PartActionKind.EngineActivate, "solidBooster.sm.v2", 4, null, 0, 0, 4, 4, true));
            // A named part that carries no engine module is a spec fault.
            Assert.Equal("partaction-engine-not-found", TestCommandPartAction.DecideCandidates(
                PartActionKind.EngineActivate, "mk1pod.v2", 1, null, 0, 0, 0, 0, false));
            // An engine that is there but already ignited (stock hides Activate): unavailable.
            Assert.Equal("partaction-event-unavailable", TestCommandPartAction.DecideCandidates(
                PartActionKind.EngineActivate, "solidBooster.sm.v2", 1, null, 0, 0, 1, 0, false));
            // A part the vessel does not carry is still part-not-found first.
            Assert.Equal("partaction-part-not-found", TestCommandPartAction.DecideCandidates(
                PartActionKind.EngineActivate, "solidBooster.sm.v2", 0, null, 0, 0, 0, 0, false));
            // Each typed gate reads its own kind: a zero count on the radiator button names
            // the radiator, and a negative count (the older overloads) is "not counted".
            Assert.Equal("partaction-radiator-not-found", TestCommandPartAction.DecideCandidates(
                PartActionKind.RadiatorOn, "solidBooster.sm.v2", 1, null, 0, 0, 0, 0, false));
            Assert.Equal("partaction-event-unavailable", TestCommandPartAction.DecideCandidates(
                PartActionKind.EngineActivate, "solidBooster.sm.v2", 1, null, 0, 0, 0, false));
            Assert.Null(TestCommandPartAction.DecideCandidates(
                PartActionKind.Deploy, "MiniDrill", 1, null, 0, 0, 0, 1, false));
        }

        [Fact]
        public void IsEngineKind_IsTheActivateButtonAlone_AndTypedKindsAreRadiatorsPlusEngine()
        {
            foreach (string token in TestCommandPartAction.ButtonValues)
            {
                Assert.Null(TestCommandPartAction.ParseButton(token, out PartActionKind kind));
                Assert.Equal(token == "activate", TestCommandPartAction.IsEngineKind(kind));
                Assert.Equal(token == "activate" || token == "radiatoron" || token == "radiatoroff"
                    || token == "chute" || token == "servomax" || token == "servomin"
                    || token == "rotoron" || token == "rotoroff" || token == "rotorbrake"
                    || token == "breakpanel" || token == "breakwheel" || token == "collectall"
                    || token == "takeall",
                    TestCommandPartAction.IsTypedModuleKind(kind));
            }
            Assert.False(TestCommandPartAction.IsEngineKind(PartActionKind.Unknown));
            Assert.False(TestCommandPartAction.IsTypedModuleKind(PartActionKind.Unknown));
            Assert.Equal("activate", TestCommandPartAction.Token(PartActionKind.EngineActivate));
            Assert.Contains("partaction-engine-not-found", TestCommandPartAction.Reasons);
            ParsedCommand cmd = Cmd("button=activate part=solidBooster.sm.v2");
            Assert.True(cmd.ParseOk);
            Assert.Equal("activate", cmd.Args["button"]);
            Assert.Equal("solidBooster.sm.v2", cmd.Args["part"]);
        }

        [Fact]
        public void Explode_NeedsOnePart_PressesNoEvent_AndRefusesUnknownPartAndNoVessel()
        {
            Assert.Null(TestCommandPartAction.ParseButton("explode", out PartActionKind kind));
            Assert.Equal(PartActionKind.Explode, kind);
            Assert.True(TestCommandPartAction.RequiresPart(kind));
            Assert.Equal("partaction-part-arg-missing", TestCommandPartAction.ParsePart(null, kind, out _));
            Assert.False(TestCommandPartAction.AcceptsAll(kind));
            Assert.True(TestCommandPartAction.IsWholePartKind(kind));
            Assert.True(TestCommandPartAction.IsWholePartKind(PartActionKind.Inspect));
            Assert.False(TestCommandPartAction.IsWholePartKind(PartActionKind.Decouple));
            Assert.False(TestCommandPartAction.IsTypedModuleKind(kind));
            Assert.Empty(TestCommandPartAction.EventNamesFor(kind));
            Assert.Equal("explode", TestCommandPartAction.ExplodeEventName);
            // An unknown part and no active vessel refuse before anything is destroyed.
            Assert.Equal("partaction-part-not-found", TestCommandPartAction.DecideCandidates(
                kind, "mk1pod.v2", 0, null, 0, 0, -1, 0, false));
            Assert.Equal("partaction-no-active-vessel",
                TestCommandPartAction.DecideVessel(false, false, false, false));
            Assert.Equal("partaction-part-ambiguous", TestCommandPartAction.DecideCandidates(
                kind, "mk1pod.v2", 2, null, 0, 0, -1, 2, false));
            Assert.Null(TestCommandPartAction.DecideCandidates(
                kind, "mk1pod.v2", 1, null, 0, 0, -1, 1, false));
            ParsedCommand cmd = Cmd("button=explode part=mk1pod.v2");
            Assert.True(cmd.ParseOk);
            Assert.Equal("explode", cmd.Args["button"]);
        }

        [Fact]
        public void RunTest_PressesTheTestSubjectEvent_AndNeedsAPartName()
        {
            Assert.Null(TestCommandPartAction.ParseButton("runtest", out PartActionKind kind));
            Assert.Equal(PartActionKind.RunTest, kind);
            Assert.Equal("runtest", TestCommandPartAction.Token(kind));
            Assert.Equal(new[] { "RunTestEvent" }, TestCommandPartAction.EventNamesFor(kind));
            // A generic button, not a typed-module one: the event lookup finds it.
            Assert.False(TestCommandPartAction.IsTypedModuleKind(kind));
            Assert.False(TestCommandPartAction.IsWholePartKind(kind));
        }

        [Fact]
        public void Chute_PressesTheParachuteDeployEvent_AndRefusesAPartWithNoParachute()
        {
            Assert.Null(TestCommandPartAction.ParseButton("chute", out PartActionKind kind));
            Assert.Equal(PartActionKind.ChuteDeploy, kind);
            Assert.Equal("chute", TestCommandPartAction.Token(kind));
            Assert.True(TestCommandPartAction.RequiresPart(kind));
            Assert.True(TestCommandPartAction.IsParachuteKind(kind));
            Assert.True(TestCommandPartAction.IsTypedModuleKind(kind));
            Assert.False(TestCommandPartAction.IsEngineKind(kind));
            Assert.False(TestCommandPartAction.IsWholePartKind(kind));
            // Stock's ModuleParachute.Deploy first, then RealChute's RealChuteModule.GUIDeploy.
            Assert.Equal(new[] { "Deploy", "GUIDeploy" }, TestCommandPartAction.EventNamesFor(kind));
            foreach (string token in TestCommandPartAction.ButtonValues)
            {
                Assert.Null(TestCommandPartAction.ParseButton(token, out PartActionKind k));
                Assert.Equal(token == "chute", TestCommandPartAction.IsParachuteKind(k));
            }
            // A named part with no ModuleParachute is a spec fault; a stowed chute already armed
            // (stock hides Deploy) is a live state.
            Assert.Equal("partaction-parachute-not-found", TestCommandPartAction.DecideCandidates(
                kind, "mk1pod.v2", 1, null, 0, 0, 0, 0, false));
            Assert.Equal("partaction-event-unavailable", TestCommandPartAction.DecideCandidates(
                kind, "parachuteSingle", 1, null, 0, 0, 1, 0, false));
            Assert.Equal("partaction-part-not-found", TestCommandPartAction.DecideCandidates(
                kind, "parachuteSingle", 0, null, 0, 0, 0, 0, false));
            Assert.Null(TestCommandPartAction.DecideCandidates(
                kind, "parachuteSingle", 1, null, 0, 0, 1, 1, false));
            Assert.Contains("partaction-parachute-not-found", TestCommandPartAction.Reasons);
            ParsedCommand cmd = Cmd("button=chute part=parachuteSingle");
            Assert.True(cmd.ParseOk);
            Assert.Equal("chute", cmd.Args["button"]);
        }

        [Theory]
        [InlineData("servomax", true, "MaximumAngleAction")]
        [InlineData("servomin", false, "MinimumAngleAction")]
        public void Servo_PressesTheServoAngleAction_AndRefusesAPartWithNoServo(
            string token, bool max, string actionName)
        {
            Assert.Null(TestCommandPartAction.ParseButton(token, out PartActionKind kind));
            Assert.Equal(max ? PartActionKind.ServoMax : PartActionKind.ServoMin, kind);
            Assert.Equal(token, TestCommandPartAction.Token(kind));
            Assert.True(TestCommandPartAction.RequiresPart(kind));
            Assert.True(TestCommandPartAction.IsServoKind(kind));
            Assert.True(TestCommandPartAction.IsTypedModuleKind(kind));
            Assert.True(TestCommandPartAction.AcceptsAll(kind));
            Assert.False(TestCommandPartAction.IsWholePartKind(kind));
            Assert.False(TestCommandPartAction.AcceptsConverter(kind));
            Assert.Equal(actionName, TestCommandPartAction.ServoActionNameFor(kind));
            // A KSPAction, not a part-menu event: the event lookup finds nothing to press.
            Assert.Empty(TestCommandPartAction.EventNamesFor(kind));
            foreach (string t in TestCommandPartAction.ButtonValues)
            {
                Assert.Null(TestCommandPartAction.ParseButton(t, out PartActionKind k));
                Assert.Equal(t == "servomax" || t == "servomin", TestCommandPartAction.IsServoKind(k));
                Assert.Equal(t == "servomax" || t == "servomin" || t == "rotoron" || t == "rotoroff"
                    || t == "rotorbrake",
                    TestCommandPartAction.ServoActionNameFor(k) != null);
            }
            // A named part carrying no hinge / rotation servo is a spec fault; a servo whose
            // action is inactive is a live state.
            Assert.Equal("partaction-servo-not-found", TestCommandPartAction.DecideCandidates(
                kind, "probeCoreOcto2.v2", 1, null, 0, 0, 0, 0, false));
            Assert.Equal("partaction-event-unavailable", TestCommandPartAction.DecideCandidates(
                kind, "hinge.01", 1, null, 0, 0, 1, 0, false));
            Assert.Equal("partaction-part-not-found", TestCommandPartAction.DecideCandidates(
                kind, "hinge.01", 0, null, 0, 0, 0, 0, false));
            Assert.Equal("partaction-part-ambiguous", TestCommandPartAction.DecideCandidates(
                kind, "hinge.01", 2, null, 0, 0, 2, 2, false));
            Assert.Null(TestCommandPartAction.DecideCandidates(
                kind, "hinge.01", 2, null, 0, 0, 2, 2, true));
            Assert.Null(TestCommandPartAction.DecideCandidates(
                kind, "hinge.01", 1, null, 0, 0, 1, 1, false));
            ParsedCommand cmd = Cmd("button=" + token + " part=hinge.01");
            Assert.True(cmd.ParseOk);
            Assert.Equal(token, cmd.Args["button"]);
        }

        [Theory]
        [InlineData("rotoron", true, "MotorOnAction")]
        [InlineData("rotoroff", false, "MotorOffAction")]
        [InlineData("rotorbrake", false, "BrakeAction")]
        public void Rotor_PressesTheMotorAction_AndRefusesAPartWithNoRotor(
            string token, bool on, string actionName)
        {
            Assert.Null(TestCommandPartAction.ParseButton(token, out PartActionKind kind));
            Assert.Equal(on ? PartActionKind.RotorOn
                : token == "rotorbrake" ? PartActionKind.RotorBrake : PartActionKind.RotorOff, kind);
            Assert.Equal(token, TestCommandPartAction.Token(kind));
            Assert.True(TestCommandPartAction.RequiresPart(kind));
            Assert.True(TestCommandPartAction.IsRotorKind(kind));
            Assert.False(TestCommandPartAction.IsServoKind(kind));
            Assert.True(TestCommandPartAction.IsTypedModuleKind(kind));
            Assert.True(TestCommandPartAction.AcceptsAll(kind));
            Assert.False(TestCommandPartAction.IsWholePartKind(kind));
            Assert.False(TestCommandPartAction.AcceptsConverter(kind));
            Assert.Equal(actionName, TestCommandPartAction.ServoActionNameFor(kind));
            // BaseServo's KSPAction, not a part-menu event: the event lookup finds nothing.
            Assert.Empty(TestCommandPartAction.EventNamesFor(kind));
            foreach (string t in TestCommandPartAction.ButtonValues)
            {
                Assert.Null(TestCommandPartAction.ParseButton(t, out PartActionKind k));
                Assert.Equal(t == "rotoron" || t == "rotoroff" || t == "rotorbrake",
                    TestCommandPartAction.IsRotorKind(k));
            }
            // A named part carrying no rotor (a hinge included) is a spec fault; a rotor whose
            // action is inactive is a live state.
            Assert.Equal("partaction-rotor-not-found", TestCommandPartAction.DecideCandidates(
                kind, "hinge.01", 1, null, 0, 0, 0, 0, false));
            Assert.Equal("partaction-event-unavailable", TestCommandPartAction.DecideCandidates(
                kind, "rotor.01", 1, null, 0, 0, 1, 0, false));
            Assert.Equal("partaction-part-not-found", TestCommandPartAction.DecideCandidates(
                kind, "rotor.01", 0, null, 0, 0, 0, 0, false));
            Assert.Equal("partaction-part-ambiguous", TestCommandPartAction.DecideCandidates(
                kind, "rotor.01", 2, null, 0, 0, 2, 2, false));
            Assert.Null(TestCommandPartAction.DecideCandidates(
                kind, "rotor.01", 2, null, 0, 0, 2, 2, true));
            Assert.Null(TestCommandPartAction.DecideCandidates(
                kind, "rotor.01", 1, null, 0, 0, 1, 1, false));
            ParsedCommand cmd = Cmd("button=" + token + " part=rotor.01");
            Assert.True(cmd.ParseOk);
            Assert.Equal(token, cmd.Args["button"]);
        }

        [Theory]
        [InlineData("ModuleRoboticServoRotor", true)]
        [InlineData("ModuleRoboticServoHinge", false)]
        [InlineData("ModuleRoboticRotationServo", false)]
        [InlineData("ModuleRoboticServoPiston", false)]
        [InlineData("moduleroboticservorotor", false)]
        [InlineData("", false)]
        [InlineData(null, false)]
        public void IsRotorModuleName_IsTheRotorAlone(string moduleName, bool expected)
        {
            Assert.Equal(expected, TestCommandPartAction.IsRotorModuleName(moduleName));
        }

        [Fact]
        public void FormatState_ReadsTheRotorMotorRpmAndTorqueLimit_Invariant()
        {
            var saved = System.Threading.Thread.CurrentThread.CurrentCulture;
            try
            {
                System.Threading.Thread.CurrentThread.CurrentCulture =
                    new System.Globalization.CultureInfo("de-DE");
                Assert.Equal("rotor:engaged=1 rpmLimit=30.00 torqueLimit=100.00", TestCommandPartAction.FormatState(
                    new[] { PartActionModuleReading.Rotor(true, 30f, 100f) }));
                Assert.Equal("rotor:engaged=0 rpmLimit=12.50 torqueLimit=0.00;engine:ignited=1",
                    TestCommandPartAction.FormatState(new[]
                    {
                        PartActionModuleReading.Rotor(false, 12.5f, 0f), PartActionModuleReading.Engine(true),
                    }));
            }
            finally
            {
                System.Threading.Thread.CurrentThread.CurrentCulture = saved;
            }
        }

        // Stock zeroes a rotor's torque limit in OnStart whenever the scene is FLIGHT (KSP 1.12.5
        // decompiled ModuleRoboticServoRotor.OnStart), so an engaged motor drives no torque: SRV-2's
        // first flight (2026-11-21_1152) engaged the motor and the rotor never turned. rotoron
        // raises a zero limit through the rotor's own MotorPowerAction; nothing else does.
        [Theory]
        [InlineData("rotoron", 0f, true)]
        [InlineData("rotoron", float.NaN, true)]
        [InlineData("rotoron", 100f, false)]
        [InlineData("rotoron", 35f, false)]
        [InlineData("rotoroff", 0f, false)]
        [InlineData("rotorbrake", 0f, false)]
        [InlineData("servomax", 0f, false)]
        [InlineData("activate", 0f, false)]
        public void ShouldRaiseRotorTorque_OnlyRotorOnWithAZeroLimit(string token, float limit, bool expected)
        {
            Assert.Null(TestCommandPartAction.ParseButton(token, out PartActionKind kind));
            Assert.Equal(expected, TestCommandPartAction.ShouldRaiseRotorTorque(kind, limit));
            Assert.Equal("MotorPowerAction", TestCommandPartAction.RotorTorqueActionName);
            Assert.Equal("servoMotorLimit", TestCommandPartAction.RotorTorqueFieldName);
        }

        [Theory]
        [InlineData("ModuleRoboticServoHinge", true)]
        [InlineData("ModuleRoboticRotationServo", true)]
        [InlineData("ModuleRoboticServoPiston", false)]
        [InlineData("ModuleRoboticServoRotor", false)]
        [InlineData("moduleroboticservohinge", false)]
        [InlineData("", false)]
        [InlineData(null, false)]
        public void IsServoModuleName_IsTheTwoAngularServos(string moduleName, bool expected)
        {
            Assert.Equal(expected, TestCommandPartAction.IsServoModuleName(moduleName));
        }

        [Fact]
        public void FormatState_ReadsTheServoTargetAngle_Invariant()
        {
            var saved = System.Threading.Thread.CurrentThread.CurrentCulture;
            try
            {
                System.Threading.Thread.CurrentThread.CurrentCulture =
                    new System.Globalization.CultureInfo("de-DE");
                Assert.Equal("servo:target=90.00", TestCommandPartAction.FormatState(
                    new[] { PartActionModuleReading.Servo(90f) }));
                Assert.Equal("servo:target=-90.00;engine:ignited=0", TestCommandPartAction.FormatState(
                    new[] { PartActionModuleReading.Servo(-90f), PartActionModuleReading.Engine(false) }));
            }
            finally
            {
                System.Threading.Thread.CurrentThread.CurrentCulture = saved;
            }
        }

        [Fact]
        public void FormatState_ReadsAWildBlueLaboratory_AfterItsConverter()
        {
            Assert.Equal("Lab Time:active=1;wildblue:science=12.00 cycleStart=355.8",
                TestCommandPartAction.FormatState(new[]
                {
                    PartActionModuleReading.Converter("Lab Time", true),
                    PartActionModuleReading.WildBlueLab(12f, 355.83),
                }));
        }

        [Fact]
        public void FormatState_ReadsTheChuteDeploymentState_ArmedApartFromOpen()
        {
            // ASR-8 tells an ARMED chute (ACTIVE: staged, waiting for its pressure) from an
            // open one off this field; a chute reading carries the stock state name verbatim.
            Assert.Equal("chute:state=ACTIVE", TestCommandPartAction.FormatState(
                new[] { PartActionModuleReading.Chute("ACTIVE") }));
            Assert.Equal("chute:state=SEMIDEPLOYED;deployed=0", TestCommandPartAction.FormatState(
                new[] { PartActionModuleReading.Chute("SEMIDEPLOYED"), PartActionModuleReading.AnimationGroup(false) }));
            Assert.Equal("chute:state=", TestCommandPartAction.FormatState(
                new[] { PartActionModuleReading.Chute(null) }));
            // A RealChute part: one segment per canopy.
            Assert.Equal("chute:state=STOWED;chute:state=DEPLOYED", TestCommandPartAction.FormatState(
                new[] { PartActionModuleReading.Chute("STOWED"), PartActionModuleReading.Chute("DEPLOYED") }));
        }

        [Fact]
        public void IsRadiatorKind_IsTheOnOffPair()
        {
            foreach (string token in TestCommandPartAction.ButtonValues)
            {
                Assert.Null(TestCommandPartAction.ParseButton(token, out PartActionKind kind));
                Assert.Equal(token == "radiatoron" || token == "radiatoroff",
                    TestCommandPartAction.IsRadiatorKind(kind));
            }
            Assert.False(TestCommandPartAction.IsRadiatorKind(PartActionKind.Unknown));
            ParsedCommand cmd = Cmd("button=radiatoroff part=radPanelSm all=true");
            Assert.True(cmd.ParseOk);
            Assert.Equal("radiatoroff", cmd.Args["button"]);
        }

        [Fact]
        public void AcceptsConverter_IsTheStartStopPair()
        {
            foreach (string token in TestCommandPartAction.ButtonValues)
            {
                Assert.Null(TestCommandPartAction.ParseButton(token, out PartActionKind kind));
                Assert.Equal(token == "startconverter" || token == "stopconverter",
                    TestCommandPartAction.AcceptsConverter(kind));
            }
        }

        [Fact]
        public void TheConverterKeyIsSpelledForTheWire()
        {
            Assert.Equal("converter", TestCommandPartAction.ConverterKey);
            ParsedCommand cmd = Cmd("button=startconverter part=MiniISRU converter=LiquidFuel");
            Assert.True(cmd.ParseOk);
            Assert.Equal("LiquidFuel", cmd.Args["converter"]);
        }

        [Theory]
        [InlineData(null, true, 0u, false)]
        [InlineData("", true, 0u, false)]
        [InlineData("3156176881", true, 3156176881u, true)]
        [InlineData("0", false, 0u, false)]
        [InlineData("abc", false, 0u, false)]
        [InlineData("-5", false, 0u, false)]
        [InlineData("4294967296", false, 0u, false)]
        public void ParsePid_IsTheRecoverGrammar(string raw, bool ok, uint pid, bool hasPid)
        {
            string reason = TestCommandPartAction.ParsePid(raw, out uint got, out bool has);
            Assert.Equal(ok ? null : "partaction-pid-arg-invalid", reason);
            Assert.Equal(pid, got);
            Assert.Equal(hasPid, has);
        }

        [Fact]
        public void APercentEncodedPartNameReachesTheVerbDecoded()
        {
            ParsedCommand cmd = Cmd("button=decouple part=Decoupler.1 pid=7");
            Assert.True(cmd.ParseOk);
            Assert.Equal("Decoupler.1", cmd.Args["part"]);
        }

        // ----- gates -----

        [Fact]
        public void DecideVessel_InGateOrder()
        {
            Assert.Equal("partaction-no-active-vessel", TestCommandPartAction.DecideVessel(false, false, false, false));
            Assert.Equal("partaction-vessel-not-found", TestCommandPartAction.DecideVessel(true, false, true, true));
            Assert.Equal("partaction-target-is-ghost", TestCommandPartAction.DecideVessel(true, true, true, false));
            Assert.Equal("partaction-vessel-unloaded", TestCommandPartAction.DecideVessel(true, true, false, false));
            Assert.Null(TestCommandPartAction.DecideVessel(false, true, false, true));
        }

        [Fact]
        public void DecideCandidates_OneProceeds_NoneOrManyRefuse()
        {
            Assert.Null(TestCommandPartAction.DecideCandidates("Decoupler.1", 1, 1));
            Assert.Null(TestCommandPartAction.DecideCandidates(null, 0, 1));
            Assert.Equal("partaction-part-not-found", TestCommandPartAction.DecideCandidates("Decoupler.9", 0, 0));
            Assert.Equal("partaction-event-unavailable", TestCommandPartAction.DecideCandidates("Decoupler.1", 1, 0));
            Assert.Equal("partaction-event-unavailable", TestCommandPartAction.DecideCandidates(null, 0, 0));
            Assert.Equal("partaction-part-ambiguous", TestCommandPartAction.DecideCandidates("dockingPort2", 3, 2));
            Assert.Equal("partaction-part-ambiguous", TestCommandPartAction.DecideCandidates(null, 0, 2));
        }

        [Fact]
        public void DecideCandidates_ConverterFilter()
        {
            // The ISRU's four converters without a filter: ambiguous, never a first pick.
            Assert.Equal("partaction-part-ambiguous", TestCommandPartAction.DecideCandidates(
                PartActionKind.StartConverter, "MiniISRU", 1, null, 0, 0, 4));
            Assert.Null(TestCommandPartAction.DecideCandidates(
                PartActionKind.StartConverter, "MiniISRU", 1, "Lf+Ox", 1, 0, 1));
            // A name no converter carries is a spec typo, ahead of the live-state reason.
            Assert.Equal("partaction-converter-not-found", TestCommandPartAction.DecideCandidates(
                PartActionKind.StartConverter, "MiniISRU", 1, "LfOx", 0, 0, 0));
            // A matching converter whose Start is not live (already running) is a live state.
            Assert.Equal("partaction-event-unavailable", TestCommandPartAction.DecideCandidates(
                PartActionKind.StartConverter, "MiniISRU", 1, "Lf+Ox", 1, 0, 0));
            // The part gate stays first.
            Assert.Equal("partaction-part-not-found", TestCommandPartAction.DecideCandidates(
                PartActionKind.StartConverter, "MiniISRU", 0, "LfOx", 0, 0, 0));
        }

        [Fact]
        public void DecideCandidates_LabProcess()
        {
            Assert.Null(TestCommandPartAction.DecideCandidates(
                PartActionKind.LabProcess, "sensorThermometer", 1, null, 0, 1, 1));
            Assert.Equal("partaction-experiment-no-data", TestCommandPartAction.DecideCandidates(
                PartActionKind.LabProcess, "sensorThermometer", 1, null, 0, 1, 0));
            // A part with no experiment module at all has no such button.
            Assert.Equal("partaction-event-unavailable", TestCommandPartAction.DecideCandidates(
                PartActionKind.LabProcess, "MiniDrill", 1, null, 0, 0, 0));
            Assert.Equal("partaction-part-ambiguous", TestCommandPartAction.DecideCandidates(
                PartActionKind.LabProcess, "sensorThermometer", 2, null, 0, 2, 2));
            // Only labprocess reads the experiment count.
            Assert.Equal("partaction-event-unavailable", TestCommandPartAction.DecideCandidates(
                PartActionKind.Experiment, "sensorThermometer", 1, null, 0, 1, 0));
        }

        [Fact]
        public void DecideCandidates_InspectCountsTheNamedParts()
        {
            Assert.Null(TestCommandPartAction.DecideCandidates(
                PartActionKind.Inspect, "Large.Crewed.Lab", 1, null, 0, 0, 1));
            Assert.Equal("partaction-part-not-found", TestCommandPartAction.DecideCandidates(
                PartActionKind.Inspect, "Large.Crewed.Lab", 0, null, 0, 0, 0));
            Assert.Equal("partaction-part-ambiguous", TestCommandPartAction.DecideCandidates(
                PartActionKind.Inspect, "Large.Crewed.Lab", 2, null, 0, 0, 2));
        }

        [Fact]
        public void EventNames_AreTheStockPartMenuMethods()
        {
            Assert.Equal(new[] { "Undock" }, TestCommandPartAction.EventNamesFor(PartActionKind.Undock));
            Assert.Equal(new[] { "Decouple" }, TestCommandPartAction.EventNamesFor(PartActionKind.Decouple));
            Assert.Equal(new[] { "MakeReference", "MakeReferenceTransform" },
                TestCommandPartAction.EventNamesFor(PartActionKind.ControlFrom));
            Assert.Equal(new[] { "DeployModule" }, TestCommandPartAction.EventNamesFor(PartActionKind.Deploy));
            Assert.Equal(new[] { "RetractModule" }, TestCommandPartAction.EventNamesFor(PartActionKind.Retract));
            Assert.Equal(new[] { "StartResourceConverter" },
                TestCommandPartAction.EventNamesFor(PartActionKind.StartConverter));
            Assert.Equal(new[] { "StopResourceConverter" },
                TestCommandPartAction.EventNamesFor(PartActionKind.StopConverter));
            Assert.Equal(new[] { "DeployExperiment" }, TestCommandPartAction.EventNamesFor(PartActionKind.Experiment));
            Assert.Equal(new[] { "TransmitScience" }, TestCommandPartAction.EventNamesFor(PartActionKind.LabTransmit));
            Assert.Equal(new[] { "Activate" }, TestCommandPartAction.EventNamesFor(PartActionKind.RadiatorOn));
            Assert.Equal(new[] { "Shutdown" }, TestCommandPartAction.EventNamesFor(PartActionKind.RadiatorOff));
            // ModuleEngines' [KSPEvent(guiActive = true, guiName = "#autoLOC_6001382")] Activate,
            // "Activate Engine" (KSP 1.12.5 decompiled).
            Assert.Equal(new[] { "Activate" }, TestCommandPartAction.EventNamesFor(PartActionKind.EngineActivate));
            // labprocess presses the results dialog page's callback; inspect presses nothing.
            Assert.Empty(TestCommandPartAction.EventNamesFor(PartActionKind.LabProcess));
            Assert.Empty(TestCommandPartAction.EventNamesFor(PartActionKind.Inspect));
            Assert.Empty(TestCommandPartAction.EventNamesFor(PartActionKind.Unknown));
            Assert.Equal("OnSendToLab", TestCommandPartAction.LabProcessDialogEventName);
        }

        // ----- state -----

        [Fact]
        public void FormatState_OneSegmentPerReading_InModuleOrder()
        {
            var readings = new List<PartActionModuleReading>
            {
                PartActionModuleReading.AnimationGroup(true),
                PartActionModuleReading.Converter("Surface Harvester", true),
            };
            Assert.Equal("deployed=1;Surface Harvester:active=1", TestCommandPartAction.FormatState(readings));
            Assert.Equal("Lf+Ox:active=0;LiquidFuel:active=1;Oxidizer:active=0;Monoprop:active=0",
                TestCommandPartAction.FormatState(new List<PartActionModuleReading>
                {
                    PartActionModuleReading.Converter("Lf+Ox", false),
                    PartActionModuleReading.Converter("LiquidFuel", true),
                    PartActionModuleReading.Converter("Oxidizer", false),
                    PartActionModuleReading.Converter("Monoprop", false),
                }));
            Assert.Equal("exp:data=1;deployed=0", TestCommandPartAction.FormatState(new List<PartActionModuleReading>
            {
                PartActionModuleReading.Experiment(1),
                PartActionModuleReading.AnimationGroup(false),
            }));
        }

        [Fact]
        public void FormatState_EngineReadsItsIgnitedFlag()
        {
            Assert.Equal("engine:ignited=1", TestCommandPartAction.FormatState(new List<PartActionModuleReading>
            {
                PartActionModuleReading.Engine(true),
            }));
            Assert.Equal("engine:ignited=0;radiator:cooling=1", TestCommandPartAction.FormatState(
                new List<PartActionModuleReading>
                {
                    PartActionModuleReading.Engine(false),
                    PartActionModuleReading.Radiator(true),
                }));
            string line = TestCommandPartAction.FormatAppliedLine(PartActionKind.EngineActivate, 3615170000u,
                "solidBooster.sm.v2", 42u, "Activate", 0u, null, 4, 4, 3615170000u, "CS Flea Probe",
                null, "engine:ignited=1", 1, new PartActionWarpContext(false, 0, 1.0, 185787.5));
            Assert.StartsWith("partaction applied button=activate pid=3615170000 part='solidBooster.sm.v2' " +
                "partId=42 event=Activate newPid=0 newName='' vessels=4->4 activePid=3615170000 " +
                "activeName='CS Flea Probe' converter='' state='engine:ignited=1' count=1 packed=0 ", line);
        }

        [Fact]
        public void FormatState_RadiatorReadsItsCoolingFlag()
        {
            Assert.Equal("radiator:cooling=1", TestCommandPartAction.FormatState(new List<PartActionModuleReading>
            {
                PartActionModuleReading.Radiator(true),
            }));
            Assert.Equal("radiator:cooling=0;deployed=1", TestCommandPartAction.FormatState(new List<PartActionModuleReading>
            {
                PartActionModuleReading.Radiator(false),
                PartActionModuleReading.AnimationGroup(true),
            }));
            var parts = new List<KeyValuePair<uint, IList<PartActionModuleReading>>>
            {
                new KeyValuePair<uint, IList<PartActionModuleReading>>(11, new List<PartActionModuleReading>
                {
                    PartActionModuleReading.Radiator(true),
                }),
                new KeyValuePair<uint, IList<PartActionModuleReading>>(12, new List<PartActionModuleReading>
                {
                    PartActionModuleReading.Radiator(false),
                }),
            };
            Assert.Equal("11:radiator:cooling=1 | 12:radiator:cooling=0", TestCommandPartAction.FormatAllState(parts));
        }

        [Fact]
        public void FormatState_LabIsTwoDecimals_Invariant()
        {
            var prev = System.Threading.Thread.CurrentThread.CurrentCulture;
            try
            {
                System.Threading.Thread.CurrentThread.CurrentCulture =
                    System.Globalization.CultureInfo.GetCultureInfo("de-DE");
                Assert.Equal("Research:active=1;lab:storedScience=12.35 dataStored=0.00",
                    TestCommandPartAction.FormatState(new List<PartActionModuleReading>
                    {
                        PartActionModuleReading.Converter("Research", true),
                        PartActionModuleReading.Lab(12.345f, 0f),
                    }));
            }
            finally
            {
                System.Threading.Thread.CurrentThread.CurrentCulture = prev;
            }
        }

        [Fact]
        public void FormatAllState_FlightIdPrefixed_PipeJoined_InGivenOrder()
        {
            var parts = new List<KeyValuePair<uint, IList<PartActionModuleReading>>>
            {
                new KeyValuePair<uint, IList<PartActionModuleReading>>(123, new List<PartActionModuleReading>
                {
                    PartActionModuleReading.Converter("Surface Harvester", true),
                    PartActionModuleReading.AnimationGroup(true),
                }),
                new KeyValuePair<uint, IList<PartActionModuleReading>>(456, new List<PartActionModuleReading>
                {
                    PartActionModuleReading.Converter("Surface Harvester", false),
                    PartActionModuleReading.AnimationGroup(false),
                }),
                new KeyValuePair<uint, IList<PartActionModuleReading>>(7, new List<PartActionModuleReading>()),
            };
            Assert.Equal("123:Surface Harvester:active=1;deployed=1 | 456:Surface Harvester:active=0;deployed=0 | 7:",
                TestCommandPartAction.FormatAllState(parts));
            Assert.Equal(string.Empty, TestCommandPartAction.FormatAllState(null));
            Assert.Equal(string.Empty, TestCommandPartAction.FormatAllState(
                new List<KeyValuePair<uint, IList<PartActionModuleReading>>>()));
        }

        [Fact]
        public void FormatPressProgress_NamesTheSucceededPresses()
        {
            Assert.Equal("presses=2/4", TestCommandPartAction.FormatPressProgress(2, 4));
            Assert.Equal("presses=0/1", TestCommandPartAction.FormatPressProgress(0, 1));
        }

        [Fact]
        public void FormatState_EmptyForNoReadings()
        {
            Assert.Equal(string.Empty, TestCommandPartAction.FormatState(null));
            Assert.Equal(string.Empty, TestCommandPartAction.FormatState(new List<PartActionModuleReading>()));
            Assert.Equal(":active=0", TestCommandPartAction.FormatState(new List<PartActionModuleReading>
            {
                PartActionModuleReading.Converter(null, false),
            }));
        }

        [Fact]
        public void FoldUndockPairs_KeepsOnePortPerDockedPair()
        {
            // A docked pair shows Undock on both ports; two separate pairs stay two.
            var ports = new List<KeyValuePair<uint, uint>>
            {
                new KeyValuePair<uint, uint>(10, 20),
                new KeyValuePair<uint, uint>(20, 10),
                new KeyValuePair<uint, uint>(30, 40),
                new KeyValuePair<uint, uint>(40, 30),
            };
            Assert.Equal(new[] { 0, 2 }, TestCommandPartAction.FoldUndockPairs(ports));
            // One live port whose partner is not listed (or unknown) is one pair.
            Assert.Equal(new[] { 0 }, TestCommandPartAction.FoldUndockPairs(
                new List<KeyValuePair<uint, uint>> { new KeyValuePair<uint, uint>(10, 20) }));
            Assert.Equal(new[] { 0, 1 }, TestCommandPartAction.FoldUndockPairs(
                new List<KeyValuePair<uint, uint>>
                {
                    new KeyValuePair<uint, uint>(10, 0),
                    new KeyValuePair<uint, uint>(11, 0),
                }));
            Assert.Empty(TestCommandPartAction.FoldUndockPairs(null));
        }

        [Fact]
        public void NewVesselPids_AreTheAfterOnlyPids_InAfterOrder()
        {
            Assert.Equal(new uint[] { 9, 7 },
                TestCommandPartAction.NewVesselPids(new uint[] { 1, 2 }, new uint[] { 1, 9, 2, 7, 9 }));
            Assert.Empty(TestCommandPartAction.NewVesselPids(new uint[] { 1, 2 }, new uint[] { 2 }));
            Assert.Equal(new uint[] { 3 }, TestCommandPartAction.NewVesselPids(null, new uint[] { 3 }));
        }

        // ----- answer -----

        [Fact]
        public void Payload_IsInWireOrder()
        {
            var payload = TestCommandPartAction.BuildOkPayload(PartActionKind.Undock, 3620499050, "dockingPort2",
                4242, "Undock", 31337, "VN4 Tug", 2, 3, 3620499050, "Kerbal X");
            Assert.Equal(new[] { "button", "pid", "part", "partId", "event", "newPid", "newName",
                "vesselsBefore", "vesselsAfter", "activePid", "activeName", "converter", "state", "count",
                "packed", "warpIndex", "warpRate", "ut" },
                payload.Select(kv => kv.Key));
            Assert.Equal("undock", Value(payload, "button"));
            Assert.Equal("31337", Value(payload, "newPid"));
            Assert.Equal("VN4 Tug", Value(payload, "newName"));
            Assert.Equal("Kerbal X", Value(payload, "activeName"));
            Assert.Equal(string.Empty, Value(payload, "converter"));
            Assert.Equal(string.Empty, Value(payload, "state"));
            Assert.Equal("1", Value(payload, "count"));
            Assert.Equal("0", Value(payload, "packed"));
            Assert.Equal("0", Value(payload, "warpIndex"));
            Assert.Equal("0", Value(payload, "warpRate"));
            Assert.Equal("0", Value(payload, "ut"));
        }

        [Fact]
        public void Payload_CarriesTheWarpContext_Invariant()
        {
            var prev = System.Threading.Thread.CurrentThread.CurrentCulture;
            try
            {
                System.Threading.Thread.CurrentThread.CurrentCulture =
                    System.Globalization.CultureInfo.GetCultureInfo("de-DE");
                var payload = TestCommandPartAction.BuildOkPayload(PartActionKind.StopConverter, 7, "MiniISRU",
                    55, "StopResourceConverter", 0, null, 1, 1, 7, "Miner", "Lf+Ox", "Lf+Ox:active=0", 1,
                    new PartActionWarpContext(true, 4, 100.0, 1234.5));
                Assert.Equal("1", Value(payload, "packed"));
                Assert.Equal("4", Value(payload, "warpIndex"));
                Assert.Equal("100", Value(payload, "warpRate"));
                Assert.Equal("1234.5", Value(payload, "ut"));
                Assert.Equal("ut", payload.Last().Key);
                Assert.Equal(" packed=1 warpIndex=4 warpRate=37.5 ut=1234.5",
                    TestCommandPartAction.AppendWarpContext(new PartActionWarpContext(true, 4, 37.5, 1234.5)));
            }
            finally
            {
                System.Threading.Thread.CurrentThread.CurrentCulture = prev;
            }
        }

        [Fact]
        public void Payload_CarriesThePressCount()
        {
            var payload = TestCommandPartAction.BuildOkPayload(PartActionKind.Deploy, 7, "MiniDrill",
                123, "DeployModule", 0, null, 1, 1, 7, "Miner", null,
                "123:deployed=1 | 456:deployed=1 | 789:deployed=1 | 1011:deployed=1", 4);
            Assert.Equal("4", Value(payload, "count"));
            Assert.Equal("count", payload[13].Key);
        }

        [Fact]
        public void Payload_CarriesTheConverterAndTheState()
        {
            var payload = TestCommandPartAction.BuildOkPayload(PartActionKind.StartConverter, 7, "MiniISRU",
                55, "StartResourceConverter", 0, null, 1, 1, 7, "ISRU Rover", "Lf+Ox",
                "Lf+Ox:active=1;LiquidFuel:active=0");
            Assert.Equal("startconverter", Value(payload, "button"));
            Assert.Equal("Lf+Ox", Value(payload, "converter"));
            Assert.Equal("Lf+Ox:active=1;LiquidFuel:active=0", Value(payload, "state"));
            Assert.Equal("0", Value(payload, "newPid"));
        }

        [Fact]
        public void AppliedLine_IsGrepStable()
        {
            string line = TestCommandPartAction.FormatAppliedLine(PartActionKind.ControlFrom, 2200110033,
                "probeCoreOcto2.v2", 77, "MakeReference", 0, null, 1, 1, 2200110033, "VN8 Alpha");
            Assert.Equal("partaction applied button=controlfrom pid=2200110033 part='probeCoreOcto2.v2' partId=77 " +
                "event=MakeReference newPid=0 newName='' vessels=1->1 activePid=2200110033 activeName='VN8 Alpha' " +
                "converter='' state='' count=1 packed=0 warpIndex=0 warpRate=0 ut=0",
                line);
        }

        [Fact]
        public void AppliedLine_AppendsTheConverterAndTheState()
        {
            string line = TestCommandPartAction.FormatAppliedLine(PartActionKind.Inspect, 42,
                "Large.Crewed.Lab", 9, string.Empty, 0, null, 1, 1, 42, "ISRU Rover", null,
                "Research:active=0;lab:storedScience=3.10 dataStored=25.00");
            Assert.Equal("partaction applied button=inspect pid=42 part='Large.Crewed.Lab' partId=9 event= " +
                "newPid=0 newName='' vessels=1->1 activePid=42 activeName='ISRU Rover' converter='' " +
                "state='Research:active=0;lab:storedScience=3.10 dataStored=25.00' count=1 packed=0 warpIndex=0 " +
                "warpRate=0 ut=0", line);
            Assert.StartsWith("partaction applied button=startconverter pid=42 part='MiniISRU' partId=9 " +
                "event=StartResourceConverter ", TestCommandPartAction.FormatAppliedLine(
                    PartActionKind.StartConverter, 42, "MiniISRU", 9, "StartResourceConverter", 0, null, 1, 1,
                    42, "ISRU Rover", "Lf+Ox", "Lf+Ox:active=1"));
            Assert.EndsWith(" converter='Lf+Ox' state='Lf+Ox:active=1' count=1 packed=0 warpIndex=0 warpRate=0 ut=0",
                TestCommandPartAction.FormatAppliedLine(
                PartActionKind.StartConverter, 42, "MiniISRU", 9, "StartResourceConverter", 0, null, 1, 1,
                42, "ISRU Rover", "Lf+Ox", "Lf+Ox:active=1"));
            Assert.EndsWith(" state='123:deployed=1 | 456:deployed=1' count=2 packed=0 warpIndex=0 warpRate=0 ut=0",
                TestCommandPartAction.FormatAppliedLine(
                PartActionKind.Deploy, 42, "MiniDrill", 123, "DeployModule", 0, null, 1, 1,
                42, "Miner", null, "123:deployed=1 | 456:deployed=1", 2));
            // A press during a detached rails warp on the packed rover: the tail a lane anchors.
            Assert.EndsWith(" state='radiator:cooling=1' count=1 packed=1 warpIndex=5 warpRate=1000 ut=86400.25",
                TestCommandPartAction.FormatAppliedLine(
                PartActionKind.RadiatorOn, 42, "radPanelSm", 9, "Activate", 0, null, 1, 1,
                42, "Miner", null, "radiator:cooling=1", 1, new PartActionWarpContext(true, 5, 1000.0, 86400.25)));
        }

        // ----- transfer / partPid -----

        [Theory]
        [InlineData(null, true, 0u, false)]
        [InlineData("", true, 0u, false)]
        [InlineData("1158021052", true, 1158021052u, true)]
        [InlineData("0", false, 0u, false)]
        [InlineData("-5", false, 0u, false)]
        [InlineData("12x", false, 0u, false)]
        [InlineData("4294967296", false, 0u, false)]
        public void ParsePartPid_IsANonzeroInvariantUint(string raw, bool ok, uint expected, bool has)
        {
            string reason = TestCommandPartAction.ParsePartPid(raw, out uint partPid, out bool hasPartPid);
            Assert.Equal(ok ? null : "partaction-part-pid-arg-invalid", reason);
            Assert.Equal(expected, partPid);
            Assert.Equal(has, hasPartPid);
            Assert.Equal("partPid", TestCommandPartAction.PartPidKey);
        }

        [Fact]
        public void ParseResource_IsRequiredOnTransfer_AndRefusedElsewhere()
        {
            Assert.Equal("partaction-resource-arg-missing",
                TestCommandPartAction.ParseResource(null, PartActionKind.Transfer, out string none));
            Assert.Null(none);
            Assert.Null(TestCommandPartAction.ParseResource("Ore", PartActionKind.Transfer, out string ore));
            Assert.Equal("Ore", ore);
            Assert.Equal("partaction-resource-arg-unexpected",
                TestCommandPartAction.ParseResource("Ore", PartActionKind.Inspect, out string dropped));
            Assert.Null(dropped);
            Assert.Null(TestCommandPartAction.ParseResource(null, PartActionKind.Deploy, out _));
            Assert.Equal("resource", TestCommandPartAction.ResourceKey);
        }

        [Fact]
        public void Transfer_NeedsAPart_IsWholePart_TakesNoAll_AndPressesNoEvent()
        {
            Assert.Null(TestCommandPartAction.ParseButton("transfer", out PartActionKind kind));
            Assert.True(TestCommandPartAction.RequiresPart(kind));
            Assert.True(TestCommandPartAction.IsWholePartKind(kind));
            Assert.True(TestCommandPartAction.IsTransferKind(kind));
            Assert.False(TestCommandPartAction.IsTransferKind(PartActionKind.Inspect));
            Assert.Equal("partaction-all-arg-unexpected",
                TestCommandPartAction.ParseAll("true", kind, out _));
            Assert.Empty(TestCommandPartAction.EventNamesFor(kind));
            Assert.Equal("partaction-part-arg-missing", TestCommandPartAction.ParsePart(null, kind, out _));
        }

        [Fact]
        public void DecideCandidates_Transfer_NoResourceIsNotFound_TwoTanksAreAmbiguous()
        {
            // The named part does not carry the resource.
            Assert.Equal("partaction-resource-not-found", TestCommandPartAction.DecideCandidates(
                PartActionKind.Transfer, "RadialOreTank", 2, null, 0, 0, 0, 0, false));
            // Two tanks of one name, no partPid: never a silent first pick.
            Assert.Equal("partaction-part-ambiguous", TestCommandPartAction.DecideCandidates(
                PartActionKind.Transfer, "RadialOreTank", 4, null, 0, 0, 4, 4, false));
            // partPid kept one.
            Assert.Null(TestCommandPartAction.DecideCandidates(
                PartActionKind.Transfer, "RadialOreTank", 1, null, 0, 0, 1, 1, false));
            Assert.Equal("partaction-part-not-found", TestCommandPartAction.DecideCandidates(
                PartActionKind.Transfer, "RadialOreTank", 0, null, 0, 0, 0, 0, false));
        }

        [Fact]
        public void PlanTransfer_FillsTheDestination_InSourceOrder_NeverNegative()
        {
            double[] takes = TestCommandPartAction.PlanTransfer(75.0, new[] { 40.0, 50.0, 10.0 }, out double moved);
            Assert.Equal(new[] { 40.0, 35.0, 0.0 }, takes);
            Assert.Equal(75.0, moved, 9);

            takes = TestCommandPartAction.PlanTransfer(100.0, new[] { 12.5, 0.0, -3.0, 7.5 }, out moved);
            Assert.Equal(new[] { 12.5, 0.0, 0.0, 7.5 }, takes);
            Assert.Equal(20.0, moved, 9);

            takes = TestCommandPartAction.PlanTransfer(0.0, new[] { 5.0 }, out moved);
            Assert.Equal(new[] { 0.0 }, takes);
            Assert.Equal(0.0, moved);
            Assert.Equal("partaction-transfer-nothing-moved", TestCommandPartAction.DecideTransfer(moved));

            takes = TestCommandPartAction.PlanTransfer(-1.0, new[] { 5.0 }, out moved);
            Assert.Equal(0.0, moved);
            takes = TestCommandPartAction.PlanTransfer(double.NaN, new[] { 5.0 }, out moved);
            Assert.Equal(0.0, moved);
            takes = TestCommandPartAction.PlanTransfer(10.0, null, out moved);
            Assert.Empty(takes);
            Assert.Equal("partaction-transfer-nothing-moved", TestCommandPartAction.DecideTransfer(moved));
            Assert.Null(TestCommandPartAction.DecideTransfer(0.5));
        }

        [Theory]
        [InlineData(null, true, null, 0.0, false)]
        [InlineData("", true, null, 0.0, false)]
        [InlineData("30", true, null, 30.0, true)]
        [InlineData("0.5", true, null, 0.5, true)]
        [InlineData("0", true, "partaction-amount-arg-invalid", 0.0, false)]
        [InlineData("-5", true, "partaction-amount-arg-invalid", 0.0, false)]
        [InlineData("abc", true, "partaction-amount-arg-invalid", 0.0, false)]
        [InlineData("1,5", true, "partaction-amount-arg-invalid", 0.0, false)]
        [InlineData("NaN", true, "partaction-amount-arg-invalid", 0.0, false)]
        [InlineData("Infinity", true, "partaction-amount-arg-invalid", 0.0, false)]
        [InlineData("1e3", true, "partaction-amount-arg-invalid", 0.0, false)]
        [InlineData("30", false, "partaction-amount-arg-unexpected", 0.0, false)]
        [InlineData(null, false, null, 0.0, false)]
        public void ParseAmount_IsAPositiveDecimal_OnTransferOnly(
            string raw, bool transfer, string expectedReason, double expected, bool has)
        {
            PartActionKind kind = transfer ? PartActionKind.Transfer : PartActionKind.Inspect;
            CultureInfo prior = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = new CultureInfo("de-DE");
                string reason = TestCommandPartAction.ParseAmount(raw, kind, out double amount, out bool hasAmount);
                Assert.Equal(expectedReason, reason);
                Assert.Equal(expected, amount, 9);
                Assert.Equal(has, hasAmount);
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = prior;
            }
            Assert.Equal("amount", TestCommandPartAction.AmountKey);
        }

        [Fact]
        public void CapTransferRoom_CapsTheFillAtTheAmount_AndOnlyWhenGiven()
        {
            Assert.Equal(75.0, TestCommandPartAction.CapTransferRoom(75.0, false, 0.0), 9);
            Assert.Equal(30.0, TestCommandPartAction.CapTransferRoom(75.0, true, 30.0), 9);
            // A cap above the room changes nothing; no room stays no room.
            Assert.Equal(75.0, TestCommandPartAction.CapTransferRoom(75.0, true, 100.0), 9);
            Assert.Equal(0.0, TestCommandPartAction.CapTransferRoom(0.0, true, 30.0), 9);
            Assert.Equal(0.0, TestCommandPartAction.CapTransferRoom(-1.0, true, 30.0), 9);
            Assert.Equal(0.0, TestCommandPartAction.CapTransferRoom(double.NaN, false, 0.0), 9);

            // The capped plan the RDK-0 take-back flies: 30 of the station tank's 75 into
            // the tug's empty 75-unit tank.
            double[] takes = TestCommandPartAction.PlanTransfer(
                TestCommandPartAction.CapTransferRoom(75.0, true, 30.0), new[] { 75.0, 0.0 }, out double moved);
            Assert.Equal(new[] { 30.0, 0.0 }, takes);
            Assert.Equal(30.0, moved, 9);
            Assert.Null(TestCommandPartAction.DecideTransfer(moved));
            // A cap above what the sources hold moves what they hold.
            TestCommandPartAction.PlanTransfer(
                TestCommandPartAction.CapTransferRoom(75.0, true, 50.0), new[] { 20.0 }, out moved);
            Assert.Equal(20.0, moved, 9);
        }

        [Fact]
        public void FormatTransferCapTail_IsEmptyWithoutACap_AndInvariant()
        {
            CultureInfo prior = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = new CultureInfo("de-DE");
                Assert.Equal(string.Empty, TestCommandPartAction.FormatTransferCapTail(false, 30.0));
                Assert.Equal(" cap=30.0000", TestCommandPartAction.FormatTransferCapTail(true, 30.0));
                Assert.Equal(" cap=12.5000", TestCommandPartAction.FormatTransferCapTail(true, 12.5));
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = prior;
            }
        }

        [Fact]
        public void TransferTailAndPayload_AreInvariantAndInWireOrder()
        {
            CultureInfo prior = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = new CultureInfo("de-DE");
                Assert.Equal(" resource=Ore moved=12.5000 sources=2 destBefore=0.0000 destAfter=12.5000 destMax=75.0000",
                    TestCommandPartAction.FormatTransferTail("Ore", 12.5, 2, 0.0, 12.5, 75.0));
                var fields = TestCommandPartAction.TransferPayloadFields("Ore", 12.5, 2, 0.0, 12.5, 75.0);
                Assert.Equal(new[] { "resource", "moved", "sources", "destBefore", "destAfter", "destMax" },
                    fields.Select(kv => kv.Key).ToArray());
                Assert.Equal("12.5000", fields[1].Value);
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = prior;
            }
        }

        [Theory]
        [InlineData("breakpanel", "breakPanels", "partaction-deployable-not-found")]
        [InlineData("breakwheel", "DamageWheel", "partaction-wheel-not-found")]
        public void Break_CallsTheStockBreakMethod_AndRefusesAPartWithNoSuchModule(
            string token, string eventName, string notFound)
        {
            Assert.Null(TestCommandPartAction.ParseButton(token, out PartActionKind kind));
            Assert.Equal(token == "breakpanel" ? PartActionKind.BreakPanel : PartActionKind.BreakWheel, kind);
            Assert.Equal(token, TestCommandPartAction.Token(kind));
            Assert.True(TestCommandPartAction.RequiresPart(kind));
            Assert.True(TestCommandPartAction.IsBreakKind(kind));
            Assert.True(TestCommandPartAction.IsTypedModuleKind(kind));
            Assert.True(TestCommandPartAction.AcceptsAll(kind));
            Assert.False(TestCommandPartAction.IsWholePartKind(kind));
            Assert.False(TestCommandPartAction.AcceptsConverter(kind));
            Assert.Null(TestCommandPartAction.ServoActionNameFor(kind));
            Assert.Equal(eventName, TestCommandPartAction.BreakEventNameFor(kind));
            // A direct call of the physics path's method, not a part-menu event.
            Assert.Empty(TestCommandPartAction.EventNamesFor(kind));
            foreach (string t in TestCommandPartAction.ButtonValues)
            {
                Assert.Null(TestCommandPartAction.ParseButton(t, out PartActionKind k));
                Assert.Equal(t == "breakpanel" || t == "breakwheel", TestCommandPartAction.IsBreakKind(k));
                Assert.Equal(t == "breakpanel" || t == "breakwheel",
                    TestCommandPartAction.BreakEventNameFor(k) != null);
            }
            // A named part carrying no such module is a spec fault; one already broken is a
            // live state (no candidate), as a hidden part-menu button is.
            Assert.Equal(notFound, TestCommandPartAction.DecideCandidates(
                kind, "probeCoreOcto2.v2", 1, null, 0, 0, 0, 0, false));
            Assert.Equal("partaction-event-unavailable", TestCommandPartAction.DecideCandidates(
                kind, "solarPanels2", 1, null, 0, 0, 1, 0, false));
            Assert.Equal("partaction-part-not-found", TestCommandPartAction.DecideCandidates(
                kind, "solarPanels2", 0, null, 0, 0, 0, 0, false));
            Assert.Equal("partaction-part-ambiguous", TestCommandPartAction.DecideCandidates(
                kind, "solarPanels2", 2, null, 0, 0, 2, 2, false));
            Assert.Null(TestCommandPartAction.DecideCandidates(
                kind, "solarPanels2", 2, null, 0, 0, 2, 2, true));
            Assert.Null(TestCommandPartAction.DecideCandidates(
                kind, "solarPanels2", 1, null, 0, 0, 1, 1, false));
            ParsedCommand cmd = Cmd("button=" + token + " part=solarPanels2");
            Assert.True(cmd.ParseOk);
            Assert.Equal(token, cmd.Args["button"]);
        }

        [Theory]
        [InlineData("breakpanel", "EXTENDED", false, true)]
        [InlineData("breakpanel", "RETRACTED", false, true)]
        [InlineData("breakpanel", "BROKEN", false, false)]
        [InlineData("breakpanel", null, false, true)]
        [InlineData("breakwheel", null, false, true)]
        [InlineData("breakwheel", null, true, false)]
        [InlineData("servomax", "EXTENDED", false, false)]
        public void IsBreakCandidate_SkipsWhatIsAlreadyBroken(
            string token, string deployState, bool wheelDamaged, bool expected)
        {
            Assert.Null(TestCommandPartAction.ParseButton(token, out PartActionKind kind));
            Assert.Equal(expected, TestCommandPartAction.IsBreakCandidate(kind, deployState, wheelDamaged));
            Assert.False(TestCommandPartAction.IsBreakCandidate(PartActionKind.Unknown, deployState, wheelDamaged));
        }

        [Fact]
        public void FormatState_ReadsTheBrokenDeployableAndWheel()
        {
            Assert.Equal("deployable:state=BROKEN", TestCommandPartAction.FormatState(
                new List<PartActionModuleReading> { PartActionModuleReading.Deployable("BROKEN") }));
            Assert.Equal("wheel:damaged=1", TestCommandPartAction.FormatState(
                new List<PartActionModuleReading> { PartActionModuleReading.WheelDamage(true) }));
            Assert.Equal("wheel:damaged=0;deployable:state=EXTENDED", TestCommandPartAction.FormatState(
                new List<PartActionModuleReading>
                {
                    PartActionModuleReading.WheelDamage(false),
                    PartActionModuleReading.Deployable("EXTENDED"),
                }));
            Assert.Equal("deployable:state=", TestCommandPartAction.FormatState(
                new List<PartActionModuleReading> { PartActionModuleReading.Deployable(null) }));
        }

        [Fact]
        public void TheTransferArgsReachTheVerb()
        {
            ParsedCommand cmd = Cmd("button=transfer part=RadialOreTank partPid=1158021052 resource=Ore");
            Assert.True(cmd.ParseOk);
            Assert.Equal("transfer", cmd.Args["button"]);
            Assert.Equal("1158021052", cmd.Args["partPid"]);
            Assert.Equal("Ore", cmd.Args["resource"]);
        }

        [Fact]
        public void TakeData_IsTheExperimentsEvaTakeData_OnOnePart()
        {
            Assert.Null(TestCommandPartAction.ParseButton("takedata", out PartActionKind kind));
            Assert.Equal(PartActionKind.TakeData, kind);
            Assert.Equal("takedata", TestCommandPartAction.Token(kind));
            Assert.True(TestCommandPartAction.RequiresPart(kind));
            Assert.False(TestCommandPartAction.AcceptsAll(kind));
            Assert.False(TestCommandPartAction.IsTypedModuleKind(kind));
            Assert.False(TestCommandPartAction.IsWholePartKind(kind));
            Assert.Equal(new[] { "CollectDataExternalEvent" }, TestCommandPartAction.EventNamesFor(kind));
            Assert.Equal("partaction-all-arg-unexpected",
                TestCommandPartAction.ParseAll("true", kind, out bool all));
            Assert.False(all);
            // An experiment part without data is a live state, as for labprocess.
            Assert.Equal("partaction-experiment-no-data", TestCommandPartAction.DecideCandidates(
                kind, "sensorThermometer", 1, null, 0, 1, -1, 0, false));
            Assert.Equal("partaction-event-unavailable", TestCommandPartAction.DecideCandidates(
                kind, "batteryBankMini", 1, null, 0, 0, -1, 0, false));
            Assert.Null(TestCommandPartAction.DecideCandidates(
                kind, "sensorThermometer", 1, null, 0, 1, -1, 1, false));
            ParsedCommand cmd = Cmd("button=takedata pid=2200110055 part=sensorThermometer");
            Assert.True(cmd.ParseOk);
            Assert.Equal("2200110055", cmd.Args["pid"]);
        }

        [Theory]
        [InlineData(true, true, true, null)]
        [InlineData(true, true, false, null)]
        [InlineData(true, false, false, null)]
        [InlineData(true, false, true, "partaction-takedata-needs-confirm")]
        [InlineData(false, true, false, "partaction-takedata-not-eva")]
        [InlineData(false, false, true, "partaction-takedata-not-eva")]
        public void DecideTakeData_NeedsAnActiveKerbal_AndNoConfirmDialog(
            bool activeIsEva, bool rerunnable, bool warning, string expected)
        {
            Assert.Equal(expected, TestCommandPartAction.DecideTakeData(activeIsEva, rerunnable, warning));
        }

        [Fact]
        public void CollectAll_IsTheContainersOwnAction_OnTheActiveVessel()
        {
            Assert.Null(TestCommandPartAction.ParseButton("collectall", out PartActionKind kind));
            Assert.Equal(PartActionKind.CollectAll, kind);
            Assert.Equal("collectall", TestCommandPartAction.Token(kind));
            Assert.True(TestCommandPartAction.RequiresPart(kind));
            Assert.False(TestCommandPartAction.AcceptsAll(kind));
            Assert.True(TestCommandPartAction.IsTypedModuleKind(kind));
            Assert.Equal("CollectAllAction", TestCommandPartAction.CollectAllActionName);
            Assert.Empty(TestCommandPartAction.EventNamesFor(kind));
            Assert.Equal("partaction-container-not-found", TestCommandPartAction.DecideCandidates(
                kind, "sensorThermometer", 1, null, 0, 0, 0, 0, false));
            Assert.Null(TestCommandPartAction.DecideCandidates(
                kind, "mk1pod.v2", 1, null, 0, 0, 1, 1, false));
            Assert.Null(TestCommandPartAction.DecideCollectTarget(true));
            Assert.Equal("partaction-collect-not-active-vessel", TestCommandPartAction.DecideCollectTarget(false));
        }

        [Fact]
        public void TakeAll_IsTheContainersEvaTakeData_OnOnePart()
        {
            Assert.Null(TestCommandPartAction.ParseButton("takeall", out PartActionKind kind));
            Assert.Equal(PartActionKind.TakeAll, kind);
            Assert.Equal("takeall", TestCommandPartAction.Token(kind));
            Assert.True(TestCommandPartAction.RequiresPart(kind));
            Assert.False(TestCommandPartAction.AcceptsAll(kind));
            Assert.True(TestCommandPartAction.IsTypedModuleKind(kind));
            Assert.True(TestCommandPartAction.IsContainerKind(kind));
            Assert.False(TestCommandPartAction.IsContainerKind(PartActionKind.TakeData));
            Assert.Equal(new[] { "CollectDataExternalEvent" }, TestCommandPartAction.EventNamesFor(kind));
            Assert.Equal("partaction-container-not-found", TestCommandPartAction.DecideCandidates(
                kind, "sensorThermometer", 1, null, 0, 0, 0, 0, false));
            // A container on a part that holds nothing: stock shows no button.
            Assert.Equal("partaction-event-unavailable", TestCommandPartAction.DecideCandidates(
                kind, "mk1pod.v2", 1, null, 0, 0, 1, 0, false));
            Assert.Null(TestCommandPartAction.DecideCandidates(
                kind, "mk1pod.v2", 1, null, 0, 0, 1, 1, false));
            ParsedCommand cmd = Cmd("button=takeall pid=2200110055 part=mk1pod.v2");
            Assert.True(cmd.ParseOk);
            Assert.Equal("takeall", cmd.Args["button"]);
        }

        [Theory]
        [InlineData(0, 1, null)]
        [InlineData(1, 3, null)]
        [InlineData(0, 0, "partaction-science-not-moved")]
        [InlineData(2, 2, "partaction-science-not-moved")]
        [InlineData(2, 1, "partaction-science-not-moved")]
        public void DecideScienceMoved_TheReceiverMustGrow(int before, int after, string expected)
        {
            Assert.Equal(expected, TestCommandPartAction.DecideScienceMoved(before, after));
        }

        [Fact]
        public void ScienceTail_AndPayload_NameTheReceiverCounts()
        {
            Assert.Equal(" dataBefore=0 dataAfter=2", TestCommandPartAction.FormatScienceTail(0, 2));
            List<KeyValuePair<string, string>> fields = TestCommandPartAction.SciencePayloadFields(1, 3);
            Assert.Equal("1", Value(fields, "dataBefore"));
            Assert.Equal("3", Value(fields, "dataAfter"));
            Assert.Equal(2, fields.Count);
        }

        [Fact]
        public void Reasons_AreTheGateOrder_AndDisjointFromTheErrors()
        {
            Assert.Equal(48, TestCommandPartAction.Reasons.Length);
            Assert.Equal("partaction-container-not-found", TestCommandPartAction.Reasons[40]);
            Assert.Equal("partaction-takedata-not-eva", TestCommandPartAction.Reasons[41]);
            Assert.Equal("partaction-takedata-needs-confirm", TestCommandPartAction.Reasons[42]);
            Assert.Equal("partaction-collect-not-active-vessel", TestCommandPartAction.Reasons[43]);
            Assert.Equal("partaction-experiment-arg-unexpected", TestCommandPartAction.Reasons[44]);
            Assert.Equal("partaction-experiment-not-found", TestCommandPartAction.Reasons[45]);
            Assert.Contains("partaction-science-not-moved", TestCommandPartAction.ErrorReasons);
            Assert.Equal("partaction-servo-not-found", TestCommandPartAction.Reasons[36]);
            Assert.Equal("partaction-rotor-not-found", TestCommandPartAction.Reasons[37]);
            Assert.Equal("partaction-deployable-not-found", TestCommandPartAction.Reasons[38]);
            Assert.Equal("partaction-wheel-not-found", TestCommandPartAction.Reasons[39]);
            Assert.Equal("partaction-button-arg-missing", TestCommandPartAction.Reasons[0]);
            Assert.Equal("partaction-converter-arg-unexpected", TestCommandPartAction.Reasons[3]);
            Assert.Equal("partaction-all-arg-invalid", TestCommandPartAction.Reasons[4]);
            Assert.Equal("partaction-all-arg-unexpected", TestCommandPartAction.Reasons[5]);
            Assert.Equal("partaction-pid-arg-invalid", TestCommandPartAction.Reasons[6]);
            Assert.Equal("partaction-part-pid-arg-invalid", TestCommandPartAction.Reasons[7]);
            Assert.Equal("partaction-resource-arg-missing", TestCommandPartAction.Reasons[8]);
            Assert.Equal("partaction-resource-arg-unexpected", TestCommandPartAction.Reasons[9]);
            Assert.Equal("partaction-amount-arg-invalid", TestCommandPartAction.Reasons[10]);
            Assert.Equal("partaction-amount-arg-unexpected", TestCommandPartAction.Reasons[11]);
            Assert.Equal("partaction-resource-not-found", TestCommandPartAction.Reasons[34]);
            Assert.Equal("partaction-transfer-nothing-moved", TestCommandPartAction.Reasons[35]);
            Assert.Equal("partaction-expect-snapshot-arg-invalid", TestCommandPartAction.Reasons[12]);
            Assert.Equal("partaction-tolerance-arg-invalid", TestCommandPartAction.Reasons[16]);
            Assert.Equal("partaction-unknown-recording", TestCommandPartAction.Reasons[21]);
            Assert.Equal("partaction-converter-not-found", TestCommandPartAction.Reasons[23]);
            Assert.Equal("partaction-event-unavailable", TestCommandPartAction.Reasons[25]);
            Assert.Equal("partaction-lab-not-active-vessel", TestCommandPartAction.Reasons[27]);
            Assert.Equal("partaction-lab-unavailable", TestCommandPartAction.Reasons[30]);
            Assert.Equal("partaction-radiator-not-found", TestCommandPartAction.Reasons[31]);
            Assert.Equal("partaction-engine-not-found", TestCommandPartAction.Reasons[32]);
            Assert.DoesNotContain("partaction-lab-method-missing", TestCommandPartAction.Reasons);
            Assert.Equal(TestCommandPartAction.Reasons.Length, TestCommandPartAction.Reasons.Distinct().Count());
            foreach (string r in new[]
            {
                TestCommandPartAction.ConverterArgUnexpectedReason, TestCommandPartAction.ConverterNotFoundReason,
                TestCommandPartAction.ExperimentNoDataReason,
                TestCommandPartAction.AllArgInvalidReason, TestCommandPartAction.AllArgUnexpectedReason,
                TestCommandPartAction.RadiatorNotFoundReason, TestCommandPartAction.EngineNotFoundReason,
                TestCommandPartAction.ExpectSnapshotArgInvalidReason, TestCommandPartAction.SnapshotArgUnexpectedReason,
                TestCommandPartAction.ExpectSnapshotNeedsRecReason, TestCommandPartAction.RecArgInvalidReason,
                TestCommandPartAction.ToleranceArgInvalidReason, TestCommandPartAction.UnknownRecordingReason,
                TestCommandPartAction.LabNotActiveVesselReason, TestCommandPartAction.LabPageMissingReason,
                TestCommandPartAction.LabValueZeroReason, TestCommandPartAction.LabUnavailableReason,
            })
                Assert.Contains(r, TestCommandPartAction.Reasons);
            Assert.Empty(TestCommandPartAction.Reasons.Intersect(TestCommandPartAction.ErrorReasons));
            Assert.All(TestCommandPartAction.Reasons, r => Assert.StartsWith("partaction-", r));
        }
    
        [Fact]
        public void Menu_NeedsAnEventName_AndNoOtherButtonTakesOne()
        {
            Assert.Null(TestCommandPartAction.ParseButton("menu", out PartActionKind kind));
            Assert.Equal(PartActionKind.Menu, kind);
            Assert.Equal("menu", TestCommandPartAction.Token(kind));
            Assert.Null(TestCommandPartAction.ParseEvent("Freeze Bob Kerman", kind, out string name));
            Assert.Equal("Freeze Bob Kerman", name);
            Assert.Equal("partaction-event-arg-missing", TestCommandPartAction.ParseEvent("", kind, out _));
            Assert.Equal("partaction-event-arg-unexpected",
                TestCommandPartAction.ParseEvent("Freeze Bob Kerman", PartActionKind.Deploy, out name));
            Assert.Null(name);
            Assert.Null(TestCommandPartAction.ParseEvent(null, PartActionKind.Deploy, out _));
            Assert.Equal("partaction-event-unavailable",
                TestCommandPartAction.DecideCandidates(kind, "CRY-1300Freezer", 1, null, 0, 0, 0));
        }

        [Fact]
        public void Experiment_NamesOneModuleOfAKerbal()
        {
            Assert.Null(TestCommandPartAction.ParseExperiment(null, PartActionKind.Deploy, out string id));
            Assert.Null(id);
            Assert.Null(TestCommandPartAction.ParseExperiment("evaScience", PartActionKind.Experiment, out id));
            Assert.Equal("evaScience", id);
            Assert.Equal("partaction-experiment-arg-unexpected",
                TestCommandPartAction.ParseExperiment("evaScience", PartActionKind.Deploy, out id));
            Assert.Null(id);

            Assert.Null(TestCommandPartAction.DecideExperiment(null, 1, 0));
            Assert.Null(TestCommandPartAction.DecideExperiment("evaScience", 1, 1));
            Assert.Null(TestCommandPartAction.DecideExperiment("evaScience", 0, 0)); // part-not-found answers
            Assert.Equal("partaction-experiment-not-found",
                TestCommandPartAction.DecideExperiment("evaScience", 1, 0));
        }

        [Fact]
        public void DeployButtons_PressEachDeployFamilysOwnEvent()
        {
            var deploy = PartActionKind.Deploy;
            var retract = PartActionKind.Retract;
            Assert.True(TestCommandPartAction.IsDeployKind(deploy));
            Assert.True(TestCommandPartAction.IsDeployKind(retract));
            Assert.False(TestCommandPartAction.IsDeployKind(PartActionKind.ChuteDeploy));

            // The original buttons, unchanged.
            Assert.Equal("DeployModule", TestCommandPartAction.DeployButtonEventName(deploy, TestCommandPartAction.DeployButtonFamily.AnimationGroup, null));
            Assert.Equal("RetractModule", TestCommandPartAction.DeployButtonEventName(retract, TestCommandPartAction.DeployButtonFamily.AnimationGroup, null));
            // Extend / Retract: stock shows only the event that applies.
            Assert.Equal("Extend", TestCommandPartAction.DeployButtonEventName(deploy, TestCommandPartAction.DeployButtonFamily.DeployablePart, null));
            Assert.Equal("Retract", TestCommandPartAction.DeployButtonEventName(retract, TestCommandPartAction.DeployButtonFamily.RetractableLadder, null));
            // One-event toggles: only from the opposite end, never mid-travel.
            Assert.Equal("EventToggle", TestCommandPartAction.DeployButtonEventName(deploy, TestCommandPartAction.DeployButtonFamily.WheelDeployment, true));
            Assert.Null(TestCommandPartAction.DeployButtonEventName(deploy, TestCommandPartAction.DeployButtonFamily.WheelDeployment, false));
            Assert.Equal("EventToggle", TestCommandPartAction.DeployButtonEventName(retract, TestCommandPartAction.DeployButtonFamily.WheelDeployment, false));
            Assert.Null(TestCommandPartAction.DeployButtonEventName(retract, TestCommandPartAction.DeployButtonFamily.WheelDeployment, null));
            Assert.Equal("Toggle", TestCommandPartAction.DeployButtonEventName(deploy, TestCommandPartAction.DeployButtonFamily.AnimateGeneric, true));
            Assert.Null(TestCommandPartAction.DeployButtonEventName(deploy, TestCommandPartAction.DeployButtonFamily.AnimateGeneric, false));
            Assert.Null(TestCommandPartAction.DeployButtonEventName(deploy, TestCommandPartAction.DeployButtonFamily.AnimateGeneric, null));
            // KerBalloons: one event each way, shown only when it applies.
            Assert.Equal("inflateBalloon", TestCommandPartAction.DeployButtonEventName(deploy, TestCommandPartAction.DeployButtonFamily.KerBalloon, null));
            Assert.Equal("deflateBalloon", TestCommandPartAction.DeployButtonEventName(retract, TestCommandPartAction.DeployButtonFamily.KerBalloon, null));
            Assert.Null(TestCommandPartAction.DeployButtonEventName(deploy, TestCommandPartAction.DeployButtonFamily.None, true));
            Assert.Null(TestCommandPartAction.DeployButtonEventName(PartActionKind.ChuteDeploy, TestCommandPartAction.DeployButtonFamily.DeployablePart, true));
        }
    }
}
