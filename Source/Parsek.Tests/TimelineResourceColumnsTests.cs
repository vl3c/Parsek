using System;
using System.Collections.Generic;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The Timeline's Funds / Science columns (owner request 2026-12-12): the short number
    /// format, the blank-while-repeating rule, the game-mode gate and the window width.
    /// </summary>
    [Collection("Sequential")]
    public class TimelineResourceColumnsTests : IDisposable
    {
        public TimelineResourceColumnsTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.SuppressLogging = true;
        }

        public void Dispose()
        {
            ParsekLog.ResetTestOverrides();
        }

        // catches: a cell wider than the column, a rounded-UP number (the cell must never
        // show more than can be spent), or culture-dependent decimals.
        [Theory]
        [InlineData(0.0, "0")]
        [InlineData(0.9, "0")]
        [InlineData(950.7, "950")]
        [InlineData(9999.99, "9999")]
        [InlineData(10000.0, "10k")]
        [InlineData(12599.0, "12.5k")]
        [InlineData(99999.0, "99.9k")]
        [InlineData(100000.0, "100k")]
        [InlineData(250999.0, "250k")]
        [InlineData(1000000.0, "1m")]
        [InlineData(1529999.0, "1.52m")]
        [InlineData(1520000.0, "1.52m")]
        [InlineData(1500000.0, "1.5m")]
        [InlineData(15290000.0, "15.2m")]
        [InlineData(152900000.0, "152m")]
        [InlineData(1529000000.0, "1.52b")]
        [InlineData(-500.0, "0")]
        public void FormatCompact_ThreeSignificantDigits_RoundedDown(double value, string expected)
        {
            var saved = System.Threading.Thread.CurrentThread.CurrentCulture;
            try
            {
                System.Threading.Thread.CurrentThread.CurrentCulture =
                    new System.Globalization.CultureInfo("de-DE");
                Assert.Equal(expected, TimelineResourceColumns.FormatCompact(value));
            }
            finally
            {
                System.Threading.Thread.CurrentThread.CurrentCulture = saved;
            }
        }

        [Fact]
        public void FormatCompact_NaN_IsBlank()
        {
            Assert.Equal("", TimelineResourceColumns.FormatCompact(double.NaN));
        }

        // catches: a cell text longer than the measured widest one ("99.9k"), which would
        // clip in the fixed-width column.
        [Fact]
        public void FormatCompact_NeverLongerThanTheWidestCellBelowABillion()
        {
            int widest = TimelineResourceColumns.WidestCellText.Length;
            for (double v = 0; v < 1e9; v = v * 1.37 + 1)
                Assert.True(TimelineResourceColumns.FormatCompact(v).Length <= widest,
                    "too wide at " + v.ToString("R", System.Globalization.CultureInfo.InvariantCulture));
        }

        // catches: a repeat printed (the owner asked for blanks), a change left blank, or the
        // first row in view / after the divider left blank inside a run.
        [Fact]
        public void ShouldPrint_BlanksOnlyARepeatThatIsNotForced()
        {
            Assert.True(TimelineResourceColumns.ShouldPrint("12k", null, false));
            Assert.False(TimelineResourceColumns.ShouldPrint("12k", "12k", false));
            Assert.True(TimelineResourceColumns.ShouldPrint("12k", "12k", true));
            Assert.True(TimelineResourceColumns.ShouldPrint("12.5k", "12k", false));
            Assert.False(TimelineResourceColumns.ShouldPrint("", null, true));
        }

        [Fact]
        public void Columns_FollowTheGameMode()
        {
            Assert.True(TimelineResourceColumns.ShowsFunds(Game.Modes.CAREER));
            Assert.True(TimelineResourceColumns.ShowsScience(Game.Modes.CAREER));
            Assert.False(TimelineResourceColumns.ShowsFunds(Game.Modes.SCIENCE_SANDBOX));
            Assert.True(TimelineResourceColumns.ShowsScience(Game.Modes.SCIENCE_SANDBOX));
            Assert.False(TimelineResourceColumns.ShowsFunds(Game.Modes.SANDBOX));
            Assert.False(TimelineResourceColumns.ShowsScience(Game.Modes.SANDBOX));
            Assert.False(TimelineResourceColumns.ShowsFunds(null));
            Assert.False(TimelineResourceColumns.ShowsScience(null));
        }

        [Fact]
        public void FirstRowInView_IsTheFirstRowWhoseBottomIsBelowTheScroll()
        {
            var tops = new List<float> { 0, 20, 40, 60 };
            var heights = new List<float> { 20, 20, 20, 20 };
            Assert.Equal(0, TimelineResourceColumns.FirstRowInView(tops, heights, 0));
            Assert.Equal(1, TimelineResourceColumns.FirstRowInView(tops, heights, 20));
            Assert.Equal(2, TimelineResourceColumns.FirstRowInView(tops, heights, 45));
            Assert.Equal(0, TimelineResourceColumns.FirstRowInView(new List<float>(), new List<float>(), 45));
            Assert.Equal(0, TimelineResourceColumns.FirstRowInView(null, null, 45));
        }

        // catches: a header hover cut off in the Timeline's one-line help strip.
        [Fact]
        public void HeaderTooltips_FitTheTimelineStrip()
        {
            int budget = TooltipEchoBudgetTests.BudgetChars(TimelineWindowUI.DefaultWindowWidth, TooltipEchoBox.SingleLine);
            Assert.True(TimelineResourceColumns.FundsHeaderTooltip.Length <= budget);
            Assert.True(TimelineResourceColumns.ScienceHeaderTooltip.Length <= budget);
        }

        // catches: the window widened less than the two columns take, so the event text
        // loses room it had before the columns.
        [Fact]
        public void Window_WidenedByAtLeastTheTwoColumns()
        {
            float columns = 2f * (TimelineWindowUI.ResourceColumnFallbackWidth + TimelineWindowUI.ResourceColumnGap);
            Assert.True(TimelineWindowUI.DefaultWindowWidth >= 820f + columns);
            Assert.True(TimelineWindowUI.MinWindowWidth >= 610f + columns);
        }

        [Fact]
        public void ResolveResourceColumnWidth_FitsTheWiderOfCellAndHeader()
        {
            Assert.Equal(47f, TimelineWindowUI.ResolveResourceColumnWidth(40.2f, 44.5f));
            Assert.Equal(TimelineWindowUI.ResourceColumnFallbackWidth,
                TimelineWindowUI.ResolveResourceColumnWidth(float.NaN, float.NaN));
        }

        // catches: cells computed against the wrong entries, or a missing curve showing zeros
        // instead of blanks.
        [Fact]
        public void ComputeResourceCells_ReadsTheCurveAtEachEntryTime()
        {
            var curve = SpendableCurve.Build(
                new[] { new SpendableCurve.DeltaRow { UT = 200, Delta = 20000 } },
                new[]
                {
                    new SpendableCurve.BalancePoint { UT = 0, Balance = 5000 },
                    new SpendableCurve.BalancePoint { UT = 200, Balance = 25000 },
                },
                double.PositiveInfinity, 25000);
            var entries = new List<TimelineEntry>
            {
                new TimelineEntry { UT = 100 },
                null,
                new TimelineEntry { UT = 300 },
            };

            string[] cells = TimelineWindowUI.ComputeResourceCells(entries, curve, double.NaN, double.NaN);

            Assert.Equal(new[] { "5000", "", "25k" }, cells);
            Assert.Null(TimelineWindowUI.ComputeResourceCells(entries, null, double.NaN, double.NaN));
            Assert.Equal("", TimelineWindowUI.CellText(null, 0));
            Assert.Equal("", TimelineWindowUI.CellText(cells, 7));
        }

        // catches: the refresh line misreporting whether the column at the clock agrees
        // with the stock widget's available (the TL-3 lane pins fundsMatch=True on it).
        [Fact]
        public void DescribeNowAgreement_ReportsTheColumnAndTheAvailable()
        {
            var curve = SpendableCurve.Build(
                new[] { new SpendableCurve.DeltaRow { UT = 200, Delta = -1000 } },
                new[] { new SpendableCurve.BalancePoint { UT = 0, Balance = 5000 } },
                100, 5000);
            Assert.Equal("fundsNow=4000.0 fundsAvailable=4000.2 fundsMatch=True",
                TimelineWindowUI.DescribeNowAgreement("funds", curve, 4000.2, 100));
            Assert.Equal("fundsNow=4000.0 fundsAvailable=5000.0 fundsMatch=False",
                TimelineWindowUI.DescribeNowAgreement("funds", curve, 5000, 100));
            Assert.Equal("scienceNow=n/a", TimelineWindowUI.DescribeNowAgreement("science", null, 3, 100));
        }

        // catches: the Science column losing the extra character the owner asked for
        // (2026-12-12), or sitting narrower than a 4-character value.
        [Fact]
        public void ResolveScienceColumnWidth_AddsOneCharacterAndFitsFourCharacters()
        {
            // Widest cell 21 ("106"), header 18, one digit 7, "9999" 28: 21 + 7 = 28 -> 30.
            Assert.Equal(30f, TimelineWindowUI.ResolveScienceColumnWidth(21f, 18f, 7f, 28f));
            // Only small values ("5"): the header plus a digit is under four digits, so the
            // four-character floor wins.
            Assert.Equal(30f, TimelineWindowUI.ResolveScienceColumnWidth(7f, 18f, 7f, 28f));
            // A 5-character cell ("12.5k", 33) still gets its extra digit.
            Assert.Equal(42f, TimelineWindowUI.ResolveScienceColumnWidth(33f, 18f, 7f, 28f));
            Assert.True(TimelineWindowUI.ResolveScienceColumnWidth(21f, 18f, 7f, 28f)
                > TimelineWindowUI.ResolveResourceColumnWidth(21f, 18f));
            Assert.Equal(TimelineWindowUI.ResourceColumnFallbackWidth,
                TimelineWindowUI.ResolveScienceColumnWidth(float.NaN, float.NaN, 7f, 28f));
            Assert.Equal(23f, TimelineWindowUI.ResolveScienceColumnWidth(21f, 18f, float.NaN, float.NaN));
        }

        [Fact]
        public void DescribeScienceColumnFit_ReportsTheFit()
        {
            Assert.Equal("scienceColumnWidth=30 fourCharWidth=28 fourCharFits=True",
                TimelineWindowUI.DescribeScienceColumnFit(30f, 28f));
            Assert.Equal("scienceColumnWidth=23 fourCharWidth=28 fourCharFits=False",
                TimelineWindowUI.DescribeScienceColumnFit(23f, 28f));
            Assert.EndsWith("fourCharFits=False", TimelineWindowUI.DescribeScienceColumnFit(30f, 0f));
        }

        // catches (todo TIMELINE-SPENDABLE-LEAD-WINDOW): a row inside a Rewind to Launch's
        // held window reading the curve at its own UT, so it leaves out a held earning the
        // stock hover (Total less Reserved) already counts.
        [Fact]
        public void ResolveCellReadUT_ReadsHeldWindowRowsAtTheHeldThroughUT()
        {
            Assert.Equal(150.0, TimelineWindowUI.ResolveCellReadUT(120, 100, 150));
            Assert.Equal(150.0, TimelineWindowUI.ResolveCellReadUT(150, 100, 150));
            // Past rows keep their own UT: their value is what the player had then.
            Assert.Equal(90.0, TimelineWindowUI.ResolveCellReadUT(90, 100, 150));
            Assert.Equal(100.0, TimelineWindowUI.ResolveCellReadUT(100, 100, 150));
            // Rows past the window, no window, unknown clock.
            Assert.Equal(300.0, TimelineWindowUI.ResolveCellReadUT(300, 100, 150));
            Assert.Equal(120.0, TimelineWindowUI.ResolveCellReadUT(120, 100, double.NaN));
            Assert.Equal(120.0, TimelineWindowUI.ResolveCellReadUT(120, double.NaN, 150));
            // A window already behind the clock changes nothing.
            Assert.Equal(220.0, TimelineWindowUI.ResolveCellReadUT(220, 200, 150));
        }

        // The todo's shape: seed 10000 at 0, held earnings +5000 at 120 and +1000 at 140, the
        // walk cutoff raised to 150 by the held window, clock 100; the hover's available is
        // 16000.
        private static SpendableCurve LeadWindowCurve()
        {
            return SpendableCurve.Build(
                new[]
                {
                    new SpendableCurve.DeltaRow { UT = 120, Delta = 5000 },
                    new SpendableCurve.DeltaRow { UT = 140, Delta = 1000 },
                },
                new[]
                {
                    new SpendableCurve.BalancePoint { UT = 0, Balance = 10000 },
                    new SpendableCurve.BalancePoint { UT = 120, Balance = 15000 },
                    new SpendableCurve.BalancePoint { UT = 140, Balance = 16000 },
                },
                150, 16000);
        }

        [Fact]
        public void ComputeResourceCells_HeldWindowRowsShowWhatTheHoverCounts()
        {
            SpendableCurve curve = LeadWindowCurve();
            var entries = new List<TimelineEntry>
            {
                new TimelineEntry { UT = 50 },   // past: what the player had then
                new TimelineEntry { UT = 120 },  // held earning, ahead of the clock
                new TimelineEntry { UT = 140 },  // held earning, ahead of the clock
                new TimelineEntry { UT = 300 },  // past the window
            };

            string[] before = TimelineWindowUI.ComputeResourceCells(entries, curve, double.NaN, double.NaN);
            string[] after = TimelineWindowUI.ComputeResourceCells(entries, curve, 100, 150);

            // Without the window the first held row misses the second held earning.
            Assert.Equal(new[] { "10k", "15k", "16k", "16k" }, before);
            // In the window every held row reads what the hover counts.
            Assert.Equal(new[] { "10k", "16k", "16k", "16k" }, after);
        }

        [Fact]
        public void DescribeNowAgreement_AtTheLedgerNowMatchesInTheHeldWindow()
        {
            SpendableCurve curve = LeadWindowCurve();
            double available = 16000; // the projection at the raised cutoff
            Assert.EndsWith("fundsMatch=False",
                TimelineWindowUI.DescribeNowAgreement("funds", curve, available, 100));
            double ledgerNow = LedgerHeldWindow.ApplyHeldFloor(100, 150);
            Assert.Equal("fundsNow=16000.0 fundsAvailable=16000.0 fundsMatch=True",
                TimelineWindowUI.DescribeNowAgreement("funds", curve, available, ledgerNow));
        }

        [Theory]
        [InlineData("Y4, D20, 01:01", "Y4 D20 01:01")]
        [InlineData("Y12, D426, 05:59", "Y12 D426 05:59")]
        [InlineData("Y1, D01", "Y1 D01")]
        [InlineData("", "")]
        [InlineData(null, "")]
        public void DropDateCommas_LeavesSpacesOnly(string stock, string expected)
        {
            Assert.Equal(expected, TimelineWindowUI.DropDateCommas(stock));
        }

        [Fact]
        public void FirstFutureDrawRow_IsTheCountdownRow()
        {
            var entries = new List<TimelineEntry>
            {
                new TimelineEntry { UT = 10 },
                new TimelineEntry { UT = 50 },
                new TimelineEntry { UT = 120 },
                new TimelineEntry { UT = 200 },
            };
            // Row 1 (entry 1) folded away by a filter; entry 2 is the first drawn future row.
            var drawn = new List<int> { 0, 2, 3 };
            Assert.Equal(1, TimelineWindowUI.FirstFutureDrawRow(entries, drawn, 100));
            // An entry exactly at now is not future (it keeps its date).
            Assert.Equal(2, TimelineWindowUI.FirstFutureDrawRow(entries, drawn, 120));
            Assert.Equal(-1, TimelineWindowUI.FirstFutureDrawRow(entries, drawn, 500));
            Assert.Equal(-1, TimelineWindowUI.FirstFutureDrawRow(null, drawn, 0));
        }

        [Fact]
        public void Headers_AreShort()
        {
            Assert.Equal("Funds", TimelineResourceColumns.FundsHeader);
            Assert.Equal("Sci", TimelineResourceColumns.ScienceHeader);
        }
    }
}
