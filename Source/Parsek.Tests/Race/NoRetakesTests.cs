using System.Linq;
using Xunit;
using static Parsek.Tests.Race.BoardFixture;

namespace Parsek.Tests.Race
{
    /// <summary>
    /// The house rule "no retakes" (multiplayer R6-02, design 7.11): the rows of the plan's truth table
    /// (r4-r6-board-and-rules, section 6), each with the rule off and on.
    /// </summary>
    public class NoRetakesTests
    {
        private const string Landing = "Mun/Landing", Flyby = "Minmus/Flyby", Far = "Duna/Orbit";

        private readonly BoardFixture race = new BoardFixture();

        private string Holders(bool noRetakes, string local = Ana)
        {
            race.NoRetakes = noRetakes;
            return string.Join("; ", Held(race.Board(local)).Split(';').Select(row => row.Trim()));
        }

        private static string Row(string milestone, string who, int day, string points)
        {
            return milestone + ": " + who + " @" + Day(day).ToString("R", System.Globalization.CultureInfo.InvariantCulture) + " " + points;
        }

        private ClaimStatus Marks(string milestone, string player, int day)
        {
            race.NoRetakes = true;
            return Cell(race.Board(), milestone, player).Entries.Single(e => e.Reached.UT == Day(day)).Marks;
        }

        private BoardFixture RewindAfterCarol()
        {
            return race.ReachedSince(Ana, Landing, Day(31), 6).ReachedSince(Ana, Landing, Day(55), 3).Saw(Ana, 6, Carol, 2)
                .ReachedSince(Carol, Landing, Day(40), 2);
        }

        [Fact]
        public void T2_AnEarlierDateFlownAfterTheRivalsWasSeen_DoesNotTakeTheFirst()
        {
            RewindAfterCarol();
            Assert.Equal(Row(Landing, "Ana", 31, "31.00"), Holders(false));
            Assert.Equal(Row(Landing, "Carol", 40, "31.00"), Holders(true));
            BoardCell cell = Cell(race.Board(), Landing, Ana);
            BoardEntry blocked = cell.Entries.Single(e => e.Reached.UT == Day(31));
            Assert.Equal(ClaimStatus.SeenFirst, blocked.Marks);
            Assert.Equal(Day(40), blocked.SeenFirst.Reached.UT);
            Assert.Equal(Carol, race.Board().Players[blocked.SeenFirstOf].PlayerId);
            Assert.Equal(Day(55), cell.Counting.Reached.UT);
        }

        [Fact]
        public void T2b_ImprovingADateFlownBlind_NeverLosesTheFirst()
        {
            race.ReachedSince(Ana, Landing, Day(31), 6).ReachedSince(Ana, Landing, Day(38), 3).Saw(Ana, 6, Carol, 2)
                .ReachedSince(Carol, Landing, Day(40), 2);
            Assert.Equal(Row(Landing, "Ana", 31, "31.00"), Holders(false));
            Assert.Equal(Row(Landing, "Ana", 38, "31.00"), Holders(true));
        }

        [Fact]
        public void T5_ARivalWhoListsTwoDates_IsJudgedForEachAlone()
        {
            race.ReachedSince(Bogdan, Landing, Day(20), 5).ReachedSince(Bogdan, Landing, Day(35), 2).Saw(Bogdan, 5, Ana, 3)
                .ReachedSince(Ana, Landing, Day(25), 3);
            Assert.Equal(Row(Landing, "Bogdan", 20, "31.00"), Holders(false));
            Assert.Equal(Row(Landing, "Ana", 25, "31.00"), Holders(true));
        }

        [Fact]
        public void T7_WhoJoinsLast_CanTakeOnlyWhatNobodyHadWhenTheySawTheOthers()
        {
            race.Saw(Dan, 2, Ana, 9).Saw(Dan, 2, Bogdan, 7).Saw(Dan, 2, Carol, 5).Saw(Ana, 10, Dan, 2);
            race.ReachedSince(Dan, Landing, Day(20), 2).ReachedSince(Dan, Far, Day(300), 2)
                .ReachedSince(Carol, Landing, Day(40), 2).ReachedSince(Ana, Far, Day(280), 10);
            Assert.Contains(Landing + ": Dan", Holders(false));
            Assert.Contains(Far + ": Ana", Holders(false));
            Assert.Contains(Landing + ": Carol", Holders(true));
            Assert.Contains(Far + ": Dan", Holders(true));
        }

        /// <summary>A date that was flown with a cheat is nothing to have seen.</summary>
        [Fact]
        public void T10_OnlyADateThatScores_Blocks()
        {
            race.ReachedSince(Carol, Flyby, Day(8), 1).With(Carol, ToolKind.CheatOption, Day(8) - 50)
                .ReachedSince(Ana, Flyby, Day(9), 2).Saw(Ana, 2, Carol, 1);
            Assert.Equal(Holders(false), Holders(true));
            Assert.Contains(Flyby + ": Ana", Holders(true));
        }

        [Fact]
        public void T11_ABlockLasts_WhileTheRivalStillHasTheDate()
        {
            RewindAfterCarol();
            Assert.Contains("Carol", Holders(true));
            race.Of(Carol).Milestones.Clear();
            Assert.Equal(Row(Landing, "Ana", 31, "31.00"), Holders(true));
        }

        [Fact]
        public void T13_WhereTheStandingADateFirstAppearedInIsMissing_ItIsNotBlocked_AndSaysSo()
        {
            race.ReachedSince(Ana, Landing, Day(31), 4).ReachedSince(Ana, Flyby, Day(5), 7).Lost(Ana, 4)
                .Saw(Ana, 4, Carol, 2).ReachedSince(Carol, Landing, Day(40), 2);
            Assert.Equal(Holders(false), Holders(true));
            Assert.Equal(ClaimStatus.HistoryIncomplete, Marks(Landing, Ana, 31));
            Assert.Equal(ClaimStatus.None, Marks(Flyby, Ana, 5));
        }

        [Fact]
        public void ARivalWhoWasNeverSeen_OrOnlyBeforeTheyHadTheDate_DoesNotBlock()
        {
            race.ReachedSince(Ana, Landing, Day(31), 6).ReachedSince(Carol, Landing, Day(40), 2);
            Assert.Contains("Ana", Holders(true));
            race.Saw(Ana, 6, Carol, 1);
            Assert.Contains("Ana", Holders(true));
            race.Saw(Ana, 6, Carol, 2);
            Assert.Contains("Carol", Holders(true));
        }

        /// <summary>Also a rival's date that won nothing, and that comes later than the own one.</summary>
        [Fact]
        public void AnyCleanFlightOfARival_Blocks_AlsoOneThatIsItselfBlocked()
        {
            race.ReachedSince(Carol, Landing, Day(40), 1)
                .ReachedSince(Bogdan, Landing, Day(35), 2).Saw(Bogdan, 2, Carol, 1)
                .ReachedSince(Ana, Landing, Day(31), 3).Saw(Ana, 3, Bogdan, 2);
            Assert.Equal(Row(Landing, "Carol", 40, "31.00"), Holders(true));
            Assert.Equal(ClaimStatus.SeenFirst, Marks(Landing, Ana, 31));
            Assert.Equal(ClaimStatus.SeenFirst, Marks(Landing, Bogdan, 35));
        }

        /// <summary>Only forged files can say that each saw the other's first; then both are blocked and nobody holds it.</summary>
        [Fact]
        public void FilesThatSayEachSawTheOther_EndInAnOpenFirst()
        {
            race.ReachedSince(Ana, Landing, Day(31), 2).Saw(Ana, 2, Bogdan, 2)
                .ReachedSince(Bogdan, Landing, Day(35), 2).Saw(Bogdan, 2, Ana, 2);
            Assert.Equal("", Holders(true));
        }

        [Fact]
        public void EveryPlayersPc_ComesToTheSameBoard()
        {
            RewindAfterCarol().ReachedSince(Bogdan, Flyby, Day(9), 2).ReachedSince(Ana, Flyby, Day(8), 6);
            string[] boards = new[] { Ana, Bogdan, Carol }.Select(p => Holders(true, p)).Distinct().ToArray();
            Assert.Single(boards);
        }
    }
}
