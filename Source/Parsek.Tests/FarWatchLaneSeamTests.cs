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

        [Fact]
        public void ButtonPressDuringFarWatch_TheApplierReadsTheDecisionBeforeTheRunningRefusal()
        {
            string path = System.IO.Path.Combine(System.AppDomain.CurrentDomain.BaseDirectory,
                "..", "..", "..", "..", "..", "Source", "Parsek", "TestCommands", "ParsekTestCommandAddon.FarWatch.cs");
            string src = System.IO.File.ReadAllText(path);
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
