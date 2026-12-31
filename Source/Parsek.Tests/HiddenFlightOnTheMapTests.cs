using System;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    // A ship that waits for its next flight while the player hides that flight's replay (flight recorder design 14.1, todo
    // HIDDEN-FLIGHT-HIDES-THE-WAITING-SHIP): the flight map, the Tracking Station and the Space Center view keep the
    // ship until the next drawn flight, as the flight scene does (ContinuationCoastTests). The relay needs nothing:
    // a hidden flight relays by itself.
    [Collection("Sequential")]
    public class HiddenFlightOnTheMapTests : IDisposable
    {
        private const double End = 200, HiddenStart = 5000, HiddenEnd = 5500, Next = 8000;

        public HiddenFlightOnTheMapTests()
        {
            Reset();
            GhostPlaybackLogic.SetVesselExistsOverrideForTesting(pid => false);
        }

        public void Dispose() => Reset();

        private static void Reset()
        {
            ParsekLog.ResetTestOverrides();
            RecordingStore.ResetForTesting();
            GhostPlaybackLogic.ResetForTesting();
            GhostPlaybackLogic.ResetVesselExistsOverride();
            ParsekScenario.SetInstanceForTesting(null);
            Ledger.ResetForTesting();
            EffectiveState.ResetRecoveredIndexForTesting();
            EffectiveState.ResetCachesForTesting();
        }

        // first [100, 200], the hidden flight [5000, 5500], and a drawn one from 8000 when there is a next.
        private static Recording First(TerminalState ending, out Recording hidden, bool linked = false, bool marked = true,
            TerminalState hiddenEnds = TerminalState.Orbiting, bool next = true)
        {
            LandedShipBetweenFlightsTests.TwoFlights(linked, ending, out Recording first, out hidden, marked);
            hidden.TerminalStateValue = hiddenEnds;
            hidden.PlaybackEnabled = false;
            if (next)
            {
                hidden.TerminalSpawnSupersededByRecordingId = "next";
                RecordingStore.AddRecordingWithTreeForTesting(
                    LandedShipBetweenFlightsTests.Flight("next", Next, Next + 100, TerminalState.Orbiting));
            }
            return first;
        }

        private static bool Gone(Recording rec, double ut)
            => GhostMapPresence.TryDecideVesselGonePastEnd(rec, ut, out _, out _);

        private static bool FlightMapHolds(Recording rec, double ut)
            => ParsekPlaybackPolicy.ShouldRetainMapPresenceForContinuationHold(
                rec, false, false, ut, RecordingStore.CommittedRecordings, out _, out _);

        // catches: the icon and the orbit line gone from the hidden flight's start, while the flight scene draws the ship.
        // linked and unmarked: only the switch link names the later flight.
        [Theory]
        [InlineData(false, true)]
        [InlineData(true, true)]
        [InlineData(true, false)]
        public void InOrbit_TheMapWaitsForTheNextDrawnFlight(bool linked, bool marked)
        {
            Recording first = First(TerminalState.Orbiting, out Recording hidden, linked, marked);
            foreach (double ut in new[] { End + 1, HiddenStart, HiddenStart + 100, HiddenEnd + 100, Next - 1 })
            {
                Assert.False(Gone(first, ut), "gone at " + ut);
                Assert.True(FlightMapHolds(first, ut), "not held at " + ut);
            }
            Assert.True(Gone(first, Next));
            Assert.False(FlightMapHolds(first, Next));

            // Shown again, it takes the ship over at its start.
            hidden.PlaybackEnabled = true;
            Assert.False(Gone(first, HiddenStart - 1));
            Assert.True(Gone(first, HiddenStart));
            Assert.False(FlightMapHolds(first, HiddenStart));
        }

        // The Tracking Station and the Space Center view ask the same question for a ship on the ground.
        [Theory]
        [InlineData(false, true)]
        [InlineData(true, false)]
        public void OnTheGround_ItStandsUntilTheNextDrawnFlight(bool linked, bool marked)
        {
            Recording first = First(TerminalState.Landed, out Recording hidden, linked, marked);
            bool AtKsc(double ut) => ParsekKSC.StandsWaitingAtKsc(first, ut, r => null, r => false, out _);
            foreach (double ut in new[] { End + 1, HiddenStart + 100, Next - 1 })
            {
                Assert.True(GhostMapPresence.WaitsWhereItLanded(first, ut, out _), "not waiting at " + ut);
                Assert.True(AtKsc(ut), "not at the KSC at " + ut);
            }
            Assert.False(GhostMapPresence.WaitsWhereItLanded(first, Next, out _));
            Assert.False(AtKsc(Next));

            hidden.PlaybackEnabled = true;
            Assert.False(AtKsc(HiddenStart));
        }

        // As in the flight scene: with nothing drawn to come, or when the hidden flight ends inside another ship (which may
        // be drawn with this one in it), the wait ends at the hidden flight's start.
        [Theory]
        [InlineData(TerminalState.Orbiting, false)]
        [InlineData(TerminalState.Docked, true)]
        [InlineData(TerminalState.Boarded, true)]
        public void NothingDrawnFollows_OrItWentIntoAnotherShip_TheWaitEndsAtTheHiddenFlight(TerminalState hiddenEnds, bool next)
        {
            Recording first = First(TerminalState.Orbiting, out _, hiddenEnds: hiddenEnds, next: next);
            Assert.False(Gone(first, HiddenStart - 1));
            Assert.True(Gone(first, HiddenStart));
            Assert.True(FlightMapHolds(first, HiddenStart - 1));
            Assert.False(FlightMapHolds(first, HiddenStart));
        }

        // catches: hiding the middle piece of one flight leaving the piece before it on the map all through the hidden one.
        [Fact]
        public void AHiddenMiddlePieceOfOneFlight_IsNoWait()
        {
            var pieces = new Recording[3];
            for (int i = 0; i < 3; i++)
            {
                pieces[i] = LandedShipBetweenFlightsTests.Flight("piece" + i, 100 + i * 100, 200 + i * 100, TerminalState.Orbiting);
                pieces[i].ChainId = "chain";
                pieces[i].ChainIndex = i;
                RecordingStore.AddRecordingWithTreeForTesting(pieces[i]);
            }
            pieces[1].PlaybackEnabled = false;
            Assert.True(Gone(pieces[0], 250));
            Assert.False(FlightMapHolds(pieces[0], 250));
        }

        // The relay: the first flight holds until the hidden one, which relays while it flies and holds until the next.
        [Fact]
        public void TheRelayGoesOnThroughAHiddenFlight()
        {
            Recording first = First(TerminalState.Orbiting, out Recording hidden);
            double HeldUntil(Recording rec)
            {
                Assert.True(GhostCommNetMath.TryResolveContinuationHold(rec, RecordingStore.CommittedRecordings, null,
                    null, null, out double until, out _));
                return until;
            }
            Assert.Equal(HiddenStart, HeldUntil(first), 6);
            Assert.Equal(HiddenStart, hidden.StartUT, 6);
            Assert.Equal(Next, HeldUntil(hidden), 6);
        }
    }
}
