using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>A live flight whose answers a test sets; it writes down every call that touches it.</summary>
    internal sealed class FakeFlightBeingLeft : IFlightBeingLeft
    {
        internal readonly List<string> Calls = new List<string>();
        internal bool Flown = true;
        internal bool Busy;
        internal string StockRefusal;
        internal bool Empty;
        internal RecordingTree Tree = new RecordingTree { Id = "tree-live", TreeName = "Live" };
        internal Action<RecordingTree> OnSave = t => { };

        public bool IsFlown => Flown;
        public bool IsBusy => Busy;

        public string ReadStockRefusal(out string status)
        {
            status = StockRefusal != null ? "NOT_IN_ATMOSPHERE" : "CLEAR";
            return StockRefusal;
        }

        public bool DiscardIfEmpty(string trigger)
        {
            Calls.Add("discard?");
            return Empty;
        }

        public string Describe() => "id=" + Tree.Id;

        public void Save(string trigger)
        {
            Calls.Add("save");
            OnSave(Tree);
        }
    }

    /// <summary>
    /// The flight being flown before the player goes to another time (owner ruling 2027-01-01): saved,
    /// dropped when it holds nothing, or the trip is refused with the flight untouched.
    /// </summary>
    [Collection("Sequential")]
    public class LeaveFlightSettleTests : IDisposable
    {
        private readonly List<string> logLines = new List<string>();
        private readonly FakeFlightBeingLeft flight = new FakeFlightBeingLeft();

        public LeaveFlightSettleTests()
        {
            ParsekLog.ResetTestOverrides();
            ParsekLog.TestSinkForTesting = l => logLines.Add(l);
        }

        public void Dispose() => ParsekLog.ResetTestOverrides();

        private LeaveFlightResult Run(out string message, Func<string> refuse = null) =>
            LeaveFlightSettle.Run(flight, "Re-Fly start", refuse, out message);

        private bool Logged(params string[] texts) =>
            logLines.Exists(l => l.Contains("[LeaveFlight]") && texts.All(l.Contains));

        [Fact]
        public void AFlightWithSomethingInIt_IsSaved()
        {
            Assert.Equal(LeaveFlightResult.Saved, Run(out string message));
            Assert.Null(message);
            Assert.Equal(new[] { "discard?", "save" }, flight.Calls);
            Assert.True(Logged("Flight being flown saved first", "trigger=Re-Fly start", "id=tree-live"));
        }

        [Fact]
        public void AnEmptyFlight_IsDropped_AndNotSaved()
        {
            flight.Empty = true;
            Assert.Equal(LeaveFlightResult.Discarded, Run(out string message, () => "never asked"));
            Assert.Null(message);
            Assert.Equal(new[] { "discard?" }, flight.Calls);
            Assert.True(Logged("dropped, it held nothing"));
        }

        // catches: a healthy ship committed in the air, where its saved end is a crash.
        [Fact]
        public void WhereStockRefusesASwitch_NothingIsTouched_AndStocksMessageIsShown()
        {
            flight.StockRefusal = "Cannot switch vessels while in atmosphere";
            flight.Empty = true;
            Assert.Equal(LeaveFlightResult.Refused, Run(out string message));
            Assert.Equal("Cannot switch vessels while in atmosphere", message);
            Assert.Empty(flight.Calls);
            Assert.True(Logged("refused", "reason=NOT_IN_ATMOSPHERE"));
            Assert.True(LeaveFlightSettle.IsRefusedNow(flight, "Re-Fly start", out message));
        }

        [Fact]
        public void WhileParsekIsBusy_NothingIsTouched()
        {
            flight.Busy = true;
            Assert.Equal(LeaveFlightResult.Refused, Run(out string message));
            Assert.Equal(LeaveFlightSettle.BusyMessage, message);
            Assert.Empty(flight.Calls);
            Assert.True(Logged("refused", "reason=busy"));
        }

        // catches: the flight saved first and the trip refused after it, which leaves a fresh launch
        // flying on unrecorded.
        [Fact]
        public void ASaveThatWouldCloseTheTarget_IsNotMade()
        {
            Assert.Equal(LeaveFlightResult.Refused, Run(out string message, () => "used later"));
            Assert.Equal("used later", message);
            Assert.Equal(new[] { "discard?" }, flight.Calls);
            Assert.True(Logged("not saved", "reason=closes-the-target", "text='used later'"));
        }

        [Fact]
        public void ASaveThatThrows_StopsTheTrip()
        {
            flight.OnSave = t => throw new InvalidOperationException("boom");
            Assert.Equal(LeaveFlightResult.Refused, Run(out string message));
            Assert.Equal(LeaveFlightSettle.SaveFailedMessage, message);
            Assert.True(Logged("the commit threw InvalidOperationException", "boom"));
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void WithNoFlightBeingFlown_StocksRulesAreNotAsked(bool inFlightScene)
        {
            flight.Flown = false;
            flight.StockRefusal = "Cannot switch vessels while in atmosphere";
            IFlightBeingLeft left = inFlightScene ? flight : null;
            Assert.False(LeaveFlightSettle.IsRefusedNow(left, "Re-Fly start", out _));
            Assert.Equal(LeaveFlightResult.NothingFlown,
                LeaveFlightSettle.Run(left, "Re-Fly start", null, out string message));
            Assert.Null(message);
            Assert.Empty(flight.Calls);
        }
    }
}
