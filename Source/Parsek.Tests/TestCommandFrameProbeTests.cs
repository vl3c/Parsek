using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using Parsek.TestCommands;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The pure half of the <c>FrameProbe</c> seam verb (<see cref="TestCommandFrameProbe"/>,
    /// <see cref="FrameProbeSamples"/>): the arg parse, the poll, the percentiles, the n/a
    /// rule, the log line and the OK payload; plus <see cref="FrameCostProbe"/>'s accumulator.
    /// </summary>
    [Collection("Sequential")]
    public class TestCommandFrameProbeTests : System.IDisposable
    {
        public TestCommandFrameProbeTests()
        {
            FrameCostProbe.Disarm();
        }

        public void Dispose()
        {
            FrameCostProbe.Disarm();
        }

        // ----- arg parse -----

        [Fact]
        public void TryParseArgs_LabelOnly_DefaultsTo600Frames()
        {
            Assert.True(TestCommandFrameProbe.TryParseArgs("all-on", null,
                out string label, out int frames, out string reason));
            Assert.Equal("all-on", label);
            Assert.Equal(600, frames);
            Assert.Equal(TestCommandFrameProbe.DefaultFrames, frames);
            Assert.Null(reason);
        }

        [Theory]
        [InlineData("30", 30)]
        [InlineData("600", 600)]
        [InlineData("3000", 3000)]
        public void TryParseArgs_FramesInRange(string raw, int expected)
        {
            Assert.True(TestCommandFrameProbe.TryParseArgs("x", raw, out _, out int frames, out _));
            Assert.Equal(expected, frames);
        }

        [Theory]
        [InlineData("29")]
        [InlineData("3001")]
        [InlineData("0")]
        [InlineData("-600")]
        [InlineData("+600")]
        [InlineData(" 600")]
        [InlineData("600.0")]
        [InlineData("6e2")]
        [InlineData("1,000")]
        [InlineData("")]
        [InlineData("abc")]
        public void TryParseArgs_BadFrames_RejectsFramesInvalid(string raw)
        {
            Assert.False(TestCommandFrameProbe.TryParseArgs("x", raw, out string label, out _, out string reason));
            Assert.Null(label);
            Assert.Equal("frameprobe-frames-invalid", reason);
            Assert.Equal(TestCommandFrameProbe.FramesArgInvalidReason, reason);
        }

        [Fact]
        public void TryParseArgs_MissingLabel_RejectsLabelArgMissing()
        {
            Assert.False(TestCommandFrameProbe.TryParseArgs(null, "600", out _, out _, out string reason));
            Assert.Equal("label-arg-missing", reason);
        }

        [Theory]
        [InlineData("has space")]
        [InlineData("-leading")]
        [InlineData("")]
        [InlineData("trailing.")]
        public void TryParseArgs_BadLabel_RejectsLabelArgInvalid(string raw)
        {
            Assert.False(TestCommandFrameProbe.TryParseArgs(raw, null, out _, out _, out string reason));
            Assert.Equal("label-arg-invalid", reason);
        }

        [Fact]
        public void Reasons_AreTheParseTokensInOrder()
        {
            Assert.Equal(new[] { TestCommandFrameProbe.LabelArgMissingReason,
                TestCommandFrameProbe.LabelArgInvalidReason,
                TestCommandFrameProbe.FramesArgInvalidReason }, TestCommandFrameProbe.Reasons);
            Assert.Equal(new[] { TestCommandFrameProbe.TimeoutReason }, TestCommandFrameProbe.ErrorReasons);
        }

        [Fact]
        public void Budget_IsTheVerbsOwnRow()
        {
            Assert.Equal(300.0, TestCommandFrameProbe.BudgetSeconds);
            Assert.Equal(TestCommandFrameProbe.BudgetSeconds,
                DeferralBudget.BudgetSeconds(TestCommandFrameProbe.Verb));
        }

        // ----- poll -----

        [Fact]
        public void DecidePoll_FullWindowWinsOverTheBudget()
        {
            Assert.Equal(FrameProbePollOutcome.NotYet, TestCommandFrameProbe.DecidePoll(0, 600, false));
            Assert.Equal(FrameProbePollOutcome.NotYet, TestCommandFrameProbe.DecidePoll(599, 600, false));
            Assert.Equal(FrameProbePollOutcome.Report, TestCommandFrameProbe.DecidePoll(600, 600, false));
            // A full window on the frame the budget expired is still OK.
            Assert.Equal(FrameProbePollOutcome.Report, TestCommandFrameProbe.DecidePoll(600, 600, true));
            Assert.Equal(FrameProbePollOutcome.TimedOut, TestCommandFrameProbe.DecidePoll(10, 600, true));
        }

        // ----- percentiles -----

        [Fact]
        public void Percentile_NearestRank_OnKnownArrays()
        {
            var oneToTen = new double[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10 };
            Assert.Equal(5.0, TestCommandFrameProbe.Percentile(oneToTen, 50.0));
            Assert.Equal(10.0, TestCommandFrameProbe.Percentile(oneToTen, 95.0));

            var oneToHundred = new double[100];
            for (int i = 0; i < 100; i++) oneToHundred[i] = i + 1;
            Assert.Equal(50.0, TestCommandFrameProbe.Percentile(oneToHundred, 50.0));
            Assert.Equal(95.0, TestCommandFrameProbe.Percentile(oneToHundred, 95.0));

            var single = new double[] { 16.6 };
            Assert.Equal(16.6, TestCommandFrameProbe.Percentile(single, 50.0));
            Assert.Equal(16.6, TestCommandFrameProbe.Percentile(single, 95.0));

            Assert.True(double.IsNaN(TestCommandFrameProbe.Percentile(new double[0], 50.0)));
            Assert.True(double.IsNaN(TestCommandFrameProbe.Percentile(null, 50.0)));
        }

        [Fact]
        public void Summarize_FrameStatsCountsAndSections()
        {
            var samples = new FrameProbeSamples(4);
            // frame ms 10, 40, 20, 30; presence every frame, director on two, placement never.
            samples.Add(10.0, 243, 12, new[] { 1.0, 2.0, 0.0 }, new[] { 1, 1, 0 });
            samples.Add(40.0, 240, 15, new[] { 3.0, 0.0, 0.0 }, new[] { 1, 0, 0 });
            samples.Add(20.0, 241, 11, new[] { 2.0, 4.0, 0.0 }, new[] { 1, 2, 0 });
            samples.Add(30.0, 242, 10, new[] { 2.0, 0.0, 0.0 }, new[] { 1, 0, 0 });
            // Full: a fifth sample is ignored.
            samples.Add(999.0, 999, 999, new[] { 99.0, 99.0, 99.0 }, new[] { 1, 1, 1 });
            Assert.Equal(4, samples.Count);

            FrameProbeSummary s = samples.Summarize();
            Assert.Equal(4, s.Frames);
            Assert.Equal(25.0, s.FrameMsAvg, 9);
            Assert.Equal(20.0, s.FrameMsP50, 9);
            Assert.Equal(40.0, s.FrameMsP95, 9);
            Assert.Equal(40.0, s.FrameMsMax, 9);
            Assert.Equal(243L, s.GhostMapVesselsMax);
            Assert.Equal(15L, s.GhostStatesMax);
            Assert.Equal(2.0, s.PresenceMsAvg.Value, 9);
            Assert.Equal(3.0, s.PresenceMsMax.Value, 9);
            // Averaged over the frames that entered it.
            Assert.Equal(3.0, s.DirectorMsAvg.Value, 9);
            Assert.Equal(4.0, s.DirectorMsMax.Value, 9);
            Assert.Null(s.PlacementMsAvg);
            Assert.Null(s.PlacementMsMax);
        }

        [Fact]
        public void Summarize_UnavailableGhostStatesStayMinusOne()
        {
            var samples = new FrameProbeSamples(2);
            samples.Add(16.0, 5, -1, null, null);
            samples.Add(17.0, 6, -1, null, null);
            FrameProbeSummary s = samples.Summarize();
            Assert.Equal(-1L, s.GhostStatesMax);
            Assert.Null(s.PresenceMsAvg);
            Assert.Null(s.DirectorMsAvg);
            Assert.Null(s.PlacementMsAvg);
        }

        // ----- line and payload -----

        [Fact]
        public void FormatLine_SectionNeverEntered_PrintsNa_InvariantUnderAnyCulture()
        {
            CultureInfo saved = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = new CultureInfo("de-DE");
                var samples = new FrameProbeSamples(2);
                samples.Add(16.5, 243, 12, new[] { 0.25, 1.5, 0.0 }, new[] { 1, 1, 0 });
                samples.Add(33.25, 243, 12, new[] { 0.75, 2.5, 0.0 }, new[] { 1, 1, 0 });
                List<KeyValuePair<string, string>> fields = TestCommandFrameProbe.BuildFields(
                    "all-on", 600, "FLIGHT", true, samples.Summarize(), 3);
                string line = TestCommandFrameProbe.FormatLine(fields);
                Assert.Equal("frameprobe label=all-on frames=600 scene=FLIGHT mapView=True "
                    + "frameMsAvg=24.875 frameMsP50=16.500 frameMsP95=33.250 frameMsMax=33.250 "
                    + "ghostMapVesselsMax=243 ghostStatesMax=12 presenceMsAvg=0.500 presenceMsMax=0.750 "
                    + "directorMsAvg=2.000 directorMsMax=2.500 placementMsAvg=n/a placementMsMax=n/a gcGen0=3",
                    line);
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = saved;
            }
        }

        [Fact]
        public void BuildFields_NoSummary_EveryTimingIsNa()
        {
            string line = TestCommandFrameProbe.FormatLine(
                TestCommandFrameProbe.BuildFields("x", 30, null, false, null, 0));
            Assert.Equal("frameprobe label=x frames=30 scene=? mapView=False frameMsAvg=n/a frameMsP50=n/a "
                + "frameMsP95=n/a frameMsMax=n/a ghostMapVesselsMax=-1 ghostStatesMax=-1 presenceMsAvg=n/a "
                + "presenceMsMax=n/a directorMsAvg=n/a directorMsMax=n/a placementMsAvg=n/a "
                + "placementMsMax=n/a gcGen0=0", line);
        }

        [Fact]
        public void BuildFields_PayloadKeysAreTheLineKeysInOrder()
        {
            List<KeyValuePair<string, string>> fields = TestCommandFrameProbe.BuildFields(
                "a", 30, "TRACKSTATION", true, new FrameProbeSamples(1).Summarize(), 0);
            Assert.Equal(TestCommandFrameProbe.LineKeys.Length, fields.Count);
            for (int i = 0; i < fields.Count; i++)
                Assert.Equal(TestCommandFrameProbe.LineKeys[i], fields[i].Key);
        }

        [Theory]
        [InlineData(null, "n/a")]
        [InlineData(double.NaN, "n/a")]
        [InlineData(double.PositiveInfinity, "n/a")]
        [InlineData(0.0, "0.000")]
        [InlineData(1.23456, "1.235")]
        public void FormatMs(double? ms, string expected)
        {
            Assert.Equal(expected, TestCommandFrameProbe.FormatMs(ms));
        }

        // ----- the timer -----

        [Fact]
        public void FrameCostProbe_Unarmed_BeginIsZeroAndEndIsANoOp()
        {
            Assert.False(FrameCostProbe.Armed);
            long t0 = FrameCostProbe.Begin();
            Assert.Equal(0L, t0);
            FrameCostProbe.End(FrameCostSection.Presence, t0);
            var ms = new double[FrameCostProbe.SectionCount];
            var calls = new int[FrameCostProbe.SectionCount];
            FrameCostProbe.TakeFrame(ms, calls);
            Assert.Equal(new[] { 0, 0, 0 }, calls);
        }

        [Fact]
        public void FrameCostProbe_Armed_AccumulatesPerSectionAndTakeFrameResets()
        {
            FrameCostProbe.Arm();
            Assert.True(FrameCostProbe.Armed);
            long a = FrameCostProbe.Begin();
            Assert.NotEqual(0L, a);
            FrameCostProbe.End(FrameCostSection.Director, a);
            long b = FrameCostProbe.Begin();
            FrameCostProbe.End(FrameCostSection.Director, b);
            long c = FrameCostProbe.Begin();
            FrameCostProbe.End(FrameCostSection.Placement, c);

            var ms = new double[FrameCostProbe.SectionCount];
            var calls = new int[FrameCostProbe.SectionCount];
            FrameCostProbe.TakeFrame(ms, calls);
            Assert.Equal(new[] { 0, 2, 1 }, calls);
            Assert.True(ms[(int)FrameCostSection.Director] >= 0.0);
            Assert.Equal(0.0, ms[(int)FrameCostSection.Presence]);

            FrameCostProbe.TakeFrame(ms, calls);
            Assert.Equal(new[] { 0, 0, 0 }, calls);

            FrameCostProbe.Disarm();
            Assert.False(FrameCostProbe.Armed);
            Assert.Equal(0L, FrameCostProbe.Begin());
        }
    }
}
