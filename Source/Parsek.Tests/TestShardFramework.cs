using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using Xunit;
using Xunit.Abstractions;
using Xunit.Sdk;

[assembly: TestFramework("Parsek.Tests.TestShardFramework", "Parsek.Tests")]

namespace Parsek.Tests
{
    /// <summary>
    /// The xUnit framework of this assembly: the stock <see cref="XunitTestFramework"/>,
    /// plus an optional split of the suite over several processes for
    /// scripts/cloud-test.sh (CLOUD_TEST_SHARDS=N).
    ///
    /// With PARSEK_TEST_SHARD unset or empty the stock discoverer is returned
    /// unchanged, so `dotnet test`, the console runner and every filter behave
    /// exactly as with no framework attribute. With PARSEK_TEST_SHARD=i/n the
    /// process discovers every test class as usual but reports to the runner only
    /// the test cases of the classes <see cref="TestShardAssignment.Plan"/> puts in
    /// shard i, so n processes started with 1/n .. n/n run disjoint parts whose
    /// union is the whole suite. The plan balances the classes by their measured
    /// time when PARSEK_TEST_SHARD_WEIGHTS names a weights file
    /// (scripts/test-shard-weights.txt); the weights decide only how even the
    /// shards are, never whether a class runs. A malformed value throws at
    /// discovery, so a typo fails the run instead of running everything or nothing.
    ///
    /// With PARSEK_TEST_SHARD_REPORT=FILE also set, the discovery writes FILE once
    /// it completes (format in <see cref="TestShardTally.Render"/>): the case count
    /// of the whole assembly and of this shard and the shard's classes. The script
    /// compares the reports of all shards, so a case no shard ran fails the run.
    ///
    /// With PARSEK_TEST_ONLY_CLASS=NAME (a full class name) discovery visits that one
    /// class. The dev scripts that run a single test (analyze-recordings.ps1,
    /// validate-ksp-log.ps1, inject-recordings.ps1) set it: `dotnet test --filter`
    /// discovers the whole assembly before it filters, which cost each of them far more
    /// than the test. The filter still decides what runs. A name the assembly does not
    /// hold, or one set together with a shard, throws at discovery.
    ///
    /// With PARSEK_TEST_ONLY_CASES=FILE (one test display name a line) only those cases
    /// are reported, so one case of a Theory runs without the others, which no runner
    /// filter can ask for. scripts/ci_test_timings.py --recheck measures a slow test
    /// again this way. A method none of whose cases carries a listed name keeps them all
    /// (<see cref="OnlyCases.Keep"/>): it runs too much, never too little.
    /// </summary>
    public sealed class TestShardFramework : XunitTestFramework
    {
        internal const string ShardVariable = "PARSEK_TEST_SHARD";
        internal const string ReportVariable = "PARSEK_TEST_SHARD_REPORT";
        internal const string WeightsVariable = "PARSEK_TEST_SHARD_WEIGHTS";
        internal const string OnlyClassVariable = "PARSEK_TEST_ONLY_CLASS";
        internal const string OnlyCasesVariable = "PARSEK_TEST_ONLY_CASES";

        public TestShardFramework(IMessageSink messageSink)
            : base(messageSink)
        {
        }

        protected override ITestFrameworkDiscoverer CreateDiscoverer(IAssemblyInfo assemblyInfo)
        {
            string spec = Environment.GetEnvironmentVariable(ShardVariable);
            string onlyClass = Environment.GetEnvironmentVariable(OnlyClassVariable);
            string onlyCases = Environment.GetEnvironmentVariable(OnlyCasesVariable);
            if (!string.IsNullOrEmpty(onlyCases))
            {
                if (!string.IsNullOrEmpty(onlyClass) || !string.IsNullOrEmpty(spec))
                    throw new ArgumentException(OnlyCasesVariable + " is set together with " + OnlyClassVariable + " or " + ShardVariable);
                return new OnlyCasesDiscoverer(
                    assemblyInfo, SourceInformationProvider, DiagnosticMessageSink,
                    OnlyCases.Parse(File.ReadAllText(onlyCases)));
            }
            if (!string.IsNullOrEmpty(onlyClass))
                return CreateOnlyClassDiscoverer(assemblyInfo, onlyClass, spec);
            if (string.IsNullOrEmpty(spec))
                return base.CreateDiscoverer(assemblyInfo);

            int index, count;
            string error;
            if (!TestShardAssignment.TryParse(spec, out index, out count, out error))
                throw new ArgumentException(ShardVariable + "=" + spec + ": " + error);

            TestShardWeights weights = TestShardWeights.Empty;
            string weightsPath = Environment.GetEnvironmentVariable(WeightsVariable);
            if (!string.IsNullOrEmpty(weightsPath))
                weights = TestShardWeights.Parse(File.ReadAllText(weightsPath), weightsPath);

            var tally = new TestShardTally(index, count);
            var discoverer = new ShardDiscoverer(
                assemblyInfo, SourceInformationProvider, DiagnosticMessageSink, tally, weights);
            return new ReportingDiscoverer(
                discoverer, tally, Environment.GetEnvironmentVariable(ReportVariable));
        }

        internal ITestFrameworkDiscoverer CreateOnlyClassDiscoverer(
            IAssemblyInfo assemblyInfo, string onlyClass, string shardSpec)
        {
            if (!string.IsNullOrEmpty(shardSpec))
                throw new ArgumentException(OnlyClassVariable + " and " + ShardVariable + " are both set");
            if (assemblyInfo.GetType(onlyClass) == null)
                throw new ArgumentException(OnlyClassVariable + "=" + onlyClass + ": no such class in the assembly");
            return new OnlyClassDiscoverer(
                assemblyInfo, SourceInformationProvider, DiagnosticMessageSink, onlyClass);
        }

        /// <summary>Stock discovery of one class; no other type is looked at.</summary>
        private sealed class OnlyClassDiscoverer : XunitTestFrameworkDiscoverer
        {
            private readonly string className;

            public OnlyClassDiscoverer(
                IAssemblyInfo assemblyInfo,
                ISourceInformationProvider sourceProvider,
                IMessageSink diagnosticMessageSink,
                string className)
                : base(assemblyInfo, sourceProvider, diagnosticMessageSink)
            {
                this.className = className;
            }

            protected override bool IsValidTestClass(ITypeInfo type)
            {
                return string.Equals(type.Name, className, StringComparison.Ordinal)
                    && base.IsValidTestClass(type);
            }
        }

        /// <summary>Stock discovery of the listed methods, forwarding only the listed cases.</summary>
        private sealed class OnlyCasesDiscoverer : XunitTestFrameworkDiscoverer
        {
            private readonly OnlyCases only;

            public OnlyCasesDiscoverer(
                IAssemblyInfo assemblyInfo,
                ISourceInformationProvider sourceProvider,
                IMessageSink diagnosticMessageSink,
                OnlyCases only)
                : base(assemblyInfo, sourceProvider, diagnosticMessageSink)
            {
                this.only = only;
            }

            protected override bool IsValidTestClass(ITypeInfo type)
            {
                return only.HasClass(type.Name) && base.IsValidTestClass(type);
            }

            protected override bool FindTestsForMethod(
                ITestMethod testMethod,
                bool includeSourceInformation,
                IMessageBus messageBus,
                ITestFrameworkDiscoveryOptions discoveryOptions)
            {
                string method = testMethod.TestClass.Class.Name + "." + testMethod.Method.Name;
                if (!only.HasMethod(method))
                    return true;
                // xunit.console discovers a Theory as one case unless asked for its rows.
                discoveryOptions.SetValue("xunit.discovery.PreEnumerateTheories", true);
                var held = new HoldingMessageBus();
                base.FindTestsForMethod(testMethod, includeSourceInformation, held, discoveryOptions);
                bool[] keep = only.Keep(held.Cases.Select(c => c.TestCase.DisplayName).ToList());
                for (int i = 0; i < keep.Length; i++)
                {
                    if (keep[i] && !messageBus.QueueMessage(held.Cases[i]))
                        return false;
                }
                return true;
            }
        }

        private sealed class HoldingMessageBus : IMessageBus
        {
            public List<ITestCaseDiscoveryMessage> Cases { get; } = new List<ITestCaseDiscoveryMessage>();

            public bool QueueMessage(IMessageSinkMessage message)
            {
                if (message is ITestCaseDiscoveryMessage found)
                    Cases.Add(found);
                return true;
            }

            public void Dispose()
            {
            }
        }

        /// <summary>Stock discovery per class, forwarding only this shard's cases.</summary>
        private sealed class ShardDiscoverer : XunitTestFrameworkDiscoverer
        {
            private readonly TestShardTally tally;
            private readonly TestShardWeights weights;
            private Dictionary<string, int> plan;

            public ShardDiscoverer(
                IAssemblyInfo assemblyInfo,
                ISourceInformationProvider sourceProvider,
                IMessageSink diagnosticMessageSink,
                TestShardTally tally,
                TestShardWeights weights)
                : base(assemblyInfo, sourceProvider, diagnosticMessageSink)
            {
                this.tally = tally;
                this.weights = weights;
            }

            /// <summary>
            /// The shard of every class the stock discovery visits: the same type
            /// list, so every process plans over the same classes.
            /// </summary>
            private int ShardOf(string className)
            {
                if (plan == null)
                {
                    var classes = AssemblyInfo.GetTypes(false).Where(IsValidTestClass).Select(t => t.Name);
                    plan = TestShardAssignment.Plan(classes, weights, tally.Count);
                }
                int shard;
                return plan.TryGetValue(className, out shard)
                    ? shard
                    : TestShardAssignment.HashShardOf(className, tally.Count);
            }

            protected override bool FindTestsForType(
                ITestClass testClass,
                bool includeSourceInformation,
                IMessageBus messageBus,
                ITestFrameworkDiscoveryOptions discoveryOptions)
            {
                string className = testClass.Class.Name;
                bool selected = ShardOf(className) == tally.Index;
                var counter = new CountingMessageBus(selected ? messageBus : null);
                bool keepGoing = base.FindTestsForType(
                    testClass, includeSourceInformation, counter, discoveryOptions);
                tally.Add(className, counter.TestCases, selected);
                return selected ? keepGoing : true;
            }
        }

        /// <summary>
        /// Counts the discovered test cases going through it and forwards them to
        /// the runner's bus, or to nowhere for a class of another shard.
        /// </summary>
        private sealed class CountingMessageBus : IMessageBus
        {
            private readonly IMessageBus inner;

            public CountingMessageBus(IMessageBus inner)
            {
                this.inner = inner;
            }

            public int TestCases { get; private set; }

            public bool QueueMessage(IMessageSinkMessage message)
            {
                if (message is ITestCaseDiscoveryMessage)
                    TestCases++;
                return inner == null || inner.QueueMessage(message);
            }

            public void Dispose()
            {
                // The runner's bus is not ours to dispose.
            }
        }

        /// <summary>
        /// Writes the tally when the runner is told discovery is complete. The
        /// runner may call it from another AppDomain, hence the base class (the
        /// stock discoverer has the same one).
        /// </summary>
        private sealed class ReportingDiscoverer : LongLivedMarshalByRefObject, ITestFrameworkDiscoverer
        {
            private readonly ITestFrameworkDiscoverer inner;
            private readonly TestShardTally tally;
            private readonly string reportPath;

            public ReportingDiscoverer(ITestFrameworkDiscoverer inner, TestShardTally tally, string reportPath)
            {
                this.inner = inner;
                this.tally = tally;
                this.reportPath = reportPath;
            }

            public string TargetFramework => inner.TargetFramework;

            public string TestFrameworkDisplayName => inner.TestFrameworkDisplayName;

            public void Find(bool includeSourceInformation, IMessageSink discoveryMessageSink, ITestFrameworkDiscoveryOptions discoveryOptions)
            {
                inner.Find(includeSourceInformation, Wrap(discoveryMessageSink), discoveryOptions);
            }

            public void Find(string typeName, bool includeSourceInformation, IMessageSink discoveryMessageSink, ITestFrameworkDiscoveryOptions discoveryOptions)
            {
                inner.Find(typeName, includeSourceInformation, Wrap(discoveryMessageSink), discoveryOptions);
            }

            public string Serialize(ITestCase testCase) => inner.Serialize(testCase);

            public void Dispose() => inner.Dispose();

            private IMessageSink Wrap(IMessageSink sink)
            {
                return string.IsNullOrEmpty(reportPath) ? sink : new ReportOnCompleteSink(sink, tally, reportPath);
            }
        }

        private sealed class ReportOnCompleteSink : LongLivedMarshalByRefObject, IMessageSink
        {
            private readonly IMessageSink inner;
            private readonly TestShardTally tally;
            private readonly string reportPath;

            public ReportOnCompleteSink(IMessageSink inner, TestShardTally tally, string reportPath)
            {
                this.inner = inner;
                this.tally = tally;
                this.reportPath = reportPath;
            }

            public bool OnMessage(IMessageSinkMessage message)
            {
                if (message is IDiscoveryCompleteMessage)
                {
                    string directory = Path.GetDirectoryName(Path.GetFullPath(reportPath));
                    if (!string.IsNullOrEmpty(directory))
                        Directory.CreateDirectory(directory);
                    File.WriteAllText(reportPath, tally.Render(), new UTF8Encoding(false));
                }
                return inner.OnMessage(message);
            }
        }
    }

    /// <summary>
    /// The test cases PARSEK_TEST_ONLY_CASES names, by display name
    /// (`Namespace.Class.Method(argument: value)`). xunit.console's results file writes
    /// the quotes of an argument escaped and a .trx plain; both read as the plain form.
    /// </summary>
    internal sealed class OnlyCases
    {
        private readonly HashSet<string> names = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<string> methods = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<string> classes = new HashSet<string>(StringComparer.Ordinal);

        internal static OnlyCases Parse(string text)
        {
            var only = new OnlyCases();
            foreach (string raw in text.Split('\n'))
            {
                string name = Plain(raw.TrimEnd('\r'));
                if (name.Trim().Length == 0)
                    continue;
                int arguments = name.IndexOf('(');
                string method = arguments < 0 ? name : name.Substring(0, arguments);
                int dot = method.LastIndexOf('.');
                if (dot <= 0)
                    throw new ArgumentException(TestShardFramework.OnlyCasesVariable + ": not a test name: " + name);
                only.names.Add(name);
                only.methods.Add(method);
                only.classes.Add(method.Substring(0, dot));
            }
            if (only.names.Count == 0)
                throw new ArgumentException(TestShardFramework.OnlyCasesVariable + " names no test");
            return only;
        }

        internal bool HasClass(string className) => classes.Contains(className);

        internal bool HasMethod(string method) => methods.Contains(method);

        /// <summary>
        /// Which of one method's cases to run: the listed ones, or every case when none
        /// is listed. A Theory whose data xunit cannot serialize is a single case under
        /// the bare method name, and only its results carry the arguments.
        /// </summary>
        internal bool[] Keep(IList<string> displayNames)
        {
            bool[] keep = displayNames.Select(n => names.Contains(Plain(n))).ToArray();
            return keep.Contains(true) ? keep : keep.Select(k => true).ToArray();
        }

        private static string Plain(string name) => name.Replace("\\\"", "\"");
    }

    /// <summary>
    /// Which shard runs a test class. Pure, so the assignment is the same in every
    /// process and on every runtime.
    /// </summary>
    internal static class TestShardAssignment
    {
        /// <summary>
        /// Classes that always run in shard 1, with their nested classes. They
        /// write a path outside the per-process temp folder, so two processes must
        /// never run them at once: SyntheticRecordingTests' injectors write the
        /// shared dev save (skipped where it is absent, as in CI).
        /// </summary>
        internal static readonly string[] PinnedToFirstShard =
        {
            "Parsek.Tests.SyntheticRecordingTests",
        };

        /// <summary>Parses `i/n` (1 &lt;= i &lt;= n, n &gt;= 1).</summary>
        internal static bool TryParse(string spec, out int index, out int count, out string error)
        {
            index = 0;
            count = 0;
            error = null;
            string[] parts = (spec ?? "").Trim().Split('/');
            if (parts.Length != 2
                || !int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out index)
                || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out count))
            {
                error = "expected I/N, e.g. 2/3";
                return false;
            }
            if (count < 1 || index < 1 || index > count)
            {
                error = "expected 1 <= I <= N";
                return false;
            }
            return true;
        }

        /// <summary>
        /// The 1-based shard of every class, deterministic in the class names, the
        /// weights and the count: pinned classes go to shard 1; then every class,
        /// heaviest first (ties by ordinal name), goes to the shard with the least
        /// weight so far (ties to the lowest shard). A class has its weight from
        /// <paramref name="weights"/>, else the file's default.
        /// </summary>
        internal static Dictionary<string, int> Plan(IEnumerable<string> classNames, TestShardWeights weights, int count)
        {
            var plan = new Dictionary<string, int>(StringComparer.Ordinal);
            var load = new double[Math.Max(count, 1)];
            var rest = new List<KeyValuePair<string, double>>();
            foreach (string name in classNames.Distinct(StringComparer.Ordinal))
            {
                double weight = (weights ?? TestShardWeights.Empty).WeightOf(name);
                if (count <= 1 || IsPinnedToFirstShard(name))
                {
                    plan[name] = 1;
                    load[0] += weight;
                }
                else
                {
                    rest.Add(new KeyValuePair<string, double>(name, weight));
                }
            }
            rest.Sort((a, b) =>
            {
                int byWeight = b.Value.CompareTo(a.Value);
                return byWeight != 0 ? byWeight : string.CompareOrdinal(a.Key, b.Key);
            });
            foreach (KeyValuePair<string, double> entry in rest)
            {
                int lightest = 0;
                for (int shard = 1; shard < load.Length; shard++)
                {
                    if (load[shard] < load[lightest])
                        lightest = shard;
                }
                plan[entry.Key] = lightest + 1;
                load[lightest] += entry.Value;
            }
            return plan;
        }

        /// <summary>
        /// The shard of a class the plan does not know (a discovery of one named
        /// type): shard 1 for a pinned class, else the 32-bit FNV-1a hash of the
        /// name's UTF-8 bytes, mod <paramref name="count"/>, plus one.
        /// </summary>
        internal static int HashShardOf(string className, int count)
        {
            if (count <= 1 || IsPinnedToFirstShard(className))
                return 1;
            return (int)(Fnv1a32(className) % (uint)count) + 1;
        }

        internal static bool IsPinnedToFirstShard(string className)
        {
            foreach (string pinned in PinnedToFirstShard)
            {
                if (string.Equals(className, pinned, StringComparison.Ordinal)
                    || (className != null && className.StartsWith(pinned + "+", StringComparison.Ordinal)))
                    return true;
            }
            return false;
        }

        internal static uint Fnv1a32(string text)
        {
            uint hash = 2166136261u;
            foreach (byte b in Encoding.UTF8.GetBytes(text ?? ""))
            {
                hash ^= b;
                hash = unchecked(hash * 16777619u);
            }
            return hash;
        }
    }

    /// <summary>
    /// Measured seconds per test class, for balancing the shards. The file
    /// (scripts/test-shard-weights.txt, written by
    /// `scripts/ci_test_timings.py RESULTS --shard-weights FILE`) holds
    /// `default&lt;TAB&gt;seconds` (the weight of a class it does not list) and one
    /// `class name&lt;TAB&gt;seconds` line per listed class; `#` lines are comments.
    /// </summary>
    internal sealed class TestShardWeights
    {
        internal const double FallbackDefault = 1.0;

        internal static readonly TestShardWeights Empty =
            new TestShardWeights(new Dictionary<string, double>(StringComparer.Ordinal), FallbackDefault);

        private readonly Dictionary<string, double> seconds;

        private TestShardWeights(Dictionary<string, double> seconds, double defaultSeconds)
        {
            this.seconds = seconds;
            DefaultSeconds = defaultSeconds;
        }

        internal double DefaultSeconds { get; }

        internal int Count => seconds.Count;

        internal double WeightOf(string className)
        {
            double weight;
            return className != null && seconds.TryGetValue(className, out weight) ? weight : DefaultSeconds;
        }

        internal static TestShardWeights Parse(string text, string source)
        {
            var seconds = new Dictionary<string, double>(StringComparer.Ordinal);
            double defaultSeconds = FallbackDefault;
            string[] lines = (text ?? "").Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i].TrimEnd('\r');
                if (line.Trim().Length == 0 || line.TrimStart().StartsWith("#", StringComparison.Ordinal))
                    continue;
                int tab = line.LastIndexOf('\t');
                double value;
                if (tab <= 0
                    || !double.TryParse(line.Substring(tab + 1), NumberStyles.Float, CultureInfo.InvariantCulture, out value)
                    || value < 0 || double.IsNaN(value) || double.IsInfinity(value))
                {
                    throw new FormatException(source + " line " + (i + 1).ToString(CultureInfo.InvariantCulture)
                        + ": expected <class name><TAB><seconds>");
                }
                string name = line.Substring(0, tab).Trim();
                if (name == "default")
                    defaultSeconds = value;
                else
                    seconds[name] = value;
            }
            return new TestShardWeights(seconds, defaultSeconds);
        }
    }

    /// <summary>What one shard's discovery found: every class's case count and whether it is this shard's.</summary>
    internal sealed class TestShardTally
    {
        private readonly object gate = new object();
        private readonly SortedDictionary<string, int> selectedClasses = new SortedDictionary<string, int>(StringComparer.Ordinal);
        private int discovered;
        private int selected;

        public TestShardTally(int index, int count)
        {
            Index = index;
            Count = count;
        }

        public int Index { get; }

        public int Count { get; }

        public void Add(string className, int testCases, bool inShard)
        {
            lock (gate)
            {
                discovered += testCases;
                if (!inShard || testCases == 0)
                    return;
                selected += testCases;
                int previous;
                selectedClasses.TryGetValue(className, out previous);
                selectedClasses[className] = previous + testCases;
            }
        }

        /// <summary>
        /// The report: `shard=i/n`, `discovered=` (cases in the whole assembly),
        /// `selected=` (cases of this shard), `classes=`, then one
        /// `class&lt;TAB&gt;name&lt;TAB&gt;cases` line per class of this shard, sorted.
        /// </summary>
        public string Render()
        {
            lock (gate)
            {
                var text = new StringBuilder();
                text.Append("shard=").Append(Index.ToString(CultureInfo.InvariantCulture))
                    .Append('/').Append(Count.ToString(CultureInfo.InvariantCulture)).Append('\n');
                text.Append("discovered=").Append(discovered.ToString(CultureInfo.InvariantCulture)).Append('\n');
                text.Append("selected=").Append(selected.ToString(CultureInfo.InvariantCulture)).Append('\n');
                text.Append("classes=").Append(selectedClasses.Count.ToString(CultureInfo.InvariantCulture)).Append('\n');
                foreach (KeyValuePair<string, int> entry in selectedClasses)
                    text.Append("class\t").Append(entry.Key).Append('\t')
                        .Append(entry.Value.ToString(CultureInfo.InvariantCulture)).Append('\n');
                return text.ToString();
            }
        }
    }
}
