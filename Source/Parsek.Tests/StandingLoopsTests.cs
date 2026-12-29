using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using Parsek.Tests.Generators;
using Xunit;
using static Parsek.Tests.Generators.StandingBuilder;

namespace Parsek.Tests
{
    /// <summary>
    /// The loops of a standing (multiplayer R7-12; design 6.1, 7.7): a row that is wrong, or of a kind this build does
    /// not know, costs that loop alone. The standing and its flights are used all the same.
    /// </summary>
    public class StandingLoopsTests
    {
        private static Standing Read(byte[] bytes)
        {
            Standing standing;
            string reason;
            Assert.True(StandingCodec.TryRead(bytes, out standing, out reason), reason);
            Assert.Null(reason);
            return standing;
        }

        /// <summary>A standing with these loops; its two recordings run from 10.25 to 1234.5.</summary>
        private static Standing With(params Action<ConfigNode>[] rows)
        {
            ConfigNode file = Node();
            ConfigNode loops = file.GetNode("STANDING").AddNode("LOOPS");
            foreach (Action<ConfigNode> row in rows)
                row(loops);
            return Read(Bytes(file));
        }

        private static Action<ConfigNode> Loop(string from = "2000", string until = "", Action<ConfigNode> change = null)
        {
            return loops =>
            {
                ConfigNode row = AddLoop(loops, from, until);
                change?.Invoke(row);
            };
        }

        private static string Text(StandingLoop l)
        {
            return FormattableString.Invariant($"{l.TreeId} {l.FirstUT:R} {l.EverySeconds:R} {l.StartUT:R} {l.FromUT:R} {l.UntilUT:R}: ")
                + string.Join(", ", l.Ships.Select(s => FormattableString.Invariant($"{s.RecordingId} {s.StartUT:R}-{s.EndUT:R}-{s.DrawnUntilUT:R}")));
        }

        [Fact]
        public void ALoop_IsReadWithItsShips()
        {
            Standing s = With(Loop());
            Assert.Empty(s.LoopsPassedOver);
            Assert.Equal(TreeId + " 2000.5 21549.425 10.25 2000 : " + RecId(1) + " 10.25-1234.5-1234.5, " + RecId(2) + " 300-1200-1500",
                Text(Assert.Single(s.Loops)));
        }

        [Fact]
        public void AStandingWithNoLoops_HasNoWordOfThem()
        {
            Standing s = Read(Bytes(Node()));
            Assert.Empty(s.Loops);
            Assert.Empty(s.LoopsPassedOver);
            Assert.DoesNotContain("LOOPS", Encoding.UTF8.GetString(StandingCodec.Write(s, 1)));
        }

        [Fact]
        public void Loops_ComeBackAsWritten_OnEveryPc()
        {
            Standing s = With(Loop("2000", "30000.125"), Loop("30000.125"));
            s.Loops[1].EverySeconds = 21549.425 * 3 + 0.1;
            s.Loops[1].FirstUT = 1e9 + 0.3;
            byte[] bytes = StandingCodec.Write(s, 1);
            Standing back = Read(bytes);
            Assert.Equal(s.Loops.Select(Text), back.Loops.Select(Text));
            Assert.Equal(bytes, StandingCodec.Write(back, 1));
            Assert.Equal(StandingCodec.Digest(s), StandingCodec.Digest(back));
            StandingDigestTests.UnderOddCulture(() =>
            {
                Assert.Equal(bytes, StandingCodec.Write(s, 1));
                Assert.Equal(bytes, StandingCodec.Write(Read(bytes), 1));
                Assert.Equal(StandingCodec.LoopsText(s.Loops), StandingCodec.LoopsText(back.Loops));
            });
        }

        [Fact]
        public void EveryChangeOfALoop_ChangesTheDigest()
        {
            var texts = new List<string> { StandingCodec.Digest(Read(Bytes(Node()))), StandingCodec.Digest(With(Loop())),
                StandingCodec.Digest(With(Loop("2000", "2500"))), StandingCodec.Digest(With(Loop("2001"))) };
            foreach (string key in new[] { "firstUT", "everyS" })
                texts.Add(StandingCodec.Digest(With(Loop(change: row => row.SetValue(key, "50000")))));
            texts.Add(StandingCodec.Digest(With(Loop(change: row => row.GetNodes("SHIP")[1].SetValue("drawnUntilUT", "1501")))));
            texts.Add(StandingCodec.Digest(With(Loop(change: row => row.GetNodes("SHIP")[1].SetValue("startUT", "301")))));
            Assert.Equal(texts.Count, texts.Distinct().Count());
        }

        [Theory]
        [InlineData("", "kind", "dates", "unknown-kind:dates")]
        [InlineData("", "kind", "", "missing:kind")]
        [InlineData("", "tree", "../x", "unsafe-id:tree")]
        [InlineData("", "firstUT", "NaN", "bad-number:firstUT")]
        [InlineData("", "firstUT", "1,5", "bad-value:firstUT")]
        [InlineData("", "everyS", "0", "bad-value:everyS")]
        [InlineData("", "everyS", "-21549", "bad-value:everyS")]
        [InlineData("", "everyS", "Infinity", "bad-number:everyS")]
        [InlineData("", "everyS", "1489", "bad-value:everyS")]
        [InlineData("", "startUT", "20", "bad-value:startUT")]
        [InlineData("", "fromUT", "", "missing:fromUT")]
        [InlineData("", "untilUT", "1999", "bad-value:untilUT")]
        [InlineData("SHIP", "recordingId", "0000000000000000000000000000000f", "not-shared:0000000000000000000000000000000f")]
        [InlineData("SHIP", "recordingId", "..", "unsafe-id:recordingId")]
        [InlineData("SHIP", "endUT", "10.25", "bad-value:endUT")]
        [InlineData("SHIP", "drawnUntilUT", "1000", "bad-value:drawnUntilUT")]
        [InlineData("SHIP", "recordingId", "00000000000000000000000000000002", "duplicate:SHIP")]
        public void OneWrongValue_CostsThatLoopAlone(string path, string key, string value, string why)
        {
            Standing s = With(
                Loop("2000", "3000", row => (path.Length == 0 ? row : row.GetNode(path)).SetValue(key, value, true)),
                Loop("3000"));
            Assert.Equal(new[] { why }, s.LoopsPassedOver);
            Assert.Equal(3000, Assert.Single(s.Loops).FromUT);
            Assert.Equal(2, s.Recordings.Count);
        }

        /// <summary>A step of a millisecond would start a ship at every frame.</summary>
        [Theory]
        [InlineData("5", true)]
        [InlineData("4.9", false)]
        [InlineData("0.001", false)]
        public void AStepShorterThanTheGamesOwnLeast_CostsTheLoop(string every, bool isRead)
        {
            Assert.Equal(LoopTiming.MinCycleDuration, StandingCodec.LeastLoopStep);
            Standing s = With(Loop(change: row =>
            {
                row.SetValue("everyS", every);
                foreach (ConfigNode ship in row.GetNodes("SHIP"))
                {
                    ship.SetValue("startUT", "10.25");
                    ship.SetValue("endUT", "10.2505");
                    ship.RemoveValue("drawnUntilUT");
                }
            }));
            Assert.Equal(isRead ? 1 : 0, s.Loops.Count);
            Assert.Equal(isRead ? new string[0] : new[] { "bad-value:everyS" }, s.LoopsPassedOver);
        }

        [Fact]
        public void AKindOfALaterBuild_NeedsNoneOfTheKeysOfThisOne()
        {
            Standing s = With(loops => loops.AddNode("LOOP").AddValue("kind", new string('k', 300)), Loop(), loops => loops.AddNode("LATER"));
            Assert.Equal("unknown-kind:" + new string('k', 40), Assert.Single(s.LoopsPassedOver));
            Assert.Single(s.Loops);
        }

        [Fact]
        public void ALoopOfAnotherTreesFlight_OrWithNoShip_IsPassedOver()
        {
            Standing s = With(Loop(change: row => row.SetValue("tree", RecId(9))), Loop(change: row => row.RemoveNodes("SHIP")));
            Assert.Equal(new[] { "not-shared:" + RecId(1), "missing:SHIP" }, s.LoopsPassedOver);
            Assert.Empty(s.Loops);
        }

        /// <summary>Two rows of one mission for one date would draw it twice.</summary>
        [Fact]
        public void OfTwoLoopsAtOneDate_TheFirstIsKept()
        {
            Standing s = With(Loop("2000", "3000"), Loop("2999", "4000"), Loop("3000"), Loop("9000"));
            Assert.Equal(new[] { "loops-overlap", "loops-overlap" }, s.LoopsPassedOver);
            Assert.Equal(new[] { 2000d, 3000d }, s.Loops.Select(l => l.FromUT));
        }

        [Fact]
        public void LoopsPastTheLimit_AreDropped_AndTheFlightsStay()
        {
            var rows = new Action<ConfigNode>[StandingCodec.MaxLoopRows / 3 + 5];
            for (int i = 0; i < rows.Length; i++)
            {
                string from = (2000 + i).ToString(CultureInfo.InvariantCulture), until = (2001 + i).ToString(CultureInfo.InvariantCulture);
                rows[i] = Loop(from, until);
            }
            Standing s = With(rows);
            Assert.Equal(StandingCodec.MaxLoopRows / 3, s.Loops.Count);
            Assert.True(s.Loops.Sum(StandingCodec.LoopRows) <= StandingCodec.MaxLoopRows);
            Assert.Equal(StandingCodec.ReasonLoopRowsFull, Assert.Single(s.LoopsPassedOver));
            Assert.Equal(2, s.Recordings.Count);
        }
    }
}
