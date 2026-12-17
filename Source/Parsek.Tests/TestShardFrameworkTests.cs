using System.Collections.Generic;
using System.Linq;
using Xunit;

namespace Parsek.Tests
{
    /// <summary>
    /// The class-to-shard rule of <see cref="TestShardFramework"/> (scripts/cloud-test.sh
    /// CLOUD_TEST_SHARDS=N). The framework itself is proven by a sharded run, whose
    /// count check compares every shard's discovery report.
    /// </summary>
    public class TestShardFrameworkTests
    {
        [Theory]
        [InlineData("1/1", 1, 1)]
        [InlineData("2/3", 2, 3)]
        [InlineData(" 3/3 ", 3, 3)]
        public void TryParse_AcceptsIndexOverCount(string spec, int index, int count)
        {
            Assert.True(TestShardAssignment.TryParse(spec, out int parsedIndex, out int parsedCount, out string error));
            Assert.Equal(index, parsedIndex);
            Assert.Equal(count, parsedCount);
            Assert.Null(error);
        }

        [Theory]
        [InlineData("")]
        [InlineData("2")]
        [InlineData("0/3")]
        [InlineData("4/3")]
        [InlineData("1/0")]
        [InlineData("-1/3")]
        [InlineData("1/3/5")]
        [InlineData("a/b")]
        public void TryParse_RefusesAnythingElse(string spec)
        {
            Assert.False(TestShardAssignment.TryParse(spec, out _, out _, out string error));
            Assert.False(string.IsNullOrEmpty(error));
        }

        [Fact]
        public void Fnv1a32_MatchesTheReferenceValues()
        {
            // The published FNV-1a 32-bit values; scripts that reproduce the
            // assignment compute the same function over the UTF-8 bytes.
            Assert.Equal(2166136261u, TestShardAssignment.Fnv1a32(""));
            Assert.Equal(3826002220u, TestShardAssignment.Fnv1a32("a"));
            Assert.Equal(1468109969u, TestShardAssignment.Fnv1a32("Parsek.Tests.RewindLoggingTests"));
        }

        [Fact]
        public void HashShardOf_IsTheHashModCountPlusOne()
        {
            Assert.Equal(3, TestShardAssignment.HashShardOf("Parsek.Tests.RewindLoggingTests", 3));
            Assert.Equal(2, TestShardAssignment.HashShardOf("Parsek.Tests.Outer+Inner", 3));
            Assert.Equal(1, TestShardAssignment.HashShardOf("Parsek.Tests.RewindLoggingTests", 1));
        }

        [Fact]
        public void HashShardOf_PinsTheDevSaveWritersToTheFirstShard()
        {
            for (int count = 1; count <= 8; count++)
            {
                Assert.Equal(1, TestShardAssignment.HashShardOf("Parsek.Tests.SyntheticRecordingTests", count));
                Assert.Equal(1, TestShardAssignment.HashShardOf("Parsek.Tests.SyntheticRecordingTests+Nested", count));
            }
            Assert.False(TestShardAssignment.IsPinnedToFirstShard("Parsek.Tests.SyntheticRecordingTestsElsewhere"));
        }

        [Fact]
        public void HashShardOf_PutsEveryClassInAShardInRange()
        {
            var names = Enumerable.Range(0, 500).Select(i => "Parsek.Tests.Class" + i).ToList();
            for (int count = 2; count <= 6; count++)
            {
                var used = new HashSet<int>();
                foreach (string name in names)
                {
                    int shard = TestShardAssignment.HashShardOf(name, count);
                    Assert.InRange(shard, 1, count);
                    used.Add(shard);
                }
                Assert.Equal(count, used.Count);
            }
        }

        [Fact]
        public void Plan_GivesTheHeaviestClassesToTheLightestShard()
        {
            TestShardWeights weights = TestShardWeights.Parse(
                "# measured\ndefault\t1\nParsek.Tests.Big\t10\nParsek.Tests.Mid\t6\nParsek.Tests.Small\t5\n", "w");
            var classes = new[] { "Parsek.Tests.Small", "Parsek.Tests.Mid", "Parsek.Tests.Big", "Parsek.Tests.U1", "Parsek.Tests.U2" };

            Dictionary<string, int> plan = TestShardAssignment.Plan(classes, weights, 2);

            // Big 10 -> 1 (10, 0); Mid 6 -> 2 (10, 6); Small 5 -> 2 (10, 11);
            // U1 1 -> 1 (11, 11); U2 1 -> the tie goes to the lower shard.
            Assert.Equal(1, plan["Parsek.Tests.Big"]);
            Assert.Equal(2, plan["Parsek.Tests.Mid"]);
            Assert.Equal(2, plan["Parsek.Tests.Small"]);
            Assert.Equal(1, plan["Parsek.Tests.U1"]);
            Assert.Equal(1, plan["Parsek.Tests.U2"]);
        }

        [Fact]
        public void Plan_IsIndependentOfTheOrderTheClassesComeIn()
        {
            var names = Enumerable.Range(0, 300).Select(i => "Parsek.Tests.Class" + i).ToList();
            names.Add("Parsek.Tests.SyntheticRecordingTests");
            Dictionary<string, int> forward = TestShardAssignment.Plan(names, TestShardWeights.Empty, 3);
            names.Reverse();
            Dictionary<string, int> backward = TestShardAssignment.Plan(names, TestShardWeights.Empty, 3);

            Assert.Equal(forward.OrderBy(e => e.Key), backward.OrderBy(e => e.Key));
            Assert.Equal(1, forward["Parsek.Tests.SyntheticRecordingTests"]);
            Assert.All(forward.Values, shard => Assert.InRange(shard, 1, 3));
            Assert.Equal(new[] { 100, 100, 101 }, forward.Values.GroupBy(v => v).Select(g => g.Count()).OrderBy(c => c));
        }

        [Fact]
        public void Plan_PutsEverythingInShardOneForOneShard()
        {
            Dictionary<string, int> plan = TestShardAssignment.Plan(new[] { "A", "B" }, null, 1);
            Assert.Equal(new[] { 1, 1 }, plan.Values);
        }

        [Fact]
        public void Weights_ReadDefaultAndClassesAndRefuseBadLines()
        {
            TestShardWeights weights = TestShardWeights.Parse("default\t0.25\r\nParsek.Tests.A+B\t3.5\n\n", "w");
            Assert.Equal(1, weights.Count);
            Assert.Equal(3.5, weights.WeightOf("Parsek.Tests.A+B"));
            Assert.Equal(0.25, weights.WeightOf("Parsek.Tests.Other"));
            Assert.Equal(TestShardWeights.FallbackDefault, TestShardWeights.Empty.WeightOf("X"));

            Assert.Throws<System.FormatException>(() => TestShardWeights.Parse("Parsek.Tests.A 3\n", "w"));
            Assert.Throws<System.FormatException>(() => TestShardWeights.Parse("Parsek.Tests.A\tslow\n", "w"));
            Assert.Throws<System.FormatException>(() => TestShardWeights.Parse("Parsek.Tests.A\t-1\n", "w"));
        }

        [Fact]
        public void Weights_TheCommittedFileParses()
        {
            string path = System.IO.Path.Combine(
                System.AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "..", "scripts", "test-shard-weights.txt");
            TestShardWeights weights = TestShardWeights.Parse(System.IO.File.ReadAllText(path), path);
            Assert.True(weights.Count > 0);
            Assert.True(weights.DefaultSeconds > 0);
        }


        [Fact]
        public void Tally_CountsEveryCaseAndListsOnlyThisShardsClasses()
        {
            var tally = new TestShardTally(2, 3);
            tally.Add("Parsek.Tests.B", 4, inShard: true);
            tally.Add("Parsek.Tests.A", 2, inShard: true);
            tally.Add("Parsek.Tests.C", 7, inShard: false);
            tally.Add("Parsek.Tests.Empty", 0, inShard: true);

            Assert.Equal(
                "shard=2/3\n"
                + "discovered=13\n"
                + "selected=6\n"
                + "classes=2\n"
                + "class\tParsek.Tests.A\t2\n"
                + "class\tParsek.Tests.B\t4\n",
                tally.Render());
        }
    }
}
