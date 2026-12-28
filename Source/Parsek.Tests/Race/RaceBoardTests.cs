using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using Parsek.TestCommands;
using Xunit;
using static Parsek.Tests.Race.BoardFixture;

namespace Parsek.Tests.Race
{
    /// <summary>The board's rules (multiplayer R4-03 to R4-06; design 7.8): rows T1 to T8b of the plan's table.</summary>
    public class RaceBoardTests
    {
        // --- who holds a first ---

        [Theory]
        [InlineData(43300, 63000, "Kerbin/Orbit: Ana @43300 24.00")] // T1: one game day, another second
        [InlineData(43300.2, 43300.7, "Kerbin/Orbit: Ana+Bogdan @43300.2 21.00")] // T1b
        [InlineData(43300.7, 43300.2, "Kerbin/Orbit: Ana+Bogdan @43300.2 21.00")]
        [InlineData(43300.9, 43301.0, "Kerbin/Orbit: Ana @43300.9 24.00")] // T1d
        [InlineData(80000, 50000, "Kerbin/Orbit: Bogdan @50000 24.00")] // T1c, the other way round
        public void TheEarlierSecondHoldsIt(double ana, double bogdan, string held)
        {
            Assert.Equal(held, Held(new BoardFixture().Reached(Ana, "Kerbin/Orbit", ana).Reached(Bogdan, "Kerbin/Orbit", bogdan).Board()));
        }

        /// <summary>T6: a third of the first three places each, and three of them are exactly the whole. The next is 4th.</summary>
        [Fact]
        public void ThreeInOneSecond_ShareExactly()
        {
            RaceBoard board = new BoardFixture().Reached(Ana, "ReachedSpace", 500).Reached(Bogdan, "ReachedSpace", 500.1)
                .Reached(Carol, "ReachedSpace", 500.9).Reached(Dan, "ReachedSpace", 501).Board();
            Assert.Equal("ReachedSpace: Ana+Bogdan+Carol @500 12.00", Held(board));
            Assert.Equal(new[] { "12.00", "12.00", "12.00", "4.00" }, board.Scores.Select(s => s.ToDisplay()));
            Assert.Equal(0, board.Scores[0].CompareTo(board.Scores[2]));
            Assert.Equal(0, RacePoints.FromWhole(16 + 12 + 8).CompareTo(board.Scores[0] + board.Scores[1] + board.Scores[2]));
            Assert.Equal(new[] { 1, 1, 1, 0 }, board.HeldCounts);
        }

        [Fact]
        public void ScoresAddUpOverTheRows()
        {
            RaceBoard board = new BoardFixture()
                .Reached(Ana, "Mun/Orbit", Day(20)).Reached(Bogdan, "Mun/Orbit", Day(21))
                .Reached(Ana, "Mun/Landing", Day(31)).Reached(Bogdan, "Mun/Splashdown", Day(30))
                .Reached(Ana, "Minmus/Flyby", Day(9)).Board();
            Assert.Equal("Mun/Orbit: Ana @414000 25.00; Mun/Landing: Bogdan @630000 31.00; Minmus/Flyby: Ana @176400 29.00", Held(board));
            Assert.Equal(new[] { "77.00", "50.00" }, board.Scores.Select(s => s.ToDisplay()));
            Assert.Equal(new[] { 2, 1 }, board.HeldCounts);
        }

        /// <summary>75, 50 and 25 percent for the places behind the first (owner, 2026-12-26), in whole points, a half up.</summary>
        [Theory]
        [InlineData("Mun/Flyby", "26.00", "20.00", "13.00", "7.00")] // 19.5 and 6.5
        [InlineData("Mun/Orbit", "25.00", "19.00", "13.00", "6.00")] // 18.75, 12.5 and 6.25
        [InlineData("Kerbin/Orbit", "24.00", "18.00", "12.00", "6.00")]
        public void TheLaterPlaces_GetTheirPart(string milestone, params string[] points)
        {
            RaceBoard board = new BoardFixture().Reached(Carol, milestone, Day(9)).Reached(Ana, milestone, Day(40))
                .Reached(Dan, milestone, Day(12)).Reached(Bogdan, milestone, Day(12) + 1).Board();
            string[] order = { Carol, Dan, Bogdan, Ana };
            Assert.Equal(new[] { 1, 2, 3, 4 }, order.Select(p => Cell(board, milestone, p).PlaceTaken));
            Assert.Equal(points, order.Select(p => Cell(board, milestone, p).Points.ToDisplay()));
            Assert.Equal(points, order.Select(p => board.Scores[Enumerable.Range(0, 4).Single(i => board.Players[i].PlayerId == p)].ToDisplay()));
            Assert.Equal(1, board.HeldCounts.Sum());
        }

        /// <summary>Two level behind the first share the 2nd and the 3rd place, and the next one is 4th.</summary>
        [Fact]
        public void LaterPlacesInOneSecond_ShareTheirPlaces()
        {
            RaceBoard board = new BoardFixture().Reached(Ana, "Kerbin/Orbit", 500).Reached(Bogdan, "Kerbin/Orbit", 700.2)
                .Reached(Carol, "Kerbin/Orbit", 700.8).Reached(Dan, "Kerbin/Orbit", 701).Board();
            Assert.Equal(new[] { 1, 2, 2, 4 }, new[] { Ana, Bogdan, Carol, Dan }.Select(p => Cell(board, "Kerbin/Orbit", p).PlaceTaken));
            Assert.Equal(new[] { "24.00", "15.00", "15.00", "6.00" },
                new[] { Ana, Bogdan, Carol, Dan }.Select(p => Cell(board, "Kerbin/Orbit", p).Points.ToDisplay()));
        }

        /// <summary>A rewind and an earlier flight that reached it again: both dates stay in the player's cell.</summary>
        [Fact]
        public void OnlyThePlayersEarliestDateCounts()
        {
            RaceBoard board = new BoardFixture().Reached(Ana, "Mun/Landing", Day(55)).Reached(Ana, "Mun/Splashdown", Day(31))
                .Reached(Carol, "Mun/Landing", Day(40)).Board();
            Assert.Equal("Mun/Landing: Ana @" + Text(Day(31)) + " 31.00", Held(board));
            BoardCell cell = Cell(board, "Mun/Landing", Ana);
            Assert.Equal(new[] { Day(31), Day(55) }, cell.Entries.Select(e => e.Reached.UT));
            Assert.Same(cell.Entries[0], cell.Counting);
        }

        [Fact]
        public void AMilestoneOutsideTheLadder_IsNoRow_AndOneNobodyReachedHasNoHolder()
        {
            RaceBoard board = new BoardFixture().Reached(Ana, "Mun/Rendezvous", 900).Reached(Bogdan, "Jool/Landing", 900).Board();
            Assert.Equal(116, board.Rows.Length);
            Assert.Equal("", Held(board));
            Assert.All(board.Rows, r => Assert.All(r.Cells, c => Assert.Empty(c.Entries)));
            Assert.Equal("0.00", board.Rows[0].Share.ToDisplay());
        }

        [Fact]
        public void AnUnknownLadder_HasNoBoard()
        {
            Assert.Null(new BoardFixture { Ladder = "standard-2" }.Reached(Ana, "ReachedSpace", 500).Board());
        }

        // --- what a date is worth ---

        /// <summary>T4 and its reasons: such a date is shown, holds nothing, and the next one that scores does.</summary>
        [Theory]
        [InlineData("", "no-flight")]
        [InlineData(null, "no-flight")]
        [InlineData("gone", "flight-not-listed")]
        [InlineData("early", "not-covered")]
        [InlineData("lander", null)] // inside the named flight
        [InlineData("mother", null)] // inside another flight of its mission
        public void ADateWithoutAFlightThatShowsIt_ScoresNothing(string recording, string why)
        {
            RaceBoard board = new BoardFixture()
                .Flew(Carol, "mother", "t1", 100, 400).Flew(Carol, "lander", "t1", 450, 600).Flew(Carol, "early", "t2", 0, 90)
                .Claims(Carol, "Minmus/Flyby", 500, recording).Reached(Ana, "Minmus/Flyby", 700).Board();
            BoardEntry entry = Cell(board, "Minmus/Flyby", Carol).Entries.Single();
            Assert.Equal(why, entry.Unproved);
            Assert.Equal(why == null ? ClaimStatus.None : ClaimStatus.Unverified, entry.Marks);
            Assert.Equal("Minmus/Flyby: " + (why == null ? "Carol @500" : "Ana @700") + " 29.00", Held(board));
        }

        /// <summary>T4b, and a long flight that began before a short one: the order of the starts is not the order of the ends.</summary>
        [Theory]
        [InlineData(99.1, true)]
        [InlineData(98.9, false)]
        [InlineData(400.9, true)]
        [InlineData(401.1, false)]
        [InlineData(300, true)]
        [InlineData(499.1, true)]
        [InlineData(498.9, false)]
        public void AFlightShowsADate_UpToASecondOutsideIt(double ut, bool shown)
        {
            var cover = new FlightCover(new[]
            {
                Flight("late", 500, 600), Flight("short", 150, 160), Flight("long", 100, 400),
            }, new StandingLeftover[0]);
            Assert.Equal(shown ? null : FlightCover.NotCovered,
                cover.WhyNotProved(new StandingMilestone { UT = ut, RecordingId = "short" }));
        }

        [Theory]
        [InlineData(-1)]
        [InlineData(double.NaN)]
        [InlineData(double.PositiveInfinity)]
        [InlineData(double.NegativeInfinity)]
        public void ADateNoGameHas_ScoresNothing(double ut)
        {
            RaceBoard board = new BoardFixture().Flew(Bogdan, "b", "t", double.MinValue, double.MaxValue)
                .Claims(Bogdan, "Mun/Flyby", ut, "b").Reached(Ana, "Mun/Flyby", 700).Board();
            Assert.Equal("Mun/Flyby: Ana @700 26.00", Held(board));
            Assert.Equal(ClaimStatus.BadDate, Cell(board, "Mun/Flyby", Bogdan).Entries.Single().Marks & ClaimStatus.BadDate);
        }

        /// <summary>T8 and T8b.</summary>
        [Theory]
        [InlineData(RaceFormatClass.Newer, "Ana", ClaimStatus.NotCheckedHere)]
        [InlineData(RaceFormatClass.Current, "Carol", ClaimStatus.Unverified)]
        public void AStandingOfANewerParsek_CountsAsStated(object format, string holder, object status)
        {
            BoardFixture race = new BoardFixture().Claims(Ana, "Mun/Landing", Day(31), "not-listed").Reached(Carol, "Mun/Landing", Day(40));
            race.Of(Ana).FormatClass = (RaceFormatClass)format;
            RaceBoard board = race.Board(Carol);
            Assert.Equal(holder, board.Players[Row(board, "Mun/Landing").Holders.Single()].DisplayName);
            Assert.Equal((ClaimStatus)status, Cell(board, "Mun/Landing", Ana).Entries.Single().Marks);
        }

        [Fact]
        public void ABodyThisGameLacks_IsMarked_AndStillCounts()
        {
            BoardFixture race = new BoardFixture { Bodies = new[] { "Kerbin", "Mun" } }.Reached(Ana, "ReachedSpace", 100)
                .Reached(Ana, "Mun/Flyby", 200).Reached(Ana, "Eeloo/Flyby", 300).Claims(Bogdan, "Eeloo/Orbit", 400, "x");
            race.Of(Bogdan).FormatClass = RaceFormatClass.Newer;
            RaceBoard board = race.Board();
            Assert.Equal("ReachedSpace: Ana @100 16.00; Mun/Flyby: Ana @200 26.00; Eeloo/Flyby: Ana @300 74.00; Eeloo/Orbit: Bogdan @400 71.00", Held(board));
            Assert.Equal(new[] { ClaimStatus.None, ClaimStatus.None, ClaimStatus.CannotWatchHere, ClaimStatus.CannotWatchHere | ClaimStatus.NotCheckedHere },
                board.Rows.SelectMany(r => r.Cells).SelectMany(c => c.Entries).Select(e => e.Marks));
            race.Bodies = null;
            Assert.Equal(ClaimStatus.None, Cell(race.Board(), "Eeloo/Flyby", Ana).Counting.Marks);
        }

        /// <summary>R7-04: stock's node takes a docking on the ground too, and here nothing says it was in orbit.</summary>
        [Fact]
        public void ADocking_CountsInOrbitOnly()
        {
            BoardFixture race = new BoardFixture().Reached(Bogdan, "Kerbin/Docking", 500).Reached(Ana, "Kerbin/Docking", 700).InOrbit(Ana);
            RaceBoard board = race.Board();
            Assert.Equal("Kerbin/Docking: Ana @700 5.00", Held(board));
            Assert.Equal(ClaimStatus.NotInOrbit, Cell(board, "Kerbin/Docking", Bogdan).Entries.Single().Marks);
            Assert.Null(Cell(board, "Kerbin/Docking", Bogdan).Counting);
            Assert.Equal(ClaimStatus.None, Cell(board, "Kerbin/Docking", Ana).Entries.Single().Marks);
            Assert.EndsWith(" marks='bogdan@500:not-in-orbit' later=none", TestCommandBoardReadback.LogLines(
                TestCommandBoardReadback.BuildPayload(board, null), ListHandlesKind.Board).Last());
        }

        [Fact]
        public void NoOtherRowAsksForAnOrbit()
        {
            Assert.Equal("Kerbin/Docking", string.Join(" ", LadderStandard1.Rows.Where(r => r.OnlyInOrbit).Select(r => r.Id)));
        }

        // --- one board for everybody ---

        [Fact]
        public void EveryPlayersPc_AndAnyOrderOfTheRows_GiveOneBoard()
        {
            BoardFixture race = new BoardFixture()
                .Reached(Ana, "Mun/Landing", 5000).Claims(Ana, "Mun/Splashdown", 5000, "r1").Reached(Ana, "Mun/Orbit", 4000)
                .Reached(Bogdan, "Mun/Landing", 5000.5).Reached(Bogdan, "Mun/Orbit", 4001).Claims(Bogdan, "Mun/Flyby", 9, "")
                .Reached(Carol, "Mun/Flyby", 3000).Reached(Carol, "Mun/Orbit", 3999).Reached(Dan, "ReachedSpace", 7);
            string expected = Everything(race.Board());
            Assert.Contains("Ana+Bogdan", expected);
            foreach (string local in new[] { Bogdan, Carol, Dan })
                Assert.Equal(expected, Everything(race.Board(local)));
            foreach (string player in new[] { Ana, Bogdan, Carol, Dan })
            {
                race.Of(player).Milestones.Reverse();
                race.Of(player).Recordings.Reverse();
            }
            CultureInfo before = Thread.CurrentThread.CurrentCulture;
            try
            {
                Thread.CurrentThread.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
                Assert.Equal(expected, Everything(race.Board()));
            }
            finally
            {
                Thread.CurrentThread.CurrentCulture = before;
            }
        }

        // --- the players ---

        [Fact]
        public void ThePlayers_AreTheOwnOneAndOnePerVerdict_InTheOrderOfTheirIds()
        {
            var renamed = new Standing { Look = new StandingLook { DisplayName = "Bo" }, FormatClass = RaceFormatClass.Current };
            var newer = new Standing { Look = new StandingLook { DisplayName = "Dan" }, FormatClass = RaceFormatClass.Newer };
            List<RacePlayerRecord> players = RacePlayerRecords.Build(new[]
            {
                new RivalStandingVerdict { PlayerId = "d", Outcome = RivalStandingOutcome.NewerFormat, Shared = newer },
                new RivalStandingVerdict { PlayerId = "a", Outcome = RivalStandingOutcome.Refused, Manifest = Manifest("a", "Ann") },
                new RivalStandingVerdict { PlayerId = "b", Outcome = RivalStandingOutcome.KeptPrevious, Shared = renamed, Manifest = Manifest("b", "Bob") },
                new RivalStandingVerdict { PlayerId = "e", Outcome = RivalStandingOutcome.Refused },
            }, "c", new StandingLook { DisplayName = "Me" }, null);
            Assert.Equal("a Ann False False|b Bo True True|c Me False False|d Dan True False|e  False False", string.Join("|",
                players.Select(p => p.PlayerId + " " + p.DisplayName + " " + (p.Applied != null) + " " + p.CheckedHere)));
            Assert.Equal("", Held(RaceBoard.Compute(new RaceManifest { LadderId = RaceFormat.LadderStandard1 }, players, null)));
        }

        // --- points ---

        [Fact]
        public void PointsAreWholeTwelfths()
        {
            RacePoints one = RacePoints.FromWhole(1);
            Assert.Equal(new[] { "1.00", "0.50", "0.33", "0.25" }, Enumerable.Range(1, 4).Select(n => one.Share(n).ToDisplay()));
            for (int holders = 1; holders <= 4; holders++)
                Assert.Equal(0, one.CompareTo(Enumerable.Repeat(one.Share(holders), holders).Aggregate((a, b) => a + b)));
            Assert.True(RacePoints.FromWhole(3).Share(4).CompareTo(RacePoints.FromWhole(2).Share(3)) > 0);
            foreach (int holders in new[] { 0, 5, -1 })
                Assert.Throws<ArgumentOutOfRangeException>(() => one.Share(holders));
        }

        /// <summary>Every entry with its status and what counts, then the scores.</summary>
        private static string Everything(RaceBoard board)
        {
            return Held(board) + " | " + string.Join(" ", board.Rows.SelectMany(r => r.Cells.Select((c, p) => string.Join("", c.Entries.Select(e =>
                    board.Players[p].PlayerId + ":" + e.Reached.MilestoneId + "@" + Text(e.Reached.UT) + e.Reached.RecordingId + e.Marks + (e == c.Counting ? "*" : "") + " ")))))
                + string.Join(" ", board.Scores.Select(s => s.ToDisplay())) + board.HoldersText();
        }

        private static string Text(double ut)
        {
            return ut.ToString("R", CultureInfo.InvariantCulture);
        }

        private static StandingRecording Flight(string id, double startUT, double endUT)
        {
            return new StandingRecording { Id = id, TreeId = "t", StartUT = startUT, EndUT = endUT };
        }

        private static PlayerManifest Manifest(string id, string name)
        {
            return new PlayerManifest(id, name, 0, 0, new DateTime(2026, 12, 22, 0, 0, 0, DateTimeKind.Utc));
        }
    }
}
