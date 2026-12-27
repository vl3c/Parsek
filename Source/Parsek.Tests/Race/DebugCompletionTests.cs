using System;
using System.Linq;
using Xunit;
using static Parsek.Tests.Race.BoardFixture;

namespace Parsek.Tests.Race
{
    /// <summary>Milestones that the debug menu completed are not on the board (design 7.12, plan R3E-09, owed since R6-01).</summary>
    [Collection("Sequential")]
    public class DebugCompletionTests
    {
        private const string Landing = "Mun/Landing", Orbit = "Mun/Orbit";

        private static BoardFixture Completed(BoardFixture race, string player, string id, double ut)
        {
            race.Of(player).DebugCompletions.Add(new StandingDebugCompletion { MilestoneId = id, UT = ut });
            return race;
        }

        [Fact]
        public void TheDateIsDropped_AndTheNextPlayersCounts()
        {
            BoardFixture race = new BoardFixture().Reached(Ana, Landing, Day(20)).Reached(Bogdan, Landing, Day(12)).Reached(Bogdan, Orbit, Day(11));
            Completed(race, Bogdan, Landing, Day(12) + 0.4);
            RaceBoard board = race.Board();
            Assert.Equal("Mun/Orbit: Bogdan @219600 25.00; Mun/Landing: Ana @414000 31.00", Held(board));
            Assert.Empty(Cell(board, Landing, Bogdan).Entries);
            Assert.Equal(new[] { 0, 1 }, board.DebugDrops);
        }

        [Theory]
        [InlineData(Landing, 13)] // another date of it
        [InlineData(Orbit, 12)] // another one at that date
        public void ByTheMilestoneAndItsSecond(string id, int day)
        {
            BoardFixture race = new BoardFixture().Reached(Ana, Landing, Day(20)).Reached(Bogdan, Landing, Day(12));
            Assert.Equal("Mun/Landing: Bogdan @241200 31.00", Held(Completed(race, Bogdan, id, Day(day)).Board()));
            // A rival's list says nothing of one's own dates.
            Assert.Equal("Mun/Landing: Bogdan @241200 31.00", Held(Completed(race, Ana, Landing, Day(12)).Board()));
        }

        /// <summary>After a rewind: completed by the button on day 12, flown on day 10.</summary>
        [Fact]
        public void AnHonestDateOfTheSameMilestone_Counts()
        {
            BoardFixture race = new BoardFixture().Reached(Bogdan, Landing, Day(12)).Reached(Bogdan, Landing, Day(10));
            Assert.Equal("Mun/Landing: Bogdan @198000 31.00", Held(Completed(race, Bogdan, Landing, Day(12)).Board()));
        }

        [Fact]
        public void UnderNoRetakes_ItBlocksNobody()
        {
            BoardFixture race = new BoardFixture().Reached(Ana, Landing, Day(20)).Reached(Bogdan, Landing, Day(12));
            race.NoRetakes = true;
            race.Of(Bogdan).Seq = 4;
            race.Saw(Ana, 1, Bogdan, 4);
            Assert.Equal("Mun/Landing: Ana @414000 31.00", Held(Completed(race, Bogdan, Landing, Day(12)).Board()));
        }

        [Theory]
        [InlineData(1, " One milestone from the debug menu is left out.")]
        [InlineData(392, " 392 milestones from the debug menu are left out.")]
        public void ThePlayersHoverSaysIt(int count, string says)
        {
            var standing = new Standing();
            standing.DebugCompletions.AddRange(Enumerable.Repeat(new StandingDebugCompletion { MilestoneId = Orbit, UT = 5 }, count));
            var player = new RacePlayerBlock { DisplayName = "Bogdan", IsLocal = true, SharedAt = DateTime.UtcNow, Disclosure = RaceDisclosure.Of(standing, new RaceManifest()) };
            Assert.Equal("! Bogdan", SpaceRaceText.HeaderName(player));
            Assert.Equal("You. Put in your folder just now." + says, SpaceRaceText.NameHover(player, DateTime.UtcNow));
        }

        [Theory]
        [InlineData("funds", "cheated funds")]
        [InlineData("contract", "a contract from the debug menu")]
        [InlineData("max-tech", "a debug action outside a flight")]
        public void AMarkOfTheSave_SaysWhichCheat(string detail, string says)
        {
            var standing = new Standing();
            standing.SaveMarks.Add(new StandingMark { MarkKind = FactCapture.DebugProgression, Detail = detail, UT = Day(3) });
            var player = new RacePlayerBlock { DisplayName = "Ana", IsLocal = true, SharedAt = DateTime.UtcNow,
                Disclosure = RaceDisclosure.Of(standing, new RaceManifest()), SaveMarkDay = RaceDate.Of(Day(3), GameCalendar.StockKerbin) };
            Assert.Equal("You. Put in your folder just now. Nothing scores from day 3 on: " + says + ".", SpaceRaceText.NameHover(player, DateTime.UtcNow));
        }
    }
}
