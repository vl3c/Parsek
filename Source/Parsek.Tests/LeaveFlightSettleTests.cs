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
        internal bool Unrecorded;
        internal string StockRefusal;
        internal string StockVerb;
        internal string ImpactBody;
        internal bool Empty;
        internal RecordingTree Tree = new RecordingTree { Id = "tree-live", TreeName = "Live" };
        internal Action<RecordingTree> OnSave = t => { };

        public bool IsFlown => Flown;
        public bool IsFlownUnrecorded => Unrecorded;
        public bool IsBusy => Busy;
        public string ReadImpactBody() => ImpactBody;

        public string ReadStockRefusal(string stockVerb, out string status)
        {
            StockVerb = stockVerb;
            status = StockRefusal != null ? "NOT_IN_ATMOSPHERE" : "CLEAR";
            return StockRefusal;
        }

        public bool DiscardIfEmpty(string trigger)
        {
            Calls.Add("discard?");
            return Empty;
        }

        internal Func<bool> Write = () => true;
        public bool WriteGame() => Write();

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
            LeaveFlightSettle.Run(flight, LeaveFlightTrip.ReFly, refuse, out message);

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
            Assert.True(LeaveFlightSettle.IsRefusedNow(flight, LeaveFlightTrip.ReFly, out message));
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
            Assert.False(LeaveFlightSettle.IsRefusedNow(left, LeaveFlightTrip.ReFly, out _));
            Assert.Equal(LeaveFlightResult.NothingFlown,
                LeaveFlightSettle.Run(left, LeaveFlightTrip.ReFly, null, out string message));
            Assert.Null(message);
            Assert.Empty(flight.Calls);
        }

        // catches: a ship in the air that nothing records, left by a warp or a rewind where stock holds it.
        [Fact]
        public void AnUnrecordedShip_IsHeldToStocksRulesToo_ButHasNothingToSave()
        {
            flight.Flown = false;
            flight.Unrecorded = true;
            Assert.Equal(LeaveFlightResult.NothingFlown, Run(out _));
            flight.StockRefusal = "Cannot re-fly while flying in atmosphere.";
            Assert.Equal(LeaveFlightResult.Refused, Run(out string message));
            Assert.Equal(flight.StockRefusal, message);
            Assert.Empty(flight.Calls);
        }

        [Fact]
        public void StocksSentence_CarriesThePlayersAction()
        {
            foreach (var (trip, verb) in new[]
                { (LeaveFlightTrip.ReFly, "re-fly"), (LeaveFlightTrip.Rewind, "rewind"), (LeaveFlightTrip.WarpToTime, "warp") })
            {
                LeaveFlightSettle.IsRefusedNow(flight, trip, out _);
                Assert.Equal(verb, flight.StockVerb);
            }
        }

        // A Warp to time during a Re-Fly goes on to the Space Center, where the attempt asks Merge or Discard.
        [Fact]
        public void AskedForStocksRefusalAlone_ABusyFlightDoesNotRefuse()
        {
            flight.Busy = true;
            Assert.False(LeaveFlightSettle.IsRefusedByStock(flight, LeaveFlightTrip.WarpToTime, out _));
            flight.StockRefusal = "Cannot warp while flying in atmosphere.";
            Assert.True(LeaveFlightSettle.IsRefusedByStock(flight, LeaveFlightTrip.WarpToTime, out string message));
            Assert.Equal(flight.StockRefusal, message);
            Assert.True(Logged("refused", "trigger=Warp to time", "reason=NOT_IN_ATMOSPHERE"));
        }

        [Fact]
        public void TheQuestion_SaysWhatBecomesOfTheFlight()
        {
            Assert.EndsWith("If it never left the pad, it is not kept.", LeaveFlightSettle.DescribeSavedFirst(flight));
            flight.ImpactBody = "Mun";
            Assert.EndsWith("It is on course to crash on Mun, so its saved flight ends there.",
                LeaveFlightSettle.DescribeSavedFirst(flight));
            flight.Busy = true;
            Assert.Null(LeaveFlightSettle.DescribeSavedFirst(flight));
            flight.Busy = false;
            flight.Flown = false;
            Assert.Null(LeaveFlightSettle.DescribeSavedFirst(flight));
            Assert.Null(LeaveFlightSettle.DescribeSavedFirst(null));
        }

        [Theory]
        [InlineData(-10, 0.5, 100, Orbit.PatchTransitionType.FINAL, true)]
        [InlineData(10, 0.5, 100, Orbit.PatchTransitionType.FINAL, false)]
        [InlineData(-10, 1.5, 100, Orbit.PatchTransitionType.FINAL, true)]
        [InlineData(-10, 1.5, -100, Orbit.PatchTransitionType.ESCAPE, false)]
        [InlineData(-10, 1.5, -100, Orbit.PatchTransitionType.FINAL, false)]
        [InlineData(-10, 0.5, 100, Orbit.PatchTransitionType.ENCOUNTER, false)]
        public void AnImpactCourse_EndsBelowTheGround_WithNoOtherBodyFirst(
            double periapsis, double ecc, double timeToPe, Orbit.PatchTransitionType end, bool expected)
        {
            Assert.Equal(expected, ParsekFlight.IsImpactCourse(periapsis, ecc, timeToPe, end));
        }
    }
}
