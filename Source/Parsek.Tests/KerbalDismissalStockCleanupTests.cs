using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Stock's own tourist cleanup reaching <c>KerbalRoster.Remove</c> is not a dismissal
    /// (todo TOURIST-DEPARTURE-READ-AS-DISMISSAL). The 2026-11-29 Steam playtest showed
    /// "Cannot dismiss" dialogs after two tourism contracts: the contract removed the
    /// tourists, then <c>ScenarioContractEvents.TouristDepartures</c> removed them again after
    /// the flight that carried them was committed, and the block refused the second call.
    /// </summary>
    public class KerbalDismissalStockCleanupTests
    {
        // catches: the dismissal block refusing a Remove of a kerbal the roster no longer
        // has (the playtest's second, already-done tourist removal), which raised a dialog
        // for an action the player never took.
        [Theory]
        [InlineData(false, true)]
        [InlineData(false, false)]
        public void AKerbalNoLongerInTheRoster_IsStockCleanup(bool touredTourist, bool managed)
        {
            Assert.Equal("not-in-roster",
                Patches.KerbalDismissalPatch.ClassifyStockRosterCleanup(false, touredTourist, managed));
        }

        // catches: stock's tourist departure refused when the commit lands before it.
        [Fact]
        public void ATouredTouristNoFlightHolds_IsStockDeparture()
        {
            Assert.Equal("toured-tourist-departure",
                Patches.KerbalDismissalPatch.ClassifyStockRosterCleanup(true, true, false));
        }

        // catches: the bypass widening to a tourist a committed flight still holds, or to
        // any crew member in the roster; those still go through the dismissal block.
        [Theory]
        [InlineData(true, true)]
        [InlineData(false, false)]
        [InlineData(false, true)]
        public void AHeldTouristOrCrewInTheRoster_GoesThroughTheBlock(bool touredTourist, bool managed)
        {
            Assert.Null(Patches.KerbalDismissalPatch.ClassifyStockRosterCleanup(true, touredTourist, managed));
        }
    }
}
