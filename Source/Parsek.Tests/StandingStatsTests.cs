using System;
using System.Globalization;
using System.Linq;
using Parsek.Tests.Generators;
using Xunit;
using static Parsek.Tests.Generators.StandingBuilder;

namespace Parsek.Tests
{
    /// <summary>The block STATS of a standing (multiplayer R9-02; design 6.1): a row of it is never worth the flights beside it.</summary>
    public class StandingStatsTests
    {
        private static Standing Read(byte[] bytes)
        {
            Standing standing;
            string reason;
            Assert.True(StandingCodec.TryRead(bytes, out standing, out reason), reason);
            return standing;
        }

        /// <summary>A standing made by hand with these rows: id, rule, value, date, flight; a part that is not given is not written.</summary>
        private static Standing With(params string[] rows)
        {
            ConfigNode file = Node();
            ConfigNode block = file.GetNode("STANDING").AddNode("STATS");
            string[] keys = { "id", "r", "v", "ut", "recordingId" };
            foreach (string row in rows)
            {
                ConfigNode node = block.AddNode("S");
                string[] values = row.Split('|');
                for (int i = 0; i < values.Length; i++)
                {
                    if (values[i] != "-")
                        node.AddValue(keys[i], values[i]);
                }
            }
            return Read(Bytes(file));
        }

        private static string Text(Standing s)
        {
            return string.Join(" ", s.Stats.Select(r => string.Join("|", r.Id, r.RuleNumber.ToString(CultureInfo.InvariantCulture),
                r.Value.ToString("R", CultureInfo.InvariantCulture), double.IsNaN(r.UT) ? "-" : r.UT.ToString("R", CultureInfo.InvariantCulture), r.RecordingId ?? "-")));
        }

        private static StandingStat Row(string id, double value, double ut = double.NaN, string flight = null, int rule = 1)
        {
            return new StandingStat { Id = id, RuleNumber = rule, Value = value, UT = ut, RecordingId = flight };
        }

        [Fact]
        public void Numbers_ComeBack_InEveryCulture()
        {
            Standing s = Read(Bytes(Node()));
            Assert.Empty(s.Stats);
            s.Stats.AddRange(new[] { Row("launches", 12), Row("peak/Mun", 0.1 + 0.2, 33123456.2, RecId(1), 2), Row("peak/Minmus 2", -6620, 5, RecId(9)), Row("supply/Kerosene (RP-1)", 7, 9, RecId(9)),
                Row("of-a-later-parsek", 1e15, 7) });
            string text = Text(s);
            StandingDigestTests.UnderOddCulture(() =>
            {
                Standing back = Read(StandingCodec.Write(s, 1));
                Assert.Equal(text, Text(back));
                Assert.Empty(back.StatsPassedOver);
                Assert.Equal(StandingCodec.Write(s, 1), StandingCodec.Write(back, 1));
            });
        }

        [Fact]
        public void ANumberIsNews_AndNoneIsNoBlock()
        {
            Standing s = Read(Bytes(Node()));
            byte[] without = StandingCodec.Write(s, 1);
            Assert.DoesNotContain("STATS", System.Text.Encoding.UTF8.GetString(without));
            string digest = StandingCodec.Digest(s);
            s.Stats.Add(Row("launches", 1));
            string one = StandingCodec.Digest(s);
            s.Stats[0] = Row("launches", 2);
            string two = StandingCodec.Digest(s);
            s.Stats[0] = Row("launches", 2, rule: 2);
            Assert.Equal(4, new[] { digest, one, two, StandingCodec.Digest(s) }.Distinct().Count());
        }

        /// <summary>An entry that a rival's doing changes too would have the PCs answer each other for ever.</summary>
        [Fact]
        public void WhatIsNoNews_IsInTheFileAlone()
        {
            var node = new ConfigNode();
            var rows = new[] { Row("launches", 1), Row("lead-days", 9) };
            StandingCodec.AddStats(node, rows, null);
            Assert.Equal(new[] { "launches", "lead-days" }, node.GetNode("STATS").GetNodes("S").Select(r => r.GetValue("id")));
            node = new ConfigNode();
            StandingCodec.AddStats(node, rows, id => id == "lead-days");
            Assert.Equal("launches", Assert.Single(node.GetNode("STATS").GetNodes("S")).GetValue("id"));
            node = new ConfigNode();
            StandingCodec.AddStats(node, rows.Skip(1), id => id == "lead-days");
            Assert.Equal(0, node.nodes.Count);
            foreach (StatEntry entry in StatTable.Entries)
                Assert.Equal(entry.ChangesWithRivals, StatTable.IsNoNews(entry.RowId(entry.HasMany ? "Mun" : null)));
        }

        /// <summary>One bad row costs itself: the good one beside it and the flights stay.</summary>
        [Theory]
        [InlineData("-|1|5", "missing:id")]
        [InlineData("|1|5", "missing:id")]
        [InlineData("Peak|1|5", "unsafe-id:id")]
        [InlineData("../peak|1|5", "unsafe-id:id")]
        [InlineData("/Mun|1|5", "unsafe-id:id")]
        [InlineData("peak/|1|5", "unsafe-id:id")]
        [InlineData("peak|-|5", "missing:r")]
        [InlineData("peak|0|5", "bad-value:r")]
        [InlineData("peak|10000|5", "bad-value:r")]
        [InlineData("peak|1.5|5", "bad-value:r")]
        [InlineData("peak|1|-", "missing:v")]
        [InlineData("peak|1|NaN", "bad-number:v")]
        [InlineData("peak|1|Infinity", "bad-number:v")]
        [InlineData("peak|1|1e999", "bad-value:v")]
        [InlineData("peak|1|1.1e15", "bad-value:v")]
        [InlineData("peak|1|-1.1e15", "bad-value:v")]
        [InlineData("peak|1|12,5", "bad-value:v")]
        [InlineData("peak|1|5|NaN", "bad-number:ut")]
        [InlineData("peak|1|5|soon", "bad-value:ut")]
        [InlineData("peak|1|5|10|..%5Cx", "unsafe-id:recordingId")]
        [InlineData("launches|1|7", "duplicate:S")]
        public void ARowThatIsWrong_IsPassedOver(string row, string why)
        {
            Standing s = With("launches|1|12", row, "flags|1|3");
            Assert.Equal("launches|1|12|-|- flags|1|3|-|-", Text(s));
            Assert.Equal(why, Assert.Single(s.StatsPassedOver));
            Assert.Equal(2, s.Recordings.Count);
        }

        [Fact]
        public void AnIdHasALength_AndSoHasTheBlock()
        {
            string longest = new string('a', StandingCodec.MaxStatIdLength);
            Assert.Equal(longest, Assert.Single(With(longest + "|1|1", longest + "a|1|1").Stats).Id);
            Standing s = With(Enumerable.Range(0, StandingCodec.MaxStatRows + 5).Select(i => "n" + i + "|1|1").ToArray());
            Assert.Equal(StandingCodec.MaxStatRows, s.Stats.Count);
            Assert.Equal(StandingCodec.ReasonStatRowsFull, Assert.Single(s.StatsPassedOver));
        }

        /// <summary>Whatever a rule answered, what is written is read.</summary>
        [Fact]
        public void WhatCanBeWritten_ReadsBack()
        {
            Assert.True(StandingCodec.CanWriteStat(Row("peak/Mun", 5, 10, RecId(1))));
            Assert.True(StandingCodec.CanWriteStat(Row("peak", -StatUnits.Most)));
            foreach (StandingStat bad in new[] { Row("peak/ Mun ", 5), Row("peak/a\nb", 5), Row("peak", double.NaN), Row("peak", 1e16), Row("peak", 1, double.NegativeInfinity),
                Row("peak", 1, 1, "a/b"), Row("peak", 1, rule: 0), Row("Peak", 1), Row("", 1) })
                Assert.False(StandingCodec.CanWriteStat(bad), bad.Id);
        }
    }
}
