using System.Collections.Generic;
using System.Linq;
using Xunit;
using static Parsek.Tests.Race.BoardFixture;

namespace Parsek.Tests.Race
{
    /// <summary>Flights flown with a cheat, debug or test tool (multiplayer R6-01; design 7.12): rows T3 and T3b of the plan's table.</summary>
    public class FlightToolsTests
    {
        private const string Orbit = "Mun/Orbit";

        private static string Held(RaceBoard board)
        {
            return BoardFixture.Held(board).Replace(" 25.00", "");
        }

        /// <summary>T3: the marked date holds nothing and leaves the first to the next player.</summary>
        [Fact]
        public void AMarkedDate_IsShown_AndTheNextPlayerHolds()
        {
            BoardFixture race = new BoardFixture().Reached(Ana, Orbit, Day(20)).Reached(Bogdan, Orbit, Day(12)).With(Bogdan, ToolKind.CheatOption, Day(11));
            RaceBoard board = race.Board();
            Assert.Equal("Mun/Orbit: Ana @" + Day(20), Held(board));
            BoardEntry marked = Assert.Single(Cell(board, Orbit, Bogdan).Entries);
            Assert.Equal(ClaimStatus.ToolMarked, marked.Marks);
            Assert.Equal("CheatOption", marked.Tool.Value.MarkKind);
        }

        /// <summary>T3b: a later clean date of the same player counts, if it is still the first.</summary>
        [Theory]
        [InlineData(20, "Ana", 20)]
        [InlineData(30, "Bogdan", 25)]
        public void ALaterCleanDate_Counts(int ana, string holder, int held)
        {
            Assert.Equal("Mun/Orbit: " + holder + " @" + Day(held), Held(new BoardFixture().Reached(Ana, Orbit, Day(ana))
                .Reached(Bogdan, Orbit, Day(12)).With(Bogdan, ToolKind.DebugAction, Day(12)).Reached(Bogdan, Orbit, Day(25)).Board()));
        }

        /// <summary>The first use counts from its own moment on, for every flight of its mission and for no other mission.</summary>
        [Theory]
        [InlineData("t1", 499, true)] // an earlier flight of the mission, or earlier in the same one
        [InlineData("t1", 500, true)]
        [InlineData("t1", 500.5, false)] // it does not reach back
        [InlineData("t2", 100, false)]
        public void ATool_MarksWhatItsMissionReachesFromThenOn(string tree, double used, bool marked)
        {
            foreach (string user in new[] { "other", "named" })
            {
                BoardFixture race = new BoardFixture().Flew(Ana, "named", user == "named" ? tree : "t1", 400, 600).Flew(Ana, "other", tree, 50, 450)
                    .Claims(Ana, Orbit, 500, "named");
                race.Of(Ana).Recordings.Single(r => r.Id == user).Tools.Add(new StandingMark { MarkKind = "GravityHack", UT = used });
                bool expected = marked || (user == "named" && used <= 500);
                Assert.Equal(expected ? "" : "Mun/Orbit: Ana @500", Held(race.Board()));
            }
        }

        /// <summary>The test tools alone let a date score in a test game, and never hide a cheat used beside them.</summary>
        [Theory]
        [InlineData(false, false, false)]
        [InlineData(true, false, true)]
        [InlineData(false, true, false)]
        [InlineData(true, true, false)]
        public void InATestGame_TheTestToolsAloneMayScore(bool testGame, bool cheatToo, bool scores)
        {
            BoardFixture race = new BoardFixture { TestGame = testGame }.Reached(Ana, Orbit, 500).With(Ana, ToolKind.TestTooling, 400);
            if (cheatToo)
                race.With(Ana, ToolKind.CheatTeleport, 450);
            RaceBoard board = race.Board();
            Assert.Equal(scores ? "Mun/Orbit: Ana @500" : "", Held(board));
            BoardEntry date = Cell(board, Orbit, Ana).Entries[0];
            Assert.Equal(cheatToo ? "CheatTeleport" : FlightTools.TestTooling, date.Tool.Value.MarkKind);
            Assert.Equal(!scores, (date.Marks & ClaimStatus.ToolMarked) != 0);
        }

        [Fact]
        public void TheTestTools_AreKnownByTheNameTheyAreSharedUnder()
        {
            Assert.Equal(ToolKind.TestTooling.ToString(), FlightTools.TestTooling);
        }

        /// <summary>A kind only a newer Parsek knows, and any tool in what a newer Parsek shared.</summary>
        [Fact]
        public void WhatANewerParsekSays_CountsAsItIsStated()
        {
            BoardFixture race = new BoardFixture().Reached(Ana, Orbit, 500).With(Ana, (ToolKind)77, 400).Reached(Bogdan, Orbit, 600).With(Bogdan, ToolKind.CheatOption, 550);
            race.Of(Bogdan).FormatClass = RaceFormatClass.Newer;
            RaceBoard board = race.Board();
            Assert.Equal("", Held(board));
            Assert.Equal(ClaimStatus.ToolMarked | ClaimStatus.NotCheckedHere, Cell(board, Orbit, Bogdan).Entries[0].Marks);
        }

        [Theory]
        [InlineData(ToolKind.GravityHack, false, "0 points: flown with changed gravity.")]
        [InlineData(ToolKind.CheatTeleport, false, "0 points: flown with a cheat teleport.")]
        [InlineData(ToolKind.CheatCurrency, false, "0 points: flown with a currency cheat.")]
        [InlineData(ToolKind.CheatOption, false, "0 points: flown with a cheat or debug tool.")]
        [InlineData((ToolKind)77, false, "0 points: flown with a cheat or debug tool.")]
        [InlineData(ToolKind.TestTooling, false, "0 points: flown with Parsek's test tools.")]
        [InlineData(ToolKind.TestTooling, true, "Flown with Parsek's test tools.")]
        public void TheHover_SaysWhichTool(ToolKind kind, bool testGame, string sentence)
        {
            BoardFixture race = new BoardFixture { TestGame = testGame }.Reached(Ana, Orbit, 500).With(Ana, kind, 400);
            var rules = new RaceManifest { Calendar = RaceCalendar.Write(GameCalendar.StockKerbin), SiteTableId = RaceFormat.SiteTableKerbinEquator1 };
            SpaceRaceView view = RaceBoardPresentation.Build(race.Board(), rules, Ana, _ => true);
            RaceDateView date = Assert.Single(view.Dates);
            Assert.Contains(" " + sentence, SpaceRaceText.DateHover(view, date, RivalFlightSight.None));
            Assert.Equal((sentence.StartsWith("0") ? "0 points, " : "") + "day 1", SpaceRaceText.Cell(view.Lines.Where(l => l.Cells != null).SelectMany(l => l.Cells).Single(c => c.Date == date)));
        }
    }
}
