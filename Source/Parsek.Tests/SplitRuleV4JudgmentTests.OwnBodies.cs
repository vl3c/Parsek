using System;
using System.Collections.Generic;
using System.Linq;
using Parsek.Tests.LoopRules;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// Split rule version 5 (docs/dev/design-split-rule-v4.md 13): the version-4 judgment with the bodies of the running game,
    /// where those are not stock's. A flight in stock's planets 2.5 times larger is the same flight with every length 2.5 times and
    /// every time 1.58 times as long, so its rows must be cut at the same places.
    /// </summary>
    public partial class SplitRuleV4JudgmentTests
    {
        private const double Larger = 2.5;
        private static readonly double Slower = Math.Sqrt(Larger);

        private static SplitRuleV4.Body[] BodiesOf(IEnumerable<LoopWorldBody> rows)
            => rows.Select((b, i) => new SplitRuleV4.Body
            {
                Known = true, Name = b.Name, Index = i, Radius = b.Radius, AtmosphereDepth = b.AtmosphereDepth, SoiRadius = b.Soi,
                GravParameter = b.Mu, Parent = b.Parent, Sma = b.Sma, Ecc = b.Ecc, Inc = b.IncDeg, Lan = b.LanDeg, ArgPe = b.ArgPeDeg,
                MeanAnomalyAtEpoch = b.MeanAnomalyAtEpoch, RotationPeriod = b.RotationPeriod,
            }).ToArray();

        private static IEnumerable<LoopWorldBody> BodyRows(string name)
        {
            switch (name)
            {
                case "stock": return LoopWorld.StockTable();
                case "2.5x": return RescaledTable.Stock(RescaledTable.TwoAndAHalf);
                case "10x": return RescaledTable.Stock(RescaledTable.Ten);
                case "jnsq": return JnsqTable.Bodies();
                // A pack that adds one planet and leaves the others alone.
                case "one more":
                    return LoopWorld.StockTable().Concat(new[]
                    {
                        new LoopWorldBody { Name = "Sarnus", Parent = "Sun", Sma = 125798522368, Radius = 5300000, Mu = 8.2e13, Soi = 2.7e9, RotationPeriod = 28500 },
                    });
                default: throw new ArgumentException(name);
            }
        }

        // catches: a stock flight stamped with another version than its rows always had, and a flight in a larger or fuller system
        // that is still judged by the stock numbers.
        [Theory]
        [InlineData("stock", 4)]
        [InlineData("2.5x", 5)]
        [InlineData("10x", 5)]
        [InlineData("jnsq", 5)]
        [InlineData("one more", 5)]
        [InlineData(null, 4)]
        public void ANewRow_IsStampedByTheBodiesOfTheRunningGame(string system, int version)
        {
            SplitRuleV4.RunningBodiesForTesting = system == null ? null : BodiesOf(BodyRows(system));
            Recording rec = Build("r", 0, Lko(3000));
            rec.SplitRuleVersion = RecordingOptimizer.SplitRuleVersionUnset;
            Assert.True(RecordingOptimizer.StampSplitRulesAtCommit(rec, "test"));
            Assert.Equal(version, rec.SplitRuleVersion);
            Assert.True(rec.SplitPending);
            Assert.False(RecordingOptimizer.IsSplitRuleVersionNewerThanBuild(rec));
            rec.SplitRuleVersion = 6;
            Assert.True(RecordingOptimizer.IsSplitRuleVersionNewerThanBuild(rec));

            var saved = new RecordingTree { Id = "t", RootRecordingId = "s" };
            saved.AddOrReplaceRecording(Build("s", 0, Lko(3000)));
            saved.Recordings["s"].SplitRuleVersion = RecordingOptimizer.SplitRuleVersionUnset;
            Assert.Equal(1, RecordingOptimizer.StampSplitRulesForSave(saved, "test"));
            Assert.Equal(version, saved.Recordings["s"].SplitRuleVersion);
        }

        // catches: stock's own bodies, read off the game with the last digits of its files, taken for another system.
        [Fact]
        public void SmallDifferences_AreStillStock()
        {
            SplitRuleV4.Body[] bodies = BodiesOf(BodyRows("stock"));
            for (int i = 0; i < bodies.Length; i++)
            {
                bodies[i].SoiRadius *= 1.0001;
                bodies[i].GravParameter *= 0.9999;
                bodies[i].MeanAnomalyAtEpoch += 2.0 * Math.PI + 1e-4;
            }
            SplitRuleV4.RunningBodiesForTesting = bodies;
            Assert.Equal(4, SplitRuleV4.VersionForNewRows());
            bodies[2].MeanAnomalyAtEpoch += 0.1; // the Mun elsewhere on its orbit
            Assert.Equal(5, SplitRuleV4.VersionForNewRows());
        }

        // catches: a planet pack that counts its orbits from another time than UT 0.
        [Fact]
        public void AnOrbitCountedFromAnotherEpoch_IsTakenBackToZero()
        {
            const double mu = 3.5316e12, sma = 12000000;
            double turn = 2.0 * Math.PI * Math.Sqrt(sma * sma * sma / mu);
            Assert.Equal(1.7, SplitRuleV4.AnomalyAtUTZero(1.7, 0.0, sma, mu));
            Assert.Equal(1.7 - Math.PI, SplitRuleV4.AnomalyAtUTZero(1.7, 0.5 * turn, sma, mu), 9);
        }

        private static S AsLarger(S s)
        {
            s.Duration *= Slower;
            s.Sma *= Larger;
            return s;
        }

        private static readonly Dictionary<string, Func<S[]>> Flights = new Dictionary<string, Func<S[]>>
        {
            ["to the Mun"] = () => new[] { Lko(3000), Burn(60), KickToward(20000, 3060, 12000000, true) },
            ["past the Mun"] = () => new[] { Lko(3000), Burn(60), KickToward(20000, 3060, 12000000, false) },
            ["up to orbit"] = () => new[] { Suborbital(200), Burn(60), Lko(3000) },
            ["down from orbit"] = () => new[] { Lko(3000), Burn(30), Falling(1000) },
            ["down to the Mun"] = () => new[] { MunOrbit(3000), Burn(30, "Mun"), MunFalling(1000) },
            ["into orbit at the Mun"] = () => new[] { MunArrival(3000), Burn(75, "Mun"), MunOrbit(3000) },
            ["into orbit at Duna"] = () => new[] { Rails(3000, "Duna", -800000, 1.3, -20.0), Burn(70, "Duna"), Rails(2000, "Duna", 500000, 0.4, 2.0) },
        };

        public static IEnumerable<object[]> FlightNames => Flights.Keys.Select(k => new object[] { k });

        // The rows the real commit and pass leave: where each starts, in seconds of the stock flight, and its role.
        private static List<string> RowsAfterTheCommit(Recording rec, double slower, out RecordingTree stored)
        {
            RecordingTree tree = Shape(rec);
            rec.TreeId = tree.Id;
            rec.SplitRuleVersion = RecordingOptimizer.SplitRuleVersionUnset;
            Assert.True(RecordingOptimizer.StampSplitRulesAtCommit(rec, "test"));
            SplitRuleV4.MarkCommitEnds(tree, null);
            RecordingStore.AddCommittedTreeForTesting(tree);
            RecordingStore.AddRecordingWithTreeForTesting(rec);
            CommittedListOptimizer.RunOptimizationPass();
            stored = Stored(tree.Id);
            return stored.Recordings.Values.OrderBy(r => r.StartUT).Select(r => F3(r.StartUT / slower) + " " + r.SegmentRole).ToList();
        }

        // catches: a row boundary that a larger planet moves, loses or adds.
        [Theory]
        [MemberData(nameof(FlightNames))]
        public void TheSameFlightInALargerSystem_IsCutAtTheSamePlaces(string name)
        {
            List<string> stock = RowsAfterTheCommit(Build("f", 0, Flights[name]()), 1.0, out RecordingTree tree);
            Assert.All(tree.Recordings.Values, r => Assert.Equal(4, r.SplitRuleVersion));

            OptimizerRepeatPassSweepTests.Reset();
            SplitRuleV4.RunningBodiesForTesting = BodiesOf(BodyRows("2.5x"));
            List<string> larger = RowsAfterTheCommit(Build("f", 0, Flights[name]().Select(AsLarger).ToArray()), Slower, out tree);
            Assert.All(tree.Recordings.Values, r => Assert.True(r.SplitRuleVersion == 5 && !r.SplitPending && !r.SplitCommitEnd));
            Assert.Equal(stock, larger);
            Assert.Contains(logLines, l => l.Contains("Split rules v4: judged lines=1") && l.EndsWith("lines-by-own-bodies=1"));

            string once = RowsWithFlags(tree);
            CommittedListOptimizer.RunOptimizationPass();
            Assert.Equal(once, RowsWithFlags(Stored(tree.Id)));
        }

        // catches: a test above that would pass by the stock numbers too, and a flight already under way that changes its rules.
        [Fact]
        public void ByTheStockNumbers_TheLargerFlightIsCutElsewhere_AndARowStampedBeforeKeepsThem()
        {
            int differ = 0;
            foreach (KeyValuePair<string, Func<S[]>> flight in Flights)
            {
                var rows = new List<string>[2];
                for (int i = 0; i < 2; i++)
                {
                    OptimizerRepeatPassSweepTests.Reset();
                    SplitRuleV4.RunningBodiesForTesting = BodiesOf(BodyRows("2.5x"));
                    SplitRuleV4.CurrentVersionForTesting = i == 0 ? 0 : 4;
                    rows[i] = RowsAfterTheCommit(Build("f", 0, flight.Value().Select(AsLarger).ToArray()), Slower, out RecordingTree tree);
                    Assert.All(tree.Recordings.Values, r => Assert.Equal(i == 0 ? 5 : 4, r.SplitRuleVersion));
                }
                if (!rows[0].SequenceEqual(rows[1])) differ++;
            }
            Assert.InRange(differ, 3, Flights.Count);
        }

        // catches: rows organized by the wrong numbers for good, because the bodies could not be read at that one moment.
        [Fact]
        public void WithNoBodiesToRead_TheRowsWait()
        {
            SplitRuleV4.RunningBodiesForTesting = BodiesOf(BodyRows("2.5x"));
            Recording rec = Build("w", 0, Flights["to the Mun"]().Select(AsLarger).ToArray());
            RecordingTree tree = Shape(rec);
            rec.TreeId = tree.Id;
            rec.SplitRuleVersion = RecordingOptimizer.SplitRuleVersionUnset;
            RecordingOptimizer.StampSplitRulesAtCommit(rec, "test");
            RecordingStore.AddCommittedTreeForTesting(tree);
            RecordingStore.AddRecordingWithTreeForTesting(rec);

            SplitRuleV4.RunningBodiesForTesting = null;
            CommittedListOptimizer.RunOptimizationPass();
            Assert.All(Stored(tree.Id).Recordings.Values, r => Assert.True(r.SplitPending));
            Assert.Single(Stored(tree.Id).Recordings);

            SplitRuleV4.RunningBodiesForTesting = BodiesOf(BodyRows("2.5x"));
            CommittedListOptimizer.RunOptimizationPass();
            Assert.All(Stored(tree.Id).Recordings.Values, r => Assert.False(r.SplitPending));
            Assert.Equal(2, Stored(tree.Id).Recordings.Count);
        }

        // catches: a version-5 row that a later flight, a merge or an ending treats as one of versions 1 to 3.
        [Fact]
        public void ARowOfVersion5_IsOrganizedOnceAsOneOfVersion4()
        {
            Recording a = Build("a", 0, Lko(3000)), b = Build("b", 3000, Lko(3000));
            a.SplitRuleVersion = b.SplitRuleVersion = 5;
            a.ChainId = b.ChainId = "c";
            a.ChainIndex = 0;
            b.ChainIndex = 1;
            Assert.True(SplitRuleV4.IsOrganizedRow(a) && SplitRuleV4.AppendKeepsWhole(a) && SplitRuleV4.KeepsRole(a));
            Assert.False(RecordingOptimizer.SettingsHoldApplies(a));
            Assert.Equal("organized", SplitRuleV4.MergeRefusal(a, b, null));
            Assert.True(LinkedOldTip.Is(a, new List<Recording> { a, b }));

            SplitRuleV4.RunningBodiesForTesting = BodiesOf(BodyRows("jnsq"));
            SplitRuleV4.StartAppendedPiece(b);
            Assert.True(b.SplitRuleVersion == 5 && b.SplitPending);
        }
    }
}
