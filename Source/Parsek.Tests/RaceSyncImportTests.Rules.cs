using System.Linq;
using Parsek.Tests.Generators;
using Parsek.Tests.Race;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The end date and "No retakes" over the committed shared folders (multiplayer R6-11; design 7.8, 7.10): a
    /// game that joins now takes everything through the import, and its own board and log lines say who holds
    /// what. The rules' own tables are <c>RaceFinalTests</c> and <c>NoRetakesTests</c>.
    /// </summary>
    public partial class RaceSyncImportTests
    {
        private const string BoardLine = "[INFO][RaceBoard] ", AdaHolds = "Ada @3200 1.00", BelaHolds = "Bela @1200 1.00";

        private void JoinTheRace(string name)
        {
            race = RaceFixtureFolders.All[name]();
            WriteShared();
            Poll();
            Assert.Equal("Applied 1", Said(Ana).Substring(0, 9));
            Assert.Equal("Applied " + race.Players[1].Newest.Seq, Said(Bo).Substring(0, 9));
        }

        private ClaimStatus MarksOfBelasOrbit()
        {
            return BoardFixture.Cell(board, "Kerbin/Orbit", Bo).Entries.Single().Marks;
        }

        [Fact]
        public void AnEarlierDate_HoldsWhateverWasKnown_WhereRetakesAreAllowed()
        {
            JoinTheRace("holder-gen2");
            Assert.Contains("Kerbin/Orbit: " + BelaHolds, BoardFixture.Held(board));
            Assert.Equal(ClaimStatus.None, MarksOfBelasOrbit());
        }

        [Fact]
        public void AnEarlierDateSharedWithTheRivalsKnown_CountsNothingWithoutRetakes()
        {
            JoinTheRace("noretakes-seen-first");
            Assert.Contains("Kerbin/Orbit: " + AdaHolds, BoardFixture.Held(board));
            Assert.Equal(ClaimStatus.SeenFirst, MarksOfBelasOrbit());
            // Shared before Ada's was known.
            Assert.Contains("ReachedSpace: Bela @220", BoardFixture.Held(board));
            Assert.Contains(logLines, l => l.Contains(BoardLine + "Board computed: players=3") && l.EndsWith(" seenFirst=1 historyIncomplete=0"));
        }

        [Fact]
        public void AnEndBetweenTwoShares_LeavesTheLaterOneOutOfTheFinalBoard()
        {
            JoinTheRace("enddate-between");
            Assert.Contains("Kerbin/Orbit: " + BelaHolds, BoardFixture.Held(board));
            Assert.Equal(ClaimStatus.AfterTheEnd, MarksOfBelasOrbit());
            // The first one is of the board before all files were in.
            string final = logLines.Last(l => l.Contains(BoardLine + "Final board: "));
            Assert.Contains("cutoffs=" + Ana + ":1," + Bo + ":1", final);
            Assert.Contains("Kerbin/Orbit=" + Ana + "@3200", final);
        }
    }
}
