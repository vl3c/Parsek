using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using Xunit;
using Xunit.Abstractions;
using Xunit.Sdk;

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
        public void OnlyCases_KeepsTheListedCase_InEitherSpellingOfItsQuotes()
        {
            OnlyCases only = OnlyCases.Parse("P.Outer+T.M(a: \\\"x.y(1)\\\", n: 2)\r\n\nP.U.F\n");
            Assert.True(only.HasClass("P.Outer+T"));
            Assert.True(only.HasClass("P.U"));
            Assert.False(only.HasClass("P.Outer"));
            Assert.True(only.HasMethod("P.Outer+T.M"));
            Assert.False(only.HasMethod("P.Outer+T.M2"));
            Assert.Equal(new[] { false, true },
                only.Keep(new[] { "P.Outer+T.M(a: \"x.y(1)\", n: 1)", "P.Outer+T.M(a: \"x.y(1)\", n: 2)" }));
        }

        [Fact]
        public void OnlyCases_KeepsEveryCaseOfAMethodThatHoldsNoneListed()
        {
            OnlyCases only = OnlyCases.Parse("P.T.M(row: Row { })");
            Assert.Equal(new[] { true }, only.Keep(new[] { "P.T.M" }));
            Assert.Equal(new[] { true, true }, only.Keep(new[] { "P.T.M(row: a)", "P.T.M(row: b)" }));
        }

        [Theory]
        [InlineData("")]
        [InlineData("\n \n")]
        [InlineData("NoClass(a: 1.5)")]
        public void OnlyCases_RefusesAListWithNoTestName(string text)
        {
            Assert.Throws<ArgumentException>(() => OnlyCases.Parse(text));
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

            Assert.Throws<FormatException>(() => TestShardWeights.Parse("Parsek.Tests.A 3\n", "w"));
            Assert.Throws<FormatException>(() => TestShardWeights.Parse("Parsek.Tests.A\tslow\n", "w"));
            Assert.Throws<FormatException>(() => TestShardWeights.Parse("Parsek.Tests.A\t-1\n", "w"));
        }

        [Fact]
        public void Weights_TheCommittedFileParses()
        {
            string path = Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "..", "scripts", "test-shard-weights.txt");
            TestShardWeights weights = TestShardWeights.Parse(File.ReadAllText(path), path);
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

        // --- PARSEK_TEST_ONLY_CLASS (the single-test dev scripts) ---

        private sealed class CollectingSink : LongLivedMarshalByRefObject, IMessageSink
        {
            public readonly List<string> Cases = new List<string>();
            public readonly ManualResetEvent Complete = new ManualResetEvent(false);

            public bool OnMessage(IMessageSinkMessage message)
            {
                if (message is ITestCaseDiscoveryMessage found)
                    lock (Cases)
                        Cases.Add(found.TestCase.TestMethod.TestClass.Class.Name + "." + found.TestCase.TestMethod.Method.Name);
                if (message is IDiscoveryCompleteMessage)
                    Complete.Set();
                return true;
            }
        }

        /// <summary>Every option at its default (the runner's own type is not referenced here).</summary>
        private sealed class DefaultOptions : LongLivedMarshalByRefObject, ITestFrameworkDiscoveryOptions
        {
            public TValue GetValue<TValue>(string name) => default(TValue);
            public void SetValue<TValue>(string name, TValue value) { }
        }

        private static readonly IAssemblyInfo ThisAssembly =
            Reflector.Wrap(typeof(TestShardFrameworkTests).Assembly);

        /// <summary>Never disposed: a framework's Dispose disconnects every remoting object of the
        /// AppDomain, the running test framework's own included, and the run then exits 1.</summary>
        private static TestShardFramework Undisposed(IMessageSink sink) => new TestShardFramework(sink);

        private static List<string> DiscoverOnly(string className)
        {
            var sink = new CollectingSink();
            ITestFrameworkDiscoverer discoverer = Undisposed(sink).CreateOnlyClassDiscoverer(ThisAssembly, className, null);
            discoverer.Find(false, sink, new DefaultOptions());
            Assert.True(sink.Complete.WaitOne(TimeSpan.FromMinutes(1)), "discovery did not finish");
            return sink.Cases;
        }

        [Fact]
        public void OnlyClass_DiscoversEveryCaseOfThatClassAndNoOther()
        {
            string me = typeof(TestShardFrameworkTests).FullName;
            List<string> cases = DiscoverOnly(me);

            Assert.All(cases, name => Assert.StartsWith(me + ".", name));
            var facts = typeof(TestShardFrameworkTests).GetMethods()
                .Where(m => m.GetCustomAttributes(typeof(FactAttribute), true).Length > 0)
                .Select(m => me + "." + m.Name);
            Assert.Equal(facts.OrderBy(n => n, StringComparer.Ordinal),
                cases.Distinct().OrderBy(n => n, StringComparer.Ordinal));
        }

        [Fact]
        public void OnlyClass_RefusesAnUnknownClassAndAShard()
        {
            TestShardFramework framework = Undisposed(new CollectingSink());
            Assert.Throws<ArgumentException>(() =>
                framework.CreateOnlyClassDiscoverer(ThisAssembly, "Parsek.Tests.NoSuchTests", null));
            Assert.Throws<ArgumentException>(() =>
                framework.CreateOnlyClassDiscoverer(ThisAssembly, typeof(TestShardFrameworkTests).FullName, "1/2"));
        }

        /// <summary>
        /// Each script names the class that declares every test its filters select, so the
        /// focused discovery finds the test; it clears the variable in a finally block, and
        /// it asks for a failure when the filter matches nothing (`dotnet test` exits 0 then,
        /// which would read as a pass).
        /// </summary>
        [Theory]
        [InlineData("analyze-recordings.ps1", @"FullyQualifiedName~OfflineAnalyzerTests\.(\w+)", 2)]
        [InlineData("validate-ksp-log.ps1", @"FullyQualifiedName~LiveKspLogValidationTests\.(\w+)", 1)]
        [InlineData("inject-recordings.ps1", @"=\s*""(Inject\w+)""", 36)]
        public void OnlyClass_TheScriptsNameTheClassOfTheTestsTheyRun(string script, string filterPattern, int filters)
        {
            string path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "..", "..", "..", "..", "scripts", script);
            string text = string.Join("\n", File.ReadAllLines(path).Where(l => !l.TrimStart().StartsWith("#", StringComparison.Ordinal)));

            Match set = Assert.Single(Regex.Matches(text, @"\$env:" + TestShardFramework.OnlyClassVariable + @"\s*=\s*""([^""]+)""").Cast<Match>());
            Type type = typeof(TestShardFrameworkTests).Assembly.GetType(set.Groups[1].Value);
            Assert.NotNull(type);

            var methods = type.GetMethods()
                .Where(m => m.GetCustomAttributes(typeof(FactAttribute), true).Length > 0)
                .Select(m => m.Name).ToList();
            var selected = Regex.Matches(text, filterPattern).Cast<Match>().Select(m => m.Groups[1].Value).Distinct().ToList();
            Assert.True(selected.Count >= filters, script + " selects " + selected.Count + " test(s), expected at least " + filters);
            Assert.All(selected, name => Assert.Contains(methods, m => m.StartsWith(name, StringComparison.Ordinal)));

            int run = text.IndexOf("dotnet @testArgs", StringComparison.Ordinal);
            Assert.True(text.IndexOf("finally", set.Index, StringComparison.Ordinal) > run && run > set.Index);
            Assert.True(text.LastIndexOf("Remove-Item Env:\\" + TestShardFramework.OnlyClassVariable, StringComparison.Ordinal)
                > text.IndexOf("finally", run, StringComparison.Ordinal));
            Assert.Contains("RunConfiguration.TreatNoTestsAsError=true", text.Substring(0, run));
        }
    }
}
