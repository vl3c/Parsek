using System.Globalization;
using System.Threading;
using Parsek.TestCommands;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The pure halves behind the far-watch lanes FW-10 to FW-15 (design-far-watch.md 13, 16.2,
    /// 17.4): the FarWatch seam's cycle / node / alarm / autosave ops, the rec= target and the
    /// window-button entries, the independent drone-to-ghost deviation sample gate and the new
    /// log formatters.
    /// </summary>
    public class FarWatchLaneSeamTests
    {
        // FW-26: a window button start during a running far watch is the W press during the
        // watch; every other start and every setup op stays refused while one runs.
        [Theory]
        [InlineData("Start", "recordings", true, true)]
        [InlineData("Start", "timeline", true, true)]
        [InlineData("Start", "missions", true, true)]
        [InlineData("Start", null, true, false)]
        [InlineData("Start", "", true, false)]
        [InlineData("Node", "recordings", true, false)]
        [InlineData("Alarm", null, true, false)]
        [InlineData("Start", "recordings", false, false)]
        public void ButtonPressDuringFarWatch_OnlyAWindowButtonStartWhileRunning(
            string op, string via, bool running, bool expected)
        {
            var parsed = (FarWatchOp)System.Enum.Parse(typeof(FarWatchOp), op);
            Assert.Equal(expected, TestCommandFarWatch.IsButtonPressDuringFarWatch(parsed, via, running));
        }

        // FW-28: orbitcontract accepts a stock orbit contract on the drone's orbit; no other key.
        [Fact]
        public void Parse_OrbitContract_ReadsNoOtherKey()
        {
            Assert.Null(TestCommandFarWatch.TryParseArgs("orbitcontract", null, null, null, null, null, null, out TestCommandFarWatch.Args a));
            Assert.Equal("OrbitContract", a.Op.ToString());
            Assert.Contains("orbitcontract", TestCommandFarWatch.OpValues);
            Assert.Equal(TestCommandFarWatch.LoseShipArgUnreadReason,
                TestCommandFarWatch.TryParseArgs("orbitcontract", "1", null, null, null, null, null, out TestCommandFarWatch.Args _));
        }

        [Theory]
        [InlineData(0.0, 700000.0, true)]
        [InlineData(0.3, 520000.0, true)]
        [InlineData(0.99, 9e6, true)]
        [InlineData(1.0, 700000.0, false)]
        [InlineData(6.8, -267171.0, false)]
        [InlineData(-0.1, 700000.0, false)]
        [InlineData(double.NaN, 700000.0, false)]
        [InlineData(0.1, double.NaN, false)]
        [InlineData(0.1, 0.0, false)]
        public void OrbitContractShape_OnlyAClosedOrbit(double ecc, double sma, bool expected)
        {
            Assert.Equal(expected, TestCommandFarWatch.IsOrbitContractShape(ecc, sma));
        }

        [Fact]
        public void OrbitContractNode_CarriesTheKeysStockLoads()
        {
            ConfigNode node = TestCommandFarWatch.BuildOrbitContractNode("g", "Agency", 1,
                0.087, 0.0044, 679911.5, 12.5, 30.25, 1.5, 21000.0);
            Assert.Equal("SatelliteContract", node.GetValue("type"));
            Assert.Equal("Offered", node.GetValue("state"));
            Assert.Equal("None", node.GetValue("deadlineType"));
            Assert.Equal("None", node.GetValue("expiryType"));
            Assert.Equal(12, node.GetValue("values").Split(',').Length);
            Assert.Equal("1", node.GetValue("targetBody"));
            ConfigNode[] ps = node.GetNodes("PARAM");
            Assert.Single(ps);
            ConfigNode p = ps[0];
            Assert.Equal("SpecificOrbitParameter", p.GetValue("name"));
            Assert.Equal(5, p.GetValue("values").Split(',').Length);
            Assert.Equal("1", p.GetValue("TargetBody"));
            Assert.Equal("679911.5", p.GetValue("sma"));
            Assert.Equal("0.0044", p.GetValue("eccentricity"));
            Assert.Equal("21000", p.GetValue("epoch"));
            foreach (string k in new[] { "deviationWindow", "orbitType", "inclination", "lan",
                "argumentOfPeriapsis", "meanAnomalyAtEpoch" })
                Assert.True(p.HasValue(k), k);
        }

        // FW-28 (todo FAR-WATCH-DRONE-SITUATION-STALE): the situation stock derives for the
        // drone where it is, the one orbitcontract waits for. Kerbin: R 600 km, atmosphere 70 km.
        [Theory]
        // The FW-28 ghost's parking orbit: sma 679912, ecc 0.0044, Pe about 77 km.
        [InlineData(80000.0, 0.0044, 682904.0, 84159286.0, 76920.0, true, 70000.0, Vessel.Situations.ORBITING)]
        // Inside the atmosphere: FLYING whatever the orbit.
        [InlineData(50.0, 0.9948, 600200.0, 84159286.0, -599000.0, true, 70000.0, Vessel.Situations.FLYING)]
        [InlineData(69999.0, 0.0044, 682904.0, 84159286.0, 76920.0, true, 70000.0, Vessel.Situations.FLYING)]
        // Above it on an orbit dipping into it: SUB_ORBITAL.
        [InlineData(90000.0, 0.05, 720000.0, 84159286.0, 30000.0, true, 70000.0, Vessel.Situations.SUB_ORBITAL)]
        // Open orbit or apoapsis past the SOI: ESCAPING.
        [InlineData(500000.0, 1.2, double.NaN, 84159286.0, 100000.0, true, 70000.0, Vessel.Situations.ESCAPING)]
        [InlineData(500000.0, 0.9, 9e7, 84159286.0, 100000.0, true, 70000.0, Vessel.Situations.ESCAPING)]
        // Airless body (Mun: R 200 km): no FLYING; Pe below the surface is SUB_ORBITAL.
        [InlineData(10.0, 0.01, 210000.0, 2429559.0, 5000.0, false, 0.0, Vessel.Situations.ORBITING)]
        [InlineData(10000.0, 0.3, 300000.0, 2429559.0, -20000.0, false, 0.0, Vessel.Situations.SUB_ORBITAL)]
        // A non-finite altitude reads as outside the atmosphere.
        [InlineData(double.NaN, 0.0044, 682904.0, 84159286.0, 76920.0, true, 70000.0, Vessel.Situations.ORBITING)]
        public void ExpectedDroneSituation_IsStocksRuleWhereTheDroneIs(double altitude, double ecc, double apR,
            double soi, double peA, bool atmo, double depth, Vessel.Situations expected)
        {
            Assert.Equal(expected, TestCommandFarWatch.ExpectedDroneSituation(altitude, ecc, apR, soi, peA, atmo, depth));
        }

        // The FW-28 flight: the drone built beside the pad ship as FLYING, moved 842 km onto the
        // orbit; 43 ms later its situation still read FLYING, so the op waits, never builds on it.
        [Theory]
        [InlineData(Vessel.Situations.FLYING, Vessel.Situations.ORBITING, 0.043, 5.0, "KeepWaiting")]
        [InlineData(Vessel.Situations.ORBITING, Vessel.Situations.ORBITING, 0.08, 5.0, "Settled")]
        // Already settled on the first poll (FW-31's drone, built ORBITING in orbit).
        [InlineData(Vessel.Situations.ORBITING, Vessel.Situations.ORBITING, 0.0, 5.0, "Settled")]
        // A drone that never settles: the contract is still built, logged settled=False.
        [InlineData(Vessel.Situations.FLYING, Vessel.Situations.ORBITING, 5.0, 5.0, "TimedOut")]
        [InlineData(Vessel.Situations.FLYING, Vessel.Situations.ORBITING, double.NaN, 5.0, "TimedOut")]
        // Settled wins over an exhausted budget.
        [InlineData(Vessel.Situations.ORBITING, Vessel.Situations.ORBITING, 9.0, 5.0, "Settled")]
        public void OrbitContractSettle_WaitsForStocksSituationWhereTheDroneIs(Vessel.Situations sit,
            Vessel.Situations expected, double elapsed, double budget, string want)
        {
            Assert.Equal(want, TestCommandFarWatch.DecideOrbitContractSettle(sit, expected, elapsed, budget).ToString());
        }

        [Fact]
        public void OrbitContractSettle_BudgetIsShortAgainstTheVerbBudget()
        {
            Assert.True(TestCommandFarWatch.OrbitContractSettleBudgetSeconds > 0.0);
            Assert.True(TestCommandFarWatch.OrbitContractSettleBudgetSeconds < TestCommandFarWatch.BudgetSeconds);
        }

        // FW-27: loseship destroys the running watch's own ship and reads no other key.
        [Fact]
        public void Parse_LoseShip_ReadsNoOtherKey()
        {
            Assert.Null(TestCommandFarWatch.TryParseArgs("loseship", null, null, null, null, null, null, out TestCommandFarWatch.Args a));
            Assert.Equal("LoseShip", a.Op.ToString());
            Assert.Contains("loseship", TestCommandFarWatch.OpValues);
        }

        [Theory]
        [InlineData("1", null, null, null, null, null)]
        [InlineData(null, "t", null, null, null, null)]
        [InlineData(null, null, "follow", null, null, null)]
        [InlineData(null, null, null, "seam", null, null)]
        [InlineData(null, null, null, null, "r", null)]
        [InlineData(null, null, null, null, null, "5")]
        public void Parse_LoseShip_AnyOtherKey_Refused(string index, string tree, string mode, string via, string rec, string dt)
        {
            Assert.Equal(TestCommandFarWatch.LoseShipArgUnreadReason,
                TestCommandFarWatch.TryParseArgs("loseship", index, tree, mode, via, rec, dt, out TestCommandFarWatch.Args _));
        }

        // FW-35: cleanship removes the running watch's own ship through stock's Vessel.Clean
        // (the KSC debris cleanup's removal) and, like loseship, reads no other key.
        [Fact]
        public void Parse_CleanShip_ReadsNoOtherKey()
        {
            Assert.Null(TestCommandFarWatch.TryParseArgs("cleanship", null, null, null, null, null, null, out TestCommandFarWatch.Args a));
            Assert.Equal("CleanShip", a.Op.ToString());
            Assert.Contains("cleanship", TestCommandFarWatch.OpValues);
            Assert.Equal(TestCommandFarWatch.LoseShipArgUnreadReason,
                TestCommandFarWatch.TryParseArgs("cleanship", "1", null, null, null, null, null, out TestCommandFarWatch.Args _));
            Assert.Equal(TestCommandFarWatch.LoseShipArgUnreadReason,
                TestCommandFarWatch.TryParseArgs("cleanship", null, null, null, null, null, "5", out TestCommandFarWatch.Args _));
        }

        // FW-40: vkey runs the V key's body on the watched ghost and reads no other key.
        [Fact]
        public void Parse_VKey_ReadsNoOtherKey()
        {
            Assert.Null(TestCommandFarWatch.TryParseArgs("vkey", null, null, null, null, null, null, out TestCommandFarWatch.Args a));
            Assert.Equal("VKey", a.Op.ToString());
            Assert.Contains("vkey", TestCommandFarWatch.OpValues);
            Assert.Equal(TestCommandFarWatch.LoseShipArgUnreadReason,
                TestCommandFarWatch.TryParseArgs("vkey", "1", null, null, null, null, null, out TestCommandFarWatch.Args _));
        }

        // catches: the op calling Die (which fires onVesselWillDestroy) instead of stock's Clean,
        // which would prove the old destroy path, not the liveness check.
        [Fact]
        public void CleanShip_TheApplierUsesStocksClean()
        {
            string path = System.IO.Path.Combine(System.AppDomain.CurrentDomain.BaseDirectory,
                "..", "..", "..", "..", "..", "Source", "Parsek", "TestCommands", "ParsekTestCommandAddon.FarWatch.cs");
            string src = SourceScanText.StripCSharpComments(SourceScanText.ReadSourceText(path));
            int start = src.IndexOf("private void FarWatchCleanShip(FarWatchController fw)", System.StringComparison.Ordinal);
            Assert.True(start >= 0);
            int end = src.IndexOf("private void ", start + 10, System.StringComparison.Ordinal);
            string body = src.Substring(start, end - start);
            Assert.Contains("ship.Clean(", body);
            Assert.DoesNotContain(".Die()", body);
        }

        [Fact]
        public void ButtonPressDuringFarWatch_TheApplierReadsTheDecisionBeforeTheRunningRefusal()
        {
            string path = System.IO.Path.Combine(System.AppDomain.CurrentDomain.BaseDirectory,
                "..", "..", "..", "..", "..", "Source", "Parsek", "TestCommands", "ParsekTestCommandAddon.FarWatch.cs");
            string src = SourceScanText.StripCSharpComments(SourceScanText.ReadSourceText(path));
            int decide = src.IndexOf("TestCommandFarWatch.IsButtonPressDuringFarWatch(", System.StringComparison.Ordinal);
            int refuse = src.IndexOf("RejectFarWatch(TestCommandFarWatch.AlreadyRunningReason", System.StringComparison.Ordinal);
            Assert.True(decide >= 0 && refuse > decide);
            Assert.Contains("&& !pressDuringWatch)", src.Substring(decide, refuse - decide));
        }

        [Theory]
        [InlineData("cycle", "Cycle")]
        [InlineData("autosave", "Autosave")]
        public void Parse_CycleAndAutosave_NeedNoTarget(string op, string expected)
        {
            Assert.Null(TestCommandFarWatch.TryParseArgs(op, null, null, null, null, null, null, out TestCommandFarWatch.Args a));
            Assert.Equal(expected, a.Op.ToString());
        }

        [Theory]
        [InlineData("node", "400", null, 400.0)]
        [InlineData("alarm", "120.5", null, 120.5)]
        [InlineData("node", null, "dt-missing", 0.0)]
        [InlineData("node", "", "dt-missing", 0.0)]
        [InlineData("alarm", "0", "dt-invalid", 0.0)]
        [InlineData("alarm", "-5", "dt-invalid", 0.0)]
        [InlineData("node", "NaN", "dt-invalid", 0.0)]
        [InlineData("node", "abc", "dt-invalid", 0.0)]
        [InlineData("node", "21600", null, 21600.0)]
        [InlineData("node", "21600.1", "dt-invalid", 0.0)]
        public void Parse_NodeAndAlarm_ReadDt(string op, string dt, string reason, double expectedDt)
        {
            Assert.Equal(reason, TestCommandFarWatch.TryParseArgs(op, null, null, null, null, null, dt, out TestCommandFarWatch.Args a));
            if (reason == null)
                Assert.Equal(expectedDt, a.Dt);
        }

        [Fact]
        public void Parse_Dt_IsInvariant()
        {
            CultureInfo saved = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = new CultureInfo("de-DE");
                Assert.Null(TestCommandFarWatch.TryParseArgs("node", null, null, null, null, null, "400.5", out TestCommandFarWatch.Args a));
                Assert.Equal(400.5, a.Dt);
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = saved;
            }
        }

        [Fact]
        public void Parse_Rec_IsAThirdTarget()
        {
            Assert.Null(TestCommandFarWatch.TryParseArgs("start", null, null, null, null, "8da7", null, out TestCommandFarWatch.Args a));
            Assert.Equal("8da7", a.Rec);
            Assert.Equal(-1, a.Index);
            Assert.Null(a.Tree);
            Assert.Equal("target-ambiguous", TestCommandFarWatch.TryParseArgs("start", "1", null, null, null, "8da7", null, out _));
            Assert.Equal("target-ambiguous", TestCommandFarWatch.TryParseArgs("start", null, "t", null, null, "8da7", null, out _));
        }

        [Theory]
        [InlineData("recordings", "1", null, null, null, null)]
        [InlineData("timeline", null, null, null, "8da7", null)]
        [InlineData("missions", null, "t", null, null, null)]
        [InlineData("missions", "1", null, null, null, "via-missions-needs-tree")]
        [InlineData("recordings", "1", null, "hold", null, "via-button-needs-follow")]
        [InlineData("Missions", null, "t", null, null, "via-invalid")]
        public void Parse_ViaButton(string via, string index, string tree, string mode, string rec, string reason)
        {
            Assert.Equal(reason, TestCommandFarWatch.TryParseArgs("start", index, tree, mode, via, rec, null, out TestCommandFarWatch.Args a));
            if (reason == null)
            {
                Assert.Equal(via, a.ViaButton);
                Assert.False(a.ViaMap);
            }
        }

        [Fact]
        public void Parse_OldOverloadForwards()
        {
            Assert.Null(TestCommandFarWatch.TryParseArgs("start", "2", null, null, "map", out TestCommandFarWatch.Args a));
            Assert.True(a.ViaMap);
            Assert.Null(a.ViaButton);
            Assert.Null(a.Rec);
        }

        // FW-32 (design-far-watch.md 9.3): op=pausemenu reads one stock pause-menu button and
        // optionally presses it; it reads no other key, and no other op reads button or press.
        [Theory]
        [InlineData("save", null, false)]
        [InlineData("tracking", "false", false)]
        [InlineData("tracking", "true", true)]
        [InlineData("revert", "", false)]
        [InlineData("mainmenu", "true", true)]
        public void Parse_PauseMenu_ReadsButtonAndPress(string button, string press, bool expectedPress)
        {
            Assert.Null(TestCommandFarWatch.TryParseArgs("pausemenu", null, null, null, null, null, null,
                button, press, out TestCommandFarWatch.Args a));
            Assert.Equal(FarWatchOp.PauseMenu, a.Op);
            Assert.Equal(button, a.Button);
            Assert.Equal(expectedPress, a.Press);
        }

        [Theory]
        [InlineData(null, null, null, "button-missing")]
        [InlineData("", null, null, "button-missing")]
        [InlineData("Tracking", null, null, "button-invalid")]
        [InlineData("resume", null, null, "button-invalid")]
        [InlineData("tracking", "yes", null, "press-invalid")]
        [InlineData("tracking", "True", null, "press-invalid")]
        [InlineData("tracking", null, "1", "pausemenu-arg-unread")]
        public void Parse_PauseMenu_Refusals(string button, string press, string index, string reason)
        {
            Assert.Equal(reason, TestCommandFarWatch.TryParseArgs("pausemenu", index, null, null, null, null, null,
                button, press, out TestCommandFarWatch.Args _));
        }

        [Fact]
        public void Parse_PauseMenu_NoOtherKeyAndNoOtherOpReadsButton()
        {
            string[][] extras =
            {
                new[] { null, "t", null, null, null, null },
                new[] { null, null, "follow", null, null, null },
                new[] { null, null, null, "map", null, null },
                new[] { null, null, null, null, "r", null },
                new[] { null, null, null, null, null, "5" },
            };
            foreach (string[] e in extras)
                Assert.Equal(TestCommandFarWatch.PauseMenuArgUnreadReason, TestCommandFarWatch.TryParseArgs(
                    "pausemenu", e[0], e[1], e[2], e[3], e[4], e[5], "save", null, out TestCommandFarWatch.Args _));
            Assert.Equal(TestCommandFarWatch.PauseMenuArgUnreadReason, TestCommandFarWatch.TryParseArgs(
                "status", null, null, null, null, null, null, "save", null, out TestCommandFarWatch.Args _));
            Assert.Equal(TestCommandFarWatch.PauseMenuArgUnreadReason, TestCommandFarWatch.TryParseArgs(
                "start", "1", null, null, null, null, null, null, "true", out TestCommandFarWatch.Args _));
            Assert.Null(TestCommandFarWatch.TryParseArgs(
                "start", "1", null, null, null, null, null, null, null, out TestCommandFarWatch.Args _));
            Assert.Contains("pausemenu", TestCommandFarWatch.OpValues);
            Assert.Contains("button", TestCommandFarWatch.ArgKeys);
            Assert.Contains("press", TestCommandFarWatch.ArgKeys);
        }

        // The buttons map onto FarWatchPauseMenuButtons.LabelKeys in order; Save has two keys.
        [Fact]
        public void PauseMenuButtons_MapOntoTheLabelKeys()
        {
            Assert.Equal(7, TestCommandFarWatch.PauseMenuButtonValues.Length);
            Assert.Equal(8, FarWatchPauseMenuButtons.LabelKeys.Length);
            for (int b = 0; b < TestCommandFarWatch.PauseMenuButtonValues.Length; b++)
            {
                string name = TestCommandFarWatch.PauseMenuButtonValues[b];
                int matched = 0;
                for (int i = 0; i < FarWatchPauseMenuButtons.LabelKeys.Length; i++)
                {
                    if (TestCommandFarWatch.IsPauseMenuButtonLabelIndex(name, i))
                        matched++;
                }
                Assert.Equal(name == "save" ? 2 : 1, matched);
            }
            Assert.True(TestCommandFarWatch.IsPauseMenuButtonLabelIndex("save", 3));
            Assert.True(TestCommandFarWatch.IsPauseMenuButtonLabelIndex("tracking", 5));
            Assert.True(FarWatchPauseMenuButtons.IsSaveLabelIndex(2) && FarWatchPauseMenuButtons.IsSaveLabelIndex(3));
            Assert.False(TestCommandFarWatch.IsPauseMenuButtonLabelIndex("tracking", -1));
            Assert.False(TestCommandFarWatch.IsPauseMenuButtonLabelIndex("nope", 5));
        }

        [Theory]
        [InlineData("spacecenter", true, "SpaceCenter")]
        [InlineData("tracking", true, "TrackingStation")]
        [InlineData("mainmenu", true, "MainMenu")]
        [InlineData("revert", false, "Other")]
        [InlineData("load", false, "Other")]
        [InlineData("quit", false, "Other")]
        [InlineData("save", false, "Other")]
        public void PauseMenuDestination_OnlyTheSceneExits(string button, bool awaits, string expected)
        {
            Assert.Equal(awaits, TestCommandFarWatch.TryGetPauseMenuDestination(button, out TestCommandScene dest));
            Assert.Equal(expected, dest.ToString());
        }

        [Theory]
        [InlineData("Flight", 0, 1.0, "KeepWaiting")]
        [InlineData("Loading", 0, 5.0, "KeepWaiting")]
        [InlineData("TrackingStation", 14, 6.0, "KeepWaiting")]
        [InlineData("TrackingStation", 15, 6.0, "CompleteOk")]
        [InlineData("TrackingStation", 15, 500.0, "CompleteOk")]
        [InlineData("SpaceCenter", 99, 6.0, "KeepWaiting")]
        [InlineData("Flight", 0, 120.0, "CompleteEnded")]
        [InlineData("Flight", 0, double.NaN, "CompleteEnded")]
        public void PauseMenuPressCompletion_WaitsForTheSettledDestination(string scene, int frames,
            double elapsed, string expected)
        {
            Assert.Equal(expected, TestCommandFarWatch.DecidePauseMenuPressCompletion(
                TestCommandScene.TrackingStation, (TestCommandScene)System.Enum.Parse(typeof(TestCommandScene), scene),
                frames, elapsed, 120.0).ToString());
        }

        [Fact]
        public void PauseMenuPayload_IsInvariantKeyValue()
        {
            CultureInfo saved = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = new CultureInfo("de-DE");
                string text = TestCommandFarWatch.FormatPayload(TestCommandFarWatch.BuildPauseMenuPayload(
                    "save", 2, false, FarWatchState.Following, false));
                Assert.Equal("button=save labelIndex=2 interactable=False farWatch=Following pressed=False", text);
                Assert.Equal("button=tracking labelIndex=5 interactable=True farWatch=Idle pressed=True",
                    TestCommandFarWatch.FormatPayload(TestCommandFarWatch.BuildPauseMenuPayload(
                        "tracking", 5, true, FarWatchState.Idle, true)));
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = saved;
            }
        }

        [Fact]
        public void ArgTables_NameTheNewKeysAndOps()
        {
            Assert.Contains("rec", TestCommandFarWatch.ArgKeys);
            Assert.Contains("dt", TestCommandFarWatch.ArgKeys);
            foreach (string op in new[] { "cycle", "node", "alarm", "autosave" })
                Assert.Contains(op, TestCommandFarWatch.OpValues);
            foreach (string via in new[] { "recordings", "timeline", "missions" })
                Assert.Contains(via, TestCommandFarWatch.ViaValues);
            Assert.True(TestCommandFarWatch.AutosaveBudgetSeconds < TestCommandFarWatch.BudgetSeconds);
        }

        [Theory]
        [InlineData(true, false, null, null)]
        [InlineData(true, true, null, "button-entry-refused:already-watching")]
        [InlineData(false, true, "x", "button-entry-refused:already-watching")]
        [InlineData(false, false, null, "button-entry-refused:disabled")]
        [InlineData(false, false, "", "button-entry-refused:disabled")]
        [InlineData(false, false, "Ghost is on another body", "button-entry-refused:Ghost is on another body")]
        public void ButtonEntryRefusal_OnlyAnEnabledNonExitButtonPasses(bool enabled, bool watching, string reason, string expected)
        {
            Assert.Equal(expected, TestCommandFarWatch.ButtonEntryRefusal(enabled, watching, reason));
        }

        [Theory]
        [InlineData(true, 0.0, "CompleteOk")]
        [InlineData(true, 99.0, "CompleteOk")]
        [InlineData(false, 10.0, "KeepWaiting")]
        [InlineData(false, 60.0, "CompleteEnded")]
        public void DecideAutosaveCompletion(bool written, double elapsed, string expected)
        {
            Assert.Equal(expected, TestCommandFarWatch.DecideAutosaveCompletion(written, elapsed, 60.0).ToString());
        }

        [Fact]
        public void GhostDeviation_SampledOnlyWhenTheDroneFollowsARenderedGhost()
        {
            // The one sampled case.
            Assert.True(TestCommandFarWatchGate(FarWatchState.Following, true, true, false, true, true, 1f));
            Assert.True(TestCommandFarWatchGate(FarWatchState.Following, true, true, false, true, true, 50f));
            // Each skip.
            Assert.False(TestCommandFarWatchGate(FarWatchState.HandoverOut, true, true, false, true, true, 1f));
            Assert.False(TestCommandFarWatchGate(FarWatchState.HandoverBack, true, true, false, true, true, 1f));
            Assert.False(TestCommandFarWatchGate(FarWatchState.Following, false, true, false, true, true, 1f));
            Assert.False(TestCommandFarWatchGate(FarWatchState.Following, true, false, false, true, true, 1f));
            Assert.False(TestCommandFarWatchGate(FarWatchState.Following, true, true, true, true, true, 1f));
            Assert.False(TestCommandFarWatchGate(FarWatchState.Following, true, true, false, false, true, 1f));
            Assert.False(TestCommandFarWatchGate(FarWatchState.Following, true, true, false, true, false, 1f));
            // Owner ruling 2026-11-29 12:06Z: the watched ghost stays drawn above the ghost-hide
            // rate, so a drawn ghost is sampled at any warp.
            Assert.True(TestCommandFarWatchGate(FarWatchState.Following, true, true, false, true, true, 100f));
            Assert.True(TestCommandFarWatchGate(FarWatchState.Following, true, true, false, true, true, 100000f));
        }

        [Fact]
        public void DeviationSample_SkippedWhileTheFollowHoldsPastTheRecordingEnd()
        {
            // The drone coasts the ghost's last orbit past the end while the near watch's end
            // hold keeps the ghost at its endpoint: the distance measures the hold, not the follow.
            Assert.True(FarWatchTransitions.ShouldSampleGhostDeviation(FarWatchState.Following, true, true, false,
                true, true, followHeldPastEnd: false));
            Assert.False(FarWatchTransitions.ShouldSampleGhostDeviation(FarWatchState.Following, true, true, false,
                true, true, followHeldPastEnd: true));
        }

        private static bool TestCommandFarWatchGate(FarWatchState state, bool follow, bool written, bool pending,
            bool watchingFollowed, bool rendered, float rate)
        {
            return FarWatchTransitions.ShouldSampleGhostDeviation(state, follow, written, pending, watchingFollowed,
                rendered, false);
        }

        [Fact]
        public void Formatters_AreInvariant()
        {
            CultureInfo saved = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = new CultureInfo("de-DE");
                Assert.Equal("ticks=3 writes=2 skips=1 floorClamps=0 maxDevM=1.5 holdRenewals=3 "
                    + "ghostDevM=12.3 ghostDevSamples=4 ghostDevSkips=5",
                    FarWatchTransitions.FormatTickSummary(3, 2, 1, 0, 1.5, 3, 12.34, 4, 5));
                Assert.Equal("ticks=3 writes=2 skips=1 floorClamps=0 maxDevM=1.5 holdRenewals=3 "
                    + "ghostDevM=n/a ghostDevSamples=0 ghostDevSkips=7",
                    FarWatchTransitions.FormatTickSummary(3, 2, 1, 0, 1.5, 3, 0.0, 0, 7));
                Assert.Equal("ghost deviation over the watch samples=9 skips=2 maxGhostDevM=1000000.0 ghostRec=abc",
                    FarWatchTransitions.FormatGhostDeviationLine(1000000.0, 9, 2, "abc"));
                Assert.Equal("ghost deviation over the watch samples=0 skips=2 maxGhostDevM=n/a ghostRec=(none)",
                    FarWatchTransitions.FormatGhostDeviationLine(5.0, 0, 2, null));
                Assert.Equal("ship recording at the hand-over out recId=abc tracked=background shipPid=77",
                    FarWatchTransitions.FormatShipRecordingLine("hand-over out", "abc", "background", 77u));
                Assert.Equal("ship recording at the hand-back recId=none tracked=none shipPid=77",
                    FarWatchTransitions.FormatShipRecordingLine("hand-back", null, null, 77u));
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = saved;
            }
        }

        [Fact]
        public void GhostDeviation_A1000KmClockErrorReadsAsSixDigitsOrMore()
        {
            // The lanes forbid maxGhostDevM=[0-9]{5,} (10 km and over): a 1,000 km error must red.
            string line = FarWatchTransitions.FormatGhostDeviationLine(1.0e6, 3, 0, "r");
            Assert.Matches(@"maxGhostDevM=[0-9]{5,}", line);
            string ok = FarWatchTransitions.FormatGhostDeviationLine(2500.0, 3, 0, "r");
            Assert.DoesNotMatch(@"maxGhostDevM=[0-9]{5,}", ok);
        }
    }
}
