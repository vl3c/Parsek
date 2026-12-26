using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;
using static Parsek.Tests.Race.BoardFixture;

namespace Parsek.Tests.Race
{
    /// <summary>The end date and the final board (multiplayer R6-03, design 7.10).</summary>
    public class RaceFinalTests
    {
        private const string Landing = "Mun/Landing", Flyby = "Minmus/Flyby", Orbit = "Kerbin/Orbit";
        private static readonly DateTime End = new DateTime(2027, 1, 10, 20, 0, 0, DateTimeKind.Utc);

        private readonly SortedDictionary<string, List<Standing>> shares = new SortedDictionary<string, List<Standing>>(StringComparer.Ordinal);
        private readonly RaceManifest race = new RaceManifest { LadderId = RaceFormat.LadderStandard1, EndRealTime = End };
        private readonly Dictionary<string, WitnessLog> seen = new Dictionary<string, WitnessLog>();
        private DateTime now = End.AddDays(3);

        /// <summary>A standing with these dates, all shown by one long flight.</summary>
        /// <param name="hours">Its stamp, counted from the end.</param>
        private Standing Share(string player, int seq, double hours, params StandingMilestone[] dates)
        {
            var standing = new Standing
            {
                PlayerId = player, Seq = seq, FormatClass = RaceFormatClass.Current, ExportedRealTime = End.AddHours(hours),
                Look = new StandingLook { DisplayName = player },
            };
            standing.Recordings.Add(new StandingRecording { Id = "f", TreeId = "f", StartUT = 0, EndUT = Day(400) });
            standing.Milestones.AddRange(dates);
            if (!shares.ContainsKey(player))
            {
                shares[player] = new List<Standing>();
                seen[player] = new WitnessLog();
            }
            shares[player].Add(standing);
            return standing;
        }

        private static StandingMilestone On(string milestone, int day, int since)
        {
            return new StandingMilestone { MilestoneId = milestone, UT = Day(day), RecordingId = "f", Since = since };
        }

        private List<RacePlayerRecord> Players()
        {
            var verdicts = new List<RivalStandingVerdict>();
            foreach (KeyValuePair<string, List<Standing>> player in shares)
            {
                List<Standing> all = player.Value;
                int last = KeepRule.LastBeforeEnd(all.Select(s => new KeyValuePair<int, DateTime>(s.Seq, s.ExportedRealTime)), race.EndRealTime);
                verdicts.Add(new RivalStandingVerdict
                {
                    PlayerId = player.Key, Shared = all.OrderBy(s => s.Seq).Last(), BeforeEnd = all.Find(s => s.Seq == last),
                    Kept = seq => all.Find(s => s.Seq == seq),
                    SeenFrom = seq => seen[player.Key].FirstSeen(seq, last),
                });
            }
            RivalStandingVerdict own = verdicts[0];
            return RacePlayerRecords.Build(verdicts.Skip(1), own.PlayerId, own.Shared.Look, own.Shared, own.BeforeEnd, own.Kept);
        }

        private RaceFinal Final()
        {
            return RaceFinal.Compute(race, Players(), null, now);
        }

        private RaceBoard Present()
        {
            RaceBoard board = RaceBoard.Compute(race, Players(), null);
            RaceFinal.NoteShares(board, End);
            return board;
        }

        private string Winners()
        {
            RaceFinal final = Final();
            return string.Join("+", final.Winners.Select(p => final.Board.Players[p].PlayerId));
        }

        [Fact]
        public void T9_AStandingFromBeforeTheEnd_StillCounts_WhenItArrivesAfterIt()
        {
            Share(Ana, 7, -24, On(Landing, 31, 7));
            Share(Bogdan, 8, -48);
            Share(Bogdan, 10, 24, On(Landing, 20, 10));
            Assert.Equal(Landing + ": ana @" + Day(31) + " 31.00", Held(Final().Board));
            Assert.Equal(Ana, Winners());
            Assert.Equal(ClaimStatus.AfterTheEnd, Cell(Present(), Landing, Bogdan).Entries.Single().Marks);
            Assert.Equal(1, Present().CountOf(ClaimStatus.AfterTheEnd));
            Assert.Contains(Bogdan, Held(Present()));

            Share(Bogdan, 9, -1.0 / 6, On(Landing, 28, 9));
            Assert.Contains(Bogdan + " @" + Day(28), Held(Final().Board));
            Assert.Equal(Bogdan, Winners());
            Assert.Equal("winners=bogdan cutoffs=ana:7,bogdan:9", Final().Describe());
        }

        /// <summary>This PC took the player's standing so many hours after the end.</summary>
        private void Took(string player, int seq, double hours)
        {
            seen[player].See(seq, new SeenStanding { FirstSeenUtc = End.AddHours(hours) });
        }

        private ClaimStatus MarksOf(string player, string milestone)
        {
            RaceBoard final = Final().Board;
            ClaimStatus marks = Cell(final, milestone, player).Entries.Single().Marks;
            // The board of now says the same of a date that counts.
            Assert.Equal(marks, Cell(Present(), milestone, player).Entries.Single().Marks);
            return marks;
        }

        [Theory]
        [InlineData(-3, false)]
        [InlineData(1, false)]
        [InlineData(1.01, true)]
        [InlineData(24, true)]
        public void T9_WhatGotHereLongAfterTheEnd_IsMarked_AndCounts(double hours, bool isLate)
        {
            Share(Ana, 7, -24, On(Landing, 31, 7));
            Share(Bogdan, 9, -1.0 / 6, On(Landing, 28, 9));
            Took(Bogdan, 9, hours);
            Assert.Equal(isLate ? ClaimStatus.ArrivedLate : ClaimStatus.None, MarksOf(Bogdan, Landing));
            Assert.Equal(Bogdan, Winners());
        }

        [Fact]
        public void OnlyWhatWasNewInTheLateStanding_IsMarked()
        {
            Share(Ana, 1, -100);
            Share(Bogdan, 4, -90, On(Orbit, 3, 4));
            Share(Bogdan, 6, -2, On(Orbit, 3, 4), On(Flyby, 9, 5), On(Landing, 28, 6));
            Share(Bogdan, 7, 5, On(Orbit, 3, 4), On(Flyby, 9, 5), On(Landing, 28, 6));
            // Number 5 was never seen here: its date came with the one after it.
            Took(Bogdan, 4, -80);
            Took(Bogdan, 6, 30);
            Took(Bogdan, 7, 31);
            Assert.Equal(ClaimStatus.None, MarksOf(Bogdan, Orbit));
            Assert.Equal(ClaimStatus.ArrivedLate, MarksOf(Bogdan, Flyby));
            Assert.Equal(ClaimStatus.ArrivedLate, MarksOf(Bogdan, Landing));
        }

        [Fact]
        public void WhenNobodyKnowsWhenItCame_AndForTheOwnPlayer_NothingIsSaid()
        {
            Share(Ana, 1, -5, On(Landing, 20, 1));
            Share(Bogdan, 1, -5, On(Landing, 28, 1));
            Took(Ana, 1, 50);
            Assert.Equal(ClaimStatus.None, MarksOf(Ana, Landing));
            Assert.Equal(ClaimStatus.None, MarksOf(Bogdan, Landing));
        }

        [Fact]
        public void NoRetakes_OnTheFinalBoard_GoesByTheStandingsThatCount()
        {
            race.NoRetakes = true;
            Share(Ana, 1, -100, On(Landing, 40, 1));
            Share(Bogdan, 5, -50, On(Landing, 31, 5)).Seen[Ana] = 1;
            Assert.Equal(Ana, Winners());
            Share(Ana, 2, 5);
            Assert.Equal(Ana, Winners());
            Assert.Contains(Bogdan, Held(Present()));
        }

        [Fact]
        public void WhoHasNothingFromBeforeTheEnd_IsNotOnTheFinalBoard()
        {
            Share(Ana, 1, -5, On(Flyby, 9, 1));
            Share(Carol, 1, 5, On(Flyby, 8, 1), On(Orbit, 2, 1));
            Assert.Equal(new[] { Ana }, Final().Board.Players.Select(p => p.PlayerId));
            Assert.All(Cell(Present(), Orbit, Carol).Entries, e => Assert.Equal(ClaimStatus.AfterTheEnd, e.Marks));
        }

        [Fact]
        public void EverybodyWithTheMostPoints_Wins_ToTheTwelfth()
        {
            Share(Ana, 1, -5, On(Landing, 9, 1), On(Orbit, 3, 1));
            Share(Bogdan, 1, -5, On(Landing, 9, 1), On(Orbit, 3, 1));
            Share(Carol, 1, -5, On(Landing, 9, 1), On(Orbit, 3, 1));
            Share(Dan, 1, -5);
            Assert.Equal("ana+bogdan+carol", Winners());
            shares[Carol][0].Milestones.RemoveAt(1);
            Assert.Equal("ana+bogdan", Winners());
        }

        [Fact]
        public void WhereNobodyHoldsAFirst_NobodyWins()
        {
            Share(Ana, 1, -5);
            Share(Bogdan, 1, -5);
            Assert.Empty(Final().Winners);
            Assert.StartsWith("winners=none ", Final().Describe());
        }

        [Fact]
        public void AStampEqualToTheEnd_IsAfterIt()
        {
            Share(Ana, 1, -5, On(Flyby, 9, 1));
            Share(Ana, 2, 0, On(Flyby, 9, 1), On(Landing, 12, 2));
            Assert.DoesNotContain(Landing, Held(Final().Board));
            Assert.Equal(ClaimStatus.AfterTheEnd, Cell(Present(), Landing, Ana).Entries.Single().Marks);
            Assert.Equal(ClaimStatus.None, Cell(Present(), Flyby, Ana).Entries.Single().Marks);
        }

        /// <summary>A PC's clock that was wrong on one evening: the numbers say what came first.</summary>
        [Fact]
        public void TheShareNumbersDecide_NotTheStamps()
        {
            Share(Ana, 1, -50, On(Flyby, 9, 1));
            Share(Ana, 2, 9999, On(Flyby, 9, 1), On(Orbit, 3, 2));
            Share(Ana, 3, -30, On(Flyby, 9, 1), On(Orbit, 3, 2));
            Assert.Contains(Orbit, Held(Final().Board));
            Assert.Equal(0, Present().CountOf(ClaimStatus.AfterTheEnd));
        }

        [Fact]
        public void WhileTheRaceGoesOn_AndWithoutAnEnd_ThereIsNoFinalBoard()
        {
            Share(Ana, 1, -5, On(Flyby, 9, 1));
            now = End.AddSeconds(-1);
            Assert.Null(Final());
            now = End;
            Assert.NotNull(Final());
            race.EndRealTime = null;
            Assert.Null(Final());
        }
    }
}
