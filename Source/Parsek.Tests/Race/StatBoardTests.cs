using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;
using static Parsek.Tests.Race.BoardFixture;

namespace Parsek.Tests.Race
{
    /// <summary>Who holds which record, of the players' numbers as their standings have them (multiplayer R9-02; design 7.13).</summary>
    public class StatBoardTests
    {
        private static StatEntry Entry(string id, StatBest best, string group = StatGroups.Explored)
        {
            return new StatEntry(id, best == StatBest.None ? StatTab.Statistics : StatTab.Records, group, id, StatUnit.Count, best, 1, "Made up.", facts => null);
        }

        private static readonly StatEntry[] Table =
        {
            Entry("total", StatBest.None), Entry("high", StatBest.Most), Entry("low", StatBest.Least), Entry("worst", StatBest.Most, StatGroups.HallOfShame),
            new StatEntry("peak", StatTab.Records, w => w.HasGround && w.HasAir, "Peak", StatUnit.Distance, StatBest.Most, 1, "Made up.", (facts, world) => null),
        };

        /// <summary>Each player with one flight, from second 100 to 1000, that is named after him.</summary>
        private static BoardFixture Race(params string[] players)
        {
            var race = new BoardFixture();
            foreach (string player in players.DefaultIfEmpty(Ana).Concat(new[] { Bogdan, Carol }).Distinct())
                race.Flew(player, player + "1", "t-" + player, 100, 1000);
            return race;
        }

        private static BoardFixture Holds(BoardFixture race, string player, string id, double value, double ut = 500, int rule = 1)
        {
            return race.Has(player, id, value, ut, player + "1", rule);
        }

        private static StatCell Cell(StatBoard board, string rowId, string player)
        {
            return board.Lines.Single(l => l.RowId == rowId).Cells[Array.IndexOf(board.PlayerIds, player)];
        }

        // ------------------------------------------------------------------ the better one

        [Theory]
        [InlineData("high", 7, 500, 9, 600, "high=bogdan@9")]
        [InlineData("low", 7, 500, 9, 400, "low=ana@7")]
        [InlineData("high", -7, 500, -9, 500, "high=ana@-7")]
        [InlineData("high", 7, 500, 7, 400, "high=bogdan@7")] // the same number, and earlier
        [InlineData("high", 7, 500.9, 7, 500.1, "high=ana,bogdan@7")] // in one second both hold it
        [InlineData("high", 7, 500.9, 7, 501.0, "high=ana@7")]
        [InlineData("peak/Duna", 7, 500, 9, 500, "peak/Duna=bogdan@9")]
        public void TheBestHoldsIt_AndOfEqualOnesTheEarliest(string id, double ana, double anaUT, double bogdan, double bogdanUT, string held)
        {
            BoardFixture race = Holds(Holds(Race(), Ana, id, ana, anaUT), Bogdan, id, bogdan, bogdanUT);
            Assert.Equal(held, race.Stats(Ana, Table).HoldersText());
            Assert.Equal(held, race.Stats(Bogdan, Table).HoldersText());
        }

        [Fact]
        public void RecordsHeld_AreCounted_WithoutTheHallOfShame()
        {
            BoardFixture race = Race().Has(Ana, "total", 3).Has(Bogdan, "total", 30);
            Holds(Holds(race, Ana, "high", 5), Bogdan, "high", 5);
            Holds(Holds(race, Ana, "low", 5), Bogdan, "low", 6);
            Holds(Holds(race, Carol, "worst", 80), Ana, "worst", 9);
            Holds(race, Carol, "peak/Eve", 1);
            StatBoard board = race.Stats(Ana, Table);
            Assert.Equal("high=ana,bogdan@5 low=ana@5 worst=carol@80 peak/Eve=carol@1", board.HoldersText());
            Assert.Equal(new[] { Ana, Bogdan, Carol }, board.PlayerIds);
            Assert.Equal(new[] { 2, 1, 1 }, board.HeldCounts);
            // Nobody holds a total, and everybody's stands there.
            Assert.Empty(board.Lines[0].Holders);
            Assert.Equal(new double?[] { 3, 30, null }, board.Lines[0].Cells.Select(c => c?.Shared.Value));
            Assert.Equal("Records compared: players=3 lines=8 numbers=9 notCounting=0 olderRule=0 held " + board.HoldersText(), board.Describe());
        }

        /// <summary>One line for each world the entry takes, from the sun outward, with a number in it or not.</summary>
        [Fact]
        public void TheLines_FollowTheTableAndTheWorlds()
        {
            StatBoard board = Race().Stats(Ana, Table);
            Assert.Equal(new[] { "total", "high", "low", "worst", "peak/Eve", "peak/Kerbin", "peak/Duna", "peak/Laythe" }, board.Lines.Select(l => l.RowId).Take(8));
            Assert.Equal("Records compared: players=3 lines=" + board.Lines.Count + " numbers=0 notCounting=0 olderRule=0 held none", board.Describe());
            Assert.Equal(StatTable.Entries.Where(e => !e.HasMany).Select(e => e.Id), Race().Stats().Lines.Where(l => l.Name == null).Select(l => l.Entry.Id));
        }

        /// <summary>"5 of 16": the game's own planet list says how many there are.</summary>
        [Fact]
        public void WhatHasAnEnd_SaysItsNumber()
        {
            Assert.Equal(new[] { "worlds-visited 16", "worlds-landed 14", "anomalies 42" },
                Race().Stats().Lines.Where(l => l.OutOf > 0).Select(l => l.RowId + " " + l.OutOf));
        }

        /// <summary>Of a player without a counted flight nobody can say that they never did a thing.</summary>
        [Fact]
        public void WhoseFlightsAreCounted_IsKnown()
        {
            BoardFixture race = Race().Has(Ana, "landings", 0).Has(Bogdan, "launches", 3);
            StatBoard board = Holds(race, Bogdan, "peak/Duna", 9).Stats();
            Assert.Equal(new[] { true, false, false }, board.FlightsCounted);
        }

        // ------------------------------------------------------------------ what counts

        /// <summary>Ana's 9 is the best number and does not count, so Bogdan holds it with his 5.</summary>
        [Theory]
        [InlineData("the flight is not there", ClaimStatus.Unverified)]
        [InlineData("no flight", ClaimStatus.Unverified)]
        [InlineData("the date is after the flight", ClaimStatus.Unverified)]
        [InlineData("no date", ClaimStatus.BadDate)]
        [InlineData("a tool", ClaimStatus.ToolMarked)]
        [InlineData("a part that does not count", ClaimStatus.UncountedParts)]
        [InlineData("after a save mark", ClaimStatus.AfterSaveMark)]
        public void ARecordThatDoesNotScore_HoldsNothing(string why, object mark)
        {
            BoardFixture race = Holds(Race(), Bogdan, "high", 5);
            string flight = why == "no flight" ? null : why == "the flight is not there" ? "gone" : "ana1";
            race.Has(Ana, "high", 9, why == "no date" ? double.NaN : why == "the date is after the flight" ? 1002 : 500, flight);
            StandingRecording flown = race.Of(Ana).Recordings[0];
            if (why == "a tool")
                race.With(Ana, ToolKind.GravityHack, 400);
            if (why == "a part that does not count")
                flown.Uncounted.Add(new StandingMark { MarkKind = "mod-part", Detail = "x", UT = 400 });
            if (why == "after a save mark")
                race.Of(Ana).SaveMarks.Add(new StandingMark { MarkKind = "k", Detail = "d", UT = 400 });
            foreach (string pc in new[] { Ana, Bogdan })
            {
                StatBoard board = race.Stats(pc, Table);
                Assert.Equal("high=bogdan@5", board.HoldersText());
                StatCell cell = Cell(board, "high", Ana);
                Assert.False(cell.Counts);
                Assert.Equal((ClaimStatus)mark, cell.Claim.Marks & (ClaimStatus)mark);
                Assert.Contains(" notCounting=1 ", board.Describe());
            }
        }

        /// <summary>The same flight before its mark: what was flown until then still counts, as of the milestones.</summary>
        [Fact]
        public void BeforeTheMark_ItCounts()
        {
            BoardFixture race = Holds(Holds(Race(), Bogdan, "high", 5), Ana, "high", 9, 399);
            race.With(Ana, ToolKind.GravityHack, 400);
            race.Of(Ana).Recordings[0].Uncounted.Add(new StandingMark { MarkKind = "mod-part", Detail = "x", UT = 400 });
            race.Of(Ana).SaveMarks.Add(new StandingMark { MarkKind = "k", Detail = "d", UT = 400 });
            race.Of(Ana).Game.ContentDiffers = RaceDisclosure.DiffersInParts;
            Assert.Equal("high=ana@9", race.Stats(Ana, Table).HoldersText());
        }

        /// <summary>As of a milestone: a game with other physics is told beside the player's name, and no date of it is refused.</summary>
        [Fact]
        public void OfAnotherGame_ARecordCountsAsAMilestoneDoes()
        {
            BoardFixture race = Holds(Holds(Race(), Bogdan, "high", 5), Ana, "high", 9).Claims(Ana, "Mun/Landing", 500, "ana1");
            race.Of(Ana).Game.ContentDiffers = RaceDisclosure.DiffersInPhysics;
            Assert.True(RaceDisclosure.Of(race.Of(Ana), race.Race()).HasOtherGame);
            Assert.Equal("high=ana@9", race.Stats(Bogdan, Table).HoldersText());
            Assert.Contains("Mun/Landing=" + Ana, race.Board().HoldersText());
        }

        [Fact]
        public void TheStandingOfANewerParsek_CountsAsStated()
        {
            BoardFixture race = Holds(Race(), Bogdan, "high", 5).Has(Ana, "high", 9, 500, "not-listed");
            race.Of(Ana).FormatClass = RaceFormatClass.Newer;
            StatBoard board = race.Stats(Bogdan, Table);
            Assert.Equal("high=ana@9", board.HoldersText());
            Assert.Equal(ClaimStatus.NotCheckedHere, Cell(board, "high", Ana).Claim.Marks);
        }

        // ------------------------------------------------------------------ unlike versions of Parsek

        /// <summary>The newer rule competes, whoever has it and whoever looks, and a row by it that does not count does not shut the others out.</summary>
        [Theory]
        [InlineData(1, 2, true, "high=bogdan@5", true, false)]
        [InlineData(2, 1, true, "high=ana@9", false, true)]
        [InlineData(2, 2, true, "high=ana@9", false, false)]
        [InlineData(1, 2, false, "high=ana@9", false, false)]
        public void OfUnlikeRules_TheNewestCompetes_OnEveryPc(int anaRule, int bogdanRule, bool bogdanCounts, string held, bool anaIsOlder, bool bogdanIsOlder)
        {
            BoardFixture race = Holds(Race(), Ana, "high", 9, rule: anaRule);
            race.Has(Bogdan, "high", 5, 500, bogdanCounts ? "bogdan1" : "gone", bogdanRule);
            foreach (string pc in new[] { Ana, Bogdan, Carol })
            {
                StatBoard board = race.Stats(pc, Table);
                Assert.Equal(held, board.HoldersText());
                Assert.Equal(new[] { anaIsOlder, bogdanIsOlder }, new[] { Ana, Bogdan }.Select(p => Cell(board, "high", p).HasOlderRule));
            }
        }

        [Fact]
        public void ATotalByAnOlderRule_SaysSo()
        {
            StatBoard board = Race().Has(Ana, "total", 9).Has(Bogdan, "total", 5, rule: 2).Stats(Ana, Table);
            Assert.True(Cell(board, "total", Ana).HasOlderRule);
            Assert.False(Cell(board, "total", Bogdan).HasOlderRule);
        }

        /// <summary>A number of an entry that this build lacks is in the standing and on no line.</summary>
        [Fact]
        public void AnUnknownEntry_IsNoLine()
        {
            StatBoard board = Holds(Holds(Race(), Ana, "of-a-later-parsek", 9), Ana, "peak/NoSuchWorld", 9).Stats(Bogdan, Table);
            Assert.Equal("", board.HoldersText());
            Assert.All(board.Lines, l => Assert.All(l.Cells, Assert.Null));
        }

        // ------------------------------------------------------------------ rows that come with what the players did

        /// <summary>A line for each name that any player has, whoever looks.</summary>
        [Fact]
        public void AnEntryWithNames_HasALineForEachThatAPlayerHas()
        {
            BoardFixture race = Holds(Holds(Holds(Race(), Ana, "supply/Ore", 40), Bogdan, "supply/Ore", 50), Carol, "supply/Kerosene (RP-1)", 7);
            Holds(race, Ana, "supply/parts", 3);
            foreach (string pc in new[] { Ana, Bogdan, Carol })
            {
                StatBoard board = race.Stats(pc);
                StatLine[] lines = board.Lines.Where(l => l.Entry.Id == "supply").ToArray();
                Assert.Equal(new[] { "Kerosene (RP-1)", "Ore", "parts" }, lines.Select(l => l.Title));
                Assert.All(lines, l => Assert.Null(l.World));
                Assert.Equal("supply/Kerosene (RP-1)=carol@7 supply/Ore=bogdan@50 supply/parts=ana@3", board.HoldersText());
                Assert.Equal(new[] { 1, 1, 1 }, board.HeldCounts);
            }
            Assert.DoesNotContain(Race().Stats().Lines, l => l.Entry.Id == "supply");
        }

        /// <summary>It has a date and the first one is the best, and it is no record.</summary>
        [Fact]
        public void AMilestone_IsHeldByTheFirst_AndIsInNoCountOfRecords()
        {
            BoardFixture race = Holds(Holds(Race(), Ana, "supply-flight", 700, 700), Bogdan, "supply-flight", 600, 600.4);
            StatBoard board = race.Stats();
            Assert.Equal("supply-flight=bogdan@600", board.HoldersText());
            Assert.Equal(new[] { 0, 0, 0 }, board.HeldCounts);
        }

        // ------------------------------------------------------------------ when it is worked out

        [Fact]
        public void TheSameStandings_AreNotComparedAgain()
        {
            BoardFixture race = Holds(Race(), Ana, "most-anomalies", 9);
            RaceManifest rules = race.Race();
            StatBoard first = StatBoard.Next(null, rules, race.Records());
            Assert.Equal("most-anomalies=ana@9", first.HoldersText());
            Assert.Same(first, StatBoard.Next(first, rules, race.Records()));

            List<RacePlayerRecord> players = race.Records();
            players[1].Applied = Holds(Race(), Bogdan, "most-anomalies", 10).Of(Bogdan);
            StatBoard next = StatBoard.Next(first, rules, players);
            Assert.Equal("most-anomalies=bogdan@10", next.HoldersText());
            Assert.NotSame(next, StatBoard.Next(next, race.Race(), players));
            // A player who has shared nothing yet.
            players[1].Applied = null;
            Assert.Equal("most-anomalies=ana@9", StatBoard.Next(next, rules, players).HoldersText());
        }

        [Fact]
        public void RowsThatDidNotRead_AreNamedForTheLog()
        {
            BoardFixture race = Race();
            race.Of(Bogdan).StatsPassedOver.AddRange(new[] { "bad-number:v", "bad-number:v", "unsafe-id:id" });
            Assert.Equal("numbers passed over: player=bogdan count=3 reasons=bad-number:v,unsafe-id:id", Assert.Single(race.Stats().PassedOver()));
        }
    }
}
