using System.Collections.Generic;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The clock cursor the Space Center and the Tracking Station share to apply committed
    /// ledger actions their clock reaches with no scene change (TRACKING-STATION-LEDGER-CUTOFF-ALIGN).
    /// Pure over its two seams: the next-action lookup and the recalculation.
    /// </summary>
    public class CareerLedgerClockCursorTests
    {
        private readonly List<KeyValuePair<double, string>> recalcs =
            new List<KeyValuePair<double, string>>();

        private CareerLedgerClockCursor Make(string prefix, double nextActionUT)
        {
            return new CareerLedgerClockCursor(
                prefix,
                nextActionUTAfter: _ => nextActionUT,
                recalculate: (ut, reason) => recalcs.Add(new KeyValuePair<double, string>(ut, reason)));
        }

        [Fact]
        public void FirstValidFrame_SeedsWithoutRecalculating()
        {
            var cursor = Make("ts", nextActionUT: 50.0);
            Assert.False(cursor.Advance(100.0));
            Assert.Empty(recalcs);
            Assert.Equal(100.0, cursor.LastCutoffUT);
        }

        [Fact]
        public void InvalidClock_DoesNothing()
        {
            var cursor = Make("ts", nextActionUT: 50.0);
            Assert.False(cursor.Advance(double.NaN));
            Assert.False(cursor.Advance(double.PositiveInfinity));
            Assert.Empty(recalcs);
            Assert.True(double.IsNaN(cursor.LastCutoffUT));
        }

        [Fact]
        public void ClockBeforeNextAction_DoesNotRecalculate()
        {
            var cursor = Make("ts", nextActionUT: 500.0);
            cursor.Advance(100.0);
            Assert.False(cursor.Advance(499.0));
            Assert.Empty(recalcs);
        }

        [Fact]
        public void TrackingStationWarpPastNextAction_RecalculatesOnceAtNewClock()
        {
            var cursor = Make("ts", nextActionUT: 500.0);
            cursor.Advance(100.0);
            Assert.True(cursor.Advance(800.0));
            Assert.Single(recalcs);
            Assert.Equal(800.0, recalcs[0].Key);
            Assert.Equal("ts-clock", recalcs[0].Value);
            Assert.Equal(800.0, cursor.LastCutoffUT);
        }

        [Fact]
        public void BackwardClockMove_RecalculatesWithBackwardReason()
        {
            var cursor = Make("ksc", nextActionUT: double.PositiveInfinity);
            cursor.Advance(300.0);
            Assert.True(cursor.Advance(200.0));
            Assert.Equal("ksc-clock-backward", recalcs[0].Value);
        }

        [Fact]
        public void NoNextAction_DoesNotRecalculateGoingForward()
        {
            var cursor = Make("ts", nextActionUT: double.PositiveInfinity);
            cursor.Advance(100.0);
            Assert.False(cursor.Advance(1e9));
            Assert.Empty(recalcs);
        }

        [Fact]
        public void RowPassedWithoutRecalculating_IsJudgedOnceAndMovesTheReachedClock()
        {
            var judged = new List<KeyValuePair<double, double>>();
            var cursor = new CareerLedgerClockCursor(
                "ts",
                nextActionUTAfter: afterUT => afterUT < 500.0 ? 500.0 : double.PositiveInfinity,
                recalculate: (ut, reason) => recalcs.Add(new KeyValuePair<double, string>(ut, reason)),
                passesWithoutRecalculation: (afterUT, nowUT) =>
                {
                    judged.Add(new KeyValuePair<double, double>(afterUT, nowUT));
                    return true;
                });
            cursor.Advance(100.0);

            Assert.False(cursor.Advance(800.0));
            Assert.False(cursor.Advance(900.0));

            // The row at 500 was judged at 800; 900 has no row left to judge.
            Assert.Equal(
                new[] { new KeyValuePair<double, double>(100.0, 800.0) }, judged);
            Assert.Empty(recalcs);

            // The clock did reach 800, so moving back behind it recalculates.
            Assert.True(cursor.Advance(700.0));
            Assert.Equal("ts-clock-backward", recalcs[0].Value);
        }

        [Fact]
        public void KscReasonHelper_MatchesCursorFormat()
        {
            Assert.Equal(
                CareerLedgerClockCursor.FormatReason("ksc", 129.0, 19.0, 0.05),
                ParsekKSC.GetCareerLedgerAdvanceReasonForKscUT(129.0, 19.0, 0.05));
        }
    }
}
