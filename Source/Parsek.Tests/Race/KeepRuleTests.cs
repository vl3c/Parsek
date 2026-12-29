using System;
using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests.Race
{
    /// <summary>Which shared files of a player are kept (multiplayer R3E-21; design 6.3, "What is kept").</summary>
    public class KeepRuleTests
    {
        private static readonly DateTime Start = new DateTime(2026, 12, 1, 20, 0, 0, DateTimeKind.Utc);

        private readonly SortedDictionary<int, Standing> all = new SortedDictionary<int, Standing>();

        /// <summary>One a day, each with the one flight as it was then.</summary>
        private void Share(int from, int to)
        {
            for (int seq = from; seq <= to; seq++)
            {
                var s = new Standing { Seq = seq, ExportedRealTime = Start.AddDays(seq) };
                s.Recordings.Add(new StandingRecording { Id = "a", Prec = Hash(seq), Ghost = Hash(1000 + seq) });
                s.Trees.Add(new StandingTree { Id = "t", Hash = Hash(2000 + seq) });
                all[seq] = s;
            }
        }

        private static string Hash(int n)
        {
            return n.ToString("x16");
        }

        private static StandingMilestone Date(string id, int since)
        {
            return new StandingMilestone { MilestoneId = id, UT = 5, RecordingId = "a", Since = since };
        }

        private KeepRule Rule(DateTime? end = null, params int[] unread)
        {
            int last = KeepRule.LastBeforeEnd(all.Select(s => new KeyValuePair<int, DateTime>(s.Key, s.Value.ExportedRealTime)), end);
            return RaceFinals.Keep(all.Keys, last, seq => unread.Contains(seq) ? null : all[seq]);
        }

        private static int[] Standings(KeepRule rule)
        {
            return rule.Names.Where(n => n.EndsWith(".pstd")).Select(n => int.Parse(n.Substring(0, 6))).OrderBy(n => n).ToArray();
        }

        /// <summary>The numbers of the standings whose own files are kept, each with all three of them.</summary>
        private int[] WithFiles(KeepRule rule)
        {
            int[] found = all.Keys.Where(seq => rule.Names.Contains("a." + Hash(seq) + ".prec")).ToArray();
            foreach (int seq in all.Keys)
            {
                Assert.Equal(found.Contains(seq), rule.Names.Contains("a." + Hash(1000 + seq) + "_ghost.craft"));
                Assert.Equal(found.Contains(seq), rule.Names.Contains("t." + Hash(2000 + seq) + ".cfg"));
            }
            return found;
        }

        [Fact]
        public void TheLastTwentyAreKept_AndTheFilesOfTheLastThree()
        {
            Share(1, 20);
            Assert.Equal(Enumerable.Range(1, 20), Standings(Rule()));
            Share(21, 25);
            Assert.Equal(Enumerable.Range(6, 20), Standings(Rule()));
            Assert.Equal(new[] { 23, 24, 25 }, WithFiles(Rule()));
        }

        [Fact]
        public void AnyGapInTheNumbers_CountsForNothing()
        {
            Share(1, 5);
            Share(100, 118);
            Assert.Equal(new[] { 5 }.Concat(Enumerable.Range(100, 19)), Standings(Rule()));
        }

        /// <summary>A date of the newest standing alone: one that only an older standing lists was taken back.</summary>
        [Fact]
        public void TheStandingInWhichADateFirstAppeared_IsKept_WhileTheNewestListsIt()
        {
            Share(1, 30);
            all[30].Milestones.Add(Date("Mun", 2));
            all[29].Milestones.Add(Date("Mun", 2));
            all[29].Milestones.Add(Date("Duna", 4));
            Assert.Equal(new[] { 2 }.Concat(Enumerable.Range(11, 20)), Standings(Rule()));
            Assert.Equal(new[] { 28, 29, 30 }, WithFiles(Rule()));
        }

        [Fact]
        public void TheLastOneBeforeTheEnd_IsKept_WithItsFiles_AndTheFirstOnesOfItsDates()
        {
            Share(1, 40);
            all[10].Milestones.Add(Date("Mun", 3));
            DateTime end = all[10].ExportedRealTime.AddHours(1);
            Assert.Equal(new[] { 3, 10 }.Concat(Enumerable.Range(21, 20)), Standings(Rule(end)));
            Assert.Equal(new[] { 10, 38, 39, 40 }, WithFiles(Rule(end)));
        }

        /// <summary>The numbers say which one is later, not the stamps: a clock can be set back.</summary>
        [Fact]
        public void TheLastOneBeforeTheEnd_IsTheOneWithTheHighestNumber()
        {
            Share(1, 40);
            DateTime end = all[10].ExportedRealTime.AddSeconds(1);
            Assert.Contains(10, Standings(Rule(end)));
            all[14].ExportedRealTime = all[2].ExportedRealTime;
            Assert.Equal(new[] { 14 }.Concat(Enumerable.Range(21, 20)), Standings(Rule(end)));
        }

        [Fact]
        public void AStampEqualToTheEnd_IsAfterIt()
        {
            Share(1, 40);
            Assert.Contains(9, Standings(Rule(all[10].ExportedRealTime)));
            Assert.DoesNotContain(10, Standings(Rule(all[10].ExportedRealTime)));
        }

        [Fact]
        public void BeforeTheEnd_AndWithNone_NothingMoreIsKept()
        {
            Share(1, 30);
            Assert.Equal(Enumerable.Range(11, 20), Standings(Rule(Start.AddYears(1))));
            Assert.Equal(Enumerable.Range(11, 20), Standings(Rule(Start.AddYears(-1))));
        }

        [Fact]
        public void WhereOneThatDecidesDoesNotRead_NothingIsKnown()
        {
            Share(1, 40);
            DateTime end = all[10].ExportedRealTime.AddSeconds(1);
            Assert.Null(Rule(end, 40));
            Assert.Null(Rule(end, 38));
            Assert.Null(Rule(end, 10));
            Assert.NotNull(Rule(end, 37, 9));
        }

        [Theory]
        [InlineData("000007.pstd", true)]
        [InlineData("a.0123456789abcdef.prec", true)]
        [InlineData("t.0123456789abcdef.cfg.parsek-part", true)]
        [InlineData("000007 (1).pstd", false)]
        [InlineData("notes.txt", false)]
        [InlineData(".parsek-part", false)]
        [InlineData("trees", false)]
        public void OnlyFilesOfTheExchange_AreParseksToDelete(string name, bool ours)
        {
            Assert.Equal(ours, KeepRule.IsOurs(name, out _));
        }
    }
}
